using System.Diagnostics;
using System.Net;
using System.Net.Http.Json;
using System.Text.RegularExpressions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using TripWise.Application.Common.Telemetry;
using TripWise.Application.Features.Notifications;
using TripWise.Application.Features.Payments;
using TripWise.Application.Features.Reservations;
using TripWise.Domain.Messaging;
using TripWise.Infrastructure.Outbox;
using TripWise.IntegrationTests.Infrastructure;

namespace TripWise.IntegrationTests.BackgroundJobs;

/// <summary>
/// Outbox processor and ticket e-mail: real SQL Server, real SMTP conversation (in-test server). Claims
/// proven: the e-mail goes out with the right content; two processors do not send the same row twice; on a transient error it is
/// retried with increasing backoff; on a permanent error the row is marked and never retried; a crashed processor's row is not lost.
/// </summary>
[Collection(IntegrationTestGroup.Name)]
public sealed partial class OutboxDeliveryTests(TripWiseApiFactory factory) : OutboxTestBase(factory)
{
    [Fact]
    public async Task Paid_reservation_sends_a_turkish_ticket_email_with_pnr_trip_seats_and_ticket_numbers()
    {
        await using var smtp = new FakeSmtpServer();
        await using var replica = StartReplica(smtp.Port);

        var tripId = await FindTripAsync();
        var traveller = await NewTravellerAsync();
        var payment = await BuyTicketAsync(traveller, tripId, 7, 8);
        var reservation = payment.Reservation;

        Assert.Equal(1, await DrainAsync(replica));

        var email = Assert.Single(smtp.Emails);
        Assert.Equal(reservation.ContactEmail, email.To);
        Assert.Equal("bilet@tripwise.local", email.From);
        Assert.StartsWith($"Biletiniz hazır: {reservation.Pnr}", email.Subject, StringComparison.Ordinal);

        // PNR, trip, seat and ticket numbers are in both the plain-text and the HTML body; Turkish characters intact.
        foreach (var body in new[] { email.TextBody, WebUtility.HtmlDecode(email.HtmlBody) })
        {
            Assert.Contains(reservation.Pnr, body, StringComparison.Ordinal);
            Assert.Contains($"{reservation.Trip.Origin.City} → {reservation.Trip.Destination.City}", body, StringComparison.Ordinal);
            Assert.Contains(reservation.Trip.Company.Name, body, StringComparison.Ordinal);
            Assert.Contains("Kalkış", body, StringComparison.Ordinal);
            Assert.Contains("Ayşe Yolcu7", body, StringComparison.Ordinal);

            Assert.All(reservation.Items, item =>
            {
                Assert.NotNull(item.TicketNumber);
                Assert.Contains(item.TicketNumber, body, StringComparison.Ordinal);
            });
        }

        Assert.Contains("Koltuk 7", email.TextBody, StringComparison.Ordinal);
        Assert.Contains("Koltuk 8", email.TextBody, StringComparison.Ordinal);

        // The Message-ID is derived from the outbox row: if the same row is sent again it carries the same id.
        var row = await SingleOutboxRowAsync();
        Assert.Equal($"{row.Id:N}@outbox.tripwise.local", email.MessageId);

        Assert.NotNull(row.ProcessedAt);
        Assert.Null(row.FailedAt);
        Assert.Null(row.LastError);
        Assert.Equal(1, row.Attempts);

        // A processed row is not picked up again.
        Assert.Equal(0, await ProcessOnceAsync(replica));
        Assert.Single(smtp.Emails);
    }

