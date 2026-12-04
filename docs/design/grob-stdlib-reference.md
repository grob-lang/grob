# Grob — Standard Library Reference

> Reference document for the standard library module shapes, built-in functions,
> conditional expressions, and lambda/closure semantics.
> Decisions authorised in the decisions log — April 2026 design sessions.
> This document is the implementation reference for stdlib module APIs and
> language-level expression forms confirmed during stdlib design.
> When this document and the decisions log conflict, the decisions log wins.

-----

## Core Modules — Auto-Available

These modules are always in scope. No `import` statement needed.
If a reasonable developer expects it in any scripting language, it's core.

|Module   |Purpose                                                                                                     |Status   |
|---------|------------------------------------------------------------------------------------------------------------|---------|
|`fs`     |File system — list, find, read, write, rename, copy, move, delete, traverse                                 |Specified|
|`strings`|String operations — `join()` module function; all other ops are instance methods on the `string` type       |Specified|
|`process`|External command execution — `run()`, `runOrFail()`, `runShell()`, `runShellOrFail()`, capture stdout/stderr|Specified|
|`env`    |Environment variables — `get(key): string?`, `require(key): string`                                         |Specified|
|`json`   |JSON parse/serialise — `read()`, `write()`, `parse()`, `stdin()`, `stdout()`, `Node` type                   |Specified|
|`date`   |Date/time — single type, full arithmetic, timezone/UTC, Unix epoch, parse/format                            |Specified|
|`csv`    |CSV parse/serialise — `read()`, `write()`, `parse()`, `stdin()`, `stdout()`, `Table` and `CsvRow` types     |Specified|
|`log`    |Structured logging — four levels, all to stderr, `setLevel()`, `--verbose` for debug                        |Specified|
|`regex`  |Regular expressions — `/pattern/flags` literal type, `Match` type, module convenience functions             |Specified|
|`path`   |Path manipulation — `join()`, `joinAll()`, decompose, normalise, OS separator constant                      |Specified|
|`math`   |Maths — sqrt, pow, log, trig, random, constants `pi`/`e`/`tau`                                              |Specified|
|`formatAs`|Output formatting — collection-to-string terminators: `table()`, `list()`, `csv()`. Chained form: `x.formatAs.table()`|Specified|
|`guid`   |GUID generation — v4 random, v7 time-ordered, v5 deterministic; parsing, well-known namespaces               |Specified|

**Calling convention.** Every function and method in this reference is called as a
script's own functions are (D-446): positional arguments first, then any defaulted
parameter by name, in any order. A parameter shown with `= value` in a signature has a
default and may be named; one without is positional only. The rules and their
diagnostics are in `grob-language-fundamentals.md` §12.2.

There is one exception. `formatAs.table`'s `columns` is always written by name,
`formatAs.table(columns: [...])`, though its signature shows no default. The compiler
resolves it, not a signature (D-345), and it cannot be passed positionally.

-----

## First-Party Plugins — Explicit Import Required

```grob
import Grob.Http   // http.* and auth.* both available — auth is a sub-namespace, not a separate plugin
```

Install once:

```bash
grob install Grob.Http
```

|Module       |Purpose                                                                                                               |
|-------------|----------------------------------------------------------------------------------------------------------------------|
|`Grob.Http`  |HTTP client — `get()`, `post()`, `put()`, `patch()`, `delete()`, `download()`, `auth.*` sub-namespace, `Response` type|
|`Grob.Crypto`|Checksums and hashing — MD5, SHA256, file integrity                                                                   |
|`Grob.Zip`   |Archive — compress and expand zip archives                                                                            |
|`Grob.Git`   |Git operations — local repo (LibGit2Sharp), AzureDevOps client, GitHub client. Shared types across hosts. **Post-MVP.**|

-----

### `Grob.Http`

```grob
import Grob.Http
// http.* and auth.* both available — auth is a sub-namespace, not a separate install

// GET
response := http.get(url)
response := http.get(url, auth.bearer(token))
response := http.get(url, auth.bearer(token), headers: map<string,string>{ "X-Api-Version": "2024-01-01" })
response := http.get(url, auth.bearer(token), timeoutSeconds: 60)

// POST / PUT / PATCH — body is string; serialise structs with json.encode() first
body     := json.encode(myStruct)
response := http.post(url, body)
response := http.post(url, body, auth.bearer(token))
response := http.put(url, body, auth.bearer(token))
response := http.patch(url, body, auth.bearer(token))

// DELETE — no body
response := http.delete(url, auth.bearer(token))

// File download — streaming to disk, throws NetworkError on non-2xx
http.download(url, `C:\downloads\file.zip`)
http.download(url, `C:\downloads\file.zip`, auth.bearer(token))
http.download(url, `C:\downloads\file.zip`, auth.bearer(token), timeoutSeconds: 120)

// Response
response.statusCode    // int — 200, 404, 500 etc.
response.isSuccess     // bool — true if 200–299
response.headers       // map<string, string> — keys normalised to lowercase
response.asText()      // → string
response.asJson()      // → json.Node  (throws JsonError if not valid JSON)

// Auth helpers
auth.bearer(token: string): AuthHeader
auth.basic(username: string, password: string): AuthHeader
auth.apiKey(key: string, headerName: string = "X-Api-Key"): AuthHeader
```

Full signatures:

```
http.get(url: string, auth: AuthHeader? = nil, headers: map<string,string>? = nil, timeoutSeconds: int = 30): Response
http.post(url: string, body: string, auth: AuthHeader? = nil, headers: map<string,string>? = nil, timeoutSeconds: int = 30): Response
http.put(url: string, body: string, auth: AuthHeader? = nil, headers: map<string,string>? = nil, timeoutSeconds: int = 30): Response
http.patch(url: string, body: string, auth: AuthHeader? = nil, headers: map<string,string>? = nil, timeoutSeconds: int = 30): Response
http.delete(url: string, auth: AuthHeader? = nil, headers: map<string,string>? = nil, timeoutSeconds: int = 30): Response
http.download(url: string, dest: string, auth: AuthHeader? = nil, timeoutSeconds: int = 30): void
```

`body` is `string`. To send a struct as JSON: `json.encode(myStruct)` first. This keeps
`Grob.Http` independent of the `json` module — it handles bytes over the wire, not
type serialisation.

`headers` is `map<string, string>`. Constructable dynamically — unlike anonymous structs,
maps can be built at runtime.

Response header keys are normalised to lowercase. HTTP/2 mandates lowercase; HTTP/1.1
is case-insensitive. Normalising eliminates the class of bug where `headers["Content-Type"]`
and `headers["content-type"]` return different results.

