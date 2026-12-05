using Xunit;

namespace Grob.Integration.Tests.PublicSamples;

/// <summary>
/// The lesson check (D-475, D-476) on planted pages: every block under <c>docs/learn/</c> is judged
/// by the public samples gate's verdict, and the placeholder guard of <c>grob-learning-path.md</c>
/// §3.2 and §9.2 holds each page to one way of waiting. Blocks run through the real pipeline, so a
/// block's class is what the CLI gives it today.
/// </summary>
public sealed class LessonCheckTests {
    private const string Files = "docs/learn/path/10-files.md";
    private const string Tooling = "docs/learn/path/15-tooling.md";
    private const string FinalProject = "docs/learn/path/16-final-project.md";
    private const string Strings = "docs/learn/path/02-strings.md";

    private const string FsBlock = "print(fs.exists(\"a.txt\"))\n";
    private const string FsAndJsonBlock = "data := json.parse(\"{}\")\nprint(fs.exists(\"a.txt\"))\n";
    private const string FsAndParamBlock = "param source: string\nprint(fs.exists(source))\n";
    private const string ParamBlock = "param source: string\nprint(source)\n";
    private const string RunningBlock = "print(\"hello\")\n";

    private const string RegisterText =
        "### Open items\n\n| # | Item | Raised by | Owner | Completion criterion |\n|---|---|---|---|---|\n" +
        "| R-115 | **No *Files* lesson.** | D-474 | The sweep | `docs/learn/path/10-files.md` is a written lesson |\n" +
        "| R-116 | **No *Running processes* lesson.** | D-474 | The sweep | `docs/learn/path/11-running-processes.md` is a written lesson |\n" +
        "| R-120 | **No *Tooling* lesson.** | D-474 | The sweep | `docs/learn/path/15-tooling.md` is a written lesson |\n" +
        "| R-121 | **No final project.** | D-474 | The sweep | `docs/learn/path/16-final-project.md` is a written lesson |\n" +
        "| R-122 | **The gate does not read `docs/learn/`.** | D-474 | The gate | it reads `path/15-tooling.md` |\n\n" +
        "### Closed items\n\n| # | Item | Raised by | Closed by | How |\n|---|---|---|---|---|\n" +
        "| R-01 | **E4202 removed.** | D-410 | **D-425** | gone |\n";

    private static readonly LessonRegister Register = LessonRegister.Parse(RegisterText);

    private static string Placeholder(string frontMatter, params (string Info, string Source)[] blocks) =>
        Page("---\ntitle: Files\nsidebar_position: 10\nstatus: placeholder\n" + frontMatter + "---\n", blocks);

    private static string Written(params (string Info, string Source)[] blocks) =>
        Page("---\ntitle: Strings\nsidebar_position: 2\n---\n", blocks);

    private static string Page(string frontMatter, (string Info, string Source)[] blocks) =>
        frontMatter + "\n# Files\n\nWhat the lesson will teach.\n\n" +
        string.Concat(blocks.Select(b => $"```grob{(b.Info.Length == 0 ? "" : " " + b.Info)}\n{b.Source}```\n\n"));

    private static IReadOnlyList<string> Check(string path, string text) =>
        LessonCheck.Check([(path, text)], Register, source => SampleRunner.Run(source, PublicSampleCorpus.FixtureEnvironment));

    /// <summary>The display name of the page's <paramref name="index"/>th block, the prefix of its findings.</summary>
    private static string Block(string path, string text, int index = 0) =>
        SampleExtractor.Extract(path, text)[index].DisplayName;

    // -----------------------------------------------------------------------
    // Placeholders that wait correctly
    // -----------------------------------------------------------------------

    [Fact]
    public void Placeholder_ExcusedForItsOwnNamespace_Passes() {
        Assert.Empty(Check(Files, Placeholder("waits-for: R-115\nneeds: [fs]\n", ("", FsBlock))));
    }

    [Fact]
    public void Tooling_BlocklessPlaceholder_Passes() {
        Assert.Empty(Check(Tooling, Placeholder("waits-for: R-120\nneeds: []\n")));
    }

