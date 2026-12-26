using TripWise.AI;
using TripWise.Api.Common;
using TripWise.Application;
using TripWise.Application.Common.DependencyInjection;
using TripWise.Infrastructure;
using TripWise.Infrastructure.Persistence;

// Bu dosya bilerek kısadır ve özellik eklerken değişmez:
//   - servis kayıtları her derlemedeki IServiceInstaller sınıflarından taranır,
//   - controller'lar kendiliğinden bulunur,
//   - ara katman (middleware) sırası UseTripWisePipeline içindedir.
var builder = WebApplication.CreateBuilder(args);

// Kayıt hataları (eksik bağımlılık, scoped servisi singleton'dan çözmek) ilk istekte değil açılışta yakalanır.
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

// Migration'ları uygular ve (Seed:Enabled ise) örnek veriyi ekler.
await app.Services.InitializeDatabaseAsync();

await app.RunAsync();

// Entegrasyon testlerindeki WebApplicationFactory<Program> bu sınıfı görebilsin diye.
// "partial": derleyicinin üst düzey ifadelerden ürettiği Program sınıfının devamı.
public partial class Program;
