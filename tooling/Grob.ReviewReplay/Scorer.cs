using System.Globalization;
using System.Text;

namespace Grob.ReviewReplay;

/// <summary>Scores one run against the corpus through the ledger.</summary>
public static class Scorer {
    /// <summary>The pattern a unit with no tag falls under.</summary>
    public const string Untagged = "untagged";

    /// <summary>Validates the ledger for <paramref name="run"/> over <paramref name="prs"/> and scores it.</summary>
    /// <exception cref="InvalidDataException">The ledger is inconsistent; the message lists every problem.</exception>
    public static Score Score(Corpus corpus, Ledger ledger, string run, IReadOnlyList<int> prs,
        IReadOnlyDictionary<int, IReadOnlyList<LocalReport>> reports) {
        var errors = new List<string>();
        var outcomes = EffectiveOutcomes(corpus, ledger, errors);
        ValidatePatterns(corpus, ledger, errors);
        var units = BuildUnits(corpus, ledger, outcomes, errors);

        if (!ledger.Runs.TryGetValue(run, out var runLedger)) {
            errors.Add($"The ledger has no run '{run}'.");
            runLedger = new Dictionary<string, IReadOnlyList<Defect>>();
        }

        var prScores = new List<PrScore>();
        var ctx = new Context(outcomes, units, [], [], errors);
        foreach (var number in prs) {
            var pr = corpus.Pr(number);
            if (!runLedger.TryGetValue(number.ToString(CultureInfo.InvariantCulture), out var defects)) {
                errors.Add($"Run '{run}' has no ledger entry for #{number}.");
                continue;
            }
            if (!reports.TryGetValue(number, out var prReports)) {
                errors.Add($"Run '{run}' has no reports for #{number}.");
                continue;
            }
            prScores.Add(ScorePr(pr, defects, prReports, ctx));
        }
        var hitUnits = ctx.HitUnits;

        if (errors.Count > 0) {
            throw new InvalidDataException(string.Join(Environment.NewLine, errors));
        }

        var scored = units.Values.Distinct().Where(u => prs.Contains(u.Pr) && u.Outcome == Outcomes.Fixed).ToList();
        var patterns = scored
            .GroupBy(u => u.Pattern)
            .OrderBy(g => g.Key, PatternOrder.Instance)
            .Select(g => new PatternScore(g.Key, g.Count(), g.Count(hitUnits.Contains)))
            .ToList();
        var missed = scored
            .Where(u => !hitUnits.Contains(u))
            .Select(u => new MissedUnit(u.Pr, u.Ids, u.Pattern, u.Title))
            .ToList();
        return new Score(run, prScores, patterns, ctx.Extras, missed);
    }

    private sealed record Unit(int Pr, IReadOnlyList<long> Ids, string Outcome, string Pattern, string Title);

    // What scoring one PR reads (outcomes, units) and accumulates (hits, extras, errors).
    private sealed record Context(Dictionary<long, string> Outcomes, Dictionary<long, Unit> Units,
        HashSet<Unit> HitUnits, List<ValidExtra> Extras, List<string> Errors);

    private static Dictionary<long, string> EffectiveOutcomes(Corpus corpus, Ledger ledger, List<string> errors) {
        var outcomes = corpus.Prs.SelectMany(p => p.Findings).ToDictionary(f => f.Id, f => f.Outcome);
        foreach (var (key, judgement) in ledger.Outcomes) {
            if (!long.TryParse(key, CultureInfo.InvariantCulture, out var id) || !outcomes.ContainsKey(id)) {
                errors.Add($"Outcome override for {key}: no such finding.");
            } else if (!Outcomes.IsKnownName(judgement.Outcome)) {
                errors.Add($"Outcome override for {key}: '{judgement.Outcome}' is not an outcome.");
            } else {
                outcomes[id] = judgement.Outcome;
            }
        }
        return outcomes;
    }

