# Reads the newest completed master builds of Uno.UI - CI, plus the newest nightlies for the
# lanes only they run, and writes the confirmed failures,
# with their issue text, to $OutDir/state.json and $OutDir/evidence/<key>.md.
# Read-only: it only calls the anonymous Azure DevOps REST API.
param(
	[Parameter(Mandatory)][string]$OutDir,
	[int]$BuildCount = 6,
	[int]$NightlyCount = 3,
	[string]$RunUrl,
	[string]$Repo = 'unoplatform/uno')

Import-Module "$PSScriptRoot/MasterHealth.psm1" -Force
New-Item -ItemType Directory -Force -Path (Join-Path $OutDir 'evidence') | Out-Null

$finished = { $_.result -in 'succeeded', 'partiallySucceeded', 'failed' }
$recent = @(Get-AdoBuilds -Branch 'refs/heads/master' -Top ($BuildCount * 2) | Where-Object $finished | Select-Object -First $BuildCount)
$nightly = @(Get-AdoBuilds -Branch 'refs/heads/master' -Reason 'schedule' -Top ($NightlyCount * 2) | Where-Object $finished | Select-Object -First $NightlyCount)
$builds = @(Select-HealthBuilds -Recent $recent -Nightly $nightly)

$snapshots = @(foreach ($b in $builds) {
		Write-Host "Reading build $($b.buildNumber) ($($b.id)): $($b.result)"
		Get-BuildSnapshot $b
	})

$confirmed = @(Get-ConfirmedFailures -Builds $snapshots)
$items = @(foreach ($f in $confirmed) {
		$range = Get-SuspectRange -Builds $snapshots -Failure $f
		$newestFailing = Get-NewestFailingBuild -Builds $snapshots -Failure $f
	$evidence = @(Get-FailureEvidence -Failure $f -Build $newestFailing)
		$body = Format-IssueBody -Failure $f -Builds $snapshots -Range $range -Evidence $evidence -RunUrl $RunUrl -Repo $Repo
		$hash = [System.Security.Cryptography.SHA256]::HashData([System.Text.Encoding]::UTF8.GetBytes($f.Signature))
		$key = [Convert]::ToHexString($hash).Substring(0, 12).ToLowerInvariant()
		[System.IO.File]::WriteAllText((Join-Path $OutDir "evidence/$key.md"), $body)
		[pscustomobject]@{
			key       = $key
			signature = $f.Signature
			kind      = $f.Kind
			isInfra   = $f.IsInfra
			phases    = @($f.Phases)
			title     = Format-IssueTitle $f
			body      = $body
			goodSha   = if ($range.Good) { $range.Good.Sha } else { $null }
			badSha    = if ($range.FirstBad) { $range.FirstBad.Sha } else { $null }
			lastFailedQueued = $newestFailing.QueueTime
		}
	})

$state = [ordered]@{
	generatedAt = [datetime]::UtcNow.ToString('o')
	builds      = @($snapshots | ForEach-Object { [ordered]@{ Id = $_.Id; Number = $_.Number; Sha = $_.Sha; Url = $_.Url; QueueTime = $_.QueueTime; Result = $_.Result; Signatures = @($_.Signatures); RanPhases = @($_.RanPhases) } })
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
	Write-Summary "### Confirmed failures ($($items.Count))"
	foreach ($i in $items) { Write-Summary "- $($i.title)$(if ($i.isInfra) { ' _(infra)_' })" }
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
