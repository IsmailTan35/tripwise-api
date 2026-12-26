namespace TripWise.Application.Features.Knowledge;

/// <summary>A parsed policy document: YAML front matter + <c>##</c> sections.</summary>
public sealed record PolicyDocument(
    string FileName,
    string Title,
    string Company,
    string? Category,
    string? Version,
    DateOnly? EffectiveDate,
    IReadOnlyList<PolicySection> Sections);

/// <summary>A <c>##</c> section of the document. <see cref="Heading"/> is the section name used when citing sources.</summary>
public sealed record PolicySection(string Heading, string Content);
