using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using TripWise.Application.Common.DependencyInjection;

namespace TripWise.AI;

/// <summary>
/// Shared registrations of the AI layer. Empty for now: model clients, tools and RAG services will be added in the
/// AI sessions. Each sub-feature (e.g. Rag, Assistant) can write its own installer in its own folder.
/// </summary>
internal sealed class AiInstaller : IServiceInstaller
{
    public void Install(IServiceCollection services, IConfiguration configuration)
    {
    }
}
