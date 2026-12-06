using System.Text;
using System.Text.Json;

namespace Grob.ReviewReplay;

/// <summary>One finding a local review reported, in the CodeRabbit CLI's NDJSON shape.</summary>
public sealed record LocalReport(string Severity, string FileName, int StartLine, string Comment);

/// <summary>Reads and writes the CodeRabbit CLI's NDJSON finding stream.</summary>
public static class Ndjson {
    private static readonly JsonWriterOptions WriterOptions = new() { Encoder = Json.Options.Encoder };

    /// <summary>The findings in output order; other record types are skipped.</summary>
    /// <exception cref="InvalidDataException">A line is not JSON, or a finding lacks a field.</exception>
    public static IReadOnlyList<LocalReport> Parse(string text) {
        var reports = new List<LocalReport>();
        var lines = text.Replace("\r\n", "\n", StringComparison.Ordinal).Split('\n');
        for (var i = 0; i < lines.Length; i++) {
            if (string.IsNullOrWhiteSpace(lines[i])) {
                continue;
            }
            var where = $"NDJSON line {i + 1}: ";
            JsonDocument doc;
            try {
                doc = JsonDocument.Parse(lines[i]);
            } catch (JsonException ex) {
                throw new InvalidDataException(where + ex.Message, ex);
            }
            using (doc) {
                var root = doc.RootElement;
                if (!root.TryGetProperty("type", out var type) || type.GetString() != "finding") {
                    continue;
                }
                reports.Add(new LocalReport(
                    Text(root, "severity", where), Text(root, "fileName", where),
                    Field(root, "startLine", where).GetInt32(), Text(root, "comment", where)));
            }
        }
        return reports;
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

    private static string Text(JsonElement e, string name, string where) => Field(e, name, where).GetString() ?? "";
}
