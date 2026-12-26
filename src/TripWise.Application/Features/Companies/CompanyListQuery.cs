using TripWise.Application.Common.Paging;

namespace TripWise.Application.Features.Companies;

/// <summary>Query parameters of <c>GET /api/companies</c> (paging only).</summary>
public sealed class CompanyListQuery : PageRequest;