`http.download()` throws `NetworkError` on non-2xx. A download that gets a 404 has not
downloaded anything useful — treating it as a successful-but-inspect response would require
the caller to check `isSuccess` and then delete a garbage file. All other functions return
`Response` and leave `isSuccess` inspection to the caller — 404 is a legitimate expected
result in many API workflows.

`AuthHeader` is an opaque type. The type checker knows it as `Grob.Http.AuthHeader`
and only `http.*` functions accept it. Not constructable directly. `toString()` returns
`"[AuthHeader]"` — the credential is never exposed, including under `--verbose`.

-----

### `Grob.Crypto` — Shape

```grob
import Grob.Crypto

// File hashing — streams internally, never loads full file into memory
hash := crypto.sha256File(`C:\releases\tool.zip`)   // lowercase hex string
hash := crypto.md5File(`C:\releases\tool.zip`)       // lowercase hex string

// String hashing (UTF-8 encoded)
hash := crypto.sha256("some-value")   // lowercase hex string
hash := crypto.md5("some-value")      // lowercase hex string

// Verification — constant-time comparison, names the intent
ok := crypto.verifySha256(`C:\releases\tool.zip`, expected_hash)   // bool
ok := crypto.verifyMd5(`C:\releases\tool.zip`, expected_hash)      // bool
```

All hex output is **lowercase**. File functions stream internally — never load the
full file into memory. Verify functions compare in constant time — useful for
published hash verification (downloaded files, release artifacts).

SHA-1, SHA-512, HMAC, byte array output — all post-MVP.

-----

### `Grob.Zip`

```grob
import Grob.Zip

// Create archive from a directory path
zip.create("archive.zip", `C:\Reports`)
zip.create("archive.zip", `C:\Reports`, overwrite: true)

// Create archive from a File object (file or directory)
folder := fs.list(`C:\Projects`).filter(f => f.isDirectory).first()
zip.create("archive.zip", folder)

// Create archive from an explicit list of file paths
zip.create("bundle.zip", ["config.json", "data.csv", "readme.txt"])

// Create from a File[] — convert to string[] first
files := fs.list(`C:\Reports`).filter(f => f.extension == ".csv")
zip.create("csvs.zip", files.select(f => f.path))

// Extract to a directory
zip.extract("archive.zip", `C:\Output`)
zip.extract("archive.zip", `C:\Output`, overwrite: true)

// List entries without extracting
entries := zip.list("archive.zip")
for entry in entries {
    print("${entry.name}  ${entry.size} bytes")
}
```

Full signatures:

```
zip.create(dest: string, source: string, overwrite: bool = false): void
zip.create(dest: string, source: File, overwrite: bool = false): void
zip.create(dest: string, source: string[], overwrite: bool = false): void
zip.extract(archive: string, dest: string, overwrite: bool = false): void
zip.list(archive: string): ZipEntry[]
```

`overwrite: false` (default) throws `IoError` if the destination archive or any
extracted file already exists. `overwrite: true` replaces silently — consistent with
`fs.copy()` and `fs.move()`.

When source is a `File` object, `file.path` is extracted internally. If `file.isDirectory`
is true the directory and its contents are archived; if false the single file is archived.
There is no `File[]` overload — convert with `.select(f => f.path)` to get `string[]`.

`zip.list()` reads the zip central directory only — it does not extract or load entry
data into memory. Safe on large archives.

Password-protected zips are post-MVP. All failures throw `IoError`.

-----

### Community Plugins — Explicit Import Required

Any C# class library implementing `IGrobPlugin`. Published to NuGet tagged `grob-plugin`.
Loaded via `import` after `grob install`. The `import` lines are the dependency manifest.

```grob
import AcmeCorp.Xml           // alias: xml.*
import AcmeCorp.Xml as parser // explicit alias — collision resolution only
```

-----

### `env` Module

```grob
// Hard fail with clear error message if missing or empty
PAT := env.require("ADO_PAT")

// Nil-safe with default
days := env.get("STALE_DAYS")?.toInt() ?? 30

// Check without retrieving
if (env.has("CI")) {
    log.info("Running in CI mode")
}

// Set for current process only — does not persist
env.set("MY_VAR", "value")

// Inspect the full environment
all := env.all()
for k, v in all {
    print("${k}=${v}")
}
```

Full signatures:

```
env.get(key: string): string?
env.require(key: string): string
env.set(key: string, value: string): void
env.has(key: string): bool
env.all(): map<string, string>
```

`env.get()` returns `string?` — nil if not set. `env.require()` returns `string` —
never nil; throws `LookupError` if the variable is absent or empty. Error message
names the missing variable. `env.has()` returns false for both absent and empty
variables — an empty env var is functionally absent for scripting purposes.
`env.set()` is process-scoped only: modifies the current process environment block,
does not persist across script invocations, does not write to the registry or user
profile. `env.all()` returns a `map<string, string>` of all current process
environment variables.

-----

### `process` Module — Shape (Sketch)

```grob
// Safe form — use when any argument comes from data (the default choice)
// Arguments are never shell-interpolated — prevents command injection
result := process.run("az", ["group", "show", "--name", groupName])
print(result.stdout)
print(result.exitCode)

// Shell form — use when command is a known trusted literal
// Name makes shell involvement explicit
result := process.runShell("az group list")

// Fail fast if command fails
process.runOrFail("git", ["commit", "-m", message])
process.runShellOrFail("az bicep build --file main.bicep")

// Timeout — 0 (default) means infinite. Throws ProcessError on expiry.
result := process.run("az", ["deployment", "wait"], timeout: 300)
result := process.runShell("long-running-command", timeout: 60)
```

Full signatures:

```
process.run(cmd: string, args: string[], timeout: int = 0): ProcessResult
process.runShell(cmd: string, timeout: int = 0): ProcessResult
process.runOrFail(cmd: string, args: string[], timeout: int = 0): ProcessResult
process.runShellOrFail(cmd: string, timeout: int = 0): ProcessResult
```

Returns a `ProcessResult` type with `stdout: string`, `stderr: string`, `exitCode: int`.

`timeout: int = 0` — seconds. `0` means infinite (runs until the process completes
or the OS kills it). On timeout expiry, throws
`ProcessError("Process timed out after {n} seconds: {cmd}")`.

`process.run()` is the primary form — the safe path has the shorter name. Use it
whenever any argument comes from data (user input, API responses, file content,
environment variables). `process.runShell()` is available for full command strings
where shell interpretation is intentional. The distinction is documented prominently.

-----

### `json` Module

