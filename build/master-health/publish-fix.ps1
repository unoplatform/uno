# Applies one fix attempt from the agent job: a draft PR when the agent says it fixed the failure
# and its patch stays inside product and test code, otherwise a comment with its analysis.
# Runs no agent and no build. Needs GH_TOKEN with contents, pull-requests and issues: write.
param(
	[Parameter(Mandatory)][string]$RepoRoot,
	[Parameter(Mandatory)][int]$Issue,
	# The break's key: one issue lists every break, so branches are per issue and break.
	[Parameter(Mandatory)][string]$Key,
	[Parameter(Mandatory)][string]$ArtifactDir,
	[string]$BaseBranch = 'master',
	[string]$RunUrl)

Import-Module "$PSScriptRoot/MasterHealth.psm1" -Force
# The same patch guard the WinUI sync uses: only src/, no project or MSBuild files.
Import-Module "$PSScriptRoot/../winui-sync/WinUISync.psm1" -Function Test-SyncPatchPaths, Invoke-ApplyPatch, Invoke-Git -Force

$reportPath = Join-Path $ArtifactDir 'fix-report.md'
$report = if (Test-Path -LiteralPath $reportPath) { Get-Content -LiteralPath $reportPath -Raw } else { '' }
$outcome = Get-FixReportOutcome $report
$status = try { Get-Content -LiteralPath (Join-Path $ArtifactDir 'status.json') -Raw | ConvertFrom-Json } catch { $null }
$agentOutcome = "$(Get-Prop $status 'agentOutcome' 'unknown')"
$runLink = if ($RunUrl) { " ([run]($RunUrl))" } else { '' }

$patch = Join-Path $ArtifactDir 'fix.patch'
$files = @()
$note = ''
if ((Invoke-ApplyPatch -RepoRoot $RepoRoot -PatchPath $patch)) {
	$files = @(Invoke-Git $RepoRoot @('diff', '--cached', '--name-only'))
	$outside = @(Test-SyncPatchPaths -Files $files)
	if ($outside.Count -gt 0) {
		Invoke-Git $RepoRoot @('reset', '-q', '--hard', 'HEAD') | Out-Null
		$note = "The agent's patch touched files it may not change ($($outside -join ', ')), so it was dropped."
		$files = @()
	}
}
else { $note = "The agent's patch did not apply to ``$BaseBranch``." }

$safeReport = Limit-Text (ConvertTo-SafeMarkdown $(if ($report) { $report } else { '_The agent did not write a report._' })) 50000

if ($files.Count -gt 0 -and $outcome -eq 'fixed') {
	$branch = "master-health/fix-$Issue-$Key"
	$identity = @('-c', 'user.name=github-actions[bot]', '-c', 'user.email=41898282+github-actions[bot]@users.noreply.github.com')
	Invoke-Git $RepoRoot @('checkout', '-q', '-B', $branch) | Out-Null
	Invoke-Git $RepoRoot ($identity + @('commit', '-q', '-m', "fix: Attempt to fix master CI failure (#$Issue)")) | Out-Null
	Invoke-Git $RepoRoot @('push', '-q', '--force', 'origin', "HEAD:refs/heads/$branch") | Out-Null

	$prBody = @(
		"**GitHub Issue:** refs #$Issue (it closes itself once ``master`` passes)"
		''
		'> [!WARNING]'
		'> Opened by an AI agent on a small budget. It is **not verified**: the runtime tests only run in Azure DevOps on this PR. Review it like any outside contribution and close it if it is wrong.'
		''
		$safeReport
	) -join "`n"
	$existing = @(Invoke-Gh @('pr', 'list', '--head', $branch, '--state', 'open', '--json', 'number') | ConvertFrom-Json)
	if ($existing.Count -gt 0) {
		$pr = [int]$existing[0].number
		Invoke-Gh @('pr', 'edit', "$pr", '--body-file', (Write-BodyFile $prBody)) | Out-Null
	}
	else {
		$url = Invoke-Gh @('pr', 'create', '--draft', '--base', $BaseBranch, '--head', $branch, '--title', "fix: Attempt to fix master CI failure (#$Issue)", '--body-file', (Write-BodyFile $prBody), '--label', 'master-health')
		$pr = [int](("$url".Trim() -split '/')[-1])
	}
	Invoke-Gh @('issue', 'comment', "$Issue", '--body', "🤖 An automated fix attempt opened draft PR #$pr$runLink. It is unverified until CI runs on it.") | Out-Null
	Write-Summary "- #${Issue}: draft PR #$pr"
	return
}

$why = switch ($outcome) {
	'fixed' { 'The agent reported a fix but left no usable change.' }
	'analysis-only' { 'The agent found a likely cause but did not change code.' }
	'gave-up' { 'The agent gave up.' }
	default { "The agent did not finish (step outcome: $agentOutcome)." }
}
$comment = @("🤖 **Automated fix attempt**$runLink. $why $note".TrimEnd(), '', '<details><summary>Agent report</summary>', '', $safeReport, '', '</details>') -join "`n"
Invoke-Gh @('issue', 'comment', "$Issue", '--body-file', (Write-BodyFile $comment)) | Out-Null
Write-Summary "- #${Issue}: $outcome, no PR"
