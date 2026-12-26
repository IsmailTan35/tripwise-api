using System.Net;
using System.Text.Json;
using TripWise.Application.Common.Security;
using TripWise.Domain.Reservations;
using TripWise.IntegrationTests.Infrastructure;

namespace TripWise.IntegrationTests.Platform;

/// <summary>
/// Does the OpenAPI document state the real shape of the responses? The UI generates its types from this document; if the
/// document says "integer" while the API returns "Confirmed", the generated types are wrong.
/// </summary>
[Collection(IntegrationTestGroup.Name)]
public sealed class OpenApiContractTests(TripWiseApiFactory factory)
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Enums_are_documented_as_strings_with_their_names()
    {
        var schemas = await SchemasAsync();

        // None of the enum schemas defined in the document is a number.
        foreach (var name in new[] { "ReservationStatus", "ReservationSource", "PaymentStatus", "TripStatus", "TripSeatStatus", "TimeWindow", "Gender" })
        {
            var schema = schemas.GetProperty(name);

            Assert.Equal("string", schema.GetProperty("type").GetString());
            Assert.NotEmpty(schema.GetProperty("enum").EnumerateArray());
        }

        var statuses = schemas.GetProperty("ReservationStatus").GetProperty("enum").EnumerateArray().Select(v => v.GetString()).ToList();
        Assert.Equal(Enum.GetNames<ReservationStatus>(), statuses);
    }

    [Fact]
    public async Task Documented_enum_form_matches_what_the_api_actually_returns()
    {
        // The shape of the response did not change: the enum goes out by name (not as a number) and that name is one of the values listed in the document.
        var statuses = (await SchemasAsync()).GetProperty("TripStatus").GetProperty("enum").EnumerateArray().Select(v => v.GetString()).ToList();

        var search = await factory.CreateClientAs(Roles.Admin).GetAsync("/api/admin/trips?pageSize=1", Ct);
        var trip = (await search.ReadJsonAsync()).GetProperty("items")[0];

        Assert.Equal(JsonValueKind.String, trip.GetProperty("status").ValueKind);
        Assert.Contains(trip.GetProperty("status").GetString(), statuses);
    }

    [Fact]
    public async Task Problem_details_schema_documents_code_and_trace_id()
    {
        var schemas = await SchemasAsync();

        foreach (var name in new[] { "ProblemDetails", "ValidationProblemDetails" })
        {
            var properties = schemas.GetProperty(name).GetProperty("properties");

            Assert.Equal("string", properties.GetProperty("code").GetProperty("type").GetString());
            Assert.Equal("string", properties.GetProperty("traceId").GetProperty("type").GetString());

            // The standard fields are still in place.
            Assert.True(properties.TryGetProperty("title", out _));
            Assert.True(properties.TryGetProperty("status", out _));
            Assert.True(properties.TryGetProperty("detail", out _));
        }

        Assert.True(schemas.GetProperty("ValidationProblemDetails").GetProperty("properties").TryGetProperty("errors", out _));
    }

    [Fact]
    public async Task Error_responses_really_carry_the_documented_fields()
    {
        var response = await factory.CreateAnonymousClient().GetAsync($"/api/stations/{Guid.NewGuid()}", Ct);
        var problem = await response.ReadProblemAsync();

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        Assert.Equal(JsonValueKind.String, problem.GetProperty("code").ValueKind);
        Assert.Matches("^00-[0-9a-f]{32}-[0-9a-f]{16}-[0-9a-f]{2}$", problem.GetProperty("traceId").GetString());
    }

    private async Task<JsonElement> SchemasAsync()
    {
        var document = await (await factory.CreateAnonymousClient().GetAsync("/openapi/v1.json", Ct)).ReadJsonAsync();
        return document.GetProperty("components").GetProperty("schemas");
    }
}
