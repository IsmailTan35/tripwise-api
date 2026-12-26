namespace TripWise.Application.Features.Knowledge;

/// <summary>
/// The "Knowledge" configuration section: settings of the RAG pipeline. The defaults were chosen by measuring with the
/// evaluation set (see docs/interview/06-rag-pipeline.md); they can be changed with environment variables (e.g. <c>Knowledge__TopK=4</c>).
/// </summary>
public sealed class KnowledgeOptions
{
    public const string SectionName = "Knowledge";

    /// <summary>
    /// Folder of the policy documents. A relative path is searched upwards from the folder the application runs in
    /// (this is how <c>docs/policies</c> at the repository root is found); give an absolute path in a container.
    /// </summary>
    public string PoliciesPath { get; set; } = "docs/policies";

    /// <summary>If enabled, the documents are ingested in the background when the API starts (an unchanged document is not re-embedded).</summary>
    public bool IngestOnStartup { get; set; }

    /// <summary>Maximum number of characters in a chunk. A chunk never crosses a <c>##</c> section boundary.</summary>
    public int ChunkSize { get; set; } = 1200;

    /// <summary>Approximate number of characters shared by two consecutive chunks from the same section.</summary>
    public int ChunkOverlap { get; set; } = 200;

    /// <summary>
    /// If enabled, the document and section titles are prepended to the embedded text ("Poyraz Turizm Bagaj Politikası - El bagajı").
    /// The stored chunk text does not change; only the vector also carries which company and topic the chunk belongs to.
    /// </summary>
    public bool EmbedHeadings { get; set; } = true;

    /// <summary>Number of chunks returned by the search.</summary>
    public int TopK { get; set; } = 6;

    /// <summary>In hybrid search, the number of candidates from each ranking (vector, lexical) that enter the fusion.</summary>
    public int CandidateCount { get; set; } = 30;

    /// <summary>If enabled, the vector ranking is fused with the BM25 lexical ranking using RRF.</summary>
    public bool HybridSearch { get; set; }

    /// <summary>RRF constant: <c>score = Σ 1 / (k + rank)</c>.</summary>
    public int RrfK { get; set; } = 60;

    /// <summary>
    /// The "I don't know" threshold: if the best chunk's cosine similarity is below this, the corpus is taken to have
    /// no answer and the model is never called.
    /// 0.40 was chosen by measurement: the lowest similarity over the 38 answerable questions is 0.458, so this value rejects
    /// no real question; it cuts off out-of-domain questions (0.34) without calling the model. Near misses (0.54-0.63) cannot
    /// be separated by the threshold; the model's <c>answerable</c> decision catches them. Re-measure if the embedding model changes.
    /// </summary>
    public double MinSimilarity { get; set; } = 0.40;

    /// <summary>Number of chunks given to the model when generating an answer (at most <see cref="TopK"/>).</summary>
    public int AnswerContextChunks { get; set; } = 6;
}
