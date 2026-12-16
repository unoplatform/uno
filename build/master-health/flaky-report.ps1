# Ranks what failed intermittently over the last $Days days of Uno.UI - CI builds (PRs
# included): runtime tests that failed on several branches, and steps that failed and passed
# on the same commit. Keeps one rolling report issue up to date.
# Needs GH_TOKEN with issues: write unless -DryRun.
param(
	[int]$Days = 7,
	[int]$MinBranches = 3,
	[int]$MinCommits = 1,
	[int]$MaxRows = 60,
	[int]$MaxStepLogs = 10,
	[int]$TrackingIssue = 9080,
	[string]$RunUrl,
	[switch]$DryRun)

Import-Module "$PSScriptRoot/MasterHealth.psm1" -Force

$since = [datetime]::UtcNow.AddDays(-$Days)
$builds = @(Get-AdoBuilds -Top 5000 -MinTime $since | Where-Object result -NE 'canceled')
Write-Host "$($builds.Count) builds since $($since.ToString('u'))."

$observations = [System.Collections.Generic.List[object]]::new()
# Only nightlies read without an error, with the lanes that passed, so the nightly rule counts
# only the nightlies that ran a test.
$nightlyRuns = [System.Collections.Generic.List[object]]::new()
$stepRecords = [System.Collections.Generic.List[object]]::new()
foreach ($b in $builds) {
	try {
		$timeline = Get-AdoTimeline $b.id
		$previous = @(Get-AdoPreviousTimelines -BuildId $b.id -Timeline $timeline)
		# A green build can still hide failed tests and crashes in the attempts before a retry.
		$results = @(if ($b.result -ne 'succeeded' -or $previous.Count -gt 0) { Get-AdoFailedResults $b.id })
		$runs = Get-RunsForResults $results
		foreach ($o in @(Get-TestObservations -Build $b -FailedResults $results -Runs $runs)) { $observations.Add($o) }
		$stepRecords.Add((New-StepRecord -Build $b -Timeline $timeline -PreviousTimelines $previous -FailedResults $results -Runs $runs))
		if (Test-NightlyBuild $b) { $nightlyRuns.Add([pscustomobject]@{ BuildId = [int]$b.id; PassedPhases = @(Get-RanPhases $timeline -Passed) }) }
	}
	catch { Write-Warning "Skipping build $($b.id): $($_.Exception.Message)" }
}

$excludeTests = @()
$excludeSteps = @()
if (-not $DryRun) {
	$tracked = @(Get-TrackedSignatures -OpenIssues @(Invoke-Gh @('issue', 'list', '--state', 'open', '--label', 'master-health', '--limit', '300', '--json', 'body') | ConvertFrom-Json))
	$excludeTests = @($tracked | Where-Object { $_ -like 'test:*' } | ForEach-Object { $_.Substring(5) })
	$excludeSteps = @($tracked | Where-Object { $_ -notlike 'test:*' })
}

$nightlyBuilds = $nightlyRuns.Count
$flaky = @(Get-FlakyTests -Observations $observations.ToArray() -MinBranches $MinBranches -Exclude $excludeTests -NightlyRuns $nightlyRuns.ToArray())
$errors = @{}
foreach ($f in @($flaky | Select-Object -First $MaxRows)) {
	$sample = $observations | Where-Object { (Get-TestMethod $_.Test) -eq $f.Test } | Sort-Object Date -Descending | Select-Object -First 1
	try { $errors[$f.Test] = "$(Get-Prop (Get-AdoTestResult "$($sample.RunId)" "$($sample.ResultId)") 'errorMessage' '')" }
	catch { $errors[$f.Test] = '' }
}

$steps = @(Get-FlakySteps -Records $stepRecords.ToArray() -MinCommits $MinCommits -Exclude $excludeSteps)
$stepLogs = @{}
foreach ($s in @($steps | Where-Object LastLogId | Select-Object -First $MaxStepLogs)) {
	try { $stepLogs[$s.Signature] = Get-LogExcerpt -Lines (Get-AdoLog $s.LastBuildId $s.LastLogId) -TailLines 20 -MaxErrorLines 15 -Max 1500 }
	catch { Write-Warning "No log for $($s.Signature): $($_.Exception.Message)" }
}

$reportArgs = @{ Flaky = $flaky; Errors = $errors; Steps = $steps; StepLogs = $stepLogs; Days = $Days; BuildCount = $builds.Count; NightlyBuilds = $nightlyBuilds; MinBranches = $MinBranches; MinCommits = $MinCommits; RunUrl = $RunUrl }
$body = Format-FlakyReport @reportArgs -MaxRows $MaxRows
Write-Summary (Format-FlakyReport @reportArgs -MaxRows 1000)
if ($DryRun) { return }

$title = 'Flaky tests and CI steps: weekly report'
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
