using Grob.Integration.Tests.ErrorExamples;

using Xunit;
using Xunit.Abstractions;

namespace Grob.Integration.Tests.PublicSamples;

/// <summary>
/// The lesson check over the live tree, in its two modes (D-475, D-476). On a pull request it
/// reports what it finds and passes, so a change to the language is never held for a lesson;
/// <c>release.yml</c> runs it with <see cref="LessonCheckReport.ModeVariable"/> set to
/// <c>enforce</c> and publishes nothing while it finds anything.
/// </summary>
public sealed class LessonCheckLiveTests(ITestOutputHelper output) {
    private const string SummaryVariable = "GITHUB_STEP_SUMMARY";

    [Fact]
    public void LessonCheck_OverTheLiveTree() {
        LessonCheckMode mode = LessonCheckReport.ParseMode(Environment.GetEnvironmentVariable(LessonCheckReport.ModeVariable));
        IReadOnlyList<string> pages = PublicSampleCorpus.LearnPages(PublicSampleCorpus.RepositoryRoot);
        LessonRegister register = LessonRegister.Parse(File.ReadAllText(ErrorExampleCorpus.OpenQuestionsPath));

        IReadOnlyList<string> findings = LessonCheck.Check(
            pages.Select(p => (p, PublicSampleCorpus.Read(p))), register,
            source => SampleRunner.Run(source, PublicSampleCorpus.FixtureEnvironment));
        string report = LessonCheckReport.Format(findings, pages.Count);
        output.WriteLine(report);

        if (mode == LessonCheckMode.Enforce) {
            Assert.True(findings.Count == 0, report);
        } else {
            LessonCheckReport.Publish(report, Environment.GetEnvironmentVariable(SummaryVariable));
        }
    }

    [Fact]
    public void ReleaseWorkflow_RunsTheLiveCheckInTheTagsModeBeforeBuilding() {
        string workflow = File.ReadAllText(
            Path.Join(PublicSampleCorpus.RepositoryRoot, ".github", "workflows", "release.yml")).ReplaceLineEndings("\n");
        string filter = $"FullyQualifiedName={typeof(LessonCheckLiveTests).FullName}.{nameof(LessonCheck_OverTheLiveTree)}";

        Assert.Contains(filter, workflow, StringComparison.Ordinal);
        // The tag check names the mode: report on a beta, enforce on a candidate or a release (D-477).
        Assert.Contains(LessonCheckReport.ModeVariable + ": ${{ steps.tag.outputs.lesson_check }}", workflow, StringComparison.Ordinal);
        Assert.Contains("  build-release:\n    name: Build ${{ matrix.rid }}\n    needs: lesson-check\n", workflow, StringComparison.Ordinal);
    }

    // -----------------------------------------------------------------------
    // The two modes
    // -----------------------------------------------------------------------

    [Theory]
    [InlineData(null, LessonCheckMode.Report)]
    [InlineData("", LessonCheckMode.Report)]
    [InlineData("report", LessonCheckMode.Report)]
    [InlineData("enforce", LessonCheckMode.Enforce)]
    public void ParseMode_KnownValue_GivesItsMode(string? value, LessonCheckMode expected) =>
        Assert.Equal(expected, LessonCheckReport.ParseMode(value));

    [Fact]
    public void ParseMode_UnknownValue_Throws() {
        // A misspelt mode in release.yml must not fall back to reporting and let a release through.
        var e = Assert.Throws<ArgumentException>(() => LessonCheckReport.ParseMode("Enforce"));

        Assert.Equal("GROB_LESSON_CHECK is 'Enforce'; set it to 'report' or 'enforce', or leave it unset to report", e.Message);
    }

    [Fact]
    public void Format_NoFindings_SaysSo() {
        Assert.Equal(
            "### Lesson check (D-475)\n\nNothing found across 3 pages under `docs/learn/`.\n",
            LessonCheckReport.Format([], 3));
    }

    [Fact]
    public void Format_Findings_ListsEach() {
        Assert.Equal(
            "### Lesson check (D-475)\n\n2 findings across 1 page under `docs/learn/`. A pull request is not held for them; " +
            "the release sweep fixes them, and a release publishes nothing until it has.\n\n- a\n- b\n",
            LessonCheckReport.Format(["a", "b"], 1));
    }

    [Fact]
    public void Format_OneFinding_IsSingular() {
        Assert.StartsWith("### Lesson check (D-475)\n\n1 finding across 2 pages", LessonCheckReport.Format(["a"], 2), StringComparison.Ordinal);
    }

    [Fact]
    public void Publish_SummaryPath_AppendsTheReport() {
        string path = Path.Join(Path.GetTempPath(), $"grob-summary-{Guid.NewGuid():N}.md");
        File.WriteAllText(path, "before\n");
        try {
            LessonCheckReport.Publish("report\n", path);

            Assert.Equal("before\nreport\n", File.ReadAllText(path));
        } finally {
            File.Delete(path);
        }
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    public void Publish_NoSummaryPath_WritesNothing(string? path) =>
        LessonCheckReport.Publish("report\n", path);

    // -----------------------------------------------------------------------
    // The pages
    // -----------------------------------------------------------------------

    [Fact]
    public void LearnPages_EveryMarkdownFileUnderDocsLearn_InOrdinalOrder() {
        string root = Path.Join(Path.GetTempPath(), $"grob-learn-{Guid.NewGuid():N}");
        Directory.CreateDirectory(Path.Join(root, "docs", "learn", "path"));
        File.WriteAllText(Path.Join(root, "docs", "learn", "quick-start.md"), "");
        File.WriteAllText(Path.Join(root, "docs", "learn", "path", "01-values.md"), "");
        File.WriteAllText(Path.Join(root, "docs", "learn", "path", "notes.txt"), "");
        try {
            Assert.Equal(["docs/learn/path/01-values.md", "docs/learn/quick-start.md"], PublicSampleCorpus.LearnPages(root));
        } finally {
            Directory.Delete(root, recursive: true);
        }
    }

    [Fact]
    public void LearnPages_NoDocsLearn_IsEmpty() {
        string root = Path.Join(Path.GetTempPath(), $"grob-learn-{Guid.NewGuid():N}");
        Directory.CreateDirectory(root);
        try {
            Assert.Empty(PublicSampleCorpus.LearnPages(root));
        } finally {
            Directory.Delete(root);
        }
    }

    [Fact]
    public void Pages_DoNotIncludeDocsLearn() {
        // The samples gate's blocking theory reads README.md and the wiki; lesson pages are the
        // lesson check's, which only reports on a pull request.
        Assert.DoesNotContain(PublicSampleCorpus.Pages(), p => p.StartsWith("docs/learn/", StringComparison.Ordinal));
    }
}
