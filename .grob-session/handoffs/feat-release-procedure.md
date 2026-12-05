# Session hand-off — 5 December 2026

## Where we are

- Branch: `feat/release-procedure`, HEAD `4562492` before this hand-off commit
- Working tree: clean
- Commits on this branch: 3 before the hand-off (`git log --oneline main..HEAD`), all R-124 / D-477
- Increment prompt: none. The work came from the hand-off below and Chris's rulings in chat.
- Picked up from: `.grob-session/handoffs/chore-handoff-after-d472.md`, retired in this commit
- Phase reached: R-124's skill, tag check and `release.yml` wiring are committed and rebased onto
  `main` at `7c17978` (#299 merged). The pull request is opened with this push; its review pass
  has not run.

Merged this session: #295 (coverage-policy `bench/**`), #296 (D-473: R-68, R-75, R-93), #298
(D-475: lessons in a release sweep) and #299 (D-476: the lesson check, R-122 closed).

## Green state

- Tests: not run on this rebase. Last observed: all 7,883 passed on `feat/lesson-check` at
  `3af5134`, which merged as #299. On this branch before the final rebase, Consistency (128
  tests, 22 of them `ReleaseTagTests`) and Integration (1,322) passed. The pre-push gate runs the
  suite on this push.
- Coverage: the lesson-check gate code measured lines 100% (132/132) and branches 95%, with
  `IncludeTestAssembly=true`, at `5536f7b`. The R-124 code is a PowerShell script, which
  coverlet does not measure; `ReleaseTagTests` exercises it end to end.
- Pre-push gate: runs on this push.

## Decisions taken, not yet logged

None. D-477 is written on this branch (full entry, index row, footer and the D-475 supersession
both ways) and holds every ruling Chris gave:

- A beta at each planned increment's close; small fixes ride the next beta.
- The QA cold-read and the lesson sweep run at sprint close, then `rc.1` and one more `rc` for
  each round of learner-pass edits, then `v0.N.0` on the last candidate's commit.
- A fix after the release is `v0.N.1`.
- Sprint 9 joins at 9C as `v0.9.0-beta.3`, with no tags after the fact for 9A and 9B.
- 9D is `beta.4`.
- The first sweep is at Sprint 9's close.

One part is Claude's reading, not a ruling, and is flagged in the PR: a beta or release that
fails before publishing has its tag deleted and re-pushed on the fixed commit, while a failed
candidate takes the next `rc` number.

## Error codes and registry state

None allocated. D-473 added E0018 and E0207 and merged in #296; the count is 124.

## Tried and rejected

- **A candidate for each beta.** Any tag built on a beta sorts above it under semver
  (`beta.1.rc.1` is higher than `beta.1`), and MinVer stamps a binary from the highest tag on its
  commit. Chris's model gives betas no candidates.
- **Tagging 9A and 9B after the fact.** A tag runs its commit's own `release.yml`, which has no
  tag check and no pre-release flag, so it would publish a full release of old code.
- **Enforcing the lesson check on a beta.** A beta carries no sweep, so enforcing would hold an
  increment for a lesson (D-475). The tag check now outputs `lesson_check=report` for a beta.
- **A closed-list exception for the final-project placeholder** (D-476). It is unneeded: its
  blocks use `param` alone until `fs` lands at 9C.
- **Hand-parsing ever more YAML in `LessonFrontMatter`.** CodeRabbit took five rounds on #299
  (quotes, comments, list commas, unclosed quotes, `''` and `\"` escapes). If another corner
  turns up, stop and offer Chris either a restricted grammar (unquoted values only, anything else
  reported) or YamlDotNet in the test project, which would be a new dependency.

## Quarantined or skipped tests

None.

## Why this session stopped

Chris asked for a hand-off to clear the session after #299 merged.

## Next session, first action

Read the R-124 pull request's first CodeRabbit and Sonar results and run `review-pr-comments`
on it.

## Open for the maintainer

- **9C organiser acceptance.** `grob-v1-requirements.md` puts the file organiser's acceptance at
  9C, but §1 says it exercises `param` (Sprint 10). Raised on #298; still unruled.
- **Failed beta or release.** Claude's reading of the tag rule, above, awaits Chris's ruling.
- **9C's close.** Chris tags `v0.9.0-beta.3` by the `cutting-a-release` skill; that closes R-124.
- **Merged local branches.** `feat/lesson-check`, `docs/learning-path-release-sweep`,
  `fix/r68-r75-r93-const-fold-and-index` and `docs/coverage-policy-bench-exclusion` can be
  deleted.
- **Benchmarks.** The canonical runs for D-467 to D-477 are Chris's.
