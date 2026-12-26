using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization;
using TripWise.Application.Common.Paging;
using TripWise.Application.Common.Time;
using TripWise.Application.Features.Trips;

namespace TripWise.IntegrationTests.Trips;

/// <summary>Shared helpers of the catalog tests.</summary>
internal static class CatalogTestSupport
{
    /// <summary>The same JSON settings as the API: camelCase and enums as names.</summary>
    public static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web)
    {
        Converters = { new JsonStringEnumConverter() },
    };

    /// <summary>Today's date in Türkiye (the tests run on the real clock; the seed uses the same clock).</summary>
    public static DateOnly Today => TurkeyTime.Today(TimeProvider.System);

    /// <summary>Tomorrow: none of the day's trips has departed yet, so the results do not depend on the time of day.</summary>
    public static DateOnly Tomorrow => Today.AddDays(1);

    public static string Iso(DateOnly date) => date.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture);

    public static string SearchUrl(string origin, string destination, DateOnly date, string? extra = null) =>
        $"/api/trips/search?origin={Uri.EscapeDataString(origin)}&destination={Uri.EscapeDataString(destination)}&date={Iso(date)}{(extra is null ? string.Empty : "&" + extra)}";

    public static async Task<PagedResult<TripSummaryDto>> SearchAsync(this HttpClient client, string url)
    {
        var page = await client.GetFromJsonAsync<PagedResult<TripSummaryDto>>(url, Json, TestContext.Current.CancellationToken);
        return page ?? throw new InvalidOperationException("Arama yanıtı boş.");
    }

    /// <summary>The departure as "HH:mm" in Türkiye time.</summary>
    public static string LocalTime(this TripSummaryDto trip) =>
        TurkeyTime.ToLocal(trip.DepartureAt).ToString("HH:mm", System.Globalization.CultureInfo.InvariantCulture);
}