```grob
// File input — primary pattern
repos := json.read("repos.json").mapAs<Repo>()

// File output
json.write("results.json", results)

// Parse a string (e.g. process output, API response body)
node := json.parse(someString)

// Serialise a value to JSON string — inverse of parse()
body := json.encode(myStruct)
response := http.post(url, body, auth.bearer(token))

// Pipeline entry/exit — stdin/stdout for genuine pipeline composition
repos := json.stdin().mapAs<Repo>()
json.stdout(results)

// Navigate a node
name  := node["name"].asString()
items := node["items"].asArray()
count := node["missing"]?.asInt() ?? 0   // nil-safe — missing key returns nil

// Type predicates before accessing
if (node["value"].isArray) {
    items := node["value"].asArray()
}
```

Full module signatures:

```
json.read(path: string): json.Node
json.write(path: string, value: T, compact: bool = false): void
json.parse(content: string): json.Node
json.encode(value: T, compact: bool = false): string
json.stdin(): json.Node
json.stdout(value: T, compact: bool = false): void
```

`json.write()` and `json.encode()` default to pretty-printed output (indented,
human-readable). Pass `compact: true` for single-line output with no whitespace —
suited for pipeline output and machine-to-machine communication. `json.stdout()`
follows the same convention.

`json.read()` and `json.write()` are the primary forms — file-based, no shell piping
required. `json.stdin()` and `json.stdout()` exist for genuine pipeline composition
(agent hooks, CI stages). `json.encode()` is the inverse of `json.parse()` — use it
to serialise typed values and anonymous structs to JSON strings before passing to
`http.post()` or writing to a template. Examples lead with file-read; stdin shown as
the pipeline variant.

`json.Node` indexer `node["key"]` returns `json.Node?` — nil for missing keys, never
throws. Use `?.` chaining and `??` defaults for nil-safe traversal. Accessor methods
(`asString()`, `asInt()`, `asFloat()`, `asBool()`, `asArray()`) throw `JsonError` if
the node is the wrong type — check `isString`, `isArray` etc. first when the shape is
uncertain. `mapAs<T>()` throws `JsonError` on shape mismatch.

-----

### `date` Module — Shape

```grob
// Current moment
now   := date.now()           // date and time
today := date.today()         // date only, time zeroed

// Construction
d := date.of(2026, 4, 5)
t := date.ofTime(2026, 4, 5, 14, 30, 0)

// Parsing — pattern is an optional trailing argument (D-358/D-364)
d := date.parse("2026-04-05")               // ISO 8601 default
d := date.parse("05/04/2026", "dd/MM/yyyy") // explicit pattern

// Formatting
d.toIso()                     // "2026-04-05"
t.toIsoDateTime()             // "2026-04-05T14:30:00+01:00" — the local offset (UK, BST)
t.toUtc().toIsoDateTime()     // "2026-04-05T13:30:00Z" — Z is written only for UTC
d.format("dd MMM yyyy")       // "05 Apr 2026"
t.format("dd/MM/yyyy HH:mm")  // "05/04/2026 14:30"

// Arithmetic — D-354: no per-unit minus* methods; a negative n subtracts, uniformly
d.addDays(7)
d.addDays(-30)
d.addMonths(3)
d.addHours(2)
d.addMinutes(30)

// Comparison — operators and methods. Both ordering (D-354: LessDate/GreaterDate)
// and equality (D-357/D-367: EqualDate) compare the underlying instant, matching
// .NET DateTimeOffset's own operator semantics — two values of the same instant at
// different offsets (e.g. d and d.toUtc()) are equal, and neither less nor greater,
// so trichotomy holds. The offset-sensitive EqualsExact variant is not exposed.
d1 < d2
d1 > d2
d1 == d2
d.isBefore(other)
d.isAfter(other)

// Components — all properties, no ()
d.year
d.month
d.day
d.hour
d.minute
d.second
d.dayOfWeek    // "Monday" etc
d.dayOfYear

// Unix epoch
d.toUnixSeconds()
d.toUnixMillis()
date.fromUnixSeconds(epoch)
date.fromUnixMillis(epoch)

// Timezone and UTC
d.toUtc()
d.toLocal()
d.toZone("Europe/London")
d.utcOffset    // minutes as int

// Date/time extraction (D-354)
d.toDateOnly()   // time zeroed, date and offset kept
d.toTimeOnly()   // time kept, date anchored to the Unix epoch (1970-01-01)

// Interval computation — instant-based (D-357/D-367): whole 86,400-second periods
// between the two instants, not calendar days counted in either operand's own offset.
created.daysUntil(date.today())   // positive if today is later
date.today().daysSince(created)   // same result, different direction
```

**`date.parse(value: string, pattern: string = ""): date`** parses `value`. `pattern` has
a default (D-358), so it may be omitted, passed positionally or named
(`date.parse(s, pattern: "dd/MM/yyyy")`); its name is a contract and does not change.
`value` is required and is documentation only.

**Timezone conventions:**

- `date.now()` and `date.today()` return local time.
- `date.of()` and `date.ofTime()` construct local time values.
- `date.parse()` with no pattern argument (or an empty one) parses ISO 8601 and
  preserves the timezone from the string. A string with no timezone offset is
  interpreted as local time. A non-empty pattern parses via an exact match instead.
- Use `toUtc()`, `toLocal()`, `toZone()` to convert between timezones.
- `date.fromUnixSeconds()` and `date.fromUnixMillis()` return UTC values.

-----

### `formatAs` Module

```grob
// Table output — auto-columns from struct fields, returns string
print(results.formatAs.table())

// Table output — explicit column selection and ordering
print(results.formatAs.table(columns: ["repo", "staleCount", "asOf"]))

// List output — one field per line, key: value — for single-record detail
print(item.formatAs.list())

// CSV output — comma-delimited, header row included
print(results.formatAs.csv())

// Typical pattern — filter, project, format, print
print(
    results
        .filter(r => r.staleCount > 0)
        .select(r => #{ repo: r.repo, stale: r.staleCount, asOf: r.asOf })
        .formatAs.table(),
)

// Write formatted output to a file
fs.writeText("report.txt", results.formatAs.table())

// Function form — same result, useful when the collection is not at the tail of a chain
print(formatAs.table(results))
```

Full signatures:

```
formatAs.table(items: T[]): string
formatAs.table(items: T[], columns: string[]): string
formatAs.list(item: T): string
formatAs.csv(items: T[]): string
```

All functions return `string`. The caller decides what to do with it — `print()`,
`log.info()`, `fs.writeText()`, string concatenation, or anything else. There is no
write-to-stdout side effect. Column widths are auto-sized to content. Alignment:
strings left-aligned, numbers right-aligned. Per-column alignment and width control
are post-MVP.

