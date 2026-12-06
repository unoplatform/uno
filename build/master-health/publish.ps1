# Files, refreshes, reopens and closes master-health issues from collect.ps1's state.json, and
# outputs the new issues the fix job should attempt. Needs GH_TOKEN with issues: write.
param(
	[Parameter(Mandatory)][string]$StateDir,
	[int]$MaxNewIssues = 5,
	[int]$MaxFixes = 2,
	[switch]$DryRun)

Import-Module "$PSScriptRoot/MasterHealth.psm1" -Force

$state = Get-Content -LiteralPath (Join-Path $StateDir 'state.json') -Raw | ConvertFrom-Json -Depth 64
$issues = @(Invoke-Gh @('issue', 'list', '--state', 'all', '--label', 'master-health', '--limit', '300', '--json', 'number,state,title,body,closedAt,labels') | ConvertFrom-Json)
$open = @($issues | Where-Object state -EQ 'OPEN')
$closed = @($issues | Where-Object state -EQ 'CLOSED')
$actions = @(Select-IssueActions -Confirmed @($state.confirmed) -OpenIssues $open -ClosedIssues $closed -Builds @($state.builds) -MaxNew $MaxNewIssues)

$fixes = [System.Collections.Generic.List[object]]::new()
Write-Summary '## Issues'
Write-Summary ''
if ($actions.Count -eq 0) { Write-Summary 'Nothing to file, refresh or close.' }

foreach ($a in $actions) {
	$c = $a.Confirmed
	if ($DryRun) { Write-Summary "- (dry run) $($a.Action) $(if ($a.Number) { "#$($a.Number)" }) $($a.Signature)"; continue }
	switch ($a.Action) {
		'create' {
			$labels = @('master-health', 'kind/bug', 'priority/urgent')
			if ($c.kind -ne 'test') { $labels += 'area/ci' }
			$ghArgs = @('issue', 'create', '--title', $c.title, '--body-file', (Write-BodyFile $c.body))
			foreach ($l in $labels) { $ghArgs += @('--label', $l) }
			$number = [int](("$(Invoke-Gh $ghArgs)".Trim() -split '/')[-1])
			Write-Summary "- Filed #${number}: $($c.title)"
			if (-not $c.isInfra) {
				$fixes.Add([ordered]@{ issue = $number; key = $c.key; title = $c.title; goodSha = $c.goodSha; badSha = $c.badSha })
			}
		}
		'reopen' {
			Invoke-Gh @('issue', 'reopen', "$($a.Number)") | Out-Null
			Invoke-Gh @('issue', 'edit', "$($a.Number)", '--title', $c.title, '--body-file', (Write-BodyFile $c.body)) | Out-Null
			Invoke-Gh @('issue', 'comment', "$($a.Number)", '--body', 'This is failing on `master` again, so the master health workflow reopened it.') | Out-Null
			Write-Summary "- Reopened #$($a.Number): $($c.title)"
		}
		'update' {
			$current = $open | Where-Object number -EQ $a.Number
			$edit = @('issue', 'edit', "$($a.Number)")
			if ("$($current.body)".Trim() -ne "$($c.body)".Trim()) { $edit += @('--body-file', (Write-BodyFile $c.body)) }
			if ("$($current.title)" -ne "$($c.title)") { $edit += @('--title', $c.title) }
			if ($c.intermittent -and @($current.labels | ForEach-Object name) -contains 'priority/urgent') { $edit += @('--remove-label', 'priority/urgent') }
			if ($edit.Count -gt 3) {
				Invoke-Gh $edit | Out-Null
				Write-Summary "- Refreshed #$($a.Number)"
			}
			else { Write-Summary "- #$($a.Number) unchanged" }
		}
		'duplicate' {
			$body = "Same break as #$($a.DuplicateOf), which now tracks every failure that started in the same lane between the same two builds. Closing this one as a duplicate."
			Invoke-Gh @('issue', 'comment', "$($a.Number)", '--body', $body) | Out-Null
			Invoke-Gh @('issue', 'close', "$($a.Number)", '--reason', 'not planned') | Out-Null
			Write-Summary "- Closed #$($a.Number) as a duplicate of #$($a.DuplicateOf)"
		}
		'close' {
			$latest = @($state.builds | Select-Object -First 2 | ForEach-Object { "[$($_.Number)]($($_.Url))" }) -join ' and '
			$body = "``master`` builds $latest ran this without the failure, so the master health workflow is closing it. It reopens the issue if the failure comes back."
			Invoke-Gh @('issue', 'comment', "$($a.Number)", '--body', $body) | Out-Null
			Invoke-Gh @('issue', 'close', "$($a.Number)", '--reason', 'completed') | Out-Null
			Write-Summary "- Closed #$($a.Number) (recovered)"
		}
		'pending' { Write-Summary "- #$($a.Number) stays closed: the newest failing build was queued before it was closed, so it cannot contain the fix yet." }
		'intermittent' { Write-Summary "- Not filed (passes in later builds, left to the flaky report): $($c.title)" }
		'skip' { Write-Summary "- Not filed (more than $MaxNewIssues new failures in one run): $($c.title)" }
	}
}

$selected = @($fixes | Select-Object -First $MaxFixes)
Set-Output 'fixes' (ConvertTo-JsonArray $selected)
Set-Output 'has_fixes' $(if ($selected.Count -gt 0) { 'true' } else { 'false' })
