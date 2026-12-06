<#
.SYNOPSIS
    Fetches CodeRabbit's inline findings and reviews for the split PRs and mines corpus.json.

.DESCRIPTION
    For every PR in split.json, saves `gh api --paginate --slurp` listings of the PR's review
    comments and reviews into a cache directory, then runs `Grob.ReviewReplay mine` over the
    cache. The miner takes each PR's reviewed commit and base from CodeRabbit's first review
    with inline findings and proposes an outcome per finding from our replies.

    The cache is scratch: it defaults to the system temp directory and is never committed.

.EXAMPLE
    pwsh tooling/review-replay/fetch.ps1
#>
[CmdletBinding()]
param(
    [string] $Repo = 'grob-lang/grob',
    [string] $Split = (Join-Path $PSScriptRoot 'split.json'),
    [string] $Out = (Join-Path $PSScriptRoot 'corpus.json'),
    [string] $Cache = (Join-Path ([System.IO.Path]::GetTempPath()) 'grob-review-replay-cache')
)

$ErrorActionPreference = 'Stop'
Set-StrictMode -Version Latest

# gh writes UTF-8. Decode it as UTF-8 whatever the console code page, or the '·' in
# CodeRabbit's severity line is mangled and every finding mines without a severity.
[Console]::OutputEncoding = [System.Text.UTF8Encoding]::new($false)
$OutputEncoding = [System.Text.UTF8Encoding]::new($false)

$repoRoot = (git -C $PSScriptRoot rev-parse --show-toplevel).Trim()
$splitData = Get-Content $Split -Raw | ConvertFrom-Json
New-Item -ItemType Directory -Force $Cache | Out-Null

foreach ($n in @($splitData.tuning) + @($splitData.heldOut)) {
    foreach ($kind in 'comments', 'reviews') {
        $file = Join-Path $Cache "$n.$kind.json"
        gh api --paginate --slurp "repos/$Repo/pulls/$n/$kind" | Set-Content -Path $file -Encoding utf8NoBOM
        if ($LASTEXITCODE -ne 0) { throw "gh api failed for PR #$n $kind." }
    }
}

dotnet run --project (Join-Path $repoRoot 'tooling/Grob.ReviewReplay') -- mine --cache $Cache --split $Split --out $Out
if ($LASTEXITCODE -ne 0) { throw 'mine failed.' }
