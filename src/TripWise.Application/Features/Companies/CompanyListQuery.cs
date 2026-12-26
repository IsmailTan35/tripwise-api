using TripWise.Application.Common.Paging;

namespace TripWise.Application.Features.Companies;

/// <summary><c>GET /api/companies</c> sorgu parametreleri (yalnızca sayfalama).</summary>
public sealed class CompanyListQuery : PageRequest;
