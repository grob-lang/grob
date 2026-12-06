using System.Globalization;
using System.Text;

namespace Grob.ReviewReplay;

/// <summary>A local report and the round-1 findings it might match.</summary>
public sealed record Proposal(int Index, LocalReport Report, IReadOnlyList<Finding> Candidates);

/// <summary>Proposes match candidates by file and line, for a human to confirm in the ledger.</summary>
public static class Proposer {
    /// <summary>For each report, the round-1 findings in the same file within <paramref name="window"/> lines.</summary>
    public static IReadOnlyList<Proposal> Propose(CorpusPr pr, IReadOnlyList<LocalReport> reports, int window) {
        var roundOne = pr.Findings.Where(f => f.Round == 1).ToList();
        return reports
            .Select((r, i) => new Proposal(i, r, roundOne.Where(f => IsNear(f, r, window)).ToList()))
            .ToList();
    }

    /// <summary>One defect per report, matched where exactly one candidate exists.</summary>
    public static IReadOnlyList<Defect> Skeleton(CorpusPr pr, IReadOnlyList<LocalReport> reports, int window) =>
        Propose(pr, reports, window)
            .Select(p => p.Candidates.Count switch {
                1 => new Defect([p.Index], p.Candidates[0].Id, VerdictFor(p.Candidates[0].Outcome), "TODO: confirm the match"),
                0 => new Defect([p.Index], null, "?", "TODO: no candidate"),
                _ => new Defect([p.Index], null, "?", "TODO: candidates " + string.Join(", ", p.Candidates.Select(c => c.Id))),
            })
            .ToList();

    /// <summary>A plain-text worksheet for building the ledger entry.</summary>
    public static string Render(CorpusPr pr, IReadOnlyList<LocalReport> reports, int window) {
        var sb = new StringBuilder();
        sb.Append(CultureInfo.InvariantCulture, $"## Reports on #{pr.Number} (window ±{window})\n\n");
        foreach (var p in Propose(pr, reports, window)) {
            sb.Append(CultureInfo.InvariantCulture, $"[{p.Index}] {p.Report.FileName}:{p.Report.StartLine}  {Gist(p.Report.Comment)}\n");
            foreach (var c in p.Candidates) {
                sb.Append(CultureInfo.InvariantCulture, $"    -> {c.Id} {c.Outcome} L{Lines(c)} {c.Title}\n");
            }
        }
        sb.Append(CultureInfo.InvariantCulture, $"\n## Round-1 findings on #{pr.Number}\n\n");
        foreach (var f in pr.Findings.Where(f => f.Round == 1)) {
            sb.Append(CultureInfo.InvariantCulture, $"- {f.Id} {f.Outcome} {f.Path}:{(f.Line is null ? "file" : Lines(f))} {f.Title}\n");
        }
        return sb.ToString();
    }

    /// <summary>The verdict a match to a finding of <paramref name="outcome"/> must carry.</summary>
    public static string VerdictFor(string outcome) => outcome switch {
        Outcomes.Fixed => Verdicts.Hit,
        Outcomes.Unknown => Verdicts.Excluded,
        _ => Verdicts.Noise,
    };

    private static bool IsNear(Finding f, LocalReport r, int window) {
        if (!string.Equals(f.Path, r.FileName, StringComparison.Ordinal)) {
            return false;
        }
        if (f.Line is not { } end) {
            return true;
        }
        var start = f.StartLine ?? end;
        var distance = r.StartLine < start ? start - r.StartLine : Math.Max(0, r.StartLine - end);
        return distance <= window;
    }

    private static string Lines(Finding f) =>
        f.StartLine is { } s && s != f.Line
            ? string.Create(CultureInfo.InvariantCulture, $"{s}-{f.Line}")
            : string.Create(CultureInfo.InvariantCulture, $"{f.Line}");

    private static string Gist(string comment) {
        var first = comment.Split('\n')[0];
        return first.Length <= 160 ? first : first[..160] + "…";
    }
}
