# Session hand-off — 4 December 2026

## Where we are

- Branch: `chore/handoff-after-d472`, cut from `main` at `df2fc23` (#293 merged); it carries only this file
- Working tree: clean apart from this hand-off
- Commits on this branch: 1 (this hand-off)
- Increment prompt: none. Chris directed the work from the crash-oracle rows in the Deferred Work Register (`docs/design/grob-open-questions.md`)
- Picked up from: `.grob-session/handoffs/chore-handoff-after-d466.md`, retired in this commit
- Phase reached: complete. Six PRs merged as D-467 to D-472:
  - #288, R-81 (D-467)
  - #289, R-92 (D-468)
  - #292, R-84 and R-104 (D-469)
  - #290, R-66 (D-470)
  - #291, R-67 (D-471)
  - #293, R-114 (D-472)

  Every branch is deleted locally and on the remote, and every `wt-*` worktree is removed

## Green state

- Tests: the full `dotnet test Grob.slnx` passed on #293's branch before its rebase (7,555 tests). After each rebase, the pre-push gate's full run passed and `Grob.Consistency.Tests` passed (105). Not run on `main` at `df2fc23`
- Coverage: new code on #293 was 31/31 lines and 15/16 branches (93.8%), measured as diff ∩ cobertura with `.grob-session/newcov.py`. The partial branch is coverlet's count for the `foreach` over `Where` in `EmitExitCopies`. Each parallel PR reported 100% new-code coverage from its implementer's cobertura run
- CI: every check passed on each PR's final head. Trivy failed once on #292 from a rate-limited database mirror (HTTP 429), and a rerun passed
- Pre-push gate: passed on every push

## Decisions taken, not yet logged

None. Chris's rulings are in the entries:

- D-468: Decision 2 accepts an `exit` argument of unknown type, and Decision 3 refuses `int?`.
- D-469: E0204 covers every built-in property.
- D-470: reverses D-400 and D-403 in part.
- D-471: closes R-67 for function-typed receivers, with the residue moved to R-82.
- D-472: records the exit-range mechanism Chris approved over jump stubs.

## Error codes and registry state

None allocated. The count is unchanged at 122. E0204's description in `grob-error-codes.md` was widened by D-469 to cover built-in properties.

## Tried and rejected

- **Emitting each early exit's `finally` copy outside its region with jump stubs (R-114).** This needs a stub chain per exit and carries the parked return value and the loop's live locals across each stub. D-472 records each `try`'s exit stretch on `TryRegion.ExitRanges` instead.
- **Renumbering D-469 to D-471 to close the gap after D-466, at CodeRabbit's request.** Those numbers were pre-assigned to parallel PRs, so renumbering would collide. CodeRabbit withdrew the finding once told.
- **Resolving a rebase's decisions-log conflict block by block when git pairs similar lines across two entries (#291).** The hunks interleave, so this scrambles the entries. Instead, rebuild the log and register as `main`'s version plus the branch's final record (`.grob-session/rebuild_r67_docs.py`, `rebuild_r114_docs.py`), take `main`'s docs for the later doc-only commits, and check that the record matches the branch's final version.

## Quarantined or skipped tests

None.

## Why this session stopped

The run is complete: all six PRs merged and the tree is clean, so Chris asked for the hand-off.

## Next session, first action

Ask Chris what to take on next. The crash-oracle rows still open are listed below.

## Open for the maintainer

- **Crash-oracle rows that need a ruling before work starts:**
  - R-76: what an unresolvable member on a value of unknown type does at run time.
  - R-85: whether one-byte operands widen, or more than 255 names gets a diagnostic.
  - R-90: out-of-memory as a registered error, and how one operation's size is bounded.
  - R-94: throwing a nullable error value.
- **Rows that need an error-code judgement first:** R-68 (constant division by zero or overflow), R-75 (an index on a type with no index) and R-93 (an array index of a type other than `int`). Check the existing codes before allocating (`allocating-an-error-code`).
- **Residue this run moved into other rows' done-when:**
  - R-82 now covers a member on a declared `fn` used as a value (`h := g` then `h.frobnicate(1)`, `addOne.length`).
  - R-63 now covers `["a"].each(x => exit(x))`.
  - R-76 now covers a built-in property assigned through a receiver of unknown type.
- **The `docs` change tier has still not run in CI.** Carried from the previous hand-off: every PR this session was `full` tier. On the first PR that changes only a design document, the wiki, an error example or `README.md`, check the evidence in the run as that hand-off described:
  - `Change tier: docs` in the classify job;
  - Build and Test ran on both legs;
  - the format check, SBOM and Sonar were skipped.
- **Carried from the previous hand-off:** the workflow's `**/bench/**` coverage exclusion has no entry in `docs/dev/coverage-policy.md`'s *Excluded files* section, which gives each other exclusion a heading and a reason. It appears only inside the workflow command that the *Implementation* section quotes. Benchmarks were not run for D-467 to D-472. The VM changes are an `IsNil` test on `SetProperty` (D-469) and a skip on the throw path (D-472); the canonical benchmark job is Chris's.
- **Parallel-run tooling, kept as gitignored scratch in the main checkout:**
  - `.grob-session/parallel-brief.md` (the implementers' brief);
  - `resolve_stack.py` and `resolve_rows.py` (rebase conflict resolvers);
  - `ci_status.py` (check runs through REST, when GraphQL `gh` calls 401);
  - `newcov.py` (new-code coverage).
