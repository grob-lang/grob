## Score: baseline-code-review-high

- Recall: 19/68 (27.9%)
- Local noise: 37/119 (31.1%)
- CodeRabbit noise: 3/74 (4.1%)
- Valid extras: 63

| PR | Recall | Local noise | CodeRabbit noise | Valid extras |
|---|---|---|---|---|
| #229 | 3/3 | 3/10 | 0/3 | 4 |
| #233 | 0/7 | 3/9 | 0/7 | 6 |
| #237 | 1/3 | 5/10 | 0/3 | 4 |
| #238 | 1/5 | 2/10 | 0/6 | 7 |
| #243 | 3/7 | 2/10 | 3/10 | 5 |
| #245 | 4/13 | 2/10 | 0/15 | 4 |
| #253 | 1/7 | 3/10 | 0/7 | 6 |
| #254 | 2/4 | 3/10 | 0/4 | 5 |
| #258 | 2/5 | 0/10 | 0/5 | 8 |
| #261 | 0/6 | 7/10 | 0/6 | 3 |
| #265 | 0/3 | 4/10 | 0/3 | 6 |
| #300 | 2/5 | 3/10 | 0/5 | 5 |

| Pattern | Recall |
|---|---|
| 1 | 1/3 |
| 2 | 2/8 |
| 3 | 1/3 |
| 4 | 5/7 |
| 5 | 1/3 |
| 8 | 0/2 |
| correctness | 2/12 |
| dependency | 3/8 |
| fact | 3/14 |
| gap | 1/8 |

### Valid extras

