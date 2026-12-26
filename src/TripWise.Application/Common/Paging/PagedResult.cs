namespace TripWise.Application.Common.Paging;

/// <summary>The envelope returned by all list endpoints: <c>{ items, page, pageSize, totalCount }</c>.</summary>
public sealed record PagedResult<T>(IReadOnlyList<T> Items, int Page, int PageSize, int TotalCount);
