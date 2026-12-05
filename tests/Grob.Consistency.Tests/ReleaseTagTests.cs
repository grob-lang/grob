using System.Diagnostics;

using Grob.DriftCheck;
using Xunit;

namespace Grob.Consistency.Tests;

/// <summary>
/// The release tag check (D-477): <c>tooling/check-release-tag.ps1</c> refuses a tag outside the
/// version scheme and says whether the tag publishes a pre-release. A sprint section's close is a
/// beta, a complete sprint's candidate is an <c>rc</c> and a complete sprint takes the full number;
/// <c>release.yml</c> runs the check before it publishes and takes the pre-release flag from it.
/// </summary>
public sealed class ReleaseTagTests {
    private static readonly string ScriptPath = Path.Join(RepoPaths.RepoRoot(), "tooling", "check-release-tag.ps1");

    [Theory]
    [InlineData("v0.9.0", "false")]
    [InlineData("v1.0.0", "false")]
    [InlineData("v0.9.1", "false")]
    [InlineData("v0.9.0-beta.1", "true")]
    [InlineData("v0.10.0-beta.12", "true")]
    [InlineData("v0.9.0-rc.1", "true")]
    public void Check_ReleaseTag_NamesWhetherItIsAPreRelease(string tag, string prerelease) {
        (int exitCode, string stdout, string stderr) = Run(tag);

        Assert.True(exitCode == 0, stderr);
        Assert.Equal($"prerelease={prerelease}", stdout.Trim());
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
    [InlineData("v0.9.0-Beta.1")]
    [InlineData("v0.9.0 ")]
    public void Check_TagOutsideTheScheme_FailsAndSaysWhy(string tag) {
        (int exitCode, string stdout, string stderr) = Run(tag);

        Assert.Equal(1, exitCode);
        Assert.Equal("", stdout);
        Assert.Equal(
            $"'{tag}' is not a release tag: a sprint section's close is vX.Y.0-beta.N, a complete sprint's " +
            "candidate is vX.Y.Z-rc.N and a complete sprint is vX.Y.Z (D-477; .claude/skills/cutting-a-release)",
            stderr.Trim());
    }

    [Fact]
    public void Check_GitHubOutputSet_AppendsTheFlag() {
        string output = Path.Join(Path.GetTempPath(), $"grob-output-{Guid.NewGuid():N}");
        File.WriteAllText(output, "earlier=1\n");
        try {
            (int exitCode, _, string stderr) = Run("v0.9.0-beta.1", output);

            Assert.True(exitCode == 0, stderr);
            Assert.Equal("earlier=1\nprerelease=true\n", File.ReadAllText(output).ReplaceLineEndings("\n"));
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
        Assert.Contains("prerelease: ${{ steps.tag.outputs.prerelease }}", workflow, StringComparison.Ordinal);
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
