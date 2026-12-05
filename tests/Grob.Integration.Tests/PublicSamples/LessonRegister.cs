using System.Text.RegularExpressions;

using Grob.Integration.Tests.ErrorExamples;

namespace Grob.Integration.Tests.PublicSamples;

/// <summary>
/// The Deferred Work Register as the lesson check reads it: the shared
/// <see cref="DeferredWorkRegister"/> for <c>blocked-by</c> tokens, and each open row's completion
/// criterion, its last cell, so a placeholder's <c>waits-for</c> can be held to its own row: the
/// open row whose criterion names the page's path (<c>grob-learning-path.md</c> §3.2).
/// </summary>
internal sealed partial record LessonRegister(DeferredWorkRegister Rows, IReadOnlyDictionary<string, string> OpenCriteria) {
    private const string OpenHeading = "### Open items";
    private const string CellSeparator = " | ";

    [GeneratedRegex(@"^\| (R-\d{2,}) \|")]
    private static partial Regex RowPattern();

    public static LessonRegister Parse(string text) {
        var criteria = new Dictionary<string, string>(StringComparer.Ordinal);
        bool open = false;

        foreach (string line in ErrorExampleMaster.SplitLines(text)) {
            if (line.StartsWith("### ", StringComparison.Ordinal)) {
                open = line == OpenHeading;
            } else if (open && RowPattern().Match(line) is { Success: true } row) {
                string body = line.TrimEnd().TrimEnd('|').TrimEnd();
                criteria[row.Groups[1].Value] = body[(body.LastIndexOf(CellSeparator, StringComparison.Ordinal) + CellSeparator.Length)..];
            }
        }

        return new LessonRegister(DeferredWorkRegister.Parse(text), criteria);
    }

    /// <summary>The open rows whose completion criterion names <paramref name="page"/> in a code span, in register order.</summary>
    public IReadOnlyList<string> OpenRowsNaming(string page) =>
        [.. OpenCriteria.Where(kv => kv.Value.Contains($"`{page}`", StringComparison.Ordinal)).Select(kv => kv.Key)];
}
