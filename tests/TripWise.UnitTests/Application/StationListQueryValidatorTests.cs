using TripWise.Application.Features.Stations;

namespace TripWise.UnitTests.Application;

public sealed class StationListQueryValidatorTests
{
    private readonly StationListQueryValidator _validator = new();

    [Fact]
    public void Defaults_are_valid()
    {
        Assert.True(_validator.Validate(new StationListQuery()).IsValid);
    }

    [Theory]
    [InlineData(0, 20, "Page")]
    [InlineData(1, 0, "PageSize")]
    [InlineData(1, 101, "PageSize")]
    public void Paging_out_of_range_is_rejected(int page, int pageSize, string expectedProperty)
    {
        var result = _validator.Validate(new StationListQuery { Page = page, PageSize = pageSize });

        Assert.False(result.IsValid);
        Assert.Equal(expectedProperty, Assert.Single(result.Errors).PropertyName);
    }

    [Fact]
    public void Too_long_search_text_is_rejected()
    {
        var result = _validator.Validate(new StationListQuery { Search = new string('a', StationListQueryValidator.MaxTextLength + 1) });

        Assert.Equal(nameof(StationListQuery.Search), Assert.Single(result.Errors).PropertyName);
    }
}
