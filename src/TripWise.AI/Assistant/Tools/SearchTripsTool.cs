using System.Globalization;
using System.Text.Json.Nodes;
using FluentValidation;
using Microsoft.Extensions.Options;
using TripWise.AI.Assistant.Text;
using TripWise.Application.Common.Time;
using TripWise.Application.Features.Trips;

namespace TripWise.AI.Assistant.Tools;

/// <summary>
/// <c>search_trips</c>: searches trips. It does not call our own API over HTTP; it directly uses the same application
/// service (<see cref="ITripSearchService"/>) as <c>GET /api/trips/search</c>. Read-only.
/// </summary>
internal sealed class SearchTripsTool(
    ITripSearchService trips,
    IValidator<TripSearchQuery> validator,
    CatalogLookup catalog,
    TimeProvider timeProvider,
    IOptions<AssistantOptions> options) : AssistantTool
{
    public const string ToolName = "search_trips";

    public override string Name => ToolName;

    public override string Description =>
        "Satışa açık otobüs seferlerini arar. Sonuçlar kalkış saatine göre sıralıdır; her sefer için fiyat, boş koltuk, " +
        "boş cam kenarı ve boş tekli koltuk sayısı döner. Kalkış şehri, varış şehri ve tarih belli değilse çağırma.";

    protected override string SchemaJson =>
        """
        {
          "type": "object",
          "properties": {
            "origin_city": { "type": "string", "description": "Kalkış şehri, Türkçe yazımıyla (ör. İzmir)" },
            "destination_city": { "type": "string", "description": "Varış şehri, Türkçe yazımıyla (ör. Ankara)" },
            "date": { "type": "string", "description": "Kalkış günü, yyyy-MM-dd (Europe/Istanbul)" },
            "time_window": {
              "type": "string",
              "enum": ["night", "morning", "afternoon", "evening"],
              "description": "İsteğe bağlı. Kalkış saati dilimi: night 00:00-05:59, morning 06:00-11:59, afternoon 12:00-17:59, evening 18:00-23:59. Kullanıcı söylemediyse gönderme."
            },
            "max_price": { "type": "number", "description": "İsteğe bağlı. TL cinsinden en yüksek fiyat (sınır dahil). Kullanıcı söylemediyse gönderme." },
            "company": {
              "type": "string",
              "enum": ["poyraz", "ege-yildizi", "bozkir"],
              "description": "İsteğe bağlı. Firma: poyraz (Poyraz Turizm), ege-yildizi (Ege Yıldızı), bozkir (Bozkır Ekspres). Kullanıcı söylemediyse gönderme."
            }
          },
          "required": ["origin_city", "destination_city", "date"]
        }
        """;

    public override async Task<ToolOutput> ExecuteAsync(ToolArguments arguments, CancellationToken cancellationToken)
    {
        var originText = arguments.GetString("origin_city");
        var destinationText = arguments.GetString("destination_city");
        var dateText = arguments.GetString("date");

        if (originText is null || destinationText is null || dateText is null)
        {
            return ToolOutput.Error("origin_city, destination_city ve date zorunludur. Eksik olanı kullanıcıya sor; tahmin etme.");
        }

        var today = TurkeyTime.Today(timeProvider);

        // Date: yyyy-MM-dd only. A past or out-of-horizon date yields an empty result in the service; the model must be told
        // why, otherwise it answers "sefer yok" for a date converted to the wrong year.
        if (!IsoDate.TryParse(dateText, out var date))
        {
            return ToolOutput.Error($"date yyyy-MM-dd biçiminde olmalıdır (ör. {IsoDate.ToText(today)}). Gönderilen: '{dateText}'. Bugün {IsoDate.ToText(today)}.");
        }

        if (date < today)
        {
            return ToolOutput.Error($"date geçmişte kalıyor ({dateText}). Bugün {IsoDate.ToText(today)}; ileri bir tarih gönder.");
        }

        var lastSaleDay = today.AddDays(TripSalesWindow.HorizonDays - 1);

        if (date > lastSaleDay)
        {
            return ToolOutput.Error($"Biletler en fazla {TripSalesWindow.HorizonDays} gün sonrası için satılır. En geç tarih {IsoDate.ToText(lastSaleDay)}; gönderilen {dateText}.");
        }

        if (!TryParseTimeWindow(arguments.GetString("time_window"), out var timeWindow))
        {
            return ToolOutput.Error("time_window yalnızca night, morning, afternoon ya da evening olabilir.");
        }

        if (!arguments.TryGetDecimal("max_price", out var maxPrice) || maxPrice <= 0)
        {
            return ToolOutput.Error("max_price pozitif bir sayı olmalıdır (TL), ör. 500.");
        }

        var origin = await catalog.ResolveCityAsync(originText, cancellationToken);
        var destination = await catalog.ResolveCityAsync(destinationText, cancellationToken);

        if (origin is null || destination is null)
        {
            var unknown = origin is null ? originText : destinationText;
            var cities = string.Join(", ", await catalog.GetCitiesAsync(cancellationToken));
            return ToolOutput.Error($"Bilinmeyen şehir: '{unknown}'. Sefer olan şehirler: {cities}.");
        }

        if (origin == destination)
        {
            return ToolOutput.Error("Kalkış ve varış şehri aynı olamaz.");
        }

        string? company = null;

        if (arguments.GetString("company") is { } companyText)
        {
            company = await catalog.ResolveCompanyAsync(companyText, cancellationToken);

            if (company is null)
            {
                return ToolOutput.Error($"Bilinmeyen firma: '{companyText}'. Geçerli değerler: {await catalog.DescribeCompaniesAsync(cancellationToken)}.");
            }
        }

        var query = new TripSearchQuery
        {
            Origin = origin,
            Destination = destination,
            Date = date,
            TimeWindow = timeWindow,
            MaxPrice = maxPrice,
            Company = company,
            PageSize = options.Value.MaxTripsPerSearch,
        };

        // On an HTTP request FluentValidationFilter runs this validator; since the tool does not go through HTTP it is called here.
        var validation = await validator.ValidateAsync(query, cancellationToken);

        if (!validation.IsValid)
        {
            return ToolOutput.Error(string.Join(" ", validation.Errors.Select(e => e.ErrorMessage)));
        }

        var page = await trips.SearchAsync(query, cancellationToken);
        var items = new JsonArray();

        foreach (var trip in page.Items)
        {
            items.Add(new JsonObject
            {
                ["trip_id"] = trip.Id.ToString(),
                ["company"] = trip.Company.Name,
                ["company_slug"] = trip.Company.Slug,
                ["origin_station"] = trip.Origin.StationName,
                ["destination_station"] = trip.Destination.StationName,
                ["departure"] = Local(trip.DepartureAt),
                ["arrival"] = Local(trip.ArrivalAt),
                ["duration_minutes"] = trip.DurationMinutes,
                ["price_try"] = trip.Price,
                ["available_seats"] = trip.AvailableSeats,
                ["available_window_seats"] = trip.AvailableWindowSeats,
                ["available_single_seats"] = trip.AvailableSingleSeats,
                ["bus_layout"] = trip.BusLayout,
            });
        }

        var payload = new JsonObject
        {
            ["origin_city"] = origin,
            ["destination_city"] = destination,
            ["date"] = IsoDate.ToText(date),
            ["total_count"] = page.TotalCount,
            ["trips"] = items,
        };

        if (page.TotalCount == 0)
        {
            payload["message"] = "Bu ölçütlere uyan sefer bulunamadı. Sefer uydurma; kullanıcıya bulunamadığını söyle.";
        }
        else if (page.TotalCount > page.Items.Count)
        {
            payload["message"] = $"Yalnızca ilk {page.Items.Count} sefer gösteriliyor; daraltmak için time_window ya da max_price kullan.";
        }

        var route = $"{origin} → {destination}, {IsoDate.ToText(date)}";
        return ToolOutput.Ok(payload, page.TotalCount == 0 ? $"{route}: sefer bulunamadı" : $"{route}: {page.TotalCount} sefer bulundu");
    }

    /// <summary>The English contract values and the Turkish equivalents the model may slip in are accepted.</summary>
    internal static bool TryParseTimeWindow(string? text, out TimeWindow? window)
    {
        window = text is null
            ? null
            : TurkishText.Fold(text) switch
            {
                "night" or "gece" => TimeWindow.Night,
                "morning" or "sabah" => TimeWindow.Morning,
                "afternoon" or "ogleden sonra" or "ogle" => TimeWindow.Afternoon,
                "evening" or "aksam" => TimeWindow.Evening,
                _ => (TimeWindow?)0,
            };

        return window is null || Enum.IsDefined(window.Value);
    }

    // Times are stored in UTC; they are given to the model and the user in Turkey time.
    private static string Local(DateTime utc) => TurkeyTime.ToLocal(utc).ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture);
}
