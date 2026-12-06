---
description: "Tooling · a local review skill that catches what CodeRabbit flags on Grob PRs, measured against CodeRabbit's own past findings. Two PRs: a replay harness with a baseline score, then the `local-review` skill tuned against it and wired into the pre-PR step. Replaces the local CodeRabbit CLI run, stopped on 5 December 2026 for cost. The GitHub CodeRabbit review stays."
allowed-tools: Read, Grep, Glob, Edit, Write, Bash, PowerShell, Agent
model: opus
---

# Tooling · Local review skill, measured against CodeRabbit

## Why

Before each push, the local CodeRabbit CLI (`coderabbit review --deep`) was run so that a PR
would need one GitHub review round, not four. Each run cost about $2.50 in usage, so Chris
stopped it on 5 December 2026. The CodeRabbit GitHub app still reviews every PR on the free
open-source plan, and `review-pr-comments` still triages it.

This increment builds a Claude Code skill, `local-review`, that catches **at least 70% of
what CodeRabbit flags on Grob PRs**. That figure is measured: the skill is scored against
CodeRabbit's findings on past PRs, with the score computed on PRs the skill was not tuned on.
The aim is still one GitHub round. The skill does not replace CodeRabbit on the PR.

## Read first

1. `CLAUDE.md`: *Quality gates* (the CodeRabbit paragraph) and *Model policy*.
2. `.claude/commands/close-session.md`: the pre-PR step, lines 55 to 62.
3. `.coderabbit.yaml`: the path instructions and tone. They say what *not* to flag on the hot
   paths, which keeps the noise down. Reuse them as the skill's "do not flag" list. Do not
   copy them; read the file at run time so there is one source.
4. `.claude/agents/grob-reviewer.md`: the existing review agent. It checks project rules (the
   DAG, TDD evidence, coverage, the error model). CodeRabbit mostly asks something else:
   *is this sentence true* and *was this change carried everywhere it applies*. Decide whether
   `grob-reviewer` becomes one lens of the skill or stays separate, and say why.
5. `.grob-session/cr_mine.py` (gitignored scratch, so it may be missing in a fresh clone):
   the script that mined about 140 CodeRabbit findings from PRs #233 to #262. It is the seed
   for the harness's miner. It parses the severity and title out of each inline comment body.
6. The catalogue of recurring CodeRabbit patterns, inlined below. It came from that mining
   and from later PRs, and it is the skill's starting rubric.
7. Confirm the next free D-number against the live tail. D-477 is the tail as of this prompt.
   Fetch `main` and recheck right before pushing; parallel PRs take numbers.

### The pattern catalogue (starting rubric)

1. **Present versus planned.** A doc states as current what an increment will build, or the
   reverse.
2. **Over-broad claims.** "Every", "never", "guarantees", "superset" where the truth is
   narrower.
3. **A change not carried to its sibling sites.** A fact edited in one place still stands in
   the index row, footer, skills, prompts or `CLAUDE.md`.
4. **A type-checker rule applied on one path, not its siblings.** Grouping `( )`, an explicit
   `return` versus an expression body, index and map-value results, each overload, each
   call path.
5. **Diagnostic tests without exact location or exit code.** Code, line and column, by
   equality.
6. **Cascade through a new path.** An `Error` input that comes back `Unknown` lets a caller
   report the same root cause again. `Assert.DoesNotContain(code)` alone is flagged.
7. **A newly trusted value with an unchecked writer.** Once the checker trusts a slot's type,
   every writer must enforce it. The `--deep` CLI missed both #262 cases.
8. **Compiler tests that pin only ordering.** CodeRabbit wants the whole chunk: instructions,
   constants, per-byte lines, jump targets.
9. **"Renumber D-### to the next free number"** on pre-allocated parallel PRs. This one is
   noise, not a finding; the skill should not raise it.

PR #300 added another kind: **behaviour of a third-party dependency**. CodeRabbit's second
round flagged that the pinned `softprops/action-gh-release` publishes a pre-release before
uploading. That fact lives in the action's source, not in the diff, so a diff-only review
cannot see it. Decide whether the skill reads the source of
a pinned action or package when the diff starts relying on a new behaviour of it.

---

## Session table (D-431 Decision 5)

| Session | Work | Model | Effort |
|---|---|---|---|
| A | Miner, replay harness, scorer, baseline score; PR 1 | Opus | High |
| B | The `local-review` skill, tuning, held-out score, process wiring, decision entry; PR 2 | Opus | High |

Fable is not used. Escalate to it only if one named sub-problem resists Opus: the obvious
candidate is matching a local finding to a CodeRabbit finding when the wording differs.
Start with a crude matcher and a human-judged ledger (below) before reaching for it.

Session-start check: confirm the model and effort match the table, confirm you are on a
branch (never `main`) and confirm PR 1 has merged before session B starts its branch.

---

