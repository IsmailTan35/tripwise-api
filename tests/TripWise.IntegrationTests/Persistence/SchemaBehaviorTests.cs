using Microsoft.Data.SqlClient;
using Microsoft.Data.SqlTypes;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using TripWise.Domain.Knowledge;
using TripWise.Domain.Trips;
using TripWise.Infrastructure.Persistence;
using TripWise.Infrastructure.Persistence.Seed;
using TripWise.IntegrationTests.Infrastructure;

namespace TripWise.IntegrationTests.Persistence;

/// <summary>
/// Schema behaviors that later sessions will rely on: the vector column, optimistic concurrency with RowVersion and
/// unique constraints. Because it modifies data, the database is reset before each test.
/// </summary>
[Collection(IntegrationTestGroup.Name)]
public sealed class SchemaBehaviorTests(TripWiseApiFactory factory) : IAsyncLifetime
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public async ValueTask InitializeAsync() => await factory.ResetDatabaseAsync();

    public ValueTask DisposeAsync() => ValueTask.CompletedTask;

    [Fact]
    public async Task Vector_column_round_trips_and_supports_vector_distance_search()
    {
        var documentId = await InsertDocumentWithChunksAsync();

        await using var scope = factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<TripWiseDbContext>();

        // 1) Reading through EF: the ReadOnlyMemory<float> ↔ vector(1024) conversion is lossless.
        var stored = await db.KnowledgeChunks.AsNoTracking().SingleAsync(c => c.DocumentId == documentId && c.Ordinal == 1, Ct);
        Assert.Equal(KnowledgeChunk.EmbeddingDimensions, stored.Embedding.Length);
        Assert.Equal(1f, stored.Embedding.Span[1]);
        Assert.Equal(0f, stored.Embedding.Span[0]);

        // 2) Exact search in SQL Server: the query vector is closest to axis 1, then to axis 0.
        var query = new float[KnowledgeChunk.EmbeddingDimensions];
        query[1] = 0.9f;
        query[0] = 0.3f;
        var queryVector = new SqlParameter("@query", new SqlVector<float>(query));

        var hits = await db.Database
            .SqlQueryRaw<VectorHit>(
                """
                SELECT TOP (2) c.Ordinal, c.Content, VECTOR_DISTANCE('cosine', c.Embedding, @query) AS Distance
                FROM KnowledgeChunks AS c
                WHERE c.DocumentId = @documentId
                ORDER BY Distance
                """,
                queryVector,
                new SqlParameter("@documentId", documentId))
            .ToListAsync(Ct);

        Assert.Equal([1, 0], hits.Select(h => h.Ordinal));
        Assert.True(hits[0].Distance < hits[1].Distance);
        Assert.InRange(hits[0].Distance, 0, 0.1);
    }

    [Fact]
    public async Task Vector_of_wrong_dimension_is_rejected_by_the_database()
    {
        await using var scope = factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<TripWiseDbContext>();

        var document = NewDocument();
        document.AddChunk(new KnowledgeChunk { Ordinal = 0, Content = "kısa", Embedding = new float[8], EmbeddingModel = "test" });
        db.KnowledgeDocuments.Add(document);

        await Assert.ThrowsAnyAsync<Exception>(() => db.SaveChangesAsync(Ct));
    }

    [Fact]
    public async Task Concurrent_updates_of_the_same_trip_seat_fail_with_concurrency_exception()
    {
        var alice = await factory.GetSeedUserIdAsync(SeedUsers.PassengerEmail);
        var bob = await factory.GetSeedUserIdAsync(SeedUsers.AdminEmail);
        var now = DateTime.UtcNow;

        await using var scopeA = factory.Services.CreateAsyncScope();
        await using var scopeB = factory.Services.CreateAsyncScope();
        var dbA = scopeA.ServiceProvider.GetRequiredService<TripWiseDbContext>();
        var dbB = scopeB.ServiceProvider.GetRequiredService<TripWiseDbContext>();

        // Two operations read the same seat as "free" at the same time.
        var seatId = await dbA.TripSeats.Where(s => s.Status == TripSeatStatus.Available).Select(s => s.Id).FirstAsync(Ct);
        var seatA = await dbA.TripSeats.SingleAsync(s => s.Id == seatId, Ct);
        var seatB = await dbB.TripSeats.SingleAsync(s => s.Id == seatId, Ct);

        seatA.Hold(alice, now.AddMinutes(10), now);
        seatB.Hold(bob, now.AddMinutes(10), now);

        // The first one writes; RowVersion changes. The version the second one holds is now stale: the update affects 0 rows.
        await dbA.SaveChangesAsync(Ct);
        await Assert.ThrowsAsync<DbUpdateConcurrencyException>(() => dbB.SaveChangesAsync(Ct));

        var persisted = await dbA.TripSeats.AsNoTracking().SingleAsync(s => s.Id == seatId, Ct);
        Assert.Equal(alice, persisted.HeldByUserId);
        Assert.Equal(TripSeatStatus.Held, persisted.Status);
        Assert.NotEmpty(persisted.RowVersion);
    }

    [Fact]
    public async Task Utc_datetimes_are_read_back_as_utc()
    {
        await using var scope = factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<TripWiseDbContext>();

        var trip = await db.Trips.AsNoTracking().FirstAsync(Ct);

        Assert.Equal(DateTimeKind.Utc, trip.DepartureAt.Kind);
        Assert.Equal(DateTimeKind.Utc, trip.ArrivalAt.Kind);
    }

    [Fact]
    public async Task Duplicate_knowledge_document_path_violates_unique_index()
    {
        await using var scope = factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<TripWiseDbContext>();

        db.KnowledgeDocuments.Add(NewDocument("ayni-yol.md"));
        db.KnowledgeDocuments.Add(NewDocument("ayni-yol.md"));

        await Assert.ThrowsAsync<DbUpdateException>(() => db.SaveChangesAsync(Ct));
    }

    private static KnowledgeDocument NewDocument(string? path = null) => new()
    {
        Title = "Test belgesi",
        SourcePath = path ?? $"test-{Guid.NewGuid():N}.md",
        ContentHash = new string('0', 64),
        Category = "sss",
    };

    /// <summary>Adds three chunks; the vector of chunk i is the unit vector on axis i.</summary>
    private async Task<Guid> InsertDocumentWithChunksAsync()
    {
        await using var scope = factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<TripWiseDbContext>();
        var document = NewDocument();

        for (var i = 0; i < 3; i++)
        {
            var embedding = new float[KnowledgeChunk.EmbeddingDimensions];
            embedding[i] = 1f;

            document.AddChunk(new KnowledgeChunk
            {
                Ordinal = i,
                Section = $"Bölüm {i}",
                Content = $"Parça {i}",
                Embedding = embedding,
                EmbeddingModel = "test",
            });
        }

        db.KnowledgeDocuments.Add(document);
        await db.SaveChangesAsync(Ct);
        return document.Id;
    }

    private sealed record VectorHit(int Ordinal, string Content, double Distance);
}
