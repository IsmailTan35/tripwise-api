using System.Diagnostics;
using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using TripWise.Application.Common.Messaging;
using TripWise.Application.Common.Persistence;
using TripWise.Application.Common.Results;
using TripWise.Application.Common.Security;
using TripWise.Application.Common.Telemetry;
using TripWise.Application.Features.Reservations;
using TripWise.Domain.Messaging;
using TripWise.Domain.Payments;
using TripWise.Domain.Reservations;

namespace TripWise.Application.Features.Payments;

/// <summary>
/// İdempotent ödeme. Akış dört adımdır ve her adımın yarışa karşı kendi koruması vardır:
/// <list type="number">
/// <item><b>Anahtarı sahiplen.</b> <c>IdempotencyRecord</c> satırı eklenir; <c>(UserId, Key)</c> benzersiz indeksi
/// aynı anahtarla gelen eşzamanlı isteklerden yalnızca birinin geçmesini sağlar. Diğerleri var olan satırı okur:
/// istek özeti farklıysa 422, yanıt saklanmışsa aynı yanıt, işlem sürüyorsa 409.</item>
/// <item><b>Rezervasyonu sahiplen.</b> <c>Pending</c> durumunda bir <c>Payment</c> satırı eklenir; "rezervasyon
/// başına en çok bir bekleyen ödeme" filtreli benzersiz indeksi, FARKLI anahtarlarla gelen iki isteğin (çift
/// tıklama) ikisinin birden tahsilata gitmesini engeller.</item>
/// <item><b>Tahsil et.</b> Sağlayıcı çağrısı sırasında açık veritabanı transaction'ı yoktur (dış çağrı saniyeler
/// sürebilir; o sürede kilit ve bağlantı tutulmaz). Sağlayıcıya da bir idempotency anahtarı gider.</item>
/// <item><b>Kesinleştir.</b> Ödeme, rezervasyon, koltuklar, outbox mesajı ve saklanan yanıt TEK transaction'da
/// yazılır. Bu yazım <c>RowVersion</c> çakışmasıyla düşerse (tahsilat sürerken süre doldu ve koltuk başkasına
/// geçti) tahsilat sağlayıcıdan iade edilir.</item>
/// </list>
/// </summary>
internal sealed partial class PaymentService(
    IApplicationDbContext db,
    ICurrentUser currentUser,
    IPaymentGateway gateway,
    IDbErrorInspector dbErrors,
    ReservationReader reader,
    IOptions<PaymentOptions> options,
    TimeProvider timeProvider,
    ILogger<PaymentService> logger) : IPaymentService
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web)
    {
        Converters = { new JsonStringEnumConverter() },
    };

    private DateTime Now => timeProvider.GetUtcNow().UtcDateTime;

    private TimeSpan ProcessingTimeout => TimeSpan.FromSeconds(options.Value.ProcessingTimeoutSeconds);

    public async Task<PaymentOutcome> PayAsync(Guid reservationId, string? idempotencyKey, PayReservationRequest request, CancellationToken cancellationToken)
    {
        try
        {
            var outcome = await PayCoreAsync(reservationId, idempotencyKey, request, cancellationToken);
            RecordOutcome(outcome);
            return outcome;
        }
        catch
        {
            BookingMetrics.Payment(BookingMetrics.PaymentOutcomes.Error);
            throw;
        }
    }

    /// <summary>
    /// Ölçüm noktası: her ödeme isteği tam bir kez sayılır. Yeniden oynatılan yanıt "ödeme sonucu" sayılmaz (yeni bir
    /// deneme değildir); ayrı bir sayaca gider.
    /// </summary>
    private static void RecordOutcome(PaymentOutcome outcome)
    {
        if (outcome.Replayed)
        {
            BookingMetrics.IdempotentReplay();
            return;
        }

        BookingMetrics.Payment(outcome.Result.IsSuccess
            ? BookingMetrics.PaymentOutcomes.Succeeded
            : outcome.Result.Error.Code switch
            {
                PaymentErrors.DeclinedCode => BookingMetrics.PaymentOutcomes.Declined,
                PaymentErrors.GatewayTimeoutCode => BookingMetrics.PaymentOutcomes.Timeout,
                PaymentErrors.ReservationChangedCode => BookingMetrics.PaymentOutcomes.Compensated,
                _ => BookingMetrics.PaymentOutcomes.Rejected,
            });
    }

    private async Task<PaymentOutcome> PayCoreAsync(Guid reservationId, string? idempotencyKey, PayReservationRequest request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);

        var userId = currentUser.RequireUserId();

        if (ValidateKey(idempotencyKey) is { } invalidKey)
        {
            return Fresh(invalidKey);
        }

        var key = idempotencyKey!.Trim();
        var requestHash = PaymentRequestHash.Compute(reservationId, request);
        var requestPath = $"/api/reservations/{reservationId}/payments";

        var (record, earlyOutcome) = await ClaimAsync(userId, key, requestHash, requestPath, cancellationToken);

        if (record is null)
        {
            return earlyOutcome!;
        }

        var attempt = new Attempt(record);

        try
        {
            return await ProcessAsync(attempt, userId, reservationId, key, request);
        }
        catch
        {
            // Beklenmeyen hata (ör. veritabanı koptu): anahtar ve bekleyen ödeme serbest bırakılır ki istemci aynı
            // anahtarla yeniden deneyebilsin. Tahsilat yapılmışsa bile sağlayıcı aynı anahtar için tekrar çekmez.
            await AbandonAsync(attempt);
            throw;
        }
    }

    // ---- 1. adım: anahtarı sahiplen -------------------------------------------------------------------------

    private async Task<(IdempotencyRecord? Record, PaymentOutcome? Outcome)> ClaimAsync(
        Guid userId,
        string key,
        string requestHash,
        string requestPath,
        CancellationToken cancellationToken)
    {
        var now = Now;

        var record = new IdempotencyRecord
        {
            UserId = userId,
            Key = key,
            RequestHash = requestHash,
            RequestPath = requestPath,
            CreatedAt = now,
        };

        db.IdempotencyRecords.Add(record);

        try
        {
            // "Önce bak, yoksa ekle" YAPILMAZ: iki istek aynı anda bakıp ikisi de "yok" görebilir. Doğrudan eklenir;
            // yarışı benzersiz indeks çözer ve kaybeden benzersizlik ihlali alır.
            await db.SaveChangesAsync(cancellationToken);
            return (record, null);
        }
        catch (DbUpdateException exception) when (dbErrors.IsUniqueViolation(exception))
        {
            db.Entry(record).State = EntityState.Detached;
        }

        var existing = await db.IdempotencyRecords
            .AsNoTracking()
            .FirstOrDefaultAsync(r => r.UserId == userId && r.Key == key, cancellationToken);

        if (existing is null)
        {
            // İlk istek tam bu arada bitti ve anahtarı bıraktı (ör. zaman aşımı). İstemci yeniden dener.
            return (null, Fresh(PaymentErrors.InProgress()));
        }

        if (existing.RequestHash != requestHash || existing.RequestPath != requestPath)
        {
            return (null, Fresh(PaymentErrors.KeyReused()));
        }

        if (existing.ResponseStatusCode is not null)
        {
            LogReplayed(logger, existing.Id);
            return (null, Replay(existing));
        }

        if (existing.CreatedAt > now - ProcessingTimeout)
        {
            return (null, Fresh(PaymentErrors.InProgress()));
        }

        // Kayıt "işlem sürüyor" diyor ama çok eski: sahibi ölmüş (süreç çökmüş) kabul edilir ve işlem devralınır.
        // Koşullu UPDATE atomiktir: aynı anda devralmaya çalışan iki istekten yalnızca biri 1 satır günceller.
        var takenOver = await db.IdempotencyRecords
            .Where(r => r.Id == existing.Id && r.ResponseStatusCode == null && r.CreatedAt == existing.CreatedAt)
            .ExecuteUpdateAsync(setters => setters.SetProperty(r => r.CreatedAt, now), cancellationToken);

        if (takenOver == 0)
        {
            return (null, Fresh(PaymentErrors.InProgress()));
        }

        LogTakenOver(logger, existing.Id);
        return (await db.IdempotencyRecords.FirstAsync(r => r.Id == existing.Id, cancellationToken), null);
    }

    // ---- 2-4. adımlar ---------------------------------------------------------------------------------------

    private async Task<PaymentOutcome> ProcessAsync(Attempt attempt, Guid userId, Guid reservationId, string key, PayReservationRequest request)
    {
        // Buradan sonra isteğin CancellationToken'ı KULLANILMAZ: istemci bağlantıyı keserse (sekmeyi kapatırsa)
        // tahsilat ile kesinleştirme arasında yarıda kalmak istemeyiz. Sağlayıcı çağrısının kendi zaman aşımı vardır.
        var ct = CancellationToken.None;
        var now = Now;

        var reservation = await db.Reservations
            .Include(r => r.Items).ThenInclude(i => i.TripSeat)
            .FirstOrDefaultAsync(r => r.Id == reservationId && r.UserId == userId, ct);

        var rejection = reservation is null ? ReservationErrors.NotFound(reservationId) : CheckPayable(reservation, now);

        if (rejection is not null)
        {
            return await RejectAsync(attempt, rejection);
        }

        // 2. adım: rezervasyon başına tek bekleyen ödeme.
        var pending = await db.Payments
            .Where(p => p.ReservationId == reservationId && p.Status == PaymentStatus.Pending)
            .ToListAsync(ct);

        if (pending.Any(p => p.CreatedAt > now - ProcessingTimeout))
        {
            return await RejectAsync(attempt, PaymentErrors.InProgress());
        }

        foreach (var abandoned in pending)
        {
            // Sahibi ölmüş bekleyen ödeme: yeni denemeye yer açılır.
            abandoned.MarkFailed("abandoned", now);
        }

        var payment = new Payment(reservation!.Id, reservation.TotalAmount, gateway.Name, now, reservation.Currency);
        db.Payments.Add(payment);

        try
        {
            await db.SaveChangesAsync(ct);
        }
        catch (DbUpdateException exception) when (exception is DbUpdateConcurrencyException || dbErrors.IsUniqueViolation(exception))
        {
            // Başka bir istek bu rezervasyon için bekleyen ödemeyi bizden önce yazdı (IX_Payments_ReservationId_Pending).
            db.Entry(payment).State = EntityState.Detached;

            foreach (var abandoned in pending)
            {
                db.Entry(abandoned).State = EntityState.Detached;
            }

            return await RejectAsync(attempt, PaymentErrors.InProgress());
        }

        attempt.Payment = payment;

        // 3. adım: tahsilat. Açık transaction yok.
        var card = new PaymentCard(
            CardNumbers.Normalize(request.CardNumber),
            request.CardHolderName?.Trim() ?? string.Empty,
            request.ExpiryMonth,
            request.ExpiryYear,
            request.Cvv?.Trim() ?? string.Empty);

        var charge = await ChargeAsync(
            new ChargeRequest(GatewayKey(userId, key), payment.Amount, payment.Currency, card, $"TripWise {reservation.Pnr}"));

        var completedAt = Now;

        if (charge is null)
        {
            // Sonuç BİLİNMİYOR: tahsilat yapılmış da olabilir. Yanıt saklanmaz ve anahtar bırakılır; istemci aynı
            // anahtarla yeniden dener, sağlayıcı kendi idempotency anahtarı sayesinde ikinci kez çekmez.
            payment.MarkFailed("gateway_timeout", completedAt);
            db.IdempotencyRecords.Remove(attempt.Record);
            await db.SaveChangesAsync(ct);

            LogGatewayTimeout(logger, reservation.Id, payment.Id);
            return Fresh(PaymentErrors.GatewayTimeout());
        }

        if (!charge.Succeeded)
        {
            // Kesin sonuç: kart reddedildi. Yanıt saklanır (aynı anahtar aynı reddi döner); tutma süresi uzamaz.
            var declined = PaymentErrors.Declined(charge.DeclineMessage ?? "Kart reddedildi.");

            payment.MarkFailed($"{charge.DeclineCode}: {charge.DeclineMessage}", completedAt);
            Complete(attempt.Record, new StoredResponse(null, StoredError.From(declined)), declined, completedAt);
            await db.SaveChangesAsync(ct);

            return Fresh(declined);
        }

        // 4. adım: kesinleştirme. Süre denetimi adımın başındaki "now" ile yapılır: ödeme süre dolmadan başladıysa,
        // sağlayıcı yanıtını beklerken geçen saniyeler yolcunun aleyhine işlemez.
        payment.MarkSucceeded(charge.Reference!, completedAt);
        reservation.Confirm(now);

        foreach (var item in reservation.Items)
        {
            item.TripSeat!.Sell(userId, now);
        }

        // Outbox: "bilet kesildi" mesajı iş verisiyle AYNI transaction'da yazılır. Böylece "rezervasyon kesinleşti
        // ama e-posta kuyruğa girmedi" ya da tersi olamaz; e-postayı arka plan işi sonradan gönderir.
        var message = OutboxMessages.Create(
            TicketIssuedMessage.MessageType,
            new TicketIssuedMessage(
                reservation.Id,
                reservation.Pnr,
                reservation.UserId,
                reservation.ContactEmail,
                payment.Id,
                reservation.TotalAmount,
                reservation.Currency,
                now),
            completedAt);

        db.OutboxMessages.Add(message);

        try
        {
            // Açık transaction: iki SaveChanges tek birim olur. İlki iş verisini yazar; arada rezervasyon DTO'su
            // (bilet numaralarıyla) aynı transaction içinden okunur; ikincisi yanıtı idempotency kaydına saklar.
            await using var transaction = await db.Database.BeginTransactionAsync(ct);

            await db.SaveChangesAsync(ct);

            var dto = new PaymentDto(
                payment.Id,
                payment.Status,
                payment.Amount,
                payment.Currency,
                payment.Provider,
                payment.ProviderReference,
                payment.CompletedAt,
                await reader.FindAsync(reservation.Id, ct) ?? throw new InvalidOperationException("Kesinleşen rezervasyon okunamadı."));

            Complete(attempt.Record, new StoredResponse(dto, null), error: null, completedAt);

            await db.SaveChangesAsync(ct);
            await transaction.CommitAsync(ct);

            return Fresh(dto);
        }
        catch (DbUpdateException exception) when (exception is DbUpdateConcurrencyException || dbErrors.IsUniqueViolation(exception))
        {
            // Rezervasyon ya da koltuklardan biri biz tahsilattayken değişti (süre doldu ve koltuk yeniden tutuldu,
            // süre dolumu işi rezervasyonu kapattı, kullanıcı iptal etti). Transaction geri alındı; para ise çekildi.
            // Benzersizlik ihlali: aynı tahsilat (ProviderReference) başka bir ödeme satırına yazılmış.
            return await CompensateAsync(attempt, reservation, message, payment, charge);
        }
    }

    private async Task<ChargeResult?> ChargeAsync(ChargeRequest request)
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromMilliseconds(options.Value.GatewayTimeoutMilliseconds));
        var started = Stopwatch.GetTimestamp();

        try
        {
            var result = await gateway.ChargeAsync(request, timeout.Token);

            BookingMetrics.GatewayCall(
                Stopwatch.GetElapsedTime(started),
                result.Succeeded ? BookingMetrics.PaymentOutcomes.Succeeded : BookingMetrics.PaymentOutcomes.Declined);

            return result;
        }
        catch (OperationCanceledException) when (timeout.IsCancellationRequested)
        {
            BookingMetrics.GatewayCall(Stopwatch.GetElapsedTime(started), BookingMetrics.PaymentOutcomes.Timeout);
            return null;
        }
    }

    /// <summary>Telafi (compensation): yazılamayan bir satışın tahsilatı sağlayıcıdan geri alınır.</summary>
    private async Task<PaymentOutcome> CompensateAsync(
        Attempt attempt,
        Reservation reservation,
        OutboxMessage message,
        Payment payment,
        ChargeResult charge)
    {
        // Kaydedilemeyen değişiklikler bellekten atılır; ödeme ve idempotency kaydı izlenmeye devam eder.
        db.DetachGraph(reservation);
        db.Entry(message).State = EntityState.Detached;

        // Aynı tahsilatı başka bir deneme zaten kaydetmiş olabilir: "ölü" sanılıp devralınan bir işlemin eski sahibi
        // aslında yaşıyorsa iki deneme sağlayıcıdan AYNI tahsilatı alır (anahtar aynı) ve biri kesinleştirir.
        // Kaybeden iade ETMEMELİDİR; yoksa kesinleşmiş biletin parası geri gider.
        var recordedByAnotherAttempt = await db.Payments
            .AsNoTracking()
            .AnyAsync(p => p.Id != payment.Id && p.Provider == payment.Provider && p.ProviderReference == charge.Reference);

        if (recordedByAnotherAttempt)
        {
            db.Entry(payment).State = EntityState.Detached;
            db.Entry(attempt.Record).State = EntityState.Detached;

            var supersededAt = Now;
            await db.Payments
                .Where(p => p.Id == payment.Id && p.Status == PaymentStatus.Pending)
                .ExecuteUpdateAsync(setters => setters
                    .SetProperty(p => p.Status, PaymentStatus.Failed)
                    .SetProperty(p => p.FailureReason, "superseded")
                    .SetProperty(p => p.CompletedAt, supersededAt));

            return Fresh(PaymentErrors.InProgress());
        }

        var refund = await gateway.RefundAsync(
            new RefundRequest($"refund:{payment.Id:N}", charge.Reference!, payment.Amount),
            CancellationToken.None);

        var now = Now;

        if (refund.Succeeded)
        {
            payment.Refund(payment.Amount, now);
            LogCompensated(logger, reservation.Id, payment.Id);
        }
        else
        {
            // Ödeme "Succeeded" olarak kalır (gerçek durum budur: para bizde); elle mutabakat gerekir.
            LogCompensationFailed(logger, reservation.Id, payment.Id, refund.Error);
        }

        // Transaction geri alındığı için ödemenin tüm alanları yeniden yazılır.
        db.Entry(payment).State = EntityState.Modified;

        var error = PaymentErrors.ReservationChanged(refund.Succeeded);
        Complete(attempt.Record, new StoredResponse(null, StoredError.From(error)), error, now);
        await db.SaveChangesAsync(CancellationToken.None);

        return Fresh(error);
    }

    /// <summary>İşlem başlamadan reddedildi: anahtar yakılmaz, kayıt silinir.</summary>
    private async Task<PaymentOutcome> RejectAsync(Attempt attempt, AppError error)
    {
        db.IdempotencyRecords.Remove(attempt.Record);
        await db.SaveChangesAsync(CancellationToken.None);
        return Fresh(error);
    }

    private async Task AbandonAsync(Attempt attempt)
    {
        try
        {
            var now = Now;

            // ExecuteUpdate/ExecuteDelete değişiklik izleyiciyi kullanmaz; bellekteki yarım kalmış durumdan etkilenmez.
            if (attempt.Payment is { } payment)
            {
                await db.Payments
                    .Where(p => p.Id == payment.Id && p.Status == PaymentStatus.Pending)
                    .ExecuteUpdateAsync(setters => setters
                        .SetProperty(p => p.Status, PaymentStatus.Failed)
                        .SetProperty(p => p.FailureReason, "processing_error")
                        .SetProperty(p => p.CompletedAt, now));
            }

            await db.IdempotencyRecords
                .Where(r => r.Id == attempt.Record.Id && r.ResponseStatusCode == null)
                .ExecuteDeleteAsync();
        }
        catch (Exception exception) when (exception is DbUpdateException or InvalidOperationException or System.Data.Common.DbException)
        {
            // Temizlik de başarısız (büyük olasılıkla veritabanı yok). Kayıt "işlem sürüyor" kalır;
            // ProcessingTimeout sonra devralınır. Asıl hata çağırana fırlatılır.
            LogAbandonFailed(logger, exception, attempt.Record.Id);
        }
    }

    // ---- yardımcılar ----------------------------------------------------------------------------------------

    private static AppError? CheckPayable(Reservation reservation, DateTime now) => reservation.Status switch
    {
        ReservationStatus.Draft or ReservationStatus.PendingPayment when reservation.ExpiresAt <= now => ReservationErrors.Expired(),
        ReservationStatus.PendingPayment => null,
        ReservationStatus.Draft => PaymentErrors.NotPayable("Rezervasyon henüz onaylanmadı; önce yolcu bilgilerini girip onaylayın."),
        ReservationStatus.Confirmed => PaymentErrors.NotPayable("Rezervasyon zaten ödendi."),
        ReservationStatus.Expired => ReservationErrors.Expired(),
        _ => PaymentErrors.NotPayable("İptal edilmiş rezervasyon ödenemez."),
    };

    private static AppError? ValidateKey(string? key)
    {
        if (string.IsNullOrWhiteSpace(key))
        {
            return PaymentErrors.IdempotencyKeyInvalid(
                $"{PaymentErrors.IdempotencyHeader} başlığı zorunludur. Her ödeme denemesi için bir kez üretin (ör. UUID) ve yeniden denemelerde aynısını gönderin.");
        }

        var trimmed = key.Trim();

        if (trimmed.Length > PaymentErrors.MaxIdempotencyKeyLength || !trimmed.All(c => c is > ' ' and <= '~'))
        {
            return PaymentErrors.IdempotencyKeyInvalid(
                $"{PaymentErrors.IdempotencyHeader} en fazla {PaymentErrors.MaxIdempotencyKeyLength} karakter olmalı ve yalnızca boşluksuz ASCII karakter içermelidir.");
        }

        return null;
    }

    /// <summary>Sağlayıcıya giden anahtar kullanıcıya özeldir: iki kullanıcının aynı anahtarı seçmesi çakışmaz.</summary>
    private static string GatewayKey(Guid userId, string key) => $"tripwise:{userId:N}:{key}";

    private static void Complete(IdempotencyRecord record, StoredResponse response, AppError? error, DateTime now)
    {
        // Saklanan durum kodu kaydı okuyan insan içindir; yanıt yeniden oynatılırken gövdedeki tipli veri kullanılır.
        record.ResponseStatusCode = error?.Type switch
        {
            null => 200,
            ErrorType.PaymentRequired => 402,
            ErrorType.Conflict => 409,
            _ => 500,
        };
        record.ResponseBody = JsonSerializer.Serialize(response, Json);
        record.CompletedAt = now;
    }

    private static PaymentOutcome Replay(IdempotencyRecord record)
    {
        var stored = JsonSerializer.Deserialize<StoredResponse>(record.ResponseBody ?? "{}", Json);

        if (stored?.Payment is { } payment)
        {
            return new PaymentOutcome(payment, Replayed: true);
        }

        var error = stored?.Error is { } e
            ? new AppError(e.Code, e.Message, e.Type)
            : AppError.Failure("idempotency.corrupt_record", "Saklanan yanıt okunamadı.");

        return new PaymentOutcome(error, Replayed: true);
    }

    private static PaymentOutcome Fresh(PaymentDto payment) => new(payment, Replayed: false);

    private static PaymentOutcome Fresh(AppError error) => new(error, Replayed: false);

    /// <summary>Tek ödeme denemesinin durumu; beklenmeyen hatada neyin temizleneceğini taşır.</summary>
    private sealed class Attempt(IdempotencyRecord record)
    {
        public IdempotencyRecord Record { get; } = record;

        public Payment? Payment { get; set; }
    }

    /// <summary>Idempotency kaydında saklanan yanıt: ya başarılı ödeme ya da hata.</summary>
    private sealed record StoredResponse(PaymentDto? Payment, StoredError? Error);

    private sealed record StoredError(string Code, string Message, ErrorType Type)
    {
        public static StoredError From(AppError error) => new(error.Code, error.Message, error.Type);
    }

    [LoggerMessage(Level = LogLevel.Information, Message = "Idempotency kaydı yeniden oynatıldı: {RecordId}")]
    private static partial void LogReplayed(ILogger logger, Guid recordId);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Yarım kalmış ödeme işlemi devralındı. Idempotency kaydı: {RecordId}")]
    private static partial void LogTakenOver(ILogger logger, Guid recordId);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Ödeme sağlayıcısı zaman aşımına uğradı. Rezervasyon: {ReservationId}, ödeme: {PaymentId}")]
    private static partial void LogGatewayTimeout(ILogger logger, Guid reservationId, Guid paymentId);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Tahsilat sonrası kesinleştirme yazılamadı; tahsilat iade edildi. Rezervasyon: {ReservationId}, ödeme: {PaymentId}")]
    private static partial void LogCompensated(ILogger logger, Guid reservationId, Guid paymentId);

    [LoggerMessage(Level = LogLevel.Critical, Message = "Tahsilat sonrası kesinleştirme yazılamadı ve İADE DE BAŞARISIZ. Elle mutabakat gerekir. Rezervasyon: {ReservationId}, ödeme: {PaymentId}, neden: {Reason}")]
    private static partial void LogCompensationFailed(ILogger logger, Guid reservationId, Guid paymentId, string? reason);

    [LoggerMessage(Level = LogLevel.Error, Message = "Yarım kalan ödeme denemesi temizlenemedi. Idempotency kaydı: {RecordId}")]
    private static partial void LogAbandonFailed(ILogger logger, Exception exception, Guid recordId);
}
