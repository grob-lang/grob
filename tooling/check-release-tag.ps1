<#
.SYNOPSIS
    Checks a release tag against the version scheme (D-477) and says whether it is a pre-release.

.DESCRIPTION
    A sprint section's close is a beta, vX.Y.0-beta.N, numbered by its letter: section A is beta.1.
    A complete sprint's candidate is vX.Y.Z-rc.N, and a complete sprint takes the full number,
    vX.Y.Z. A beta or a candidate publishes as a GitHub pre-release.

    Prints prerelease=true or prerelease=false, and appends the same line to $env:GITHUB_OUTPUT
    when it is set. Any other tag exits 1 with the reason on stderr, so release.yml publishes
    nothing for it. ReleaseTagTests pins the behaviour.

.EXAMPLE
    pwsh -NoProfile -File tooling/check-release-tag.ps1 -Tag v0.10.0-beta.1
#>
param(
    [Parameter(Mandatory)]
    [string] $Tag
)

$ErrorActionPreference = 'Stop'

$number = '(0|[1-9][0-9]*)'
$pattern = "^v$number\.$number\.$number(-(beta|rc)\.[1-9][0-9]*)?$"

if ($Tag -cnotmatch $pattern -or ($Matches[5] -eq 'beta' -and $Matches[3] -ne '0')) {
    [Console]::Error.WriteLine(
        "'$Tag' is not a release tag: a sprint section's close is vX.Y.0-beta.N, a complete sprint's " +
        "candidate is vX.Y.Z-rc.N and a complete sprint is vX.Y.Z (D-477; .claude/skills/cutting-a-release)")
    exit 1
}

$line = "prerelease=$(if ($Tag.Contains('-')) { 'true' } else { 'false' })"
Write-Output $line
if ($env:GITHUB_OUTPUT) {
    Add-Content -Path $env:GITHUB_OUTPUT -Value $line
}
