# Session hand-off — 4 December 2026

## Where we are

- Branch: `chore/handoff-after-d464`, cut from `main` at `b2a45b0` (#283 merged); it carries only this file
- Working tree: clean apart from this hand-off
- Commits on this branch: 1 (this hand-off)
- Increment prompt: none. The work was a maintainer-directed run of crash-oracle and type-checker fixes, not a numbered increment
- Picked up from: none
- Phase reached: the run is complete. Eight stacked PRs merged, #275 to #281 and #283, recorded as D-457 to D-464. Every run branch is deleted locally and on the remote, and no worktree is left

## Green state

- Tests: not run on `main` at `b2a45b0`. Last observed: the full `dotnet test Grob.slnx` passed on the #283 branch at `a0e94dd` (7,424 tests). CI passed on `0887c35`, #283's code head before its docs-only closing commit
- Coverage: Sonar on #283 at `0887c35`, 96.0% on new code with 0 new issues. Sonar on #281 at `47569f9`, 97.1%
- Pre-push gate: passed on every push this session, the last being `ff5ec0c`

## Decisions taken, not yet logged

None. Every design ruling is in D-457 to D-464 or in a register row. Chris's process rulings for stacked runs are in Claude's memory file `stacked-r80-r91-r69-r58.md`, not the decisions log:

- Retarget the child PR before the parent's branch is deleted.
- Stop and ask on a surprise.
- Provenance leaks go to R-108.
- A push-back thread Chris has ruled on may be resolved without CodeRabbit's agreement.

## Error codes and registry state

None allocated. The count is unchanged at 122.

## Tried and rejected

- **Probing function-shape defects with `fn` declarations.** `fn g(...)` used as a value is typed `unknown` (R-82), so the program fails at run time for R-82's reason and hides the defect under test. Probe with function-typed bindings, `g: fn(int): int := (n) => n + 1`.
- **An inner array of `unknown` elements claiming its sibling's shape**, so that `[[g], [u]]` would be refused at a float call. Chris rejected it: `[u]` publishes no shape, and those programs are recorded on R-63.
- **Patching each provenance leak as review found it.** Chris stopped this and filed the routes as R-108, owned by R-96.
- **Restacking a child PR while its parent is still in review.** The first #283 restack was thrown away when #281's second round rewrote the same code. Restack once the parent's review settles.

## Quarantined or skipped tests

None.

## Why this session stopped

The run finished and Chris is clearing the session.

## Next session, first action

Ask Chris what to take on next, now that D-457 to D-464 are merged. The open rows this run filed or extended are listed below.

## Open for the maintainer

- **Open register rows from this run** (`docs/design/grob-open-questions.md`): R-102 to R-112, with R-108 owned by R-96. R-63, R-89 and R-96 were extended. The R-96 question is still open: whether an array's element type follows the value rules or stays invariant once lambdas supply it (D-461 Decision 2 against D-351). Chris said it is decided with R-96.
- **Unverified review findings, not filed.** These are in local scratch files only, gitignored and on this machine alone: `.grob-session/r98/cr-fix-findings.txt` and `.grob-session/r98r2/cr-findings.txt`. They hold local CodeRabbit findings on #281 that fell outside the rounds Chris triaged. Also unverified: a function taking `map<string, string>[]` may be accepted where `map<string, int>[]` is expected.
- **Benchmarks** were not run for D-460 to D-464. Each adds only compile-time work. The canonical benchmark job is Chris's.
