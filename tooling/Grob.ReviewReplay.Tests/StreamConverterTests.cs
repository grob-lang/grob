using System.Text.Json.Nodes;
using Xunit;

namespace Grob.ReviewReplay.Tests;

public sealed class StreamConverterTests {
    // The result text below is cut down from the PR #265 feasibility run of `/code-review high`.
    private const string ResultText = """
        3 findings, most severe first:

        1. `docs/prompts/crash-oracle.md:320`: The prompt counts any run past its budget as a finding.

           Failure scenario: Operator 9 deletes `i = i + 1`; the VM stops cleanly but the oracle reports it.

        2. `docs/design/grob-v1-requirements.md:1250-1254`: §8's exit-code table now presents {0,1,2,3}.

        10. `src/Grob.Cli/RunCommand.cs:102`: Catches only one exception.
            Second line of the same finding.
        """;

    private static string Line(JsonObject o) => o.ToJsonString() + "\n";

    private static string Init() => Line(new JsonObject { ["type"] = "system", ["subtype"] = "init" });

    private static string Result(string text, double cost = 1.6389778, long ms = 275515) => Line(new JsonObject {
        ["type"] = "result",
        ["subtype"] = "success",
        ["result"] = text,
        ["total_cost_usd"] = cost,
        ["duration_ms"] = ms,
    });

    private static string ToolUse(string name, JsonObject input, string? parent = null) => Line(new JsonObject {
        ["type"] = "assistant",
        ["parent_tool_use_id"] = parent,
        ["message"] = new JsonObject {
            ["content"] = new JsonArray(new JsonObject { ["type"] = "tool_use", ["name"] = name, ["input"] = input }),
        },
    });

    [Fact]
    public void Parses_the_numbered_finding_list_in_the_result_text() {
        var result = StreamConverter.Convert(Init() + Result(ResultText));

        Assert.Equal("result-text", result.Source);
        Assert.Equal(1.6389778, result.CostUsd);
        Assert.Equal(275515, result.DurationMs);
        Assert.Equal(3, result.Reports.Count);
        Assert.Equal(new LocalReport("", "docs/prompts/crash-oracle.md", 320,
            "The prompt counts any run past its budget as a finding.\n\n" +
            "Failure scenario: Operator 9 deletes `i = i + 1`; the VM stops cleanly but the oracle reports it."), result.Reports[0]);
        Assert.Equal(1250, result.Reports[1].StartLine);
        Assert.Equal("§8's exit-code table now presents {0,1,2,3}.", result.Reports[1].Comment);
        Assert.Equal("Catches only one exception.\nSecond line of the same finding.", result.Reports[2].Comment);
    }

    [Fact]
    public void Prefers_a_top_level_report_findings_call_over_the_text() {
        var input = new JsonObject {
            ["findings"] = new JsonArray(
                new JsonObject {
                    ["file"] = "src/A.cs",
                    ["line"] = 7,
                    ["severity"] = "important",
                    ["summary"] = "Off by one.",
                    ["failure_scenario"] = "n = 0 crashes.",
                },
                new JsonObject { ["file"] = "docs/b.md", ["line"] = 2, ["summary"] = "Over-broad claim." }),
        };
        var subagent = new JsonObject { ["findings"] = new JsonArray(new JsonObject { ["file"] = "x", ["line"] = 1, ["summary"] = "s" }) };
        var stream = Init() + ToolUse("ReportFindings", subagent, parent: "toolu_1") + ToolUse("ReportFindings", input) + Result(ResultText);

        var result = StreamConverter.Convert(stream);

        Assert.Equal("report-findings", result.Source);
        Assert.Equal([
            new LocalReport("important", "src/A.cs", 7, "Off by one.\n\nFailure scenario: n = 0 crashes."),
            new LocalReport("", "docs/b.md", 2, "Over-broad claim."),
        ], result.Reports);
    }