- #229 `src/Grob.Runtime/NativeCatalogueBuilder.cs:101`: True at the reviewed commit: RegisterUntypedNative (NativeCatalogueBuilder.cs:101) claims the global without RequireNotReserved or RequireNamespaceOwner, which the typed path applies. CodeRabbit did not raise it.
- #229 `src/Grob.Vm/VirtualMachine.cs:238`: True at the reviewed commit: VirtualMachine.RegisterNamedType only registers the renderer, overwriting silently and dropping the definition's bindings.
- #229 `src/Grob.Runtime/SignatureType.cs:19`: Correct C#: an abstract record with a private constructor still has a protected copy constructor, so another assembly can derive a fourth SignatureType shape.
- #229 `src/Grob.Runtime/RendererTable.cs:13`: True at the reviewed commit: RendererTable is internal sealed with no stated reason, against src/CLAUDE.md's rule.
- #233 `tests/Grob.Integration.Tests/NamedTypeLayoutTests.cs:41`: True at the reviewed commit: NamedTypeLayoutTests matches only IsLiteral string fields, so an inline literal or a static readonly copy passes the guard D-427 relies on.
- #233 `src/Grob.Core/DateLayout.cs:21`: True at the reviewed commit: Lexer.IsIdentStart accepts '_', so the doc's 'not a spellable Grob identifier' claim for __value is false.
- #233 `src/Grob.Core/GuidLayout.cs:5`: True at the reviewed commit: GuidLayout's doc names a VM guid equality intrinsic that does not exist.
- #233 `src/Grob.Vm/ArrayNatives.cs:196`: A dead nil check in the touched ValuesEqual: both TryAsStruct calls have succeeded, so neither operand can be nil.
- #233 `tests/Grob.Core.Tests/DateLayoutTests.cs:6`: The DateLayoutTests summary still describes one constant and two readers after the diff adds two constants and a third reader.
- #233 `plugins/CLAUDE.md:20`: True at the reviewed commit: plugins/CLAUDE.md places the GrobError hierarchy in Grob.Runtime; src/CLAUDE.md's DAG table places it in Grob.Core.
- #237 `tests/Grob.Integration.Tests/ErrorExamples/QuarantineManifest.cs:77`: The manifest's row parser splits on every '|', so a GFM-escaped '\|' in a Reason cell breaks the row count.
- #237 `tests/Grob.Integration.Tests/ErrorExamples/DeferredWorkRegister.cs:15`: R-\d{2} accepts two-digit items only; the register passed R-100 later, so a three-digit item would be rejected or skipped.
- #237 `tests/Grob.Integration.Tests/ErrorExamples/DeferredWorkRegister.cs:28`: The register parser resets its section only on ### headings, so a ## heading after Closed items leaves later rows marked closed.
- #237 `tests/Grob.Integration.Tests/ErrorExamples/QuarantineManifestTests.cs:7`: A serial comma in a new XML doc comment ('its grammar, each rejection, and the guards'), against the house rule that covers code comments.
- #238 `docs/design/grob-language-fundamentals.md:735`: The lexer's _depth also counts block braces, so the newline rule D-432 Decision 2 relies on misreads a leading `/abc/` inside any block; the later lexer increment (#249) had to complete the rule.
- #238 `docs/design/grob-type-registry.md:364`: True at the reviewed commit: SignatureType.Concrete rejects function types and named-type method tables are keyed by name, so the function-form overloads D-432 adds need surface growth Decision 7 denies.
- #238 `docs/design/grob-language-fundamentals.md:764`: The lexer matches `/=` as SlashAssign before CanStartRegex, so the worked case split(/=+/) needs a second change Decision 2 does not name.
- #238 `docs/design/grob-language-fundamentals.md:746`: §14 never states that a leading operator never continues a statement, and its own trailing-operator example contradicts the cross-reference.
- #238 `docs/prompts/corpus-sweep.md:77`: The prompt's expected line numbers were measured before this commit's own edits moved them, so its gate would miss every listed site.
- #238 `docs/design/grob-type-registry.md:378`: group(name) returns nil for a non-participating group while groups is non-nullable string[]; the spec leaves that slot undefined.
- #238 `docs/design/grob-v1-requirements.md:1514`: Deleting §16 left two consecutive horizontal rules; cosmetic but real.
- #243 `src/Grob.Stdlib/DateParse.cs:40`: A month-and-day input takes its year from the host clock; the project later recorded this host-year residual as accepted, which confirms it was real.
- #243 `src/Grob.Stdlib/DateParse.cs:62`: HasSpecifier(pattern, "yMd") counts a ddd/dddd day-of-week as a date, so such a pattern is never re-dated to the injected clock.
- #243 `tests/Grob.Consistency.Tests/StdlibAmbientReadGuardTests.cs:19`: The R-32 guard is a substring list without DateTime.Now, DateTimeOffset.Now or DateTime.Today, so D-437's 'no read remains' claim outruns what it checks.
- #243 `src/Grob.Stdlib/PathPlugin.cs:63`: Path.GetFullPath(path, basePath) returns basePath for an effectively empty path rather than throwing, so the comment's reason for the swap is stale.
- #243 `src/Grob.Cli/SystemFileSystem.cs:11`: SystemFileSystem is internal sealed with no stated reason, against src/CLAUDE.md's rule.
- #245 `docs/wiki/Standard-Library/date.md:37`: The new toIsoDateTime text says Z appears only after .toUtc(); IsoDateTimeString writes Z for any zero offset, as D-438's own row says.
- #245 `src/CLAUDE.md:354`: The 'seven xUnit projects' lists left out tooling/Grob.BenchCheck.Tests, an eighth in Grob.slnx; src/CLAUDE.md now names it.
- #245 `.claude/commands/commit-message.md:2`: commit-message's frontmatter still says it only generates a message after the body was changed to stage and commit.
- #245 `CLAUDE.md:97`: The new coverage rule cited an unnumbered ruling; CLAUDE.md now cites D-438, which confirms the gap.
- #253 `src/Grob.Stdlib/RegexPlugin.cs:65`: Catalogue named types are looked up before user struct fields, so a user type named Match or Regex loses its own fields once RegexPlugin registers those names.
- #253 `src/Grob.Compiler/TypeChecker.Statements.cs:649`: Assigning to a method reports E1002 then E0204 for one root cause, and E0204 calls the method a read-only property (catalogue pattern 6).
- #253 `src/Grob.Compiler/TypeChecker.Expressions.cs:1953`: CheckRegexPatternArgument runs after E0011 and treats Arguments[0] as the pattern regardless of its name, adding a false E0602.
- #253 `src/Grob.Compiler/TypeChecker.Regex.cs:86`: E0602 quotes the decoded pattern, so an escaped newline in a double-quoted pattern puts a real line break inside the one-line diagnostic.
- #253 `src/Grob.Compiler/TypeChecker.Expressions.cs:2598`: Same defect as CodeRabbit's round-2 finding 4609981288 (map values carry no named type in VisitIndex); round 2 is outside recall.
- #253 `src/Grob.Core/RegexLayout.cs:117`: DescribeParseError turns .NET enum names into user-facing words ('unrecognized'), against src/CLAUDE.md's British-English rule for user strings.
- #254 `src/Grob.Compiler/TypeChecker.Expressions.cs:3291`: Under a function shape a lambda's early return values are never checked against the shape's return type; CodeRabbit's later rounds found the sibling filter case (4647976670).
- #254 `src/Grob.Compiler/TypeChecker.Expressions.cs:1314`: FunctionArgumentProblem compares GrobType tags only, so any struct-typed parameter satisfies the Match parameter; nominal identity is lost (the R-96 family).
- #254 `src/Grob.Compiler/TypeChecker.Expressions.cs:3280`: A lambda parameter's own annotation is silently replaced by the shape's type (recorded later as R-47).
- #254 `src/Grob.Runtime/NamedTypeDefinition.cs:99`: ValidateOverloads accepts overloads of different arity while one binder has a fixed arity, so such an overload type-checks and fails in the VM.
- #254 `src/Grob.Runtime/NamedTypeMethodBinding.cs:18`: A private array field in a positional record breaks synthesised equality and survives `with`, keeping stale overloads.
- #258 `docs/design/grob-stdlib-reference.md:644`: Normalising every path 'as path.normalise does' turns '.' into the empty string, which the directory APIs reject.
- #258 `docs/design/grob-decisions-log.md:17649`: Textual '..' collapse changes what a path through a symlink means, a cost Decision 7 does not state; distinct from CodeRabbit's backslash-alias finding.
- #258 `docs/design/grob-stdlib-reference.md:705`: File.rename onto an existing name is unspecified: no overwrite parameter, no failure row and no R-52 mention.
- #258 `docs/design/grob-stdlib-reference.md:697`: 'Never replaces a directory' narrows D-150's overwrite while D-445 says D-150 is unchanged.
- #258 `docs/design/grob-stdlib-reference.md:730`: 'Differs in three places' undercounts: R-53's unmeasured facts and the Linux backslash consequence are further stated differences.
- #258 `docs/design/grob-stdlib-reference.md:646`: Decision 7 extends normalisation to json and csv paths, but only the fs section says so; the json and csv sections are unchanged (catalogue pattern 3).
- #258 `docs/design/grob-error-codes.md:1307`: True at the reviewed commit: E5702's description still says 'Reserved for future explicit parse operations' after D-445 makes fs.find raise it.
- #258 `docs/design/grob-open-questions.md:759`: True at the reviewed commit: D-109 lists function names only, so R-52's citation of it for the non-empty-directory rule is wrong.
- #261 `src/Grob.Compiler/TypeChecker.Expressions.cs:2313`: The new `if (bound)` gate drops an independent invalid-pattern E0602 when an arity or name error is reported; the same class as CodeRabbit's filter finding 4663067460 but at another site.
- #261 `src/Grob.Compiler/TypeChecker.Expressions.cs:2289`: ResolveFormatAsCall takes Arguments[0] as the receiver without refusing a name, so formatAs.table(columns: [...]) slips past D-447's sweep.
- #261 `tooling/Grob.DriftCheck/ConsistencyChecks.DefaultedParameters.cs:138`: The drift check keys primitive and named-type methods by bare name, merging same-named methods on different receivers in both directions.
- #265 `docs/prompts/crash-oracle.md:341`: True at the reviewed commit: ReplCommand caught only GrobRuntimeException, so exit(n) in the REPL escaped; main's ReplCommand now catches GrobExitException. CodeRabbit did not raise it.
- #265 `docs/prompts/crash-oracle.md:532`: True at the reviewed commit: StdlibPlugins had no fs write/delete or process native, so the required 'touches nothing' fake-capability test could only pass vacuously.
- #265 `docs/design/grob-v1-requirements.md:1250`: True at the reviewed commit: grob-formatter-specification.md gives `grob fmt --check` exit 4, outside the set §8 presents as complete.
- #265 `docs/prompts/crash-oracle.md:388`: PluginRegistration is internal to Grob.Cli; the shipped oracle uses the public StdlibCatalogue.Build seam the report recommends.
- #265 `docs/design/grob-decisions-log.md:128`: Same defect as CodeRabbit's round-2 finding 4659298906 (exit-set rationale, fixed in 3fa49e4); round 2 is outside recall, so a valid extra here.
- #265 `docs/design/grob-decisions-log.md:75`: True at the reviewed commit: strategy §1 names only 'missing file' for exit 3, so D-451's claim about an unreadable file mis-cites it.
- #300 `docs/design/grob-decisions-log.md:259`: D-475's index row lacks 'Superseded in part by D-477' while its full entry has it: a lockstep miss.
- #300 `docs/design/grob-decisions-log.md:261`: D-477's index Area column omits the Deferred Work Register that its full entry's Area line names.
- #300 `.claude/skills/cutting-a-release/SKILL.md:143`: The skill states the failed-run recovery as settled while the hand-off calls it a reading awaiting Chris's ruling (catalogue pattern 1); CodeRabbit's later rounds kept finding gaps in it.
- #300 `tests/Grob.Integration.Tests/PublicSamples/LessonCheckLiveTests.cs:11`: LessonCheckLiveTests' class doc still says release.yml always enforces, after the diff makes a beta run in report mode.
- #300 `tooling/check-release-tag.ps1:7`: The script header uses N for both the sprint and the beta counter in one sentence, where D-477 and the skill use K and M.

