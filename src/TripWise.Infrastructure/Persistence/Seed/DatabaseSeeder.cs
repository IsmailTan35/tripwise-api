using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using TripWise.Application.Common.Security;
using TripWise.Application.Common.Time;
using TripWise.Domain.Companies;
using TripWise.Domain.Routes;
using TripWise.Domain.Trips;
using TripWise.Infrastructure.Identity;

namespace TripWise.Infrastructure.Persistence.Seed;

/// <summary>
/// Adds the sample data. Re-runnable (idempotent): each record is looked up by its natural key
/// (company → slug, station → city+name, bus → plate, route → company+code, trip → bus+departure) and only
/// the missing ones are added. Runs every time the stack starts; when started the next day, only the new day's trips are added.
/// </summary>
public sealed partial class DatabaseSeeder(
    TripWiseDbContext db,
    UserManager<ApplicationUser> userManager,
    RoleManager<IdentityRole<Guid>> roleManager,
    IOptions<SeedOptions> options,
    TimeProvider timeProvider,
    ILogger<DatabaseSeeder> logger)
{
    public async Task SeedAsync(CancellationToken cancellationToken = default)
    {
        var amenities = await SeedAmenitiesAsync(cancellationToken);
        var companies = await SeedCompaniesAsync(cancellationToken);
        var stations = await SeedStationsAsync(cancellationToken);
        var buses = await SeedBusesAsync(companies, amenities, cancellationToken);
        var routes = await SeedRoutesAsync(companies, stations, cancellationToken);
        var tripCount = await SeedTripsAsync(buses, routes, cancellationToken);

        await SeedRolesAsync();
        await SeedUsersAsync(companies);

        LogSeeded(logger, tripCount);
    }

    private async Task<Dictionary<string, Amenity>> SeedAmenitiesAsync(CancellationToken cancellationToken)
    {
        var existing = await db.Amenities.ToDictionaryAsync(a => a.Code, cancellationToken);

        foreach (var (code, name) in SeedCatalog.Amenities)
        {
            if (!existing.ContainsKey(code))
            {
                var amenity = new Amenity(code, name);
                db.Amenities.Add(amenity);
                existing[code] = amenity;
            }
        }

        await db.SaveChangesAsync(cancellationToken);
        return existing;
    }

    private async Task<Dictionary<string, Company>> SeedCompaniesAsync(CancellationToken cancellationToken)
    {
        var existing = await db.Companies.ToDictionaryAsync(c => c.Slug, cancellationToken);

        foreach (var seed in SeedCatalog.Companies)
        {
            if (!existing.ContainsKey(seed.Slug))
            {
                var company = new Company(seed.Name, seed.Slug, seed.SupportEmail, seed.SupportPhone);
                db.Companies.Add(company);
                existing[seed.Slug] = company;
            }
        }

        await db.SaveChangesAsync(cancellationToken);
        return existing;
    }

    /// <returns>Station code → station.</returns>
    private async Task<Dictionary<string, Station>> SeedStationsAsync(CancellationToken cancellationToken)
    {
        var existing = await db.Stations.ToListAsync(cancellationToken);
        var byCode = new Dictionary<string, Station>();

        foreach (var seed in SeedCatalog.Stations)
        {
            var station = existing.FirstOrDefault(s => s.City == seed.City && s.Name == seed.Name);

            if (station is null)
            {
                station = new Station(seed.City, seed.Name);
                db.Stations.Add(station);
            }

            byCode[seed.Code] = station;
        }

        await db.SaveChangesAsync(cancellationToken);
        return byCode;
    }

    /// <returns>Plate → bus (with its seats).</returns>
    private async Task<Dictionary<string, Bus>> SeedBusesAsync(
        Dictionary<string, Company> companies,
        Dictionary<string, Amenity> amenities,
        CancellationToken cancellationToken)
    {
        // Include: loads the seats together with the bus in a single query (needed when generating trips).
        var existing = await db.Buses.Include(b => b.Seats).ToDictionaryAsync(b => b.PlateNumber, cancellationToken);

        foreach (var seed in SeedCatalog.Buses)
        {
            if (existing.ContainsKey(seed.Plate))
            {
                continue;
            }

            var bus = Bus.Create(companies[seed.CompanySlug].Id, seed.Plate, seed.Model, seed.Layout, seed.Rows);

            foreach (var code in seed.Amenities)
            {
                bus.AddAmenity(amenities[code]);
            }

            db.Buses.Add(bus);
            existing[seed.Plate] = bus;
        }

        await db.SaveChangesAsync(cancellationToken);
        return existing;
    }

    /// <returns>(company slug, route code) → route.</returns>
    private async Task<Dictionary<(string Company, string Code), Route>> SeedRoutesAsync(
        Dictionary<string, Company> companies,
        Dictionary<string, Station> stations,
        CancellationToken cancellationToken)
    {
        var slugByCompanyId = companies.Values.ToDictionary(c => c.Id, c => c.Slug);
        var existing = (await db.Routes.ToListAsync(cancellationToken))
            .Where(r => slugByCompanyId.ContainsKey(r.CompanyId))
            .ToDictionary(r => (slugByCompanyId[r.CompanyId], r.Code));

        // Each definition produces two routes: outbound and return.
        foreach (var seed in SeedCatalog.Routes.SelectMany(r => new[] { r, r.Reverse() }))
        {
            if (existing.ContainsKey((seed.CompanySlug, seed.Code)))
            {
                continue;
            }

            var origin = stations[seed.Stops[0].StationCode];
            var destination = stations[seed.Stops[^1].StationCode];

            var route = Route.Create(
                companies[seed.CompanySlug].Id,
                seed.Code,
                $"{origin.City} - {destination.City}",
                seed.DistanceKm,
                [.. seed.Stops.Select(s => (stations[s.StationCode].Id, s.Minutes))]);

            db.Routes.Add(route);
            existing[(seed.CompanySlug, seed.Code)] = route;
        }

        await db.SaveChangesAsync(cancellationToken);
        return existing;
    }

    private async Task<int> SeedTripsAsync(
        Dictionary<string, Bus> buses,
        Dictionary<(string Company, string Code), Route> routes,
        CancellationToken cancellationToken)
    {
        var today = TurkeyTime.Today(timeProvider);
        var windowStart = TurkeyTime.ToUtc(today, TimeOnly.MinValue);

        // Natural key of the existing trips: (bus, departure). Thanks to this set a second run produces no duplicates.
        var existingKeys = (await db.Trips
                .Where(t => t.DepartureAt >= windowStart)
                .Select(t => new { t.BusId, t.DepartureAt })
                .ToListAsync(cancellationToken))
            .Select(t => (t.BusId, t.DepartureAt))
            .ToHashSet();

        var added = 0;

        for (var offset = 0; offset < options.Value.Days; offset++)
        {
            var date = today.AddDays(offset);

            foreach (var schedule in SeedCatalog.Schedule)
            {
                var bus = buses[schedule.Plate];
                var route = routes[(schedule.CompanySlug, schedule.RouteCode)];
                var departure = TurkeyTime.ToUtc(date, schedule.DepartureLocal);

                if (!existingKeys.Add((bus.Id, departure)))
                {
                    continue;
                }

                var price = PriceFor(schedule, date);
                db.Trips.Add(Trip.Schedule(route, bus, departure, departure.AddMinutes(route.DurationMinutes), price, schedule.SingleSeatSurcharge));
                added++;
            }

            // Save day by day: small batches instead of one huge transaction; the number of tracked objects in memory stays bounded.
            await db.SaveChangesAsync(cancellationToken);
            DetachTrips();
        }

        return added;
    }

    /// <summary>
    /// The price is the timetable's base price varied by day: 8% more expensive on Friday and Sunday, plus a ±5% variation.
    /// The variation is not random; it is derived from the hash of the (trip, date) key: the same trip on the same day always gets the same price.
    /// </summary>
    internal static decimal PriceFor(ScheduleSeed schedule, DateOnly date)
    {
        var key = string.Create(CultureInfo.InvariantCulture, $"{schedule.CompanySlug}|{schedule.RouteCode}|{schedule.DepartureLocal:HHmm}|{date:yyyyMMdd}");
        var hash = SHA256.HashData(Encoding.UTF8.GetBytes(key));

        // First byte 0..255 → -0.05..+0.05
        var jitter = ((hash[0] / 255m) - 0.5m) * 0.10m;
        var weekend = date.DayOfWeek is DayOfWeek.Friday or DayOfWeek.Sunday ? 1.08m : 1.00m;
        var price = schedule.BasePrice * weekend * (1 + jitter);

        // Round down to a multiple of 5 TL: prices look tidy and the upper limit is not exceeded.
        return Math.Floor(price / 5m) * 5m;
    }

    private void DetachTrips()
    {
        // Stop tracking the saved trips and their seats; buses and routes keep being tracked.
        foreach (var entry in db.ChangeTracker.Entries().Where(e => e.Entity is Trip or TripSeat).ToList())
        {
            entry.State = EntityState.Detached;
        }
    }

    private async Task SeedRolesAsync()
    {
        foreach (var role in Roles.All)
        {
            if (!await roleManager.RoleExistsAsync(role))
            {
                EnsureSucceeded(await roleManager.CreateAsync(new IdentityRole<Guid>(role)), $"rol {role}");
            }
        }
    }

    private async Task SeedUsersAsync(Dictionary<string, Company> companies)
    {
        var seed = options.Value;

        await EnsureUserAsync(SeedUsers.AdminEmail, "Sistem Yöneticisi", Roles.Admin, seed.AdminPassword, companyId: null);
        await EnsureUserAsync(
            SeedUsers.CompanyAdminEmail,
            "Poyraz Firma Yöneticisi",
            Roles.CompanyAdmin,
            seed.CompanyAdminPassword,
            companies[SeedUsers.CompanyAdminCompanySlug].Id);
        await EnsureUserAsync(SeedUsers.PassengerEmail, "Deneme Yolcu", Roles.Passenger, seed.PassengerPassword, companyId: null);
    }

    private async Task EnsureUserAsync(string email, string fullName, string role, string? password, Guid? companyId)
    {
        if (await userManager.FindByEmailAsync(email) is not null)
        {
            return;
        }

        if (string.IsNullOrWhiteSpace(password))
        {
            LogUserSkipped(logger, email);
            return;
        }

        var user = new ApplicationUser
        {
            Id = Guid.CreateVersion7(),
            UserName = email,
            Email = email,
            EmailConfirmed = true,
            FullName = fullName,
            CompanyId = companyId,
        };

        // CreateAsync stores the password hashed; the plain password is not written to the database.
        EnsureSucceeded(await userManager.CreateAsync(user, password), $"kullanıcı {email}");
        EnsureSucceeded(await userManager.AddToRoleAsync(user, role), $"rol ataması {email}");
    }

    private static void EnsureSucceeded(IdentityResult result, string subject)
    {
        if (!result.Succeeded)
        {
            var errors = string.Join("; ", result.Errors.Select(e => e.Description));
            throw new InvalidOperationException($"Seed başarısız ({subject}): {errors}");
        }
    }

    [LoggerMessage(Level = LogLevel.Information, Message = "Seed tamamlandı; {TripCount} yeni sefer eklendi.")]
    private static partial void LogSeeded(ILogger logger, int tripCount);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Seed kullanıcısı {Email} için parola ayarlanmamış; kullanıcı oluşturulmadı.")]
    private static partial void LogUserSkipped(ILogger logger, string email);
}
