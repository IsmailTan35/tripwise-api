using TripWise.Application.Common.Paging;

namespace TripWise.Application.Features.Companies;

/// <summary>Yönetim ekranındaki firma: herkese açık alanlar + iletişim ve durum.</summary>
/// <param name="RowVersion">Eşzamanlılık damgası (JSON'da base64); güncellemede aynen geri gönderilir.</param>
public sealed record AdminCompanyDto(
    Guid Id,
    string Slug,
    string Name,
    string? SupportEmail,
    string? SupportPhone,
    bool IsActive,
    DateTime CreatedAt,
    byte[] RowVersion);

/// <summary><c>GET /api/admin/companies</c> sorgu parametreleri.</summary>
public sealed class AdminCompanyListQuery : PageRequest
{
    /// <summary>Adda ya da kısa adda geçen metin.</summary>
    public string? Search { get; set; }
}

/// <summary><c>POST /api/admin/companies</c> gövdesi.</summary>
public sealed class CreateCompanyRequest
{
    public string? Name { get; set; }

    /// <summary>Küçük harf, rakam ve tire: <c>ege-yildizi</c>. Sonradan değiştirilemez (arama ve asistan sözleşmesi).</summary>
    public string? Slug { get; set; }

    public string? SupportEmail { get; set; }

    public string? SupportPhone { get; set; }
}

/// <summary><c>PUT /api/admin/companies/{id}</c> gövdesi. Tüm alanlar gönderilir (PUT = tam güncelleme).</summary>
public sealed class UpdateCompanyRequest
{
    public string? Name { get; set; }

    public string? SupportEmail { get; set; }

    public string? SupportPhone { get; set; }

    /// <summary>Yalnızca Admin değiştirebilir.</summary>
    public bool IsActive { get; set; } = true;

    /// <summary>
    /// Kaydı okurken gelen <c>rowVersion</c> (base64). Zorunludur; kayıt o okumadan sonra değiştiyse 409 döner.
    /// </summary>
    public byte[]? RowVersion { get; set; }
}
