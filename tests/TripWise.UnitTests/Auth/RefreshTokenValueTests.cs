using TripWise.Application.Features.Auth;

namespace TripWise.UnitTests.Auth;

public sealed class RefreshTokenValueTests
{
    [Fact]
    public void Generated_tokens_are_unique_url_safe_and_carry_256_bits()
    {
        var tokens = Enumerable.Range(0, 200).Select(_ => RefreshTokenValue.Generate()).ToList();

        Assert.Equal(tokens.Count, tokens.Distinct(StringComparer.Ordinal).Count());

        // 32 bytes → 43 characters with unpadded Base64Url.
        Assert.All(tokens, token =>
        {
            Assert.Equal(43, token.Length);
            Assert.Matches("^[A-Za-z0-9_-]+$", token);
            Assert.True(token.Length <= RefreshTokenValue.MaxLength);
        });
    }

    [Fact]
    public void Hash_is_deterministic_lowercase_sha256_hex_and_differs_from_the_token()
    {
        var token = RefreshTokenValue.Generate();

        var hash = RefreshTokenValue.Hash(token);

        Assert.Equal(hash, RefreshTokenValue.Hash(token));
        Assert.Equal(RefreshTokenValue.HashLength, hash.Length);
        Assert.Matches("^[0-9a-f]{64}$", hash);
        Assert.NotEqual(token, hash);
        Assert.NotEqual(hash, RefreshTokenValue.Hash(RefreshTokenValue.Generate()));
    }

    [Fact]
    public void Hash_matches_a_known_sha256_vector()
    {
        // SHA-256("abc"), NIST test vector.
        Assert.Equal("ba7816bf8f01cfea414140de5dae2223b00361a396177a9cb410ff61f20015ad", RefreshTokenValue.Hash("abc"));
    }
}
