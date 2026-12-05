using Xunit;

namespace Grob.Integration.Tests.PublicSamples;

/// <summary>
/// A lesson page's front matter (<c>grob-learning-path.md</c> §3.2 and §4): the three keys the
/// lesson check reads, <c>status</c>, <c>waits-for</c> and <c>needs</c>, and each way they are
/// malformed.
/// </summary>
public sealed class LessonFrontMatterTests {
    [Fact]
    public void Parse_Placeholder_ReadsAllThreeKeys() {
        LessonFrontMatter fm = LessonFrontMatter.Parse(
            "---\ntitle: JSON and CSV\nsidebar_position: 12\nstatus: placeholder\nwaits-for: R-117\nneeds: [json, csv]\n---\n\n# JSON\n");

        Assert.True(fm.IsPlaceholder);
        Assert.Equal("R-117", fm.WaitsFor);
        Assert.Equal(["json", "csv"], fm.Needs);
        Assert.Empty(fm.Problems);
    }

    [Fact]
    public void Parse_EmptyNeeds_IsAnEmptyList() {
        LessonFrontMatter fm = LessonFrontMatter.Parse("---\nstatus: placeholder\nneeds: []\n---\n");

        Assert.NotNull(fm.Needs);
        Assert.Empty(fm.Needs);
        Assert.Empty(fm.Problems);
    }

    [Fact]
    public void Parse_WrittenPage_IsNotAPlaceholder() {
        LessonFrontMatter fm = LessonFrontMatter.Parse("---\ntitle: Strings\nsidebar_position: 2\n---\n\n# Strings\n");

        Assert.False(fm.IsPlaceholder);
        Assert.Null(fm.WaitsFor);
        Assert.Null(fm.Needs);
        Assert.Empty(fm.Problems);
    }

    [Fact]
    public void Parse_NoFrontMatter_IsAWrittenPageWithNoProblem() {
        LessonFrontMatter fm = LessonFrontMatter.Parse("# Strings\n\n---\n");

        Assert.False(fm.IsPlaceholder);
        Assert.Empty(fm.Problems);
    }

    [Fact]
    public void Parse_UnclosedFrontMatter_IsAProblem() {
        LessonFrontMatter fm = LessonFrontMatter.Parse("---\nstatus: placeholder\n# Files\n");

        Assert.False(fm.IsPlaceholder);
        Assert.Equal(["the front matter opened on line 1 is never closed with a '---' line"], fm.Problems);
    }

    [Fact]
    public void Parse_UnbracketedNeeds_IsAProblem() {
        LessonFrontMatter fm = LessonFrontMatter.Parse("---\nstatus: placeholder\nneeds: fs\n---\n");

        Assert.Null(fm.Needs);
        Assert.Equal(["needs 'fs' is not a bracketed list; write it as [fs], [json, csv] or []"], fm.Problems);
    }

    [Fact]
    public void Parse_UnknownStatus_IsAProblem() {
        LessonFrontMatter fm = LessonFrontMatter.Parse("---\nstatus: placholder\n---\n");

        Assert.False(fm.IsPlaceholder);
        Assert.Equal(["status 'placholder' is not 'placeholder'; a written page carries no status"], fm.Problems);
    }

    [Fact]
    public void Parse_QuotedValues_ReadAsTheirBareForms() {
        // YAML accepts a quoted scalar, and a renderer such as Docusaurus reads YAML.
        LessonFrontMatter fm = LessonFrontMatter.Parse(
            "---\nstatus: \"placeholder\"\nwaits-for: 'R-117'\nneeds: [\"json\", 'csv']\n---\n");

        Assert.True(fm.IsPlaceholder);
        Assert.Equal("R-117", fm.WaitsFor);
        Assert.Equal(["json", "csv"], fm.Needs);
        Assert.Empty(fm.Problems);
    }

    [Fact]
    public void Parse_QuotedKeys_ReadAsTheirBareForms() {
        LessonFrontMatter quoted = LessonFrontMatter.Parse("---\n\"status\": placeholder\n'waits-for': R-115\n\"needs\": [fs]\n---\n");
        LessonFrontMatter bare = LessonFrontMatter.Parse("---\nstatus: placeholder\nwaits-for: R-115\nneeds: [fs]\n---\n");

        Assert.Equal(bare.Status, quoted.Status);
        Assert.Equal(bare.WaitsFor, quoted.WaitsFor);
        Assert.Equal(bare.Needs, quoted.Needs);
        Assert.True(quoted.IsPlaceholder);
    }

    [Fact]
    public void Parse_IndentedLines_AreNotTopLevelKeys() {
        // A block scalar's continuation lines are indented; they belong to the key above them.
        LessonFrontMatter fm = LessonFrontMatter.Parse(
            "---\ntitle: |\n  status: placeholder\n  needs: [fs]\n\twaits-for: R-115\n---\n");

        Assert.Null(fm.Status);
        Assert.Null(fm.WaitsFor);
        Assert.False(fm.HasNeeds);
        Assert.Empty(fm.Problems);
    }

    [Fact]
    public void Parse_TrailingComments_AreStripped() {
        LessonFrontMatter fm = LessonFrontMatter.Parse(
            "---\nstatus: \"placeholder\" # lesson pending\nwaits-for: R-115 # Files\nneeds: [fs]   # the module\n---\n");

        Assert.True(fm.IsPlaceholder);
        Assert.Equal("R-115", fm.WaitsFor);
        Assert.Equal(["fs"], fm.Needs);
        Assert.Empty(fm.Problems);
    }

