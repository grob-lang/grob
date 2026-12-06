using Xunit;
using static Grob.ReviewReplay.Tests.Fixtures;

namespace Grob.ReviewReplay.Tests;

public sealed class MinerTests {
    private static readonly string Reviews = Pages(
        Review(First, ReviewBody(Base, First, "docs/a.md", "src/B.cs")),
        Review(Second, ReviewBody(First, Second, "docs/a.md"), id: 200),
        Review(First, "LGTM", login: "kwakker35", id: 300));

    private static CorpusPr MineOne(params System.Text.Json.Nodes.JsonObject[] comments) =>
        Miner.MinePr(265, Pages(comments), Reviews);

    [Fact]
    public void Parses_severity_category_title_and_prose() {
        var pr = MineOne(Root(1, First, "2026-11-22T17:46:15Z", "docs/a.md", 209,
            CrBody("Minor", "Functional Correctness", "Define where an unbuilt pair can live.", "Section 3.2 defines placeholders.\n\nChoose one.")));

        var f = Assert.Single(pr.Findings);
        Assert.Equal(1, f.Id);
        Assert.Equal("Minor", f.Severity);
        Assert.Equal("Functional Correctness", f.Category);
        Assert.Equal("Define where an unbuilt pair can live.", f.Title);
        Assert.Equal("Section 3.2 defines placeholders.\n\nChoose one.", f.Body);
        Assert.Equal("docs/a.md", f.Path);
        Assert.Equal(209, f.Line);
        Assert.Null(f.StartLine);
    }

    [Fact]
    public void A_body_without_the_severity_line_keeps_an_empty_severity() {
        var pr = MineOne(Root(1, First, "2026-11-22T17:46:15Z", "docs/a.md", 3, "**Just a title.**\n\nSome prose."));

        var f = Assert.Single(pr.Findings);
        Assert.Equal("", f.Severity);
        Assert.Equal("", f.Category);
        Assert.Equal("Just a title.", f.Title);
        Assert.Equal("Some prose.", f.Body);
    }

    [Fact]
    public void A_title_with_emphasis_inside_still_parses() {
        var pr = MineOne(Root(1, First, "2026-11-22T17:46:15Z", "docs/a.md", 3,
            CrBody("Major", "C", "Define when a finding counts as *fixed* rather than *stale*.", "The miner can mark it.")));

        var f = Assert.Single(pr.Findings);
        Assert.Equal("Define when a finding counts as *fixed* rather than *stale*.", f.Title);
        Assert.Equal("The miner can mark it.", f.Body);
    }

    [Fact]
    public void Takes_the_first_round_commit_base_and_selected_files_from_the_review() {
        var pr = MineOne(
            Root(2, Second, "2026-11-22T18:05:10Z", "docs/a.md", 5, CrBody("Major", "C", "Later.", "p")),
            Root(1, First, "2026-11-22T17:46:15Z", "src/B.cs", 10, CrBody("Minor", "C", "First.", "p"), startLine: 8));

        Assert.Equal(265, pr.Number);
        Assert.Equal(First, pr.ReviewedCommit);
        Assert.Equal(Base, pr.Base);
        Assert.Equal(["docs/a.md", "src/B.cs"], pr.SelectedFiles);
        Assert.Equal([1L, 2L], pr.Findings.Select(f => f.Id));
        Assert.Equal([1, 2], pr.Findings.Select(f => f.Round));
        Assert.Equal(8, pr.Findings[0].StartLine);
        Assert.Equal(First, pr.Findings[0].Commit);
    }

    [Fact]
    public void Replies_and_other_users_roots_are_not_findings() {
        var pr = MineOne(
            Root(1, First, "2026-11-22T17:46:15Z", "docs/a.md", 3, CrBody("Minor", "C", "T.", "p")),
            Reply(2, 1, "kwakker35", "Fixed in `be39c9a`."),
            Reply(3, 1, Bot, "Thanks for the fix!"));

        Assert.Single(pr.Findings);
    }

