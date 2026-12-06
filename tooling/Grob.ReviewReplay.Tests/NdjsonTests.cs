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

    [Theory]
    [InlineData("2147483648")]
    [InlineData("\"12\"")]
    [InlineData("1.5")]
    public void A_start_line_that_is_not_an_int_is_invalid_data(string value) {
        var text = $"{{\"type\":\"finding\",\"severity\":\"\",\"fileName\":\"a\",\"startLine\":{value},\"comment\":\"c\"}}\n{{\"type\":\"complete\",\"findings\":1}}";

        var ex = Assert.Throws<InvalidDataException>(() => Ndjson.Parse(text));

        Assert.Equal("NDJSON line 1: 'startLine' is not a whole number.", ex.Message);
    }

    [Theory]
    [InlineData("severity", "1")]
    [InlineData("fileName", "null")]
    [InlineData("comment", "[\"c\"]")]
    public void A_text_field_that_is_not_a_string_is_invalid_data(string field, string value) {
        var fields = new Dictionary<string, string> { ["severity"] = "\"\"", ["fileName"] = "\"a\"", ["comment"] = "\"c\"" };
        fields[field] = value;
        var finding = $"{{\"type\":\"finding\",\"severity\":{fields["severity"]},\"fileName\":{fields["fileName"]},\"startLine\":1,\"comment\":{fields["comment"]}}}";

        var ex = Assert.Throws<InvalidDataException>(() => Ndjson.Parse(finding + "\n" + """{"type":"complete","findings":1}"""));

        Assert.Equal($"NDJSON line 1: '{field}' is not a string.", ex.Message);
    }

    [Theory]
    [InlineData("[1]")]
    [InlineData("5")]
    public void A_line_that_is_not_an_object_is_invalid_data(string line) {
        var ex = Assert.Throws<InvalidDataException>(() => Ndjson.Parse(line + "\n" + """{"type":"complete","findings":0}"""));

        Assert.Equal("NDJSON line 1: a record is not a JSON object.", ex.Message);
    }

    [Fact]
    public void A_record_whose_type_is_not_a_string_is_skipped() {
        Assert.Empty(Ndjson.Parse("""{"type":5}""" + "\n" + """{"type":"complete","findings":0}"""));
    }

    [Fact]
    public void A_run_file_without_a_complete_record_is_cut_short() {
        var ex = Assert.Throws<InvalidDataException>(() =>
            Ndjson.Parse("""{"type":"finding","severity":"","fileName":"a","startLine":1,"comment":"c"}"""));

        Assert.Equal("NDJSON: no complete record, so the run file is cut short.", ex.Message);
    }

    [Theory]
    [InlineData("""{"type":"complete","findings":2}""", "NDJSON line 2: the complete record counts 2 findings; 1 was read.")]
    [InlineData("""{"type":"complete"}""", "NDJSON line 2: the complete record has no 'findings' count.")]
    [InlineData("""{"type":"complete","findings":"1"}""", "NDJSON line 2: the complete record has no 'findings' count.")]
    public void A_complete_record_must_count_the_findings_read(string complete, string expected) {
        var text = """{"type":"finding","severity":"","fileName":"a","startLine":1,"comment":"c"}""" + "\n" + complete;

        Assert.Equal(expected, Assert.Throws<InvalidDataException>(() => Ndjson.Parse(text)).Message);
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
