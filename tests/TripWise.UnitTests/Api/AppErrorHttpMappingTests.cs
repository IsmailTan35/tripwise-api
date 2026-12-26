using TripWise.Api.Common.Errors;
using TripWise.Application.Common.Results;

namespace TripWise.UnitTests.Api;

public sealed class AppErrorHttpMappingTests
{
    [Theory]
    [InlineData(ErrorType.Validation, 400)]
    [InlineData(ErrorType.Unauthorized, 401)]
    [InlineData(ErrorType.Forbidden, 403)]
    [InlineData(ErrorType.NotFound, 404)]
    [InlineData(ErrorType.Conflict, 409)]
    [InlineData(ErrorType.BusinessRule, 422)]
    [InlineData(ErrorType.Unavailable, 503)]
    [InlineData(ErrorType.PaymentRequired, 402)]
    [InlineData(ErrorType.Failure, 500)]
    public void Error_type_maps_to_status_code(ErrorType type, int expected)
    {
        Assert.Equal(expected, type.ToStatusCode());
    }
}
