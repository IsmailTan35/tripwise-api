using TripWise.Application.Common.Results;
using TripWise.Application.Common.Security;

namespace TripWise.UnitTests.Auth;

public sealed class CompanyScopeTests
{
    private static readonly Guid OwnCompany = Guid.NewGuid();
    private static readonly Guid OtherCompany = Guid.NewGuid();

    private static readonly FakeCurrentUser Admin = new(Roles.Admin, null);
    private static readonly FakeCurrentUser CompanyAdmin = new(Roles.CompanyAdmin, OwnCompany);
    private static readonly FakeCurrentUser Passenger = new(Roles.Passenger, null);

    [Fact]
    public void Company_admin_may_manage_only_own_company()
    {
        Assert.True(CompanyAdmin.EnsureCanManageCompany(OwnCompany).IsSuccess);

        var denied = CompanyAdmin.EnsureCanManageCompany(OtherCompany);

        Assert.True(denied.IsFailure);
        Assert.Equal(ErrorType.Forbidden, denied.Error.Type);
        Assert.Equal("company.forbidden", denied.Error.Code);
    }

    [Fact]
    public void Admin_may_manage_any_company_and_passenger_none()
    {
        Assert.True(Admin.EnsureCanManageCompany(OtherCompany).IsSuccess);
        Assert.True(Passenger.EnsureCanManageCompany(OwnCompany).IsFailure);
    }

    [Fact]
    public void Filter_for_admin_is_whatever_was_requested()
    {
        Assert.Null(Admin.ResolveCompanyFilter().Value);
        Assert.Equal(OtherCompany, Admin.ResolveCompanyFilter(OtherCompany).Value);
    }

    [Fact]
    public void Filter_for_company_admin_is_always_own_company()
    {
        Assert.Equal(OwnCompany, CompanyAdmin.ResolveCompanyFilter().Value);
        Assert.Equal(OwnCompany, CompanyAdmin.ResolveCompanyFilter(OwnCompany).Value);
        Assert.Equal(CompanyScope.Forbidden, CompanyAdmin.ResolveCompanyFilter(OtherCompany).Error);
    }

    [Fact]
    public void Filter_is_denied_to_passengers_and_to_company_admins_without_a_company()
    {
        Assert.True(Passenger.ResolveCompanyFilter().IsFailure);
        Assert.True(new FakeCurrentUser(Roles.CompanyAdmin, null).ResolveCompanyFilter().IsFailure);
    }

    // An in-memory fake implementation of ICurrentUser: because the services depend on the interface, not on HttpContext,
    // the authorization rules can be tested without a web server.
    private sealed class FakeCurrentUser(string role, Guid? companyId) : ICurrentUser
    {
        public bool IsAuthenticated => true;

        public Guid? UserId { get; } = Guid.NewGuid();

        public string? Email => "sahte@test.local";

        public IReadOnlyCollection<string> Roles => [role];

        public Guid? CompanyId => companyId;

        public bool IsInRole(string roleName) => role == roleName;

        public bool CanManageCompany(Guid id) =>
            IsInRole(global::TripWise.Application.Common.Security.Roles.Admin)
            || (IsInRole(global::TripWise.Application.Common.Security.Roles.CompanyAdmin) && CompanyId == id);

        public Guid RequireUserId() => UserId!.Value;
    }
}
