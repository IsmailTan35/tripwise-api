using Microsoft.EntityFrameworkCore;

namespace TripWise.Application.Common.Paging;

public static class QueryableExtensions
{
    /// <summary>
    /// Pages the query: fetches the total count first, then only the requested page (two SQL queries).
    /// The query must already be ordered (OrderBy) and projected to a DTO (Select) before the call;
    /// unordered paging can return different rows on each call.
    /// </summary>
    public static async Task<PagedResult<T>> ToPagedResultAsync<T>(
        this IQueryable<T> query,
        PageRequest request,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);

        var totalCount = await query.CountAsync(cancellationToken);
        var items = await query
            .Skip((request.Page - 1) * request.PageSize)
            .Take(request.PageSize)
            .ToListAsync(cancellationToken);

        return new PagedResult<T>(items, request.Page, request.PageSize, totalCount);
    }
}
