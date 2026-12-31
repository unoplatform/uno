<#
.SYNOPSIS
Checks the port status headers of the tracked areas and prints how complete each port is.
.DESCRIPTION
The header format is defined in .claude/skills/winui-port/SKILL.md ("Port status"). Exits with 1 when a
status cannot be read or its numbers do not add up. A file without a status is counted as not assessed,
which is not an error.
.EXAMPLE
./check-port-status.ps1 -AreaFilter teachingtip -Detailed
#>
param(
	[string]$AreaFilter,
	# Also list every ported file of the area(s).
	[switch]$Detailed,
	[string]$UnoRoot = (Resolve-Path "$PSScriptRoot/../..").Path,
	[string]$ManifestPath = "$PSScriptRoot/areas")

$ErrorActionPreference = 'Stop'
Import-Module "$PSScriptRoot/WinUISync.psm1" -Force

$areas = @(Get-SyncAreas -ManifestPath $ManifestPath | Where-Object { -not $AreaFilter -or $_.id -eq $AreaFilter })
if ($areas.Count -eq 0) { throw "no area '$AreaFilter' in $ManifestPath" }
$results = @($areas | ForEach-Object { Get-AreaPortStatus -Area $_ -UnoRoot $UnoRoot })

$cell = { param($r) if ($null -eq $r.Percent) { '-' } else { "$($r.Percent)%" } }
$lines = @(
	'### Port status'
	''
	'| Area | Assessed files | Complete | Exact | Adapted | Partial | Missing |'
	'|---|---|---|---|---|---|---|'
	$results | ForEach-Object { "| $($_.Id) | $($_.Assessed) of $($_.Files) | $(& $cell $_) | $($_.Exact) | $($_.Adapted) | $($_.Partial) | $($_.Missing) |" }
)
if ($Detailed) {
	$lines += @('', '| File | Status | Complete | Exact | Adapted | Partial | Missing |', '|---|---|---|---|---|---|---|')
	$lines += @($results | ForEach-Object { $_.Details } | ForEach-Object { "| $($_.Path) | $($_.Kind) | $(& $cell $_) | $($_.Exact) | $($_.Adapted) | $($_.Partial) | $($_.Missing) |" })
}
$errors = @($results | ForEach-Object { $_.Errors })
if ($errors) { $lines += @('', '**Headers to fix:**', '') + @($errors | ForEach-Object { "- $_" }) }
Write-SyncSummary (($lines + '') -join "`n")

if ($errors) {
	if ($env:GITHUB_ACTIONS) { $errors | ForEach-Object { Write-Host "::warning::$_" } }
	exit 1
}
exit 0
