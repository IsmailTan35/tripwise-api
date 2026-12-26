namespace TripWise.Application.Features.Knowledge;

/// <summary>
/// The first gate of the "I don't know" decision: if the best chunk's cosine similarity is below the threshold, the corpus
/// is taken to have no answer and the model is never called. The second gate is the prompt rule (the model says so if the chunks hold no answer).
/// </summary>
public static class RetrievalGate
{
    /// <summary>Converts the cosine distance returned by SQL Server (0 = same direction, 2 = opposite direction) to a similarity.</summary>
    public static double ToSimilarity(double cosineDistance) => 1 - cosineDistance;

    public static bool IsAnswerable(double? bestSimilarity, double minSimilarity) =>
        bestSimilarity is { } similarity && !double.IsNaN(similarity) && similarity >= minSimilarity;
}
