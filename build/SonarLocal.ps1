#Requires -Version 7
<#
.SYNOPSIS
    The local Sonar check: builds the solution with the Sonar analyzer and lists what it reports on the code this
    branch changed - in seconds, on the developer's machine.

.DESCRIPTION
    A build with -p:SonarLocal=true (build/SonarLocal.props) adds SonarAnalyzer.CSharp - the "Sonar way" rules that
    SonarCloud and SonarQube run - to every project outside tests/, and has each one write what the analyzers report
    into .sonarlocal/sarif. The build goes to .sonarlocal/ as well, so the ordinary build keeps its state and a second
    check compiles only what changed. Run it in a worktree, never in the main checkout (AGENTS.md, "Working with the
    maintainer"): a built tree stalls the folder sync.

    The script then reads the logs and keeps what a Sonar server would count as new code: what lies on a line changed
    since the branch left its base, or in a file git does not track yet. That is the Sonar rules' bugs, vulnerabilities
    and code smells, and - as a Sonar server imports them - every other analyzer's warnings and suggestions (CA*, IDE*).
    A finding counts as new when any line it covers changed: Sonar reports a constructor with one parameter too many on
    the whole constructor, although only the parameter's line changed. Its related locations in the same file count
    too: a method's cognitive complexity (S3776) is reported on the method's name, and the lines that add to it are
    related locations.

    What it cannot do is what only a server does: the duplication count, the coverage, the review of a security
    hotspot, and the quality gate's own ratios. Taken over from the maintainer's other repositories on 2026-12-13,
    without their stylelint step: this repository has no stylesheet.

.PARAMETER Base
    The branch the changes are measured against - its merge base with HEAD. Default: main, the local one.

.PARAMETER All
    Report every finding in the analysed paths, not only the ones on changed lines.

.PARAMETER NoBuild
    Read the logs of the last check without building.

.PARAMETER Configuration
    The build configuration. Default: Debug.

.OUTPUTS
    The findings on the console, and .sonarlocal/report.md and .sonarlocal/report.json. Exit code 0 without new
    findings, 1 with any, 2 when the build or git failed.

.EXAMPLE
    pwsh build/SonarLocal.ps1
.EXAMPLE
    pwsh build/SonarLocal.ps1 -NoBuild -All
#>
[CmdletBinding()]
param(
    [string] $Base = 'main',
    [switch] $All,
    [switch] $NoBuild,
    [string] $Configuration = 'Debug'
)

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'

$root = (Resolve-Path (Join-Path $PSScriptRoot '..')).Path
$localRoot = Join-Path $root '.sonarlocal'
$sarifDir = Join-Path $localRoot 'sarif'

# The paths the analysis leaves out, as regular expressions over the repository-relative path with forward slashes:
# the test projects (left out by build/SonarLocal.props too), the knowledge base, the documentation, the tooling, the
# packages and the build output.
$excluded = @(
    '^tests/', '/tests/', '^AI/', '^docs/', '^tools/', '^build/', '^\.claude/', '^\.sonarlocal/', '^artifacts/',
    '(^|/)bin/', '(^|/)obj/'
)

function Invoke-Git {
    param([Parameter(ValueFromRemainingArguments)] [string[]] $Arguments)

    $output = & git -C $root -c core.quotepath=off @Arguments
    if ($LASTEXITCODE -ne 0) { throw "git $($Arguments -join ' ') failed with exit code $LASTEXITCODE" }
    return $output
}

function Test-Analysed([string] $path) {
    foreach ($pattern in $excluded) { if ($path -match $pattern) { return $false } }
    return $true
}

# The lines changed since the merge base, per file: a list of [start, end] ranges, or $null for a file that is
# entirely new (untracked). Committed and uncommitted changes alike - the check runs on the working tree.
function Get-ChangedLines([string] $mergeBase) {
    $changed = @{}

    $file = $null
    foreach ($line in (Invoke-Git diff -U0 --no-color --no-ext-diff -M --diff-filter=d $mergeBase)) {
        if ($line -match '^\+\+\+ (?:b/)?(.+)$') {
            $file = if ($Matches[1] -eq '/dev/null') { $null } else { $Matches[1] }
            if ($file -and -not $changed.ContainsKey($file)) { $changed[$file] = [System.Collections.Generic.List[int[]]]::new() }
        }
        elseif ($file -and $line -match '^@@ -\d+(?:,\d+)? \+(\d+)(?:,(\d+))? @@') {
            $start = [int] $Matches[1]
            $count = if ($Matches[2]) { [int] $Matches[2] } else { 1 }
            if ($count -gt 0) { $changed[$file].Add(@($start, ($start + $count - 1))) }
        }
    }

    foreach ($untracked in (Invoke-Git ls-files --others --exclude-standard)) { $changed[$untracked] = $null }

    return $changed
}

# Whether a finding is new code: one of its regions - its own, or a related location in its file - covers a changed
# line, or its file is new.
function Test-New($changed, $finding) {
    if (-not $changed.ContainsKey($finding.Path)) { return $false }

    $changedRanges = $changed[$finding.Path]
    if ($null -eq $changedRanges) { return $true }

    foreach ($region in $finding.Regions) {
        foreach ($range in $changedRanges) { if ($region[0] -le $range[1] -and $region[1] -ge $range[0]) { return $true } }
    }

    return $false
}

# A SARIF region as [start, end] lines.
function Get-Lines($region) {
    $start = [int] $region.startLine
    $end = if ($region.PSObject.Properties['endLine']) { [int] $region.endLine } else { $start }
    return , @($start, $end)
}

# What a finding is to a Sonar server: a Sonar rule carries its type and severity in its category ("Critical Bug",
# "Major Code Smell"); every other analyzer's diagnostic is imported as an external code smell.
function Get-Kind([string] $ruleId, [string] $category) {
    if ($ruleId -match '^S\d+$' -and $category -match '^(\w+) (Bug|Vulnerability|Code Smell)$') {
        return [pscustomobject]@{ Type = $Matches[2]; Severity = $Matches[1] }
    }

    return [pscustomobject]@{ Type = 'Code Smell'; Severity = 'External' }
}

function Read-Findings {
    $findings = @{}

    foreach ($log in (Get-ChildItem -Path $sarifDir -Filter '*.sarif' -ErrorAction SilentlyContinue)) {
        $sarif = Get-Content -Raw -Path $log.FullName | ConvertFrom-Json -Depth 64

        foreach ($run in $sarif.runs) {
            $categories = @{}
            $rules = if ($run.PSObject.Properties['tool'] -and $run.tool.driver.PSObject.Properties['rules']) { @($run.tool.driver.rules) } else { @() }
            foreach ($rule in $rules) {
                if ($rule -and $rule.PSObject.Properties['properties'] -and $rule.properties.PSObject.Properties['category']) {
                    $categories[$rule.id] = $rule.properties.category
                }
            }

            $results = if ($run.PSObject.Properties['results']) { @($run.results) } else { @() }
            foreach ($result in $results) {
                if (-not $result -or ($result.PSObject.Properties['level'] -and $result.level -eq 'none')) { continue }
                if ($result.PSObject.Properties['suppressions'] -and @($result.suppressions).Count -gt 0) { continue }
                if (-not $result.PSObject.Properties['locations'] -or @($result.locations).Count -eq 0) { continue }

                $location = $result.locations[0].physicalLocation
                $uri = [System.Uri]::new($location.artifactLocation.uri)
                if (-not $uri.IsFile) { continue }

                $path = [System.IO.Path]::GetRelativePath($root, $uri.LocalPath).Replace('\', '/')
                if ($path.StartsWith('..') -or -not (Test-Analysed $path)) { continue }

                $lines = Get-Lines $location.region
                $category = if ($categories.ContainsKey($result.ruleId)) { $categories[$result.ruleId] } else { '' }
                $kind = Get-Kind $result.ruleId $category

                # The related locations in the finding's own file count as its lines too: S3776 reports a method's
                # cognitive complexity on its name, and the lines that add to it only as related locations (measured
                # in the SARIF of SonarAnalyzer.CSharp 10.38 on 2026-12-13). Without them a branch could raise an old
                # method's complexity without touching its name, and the check would see nothing.
                $regions = [System.Collections.Generic.List[int[]]]::new()
                $regions.Add($lines)
                $related = if ($result.PSObject.Properties['relatedLocations']) { @($result.relatedLocations) } else { @() }
                foreach ($other in $related) {
                    if (-not $other -or -not $other.PSObject.Properties['physicalLocation']) { continue }
                    $physical = $other.physicalLocation
                    if ($physical.PSObject.Properties['artifactLocation'] -and $physical.PSObject.Properties['region'] -and
                        $physical.artifactLocation.uri -eq $location.artifactLocation.uri) {
                        $regions.Add((Get-Lines $physical.region))
                    }
                }

                # A file compiled for both target frameworks is reported once per compilation.
                $key = "$path|$($lines[0])|$($result.ruleId)|$($result.message.text)"
                $findings[$key] = [pscustomobject]@{
                    Path      = $path
                    StartLine = $lines[0]
                    EndLine   = $lines[1]
                    Regions   = $regions
                    Rule      = $result.ruleId
                    Type      = $kind.Type
                    Severity  = $kind.Severity
                    Message   = $result.message.text
                }
            }
        }
    }

    return @($findings.Values)
}

# ---------------------------------------------------------------------------------------------------------------

try {
    $mergeBase = (Invoke-Git merge-base $Base HEAD | Select-Object -First 1).Trim()
    $changed = Get-ChangedLines $mergeBase
}
catch {
    Write-Error $_
    exit 2
}

if (-not $NoBuild) {
    Write-Host "Building with the Sonar analyzer ($Configuration) ..."
    $started = Get-Date
    # The logs stay: a project the build finds up to date is not compiled again, and keeps the log of its last check.
    & dotnet build (Join-Path $root 'Forge.AI.InterCom.slnx') -c $Configuration -p:SonarLocal=true -nologo -v:q -clp:ErrorsOnly
    if ($LASTEXITCODE -ne 0) {
        Write-Host 'The build failed - fix its errors first; nothing was analysed.' -ForegroundColor Red
        exit 2
    }
    Write-Host ("Built in {0:N0} s." -f ((Get-Date) - $started).TotalSeconds)
}

if (-not (Test-Path $sarifDir)) {
    Write-Host 'No analysis logs yet - run without -NoBuild once.' -ForegroundColor Red
    exit 2
}

# Wrapped: a function's empty array comes back as $null, which has no Count under strict mode.
$findings = @(Read-Findings)
$new = @($findings | Where-Object { Test-New $changed $_ })
$shown = if ($All) { $findings } else { $new }
$shown = @($shown | Sort-Object Path, StartLine, Rule)

$bugs = @($new | Where-Object Type -eq 'Bug').Count
$vulnerabilities = @($new | Where-Object Type -eq 'Vulnerability').Count
$smells = @($new | Where-Object Type -eq 'Code Smell').Count
$analysedFiles = @($changed.Keys | Where-Object { Test-Analysed $_ }).Count

$report = [System.Text.StringBuilder]::new()
[void] $report.AppendLine('# Local Sonar check')
[void] $report.AppendLine()
[void] $report.AppendLine("Base: $Base (merge base $($mergeBase.Substring(0, 9))), $analysedFiles changed files in the analysed paths.")
[void] $report.AppendLine()
[void] $report.AppendLine("New code: $bugs bugs, $vulnerabilities vulnerabilities, $smells code smells.")
if ($bugs -gt 0) { [void] $report.AppendLine('- A new bug would fail a Sonar quality gate on its own: the reliability rating on new code has to be A.') }
if ($vulnerabilities -gt 0) { [void] $report.AppendLine('- A new vulnerability would fail a Sonar quality gate on its own. Some of these rules are security hotspots on a server, reviewed there.') }
if ($smells -gt 0) { [void] $report.AppendLine('- Code smells fail a Sonar quality gate once their remediation effort passes 5% of the new code (maintainability rating A).') }
if ($All) { [void] $report.AppendLine("All findings in the analysed paths: $($findings.Count).") }
[void] $report.AppendLine()

foreach ($group in ($shown | Group-Object Path)) {
    [void] $report.AppendLine("## $($group.Name)")
    foreach ($finding in $group.Group) {
        $mark = if ($All -and -not ($new -contains $finding)) { '' } else { ' (new)' }
        $lines = if ($finding.EndLine -gt $finding.StartLine) { "$($finding.StartLine)-$($finding.EndLine)" } else { "$($finding.StartLine)" }
        [void] $report.AppendLine("- line ${lines}: **$($finding.Rule)** $($finding.Severity) $($finding.Type)$mark - $($finding.Message)")
    }
    [void] $report.AppendLine()
}

if ($shown.Count -eq 0) { [void] $report.AppendLine('Nothing to report.') }

$text = $report.ToString()
Set-Content -Path (Join-Path $localRoot 'report.md') -Value $text -Encoding utf8
ConvertTo-Json -InputObject @{ base = $Base; mergeBase = $mergeBase; new = $new; shown = $shown } -Depth 5 |
    Set-Content -Path (Join-Path $localRoot 'report.json') -Encoding utf8

Write-Host
Write-Host $text
Write-Host "Report: $(Join-Path $localRoot 'report.md')"

exit ([int] ($new.Count -gt 0))
