using TripWise.Application.Common.Results;

namespace TripWise.Application.Features.Knowledge;

/// <summary>Politika belgelerini okuyup parçalar, gömer ve veritabanına yazar. İdempotenttir.</summary>
public interface IKnowledgeIngestionService
{
    Task<Result<IngestionReport>> IngestAsync(CancellationToken cancellationToken);
}

public enum IngestionStatus
{
    /// <summary>Belge ilk kez eklendi.</summary>
    Added = 0,

    /// <summary>İçerik (ya da parçalama ayarı) değişmişti; eski parçalar silinip yenileri yazıldı.</summary>
    Updated = 1,

    /// <summary>İçerik özeti aynı; hiçbir şey yeniden gömülmedi.</summary>
    Unchanged = 2,

    /// <summary>Dosya artık klasörde yok; belge ve parçaları silindi.</summary>
    Removed = 3,

    /// <summary>Belge işlenemedi (bozuk ön bilgi, bilinmeyen firma); varsa eski sürümü yerinde bırakıldı.</summary>
    Failed = 4,
}

public sealed record IngestedDocument(string FileName, IngestionStatus Status, int Chunks, string? Error = null);

public sealed record IngestionReport(
    int Added,
    int Updated,
    int Unchanged,
    int Removed,
    int Failed,
    int ChunksEmbedded,
    long EmbeddingMs,
    long DurationMs,
    IReadOnlyList<IngestedDocument> Documents);
