namespace Grob.ReviewReplay;

/// <summary>How one replay of one PR was made, written beside its NDJSON.</summary>
/// <param name="Pr">The corpus PR.</param>
/// <param name="Commit">The reviewed commit replayed.</param>
/// <param name="Base">The base the diff was taken against.</param>
/// <param name="Mode"><c>headless</c> for `claude -p`, <c>subagent</c> for an in-session run.</param>
/// <param name="Prompt">The prompt the review ran with.</param>
/// <param name="Model">The model alias.</param>
/// <param name="Effort">The effort level.</param>
/// <param name="Seconds">Wall-clock seconds the run took.</param>
/// <param name="CostUsd">The cost the stream reported, if any.</param>
/// <param name="Source">Where the findings were read from.</param>
/// <param name="Findings">How many findings the run reported.</param>
public sealed record RunMeta(int Pr, string Commit, string Base, string Mode, string Prompt, string Model,
    string Effort, int Seconds, double? CostUsd, string Source, int Findings);
