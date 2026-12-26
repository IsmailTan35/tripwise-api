namespace TripWise.Infrastructure.Persistence;

/// <summary>The "Database" section.</summary>
public sealed class DatabaseOptions
{
    public const string SectionName = "Database";
    public const string ConnectionStringName = "SqlServer";

    /// <summary>Should pending migrations be applied at startup? On in local development and in tests.</summary>
    public bool MigrateOnStartup { get; set; } = true;
}
