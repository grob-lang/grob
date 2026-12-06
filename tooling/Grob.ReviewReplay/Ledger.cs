namespace Grob.ReviewReplay;

/// <summary>
/// The human judgements a score rests on, made once and committed so a re-score is
/// deterministic: outcome overrides, CodeRabbit findings grouped into one defect, a
/// pattern tag per finding and, per run, the local reports grouped into defects with
/// one verdict each.
/// </summary>
/// <param name="About">What the ledger holds and who judged it.</param>
/// <param name="RecallUnit">The rule for what one unit of recall is.</param>
/// <param name="Outcomes">Judged outcomes, keyed by finding id, overriding the miner's proposal.</param>
/// <param name="Groups">CodeRabbit findings that report one defect, counted as one unit.</param>
/// <param name="Patterns">The catalogue pattern each finding falls under, keyed by finding id.</param>
/// <param name="Runs">Per run name, per PR number: the run's reports grouped into defects.</param>
public sealed record Ledger(
    string About,
    string RecallUnit,
    IReadOnlyDictionary<string, OutcomeJudgement> Outcomes,
    IReadOnlyList<CrGroup> Groups,
    IReadOnlyDictionary<string, string> Patterns,
    IReadOnlyDictionary<string, IReadOnlyDictionary<string, IReadOnlyList<Defect>>> Runs);

/// <summary>A judged outcome and the evidence for it.</summary>
public sealed record OutcomeJudgement(string Outcome, string Why);

/// <summary>Round-1 CodeRabbit findings on one PR that describe a single defect.</summary>
public sealed record CrGroup(int Pr, IReadOnlyList<long> Ids, string Why);

/// <summary>
/// One defect a run reported: the indices of its reports in output order (the lowest is
/// the primary, every other is a duplicate), the CodeRabbit finding it matches, if any,
/// and its verdict.
/// </summary>
public sealed record Defect(IReadOnlyList<int> Reports, long? Match, string Verdict, string Why);

/// <summary>The four verdicts a defect can have.</summary>
public static class Verdicts {
    /// <summary>Matched to a fixed finding.</summary>
    public const string Hit = "hit";
    /// <summary>Matched to a pushed-back or stale finding, or unmatched and not a real defect.</summary>
    public const string Noise = "noise";
    /// <summary>Unmatched and a real defect CodeRabbit missed.</summary>
    public const string ValidExtra = "valid-extra";
    /// <summary>Matched to a finding of unknown outcome.</summary>
    public const string Excluded = "excluded";
}
