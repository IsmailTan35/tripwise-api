using System.Net;
using System.Net.Http.Json;
using Microsoft.EntityFrameworkCore;
using TripWise.Application.Common.Security;
using TripWise.Application.Features.Knowledge;
using TripWise.Domain.Knowledge;
using TripWise.IntegrationTests.Infrastructure;

namespace TripWise.IntegrationTests.Knowledge;

/// <summary>
/// The ingestion pipeline against real SQL Server, with the fake (deterministic) embedding generator: idempotency, changed and
/// removed documents, broken documents and authorization.
/// </summary>
[Collection(IntegrationTestGroup.Name)]
public sealed class KnowledgeIngestionTests(TripWiseApiFactory factory) : IAsyncLifetime
{
    private const string IngestUrl = "/api/knowledge/ingest";

    private readonly KnowledgeTestHost _host = new(factory);

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public async ValueTask InitializeAsync() => await KnowledgeTestHost.ClearKnowledgeAsync(factory);

    public async ValueTask DisposeAsync()
    {
        await _host.DisposeAsync();
        await KnowledgeTestHost.ClearKnowledgeAsync(factory);
    }

    [Fact]
    public async Task Ingest_is_restricted_to_admins()
    {
        Assert.Equal(HttpStatusCode.Unauthorized, (await _host.Anonymous().PostAsync(IngestUrl, null, Ct)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await _host.ClientAs(Roles.Passenger).PostAsync(IngestUrl, null, Ct)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await _host.ClientAs(Roles.CompanyAdmin).PostAsync(IngestUrl, null, Ct)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await _host.ClientAs(Roles.Admin).PostAsync(IngestUrl, null, Ct)).StatusCode);
    }

    [Fact]
    public async Task First_run_stores_every_document_with_its_metadata_and_one_chunk_per_section()
    {
        var report = await IngestAsync();

        Assert.Equal(11, report.Added);
        Assert.Equal(0, report.Updated + report.Unchanged + report.Removed + report.Failed);
        Assert.Equal(report.ChunksEmbedded, _host.Embedder.EmbeddedTexts.Count);

        var document = await _host.QueryAsync(db => db.KnowledgeDocuments
            .AsNoTracking()
            .Include(d => d.Chunks)
            .SingleAsync(d => d.SourcePath == "poyraz-iade-iptal.md", Ct));
        var poyrazId = await _host.QueryAsync(db => db.Companies.Where(c => c.Slug == "poyraz").Select(c => c.Id).SingleAsync(Ct));

        Assert.Equal("Poyraz Turizm İade ve İptal Kuralları", document.Title);
        Assert.Equal("refund", document.Category);
        Assert.Equal(poyrazId, document.CompanyId);
        Assert.Equal(64, document.ContentHash.Length);

        // The five "##" sections in the document, five chunks in order.
        Assert.Equal(
            ["İptal süreleri ve kesinti oranları", "Biletin açığa alınması", "Sefer değişikliği", "Firma kaynaklı iptal ve gecikme", "İadenin hesaba geçme süresi"],
            document.Chunks.OrderBy(c => c.Ordinal).Select(c => c.Section));

        var first = document.Chunks.Single(c => c.Ordinal == 0);
        Assert.StartsWith("Poyraz Turizm biletlerinde iade tutarı", first.Content, StringComparison.Ordinal);
        Assert.Contains("%20 kesinti", first.Content, StringComparison.Ordinal);
        Assert.Equal(KnowledgeChunk.EmbeddingDimensions, first.Embedding.Length);
        Assert.Equal(FakeEmbeddingGenerator.ModelId, first.EmbeddingModel);
        Assert.True(first.TokenCount > 0);
    }

    [Fact]
    public async Task Platform_documents_are_stored_without_a_company()
    {
        await IngestAsync();

        var companyIds = await _host.QueryAsync(db => db.KnowledgeDocuments
            .Where(d => d.SourcePath.StartsWith("tripwise-"))
            .Select(d => d.CompanyId)
            .ToListAsync(Ct));

        Assert.Equal(2, companyIds.Count);
        Assert.All(companyIds, Assert.Null);
    }

    [Fact]
    public async Task Second_run_embeds_nothing_and_leaves_rows_untouched()
    {
        await IngestAsync();
        var embeddedAfterFirst = _host.Embedder.EmbeddedTexts.Count;
        var before = await SnapshotAsync();

        var second = await IngestAsync();

        Assert.Equal(11, second.Unchanged);
        Assert.Equal(0, second.Added + second.Updated + second.Removed + second.Failed);
        Assert.Equal(0, second.ChunksEmbedded);
        Assert.Equal(embeddedAfterFirst, _host.Embedder.EmbeddedTexts.Count);
        Assert.Equal(before, await SnapshotAsync());
    }

