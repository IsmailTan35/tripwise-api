using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using TripWise.Application.Common.Security;
using TripWise.Application.Common.Time;
using TripWise.Domain.Trips;
using TripWise.Infrastructure.Identity;
using TripWise.Infrastructure.Persistence;
using TripWise.Infrastructure.Persistence.Seed;
using TripWise.IntegrationTests.Infrastructure;

namespace TripWise.IntegrationTests.Persistence;

[Collection(IntegrationTestGroup.Name)]
public sealed class MigrationAndSeedTests(TripWiseApiFactory factory)
{
    private const int Days = 2;
    private static readonly DateTimeOffset Now = new(2026, 12, 26, 9, 0, 0, TimeSpan.Zero);

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Migrations_apply_to_an_empty_database_and_match_the_model()
    {
        await using var fresh = new FreshDatabase(factory, Days, Now);
        await using var scope = fresh.NewScope();
        var db = scope.ServiceProvider.GetRequiredService<TripWiseDbContext>();

        Assert.False(await db.Database.CanConnectAsync(Ct));

        await db.Database.MigrateAsync(Ct);

        Assert.Empty(await db.Database.GetPendingMigrationsAsync(Ct));
        Assert.Contains(await db.Database.GetAppliedMigrationsAsync(Ct), id => id.EndsWith("_InitialCreate", StringComparison.Ordinal));

        // No difference between the model and the last migration: if someone changes an entity and forgets to add a migration, this breaks.
        Assert.False(db.Database.HasPendingModelChanges());

        // Were the SQL Server-specific parts of the schema really created?
        var embeddingType = await db.Database
            .SqlQuery<string>($"SELECT TYPE_NAME(user_type_id) AS Value FROM sys.columns WHERE object_id = OBJECT_ID('KnowledgeChunks') AND name = 'Embedding'")
            .SingleAsync(Ct);
        var rowVersionColumns = await db.Database
            .SqlQuery<string>($"SELECT OBJECT_NAME(object_id) AS Value FROM sys.columns WHERE TYPE_NAME(system_type_id) = 'timestamp' ORDER BY 1")
            .ToListAsync(Ct);

        Assert.Equal("vector", embeddingType);
        Assert.Equal(["Buses", "Companies", "Reservations", "Routes", "Trips", "TripSeats"], rowVersionColumns);
    }

    [Fact]
    public async Task Seed_creates_the_sample_universe_and_is_idempotent()
    {
        await using var fresh = new FreshDatabase(factory, Days, Now);

        var first = await InitializeAndCountAsync(fresh);

        Assert.Equal(3, first.Companies);
        Assert.Equal(9, first.Stations);
        Assert.Equal(8, first.Cities);
        Assert.Equal(SeedCatalog.Amenities.Length, first.Amenities);
        Assert.Equal(SeedCatalog.Buses.Length, first.Buses);
        Assert.Equal(ExpectedSeatCount(), first.Seats);
        Assert.Equal(SeedCatalog.Routes.Length * 2, first.Routes);
        Assert.Equal(SeedCatalog.Schedule.Length * Days, first.Trips);
        Assert.Equal(ExpectedTripSeatsPerDay() * Days, first.TripSeats);
        Assert.Equal(3, first.Users);
        Assert.Equal(3, first.Roles);
        Assert.Equal(3, first.UserRoles);
        Assert.True(first.BusAmenities > 0);

        // The application was restarted: a second run on the same day adds nothing.
        var second = await InitializeAndCountAsync(fresh);

        Assert.Equal(first, second);
    }

    [Fact]
    public async Task Seed_on_the_next_day_adds_only_the_new_day()
    {
        await using var fresh = new FreshDatabase(factory, Days, Now);
        var first = await InitializeAndCountAsync(fresh);

        fresh.Clock.Advance(TimeSpan.FromDays(1));
        var nextDay = await InitializeAndCountAsync(fresh);

        Assert.Equal(first.Trips + SeedCatalog.Schedule.Length, nextDay.Trips);
        Assert.Equal(first.TripSeats + ExpectedTripSeatsPerDay(), nextDay.TripSeats);
        Assert.Equal(first with { Trips = nextDay.Trips, TripSeats = nextDay.TripSeats }, nextDay);
    }

