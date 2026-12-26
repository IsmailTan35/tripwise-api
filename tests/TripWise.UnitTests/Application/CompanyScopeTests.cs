using TripWise.Application.Common.Security;
using TripWise.Application.Features.Companies;
using TripWise.Application.Features.Reports;

namespace TripWise.UnitTests.Application;

/// <summary>Firma kapsamı: Admin her firmayı, CompanyAdmin yalnızca belirtecindeki firmayı görür.</summary>
public sealed class CompanyScopeTests
{
    private static readonly Guid Own = Guid.NewGuid();
    private static readonly Guid Other = Guid.NewGuid();

    [Fact]
    public void Admin_list_scope_is_whatever_was_requested()
    {
        var admin = new FakeUser(Roles.Admin, companyId: null);

        Assert.Null(CompanyAccess.ListScope(admin, null).Value);
        Assert.Equal(Other, CompanyAccess.ListScope(admin, Other).Value);
    }

    [Fact]
    public void Company_admin_list_scope_is_pinned_to_own_company()
    {
        var user = new FakeUser(Roles.CompanyAdmin, Own);

        Assert.Equal(Own, CompanyAccess.ListScope(user, null).Value);
        Assert.Equal(Own, CompanyAccess.ListScope(user, Own).Value);
        Assert.Equal("company.forbidden", CompanyAccess.ListScope(user, Other).Error!.Code);
    }

    [Fact]
    public void Company_admin_without_company_claim_is_forbidden()
    {
        var user = new FakeUser(Roles.CompanyAdmin, companyId: null);

        Assert.True(CompanyAccess.ListScope(user, null).IsFailure);
        Assert.NotNull(CompanyAccess.Check(user, Own));
    }

    [Fact]
    public async Task Report_service_passes_own_company_to_the_reader_for_company_admin()
    {
        var reader = new RecordingReader();
        var service = new RouteOccupancyReportService(reader, new FakeUser(Roles.CompanyAdmin, Own));
        var query = new RouteOccupancyQuery { From = new DateOnly(2026, 12, 27), To = new DateOnly(2026, 12, 28) };

        var result = await service.GetAsync(query, CancellationToken.None);

        Assert.True(result.IsSuccess);
        Assert.Equal(Own, reader.CompanyId);

        // Günler Türkiye saatiyle: 27 Aralık 00:00 (+03) = 26 Aralık 21:00 UTC; bitiş günü dahil.
        Assert.Equal(new DateTime(2026, 12, 26, 21, 0, 0, DateTimeKind.Utc), reader.FromUtc);
        Assert.Equal(new DateTime(2026, 12, 28, 21, 0, 0, DateTimeKind.Utc), reader.ToUtc);
    }

    [Fact]
    public async Task Report_service_rejects_company_admin_asking_for_another_company_without_querying()
    {
        var reader = new RecordingReader();
        var service = new RouteOccupancyReportService(reader, new FakeUser(Roles.CompanyAdmin, Own));

        var result = await service.GetAsync(
            new RouteOccupancyQuery { From = new DateOnly(2026, 12, 27), To = new DateOnly(2026, 12, 27), CompanyId = Other },
            CancellationToken.None);

        Assert.Equal("report.forbidden_company", result.Error!.Code);
        Assert.False(reader.WasCalled);
    }

    [Fact]
    public async Task Report_service_lets_admin_see_all_or_filter()
    {
        var reader = new RecordingReader();
        var service = new RouteOccupancyReportService(reader, new FakeUser(Roles.Admin, companyId: null));
        var query = new RouteOccupancyQuery { From = new DateOnly(2026, 12, 27), To = new DateOnly(2026, 12, 27) };

        await service.GetAsync(query, CancellationToken.None);
        Assert.Null(reader.CompanyId);

        query.CompanyId = Other;
        await service.GetAsync(query, CancellationToken.None);
        Assert.Equal(Other, reader.CompanyId);
    }

    // Arayüzün elle yazılmış sahte uygulaması: ICurrentUser Application'da tanımlı olduğu için test,
    // HTTP ya da JWT olmadan istediği kullanıcıyı verebilir.
    private sealed class FakeUser(string role, Guid? companyId) : ICurrentUser
    {
        public bool IsAuthenticated => true;

        public Guid? UserId { get; } = Guid.NewGuid();

        public string? Email => "test@test.local";

        public IReadOnlyCollection<string> Roles => [role];

        public Guid? CompanyId => companyId;

        public bool IsInRole(string roleName) => roleName == role;

        public bool CanManageCompany(Guid id) =>
            role == TripWise.Application.Common.Security.Roles.Admin
            || (role == TripWise.Application.Common.Security.Roles.CompanyAdmin && companyId == id);

        public Guid RequireUserId() => UserId!.Value;
    }

    private sealed class RecordingReader : IRouteOccupancyReportReader
    {
        public bool WasCalled { get; private set; }

        public DateTime FromUtc { get; private set; }

        public DateTime ToUtc { get; private set; }

        public Guid? CompanyId { get; private set; }

        public Task<IReadOnlyList<RouteOccupancyRow>> ReadAsync(DateTime fromUtc, DateTime toUtc, Guid? companyId, CancellationToken cancellationToken)
        {
            WasCalled = true;
            FromUtc = fromUtc;
            ToUtc = toUtc;
            CompanyId = companyId;
            return Task.FromResult<IReadOnlyList<RouteOccupancyRow>>([]);
        }
    }
}
