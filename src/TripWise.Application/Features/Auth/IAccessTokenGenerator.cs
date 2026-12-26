namespace TripWise.Application.Features.Auth;

/// <summary>İmzalı erişim belirteci (JWT) ve bitiş zamanı.</summary>
public sealed record AccessToken(string Value, DateTime ExpiresAt);

/// <summary>Kullanıcı için erişim belirteci üretir. Uygulaması Infrastructure'dadır (JWT kütüphanesi orada).</summary>
public interface IAccessTokenGenerator
{
    AccessToken Create(UserDto user);
}
