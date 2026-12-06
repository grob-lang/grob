using System.Text.Json;
using System.Text.RegularExpressions;

namespace Grob.ReviewReplay;

/// <summary>Turns GitHub's review-comment and review listings for one PR into a corpus record.</summary>
public static partial class Miner {
    /// <summary>The login CodeRabbit's GitHub app posts as.</summary>
    public const string CodeRabbit = "coderabbitai[bot]";

    private const int Timeout = 1000;

    [GeneratedRegex(@"alt=""""></picture> ([^*]+?)\*\* · \*\*([^*]+)\*\*", RegexOptions.None, Timeout)]
    private static partial Regex SeverityLine();

    [GeneratedRegex(@"^\*\*([^*].*?)\*\*\s*$", RegexOptions.None, Timeout)]
    private static partial Regex TitleLine();

    [GeneratedRegex(@"between ([0-9a-f]{40}) and ([0-9a-f]{40})", RegexOptions.None, Timeout)]
    private static partial Regex ReviewRange();

    [GeneratedRegex(@"Files selected for processing[^<]*</summary>(.*?)</details>", RegexOptions.Singleline, Timeout)]
    private static partial Regex SelectedBlock();

    [GeneratedRegex(@"^\* `([^`]+)`", RegexOptions.Multiline, Timeout)]
    private static partial Regex SelectedFile();

    // Our reply markers, in precedence order: the first rule any reply matches decides.
    private static readonly (Regex Pattern, string Outcome)[] ReplyRules = [
        (new Regex(@"\bpartly fixed\b", RegexOptions.IgnoreCase, TimeSpan.FromMilliseconds(Timeout)), Outcomes.Unknown),
        (new Regex(@"\bpushing back\b|\bnot fixed here\b", RegexOptions.IgnoreCase, TimeSpan.FromMilliseconds(Timeout)), Outcomes.PushedBack),
        (new Regex(@"\bheld for\b|\braised with\b|\balready handled\b|\bnot fixed\b", RegexOptions.IgnoreCase, TimeSpan.FromMilliseconds(Timeout)), Outcomes.Unknown),
        (new Regex(@"^\s*fixed\b|(?<!\bnot )\bfixed in\b", RegexOptions.IgnoreCase, TimeSpan.FromMilliseconds(Timeout)), Outcomes.Fixed),
    ];

    /// <summary>Mines one PR from the slurped comment and review listings.</summary>
    /// <exception cref="InvalidDataException">The PR has no CodeRabbit finding, or no review states its base.</exception>
    public static CorpusPr MinePr(int number, string commentsJson, string reviewsJson) {
        var comments = Flatten(commentsJson);
        var roots = comments
            .Where(c => Login(c) == CodeRabbit && !IsReply(c))
            .OrderBy(c => c.GetProperty("created_at").GetString(), StringComparer.Ordinal)
            .ThenBy(c => c.GetProperty("id").GetInt64())
            .ToList();
        if (roots.Count == 0) {
            throw new InvalidDataException($"PR #{number} has no CodeRabbit inline finding.");
        }

        var rounds = roots.Select(Commit).Distinct(StringComparer.Ordinal).ToList();
        var reviewed = rounds[0];
        var (baseSha, selected) = ReviewScope(number, reviewed, roots[0].GetProperty("pull_request_review_id").GetInt64(),
            Flatten(reviewsJson));

        var findings = roots
            .Select(r => ToFinding(r, rounds.IndexOf(Commit(r)) + 1, OurReplies(comments, r)))
            .OrderBy(f => f.Round)
            .ThenBy(f => f.Id)
            .ToList();
        return new CorpusPr(number, reviewed, baseSha, selected, findings);
    }

    // The scope comes from the review that posted the first finding, not any review of the
    // same commit: a second review of that commit can state another base.
    private static (string Base, IReadOnlyList<string> Selected) ReviewScope(
        int number, string reviewed, long reviewId, IReadOnlyList<JsonElement> reviews) {
        var body = reviews
            .Where(r => r.GetProperty("id").GetInt64() == reviewId)
            .Select(r => r.GetProperty("body").GetString() ?? "")
            .FirstOrDefault() ?? "";
        var range = ReviewRange().Match(body);
        if (!range.Success || range.Groups[2].Value != reviewed) {
            throw new InvalidDataException($"PR #{number}: no CodeRabbit review of {reviewed} states its base.");
        }
        var block = SelectedBlock().Match(body);
        var files = block.Success
            ? SelectedFile().Matches(block.Groups[1].Value).Select(m => m.Groups[1].Value).Order(StringComparer.Ordinal).ToList()
            : [];
        return (range.Groups[1].Value, files);
    }

    private static Finding ToFinding(JsonElement root, int round, IReadOnlyList<string> replies) {
        var body = root.GetProperty("body").GetString() ?? "";
        var parsed = ParseBody(body);
        var (outcome, basis) = ProposeOutcome(replies, body);
        return new Finding(
            root.GetProperty("id").GetInt64(), round, Commit(root),
            root.GetProperty("path").GetString() ?? "",
            OptionalInt(root, "original_line"), OptionalInt(root, "original_start_line"),
            parsed.Severity, parsed.Category, parsed.Title, parsed.Prose, outcome, basis);
    }

    internal static (string Severity, string Category, string Title, string Prose) ParseBody(string body) {
        var lines = body.Replace("\r\n", "\n", StringComparison.Ordinal).Split('\n');
        var severity = "";
        var category = "";
        var start = 0;
        var sevAt = Array.FindIndex(lines, l => SeverityLine().IsMatch(l));
        if (sevAt >= 0) {
            var sev = SeverityLine().Match(lines[sevAt]);
            severity = sev.Groups[1].Value.Trim();
            category = sev.Groups[2].Value.Trim();
            start = sevAt + 1;
        }

        var title = "";
        var titleAt = Array.FindIndex(lines, start, l => TitleLine().IsMatch(l));
        if (titleAt >= 0) {
            title = TitleLine().Match(lines[titleAt]).Groups[1].Value.Trim();
            start = titleAt + 1;
        }

        var prose = lines.Skip(start)
            .TakeWhile(l => !l.StartsWith("<details>", StringComparison.Ordinal) && !l.StartsWith("<!--", StringComparison.Ordinal));
        return (severity, category, title, string.Join('\n', prose).Trim());
    }

    internal static (string Outcome, string Basis) ProposeOutcome(IReadOnlyList<string> ourReplies, string rootBody) {
        foreach (var reply in ourReplies) {
            var disposition = Disposition(reply);
            foreach (var (pattern, outcome) in ReplyRules) {
                if (pattern.IsMatch(disposition)) {
                    return (outcome, "reply: " + FirstLine(reply));
                }
            }
        }
        if (rootBody.Contains("Addressed in commit", StringComparison.Ordinal)) {
            return (Outcomes.Unknown, ourReplies.Count == 0
                ? "coderabbit marked it addressed; no reply"
                : "coderabbit marked it addressed; reply has no marker");
        }
        return (Outcomes.Unknown, ourReplies.Count == 0 ? "no reply" : "reply has no marker");
    }

    // A reply leads with its disposition ("Fixed in …", "Pushing back: …"); the explanation
    // after it can quote other markers, so only the leading sentence is classified.
    internal static string Disposition(string reply) {
        var line = reply.Trim().Split('\n')[0];
        var end = line.IndexOf(". ", StringComparison.Ordinal);
        return end < 0 ? line : line[..end];
    }

    private static string FirstLine(string text) {
        var line = text.Trim().Split('\n')[0].Trim();
        return line.Length <= 120 ? line : line[..120];
    }

    private static List<string> OurReplies(IReadOnlyList<JsonElement> comments, JsonElement root) {
        var id = root.GetProperty("id").GetInt64();
        return comments
            .Where(c => IsReply(c) && c.GetProperty("in_reply_to_id").GetInt64() == id && Login(c) != CodeRabbit)
            .OrderBy(c => c.GetProperty("created_at").GetString(), StringComparer.Ordinal)
            .Select(c => c.GetProperty("body").GetString() ?? "")
            .ToList();
    }

    private static List<JsonElement> Flatten(string json) {
        using var doc = JsonDocument.Parse(json);
        var items = new List<JsonElement>();
        foreach (var node in doc.RootElement.EnumerateArray()) {
            if (node.ValueKind == JsonValueKind.Array) {
                items.AddRange(node.EnumerateArray().Select(e => e.Clone()));
            } else {
                items.Add(node.Clone());
            }
        }
        return items;
    }

    private static string Login(JsonElement e) => e.GetProperty("user").GetProperty("login").GetString() ?? "";

    private static bool IsReply(JsonElement e) =>
        e.TryGetProperty("in_reply_to_id", out var r) && r.ValueKind == JsonValueKind.Number;

    private static string Commit(JsonElement e) => e.GetProperty("original_commit_id").GetString() ?? "";

    private static int? OptionalInt(JsonElement e, string name) =>
        e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.Number ? v.GetInt32() : null;
}
