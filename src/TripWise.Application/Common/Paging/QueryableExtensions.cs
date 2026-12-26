using Microsoft.EntityFrameworkCore;

namespace TripWise.Application.Common.Paging;

public static class QueryableExtensions
{
    /// <summary>
    /// Sorguyu sayfalar: önce toplam sayıyı, sonra yalnızca istenen sayfayı çeker (iki SQL sorgusu).
    /// Sorgu çağrılmadan önce sıralanmış (OrderBy) ve DTO'ya izdüşürülmüş (Select) olmalıdır;
    /// sırasız sayfalama her çağrıda farklı satırlar döndürebilir.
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
