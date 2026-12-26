using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using TripWise.Application.Common.Messaging;
using TripWise.Application.Common.Persistence;
using TripWise.Application.Common.Results;
using TripWise.Application.Common.Security;
using TripWise.Application.Common.Telemetry;
using TripWise.Application.Features.Notifications;
using TripWise.Application.Features.Payments;
using TripWise.Domain.Payments;
using TripWise.Domain.Reservations;
using TripWise.Domain.Trips;

namespace TripWise.Application.Features.Reservations;

internal sealed partial class ReservationService(
    IApplicationDbContext db,
    ICurrentUser currentUser,
    IPaymentGateway gateway,
    IOptions<RefundPolicyOptions> refundOptions,
    ReservationReader reader,
    TimeProvider timeProvider,
    ILogger<ReservationService> logger) : IReservationService
{
    public async Task<Result<ReservationDto>> ConfirmAsync(Guid reservationId, ConfirmReservationRequest request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);

        var userId = currentUser.RequireUserId();

        // Someone else's reservation behaves as if it does not exist (404): whether the id exists is not leaked.
        var reservation = await db.Reservations
            .Include(r => r.Items).ThenInclude(i => i.TripSeat).ThenInclude(s => s!.Seat)
            .FirstOrDefaultAsync(r => r.Id == reservationId && r.UserId == userId, cancellationToken);

        if (reservation is null)
        {
            return ReservationErrors.NotFound(reservationId);
        }

        var now = timeProvider.GetUtcNow().UtcDateTime;

        if (IsExpired(reservation, now))
        {
            return ReservationErrors.Expired();
        }

        if (reservation.Status != ReservationStatus.Draft)
        {
            return ReservationErrors.NotDraft();
        }

        var passengers = request.Passengers ?? [];
        var seatNumbers = reservation.Items.Select(i => i.TripSeat!.Seat!.Number).ToHashSet();

        // "A passenger is required for every seat": neither too few nor too many are accepted.
        if (passengers.Count != seatNumbers.Count || !passengers.All(p => seatNumbers.Contains(p.SeatNumber)))
        {
            return ReservationErrors.PassengersMismatch();
        }

        foreach (var input in passengers)
        {
            var item = reservation.Items.First(i => i.TripSeat!.Seat!.Number == input.SeatNumber);
            var passenger = new Passenger(userId, input.FirstName!, input.LastName!, input.Gender, Normalize(input.IdentityNumber), input.BirthDate);

            db.Passengers.Add(passenger);
            reservation.AssignPassenger(item.Id, passenger.Id);
        }

        reservation.SetContact(Normalize(request.ContactEmail) ?? currentUser.Email, Normalize(request.ContactPhone));

        // The hold is NOT extended: the expiry instant is the one set when the draft was created (policy: confirmation
        // and payment finish within the same 10 minutes).
        reservation.SubmitForPayment(now, reservation.ExpiresAt!.Value);

        try
        {
            await db.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateConcurrencyException)
        {
            // Reservation.RowVersion: the same draft was confirmed twice, or it was cancelled in the meantime.
            return ReservationErrors.ChangedConcurrently();
        }

        return await ReadAsync(reservationId, cancellationToken);
    }

    public async Task<Result<RefundQuoteDto>> GetCancellationQuoteAsync(Guid reservationId, CancellationToken cancellationToken)
    {
        var userId = currentUser.RequireUserId();

        var row = await db.Reservations
            .AsNoTracking()
            .Where(r => r.Id == reservationId && r.UserId == userId)
            .Select(r => new { r.Status, r.TotalAmount, r.Currency, r.Trip!.DepartureAt, CompanySlug = r.Trip.Company!.Slug })
            .FirstOrDefaultAsync(cancellationToken);

        if (row is null)
        {
            return ReservationErrors.NotFound(reservationId);
        }

        if (row.Status != ReservationStatus.Confirmed)
        {
            // An unpaid reservation has no money to refund.
            return new RefundQuoteDto(0, 0, 0, 0, 0, row.Currency);
        }

        var quote = QuoteRefund(row.CompanySlug, row.TotalAmount, row.DepartureAt, timeProvider.GetUtcNow().UtcDateTime);
        return quote.IsFailure ? quote.Error : ToDto(quote.Value, row.TotalAmount, row.Currency);
    }

    public async Task<Result<ReservationCancellationDto>> CancelAsync(Guid reservationId, CancelReservationRequest? request, CancellationToken cancellationToken)
    {
        var userId = currentUser.RequireUserId();

        var reservation = await db.Reservations
            .Include(r => r.Items).ThenInclude(i => i.TripSeat)
            .Include(r => r.Trip).ThenInclude(t => t!.Company)
            .FirstOrDefaultAsync(r => r.Id == reservationId && r.UserId == userId, cancellationToken);

        if (reservation is null)
        {
            return ReservationErrors.NotFound(reservationId);
        }

        var now = timeProvider.GetUtcNow().UtcDateTime;

        if (IsExpired(reservation, now))
        {
            return ReservationErrors.Expired();
        }

        if (reservation.Status is ReservationStatus.Cancelled or ReservationStatus.Expired)
        {
            return ReservationErrors.NotCancellable();
        }

        RefundQuoteDto? refund = null;

        if (reservation.Status == ReservationStatus.Confirmed)
        {
            var refunded = await RefundAsync(reservation, now, cancellationToken);

            if (refunded.IsFailure)
            {
                return refunded.Error;
            }

            refund = refunded.Value;

            // Outbox: the cancellation e-mail is queued in the SAME transaction as the cancellation itself (the same path
            // as the ticket e-mail). Written only for a confirmed reservation: an unpaid draft has no ticket and no refund.
            db.OutboxMessages.Add(OutboxMessages.Create(
                ReservationCancelledMessage.MessageType,
                new ReservationCancelledMessage(
                    reservation.Id,
                    reservation.Pnr,
                    reservation.UserId,
                    reservation.ContactEmail,
                    refund.PaidAmount,
                    refund.DeductionPercent,
                    refund.DeductionAmount,
                    refund.RefundAmount,
                    refund.Currency,
                    now),
                now));
        }

        var releasedSeats = 0;

        foreach (var item in reservation.Items)
        {
            var seat = item.TripSeat!;

            // Only a seat that still belongs to this user is released (a sold ticket or an unexpired hold).
            if (seat.HeldByUserId == userId && seat.Status != TripSeatStatus.Available)
            {
                seat.Release();
                releasedSeats++;
            }
        }

        reservation.Cancel(now, Normalize(request?.Reason));

        try
        {
            // The reservation, the seats and the payment row in one transaction. On a double click the second request
            // fails here because of Reservation.RowVersion.
            await db.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateConcurrencyException)
        {
            // The refund may have reached the provider; because its key is tied to the payment id, on a retry
            // the provider does not refund a second time (see RefundAsync).
            return ReservationErrors.ChangedConcurrently();
        }

        BookingMetrics.SeatsReleased(releasedSeats, BookingMetrics.Reasons.Cancelled);

        var dto = await reader.FindAsync(reservationId, cancellationToken)
            ?? throw new InvalidOperationException("İptal edilen rezervasyon okunamadı.");

        return new ReservationCancellationDto(dto, refund);
    }

    private async Task<Result<RefundQuoteDto>> RefundAsync(Reservation reservation, DateTime now, CancellationToken cancellationToken)
    {
        var trip = reservation.Trip!;

        if (trip.DepartureAt <= now)
        {
            return ReservationErrors.TripDeparted();
        }

        var quote = QuoteRefund(trip.Company!.Slug, reservation.TotalAmount, trip.DepartureAt, now);

        if (quote.IsFailure)
        {
            return quote.Error;
        }

        if (quote.Value.RefundAmount > 0)
        {
            var payment = await db.Payments.FirstOrDefaultAsync(
                p => p.ReservationId == reservation.Id && p.Status == PaymentStatus.Succeeded,
                cancellationToken);

            if (payment is null)
            {
                // If there is no successful payment, either the refund was already made or a concurrent cancellation is in progress.
                return ReservationErrors.ChangedConcurrently();
            }

            // The provider first, then the database. Were it the other way round and the provider call failed, the user
            // would have been told "refunded" while no money had gone out. If the database write fails at this point the
            // request is retried; because the key is the same the provider returns the same refund and does not refund twice.
            var result = await gateway.RefundAsync(
                new RefundRequest($"refund:{payment.Id:N}", payment.ProviderReference!, quote.Value.RefundAmount),
                cancellationToken);

            if (!result.Succeeded)
            {
                LogRefundFailed(logger, reservation.Id, result.Error);
                return ReservationErrors.RefundFailed();
            }

            payment.Refund(quote.Value.RefundAmount, now);
        }

        return ToDto(quote.Value, reservation.TotalAmount, reservation.Currency);
    }

    private Result<RefundQuote> QuoteRefund(string companySlug, decimal paidAmount, DateTime departureAt, DateTime now)
    {
        var policy = refundOptions.Value.Find(companySlug);

        return policy is null
            ? ReservationErrors.RefundPolicyMissing()
            : RefundCalculator.Quote(policy, paidAmount, departureAt, now);
    }

    private static RefundQuoteDto ToDto(RefundQuote quote, decimal paidAmount, string currency) => new(
        paidAmount,
        quote.DeductionPercent,
        quote.DeductionAmount,
        quote.RefundAmount,
        Math.Max(0, (int)Math.Floor(quote.TimeBeforeDeparture.TotalHours)),
        currency);

    private static bool IsExpired(Reservation reservation, DateTime now) =>
        reservation.Status is ReservationStatus.Draft or ReservationStatus.PendingPayment && reservation.ExpiresAt <= now;

    private static string? Normalize(string? value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim();

    private async Task<Result<ReservationDto>> ReadAsync(Guid id, CancellationToken cancellationToken) =>
        await reader.FindAsync(id, cancellationToken) is { } dto ? dto : ReservationErrors.NotFound(id);

    [LoggerMessage(Level = LogLevel.Error, Message = "İade sağlayıcıda başarısız oldu. Rezervasyon: {ReservationId}, neden: {Reason}")]
    private static partial void LogRefundFailed(ILogger logger, Guid reservationId, string? reason);
}
