namespace TripWise.Infrastructure;

/// <summary>
/// Sağlık denetimi etiketleri. <c>/health/ready</c> yalnızca <see cref="Ready"/> etiketli denetimleri çalıştırır;
/// yeni bir dış bağımlılık (ör. SMTP, Ollama) ekleyen özellik kendi denetimini bu etiketle kaydeder.
/// </summary>
public static class HealthTags
{
    public const string Ready = "ready";
}
