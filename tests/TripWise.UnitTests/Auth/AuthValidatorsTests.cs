using TripWise.Application.Features.Auth;

namespace TripWise.UnitTests.Auth;

public sealed class AuthValidatorsTests
{
    private const string ValidPassword = "Gecerli1Parola";

    private readonly RegisterRequestValidator _register = new();
    private readonly LoginRequestValidator _login = new();
    private readonly RefreshRequestValidator _refresh = new();
    private readonly LogoutRequestValidator _logout = new();

    [Fact]
    public void Valid_registration_passes()
    {
        Assert.True(_register.Validate(new RegisterRequest("Ayşe Yılmaz", "ayse@example.com", ValidPassword)).IsValid);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("A")]
    public void Registration_rejects_missing_or_too_short_full_name(string? fullName)
    {
        var result = _register.Validate(new RegisterRequest(fullName, "ayse@example.com", ValidPassword));

        Assert.Equal(nameof(RegisterRequest.FullName), Assert.Single(result.Errors).PropertyName);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("e-posta-degil")]
    public void Registration_rejects_missing_or_malformed_email(string? email)
    {
        var result = _register.Validate(new RegisterRequest("Ayşe Yılmaz", email, ValidPassword));

        Assert.Equal(nameof(RegisterRequest.Email), Assert.Single(result.Errors).PropertyName);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("Kisa1a")]
    [InlineData("hicbuyukharfyok1")]
    [InlineData("HICKUCUKHARFYOK1")]
    [InlineData("HicRakamYokBurada")]
    public void Registration_rejects_passwords_that_break_the_policy(string? password)
    {
        var result = _register.Validate(new RegisterRequest("Ayşe Yılmaz", "ayse@example.com", password));

        // Cascade(Stop): a single error is returned per field.
        Assert.Equal(nameof(RegisterRequest.Password), Assert.Single(result.Errors).PropertyName);
    }

    [Fact]
    public void Registration_rejects_overlong_password()
    {
        var password = "Aa1" + new string('x', PasswordPolicy.MaxLength);

        var result = _register.Validate(new RegisterRequest("Ayşe Yılmaz", "ayse@example.com", password));

        Assert.Equal(nameof(RegisterRequest.Password), Assert.Single(result.Errors).PropertyName);
    }

    [Fact]
    public void Login_requires_both_fields_but_does_not_apply_the_password_policy()
    {
        Assert.Equal(2, _login.Validate(new LoginRequest(null, null)).Errors.Count);

        // Even if the rule is tightened later, login must still be attemptable with an old, weak password.
        Assert.True(_login.Validate(new LoginRequest("ayse@example.com", "zayif")).IsValid);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    public void Refresh_and_logout_require_the_token(string? token)
    {
        Assert.False(_refresh.Validate(new RefreshRequest(token)).IsValid);
        Assert.False(_logout.Validate(new LogoutRequest(token)).IsValid);
    }

    [Fact]
    public void Refresh_and_logout_accept_a_generated_token_and_reject_an_oversized_one()
    {
        var token = RefreshTokenValue.Generate();
        var oversized = new string('a', RefreshTokenValue.MaxLength + 1);

        Assert.True(_refresh.Validate(new RefreshRequest(token)).IsValid);
        Assert.True(_logout.Validate(new LogoutRequest(token)).IsValid);
        Assert.False(_refresh.Validate(new RefreshRequest(oversized)).IsValid);
        Assert.False(_logout.Validate(new LogoutRequest(oversized)).IsValid);
    }
}
