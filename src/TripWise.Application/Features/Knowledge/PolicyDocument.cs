namespace TripWise.Application.Features.Knowledge;

/// <summary>Ayrıştırılmış bir politika belgesi: YAML ön bilgi + <c>##</c> bölümleri.</summary>
public sealed record PolicyDocument(
    string FileName,
    string Title,
    string Company,
    string? Category,
    string? Version,
    DateOnly? EffectiveDate,
    IReadOnlyList<PolicySection> Sections);

/// <summary>Belgenin bir <c>##</c> bölümü. <see cref="Heading"/> kaynak gösterirken kullanılan bölüm adıdır.</summary>
public sealed record PolicySection(string Heading, string Content);
