---
name: cutting-a-release
description: The procedure for cutting a Grob release — a beta at the close of each planned increment, then at the sprint's close the lesson sweep (D-475), the QA cold-read, candidates for Chris's learner pass and the finished release (D-477). Use when an increment or a sprint closes, or when asked to cut, tag or prepare a beta, a candidate, a release or a fix release.
---

# Cutting a Release

Each sprint's tags run in one line (D-477): a beta as each planned increment closes,
then, at the sprint's close, candidates while the lessons are swept and worked through,
then the finished release. The version comes from the git tag through MinVer (D-329);
`release.yml` checks, builds and publishes whatever `v*` tag is pushed.

**Who does what.** Claude runs the report, writes the sweep pull requests and prepares
each tag command. Chris merges, and Chris pushes every tag: a pushed tag publishes
binaries to the world, so it is never Claude's to push.

## The version scheme

Sprint 10, with five planned increments, from start to finish:

| When | Tag | Published as | Lesson check |
|---|---|---|---|
| 10A closes | `v0.10.0-beta.1` | Pre-release | Reports |
| 10B to 10E close | `v0.10.0-beta.2` to `v0.10.0-beta.5` | Pre-release | Reports |
| The sprint closes: sweep and QA cold-read, then the learner pass begins | `v0.10.0-rc.1` | Pre-release | Enforces |
| Each round of edits from the learner pass | `v0.10.0-rc.2`, `v0.10.0-rc.3`, … | Pre-release | Enforces |
| The pass is done | `v0.10.0`, on the last candidate's commit | Release | Enforces |
| A fix after the release, if one is needed and `main` holds only fixes since it | `v0.10.1` | Release | Enforces |

- **A beta for each planned increment**, numbered by its place in the sprint. A small
  fix outside the plan rides the next beta; it gets no tag of its own.
- **Sprint N is `v0.N.0`.** Sprint 12 is `v1.0.0`, with betas `v1.0.0-beta.N` and
  candidates `v1.0.0-rc.M` (D-329).
- **Sprint 9 joins at 9C.** 9A and 9B closed without a release, so 9C is
  `v0.9.0-beta.3` and 9D `v0.9.0-beta.4`; the first lesson sweep follows 9D, then
  `v0.9.0-rc.1` and `v0.9.0`.
- **Never tag an old commit.** A tag runs the `release.yml` of the commit it points
  at, and one from before D-477 has no tag check and no pre-release flag: it would
  publish a full release of old code.
- **Only the finished sprint takes a full number.** Before v1 a fix release should be
  rare: the candidate rounds are where problems are meant to surface.
- **The order is the version order.** Semver sorts every beta below every candidate
  and every candidate below the release, so MinVer, which stamps a binary from the
  highest tag on its commit, stamps the release's version when it shares a commit with
  the last candidate.
- **A beta carries no lesson sweep.** `release.yml` runs the lesson check on it in
  report mode, so an increment is never held for a lesson (D-475); a candidate and the
  release enforce it.
- `tooling/check-release-tag.ps1` holds the scheme. `release.yml` runs it first: any
  other tag fails there and nothing is built, and the tag's kind sets the lesson
  check's mode and the pre-release flag. It accepts Sprints 9 to 11 and `v1.0` alone,
  so a version after v1.0 waits for a decision. It sees the tag and nothing else:
  whether the number is free, whether a beta's number matches its increment and
  whether the tag is on the right commit are this procedure's to check.

## At an increment's close: the beta

1. The increment's pull requests are merged and `main` is green.
2. Pick the next beta number, check it is free and that the scheme accepts it:

   ```bash
   git fetch --tags origin && git tag --list 'v0.10.0-*'
   pwsh -NoProfile -File tooling/check-release-tag.ps1 -Tag v0.10.0-beta.2
   ```

3. Chris tags `main`'s head and pushes the tag:

   ```bash
   git tag -a v0.10.0-beta.2 origin/main -m "Grob 0.10.0, beta 2: 10B" && git push origin v0.10.0-beta.2
   ```

`release.yml` checks the tag, runs the lesson check in report mode, builds both
platforms, attests the provenance and publishes a pre-release with generated notes. The
lesson findings are in the run's step summary, for the sweep to pick up later.

## At the sprint's close: the sweep, the candidates and the release

### 1. Report

Run the lesson check over `main` in enforce mode, the mode a candidate uses:

```bash
GROB_LESSON_CHECK=enforce dotnet test tests/Grob.Integration.Tests --configuration Release \
  --filter "FullyQualifiedName=Grob.Integration.Tests.PublicSamples.LessonCheckLiveTests.LessonCheck_OverTheLiveTree"
```

The failure message lists every finding: lesson code that no longer runs, and the
placeholders whose feature has landed. Also read the open rows R-115 to R-125 in
`grob-open-questions.md`: each is owned by the sweep after a named feature lands, and a
row whose feature landed this sprint is due now, whether or not the check says so (the
tooling lesson has no block to fail).

