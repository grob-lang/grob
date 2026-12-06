using System.Text.Json;
using System.Text.RegularExpressions;

namespace Grob.ReviewReplay;

/// <summary>What a headless run produced: its findings, where they were read from and its cost.</summary>
/// <param name="Reports">The findings in output order.</param>
/// <param name="Source"><c>report-findings</c> when read from the tool call, else <c>result-text</c>.</param>
/// <param name="CostUsd">The run's reported cost, if the stream carried it.</param>
/// <param name="DurationMs">The run's reported duration, if the stream carried it.</param>
public sealed record StreamResult(IReadOnlyList<LocalReport> Reports, string Source, double? CostUsd, long? DurationMs);

/// <summary>Turns a `claude -p --output-format stream-json` transcript into local reports.</summary>
public static partial class StreamConverter {
    /// <summary>The source name for findings read from a top-level <c>ReportFindings</c> call.</summary>
    public const string ReportFindingsSource = "report-findings";

    /// <summary>The source name for findings parsed from the final result text.</summary>
    public const string ResultTextSource = "result-text";

    [GeneratedRegex(@"^\s*\d+\.\s+`([^`]+?):(\d+)(?:-\d+)?`:\s?(.*)$", RegexOptions.None, 1000)]
    private static partial Regex ListItem();

    // A clean verdict is one of a few fixed sentences and the whole result: "No findings.",
    // "0 findings: the diff is clean.", "No issues found.", "I found no issues." Any other
    // wording, even one sentence, could carry a claim, so it is rejected, not read as clean.
    [GeneratedRegex(@"^\s*(?:(?:no|0) findings(?:[:;,] the diff is clean)?|no issues found|i found no issues)\.?\s*$", RegexOptions.IgnoreCase, 1000)]
    private static partial Regex NothingFound();

    [GeneratedRegex(@"\n{3,}", RegexOptions.None, 1000)]
    private static partial Regex ExtraBlankLines();

    /// <summary>Reads the run's findings from its stream.</summary>
    /// <exception cref="InvalidDataException">The run did not finish, or its findings cannot be read.</exception>
    public static StreamResult Convert(string jsonl) {
        JsonElement? lastReport = null;
        JsonElement? result = null;
        foreach (var line in jsonl.TrimStart('﻿').Split('\n')) {
            if (!TryParse(line, out var e)) {
                continue;
            }
            switch (Str(e, "type")) {
                case "assistant" when IsTopLevel(e) && FindReportCall(e) is { } input:
                    lastReport = input;
                    break;
                case "result":
                    result = e;
                    break;
            }
        }
        if (result is not { } r) {
            throw new InvalidDataException("The stream has no result event; the run did not finish.");
        }
        var subtype = Str(r, "subtype");
        if (subtype != "success") {
            throw new InvalidDataException($"The review ended with '{subtype}', not success.");
        }
        var cost = r.TryGetProperty("total_cost_usd", out var c) && c.ValueKind == JsonValueKind.Number ? c.GetDouble() : (double?)null;
        var ms = r.TryGetProperty("duration_ms", out var d) && d.ValueKind == JsonValueKind.Number ? d.GetInt64() : (long?)null;

        if (lastReport is { } report) {
            return new StreamResult(FromReportCall(report), ReportFindingsSource, cost, ms);
        }
        return new StreamResult(ParseFindingList(Str(r, "result")), ResultTextSource, cost, ms);
    }

    internal static List<LocalReport> ParseFindingList(string text) {
        var reports = new List<LocalReport>();
        (string File, int Line, List<string> Lines)? current = null;
        foreach (var raw in text.Replace("\r\n", "\n", StringComparison.Ordinal).Split('\n')) {
            var item = ListItem().Match(raw);
            if (item.Success) {
                Flush(current, reports);
                current = (item.Groups[1].Value, int.Parse(item.Groups[2].Value, System.Globalization.CultureInfo.InvariantCulture),
                    [item.Groups[3].Value]);
            } else {
                current?.Lines.Add(raw.Trim());
            }
        }
        Flush(current, reports);

        if (reports.Count == 0 && !NothingFound().IsMatch(text)) {
            throw new InvalidDataException("The review's result has no finding list and does not say it found nothing.");
        }
        return reports;
    }

    private static void Flush((string File, int Line, List<string> Lines)? item, List<LocalReport> reports) {
        if (item is { } i) {
            var comment = ExtraBlankLines().Replace(string.Join('\n', i.Lines), "\n\n").Trim();
            reports.Add(new LocalReport("", i.File, i.Line, comment));
        }
    }

    private static List<LocalReport> FromReportCall(JsonElement input) {
        var reports = new List<LocalReport>();
        if (!input.TryGetProperty("findings", out var findings)) {
            return reports;
        }
        if (findings.ValueKind != JsonValueKind.Array) {
            throw new InvalidDataException("The ReportFindings call's 'findings' is not a list.");
        }
        foreach (var f in findings.EnumerateArray()) {
            var comment = Str(f, "summary");
            var scenario = Str(f, "failure_scenario");
            if (scenario.Length > 0) {
                comment += "\n\nFailure scenario: " + scenario;
            }
            var line = f.TryGetProperty("line", out var l) && l.ValueKind == JsonValueKind.Number ? l.GetInt32() : 0;
            reports.Add(new LocalReport(Str(f, "severity"), Str(f, "file"), line, comment));
        }
        return reports;
    }

    private static JsonElement? FindReportCall(JsonElement e) {
        if (!e.TryGetProperty("message", out var m) || !m.TryGetProperty("content", out var content)
            || content.ValueKind != JsonValueKind.Array) {
            return null;
        }
        foreach (var block in content.EnumerateArray()) {
            if (Str(block, "type") == "tool_use" && Str(block, "name") == "ReportFindings" && block.TryGetProperty("input", out var input)) {
                return input.Clone();
            }
        }
        return null;
    }

    private static bool IsTopLevel(JsonElement e) =>
        !e.TryGetProperty("parent_tool_use_id", out var p) || p.ValueKind == JsonValueKind.Null;

    private static string Str(JsonElement e, string name) =>
        e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() ?? "" : "";

    private static bool TryParse(string line, out JsonElement element) {
        element = default;
        if (string.IsNullOrWhiteSpace(line)) {
            return false;
        }
        try {
            using var doc = JsonDocument.Parse(line);
            element = doc.RootElement.Clone();
            return element.ValueKind == JsonValueKind.Object;
        } catch (JsonException) {
            return false;
        }
    }
}
