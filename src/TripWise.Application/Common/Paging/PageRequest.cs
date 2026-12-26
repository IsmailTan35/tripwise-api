namespace TripWise.Application.Common.Paging;

/// <summary>
/// Sayfalı liste isteklerinin ortak tabanı. Liste sorgu sınıfları bundan türer
/// (ör. <c>StationListQuery</c>) ve sorgu dizgesinden <c>?page=2&amp;pageSize=50</c> olarak bağlanır.
/// </summary>
public class PageRequest
{
    public const int DefaultPageSize = 20;
    public const int MaxPageSize = 100;

    public int Page { get; set; } = 1;

    public int PageSize { get; set; } = DefaultPageSize;
}
