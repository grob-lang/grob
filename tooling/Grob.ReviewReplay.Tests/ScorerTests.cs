using Xunit;

namespace Grob.ReviewReplay.Tests;

public sealed class ScorerTests {
    private const string Run = "baseline";

    private static Finding F(long id, string outcome, int round = 1, string path = "docs/a.md", int? line = 10) =>
        new(id, round, "c", path, line, null, "Minor", "C", $"Title {id}", "Body", outcome, "test");

    // Round 1: 1 fixed, 2 and 3 fixed (one defect, grouped), 4 pushed back, 5 unknown,
    // 7 unknown in the corpus but judged stale. 6 is a round-2 finding and never counts.
    private static Corpus Corpus() => new(
        "test", "o/r",
        new Split("test", [265], [300], []),
        [new CorpusPr(265, "c", "b", ["docs/a.md"], [
            F(1, Outcomes.Fixed), F(2, Outcomes.Fixed), F(3, Outcomes.Fixed), F(4, Outcomes.PushedBack),
            F(5, Outcomes.Unknown), F(6, Outcomes.Fixed, round: 2), F(7, Outcomes.Unknown)])]);

    private static LocalReport R(int line) => new("minor", "docs/a.md", line, $"Report at {line}");

    private static readonly IReadOnlyDictionary<int, IReadOnlyList<LocalReport>> Reports =
        new Dictionary<int, IReadOnlyList<LocalReport>> { [265] = [R(10), R(20), R(30), R(40), R(11), R(60)] };

    private static Ledger Ledger(IReadOnlyList<Defect>? defects = null,
        IReadOnlyList<CrGroup>? groups = null, Dictionary<string, OutcomeJudgement>? outcomes = null) => new(
        "test", "one defect, any site",
        outcomes ?? new Dictionary<string, OutcomeJudgement> { ["7"] = new(Outcomes.Stale, "line 9 already checks it") },
        groups ?? [new CrGroup(265, [2, 3], "same fact at two sites")],
        new Dictionary<string, string> { ["1"] = "3", ["2"] = "1", ["3"] = "1" },
        new Dictionary<string, IReadOnlyDictionary<string, IReadOnlyList<Defect>>> {
            [Run] = new Dictionary<string, IReadOnlyList<Defect>> {
                ["265"] = defects ?? [
                    new([0, 4], 2, Verdicts.Hit, "same defect as 2"),
                    new([1], 4, Verdicts.Noise, "we pushed this back"),
                    new([2], null, Verdicts.ValidExtra, "a real gap"),
                    new([3], 5, Verdicts.Excluded, "outcome unknown"),
                    new([5], null, Verdicts.Noise, "not a defect"),
                ],
            },
        });

    private static Score ScoreIt(Ledger ledger) => Scorer.Score(Corpus(), ledger, Run, [265], Reports);

    [Fact]
    public void Recall_counts_fixed_round_one_units_with_a_group_as_one_unit() {
        var score = ScoreIt(Ledger());

        var pr = Assert.Single(score.Prs);
        Assert.Equal(2, pr.FixedUnits);
        Assert.Equal(1, pr.HitUnits);
        Assert.Equal(0.5, score.Recall);
    }

    [Fact]
    public void Local_noise_counts_noise_defects_and_every_duplicate_over_reports_less_excluded_primaries() {
        var pr = Assert.Single(ScoreIt(Ledger()).Prs);

        Assert.Equal(6, pr.Reports);
        Assert.Equal(3, pr.NoiseReports);
        Assert.Equal(5, pr.NoiseDenominator);
    }

    [Fact]
    public void CodeRabbit_noise_uses_judged_outcomes_and_leaves_out_unknowns_and_later_rounds() {
        var score = ScoreIt(Ledger());

        var pr = Assert.Single(score.Prs);
        Assert.Equal(2, pr.CrNoise);
        Assert.Equal(5, pr.CrKnown);
        Assert.Equal(0.4, score.CrNoiseRate);
        Assert.Equal(0.6, score.LocalNoiseRate);
    }

    [Fact]
    public void Lists_valid_extras_misses_and_recall_per_pattern() {
        var score = ScoreIt(Ledger());

        var extra = Assert.Single(score.Extras);
        Assert.Equal(265, extra.Pr);
        Assert.Equal(30, extra.Report.StartLine);
        Assert.Equal("a real gap", extra.Why);

        var missed = Assert.Single(score.Missed);
        Assert.Equal([1L], missed.Ids);
        Assert.Equal("3", missed.Pattern);

        Assert.Equal([("1", 1, 1), ("3", 1, 0)], score.Patterns.Select(p => (p.Pattern, p.FixedUnits, p.HitUnits)));
    }