    [Fact]
    public async Task Seeded_users_have_roles_hashed_passwords_and_company_scope()
    {
        await using var fresh = new FreshDatabase(factory, Days, Now);
        await InitializeAndCountAsync(fresh);

        await using var scope = fresh.NewScope();
        var users = scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();
        var db = scope.ServiceProvider.GetRequiredService<TripWiseDbContext>();

        var admin = await users.FindByEmailAsync(SeedUsers.AdminEmail);
        var companyAdmin = await users.FindByEmailAsync(SeedUsers.CompanyAdminEmail);
        var passenger = await users.FindByEmailAsync(SeedUsers.PassengerEmail);

        Assert.Equal([Roles.Admin], await users.GetRolesAsync(admin!));
        Assert.Equal([Roles.CompanyAdmin], await users.GetRolesAsync(companyAdmin!));
        Assert.Equal([Roles.Passenger], await users.GetRolesAsync(passenger!));

        Assert.True(await users.CheckPasswordAsync(admin!, factory.SeedUserPassword));
        Assert.DoesNotContain(factory.SeedUserPassword, admin!.PasswordHash!, StringComparison.Ordinal);

        var poyraz = await db.Companies.SingleAsync(c => c.Slug == SeedUsers.CompanyAdminCompanySlug, Ct);
        Assert.Equal(poyraz.Id, companyAdmin!.CompanyId);
        Assert.Null(passenger!.CompanyId);
    }

    [Fact]
    public async Task Every_seeded_day_has_an_izmir_ankara_evening_trip_under_500_tl()
    {
        await using var fresh = new FreshDatabase(factory, seedDays: 7, Now);
        await InitializeAndCountAsync(fresh);

        await using var scope = fresh.NewScope();
        var db = scope.ServiceProvider.GetRequiredService<TripWiseDbContext>();
        var today = TurkeyTime.Today(fresh.Clock);

        for (var offset = 0; offset < 7; offset++)
        {
            var date = today.AddDays(offset);
            var eveningStart = TurkeyTime.ToUtc(date, new TimeOnly(18, 0));
            var (_, dayEnd) = TurkeyTime.DayRangeUtc(date);

            var cheapEveningTrips = await db.Trips
                .Where(t => t.Route!.OriginStation!.City == "izmir" && t.Route.DestinationStation!.City == "ankara")
                .Where(t => t.DepartureAt >= eveningStart && t.DepartureAt < dayEnd)
                .Where(t => t.BasePrice < 500 && t.Status == TripStatus.Scheduled)
                .CountAsync(Ct);

            Assert.True(cheapEveningTrips >= 1, $"{date}: 500 TL altı akşam İzmir-Ankara seferi yok.");
        }
    }

    private static int ExpectedSeatCount() =>
        SeedCatalog.Buses.Sum(SeatsOf);

    private static int ExpectedTripSeatsPerDay() =>
        SeedCatalog.Schedule.Sum(entry => SeatsOf(SeedCatalog.Buses.Single(bus => bus.Plate == entry.Plate)));

    private static int SeatsOf(BusSeed bus) =>
        bus.Rows * (bus.Layout == TripWise.Domain.Companies.BusLayout.TwoPlusOne ? 3 : 4);

    /// <summary>Runs the same step as at startup (migration + seed) and returns the table counts.</summary>
    private static async Task<Counts> InitializeAndCountAsync(FreshDatabase fresh)
    {
        await using var scope = fresh.NewScope();
        await scope.ServiceProvider.GetRequiredService<DatabaseInitializer>().InitializeAsync(Ct);

        var db = scope.ServiceProvider.GetRequiredService<TripWiseDbContext>();

        return new Counts(
            Companies: await db.Companies.CountAsync(Ct),
            Stations: await db.Stations.CountAsync(Ct),
            Cities: await db.Stations.Select(s => s.City).Distinct().CountAsync(Ct),
            Amenities: await db.Amenities.CountAsync(Ct),
            Buses: await db.Buses.CountAsync(Ct),
            BusAmenities: await db.Database.SqlQuery<int>($"SELECT COUNT(*) AS Value FROM BusAmenities").SingleAsync(Ct),
            Seats: await db.Seats.CountAsync(Ct),
            Routes: await db.Routes.CountAsync(Ct),
            RouteStops: await db.RouteStops.CountAsync(Ct),
            Trips: await db.Trips.CountAsync(Ct),
            TripSeats: await db.TripSeats.CountAsync(Ct),
            Users: await db.Users.CountAsync(Ct),
            Roles: await db.Roles.CountAsync(Ct),
            UserRoles: await db.UserRoles.CountAsync(Ct));
    }

    // record: two Counts are equal if all their fields are equal; "first run = second run" is tested in a single line.
    private sealed record Counts(
        int Companies,
        int Stations,
        int Cities,
        int Amenities,
        int Buses,
        int BusAmenities,
        int Seats,
        int Routes,
        int RouteStops,
        int Trips,
        int TripSeats,
        int Users,
        int Roles,
        int UserRoles);
}
