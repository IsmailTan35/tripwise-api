namespace TripWise.Infrastructure;

/// <summary>
/// Health check tags. <c>/health/ready</c> runs only the checks tagged <see cref="Ready"/>;
/// a feature that adds a new external dependency (e.g. SMTP, Ollama) registers its own check with this tag.
/// </summary>
public static class HealthTags
{
    public const string Ready = "ready";
}
