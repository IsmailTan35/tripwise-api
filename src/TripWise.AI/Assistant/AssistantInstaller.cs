using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using TripWise.AI.Assistant.Tools;
using TripWise.Application.Common.DependencyInjection;
using TripWise.Application.Features.Assistant;

namespace TripWise.AI.Assistant;

internal sealed class AssistantInstaller : IServiceInstaller
{
    public void Install(IServiceCollection services, IConfiguration configuration)
    {
        services.AddOptions<AssistantOptions>()
            .BindConfiguration(AssistantOptions.SectionName)
            .Validate(o => !string.IsNullOrWhiteSpace(o.Fast.Model) && !string.IsNullOrWhiteSpace(o.Strong.Model), "Assistant:Fast:Model ve Assistant:Strong:Model boş olamaz.")
            .Validate(o => o.MaxToolIterations is >= 1 and <= 20, "Assistant:MaxToolIterations 1 ile 20 arasında olmalıdır.")
            .Validate(o => o.MaxToolCalls >= 1, "Assistant:MaxToolCalls en az 1 olmalıdır.");

        // All scoped: one HTTP request = one user message = one AssistantTurn. The tools depend on application
        // services that use DbContext, which are scoped too.
        services.AddScoped<AssistantTurn>();
        services.AddScoped<CatalogLookup>();
        services.AddScoped<AssistantAgent>();
        services.AddScoped<IAssistantService, AssistantService>();

        // The tool set. There is deliberately no tool that pays or confirms a reservation: the only tool with write
        // access creates a draft; confirmation and payment are done by the user's own request (separate endpoints).
        services.AddScoped<AssistantTool, SearchTripsTool>();
        services.AddScoped<AssistantTool, ListSeatsTool>();
        services.AddScoped<AssistantTool, SearchPoliciesTool>();
        services.AddScoped<AssistantTool, GetMyReservationsTool>();
        services.AddScoped<AssistantTool, CreateReservationDraftTool>();
    }
}