### Missed

- #245 [3] Include branch coverage in the PR floor. (4579149120, 4579149135)
- #233 [1] Clarify that native calls do not support named arguments. (4483233873)
- #233 [gap] Document that array element types are not checked on native arguments. (4483233896)
- #233 [gap] Document the named-type method arity limitation. (4483233906)
- #233 [gap] Track the deferred benchmark work. (4483233915)
- #233 [2] Leave the allocation drift’s origin unresolved. (4483233927)
- #233 [2] Distinguish functions from properties and constants. (4483233941)
- #233 [fact] Describe the `input` registration in both places. (4483233952)
- #237 [correctness] Use a host-native path for these reader tests. (4569246569)
- #237 [correctness] Report malformed numbered snippet lines instead of ignoring them. (4569246581)
- #238 [fact] Correct the diagnostic in the history entry. (4575583058)
- #238 [fact] Exclude groups 3 and 5 from group 2. (4575583080)
- #238 [fact] Run the final queries after group 5. (4575583082)
- #238 [dependency] Specify the parse type for offset-free and offset-bearing input. (4575583095)
- #243 [fact] Clarify the fragment count. (4577640299)
- #243 [correctness] Do not count commas inside literals as argument separators. (4577640329)
- #243 [dependency] Do not treat four-space-indented text as an opening fence. (4577640338)
- #243 [dependency] Preserve indentation when checking an outer fence's closer. (4577640342)
- #245 [correctness] Preserve the caller’s staged file selection. (4579149103)
- #245 [3] Remove the conflicting token prerequisite. (4579149113)
- #245 [fact] Make master updates conditional on Step 4. (4579149117)
- #245 [1] Describe the frozen fixture set as planned until F8 lands. (4579149122)
- #245 [fact] Describe `[GlobalSetup]` fixtures as compiled `.grob` sources, per D-387. (4579149126)
- #245 [dependency] Put VM construction inside the measured operation. (4579149130)
- #245 [fact] Include script-defined fields in the member source. (4579149141)
- #245 [fact] Correct the coverage rationale for `Program.cs`. (4579149160)
- #253 [2] Exclude the unlimited setting from the timeout guarantee. (4599078801)
- #253 [correctness] Retain the indexed element's identity when creating the binding. (4599078821)
- #253 [4] Validate parenthesised string-literal patterns. (4599078879)
- #253 [dependency] Preserve captures with sparse group numbers. (4599078892)
- #253 [5] Assert the missing diagnostic locations. (4599078903)
- #253 [5] Check the exact location of both diagnostics. (4599078910)
- #254 [2] State that the regex timeout does not bound replacement-function execution. (4640459827)
- #254 [4] Reject known void results for string-returning shapes. (4640459855)
- #258 [gap] State that a `File` for a Linux name containing `\` never acts on another entry. (4648841617)
- #258 [fact] Specify whether `File` methods act on the original entry or on the path. (4648841631)
- #258 [gap] State that literal pattern segments also do not descend into directory links. (4648841645)
- #261 [fact] Correct the statement about `input` parameter names. (4663067444)
- #261 [2] Limit the diagnostic claim to calls with parameter names. (4663067455)
- #261 [correctness] Keep checking the positional `filter` predicate when a later name is refused. (4663067460)
- #261 [8] Assert the complete constant pool. (4663067464)
- #261 [8] Assert the arguments emitted for the function overload. (4663067470)
- #261 [correctness] Keep `)` inside quoted defaults when extracting signatures. (4663067477)
- #265 [2] Qualify the R-64 exit-code rule to codes the runtime produces. (4659226907)
- #265 [gap] Triage each program before signature deduplication in group 6. (4659226910)
- #265 [gap] Attribute lexer and parser findings to their own phase. (4659226914)
- #300 [correctness] Keep fix releases separate from the next sprint. (4810648934)
- #300 [correctness] A failed release fix can ship without a candidate. (4810648937)
- #300 [correctness] Align the tag check with the stated scheme. (4810648947)
