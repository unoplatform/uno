# Ranks runtime tests that failed on several different branches over the last $Days days of
# Uno.UI - CI builds (PRs included), and keeps one rolling report issue up to date.
# Needs GH_TOKEN with issues: write unless -DryRun.
param(
	[int]$Days = 7,
	[int]$MinBranches = 3,
	[int]$MaxRows = 60,
	[int]$TrackingIssue = 9080,
	[string]$RunUrl,
	[switch]$DryRun)

Import-Module "$PSScriptRoot/MasterHealth.psm1" -Force

$since = [datetime]::UtcNow.AddDays(-$Days)
$builds = @(Get-AdoBuilds -Top 5000 -MinTime $since)
$failed = @($builds | Where-Object { $_.result -in 'failed', 'partiallySucceeded' })
Write-Host "$($builds.Count) builds since $($since.ToString('u')), $($failed.Count) failed or partial."

$observations = [System.Collections.Generic.List[object]]::new()
foreach ($b in $failed) {
	try {
		$results = @(Get-AdoFailedResults $b.id)
		if ($results.Count -eq 0) { continue }
		foreach ($o in @(Get-TestObservations -Build $b -FailedResults $results -Runs (Get-RunsForResults $results))) { $observations.Add($o) }
	}
	catch { Write-Warning "Skipping build $($b.id): $($_.Exception.Message)" }
}

$exclude = @()
if (-not $DryRun) {
	$tracked = @(Invoke-Gh @('issue', 'list', '--state', 'open', '--label', 'master-health', '--limit', '300', '--json', 'body') | ConvertFrom-Json)
	$exclude = @($tracked | ForEach-Object { Read-IssueMarker $_.body } | Where-Object { $_ -and $_.signature -like 'test:*' } | ForEach-Object { $_.signature.Substring(5) })
}

$flaky = @(Get-FlakyTests -Observations $observations.ToArray() -MinBranches $MinBranches -Exclude $exclude)
$errors = @{}
foreach ($f in @($flaky | Select-Object -First $MaxRows)) {
	$sample = $observations | Where-Object Test -EQ $f.Test | Sort-Object Date -Descending | Select-Object -First 1
	try { $errors[$f.Test] = "$(Get-Prop (Get-AdoTestResult "$($sample.RunId)" "$($sample.ResultId)") 'errorMessage' '')" -replace '^Microsoft\.VisualStudio\.TestTools\.UnitTesting\.\w+Exception: ', '' }
	catch { $errors[$f.Test] = '' }
}

$body = Format-FlakyReport -Flaky $flaky -Errors $errors -Days $Days -BuildCount $builds.Count -MinBranches $MinBranches -MaxRows $MaxRows -RunUrl $RunUrl
Write-Summary (Format-FlakyReport -Flaky $flaky -Errors $errors -Days $Days -BuildCount $builds.Count -MinBranches $MinBranches -MaxRows 1000 -RunUrl $RunUrl)
if ($DryRun) { return }

$title = 'Flaky runtime tests: weekly report'
$existing = @(Invoke-Gh @('issue', 'list', '--state', 'open', '--label', 'flaky-tests-report', '--limit', '20', '--json', 'number,body') | ConvertFrom-Json |
		Where-Object { "$($_.body)".Contains('<!-- master-health-flaky -->') } | Sort-Object number)
if ($existing.Count -gt 0) {
	Invoke-Gh @('issue', 'edit', "$($existing[0].number)", '--title', $title, '--body-file', (Write-BodyFile $body)) | Out-Null
	Write-Host "Updated #$($existing[0].number)"
}
else {
	$url = Invoke-Gh @('issue', 'create', '--title', $title, '--body-file', (Write-BodyFile $body), '--label', 'flaky-tests-report', '--label', 'area/ci')
	$number = [int](("$url".Trim() -split '/')[-1])
	if ($TrackingIssue -gt 0) {
		Invoke-Gh @('issue', 'comment', "$TrackingIssue", '--body', "The automated weekly ranking of flaky runtime tests now lives in #$number.") | Out-Null
	}
	Write-Host "Created #$number"
}
