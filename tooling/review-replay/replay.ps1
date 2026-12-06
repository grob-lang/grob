<#
.SYNOPSIS
    Replays one review over one corpus PR in an isolated scratch repository.

.DESCRIPTION
    Builds a fresh one-commit repository outside the working tree: the base tree is its
    only commit and the reviewed tree is laid over it and staged, so `git diff HEAD` is
    exactly the PR's diff as CodeRabbit reviewed it. The repository has no other history,
    so the review cannot read the PR's later fixes from the object database, and its path
    sits outside the project, so no per-project memory loads.

    The review runs headless (`claude -p`) with `gh`, web access and MCP servers denied,
    so it cannot read the PR's comments. Its stream is saved, converted to the CodeRabbit
    CLI's NDJSON by `Grob.ReviewReplay convert` and written beside a meta record holding
    the duration and the reported cost. The scratch repository is removed afterwards.

    Before the review runs, the staged file list must equal the files CodeRabbit's review
    says it processed, or the replay stops: a mismatch means the base is wrong.

.EXAMPLE
    pwsh tooling/review-replay/replay.ps1 -Pr 265 -Run baseline-code-review-high

.EXAMPLE
    pwsh tooling/review-replay/replay.ps1 -Pr 229,233,237 -Run baseline-code-review-high
#>
[CmdletBinding()]
param(
    [Parameter(Mandatory)] [int[]] $Pr,
    [Parameter(Mandatory)] [string] $Run,
    [string] $Prompt = '/code-review high',
    [string] $Model = 'opus',
    [string] $Effort = 'high',
    [string] $Corpus = (Join-Path $PSScriptRoot 'corpus.json'),
    [string] $OutRoot = (Join-Path $PSScriptRoot 'runs'),
    [string] $ScratchRoot = (Join-Path ([System.IO.Path]::GetTempPath()) 'grob-review-replay')
)

$ErrorActionPreference = 'Stop'
Set-StrictMode -Version Latest

$repoRoot = (git -C $PSScriptRoot rev-parse --show-toplevel).Trim()
$corpusPrs = (Get-Content $Corpus -Raw | ConvertFrom-Json).prs
New-Item -ItemType Directory -Force $ScratchRoot | Out-Null

function Expand-Tree([string] $sha, [string] $work) {
    $tar = Join-Path $ScratchRoot "$(Split-Path $work -Leaf).tar"
    git -C $repoRoot -c core.autocrlf=false archive --format=tar -o $tar $sha
    if ($LASTEXITCODE -ne 0) { throw "git archive $sha failed." }
    tar -xf $tar -C $work
    if ($LASTEXITCODE -ne 0) { throw "tar failed for $sha." }
    Remove-Item $tar
}

function Invoke-Replay([int] $n) {
    $entry = $corpusPrs | Where-Object { $_.number -eq $n }
    if (-not $entry) { throw "PR #$n is not in $Corpus." }
    $commit = $entry.reviewedCommit
    $base = $entry.base

    # The reviewed commit may only be reachable from the PR's head ref.
    git -C $repoRoot cat-file -e "$commit^{commit}" 2>$null
    if ($LASTEXITCODE -ne 0) { git -C $repoRoot fetch --quiet origin "pull/$n/head" }
    git -C $repoRoot cat-file -e "$commit^{commit}"
    if ($LASTEXITCODE -ne 0) { throw "Commit $commit for PR #$n cannot be fetched." }

    $work = Join-Path $ScratchRoot "$n-$($commit.Substring(0, 8))"
    if (Test-Path $work) { Remove-Item $work -Recurse -Force }
    New-Item -ItemType Directory -Force $work | Out-Null
    try {
        Build-Replay $n $commit $base $entry.selectedFiles $work
    } finally {
        if (Test-Path $work) { Remove-Item $work -Recurse -Force }
    }
}

function Build-Replay([int] $n, [string] $commit, [string] $base, [string[]] $selected, [string] $work) {
    Expand-Tree $base $work
    git -C $work init --quiet
    git -C $work config core.autocrlf false
    git -C $work config user.name 'review-replay'
    git -C $work config user.email 'review-replay@localhost'
    git -C $work add -A
    git -C $work commit --quiet -m "base $base"
    Get-ChildItem $work -Force | Where-Object Name -ne '.git' | Remove-Item -Recurse -Force
    Expand-Tree $commit $work
    git -C $work add -A

    $staged = @(git -C $work -c core.quotepath=false diff --cached --name-only | Sort-Object)
    $expected = @($selected | Sort-Object)
    if (Compare-Object $staged $expected -SyncWindow 0) {
        throw "PR #${n}: the staged diff ($($staged.Count) files) is not the $($expected.Count) files CodeRabbit reviewed; the base is wrong."
    }

    $outDir = Join-Path $OutRoot $Run
    New-Item -ItemType Directory -Force $outDir | Out-Null
    $stream = Join-Path $ScratchRoot "$Run-$n.stream.jsonl"

    $allowed = @('Read', 'Grep', 'Glob', 'Agent', 'Task', 'Skill', 'TodoWrite', 'ReportFindings',
        'Bash(git diff:*)', 'Bash(git log:*)', 'Bash(git show:*)', 'Bash(git status:*)',
        'Bash(git blame:*)', 'Bash(git ls-files:*)', 'Bash(git grep:*)')
    $denied = @('Bash(gh:*)', 'WebFetch', 'WebSearch', 'Bash(curl:*)', 'Bash(coderabbit:*)')

    $started = Get-Date
    Push-Location $work
    try {
        claude -p $Prompt --model $Model --effort $Effort --output-format stream-json --verbose `
            --permission-mode dontAsk --setting-sources project --strict-mcp-config `
            --no-session-persistence --allowedTools @allowed --disallowedTools @denied |
            Set-Content -Path $stream -Encoding utf8
        $claudeExit = $LASTEXITCODE
    } finally {
        Pop-Location
    }
    # A failed run can still have written a result event; never convert it as complete.
    if ($claudeExit -ne 0) { throw "claude exited $claudeExit for PR #$n; the stream is kept at $stream." }
    $elapsed = (Get-Date) - $started

    $ndjson = Join-Path $outDir "$n.ndjson"
    dotnet run --project (Join-Path $repoRoot 'tooling/Grob.ReviewReplay') -- `
        convert --stream $stream --out $ndjson --meta (Join-Path $outDir "$n.meta.json") `
        --pr $n --commit $commit --base $base --mode headless --seconds ([int]$elapsed.TotalSeconds) `
        --prompt $Prompt --model $Model --effort $Effort
    if ($LASTEXITCODE -ne 0) { throw "convert failed for PR #$n; the stream is kept at $stream." }
    Write-Output "PR #$n replayed in $([int]$elapsed.TotalMinutes) min: $ndjson"
}

foreach ($n in $Pr) { Invoke-Replay $n }