    [Fact]
    public void FinalProject_ParamBlockBlockedByItsRow_Passes() {
        // The final project waits for `fs` (9C) and `param` (Sprint 10). Its blocks use `param`
        // alone until `fs` lands: an `fs` call would be excused, and the compile would stop before
        // the `param` that keeps the block waiting. Once `fs` is built, a block may use both.
        Assert.Empty(Check(FinalProject, Placeholder("waits-for: R-121\nneeds: []\n", ("blocked-by=R-121", ParamBlock))));
    }

    // -----------------------------------------------------------------------
    // The placeholder guard
    // -----------------------------------------------------------------------

    [Fact]
    public void Placeholder_EveryBlockRuns_IsDue() {
        Assert.Equal(
            [$"{Files}: is a placeholder, but no block on it is excused or blocked: what it waits for has landed, " +
             "so write the lesson at the next release sweep"],
            Check(Files, Placeholder("waits-for: R-115\nneeds: [fs]\n", ("", RunningBlock))));
    }

    [Fact]
    public void Placeholder_NoBlockOutsideTheClosedList_Fails() {
        Assert.Equal(
            [$"{Files}: is a placeholder with no grob block; only {Tooling} may wait without one, " +
             "so add a block of the code the lesson will teach"],
            Check(Files, Placeholder("waits-for: R-115\nneeds: [fs]\n")));
    }

    [Fact]
    public void Placeholder_NoWaitsFor_FailsAndNamesTheRow() {
        Assert.Equal(
            [$"{Files}: is a placeholder with no waits-for; name its own register row: " +
             "the open row whose completion criterion names this page is R-115"],
            Check(Files, Placeholder("needs: [fs]\n", ("", FsBlock))));
    }

    [Fact]
    public void Placeholder_NoWaitsForAndNoRowNamesIt_SaysSo() {
        const string page = "docs/learn/path/09-unknown.md";

        Assert.Equal(
            [$"{page}: is a placeholder with no waits-for; name its own register row: " +
             "no open row's completion criterion names this page"],
            Check(page, Placeholder("needs: [fs]\n", ("", FsBlock))));
    }

    [Fact]
    public void Placeholder_MalformedNeeds_IsReportedOnce() {
        Assert.Equal(
            [$"{Files}: needs 'fs' is not a bracketed list; write it as [fs], [json, csv] or []"],
            Check(Files, Placeholder("waits-for: R-115\nneeds: fs\n", ("", FsBlock))));
    }

    [Fact]
    public void Placeholder_EmptyNeedsAndEveryUnmarkedBlockRuns_IsDueWithNoBlockerAdvice() {
        // The author has removed a stale blocked-by after the feature landed; marking the block
        // again would fail it for a token it no longer needs.
        Assert.Equal(
            [$"{FinalProject}: is a placeholder, but no block on it is excused or blocked: what it waits for has landed, " +
             "so write the lesson at the next release sweep"],
            Check(FinalProject, Placeholder("waits-for: R-121\nneeds: []\n", ("", RunningBlock))));
    }

    [Fact]
    public void Placeholder_EmptyNeedsCleanBlockBesideABlockedOne_Fails() {
        string text = Placeholder("waits-for: R-121\nneeds: []\n", ("blocked-by=R-121", ParamBlock), ("", RunningBlock));

        Assert.Equal(
            [$"{Block(FinalProject, text, 1)}: runs clean on a placeholder whose needs is empty; " +
             "a page that waits for its row holds only blocks carrying blocked-by=R-121"],
            Check(FinalProject, text));
    }

    [Fact]
    public void Files_WaitsForAnotherOpenRow_Fails() {
        Assert.Equal(
            [$"{Files}: waits for R-116, but the open row whose completion criterion names this page is R-115"],
            Check(Files, Placeholder("waits-for: R-116\nneeds: [fs]\n", ("", FsBlock))));
    }

    [Fact]
    public void Placeholder_WaitsForARowThatNamesNoPage_Fails() {
        const string page = "docs/learn/path/09-unknown.md";

        Assert.Equal(
            [$"{page}: waits for R-115, but no open row's completion criterion names this page"],
            Check(page, Placeholder("waits-for: R-115\nneeds: [fs]\n", ("", FsBlock))));
    }

    [Fact]
    public void Placeholder_NoNeeds_Fails() {
        Assert.Equal(
            [$"{Files}: is a placeholder with no needs; list the unbuilt namespaces it waits for, " +
             "or write needs: [] when it waits for none"],
            Check(Files, Placeholder("waits-for: R-115\n", ("", FsBlock))));
    }

