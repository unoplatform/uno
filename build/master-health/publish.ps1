# Opens, rewrites or closes the one issue that tracks master's breaks, from collect.ps1's
# state.json, and outputs the new breaks the fix job should attempt. Needs GH_TOKEN with
# issues: write.
param(
	[Parameter(Mandatory)][string]$StateDir,
	[int]$MaxFixes = 2,
	[switch]$DryRun)

Import-Module "$PSScriptRoot/MasterHealth.psm1" -Force

$state = Get-Content -LiteralPath (Join-Path $StateDir 'state.json') -Raw | ConvertFrom-Json -Depth 64
$open = @(Invoke-Gh @('issue', 'list', '--state', 'open', '--label', 'master-health', '--limit', '300', '--json', 'number,title,body') | ConvertFrom-Json)
$plan = Select-StatusAction -Confirmed @($state.confirmed) -OpenIssues $open -Builds @($state.builds) -MaxFixes $MaxFixes
$runUrl = "$(Get-Prop $state 'runUrl' '')"

Write-Summary '## Issue'
Write-Summary ''
$number = $plan.Number
if ($plan.Action -in 'create', 'update') {
	$title = Format-StatusTitle @($plan.Breaks + $plan.Lingering)
	$body = Format-StatusBody -Breaks $plan.Breaks -Intermittent $plan.Intermittent -Lingering $plan.Lingering -Folded $plan.Folded -Attempted $plan.Attempted -Builds @($state.builds) -RunUrl $runUrl
}

if ($DryRun) {
	Write-Summary "- (dry run) $($plan.Action) $(if ($number) { "#$number" }): $($plan.Breaks.Count) breaks, $($plan.Intermittent.Count) intermittent, $($plan.Lingering.Count) waiting to recover; would close $(@($plan.Legacy + $plan.Duplicates) -join ', ')"
	Set-Output 'fixes' '[]'
	Set-Output 'has_fixes' 'false'
	return
}

switch ($plan.Action) {
	'create' {
		$ghArgs = @('issue', 'create', '--title', $title, '--body-file', (Write-BodyFile $body), '--label', 'master-health', '--label', 'kind/bug', '--label', 'priority/urgent')
		$number = [int](("$(Invoke-Gh $ghArgs)".Trim() -split '/')[-1])
		Write-Summary "- Opened #${number}: $title"
	}
	'update' {
		$current = $open | Where-Object number -EQ $number
		$edit = @('issue', 'edit', "$number")
		if ("$($current.body)".Trim() -ne $body.Trim()) { $edit += @('--body-file', (Write-BodyFile $body)) }
		if ("$($current.title)" -ne $title) { $edit += @('--title', $title) }
		if ($edit.Count -gt 3) { Invoke-Gh $edit | Out-Null; Write-Summary "- Refreshed #${number}: $title" }
		else { Write-Summary "- #$number unchanged" }
	}
	'close' {
		$latest = @($state.builds | Select-Object -First 2 | ForEach-Object { "[$($_.Number)]($($_.Url))" }) -join ' and '
		$note = if ($plan.Intermittent.Count -gt 0) { " $($plan.Intermittent.Count) intermittent failure(s) are left to the weekly flaky tests report." } else { '' }
		$comment = "Every break listed here passed again (latest ``master`` builds: $latest), so the master health workflow is closing this issue. The next failure opens a new one.$note"
		Invoke-Gh @('issue', 'comment', "$number", '--body', $comment) | Out-Null
		Invoke-Gh @('issue', 'close', "$number", '--reason', 'completed') | Out-Null
		Write-Summary "- Closed #$number (master recovered)"
	}
	default { Write-Summary '- No breaks on master.' }
}

foreach ($n in @($plan.Legacy + $plan.Duplicates)) {
	$where = if ($number -and $plan.Action -ne 'close') { "#$number, which lists every current break" } else { 'one issue per red streak, opened on the next failure' }
	Invoke-Gh @('issue', 'comment', "$n", '--body', "The master health workflow now tracks ``master`` in a single issue: $where. Closing this one.") | Out-Null
	Invoke-Gh @('issue', 'close', "$n", '--reason', 'not planned') | Out-Null
	Write-Summary "- Closed #$n (folded into the status issue)"
}

$fixes = @($plan.Fixes | ForEach-Object { [ordered]@{ issue = $number; key = $_.key; title = $_.title; goodSha = $_.goodSha; badSha = $_.badSha } })
Set-Output 'fixes' (ConvertTo-JsonArray $fixes)
Set-Output 'has_fixes' $(if ($fixes.Count -gt 0) { 'true' } else { 'false' })