**Chained form.** `<expr>.formatAs.table()`, `<expr>.formatAs.table(columns: [...])`,
`<expr>.formatAs.list()`, `<expr>.formatAs.csv()` are compiler-rewritten to the
equivalent function form (`formatAs.table(<expr>)` etc.) at compile time. The rewrite
is unconditional on receiver shape — `formatAs` is a reserved identifier and cannot
collide with user-declared fields, so there is no fallback or disambiguation
behaviour. The type checker validates that the receiver is assignable to the wrapped
function's parameter type and produces a standard argument-type-mismatch error
otherwise.

`<expr>.formatAs` as a bare access (no following method call) is a compile error:
*"formatAs is a compiler-namespace, not a property. Use .formatAs.table(),
.formatAs.list(), or .formatAs.csv()."*

`<expr>.formatAs.X()` where `X` is not a registered `formatAs` function is a compile
error naming the three valid methods.

**Scalar formatting.** Number and date formatting live on the value as instance
methods, not in this module:

```grob
label := total.format("N2")                // "1,234.56"  — int or float
label := pct.format("P1")                  // "12.3%"
label := d.format("dd MMM yyyy")           // "05 Apr 2026"
```

See the Type Registry entries for `int.format(pattern)`, `float.format(pattern)`, and
`date.format(pattern)`. Pattern strings follow .NET conventions (`"N2"`, `"P1"`,
`"dd MMM yyyy"`, etc.) and are identical across the three types where meaningful.

-----

### `fs` Module — Shape

Files and directories: list, find, read, write, copy, move and delete. The surface
below is fixed by D-445, which completes D-109, D-150 and D-177. Every function
reaches the operating system through `IFileSystem` (D-436).

```grob
// List a directory — files and directories, in a fixed order
entries := fs.list("reports")

// List a directory and everything beneath it
entries := fs.list("reports", recursive: true)

// Find by pattern, beneath a directory
sources := fs.find("src", "**/*.cs")
logs    := fs.find("logs", "2026-*.log")

// One entry, by path
report := fs.info("reports/summary.xlsx")

// Existence checks — never throw
fs.exists("reports/summary.xlsx")       // bool
fs.isFile("reports/summary.xlsx")       // bool
fs.isDirectory("reports")               // bool

// Directory creation
fs.ensureDir("reports/2026/april")      // creates the whole path, no-op if it exists
fs.createDir("reports/new")             // one level, throws IoError if it exists

// Deletion
fs.delete("reports/old.txt")            // a file or an empty directory
fs.deleteRecursive("reports/old")       // a directory and all its contents

// Read
content := fs.readText("config.json")
lines   := fs.readLines("data.txt")     // string[]

// Write
fs.writeText("output.txt", content)     // creates or overwrites
fs.writeLines("output.txt", lines)      // creates or overwrites, one line per element
fs.appendText("run.log", content)       // creates or appends, adds nothing
fs.appendLine("run.log", "finished")    // creates or appends, ends the line

// Copy and move by path — the destination is a path, not a directory
fs.copy("source.txt", "backup/source.txt")
fs.copy("source.txt", "backup/source.txt", overwrite: true)
fs.move("source.txt", "archive/2026/source.txt", ensureDir: true)
```

**Module functions (18):**

| Function | Returns | Notes |
|----------|---------|-------|
| `fs.list(dir: string, recursive: bool = false)` | `File[]` | Every entry in `dir`. See *Listing* |
| `fs.find(dir: string, pattern: string)` | `File[]` | Entries beneath `dir` that match `pattern`. See *Patterns* |
| `fs.info(path: string)` | `File` | The entry at `path`, a file or a directory |
| `fs.exists(path: string)` | `bool` | True if `path` is a file or a directory |
| `fs.isFile(path: string)` | `bool` | True if `path` is a file |
| `fs.isDirectory(path: string)` | `bool` | True if `path` is a directory |
| `fs.ensureDir(path: string)` | `void` | Creates the directory and any missing parents. No-op if it exists |
| `fs.createDir(path: string)` | `void` | Creates one directory. Its parent must exist and it must not |
| `fs.delete(path: string)` | `void` | Deletes a file or an empty directory |
| `fs.deleteRecursive(path: string)` | `void` | Deletes a directory and everything beneath it |
| `fs.readText(path: string)` | `string` | The whole file as text |
| `fs.readLines(path: string)` | `string[]` | The file as lines, without terminators |
| `fs.writeText(path: string, content: string)` | `void` | Creates or overwrites |
| `fs.writeLines(path: string, lines: string[])` | `void` | Creates or overwrites. Each element is written followed by `\n` |
| `fs.appendText(path: string, content: string)` | `void` | Creates or appends. Writes `content` and nothing else |
| `fs.appendLine(path: string, line: string)` | `void` | Creates or appends. Writes `line` followed by `\n` |
| `fs.copy(src: string, dest: string, overwrite: bool = false, ensureDir: bool = false)` | `void` | Copies a file to the path `dest` |
| `fs.move(src: string, dest: string, overwrite: bool = false, ensureDir: bool = false)` | `void` | Moves a file or a directory to the path `dest` |

**The `File` type.** `fs.list`, `fs.find` and `fs.info` return `File` values. `File` is
a built-in type registered by the `fs` stdlib plugin at startup — the type checker
knows its full shape, and an undefined property or method on a `File` is a compile
error. A `File` describes a file or a directory; `isDirectory` says which.

```grob
file := fs.info("reports/report_2026.xlsx")

file.name        // "report_2026.xlsx"
file.path        // absolute: `C:\work\reports\report_2026.xlsx` on Windows,
                 //           "/home/chris/work/reports/report_2026.xlsx" on Linux
file.directory   // the parent directory, absolute
file.extension   // ".xlsx" — always lowercased, always includes the dot
file.size        // 204800 — bytes; 0 for a directory
file.modified    // date — last write time, local
file.created     // date — creation time, local; see Platform differences
file.isDirectory // false

// rename, moveTo and copyTo return the new entry; delete returns nothing.
// Each step below works on the entry the step before it returned.
renamed  := file.rename("report_2025.xlsx")
archived := renamed.moveTo("archive/2026", ensureDir: true)
copy     := archived.copyTo("backup", overwrite: true)
archived.delete()
```