    [Fact]
    public async Task Cancelling_a_paid_reservation_sends_a_cancellation_email_with_the_refund_and_unpaid_cancellation_sends_nothing()
    {
        await using var smtp = new FakeSmtpServer();
        await using var replica = StartReplica(smtp.Port);

        // Ege Yıldızı, 30 hours before departure: 10% deduction (docs/policies/ege-yildizi-iade-iptal.md).
        var tripId = await FindTripAsync("ege-yildizi", minHoursAhead: 40);
        await SetDepartureAsync(tripId, 30);

        var traveller = await NewTravellerAsync();
        var paid = (await BuyTicketAsync(traveller, tripId, 3)).Reservation;
        var draft = await HoldAsync(traveller.Client, tripId, 4);

        await DrainAsync(replica);

        // Cancelling an unpaid draft produces no e-mail: it has neither a ticket nor a refund.
        Assert.Equal(HttpStatusCode.OK, (await traveller.Client.PostAsync($"/api/reservations/{draft.Id}/cancel", null, Ct)).StatusCode);
        Assert.Single(await OutboxRowsAsync());

        var response = await traveller.Client.PostAsync($"/api/reservations/{paid.Id}/cancel", null, Ct);
        var cancellation = (await response.Content.ReadFromJsonAsync<ReservationCancellationDto>(Json, Ct))!;

        var row = Assert.Single(await OutboxRowsAsync(), m => m.Type == ReservationCancelledMessage.MessageType);
        Assert.Null(row.ProcessedAt);

        Assert.Equal(1, await DrainAsync(replica));

        var email = Assert.Single(smtp.Emails, e => e.Subject.StartsWith("Rezervasyonunuz iptal edildi", StringComparison.Ordinal));
        Assert.Equal(paid.ContactEmail, email.To);
        Assert.Contains(paid.Pnr, email.Subject, StringComparison.Ordinal);
        Assert.Contains(paid.Pnr, email.TextBody, StringComparison.Ordinal);
        Assert.Contains("Koltuk 3", email.TextBody, StringComparison.Ordinal);
        Assert.Contains(paid.Items[0].TicketNumber!, email.TextBody, StringComparison.Ordinal);
        Assert.Contains("Kesinti (%10)", email.TextBody, StringComparison.Ordinal);

        // The refund amount in the e-mail is the same as the amount in the cancellation response (fixed at cancellation time).
        Assert.Contains($"İade tutarı: {FormatMoney(cancellation.Refund!.RefundAmount)}", email.TextBody, StringComparison.Ordinal);
        Assert.Equal(2, smtp.Emails.Count);
    }

    [Fact]
    public async Task Two_api_replicas_processing_in_parallel_send_each_message_exactly_once()
    {
        const int Messages = 8;

        await using var smtp = new FakeSmtpServer { Delay = TimeSpan.FromMilliseconds(120) };

        // Small batch: so the replicas drain the queue together, interleaved.
        await using var first = StartReplica(smtp.Port, ("Jobs:Outbox:BatchSize", "2"));
        await using var second = StartReplica(smtp.Port, ("Jobs:Outbox:BatchSize", "2"));

        var tripId = await FindTripAsync();
        var traveller = await NewTravellerAsync();

        for (var seat = 1; seat <= Messages; seat++)
        {
            await BuyTicketAsync(traveller, tripId, seat);
        }

        // Two concurrent loops in each replica: four processors race for the same queue.
        var claimed = await Task.WhenAll(
            Task.Run(() => DrainAsync(first), Ct),
            Task.Run(() => DrainAsync(first), Ct),
            Task.Run(() => DrainAsync(second), Ct),
            Task.Run(() => DrainAsync(second), Ct));

        // Each row was taken by exactly one processor and each e-mail went out exactly once.
        Assert.Equal(Messages, claimed.Sum());
        Assert.Equal(Messages, smtp.DataAttempts);
        Assert.Equal(Messages, smtp.Emails.Select(e => e.MessageId).Distinct().Count());

        // The work was really shared (no single processor took everything); otherwise the test would not have exercised the race.
        Assert.True(claimed.Count(c => c > 0) >= 2, $"İşleyiciler arası dağılım: {string.Join(", ", claimed)}");

        Assert.All(await OutboxRowsAsync(), row =>
        {
            Assert.NotNull(row.ProcessedAt);
            Assert.Equal(1, row.Attempts);
        });
    }

