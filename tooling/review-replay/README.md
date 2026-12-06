# Review replay

Measures a local review against what CodeRabbit flagged on past Grob PRs. It is the harness
for the `local-review` skill (`prompts/sprint-9/local-review-skill.md`): a review is replayed
over the commits CodeRabbit reviewed, its findings are matched to CodeRabbit's and the match
is scored. The code is `tooling/Grob.ReviewReplay`, tested by `tooling/Grob.ReviewReplay.Tests`.

## Files

| File | What it holds | Written by |
|---|---|---|
| `split.json` | The 20 PRs, split into 12 tuning and 8 held out before any tuning, and the PRs the pattern catalogue came from | Hand, once |
| `corpus.json` | Every CodeRabbit inline finding on those PRs, with its round, location, severity, title, prose and proposed outcome; each PR's reviewed commit, base and file list | `fetch.ps1` (do not hand-edit) |
| `ledger.json` | The human judgements: outcome overrides, CodeRabbit groups, a pattern tag per finding and, per run, the run's reports grouped into defects with one verdict each | Hand, through review |
| `runs/<run>/<pr>.ndjson` | One run's findings on one PR, in the CodeRabbit CLI's NDJSON shape | `replay.ps1` |
| `runs/<run>/<pr>.meta.json` | How that replay was made: commit, base, mode, prompt, model, effort, seconds, cost | `replay.ps1` |
| `runs/<run>/score.md` | The run's score on the tuning set | `score` |

## Procedure

1. `pwsh tooling/review-replay/fetch.ps1` fetches the PRs' review comments and reviews with `gh`
   and mines `corpus.json`. Each PR's reviewed commit is the commit of CodeRabbit's first review
   that left inline findings. Its base is that review's own "between X and Y" line, so a PR
   that was stacked or rebased still gets the base CodeRabbit used.
2. `./tooling/review-replay/replay.ps1 -Pr 229,233 -Run <name> [-Prompt '/code-review high']`
   replays a review. Call it from PowerShell, not `pwsh -File`, so the PR list binds as an array.
   A score covers a whole set, so replay every PR in it (the twelve tuning PRs for `--set
   tuning`). A run name is never reused: `convert` refuses to overwrite a run's files, because
   the ledger's verdicts index its reports by position. A new replay takes a new run name and
   fresh judgements.
3. `dotnet run --project tooling/Grob.ReviewReplay -- propose --corpus … --run-dir … --pr N`
   prints each report with the CodeRabbit findings in the same file within ±5 lines, then every
   round-1 finding on the PR. `--skeleton` prints a ledger entry to fill in.
4. Judge the entry and add it to `ledger.json` under `runs.<name>.<pr>`.
5. `dotnet run --project tooling/Grob.ReviewReplay -- score --corpus … --ledger … --run <name>
   --run-dir … --set tuning` prints the score; `--out` also writes it. It fails, listing what is
   missing, unless every PR in the set has a report file and a ledger entry.

## Isolation

A replay does not use a worktree. A worktree shares the repository's object database, so a
review could run `git log origin/main` and read the PR's merged fixes. `replay.ps1` builds a
fresh repository in the system temp directory instead. The base tree is its only commit, and
the reviewed tree is laid over it and staged, so `git diff HEAD` is the PR's diff and there is
no later history to read. Before the review runs, the staged file list must equal the files
CodeRabbit's review processed, or the replay stops.

The review runs headless: `claude -p` with `--permission-mode dontAsk`, `gh`, `curl`, web
access and MCP servers denied, and project settings only. The path is outside the project, so
no per-project memory loads. A run that exits non-zero, or whose result is not a success, is
never converted. The repository is removed afterwards.

## Scoring rules

- **Rounds.** A PR is replayed once, at the commit of CodeRabbit's first review. Only round-1
  findings count. Later rounds review later commits, often a fix's own fallout, and stay in the
  corpus for reference. A local report that matches a later-round finding is a valid extra:
  record it with `"match": null`, the verdict `valid-extra` and the later-round finding's id in
  `why`, since the scorer accepts only round-1 ids as matches.
- **Outcomes.** The miner proposes an outcome from the leading sentence of our first reply that
  carries a marker, since the explanation after it can quote other markers. "Fixed in" or a
  leading "Fixed" is *fixed*, "Pushing back" or "Not fixed here" is *pushed back*, and "Partly
  fixed", "Not fixed", "Held for", "Raised with" and "Already handled" are *unknown* until judged. A
  finding with no reply is *unknown*, even if CodeRabbit marked it addressed. A finding whose
  reply confirms the defect but defers the fix is judged *unknown*, not *pushed back*.
- **Unit of recall.** `ledger.json` `recallUnit` states it: one CodeRabbit defect, a finding or a
  group of findings that report the same defect at several sites. A local defect naming any one
  site hits the group. In the tuning set CodeRabbit split a defect three times (six of 79
  findings), so the rule moves recall little.
- **Verdicts.** A run's reports are grouped into defects; the first report in output order is
  the primary and every other is a duplicate. A defect matched to a *fixed* finding is a *hit*,
  to a *pushed-back* or *stale* finding *noise*, to an *unknown* finding *excluded*. An unmatched
  defect is *noise* or a *valid extra*. Two defects matching one unit is a ledger error.
- **Rates.** Recall is hit units over fixed units. Local noise is noise defects plus every
  duplicate, over all reports less the primaries of excluded defects. CodeRabbit's noise is its
  pushed-back and stale round-1 findings over those with a known outcome.

## Baseline

`runs/baseline-code-review-high/` is the built-in `/code-review high`, run headless on the
twelve tuning PRs on 6 December 2026: recall 19/68 (27.9%), local noise 37/119 (31.1%) against
CodeRabbit's 3/74 (4.1%), 63 valid extras, 55 minutes and $20.45 in all (`score.md` has the
detail). Every run reported at most ten findings: `/code-review` caps its list by default
(`--max-findings`), which bounds its recall on a PR with many findings.

## Held-out discipline

`corpus.json` carries the held-out PRs' findings, because the final score needs them. A
session tuning the skill does not read those records, and their outcomes and pattern tags are
judged only after tuning stops.
