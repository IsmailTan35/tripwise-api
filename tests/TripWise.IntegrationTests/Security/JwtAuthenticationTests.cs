using System.Net;
using System.Net.Http.Headers;
using TripWise.Application.Common.Security;
using TripWise.IntegrationTests.Infrastructure;

namespace TripWise.IntegrationTests.Security;

/// <summary>JWT doğrulaması, politikalar ve ICurrentUser; test derlemesindeki yoklama uç noktaları üzerinden.</summary>
[Collection(IntegrationTestGroup.Name)]
public sealed class JwtAuthenticationTests(TripWiseApiFactory factory)
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Protected_endpoint_without_token_returns_401_problem_details()
    {
        var response = await factory.CreateAnonymousClient().GetAsync("/_probe/whoami", Ct);

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        await response.ReadProblemAsync();
    }

    [Fact]
    public async Task Valid_token_populates_current_user()
    {
        var userId = Guid.NewGuid();
        var companyId = Guid.NewGuid();

        var response = await factory.CreateClientAs(Roles.CompanyAdmin, userId, companyId).GetAsync("/_probe/whoami", Ct);
        var body = await response.ReadJsonAsync();

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal(userId, body.GetProperty("userId").GetGuid());
        Assert.Equal(companyId, body.GetProperty("companyId").GetGuid());
        Assert.Equal(Roles.CompanyAdmin, body.GetProperty("roles")[0].GetString());
    }

    [Fact]
    public async Task Admin_policy_rejects_passenger_with_403_and_accepts_admin()
    {
        var asPassenger = await factory.CreateClientAs(Roles.Passenger).GetAsync("/_probe/admin", Ct);
        var asAdmin = await factory.CreateClientAs(Roles.Admin).GetAsync("/_probe/admin", Ct);

        Assert.Equal(HttpStatusCode.Forbidden, asPassenger.StatusCode);
        await asPassenger.ReadProblemAsync();
        Assert.Equal(HttpStatusCode.NoContent, asAdmin.StatusCode);
    }

    [Fact]
    public async Task Company_admin_manages_only_own_company_while_admin_manages_any()
    {
        var ownCompany = Guid.NewGuid();
        var otherCompany = Guid.NewGuid();
        var companyAdmin = factory.CreateClientAs(Roles.CompanyAdmin, companyId: ownCompany);

        Assert.Equal(HttpStatusCode.NoContent, (await companyAdmin.GetAsync($"/_probe/companies/{ownCompany}", Ct)).StatusCode);

        var forbidden = await companyAdmin.GetAsync($"/_probe/companies/{otherCompany}", Ct);
        Assert.Equal(HttpStatusCode.Forbidden, forbidden.StatusCode);
        Assert.Equal("company.forbidden", (await forbidden.ReadProblemAsync()).GetProperty("code").GetString());

        Assert.Equal(HttpStatusCode.NoContent, (await factory.CreateClientAs(Roles.Admin).GetAsync($"/_probe/companies/{otherCompany}", Ct)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await factory.CreateClientAs(Roles.Passenger).GetAsync($"/_probe/companies/{ownCompany}", Ct)).StatusCode);
    }

    [Fact]
    public async Task Expired_token_is_rejected()
    {
        var token = factory.Jwt.Create(Guid.NewGuid(), [Roles.Admin], expires: DateTime.UtcNow.AddMinutes(-5));

        Assert.Equal(HttpStatusCode.Unauthorized, (await SendWithTokenAsync(token)).StatusCode);
    }

    [Fact]
    public async Task Token_signed_with_another_key_is_rejected()
    {
        var token = factory.Jwt.Create(Guid.NewGuid(), [Roles.Admin], signingKey: new string('x', 64));

        Assert.Equal(HttpStatusCode.Unauthorized, (await SendWithTokenAsync(token)).StatusCode);
    }

    [Fact]
    public async Task Token_from_another_issuer_is_rejected()
    {
        var token = factory.Jwt.Create(Guid.NewGuid(), [Roles.Admin], issuer: "someone-else");

        Assert.Equal(HttpStatusCode.Unauthorized, (await SendWithTokenAsync(token)).StatusCode);
    }

    private async Task<HttpResponseMessage> SendWithTokenAsync(string token)
    {
        var client = factory.CreateAnonymousClient();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);
        return await client.GetAsync("/_probe/admin", Ct);
    }
}
