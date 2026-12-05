# Change tiers

A pull request into `main` runs only the CI work its changed files need (D-466). The
`classify` job names one of three tiers from `tooling/change-tiers.json`, and the pre-push
coverage gate does the same for the range being pushed.

| Tier | Changed files | What runs |
|---|---|---|
| `full` | Anything not listed below: code, tests, tooling, workflows, new paths | Everything |
| `docs` | Documents a test or tool reads: `docs/design/*.md`, `docs/wiki/**`, `docs/errors/**`, `docs/learn/**`, `README.md` | Build and every test; the format check, the SBOM and Sonar are skipped |
| `inert` | Prose nothing reads: `docs/dev/`, `docs/prompts/`, `prompts/`, hand-offs, `.claude/`, `CLAUDE.md`, `AGENTS.md` and the like | Neither the build nor the tests; the pre-push coverage gate is skipped too |

A pull request takes the highest tier among its files. Secret scanning, Trivy, the NuGet
audit and CodeRabbit run for every tier. In CI a push to `main` is always `full`; the
pre-push gate classifies any push by what it changes.

## Checking a change by hand

```powershell
git diff --no-renames --name-only main... | pwsh -NoProfile -File tooling/classify-changes.ps1
git diff --no-renames --name-only main... | pwsh -NoProfile -File tooling/classify-changes.ps1 -PerFile
```

`-PerFile` prints each path's own tier, which shows which file made a change `full`.
Always pass `--no-renames`: with rename detection on, git lists only a renamed file's new
path, so code moved into an inert folder would read as inert. CI and the pre-push gate both
pass it, and list paths with `-z`, since git quotes a path holding a non-ASCII character, a
quote, a tab or a backslash. The pre-push gate classifies the whole branch, from its merge
base with `origin/main`, not the range pre-commit hands it.

## Placing a new path

A new folder under `docs/` fails `ChangeTierTests` until it is placed, since every tracked
file there must belong to a tier. Anywhere else, a new path is `full` until listed.

- Put a path in `docs` if any test, tool or build step reads it. Search `tests/` and
  `tooling/` for its folder and file names first: the public-samples gate, the lesson check,
  the error-examples harness, DriftCheck and the crash oracle's seed corpus all read documents.
- Put a path in `inert` only if nothing reads it. `ChangeTierTests` fails the build if an
  `inert` pattern matches code, a workflow, a design document, the wiki, the error examples,
  the lessons or `README.md`.
- When unsure, leave it out. An unlisted path runs in full, which costs a few minutes and
  never lets a broken change through.

## Why the required checks still run

`Build & Test` and `Format Check` are required checks. A matrix job skipped by a job-level
`if` never reports under its legs' names, so the pull request would wait for them forever.
Those jobs therefore always start and skip their steps, passing in seconds. A failed
`classify` job leaves the tier empty, and every gate treats an empty tier as `full`.
