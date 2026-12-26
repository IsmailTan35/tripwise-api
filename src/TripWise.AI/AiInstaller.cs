using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using TripWise.Application.Common.DependencyInjection;

namespace TripWise.AI;

/// <summary>
/// AI katmanının ortak kayıtları. Şimdilik boş: model istemcileri, araçlar ve RAG servisleri AI oturumlarında
/// eklenecek. Her alt özellik (ör. Rag, Assistant) kendi klasöründe kendi installer'ını yazabilir.
/// </summary>
internal sealed class AiInstaller : IServiceInstaller
{
    public void Install(IServiceCollection services, IConfiguration configuration)
    {
    }
}
