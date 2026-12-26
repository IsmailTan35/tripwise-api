using TripWise.Application.Features.Trips;
using TripWise.Domain.Reservations;

namespace TripWise.Application.Features.Reservations;

public sealed record ReservationPassengerDto(string FirstName, string LastName, Gender Gender);

/// <summary>Rezervasyondaki tek koltuk. Yolcu taslakta, bilet numarası ödeme tamamlanana kadar boştur.</summary>
public sealed record ReservationItemDto(
    Guid Id,
    Guid TripSeatId,
    int SeatNumber,
    bool IsWindow,
    bool IsSingle,
    decimal Price,
    ReservationPassengerDto? Passenger,
    string? TicketNumber);

/// <summary>Rezervasyonun ait olduğu seferin özeti.</summary>
public sealed record ReservationTripDto(
    Guid Id,
    TripCompanyDto Company,
    TripStopDto Origin,
    TripStopDto Destination,
    DateTime DepartureAt,
    DateTime ArrivalAt);

/// <summary>Rezervasyon. Zamanlar UTC'dir.</summary>
public sealed record ReservationDto
{
    public required Guid Id { get; init; }

    public required string Pnr { get; init; }

    public required Guid UserId { get; init; }

    /// <summary>
    /// Etkin durum: süresi geçmiş ama henüz temizlenmemiş taslak ya da ödeme bekleyen rezervasyon <c>Expired</c> döner.
    /// </summary>
    public required ReservationStatus Status { get; init; }

    public required ReservationSource Source { get; init; }

    public required ReservationTripDto Trip { get; init; }

    public required IReadOnlyList<ReservationItemDto> Items { get; init; }

    public required decimal TotalAmount { get; init; }

    public required string Currency { get; init; }

    /// <summary>Koltukların tutulduğu son an; kesinleşmiş ya da kapanmış rezervasyonda boştur.</summary>
    public required DateTime? ExpiresAt { get; init; }

    public required DateTime CreatedAt { get; init; }

    public required DateTime? ConfirmedAt { get; init; }

    public required DateTime? CancelledAt { get; init; }

    /// <summary>İptalde karta iade edilen tutar (iade yoksa 0).</summary>
    public required decimal RefundedAmount { get; init; }

    public required string? ContactEmail { get; init; }

    public required string? ContactPhone { get; init; }
}

/// <summary>İptalde uygulanacak (ya da uygulanmış) kesinti ve iade.</summary>
/// <param name="HoursBeforeDeparture">Kalkışa kalan süre (saat, aşağı yuvarlanmış).</param>
/// <param name="DeductionPercent">Kesinti oranı; 100 ise iade yapılmaz.</param>
public sealed record RefundQuoteDto(
    decimal PaidAmount,
    decimal DeductionPercent,
    decimal DeductionAmount,
    decimal RefundAmount,
    int HoursBeforeDeparture,
    string Currency);

public sealed record ReservationCancellationDto(ReservationDto Reservation, RefundQuoteDto? Refund);
