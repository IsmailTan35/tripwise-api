namespace TripWise.Infrastructure.Persistence;

/// <summary>"Database" bölümü.</summary>
public sealed class DatabaseOptions
{
    public const string SectionName = "Database";
    public const string ConnectionStringName = "SqlServer";

    /// <summary>Açılışta bekleyen migration'lar uygulansın mı? Yerel geliştirme ve testlerde açık.</summary>
    public bool MigrateOnStartup { get; set; } = true;
}
