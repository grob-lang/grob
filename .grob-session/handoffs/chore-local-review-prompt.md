# Session hand-off — 5 December 2026 (third session)

## Where we are

- Branch: `chore/local-review-prompt`. It adds the increment prompt
  `prompts/sprint-9/local-review-skill.md` and retires `feat-release-procedure.md` (#300 merged
  as `593d727`).
- The local CodeRabbit CLI run before each push is stopped (Chris, 5 December 2026: about $2.50
  a run). The CodeRabbit GitHub review on each PR still runs and is still triaged.
- Phase reached: the prompt is written. Nothing is built.

## Error codes and registry state

None allocated. The count is 124. D-477 is the decisions-log tail, R-125 the register's.

## Next session, first action

Run `prompts/sprint-9/local-review-skill.md`, session A, on Opus at high effort: the replay
harness and its baseline score (PR 1). Retire this file with `git rm` on that branch. Chris
offered a Fable session; the prompt keeps Fable for one named sub-problem only (matching
findings worded differently), per `CLAUDE.md`'s model policy.

## Open for the maintainer

- **9C organiser acceptance.** `grob-v1-requirements.md` puts the file organiser's acceptance at
  9C, but §1 says it uses `param` (Sprint 10). Raised on #298; still unruled.
- **Merged local branches.** `feat/lesson-check`, `docs/learning-path-release-sweep`,
  `fix/r68-r75-r93-const-fold-and-index`, `docs/coverage-policy-bench-exclusion` and
  `feat/release-procedure` can be deleted.
- **Benchmarks.** The canonical runs for D-467 to D-477 are Chris's.
- **R-124** closes when 9C's close is cut as `v0.9.0-beta.3` by the `cutting-a-release` skill.
