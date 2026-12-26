using System.Collections.Concurrent;
using System.Diagnostics.Metrics;
using System.Net;
using TripWise.Application.Common.Telemetry;
using TripWise.Infrastructure.Payments;
using TripWise.IntegrationTests.BackgroundJobs;
using TripWise.IntegrationTests.Infrastructure;

namespace TripWise.IntegrationTests.Observability;

/// <summary>
/// Özel metrikler gerçek akışta doğru yerde ve doğru etiketle artıyor mu? Ölçümler, OpenTelemetry'nin de kullandığı
/// <see cref="MeterListener"/> ile süreç içinde dinlenir (dışa aktarıcı ya da Grafana gerekmez).
/// </summary>
[Collection(IntegrationTestGroup.Name)]
public sealed class BookingMetricsTests(TripWiseApiFactory factory) : OutboxTestBase(factory)
{
    [Fact]
    public async Task Holds_conflicts_payments_replays_and_releases_are_counted_with_their_tags()
    {
        var tripId = await FindTripAsync();
        var traveller = await NewTravellerAsync();
        var rival = await NewTravellerAsync();

        using var metrics = new MetricRecorder();

        // İki koltuk tutulur; rakip aynı koltuğu ister ve 409 alır.
        var pending = await HoldAndConfirmAsync(traveller.Client, tripId, 1, 2);
        Assert.Equal(HttpStatusCode.Conflict, (await PostHoldAsync(rival.Client, tripId, 2, 3)).StatusCode);

        Assert.Equal(2, metrics.Sum("tripwise.seats.held", ("source", "web")));
        Assert.Equal(1, metrics.Sum("tripwise.seat_holds.conflicts", ("reason", "seat_unavailable")));

        // Reddedilen kart, yanıt vermeyen sağlayıcı, başarılı ödeme ve aynı anahtarla yeniden oynatma.
        Assert.Equal(HttpStatusCode.PaymentRequired, (await PostPaymentAsync(traveller.Client, pending.Id, NewKey(), Card(FakeCards.Declined))).StatusCode);
        Assert.Equal(HttpStatusCode.ServiceUnavailable, (await PostPaymentAsync(traveller.Client, pending.Id, NewKey(), Card(FakeCards.Timeout))).StatusCode);

        var key = NewKey();
        await PayAsync(traveller.Client, pending.Id, key);
        Assert.Equal(HttpStatusCode.OK, (await PostPaymentAsync(traveller.Client, pending.Id, key)).StatusCode);

        // Zaten ödenmiş rezervasyon için yeni anahtarla istek: tahsilata gitmeden reddedilir.
        Assert.Equal(HttpStatusCode.Conflict, (await PostPaymentAsync(traveller.Client, pending.Id, NewKey())).StatusCode);

        Assert.Equal(1, metrics.Sum("tripwise.payments", ("outcome", "declined")));
        Assert.Equal(1, metrics.Sum("tripwise.payments", ("outcome", "timeout")));
        Assert.Equal(1, metrics.Sum("tripwise.payments", ("outcome", "succeeded")));
        Assert.Equal(1, metrics.Sum("tripwise.payments", ("outcome", "rejected")));
        Assert.Equal(1, metrics.Sum("tripwise.payments.idempotent_replays"));

        // Yeniden oynatılan yanıt yeni bir ödeme sonucu sayılmaz: toplam deneme 4, 5 değil.
        Assert.Equal(4, metrics.Sum("tripwise.payments"));

        // Sağlayıcıya üç çağrı gitti (ret, zaman aşımı, başarı); her birinin süresi ölçüldü.
        Assert.Equal(3, metrics.Count("tripwise.payments.gateway.duration"));

        // İptal: iki satılmış koltuk bırakılır.
        Assert.Equal(HttpStatusCode.OK, (await traveller.Client.PostAsync($"/api/reservations/{pending.Id}/cancel", null, Ct)).StatusCode);
        Assert.Equal(2, metrics.Sum("tripwise.seats.released", ("reason", "cancelled")));
    }

    [Fact]
    public async Task Outbox_delivery_records_outcome_and_lag_per_message_type()
    {
        await using var smtp = new FakeSmtpServer { OnData = attempt => attempt == 1 ? new SmtpReply(451, "4.3.0 Busy") : FakeSmtpServer.Accepted };
        await using var replica = StartReplica(smtp.Port);

        var traveller = await NewTravellerAsync();
        await BuyTicketAsync(traveller, await FindTripAsync(), 1);

        using var metrics = new MetricRecorder();

        await ProcessOnceAsync(replica);
        await MakeDueAsync();
        await ProcessOnceAsync(replica);

        Assert.Equal(1, metrics.Sum("tripwise.outbox.messages", ("type", "ticket.issued"), ("outcome", "retried")));
        Assert.Equal(1, metrics.Sum("tripwise.outbox.messages", ("type", "ticket.issued"), ("outcome", "sent")));
        Assert.Equal(0, metrics.Sum("tripwise.outbox.messages", ("outcome", "failed")));

        // Gecikme: mesajın yazılmasından gönderilmesine kadar geçen süre (saniye), gönderilen mesaj başına bir ölçüm.
        var lag = Assert.Single(metrics.Values("tripwise.outbox.delivery.lag"));
        Assert.InRange(lag, 0, 60);
    }

    /// <summary>"TripWise" ölçerinin ölçümlerini toplar; testin başında oluşturulur, böylece yalnızca testin ürettiği farkı görür.</summary>
    private sealed class MetricRecorder : IDisposable
    {
        private readonly MeterListener _listener = new();
        private readonly ConcurrentQueue<(string Name, double Value, KeyValuePair<string, object?>[] Tags)> _measurements = new();

        public MetricRecorder()
        {
            _listener.InstrumentPublished = (instrument, listener) =>
            {
                // Gözlemlenebilir ölçerler (kuyruk boyu) itilmez, sorulur; burada yalnızca sayaç ve histogramlar dinlenir.
                if (instrument.Meter.Name == TripWiseTelemetry.SourceName && !instrument.IsObservable)
                {
                    listener.EnableMeasurementEvents(instrument);
                }
            };

            _listener.SetMeasurementEventCallback<long>((instrument, value, tags, _) => _measurements.Enqueue((instrument.Name, value, tags.ToArray())));
            _listener.SetMeasurementEventCallback<double>((instrument, value, tags, _) => _measurements.Enqueue((instrument.Name, value, tags.ToArray())));
            _listener.Start();
        }

        public double Sum(string name, params (string Key, string Value)[] tags) => Matching(name, tags).Sum(m => m.Value);

        public int Count(string name) => Matching(name, []).Count();

        public List<double> Values(string name) => [.. Matching(name, []).Select(m => m.Value)];

        public void Dispose() => _listener.Dispose();

        private IEnumerable<(string Name, double Value, KeyValuePair<string, object?>[] Tags)> Matching(string name, (string Key, string Value)[] tags) =>
            _measurements.Where(m => m.Name == name && tags.All(tag => m.Tags.Any(t => t.Key == tag.Key && Equals(t.Value, tag.Value))));
    }
}
