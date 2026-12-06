using System.Text.Json.Nodes;
using Xunit;
using static Grob.ReviewReplay.Tests.Fixtures;

namespace Grob.ReviewReplay.Tests;

public sealed class CliTests : IDisposable {
    private readonly string _dir = Directory.CreateTempSubdirectory("review-replay-cli-").FullName;

    public void Dispose() => Directory.Delete(_dir, recursive: true);

    private string P(string name) => Path.Join(_dir, name);

    private static (int Code, string Out, string Err) Run(params string[] args) {
        var stdout = new StringWriter();
        var stderr = new StringWriter();
        var code = Cli.Run(args, stdout, stderr);
        return (code, stdout.ToString(), stderr.ToString());
    }

    private void WriteSplitAndCache() {
        File.WriteAllText(P("split.json"), Json.Write(new Split("test split", [265], [300], [233])));
        Directory.CreateDirectory(P("cache"));
        foreach (var n in new[] { 265, 300 }) {
            File.WriteAllText(P($"cache/{n}.comments.json"), Pages(
                Root(n * 10, First, "2026-11-22T17:46:15Z", "docs/a.md", 3, CrBody("Minor", "C", "T.", "p")),
                Root(n * 10 + 1, First, "2026-11-22T17:46:16Z", "docs/a.md", 9, "**No severity line.**\n\np"),
                Reply(n * 10 + 2, n * 10, "kwakker35", "Fixed in `abc1234`.")));
            File.WriteAllText(P($"cache/{n}.reviews.json"), Pages(Review(First, ReviewBody(Base, First, "docs/a.md"))));
        }
    }

    private void WriteCorpus() {
        WriteSplitAndCache();
        Assert.Equal(0, Run("mine", "--cache", P("cache"), "--split", P("split.json"), "--out", P("corpus.json")).Code);
    }

    [Fact]
    public void No_command_or_an_unknown_one_prints_usage_and_exits_2() {
        var (code, _, err) = Run();
        Assert.Equal(2, code);
        Assert.StartsWith("usage: Grob.ReviewReplay <mine|convert|propose|score>", err);

        Assert.Equal(2, Run("frobnicate").Code);
    }

    [Fact]
    public void A_missing_option_or_value_is_named() {
        var (code, _, err) = Run("mine", "--cache", "x", "--split");
        Assert.Equal(2, code);
        Assert.Contains("--split needs a value.", err);

        Assert.Contains("missing --out.", Run("mine", "--cache", "x", "--split", "y").Err);
    }

    [Fact]
    public void Mine_writes_the_corpus_for_the_split_and_reports_counts() {
        WriteSplitAndCache();

        var (code, output, _) = Run("mine", "--cache", P("cache"), "--split", P("split.json"), "--out", P("corpus.json"));

        Assert.Equal(0, code);
        Assert.Contains("#265: 2 round-1 of 2 findings, 1 proposed fixed, 1 without severity", output);
        Assert.Contains("Total: 4 findings, 2 without severity", output);
        var corpus = Json.Read<Corpus>(File.ReadAllText(P("corpus.json")), "corpus");
        Assert.Equal([265, 300], corpus.Prs.Select(p => p.Number));
        Assert.Equal([233], corpus.Split.Catalogue);
        Assert.Equal("grob-lang/grob", corpus.Repo);
    }

    [Fact]
    public void Mine_reports_a_pr_it_cannot_mine_and_exits_2() {
        WriteSplitAndCache();
        File.WriteAllText(P("cache/300.reviews.json"), "[[]]");

        var (code, _, err) = Run("mine", "--cache", P("cache"), "--split", P("split.json"), "--out", P("corpus.json"));

        Assert.Equal(2, code);
        Assert.Contains("PR #300: no CodeRabbit review of", err);
    }

    [Fact]
    public void Convert_writes_the_ndjson_and_a_meta_record() {
        var result = new JsonObject {
            ["type"] = "result",
            ["subtype"] = "success",
            ["result"] = "1. `docs/a.md:3`: Wrong claim.",
            ["total_cost_usd"] = 1.5,
            ["duration_ms"] = 1000,
        };
        File.WriteAllText(P("s.jsonl"), result.ToJsonString() + "\n");

        var (code, output, _) = Run("convert", "--stream", P("s.jsonl"), "--out", P("265.ndjson"), "--meta", P("265.meta.json"),
            "--pr", "265", "--commit", First, "--base", Base, "--mode", "headless", "--seconds", "275",
            "--prompt", "/code-review high", "--model", "opus", "--effort", "high");

        Assert.Equal(0, code);
        Assert.Contains("1 finding(s) from result-text", output);
        Assert.Equal([new LocalReport("", "docs/a.md", 3, "Wrong claim.")], Ndjson.Parse(File.ReadAllText(P("265.ndjson"))));
        var meta = Json.Read<RunMeta>(File.ReadAllText(P("265.meta.json")), "meta");
        Assert.Equal(new RunMeta(265, First, Base, "headless", "/code-review high", "opus", "high", 275, 1.5, "result-text", 1), meta);
    }

    [Fact]
    public void Convert_reports_an_unreadable_stream_and_exits_2() {
        File.WriteAllText(P("s.jsonl"), "{\"type\":\"system\"}\n");

        var (code, _, err) = Run("convert", "--stream", P("s.jsonl"), "--out", P("o"), "--meta", P("m"),
            "--pr", "265", "--commit", First, "--base", Base, "--mode", "headless", "--seconds", "1",
            "--prompt", "p", "--model", "m", "--effort", "e");

        Assert.Equal(2, code);
        Assert.Contains("The stream has no result event", err);
        Assert.False(File.Exists(P("o")));
    }

