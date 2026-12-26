namespace TripWise.Application.Features.Companies;

/// <summary>Herkese açık firma bilgisi. <c>Slug</c>, sefer aramadaki <c>company</c> süzgecinin değeridir.</summary>
public sealed record CompanyDto(Guid Id, string Slug, string Name);
