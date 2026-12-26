namespace TripWise.Infrastructure.Identity;

/// <summary>
/// Hesabın devre dışı olma durumu. Şemada ayrı bir "IsActive" sütunu yoktur; Identity'nin kilitleme alanı
/// kullanılır: <c>LockoutEnd = DateTimeOffset.MaxValue</c> "süresiz kilit" demektir. Geçici kilit (art arda hatalı
/// parola) ise birkaç dakika sonrasını gösterir; ikisi bu değerle ayrılır.
/// </summary>
internal static class AccountStatus
{
    public static readonly DateTimeOffset DisabledUntil = DateTimeOffset.MaxValue;

    public static bool IsDisabled(this ApplicationUser user) => user.LockoutEnd == DisabledUntil;
}