    private static void ValidatePatterns(Corpus corpus, Ledger ledger, List<string> errors) {
        var ids = corpus.Prs.SelectMany(p => p.Findings).Select(f => f.Id.ToString(CultureInfo.InvariantCulture)).ToHashSet();
        errors.AddRange(ledger.Patterns.Keys.Where(k => !ids.Contains(k)).Select(k => $"Pattern tag for {k}: no such finding."));
    }

    // Every round-1 finding maps to its unit: its group's, or a unit of its own.
    private static Dictionary<long, Unit> BuildUnits(Corpus corpus, Ledger ledger,
        Dictionary<long, string> outcomes, List<string> errors) {
        var units = new Dictionary<long, Unit>();
        var claimed = new HashSet<long>();
        foreach (var group in ledger.Groups) {
            var label = $"Group #{group.Pr} [{string.Join(',', group.Ids)}]";
            var roundOne = RoundOne(corpus, group.Pr);
            var bad = group.Ids.Where(id => !roundOne.ContainsKey(id)).ToList();
            errors.AddRange(bad.Select(id => $"{label}: finding {id} is not a round-1 finding of this PR."));
            var taken = group.Ids.Where(id => !claimed.Add(id)).ToList();
            errors.AddRange(taken.Select(id => $"{label}: finding {id} is already in another group."));
            if (bad.Count > 0 || taken.Count > 0) {
                continue;
            }
            if (group.Ids.Select(id => outcomes[id]).Distinct().Count() > 1) {
                errors.Add($"{label}: its findings have different outcomes.");
                continue;
            }
            var unit = MakeUnit(group.Pr, group.Ids, roundOne, outcomes, ledger);
            foreach (var id in group.Ids) {
                units[id] = unit;
            }
        }
        foreach (var number in corpus.Prs.Select(p => p.Number)) {
            var roundOne = RoundOne(corpus, number);
            foreach (var id in roundOne.Keys.Where(id => !units.ContainsKey(id))) {
                units[id] = MakeUnit(number, [id], roundOne, outcomes, ledger);
            }
        }
        return units;
    }

    private static Unit MakeUnit(int pr, IReadOnlyList<long> ids, Dictionary<long, Finding> roundOne,
        Dictionary<long, string> outcomes, Ledger ledger) {
        var pattern = ids
            .Select(id => ledger.Patterns.GetValueOrDefault(id.ToString(CultureInfo.InvariantCulture)))
            .FirstOrDefault(p => p is not null) ?? Untagged;
        return new Unit(pr, ids, outcomes[ids[0]], pattern, roundOne[ids[0]].Title);
    }

    private static Dictionary<long, Finding> RoundOne(Corpus corpus, int pr) =>
        corpus.Prs.FirstOrDefault(p => p.Number == pr)?.Findings.Where(f => f.Round == 1).ToDictionary(f => f.Id)
        ?? [];

