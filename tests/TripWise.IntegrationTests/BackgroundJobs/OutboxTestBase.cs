using System.Globalization;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using TripWise.Domain.Messaging;
using TripWise.Infrastructure.Outbox;
using TripWise.IntegrationTests.Infrastructure;
using TripWise.IntegrationTests.Reservations;

namespace TripWise.IntegrationTests.BackgroundJobs;

/// <summary>
/// Outbox testlerinin ortak tabanı. Her test kendi sahte SMTP sunucusunu açar ve API'nin, SMTP ayarı o sunucuya
/// çevrilmiş bir kopyasını başlatır ("API kopyası" = aynı veritabanına bağlı ikinci bir uygulama örneği). Arka plan
/// döngüsü kapalıdır; testler işleyiciyi tur tur kendileri çalıştırır, böylece her adımdan sonra satırın durumuna
/// bakılabilir.
/// </summary>
public abstract class OutboxTestBase(TripWiseApiFactory factory) : BookingTestBase(factory)
{
    /// <summary>API'nin, e-postaları verilen porta gönderen kopyası.</summary>
    protected WebApplicationFactory<Program> StartReplica(int smtpPort, params (string Key, string Value)[] settings) =>
        Factory.WithWebHostBuilder(builder =>
        {
            builder.UseSetting("Smtp:Host", "127.0.0.1");
            builder.UseSetting("Smtp:Port", smtpPort.ToString(CultureInfo.InvariantCulture));
            builder.UseSetting("Smtp:TimeoutMilliseconds", "5000");

            foreach (var (key, value) in settings)
            {
                builder.UseSetting(key, value);
            }
        });

    /// <summary>Tek tur: bekleyen mesajlardan bir parti alır ve işler. Alınan mesaj sayısını döner.</summary>
    private protected static Task<int> ProcessOnceAsync(WebApplicationFactory<Program> replica) =>
        replica.Services.GetRequiredService<OutboxProcessor>().ProcessBatchAsync(Ct);

    /// <summary>Kuyruk boşalana kadar tur atar; toplam alınan mesaj sayısını döner.</summary>
    private protected static async Task<int> DrainAsync(WebApplicationFactory<Program> replica)
    {
        var total = 0;

        while (await ProcessOnceAsync(replica) is > 0 and var claimed)
        {
            total += claimed;
        }

        return total;
    }

    protected Task<List<OutboxMessage>> OutboxRowsAsync() =>
        QueryDbAsync(db => db.OutboxMessages.AsNoTracking().OrderBy(m => m.OccurredAt).ThenBy(m => m.Id).ToListAsync(Ct));

    protected async Task<OutboxMessage> SingleOutboxRowAsync() => Assert.Single(await OutboxRowsAsync());

    /// <summary>
    /// Bekleme süresinin dolmasını beklemek yerine satırın bir sonraki deneme zamanını geçmişe çeker: "bekleme
    /// bitti" durumunun veritabanındaki karşılığı budur.
    /// </summary>
    protected Task MakeDueAsync() =>
        QueryDbAsync(db => db.OutboxMessages
            .Where(m => m.ProcessedAt == null && m.FailedAt == null)
            .ExecuteUpdateAsync(s => s.SetProperty(m => m.NextAttemptAt, DateTime.UtcNow.AddSeconds(-1)), Ct));

    /// <summary>Bir koltuk tutar, onaylar ve öder; bilet e-postası kuyruğa girmiş olur.</summary>
    protected static async Task<Application.Features.Payments.PaymentDto> BuyTicketAsync(Traveller traveller, Guid tripId, params int[] seatNumbers)
    {
        var pending = await HoldAndConfirmAsync(traveller.Client, tripId, seatNumbers);
        return await PayAsync(traveller.Client, pending.Id);
    }
}
