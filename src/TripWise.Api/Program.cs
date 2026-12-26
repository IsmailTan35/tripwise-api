using TripWise.AI;
using TripWise.Api.Common;
using TripWise.Application;
using TripWise.Application.Common.DependencyInjection;
using TripWise.Infrastructure;
using TripWise.Infrastructure.Persistence;

// This file is deliberately short and does not change when features are added:
//   - service registrations are scanned from the IServiceInstaller classes in each assembly,
//   - controllers are discovered automatically,
//   - the middleware order lives in UseTripWisePipeline.
var builder = WebApplication.CreateBuilder(args);

// Registration errors (a missing dependency, resolving a scoped service from a singleton) are caught at startup, not on the first request.
builder.Host.UseDefaultServiceProvider(options =>
{
    options.ValidateScopes = true;
    options.ValidateOnBuild = true;
});

builder.Services.AddInstallersFromAssemblies(
    builder.Configuration,
    ApplicationAssembly.Instance,
    InfrastructureAssembly.Instance,
    AiAssembly.Instance,
    typeof(Program).Assembly);

var app = builder.Build();

app.UseTripWisePipeline();

// Applies the migrations and (if Seed:Enabled) inserts the sample data.
await app.Services.InitializeDatabaseAsync();

await app.RunAsync();

// So that WebApplicationFactory<Program> in the integration tests can see this class.
// "partial": a continuation of the Program class the compiler generates from the top-level statements.
public partial class Program;
