namespace TripWise.Infrastructure.Identity;

/// <summary>
/// The account's disabled state. There is no separate "IsActive" column in the schema; Identity's lockout field
/// is used: <c>LockoutEnd = DateTimeOffset.MaxValue</c> means "indefinite lock". A temporary lock (consecutive wrong
/// passwords) points a few minutes ahead instead; the two are told apart by this value.
/// </summary>
internal static class AccountStatus
{
    public static readonly DateTimeOffset DisabledUntil = DateTimeOffset.MaxValue;

    public static bool IsDisabled(this ApplicationUser user) => user.LockoutEnd == DisabledUntil;
}