## Session A: the replay harness (PR 1)

### What session A builds

1. **A miner** that turns CodeRabbit's inline findings on a list of PRs into a committed
   corpus file (JSON). Each record holds:
   - the PR number;
   - the commit CodeRabbit reviewed (the review's `commit_id`) and the base it was reviewed
     against;
   - path, line, severity and category, the title and the body;
   - **its outcome**: *fixed*, *pushed back* (we replied with a refusal and CodeRabbit
     conceded), *stale* or *unknown*. Read our replies in the thread; `review-pr-comments`
     writes "Fixed in", "Pushing back:" and "Already handled". The outcome is judged against
     the reviewed commit, not the reply's wording:
     - *fixed*: the defect was real at the reviewed commit and a later change resolved it.
       Either our reply says so or the session has read the later change and confirmed it
       resolves the defect reported. A finding answered "Already handled" by a later commit
       is *fixed*, not *stale*. A later commit that touches the cited line is not enough on
       its own: it can edit the line and leave the defect;
     - *stale*: the finding was not valid at the reviewed commit, because the code there
       already handled it or the claim never applied;
     - *unknown*: anything not established either way, including a resolution the session
       cannot confirm.

   Only *fixed* findings count towards recall. A local defect matched to a *pushed back* or
   *stale* CodeRabbit finding counts as noise, not as a hit (see the scorer's verdicts).

2. **A replay step** that, for one corpus PR, checks out the reviewed commit in a detached
   worktree **outside the repository working tree** (the scratchpad), runs the review there
   against the recorded base and collects its findings as NDJSON. Remove the worktree after.
   - The review under test must not see the PR's comments: no `gh` access to that PR from
     inside the run. Otherwise it is reading the answers.
   - Prefer a headless run (`claude -p`) so a replay is reproducible. If permissions or
     settings make that impractical, run it in-session through a subagent given only the
     worktree path and the base. Record which was used.

3. **A scorer** that compares a run's findings with the corpus. A human (the session, then
   Chris on review) makes two judgements once and records them in a committed **match
   ledger**, so a re-score is deterministic:
   - **Defects.** The run's reports are grouped by the defect they describe, whatever file or
     line each cites. A group's first report in output order is its primary; every other
     report in the group is a **duplicate**.
   - **One verdict per defect.** Each defect is matched to at most one CodeRabbit finding,
     the one it describes most closely. The scorer proposes candidates where any of the
     defect's reports names the same file at a line within a small window (start with ±5),
     and the human confirms or rejects them. Each defect then has exactly one verdict:
     - *hit*: matched to a *fixed* finding;
     - *noise*: matched to a *pushed back* or *stale* finding, or unmatched and judged noise;
     - *valid extra*: unmatched and judged a real defect CodeRabbit missed;
     - *excluded*: matched to an *unknown* finding.

   A verdict belongs to the defect, never to a single report, so a duplicate is never a hit.
   The scorer reports:
   - **recall**: the number of distinct *fixed* CodeRabbit findings matched by a *hit*
     defect, over the number of *fixed* CodeRabbit findings. **Open, for session A to settle
     before the baseline is scored:** CodeRabbit can post one defect as several findings, for
     example one fact wrong at three sibling sites, and a local defect matches only one of
     them, so it scores at most a third. Decide from the mined data whether CodeRabbit's
     findings are grouped into defects too, and whether a local report must name every site
     to match the group. Record the rule in the ledger and the PR. The 70% and 50% bars rest
     on this unit;
   - **the local noise rate**: the *noise* defects plus every duplicate, over every report the
     run made less the primaries of *excluded* defects. A duplicate counts as noise whatever
     its defect's verdict, since each is one more report to triage;
   - **the valid extras**, listed, since each is something CodeRabbit missed;
   - **CodeRabbit's noise rate** on the same PRs: its *pushed back* plus *stale* findings over
     its findings with a known outcome. *Unknown* findings are left out of both;
   - the figures per PR and per pattern, so a miss shows which lens to strengthen.

The output format is the CodeRabbit CLI's, so the triage steps carry over:
`{"type":"finding","severity":"...","fileName":"...","startLine":N,"comment":"..."}`, one per
line, then a `{"type":"complete",...}` line.

### The split, fixed before any tuning

Pick about 20 PRs that each carry at least three *fixed* CodeRabbit findings, mixing docs-only
PRs with checker, compiler and tooling PRs. Split them **before** writing the skill:

- **about 12 tuning PRs**, which the skill may be shaped against;
- **about 8 held-out PRs**, scored once at the end of session B, after tuning stops.

Hold out the most recent PRs, so the score reflects how the project works now. Commit the
split to the corpus. The catalogue above was mined from some of these PRs (#233 to #262,
then #288 for pattern 8, #291 and #292 for pattern 9 and #300 for the dependency case); note
which. **A PR that contributed to the catalogue never goes
in the held-out set**, since session B shapes the skill with that catalogue. If too few other
PRs qualify, hold out fewer and state the smaller count as a limitation of the score; do not
make up the number with catalogue PRs.

### The baseline

Score one plain review on the **tuning** set: the built-in `/code-review` at `high`, given
only the worktree and the base. This is the figure the skill has to beat. If the plain review
already reaches 70%, report that and stop for Chris: the skill may not be worth building.

### Tests

The miner's parsing and the scorer's matching are code, so they follow `tdd-cycle`: fixtures
first, red, then green. Route the tests by kind (§3.5). The scripts go under `tooling/`
(for example `tooling/review-replay/`), matching the language of the tooling already there
(PowerShell or a small C# tool), not new scratch Python. If you keep Python, say why in the PR.

### Stop conditions for session A

- The CodeRabbit comment format has changed across the chosen PRs and the miner cannot parse
  the severity: report how many records lack it and continue only with Chris's agreement.
- Fewer than 15 PRs qualify: report the count and propose a smaller split.
- A replay run's usage is out of proportion (more than about 15 minutes, or a cost you
  cannot see): stop, report the figure and ask before running the rest.

---

## Session B: the skill (PR 2)

### What session B builds

`.claude/skills/local-review/SKILL.md`, invoked before the first push of a branch, which:

1. Fetches `origin/main` and takes the diff `origin/main...HEAD` and its list of changed
   files. A stale local `main` would pull in changes already merged, as `close-session`
   notes. A given base overrides the default, which the replay step uses.
2. Runs **lenses in parallel subagents**, each given the diff, the relevant part of the rubric
   and the `.coderabbit.yaml` "do not flag" list. A starting set, to be reshaped by the
   scores:
   - **prose truth**: patterns 1 and 2, and every `D-###`, `R-###` and `§` the diff cites,
     grepped to confirm it says what the diff claims;
   - **sibling sites**: pattern 3; for each changed fact, grep the corpus for the old wording
     and every other place stating it;
   - **checker and compiler paths**: patterns 4, 6 and 7;
   - **tests**: patterns 5 and 8 and the `tests/CLAUDE.md` rules;
   - **correctness**: code, scripts and workflow YAML read for real bugs, including what a
     pinned action or package does when the diff relies on it.
3. Runs a **verification pass**: each finding is re-checked against the tree by a separate
   agent, which must cite `file:line` and the evidence, or the finding is dropped. The same
   pass merges duplicates: parallel lenses can report one defect several times, and the
   scorer counts every report after a defect's first as noise. The noise bar below is CodeRabbit's
   own rate, so this pass is what keeps the skill under it.
4. Writes the NDJSON to `.grob-session/local-review/<head-sha>.ndjson` and prints a short
   summary. It posts nothing to GitHub.

Choose each lens's model by measurement: Sonnet where it scores the same as Opus, Opus where
it does not. Record the per-run time and, where visible, usage in the PR.

### Tuning and the held-out score

Tune on the tuning set only. When tuning stops, score the held-out set **once** and report it
as it comes out. The bar:

- **recall of at least 70%** on the held-out set's *fixed* findings;
- **a local noise rate at or below CodeRabbit's noise rate** on the same PRs, both as the
  scorer defines them;
- **better than the baseline** on the tuning set.

If held-out recall comes in below 50% after tuning, stop and report rather than keep tuning.
More tuning against the same PRs only overfits. If it lands between 50% and 70%, report the
misses by pattern and let Chris decide whether to ship it.

### Process wiring

- `CLAUDE.md`, *Quality gates*: `local-review` is the pre-PR review; CodeRabbit reviews on the
  PR. Keep the paragraph's other content.
- `.claude/commands/close-session.md`, lines 55 to 62: the same change.
- A decisions-log entry through `logging-a-decision`, recording the change of pre-PR step,
  the 70% bar and how it was measured, with the held-out figures. Three-location lockstep.
- Any other site that describes the CLI run as the pre-PR step: grep for it (pattern 3 applies
  to this PR too).

---

## Out of scope

- Posting findings to GitHub, or any CI job. The skill runs locally, before the push.
- Replacing the CodeRabbit GitHub review, or changing `.coderabbit.yaml`.
- **Installing linters.** CodeRabbit's default tool set includes linters such as actionlint,
  shellcheck and markdownlint, and none of those three is installed on Chris's machine. If the scores show those misses matter, propose installing
  them; do not install anything without approval.
- Running the CodeRabbit CLI, which is stopped.

## Deliverables

- **PR 1:** the miner, the replay step, the scorer and their tests; the committed corpus,
  split and match ledger; the baseline score in the PR description.
- **PR 2:** the skill; the tuning and held-out scores per PR and per pattern; the process
  wiring; the decision entry.
- Each PR stays under 100 changed files and carries a conventional-commits title, the change
  groups with their SHAs and the test results (`close-session`).
