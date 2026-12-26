using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using TripWise.Application.Common.DependencyInjection;
using TripWise.Application.Features.Knowledge;

namespace TripWise.Infrastructure.Knowledge;

internal sealed class KnowledgeInfrastructureInstaller : IServiceInstaller
{
    public void Install(IServiceCollection services, IConfiguration configuration)
    {
        // BindConfiguration: "Knowledge" bölümü, servis ilk çözüldüğünde KnowledgeOptions'a bağlanır.
        services.AddOptions<KnowledgeOptions>()
            .BindConfiguration(KnowledgeOptions.SectionName)
            .Validate(o => o.ChunkSize > 0 && o.ChunkOverlap >= 0 && o.ChunkOverlap < o.ChunkSize, "Knowledge:ChunkOverlap, ChunkSize'dan küçük olmalıdır.")
            .Validate(o => o.TopK > 0 && o.CandidateCount > 0 && o.AnswerContextChunks > 0, "Knowledge:TopK, CandidateCount ve AnswerContextChunks pozitif olmalıdır.");

        services.AddSingleton<PolicyFileLocator>();
        services.AddSingleton<IngestionLock>();
        services.AddScoped<IPolicySearch, SqlPolicySearch>();
        services.AddScoped<IKnowledgeIngestionService, PolicyIngestionService>();

        // Knowledge:IngestOnStartup açıksa belgeleri açılışta arka planda içe aktarır; kapalıysa hiçbir şey yapmaz.
        services.AddHostedService<KnowledgeStartupIngestion>();
    }
}
