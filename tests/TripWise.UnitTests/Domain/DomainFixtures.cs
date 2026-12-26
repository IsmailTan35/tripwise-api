using TripWise.Domain.Companies;
using TripWise.Domain.Routes;
using TripWise.Domain.Trips;

namespace TripWise.UnitTests.Domain;

/// <summary>Ready-made objects reused across the domain tests.</summary>
internal static class DomainFixtures
{
    public static readonly DateTime Now = new(2026, 12, 26, 9, 0, 0, DateTimeKind.Utc);

    public static Route Route(Guid companyId) =>
        TripWise.Domain.Routes.Route.Create(companyId, "izm-ank", "İzmir - Ankara", 590, [(Guid.NewGuid(), 0), (Guid.NewGuid(), 480)]);

    public static Trip Trip(BusLayout layout = BusLayout.TwoPlusOne, decimal basePrice = 500, decimal singleSeatSurcharge = 100)
    {
        var companyId = Guid.NewGuid();
        var bus = Bus.Create(companyId, "35 T 1", "Test", layout, 10);
        return TripWise.Domain.Trips.Trip.Schedule(Route(companyId), bus, Now.AddDays(1), Now.AddDays(1).AddHours(8), basePrice, singleSeatSurcharge);
    }
}
