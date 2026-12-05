---
name: cutting-a-release
description: The procedure for cutting a Grob release at the close of a sprint section or a whole sprint — the version scheme (a beta for each section, candidates and then the full number for a complete sprint), the release sweep of the lessons (D-475), the tag and what release.yml does with it. Use when a sprint section or a sprint closes, or when asked to cut, tag or prepare a release, a beta or a candidate.
---

# Cutting a Release

A release is cut at every close: a beta at the close of each sprint section, and the full
number at the close of a complete sprint (D-477). Before each one, a sweep writes and
fixes the lessons under `docs/learn/` and Chris works them through against the binary
as their first learner (D-475). The version comes from the git tag through MinVer
(D-329); `release.yml` builds, checks and publishes whatever `v*` tag is pushed.

**Who does what.** Claude runs the report, writes the sweep pull requests and prepares
the tag command. Chris merges, and Chris pushes every tag: a pushed tag publishes
binaries to the world, so it is never Claude's to push.

## The version scheme

| Close | Tag | Published as |
|---|---|---|
| A sprint section: 10A, 10B, … | `v0.10.0-beta.1`, `v0.10.0-beta.2`, …, numbered by the section's letter | A GitHub pre-release |
| A complete sprint's candidate | `v0.10.0-rc.1`, `v0.10.0-rc.2`, … | A GitHub pre-release |
| A complete sprint | `v0.10.0` | A release |

- **Only a complete sprint takes a full number.** The last section's close is the
  sprint's close: it cuts candidates and then `v0.N.0`, not a beta.
- **Sprint N is `v0.N.0`**, and Sprint 12 is `v1.0.0` (D-329).
- **Sprint 9 starts late.** 9A and 9B closed without a release, so 9C is
  `v0.9.0-beta.1`, and 9D, which completes the sprint, is `v0.9.0`.
- **A beta is its own candidate.** It is already a pre-release, so it needs no
  candidate in front of it, and a candidate tag after it would sort above it: semver
  puts `v0.9.0-beta.1.rc.1` above `v0.9.0-beta.1`, and MinVer stamps a binary from the
  highest tag on its commit. Betas sort below candidates, and candidates below the
  release, so every tag in a sprint stamps the right version.
- `tooling/check-release-tag.ps1` holds the scheme. `release.yml` runs it before it
  publishes and takes the pre-release flag from it; any other tag fails there, and
  nothing is published.

## Before you start

1. The close's increments are merged, `main` is green, and the QA cold-read for the
   close has run or runs beside the sweep.
2. Pick the tag from the table and check it is free:
   `git fetch --tags && git tag --list 'v0.10.*'` and `gh release list --limit 10`.
3. Check the tag against the scheme:
   `pwsh -NoProfile -File tooling/check-release-tag.ps1 -Tag v0.10.0-beta.1`.

## 1. Report

Run the lesson check over `main` in enforce mode, the mode `release.yml` uses:

```bash
GROB_LESSON_CHECK=enforce dotnet test tests/Grob.Integration.Tests --configuration Release \
  --filter "FullyQualifiedName=Grob.Integration.Tests.PublicSamples.LessonCheckLiveTests.LessonCheck_OverTheLiveTree"
```

The failure message lists every finding: lesson code that no longer runs, and the
placeholders whose feature has landed. Also read the open rows R-115 to R-125 in
`grob-open-questions.md`: each is owned by the sweep after a named feature lands, and a
row whose feature landed in this close is due now, whether or not the check says so
(the tooling lesson has no block to fail).

## 2. Write and fix

Write the lessons that are due and fix the code that broke, the agent track with them,
in one sweep pull request or a few, on a branch such as `docs/learn-sweep-v0.10.0-beta.1`.

- Lessons follow `grob-learning-path.md`: the template in §8, the rules in §3. Grob
  source follows `writing-grob-source`; prose follows `house-style`.
- A written lesson loses `status: placeholder`, `waits-for` and `needs`, and carries no
  excused and no `blocked-by` block.
- Each lesson that completes a register row closes it, through `logging-a-decision`.
- The changes are in the `docs` tier, so CI runs the lesson check in report mode.
  Run it in enforce mode locally before handing the pull request over: it must find
  nothing.

## 3. The candidate

**A complete sprint.** Once the sweep has merged, Chris tags `main`'s head:

```bash
git fetch origin && git tag -a v0.10.0-rc.1 origin/main -m "Grob 0.10.0, candidate 1" && git push origin v0.10.0-rc.1
```

`release.yml` then runs the lesson check in enforce mode, builds both platforms, checks
the tag, attests the provenance and publishes a GitHub pre-release with generated notes.

**A sprint section.** The beta is the candidate and the release at once: Chris tags
`v0.10.0-beta.N` the same way, `release.yml` publishes it as a pre-release, and the
procedure ends after step 4.

## 4. The learner pass

Chris works the new and changed lessons through against the pre-release binary. A lesson
that does not carry him through an exercise is edited, in a pull request to `main`;
readers see `main`, so the edit reaches them at once, and the next tag carries it.

A bug in the code, not the lesson, is fixed on `main` like any other. For a complete
sprint, cut the next candidate, `rc.2`, and repeat the pass on what changed. For a beta,
the fix ships in the next tag.

## 5. The release (a complete sprint)

Run the report again on `main`'s head; it must find nothing. Chris tags that commit
`v0.10.0` and pushes it; `release.yml` publishes the release, which GitHub marks as the
latest.

## When a run fails

`release.yml` publishes nothing when the lesson check, the build or the tag check fails,
but the tag is already pushed.

- **A candidate**: fix on `main` and cut the next number, `rc.2`. A candidate number is
  cheap, and a pushed tag is never moved.
- **A beta or a release**, whose number is fixed by the section or the sprint: nothing
  was published, so Chris deletes the tag (`git push origin :refs/tags/v0.10.0-beta.1`
  and `git tag -d v0.10.0-beta.1`), the fix lands on `main` and the same tag is pushed
  on the new commit.
- **A tag outside the scheme**: delete it the same way and push the right one.
- **Once a tag has published**, it is never deleted or moved. A broken beta is
  followed by the next close's tag; a broken release by a patch, `v0.10.1`.

## Checklist

- [ ] Tag chosen from the table, free, and accepted by `check-release-tag.ps1`
- [ ] Lesson check run in enforce mode on `main`; every finding fixed in the sweep
- [ ] Rows R-115 to R-125 whose feature landed this close are written and closed
- [ ] Sweep merged; enforce run finds nothing on `main`'s head
- [ ] Complete sprint: candidate tagged, pre-release published, learner pass done,
      the full number tagged on a commit the check passes
- [ ] Sprint section: beta tagged, pre-release published, learner pass done
- [ ] Lesson edits from the learner pass merged to `main`