    [Theory]
    [InlineData("No findings.")]
    [InlineData("0 findings: the diff is clean.")]
    [InlineData("No issues found.")]
    [InlineData("I found no issues.")]
    [InlineData("  no findings  ")]
    public void A_result_that_says_there_are_no_findings_is_an_empty_run(string text) {
        var result = StreamConverter.Convert(Init() + Result(text));

        Assert.Empty(result.Reports);
        Assert.Equal("result-text", result.Source);
    }

    [Theory]
    [InlineData("No issues in the documentation. However, src/A.cs:7 dereferences a null value and crashes.")]
    [InlineData("No findings in the docs.\nBut the parser at src/B.cs:3 drops a token.")]
    [InlineData("No issues in the documentation, but the parser crashes.")]
    [InlineData("No findings, but src/A.cs:7 dereferences a null value.")]
    [InlineData("I found no issues worth reporting except the parser crash.")]
    public void A_clean_verdict_followed_by_more_prose_is_an_error(string text) {
        var ex = Assert.Throws<InvalidDataException>(() => StreamConverter.Convert(Init() + Result(text)));
        Assert.Equal("The review's result has no finding list and does not say it found nothing.", ex.Message);
    }

    [Theory]
    [InlineData("error_max_turns")]
    [InlineData("error_during_execution")]
    public void A_result_that_did_not_succeed_is_an_error_even_after_a_report_call(string subtype) {
        var input = new JsonObject { ["findings"] = new JsonArray(new JsonObject { ["file"] = "a.md", ["line"] = 1, ["summary"] = "s" }) };
        var failed = Line(new JsonObject { ["type"] = "result", ["subtype"] = subtype, ["result"] = "" });

        var ex = Assert.Throws<InvalidDataException>(() => StreamConverter.Convert(Init() + ToolUse("ReportFindings", input) + failed));

        Assert.Equal($"The review ended with '{subtype}', not success.", ex.Message);
    }

    [Fact]
    public void A_result_with_no_parseable_list_is_an_error() {
        var ex = Assert.Throws<InvalidDataException>(() => StreamConverter.Convert(Init() + Result("Here is a summary in prose.")));
        Assert.Equal("The review's result has no finding list and does not say it found nothing.", ex.Message);
    }

    [Fact]
    public void A_result_text_that_is_not_a_string_is_an_error() {
        var result = Line(new JsonObject { ["type"] = "result", ["subtype"] = "success", ["result"] = 5 });

        var ex = Assert.Throws<InvalidDataException>(() => StreamConverter.Convert(Init() + result));

        Assert.Equal("The review's result has no finding list and does not say it found nothing.", ex.Message);
    }

    [Fact]
    public void A_report_call_whose_findings_are_not_a_list_is_an_error() {
        var input = new JsonObject { ["findings"] = "none" };

        var ex = Assert.Throws<InvalidDataException>(() => StreamConverter.Convert(Init() + ToolUse("ReportFindings", input) + Result("No findings.")));

        Assert.Equal("The ReportFindings call's 'findings' is not a list.", ex.Message);
    }

    [Fact]
    public void A_tool_call_other_than_report_findings_leaves_the_text_as_the_source() {
        var stream = Init() + ToolUse("Read", new JsonObject { ["file_path"] = "src/A.cs" }) + Result(ResultText);

        Assert.Equal("result-text", StreamConverter.Convert(stream).Source);
    }

    [Fact]
    public void An_event_whose_type_is_not_a_string_is_skipped() {
        var odd = Line(new JsonObject { ["type"] = 5 });

        Assert.Empty(StreamConverter.Convert(Init() + odd + Result("No findings.")).Reports);
    }

    [Fact]
    public void A_stream_with_no_result_event_is_an_error() {
        var ex = Assert.Throws<InvalidDataException>(() => StreamConverter.Convert(Init() + "\n"));
        Assert.Equal("The stream has no result event; the run did not finish.", ex.Message);
    }

    [Fact]
    public void A_leading_byte_order_mark_and_non_json_lines_are_tolerated() {
        var result = StreamConverter.Convert("﻿" + Init() + "warning: not json\n" + Result("No findings."));

        Assert.Empty(result.Reports);
    }
}