    [Fact]
    public void Parse_HashWithNoSpaceBeforeIt_IsPartOfTheValue() {
        // YAML starts a comment only at a '#' that follows whitespace.
        LessonFrontMatter fm = LessonFrontMatter.Parse("---\nwaits-for: R-115#x\n---\n");

        Assert.Equal("R-115#x", fm.WaitsFor);
    }

    [Fact]
    public void Parse_HashInsideQuotes_IsPartOfTheValue() {
        LessonFrontMatter fm = LessonFrontMatter.Parse("---\nwaits-for: \"R-115 # not a comment\"\n---\n");

        Assert.Equal("R-115 # not a comment", fm.WaitsFor);
    }

    [Fact]
    public void Parse_HashInsideAQuotedListItem_IsPartOfTheItem() {
        LessonFrontMatter fm = LessonFrontMatter.Parse("---\nneeds: [\"fs # note\", csv] # trailing\n---\n");

        Assert.Equal(["fs # note", "csv"], fm.Needs);
        Assert.Empty(fm.Problems);
    }

    [Fact]
    public void Parse_CommaInsideAQuotedListItem_DoesNotSplitIt() {
        LessonFrontMatter fm = LessonFrontMatter.Parse("---\nneeds: ['a, b', \"c\", d]\n---\n");

        Assert.Equal(["a, b", "c", "d"], fm.Needs);
    }

    [Fact]
    public void Parse_UnclosedQuoteInNeeds_IsAProblem() {
        LessonFrontMatter fm = LessonFrontMatter.Parse("---\nneeds: [\"fs]\n---\n");

        Assert.True(fm.HasNeeds);
        Assert.Null(fm.Needs);
        Assert.Equal(["needs '[\"fs]' has an unclosed quote; close it or drop the quotes"], fm.Problems);
    }

    [Fact]
    public void Parse_ApostropheInsideAPlainItem_DoesNotOpenAQuote() {
        // A quote opens a scalar only as its first character (YAML).
        LessonFrontMatter fm = LessonFrontMatter.Parse("---\nneeds: [it's, csv]\nwaits-for: R-115's # note\n---\n");

        Assert.Equal(["it's", "csv"], fm.Needs);
        Assert.Equal("R-115's", fm.WaitsFor);
        Assert.Empty(fm.Problems);
    }

    [Fact]
    public void Parse_DoubledApostropheInSingleQuotes_IsOneApostrophe() {
        // YAML escapes a single quote inside a single-quoted scalar by doubling it.
        LessonFrontMatter split = LessonFrontMatter.Parse("---\nneeds: ['it''s, x', csv]\nwaits-for: 'R''115'\n---\n");
        LessonFrontMatter comment = LessonFrontMatter.Parse("---\nneeds: ['it''s # x', csv] # trailing\n---\n");

        Assert.Equal(["it's, x", "csv"], split.Needs);
        Assert.Equal("R'115", split.WaitsFor);
        Assert.Equal(["it's # x", "csv"], comment.Needs);
        Assert.Empty(split.Problems);
        Assert.Empty(comment.Problems);
    }

    [Fact]
    public void Parse_EscapedQuoteInDoubleQuotes_DoesNotCloseIt() {
        LessonFrontMatter fm = LessonFrontMatter.Parse("---\nwaits-for: \"R-\\\"115\\\" # x\" # trailing\nneeds: [\"a\\\", b\", c]\n---\n");

        Assert.Equal("R-\"115\" # x", fm.WaitsFor);
        Assert.Equal(["a\", b", "c"], fm.Needs);
        Assert.Empty(fm.Problems);
    }

    [Fact]
    public void Parse_HashRightAfterAClosingQuote_IsNotAComment() {
        LessonFrontMatter fm = LessonFrontMatter.Parse("---\nstatus: \"placeholder\"#x\n---\n");

        Assert.Equal("\"placeholder\"#x", fm.Status);
        Assert.Equal(["status '\"placeholder\"#x' is not 'placeholder'; a written page carries no status"], fm.Problems);
    }

    [Fact]
    public void Parse_CommentLine_IsIgnored() {
        LessonFrontMatter fm = LessonFrontMatter.Parse("---\n# status: draft\nstatus: placeholder\n---\n");

        Assert.True(fm.IsPlaceholder);
        Assert.Empty(fm.Problems);
    }

    [Fact]
    public void Parse_MalformedNeeds_IsPresentButHasNoList() {
        LessonFrontMatter fm = LessonFrontMatter.Parse("---\nneeds: fs\n---\n");

        Assert.True(fm.HasNeeds);
        Assert.Null(fm.Needs);
    }

    [Fact]
    public void Parse_UnmatchedQuote_IsKept() {
        LessonFrontMatter fm = LessonFrontMatter.Parse("---\nwaits-for: \"R-117\n---\n");

        Assert.Equal("\"R-117", fm.WaitsFor);
    }

    [Fact]
    public void Parse_LineWithNoColon_IsIgnored() {
        LessonFrontMatter fm = LessonFrontMatter.Parse("---\nstatus: placeholder\n\nwaits-for: R-115\n---\n");

        Assert.Equal("R-115", fm.WaitsFor);
        Assert.Empty(fm.Problems);
    }
}