**A `File` is a snapshot.** It records the entry as it was when the value was
produced, and nothing changes it afterwards — not a later change on disk and not its
own methods. `rename`, `moveTo` and `copyTo` return a new `File` for the entry they
produced and leave the receiver as it was, so after `file.rename("b.txt")` the value
`file.name` is still the old name, and `file` no longer names anything on disk.

**A `File` method acts on a path.** It acts on whatever is at the `File`'s `path` when
it is called, exactly as the same call by path would: `file.delete()` is
`fs.delete(file.path)`. Grob does not track the identity of an entry. If nothing is at
that path any more, the method throws `IoError`. If the entry has been replaced by
another at the same path, the method acts on the replacement.

**Paths.** A relative path resolves against the current directory, the same one
`path.resolve` uses. It does not resolve against the script's location. `File.path`
and `File.directory` are always absolute and use the platform's separator.

Every path argument is normalised as `path.normalise` does before it is used, so `/`
and `\` both separate on both platforms and `reports\2026` names the same place on
Windows and Linux. The same holds for the paths `json` and `csv` read and write.

One consequence is specific to Linux, where `\` is a legal character in a name. The
rule is this: **the standard library never returns, and never acts on, a path with a
component that contains `\`.** Such a path, passed back as an argument, would be
normalised into the path of a different entry — a file named `..\..\x` would read as a
path two directories up — so no value is ever made that could be mistaken for one.
What follows from the rule:

- No path argument can name such an entry.
- `fs.list`, `fs.find` and `fs.info` never return a `File` for such an entry, or for
  anything beneath a directory with such a name. A recursive listing and a `**` do not
  descend into one.
- If the current directory itself lies beneath such a name, a call that resolves a
  relative path throws `IoError`. This is the script's own starting point, not
  something found on the way, so it is reported, not skipped.
- `fs.deleteRecursive` still removes such an entry along with the directory that
  holds it, and `fs.delete` on a directory that holds one reports that the directory
  is not empty.

**Listing.** `fs.list` returns an array, built in full before it returns, so a loop
may move, rename or delete the entries it is walking. It includes files and
directories, and every entry the operating system reports, with the one exception
above: nothing is left out for
being hidden or for having a name that starts with a dot. The order is the same on
both platforms: the entries of a directory are in ordinal order of `name`, and in a
recursive listing each directory is followed at once by its own contents. A link to a
directory is listed as an entry and is not descended into. On Linux, a directory whose
name contains `\` is neither listed nor descended into (see *Paths*).

**Patterns.** `fs.find(dir, pattern)` returns the entries beneath `dir` whose path
relative to `dir` matches `pattern`, in the order `fs.list` would give them. No match
is an empty array, not an error.

- A pattern is segments separated by `/` or `\`. Both separate on both platforms.
- `*` matches any run of characters within one name, including none.
- `?` matches exactly one character within one name.
- `**`, as a whole segment, matches any number of directories, including none. As
  the last segment it matches every entry beneath that point.
- Every other character matches itself. There are no character classes, no braces
  and no escape character.
- Matching ignores case on both platforms, as `File.extension` does.
- A wildcard matches a name that starts with a dot.
- No segment descends into a link to a directory, neither `**` nor a literal name. A
  link beneath `dir` matches as an entry only. `dir` itself may be a link, as it may
  for `fs.list`.
- On Linux, an entry whose name contains `\` never matches, and nothing beneath a
  directory with such a name is searched (see *Paths*).
- `dir` is never read as a pattern, so a directory name taken from a parameter or
  from another program's output cannot change what the pattern means.
- Only the directories a pattern can still match are read: `fs.find("src", "**/*.cs")`
  never opens a sibling of `src`.

An empty pattern, a rooted pattern, a `..` segment and a `**` that is not a whole
segment each throw `ParseError` (E5702), as a bad pattern does in `regex.compile`.

**Reading and writing:**

- `fs.readText()` reads as UTF-8. If a BOM (byte order mark) is present, it is
  consumed and the encoding is detected from it (UTF-8, UTF-16LE, UTF-16BE). If
  no BOM is present, UTF-8 is assumed. No encoding parameter in v1.
- `fs.readLines()` follows the same encoding rules. Lines are split on `\n` and
  `\r\n`, and the returned strings do not include the terminator. A terminator at
  the end of the file does not produce an empty last element.
- Every write is UTF-8 without a BOM, on both platforms. No encoding parameter in v1.
- `fs.writeLines()` and `fs.appendLine()` end each line with `\n` on both
  platforms. `fs.readLines()` reads either terminator, so lines written this way read
  back as they were written, provided no line itself contains a terminator. A line is
  written as given: an element that contains `\n` becomes more than one line in the
  file.
- `fs.writeText()` and `fs.appendText()` write the string as given and add nothing.
- A write does not create a missing parent directory. Call `fs.ensureDir` first.

**Copy and move:**

- `overwrite: false` is the default. If the destination exists the call throws
  `IoError` and changes nothing (D-150). `overwrite: true` replaces a file; it never
  replaces a directory.
- `ensureDir: false` is the default. If the destination's directory does not exist
  the call throws `IoError`. `ensureDir: true` creates it first, as `fs.ensureDir`
  would. For `fs.copy` and `fs.move` that is the parent of `dest`; for `moveTo` and
  `copyTo` it is `destDir` itself.
- `fs.move` and `File.moveTo` accept a directory. `fs.copy` and `File.copyTo` refuse
  one in v1: copying a tree is not specified.
- `File.rename(newName)` takes a name, not a path.

**Delete.** Two levels by design: `fs.delete()` refuses a non-empty directory and
throws `IoError`; `fs.deleteRecursive()` makes the destructive intent explicit at the
call site. Both throw `IoError` if the path does not exist — a delete that finds
nothing to delete is reported, not swallowed. `fs.deleteRecursive()` removes a link
it meets and never follows it to delete the target's contents.

**Failures.** Every failure is an `IoError`, except a bad pattern.

| Failure | Code |
|---------|------|
| The path does not exist, or a parent directory of a path being written does not | E5301 |
| The operating system refused permission | E5302 |
| A directory where a file is needed: `fs.readText`, `fs.copy` | E5303 |
| A file where a directory is needed: `fs.list`, `fs.find`, `fs.ensureDir`, `fs.deleteRecursive` | E5304 |
| The destination exists and `overwrite` is false; `fs.createDir` on an existing path | to be minted by the `fs` increment (R-52) |
| `fs.delete` on a directory that is not empty | to be minted by the `fs` increment (R-52) |
| Anything else | E5305 |

`fs.exists`, `fs.isFile` and `fs.isDirectory` never throw. Where the answer cannot be
determined — permission refused on a parent, for one — they return false.

**Platform differences.** The functions, their results and their errors are the same
on Windows and Linux (D-442). What differs is the file system beneath them, and it
differs in four places: the separator in `File.path` and `File.directory`; whether
two names that differ only in case are one entry or two; a Linux name that contains
`\`, which the standard library does not return (see *Paths*); and `File.created`, which
is the creation time where the file system records one. What `created` holds on a
Linux file system that records none is verified by the `fs` increment and stated
here before `fs` ships (R-53).

-----

### `guid` Module — Shape

```grob
// Generation
id := guid.newV4()                                              // random
id := guid.newV7()                                              // time-ordered (RFC 9562)
id := guid.newV5(guid.namespaces.url, rgId, "storage", env)    // deterministic, variadic names

