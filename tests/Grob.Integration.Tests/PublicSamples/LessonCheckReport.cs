namespace Grob.Integration.Tests.PublicSamples;

/// <summary>The lesson check's two modes (D-475): report on a pull request, enforce in <c>release.yml</c>.</summary>
public enum LessonCheckMode {
    /// <summary>Report what the check finds and pass.</summary>
    Report,

    /// <summary>Fail while the check finds anything.</summary>
    Enforce,
}

/// <summary>
/// How the lesson check's findings leave the test run. In report mode they are written to the test
/// output and, on a CI runner, appended to the job's step summary, where a pull request's author
/// sees them without the run failing.
/// </summary>
internal static class LessonCheckReport {
    /// <summary>The environment variable that selects the mode; <c>release.yml</c> sets it to <c>enforce</c>.</summary>
    public const string ModeVariable = "GROB_LESSON_CHECK";

    /// <summary>
    /// The mode <paramref name="value"/> names. Unset or empty reports. Any value but <c>report</c>
    /// and <c>enforce</c> throws, so a misspelt mode cannot quietly let a release through.
    /// </summary>
    public static LessonCheckMode ParseMode(string? value) => value switch {
        null or "" or "report" => LessonCheckMode.Report,
        "enforce" => LessonCheckMode.Enforce,
        _ => throw new ArgumentException(
            $"{ModeVariable} is '{value}'; set it to 'report' or 'enforce', or leave it unset to report"),
    };

    /// <summary>The findings as a Markdown section for the step summary.</summary>
    public static string Format(IReadOnlyList<string> findings, int pages) {
        const string heading = "### Lesson check (D-475)\n\n";
        string scope = $"across {Count(pages, "page")} under `docs/learn/`";
        if (findings.Count == 0) {
            return $"{heading}Nothing found {scope}.\n";
        }
        return $"{heading}{Count(findings.Count, "finding")} {scope}. A pull request is not held for them; " +
            "the release sweep fixes them, and a release publishes nothing until it has.\n\n" +
            string.Concat(findings.Select(f => $"- {f}\n"));
    }

    /// <summary>Appends <paramref name="report"/> to the step summary file, when there is one.</summary>
    public static void Publish(string report, string? summaryPath) {
        if (!string.IsNullOrEmpty(summaryPath)) {
            File.AppendAllText(summaryPath, report);
        }
    }

    private static string Count(int n, string noun) => n == 1 ? $"1 {noun}" : $"{n} {noun}s";
}
