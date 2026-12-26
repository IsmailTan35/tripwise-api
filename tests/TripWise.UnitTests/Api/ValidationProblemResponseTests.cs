using TripWise.Api.Common.Validation;

namespace TripWise.UnitTests.Api;

public sealed class ValidationProblemResponseTests
{
    [Theory]
    [InlineData("PageSize", "pageSize")]
    [InlineData("Passengers[0].FirstName", "passengers[0].firstName")]
    [InlineData("$.Contact.Email", "$.contact.email")]
    [InlineData("city", "city")]
    public void Field_paths_are_camel_cased_per_segment(string path, string expected)
    {
        Assert.Equal(expected, ValidationProblemResponse.ToCamelCasePath(path));
    }
}
