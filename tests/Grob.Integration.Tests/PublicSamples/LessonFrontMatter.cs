using System.Text.RegularExpressions;

using Grob.Integration.Tests.ErrorExamples;

namespace Grob.Integration.Tests.PublicSamples;

/// <summary>
/// The front matter of a page under <c>docs/learn/</c> (<c>grob-learning-path.md</c> §3.2 and §4),
/// read for the three keys the lesson check uses. A page with no front matter, or with no
/// <c>status</c>, is a written page. Only flat top-level entries are read: an indented line
/// continues the entry above it, and a <c>#</c> line is a comment. Other keys, such as
/// <c>title</c>, are not read.
/// </summary>
/// <param name="Status">The <c>status</c> value, or null when absent.</param>
/// <param name="WaitsFor">The <c>waits-for</c> value, or null when absent.</param>
/// <param name="Needs">The <c>needs</c> list, or null when absent or malformed.</param>
/// <param name="HasNeeds">The <c>needs</c> key is present, well formed or not.</param>
/// <param name="Problems">Each malformation, in the order found.</param>
internal sealed partial record LessonFrontMatter(
        string? Status, string? WaitsFor, IReadOnlyList<string>? Needs, bool HasNeeds, IReadOnlyList<string> Problems) {
    private const string Delimiter = "---";
    private const string PlaceholderStatus = "placeholder";

    [GeneratedRegex(@"^\[(?<items>.*)\]$")]
    private static partial Regex ListPattern();
    /// <summary>The page is a placeholder (§3.2).</summary>
    public bool IsPlaceholder => Status == PlaceholderStatus;

    public static LessonFrontMatter Parse(string text) {
        string[] lines = ErrorExampleMaster.SplitLines(text);
        if (lines.Length == 0 || lines[0] != Delimiter) {
            return new LessonFrontMatter(null, null, null, false, []);
        }

        int close = Array.IndexOf(lines, Delimiter, 1);
        if (close < 0) {
            return new LessonFrontMatter(null, null, null, false,
                ["the front matter opened on line 1 is never closed with a '---' line"]);
        }

        var values = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (string line in lines[1..close].Where(IsTopLevelEntry)) {
            int colon = line.IndexOf(':');
            if (colon > 0) {
                values[Unquote(line[..colon].Trim())] = Unquote(StripComment(line[(colon + 1)..].Trim()));
            }
        }

        var problems = new List<string>();
        string? status = values.GetValueOrDefault("status");
        if (status is not null && status != PlaceholderStatus) {
            problems.Add($"status '{status}' is not '{PlaceholderStatus}'; a written page carries no status");
        }

        return new LessonFrontMatter(status, values.GetValueOrDefault("waits-for"), ParseNeeds(values, problems),
            values.ContainsKey("needs"), problems);
    }

    /// <summary>A line that starts a top-level entry: not indented, not blank and not a comment.</summary>
    private static bool IsTopLevelEntry(string line) =>
        line.Length > 0 && !char.IsWhiteSpace(line[0]) && line[0] != '#';

    private static List<string>? ParseNeeds(Dictionary<string, string> values, List<string> problems) {
        if (!values.TryGetValue("needs", out string? needs)) {
            return null;
        }
        if (ListPattern().Match(needs) is not { Success: true } list) {
            problems.Add($"needs '{needs}' is not a bracketed list; write it as [fs], [json, csv] or []");
            return null;
        }
        if (SplitItems(list.Groups["items"].Value) is not { } items) {
            problems.Add($"needs '{needs}' has an unclosed quote; close it or drop the quotes");
            return null;
        }
        return [.. items.Select(Unquote)];
    }

    /// <summary>
    /// A flow list's items: split at each comma outside quotes, trimmed, empty ones dropped; null
    /// when a quote is left open.
    /// </summary>
    private static List<string>? SplitItems(string items) {
        var result = new List<string>();
        char quote = '\0';
        int start = 0;
        int i = 0;
        while (i < items.Length) {
            if (!StepQuote(items, ref i, ref quote) && items[i] == ',') {
                AddItem(result, items[start..i]);
                start = i + 1;
            }
            i++;
        }
        if (quote != '\0') {
            return null;
        }
        AddItem(result, items[start..]);
        return result;
    }

    private static void AddItem(List<string> items, string item) {
        if (item.Trim() is { Length: > 0 } trimmed) {
            items.Add(trimmed);
        }
    }

    /// <summary>
    /// A quote at <paramref name="i"/> opens a quoted scalar only as the scalar's first character:
    /// at the start of the value or of a flow item, after <c>[</c> or <c>,</c> and any whitespace.
    /// An apostrophe inside a plain scalar, such as <c>it's</c>, is a character of it.
    /// </summary>
    private static bool OpensScalar(string text, int i) {
        int j = i - 1;
        while (j >= 0 && char.IsWhiteSpace(text[j])) {
            j--;
        }
        return j < 0 || text[j] is '[' or ',';
    }

    /// <summary>
    /// Drops a trailing YAML comment: a <c>#</c> at the start of the value or after whitespace,
    /// outside any quotes, so a <c>#</c> inside a quoted scalar or a quoted list item stays.
    /// </summary>
    private static string StripComment(string value) {
        char quote = '\0';
        int i = 0;
        while (i < value.Length) {
            if (!StepQuote(value, ref i, ref quote) && value[i] == '#' && (i == 0 || char.IsWhiteSpace(value[i - 1]))) {
                return value[..i].TrimEnd();
            }
            i++;
        }
        return value;
    }

    /// <summary>
    /// Steps the quote state over <c>text[i]</c>, as YAML quotes: a quote opens only where
    /// <see cref="OpensScalar"/> allows; inside single quotes <c>''</c> is one apostrophe, and
    /// inside double quotes a backslash escapes the next character. Advances <paramref name="i"/>
    /// past an escape. True when the character opened, closed or sat inside quotes.
    /// </summary>
    private static bool StepQuote(string text, ref int i, ref char quote) {
        char c = text[i];
        if (quote == '\'') {
            if (c == '\'' && i + 1 < text.Length && text[i + 1] == '\'') {
                i++;
            } else if (c == '\'') {
                quote = '\0';
            }
            return true;
        }
        if (quote == '"') {
            if (c == '\\') {
                i++;
            } else if (c == '"') {
                quote = '\0';
            }
            return true;
        }
        if (c is '"' or '\'' && OpensScalar(text, i)) {
            quote = c;
            return true;
        }
        return false;
    }

    /// <summary>
    /// A YAML scalar in matching single or double quotes reads as its bare form, its escapes
    /// undone: <c>''</c> in single quotes, a backslash and the next character in double quotes.
    /// </summary>
    private static string Unquote(string value) {
        if (value.Length < 2 || value[0] is not ('"' or '\'') || value[^1] != value[0]) {
            return value;
        }
        string inner = value[1..^1];
        return value[0] == '\'' ? inner.Replace("''", "'", StringComparison.Ordinal) : UnescapeDoubleQuoted(inner);
    }

    private static string UnescapeDoubleQuoted(string inner) {
        var result = new System.Text.StringBuilder(inner.Length);
        int i = 0;
        while (i < inner.Length) {
            // A backslash escapes the character after it, which is kept as written.
            int kept = inner[i] == '\\' && i + 1 < inner.Length ? i + 1 : i;
            result.Append(inner[kept]);
            i = kept + 1;
        }
        return result.ToString();
    }
}
