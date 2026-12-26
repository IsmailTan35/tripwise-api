namespace TripWise.Application.Common.Paging;

/// <summary>
/// Common base of paged list requests. List query classes derive from it
/// (e.g. <c>StationListQuery</c>) and are bound from the query string as <c>?page=2&amp;pageSize=50</c>.
/// </summary>
public class PageRequest
{
    public const int DefaultPageSize = 20;
    public const int MaxPageSize = 100;

    public int Page { get; set; } = 1;

    public int PageSize { get; set; } = DefaultPageSize;
}