    [Fact]
    public async Task Changed_document_is_reprocessed_and_its_old_chunks_are_replaced()
    {
        await IngestAsync();
        var embeddedAfterFirst = _host.Embedder.EmbeddedTexts.Count;
        var before = await SnapshotAsync();

        // A rule changes and a new section is added to the document.
        var path = _host.PathOf("bozkir-sss.md");
        var text = (await File.ReadAllTextAsync(path, Ct)).Replace("en az 15 dakika önce", "en az 25 dakika önce", StringComparison.Ordinal);
        await File.WriteAllTextAsync(path, text + "\n## Yeni bölüm\n\nYeni eklenen kural.\n", Ct);

        var report = await IngestAsync();

        Assert.Equal(1, report.Updated);
        Assert.Equal(10, report.Unchanged);
        Assert.Equal("bozkir-sss.md", report.Documents.Single(d => d.Status == IngestionStatus.Updated).FileName);

        // Only the chunks of the changed document were re-embedded (four old sections + one new).
        Assert.Equal(5, report.ChunksEmbedded);
        Assert.Equal(embeddedAfterFirst + 5, _host.Embedder.EmbeddedTexts.Count);

        var chunks = await _host.QueryAsync(db => db.KnowledgeChunks
            .AsNoTracking()
            .Where(c => c.Document!.SourcePath == "bozkir-sss.md")
            .OrderBy(c => c.Ordinal)
            .ToListAsync(Ct));

        Assert.Equal(5, chunks.Count);
        Assert.Contains("25 dakika", chunks[0].Content, StringComparison.Ordinal);
        Assert.DoesNotContain(chunks, c => c.Content.Contains("15 dakika önce peronda", StringComparison.Ordinal));
        Assert.Equal("Yeni bölüm", chunks[^1].Section);

        // The document row stayed the same (the id did not change), its hash changed; no row of the other documents changed.
        var after = await SnapshotAsync();
        Assert.Equal(before.Documents.Single(d => d.Path == "bozkir-sss.md").Id, after.Documents.Single(d => d.Path == "bozkir-sss.md").Id);
        Assert.NotEqual(before.Documents.Single(d => d.Path == "bozkir-sss.md").Hash, after.Documents.Single(d => d.Path == "bozkir-sss.md").Hash);
        Assert.Equal(
            before.ChunkIds.Count - 4,
            after.ChunkIds.Intersect(before.ChunkIds).Count());
    }

    [Fact]
    public async Task Removed_document_and_its_chunks_are_deleted()
    {
        await IngestAsync();
        File.Delete(_host.PathOf("ege-yildizi-sss.md"));

        var report = await IngestAsync();

        Assert.Equal(1, report.Removed);
        Assert.Equal(10, report.Unchanged);
        Assert.Equal(0, report.ChunksEmbedded);
        Assert.False(await _host.QueryAsync(db => db.KnowledgeDocuments.AnyAsync(d => d.SourcePath == "ege-yildizi-sss.md", Ct)));
        Assert.False(await _host.QueryAsync(db => db.KnowledgeChunks.AnyAsync(c => c.Document!.SourcePath == "ege-yildizi-sss.md", Ct)));
        Assert.Equal(10, await _host.QueryAsync(db => db.KnowledgeDocuments.CountAsync(Ct)));
    }

    [Fact]
    public async Task Broken_document_is_reported_and_its_previous_version_is_kept()
    {
        await IngestAsync();
        var before = await SnapshotAsync();

        // An existing document gets broken (the front matter is not closed), a new document belongs to an unknown company.
        await File.WriteAllTextAsync(_host.PathOf("poyraz-sss.md"), "---\ntitle: Bozuk\ncompany: poyraz\n\n## Bölüm\n\nİçerik.", Ct);
        await File.WriteAllTextAsync(_host.PathOf("metro-sss.md"), "---\ntitle: Metro SSS\ncompany: metro\n---\n\n## Bölüm\n\nİçerik.", Ct);

        var report = await IngestAsync();

        Assert.Equal(2, report.Failed);
        Assert.Equal(10, report.Unchanged);
        Assert.Equal(0, report.Removed);
        Assert.Contains("kapatılmamış", report.Documents.Single(d => d.FileName == "poyraz-sss.md").Error, StringComparison.Ordinal);
        Assert.Contains("Bilinmeyen firma: metro", report.Documents.Single(d => d.FileName == "metro-sss.md").Error, StringComparison.Ordinal);

        // A broken file does not delete the old version; search continues with the last working state.
        Assert.Equal(before, await SnapshotAsync());
    }

