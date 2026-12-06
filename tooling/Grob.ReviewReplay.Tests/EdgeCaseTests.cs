using System.Text.Json.Nodes;
using Xunit;
using static Grob.ReviewReplay.Tests.Fixtures;

namespace Grob.ReviewReplay.Tests;

/// <summary>The less travelled paths of each component: absent fields, alternative shapes and orderings.</summary>
public sealed class EdgeCaseTests {
    // --- Miner ---

    [Fact]
    public void Miner_takes_the_scope_of_the_review_that_posted_the_first_finding_from_a_flat_listing() {
        var reviews = new JsonArray(
            Review(First, ReviewBody(Second, First, "docs/x.md"), id: 50),
            Review(First, ReviewBody(Base, First, "docs/a.md"), id: 100)).ToJsonString();
        var comments = new JsonArray(Root(1, First, "2026-11-22T17:46:15Z", "docs/a.md", null, CrBody("Minor", "C", "T.", "p"))).ToJsonString();

        var pr = Miner.MinePr(265, comments, reviews);

        Assert.Equal(Base, pr.Base);
        Assert.Equal(["docs/a.md"], pr.SelectedFiles);
        Assert.Null(Assert.Single(pr.Findings).Line);
    }

    [Fact]
    public void Miner_rejects_a_posting_review_whose_range_ends_at_another_commit() {
        var reviews = Pages(Review(First, ReviewBody(Base, Second, "docs/a.md")), Review(First, ReviewBody(Base, First, "docs/a.md"), id: 7));
        var comments = Pages(Root(1, First, "2026-11-22T17:46:15Z", "docs/a.md", 3, CrBody("Minor", "C", "T.", "p")));

        var ex = Assert.Throws<InvalidDataException>(() => Miner.MinePr(265, comments, reviews));

        Assert.Equal($"PR #265: no CodeRabbit review of {First} states its base.", ex.Message);
    }

    [Fact]
    public void Miner_reads_a_review_without_a_file_list_as_no_files() {
        var reviews = Pages(Review(First, $"Reviewing files that changed from the base of the PR and between {Base} and {First}."));
        var comments = Pages(Root(1, First, "2026-11-22T17:46:15Z", "docs/a.md", 3, CrBody("Minor", "C", "T.", "p")));

        Assert.Empty(Miner.MinePr(265, comments, reviews).SelectedFiles);
    }

    [Fact]
    public void Miner_orders_findings_made_at_the_same_moment_by_id() {
        var reviews = Pages(Review(First, ReviewBody(Base, First, "docs/a.md")));
        var comments = Pages(
            Root(9, First, "2026-11-22T17:46:15Z", "docs/a.md", 3, CrBody("Minor", "C", "Nine.", "p")),
            Root(4, First, "2026-11-22T17:46:15Z", "docs/a.md", 5, CrBody("Minor", "C", "Four.", "p")));

        Assert.Equal([4L, 9L], Miner.MinePr(265, comments, reviews).Findings.Select(f => f.Id));
    }

    [Fact]
    public void A_reply_without_a_marker_leaves_the_finding_unknown() {
        Assert.Equal((Outcomes.Unknown, "reply has no marker"), Miner.ProposeOutcome(["Thanks, looking."], "body"));
        Assert.Equal((Outcomes.Unknown, "coderabbit marked it addressed; reply has no marker"),
            Miner.ProposeOutcome(["Thanks, looking."], "✅ Addressed in commit abc"));
    }

    [Fact]
    public void A_long_reply_is_cut_to_its_first_120_characters_in_the_basis() {
        var reply = "Fixed in `abc1234`. " + new string('x', 200) + "\nSecond line.";

        var (_, basis) = Miner.ProposeOutcome([reply], "body");

        Assert.Equal("reply: " + reply[..120], basis);
    }

    // --- Corpus and Json ---

    [Fact]
    public void Corpus_names_a_missing_pr_and_json_rejects_a_null_document() {
        var corpus = new Corpus("a", "r", new Split("s", [], [], []), []);

        Assert.Equal("PR #7 is not in the corpus.", Assert.Throws<InvalidDataException>(() => corpus.Pr(7)).Message);
        Assert.Equal("ledger is empty.", Assert.Throws<InvalidDataException>(() => Json.Read<Ledger>("null", "ledger")).Message);
    }

    [Fact]
    public void Json_rejects_a_field_no_record_declares() {
        Assert.Throws<System.Text.Json.JsonException>(() =>
            Json.Read<OutcomeJudgement>("""{"outcome":"fixed","why":"w","extra":1}""", "judgement"));
    }

    // --- Ndjson ---

