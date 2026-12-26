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
/// Seat holding. There are two layers:
/// <list type="number">
/// <item>A short lock in Redis (<see cref="ISeatHoldLock"/>): rejects most of the requests arriving for the same seat at
/// the same time without them reaching the database. It is the speed layer, not the correctness layer.</item>
/// <item>Optimistic concurrency in the database: every <c>TripSeat</c> update goes out with the condition
/// <c>WHERE Id = @id AND RowVersion = @read</c>. If someone else changed the seat after we read it,
/// 0 rows are affected, EF throws <c>DbUpdateConcurrencyException</c> and the whole <c>SaveChanges</c>
/// (seats + reservation) is rolled back as one transaction. No partial hold can remain; even if Redis is not
/// running at all there is no double sale.</item>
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
    /// How many times to re-read and retry on a conflict. The cause of a conflict is not always a competing sale (e.g. an
    /// administrator may have updated the price at the same moment); if the seat is still free when re-read, trying once more is right.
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

        // Sorted list: the lock keys and the UPDATEs go out in the same order on every request (reduces the deadlock risk).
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

        // Layer 1. "await using": the lock is released wherever the method returns from (shorthand for try/finally).
        await using var lease = await seatLock.TryAcquireAsync(command.TripId, seatNumbers, cancellationToken);

        if (lease.Status == SeatLockStatus.Busy)
        {
            BookingMetrics.HoldConflict(BookingMetrics.Reasons.LockBusy);
            return ReservationErrors.SeatsBusy();
        }

        if (lease.Status == SeatLockStatus.Unavailable)
        {
            // No Redis: we carry on instead of rejecting (fail-open). Safe, because it is layer 2 that prevents a double sale.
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

    /// <returns>The result; <c>null</c> if there was a concurrency conflict and it can be retried.</returns>
    private async Task<Result<ReservationDto>?> TryHoldAsync(
        CreateReservationDraftCommand command,
        List<int> seatNumbers,
        CancellationToken cancellationToken)
    {
        // The seats are read with tracking: EF keeps the RowVersion value that was read and puts it in the UPDATE's condition.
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

        // An expired hold counts as free (IsAvailableAt); the seat can be taken even if the cleanup job has not come by yet.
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
            // One SaveChanges = one transaction: the N seat UPDATEs + the reservation + the items are either all written
            // together or not at all. If even one of the seats changed in the meantime, everything is rolled back.
            await db.SaveChangesAsync(cancellationToken);
        }
        catch (Exception exception) when (exception is DbUpdateConcurrencyException || dbErrors.IsDeadlockVictim(exception))
        {
            // Layer 2 at work: someone else changed the seat after we read it. The in-memory changes are discarded and
            // the seats are re-read; if they are still free we retry, otherwise 409 is returned.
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