    [Fact]
    public void Throws_when_no_review_names_the_reviewed_commits_base() {
        var reviews = Pages(Review(First, "no range here"));
        var comments = Pages(Root(1, First, "2026-11-22T17:46:15Z", "docs/a.md", 3, CrBody("Minor", "C", "T.", "p")));

        var ex = Assert.Throws<InvalidDataException>(() => Miner.MinePr(265, comments, reviews));
        Assert.Equal($"PR #265: no CodeRabbit review of {First} states its base.", ex.Message);
    }

    [Fact]
    public void Throws_when_the_pr_has_no_coderabbit_finding() {
        var ex = Assert.Throws<InvalidDataException>(() => Miner.MinePr(265, Pages(Reply(2, 1, "kwakker35", "x")), Reviews));
        Assert.Equal("PR #265 has no CodeRabbit inline finding.", ex.Message);
    }

    [Theory]
    [InlineData("Fixed in `be39c9a`. The agent track now has no placeholder pages.", Outcomes.Fixed)]
    [InlineData("Fixed — the row now names it.", Outcomes.Fixed)]
    [InlineData("Agreed and fixed in `abc1234`.", Outcomes.Fixed)]
    [InlineData("Pushing back: D-467 to D-471 were pre-allocated.", Outcomes.PushedBack)]
    [InlineData("Not fixed here, by Chris's ruling: the row stays.", Outcomes.PushedBack)]
    [InlineData("Partly fixed in `abc1234`, partly held.", Outcomes.Unknown)]
    [InlineData("Already handled: line 40 checks it.", Outcomes.Unknown)]
    [InlineData("Held for an owner decision, filed as R-90.", Outcomes.Unknown)]
    [InlineData("This is not fixed in this PR; it needs a decision first.", Outcomes.Unknown)]
    [InlineData("Fixed in `abc1234`. The guide now explains when to use \"Already handled\".", Outcomes.Fixed)]
    [InlineData("Fixed in `abc1234`.\n\nThe second paragraph says pushing back would be wrong.", Outcomes.Fixed)]
    public void Proposes_an_outcome_from_our_reply(string reply, string expected) {
        var pr = MineOne(
            Root(1, First, "2026-11-22T17:46:15Z", "docs/a.md", 3, CrBody("Minor", "C", "T.", "p")),
            Reply(2, 1, "kwakker35", reply));

        var f = Assert.Single(pr.Findings);
        Assert.Equal(expected, f.Outcome);
        Assert.StartsWith("reply: ", f.OutcomeBasis);
        Assert.Contains(reply[..12], f.OutcomeBasis);
    }

    [Fact]
    public void A_finding_with_no_reply_is_unknown() {
        var pr = MineOne(Root(1, First, "2026-11-22T17:46:15Z", "docs/a.md", 3, CrBody("Minor", "C", "T.", "p")));

        var f = Assert.Single(pr.Findings);
        Assert.Equal(Outcomes.Unknown, f.Outcome);
        Assert.Equal("no reply", f.OutcomeBasis);
    }

    [Fact]
    public void CodeRabbits_own_addressed_note_without_a_reply_is_left_for_judgement() {
        var body = CrBody("Minor", "C", "T.", "p") + "\n<!-- This is an auto-generated comment -->\n✅ Addressed in commit be39c9a";
        var pr = MineOne(Root(1, First, "2026-11-22T17:46:15Z", "docs/a.md", 3, body));

        var f = Assert.Single(pr.Findings);
        Assert.Equal(Outcomes.Unknown, f.Outcome);
        Assert.Equal("coderabbit marked it addressed; no reply", f.OutcomeBasis);
    }

    [Fact]
    public void Our_first_reply_decides_when_a_later_bot_reply_follows() {
        var pr = MineOne(
            Root(1, First, "2026-11-22T17:46:15Z", "docs/a.md", 3, CrBody("Minor", "C", "T.", "p")),
            Reply(2, 1, "kwakker35", "Pushing back: the claim is narrower already."),
            Reply(3, 1, Bot, "You are right, fixed in my understanding."));

        Assert.Equal(Outcomes.PushedBack, Assert.Single(pr.Findings).Outcome);
    }
}