    [Fact]
    public void An_untagged_unit_falls_under_untagged() {
        var corpus = Corpus() with { Prs = [Corpus().Prs[0] with { Findings = [F(9, Outcomes.Fixed)] }] };
        var ledger = Ledger(defects: [], groups: [], outcomes: []) with {
            Patterns = new Dictionary<string, string>(),
        };

        var score = Scorer.Score(corpus, ledger, Run,
            [265], new Dictionary<int, IReadOnlyList<LocalReport>> { [265] = [] });

        Assert.Equal([("untagged", 1, 0)], score.Patterns.Select(p => (p.Pattern, p.FixedUnits, p.HitUnits)));
        Assert.Equal(0, score.Recall);
        Assert.Equal(0, score.LocalNoiseRate);
    }

    [Fact]
    public void Markdown_carries_the_totals_and_a_row_per_pr_and_pattern() {
        var md = ScoreIt(Ledger()).ToMarkdown();

        Assert.Contains("Recall: 1/2 (50.0%)", md);
        Assert.Contains("Local noise: 3/5 (60.0%)", md);
        Assert.Contains("CodeRabbit noise: 2/5 (40.0%)", md);
        Assert.Contains("| #265 | 1/2 | 3/5 | 2/5 | 1 |", md);
        Assert.Contains("| 3 | 0/1 |", md);
        Assert.Contains("#265 `docs/a.md:30`: a real gap", md);
        Assert.Contains("#265 [3] Title 1", md);
    }

    private static string Fails(Ledger ledger, IReadOnlyDictionary<int, IReadOnlyList<LocalReport>>? reports = null) =>
        Assert.Throws<InvalidDataException>(() => Scorer.Score(Corpus(), ledger, Run, [265], reports ?? Reports)).Message;

    [Fact]
    public void Rejects_a_verdict_that_disagrees_with_the_matched_outcome() {
        var msg = Fails(Ledger(defects: [
            new([0, 1, 2, 3, 4, 5], 4, Verdicts.Hit, "wrong")]));
        Assert.Contains("#265 defect [0,1,2,3,4,5]: matched finding 4 is pushed-back, so the verdict is noise, not hit.", msg);
    }

    [Fact]
    public void Rejects_reports_that_are_missing_duplicated_or_out_of_range() {
        var msg = Fails(Ledger(defects: [
            new([0, 1], null, Verdicts.Noise, ""), new([1, 9], null, Verdicts.Noise, "")]));
        Assert.Contains("#265: report 1 is in more than one defect.", msg);
        Assert.Contains("#265: report 9 is out of range (6 reports).", msg);
        Assert.Contains("#265: reports 2, 3, 4, 5 are in no defect.", msg);
    }

    [Fact]
    public void Rejects_a_match_outside_round_one_or_matched_twice_and_a_bad_unmatched_verdict() {
        var msg = Fails(Ledger(defects: [
            new([0], 6, Verdicts.Hit, ""), new([1], 2, Verdicts.Hit, ""), new([2], 3, Verdicts.Hit, ""),
            new([3], null, Verdicts.Hit, ""), new([4, 5], null, "maybe", "")]));
        Assert.Contains("#265 defect [0]: finding 6 is not a round-1 finding of this PR.", msg);
        Assert.Contains("#265: findings 2, 3 (one unit) are matched by more than one defect; merge those defects.", msg);
        Assert.Contains("#265 defect [3]: an unmatched defect is noise or valid-extra, not hit.", msg);
        Assert.Contains("#265 defect [4,5]: an unmatched defect is noise or valid-extra, not maybe.", msg);
    }

    [Fact]
    public void Rejects_bad_outcome_overrides_groups_and_pattern_ids() {
        var ledger = Ledger(
            outcomes: new Dictionary<string, OutcomeJudgement> { ["99"] = new(Outcomes.Fixed, ""), ["1"] = new("solved", "") },
            groups: [new CrGroup(265, [1, 4], ""), new CrGroup(265, [1, 6], "")]) with {
            Patterns = new Dictionary<string, string> { ["98"] = "1" },
        };

        var msg = Fails(ledger);
        Assert.Contains("Outcome override for 99: no such finding.", msg);
        Assert.Contains("Outcome override for 1: 'solved' is not an outcome.", msg);
        Assert.Contains("Group #265 [1,4]: its findings have different outcomes.", msg);
        Assert.Contains("Group #265 [1,6]: finding 6 is not a round-1 finding of this PR.", msg);
        Assert.Contains("Group #265 [1,6]: finding 1 is already in another group.", msg);
        Assert.Contains("Pattern tag for 98: no such finding.", msg);
    }

    [Fact]
    public void Rejects_a_missing_run_pr_entry_or_report_file() {
        var noRun = Ledger() with { Runs = new Dictionary<string, IReadOnlyDictionary<string, IReadOnlyList<Defect>>>() };
        Assert.Contains("The ledger has no run 'baseline'.", Fails(noRun));

        var noPr = Ledger() with {
            Runs = new Dictionary<string, IReadOnlyDictionary<string, IReadOnlyList<Defect>>> {
                [Run] = new Dictionary<string, IReadOnlyList<Defect>>(),
            },
        };
        Assert.Contains("Run 'baseline' has no ledger entry for #265.", Fails(noPr));

        Assert.Contains("Run 'baseline' has no reports for #265.", Fails(Ledger(), new Dictionary<int, IReadOnlyList<LocalReport>>()));
    }
}
