using System.Diagnostics;

using Grob.DriftCheck;
using Xunit;

namespace Grob.Consistency.Tests;

/// <summary>
/// The change-tier classifier (D-466): <c>tooling/classify-changes.ps1</c> reads changed paths on
/// standard input and names the tier a pull request needs, <c>full</c>, <c>docs</c> or <c>inert</c>,
/// from the lists in <c>tooling/change-tiers.json</c>. CI and the pre-push hook skip work on its
/// word, so a wrong <c>inert</c> lets a broken change through; these tests pin its behaviour,
/// and the live guards below check the lists against the tracked tree.
/// </summary>
public sealed class ChangeTierTests {
    private static readonly string ScriptPath = Path.Join(RepoPaths.RepoRoot(), "tooling", "classify-changes.ps1");

    [Theory]
    [InlineData("full", "src/Grob.Compiler/Lexer.cs")]
    [InlineData("inert", "docs/dev/crash-oracle.md")]
    [InlineData("inert", "docs/prompts/crash-oracle.md", "prompts/sprint-9.md", ".grob-session/handoffs/a.md")]
    [InlineData("inert", "src/CLAUDE.md", "AGENTS.md", ".claude/skills/house-style/SKILL.md")]
    [InlineData("inert", "docs/design/sparky_v2.png")]
    [InlineData("docs", "docs/design/grob-decisions-log.md")]
    [InlineData("docs", "docs/dev/coverage-policy.md", "docs/wiki/Home.md")]
    [InlineData("docs", "README.md", "docs/errors/examples/e0001/e0001.grob")]
    [InlineData("docs", "docs/learn/path/10-files.md", "docs/learn/index.md")]
    [InlineData("full", "docs/dev/coverage-policy.md", "src/Grob.Core/Chunk.cs")]
    [InlineData("full", "docs/wiki/Home.md", "tests/Grob.Core.Tests/ChunkTests.cs")]
    [InlineData("full", ".github/workflows/ci.yml")]
    [InlineData("full", "tooling/change-tiers.json")]
    [InlineData("full", "a-new-top-level-folder/notes.md")]
    [InlineData("full", "docs/a-new-docs-folder/notes.md")]
    [InlineData("inert", @"docs\dev\crash-oracle.md")]
    [InlineData("inert", "docs/dev/a \"quoted\" name.md", "docs/dev/café.md")]
    public void Classify_ChangedPaths_GivesTheHighestTier(string expected, params string[] paths) =>
        Assert.Equal(expected, Classify(paths));

    [Fact]
    public void Classify_NoPaths_FailsOpenToFull() =>
        Assert.Equal("full", Classify([]));

    [Fact]
    public void Classify_BlankLinesOnly_FailsOpenToFull() =>
        Assert.Equal("full", Classify(["", "  "]));

    [Theory]
    [InlineData("{ \"inert\": [ \"docs/dev/**\" ")]
    [InlineData("{ \"docs\": [ \"docs/wiki/**\" ] }")]
    [InlineData("[]")]
    public void Classify_MalformedRules_FailsOpenToFull(string rules) {
        string file = Path.Join(Path.GetTempPath(), $"{Guid.NewGuid():N}.json");
        File.WriteAllText(file, rules);
        try {
            Assert.Equal("full", Classify(["docs/dev/crash-oracle.md"], "-RulesFile", file));
        } finally {
            File.Delete(file);
        }
    }

    [Fact]
    public void Classify_MissingRules_FailsOpenToFull() =>
        Assert.Equal("full", Classify(["docs/dev/crash-oracle.md"], "-RulesFile",
            Path.Join(Path.GetTempPath(), $"{Guid.NewGuid():N}.json")));

    [Fact]
    public void ClassifyPerFile_NamesEachPathsOwnTier() =>
        Assert.Equal(
            ["inert\tdocs/dev/crash-oracle.md", "docs\tREADME.md", "full\tsrc/Grob.Core/Chunk.cs"],
            Lines(Run(["docs/dev/crash-oracle.md", "README.md", "src/Grob.Core/Chunk.cs"], "-PerFile")));

    // -----------------------------------------------------------------------
    // Live guards over the tracked tree
    // -----------------------------------------------------------------------

    // The protected roots hold code, workflows and every document a test or tool reads: an
    // inert match there would let a change that can break the build skip it. The agent
    // instruction files named CLAUDE.md under src/ and tests/ are prose no test reads.
    private static readonly string[] ProtectedPrefixes =
        ["src/", "tests/", "tooling/", "bench/", "plugins/", ".github/", "docs/wiki/", "docs/errors/", "docs/learn/"];

