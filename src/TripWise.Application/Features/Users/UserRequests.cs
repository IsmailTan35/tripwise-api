using TripWise.Application.Common.Paging;

namespace TripWise.Application.Features.Users;

/// <summary><c>GET /api/admin/users</c> sorgu parametreleri.</summary>
public sealed class UserListQuery : PageRequest
{
    /// <summary>E-posta ya da ad soyad içinde geçen metin.</summary>
    public string? Search { get; set; }

    /// <summary>Yalnızca bu roldeki kullanıcılar (<c>Passenger</c>, <c>CompanyAdmin</c>, <c>Admin</c>).</summary>
    public string? Role { get; set; }

    /// <summary>Yalnızca bu firmaya bağlı kullanıcılar.</summary>
    public Guid? CompanyId { get; set; }

    /// <summary>true: yalnızca devre dışı hesaplar; false: yalnızca etkin hesaplar; boş: hepsi.</summary>
    public bool? IsDisabled { get; set; }
}

/// <summary><c>PUT /api/admin/users/{id}/roles</c> gövdesi: kullanıcının rolleri bu listeyle <b>değiştirilir</b>.</summary>
public sealed record SetUserRolesRequest(IReadOnlyList<string>? Roles);

/// <summary><c>PUT /api/admin/users/{id}/company</c> gövdesi.</summary>
public sealed record AssignCompanyRequest(Guid? CompanyId);