    private string[] ConvertArgs(params string[] extra) =>
        ["convert", "--stream", P("s.jsonl"), "--out", P("265.ndjson"), "--meta", P("265.meta.json"),
            "--pr", "265", "--commit", First, "--base", Base, "--mode", "headless", "--seconds", "1", .. extra];

    [Fact]
    public void Convert_checks_every_option_before_writing_anything() {
        File.WriteAllText(P("s.jsonl"), """{"type":"result","subtype":"success","result":"No findings."}""" + "\n");
        string[] noMeta = [.. ConvertArgs("--prompt", "p", "--model", "m", "--effort", "e").Where(a => a != "--meta" && a != P("265.meta.json"))];

        Assert.Contains("missing --meta.", Run(noMeta).Err);
        Assert.False(File.Exists(P("265.ndjson")));

        Assert.Contains("missing --prompt.", Run(ConvertArgs("--model", "m", "--effort", "e")).Err);
        Assert.Contains("missing --model.", Run(ConvertArgs("--prompt", "p", "--effort", "e")).Err);
        Assert.Contains("missing --effort.", Run(ConvertArgs("--prompt", "p", "--model", "m")).Err);
        Assert.False(File.Exists(P("265.ndjson")));
    }

    [Fact]
    public void Convert_removes_its_findings_file_when_the_meta_write_fails() {
        File.WriteAllText(P("s.jsonl"), """{"type":"result","subtype":"success","result":"No findings."}""" + "\n");
        string[] args = [.. ConvertArgs("--prompt", "p", "--model", "m", "--effort", "e")
            .Select(a => a == P("265.meta.json") ? P("missing/265.meta.json") : a)];

        var (code, _, err) = Run(args);
        Assert.Equal(2, code);
        Assert.Contains(P("missing/265.meta.json").Replace('/', Path.DirectorySeparatorChar), err.Replace('/', Path.DirectorySeparatorChar));
        Assert.False(File.Exists(P("265.ndjson")));

        Directory.CreateDirectory(P("missing"));
        Assert.Equal(0, Run(args).Code);
        Assert.True(File.Exists(P("missing/265.meta.json")));
    }

    [Fact]
    public void Convert_refuses_to_overwrite_a_judged_run() {
        File.WriteAllText(P("s.jsonl"), """{"type":"result","subtype":"success","result":"No findings."}""" + "\n");
        File.WriteAllText(P("265.ndjson"), "judged");

        var (code, _, err) = Run(ConvertArgs("--prompt", "p", "--model", "m", "--effort", "e"));

        Assert.Equal(2, code);
        Assert.Contains($"{P("265.ndjson")} already exists; replay under a new run name, since the ledger's verdicts belong to the old file.", err);
        Assert.Equal("judged", File.ReadAllText(P("265.ndjson")));
    }

    [Fact]
    public void Propose_prints_the_worksheet_or_a_skeleton() {
        WriteCorpus();
        Directory.CreateDirectory(P("run"));
        File.WriteAllText(P("run/265.ndjson"), Ndjson.Write([new LocalReport("", "docs/a.md", 4, "Claim.")]));

        var (code, output, _) = Run("propose", "--corpus", P("corpus.json"), "--run-dir", P("run"), "--pr", "265");
        Assert.Equal(0, code);
        Assert.Contains("[0] docs/a.md:4  Claim.", output);

        var skeleton = Run("propose", "--corpus", P("corpus.json"), "--run-dir", P("run"), "--pr", "265", "--skeleton");
        Assert.Equal(0, skeleton.Code);
        var defects = Json.Read<List<Defect>>(skeleton.Out, "skeleton");
        Assert.Null(Assert.Single(defects).Match);
        Assert.Equal("TODO: candidates 2650, 2651", defects[0].Why);
    }

    [Fact]
    public void Score_prints_markdown_writes_it_on_request_and_fails_on_a_bad_ledger() {
        WriteCorpus();
        Directory.CreateDirectory(P("run"));
        File.WriteAllText(P("run/265.ndjson"), Ndjson.Write([new LocalReport("", "docs/a.md", 4, "Claim.")]));
        var ledger = new Ledger("t", "unit", new Dictionary<string, OutcomeJudgement>(), [], new Dictionary<string, string>(),
            new Dictionary<string, IReadOnlyDictionary<string, IReadOnlyList<Defect>>> {
                ["base"] = new Dictionary<string, IReadOnlyList<Defect>> { ["265"] = [new Defect([0], 2650, Verdicts.Hit, "same")] },
            });
        File.WriteAllText(P("ledger.json"), Json.Write(ledger));

        var (code, output, _) = Run("score", "--corpus", P("corpus.json"), "--ledger", P("ledger.json"), "--run", "base",
            "--run-dir", P("run"), "--set", "tuning", "--out", P("score.md"));

        Assert.Equal(0, code);
        Assert.Contains("Recall: 1/1 (100.0%)", output);
        Assert.Equal(output, File.ReadAllText(P("score.md")));

        var bad = Run("score", "--corpus", P("corpus.json"), "--ledger", P("ledger.json"), "--run", "base",
            "--run-dir", P("run"), "--set", "held-out");
        Assert.Equal(2, bad.Code);
        Assert.Contains("Run 'base' has no ledger entry for #300.", bad.Err);

        Assert.Contains("--set is tuning, held-out or all, not 'some'.", Run("score", "--corpus", P("corpus.json"),
            "--ledger", P("ledger.json"), "--run", "base", "--run-dir", P("run"), "--set", "some").Err);
    }
}
