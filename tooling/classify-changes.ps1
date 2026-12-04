<#
.SYNOPSIS
    Names the change tier a set of changed paths needs (D-466).

.DESCRIPTION
    Reads repository-relative paths from standard input, one per line, and prints the tier
    the change needs:

      full   - build, test and analyse everything
      docs   - only documents a test or tool reads changed: build and test, skip the rest
      inert  - only prose nothing reads changed: skip the build and tests

    A path matching a 'docs' pattern in tooling/change-tiers.json is docs, one matching
    only an 'inert' pattern is inert, and any other path is full. The change takes the
    highest tier among its paths. The classifier fails open: no paths, a missing or
    malformed rules file, or any error gives full, so a mistake costs a full run and never
    a skipped one.

    Patterns are globs over forward-slash paths: '*' matches within one segment, '**'
    matches across segments and '**/' matches zero or more leading directories.

.PARAMETER RulesFile
    The tier rules. Defaults to change-tiers.json beside this script.

.PARAMETER PerFile
    Print '<tier><TAB><path>' for each path instead of one tier for the change.

.EXAMPLE
    git diff --no-renames --name-only HEAD^1 HEAD | pwsh -NoProfile -File tooling/classify-changes.ps1

.NOTES
    Callers pass --no-renames to git diff. With rename detection on, --name-only lists only a
    renamed file's new path, so code moved into an inert folder would read as inert.
#>
[CmdletBinding()]
param(
    [string] $RulesFile = (Join-Path $PSScriptRoot 'change-tiers.json'),
    [switch] $PerFile
)

$ErrorActionPreference = 'Stop'

$tierRank = @{ inert = 0; docs = 1; full = 2 }

function ConvertTo-GlobRegex {
    param([string] $Glob)
    $builder = [System.Text.StringBuilder]::new('^')
    $i = 0
    while ($i -lt $Glob.Length) {
        $c = $Glob[$i]
        if ($c -eq '*' -and $i + 1 -lt $Glob.Length -and $Glob[$i + 1] -eq '*') {
            if ($i + 2 -lt $Glob.Length -and $Glob[$i + 2] -eq '/') {
                [void] $builder.Append('(?:.*/)?')
                $i += 3
            } else {
                [void] $builder.Append('.*')
                $i += 2
            }
            continue
        }
        switch ($c) {
            '*' { [void] $builder.Append('[^/]*') }
            '?' { [void] $builder.Append('[^/]') }
            default { [void] $builder.Append([regex]::Escape([string] $c)) }
        }
        $i++
    }
    [void] $builder.Append('$')
    return [regex]::new($builder.ToString(), [System.Text.RegularExpressions.RegexOptions]::CultureInvariant)
}

function Read-TierRule {
    param([string] $Path)
    $rules = Get-Content -LiteralPath $Path -Raw | ConvertFrom-Json
    if ($rules -isnot [System.Management.Automation.PSCustomObject]) { throw 'The rules are not a JSON object.' }
    $result = @{}
    foreach ($tier in 'docs', 'inert') {
        $patterns = @($rules.$tier)
        if ($null -eq $rules.$tier -or $patterns.Count -eq 0) { throw "The rules name no '$tier' patterns." }
        $result[$tier] = @($patterns | ForEach-Object {
                if ($_ -isnot [string] -or [string]::IsNullOrWhiteSpace($_)) { throw "A '$tier' pattern is not a string." }
                ConvertTo-GlobRegex $_
            })
    }
    return $result
}

function Get-PathTier {
    param([string] $Path, [hashtable] $Rules)
    if ($null -eq $Rules) { return 'full' }
    foreach ($tier in 'docs', 'inert') {
        foreach ($pattern in $Rules[$tier]) {
            if ($pattern.IsMatch($Path)) { return $tier }
        }
    }
    return 'full'
}

$paths = @([Console]::In.ReadToEnd() -split "`r?`n" |
        ForEach-Object { $_.Trim() -replace '\\', '/' } |
        Where-Object { $_ })

try {
    $rules = Read-TierRule $RulesFile
} catch {
    # Standard error, not Write-Warning: under 'pwsh -File' the warning stream reaches standard
    # output, where a caller reading the tier would take the warning for it.
    [Console]::Error.WriteLine("change tiers: $($_.Exception.Message) Every path is treated as full.")
    $rules = $null
}

if ($PerFile) {
    foreach ($path in $paths) { "$(Get-PathTier $path $rules)`t$path" }
    exit 0
}

if ($paths.Count -eq 0) {
    'full'
    exit 0
}

$highest = 'inert'
foreach ($path in $paths) {
    $tier = Get-PathTier $path $rules
    if ($tierRank[$tier] -gt $tierRank[$highest]) { $highest = $tier }
}
$highest