    [Fact]
    public async Task Concurrent_claims_never_hand_the_same_row_to_two_claimers()
    {
        const int Rows = 60;
        var now = DateTime.UtcNow;

        await QueryDbAsync(async db =>
        {
            db.OutboxMessages.AddRange(Enumerable.Range(0, Rows).Select(i => new OutboxMessage
            {
                Type = "test.claim",
                Payload = "{}",
                OccurredAt = now.AddSeconds(-Rows + i),
            }));

            return await db.SaveChangesAsync(Ct);
        });

        // 12 concurrent claims, each on its own connection (separate scope = separate DbContext).
        var batches = await Task.WhenAll(Enumerable.Range(0, 12).Select(_ => Task.Run(
            async () =>
            {
                await using var scope = Factory.Services.CreateAsyncScope();
                return await scope.ServiceProvider.GetRequiredService<OutboxStore>().ClaimAsync(10, now, now.AddMinutes(2), Ct);
            },
            Ct)));

        var ids = batches.SelectMany(batch => batch).Select(m => m.Id).ToList();

        Assert.Equal(Rows, ids.Count);
        Assert.Equal(Rows, ids.Distinct().Count());
        Assert.All(await OutboxRowsAsync(), row => Assert.Equal(1, row.Attempts));
    }

    [Fact]
    public async Task Transient_smtp_failure_is_retried_with_a_growing_delay_and_then_delivered_once()
    {
        // On the first two attempts the server returns a transient error (4xx), on the third it accepts.
        await using var smtp = new FakeSmtpServer
        {
            OnData = attempt => attempt <= 2 ? new SmtpReply(451, "4.3.0 Mailbox busy, try again later") : FakeSmtpServer.Accepted,
        };
        await using var replica = StartReplica(smtp.Port);

        var traveller = await NewTravellerAsync();
        await BuyTicketAsync(traveller, await FindTripAsync(), 1);

        // Attempt 1: transient error. The row is waiting, the next attempt is in ~10 s.
        var before = DateTime.UtcNow;
        Assert.Equal(1, await ProcessOnceAsync(replica));

        var afterFirst = await SingleOutboxRowAsync();
        Assert.Null(afterFirst.ProcessedAt);
        Assert.Null(afterFirst.FailedAt);
        Assert.Equal(1, afterFirst.Attempts);
        Assert.Contains("451", afterFirst.LastError, StringComparison.Ordinal);
        AssertDelay(TimeSpan.FromSeconds(10), afterFirst.NextAttemptAt, before);

        // The row is not picked up before the backoff elapses: no new connection reaches the server.
        Assert.Equal(0, await ProcessOnceAsync(replica));
        Assert.Equal(1, smtp.DataAttempts);

        // Attempt 2: transient error again. The backoff doubles (~20 s).
        await MakeDueAsync();
        before = DateTime.UtcNow;
        Assert.Equal(1, await ProcessOnceAsync(replica));

        var afterSecond = await SingleOutboxRowAsync();
        Assert.Equal(2, afterSecond.Attempts);
        Assert.Null(afterSecond.ProcessedAt);
        AssertDelay(TimeSpan.FromSeconds(20), afterSecond.NextAttemptAt, before);

        // Attempt 3: sent.
        await MakeDueAsync();
        Assert.Equal(1, await ProcessOnceAsync(replica));

        var delivered = await SingleOutboxRowAsync();
        Assert.NotNull(delivered.ProcessedAt);
        Assert.Null(delivered.LastError);
        Assert.Null(delivered.NextAttemptAt);
        Assert.Equal(3, delivered.Attempts);

        Assert.Equal(3, smtp.DataAttempts);
        Assert.Single(smtp.Emails);
    }