// Well-known namespaces (RFC 4122)
guid.namespaces.dns   // 6ba7b810-9dad-11d1-80b4-00c04fd430c8
guid.namespaces.url   // 6ba7b811-9dad-11d1-80b4-00c04fd430c8
guid.namespaces.oid   // 6ba7b812-9dad-11d1-80b4-00c04fd430c8

// Parsing
id := guid.parse("550e8400-e29b-41d4-a716-446655440000")   // throws ParseError if invalid
id := guid.tryParse(someString)                              // returns nil if invalid

// Sentinel
empty := guid.empty   // 00000000-0000-0000-0000-000000000000

// Instance properties
id.version    // int — 4, 5 or 7 when generated; a parsed GUID's own version; 0 for guid.empty
id.isEmpty    // bool — true if all zeros

// String representation — canonical form is lowercase with hyphens
id.toString()         // "550e8400-e29b-41d4-a716-446655440000"
id.toUpperString()    // "550E8400-E29B-41D4-A716-446655440000" — Azure ARM endpoints
id.toCompactString()  // "550e8400e29b41d4a716446655440000"     — storage names, keys

// Uppercase-no-hyphen: compose when needed
id.toCompactString().upper()   // "550E8400E29B41D4A716446655440000"

// Azure storage account name from deterministic GUID
storageName := "sa${storageId.toCompactString()}"

// String interpolation calls toString() implicitly
log.info("Resource ID: ${myGuid}")

// Comparison
id1 == id2
id1 != id2

// Map key pattern (v1 — keys must be string)
tags := map<string, string>{
    "storageId": storageId.toString(),
}
```

`guid` is a core module — auto-available, no import required. `guid` is a primitive
type distinct from `string`. `guid == string` is a compile error.

`guid.newV5()` takes variadic `name: string...` segments — concatenated before hashing.
Same inputs always produce the same GUID. This mirrors Bicep's `guid()` function for
idempotent Azure resource naming.

See D-149 for the full guid module decision (type semantics, excluded versions,
compile-time literal validation, map-key constraint in v1).

-----

### `math` Module

No import required. Available in every script.

```grob
// Constants
math.pi    // → float   3.141592653589793
math.e     // → float   2.718281828459045
math.tau   // → float   6.283185307179586

// Powers and roots
math.sqrt(9.0)            // → float  3.0
math.pow(2.0, 10.0)       // → float  1024.0

// Logarithms
math.log(math.e)          // → float  1.0     (natural log, base e)
math.log10(100.0)         // → float  2.0     (base 10)

// Trigonometry — all angles in radians
math.sin(math.pi / 2.0)   // → float  1.0
math.cos(0.0)             // → float  1.0
math.tan(math.pi / 4.0)   // → float  ~1.0
math.asin(1.0)            // → float  ~1.5708 (pi/2)
math.acos(1.0)            // → float  0.0
math.atan(1.0)            // → float  ~0.7854 (pi/4)
math.atan2(1.0, 1.0)      // → float  ~0.7854 (pi/4)

// Angle conversion
math.toRadians(180.0)     // → float  ~3.1416 (pi)
math.toDegrees(math.pi)   // → float  180.0

// Random
math.random()             // → float  uniform in [0.0, 1.0)
math.randomInt(1, 6)      // → int    uniform in [min, max] inclusive
math.randomSeed(42)       // → void   set deterministic seed for reproducible runs
```

Full signatures:

```
math.sqrt(n: float): float
math.pow(base: float, exp: float): float
math.log(n: float): float
math.log10(n: float): float
math.sin(radians: float): float
math.cos(radians: float): float
math.tan(radians: float): float
math.asin(n: float): float
math.acos(n: float): float
math.atan(n: float): float
math.atan2(y: float, x: float): float
math.toRadians(degrees: float): float
math.toDegrees(radians: float): float
math.random(): float
math.randomInt(min: int, max: int): int
math.randomSeed(seed: int): void
```

**No duplication of type-level functions.** `abs`, `floor`, `ceil`, `round`, `truncate`,
`min`, `max` and `clamp` deliberately do **not** live on `math`. They live on the
type registry as instance methods or static utilities (D-070, D-071):

|Operation               |Lives on                |Example                        |
|------------------------|------------------------|-------------------------------|
|Absolute value          |Instance method         |`(-5).abs()`, `(-3.14).abs()`  |
|Round to integer        |Instance method on float|`(3.5).round()` → `int`        |
|Round to N decimals     |Instance method on float|`(3.14159).roundTo(2)` → `float` (D-368: renamed from the overloaded `round(decimals)`) |
|Floor                   |Instance method on float|`(3.7).floor()` → `int`        |
|Ceil                    |Instance method on float|`(3.2).ceil()` → `int`         |
|Truncate                |Instance method on float|`(3.9).toInt()` — truncates    |
|Min of two values       |Static on type          |`int.min(a, b)`, `float.min(a, b)`|
|Max of two values       |Static on type          |`int.max(a, b)`, `float.max(a, b)`|
|Clamp                   |Static on type          |`int.clamp(v, lo, hi)`         |

The rule (D-071) is one rule, two halves: conversions and operations on a value live on
the source type; functions with no receiver live on the type namespace. `math` is the
home for things that are neither — pure mathematical functions of one or two values
that have no natural receiver. `math.sin(angle)` reads as one function call; rewriting it
as `angle.sin()` would obscure that the operation belongs to mathematics rather than to
the angle.

**Logarithm bases.** Only natural log (`math.log`) and base-10 (`math.log10`) ship in v1.
Base-2 logarithm is the obvious next addition, but it is not in v1 — use
`math.log(n) / math.log(2.0)` if needed. The omission is deliberate: v1 ships a small
core, `log2` adds nothing that the existing functions cannot express.

**Random numbers.** `math.random()` returns a uniform `float` in `[0.0, 1.0)`.
`math.randomInt(min, max)` returns a uniform `int` in `[min, max]` — inclusive on both
ends, which is the natural shape for dice rolls and array index selection.
`math.randomSeed(seed)` sets a deterministic seed for the random number generator;
subsequent calls to `math.random()` and `math.randomInt()` produce a reproducible
sequence. `randomSeed` is for testing and replay scenarios — without it, the generator
is seeded from the system clock at first use. The PRNG is per-script-execution: there
is no shared global state that survives the VM exit. v1 ships `Random` in modular
form only (no `random` module separate from `math`); the population size of random-related
functions does not justify its own namespace yet.

**`ArithmeticError` throw sites.** The following `math` operations throw `ArithmeticError`
on a domain violation rather than returning a non-finite value:

- `math.sqrt(x)` where `x < 0`.
- `math.log(x)`, `math.log10(x)` where `x <= 0`.
- `math.asin(x)`, `math.acos(x)` where `x < -1.0` or `x > 1.0`.

Other functions follow IEEE 754 semantics without throwing: `math.pow(0.0, -1.0)`
produces `+Infinity`; `math.pow(-2.0, 0.5)` produces `NaN`; `math.tan(math.pi / 2.0)`
produces a very large finite value (the singularity does not coincide with a representable
double); `math.atan2(0.0, 0.0)` returns `0.0`; arithmetic on `NaN` or `±Infinity` produces
`NaN` or `±Infinity` per IEEE 754. The distinction is between *domain errors that are
always wrong* (square root of a negative number, arcsine of 2.0) and *operations that
have a defined IEEE 754 result the caller might legitimately want* (such as detecting
overflow via `+Infinity`).

The rationale is consistent with the broader integer arithmetic rule (D-278, D-284):
Grob does not silently propagate domain errors as `NaN`. A script that passes a
negative value to `math.sqrt` has a logic error and should hear about it. If the
calling code genuinely needs to handle the case, it checks the value before the call:

```grob
if (value >= 0.0) {
    result := math.sqrt(value)
}
```

Standard floating-point `NaN` and `±Infinity` values that arrive from earlier IEEE 754
arithmetic propagate silently through subsequent operations. Only the initial
domain-error throw is explicit. The distinction: if you called `math.sqrt` knowing the
input might be negative, that is a detectable precondition violation and should throw.
If you are propagating a `NaN` that arrived from an earlier operation, the language does
not interrupt arithmetic mid-chain.

-----

### `regex` Module — Shape

```grob
// A literal is a Regex value — validated at compile time (E0602), compiled once per site
datePattern := /^\d{4}-\d{2}-\d{2}$/
levels      := /\b(?<level>ERROR|WARN)\b/i

