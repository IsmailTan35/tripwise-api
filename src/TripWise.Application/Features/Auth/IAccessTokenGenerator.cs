namespace TripWise.Application.Features.Auth;

/// <summary>The signed access token (JWT) and its expiry time.</summary>
public sealed record AccessToken(string Value, DateTime ExpiresAt);

/// <summary>Issues an access token for the user. Its implementation is in Infrastructure (the JWT library lives there).</summary>
public interface IAccessTokenGenerator
{
    AccessToken Create(UserDto user);
}
