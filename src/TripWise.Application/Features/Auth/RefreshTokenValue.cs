using System.Buffers.Text;
using System.Security.Cryptography;
using System.Text;

namespace TripWise.Application.Features.Auth;

/// <summary>
/// Generation and hashing of the refresh token. The token is not a JWT; it is a random string that carries no meaning
/// (opaque token). Whether it is valid is decided by looking at the database every time; that is why
/// it can be revoked at any moment.
/// </summary>
public static class RefreshTokenValue
{
    /// <summary>256 bits of randomness: guessing it or recovering it from its hash is practically impossible.</summary>
    public const int ByteLength = 32;

    /// <summary>Maximum accepted length of the value coming from the client (to avoid hashing needlessly large input).</summary>
    public const int MaxLength = 200;

    /// <summary>Length of the <c>TokenHash</c> column in the database: SHA-256 → 32 bytes → 64 hex characters.</summary>
    public const int HashLength = 64;

    /// <summary>A new token to hand to the client (URL-safe Base64, 43 characters).</summary>
    public static string Generate() => Base64Url.EncodeToString(RandomNumberGenerator.GetBytes(ByteLength));

    /// <summary>
    /// The value stored in the database. A slow, salted hash as used for passwords (PBKDF2, bcrypt) is not needed:
    /// those methods protect <i>guessable</i> inputs, whereas the input here is already 256 bits of randomness. Plain
    /// SHA-256 also lets the token be found in a single query (via a unique index).
    /// </summary>
    public static string Hash(string token)
    {
        ArgumentNullException.ThrowIfNull(token);
        return Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(token)));
    }
}
