using System.Text;
using System.Text.Json;

namespace Grob.ReviewReplay;

/// <summary>One finding a local review reported, in the CodeRabbit CLI's NDJSON shape.</summary>
public sealed record LocalReport(string Severity, string FileName, int StartLine, string Comment);

/// <summary>Reads and writes the CodeRabbit CLI's NDJSON finding stream.</summary>
public static class Ndjson {
    private static readonly JsonWriterOptions WriterOptions = new() { Encoder = Json.Options.Encoder };

    /// <summary>The findings in output order; other record types are skipped.</summary>
    /// <exception cref="InvalidDataException">
    /// A line is not a JSON object, a finding lacks a field or holds one of the wrong kind, or
    /// the file has no <c>complete</c> record
    /// counting the findings read, so it was cut short.
    /// </exception>
    public static IReadOnlyList<LocalReport> Parse(string text) {
        var reports = new List<LocalReport>();
        (string Where, int? Count)? complete = null;
        var lines = text.Replace("\r\n", "\n", StringComparison.Ordinal).Split('\n');
        for (var i = 0; i < lines.Length; i++) {
            if (string.IsNullOrWhiteSpace(lines[i])) {
                continue;
            }
            var where = $"NDJSON line {i + 1}: ";
            using var doc = ParseLine(lines[i], where);
            var root = doc.RootElement;
            if (root.ValueKind != JsonValueKind.Object) {
                throw new InvalidDataException($"{where}a record is not a JSON object.");
            }
            var type = root.TryGetProperty("type", out var t) && t.ValueKind == JsonValueKind.String ? t.GetString() : null;
            if (type == "finding") {
                reports.Add(new LocalReport(Text(root, "severity", where), Text(root, "fileName", where),
                    StartLine(root, where), Text(root, "comment", where)));
            } else if (type == "complete") {
                complete = (where, root.TryGetProperty("findings", out var n) && n.ValueKind == JsonValueKind.Number
                    && n.TryGetInt32(out var c) ? c : null);
            }
        }
        CheckComplete(complete, reports.Count);
        return reports;
    }

    private static JsonDocument ParseLine(string line, string where) {
        try {
            return JsonDocument.Parse(line);
        } catch (JsonException ex) {
            throw new InvalidDataException(where + ex.Message, ex);
        }
    }

    private static int StartLine(JsonElement root, string where) =>
        Field(root, "startLine", where) is { ValueKind: JsonValueKind.Number } v && v.TryGetInt32(out var line)
            ? line
            : throw new InvalidDataException($"{where}'startLine' is not a whole number.");

    private static void CheckComplete((string Where, int? Count)? complete, int read) {
        if (complete is not { } c) {
            throw new InvalidDataException("NDJSON: no complete record, so the run file is cut short.");
        }
        if (c.Count is not { } count) {
            throw new InvalidDataException($"{c.Where}the complete record has no 'findings' count.");
        }
        if (count != read) {
            throw new InvalidDataException(
                $"{c.Where}the complete record counts {count} findings; {read} {(read == 1 ? "was" : "were")} read.");
        }
    }

    /// <summary>One line per finding, then a <c>complete</c> line.</summary>
    public static string Write(IEnumerable<LocalReport> reports) {
        var sb = new StringBuilder();
        var count = 0;
        foreach (var r in reports) {
            sb.Append(Line(w => {
                w.WriteString("type", "finding");
                w.WriteString("severity", r.Severity);
                w.WriteString("fileName", r.FileName);
                w.WriteNumber("startLine", r.StartLine);
                w.WriteString("comment", r.Comment);
            }));
            count++;
        }
        sb.Append(Line(w => {
            w.WriteString("type", "complete");
            w.WriteNumber("findings", count);
        }));
        return sb.ToString();
    }

    private static string Line(Action<Utf8JsonWriter> body) {
        using var stream = new MemoryStream();
        using (var w = new Utf8JsonWriter(stream, WriterOptions)) {
            w.WriteStartObject();
            body(w);
            w.WriteEndObject();
        }
        return Encoding.UTF8.GetString(stream.ToArray()) + "\n";
    }

    private static JsonElement Field(JsonElement e, string name, string where) =>
        e.TryGetProperty(name, out var v) ? v : throw new InvalidDataException($"{where}a finding has no '{name}'.");

    private static string Text(JsonElement e, string name, string where) =>
        Field(e, name, where) is { ValueKind: JsonValueKind.String } v
            ? v.GetString() ?? ""
            : throw new InvalidDataException($"{where}'{name}' is not a string.");
}
