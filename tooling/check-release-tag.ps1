<#
.SYNOPSIS
    Checks a release tag against the version scheme (D-477) and names what the release runs.

.DESCRIPTION
    Sprint N's tags run, in order:
      vX.Y.0-beta.N  at the close of each planned increment, numbered by its place in the sprint;
      vX.Y.0-rc.N    for each round of the sprint's lesson pass, after the sweep;
      vX.Y.0         the finished sprint, tagged on the last candidate's commit;
      vX.Y.Z         a fix after the release, Z above 0.
    Sprint N is v0.N.0 and Sprint 12 is v1.0.0 (D-329). The scheme starts at Sprint 9 and ends at
    v1.0, so a tag for any other sprint is refused.

    The check sees the tag alone. Whether its number is free, whether a beta's number matches its
    increment and whether it points at the right commit are the cutting-a-release checklist's.

    Prints three lines and appends them to $env:GITHUB_OUTPUT when it is set:
      kind=beta|rc|release
      prerelease=true|false  a beta and a candidate publish as GitHub pre-releases
      lesson_check=report|enforce
    A beta carries no lesson sweep, so the lesson check only reports on it (D-475); a candidate
    and a release enforce it. Any other tag exits 1 with the reason on stderr, so release.yml
    builds and publishes nothing for it. ReleaseTagTests pins the behaviour.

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
$matched = $Tag -cmatch $pattern
$kind = if (-not $matched) { $null } elseif ($Matches[5]) { $Matches[5] } else { 'release' }

# A beta or a candidate belongs to a sprint's release, X.Y.0; a fix after it has neither.
if (-not $matched -or ($kind -ne 'release' -and $Matches[3] -ne '0')) {
    [Console]::Error.WriteLine(
        "'$Tag' is not a release tag: an increment's close is vX.Y.0-beta.N, a sprint's candidate " +
        "vX.Y.0-rc.N, a sprint's release vX.Y.0 and a fix after it vX.Y.Z (D-477; .claude/skills/cutting-a-release)")
    exit 1
}

# Sprint N is v0.N.0 and Sprint 12 is v1.0.0. The scheme starts at Sprint 9, which joined it at
# 9C: a tag for an earlier sprint is old code, or a fix release cut from a main that has moved
# on. No decision yet names a version after v1.0, so a later one is refused until one does.
$major = [int] $Matches[1]
$minor = [int] $Matches[2]
if (-not (($major -eq 0 -and $minor -ge 9 -and $minor -le 11) -or ($major -eq 1 -and $minor -eq 0))) {
    [Console]::Error.WriteLine(
        "'$Tag' is outside the sprints the scheme covers: Sprints 9 to 11 are v0.9.0 to v0.11.0 and " +
        "Sprint 12 is v1.0.0; a later version needs a decision first (D-477, D-329)")
    exit 1
}

$lines = @(
    "kind=$kind"
    "prerelease=$(if ($kind -eq 'release') { 'false' } else { 'true' })"
    "lesson_check=$(if ($kind -eq 'beta') { 'report' } else { 'enforce' })"
)
$lines | Write-Output
if ($env:GITHUB_OUTPUT) {
    Add-Content -Path $env:GITHUB_OUTPUT -Value $lines
}
