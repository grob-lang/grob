# Grob — Learning Path

> **Authority: D-474, and D-475 for when lessons are written and checked.** This
> document specifies the teaching material that lives
> under `docs/learn/`: a quick start and a learning path for people, an agent track
> for agents and the rules that keep all three true to the compiler. Where this
> document and the decisions log disagree, the log wins.

-----

## Table of Contents

1. [Purpose](#1-purpose)
2. [Two Tracks, One Source](#2-two-tracks-one-source)
3. [The Rules](#3-the-rules)
4. [Layout](#4-layout)
5. [The Quick Start](#5-the-quick-start)
6. [The Path](#6-the-path)
7. [The Agent Track](#7-the-agent-track)
8. [The Lesson Template](#8-the-lesson-template)
9. [The Gate and the Release Sweep](#9-the-gate-and-the-release-sweep)
10. [What This Is Not](#10-what-this-is-not)

-----

## 1. Purpose

The wiki is the specification. It describes the whole v1 surface, built or not, and
it is read by someone looking a thing up. Nothing in the repository teaches Grob to
someone who has never written it. `docs/learn/` is that material.

It is written at each release, never with a change (D-475). At each sprint close a
release sweep writes a lesson for every part of the language that has come to run
since the last release, and a placeholder holds the place of every part that does
not, so the path has its final shape from the start and fills in release by release.
Development never waits for a lesson.

Both audiences are first-class (D-441). A person learns in order, by doing. An agent
does not learn in order: it needs a dense reference, the idioms that differ from the
languages it already writes and paired translations. The two tracks serve those two
ways of reading.

-----

## 2. Two Tracks, One Source

| Track | Reader | Shape | Lives in |
|---|---|---|---|
| Quick start | A person, first ten minutes | One page: install, run, one real script | `docs/learn/quick-start.md` |
| The path | A person, learning properly | Ordered lessons with exercises | `docs/learn/path/` |
| Agent track | An agent harness | Language card, idioms, translation pairs | `docs/learn/agents/` |

**One source.** The agent track is written from the same gated examples as the path,
cut for a reader that wants density over sequence. It is not a second tutorial and
it does not teach anything the path does not.

**Downstream.** The agent track is the source of truth for two things that come later:

- **R-50's scripting skill** (the agent-scripting interlude, D-444) takes its examples
  from `docs/learn/agents/`.
- **OQ-020's context kit** (`grob skills`, Sprint 12, D-434) is cut from
  `docs/learn/agents/`. D-474 settles the kit's source of truth; its token budget,
  format and `grob new` scaffold stay open under OQ-020.

-----

## 3. The Rules

### 3.1 Teach what runs

Every `grob` block under `docs/learn/` passes the lesson check (D-476), which judges it
by the public-samples gate's verdict (D-430). A written lesson carries no excused block and no
`blocked-by` block: everything it shows compiles and runs. A lesson that teaches code
the compiler rejects is worse than no lesson.

The rule is held at each release (D-475). On a pull request the lesson check reports
what it finds and never fails, so a change to the language is never held for a lesson,
and an increment's beta reports in the same way; a candidate and a sprint's release
publish nothing while the check finds anything (D-477). Between releases a lesson
can fall behind the compiler by one release at most, and the next sweep repairs it.

### 3.2 Placeholders

A part of the path whose feature is not built is a placeholder page. It has:

- front matter `status: placeholder` and `waits-for: R-###`, naming its own register
  row: the open row whose completion criterion names the page's path;
- front matter `needs:`, listing the unbuilt namespaces the lesson waits for, such as
  `[fs]` or `[json, csv]`, and empty where it waits for no namespace;
- a heading and one paragraph saying what the lesson will teach;
- at least one `grob` block of the code the lesson will teach, each a complete
  program, never `fragment`.

Each block carries the class the gate gives it today. A block that uses a core module
not yet built (`fs`, `json`, `csv`, `process`) or a plugin namespace is excused under
D-430 Decision 3 and needs no marker. A block that fails for another reason, such as
a `param` declaration before Sprint 10, carries `blocked-by=` its row.

**A placeholder waits in one way, for its own feature.** A page whose `needs` names
namespaces holds only blocks excused for those namespaces, with no `blocked-by`: when
the catalogue registers them, nothing on the page is excused and the guard fires. A
page whose `needs` is empty holds only blocks carrying `blocked-by=` its own
`waits-for` row: when the feature lands, the block passes and the gate fails it for
the marker it no longer needs. A *Files* example that also reads JSON, or also
declares a `param`, would otherwise keep the page waiting after `fs` lands.

The guard cannot tell what makes a blocked block fail, so a block on an empty-`needs`
page that uses two unbuilt features other than namespaces, `param` and `import` say,
passes it until both land. Keeping each such block to its own feature is a review
rule. The *Imports and plugins* placeholder, blocked by its row, therefore shows
`import` lines alone, not calls into a plugin namespace, which would be excused.

**The final project waits for `fs` and `param`** and needs no exception. Its `needs` is
empty and its blocks carry `blocked-by=` its row, R-121. Until `fs` lands its blocks
use `param` alone: a call into `fs` would be excused, the compile would stop there and
the `param` that keeps the block waiting would never run. Once `fs` is built, a block
may use both, and it waits on `param` until Sprint 10. `fs` lands at 9C, before
`param`, so the page cannot fall due early (D-476).

**A placeholder cannot outlive its feature by more than one release.** The lesson
check fails a placeholder page whose blocks all run, none excused, blocked or failing: what it
waits for has landed, so the lesson is due at the next release sweep. It also fails a
placeholder page with no block, which would otherwise escape that check. The sweep
that writes the lesson removes `status: placeholder` and closes the row.

**The one exception** is a lesson whose subject is not Grob source: the tooling
lesson, `path/15-tooling.md`, teaches `grob check`, `grob fmt` and `grob new`, which a
`grob` block cannot exercise. Its page has the front matter and the paragraph but no
block. The guard names it in a closed list, the only placeholder allowed to hold no
block, and its row's owner, Sprint 12, carries the lesson in its completion criterion.

**The agent track has no placeholder pages.** Its pages are written pages under §3.1.
A translation pair or idiom that needs an unbuilt module is not written until the
module lands; the module's row, R-115, R-116 or R-117, carries it with the lesson.

No placeholder prose describes the feature as if it exists.

### 3.3 Links

A lesson links to the wiki for reference only where the module or feature is built.
A wiki page for an unbuilt module describes a surface that may still change (R-54 is
the April `fs`), so a lesson never sends a learner there.

### 3.4 Both platforms

Every example follows D-442: a path that is not the subject is relative and valid on
Windows and Linux; a path that is the subject is shown in both forms. The quick start
shows install on both platforms.

### 3.5 Voice

Prose follows the `house-style` skill. Tone follows
`grob-personality-identity.md`: helpful and direct, warm, no waffle, never makes the
reader feel stupid. No emoji. Sparky may appear in the quick start and the path as
the site's mascot, never in the agent track.

-----

## 4. Layout

```text
docs/learn/
├── index.md              the landing page: who each track is for
├── quick-start.md
├── path/
│   ├── 01-values-and-bindings.md
│   ├── …
│   └── 16-final-project.md
└── agents/
    ├── index.md          the language card
    ├── idioms.md
    └── translations.md
```

Each page is plain Markdown with front matter: `title`, `sidebar_position` and, on a
placeholder, `status`, `waits-for` and `needs`. The front matter is portable to Docusaurus or
any other renderer; the docs platform is not decided by D-474.

-----

## 5. The Quick Start

One page, about ten minutes. Built from what runs today:

1. **Install** from the latest release: `grob-win-x64.zip` on Windows,
   `grob-linux-x64.tar.gz` on Linux, unpacked and on `PATH`. The `winget` route
   (`grob-install-strategy.md`) is named as coming, without a command.
2. **Hello**: a one-line `hello.grob`, run with `grob run hello.grob`.
3. **The REPL**: `grob repl`, three lines typed at the `G>` prompt.
4. **One real script**, twenty lines at most, using only built modules: for example
   reading an environment variable, matching it with a regex literal and printing a
   date calculation.
5. **When it goes wrong**: one deliberate type error, its diagnostic and exit code
   `2`.
6. **What next**: the path, the agent track and a short list of what is coming, each
   item linking its placeholder page.

The quick start's script is rewritten in the release sweep after `fs` lands. A quick
start that shows file work is a better pitch, and R-115's completion criterion
includes that rewrite.

-----

## 6. The Path

Status at D-474, read from the stdlib catalogue (`date`, `env`, `formatAs`, `guid`,
`io`, `log`, `math`, `path`, `regex`, `strings`) and the CLI (`run`, `repl`). Each
lesson is checked by a run when it is drafted, not by this table.

| # | Lesson | Covers | Status |
|---|---|---|---|
| 1 | Values and bindings | `:=` and `=`, `int`, `float`, `bool`, `string`, `const`, `readonly`, `print` | To write (R-123) |
| 2 | Strings | The three string forms, interpolation, string methods | To write (R-123) |
| 3 | Decisions and loops | `if`/`else`, `while`, `for…in`, ranges and `step`, `select`/`case`, switch expression | To write (R-123) |
| 4 | Functions | `fn`, typed parameters, defaults and named arguments, lambdas, closures | To write (R-123) |
| 5 | Collections | Arrays, maps, `filter`, `select`, `sort`, `each` | To write (R-123) |
| 6 | Nil and nullables | `T?`, `??`, `?.` | To write (R-123) |
| 7 | Your own types | `type` declarations, construction, anonymous structs | To write (R-123) |
| 8 | When things go wrong | `try`/`catch`/`finally`, `throw`, error types, `exit` and exit codes | To write (R-123) |
| 9 | The standard library so far | `strings`, `math`, `date`, `regex`, `path`, `env`, `log`, `guid`, `formatAs`, `input` | To write (R-123) |
| 10 | Files | `fs`, `File` | Placeholder (R-115) |
| 11 | Running processes | `process`, `ProcessResult` | Placeholder (R-116) |
| 12 | JSON and CSV | `json`, `csv`; `mapAs<T>` after the 9D increment (R-125) | Placeholder (R-117) |
| 13 | Script parameters | `param`, decorators, `.grobparams` | Placeholder (R-118) |
| 14 | Imports and plugins | `import`, first-party plugins | Placeholder (R-119) |
| 15 | Tooling | `grob check`, `grob fmt`, `grob new` | Placeholder (R-120) |
| 16 | Final project: a file organiser | The v1 real-program target (`grob-v1-requirements.md` §1), which needs `fs` and `param` | Placeholder (R-121) |

Lessons 1 to 9 are written in the first release sweep, at Sprint 9's close after 9D
(R-123, D-477), in
batches of one pull request each. Each batch is drafted, then worked through by Chris
against the release candidate as its first learner; where the lesson does not carry
him through an exercise, it is edited. Each later lesson is written the same way, in
the sweep after its feature lands.

-----

## 7. The Agent Track

Three pages, written for a harness reading them into context:

- **`index.md`, the language card.** The whole built surface in the fewest words
  that stay unambiguous: declarations, types, nullability, control flow, functions,
  errors, the built modules with their signatures.
- **`idioms.md`.** What differs from C#, Go, PowerShell and Python, each as the form
  an agent will reach for, why it is not Grob and the Grob form. `:=` not `var`, no
  semicolons, `select`/`case` not `switch` statements, no multiple returns.
- **`translations.md`.** Short PowerShell and Python scripts beside their Grob
  equivalents. A pair that needs an unbuilt module waits for it (§3.2).

The agent track carries no Sparky, no encouragement and no narrative. It states and
shows. Its pages are written pages: no excused and no `blocked-by` block (§3.1).

-----

## 8. The Lesson Template

```markdown
---
title: Strings
sidebar_position: 2
---

# Strings

What you will be able to do by the end, in one sentence.

## <Concept>

Explanation, then a gated example, then what it printed.

> **Coming from C#, Python or PowerShell:** the one difference that will catch you.

## Try it

Two or three exercises, each a task and the output to expect.

## Solutions

Each solution a gated `grob` block.

## Next

A link to the next lesson.
```

Solutions sit on the lesson page so the gate covers them with no new machinery.

-----

## 9. The Gate and the Release Sweep

### 9.1 The release sweep

Lessons are written, fixed and tested in a release sweep, the last step before a
release is cut, at each sprint close beside the QA cold-read (D-475). In order:

1. **Report.** Run the lesson check. It lists lesson code that no longer runs and the
   placeholders whose feature has landed.
2. **Write and fix.** Write the lessons that are due and fix the code that broke, the
   agent track with them, in one sweep pull request or a few.
3. **Release candidate.** Cut a pre-release binary from that commit.
4. **Learner pass.** Chris works the new and changed lessons through against the
   candidate as their first learner; a lesson that does not carry him through an
   exercise is edited.
5. **Release.** Tag the release. `release.yml` runs the lesson check and publishes
   nothing while it finds anything.

The candidates are `v0.N.0-rc.1` and one more for each round of edits the learner pass
needs; the release, `v0.N.0`, is tagged on the last candidate's commit. Before the
sweep, each planned increment's close has cut a beta, `v0.N.0-beta.K`, which carries no
sweep and on which the lesson check only reports (D-477). Sprint 12 is the exception: its
tags are `v1.0.0-beta.K`, `v1.0.0-rc.M` and `v1.0.0` (D-329). The written procedure is the
`cutting-a-release` skill.

### 9.2 The check

The lesson check (D-476) makes these rules enforceable. It is
`LessonCheckLiveTests` in `Grob.Integration.Tests`, beside the public-samples gate:

- it reads every Markdown file under `docs/learn/` and judges each `grob` block by the
  public-samples gate's verdict, its info string by the gate's grammar and each page by
  the gate's near-miss guard;
- it runs in two modes, chosen by `GROB_LESSON_CHECK`: unset, empty or `report`, as on
  a pull request, it writes what it finds to the test output and the job's step summary
  and passes; `release.yml` runs it in a job the build waits on, in the mode the tag's
  kind names: report on a beta, `enforce` on a candidate or a release, which then
  publishes nothing while the check finds anything (D-475, D-477); any other value
  fails the run;
- `docs/learn/**` is in the `docs` tier in `tooling/change-tiers.json` (D-466), so the
  check runs on every pull request that changes a lesson, a sweep's own among them, and
  on every pull request that changes the compiler; an `inert` pull request runs no tests
  and changes nothing either reads;
- a guard fails a placeholder page whose blocks all run; a placeholder page with no
  block, save the tooling lesson, the one entry in the guard's closed list; a
  placeholder page with no `waits-for`, or one naming a row other than an open row
  whose completion criterion names the page's path; a placeholder page with no
  `needs`; a `fragment` block on a placeholder page; a block on a placeholder page
  excused for a namespace outside the page's `needs`, or carrying `blocked-by=` a row
  other than its `waits-for`; a block carrying `blocked-by` on a page whose `needs`
  names namespaces, or one that runs clean there beside a block that still waits; an
  unmarked block on a page whose `needs` is empty; and a written page carrying an
  excused or `blocked-by` block;
- tests show the tooling placeholder passing with no block while any other
  placeholder with no block, or with blocks that all run, fails; a *Files*
  placeholder failing when one of its blocks is excused for `json`, when it waits
  for R-116, an open row that is not its own, and when a block using `fs` and `param`
  carries `blocked-by=R-115`; and the final-project placeholder passing with a
  `param` block blocked by R-121, and failing with a block that also calls `fs`
  before `fs` lands.

Two open rows can name one page: R-117 and R-125 both name lesson 12, the one for the
lesson and the other for `mapAs<T>` after it. A placeholder's `waits-for` may name
either, and the guard lists every open row that names the page when it names
neither.

-----

## 10. What This Is Not

- **Not the specification.** The wiki and `grob-language-fundamentals.md` remain the
  reference. A lesson that disagrees with them is wrong.
- **Not the AI tutor.** `grob-personality-identity.md` parks a guided tutor as a
  deferred idea needing its own design session. The path is a static course it could
  later build on.
- **Not the docs platform.** Docusaurus and `docs.grob-lang.dev` are not decided; the
  front matter keeps the choice open.
- **Not the context kit.** The kit's budget, format and command are OQ-020's; D-474
  gives it only its source.
