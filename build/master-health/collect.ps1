# Reads the newest completed master builds of Uno.UI - CI, plus the newest nightlies for the
# lanes only they run, and writes the confirmed failures,
# with their issue sections, to $OutDir/state.json and $OutDir/evidence/<key>.md.
# Read-only: it only calls the anonymous Azure DevOps REST API.
param(
	[Parameter(Mandatory)][string]$OutDir,
	[int]$BuildCount = 6,
	# Later builds of other branches read to check each break, and how many must pass its lane
	# for it to count as intermittent.
	[int]$LaneCheckBuilds = 25,
	[int]$MinLanePasses = 2,
	# A week of nightlies, so a nightly-only lane that passes between failures shows it.
	[int]$NightlyCount = 7,
	# Nightlies and manual builds older than this are not read: their lanes may be long gone.
	[int]$NightlyMaxAgeDays = 7,
	[string]$RunUrl,
	[string]$Repo = 'unoplatform/uno')

Import-Module "$PSScriptRoot/MasterHealth.psm1" -Force
New-Item -ItemType Directory -Force -Path (Join-Path $OutDir 'evidence') | Out-Null

$finished = { $_.result -in 'succeeded', 'partiallySucceeded', 'failed' }
$recent = @(Get-AdoBuilds -Branch 'refs/heads/master' -Top ($BuildCount * 2) | Where-Object $finished | Select-Object -First $BuildCount)
# Manual master builds run the nightly-only lanes too.
$nightly = @(Get-AdoBuilds -Branch 'refs/heads/master' -Reason 'schedule,manual' -Top ($NightlyCount * 2) -MinTime ([datetime]::UtcNow.AddDays(-$NightlyMaxAgeDays)) | Where-Object $finished | Select-Object -First $NightlyCount)
$builds = @(Select-HealthBuilds -Recent $recent -Nightly $nightly -MaxAge ([timespan]::FromDays($NightlyMaxAgeDays)))

$snapshots = @(foreach ($b in $builds) {
		Write-Host "Reading build $($b.buildNumber) ($($b.id)): $($b.result)"
		Get-BuildSnapshot $b
	})

$confirmed = @(Get-ConfirmedFailures -Builds $snapshots)
$groups = @(Group-ConfirmedFailures -Failures $confirmed -Builds $snapshots)

# PR builds queued since the oldest break, to tell breaks from flickers.
$others = @()
$firstBad = @($groups | ForEach-Object { if ($_.Range.FirstBad) { ConvertTo-UtcDate $_.Range.FirstBad.QueueTime } } | Sort-Object)
if ($firstBad.Count -gt 0) {
	$known = @($snapshots | ForEach-Object Id)
	$others = @(Get-AdoBuilds -Top 60 -MinTime $firstBad[0] |
			Where-Object { $_.sourceBranch -like 'refs/pull/*' -and $_.result -in 'succeeded', 'partiallySucceeded', 'failed' -and $known -notcontains [int]$_.id } |
			Select-Object -First $LaneCheckBuilds |
			ForEach-Object { Write-Host "Reading $($_.sourceBranch) build $($_.id) to check for flicker"; Get-BuildSnapshot $_ })
}

