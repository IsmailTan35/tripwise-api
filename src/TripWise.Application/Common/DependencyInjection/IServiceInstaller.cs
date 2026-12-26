using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace TripWise.Application.Common.DependencyInjection;

/// <summary>
/// Bir özelliğin servis kayıtlarını yapan sınıf. Uygulama açılırken tüm TripWise derlemeleri taranır ve
/// bu arayüzü uygulayan her sınıf çalıştırılır; yeni özellik eklemek için <c>Program.cs</c>'e dokunulmaz.
/// </summary>
/// <remarks>
/// Kurallar: sınıfın parametresiz kurucusu olmalı; installer'lar birbirinin sırasına güvenmemeli;
/// yapılandırma değerleri mümkünse kayıt anında değil, servis çözülürken okunmalı (options deseni),
/// böylece testler değerleri sonradan değiştirebilir.
/// </remarks>
public interface IServiceInstaller
{
    void Install(IServiceCollection services, IConfiguration configuration);
}
