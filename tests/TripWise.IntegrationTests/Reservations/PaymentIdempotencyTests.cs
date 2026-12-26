using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.AspNetCore.Hosting;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using TripWise.Application.Features.Payments;
using TripWise.Domain.Payments;
using TripWise.Domain.Reservations;
using TripWise.Domain.Trips;
using TripWise.Infrastructure.Payments;
using TripWise.IntegrationTests.Infrastructure;

namespace TripWise.IntegrationTests.Reservations;

/// <summary>
/// İdempotent ödemenin kanıtı. "Tek tahsilat" iddiası yalnızca kendi tablomuzdan değil, sahte sağlayıcının yaptığı
/// tahsilatların sayısından da doğrulanır: para tarafında gerçekten bir kez çekim olmalıdır.
/// </summary>
[Collection(IntegrationTestGroup.Name)]
public sealed class PaymentIdempotencyTests(TripWiseApiFactory factory) : BookingTestBase(factory)
{
    private const int ParallelRequests = 12;

    private static readonly int[] PaidSeats = [3, 4];
    private static readonly string[] DoubleClickLosingCodes = ["payment.in_progress", "payment.reservation_not_payable"];

    [Fact]
    public async Task Successful_payment_confirms_the_reservation_issues_tickets_and_writes_the_outbox_row()
    {
        var tripId = await FindTripAsync();
        var traveller = await NewTravellerAsync();
        var reservation = await HoldAndConfirmAsync(traveller.Client, tripId, 3, 4);
        var chargesBefore = Gateway.Charges.Count;

        var payment = await PayAsync(traveller.Client, reservation.Id);

        Assert.Equal(PaymentStatus.Succeeded, payment.Status);
        Assert.Equal(reservation.TotalAmount, payment.Amount);
        Assert.Equal("fake", payment.Provider);
        Assert.StartsWith("fake_ch_", payment.ProviderReference, StringComparison.Ordinal);

        // Rezervasyon kesinleşti, bilet numaraları üretildi, süre sınırı kalktı.
        Assert.Equal(ReservationStatus.Confirmed, payment.Reservation.Status);
        Assert.Null(payment.Reservation.ExpiresAt);
        Assert.NotNull(payment.Reservation.ConfirmedAt);
        Assert.Equal(
            [$"TW-{reservation.Pnr}-01", $"TW-{reservation.Pnr}-02"],
            payment.Reservation.Items.Select(i => i.TicketNumber).Order());

        // Koltuklar satıldı.
        var seats = await SeatRowsAsync(tripId);
        Assert.All(PaidSeats, n => Assert.Equal(TripSeatStatus.Sold, seats[n].Status));

        // Sağlayıcıda tam bir tahsilat, doğru tutarla.
        var charge = Assert.Single(Gateway.Charges.Skip(chargesBefore));
        Assert.Equal(reservation.TotalAmount, charge.Amount);
        Assert.Equal(payment.ProviderReference, charge.Reference);

        // Outbox satırı aynı transaction'da yazıldı; henüz işlenmedi (gönderen iş başka oturumda).
        var outbox = Assert.Single(await QueryDbAsync(db => db.OutboxMessages.AsNoTracking().ToListAsync(Ct)));
        Assert.Equal(TicketIssuedMessage.MessageType, outbox.Type);
        Assert.Null(outbox.ProcessedAt);

        var message = JsonSerializer.Deserialize<TicketIssuedMessage>(outbox.Payload, Json)!;
        Assert.Equal(reservation.Id, message.ReservationId);
        Assert.Equal(reservation.Pnr, message.Pnr);
        Assert.Equal(payment.PaymentId, message.PaymentId);
        Assert.Equal(reservation.ContactEmail, message.ContactEmail);

        // Kart bilgisi hiçbir yerde saklanmadı.
        var record = Assert.Single(await QueryDbAsync(db => db.IdempotencyRecords.AsNoTracking().ToListAsync(Ct)));
        Assert.DoesNotContain(FakeCards.Success, record.ResponseBody, StringComparison.Ordinal);
        Assert.DoesNotContain(FakeCards.Success, outbox.Payload, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Same_key_and_same_request_replays_the_stored_response_without_a_second_charge()
    {
        var tripId = await FindTripAsync();
        var traveller = await NewTravellerAsync();
        var reservation = await HoldAndConfirmAsync(traveller.Client, tripId, 8);
        var key = NewKey();
        var chargesBefore = Gateway.Charges.Count;

        var first = await PostPaymentAsync(traveller.Client, reservation.Id, key);
        var second = await PostPaymentAsync(traveller.Client, reservation.Id, key);

        // JSON'daki boşluk ve kart numarasındaki ayraç farkı "farklı istek" sayılmaz.
        var third = await PostPaymentAsync(traveller.Client, reservation.Id, key, Card("4242 4242 4242 4242"));

        Assert.Equal(HttpStatusCode.OK, first.StatusCode);
        Assert.Equal(HttpStatusCode.OK, second.StatusCode);
        Assert.Equal(HttpStatusCode.OK, third.StatusCode);

        Assert.False(first.Headers.Contains("Idempotent-Replayed"));
        Assert.Equal("true", second.Headers.GetValues("Idempotent-Replayed").Single());
        Assert.Equal("true", third.Headers.GetValues("Idempotent-Replayed").Single());

        // Yanıt gövdesi bayt bayt aynı.
        var firstBody = await first.Content.ReadAsStringAsync(Ct);
        Assert.Equal(firstBody, await second.Content.ReadAsStringAsync(Ct));
        Assert.Equal(firstBody, await third.Content.ReadAsStringAsync(Ct));

        // Tek tahsilat, tek ödeme satırı, tek outbox mesajı.
        Assert.Single(Gateway.Charges.Skip(chargesBefore));
        Assert.Equal(1, await QueryDbAsync(db => db.Payments.CountAsync(p => p.ReservationId == reservation.Id, Ct)));
        Assert.Equal(1, await QueryDbAsync(db => db.OutboxMessages.CountAsync(Ct)));
    }

    [Fact]
    public async Task Same_key_with_a_different_request_returns_422_and_charges_nothing_more()
    {
        var tripId = await FindTripAsync();
        var traveller = await NewTravellerAsync();
        var paid = await HoldAndConfirmAsync(traveller.Client, tripId, 1);
        var another = await HoldAndConfirmAsync(traveller.Client, tripId, 2);
        var key = NewKey();

        await PayAsync(traveller.Client, paid.Id, key);
        var chargesAfterFirst = Gateway.Charges.Count;

        // Aynı anahtar, farklı kart.
        var differentCard = await PostPaymentAsync(traveller.Client, paid.Id, key, Card(FakeCards.Slow));
        await AssertProblemAsync(differentCard, HttpStatusCode.UnprocessableEntity, "idempotency.key_reused");

        // Aynı anahtar, farklı rezervasyon.
        var differentReservation = await PostPaymentAsync(traveller.Client, another.Id, key);
        await AssertProblemAsync(differentReservation, HttpStatusCode.UnprocessableEntity, "idempotency.key_reused");

        Assert.Equal(chargesAfterFirst, Gateway.Charges.Count);
        Assert.Equal(ReservationStatus.PendingPayment, (await GetReservationAsync(traveller.Client, another.Id)).Status);

        // Anahtar kullanıcıya özeldir: başka bir kullanıcı aynı anahtarı kendi ödemesinde kullanabilir.
        var other = await NewTravellerAsync();
        var othersReservation = await HoldAndConfirmAsync(other.Client, tripId, 3);
        Assert.Equal(HttpStatusCode.OK, (await PostPaymentAsync(other.Client, othersReservation.Id, key)).StatusCode);
    }

    [Fact]
    public async Task Missing_or_malformed_idempotency_key_returns_400_before_anything_happens()
    {
        var tripId = await FindTripAsync();
        var traveller = await NewTravellerAsync();
        var reservation = await HoldAndConfirmAsync(traveller.Client, tripId, 1);
        var chargesBefore = Gateway.Charges.Count;

        foreach (var key in new string?[] { null, "   ", new string('k', 101), "bosluk var" })
        {
            var response = await PostPaymentAsync(traveller.Client, reservation.Id, key);

            Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
            Assert.True((await response.ReadProblemAsync()).GetProperty("errors").TryGetProperty("Idempotency-Key", out _));
        }

        // Geçersiz kart (Luhn tutmuyor) da 400'dür ve anahtarı yakmaz.
        var keyForRetry = NewKey();
        var badCard = await PostPaymentAsync(traveller.Client, reservation.Id, keyForRetry, Card("4242424242424241"));
        Assert.Equal(HttpStatusCode.BadRequest, badCard.StatusCode);

        Assert.Equal(chargesBefore, Gateway.Charges.Count);
        Assert.Equal(0, await QueryDbAsync(db => db.IdempotencyRecords.CountAsync(Ct)));

        Assert.Equal(HttpStatusCode.OK, (await PostPaymentAsync(traveller.Client, reservation.Id, keyForRetry)).StatusCode);
    }

    [Fact]
    public async Task Parallel_requests_with_the_same_key_charge_exactly_once()
    {
        var tripId = await FindTripAsync();
        var traveller = await NewTravellerAsync();
        var reservation = await HoldAndConfirmAsync(traveller.Client, tripId, 15, 16);
        var key = NewKey();
        var chargesBefore = Gateway.Charges.Count;

        // Yavaş kart: tahsilat ~1,5 sn sürer, böylece tüm istekler ilki bitmeden gelir (yarış penceresi açık kalır).
        var responses = await InParallelAsync(ParallelRequests, () => PostPaymentAsync(traveller.Client, reservation.Id, key, Card(FakeCards.Slow)));

        // Para: tam bir tahsilat.
        var charge = Assert.Single(Gateway.Charges.Skip(chargesBefore));
        Assert.Equal(reservation.TotalAmount, charge.Amount);

        // Yanıtlar: tahsil eden istek 200 alır; diğerleri ya "işlem sürüyor" (409) ya da bitmiş işlemin saklanan
        // yanıtını (200) alır. Başka hiçbir sonuç olamaz.
        var succeeded = responses.Where(r => r.StatusCode == HttpStatusCode.OK).ToList();
        Assert.NotEmpty(succeeded);

        foreach (var response in responses.Except(succeeded))
        {
            await AssertProblemAsync(response, HttpStatusCode.Conflict, "payment.in_progress");
        }

        var bodies = await Task.WhenAll(succeeded.Select(r => r.Content.ReadAsStringAsync(Ct)));
        Assert.Single(bodies.Distinct());
        Assert.Single(succeeded, r => !r.Headers.Contains("Idempotent-Replayed"));

        // Veritabanı: tek başarılı ödeme, başka ödeme satırı yok, tek outbox mesajı, rezervasyon kesinleşmiş.
        var payments = await QueryDbAsync(db => db.Payments.AsNoTracking().Where(p => p.ReservationId == reservation.Id).ToListAsync(Ct));
        Assert.Equal(PaymentStatus.Succeeded, Assert.Single(payments).Status);
        Assert.Equal(1, await QueryDbAsync(db => db.OutboxMessages.CountAsync(Ct)));
        Assert.Equal(ReservationStatus.Confirmed, (await GetReservationAsync(traveller.Client, reservation.Id)).Status);

        // 409 alan istemci aynı anahtarla yeniden denediğinde saklanan yanıtı alır; yine tahsilat olmaz.
        var retry = await PostPaymentAsync(traveller.Client, reservation.Id, key, Card(FakeCards.Slow));
        Assert.Equal(HttpStatusCode.OK, retry.StatusCode);
        Assert.Equal(bodies[0], await retry.Content.ReadAsStringAsync(Ct));
        Assert.Single(Gateway.Charges.Skip(chargesBefore));
    }

    [Fact]
    public async Task Parallel_requests_with_different_keys_for_one_reservation_charge_exactly_once()
    {
        // Çift tıklama: istemci her tıklamada yeni anahtar üretmiş. Idempotency kaydı bunu yakalayamaz;
        // "rezervasyon başına tek bekleyen ödeme" indeksi yakalar.
        var tripId = await FindTripAsync();
        var traveller = await NewTravellerAsync();
        var reservation = await HoldAndConfirmAsync(traveller.Client, tripId, 18);
        var chargesBefore = Gateway.Charges.Count;

        var responses = await InParallelAsync(ParallelRequests, () => PostPaymentAsync(traveller.Client, reservation.Id, NewKey(), Card(FakeCards.Slow)));

        Assert.Single(Gateway.Charges.Skip(chargesBefore));
        Assert.Single(responses, r => r.StatusCode == HttpStatusCode.OK);

        foreach (var response in responses.Where(r => r.StatusCode != HttpStatusCode.OK))
        {
            Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
            Assert.Contains(await ProblemCodeAsync(response), DoubleClickLosingCodes);
        }

        var payments = await QueryDbAsync(db => db.Payments.AsNoTracking().Where(p => p.ReservationId == reservation.Id).ToListAsync(Ct));
        Assert.Equal(PaymentStatus.Succeeded, Assert.Single(payments).Status);

        // Reddedilen isteklerin anahtarları yakılmadı: yalnızca tahsil eden isteğin kaydı kaldı.
        Assert.Equal(1, await QueryDbAsync(db => db.IdempotencyRecords.CountAsync(Ct)));
    }

    [Fact]
    public async Task Declined_card_returns_402_is_replayed_for_the_same_key_and_does_not_extend_the_hold()
    {
        var tripId = await FindTripAsync();
        var traveller = await NewTravellerAsync();
        var reservation = await HoldAndConfirmAsync(traveller.Client, tripId, 9);
        var key = NewKey();
        var chargesBefore = Gateway.Charges.Count;

        var declined = await PostPaymentAsync(traveller.Client, reservation.Id, key, Card(FakeCards.Declined));
        await AssertProblemAsync(declined, HttpStatusCode.PaymentRequired, "payment.declined");

        // Aynı anahtar aynı reddi döner; yeni ödeme denemesi açılmaz.
        var replayed = await PostPaymentAsync(traveller.Client, reservation.Id, key, Card(FakeCards.Declined));
        await AssertProblemAsync(replayed, HttpStatusCode.PaymentRequired, "payment.declined");
        Assert.Equal("true", replayed.Headers.GetValues("Idempotent-Replayed").Single());

        var failed = Assert.Single(await QueryDbAsync(db => db.Payments.AsNoTracking().Where(p => p.ReservationId == reservation.Id).ToListAsync(Ct)));
        Assert.Equal(PaymentStatus.Failed, failed.Status);
        Assert.StartsWith("card_declined", failed.FailureReason, StringComparison.Ordinal);

        // Rezervasyon ödeme bekliyor, süre aynı (başarısız ödeme süreyi uzatmaz), koltuk hâlâ tutulu.
        var after = await GetReservationAsync(traveller.Client, reservation.Id);
        Assert.Equal(ReservationStatus.PendingPayment, after.Status);
        Assert.Equal(reservation.ExpiresAt, after.ExpiresAt);
        Assert.Equal(TripSeatStatus.Held, (await SeatRowsAsync(tripId))[9].Status);
        Assert.Equal(chargesBefore, Gateway.Charges.Count);
        Assert.Equal(0, await QueryDbAsync(db => db.OutboxMessages.CountAsync(Ct)));

        // Yetersiz bakiye de 402.
        await AssertProblemAsync(
            await PostPaymentAsync(traveller.Client, reservation.Id, NewKey(), Card(FakeCards.InsufficientFunds)),
            HttpStatusCode.PaymentRequired,
            "payment.declined");

        // Başka kart + yeni anahtar: başarılı.
        Assert.Equal(HttpStatusCode.OK, (await PostPaymentAsync(traveller.Client, reservation.Id, NewKey())).StatusCode);
        Assert.Single(Gateway.Charges.Skip(chargesBefore));
    }

    [Fact]
    public async Task Gateway_timeout_returns_503_and_the_same_key_can_be_retried_without_a_double_charge()
    {
        // Sağlayıcı zaman aşımı kısaltılmış ikinci uygulama örneği (aynı veritabanı).
        await using var host = Factory.WithWebHostBuilder(builder => builder.UseSetting("Payments:GatewayTimeoutMilliseconds", "400"));
        var gateway = host.Services.GetRequiredService<FakePaymentGateway>();

        var tripId = await FindTripAsync();
        var traveller = await NewTravellerAsync(host);
        var reservation = await HoldAndConfirmAsync(traveller.Client, tripId, 5);

        // 1. Sağlayıcı hiç yanıt vermiyor ve tahsilat yok.
        var neverAnswers = await PostPaymentAsync(traveller.Client, reservation.Id, NewKey(), Card(FakeCards.Timeout));
        await AssertProblemAsync(neverAnswers, HttpStatusCode.ServiceUnavailable, "payment.gateway_timeout");

        Assert.Empty(gateway.Charges);
        Assert.Equal(0, await QueryDbAsync(db => db.IdempotencyRecords.CountAsync(Ct)));
        Assert.Equal(ReservationStatus.PendingPayment, (await GetReservationAsync(traveller.Client, reservation.Id)).Status);

        // 2. En kötü durum: tahsilat YAPILDI ama yanıt kayboldu. İstemci 503 alır ve sonucu bilmez.
        var key = NewKey();
        var lost = await PostPaymentAsync(traveller.Client, reservation.Id, key, Card(FakeCards.LostResponse));
        await AssertProblemAsync(lost, HttpStatusCode.ServiceUnavailable, "payment.gateway_timeout");

        Assert.Single(gateway.Charges);
        Assert.Equal(ReservationStatus.PendingPayment, (await GetReservationAsync(traveller.Client, reservation.Id)).Status);

        // 3. Aynı anahtarla yeniden deneme: sağlayıcı aynı tahsilatı döner (yeniden çekmez), rezervasyon kesinleşir.
        var retry = await PostPaymentAsync(traveller.Client, reservation.Id, key, Card(FakeCards.LostResponse));
        Assert.Equal(HttpStatusCode.OK, retry.StatusCode);

        var payment = (await retry.Content.ReadFromJsonAsync<PaymentDto>(Json, Ct))!;
        var charge = Assert.Single(gateway.Charges);

        Assert.Equal(charge.Reference, payment.ProviderReference);
        Assert.Equal(ReservationStatus.Confirmed, payment.Reservation.Status);

        // Ödeme denemeleri: iki zaman aşımı (Failed) + bir başarılı.
        var statuses = await QueryDbAsync(db => db.Payments.AsNoTracking().Where(p => p.ReservationId == reservation.Id).Select(p => p.Status).ToListAsync(Ct));
        Assert.Equal(2, statuses.Count(s => s == PaymentStatus.Failed));
        Assert.Equal(1, statuses.Count(s => s == PaymentStatus.Succeeded));
    }

    [Fact]
    public async Task Abandoned_in_progress_record_is_taken_over_after_the_processing_timeout()
    {
        // Süreç, anahtarı sahiplendikten sonra çökmüş gibi: yanıtı olmayan eski bir kayıt ve bekleyen bir ödeme kalmış.
        var tripId = await FindTripAsync();
        var traveller = await NewTravellerAsync();
        var reservation = await HoldAndConfirmAsync(traveller.Client, tripId, 6);
        var key = NewKey();
        var card = new PayReservationRequest(FakeCards.Success, "AYSE YOLCU", 12, DateTime.UtcNow.Year + 2, "123");

        async Task SeedCrashedAttemptAsync(DateTime createdAt)
        {
            await QueryDbAsync(async db =>
            {
                db.IdempotencyRecords.Add(new IdempotencyRecord
                {
                    UserId = traveller.UserId,
                    Key = key,
                    RequestHash = PaymentRequestHash.Compute(reservation.Id, card),
                    RequestPath = $"/api/reservations/{reservation.Id}/payments",
                    CreatedAt = createdAt,
                });
                db.Payments.Add(new Payment(reservation.Id, reservation.TotalAmount, "fake", createdAt));
                return await db.SaveChangesAsync(Ct);
            });
        }

        // Kayıt tazeyken (sahibi yaşıyor olabilir) yeni istek beklemeye alınır.
        await SeedCrashedAttemptAsync(DateTime.UtcNow.AddSeconds(-5));
        await AssertProblemAsync(await PostPaymentAsync(traveller.Client, reservation.Id, key), HttpStatusCode.Conflict, "payment.in_progress");

        // Kayıt ve bekleyen ödeme işlem zaman aşımından (60 sn) eski: işlem devralınır ve tamamlanır.
        var stale = DateTime.UtcNow.AddMinutes(-5);
        await QueryDbAsync(async db =>
        {
            await db.IdempotencyRecords.ExecuteUpdateAsync(s => s.SetProperty(r => r.CreatedAt, stale), Ct);
            return await db.Payments.ExecuteUpdateAsync(s => s.SetProperty(p => p.CreatedAt, stale), Ct);
        });

        var chargesBefore = Gateway.Charges.Count;
        var response = await PostPaymentAsync(traveller.Client, reservation.Id, key);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Single(Gateway.Charges.Skip(chargesBefore));

        var payments = await QueryDbAsync(db => db.Payments.AsNoTracking().Where(p => p.ReservationId == reservation.Id).ToListAsync(Ct));
        Assert.Equal(2, payments.Count);
        Assert.Equal("abandoned", Assert.Single(payments, p => p.Status == PaymentStatus.Failed).FailureReason);
        Assert.Single(payments, p => p.Status == PaymentStatus.Succeeded);
    }

    [Fact]
    public async Task Charge_is_refunded_when_the_seat_is_lost_while_the_gateway_call_is_in_flight()
    {
        var tripId = await FindTripAsync();
        var traveller = await NewTravellerAsync();
        var thief = await NewTravellerAsync();
        var reservation = await HoldAndConfirmAsync(traveller.Client, tripId, 14);
        var key = NewKey();
        var chargesBefore = Gateway.Charges.Count;
        var refundsBefore = Gateway.Refunds.Count;

        // Ödeme başlar (yavaş kart, ~1,5 sn sağlayıcıda bekler)...
        var paying = PostPaymentAsync(traveller.Client, reservation.Id, key, Card(FakeCards.Slow));
        await Task.Delay(500, Ct);

        // ...ve tahsilat sürerken koltuk başkasına geçer (tutma süresi tam bu arada dolmuş ve koltuk yeniden tutulmuş
        // gibi). Satır değiştiği için RowVersion ilerler.
        var seatId = reservation.Items[0].TripSeatId;
        var heldUntil = DateTime.UtcNow.AddMinutes(10);
        await QueryDbAsync(db => db.TripSeats.Where(s => s.Id == seatId)
            .ExecuteUpdateAsync(s => s.SetProperty(x => x.HeldByUserId, thief.UserId).SetProperty(x => x.HeldUntil, heldUntil), Ct));

        var response = await paying;

        // Satış yazılamadı; kullanıcıya açık bir hata döner.
        await AssertProblemAsync(response, HttpStatusCode.Conflict, "payment.reservation_changed");

        // Para çekildi ve TAMAMI iade edildi.
        var charge = Assert.Single(Gateway.Charges.Skip(chargesBefore));
        var refund = Assert.Single(Gateway.Refunds.Skip(refundsBefore));
        Assert.Equal(charge.Reference, refund.ChargeReference);
        Assert.Equal(charge.Amount, refund.Amount);

        var payment = Assert.Single(await QueryDbAsync(db => db.Payments.AsNoTracking().Where(p => p.ReservationId == reservation.Id).ToListAsync(Ct)));
        Assert.Equal(PaymentStatus.Refunded, payment.Status);
        Assert.Equal(payment.Amount, payment.RefundedAmount);

        // Hiçbir şey yarım yazılmadı: rezervasyon kesinleşmedi, bilet yok, outbox boş, koltuk yeni sahibinde.
        var after = await QueryDbAsync(db => db.Reservations.AsNoTracking().Include(r => r.Items).SingleAsync(r => r.Id == reservation.Id, Ct));
        Assert.Equal(ReservationStatus.PendingPayment, after.Status);
        Assert.All(after.Items, i => Assert.Null(i.TicketNumber));
        Assert.Equal(0, await QueryDbAsync(db => db.OutboxMessages.CountAsync(Ct)));
        Assert.Equal(thief.UserId, (await SeatRowsAsync(tripId))[14].HeldByUserId);

        // Sonuç saklandı: aynı anahtar aynı yanıtı döner, yeniden tahsilat ya da iade olmaz.
        var replay = await PostPaymentAsync(traveller.Client, reservation.Id, key, Card(FakeCards.Slow));
        await AssertProblemAsync(replay, HttpStatusCode.Conflict, "payment.reservation_changed");
        Assert.Single(Gateway.Charges.Skip(chargesBefore));
        Assert.Single(Gateway.Refunds.Skip(refundsBefore));
    }

    [Fact]
    public async Task Payment_is_refused_for_reservations_that_are_not_awaiting_payment_or_not_owned()
    {
        var tripId = await FindTripAsync();
        var traveller = await NewTravellerAsync();
        var other = await NewTravellerAsync();
        var chargesBefore = Gateway.Charges.Count;

        // Taslak (henüz onaylanmamış).
        var draft = await HoldAsync(traveller.Client, tripId, 1);
        await AssertProblemAsync(await PostPaymentAsync(traveller.Client, draft.Id, NewKey()), HttpStatusCode.Conflict, "payment.reservation_not_payable");

        // Başkasının rezervasyonu ve olmayan rezervasyon.
        var pending = await ConfirmAsync(traveller.Client, draft);
        await AssertProblemAsync(await PostPaymentAsync(other.Client, pending.Id, NewKey()), HttpStatusCode.NotFound, "reservation.not_found");
        await AssertProblemAsync(await PostPaymentAsync(traveller.Client, Guid.NewGuid(), NewKey()), HttpStatusCode.NotFound, "reservation.not_found");

        // Zaten ödenmiş (yeni anahtarla).
        await PayAsync(traveller.Client, pending.Id);
        await AssertProblemAsync(await PostPaymentAsync(traveller.Client, pending.Id, NewKey()), HttpStatusCode.Conflict, "payment.reservation_not_payable");

        // Süresi dolmuş.
        var expired = await HoldAndConfirmAsync(traveller.Client, tripId, 2);
        await ExpireHoldAsync(expired);
        await AssertProblemAsync(await PostPaymentAsync(traveller.Client, expired.Id, NewKey()), HttpStatusCode.Conflict, "reservation.expired");

        // Reddedilen isteklerin hiçbiri tahsilat yapmadı ve anahtar yakmadı.
        Assert.Single(Gateway.Charges.Skip(chargesBefore));
        Assert.Equal(1, await QueryDbAsync(db => db.IdempotencyRecords.CountAsync(Ct)));
    }

    private static async Task<List<HttpResponseMessage>> InParallelAsync(int count, Func<Task<HttpResponseMessage>> send)
    {
        var start = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);

        var tasks = Enumerable.Range(0, count).Select(_ => Task.Run(async () =>
        {
            await start.Task;
            return await send();
        })).ToList();

        start.SetResult();
        return [.. await Task.WhenAll(tasks)];
    }
}