// Regex methods
ok    := levels.isMatch(line)                        // bool — no Match allocated
first := levels.match(line)                          // Match? — first match or nil
all   := levels.matchAll(text)                       // Match[] — every non-overlapping match
one   := levels.replace(line, `[$1]`)                // first match; .NET replacement syntax
every := levels.replaceAll(text, `[${level}]`)       // backtick raw — "${level}" would interpolate
lower := levels.replaceAll(text, m => m.value.lower())   // function form — computed replacement
parts := /\s*,\s*/.split(csvLine)                    // string[]

// Regex properties
levels.pattern    // string — "\b(?<level>ERROR|WARN)\b"
levels.flags      // string — "i"
levels.timeout    // int — seconds; 5 unless set by regex.compile

// Match
if first != nil {
    print(first.value)                       // the matched text
    print(first.index)                       // zero-based position in the input
    print(first.groups[1])                   // groups[0] is the whole match
    print(first.group("level") ?? "none")    // named group; nil if absent or unmatched
}

// A Regex from a run-time string
prefixed := regex.compile("^" + regex.escape(prefix) + `-\d+$`)
slow     := regex.compile(pattern, "i", timeout: 30)    // seconds; 0 means no limit

// One-shot functions — string patterns, compiled on each call, default timeout
regex.isMatch(`^\d+$`, input)                     // bool
regex.match(pattern, input)                       // Match?
regex.matchAll(pattern, input)                    // Match[]
regex.replace(pattern, input, replacement)        // string
regex.replaceAll(pattern, input, replacement)     // string
regex.split(pattern, input)                       // string[]
regex.escape(text)                                // string — every metacharacter escaped
```

`regex` is a core module — auto-available, no import required. `Regex` and `Match` are
named types (D-356); their members are in `grob-type-registry.md`. The literal's grammar —
its body, flags and the rule that tells a regex literal from division — is
`grob-language-fundamentals.md` §8, *Regex literals*.

**Dialect.** .NET regular-expression syntax, passed verbatim: named groups, lookarounds
and backreferences included (D-095). Matching is always culture-invariant. The flags are
`i` (case-insensitive) and `m` (`^` and `$` at line boundaries); other options go inline,
as `(?s)` or `(?x)`. `RegexOptions.NonBacktracking` is not used: it would remove
lookarounds and backreferences (D-432).

**`regex.compile(pattern: string, flags: string = "", timeout: int = 5): Regex`** builds
a `Regex` from a run-time string — the only way to do so, since a literal's pattern is
fixed in the source. A string-literal `pattern` is validated at compile time (E0602); a
pattern or flag that is invalid at run time throws `ParseError`. `timeout` is in seconds,
as `process.run`'s is, and `0` means no limit. A negative `timeout`, or one above .NET's
ceiling of 2,147,483 seconds, also throws `ParseError` (D-440); `process.run` follows the
same rule when it lands. `flags` is reported normalised: deduplicated, `i` before `m`.

**Matching is bounded by default** (D-432). The limit is five seconds unless the
value was built by `regex.compile` with another `timeout`, where `0` removes the limit;
literals and the one-shot functions always use five. Expiry throws `RuntimeError`, naming the operation and the
limit, never the pattern (D-077). The bound turns catastrophic backtracking into an error instead
of a hang.

**Replacements** use .NET's syntax: `$1`, `${name}`, `$$` for a literal `$`. Since `${`
inside a double-quoted string is interpolation, write replacements as single-backtick
raw strings (D-285). The function form takes the `Match` and returns the replacement,
which must be a string; the lambda's parameter is typed `Match`, so its members are
checked (D-443). It is a `Regex` method form only: the one-shot functions take a string.
As in .NET, unnamed groups are numbered before named ones,
so `$1` and `groups[1]` name the first unnamed group when a pattern has both. `groups`
lists every defined group in group-number order without gaps, an explicitly numbered
group such as `(?<2>a)` included (D-440).

**`split`** includes the text of any capture groups in its result, as .NET, JavaScript
and Python do. Use a non-capturing group, `(?:…)`, to split without keeping it.

**Patterns as strings.** Where a parameter takes a pattern as a `string` — the one-shot
functions, `regex.compile`, `@pattern` — a single-backtick raw string is canonical.
String literals are never implicitly patterns (D-095).

See D-089, D-095 and D-432.

-----

## `input()` — Built-in Function

**`input(prompt: string = ""): string`** writes `prompt` to stdout with no trailing
newline, reads one line from stdin and returns it with the newline stripped. It
throws `IoError` if stdin is closed before a line is read.

```grob
name := input("Name: ")
line := input()
line := input(prompt: "Name: ")
```

`input()` is not a module function. It has no namespace and is always available, in
the same category as `print()` and `exit()`. `prompt` has a default, so it may be named
(D-446); its name is a contract and does not change.

-----

## `exit()` — Built-in Function

```grob
exit()     // exit with code 0
exit(0)    // explicit success
exit(1)    // signal failure to calling process

// Typical usage — fail fast after error
try {
    process.runOrFail("az", ["version"])
} catch e {
    log.error("Azure CLI not found.")
    exit(1)
}

// Signal success/failure based on result
if (results.isEmpty) {
    log.warning("No results found.")
    exit(0)
}
```

`exit()` is not a module function — no namespace, always available, same category as
`print()`. Its one optional parameter is an `int`: any other known type, `int?` included, is
E0004 at the argument, and an `int?` that a nil check has narrowed is accepted (D-468). An
argument whose type the checker does not know, such as an untyped lambda parameter, is
accepted and checked when `exit` runs.
When called inside a function, it throws an uncatchable internal `ExitSignal`
that unwinds the entire call stack. The VM catches it at the top level, flushes output
buffers, and terminates with the specified code. It cannot be caught with `try/catch`.

Default exit codes: normal completion → `0`. Unhandled `GrobError` → `1`.

-----

## Conditional Expressions

```grob
// Ternary — two-way inline choices
label  := isActive ? "on" : "off"
prefix := count == 1 ? "item" : "items"

// Switch expression — multi-branch value selection
status := used_pct switch {
    >= crit_percent => "CRITICAL",
    >= warn_percent => "WARNING",
    _               => "OK",
}

// Switch on a value directly
message := http_code switch {
    200 => "OK",
    404 => "Not found",
    500 => "Server error",
    _   => "Unknown",
}

// Switch expression result assigned or passed directly
log.info(http_code switch {
    200 => "Request succeeded",
    _   => "Request failed with code ${http_code}",
})
```

Ternary `? :` for simple two-way choices — familiar to every C#/Go developer, no
ceremony. Switch expression for multi-branch — C# 8 style, each arm is `pattern => value`,
`_` is the catch-all. The type checker enforces exhaustiveness: missing `_` when not all
cases are covered is a compile error. All arms must return the same type — mismatch is a
type error. No `if/else` in expression position — these two forms cover the use cases
without introducing a third syntax.

-----

## Lambdas and Closures

```grob
// Single-expression lambda
files.filter(f => f.extension == ".jpg")
branches.filter(b => !b.name.contains("HEAD"))

// Closure — captures variable from enclosing scope
cutoff := date.today().addDays(-staleDays)
branches.filter(b => date.parse(b.lastCommit) < cutoff)

// Block-body lambda — used when the transformation needs local bindings
raw.split("\n")
    .filter(line => line.length > 0)
    .select(line => {
        parts := line.split("|")
        #{ branch: parts[0], date: parts[1], author: parts[2] }
    })

// Anonymous struct literal in lambda — #{ } not { }
results.select(r => #{ repo: r.name, stale: r.staleCount, asOf: r.asOf })
```

`{ }` after a lambda arrow is always a block body. `#{ }` is always an anonymous struct
literal. The parser never has to guess — no ambiguity.

Multi-parameter lambdas (`(a, b) => ...`) are grammar-supported but no v1 stdlib
method accepts one. The form is reserved for post-MVP extensions (for example, a
hypothetical `zip((a, b) => ...)` or `aggregate((acc, x) => ...)`). `sort` uses the
key-selector form (`sort(x => x.field)`) — see the Type Registry entry.

Closures capture variables from the enclosing scope. The upvalue mechanism follows clox:
while the enclosing function is active, the upvalue holds a reference to the stack slot.
When the enclosing function returns, the value is copied to the heap. Each capturing
lambda becomes a `Closure` object at runtime — a `BytecodeFunction` plus its upvalue array.

-----

*Document updated November 2026 — D-446: calling-convention note added under Core Modules;*
*every defaulted parameter in this reference may be passed by name.*
*Previous: November 2026 — D-445: the `fs` section is rewritten from the April*
*sketch as the surface to build. `fs.find`, `fs.info`, `fs.writeLines` and `fs.appendLine`*
*added, bringing the module to 18 functions; `File.rename`, `moveTo` and `copyTo` return*
*the new `File` and a `File` is a snapshot; copy and move gain `ensureDir`; listing order,*
*pattern rules, failure behaviour and platform differences specified; examples use paths*
*valid on Windows and Linux (D-442).*
*Previous: April 2026 — math module reconciled with D-093: function set restored*
*to 16 functions plus 3 constants (sqrt, pow, log, log10, full trig set including asin/acos/atan/atan2,*
*toRadians, toDegrees, random, randomInt, randomSeed); abs/floor/ceil/round/truncate/min/max/clamp*
*confirmed as type registry members not math members; ArithmeticError throw sites extended to*
*include asin/acos out-of-domain.*
*Previous: pre-implementation review: `json.write()` and `json.encode()`*
*updated with `compact: bool = false` parameter (pretty-printed default);*
*`date` timezone conventions specified (local time default for constructors);*
*`fs.readText()` encoding conventions specified (UTF-8 default, BOM auto-detection);*
*`fs.readLines()` line terminator handling specified.*
*Previous: `Grob.Http` full locked signatures; `Grob.Zip` full spec added;*
*`env` module fully specified (all five functions); `format` module fully specified (returns string, full signatures);*
*`json` module updated with `json.encode()` and `json.Node` detail; Community Plugins section restored.*
*Previous: `guid` module shape added; `Grob.Crypto` shape added;*
*`fs.copy`/`fs.move` updated with `overwrite: bool = false` parameter;*
*`process` module signatures updated with `timeout: int = 0` parameter.*
*Document created April 2026 — extracted from grob-decisions-log.md.*
*Authorised decisions recorded in grob-decisions-log.md.*
*This document is the implementation reference — the decisions log is the authority.*
