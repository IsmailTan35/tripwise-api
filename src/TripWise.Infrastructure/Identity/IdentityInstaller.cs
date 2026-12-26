using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using TripWise.Application.Common.DependencyInjection;
using TripWise.Application.Features.Auth;
using TripWise.Infrastructure.Persistence;

namespace TripWise.Infrastructure.Identity;

/// <summary>
/// Identity çekirdeği: UserManager, RoleManager ve EF Core depoları. Çerez tabanlı oturum (AddIdentity) bilerek
/// kullanılmaz; kimlik JWT ile taşınır. Kayıt/giriş akışı ve belirteç üretimi kimlik özelliğinin işidir.
/// </summary>
internal sealed class IdentityInstaller : IServiceInstaller
{
    public void Install(IServiceCollection services, IConfiguration configuration)
    {
        services
            .AddIdentityCore<ApplicationUser>(options =>
            {
                options.User.RequireUniqueEmail = true;
                options.Password.RequiredLength = PasswordPolicy.MinLength;
                options.Password.RequireNonAlphanumeric = false;
                options.Lockout.MaxFailedAccessAttempts = 5;
                options.Lockout.DefaultLockoutTimeSpan = TimeSpan.FromMinutes(5);
            })
            .AddRoles<IdentityRole<Guid>>()
            .AddEntityFrameworkStores<TripWiseDbContext>();
    }
}
