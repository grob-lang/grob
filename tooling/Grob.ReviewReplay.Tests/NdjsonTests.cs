using Xunit;

namespace Grob.ReviewReplay.Tests;

public sealed class NdjsonTests {
    [Fact]
    public void Reads_findings_in_output_order_and_ignores_other_records() {
        const string text = """
            {"type":"status","phase":"reviewing"}
            {"type":"finding","severity":"major","fileName":"src/A.cs","startLine":12,"comment":"First."}

            {"type":"finding","severity":"minor","fileName":"docs/b.md","startLine":3,"comment":"Second.","codegenInstructions":"x"}
            {"type":"complete","findings":2}
            """;

        var reports = Ndjson.Parse(text);

        Assert.Equal(2, reports.Count);
        Assert.Equal(new LocalReport("major", "src/A.cs", 12, "First."), reports[0]);
        Assert.Equal(new LocalReport("minor", "docs/b.md", 3, "Second."), reports[1]);
    }

    [Fact]
    public void A_malformed_line_names_its_line_number() {
        var ex = Assert.Throws<InvalidDataException>(() => Ndjson.Parse("{\"type\":\"complete\"}\nnot json\n"));
        Assert.StartsWith("NDJSON line 2: ", ex.Message);
    }

    [Fact]
    public void A_finding_missing_a_field_names_the_field() {
        var ex = Assert.Throws<InvalidDataException>(() => Ndjson.Parse("{\"type\":\"finding\",\"severity\":\"minor\",\"startLine\":1,\"comment\":\"c\"}"));
        Assert.Equal("NDJSON line 1: a finding has no 'fileName'.", ex.Message);
    }

    [Fact]
    public void Writes_one_line_per_finding_then_a_complete_line_and_round_trips() {
        LocalReport[] reports = [new("major", "src/A.cs", 12, "Line one.\nLine two — §3."), new("minor", "docs/b.md", 3, "Second.")];

        var text = Ndjson.Write(reports);

        var lines = text.Split('\n', StringSplitOptions.RemoveEmptyEntries);
        Assert.Equal(3, lines.Length);
        Assert.Equal("""{"type":"finding","severity":"major","fileName":"src/A.cs","startLine":12,"comment":"Line one.\nLine two — §3."}""", lines[0]);
        Assert.Equal("""{"type":"complete","findings":2}""", lines[2]);
        Assert.EndsWith("\n", text);
        Assert.Equal(reports, Ndjson.Parse(text));
    }
}
