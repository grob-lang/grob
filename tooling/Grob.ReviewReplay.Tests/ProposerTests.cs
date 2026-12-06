using Xunit;

namespace Grob.ReviewReplay.Tests;

public sealed class ProposerTests {
    private static Finding F(long id, string path, int? line, int round = 1, string outcome = Outcomes.Fixed, int? start = null) =>
        new(id, round, "c", path, line, start, "Minor", "C", $"Title {id}", "Body", outcome, "test");

    private static readonly CorpusPr Pr = new(265, "c", "b", [], [
        F(1, "docs/a.md", 100), F(2, "docs/a.md", 107), F(3, "docs/a.md", 95, outcome: Outcomes.PushedBack),
        F(4, "docs/b.md", 100), F(5, "docs/a.md", 100, round: 2), F(6, "docs/c.md", null), F(7, "docs/a.md", 120, start: 104),
    ]);

    [Fact]
    public void Candidates_share_the_file_and_sit_within_the_window_in_round_one_only() {
        var proposals = Proposer.Propose(Pr, [new LocalReport("", "docs/a.md", 101, "x")], window: 5);

        var p = Assert.Single(proposals);
        Assert.Equal(0, p.Index);
        Assert.Equal([1L, 7L], p.Candidates.Select(f => f.Id));
    }

    [Fact]
    public void A_file_level_finding_is_a_candidate_for_any_line_in_its_file() {
        var proposals = Proposer.Propose(Pr, [new LocalReport("", "docs/c.md", 400, "x")], window: 5);

        Assert.Equal([6L], Assert.Single(proposals).Candidates.Select(f => f.Id));
    }

    [Fact]
    public void The_skeleton_matches_a_sole_candidate_and_leaves_the_rest_for_judgement() {
        LocalReport[] reports = [new("", "docs/b.md", 98, "x"), new("", "docs/a.md", 101, "y"), new("", "src/Z.cs", 1, "z")];

        var skeleton = Proposer.Skeleton(Pr, reports, window: 5);

        Assert.Equal(3, skeleton.Count);
        Assert.Equal([0], skeleton[0].Reports);
        Assert.Equal(4, skeleton[0].Match);
        Assert.Equal(Verdicts.Hit, skeleton[0].Verdict);
        Assert.Equal("TODO: confirm the match", skeleton[0].Why);
        Assert.Equal([1], skeleton[1].Reports);
        Assert.Null(skeleton[1].Match);
        Assert.Equal("?", skeleton[1].Verdict);
        Assert.Equal("TODO: candidates 1, 7", skeleton[1].Why);
        Assert.Equal("TODO: no candidate", skeleton[2].Why);
    }

    [Fact]
    public void Renders_each_report_with_its_candidates_then_every_round_one_finding() {
        var text = Proposer.Render(Pr, [new LocalReport("", "docs/a.md", 101, "Over-broad claim at line 101.")], window: 5);

        Assert.Contains("[0] docs/a.md:101  Over-broad claim at line 101.", text);
        Assert.Contains("    -> 1 fixed L100 Title 1", text);
        Assert.Contains("    -> 7 fixed L104-120 Title 7", text);
        Assert.Contains("## Round-1 findings on #265", text);
        Assert.Contains("- 3 pushed-back docs/a.md:95 Title 3", text);
        Assert.DoesNotContain("- 5 ", text);
    }
}
