namespace TripWise.UnitTests.Knowledge;

/// <summary>Depodaki gerçek politika belgelerine ve değerlendirme setlerine test içinden erişim.</summary>
internal static class PolicyCorpus
{
    public static string RepositoryRoot { get; } = FindRepositoryRoot();

    public static string PoliciesDirectory => Path.Combine(RepositoryRoot, "docs", "policies");

    public static string EvalDirectory => Path.Combine(RepositoryRoot, "eval");

    public static IReadOnlyList<string> PolicyFiles => [.. Directory.EnumerateFiles(PoliciesDirectory, "*.md").Order(StringComparer.Ordinal)];

    private static string FindRepositoryRoot()
    {
        // Test çıktısı tests/.../bin/Debug/net10.0 altındadır; çözüm dosyasını görene kadar yukarı çıkılır.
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
