using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using TripWise.Application.Features.Reservations;

namespace TripWise.Infrastructure.BackgroundJobs;

/// <summary>Süresi dolan tutmaları bırakan işin ayarları (<c>Jobs:ReservationExpiration</c>).</summary>
public sealed class ReservationExpirationJobOptions
{
    public const string SectionName = "Jobs:ReservationExpiration";

    public bool Enabled { get; init; } = true;

    /// <summary>Tur aralığı (<c>hh:mm:ss</c>). Süresi dolan bir rezervasyon en geç bu kadar sonra <c>Expired</c> olur.</summary>
    public TimeSpan Interval { get; init; } = TimeSpan.FromSeconds(30);

    /// <summary>Bir turda kapatılan en çok rezervasyon.</summary>
    public int BatchSize { get; init; } = 100;
}

/// <summary>
/// Süresi dolan taslak ve ödeme bekleyen rezervasyonları kapatır, koltuklarını bırakır. İş mantığı Application'daki
/// <see cref="IReservationExpirationService"/> içindedir; bu sınıf yalnızca onu düzenli çağırır.
/// </summary>
/// <remarks>
/// <b>Birden çok API kopyası.</b> Her kopya bu işi çalıştırır ve aralarında kilit ya da lider seçimi yoktur. Bu
/// bilinçli bir seçimdir: iki kopyanın aynı rezervasyonu aynı anda kapatmaya çalışması <b>zararsızdır</b>. Servis
/// her rezervasyonu ayrı <c>SaveChanges</c> ile, <c>RowVersion</c> koşuluyla yazar; ilk yazan kazanır, ikincisi
/// <c>DbUpdateConcurrencyException</c> alıp o rezervasyonu atlar. Koltuk iki kez bırakılmaz, sayaç iki kez artmaz.
/// Ayrıca doğruluk bu işe hiç bağlı değildir: süresi geçmiş tutma okuma ve satışta zaten boş sayılır; iş yalnızca
/// kayıtları toparlar. Gerekçe ve seçenekler: <c>docs/interview/10-arka-plan-isleri-ve-gozlemlenebilirlik.md</c>.
/// </remarks>
internal sealed partial class ReservationExpirationJob(
    IServiceScopeFactory scopeFactory,
    IOptions<ReservationExpirationJobOptions> options,
    TimeProvider timeProvider,
    ILogger<ReservationExpirationJob> logger) : PeriodicBackgroundJob(timeProvider, logger)
{
    private readonly ILogger _logger = logger;

    protected override string JobName => "reservation-expiration";

    protected override bool Enabled => options.Value.Enabled;

    protected override TimeSpan Interval => options.Value.Interval;

    protected override async Task<bool> RunOnceAsync(CancellationToken cancellationToken)
    {
        var batchSize = options.Value.BatchSize;

        await using var scope = scopeFactory.CreateAsyncScope();
        var expired = await scope.ServiceProvider.GetRequiredService<IReservationExpirationService>()
            .ExpireDueAsync(batchSize, cancellationToken);

        if (expired > 0)
        {
            LogExpired(_logger, expired);
        }

        // Tam parti geldiyse arkada bekleyen daha vardır; bir sonraki tiki beklemeden devam edilir.
        return expired >= batchSize;
    }

    [LoggerMessage(Level = LogLevel.Information, Message = "Süresi dolan {Count} rezervasyon kapatıldı ve koltukları bırakıldı.")]
    private static partial void LogExpired(ILogger logger, int count);
}
