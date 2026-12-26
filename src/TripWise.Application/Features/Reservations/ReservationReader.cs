using Microsoft.EntityFrameworkCore;
using TripWise.Application.Common.Paging;
using TripWise.Application.Common.Persistence;
using TripWise.Application.Features.Trips;
using TripWise.Domain.Payments;
using TripWise.Domain.Reservations;

namespace TripWise.Application.Features.Reservations;

/// <summary>
/// The shared query that reads reservations as DTOs. It does no authorization check; the calling service does.
/// A single projection is used: reservation + trip + company + stops + items come in one query (no N+1).
/// </summary>
internal sealed class ReservationReader(IApplicationDbContext db, TimeProvider timeProvider)
{
    public async Task<ReservationDto?> FindAsync(Guid id, CancellationToken cancellationToken)
    {
        var dto = await Project(db.Reservations.AsNoTracking().Where(r => r.Id == id)).FirstOrDefaultAsync(cancellationToken);
        return dto is null ? null : WithEffectiveStatus(dto, Now);
    }

    public async Task<PagedResult<ReservationDto>> ListAsync(
        IQueryable<Reservation> reservations,
        ReservationListQuery query,
        CancellationToken cancellationToken)
    {
        var now = Now;

        if (query.Status is { } status)
        {
            reservations = FilterByEffectiveStatus(reservations, status, now);
        }

        var page = await Project(reservations.OrderByDescending(r => r.CreatedAt).ThenBy(r => r.Id))
            .ToPagedResultAsync(query, cancellationToken);

        return page with { Items = [.. page.Items.Select(dto => WithEffectiveStatus(dto, now))] };
    }

    private DateTime Now => timeProvider.GetUtcNow().UtcDateTime;

    /// <summary>
    /// A reservation that has expired but is not yet closed (the background job has not come by) appears as <c>Expired</c> to the outside.
    /// </summary>
    internal static ReservationDto WithEffectiveStatus(ReservationDto dto, DateTime utcNow) =>
        dto.Status is ReservationStatus.Draft or ReservationStatus.PendingPayment && dto.ExpiresAt <= utcNow
            ? dto with { Status = ReservationStatus.Expired }
            : dto;

    private static IQueryable<Reservation> FilterByEffectiveStatus(IQueryable<Reservation> reservations, ReservationStatus status, DateTime now) =>
        status switch
        {
            ReservationStatus.Draft or ReservationStatus.PendingPayment =>
                reservations.Where(r => r.Status == status && r.ExpiresAt > now),
            ReservationStatus.Expired =>
                reservations.Where(r => r.Status == ReservationStatus.Expired
                    || ((r.Status == ReservationStatus.Draft || r.Status == ReservationStatus.PendingPayment) && r.ExpiresAt <= now)),
            _ => reservations.Where(r => r.Status == status),
        };

    private IQueryable<ReservationDto> Project(IQueryable<Reservation> reservations) =>
        reservations.Select(r => new ReservationDto
        {
            Id = r.Id,
            Pnr = r.Pnr,
            UserId = r.UserId,
            Status = r.Status,
            Source = r.Source,
            Trip = new ReservationTripDto(
                r.TripId,
                new TripCompanyDto(r.Trip!.CompanyId, r.Trip.Company!.Slug, r.Trip.Company.Name),
                new TripStopDto(r.Trip.Route!.OriginStation!.City, r.Trip.Route.OriginStation.Name),
                new TripStopDto(r.Trip.Route.DestinationStation!.City, r.Trip.Route.DestinationStation.Name),
                r.Trip.DepartureAt,
                r.Trip.ArrivalAt),
            Items = r.Items
                .OrderBy(i => i.TripSeat!.Seat!.Number)
                .Select(i => new ReservationItemDto(
                    i.Id,
                    i.TripSeatId,
                    i.TripSeat!.Seat!.Number,
                    i.TripSeat.Seat.IsWindow,
                    i.TripSeat.Seat.IsSingle,
                    i.Price,
                    i.Passenger == null ? null : new ReservationPassengerDto(i.Passenger.FirstName, i.Passenger.LastName, i.Passenger.Gender),
                    i.TicketNumber))
                .ToList(),
            TotalAmount = r.TotalAmount,
            Currency = r.Currency,
            ExpiresAt = r.ExpiresAt,
            CreatedAt = r.CreatedAt,
            ConfirmedAt = r.ConfirmedAt,
            CancelledAt = r.CancelledAt,
            // Correlated subquery: it is part of the same SQL command, not a separate query per reservation.
            RefundedAmount = db.Payments
                .Where(p => p.ReservationId == r.Id && p.Status == PaymentStatus.Refunded)
                .Sum(p => (decimal?)p.RefundedAmount) ?? 0m,
            ContactEmail = r.ContactEmail,
            ContactPhone = r.ContactPhone,
        });
}
