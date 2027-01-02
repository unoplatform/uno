<#
.SYNOPSIS
Compares an area's Uno port with its whole upstream source and lists what is missing, compiled out or different.
.DESCRIPTION
Prints a Markdown report. Unlike detect.ps1, which only sees what changed upstream since the baseline, it
also finds code that was never ported. It matches members by name and compares counts of branches, loops,
conditions and numbers, so use it to decide what to read, not instead of reading.
#>
param(
	[Parameter(Mandatory)][string]$Id,
	[Parameter(Mandatory)][string]$UpstreamRepo,
	[string]$UnoRoot = (Resolve-Path "$PSScriptRoot/../..").Path,
	[string]$ManifestPath = "$PSScriptRoot/areas",
	# Compare with this tag instead of the latest stable one.
	[string]$TargetTag)

$ErrorActionPreference = 'Stop'
if (-not (Get-Module WinUISync)) { Import-Module "$PSScriptRoot/WinUISync.psm1" }
Import-Module "$PSScriptRoot/PortComparison.psm1" -Force

$area = Get-SyncArea -ManifestPath $ManifestPath -Id $Id
if (-not $area) { throw "area '$Id' not found in $ManifestPath" }
if (-not $TargetTag) { $TargetTag = (Get-LatestStableTag -UpstreamRepo $UpstreamRepo).Tag }

$upstream = @(Get-AreaUpstreamCode -Area $area -UpstreamRepo $UpstreamRepo -Ref $TargetTag)
if ($upstream.Count -eq 0) { throw "area '$Id' maps no C++ files at $TargetTag" }
$comparison = Compare-Port -Upstream $upstream -Uno @(Get-AreaUnoCode -Area $area -UnoRoot $UnoRoot)
Format-PortComparison -Comparison $comparison -Title $area.title -Tag $TargetTag
