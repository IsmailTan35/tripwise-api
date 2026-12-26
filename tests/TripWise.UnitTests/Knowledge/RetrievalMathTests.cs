using TripWise.Application.Features.Knowledge;

namespace TripWise.UnitTests.Knowledge;

public sealed class RetrievalMathTests
{
    // ---- RRF ----

    [Fact]
    public void Rrf_score_is_the_sum_of_reciprocal_ranks()
    {
        var fused = ReciprocalRankFusion.Fuse<string>([["a", "b", "c"], ["b", "a", "d"]], k: 60);

        var a = fused.Single(item => item.Item == "a");
        var d = fused.Single(item => item.Item == "d");

        Assert.Equal((1.0 / 61) + (1.0 / 62), a.Score, precision: 12);
        Assert.Equal(1.0 / 63, d.Score, precision: 12);
    }

    [Fact]
    public void Rrf_ranks_items_found_by_both_rankings_above_items_found_by_one()
    {
        // "x" is 1st in vector, absent in lexical; "y" is 2nd in both → the one appearing in both lists comes first.
        var fused = ReciprocalRankFusion.Fuse<string>([["x", "y", "z"], ["w", "y"]], k: 60);

        Assert.Equal("y", fused[0].Item);
        Assert.Equal(["y", "x", "w", "z"], fused.Select(item => item.Item));
    }

    [Fact]
    public void Rrf_breaks_ties_by_first_appearance_so_results_are_deterministic()
    {
        var fused = ReciprocalRankFusion.Fuse<int>([[10, 20], [20, 10]], k: 60);

        Assert.Equal(fused[0].Score, fused[1].Score, precision: 12);
        Assert.Equal([10, 20], fused.Select(item => item.Item));
    }

    [Fact]
    public void Rrf_with_a_single_ranking_keeps_its_order_and_handles_empty_input()
    {
        Assert.Equal([3, 1, 2], ReciprocalRankFusion.Fuse<int>([[3, 1, 2]], k: 60).Select(item => item.Item));
        Assert.Empty(ReciprocalRankFusion.Fuse<int>([], k: 60));
        Assert.Empty(ReciprocalRankFusion.Fuse<int>([[], []], k: 60));
    }

    [Fact]
    public void Smaller_k_gives_more_weight_to_top_ranks()
    {
        // "a" is 1st in one list; "b" is 3rd in both lists. A large k flattens the ranks (two votes win), a small k rewards the top.
        IReadOnlyList<IReadOnlyList<string>> rankings = [["a", "p", "b"], ["q", "r", "b"]];

        Assert.Equal("b", ReciprocalRankFusion.Fuse(rankings, k: 60)[0].Item);
        Assert.Equal("a", ReciprocalRankFusion.Fuse(rankings, k: 0)[0].Item);
    }

    // ---- Threshold ----

    [Theory]
    [InlineData(0.0, 1.0)]
    [InlineData(0.35, 0.65)]
    [InlineData(1.0, 0.0)]
    public void Cosine_distance_is_converted_to_similarity(double distance, double expected)
    {
        Assert.Equal(expected, RetrievalGate.ToSimilarity(distance), precision: 12);
    }

    [Theory]
    [InlineData(0.61, 0.60, true)]
    [InlineData(0.60, 0.60, true)]   // the boundary value passes
    [InlineData(0.5999, 0.60, false)]
    [InlineData(-0.2, 0.60, false)]
    [InlineData(0.1, 0.0, true)]     // threshold 0: the gate is off
    public void Gate_passes_only_at_or_above_the_threshold(double similarity, double threshold, bool expected)
    {
        Assert.Equal(expected, RetrievalGate.IsAnswerable(similarity, threshold));
    }

    [Fact]
    public void Gate_rejects_an_empty_corpus_and_invalid_scores()
    {
        Assert.False(RetrievalGate.IsAnswerable(null, 0.0));
        Assert.False(RetrievalGate.IsAnswerable(double.NaN, 0.0));
    }

    // ---- Turkish terms ----

    [Fact]
    public void Tokenizer_folds_case_accents_suffixes_and_drops_stop_words()
    {
        var tokens = TurkishTextTokenizer.Tokenize("Poyraz'da BAGAJIM için kaç kg'a kadar ücretsiz?");

        // "için", "kaç", "kadar" are stop words; the "'da" and "'a" suffixes are dropped; stems are reduced to 4 letters.
        Assert.Equal(["poyr", "baga", "kg", "ucre"], tokens);
    }

    [Theory]
    [InlineData("açığa", "acig")]       // correct spelling
    [InlineData("açıga", "acig")]       // the typo in the evaluation set
    [InlineData("ISPARTA", "ispa")]     // tr-TR: I → ı → i
    [InlineData("İPTAL", "ipta")]
    [InlineData("köpeği", "kope")]
    [InlineData("köpek", "kope")]
    [InlineData("12", "12")]
    public void Tokenizer_maps_spelling_variants_to_the_same_term(string word, string expected)
    {
        Assert.Equal([expected], TurkishTextTokenizer.Tokenize(word));
    }

    // ---- BM25 ----

    [Fact]
    public void Bm25_scores_only_documents_that_share_a_term_and_prefers_rarer_terms()
    {
        string[] documents =
        [
            "Evcil hayvan taşıma kuralları: kedi ve küçük ırk köpek kabul edilir.",
            "Ücretsiz bagaj hakkı 30 kg, en fazla 2 parça.",
            "Fazla bagaj ücreti her 10 kg için 100 TL.",
        ];

        var scores = Bm25Scorer.Score("kedimi yanımda götürebilir miyim, bagaj sayılır mı", documents);

        // "kedi" appears in a single document (distinctive), "bagaj" in two: the kedi document gets the highest score.
        Assert.True(scores[0] > scores[1]);
        Assert.True(scores[1] > 0);
        Assert.True(scores[2] > 0);
    }

    [Fact]
    public void Bm25_gives_zero_when_nothing_matches_or_the_query_has_only_stop_words()
    {
        string[] documents = ["Ücretsiz bagaj hakkı 30 kg.", "İade 3 iş günü içinde yapılır."];

        Assert.All(Bm25Scorer.Score("öğrenci indirimi", documents), score => Assert.Equal(0, score));
        Assert.All(Bm25Scorer.Score("bu ne kadar", documents), score => Assert.Equal(0, score));
        Assert.Empty(Bm25Scorer.Score("bagaj", []));
    }

    [Fact]
    public void Bm25_matches_numbers_exactly()
    {
        string[] documents = ["Kalkışa 12 saat kala kesinti yok.", "Kalkışa 2 saat kala iade yok."];

        var scores = Bm25Scorer.Score("12 saat", documents);

        Assert.True(scores[0] > scores[1]);
    }
}