$items = @(foreach ($g in $groups) {
		$f = $g.Failures[0]
		$related = @($g.Failures | Select-Object -Skip 1)
		$range = $g.Range
		$sigs = @($g.Failures | ForEach-Object Signature)
		$passes = if ($range.FirstBad) {
			# Only PRs whose merge commit includes the break (older bases and other targets don't) and
			# that leave the files it changed alone (a fix PR passes for the wrong reason).
			$breakFiles = if ($range.Good) { (Get-CommitComparison -Base $range.Good.Sha -Head $range.FirstBad.Sha -Repo $Repo).files }
			$after = @($others | Where-Object {
					$c = Get-CommitComparison -Base $range.FirstBad.Sha -Head $_.Sha -Repo $Repo
					$c -and $c.status -in 'ahead', 'identical' -and (Test-IndependentOfBreak -BreakFiles $breakFiles -Comparison $c)
				})
			Get-LanePasses -Signatures $sigs -Phases @($f.Phases) -Builds $after -After $range.FirstBad.QueueTime
		}
		# PRs never run the nightly-only lanes; a master nightly that passed one between failures is enough.
		$nightlyPasses = Get-NightlyLanePasses -Signatures $sigs -Phases @($f.Phases) -Builds $snapshots
		# Only tests: a green phase doesn't show that a failed step (e.g. signing, skipped on PRs) ran.
		$onlyTests = @($g.Failures | Where-Object Kind -NE 'test').Count -eq 0
		$prIntermittent = $passes -and $passes.Passed -ge $MinLanePasses
		$intermittent = $onlyTests -and ($prIntermittent -or $nightlyPasses.Passed -gt 0)
		if ($intermittent -and -not $prIntermittent) { $passes = $nightlyPasses }
		$evidence = @(Get-FailureEvidence -Failure $f -Build (Get-NewestFailingBuild -Builds $snapshots -Failure $f))
		$details = Format-BreakDetails -Failure $f -Related $related -Builds $snapshots -Range $range -Evidence $evidence -Repo $Repo -LanePasses $(if ($intermittent) { $passes })
		$hash = [System.Security.Cryptography.SHA256]::HashData([System.Text.Encoding]::UTF8.GetBytes((Get-AttemptId ([pscustomobject]@{ phases = @($f.Phases) }) $f.Signature)))
		$key = [Convert]::ToHexString($hash).Substring(0, 12).ToLowerInvariant()
		[System.IO.File]::WriteAllText((Join-Path $OutDir "evidence/$key.md"), $details)
		[pscustomobject]@{
			key        = $key
			signature  = $f.Signature
			signatures = $sigs
			intermittent = [bool]$intermittent
			kind       = $f.Kind
			isInfra    = $f.IsInfra
			phases     = @($f.Phases)
			title      = Format-GroupTitle @($g.Failures) -Intermittent:$intermittent
			details    = $details
			goodSha    = if ($range.Good) { $range.Good.Sha } else { $null }
			badSha     = if ($range.FirstBad) { $range.FirstBad.Sha } else { $null }
		}
	})

$state = [ordered]@{
	runUrl      = $RunUrl
	generatedAt = [datetime]::UtcNow.ToString('o')
	builds      = @($snapshots | ForEach-Object { [ordered]@{ Id = $_.Id; Number = $_.Number; Sha = $_.Sha; Url = $_.Url; QueueTime = $_.QueueTime; Result = $_.Result; Signatures = @($_.Signatures); RanPhases = @($_.RanPhases); PassedPhases = @($_.PassedPhases); Failures = @($_.Failures | ForEach-Object { [ordered]@{ Signature = $_.Signature; Kind = $_.Kind; Phases = @($_.Phases) } }) } })
	confirmed   = $items
}
$state | ConvertTo-Json -Depth 10 | Set-Content -LiteralPath (Join-Path $OutDir 'state.json') -Encoding utf8NoBOM

Write-Summary '## Master health'
Write-Summary ''
Write-Summary '| Build | Result | Failures |'
Write-Summary '|---|---|---:|'
foreach ($s in $snapshots) { Write-Summary "| [$($s.Number)]($($s.Url)) | $($s.Result) | $(@($s.Failures).Count) |" }
Write-Summary ''
if ($items.Count -eq 0) {
	Write-Summary 'No confirmed failures.'
}
else {
	Write-Summary "### Confirmed failures ($($confirmed.Count) in $($items.Count) group$(if ($items.Count -ne 1) { 's' }))"
	foreach ($i in $items) { Write-Summary "- $($i.title)$(if ($i.isInfra) { ' _(infra)_' })$(if (@($i.signatures).Count -gt 1) { " ($(@($i.signatures).Count) failures)" })$(if ($i.intermittent) { ' _(intermittent)_' })" }
}
if ($snapshots.Count -gt 0) {
	$unconfirmed = @($snapshots[0].Failures | Where-Object { $confirmed.Signature -notcontains $_.Signature })
	if ($unconfirmed.Count -gt 0) {
		Write-Summary ''
		Write-Summary "### Failing in the newest build only ($($unconfirmed.Count), not filed yet)"
		foreach ($u in $unconfirmed | Select-Object -First 50) { Write-Summary "- $(Format-IssueTitle $u)" }
	}
}
Set-Output 'confirmed_count' "$($items.Count)"
