using System.Diagnostics;

using Grob.DriftCheck;
using Xunit;

namespace Grob.Consistency.Tests;

/// <summary>
/// The release tag check (D-477): <c>tooling/check-release-tag.ps1</c> refuses a tag outside the
/// version scheme and names the tag's kind, whether it publishes a pre-release and the lesson
/// check's mode. Each increment's close is a beta, each round of the sprint's lesson pass a
/// candidate, and the finished sprint the full number; <c>release.yml</c> runs the check first
/// and takes the mode and the pre-release flag from it.
/// </summary>
public sealed class ReleaseTagTests {
    private static readonly string ScriptPath = Path.Join(RepoPaths.RepoRoot(), "tooling", "check-release-tag.ps1");

    // A beta carries no lesson sweep, so the lesson check only reports on it: enforcing there
    // would hold an increment's release for a lesson (D-475). A candidate follows the sweep, and
    // the release follows the learner pass, so both enforce.
    [Theory]
    [InlineData("v0.9.0-beta.3", "beta", "true", "report")]
    [InlineData("v0.10.0-beta.1", "beta", "true", "report")]
    [InlineData("v0.10.0-beta.12", "beta", "true", "report")]
    [InlineData("v1.0.0-beta.3", "beta", "true", "report")]
    [InlineData("v0.10.0-rc.1", "rc", "true", "enforce")]
    [InlineData("v1.0.0-rc.2", "rc", "true", "enforce")]
    [InlineData("v0.10.0", "release", "false", "enforce")]
    [InlineData("v0.10.1", "release", "false", "enforce")]
    [InlineData("v0.11.0", "release", "false", "enforce")]
    [InlineData("v1.0.0", "release", "false", "enforce")]
    [InlineData("v1.0.1", "release", "false", "enforce")]
    public void Check_ReleaseTag_NamesItsKindAndWhatItRuns(string tag, string kind, string prerelease, string lessonCheck) {
        (int exitCode, string stdout, string stderr) = Run(tag);

        Assert.True(exitCode == 0, stderr);
        Assert.Equal($"kind={kind}\nprerelease={prerelease}\nlesson_check={lessonCheck}", stdout.ReplaceLineEndings("\n").Trim());
    }

    [Theory]
    [InlineData("0.9.0")]
    [InlineData("v0.9")]
    [InlineData("v0.09.0")]
    [InlineData("v0.9.0-alpha.1")]
    [InlineData("v0.9.0-beta")]
    [InlineData("v0.9.0-beta.0")]
    [InlineData("v0.9.0-rc.01")]
    [InlineData("v0.9.0-beta.1.rc.1")]
    [InlineData("v0.9.1-beta.1")]
    [InlineData("v0.9.1-rc.1")]
    [InlineData("v0.9.0-Beta.1")]
    [InlineData("v0.9.0 ")]
    public void Check_TagOutsideTheScheme_FailsAndSaysWhy(string tag) {
        (int exitCode, string stdout, string stderr) = Run(tag);

        Assert.Equal(1, exitCode);
        Assert.Equal("", stdout);
        Assert.Equal(
            $"'{tag}' is not a release tag: an increment's close is vX.Y.0-beta.N, a sprint's candidate " +
            "vX.Y.0-rc.N, a sprint's release vX.Y.0 and a fix after it vX.Y.Z (D-477; .claude/skills/cutting-a-release)",
            stderr.Trim());
    }

    // Sprint N is v0.N.0 and Sprint 12 is v1.0.0 (D-329). The scheme starts at Sprint 9, which
    // joined it at 9C: a tag for an earlier sprint is old code, or a fix release cut from a main
    // that has moved on. No decision yet names a version after v1.0.
    [Theory]
    [InlineData("v0.8.0")]
    [InlineData("v0.8.1")]
    [InlineData("v0.0.1")]
    [InlineData("v0.12.0")]
    [InlineData("v0.12.0-beta.1")]
    [InlineData("v1.1.0")]
    [InlineData("v2.0.0-rc.1")]
    public void Check_TagOutsideTheSprints_FailsAndSaysWhy(string tag) {
        (int exitCode, string stdout, string stderr) = Run(tag);

        Assert.Equal(1, exitCode);
        Assert.Equal("", stdout);
        Assert.Equal(
            $"'{tag}' is outside the sprints the scheme covers: Sprints 9 to 11 are v0.9.0 to v0.11.0 and " +
            "Sprint 12 is v1.0.0; a later version needs a decision first (D-477, D-329)",
            stderr.Trim());
    }

