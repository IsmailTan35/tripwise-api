using FluentValidation;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using TripWise.Application.Common.Persistence;
using TripWise.Application.Common.Results;
using TripWise.Application.Common.Telemetry;
using TripWise.Application.Features.Trips;
using TripWise.Domain.Reservations;
using TripWise.Domain.Trips;

namespace TripWise.Application.Features.Reservations;

/// <summary>
/// Koltuk tutma. İki katman vardır:
/// <list type="number">
/// <item>Redis'te kısa kilit (<see cref="ISeatHoldLock"/>): aynı koltuğa aynı anda gelen isteklerin çoğunu
/// veritabanına uğratmadan reddeder. Hız katmanıdır, doğruluk katmanı değil.</item>
/// <item>Veritabanında iyimser eşzamanlılık: her <c>TripSeat</c> güncellemesi
/// <c>WHERE Id = @id AND RowVersion = @okunan</c> koşuluyla gider. Koltuğu biz okuduktan sonra başkası
/// değiştirdiyse 0 satır etkilenir, EF <c>DbUpdateConcurrencyException</c> fırlatır ve tüm <c>SaveChanges</c>
/// (koltuklar + rezervasyon) tek transaction olarak geri alınır. Kısmi tutma kalamaz; Redis hiç çalışmasa da
/// çift satış olmaz.</item>
/// </list>
/// </summary>
internal sealed partial class ReservationDraftService(
    IApplicationDbContext db,
    ISeatHoldLock seatLock,
    IDbErrorInspector dbErrors,
    ReservationReader reader,
    IValidator<CreateReservationDraftCommand> validator,
    TimeProvider timeProvider,
    ILogger<ReservationDraftService> logger) : IReservationDraftService
{
    /// <summary>
    /// Çakışmada kaç kez yeniden okunup denenir. Çakışmanın nedeni her zaman rakip bir satış değildir (ör. yönetici
    /// aynı anda fiyat güncellemiş olabilir); koltuk yeniden okununca hâlâ boşsa bir kez daha denemek doğrudur.
    /// </summary>
    private const int MaxAttempts = 3;

    public async Task<Result<ReservationDto>> CreateDraftAsync(CreateReservationDraftCommand command, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(command);

        var validation = await validator.ValidateAsync(command, cancellationToken);

        if (!validation.IsValid)
        {
            return AppError.Validation(validation.Errors
                .GroupBy(e => char.ToLowerInvariant(e.PropertyName[0]) + e.PropertyName[1..])
                .ToDictionary(g => g.Key, g => g.Select(e => e.ErrorMessage).ToArray()));
        }

        if (command.SeatNumbers.Count > ReservationRules.MaxSeatsPerReservation)
        {
            return ReservationErrors.TooManySeats();
        }

        // Sıralı liste: kilit anahtarları ve UPDATE'ler her istekte aynı sırayla gider (kilitlenme riskini azaltır).
        var seatNumbers = command.SeatNumbers.Order().ToList();

        var trip = await db.Trips
            .AsNoTracking()
            .Where(t => t.Id == command.TripId)
            .Select(t => new { t.Status, t.DepartureAt })
            .FirstOrDefaultAsync(cancellationToken);

        if (trip is null)
        {
            return TripErrors.NotFound(command.TripId);
        }

        var (salesFrom, salesTo) = TripSalesWindow.Current(timeProvider);

        if (trip.Status != TripStatus.Scheduled || trip.DepartureAt <= salesFrom || trip.DepartureAt >= salesTo)
        {
            return ReservationErrors.TripNotOnSale();
        }

        // 1. katman. "await using": metot nereden dönerse dönsün kilit bırakılır (try/finally'nin kısa yazımı).
        await using var lease = await seatLock.TryAcquireAsync(command.TripId, seatNumbers, cancellationToken);

        if (lease.Status == SeatLockStatus.Busy)
        {
            BookingMetrics.HoldConflict(BookingMetrics.Reasons.LockBusy);
            return ReservationErrors.SeatsBusy();
        }

        if (lease.Status == SeatLockStatus.Unavailable)
        {
            // Redis yok: reddetmek yerine devam edilir (fail-open). Güvenli, çünkü çift satışı engelleyen 2. katmandır.
            LogLockUnavailable(logger, command.TripId);
        }

        for (var attempt = 1; attempt <= MaxAttempts; attempt++)
        {
            var result = await TryHoldAsync(command, seatNumbers, cancellationToken);

            if (result is not null)
            {
                return result;
            }

            LogHoldConflict(logger, command.TripId, attempt);
        }

        return ReservationErrors.SeatsBusy();
    }

    /// <returns>Sonuç; eşzamanlılık çakışması olduysa ve yeniden denenebilirse <c>null</c>.</returns>
    private async Task<Result<ReservationDto>?> TryHoldAsync(
        CreateReservationDraftCommand command,
        List<int> seatNumbers,
        CancellationToken cancellationToken)
    {
        // Koltuklar izlenerek (tracking) okunur: EF, okunan RowVersion değerini saklar ve UPDATE'in koşuluna koyar.
        var seats = await db.TripSeats
            .Include(s => s.Seat)
            .Where(s => s.TripId == command.TripId && seatNumbers.Contains(s.Seat!.Number))
            .OrderBy(s => s.Seat!.Number)
            .ToListAsync(cancellationToken);

        if (seats.Count != seatNumbers.Count)
        {
            return ReservationErrors.SeatNotFound(seatNumbers.Except(seats.Select(s => s.Seat!.Number)));
        }

        var now = timeProvider.GetUtcNow().UtcDateTime;

        // Süresi dolmuş tutma boş sayılır (IsAvailableAt); temizleyen iş henüz uğramamış olsa da koltuk alınabilir.
        var unavailable = seats.Where(s => !s.IsAvailableAt(now)).Select(s => s.Seat!.Number).ToList();

        if (unavailable.Count > 0)
        {
            BookingMetrics.HoldConflict(BookingMetrics.Reasons.SeatUnavailable);
            return ReservationErrors.SeatsUnavailable(unavailable);
        }

        var expiresAt = now + ReservationRules.HoldDuration;
        var reservation = Reservation.CreateDraft(command.UserId, command.TripId, command.Source, now, expiresAt);

        foreach (var seat in seats)
        {
            seat.Hold(command.UserId, expiresAt, now);
            reservation.AddItem(seat.Id, seat.Price);
        }

        db.Reservations.Add(reservation);

        try
        {
            // Tek SaveChanges = tek transaction: N koltuk UPDATE'i + rezervasyon + kalemler ya hep birlikte yazılır
            // ya da hiçbiri. Koltuklardan biri bile arada değiştiyse hepsi geri alınır.
            await db.SaveChangesAsync(cancellationToken);
        }
        catch (Exception exception) when (exception is DbUpdateConcurrencyException || dbErrors.IsDeadlockVictim(exception))
        {
            // 2. katman devrede: koltuğu biz okuduktan sonra başkası değiştirdi. Bellekteki değişiklikler atılır,
            // koltuklar yeniden okunur; hâlâ boşlarsa yeniden denenir, değillerse 409 döner.
            db.DetachGraph(reservation);

            foreach (var seat in seats)
            {
                db.Entry(seat).State = EntityState.Detached;
            }

            BookingMetrics.HoldConflict(BookingMetrics.Reasons.RowVersion);
            return null;
        }

        BookingMetrics.SeatsHeld(seats.Count, command.Source.ToString().ToLowerInvariant());

        return await reader.FindAsync(reservation.Id, cancellationToken)
            ?? throw new InvalidOperationException("Yeni yazılan rezervasyon okunamadı.");
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "Koltuk kilidine (Redis) ulaşılamadı; yalnızca veritabanı korumasıyla devam ediliyor. Sefer: {TripId}")]
    private static partial void LogLockUnavailable(ILogger logger, Guid tripId);

    [LoggerMessage(Level = LogLevel.Information, Message = "Koltuk tutmada eşzamanlılık çakışması. Sefer: {TripId}, deneme: {Attempt}")]
    private static partial void LogHoldConflict(ILogger logger, Guid tripId, int attempt);
}
