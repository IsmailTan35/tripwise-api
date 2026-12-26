using TripWise.Eval;

namespace TripWise.UnitTests.Knowledge;

/// <summary>The metrics the numbers in the report rest on: a miscalculated metric means a wrong interview answer.</summary>
public sealed class EvalMetricsTests
{
    private static readonly ExpectedSource A = new("a.md", "Bölüm A");
    private static readonly ExpectedSource B = new("b.md", "Bölüm B");
    private static readonly ExpectedSource X = new("x.md", "İlgisiz");
    private static readonly ExpectedSource Y = new("a.md", "Başka bölüm");

    [Fact]
    public void First_relevant_rank_matches_on_file_and_section_together()
    {
        // Another section (Y) of the same file does not count as correct.
        Assert.Equal(3, RetrievalMetrics.FirstRelevantRank([X, Y, A], [A]));
        Assert.Equal(1, RetrievalMetrics.FirstRelevantRank([B, A], [A, B]));
        Assert.Null(RetrievalMetrics.FirstRelevantRank([X, Y], [A]));
        Assert.Null(RetrievalMetrics.FirstRelevantRank([], [A]));
    }

    [Theory]
    [InlineData(1, 1, true)]
    [InlineData(2, 1, false)]
    [InlineData(3, 3, true)]
    [InlineData(4, 3, false)]
    public void Hit_at_k_is_true_when_the_first_relevant_result_is_within_k(int rank, int k, bool expected)
    {
        Assert.Equal(expected, RetrievalMetrics.HitAt(rank, k));
    }

    [Fact]
    public void Missing_result_counts_as_no_hit_and_zero_reciprocal_rank()
    {
        Assert.False(RetrievalMetrics.HitAt(null, 6));
        Assert.Equal(0, RetrievalMetrics.ReciprocalRank(null));
        Assert.Equal(1, RetrievalMetrics.ReciprocalRank(1));
        Assert.Equal(0.25, RetrievalMetrics.ReciprocalRank(4));
    }

    [Fact]
    public void Recall_is_the_share_of_expected_sources_found_in_the_top_k()
    {
        Assert.Equal(0.5, RetrievalMetrics.RecallAt([A, X, Y, B], [A, B], k: 3));
        Assert.Equal(1.0, RetrievalMetrics.RecallAt([A, X, Y, B], [A, B], k: 4));
        Assert.Equal(0.0, RetrievalMetrics.RecallAt([X], [A], k: 6));
        Assert.Equal(0.0, RetrievalMetrics.RecallAt([A], [], k: 6));
    }

    [Fact]
    public void Percentile_uses_the_nearest_rank()
    {
        long[] values = [50, 10, 40, 20, 30];

        Assert.Equal(30, RetrievalMetrics.Percentile(values, 50));
        Assert.Equal(50, RetrievalMetrics.Percentile(values, 95));
        Assert.Equal(0, RetrievalMetrics.Percentile([], 50));
    }

    [Theory]
    [InlineData("Kesinti YÜZDE 15 olur", "%15")]
    [InlineData("kesinti % 15", "%15")]
    [InlineData("kesinti 15% uygulanır", "%15")]
    [InlineData("Tazminat 3.000 TL'dir", "3000 TL")]
    [InlineData("Tazminat 3000 ₺", "3.000 TL")]
    [InlineData("İADE KESİNTİSİZ yapılır", "kesintisiz")]
    [InlineData("0–2 yaş arası ücretsiz", "0-2")]
    [InlineData("en  az\n12   saat", "12 saat")]
    public void Facts_match_after_the_shared_normalization(string answer, string fact)
    {
        Assert.True(EvalTextNormalizer.Contains(answer, fact));
    }

    [Theory]
    [InlineData("Ücret 30 TL'dir", "0 TL")]       // the "0 TL" inside "30 TL" does not count
    [InlineData("Toplam 140 kg", "40 kg")]
    [InlineData("Kesinti %30", "%20")]
    [InlineData("112 saat", "12 saat")]
    public void A_number_inside_a_longer_number_does_not_match(string answer, string fact)
    {
        Assert.False(EvalTextNormalizer.Contains(answer, fact));
    }

    [Fact]
    public void A_number_matches_when_it_appears_again_on_its_own()
    {
        Assert.True(EvalTextNormalizer.Contains("140 kg değil, 40 kg", "40 kg"));
    }

    [Fact]
    public void Eval_samples_are_loaded_with_company_filter_sources_and_facts()
    {
        var assistant = EvalSample.Load(Path.Combine(PolicyCorpus.EvalDirectory, "assistant_eval.jsonl"));
        var retrieval = EvalSample.Load(Path.Combine(PolicyCorpus.EvalDirectory, "retrieval_eval.jsonl"));

        // From the assistant set only the two categories that measure RAG are taken.
        Assert.Equal(8, assistant.Count(s => s.Category == "policy"));
        Assert.Equal(3, assistant.Count(s => s.Category == "unanswerable"));
        Assert.Equal(11, assistant.Count);

        Assert.Equal(30, retrieval.Count(s => s.IsAnswerable));
        Assert.Equal(8, retrieval.Count(s => !s.IsAnswerable));
        Assert.Equal(retrieval.Count, retrieval.Select(s => s.Id).Distinct().Count());

        var first = assistant.Single(s => s.Id == "policy-01");
        Assert.Equal("poyraz", first.Company);
        Assert.Equal(["12 saat", "kesintisiz"], first.MustInclude);
        Assert.Equal(new ExpectedSource("poyraz-iade-iptal.md", "İptal süreleri ve kesinti oranları"), Assert.Single(first.ExpectedSources));

        // In an example without a company the filter is empty; unanswerable examples have no expected source.
        Assert.Null(assistant.Single(s => s.Id == "policy-06").Company);
        Assert.All(assistant.Concat(retrieval).Where(s => !s.IsAnswerable), s => Assert.Empty(s.ExpectedSources));
        Assert.All(assistant.Concat(retrieval).Where(s => s.IsAnswerable), s => Assert.NotEmpty(s.ExpectedSources));
    }
}