    [Fact]
    public void Check_GitHubOutputSet_AppendsTheFlag() {
        string output = Path.Join(Path.GetTempPath(), $"grob-output-{Guid.NewGuid():N}");
        File.WriteAllText(output, "earlier=1\n");
        try {
            (int exitCode, _, string stderr) = Run("v0.9.0-beta.1", output);

            Assert.True(exitCode == 0, stderr);
            Assert.Equal("earlier=1\nkind=beta\nprerelease=true\nlesson_check=report\n", File.ReadAllText(output).ReplaceLineEndings("\n"));
        } finally {
            File.Delete(output);
        }
    }

    [Fact]
    public void ReleaseWorkflow_ChecksTheTagAndTakesThePreReleaseFlagFromIt() {
        string workflow = File.ReadAllText(Path.Join(RepoPaths.RepoRoot(), ".github", "workflows", "release.yml"))
            .ReplaceLineEndings("\n");

        // The step runs under bash, the runner's default shell, so the variable is $TAG, not $env:TAG.
        Assert.Contains("run: pwsh -NoProfile -File tooling/check-release-tag.ps1 -Tag \"$TAG\"", workflow, StringComparison.Ordinal);
        Assert.Contains("TAG: ${{ github.ref_name }}", workflow, StringComparison.Ordinal);
        Assert.Contains("GROB_LESSON_CHECK: ${{ steps.tag.outputs.lesson_check }}", workflow, StringComparison.Ordinal);
        Assert.Contains("prerelease: ${{ needs.lesson-check.outputs.prerelease }}", workflow, StringComparison.Ordinal);
        Assert.Contains("    needs: [lesson-check, build-release]\n", workflow, StringComparison.Ordinal);
    }

    // The release action publishes a pre-release as soon as it is created and uploads the assets
    // after, so a failed upload would leave a beta or a candidate visible with files missing. Every
    // kind is created as a draft and published only once its assets are up, so a failed run
    // publishes nothing whatever the tag's kind (D-477).
    [Fact]
    public void ReleaseWorkflow_PublishesOnlyOnceTheAssetsAreUp() {
        string workflow = File.ReadAllText(Path.Join(RepoPaths.RepoRoot(), ".github", "workflows", "release.yml"))
            .ReplaceLineEndings("\n");

        int create = workflow.IndexOf("      - name: Create GitHub release\n", StringComparison.Ordinal);
        int publish = workflow.IndexOf("      - name: Publish the release\n", StringComparison.Ordinal);
        Assert.True(create >= 0, "release.yml has no 'Create GitHub release' step.");
        Assert.True(publish > create, "release.yml must publish the release in a step after the one that creates it.");
        Assert.Contains("          draft: true\n", workflow[create..publish], StringComparison.Ordinal);
        Assert.Contains(
            "        run: gh release edit \"$TAG\" --repo \"$GITHUB_REPOSITORY\" --draft=false\n",
            workflow[publish..],
            StringComparison.Ordinal);
        Assert.Contains("          GH_TOKEN: ${{ github.token }}\n", workflow[publish..], StringComparison.Ordinal);
        Assert.Contains("          TAG: ${{ github.ref_name }}\n", workflow[publish..], StringComparison.Ordinal);
    }

    private static (int ExitCode, string Stdout, string Stderr) Run(string tag, string? githubOutput = null) {
        var start = new ProcessStartInfo("pwsh") {
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            WorkingDirectory = RepoPaths.RepoRoot(),
        };
        foreach (string argument in (string[])["-NoProfile", "-NonInteractive", "-File", ScriptPath, "-Tag", tag]) {
            start.ArgumentList.Add(argument);
        }
        start.Environment["GITHUB_OUTPUT"] = githubOutput ?? "";

        using Process process = Process.Start(start) ?? throw new InvalidOperationException("Could not start pwsh.");
        Task<string> stdout = process.StandardOutput.ReadToEndAsync();
        Task<string> stderr = process.StandardError.ReadToEndAsync();
        process.WaitForExit();
        return (process.ExitCode, stdout.Result, stderr.Result);
    }
}