    [Fact]
    public void Files_BlockExcusedForJson_Fails() {
        string text = Placeholder("waits-for: R-115\nneeds: [fs]\n", ("", FsAndJsonBlock));

        Assert.Equal(
            [$"{Block(Files, text)}: is excused for `json` on a placeholder whose needs is [fs]; " +
             "a block waits only for its own page's namespaces"],
            Check(Files, text));
    }

    [Fact]
    public void Files_CleanBlockBesideAnExcusedOne_Fails() {
        string text = Placeholder("waits-for: R-115\nneeds: [fs]\n", ("", FsBlock), ("", RunningBlock));

        Assert.Equal(
            [$"{Block(Files, text, 1)}: runs clean on a placeholder whose needs is [fs]; " +
             "a page that waits for namespaces holds only blocks excused for them"],
            Check(Files, text));
    }

    [Fact]
    public void Files_FsAndParamBlockBlockedByItsOwnRow_Fails() {
        string text = Placeholder("waits-for: R-115\nneeds: [fs]\n", ("blocked-by=R-115", FsAndParamBlock));
        string block = Block(Files, text);

        Assert.Equal(
            [$"{block}: passes its class but carries blocked-by=R-115; remove the token",
             $"{block}: carries blocked-by on a placeholder whose needs is [fs]; a page that waits for " +
             "namespaces holds only blocks excused for them"],
            Check(Files, text));
    }

    [Fact]
    public void Placeholder_BlockedByAnotherRow_Fails() {
        string text = Placeholder("waits-for: R-121\nneeds: []\n", ("blocked-by=R-116", ParamBlock));

        Assert.Equal(
            [$"{Block(FinalProject, text)}: carries blocked-by=R-116 on a placeholder that waits for R-121; " +
             "a block waits only for its own page's row"],
            Check(FinalProject, text));
    }

    [Fact]
    public void Placeholder_UnmarkedBlockOnEmptyNeedsPage_Fails() {
        string text = Placeholder("waits-for: R-121\nneeds: []\n", ("", ParamBlock));
        string block = Block(FinalProject, text);

        Assert.Equal(
            [$"{block}: writes E1001 ('source')",
             $"{block}: carries no blocked-by on a placeholder whose needs is empty; mark it blocked-by=R-121"],
            Check(FinalProject, text));
    }

    [Fact]
    public void Placeholder_UnmarkedBlockWithNoWaitsFor_NamesTheMissingRow() {
        string text = Placeholder("needs: []\n", ("", ParamBlock));
        string block = Block(FinalProject, text);

        Assert.Equal(
            [$"{FinalProject}: is a placeholder with no waits-for; name its own register row: " +
             "the open row whose completion criterion names this page is R-121",
             $"{block}: writes E1001 ('source')",
             $"{block}: carries no blocked-by on a placeholder whose needs is empty; mark it blocked-by= the row its waits-for names"],
            Check(FinalProject, text));
    }

    [Fact]
    public void FinalProject_FsBlockBeforeFsLands_Fails() {
        string text = Placeholder("waits-for: R-121\nneeds: []\n", ("blocked-by=R-121", FsAndParamBlock));
        string block = Block(FinalProject, text);

        Assert.Equal(
            [$"{block}: passes its class but carries blocked-by=R-121; remove the token",
             $"{block}: is excused for `fs` on a placeholder whose needs is []; " +
             "a block waits only for its own page's namespaces"],
            Check(FinalProject, text));
    }

    [Fact]
    public void Placeholder_FragmentBlock_Fails() {
        string text = Placeholder("waits-for: R-115\nneeds: [fs]\n", ("fragment", "fs.exists(target)\n"));

        Assert.Equal(
            [$"{Block(Files, text)}: is a fragment on a placeholder page; a placeholder's blocks are complete programs"],
            Check(Files, text));
    }

    // -----------------------------------------------------------------------
    // Written pages
    // -----------------------------------------------------------------------

    [Fact]
    public void Written_BlocksThatRun_Pass() {
        Assert.Empty(Check(Strings, Written(("", RunningBlock), ("fragment", "print(name)\n"))));
    }

