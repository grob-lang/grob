using System.Globalization;
using Xunit;

namespace Grob.ReviewReplay.Tests;

/// <summary>
/// The committed corpus, ledger and runs, copied beside the test assembly: each must load
/// under the strict options and every judged run must score, so a hand edit that breaks the
/// ledger fails at PR time rather than at the next re-score.
/// </summary>
public sealed class LiveDataTests {
    private static readonly string Data = Path.Join(AppContext.BaseDirectory, "data");

    private static Corpus LoadCorpus() => Json.Read<Corpus>(File.ReadAllText(Path.Join(Data, "corpus.json")), "corpus");

    private static Ledger LoadLedger() => Json.Read<Ledger>(File.ReadAllText(Path.Join(Data, "ledger.json")), "ledger");

    [Fact]
    public void The_corpus_embeds_the_committed_split() {
        var committed = Json.Read<Split>(File.ReadAllText(Path.Join(Data, "split.json")), "split");
        var embedded = LoadCorpus().Split;

        Assert.Equal(committed.Tuning, embedded.Tuning);
        Assert.Equal(committed.HeldOut, embedded.HeldOut);
        Assert.Equal(committed.Catalogue, embedded.Catalogue);
        Assert.Equal(committed.About, embedded.About);
    }

    [Fact]
    public void The_corpus_holds_exactly_the_split_and_no_catalogue_pr_is_held_out() {
        var corpus = LoadCorpus();
        var split = corpus.Split;

        Assert.Equal(split.Tuning.Concat(split.HeldOut).Order(), corpus.Prs.Select(p => p.Number));
        Assert.Empty(split.Tuning.Intersect(split.HeldOut));
        Assert.Empty(split.HeldOut.Intersect(split.Catalogue));
    }

    [Fact]
    public void Every_corpus_pr_has_a_base_files_and_known_outcomes() {
        foreach (var pr in LoadCorpus().Prs) {
            Assert.Matches("^[0-9a-f]{40}$", pr.Base);
            Assert.Matches("^[0-9a-f]{40}$", pr.ReviewedCommit);
            Assert.NotEmpty(pr.SelectedFiles);
            Assert.Contains(pr.Findings, f => f.Round == 1);
            Assert.All(pr.Findings, f => Assert.True(Outcomes.IsKnownName(f.Outcome), $"#{pr.Number} {f.Id}: {f.Outcome}"));
        }
    }

    [Fact]
    public void Every_judged_run_scores_against_its_committed_reports() {
        var corpus = LoadCorpus();
        var ledger = LoadLedger();

        var split = corpus.Split;
        IReadOnlyList<int>[] sets = [split.Tuning, split.HeldOut, [.. split.Tuning, .. split.HeldOut]];

        foreach (var (run, entries) in ledger.Runs) {
            var judged = entries.Keys.Select(k => int.Parse(k, CultureInfo.InvariantCulture)).Order().ToList();
            var prs = Array.Find(sets, s => s.Order().SequenceEqual(judged));
            Assert.True(prs is not null, $"{run} judges {string.Join(", ", judged)}, which is not the whole tuning, held-out or full set.");
            var reports = prs.ToDictionary(n => n,
                n => Ndjson.Parse(File.ReadAllText(Path.Join(Data, "runs", run, $"{n}.ndjson"))));

            var score = Scorer.Score(corpus, ledger, run, prs, reports);

            Assert.Equal(prs.Count, score.Prs.Count);
        }
    }
}
