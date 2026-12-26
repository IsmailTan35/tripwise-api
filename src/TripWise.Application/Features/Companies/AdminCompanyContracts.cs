using TripWise.Application.Common.Paging;

namespace TripWise.Application.Features.Companies;

/// <summary>A company on the admin screen: the public fields + contact details and status.</summary>
/// <param name="RowVersion">Concurrency stamp (base64 in JSON); sent back unchanged on update.</param>
public sealed record AdminCompanyDto(
    Guid Id,
    string Slug,
    string Name,
    string? SupportEmail,
    string? SupportPhone,
    bool IsActive,
    DateTime CreatedAt,
    byte[] RowVersion);

/// <summary>Query parameters of <c>GET /api/admin/companies</c>.</summary>
public sealed class AdminCompanyListQuery : PageRequest
{
    /// <summary>Text contained in the name or the short name.</summary>
    public string? Search { get; set; }
}

/// <summary>Body of <c>POST /api/admin/companies</c>.</summary>
public sealed class CreateCompanyRequest
{
    public string? Name { get; set; }

    /// <summary>Lowercase letters, digits and hyphens: <c>ege-yildizi</c>. Cannot be changed later (search and assistant contract).</summary>
    public string? Slug { get; set; }

    public string? SupportEmail { get; set; }

    public string? SupportPhone { get; set; }
}

/// <summary>Body of <c>PUT /api/admin/companies/{id}</c>. All fields are sent (PUT = full update).</summary>
public sealed class UpdateCompanyRequest
{
    public string? Name { get; set; }

    public string? SupportEmail { get; set; }

    public string? SupportPhone { get; set; }

    /// <summary>Only an Admin can change it.</summary>
    public bool IsActive { get; set; } = true;

    /// <summary>
    /// The <c>rowVersion</c> (base64) received when the record was read. Required; returns 409 if the record changed after that read.
    /// </summary>
    public byte[]? RowVersion { get; set; }
}
