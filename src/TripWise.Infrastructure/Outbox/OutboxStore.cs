using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using TripWise.Infrastructure.Persistence;

namespace TripWise.Infrastructure.Outbox;

/// <summary>İşlenmek üzere alınmış outbox satırı.</summary>
internal sealed record ClaimedOutboxMessage(Guid Id, string Type, string Payload, DateTime OccurredAt, int Attempts, string? TraceParent);

internal sealed record OutboxQueueStats(int Pending, int Failed, DateTime? OldestPendingOccurredAt);

/// <summary>
/// Outbox tablosunun kuyruk işlemleri. Buradaki her işlem TEK SQL komutudur ve kendi başına atomiktir; hiçbiri açık
/// transaction bırakmaz. Mesaj gönderilirken (SMTP çağrısı) veritabanında kilit tutulmaz: "bu satır bende" bilgisi
/// kilitle değil, satıra yazılmış kira bitiş zamanıyla (<c>NextAttemptAt</c>) ifade edilir.
/// </summary>
internal sealed class OutboxStore(TripWiseDbContext db)
{
    private const int MaxErrorLength = 2000;

    // Sahiplenme (claim): "sıradaki N bekleyen satırı seç" ve "onları bana ayır" tek komutta yapılır.
    //   UPDLOCK  : seçilen satırlar güncelleme kilidiyle okunur; aynı anda aynı satırı seçen ikinci komut olamaz.
    //   READPAST : başka bir işleyicinin o anda kilitlediği satırlar beklenmeden atlanır; işleyiciler birbirini
    //              bekletmez, her biri farklı satırları alır.
    //   ROWLOCK  : kilit satır düzeyinde kalır (sayfa ya da tablo kilidine büyümesin).
    //   OUTPUT   : güncellenen satırlar aynı komutun sonucu olarak döner; ayrıca SELECT gerekmez.
    // Komut bittiğinde kilitler kalkar, ama satırların NextAttemptAt değeri artık gelecektedir; başka işleyici
    // onları "bekleyen" olarak görmez. İşleyici çökerse kira süresi dolunca satır kendiliğinden yeniden görünür.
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

        // OUTPUT sırası garanti değildir; işleme sırası burada kurulur (en eski önce).
        return
        [
            .. rows
                .OrderBy(r => r.OccurredAt).ThenBy(r => r.Id)
                .Select(r => new ClaimedOutboxMessage(r.Id, r.Type, r.Payload, DateTime.SpecifyKind(r.OccurredAt, DateTimeKind.Utc), r.Attempts, r.TraceParent)),
        ];
    }

    /// <summary>
    /// Gönderildi. Deneme sayısına BAKILMAZ: kiramız dolmuş ve satırı başka bir işleyici almış olsa bile mesaj
    /// gerçekten gitmiştir; işaretlemek, o işleyicinin ikinci kez göndermesini engelleyebilir.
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
    /// Geçici hata: satır <paramref name="nextAttemptAt"/> anında yeniden denenir. <c>Attempts == @attempts</c> koşulu
    /// bir çit (fencing) görevi görür: kirası dolmuş eski bir işleyici, satırı sonradan almış işleyicinin durumunu ezemez.
    /// </summary>
    public Task<int> ScheduleRetryAsync(Guid id, int attempts, DateTime nextAttemptAt, string error, CancellationToken cancellationToken) =>
        Owned(id, attempts).ExecuteUpdateAsync(
            setters => setters
                .SetProperty(m => m.NextAttemptAt, nextAttemptAt)
                .SetProperty(m => m.LastError, Truncate(error)),
            cancellationToken);

    /// <summary>Kalıcı hata: satır bir daha alınmaz (ölü mektup).</summary>
    public Task<int> MarkFailedAsync(Guid id, int attempts, DateTime now, string error, CancellationToken cancellationToken) =>
        Owned(id, attempts).ExecuteUpdateAsync(
            setters => setters
                .SetProperty(m => m.FailedAt, now)
                .SetProperty(m => m.NextAttemptAt, (DateTime?)null)
                .SetProperty(m => m.LastError, Truncate(error)),
            cancellationToken);

    /// <summary>Alınmış ama işlenmemiş satırı geri bırakır (uygulama kapanıyor ya da kira dolmak üzere); deneme sayılmaz.</summary>
    public Task<int> ReleaseAsync(Guid id, int attempts, CancellationToken cancellationToken) =>
        Owned(id, attempts).ExecuteUpdateAsync(
            setters => setters
                .SetProperty(m => m.NextAttemptAt, (DateTime?)null)
                .SetProperty(m => m.Attempts, attempts - 1),
            cancellationToken);

    /// <summary>Kuyruğun anlık durumu (metrikler için). Filtreli indeks sayesinde yalnızca bekleyen satırlar taranır.</summary>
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

    // SqlQueryRaw sonuç sütunlarını ada göre bu sınıfın özelliklerine eşler.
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
