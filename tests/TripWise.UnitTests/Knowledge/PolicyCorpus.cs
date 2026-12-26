namespace TripWise.UnitTests.Knowledge;

/// <summary>Access from within tests to the real policy documents and evaluation sets in the repository.</summary>
internal static class PolicyCorpus
{
    public static string RepositoryRoot { get; } = FindRepositoryRoot();

    public static string PoliciesDirectory => Path.Combine(RepositoryRoot, "docs", "policies");

    public static string EvalDirectory => Path.Combine(RepositoryRoot, "eval");

    public static IReadOnlyList<string> PolicyFiles => [.. Directory.EnumerateFiles(PoliciesDirectory, "*.md").Order(StringComparer.Ordinal)];

    private static string FindRepositoryRoot()
    {
        // The test output is under tests/.../bin/Debug/net10.0; walk up until the solution file is seen.
        for (var directory = new DirectoryInfo(AppContext.BaseDirectory); directory is not null; directory = directory.Parent)
        {
            if (File.Exists(Path.Combine(directory.FullName, "TripWise.slnx")))
            {
                return directory.FullName;
            }
        }

        throw new InvalidOperationException("Depo kökü (TripWise.slnx) bulunamadı.");
    }
}
