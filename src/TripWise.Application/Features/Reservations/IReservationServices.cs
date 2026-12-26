using TripWise.Application.Common.Paging;
using TripWise.Application.Common.Results;

namespace TripWise.Application.Features.Reservations;

/// <summary>
/// Creates a draft reservation and holds the seats. Not tied to HTTP (does not read <c>ICurrentUser</c>): the user
/// and the source come with the command. The assistant's <c>create_reservation_draft</c> tool calls this service directly.
/// </summary>
public interface IReservationDraftService
{
    /// <summary>
    /// Errors: <c>validation.failed</c> (400), <c>trip.not_found</c> (404), <c>reservation.too_many_seats</c>,
    /// <c>reservation.trip_not_on_sale</c>, <c>reservation.seat_not_found</c> (422),
    /// <c>reservation.seats_unavailable</c>, <c>reservation.seats_busy</c> (409).
    /// </summary>
    Task<Result<ReservationDto>> CreateDraftAsync(CreateReservationDraftCommand command, CancellationToken cancellationToken);
}

/// <summary>Operations of the signed-in user on their own reservation (via <c>ICurrentUser</c>).</summary>
public interface IReservationService
{
    /// <summary>Writes the passengers to the draft and moves it to the awaiting-payment state. The hold is not extended.</summary>
    Task<Result<ReservationDto>> ConfirmAsync(Guid reservationId, ConfirmReservationRequest request, CancellationToken cancellationToken);

    /// <summary>Cancels; for a confirmed reservation refunds according to the company's rule.</summary>
    Task<Result<ReservationCancellationDto>> CancelAsync(Guid reservationId, CancelReservationRequest? request, CancellationToken cancellationToken);

    /// <summary>Computes how much would be refunded if the confirmed reservation were cancelled now; changes nothing.</summary>
    Task<Result<RefundQuoteDto>> GetCancellationQuoteAsync(Guid reservationId, CancellationToken cancellationToken);
}

public interface IReservationQueryService
{
    /// <summary>The signed-in user's reservations, newest first. The assistant's <c>get_my_reservations</c> tool calls this too.</summary>
    Task<PagedResult<ReservationDto>> ListMineAsync(ReservationListQuery query, CancellationToken cancellationToken);

    /// <summary>The reservations of a specific user (for calls independent of HTTP).</summary>
    Task<PagedResult<ReservationDto>> ListForUserAsync(Guid userId, ReservationListQuery query, CancellationToken cancellationToken);

    /// <summary>Visible to its owner, the administrator of that trip's company, or an Admin; <c>reservation.not_found</c> for everyone else.</summary>
    Task<Result<ReservationDto>> GetByIdAsync(Guid reservationId, CancellationToken cancellationToken);

    /// <summary>A company administrator lists the reservations of their own company, an Admin those of all companies.</summary>
    Task<Result<PagedResult<ReservationDto>>> ListForCompanyAsync(AdminReservationListQuery query, CancellationToken cancellationToken);
}

/// <summary>
/// Closes expired draft and awaiting-payment reservations and releases their seats. The background job
/// (another session) calls it regularly. Correctness does not depend on this job: an expired hold already counts as free in
/// read and new-hold requests (<c>TripSeat.IsAvailableAt</c>); this service only tidies up the records.
/// </summary>
public interface IReservationExpirationService
{
    /// <returns>Number of reservations closed.</returns>
    Task<int> ExpireDueAsync(int batchSize, CancellationToken cancellationToken);
}