    [Fact]
    public void Ndjson_skips_a_record_without_a_type() {
        Assert.Empty(Ndjson.Parse("{\"severity\":\"minor\"}\n{\"type\":\"complete\",\"findings\":0}"));
    }

    // --- StreamConverter ---

    [Fact]
    public void A_result_without_cost_or_text_and_odd_lines_still_converts() {
        var stream = "[1,2]\n" +
                     """{"type":"assistant","message":{"content":"plain"}}""" + "\n" +
                     """{"type":"assistant","message":{}}""" + "\n" +
                     """{"type":"assistant"}""" + "\n" +
                     """{"no":"type"}""" + "\n" +
                     """{"type":"result","subtype":"success","total_cost_usd":null,"result":"No findings."}""" + "\n";

        var result = StreamConverter.Convert(stream);

        Assert.Null(result.CostUsd);
        Assert.Null(result.DurationMs);
        Assert.Empty(result.Reports);
    }

    [Fact]
    public void A_result_event_without_text_is_an_error() {
        Assert.Throws<InvalidDataException>(() => StreamConverter.Convert("""{"type":"result","subtype":"success"}"""));
    }

    [Fact]
    public void A_report_call_without_findings_or_lines_converts_what_it_has() {
        const string empty = """{"type":"assistant","message":{"content":[{"type":"tool_use","name":"ReportFindings","input":{}}]}}""";
        const string noLine = """{"type":"assistant","message":{"content":[{"type":"text","text":"x"},{"type":"tool_use","name":"ReportFindings","input":{"findings":[{"file":"a.md","summary":"s"}]}}]}}""";
        const string result = """{"type":"result","subtype":"success","result":"x"}""";

        Assert.Empty(StreamConverter.Convert(empty + "\n" + result).Reports);
        Assert.Equal([new LocalReport("", "a.md", 0, "s")], StreamConverter.Convert(noLine + "\n" + result).Reports);
    }

    // --- Proposer ---

    [Fact]
    public void A_report_past_the_end_of_a_range_measures_from_its_last_line() {
        var pr = new CorpusPr(1, "c", "b", [], [new Finding(5, 1, "c", "a.md", 20, 10, "", "", "T", "", Outcomes.Fixed, "")]);

        Assert.Single(Proposer.Propose(pr, [new LocalReport("", "a.md", 25, "x")], 5)[0].Candidates);
        Assert.Empty(Proposer.Propose(pr, [new LocalReport("", "a.md", 26, "x")], 5)[0].Candidates);
        Assert.Single(Proposer.Propose(pr, [new LocalReport("", "a.md", 15, "x")], 5)[0].Candidates);
    }

    [Fact]
    public void The_worksheet_cuts_a_long_first_line() {
        var pr = new CorpusPr(1, "c", "b", [], []);

        var text = Proposer.Render(pr, [new LocalReport("", "a.md", 1, new string('y', 200))], 5);

        Assert.Contains(new string('y', 160) + "…", text);
    }

    // --- Scorer ---

    [Fact]
    public void Scorer_rejects_a_non_numeric_override_and_a_group_on_a_pr_outside_the_corpus() {
        var corpus = new Corpus("a", "r", new Split("s", [1], [], []),
            [new CorpusPr(1, "c", "b", [], [new Finding(5, 1, "c", "a.md", 2, null, "", "", "T", "", Outcomes.Fixed, "")])]);
        var ledger = new Ledger("a", "u",
            new Dictionary<string, OutcomeJudgement> { ["abc"] = new(Outcomes.Fixed, "") },
            [new CrGroup(99, [5], "")], new Dictionary<string, string>(),
            new Dictionary<string, IReadOnlyDictionary<string, IReadOnlyList<Defect>>> {
                ["r"] = new Dictionary<string, IReadOnlyList<Defect>> { ["1"] = [new Defect([0], 77, Verdicts.Hit, "")] },
            });

        var msg = Assert.Throws<InvalidDataException>(() => Scorer.Score(corpus, ledger, "r", [1],
            new Dictionary<int, IReadOnlyList<LocalReport>> { [1] = [new LocalReport("", "a.md", 2, "x")] })).Message;

        Assert.Contains("Outcome override for abc: no such finding.", msg);
        Assert.Contains("Group #99 [5]: finding 5 is not a round-1 finding of this PR.", msg);
        Assert.Contains("#1 defect [0]: finding 77 is not a round-1 finding of this PR.", msg);
    }

