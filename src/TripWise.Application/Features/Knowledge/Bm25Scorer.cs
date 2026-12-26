namespace TripWise.Application.Features.Knowledge;

/// <summary>
/// In-memory BM25 for a small corpus: the more often the query terms occur in a chunk and the rarer they are in the
/// corpus, the higher the score. Because SQL Server's full-text search (CONTAINSTABLE) is not installed in the container
/// image and its index requires a migration, the lexical ranking is computed here.
/// </summary>
public static class Bm25Scorer
{
    private const double K1 = 1.2;
    private const double B = 0.75;

    /// <summary>Returns a score for each document (same order as <paramref name="documents"/>). 0 if there is no match.</summary>
    public static double[] Score(string query, IReadOnlyList<string> documents)
    {
        ArgumentNullException.ThrowIfNull(query);
        ArgumentNullException.ThrowIfNull(documents);

        var scores = new double[documents.Count];
        var queryTerms = TurkishTextTokenizer.Tokenize(query).Distinct(StringComparer.Ordinal).ToList();

        if (queryTerms.Count == 0 || documents.Count == 0)
        {
            return scores;
        }

        var tokenized = documents.Select(TurkishTextTokenizer.Tokenize).ToList();
        var averageLength = Math.Max(1, tokenized.Average(tokens => (double)tokens.Count));

        foreach (var term in queryTerms)
        {
            var frequencies = tokenized.Select(tokens => tokens.Count(token => token == term)).ToList();
            var documentsWithTerm = frequencies.Count(frequency => frequency > 0);

            if (documentsWithTerm == 0)
            {
                continue;
            }

            // IDF: the fewer documents a term occurs in, the more discriminating it is.
            var idf = Math.Log(1 + ((documents.Count - documentsWithTerm + 0.5) / (documentsWithTerm + 0.5)));

            for (var i = 0; i < documents.Count; i++)
            {
                var frequency = frequencies[i];

                if (frequency == 0)
                {
                    continue;
                }

                var lengthNorm = 1 - B + (B * tokenized[i].Count / averageLength);
                scores[i] += idf * (frequency * (K1 + 1)) / (frequency + (K1 * lengthNorm));
            }
        }

        return scores;
    }
}