    private static PrScore ScorePr(CorpusPr pr, IReadOnlyList<Defect> defects, IReadOnlyList<LocalReport> reports, Context ctx) {
        var (outcomes, units, hitUnits, extras, errors) = ctx;
        ValidatePartition(pr.Number, defects, reports.Count, errors);

        var matchedBy = new Dictionary<Unit, int>();
        int noise = 0, excluded = 0, extraCount = 0;
        foreach (var defect in defects) {
            noise += defect.Reports.Count - 1;
            var verdict = CheckVerdict(pr.Number, defect, ctx);
            if (defect.Match is { } id && units.TryGetValue(id, out var unit) && unit.Pr == pr.Number) {
                matchedBy[unit] = matchedBy.GetValueOrDefault(unit) + 1;
                if (verdict == Verdicts.Hit) {
                    hitUnits.Add(unit);
                }
            }
            switch (verdict) {
                case Verdicts.Noise:
                    noise++;
                    break;
                case Verdicts.Excluded:
                    excluded++;
                    break;
                case Verdicts.ValidExtra when defect.Reports.Count > 0 && defect.Reports.Min() < reports.Count:
                    extraCount++;
                    extras.Add(new ValidExtra(pr.Number, reports[defect.Reports.Min()], defect.Why));
                    break;
            }
        }
        errors.AddRange(matchedBy.Where(kv => kv.Value > 1).Select(kv =>
            $"#{pr.Number}: findings {string.Join(", ", kv.Key.Ids)} (one unit) are matched by more than one defect; merge those defects."));

        var prUnits = units.Values.Distinct().Where(u => u.Pr == pr.Number && u.Outcome == Outcomes.Fixed).ToList();
        var roundOne = pr.Findings.Where(f => f.Round == 1).Select(f => outcomes[f.Id]).ToList();
        var crNoise = roundOne.Count(o => o is Outcomes.PushedBack or Outcomes.Stale);
        var crKnown = roundOne.Count(o => o != Outcomes.Unknown);
        return new PrScore(pr.Number, prUnits.Count, prUnits.Count(hitUnits.Contains), reports.Count, noise,
            reports.Count - excluded, crNoise, crKnown, extraCount);
    }

    // Returns the verdict the defect is scored with, recording any disagreement.
    private static string CheckVerdict(int pr, Defect defect, Context ctx) {
        var (outcomes, units, _, _, errors) = ctx;
        var label = $"#{pr} defect [{string.Join(',', defect.Reports)}]";
        if (defect.Match is not { } id) {
            if (defect.Verdict is not (Verdicts.Noise or Verdicts.ValidExtra)) {
                errors.Add($"{label}: an unmatched defect is noise or valid-extra, not {defect.Verdict}.");
            }
            return defect.Verdict;
        }
        if (!units.TryGetValue(id, out var unit) || unit.Pr != pr) {
            errors.Add($"{label}: finding {id} is not a round-1 finding of this PR.");
            return defect.Verdict;
        }
        var expected = Proposer.VerdictFor(outcomes[id]);
        if (defect.Verdict != expected) {
            errors.Add($"{label}: matched finding {id} is {outcomes[id]}, so the verdict is {expected}, not {defect.Verdict}.");
        }
        return expected;
    }

    private static void ValidatePartition(int pr, IReadOnlyList<Defect> defects, int count, List<string> errors) {
        if (defects.Any(d => d.Reports.Count == 0)) {
            errors.Add($"#{pr} defect []: a defect has at least one report.");
        }
        var seen = new HashSet<int>();
        foreach (var index in defects.SelectMany(d => d.Reports)) {
            if (index < 0 || index >= count) {
                errors.Add($"#{pr}: report {index} is out of range ({count} reports).");
            } else if (!seen.Add(index)) {
                errors.Add($"#{pr}: report {index} is in more than one defect.");
            }
        }
        var missing = Enumerable.Range(0, count).Where(i => !seen.Contains(i)).ToList();
        if (missing.Count > 0) {
            errors.Add($"#{pr}: reports {string.Join(", ", missing)} are in no defect.");
        }
    }

    // Numbered patterns in numeric order, then named ones alphabetically.
    private sealed class PatternOrder : IComparer<string> {
        public static readonly PatternOrder Instance = new();

        public int Compare(string? x, string? y) {
            var xn = int.TryParse(x, CultureInfo.InvariantCulture, out var a);
            var yn = int.TryParse(y, CultureInfo.InvariantCulture, out var b);
            return (xn, yn) switch {
                (true, true) => a.CompareTo(b),
                (true, false) => -1,
                (false, true) => 1,
                _ => string.CompareOrdinal(x, y),
            };
        }
    }
}

