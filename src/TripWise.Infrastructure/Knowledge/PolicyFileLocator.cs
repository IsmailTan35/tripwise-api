using Microsoft.Extensions.Options;
using TripWise.Application.Features.Knowledge;

namespace TripWise.Infrastructure.Knowledge;

/// <summary>
/// Locates the policy folder. An absolute path is used as is; a relative path (default <c>docs/policies</c>)
/// is searched upwards from the working directory and from the build output directory. This way the same folder
/// is found whether the API runs from <c>src/TripWise.Api</c>, from the repository root or from the tests.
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

    /// <summary>The <c>*.md</c> files in the folder, sorted by name (so the order is the same on every machine).</summary>
    public static IReadOnlyList<string> ListDocuments(string directory) =>
        [.. Directory.EnumerateFiles(directory, "*.md", SearchOption.TopDirectoryOnly).Order(StringComparer.Ordinal)];
}
