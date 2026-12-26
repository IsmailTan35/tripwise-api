using TripWise.Application.Common.Paging;
using TripWise.Domain.Reservations;

namespace TripWise.Application.Features.Reservations;

/// <summary>Body of <c>POST /api/reservations</c>.</summary>
public sealed record CreateReservationRequest(Guid TripId, IReadOnlyList<int>? SeatNumbers);

/// <summary>
/// The draft reservation command. Independent of HTTP: the user id and the source are given explicitly; both
/// <c>ReservationsController</c> and the assistant's <c>create_reservation_draft</c> tool use it.
/// </summary>
public sealed record CreateReservationDraftCommand(
    Guid UserId,
    Guid TripId,
    IReadOnlyList<int> SeatNumbers,
    ReservationSource Source);

/// <summary>The passenger who will sit in a seat.</summary>
public sealed record PassengerInput(
    int SeatNumber,
    string? FirstName,
    string? LastName,
    Gender Gender = Gender.Unspecified,
    string? IdentityNumber = null,
    DateOnly? BirthDate = null);

/// <summary>Body of <c>POST /api/reservations/{id}/confirm</c>: one passenger for each seat.</summary>
public sealed record ConfirmReservationRequest(
    IReadOnlyList<PassengerInput>? Passengers,
    string? ContactEmail = null,
    string? ContactPhone = null);

public sealed record CancelReservationRequest(string? Reason = null);

/// <summary>The user's own reservations.</summary>
public class ReservationListQuery : PageRequest
{
    /// <summary>Filter by effective status (an expired draft counts as <c>Expired</c>).</summary>
    public ReservationStatus? Status { get; set; }
}

/// <summary>Admin list: the company scope is enforced with <c>CompanyScope</c>.</summary>
public sealed class AdminReservationListQuery : ReservationListQuery
{
    public Guid? CompanyId { get; set; }

    public Guid? TripId { get; set; }
}
