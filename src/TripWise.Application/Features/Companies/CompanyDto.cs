namespace TripWise.Application.Features.Companies;

/// <summary>Public company information. <c>Slug</c> is the value of the <c>company</c> filter in trip search.</summary>
public sealed record CompanyDto(Guid Id, string Slug, string Name);