/// <summary>A run's score.</summary>
public sealed record Score(string Run, IReadOnlyList<PrScore> Prs, IReadOnlyList<PatternScore> Patterns,
    IReadOnlyList<ValidExtra> Extras, IReadOnlyList<MissedUnit> Missed) {
    /// <summary>Hit units over fixed units.</summary>
    public double Recall => Ratio(Prs.Sum(p => p.HitUnits), Prs.Sum(p => p.FixedUnits));

    /// <summary>Noise reports over reports less excluded primaries.</summary>
    public double LocalNoiseRate => Ratio(Prs.Sum(p => p.NoiseReports), Prs.Sum(p => p.NoiseDenominator));

    /// <summary>CodeRabbit's pushed-back and stale findings over those with a known outcome.</summary>
    public double CrNoiseRate => Ratio(Prs.Sum(p => p.CrNoise), Prs.Sum(p => p.CrKnown));

    /// <summary>The score as a markdown report.</summary>
    public string ToMarkdown() {
        var sb = new StringBuilder();
        sb.Append(CultureInfo.InvariantCulture, $"## Score: {Run}\n\n");
        sb.Append(CultureInfo.InvariantCulture, $"- Recall: {Figure(Prs.Sum(p => p.HitUnits), Prs.Sum(p => p.FixedUnits))}\n");
        sb.Append(CultureInfo.InvariantCulture, $"- Local noise: {Figure(Prs.Sum(p => p.NoiseReports), Prs.Sum(p => p.NoiseDenominator))}\n");
        sb.Append(CultureInfo.InvariantCulture, $"- CodeRabbit noise: {Figure(Prs.Sum(p => p.CrNoise), Prs.Sum(p => p.CrKnown))}\n");
        sb.Append(CultureInfo.InvariantCulture, $"- Valid extras: {Extras.Count}\n\n");

        sb.Append("| PR | Recall | Local noise | CodeRabbit noise | Valid extras |\n|---|---|---|---|---|\n");
        foreach (var p in Prs) {
            sb.Append(CultureInfo.InvariantCulture,
                $"| #{p.Pr} | {p.HitUnits}/{p.FixedUnits} | {p.NoiseReports}/{p.NoiseDenominator} | {p.CrNoise}/{p.CrKnown} | {p.Extras} |\n");
        }

        sb.Append("\n| Pattern | Recall |\n|---|---|\n");
        foreach (var p in Patterns) {
            sb.Append(CultureInfo.InvariantCulture, $"| {p.Pattern} | {p.HitUnits}/{p.FixedUnits} |\n");
        }

        sb.Append("\n### Valid extras\n\n");
        foreach (var e in Extras) {
            sb.Append(CultureInfo.InvariantCulture, $"- #{e.Pr} `{e.Report.FileName}:{e.Report.StartLine}`: {e.Why}\n");
        }

        sb.Append("\n### Missed\n\n");
        foreach (var m in Missed) {
            sb.Append(CultureInfo.InvariantCulture, $"- #{m.Pr} [{m.Pattern}] {m.Title} ({string.Join(", ", m.Ids)})\n");
        }
        return sb.ToString();
    }

    private static double Ratio(int n, int d) => d == 0 ? 0 : (double)n / d;

    private static string Figure(int n, int d) =>
        string.Create(CultureInfo.InvariantCulture, $"{n}/{d} ({Ratio(n, d) * 100:0.0}%)");
}

/// <summary>One PR's figures.</summary>
public sealed record PrScore(int Pr, int FixedUnits, int HitUnits, int Reports, int NoiseReports,
    int NoiseDenominator, int CrNoise, int CrKnown, int Extras);

/// <summary>Recall for one catalogue pattern.</summary>
public sealed record PatternScore(string Pattern, int FixedUnits, int HitUnits);

/// <summary>A real defect the run found that CodeRabbit missed.</summary>
public sealed record ValidExtra(int Pr, LocalReport Report, string Why);

/// <summary>A fixed CodeRabbit unit the run did not match.</summary>
public sealed record MissedUnit(int Pr, IReadOnlyList<long> Ids, string Pattern, string Title);
