namespace TripWise.Application.Features.Users;

/// <summary>Yönetim ekranındaki kullanıcı satırı.</summary>
/// <param name="CompanyId">Kullanıcı bir firmaya bağlıysa (CompanyAdmin) o firmanın kimliği.</param>
/// <param name="IsDisabled">Hesap devre dışıysa giriş yapamaz ve oturumu yenileyemez.</param>
public sealed record AdminUserDto(
    Guid Id,
    string Email,
    string FullName,
    IReadOnlyList<string> Roles,
    Guid? CompanyId,
    string? CompanyName,
    bool IsDisabled,
    DateTime CreatedAt);
