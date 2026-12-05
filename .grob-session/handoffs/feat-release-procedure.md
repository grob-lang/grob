# Session hand-off — 5 December 2026 (second session)

## Where we are

- Branch: `feat/release-procedure`, PR #300, review complete. Chris merges it after this
  hand-off is pushed.
- Working tree: clean once this hand-off commit is pushed.
- Increment prompt: none. The work came from the previous hand-off and Chris's rulings in chat.
- Phase reached: R-124's skill, tag check and `release.yml` wiring are done and reviewed.
  CodeRabbit's single round (five findings) is fixed in `5529a59` and `c4259e6`. CodeRabbit's
  re-review of `c4259e6` found nothing and all five threads are resolved. `b83df37` recorded
  Chris's ruling on failed runs and drew a second round of two findings, fixed in `5966251`:
  `release.yml` now creates every kind as a draft and publishes it once its assets are up, and
  D-477's failed-run paragraph carries the fix-release gate. The local pre-push review then
  asked for a draft check before any tag is deleted (`d286d54`, `510873f`) and found nothing
  after that.

## Green state

- Tests: Consistency passed with 33 `ReleaseTagTests`, the last pinning the draft-then-publish
  steps. The pre-push gate (full suite and coverage) runs on this push.
- Coverage: no `src/` code on the branch. The new code is `tooling/check-release-tag.ps1`, which
  coverlet does not measure; `ReleaseTagTests` runs it end to end.
- Sonar: gate passed, 0 new issues, 0 hotspots on `c4259e6`.

## Decisions taken this session, all logged in D-477

- **Fix release only from a clean `main`.** `v0.N.1` is cut only while `main` holds nothing but
  fixes since `v0.N.0`; once the next sprint's increment has merged, the fix rides its next beta.
- **Failed runs.** A candidate takes the next `rc`; a beta or fix release is re-tagged on the
  fixed commit; a release stays on a candidate's commit, re-pushed on the same commit when the
  tree needed no change, else through the next candidate; a published tag never moves.
- **Draft, then publish.** The pinned `softprops/action-gh-release` publishes a pre-release as
  soon as it creates it (its `src/github.ts`, `draft = prerelease === true ? input_draft : true`),
  so every kind is now a draft until a `gh release edit --draft=false` step after the upload.
  Not exercised until 9C's beta; a failed run may leave a draft to delete with the tag.
- **The tag check's range** (Claude's call, accepted with the PR): Sprints 9 to 11 and `v1.0`
  alone. A version after v1.0 waits for a decision that names it.

## Error codes and registry state

None allocated. The count is 124.

## Tried and rejected

- **A release branch for a fix release**, cut from the release tag with the fix cherry-picked.
  CI runs only on pull requests into `main`, so the fix would ship with no CI.
- **A candidate for each beta**, **tagging 9A and 9B after the fact** and **enforcing the lesson
  check on a beta**: see D-477's *Why* and the previous hand-off, now in this file's history.
- **Hand-parsing more YAML in `LessonFrontMatter`.** If another corner turns up, offer Chris a
  restricted grammar (unquoted values only) or YamlDotNet in the test project, a new dependency.

## Quarantined or skipped tests

None.

## Why this session stopped

PR #300's review is done; Chris asked for this hand-off before merging.

## Next session, first action

Confirm #300 merged, retire this file (`git rm` on the next branch) and ask Chris for the next
increment. No increment prompt is queued. By D-477, 9C's close is cut as `v0.9.0-beta.3` by the
`cutting-a-release` skill, which closes R-124.

## Open for the maintainer

- **9C organiser acceptance.** `grob-v1-requirements.md` puts the file organiser's acceptance at
  9C, but §1 says it uses `param` (Sprint 10). Raised on #298; still unruled.
- **Merged local branches.** `feat/lesson-check`, `docs/learning-path-release-sweep`,
  `fix/r68-r75-r93-const-fold-and-index`, `docs/coverage-policy-bench-exclusion` and, after the
  merge, `feat/release-procedure` can be deleted.
- **Benchmarks.** The canonical runs for D-467 to D-477 are Chris's.