    [Fact]
    public void Written_ExcusedBlock_Fails() {
        string text = Written(("", FsBlock));

        Assert.Equal(
            [$"{Block(Strings, text)}: is excused for `fs` on a written page; a written lesson shows only code that runs"],
            Check(Strings, text));
    }

    [Fact]
    public void Written_BlockedBlock_Fails() {
        string text = Written(("blocked-by=R-121", ParamBlock));

        Assert.Equal(
            [$"{Block(Strings, text)}: carries blocked-by=R-121 on a written page; a written lesson shows only code that runs"],
            Check(Strings, text));
    }

    [Fact]
    public void Written_BlockThatFails_IsReported() {
        string text = Written(("", "x: int := \"a\"\n"));

        Assert.Equal([$"{Block(Strings, text)}: writes E0001 ('string')"], Check(Strings, text));
    }

    // -----------------------------------------------------------------------
    // What the samples gate already checks, read here too
    // -----------------------------------------------------------------------

    [Fact]
    public void MalformedInfoString_IsReportedAndNotRun() {
        string text = Written(("blocked-by=R-01", RunningBlock));

        Assert.Equal(
            [$"{Block(Strings, text)}: R-01 is closed (by D-425); re-classify this block or remove the token"],
            Check(Strings, text));
    }

    [Fact]
    public void NearMissFence_IsReported() {
        string text = "# Strings\n\n```Grob\nprint(\"hello\")\n```\n";

        Assert.Equal(
            [$"{Strings}:3 opens a grob-like fence '```Grob' that is not extracted; " +
             "open it at column 0 with exactly three backticks and 'grob', or rename the language"],
            Check(Strings, text));
    }

    [Fact]
    public void FrontMatterProblem_IsReported() {
        Assert.Equal(
            [$"{Strings}: status 'draft' is not 'placeholder'; a written page carries no status"],
            Check(Strings, "---\nstatus: draft\n---\n\n# Strings\n"));
    }

    [Fact]
    public void Check_ManyPages_ReportsEachInOrder() {
        IReadOnlyList<string> findings = LessonCheck.Check(
            [(Files, Placeholder("needs: [fs]\n", ("", FsBlock))), (Strings, "---\nstatus: draft\n---\n")],
            Register, source => SampleRunner.Run(source, PublicSampleCorpus.FixtureEnvironment));

        Assert.Equal(2, findings.Count);
        Assert.StartsWith(Files, findings[0], StringComparison.Ordinal);
        Assert.StartsWith(Strings, findings[1], StringComparison.Ordinal);
    }

    // -----------------------------------------------------------------------
    // The register's criteria
    // -----------------------------------------------------------------------

    [Fact]
    public void Register_RowsNaming_ReadsTheCompletionCriterionOnly() {
        Assert.Equal(["R-115"], Register.OpenRowsNaming(Files));
        Assert.Empty(Register.OpenRowsNaming("docs/learn/path/02-strings.md"));
        // R-122 names `path/15-tooling.md` without the docs/learn/ prefix, so it does not name the page.
        Assert.Equal(["R-120"], Register.OpenRowsNaming(Tooling));
    }

    [Fact]
    public void Register_TwoRowsNamingAPage_AreBothReported() {
        LessonRegister register = LessonRegister.Parse(
            "### Open items\n\n| R-117 | **a** | D-474 | x | `docs/learn/path/12-json-and-csv.md` is written |\n" +
            "| R-125 | **b** | D-475 | y | `docs/learn/path/12-json-and-csv.md` teaches `mapAs<T>` |\n" +
            "| R-116 | **c** | D-474 | z | `docs/learn/path/11-running-processes.md` |\n");
        const string page = "docs/learn/path/12-json-and-csv.md";
        string text = Placeholder("waits-for: R-116\nneeds: [json, csv]\n", ("", "print(json.parse(\"{}\"))\n"));

        IReadOnlyList<string> findings = LessonCheck.Check([(page, text)], register,
            source => SampleRunner.Run(source, PublicSampleCorpus.FixtureEnvironment));

        Assert.Equal([$"{page}: waits for R-116, but the open rows whose completion criterion names this page are R-117 and R-125"], findings);
    }

    [Fact]
    public void Register_ParsesTheSharedRegisterToo() {
        Assert.Contains("R-115", Register.Rows.Open);
        Assert.Equal("D-425", Register.Rows.ClosedBy["R-01"]);
    }
}
