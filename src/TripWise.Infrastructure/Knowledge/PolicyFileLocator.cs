using Microsoft.Extensions.Options;
using TripWise.Application.Features.Knowledge;

namespace TripWise.Infrastructure.Knowledge;

/// <summary>
/// Politika klasörünü bulur. Mutlak yol olduğu gibi kullanılır; göreli yol (varsayılan <c>docs/policies</c>)
/// çalışma klasöründen ve derleme çıktısının klasöründen yukarı doğru aranır. Böylece API ister
/// <c>src/TripWise.Api</c> içinden, ister depo kökünden, ister testlerden çalışsın aynı klasör bulunur.
/// </summary>
internal sealed class PolicyFileLocator(IOptions<KnowledgeOptions> options)
{
    public string ConfiguredPath => options.Value.PoliciesPath;

    public string? FindDirectory()
    {
        var configured = options.Value.PoliciesPath;

        if (string.IsNullOrWhiteSpace(configured))
        {
            return null;
        }

        if (Path.IsPathRooted(configured))
        {
            return Directory.Exists(configured) ? configured : null;
        }

        foreach (var root in new[] { Directory.GetCurrentDirectory(), AppContext.BaseDirectory })
        {
            for (var directory = new DirectoryInfo(root); directory is not null; directory = directory.Parent)
            {
                var candidate = Path.Combine(directory.FullName, configured);

                if (Directory.Exists(candidate))
                {
                    return candidate;
                }
            }
        }

        return null;
    }

    /// <summary>Klasördeki <c>*.md</c> dosyaları, ada göre sıralı (sıra her makinede aynı olsun diye).</summary>
    public static IReadOnlyList<string> ListDocuments(string directory) =>
        [.. Directory.EnumerateFiles(directory, "*.md", SearchOption.TopDirectoryOnly).Order(StringComparer.Ordinal)];
}
