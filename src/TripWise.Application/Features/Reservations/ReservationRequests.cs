using TripWise.Application.Common.Paging;
using TripWise.Domain.Reservations;

namespace TripWise.Application.Features.Reservations;

/// <summary><c>POST /api/reservations</c> gövdesi.</summary>
public sealed record CreateReservationRequest(Guid TripId, IReadOnlyList<int>? SeatNumbers);

/// <summary>
/// Taslak rezervasyon komutu. HTTP'den bağımsızdır: kullanıcı kimliği ve kaynak açıkça verilir; hem
/// <c>ReservationsController</c> hem de asistanın <c>create_reservation_draft</c> aracı bunu kullanır.
/// </summary>
public sealed record CreateReservationDraftCommand(
    Guid UserId,
    Guid TripId,
    IReadOnlyList<int> SeatNumbers,
    ReservationSource Source);

/// <summary>Bir koltukta oturacak yolcu.</summary>
public sealed record PassengerInput(
    int SeatNumber,
    string? FirstName,
    string? LastName,
    Gender Gender = Gender.Unspecified,
    string? IdentityNumber = null,
    DateOnly? BirthDate = null);

/// <summary><c>POST /api/reservations/{id}/confirm</c> gövdesi: her koltuk için bir yolcu.</summary>
public sealed record ConfirmReservationRequest(
    IReadOnlyList<PassengerInput>? Passengers,
    string? ContactEmail = null,
    string? ContactPhone = null);

public sealed record CancelReservationRequest(string? Reason = null);

/// <summary>Kullanıcının kendi rezervasyonları.</summary>
public class ReservationListQuery : PageRequest
{
    /// <summary>Etkin duruma göre süzgeç (süresi geçmiş taslak <c>Expired</c> sayılır).</summary>
    public ReservationStatus? Status { get; set; }
}

/// <summary>Yönetim listesi: firma kapsamı <c>CompanyScope</c> ile uygulanır.</summary>
public sealed class AdminReservationListQuery : ReservationListQuery
{
    public Guid? CompanyId { get; set; }

    public Guid? TripId { get; set; }
}