    [Fact]
    public void Patterns_sort_numbers_first_then_names() {
        static Finding F(long id) => new(id, 1, "c", "a.md", (int)id, null, "", "", "T", "", Outcomes.Fixed, "");
        var corpus = new Corpus("a", "r", new Split("s", [1], [], []), [new CorpusPr(1, "c", "b", [], [F(1), F(2), F(3), F(4)])]);
        var ledger = new Ledger("a", "u", new Dictionary<string, OutcomeJudgement>(), [],
            new Dictionary<string, string> { ["1"] = "gap", ["2"] = "10", ["3"] = "2", ["4"] = "fact" },
            new Dictionary<string, IReadOnlyDictionary<string, IReadOnlyList<Defect>>> {
                ["r"] = new Dictionary<string, IReadOnlyList<Defect>> { ["1"] = [] },
            });

        var score = Scorer.Score(corpus, ledger, "r", [1], new Dictionary<int, IReadOnlyList<LocalReport>> { [1] = [] });

        Assert.Equal(["2", "10", "fact", "gap"], score.Patterns.Select(p => p.Pattern));
    }

    [Fact]
    public void Scorer_rejects_a_defect_with_no_reports() {
        var corpus = new Corpus("a", "r", new Split("s", [1], [], []), [new CorpusPr(1, "c", "b", [], [])]);
        var ledger = new Ledger("a", "u", new Dictionary<string, OutcomeJudgement>(), [], new Dictionary<string, string>(),
            new Dictionary<string, IReadOnlyDictionary<string, IReadOnlyList<Defect>>> {
                ["r"] = new Dictionary<string, IReadOnlyList<Defect>> {
                    ["1"] = [new Defect([0], null, Verdicts.Noise, ""), new Defect([], null, Verdicts.ValidExtra, "")],
                },
            });

        var msg = Assert.Throws<InvalidDataException>(() => Scorer.Score(corpus, ledger, "r", [1],
            new Dictionary<int, IReadOnlyList<LocalReport>> { [1] = [new LocalReport("", "a.md", 1, "x")] })).Message;

        Assert.Equal("#1 defect []: a defect has at least one report.", msg);
    }

    // --- Cli ---

    private static (int Code, string Err) Run(params string[] args) {
        var err = new StringWriter();
        return (Cli.Run(args, new StringWriter(), err), err.ToString());
    }

    [Fact]
    public void Cli_rejects_a_positional_argument_and_a_non_numeric_number() {
        Assert.Contains("unexpected argument 'stray'.", Run("mine", "stray").Err);
        Assert.Contains("--pr is not a whole number.", Run("propose", "--corpus", "c", "--run-dir", "d", "--pr", "x").Err);
    }

    [Fact]
    public void Cli_reports_a_missing_file_and_scores_a_set_whose_reports_are_absent() {
        var dir = Directory.CreateTempSubdirectory("review-replay-edge-").FullName;
        try {
            Assert.Equal(2, Run("score", "--corpus", Path.Join(dir, "none.json"), "--ledger", "l", "--run", "r",
                "--run-dir", dir, "--set", "all").Code);

            var corpus = new Corpus("a", "r", new Split("s", [1], [2], []), [
                new CorpusPr(1, "c", "b", ["a.md"], [new Finding(5, 1, "c", "a.md", 2, null, "", "", "T", "", Outcomes.Fixed, "")]),
                new CorpusPr(2, "c", "b", ["a.md"], [new Finding(6, 1, "c", "a.md", 2, null, "", "", "T", "", Outcomes.Fixed, "")])]);
            File.WriteAllText(Path.Join(dir, "corpus.json"), Json.Write(corpus));
            File.WriteAllText(Path.Join(dir, "ledger.json"), Json.Write(new Ledger("a", "u", new Dictionary<string, OutcomeJudgement>(), [],
                new Dictionary<string, string>(), new Dictionary<string, IReadOnlyDictionary<string, IReadOnlyList<Defect>>> {
                    ["r"] = new Dictionary<string, IReadOnlyList<Defect>> { ["1"] = [], ["2"] = [] },
                })));

            var (code, err) = Run("score", "--corpus", Path.Join(dir, "corpus.json"), "--ledger", Path.Join(dir, "ledger.json"),
                "--run", "r", "--run-dir", dir, "--set", "all");

            Assert.Equal(2, code);
            Assert.Contains("Run 'r' has no reports for #1.", err);
            Assert.Contains("Run 'r' has no reports for #2.", err);

            File.WriteAllText(Path.Join(dir, "1.ndjson"), Ndjson.Write([new LocalReport("", "a.md", 9, "x")]));
            var window = new StringWriter();
            Assert.Equal(0, Cli.Run(["propose", "--corpus", Path.Join(dir, "corpus.json"), "--run-dir", dir, "--pr", "1",
                "--window", "7"], window, new StringWriter()));
            Assert.Contains("    -> 5 fixed L2 T", window.ToString());
        } finally {
            Directory.Delete(dir, recursive: true);
        }
    }
}