    [Fact]
    public async Task Empty_policies_folder_is_an_error_and_does_not_wipe_the_corpus()
    {
        await IngestAsync();

        foreach (var file in Directory.EnumerateFiles(_host.PoliciesDirectory))
        {
            File.Delete(file);
        }

        var response = await _host.ClientAs(Roles.Admin).PostAsync(IngestUrl, null, Ct);

        Assert.Equal(HttpStatusCode.InternalServerError, response.StatusCode);
        Assert.Equal("knowledge.policies_not_found", (await response.ReadProblemAsync()).GetProperty("code").GetString());
        Assert.Equal(11, await _host.QueryAsync(db => db.KnowledgeDocuments.CountAsync(Ct)));
    }

    [Fact]
    public async Task Changing_the_chunk_size_reprocesses_unchanged_files()
    {
        await IngestAsync();

        // Same files, same database; only the chunk size got smaller → the hash changes, every document is reprocessed.
        await using var smallChunks = new KnowledgeTestHost(factory, new Dictionary<string, string>
        {
            ["Knowledge:ChunkSize"] = "200",
            ["Knowledge:ChunkOverlap"] = "40",
        });

        var response = await smallChunks.ClientAs(Roles.Admin).PostAsync(IngestUrl, null, Ct);
        var report = await response.Content.ReadFromJsonAsync<IngestionReport>(KnowledgeTestHost.Json, Ct);

        Assert.Equal(11, report!.Updated);
        Assert.All(
            await smallChunks.QueryAsync(db => db.KnowledgeChunks.Select(c => c.Content.Length).ToListAsync(Ct)),
            length => Assert.InRange(length, 1, 200));

        // Long sections are now several chunks, but each chunk still belongs to a single section.
        var petChunks = await smallChunks.QueryAsync(db => db.KnowledgeChunks
            .Where(c => c.Document!.SourcePath == "poyraz-bagaj.md" && c.Section == "Evcil hayvan taşıma")
            .CountAsync(Ct));
        Assert.True(petChunks > 1);
    }

    [Fact]
    public async Task Startup_ingestion_runs_in_the_background_when_enabled()
    {
        await using var autoIngest = new KnowledgeTestHost(factory, new Dictionary<string, string> { ["Knowledge:IngestOnStartup"] = "true" });

        // The first access to the application starts it; ingestion runs in the background, so we wait briefly.
        _ = autoIngest.App.Services;
        var deadline = DateTime.UtcNow.AddSeconds(30);
        var count = 0;

        while (count < 11 && DateTime.UtcNow < deadline)
        {
            await Task.Delay(200, Ct);
            count = await autoIngest.QueryAsync(db => db.KnowledgeDocuments.CountAsync(Ct));
        }

        Assert.Equal(11, count);
    }

    private async Task<IngestionReport> IngestAsync()
    {
        var response = await _host.ClientAs(Roles.Admin).PostAsync(IngestUrl, null, Ct);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return (await response.Content.ReadFromJsonAsync<IngestionReport>(KnowledgeTestHost.Json, Ct))!;
    }

    private async Task<Snapshot> SnapshotAsync()
    {
        var documents = await _host.QueryAsync(db => db.KnowledgeDocuments
            .AsNoTracking()
            .OrderBy(d => d.SourcePath)
            .Select(d => new DocumentState(d.Id, d.SourcePath, d.ContentHash, d.IngestedAt))
            .ToListAsync(Ct));
        var chunkIds = await _host.QueryAsync(db => db.KnowledgeChunks.OrderBy(c => c.Id).Select(c => c.Id).ToListAsync(Ct));

        return new Snapshot(documents, chunkIds);
    }

    private sealed record DocumentState(Guid Id, string Path, string Hash, DateTime IngestedAt);

    // Record equality compares field by field but List<T> is compared by reference; that is why Equals is written by hand.
    private sealed record Snapshot(List<DocumentState> Documents, List<Guid> ChunkIds)
    {
        public bool Equals(Snapshot? other) =>
            other is not null && Documents.SequenceEqual(other.Documents) && ChunkIds.SequenceEqual(other.ChunkIds);

        public override int GetHashCode() => HashCode.Combine(Documents.Count, ChunkIds.Count);
    }
}