    [Fact]
    public async Task Unreachable_smtp_server_is_a_transient_failure()
    {
        // The server is started and stopped: the port is real but nothing is listening (connection refused).
        int closedPort;

        await using (var closed = new FakeSmtpServer())
        {
            closedPort = closed.Port;
        }

        await using var replica = StartReplica(closedPort);

        var traveller = await NewTravellerAsync();
        await BuyTicketAsync(traveller, await FindTripAsync(), 1);

        Assert.Equal(1, await ProcessOnceAsync(replica));

        var row = await SingleOutboxRowAsync();
        Assert.Null(row.ProcessedAt);
        Assert.Null(row.FailedAt);
        Assert.NotNull(row.NextAttemptAt);
        Assert.Contains("SMTP sunucusuna ulaşılamadı", row.LastError, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Permanent_smtp_rejection_marks_the_row_failed_and_it_is_never_retried()
    {
        await using var smtp = new FakeSmtpServer { OnData = _ => new SmtpReply(554, "5.7.1 Message rejected") };
        await using var replica = StartReplica(smtp.Port);

        var traveller = await NewTravellerAsync();
        var tripId = await FindTripAsync();
        await BuyTicketAsync(traveller, tripId, 1);

        Assert.Equal(1, await ProcessOnceAsync(replica));

        var row = await SingleOutboxRowAsync();
        Assert.NotNull(row.FailedAt);
        Assert.Null(row.ProcessedAt);
        Assert.Null(row.NextAttemptAt);
        Assert.Equal(1, row.Attempts);
        Assert.Contains("554", row.LastError, StringComparison.Ordinal);

        // A permanent error is not retried; the row is not picked up even as time passes.
        await MakeDueAsync();
        Assert.Equal(0, await ProcessOnceAsync(replica));
        Assert.Equal(1, smtp.DataAttempts);
        Assert.Empty(smtp.Emails);

        // A poison message does not block the queue: a message that arrives later is processed.
        smtp.OnData = _ => FakeSmtpServer.Accepted;
        await BuyTicketAsync(traveller, tripId, 2);

        Assert.Equal(1, await ProcessOnceAsync(replica));
        Assert.Single(smtp.Emails);
    }

    [Fact]
    public async Task Message_that_keeps_failing_is_marked_failed_after_the_attempt_limit()
    {
        await using var smtp = new FakeSmtpServer { OnData = _ => new SmtpReply(451, "4.3.0 Try again later") };
        await using var replica = StartReplica(smtp.Port, ("Jobs:Outbox:MaxAttempts", "3"));

        var traveller = await NewTravellerAsync();
        await BuyTicketAsync(traveller, await FindTripAsync(), 1);

        for (var attempt = 1; attempt <= 3; attempt++)
        {
            await MakeDueAsync();
            Assert.Equal(1, await ProcessOnceAsync(replica));
        }

        var row = await SingleOutboxRowAsync();
        Assert.Equal(3, row.Attempts);
        Assert.NotNull(row.FailedAt);
        Assert.Contains("451", row.LastError, StringComparison.Ordinal);

        await MakeDueAsync();
        Assert.Equal(0, await ProcessOnceAsync(replica));
        Assert.Equal(3, smtp.DataAttempts);
    }

    [Fact]
    public async Task Unknown_type_and_unreadable_payload_fail_immediately_without_blocking_the_rest()
    {
        await using var smtp = new FakeSmtpServer();
        await using var replica = StartReplica(smtp.Port);

        var traveller = await NewTravellerAsync();
        var earlier = DateTime.UtcNow.AddMinutes(-5);

        await QueryDbAsync(async db =>
        {
            db.OutboxMessages.Add(new OutboxMessage { Type = "no.such.type", Payload = "{}", OccurredAt = earlier });
            db.OutboxMessages.Add(new OutboxMessage { Type = TicketIssuedMessage.MessageType, Payload = "{ bozuk json", OccurredAt = earlier.AddSeconds(1) });
            db.OutboxMessages.Add(new OutboxMessage
            {
                Type = TicketIssuedMessage.MessageType,
                Payload = $$"""{"reservationId":"{{Guid.NewGuid()}}","pnr":"YOK123"}""",
                OccurredAt = earlier.AddSeconds(2),
            });

            return await db.SaveChangesAsync(Ct);
        });

        await BuyTicketAsync(traveller, await FindTripAsync(), 1);

        Assert.Equal(4, await ProcessOnceAsync(replica));

        var rows = await OutboxRowsAsync();
        Assert.Equal(3, rows.Count(r => r.FailedAt is not null));
        Assert.Contains("işleyici yok", rows[0].LastError, StringComparison.Ordinal);
        Assert.Contains("okunamadı", rows[1].LastError, StringComparison.Ordinal);
        Assert.Contains("Rezervasyon bulunamadı", rows[2].LastError, StringComparison.Ordinal);

        // The real ticket e-mail behind the three broken messages went out.
        Assert.NotNull(rows[3].ProcessedAt);
        Assert.Single(smtp.Emails);
    }

    [Fact]
    public async Task Row_claimed_by_a_crashed_processor_becomes_visible_again_when_the_lease_ends()
    {
        var traveller = await NewTravellerAsync();
        await BuyTicketAsync(traveller, await FindTripAsync(), 1);

        var now = DateTime.UtcNow;
        var lease = TimeSpan.FromMinutes(2);

        // The processor took the row and "crashed": it was neither sent nor marked.
        var crashed = Assert.Single(await ClaimAsync(now, now + lease));

        // While the lease lasts no other processor sees the row.
        Assert.Empty(await ClaimAsync(now.AddSeconds(30), now.AddSeconds(30) + lease));

        // Once the lease expires the row is picked up again; the message was not lost (at-least-once delivery).
        var later = now + lease + TimeSpan.FromSeconds(1);
        var retaken = Assert.Single(await ClaimAsync(later, later + lease));

        Assert.Equal(crashed.Id, retaken.Id);
        Assert.Equal(2, retaken.Attempts);

        // Fencing: if the old processor whose lease expired wakes up late and tries to write "retry", it cannot touch the row.
        await using var scope = Factory.Services.CreateAsyncScope();
        var store = scope.ServiceProvider.GetRequiredService<OutboxStore>();

        Assert.Equal(0, await store.ScheduleRetryAsync(crashed.Id, crashed.Attempts, later.AddHours(1), "eski sahip", Ct));
        Assert.Equal(0, await store.MarkFailedAsync(crashed.Id, crashed.Attempts, later, "eski sahip", Ct));
        Assert.Null((await SingleOutboxRowAsync()).FailedAt);
    }

    [Fact]
    public async Task Email_is_sent_in_the_same_trace_as_the_payment_request_that_queued_it()
    {
        await using var smtp = new FakeSmtpServer();
        await using var replica = StartReplica(smtp.Port);

        var traveller = await NewTravellerAsync();
        await BuyTicketAsync(traveller, await FindTripAsync(), 1);

        // The payment request's trace context was written to the row (W3C traceparent).
        var row = await SingleOutboxRowAsync();
        Assert.NotNull(row.TraceParent);
        var traceId = TraceParentPattern().Match(row.TraceParent).Groups["trace"].Value;
        Assert.NotEmpty(traceId);

        var spans = new List<Activity>();

        using var listener = new ActivityListener
        {
            ShouldListenTo = source => source.Name == TripWiseTelemetry.SourceName,
            Sample = (ref ActivityCreationOptions<ActivityContext> _) => ActivitySamplingResult.AllDataAndRecorded,
            ActivityStopped = activity =>
            {
                lock (spans)
                {
                    spans.Add(activity);
                }
            },
        };

        ActivitySource.AddActivityListener(listener);

        await DrainAsync(replica);

        // The processing and SMTP spans were attached to the same trace as the payment request.
        var process = Assert.Single(spans, s => s.OperationName == $"outbox.process {TicketIssuedMessage.MessageType}" && s.TraceId.ToString() == traceId);
        var send = Assert.Single(spans, s => s.OperationName == "smtp.send" && s.TraceId.ToString() == traceId);

        Assert.Equal(ActivityKind.Consumer, process.Kind);
        Assert.Equal(process.SpanId, send.ParentSpanId);
        Assert.Equal("sent", process.GetTagItem("tripwise.outbox.outcome"));
    }

    private Task<List<ClaimedOutboxMessage>> ClaimAsync(DateTime now, DateTime leaseUntil) =>
        QueryScopedAsync(store => store.ClaimAsync(10, now, leaseUntil, Ct));

    private async Task<T> QueryScopedAsync<T>(Func<OutboxStore, Task<T>> action)
    {
        await using var scope = Factory.Services.CreateAsyncScope();
        return await action(scope.ServiceProvider.GetRequiredService<OutboxStore>());
    }

    /// <summary>Verifies that the next attempt is scheduled the expected backoff later (a few seconds of slack for clock differences).</summary>
    private static void AssertDelay(TimeSpan expected, DateTime? nextAttemptAt, DateTime before)
    {
        Assert.NotNull(nextAttemptAt);
        Assert.InRange(nextAttemptAt.Value - before, expected - TimeSpan.FromSeconds(1), expected + TimeSpan.FromSeconds(5));
    }

    private static string FormatMoney(decimal amount) =>
        amount.ToString("#,##0.00", new System.Globalization.NumberFormatInfo { NumberDecimalSeparator = ",", NumberGroupSeparator = "." }) + " TL";

    [GeneratedRegex("^00-(?<trace>[0-9a-f]{32})-[0-9a-f]{16}-[0-9a-f]{2}$")]
    private static partial Regex TraceParentPattern();
}
