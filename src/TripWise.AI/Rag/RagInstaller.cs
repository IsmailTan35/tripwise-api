using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using TripWise.Application.Common.DependencyInjection;
using TripWise.Application.Features.Knowledge;

namespace TripWise.AI.Rag;

internal sealed class RagInstaller : IServiceInstaller
{
    public void Install(IServiceCollection services, IConfiguration configuration)
    {
        services.AddScoped<IKnowledgeAnswerService, KnowledgeAnswerService>();
    }
}