### 2. Write and fix, beside the QA cold-read

Write the lessons that are due and fix the code that broke, the agent track with them,
in one sweep pull request or a few, on a branch such as `docs/learn-sweep-v0.10.0`. The
external QA cold-read runs on the merged sprint at the same time.

- Lessons follow `grob-learning-path.md`: the template in §8, the rules in §3. Grob
  source follows `writing-grob-source`; prose follows `house-style`.
- A written lesson loses `status: placeholder`, `waits-for` and `needs`, and carries no
  excused and no `blocked-by` block.
- Each lesson that completes a register row closes it, through `logging-a-decision`.
- Run the check in enforce mode locally before handing a pull request over: it must
  find nothing. CI runs it only in report mode.
- A defect the QA cold-read finds is fixed on `main` before the first candidate.

### 3. The first candidate

Once the sweep and the QA fixes have merged, Chris tags `main`'s head `v0.10.0-rc.1` and
pushes it, as for a beta. `release.yml` enforces the lesson check, so a candidate that
publishes has lessons that all run.

### 4. The learner pass

Chris works the new and changed lessons through against the candidate's binary. A lesson
that does not carry him through an exercise is edited, and a bug in the code is fixed,
each in a pull request to `main`. Each round of edits ends with the next candidate,
`rc.2`, `rc.3` and so on, and the pass continues on what changed.

### 5. The release

When a round needs no edit, the pass is done. Chris tags the last candidate's commit
`v0.10.0` and pushes it; `release.yml` publishes the release, which GitHub marks as the
latest.

## A fix after the release

A defect that cannot wait for the next sprint is fixed on `main` in a pull request. A
fix release is cut only while nothing but fixes has merged since `v0.10.0`: then Chris
tags `main`'s head `v0.10.1`, which enforces the lesson check like any release, with no
beta and no candidate. Check first that `main` holds no merged increment of the next
sprint:

```bash
git fetch --tags origin && git log --oneline v0.10.0..origin/main
```

Once one has merged, a tag on `main` would publish it without its beta or the sprint's
candidates, so there is no `v0.10.1`: the fix rides the next sprint's next beta.

## When a run fails

`release.yml` creates every kind of release as a draft and publishes it only once its
assets are up, so it publishes nothing when the tag check, the lesson check, the build or
an upload fails. The tag is already pushed, though, and a failure after the draft was
created leaves the draft behind. Chris ruled these paths on 5 December 2026 (D-477).

Never re-run a failed release run: the recovery is the steps below, ending in a fresh
push. A re-run between the check and the deletions could publish the draft that is
about to be deleted.

A failed run does not prove the release is unpublished: the publishing step can take
effect while the run still reports a failure. After any failed run, check its release
before following the rule for its kind below:

```bash
gh release view v0.10.0-beta.2 --json isDraft --jq .isDraft
```

`true` means a draft: delete the draft (`gh release delete v0.10.0-beta.2 --yes`), then
follow the rule for the tag's kind. "release not found" means no release was made:
follow the rule for the tag's kind. Either way a candidate's tag stays where it is.
`false` means it published: delete nothing and follow the last rule below.

- **A candidate**: fix on `main` and cut the next number. A candidate number is cheap,
  and a pushed candidate tag is never moved.
- **A beta or a fix release**, whose number is fixed: nothing was published, so Chris
  deletes the tag (`git push origin :refs/tags/v0.10.0-beta.2` and
  `git tag -d v0.10.0-beta.2`). When the failure needed no change to the tree, such as
  a runner fault, the same tag is pushed again on the same commit. Otherwise the fix
  lands on `main` and the same tag is pushed on the new commit. A fix release is pushed
  again on a new commit only while `main` still holds nothing but fixes since the
  release.
- **A release**, which sits on the last candidate's commit: Chris deletes the tag the
  same way. When the failure needed no change to the tree, such as a runner fault, the
  same tag is pushed again on the same commit. When it needs a fix, the fix lands on
  `main`, the next candidate is cut on it, the learner pass covers what changed, and
  the release is tagged on that candidate's commit.
- **A tag outside the scheme**: delete it the same way and push the right one.
- **Once a tag has published**, it is never deleted or moved. A broken beta is followed
  by the next beta; a broken release by a fix release.

## Checklist

- [ ] Each tag checked free and accepted by `check-release-tag.ps1` before it is pushed
- [ ] A beta at each planned increment's close; small fixes left to ride the next one
- [ ] At the sprint's close: the report run, the due lessons written and the broken code
      fixed, the rows they complete closed, the QA cold-read's defects fixed
- [ ] Enforce run finds nothing on `main` before `rc.1`
- [ ] A candidate for each round of the learner pass, until a round needs no edit
- [ ] The release tagged on the last candidate's commit
- [ ] A fix release only while `main` holds nothing but fixes since the release
- [ ] After a failed run, the release confirmed a draft or absent before its tag is deleted
