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
/// Common base of the outbox tests. Each test starts its own fake SMTP server and launches a replica of the API whose
/// SMTP setting points at that server ("API replica" = a second application instance connected to the same database). The background
/// loop is off; the tests run the processor themselves round by round, so the row's state can be inspected
/// after every step.
/// </summary>
public abstract class OutboxTestBase(TripWiseApiFactory factory) : BookingTestBase(factory)
{
    /// <summary>A replica of the API that sends e-mails to the given port.</summary>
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

    /// <summary>One round: takes a batch of pending messages and processes it. Returns the number of messages taken.</summary>
    private protected static Task<int> ProcessOnceAsync(WebApplicationFactory<Program> replica) =>
        replica.Services.GetRequiredService<OutboxProcessor>().ProcessBatchAsync(Ct);

    /// <summary>Runs rounds until the queue is empty; returns the total number of messages taken.</summary>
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
    /// Instead of waiting for the backoff to elapse, moves the row's next attempt time into the past: this is the
    /// database equivalent of the "backoff is over" state.
    /// </summary>
    protected Task MakeDueAsync() =>
        QueryDbAsync(db => db.OutboxMessages
            .Where(m => m.ProcessedAt == null && m.FailedAt == null)
            .ExecuteUpdateAsync(s => s.SetProperty(m => m.NextAttemptAt, DateTime.UtcNow.AddSeconds(-1)), Ct));

    /// <summary>Holds a seat, confirms and pays; the ticket e-mail ends up in the queue.</summary>
    protected static async Task<Application.Features.Payments.PaymentDto> BuyTicketAsync(Traveller traveller, Guid tripId, params int[] seatNumbers)
    {
        var pending = await HoldAndConfirmAsync(traveller.Client, tripId, seatNumbers);
        return await PayAsync(traveller.Client, pending.Id);
    }
}
