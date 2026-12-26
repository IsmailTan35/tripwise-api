using TripWise.Application.Common.Security;
using TripWise.Application.Features.Users;

namespace TripWise.UnitTests.Users;

public sealed class UserValidatorsTests
{
    private readonly UserListQueryValidator _list = new();
    private readonly SetUserRolesRequestValidator _roles = new();
    private readonly AssignCompanyRequestValidator _company = new();

    [Fact]
    public void List_query_defaults_and_known_role_are_valid()
    {
        Assert.True(_list.Validate(new UserListQuery()).IsValid);
        Assert.True(_list.Validate(new UserListQuery { Role = Roles.CompanyAdmin, Search = "ayşe" }).IsValid);
    }

    [Fact]
    public void List_query_rejects_unknown_role_bad_paging_and_long_search()
    {
        var result = _list.Validate(new UserListQuery
        {
            Role = "Kaptan",
            PageSize = 0,
            Search = new string('a', UserListQueryValidator.MaxSearchLength + 1),
        });

        Assert.Equal(
            [nameof(UserListQuery.PageSize), nameof(UserListQuery.Role), nameof(UserListQuery.Search)],
            result.Errors.Select(e => e.PropertyName).Order(StringComparer.Ordinal));
    }

    [Fact]
    public void Role_set_accepts_known_roles()
    {
        Assert.True(_roles.Validate(new SetUserRolesRequest([Roles.Passenger, Roles.CompanyAdmin])).IsValid);
    }

    [Fact]
    public void Role_set_rejects_missing_empty_unknown_and_duplicate_roles()
    {
        Assert.False(_roles.Validate(new SetUserRolesRequest(null)).IsValid);
        Assert.False(_roles.Validate(new SetUserRolesRequest([])).IsValid);
        Assert.False(_roles.Validate(new SetUserRolesRequest([Roles.Admin, "Kaptan"])).IsValid);
        Assert.False(_roles.Validate(new SetUserRolesRequest([Roles.Admin, Roles.Admin])).IsValid);

        // Rol adları büyük/küçük harfe duyarlıdır; "admin" bir rol değildir.
        Assert.False(_roles.Validate(new SetUserRolesRequest(["admin"])).IsValid);
    }

    [Fact]
    public void Company_assignment_requires_a_non_empty_company_id()
    {
        Assert.True(_company.Validate(new AssignCompanyRequest(Guid.NewGuid())).IsValid);
        Assert.False(_company.Validate(new AssignCompanyRequest(null)).IsValid);
        Assert.False(_company.Validate(new AssignCompanyRequest(Guid.Empty)).IsValid);
    }
}
