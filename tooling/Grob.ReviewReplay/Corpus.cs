using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.Unicode;

namespace Grob.ReviewReplay;

/// <summary>The fixed split of corpus PRs, chosen before any tuning.</summary>
/// <param name="About">Why these PRs and how the split was made.</param>
/// <param name="Tuning">PRs the skill may be shaped against.</param>
/// <param name="HeldOut">PRs scored once, after tuning stops.</param>
/// <param name="Catalogue">PRs the starting pattern catalogue was mined from; never held out.</param>
public sealed record Split(string About, IReadOnlyList<int> Tuning, IReadOnlyList<int> HeldOut, IReadOnlyList<int> Catalogue);

/// <summary>CodeRabbit's inline findings on the split PRs, as mined from GitHub.</summary>
public sealed record Corpus(string About, string Repo, Split Split, IReadOnlyList<CorpusPr> Prs) {
    /// <summary>The PR record for <paramref name="number"/>, or an exception naming it.</summary>
    public CorpusPr Pr(int number) =>
        Prs.FirstOrDefault(p => p.Number == number)
        ?? throw new InvalidDataException($"PR #{number} is not in the corpus.");
}

/// <summary>One PR: the commit CodeRabbit first reviewed, the base it reviewed against and its findings.</summary>
/// <param name="Number">The PR number.</param>
/// <param name="ReviewedCommit">The commit of CodeRabbit's first review that left inline findings.</param>
/// <param name="Base">The base that review was made against, from its "between X and Y" line.</param>
/// <param name="SelectedFiles">The files that review says it processed.</param>
/// <param name="Findings">Every inline finding, from every round.</param>
public sealed record CorpusPr(int Number, string ReviewedCommit, string Base, IReadOnlyList<string> SelectedFiles, IReadOnlyList<Finding> Findings);

/// <summary>One CodeRabbit inline finding.</summary>
/// <param name="Id">The GitHub review-comment id.</param>
/// <param name="Round">1 for the first reviewed commit, 2 for the next and so on.</param>
/// <param name="Commit">The commit the finding was made on.</param>
/// <param name="Path">The file it cites.</param>
/// <param name="Line">The line it cites at that commit; null for a file-level comment.</param>
/// <param name="StartLine">The first line of a multi-line range, or null.</param>
/// <param name="Severity">CodeRabbit's severity, for example <c>Minor</c>; empty if it did not parse.</param>
/// <param name="Category">CodeRabbit's category, for example <c>Functional Correctness</c>.</param>
/// <param name="Title">The finding's bold title.</param>
/// <param name="Body">The finding's prose, without the tool and agent-prompt blocks.</param>
/// <param name="Outcome">The proposed outcome; the ledger can override it.</param>
/// <param name="OutcomeBasis">What the proposal rests on.</param>
public sealed record Finding(
    long Id, int Round, string Commit, string Path, int? Line, int? StartLine,
    string Severity, string Category, string Title, string Body, string Outcome, string OutcomeBasis);

/// <summary>The four outcomes a CodeRabbit finding can have.</summary>
public static class Outcomes {
    /// <summary>Real at the reviewed commit and resolved later.</summary>
    public const string Fixed = "fixed";
    /// <summary>We refused it.</summary>
    public const string PushedBack = "pushed-back";
    /// <summary>Not valid at the reviewed commit.</summary>
    public const string Stale = "stale";
    /// <summary>Not established either way.</summary>
    public const string Unknown = "unknown";

    /// <summary>True for one of the four outcome names.</summary>
    public static bool IsKnownName(string outcome) =>
        outcome is Fixed or PushedBack or Stale or Unknown;
}

/// <summary>The JSON settings every committed file is read and written with.</summary>
public static class Json {
    /// <summary>Camel case, indented, strict on unmapped members, readable non-ASCII.</summary>
    public static readonly JsonSerializerOptions Options = new(JsonSerializerDefaults.Web) {
        WriteIndented = true,
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow,
        RespectNullableAnnotations = true,
        RespectRequiredConstructorParameters = true,
        Encoder = JavaScriptEncoder.Create(UnicodeRanges.All),
        DefaultIgnoreCondition = JsonIgnoreCondition.Never,
    };

    /// <summary>Deserialises <paramref name="text"/> or throws naming <paramref name="what"/>.</summary>
    public static T Read<T>(string text, string what) =>
        JsonSerializer.Deserialize<T>(text, Options)
        ?? throw new InvalidDataException($"{what} is empty.");

    /// <summary>Serialises <paramref name="value"/> with a trailing newline.</summary>
    public static string Write<T>(T value) =>
        JsonSerializer.Serialize(value, Options).Replace("\r\n", "\n", StringComparison.Ordinal) + "\n";
}