    private static bool IsProtected(string path) =>
        (ProtectedPrefixes.Any(prefix => path.StartsWith(prefix, StringComparison.Ordinal)) ||
         path == "README.md" ||
         (path.StartsWith("docs/design/", StringComparison.Ordinal) && path.EndsWith(".md", StringComparison.Ordinal))) &&
        !path.EndsWith("/CLAUDE.md", StringComparison.Ordinal);

    [Fact]
    public void InertTier_MatchesNoProtectedTrackedFile() {
        string[] offenders = [.. PerFileTiers(TrackedFiles())
            .Where(entry => entry.Tier == "inert" && IsProtected(entry.Path))
            .Select(entry => entry.Path)];

        Assert.True(offenders.Length == 0,
            "An inert pattern in tooling/change-tiers.json matches files that code or tests depend on: " +
            string.Join(", ", offenders));
    }

    [Fact]
    public void EveryTrackedDocsFile_IsPlacedInATier() {
        string[] unplaced = [.. PerFileTiers(TrackedFiles().Where(path => path.StartsWith("docs/", StringComparison.Ordinal)))
            .Where(entry => entry.Tier == "full")
            .Select(entry => entry.Path)];

        Assert.True(unplaced.Length == 0,
            "Tracked files under docs/ that neither tier names, so every change to them runs in full; " +
            "place each in tooling/change-tiers.json: " + string.Join(", ", unplaced));
    }

    [Fact]
    public void TrackedTree_HasFilesInEveryTier() {
        string[] tiers = [.. PerFileTiers(TrackedFiles()).Select(entry => entry.Tier).Distinct().Order(StringComparer.Ordinal)];

        Assert.Equal(["docs", "full", "inert"], tiers);
    }

    // -----------------------------------------------------------------------
    // Helpers
    // -----------------------------------------------------------------------

    private static string Classify(IEnumerable<string> paths, params string[] arguments) =>
        Run(paths, arguments).Trim();

    private static IEnumerable<(string Tier, string Path)> PerFileTiers(IEnumerable<string> paths) =>
        Lines(Run(paths, "-PerFile")).Select(line => line.Split('\t', 2)).Select(parts => (parts[0], parts[1]));

    private static string[] Lines(string output) =>
        output.Replace("\r\n", "\n", StringComparison.Ordinal).Split('\n', StringSplitOptions.RemoveEmptyEntries);

    private static string[] TrackedFiles() {
        // -z: git otherwise quotes a path holding a non-ASCII character, a quote, a tab or a
        // backslash, "docs/caf\303\251.md", which the guards' prefix checks would pass over.
        string[] files = Execute("git", ["ls-files", "-z"], []).Split('\0', StringSplitOptions.RemoveEmptyEntries);
        Assert.True(files.Length > 0, "git ls-files listed no tracked files; the live guards need the repository's git metadata.");
        string[] withLineBreaks = [.. files.Where(path => path.Contains('\n') || path.Contains('\r'))];
        Assert.True(withLineBreaks.Length == 0,
            "Tracked paths holding a line break cannot be classified one per line: " + string.Join(", ", withLineBreaks));
        return files;
    }

    private static string Run(IEnumerable<string> paths, params string[] arguments) =>
        Execute("pwsh", ["-NoProfile", "-NonInteractive", "-File", ScriptPath, .. arguments], paths);

    private static string Execute(string fileName, IEnumerable<string> arguments, IEnumerable<string> input) {
        var start = new ProcessStartInfo(fileName) {
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            // No byte-order mark: Encoding.UTF8 writes one, which would prefix the first path.
            StandardInputEncoding = new System.Text.UTF8Encoding(encoderShouldEmitUTF8Identifier: false),
            StandardOutputEncoding = new System.Text.UTF8Encoding(encoderShouldEmitUTF8Identifier: false),
            UseShellExecute = false,
            WorkingDirectory = RepoPaths.RepoRoot(),
        };
        foreach (string argument in arguments) start.ArgumentList.Add(argument);

        using Process process = Process.Start(start)
            ?? throw new InvalidOperationException($"Could not start {fileName}.");
        Task<string> stdout = process.StandardOutput.ReadToEndAsync();
        Task<string> stderr = process.StandardError.ReadToEndAsync();
        foreach (string line in input) process.StandardInput.WriteLine(line);
        process.StandardInput.Close();
        process.WaitForExit();

        Assert.True(process.ExitCode == 0, $"{fileName} exited with {process.ExitCode}: {stderr.Result}");
        return stdout.Result;
    }
}
