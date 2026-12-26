using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using TripWise.Infrastructure.Persistence;

namespace TripWise.Infrastructure.Outbox;

/// <summary>An outbox row claimed for processing.</summary>
internal sealed record ClaimedOutboxMessage(Guid Id, string Type, string Payload, DateTime OccurredAt, int Attempts, string? TraceParent);

internal sealed record OutboxQueueStats(int Pending, int Failed, DateTime? OldestPendingOccurredAt);

/// <summary>
/// Queue operations on the outbox table. Every operation here is a SINGLE SQL command and atomic on its own; none
/// leaves a transaction open. No database lock is held while a message is being sent (the SMTP call): "this row is
/// mine" is expressed not by a lock but by the lease end time written to the row (<c>NextAttemptAt</c>).
/// </summary>
internal sealed class OutboxStore(TripWiseDbContext db)
{
    private const int MaxErrorLength = 2000;

    // Claim: "select the next N pending rows" and "reserve them for me" are done in a single command.
    //   UPDLOCK  : the selected rows are read with an update lock; no second command can select the same row at the same time.
    //   READPAST : rows currently locked by another processor are skipped without waiting; processors do not
    //              block each other, each one claims different rows.
    //   ROWLOCK  : the lock stays at row level (so it does not escalate to a page or table lock).
    //   OUTPUT   : the updated rows are returned as the result of the same command; no separate SELECT is needed.
    // The locks are released when the command ends, but the rows' NextAttemptAt is now in the future; other processors
    // do not see them as "pending". If the processor crashes, the row becomes visible again by itself when the lease expires.
    private const string ClaimSql = """
        WITH due AS (
            SELECT TOP (@batchSize) Id, Type, Payload, OccurredAt, Attempts, NextAttemptAt, TraceParent
            FROM OutboxMessages WITH (UPDLOCK, READPAST, ROWLOCK)
            WHERE ProcessedAt IS NULL
              AND FailedAt IS NULL
              AND (NextAttemptAt IS NULL OR NextAttemptAt <= @now)
            ORDER BY OccurredAt, Id
        )
        UPDATE due
        SET Attempts = Attempts + 1,
            NextAttemptAt = @leaseUntil
        OUTPUT inserted.Id, inserted.Type, inserted.Payload, inserted.OccurredAt, inserted.Attempts, inserted.TraceParent;
        """;

    public async Task<List<ClaimedOutboxMessage>> ClaimAsync(int batchSize, DateTime now, DateTime leaseUntil, CancellationToken cancellationToken)
    {
        var rows = await db.Database
            .SqlQueryRaw<ClaimedRow>(
                ClaimSql,
                new SqlParameter("@batchSize", batchSize),
                new SqlParameter("@now", System.Data.SqlDbType.DateTime2) { Value = now },
                new SqlParameter("@leaseUntil", System.Data.SqlDbType.DateTime2) { Value = leaseUntil })
            .ToListAsync(cancellationToken);

        // OUTPUT order is not guaranteed; the processing order is established here (oldest first).
        return
        [
            .. rows
                .OrderBy(r => r.OccurredAt).ThenBy(r => r.Id)
                .Select(r => new ClaimedOutboxMessage(r.Id, r.Type, r.Payload, DateTime.SpecifyKind(r.OccurredAt, DateTimeKind.Utc), r.Attempts, r.TraceParent)),
        ];
    }

    /// <summary>
    /// Sent. The attempt count is NOT checked: even if our lease expired and another processor claimed the row, the
    /// message really went out; marking it may prevent that processor from sending it a second time.
    /// </summary>
    public Task<int> MarkProcessedAsync(Guid id, DateTime now, CancellationToken cancellationToken) =>
        db.OutboxMessages
            .Where(m => m.Id == id && m.ProcessedAt == null)
            .ExecuteUpdateAsync(
                setters => setters
                    .SetProperty(m => m.ProcessedAt, now)
                    .SetProperty(m => m.NextAttemptAt, (DateTime?)null)
                    .SetProperty(m => m.FailedAt, (DateTime?)null)
                    .SetProperty(m => m.LastError, (string?)null),
                cancellationToken);

    /// <summary>
    /// Transient error: the row is retried at <paramref name="nextAttemptAt"/>. The <c>Attempts == @attempts</c> condition
    /// acts as a fence (fencing): an old processor whose lease expired cannot overwrite the state of the processor that claimed the row afterwards.
    /// </summary>
    public Task<int> ScheduleRetryAsync(Guid id, int attempts, DateTime nextAttemptAt, string error, CancellationToken cancellationToken) =>
        Owned(id, attempts).ExecuteUpdateAsync(
            setters => setters
                .SetProperty(m => m.NextAttemptAt, nextAttemptAt)
                .SetProperty(m => m.LastError, Truncate(error)),
            cancellationToken);

    /// <summary>Permanent error: the row is never claimed again (dead letter).</summary>
    public Task<int> MarkFailedAsync(Guid id, int attempts, DateTime now, string error, CancellationToken cancellationToken) =>
        Owned(id, attempts).ExecuteUpdateAsync(
            setters => setters
                .SetProperty(m => m.FailedAt, now)
                .SetProperty(m => m.NextAttemptAt, (DateTime?)null)
                .SetProperty(m => m.LastError, Truncate(error)),
            cancellationToken);

    /// <summary>Releases a row that was claimed but not processed (application shutting down or lease about to expire); it does not count as an attempt.</summary>
    public Task<int> ReleaseAsync(Guid id, int attempts, CancellationToken cancellationToken) =>
        Owned(id, attempts).ExecuteUpdateAsync(
            setters => setters
                .SetProperty(m => m.NextAttemptAt, (DateTime?)null)
                .SetProperty(m => m.Attempts, attempts - 1),
            cancellationToken);

    /// <summary>Current state of the queue (for metrics). Thanks to the filtered index only pending rows are scanned.</summary>
    public async Task<OutboxQueueStats> GetStatsAsync(CancellationToken cancellationToken)
    {
        var pending = await db.OutboxMessages
            .Where(m => m.ProcessedAt == null && m.FailedAt == null)
            .GroupBy(_ => 1)
            .Select(g => new { Count = g.Count(), Oldest = g.Min(m => (DateTime?)m.OccurredAt) })
            .FirstOrDefaultAsync(cancellationToken);

        var failed = await db.OutboxMessages.CountAsync(m => m.FailedAt != null, cancellationToken);

        return new OutboxQueueStats(pending?.Count ?? 0, failed, pending?.Oldest);
    }

    private IQueryable<Domain.Messaging.OutboxMessage> Owned(Guid id, int attempts) =>
        db.OutboxMessages.Where(m => m.Id == id && m.Attempts == attempts && m.ProcessedAt == null && m.FailedAt == null);

    private static string Truncate(string error) => error.Length <= MaxErrorLength ? error : error[..MaxErrorLength];

    // SqlQueryRaw maps the result columns to this class's properties by name.
    private sealed class ClaimedRow
    {
        public Guid Id { get; init; }

        public string Type { get; init; } = string.Empty;

        public string Payload { get; init; } = string.Empty;

        public DateTime OccurredAt { get; init; }

        public int Attempts { get; init; }

        public string? TraceParent { get; init; }
    }
}
