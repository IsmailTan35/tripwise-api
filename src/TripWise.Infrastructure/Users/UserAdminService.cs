using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using TripWise.Application.Common.Paging;
using TripWise.Application.Common.Results;
using TripWise.Application.Common.Security;
using TripWise.Application.Features.Users;
using TripWise.Infrastructure.Auth;
using TripWise.Infrastructure.Identity;
using TripWise.Infrastructure.Persistence;

namespace TripWise.Infrastructure.Users;

internal sealed partial class UserAdminService(
    UserManager<ApplicationUser> userManager,
    TripWiseDbContext db,
    RefreshTokenStore refreshTokens,
    ICurrentUser currentUser,
    TimeProvider timeProvider,
    ILogger<UserAdminService> logger) : IUserAdminService
{
    public Task<PagedResult<AdminUserDto>> ListAsync(UserListQuery query, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(query);

        var users = db.Users.AsNoTracking();

        if (!string.IsNullOrWhiteSpace(query.Search))
        {
            var search = query.Search.Trim();
            users = users.Where(u => u.Email!.Contains(search) || u.FullName!.Contains(search));
        }

        if (!string.IsNullOrEmpty(query.Role))
        {
            // The role name lives in AspNetRoles, the user-role mapping in AspNetUserRoles; it translates to an EXISTS subquery.
            var role = query.Role;
            users = users.Where(u => db.UserRoles.Any(ur =>
                ur.UserId == u.Id && db.Roles.Any(r => r.Id == ur.RoleId && r.Name == role)));
        }

        if (query.CompanyId is { } companyId)
        {
            users = users.Where(u => u.CompanyId == companyId);
        }

        if (query.IsDisabled is { } isDisabled)
        {
            users = isDisabled
                ? users.Where(u => u.LockoutEnd == AccountStatus.DisabledUntil)
                : users.Where(u => u.LockoutEnd == null || u.LockoutEnd != AccountStatus.DisabledUntil);
        }

        // Paging needs a stable order; e-mails cannot be equal, but the order is still tie-broken by Id.
        return Project(users.OrderBy(u => u.Email).ThenBy(u => u.Id)).ToPagedResultAsync(query, cancellationToken);
    }

    public async Task<Result<AdminUserDto>> GetByIdAsync(Guid id, CancellationToken cancellationToken)
    {
        var user = await Project(db.Users.AsNoTracking().Where(u => u.Id == id)).FirstOrDefaultAsync(cancellationToken);
        return user is null ? UserErrors.NotFound(id) : user;
    }

    public async Task<Result<AdminUserDto>> SetRolesAsync(Guid id, SetUserRolesRequest request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);

        var user = await userManager.FindByIdAsync(id.ToString());

        if (user is null)
        {
            return UserErrors.NotFound(id);
        }

        var requested = request.Roles!;

        if (IsSelf(id) && !requested.Contains(Roles.Admin))
        {
            return UserErrors.CannotDemoteSelf;
        }

        // Rule: a CompanyAdmin cannot be without a company (a CompanyAdmin without a company cannot manage any record).
        if (requested.Contains(Roles.CompanyAdmin) && user.CompanyId is null)
        {
            return UserErrors.CompanyRequired;
        }

        var current = await userManager.GetRolesAsync(user);

        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);

        (await userManager.RemoveFromRolesAsync(user, current.Except(requested))).ThrowIfFailed("rol kaldırma");
        (await userManager.AddToRolesAsync(user, requested.Except(current))).ThrowIfFailed("rol ekleme");

        // The other side of the rule: a user who is not a CompanyAdmin keeps no company link either.
        if (!requested.Contains(Roles.CompanyAdmin) && user.CompanyId is not null)
        {
            user.CompanyId = null;
            (await userManager.UpdateAsync(user)).ThrowIfFailed("firma bağını kaldırma");
        }

        await transaction.CommitAsync(cancellationToken);

        LogRolesChanged(logger, id, requested, currentUser.UserId);
        return await GetByIdAsync(id, cancellationToken);
    }

    public async Task<Result<AdminUserDto>> AssignCompanyAsync(Guid id, AssignCompanyRequest request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);

        var companyId = request.CompanyId!.Value;
        var user = await userManager.FindByIdAsync(id.ToString());

        if (user is null)
        {
            return UserErrors.NotFound(id);
        }

        if (!await db.Companies.AnyAsync(c => c.Id == companyId, cancellationToken))
        {
            return UserErrors.CompanyNotFound(companyId);
        }

        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);

        user.CompanyId = companyId;
        (await userManager.UpdateAsync(user)).ThrowIfFailed("firmaya bağlama");

        if (!await userManager.IsInRoleAsync(user, Roles.CompanyAdmin))
        {
            (await userManager.AddToRoleAsync(user, Roles.CompanyAdmin)).ThrowIfFailed("CompanyAdmin rolü atama");
        }

        await transaction.CommitAsync(cancellationToken);

        LogCompanyChanged(logger, id, companyId, currentUser.UserId);
        return await GetByIdAsync(id, cancellationToken);
    }

    public async Task<Result<AdminUserDto>> RemoveCompanyAsync(Guid id, CancellationToken cancellationToken)
    {
        var user = await userManager.FindByIdAsync(id.ToString());

        if (user is null)
        {
            return UserErrors.NotFound(id);
        }

        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);

        user.CompanyId = null;
        (await userManager.UpdateAsync(user)).ThrowIfFailed("firma bağını kaldırma");

        if (await userManager.IsInRoleAsync(user, Roles.CompanyAdmin))
        {
            (await userManager.RemoveFromRoleAsync(user, Roles.CompanyAdmin)).ThrowIfFailed("CompanyAdmin rolünü kaldırma");
        }

        // No user may be left without a role: if no role remains, the user becomes a passenger.
        if ((await userManager.GetRolesAsync(user)).Count == 0)
        {
            (await userManager.AddToRoleAsync(user, Roles.Passenger)).ThrowIfFailed("yolcu rolü atama");
        }

        await transaction.CommitAsync(cancellationToken);

        LogCompanyChanged(logger, id, null, currentUser.UserId);
        return await GetByIdAsync(id, cancellationToken);
    }

    public async Task<Result<AdminUserDto>> DisableAsync(Guid id, CancellationToken cancellationToken)
    {
        if (IsSelf(id))
        {
            return UserErrors.CannotDisableSelf;
        }

        var user = await userManager.FindByIdAsync(id.ToString());

        if (user is null)
        {
            return UserErrors.NotFound(id);
        }

        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);

        // Indefinite lock (see AccountStatus). The record is not deleted: reservations and payments stay linked to the user.
        (await userManager.SetLockoutEnabledAsync(user, true)).ThrowIfFailed("kilitlemeyi açma");
        (await userManager.SetLockoutEndDateAsync(user, AccountStatus.DisabledUntil)).ThrowIfFailed("hesabı devre dışı bırakma");

        // Open sessions are closed: refresh tokens are revoked. The access token already issued stays valid until it
        // expires (at most JwtOptions.AccessTokenMinutes); this is the known cost of JWT.
        await refreshTokens.RevokeAllForUserAsync(id, timeProvider.GetUtcNow().UtcDateTime, cancellationToken);

        await transaction.CommitAsync(cancellationToken);

        LogDisabledChanged(logger, id, true, currentUser.UserId);
        return await GetByIdAsync(id, cancellationToken);
    }

    public async Task<Result<AdminUserDto>> EnableAsync(Guid id, CancellationToken cancellationToken)
    {
        var user = await userManager.FindByIdAsync(id.ToString());

        if (user is null)
        {
            return UserErrors.NotFound(id);
        }

        (await userManager.SetLockoutEndDateAsync(user, null)).ThrowIfFailed("hesabı etkinleştirme");
        (await userManager.ResetAccessFailedCountAsync(user)).ThrowIfFailed("hatalı giriş sayacını sıfırlama");

        LogDisabledChanged(logger, id, false, currentUser.UserId);
        return await GetByIdAsync(id, cancellationToken);
    }

    private bool IsSelf(Guid userId) => currentUser.UserId == userId;

    // Projection to the DTO in one place: roles and the company name are added to the same SQL as subqueries; no
    // separate query is issued per user (no N+1).
    private IQueryable<AdminUserDto> Project(IQueryable<ApplicationUser> users) =>
        users.Select(u => new AdminUserDto(
            u.Id,
            u.Email ?? string.Empty,
            u.FullName ?? string.Empty,
            (from userRole in db.UserRoles
             join role in db.Roles on userRole.RoleId equals role.Id
             where userRole.UserId == u.Id
             orderby role.Name
             select role.Name!).ToList(),
            u.CompanyId,
            db.Companies.Where(c => c.Id == u.CompanyId).Select(c => c.Name).FirstOrDefault(),
            u.LockoutEnd == AccountStatus.DisabledUntil,
            u.CreatedAt));

    [LoggerMessage(Level = LogLevel.Information, Message = "Kullanıcı rolleri değişti: {UserId} → {Roles} (yapan: {ActorId})")]
    private static partial void LogRolesChanged(ILogger logger, Guid userId, IReadOnlyList<string> roles, Guid? actorId);

    [LoggerMessage(Level = LogLevel.Information, Message = "Kullanıcının firma bağı değişti: {UserId} → {CompanyId} (yapan: {ActorId})")]
    private static partial void LogCompanyChanged(ILogger logger, Guid userId, Guid? companyId, Guid? actorId);

    [LoggerMessage(Level = LogLevel.Information, Message = "Hesap durumu değişti: {UserId}, devre dışı: {IsDisabled} (yapan: {ActorId})")]
    private static partial void LogDisabledChanged(ILogger logger, Guid userId, bool isDisabled, Guid? actorId);
}
