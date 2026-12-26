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
/// Idempotent payment. The flow has four steps and each step has its own protection against races:
/// <list type="number">
/// <item><b>Claim the key.</b> An <c>IdempotencyRecord</c> row is inserted; the unique index on <c>(UserId, Key)</c>
/// lets only one of the concurrent requests with the same key through. The others read the existing row:
/// 422 if the request hash differs, the same response if one is stored, 409 if the operation is in progress.</item>
/// <item><b>Claim the reservation.</b> A <c>Payment</c> row in the <c>Pending</c> state is inserted; the filtered unique
/// index "at most one pending payment per reservation" prevents two requests with DIFFERENT keys (a double
/// click) from both going on to charge.</item>
/// <item><b>Charge.</b> No database transaction is open during the provider call (the external call can take
/// seconds; no lock or connection is held during that time). The provider also receives an idempotency key.</item>
/// <item><b>Confirm.</b> The payment, reservation, seats, outbox message and stored response are written in ONE
/// transaction. If this write fails with a <c>RowVersion</c> conflict (the hold expired during the charge and the seat
/// went to someone else) the charge is refunded at the provider.</item>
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
    /// Measurement point: every payment request is counted exactly once. A replayed response does not count as a "payment
    /// outcome" (it is not a new attempt); it goes to a separate counter.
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
            // Unexpected error (e.g. the database dropped): the key and the pending payment are released so the client can
            // retry with the same key. Even if the charge went through, the provider will not charge again for the same key.
            await AbandonAsync(attempt);
            throw;
        }
    }

    // ---- step 1: claim the key ------------------------------------------------------------------------------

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
            // "Check first, insert if missing" is NOT done: two requests can check at once and both see "missing". It is
            // inserted directly; the unique index settles the race and the loser gets a uniqueness violation.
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
            // The first request finished right in between and released the key (e.g. a timeout). The client retries.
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

        // The record says "in progress" but is very old: its owner is assumed dead (process crashed) and the operation is taken over.
        // The conditional UPDATE is atomic: of two requests trying to take over at once, only one updates 1 row.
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

    // ---- steps 2-4 ------------------------------------------------------------------------------------------

    private async Task<PaymentOutcome> ProcessAsync(Attempt attempt, Guid userId, Guid reservationId, string key, PayReservationRequest request)
    {
        // From here on the request's CancellationToken is NOT used: if the client drops the connection (closes the tab)
        // we do not want to be left halfway between charging and confirming. The provider call has its own timeout.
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

        // Step 2: a single pending payment per reservation.
        var pending = await db.Payments
            .Where(p => p.ReservationId == reservationId && p.Status == PaymentStatus.Pending)
            .ToListAsync(ct);

        if (pending.Any(p => p.CreatedAt > now - ProcessingTimeout))
        {
            return await RejectAsync(attempt, PaymentErrors.InProgress());
        }

        foreach (var abandoned in pending)
        {
            // A pending payment whose owner is dead: room is made for the new attempt.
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
            // Another request wrote the pending payment for this reservation before us (IX_Payments_ReservationId_Pending).
            db.Entry(payment).State = EntityState.Detached;

            foreach (var abandoned in pending)
            {
                db.Entry(abandoned).State = EntityState.Detached;
            }

            return await RejectAsync(attempt, PaymentErrors.InProgress());
        }

        attempt.Payment = payment;

        // Step 3: the charge. No open transaction.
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
            // The outcome is UNKNOWN: the charge may have gone through. The response is not stored and the key is released;
            // the client retries with the same key and the provider, thanks to its own idempotency key, does not charge twice.
            payment.MarkFailed("gateway_timeout", completedAt);
            db.IdempotencyRecords.Remove(attempt.Record);
            await db.SaveChangesAsync(ct);

            LogGatewayTimeout(logger, reservation.Id, payment.Id);
            return Fresh(PaymentErrors.GatewayTimeout());
        }

        if (!charge.Succeeded)
        {
            // Definite outcome: the card was declined. The response is stored (the same key returns the same decline); the hold is not extended.
            var declined = PaymentErrors.Declined(charge.DeclineMessage ?? "Kart reddedildi.");

            payment.MarkFailed($"{charge.DeclineCode}: {charge.DeclineMessage}", completedAt);
            Complete(attempt.Record, new StoredResponse(null, StoredError.From(declined)), declined, completedAt);
            await db.SaveChangesAsync(ct);

            return Fresh(declined);
        }

        // Step 4: confirmation. The expiry check uses the "now" from the start of the step: if the payment started before
        // the hold expired, the seconds spent waiting for the provider's response do not count against the passenger.
        payment.MarkSucceeded(charge.Reference!, completedAt);
        reservation.Confirm(now);

        foreach (var item in reservation.Items)
        {
            item.TripSeat!.Sell(userId, now);
        }

        // Outbox: the "ticket issued" message is written in the SAME transaction as the business data. So "the reservation
        // was confirmed but the e-mail was not queued", or the reverse, cannot happen; the background job sends the e-mail later.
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
            // Explicit transaction: the two SaveChanges calls become one unit. The first writes the business data; in between,
            // the reservation DTO (with ticket numbers) is read inside the same transaction; the second stores the response in the idempotency record.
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
            // The reservation or one of the seats changed while we were charging (the hold expired and the seat was held again,
            // the expiration job closed the reservation, the user cancelled). The transaction was rolled back; the money, however, was taken.
            // Uniqueness violation: the same charge (ProviderReference) has been written to another payment row.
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

    /// <summary>Compensation: the charge for a sale that could not be written is reversed at the provider.</summary>
    private async Task<PaymentOutcome> CompensateAsync(
        Attempt attempt,
        Reservation reservation,
        OutboxMessage message,
        Payment payment,
        ChargeResult charge)
    {
        // The changes that could not be saved are dropped from memory; the payment and the idempotency record stay tracked.
        db.DetachGraph(reservation);
        db.Entry(message).State = EntityState.Detached;

        // Another attempt may already have recorded the same charge: if the old owner of an operation that was taken over
        // as "dead" is actually alive, both attempts get the SAME charge from the provider (same key) and one confirms it.
        // The loser must NOT refund; otherwise the money for a confirmed ticket would go back.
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
            // The payment stays "Succeeded" (that is the real state: we have the money); manual reconciliation is needed.
            LogCompensationFailed(logger, reservation.Id, payment.Id, refund.Error);
        }

        // Because the transaction was rolled back, all fields of the payment are written again.
        db.Entry(payment).State = EntityState.Modified;

        var error = PaymentErrors.ReservationChanged(refund.Succeeded);
        Complete(attempt.Record, new StoredResponse(null, StoredError.From(error)), error, now);
        await db.SaveChangesAsync(CancellationToken.None);

        return Fresh(error);
    }

    /// <summary>Rejected before the operation started: the key is not burned, the record is deleted.</summary>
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

            // ExecuteUpdate/ExecuteDelete do not use the change tracker; they are unaffected by the half-finished in-memory state.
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
            // The cleanup failed too (most likely the database is down). The record stays "in progress";
            // it is taken over after ProcessingTimeout. The original error is thrown to the caller.
            LogAbandonFailed(logger, exception, attempt.Record.Id);
        }
    }

    // ---- helpers --------------------------------------------------------------------------------------------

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

    /// <summary>The key sent to the provider is per user: two users choosing the same key do not collide.</summary>
    private static string GatewayKey(Guid userId, string key) => $"tripwise:{userId:N}:{key}";

    private static void Complete(IdempotencyRecord record, StoredResponse response, AppError? error, DateTime now)
    {
        // The stored status code is for a human reading the record; when the response is replayed the typed data in the body is used.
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

    /// <summary>State of a single payment attempt; carries what has to be cleaned up on an unexpected error.</summary>
    private sealed class Attempt(IdempotencyRecord record)
    {
        public IdempotencyRecord Record { get; } = record;

        public Payment? Payment { get; set; }
    }

    /// <summary>The response stored in the idempotency record: either a successful payment or an error.</summary>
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
