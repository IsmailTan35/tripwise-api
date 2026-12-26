using TripWise.Application.Common.Results;

namespace TripWise.UnitTests.Application;

public sealed class ResultTests
{
    [Fact]
    public void Value_converts_implicitly_to_success()
    {
        Result<int> result = 42;

        Assert.True(result.IsSuccess);
        Assert.Null(result.Error);
        Assert.Equal(42, result.Value);
    }

    [Fact]
    public void Error_converts_implicitly_to_failure_and_value_throws()
    {
        Result<int> result = AppError.NotFound("thing.not_found", "Yok");

        Assert.True(result.IsFailure);
        Assert.Equal(ErrorType.NotFound, result.Error!.Type);
        Assert.Throws<InvalidOperationException>(() => result.Value);
    }

    [Fact]
    public void Match_selects_branch()
    {
        Result<int> ok = 2;
        Result<int> failed = AppError.Conflict("c", "m");

        Assert.Equal("4", ok.Match(value => (value * 2).ToString(System.Globalization.CultureInfo.InvariantCulture), error => error.Code));
        Assert.Equal("c", failed.Match(value => "x", error => error.Code));
    }

    [Fact]
    public void Validation_error_carries_field_messages()
    {
        var error = AppError.Validation(new Dictionary<string, string[]> { ["email"] = ["Geçersiz"] });

        Assert.Equal(ErrorType.Validation, error.Type);
        Assert.Equal(["Geçersiz"], error.ValidationErrors!["email"]);
    }
}
