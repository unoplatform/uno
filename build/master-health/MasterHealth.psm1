Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'

# The project GUID, not its name: anonymous REST calls only resolve with the GUID.
$script:AdoProject = 'uno-platform/1dd81cbd-cb35-41de-a570-b0df3571a196'
$script:AdoApi = "https://dev.azure.com/$script:AdoProject/_apis"
$script:AdoTestApi = "https://vstmr.dev.azure.com/$script:AdoProject/_apis"
$script:AdoBuildWeb = "https://dev.azure.com/$script:AdoProject/_build/results?buildId="
$script:DefinitionId = 5 # Uno.UI - CI
$script:MarkerPrefix = '<!-- master-health '
$script:FlakyMarker = '<!-- master-health-flaky -->'
$script:StatusMarkerPrefix = '<!-- master-health-status '
# How far behind the newest build a build may be and still count. Older ones may have run lanes
# that no longer exist, and would make a suspect range span months.
$script:BuildWindow = [timespan]::FromDays(7)

# Messages that point at the agent, network or hosting rather than at the code.
$script:InfraPatterns = @(
	'Free disk space .* lower than'
	'No space left on device'
	'No route to host'
	'Could not resolve host'
	'Name or service not known'
	'Connection reset by peer'
	'lost communication with the server'
	'We stopped hearing from agent'
	'The agent did not connect'
	'Git fetch failed'
	'fatal: unable to access'
	'Unable to load the service index'
	'Response status code does not indicate success: 5\d\d'
	'An error occurred while sending the request'
)

#region helpers

function Get-Prop {
	param($Object, [Parameter(Mandatory)][string]$Name, $Default = $null)
	if ($null -eq $Object) { return $Default }
	if ($Object -is [System.Collections.IDictionary]) {
		if ($Object.Contains($Name) -and $null -ne $Object[$Name]) { return $Object[$Name] }
		return $Default
	}
	$p = $Object.PSObject.Properties[$Name]
	if ($p -and $null -ne $p.Value) { $p.Value } else { $Default }
}

function Add-Unique {
	param($List, $Item)
	if ($null -ne $Item -and "$Item" -ne '' -and -not $List.Contains($Item)) { $List.Add($Item) }
}

function New-StringList { , [System.Collections.Generic.List[string]]::new() }

function Test-InfraMessage {
	param([Parameter(Position = 0)][AllowEmptyString()][AllowNull()][string]$Message)
	foreach ($p in $script:InfraPatterns) {
		if ($Message -match $p) { return $true }
	}
	$false
}

function ConvertTo-TestName {
	param([string]$Name)
	$Name -replace '\(\)$', ''
}

function Get-ShortTestName {
	param([string]$Name)
	$open = $Name.IndexOf('(')
	$plain = if ($open -ge 0) { $Name.Substring(0, $open) } else { $Name }
	$suffix = if ($open -ge 0) { $Name.Substring($open) } else { '' }
	$parts = $plain -split '\.'
	if ($parts.Count -ge 2) { "$($parts[-2]).$($parts[-1])$suffix" } else { $Name }
}

# Sharded runs are named "<platform> Runtime Tests <n>"; the shard is noise for a reader.
function Get-PlatformName {
	param([string]$RunName)
	$RunName -replace '\s+\d+$', ''
}

# Keeps text inside a fenced block from closing it.
function ConvertTo-FencedText {
	param([AllowEmptyString()][string]$Text, [int]$Max = 4000)
	$t = $Text -replace '```', "'''"
	if ($t.Length -gt $Max) { $t = $t.Substring(0, $Max) + "`n…(truncated)" }
	"``````text`n$($t.TrimEnd())`n``````"
}

# Agent or log text must not ping anyone when posted here.
function ConvertTo-SafeMarkdown {
	param([Parameter(Position = 0)][AllowEmptyString()][string]$Text)
	$parts = [regex]::Split($Text, '(```[\s\S]*?```|`[^`\n]*`)')
	$out = for ($i = 0; $i -lt $parts.Count; $i++) {
		if ($i % 2 -eq 1) { $parts[$i]; continue }
		[regex]::Replace($parts[$i], '(?<![\w`/.@])@([A-Za-z0-9][A-Za-z0-9-]*(?:/[A-Za-z0-9._-]+)?)', '`@$1`')
	}
	-join $out
}

function Limit-Text {
	param([AllowEmptyString()][string]$Text, [int]$Max)
	if ($Text.Length -le $Max) { return $Text }
	$Text.Substring(0, $Max) + "`n`n_…truncated; see the workflow run for the rest._"
}

#endregion

#region failure model

function New-Failure {
	param([string]$Signature, [string]$Kind)
	[pscustomobject]@{
		Signature = $Signature
		Kind      = $Kind          # test | task | job
		TestName  = $null
		StageName = $null
		PhaseName = $null
		TaskName  = $null
		Phases    = New-StringList
		Platforms = New-StringList
		Jobs      = New-StringList
		Messages  = New-StringList
		Results   = [System.Collections.Generic.List[object]]::new()
		Logs      = [System.Collections.Generic.List[object]]::new()
		IsInfra   = $false
	}
}

function Get-ErrorMessages {
	param($Record, [switch]$All)
	@(Get-Prop $Record 'issues' @()) |
		Where-Object { $All -or (Get-Prop $_ 'type') -eq 'error' } |
		ForEach-Object { "$(Get-Prop $_ 'message' '')".Trim() } |
		Where-Object { $_ }
}

function Test-TestRunnerTask {
	param([string]$Name)
	$Name -match '^Run\b.*\bTests?\b' -or $Name -like 'Publish*'
}

# Turns one build's timeline and failed test results into failure signatures that are
# stable from build to build: a test name, or a phase plus the step that failed in it.
function Get-BuildFailures {
	param([Parameter(Mandatory)]$Timeline, [object[]]$FailedResults = @(), [hashtable]$Runs = @{})

	$records = @(Get-Prop $Timeline 'records' @())
	$byId = @{}
	foreach ($r in $records) { $byId["$($r.id)"] = $r }
	$failures = [ordered]@{}
	$jobsWithTests = @{}

	foreach ($result in @($FailedResults)) {
		if ("$(Get-Prop $result 'automatedTestStorage' '')" -like '*-screenshots') { continue }
		$run = $Runs["$(Get-Prop $result 'runId')"]
		$ref = Get-Prop $run 'pipelineReference'
		$stage = Get-Prop (Get-Prop $ref 'stageReference') 'stageName'
		if ($stage -eq 'test_finalization') { continue }
		$phase = Get-Prop (Get-Prop $ref 'phaseReference') 'phaseName'
		$job = Get-Prop (Get-Prop $ref 'jobReference') 'jobName'
		$attempt = Get-Prop (Get-Prop $ref 'jobReference') 'attempt' 1
		$phaseId = if ($stage -and $phase) { "$stage.$phase" } else { $null }
		if ($phaseId -and $job) { $jobsWithTests["$phaseId.$job#$attempt"] = $true }

		$name = ConvertTo-TestName (Get-Prop $result 'automatedTestName' (Get-Prop $result 'testCaseTitle' ''))
		if (-not $name) { continue }
		$sig = "test:$name"
		if (-not $failures.Contains($sig)) {
			$f = New-Failure $sig 'test'
			$f.TestName = $name
			$failures[$sig] = $f
		}
		$f = $failures[$sig]
		$platform = Get-PlatformName (Get-Prop $run 'name' "Test run $(Get-Prop $result 'runId')")
		Add-Unique $f.Phases $phaseId
		Add-Unique $f.Platforms $platform
		$f.Results.Add([pscustomobject]@{ RunId = Get-Prop $result 'runId'; ResultId = Get-Prop $result 'id'; Platform = $platform; Phase = $phaseId })
	}

	foreach ($job in @($records | Where-Object { $_.type -eq 'Job' -and $_.result -eq 'failed' })) {
		$phaseRec = $byId["$($job.parentId)"]
		$stageRec = if ($phaseRec) { $byId["$($phaseRec.parentId)"] } else { $null }
		$jobId = "$(Get-Prop $job 'identifier' '')"
		$phaseId = Get-Prop $phaseRec 'identifier' ($jobId -replace '\.[^.]+$', '')

		$tasks = @($records | Where-Object { $_.type -eq 'Task' -and "$($_.parentId)" -eq "$($job.id)" -and $_.result -eq 'failed' })
		if ($jobsWithTests.ContainsKey("$jobId#$(Get-Prop $job 'attempt' 1)")) {
			# The failed tests are the signal; the steps that ran and published them only echo it.
			$tasks = @($tasks | Where-Object { -not (Test-TestRunnerTask $_.name) })
			if ($tasks.Count -eq 0) { continue }
		}
		else {
			# A publish step usually fails because an earlier step produced nothing to publish.
			$primary = @($tasks | Where-Object { $_.name -notlike 'Publish*' })
			if ($primary.Count -gt 0) { $tasks = $primary }
		}
		# Later failures in a job, like post-job cleanup, follow from the first one.
		$tasks = @($tasks | Sort-Object { [int](Get-Prop $_ 'order' 0) } | Select-Object -First 1)

		# A job with no failed step (a timeout, a lost agent) is reported as the job itself.
		$units = [System.Collections.Generic.List[object]]::new()
		if ($tasks.Count -gt 0) { $units.AddRange($tasks) } else { $units.Add($null) }
		foreach ($task in $units) {
			# Checkout steps name the PR merge ref; keep them the same across PRs.
			$taskName = if ($task) { $task.name -replace 'refs/pull/\d+/', 'refs/pull/N/' } else { $null }
			$sig = if ($task) { "task:$phaseId|$taskName" } else { "job:$phaseId" }
			if (-not $failures.Contains($sig)) {
				$f = New-Failure $sig $(if ($task) { 'task' } else { 'job' })
				$f.StageName = Get-Prop $stageRec 'name'
				$f.PhaseName = Get-Prop $phaseRec 'name' $job.name
				$f.TaskName = $taskName
				Add-Unique $f.Phases $phaseId
				$failures[$sig] = $f
			}
			$f = $failures[$sig]
			Add-Unique $f.Jobs $job.name
			$source = if ($task) { $task } else { $job }
			foreach ($m in @(Get-ErrorMessages $source) + @(Get-ErrorMessages $job)) { Add-Unique $f.Messages $m }
			if (@(Get-ErrorMessages $source -All) + @(Get-ErrorMessages $job -All) | Where-Object { Test-InfraMessage $_ }) { $f.IsInfra = $true }
			$logId = Get-Prop (Get-Prop $source 'log') 'id'
			if ($logId) { $f.Logs.Add([pscustomobject]@{ LogId = $logId; Job = $job.name }) }
		}
	}

	@($failures.Values)
}

function Get-RanPhases {
	param($Timeline, [switch]$Passed)
	$results = if ($Passed) { @('succeeded', 'succeededWithIssues', 'partiallySucceeded') } else { @('succeeded', 'succeededWithIssues', 'partiallySucceeded', 'failed') }
	@(Get-Prop $Timeline 'records' @()) |
		Where-Object { $_.type -eq 'Phase' -and $_.result -in $results } |
		ForEach-Object { "$(Get-Prop $_ 'identifier' '')" } |
		Where-Object { $_ }
}

function New-BuildSnapshot {
	param([Parameter(Mandatory)]$Build, [Parameter(Mandatory)]$Timeline, [object[]]$FailedResults = @(), [hashtable]$Runs = @{})
	$failures = @(Get-BuildFailures -Timeline $Timeline -FailedResults $FailedResults -Runs $Runs)
	[pscustomobject]@{
		Id         = [int]$Build.id
		Number     = "$($Build.buildNumber)"
		Sha        = "$($Build.sourceVersion)"
		Url        = "$script:AdoBuildWeb$($Build.id)"
		QueueTime  = Format-UtcDate (Get-Prop $Build 'queueTime')
		FinishTime = "$(Get-Prop $Build 'finishTime' '')"
		Result     = "$($Build.result)"
		Reason     = "$(Get-Prop $Build 'reason' '')"
		Failures   = $failures
		Signatures = @($failures | ForEach-Object Signature)
		RanPhases  = @(Get-RanPhases $Timeline)
		PassedPhases = @(Get-RanPhases $Timeline -Passed)
	}
}

# Compact stand-in for a signature, for state that would not fit the status issue otherwise.
function Get-SignatureHash {
	param([Parameter(Mandatory)][string]$Signature)
	$hash = [System.Security.Cryptography.SHA256]::HashData([System.Text.Encoding]::UTF8.GetBytes($Signature))
	'#' + [Convert]::ToHexString($hash).Substring(0, 10).ToLowerInvariant()
}

function Test-SignatureMatch {
	param([string]$Candidate, [string]$Signature)
	if ($Signature.StartsWith('#')) { return (Get-SignatureHash $Candidate) -eq $Signature }
	$Candidate -eq $Signature
}

# With phases, only a failure in one of those lanes counts: a test that fails on Linux in one
# build and on macOS in the next is flickering, not broken.
function Test-HasSignature {
	param($Build, [string]$Signature, [string[]]$Phases = @())
	if (@(Get-Prop $Build 'Signatures' @() | Where-Object { Test-SignatureMatch "$_" $Signature }).Count -eq 0) { return $false }
	$failures = @(Get-Prop $Build 'Failures' @())
	# state.json builds carry signatures only.
	if ($Phases.Count -eq 0 -or $failures.Count -eq 0) { return $true }
	foreach ($f in $failures) {
		if ((Test-SignatureMatch $f.Signature $Signature) -and @($f.Phases | Where-Object { $Phases -contains $_ }).Count -gt 0) { return $true }
	}
	$false
}

function Test-PhasesRan {
	param($Build, [string[]]$Phases)
	$ran = @(Get-Prop $Build 'RanPhases' @())
	foreach ($p in $Phases) { if ($ran -notcontains $p) { return $false } }
	$true
}

# The builds queued within $MaxAge of the newest one. Builds without a queue time are kept.
function Select-BuildWindow {
	param([AllowEmptyCollection()][object[]]$Builds = @(), [timespan]$MaxAge = $script:BuildWindow)
	$dates = @($Builds | ForEach-Object { ConvertTo-UtcDate (Get-Prop $_ 'QueueTime') } | Where-Object { $_ } | Sort-Object -Descending)
	if ($dates.Count -eq 0) { return @($Builds) }
	$since = $dates[0] - $MaxAge
	@($Builds | Where-Object { $d = ConvertTo-UtcDate (Get-Prop $_ 'QueueTime'); -not $d -or $d -ge $since })
}

# Builds that skipped the phases (push builds skip the nightly-only lanes) say nothing either way.
function Get-BuildsThatRan {
	param([Parameter(Mandatory)][AllowEmptyCollection()][object[]]$Builds, [string[]]$Phases = @())
	@($Builds | Where-Object { Test-PhasesRan $_ $Phases })
}

# A failure counts once it shows up in the newest builds that ran its lane, in a row: two for
# code, three for infrastructure, which flickers more and is less often ours to fix. Builds that
# skipped the lane (push builds skip the nightly-only lanes) neither extend nor break the streak.
# Builds older than the window don't count, so a lane only old builds ran is never confirmed.
function Get-ConfirmedFailures {
	param([Parameter(Mandatory)][AllowEmptyCollection()][object[]]$Builds, [int]$Consecutive = 2, [int]$InfraConsecutive = 3, [timespan]$MaxAge = $script:BuildWindow)
	$Builds = @(Select-BuildWindow -Builds $Builds -MaxAge $MaxAge)
	$seen = @{}
	foreach ($build in $Builds) {
		foreach ($f in @($build.Failures)) {
			if ($seen.ContainsKey($f.Signature)) { continue }
			$seen[$f.Signature] = $true
			$need = if ($f.IsInfra) { $InfraConsecutive } else { $Consecutive }
			# One failure can span lanes, and older builds may have failed it in lanes this one skipped;
			# each lane has to repeat on its own to count.
			$phases = @($Builds | ForEach-Object { @(Get-Prop $_ 'Failures' @()) } | Where-Object { $_.Signature -eq $f.Signature } | ForEach-Object { @($_.Phases) } | Select-Object -Unique)
			$lanes = if ($phases.Count -gt 0) { @($phases | ForEach-Object { , @($_) }) } else { , @() }
			$confirmedLanes = @()
			$best = @()
			foreach ($lane in $lanes) {
				$streak = @()
				foreach ($b in (Get-BuildsThatRan -Builds $Builds -Phases $lane)) {
					if (-not (Test-HasSignature $b $f.Signature $lane)) { break }
					$streak += $b.Id
				}
				if ($streak.Count -ge $need) {
					$confirmedLanes += $lane
					if ($streak.Count -gt $best.Count) { $best = $streak }
				}
			}
			if ($confirmedLanes.Count -gt 0) {
				$c = $f.PSObject.Copy()
				if ($phases.Count -gt 0) {
					$lanePhases = @($confirmedLanes | ForEach-Object { $_ })
					# Title, platforms and evidence come from the newest build that failed it in a confirmed
					# lane, not from a newer one where it only flickered in another lane.
					$newest = Get-NewestFailingBuild -Builds $Builds -Failure ([pscustomobject]@{ Signature = $f.Signature; Phases = $lanePhases })
					$c = @($newest.Failures | Where-Object Signature -EQ $f.Signature)[0].PSObject.Copy()
					$c.Phases = $lanePhases
					$results = @($c.Results | Where-Object { -not $_.PSObject.Properties['Phase'] -or $lanePhases -contains $_.Phase })
					if ($results.Count -gt 0) {
						$c.Results = [System.Collections.Generic.List[object]]::new()
						$c.Results.AddRange($results)
						$c.Platforms = New-StringList
						foreach ($r in $results) { Add-Unique $c.Platforms $r.Platform }
					}
				}
				$c | Add-Member -NotePropertyName FailingBuilds -NotePropertyValue $best -Force -PassThru
			}
		}
	}
}

# The newest failing build of the streak's start, and the build before it where the lane ran
# without the failure. Between their commits is where the break came in.
function Get-LaneRange {
	param([Parameter(Mandatory)][AllowEmptyCollection()][object[]]$Builds, [Parameter(Mandatory)][string]$Signature, [string[]]$Phases = @())
	$firstBad = $null
	foreach ($b in (Get-BuildsThatRan -Builds $Builds -Phases $Phases)) {
		if (Test-HasSignature $b $Signature $Phases) { $firstBad = $b; continue }
		if ($firstBad) { return [pscustomobject]@{ FirstBad = $firstBad; Good = $b } }
	}
	[pscustomobject]@{ FirstBad = $firstBad; Good = $null }
}

# Each lane gets its own range, as a nightly-only lane runs far less often than a push lane, and
# the tightest one wins: with one cause behind every lane, the bad commit is in each lane's range.
function Get-SuspectRange {
	param([Parameter(Mandatory)][object[]]$Builds, [Parameter(Mandatory)]$Failure, [timespan]$MaxAge = $script:BuildWindow)
	$Builds = @(Select-BuildWindow -Builds $Builds -MaxAge $MaxAge)
	$lanes = [System.Collections.Generic.List[object]]::new()
	if (@($Failure.Phases).Count -gt 0) { foreach ($p in @($Failure.Phases)) { $lanes.Add(@($p)) } } else { $lanes.Add(@()) }
	$ranges = @(foreach ($lane in $lanes) { Get-LaneRange -Builds $Builds -Signature $Failure.Signature -Phases $lane })
	# $Builds is newest first: the newest good build, then the oldest first failing one.
	$best = $ranges | Sort-Object @{ Expression = { if ($_.Good) { 0 } else { 1 } } }, @{ Expression = { if ($_.Good) { $Builds.IndexOf($_.Good) } else { 0 } } }, @{ Expression = { if ($_.FirstBad) { $Builds.IndexOf($_.FirstBad) } else { -1 } }; Descending = $true } | Select-Object -First 1
	if ($best) { $best } else { [pscustomobject]@{ FirstBad = $null; Good = $null } }
}

# Failures in the same lane that broke between the same two builds almost always share a
# cause (one bad commit can fail dozens of tests), so they get one issue between them.
function Group-ConfirmedFailures {
	param([Parameter(Mandatory)][AllowEmptyCollection()][object[]]$Failures, [Parameter(Mandatory)][AllowEmptyCollection()][object[]]$Builds)
	$groups = [ordered]@{}
	foreach ($f in $Failures) {
		$range = Get-SuspectRange -Builds $Builds -Failure $f
		$firstBad = if ($range.FirstBad) { $range.FirstBad.Id } else { '' }
		$good = if ($range.Good) { $range.Good.Id } else { '' }
		$key = "$((@($f.Phases) | Sort-Object) -join ',')|$firstBad|$good|$($f.IsInfra)"
		# Without a last good build the start is unknown, so only failures of one test class or
		# step are assumed to share it.
		if (-not $range.Good) {
			$key += '|' + $(if ($f.Kind -eq 'test') { (Get-ShortTestName $f.TestName) -replace '\..*$', '' } else { Format-StepName $f })
		}
		if (-not $groups.Contains($key)) {
			$groups[$key] = [pscustomobject]@{ Failures = [System.Collections.Generic.List[object]]::new(); Range = $range }
		}
		$groups[$key].Failures.Add($f)
	}
	$groups.Values
}

function Test-LaneRanTests {
	param($Build, [string[]]$Phases)
	$passed = @(Get-Prop $Build 'PassedPhases' @())
	$testPhases = @(@(Get-Prop $Build 'Failures' @()) | Where-Object Kind -EQ 'test' | ForEach-Object { @($_.Phases) })
	foreach ($p in $Phases) {
		if ($passed -notcontains $p -and $testPhases -notcontains $p) { return $false }
	}
	$Phases.Count -gt 0
}

# A real break fails every build that runs the lane on top of it. PR builds test a merge with
# the current master, so ones queued after the first failing build that ran the lane cleanly
# mean the failure comes and goes.
function Get-LanePasses {
	param([Parameter(Mandatory)][string[]]$Signatures, [Parameter(Mandatory)][string[]]$Phases, [AllowEmptyCollection()][object[]]$Builds = @(), [string]$After)
	$since = ConvertTo-UtcDate $After
	# A lane that failed before its tests ran (build, setup) says nothing about them.
	$ran = @($Builds | Where-Object {
			(-not $since -or (ConvertTo-UtcDate (Get-Prop $_ 'QueueTime')) -gt $since) -and (Test-LaneRanTests $_ $Phases)
		})
	$passed = @($ran | Where-Object { $b = $_; @($Signatures | Where-Object { Test-HasSignature $b $_ $Phases }).Count -eq 0 })
	[pscustomobject]@{ Ran = $ran.Count; Passed = $passed.Count; Builds = @($passed | Select-Object -First 5) }
}

# Nightly-only lanes never run on PRs, so only the master nightlies (and manual builds) can show
# them passing again. One that ran the lane cleanly after the oldest failure in the window came
# between failures, as the streak holds the newest builds: the failure comes and goes. Passes from
# before the oldest failure are the time before the break, so they don't count.
function Get-NightlyLanePasses {
	param([Parameter(Mandatory)][string[]]$Signatures, [string[]]$Phases = @(), [AllowEmptyCollection()][object[]]$Builds = @(), [timespan]$MaxAge = $script:BuildWindow)
	$Builds = @(Select-BuildWindow -Builds $Builds -MaxAge $MaxAge)
	$isNightly = { param($b) "$(Get-Prop $b 'Reason' '')" -in 'schedule', 'manual' }
	$ran = [System.Collections.Generic.List[object]]::new()
	$passed = [System.Collections.Generic.List[object]]::new()
	foreach ($lane in $Phases) {
		if (@($Builds | Where-Object { -not (& $isNightly $_) -and @(Get-Prop $_ 'RanPhases' @()) -contains $lane }).Count -gt 0) { continue }
		$failing = @($Builds | Where-Object { $b = $_; @($Signatures | Where-Object { Test-HasSignature $b $_ @($lane) }).Count -gt 0 })
		if ($failing.Count -eq 0) { continue }
		$oldest = $Builds.IndexOf($failing[-1])
		foreach ($b in @($Builds | Select-Object -First $oldest)) {
			if (-not (& $isNightly $b) -or -not (Test-LaneRanTests $b @($lane))) { continue }
			if (-not $ran.Contains($b)) { $ran.Add($b) }
			if (@($Signatures | Where-Object { Test-HasSignature $b $_ @($lane) }).Count -eq 0 -and -not $passed.Contains($b)) { $passed.Add($b) }
		}
	}
	[pscustomobject]@{ Ran = $ran.Count; Passed = $passed.Count; Builds = @($passed | Select-Object -First 5) }
}

# Recovered once, in each lane, the newest builds that ran the lane's tests passed it; builds that
# skipped it or failed before its tests ran don't count.
function Test-Recovered {
	param([Parameter(Mandatory)][AllowEmptyCollection()][object[]]$Builds, [Parameter(Mandatory)][string]$Signature, [string[]]$Phases = @(), [int]$Clean = 2)
	if ($Phases.Count -eq 0) { return Test-LaneRecovered -Builds $Builds -Signature $Signature -Phases @() -Clean $Clean }
	foreach ($p in $Phases) {
		if (-not (Test-LaneRecovered -Builds $Builds -Signature $Signature -Phases @($p) -Clean $Clean)) { return $false }
	}
	$true
}

function Test-LaneRecovered {
	param([Parameter(Mandatory)][AllowEmptyCollection()][object[]]$Builds, [Parameter(Mandatory)][string]$Signature, [string[]]$Phases = @(), [int]$Clean = 2)
	$ran = @($Builds | Where-Object { Test-LaneRanTests $_ $Phases } | Select-Object -First $Clean)
	if ($ran.Count -lt $Clean) { return $false }
	foreach ($b in $ran) {
		if (Test-HasSignature $b $Signature $Phases) { return $false }
	}
	$true
}

#endregion

#region issue text

function Format-StepName {
	param([Parameter(Mandatory, Position = 0)]$Failure)
	@($Failure.StageName, $Failure.PhaseName, $Failure.TaskName) -ne $null -ne '' -join ' > '
}

function Format-IssueTitle {
	param([Parameter(Mandatory, Position = 0)]$Failure)
	$prefix = if ($Failure.IsInfra) { 'Master CI infra' } else { 'Master CI' }
	$what = switch ($Failure.Kind) {
		'test' { "$(Get-ShortTestName $Failure.TestName) fails ($(@($Failure.Platforms) -join ', '))" }
		'task' { "$(Format-StepName $Failure) fails" }
		default { "$(Format-StepName $Failure) job fails" }
	}
	$title = "${prefix}: $what"
	if ($title.Length -gt 200) { $title = $title.Substring(0, 197) + '...' }
	$title
}

function Format-GroupTitle {
	param([Parameter(Mandatory, Position = 0)][object[]]$Failures, [switch]$Intermittent)
	if ($Failures.Count -eq 1) { $title = Format-IssueTitle $Failures[0] }
	else {
		$prefix = if ($Failures[0].IsInfra) { 'Master CI infra' } else { 'Master CI' }
	$tests = @($Failures | Where-Object Kind -EQ 'test')
	$where = if ($tests.Count -gt 0) {
		@($tests | ForEach-Object { $_.Platforms } | Select-Object -Unique) -join ', '
	} else { $Failures[0].StageName }
	$classes = @($tests | ForEach-Object { (Get-ShortTestName $_.TestName) -replace '\..*$', '' } | Select-Object -Unique)
	$what = if ($tests.Count -eq $Failures.Count -and $classes.Count -eq 1) {
		"$($tests.Count) $($classes[0]) tests fail"
	} elseif ($tests.Count -eq $Failures.Count) {
		"$($tests.Count) tests fail"
	} else { "$($Failures.Count) steps and tests fail" }
		$title = "${prefix}: $what ($where)"
	}
	if ($Intermittent) { $title = $title -replace '^Master CI( infra)?:', 'Master CI flaky:' }
	if ($title.Length -gt 200) { $title = $title.Substring(0, 197) + '...' }
	$title
}

# Per-failure issues from before the status issue carry this marker.
function Read-IssueMarker {
	param([Parameter(Position = 0)][AllowEmptyString()][AllowNull()][string]$Body)
	$m = [regex]::Match("$Body", [regex]::Escape($script:MarkerPrefix) + '(\{.*?\}) -->')
	if (-not $m.Success) { return $null }
	try { $m.Groups[1].Value | ConvertFrom-Json } catch { $null }
}

function Get-NewestFailingBuild {
	param([Parameter(Mandatory)][object[]]$Builds, [Parameter(Mandatory)]$Failure)
	$Builds | Where-Object { Test-HasSignature $_ $Failure.Signature @($Failure.Phases) } | Select-Object -First 1
}

function Format-BuildLink {
	param($Build)
	"[$($Build.Number)]($($Build.Url)) (``$("$($Build.Sha)".Substring(0, [Math]::Min(10, "$($Build.Sha)".Length)))``)"
}

# One break's section of the status issue, and the evidence file its fix attempt starts from.
function Format-BreakDetails {
	param(
		[Parameter(Mandatory)]$Failure,
		[Parameter(Mandatory)][object[]]$Builds,
		$Range,
		[object[]]$Evidence = @(),
		[string]$Repo = 'unoplatform/uno',
		[object[]]$Related = @(),
		$LanePasses,
		[int]$Max = 60000)

	$failing = @($Builds | Where-Object { Test-HasSignature $_ $Failure.Signature @($Failure.Phases) })
	$streak = @(Get-Prop $Failure 'FailingBuilds' @($failing | ForEach-Object Id)).Count
	$lines = [System.Collections.Generic.List[string]]::new()
	$lines.Add("Failed in the last **$streak consecutive** ``master`` builds that ran it. Latest: $(Format-BuildLink (Get-NewestFailingBuild -Builds $Builds -Failure $Failure)).")
	$lines.Add('')
	if ($LanePasses -and $LanePasses.Passed -gt 0) {
		$lines.Add("**Intermittent:** $($LanePasses.Passed) of the $($LanePasses.Ran) later builds that ran this lane passed, e.g. $(@($LanePasses.Builds | ForEach-Object { Format-BuildLink $_ }) -join ', '). Likely a flaky test or an environment-dependent bug rather than a break, so it gets no fix attempt.")
		$lines.Add('')
	}

	switch ($Failure.Kind) {
		'test' {
			$lines.Add("**Failing runtime test:** ``$($Failure.TestName)``")
			$lines.Add('')
			$lines.Add("**Platforms:** $(@($Failure.Platforms) -join ', ')")
		}
		default {
			$lines.Add("**Stage:** $($Failure.StageName)")
			$lines.Add('')
			$lines.Add("**Phase:** $($Failure.PhaseName) (jobs: $(@($Failure.Jobs) -join ', '))")
			if ($Failure.TaskName) {
				$lines.Add('')
				$lines.Add("**Failing step:** $($Failure.TaskName)")
			}
		}
	}
	$lines.Add('')
	if ($Failure.IsInfra) {
		$lines.Add('**Classified as infrastructure** (agent, network or disk). Check the pool and the hosted images before the code.')
		$lines.Add('')
	}

	if (@($Related).Count -gt 0) {
		$lines.Add("### Failing alongside it ($(@($Related).Count))")
		$lines.Add('')
		$lines.Add('These broke in the same lane between the same two builds, so they most likely share the cause. This issue tracks all of them.')
		$lines.Add('')
		foreach ($r in @($Related | Select-Object -First 100)) {
			$name = if ($r.Kind -eq 'test') { "``$($r.TestName)``" } else { Format-StepName $r }
			$lines.Add("- $name")
		}
		if (@($Related).Count -gt 100) { $lines.Add("- …and $(@($Related).Count - 100) more") }
		$lines.Add('')
	}

	$lines.Add('### Where it broke')
	$lines.Add('')
	if ($Range -and $Range.Good -and $Range.FirstBad) {
		$lines.Add("Last good: $(Format-BuildLink $Range.Good). First failing: $(Format-BuildLink $Range.FirstBad).")
		$lines.Add('')
		$lines.Add("Suspect commits: https://github.com/$Repo/compare/$($Range.Good.Sha)...$($Range.FirstBad.Sha)")
	}
	else {
		$lines.Add("It failed in every build checked that ran it, so the change that broke it is older than $(Format-BuildLink $failing[-1]).")
	}
	$lines.Add('')
	$lines.Add('Failing builds, newest first:')
	foreach ($b in $failing) { $lines.Add("- $(Format-BuildLink $b)") }
	$lines.Add('')

	$messages = @($Failure.Messages | Where-Object { $_ -notmatch "^(PowerShell|Bash|Cmd) exited with code" })
	if ($messages.Count -gt 0) {
		$lines.Add('### Errors reported by Azure DevOps')
		$lines.Add('')
		$lines.Add((ConvertTo-FencedText (($messages | Select-Object -First 10) -join "`n") -Max 3000))
		$lines.Add('')
	}

	if (@($Evidence).Count -gt 0) {
		$lines.Add($(if ($Failure.Kind -eq 'test') { '### Test failure' } else { '### Log excerpt' }))
		$lines.Add('')
		foreach ($e in $Evidence) {
			$lines.Add("<details open><summary>$([System.Net.WebUtility]::HtmlEncode($e.Label))</summary>")
			$lines.Add('')
			$lines.Add((ConvertTo-FencedText $e.Text))
			$lines.Add('')
			$lines.Add('</details>')
			$lines.Add('')
		}
	}

	Limit-Text ($lines -join "`n") $Max
}

function Get-LogExcerpt {
	param([string[]]$Lines = @(), [int]$TailLines = 30, [int]$MaxErrorLines = 40, [int]$Max = 6000)
	$clean = @($Lines | ForEach-Object { $_ -replace '^\d{4}-\d\d-\d\dT[\d:.]+Z ', '' })
	$tailStart = [Math]::Max(0, $clean.Count - $TailLines)
	$errors = for ($i = 0; $i -lt $tailStart; $i++) {
		if ($clean[$i] -match '(?i)\berror\b|##\[error\]|\bfail(ed|ure)?\b|exception') { $clean[$i] }
	}
	$errors = @($errors | Select-Object -Last $MaxErrorLines)
	$parts = @()
	if ($errors.Count -gt 0) { $parts += $errors; $parts += '…' }
	$parts += $clean[$tailStart..($clean.Count - 1)]
	$text = $parts -join "`n"
	if ($text.Length -gt $Max) { $text = '…' + $text.Substring($text.Length - $Max) }
	$text
}

#endregion

#region publishing decisions

# The newest push builds plus the newest nightlies, which alone run the nightly-only lanes, newest
# first, without those too far behind the newest to count.
function Select-HealthBuilds {
	param([AllowEmptyCollection()][object[]]$Recent = @(), [AllowEmptyCollection()][object[]]$Nightly = @(), [timespan]$MaxAge = $script:BuildWindow)
	$all = @(@(@($Recent) + @($Nightly)) | Where-Object { $_ } | Group-Object { "$($_.id)" } | ForEach-Object { $_.Group[0] } |
			Sort-Object { ConvertTo-UtcDate (Get-Prop $_ 'queueTime') } -Descending)
	Select-BuildWindow -Builds $all -MaxAge $MaxAge
}

# Never drops a tracked signature (recovery depends on all of them). Over the budget they shrink
# to short hashes instead; only the fix attempt history is trimmed.
function Format-StatusMarker {
	param([object[]]$Breaks = @(), [string[]]$Attempted = @(), [int]$Budget = 30000)
	$build = {
		param([bool]$Hash)
		$data = [ordered]@{
			breaks    = @($Breaks | ForEach-Object { [ordered]@{ title = "$($_.title)"; signatures = @($_.signatures | ForEach-Object { if ($Hash -and -not "$_".StartsWith('#')) { Get-SignatureHash "$_" } else { "$_" } }); phases = @($_.phases) } })
			attempted = @($Attempted | Select-Object -Last 300)
		}
		# EscapeHtml keeps a '-->' in a title from closing the comment.
		"$script:StatusMarkerPrefix$($data | ConvertTo-Json -Compress -Depth 5 -EscapeHandling EscapeHtml) -->"
	}
	$marker = & $build $false
	if ($marker.Length -gt $Budget) { $marker = & $build $true }
	$marker
}

function Read-StatusMarker {
	param([Parameter(Position = 0)][AllowEmptyString()][AllowNull()][string]$Body)
	$m = [regex]::Match("$Body", [regex]::Escape($script:StatusMarkerPrefix) + '(\{.*?\}) -->')
	if (-not $m.Success) { return $null }
	try { $m.Groups[1].Value | ConvertFrom-Json } catch { $null }
}

function Get-ShortTitle {
	param([Parameter(Position = 0)][string]$Title)
	$Title -replace '^Master CI( infra| flaky)?: ', ''
}

function Format-StatusTitle {
	param([Parameter(Mandatory)][object[]]$Breaks)
	$first = Get-ShortTitle "$($Breaks[0].title)"
	$more = if ($Breaks.Count -gt 1) { " (+$($Breaks.Count - 1) more)" } else { '' }
	$title = "Master CI is failing: $first$more"
	if ($title.Length -gt 200) { $title = $title.Substring(0, 197 - $more.Length) + '...' + $more }
	$title
}

function Format-StatusBody {
	param(
		[object[]]$Breaks = @(),
		[object[]]$Intermittent = @(),
		[object[]]$Lingering = @(),
		# Tracked in the marker only: lanes of a signature that is a current break.
		[object[]]$Folded = @(),
		[string[]]$Attempted = @(),
		[object[]]$Builds = @(),
		[string]$RunUrl)
	$lines = [System.Collections.Generic.List[string]]::new()
	$count = if ($Breaks.Count -eq 1) { '1 break' } else { "$($Breaks.Count) breaks" }
	$lines.Add('> [!CAUTION]')
	$latest = if ($Builds.Count -gt 0) { " Latest build: $(Format-BuildLink $Builds[0])." } else { '' }
	$lines.Add("> ``master`` CI is failing: **$count**.$latest")
	$lines.Add('')
	# Leave room for the lists and the marker under GitHub's 65536-character limit.
	$each = if ($Breaks.Count -gt 0) { [Math]::Max(2000, [int](48000 / $Breaks.Count)) } else { 0 }
	$i = 0
	foreach ($b in $Breaks) {
		$i++
		$lines.Add("## $i. $(Get-ShortTitle $b.title)$(if ($b.isInfra) { ' _(infra)_' })")
		$lines.Add('')
		$lines.Add((Limit-Text "$($b.details)" $each))
		$lines.Add('')
	}
	if ($Intermittent.Count -gt 0) {
		$lines.Add("## Intermittent ($($Intermittent.Count))")
		$lines.Add('')
		$lines.Add('Failed in consecutive builds but passed in later builds of other branches, so they are left to the weekly flaky tests report and get no fix attempt.')
		$lines.Add('')
		foreach ($f in $Intermittent) { $lines.Add("- $(Get-ShortTitle $f.title)") }
		$lines.Add('')
	}
	if ($Lingering.Count -gt 0) {
		$lines.Add("## Waiting to recover ($($Lingering.Count))")
		$lines.Add('')
		$lines.Add('No longer confirmed, but their lanes have not passed in the 2 newest builds that ran them yet.')
		$lines.Add('')
		foreach ($l in $Lingering) { $lines.Add("- $(Get-ShortTitle $l.title)") }
		$lines.Add('')
	}
	$lines.Add('---')
	$by = if ($RunUrl) { "[master health workflow]($RunUrl)" } else { 'master health workflow' }
	$lines.Add("_Maintained by the $by. It rewrites this issue on every run, closes it once every break has passed again, and opens a new one on the next failure._")
	$lines.Add('')
	$marker = Format-StatusMarker -Breaks (@($Breaks) + @($Lingering) + @($Folded)) -Attempted $Attempted
	# The marker goes last and is never cut: without it the next run would not find this issue.
	(Limit-Text ($lines -join "`n") ([Math]::Max(0, 65000 - $marker.Length - 2))) + "`n`n" + $marker
}

function Get-AttemptId {
	param($Break, [string]$Signature)
	"$((@($Break.phases) | Sort-Object) -join ',')|$Signature"
}

function Test-SameSignature {
	param([string]$A, [string]$B)
	$A -eq $B -or (Test-SignatureMatch $A $B) -or (Test-SignatureMatch $B $A)
}

# Two attempt ids overlap when they name the same signature and share a lane: one break whose
# lanes changed (a nightly lane joined or recovered first), which needs no second attempt.
function Test-AttemptOverlap {
	param([string]$A, [string]$B)
	$left = $A -split '\|', 2
	$right = $B -split '\|', 2
	if ($left.Count -lt 2 -or $right.Count -lt 2 -or -not (Test-SameSignature $left[1] $right[1])) { return $false }
	$pa = @($left[0] -split ',' | Where-Object { $_ })
	$pb = @($right[0] -split ',' | Where-Object { $_ })
	if ($pa.Count -eq 0 -or $pb.Count -eq 0) { return $pa.Count -eq $pb.Count }
	@($pa | Where-Object { $pb -contains $_ }).Count -gt 0
}

# One issue tracks every break on master while it lasts. Returns what publish should do with it,
# the per-failure issues from before to close, and the new breaks to attempt a fix for.
function Select-StatusAction {
	param(
		[AllowEmptyCollection()][object[]]$Confirmed = @(),
		[AllowEmptyCollection()][object[]]$OpenIssues = @(),
		[AllowEmptyCollection()][object[]]$Builds = @(),
		[int]$MaxFixes = 2,
		[int]$RecoveryBuilds = 2)

	$statusIssues = @($OpenIssues | Where-Object { Read-StatusMarker (Get-Prop $_ 'body' '') } | Sort-Object { [int]$_.number })
	$legacy = @($OpenIssues | Where-Object { -not (Read-StatusMarker (Get-Prop $_ 'body' '')) -and (Read-IssueMarker (Get-Prop $_ 'body' '')) } | ForEach-Object { [int]$_.number })
	$status = $statusIssues | Select-Object -First 1
	$marker = if ($status) { Read-StatusMarker $status.body } else { $null }

	$breaks = @($Confirmed | Where-Object { -not (Get-Prop $_ 'intermittent' $false) })
	$intermittent = @($Confirmed | Where-Object { Get-Prop $_ 'intermittent' $false })
	$current = @($Confirmed | ForEach-Object { $b = $_; @($b.signatures) | ForEach-Object { Get-AttemptId $b $_; Get-AttemptId $b (Get-SignatureHash "$_") } })
	$hasSignature = { param($Items, [string]$Sig, [string]$Lane) @($Items | Where-Object { (-not $Lane -or @($_.phases) -contains $Lane) -and @($_.signatures | Where-Object { Test-SameSignature "$_" $Sig }).Count -gt 0 }).Count -gt 0 }

	# Every earlier signature stays, lane by lane, until it is confirmed again in that lane or the lane
	# passes twice. One that is a current break shows only there; its other open lanes are kept out of sight.
	$lingering = [System.Collections.Generic.List[object]]::new()
	$folded = [System.Collections.Generic.List[object]]::new()
	foreach ($prev in @(Get-Prop $marker 'breaks' @())) {
		$phases = @($prev.phases)
		$show = [ordered]@{}
		$fold = [ordered]@{}
		foreach ($sig in @($prev.signatures)) {
			if ($phases.Count -eq 0) {
				$lanes = @()
				$open = $current -notcontains (Get-AttemptId $prev $sig) -and -not (Test-Recovered -Builds $Builds -Signature $sig -Phases @() -Clean $RecoveryBuilds)
			}
			else {
				$lanes = @($phases | Where-Object { -not (& $hasSignature $Confirmed "$sig" $_) -and -not (Test-Recovered -Builds $Builds -Signature $sig -Phases @($_) -Clean $RecoveryBuilds) })
				$open = $lanes.Count -gt 0
			}
			if (-not $open) { continue }
			if (& $hasSignature $breaks "$sig" $null) { $fold["$sig"] = $lanes } else { $show["$sig"] = $lanes }
		}
		foreach ($pair in @(@($show, $lingering), @($fold, $folded))) {
			$map = $pair[0]
			if ($map.Count -eq 0) { continue }
			$used = @($map.Values | ForEach-Object { $_ })
			$pair[1].Add([pscustomobject]@{ title = $prev.title; signatures = @($map.Keys); phases = @($phases | Where-Object { $used -contains $_ }) })
		}
	}

	$action = if ($status) {
		if ($breaks.Count -eq 0 -and $lingering.Count -eq 0 -and $folded.Count -eq 0) { 'close' } else { 'update' }
	}
	elseif ($breaks.Count -gt 0) { 'create' }
	else { 'none' }

	# Attempts are per signature and lane, and forgotten once the signature is no longer tracked
	# there, so the same test breaking again later, or in an unrelated lane, gets its own attempt.
	$tracked = @(@($breaks) + @($lingering) + @($folded) | ForEach-Object { $b = $_; @($b.signatures) | ForEach-Object { Get-AttemptId $b $_ } })
	$attempted = [System.Collections.Generic.List[string]]::new()
	if ($action -ne 'create') {
		foreach ($a in @(Get-Prop $marker 'attempted' @())) {
			if (@($tracked | Where-Object { Test-AttemptOverlap "$a" $_ }).Count -gt 0) { $attempted.Add("$a") }
		}
	}
	$isAttempted = { param([string]$Id) @($attempted | Where-Object { Test-AttemptOverlap $_ $Id }).Count -gt 0 }
	$fixes = @(if ($action -in 'create', 'update') {
			$breaks | Where-Object { $b = $_; -not $b.isInfra -and @($b.signatures | Where-Object { & $isAttempted (Get-AttemptId $b $_) }).Count -eq 0 } | Select-Object -First $MaxFixes
		})
	foreach ($f in $fixes) { foreach ($sig in @($f.signatures)) { $attempted.Add((Get-AttemptId $f $sig)) } }
	# Record the lanes an attempted break has now, so it still overlaps once its first lanes recover.
	foreach ($b in $breaks) {
		foreach ($sig in @($b.signatures)) {
			$id = Get-AttemptId $b $sig
			if (-not $attempted.Contains($id) -and (& $isAttempted $id)) { $attempted.Add($id) }
		}
	}

	[pscustomobject]@{
		Action       = $action
		Number       = if ($status) { [int]$status.number } else { $null }
		Breaks       = $breaks
		Intermittent = $intermittent
		Lingering    = @($lingering)
		Folded       = @($folded)
		Attempted    = @($attempted)
		Fixes        = $fixes
		Legacy       = $legacy
		Duplicates   = @($statusIssues | Select-Object -Skip 1 | ForEach-Object { [int]$_.number })
	}
}

# Signatures the status issue and any per-failure issue still track, for the flaky report to skip.
function Get-TrackedSignatures {
	param([AllowEmptyCollection()][object[]]$OpenIssues = @())
	foreach ($i in $OpenIssues) {
		$body = Get-Prop $i 'body' ''
		$status = Read-StatusMarker $body
		if ($status) { @(Get-Prop $status 'breaks' @()) | ForEach-Object { @($_.signatures) }; continue }
		$legacy = Read-IssueMarker $body
		if ($legacy) { @(Get-Prop $legacy 'signatures' @($legacy.signature)) }
	}
}

# gh and ConvertFrom-Json may hand over ISO strings or already-parsed dates.
function ConvertTo-UtcDate {
	param([Parameter(Position = 0)]$Value)
	if ($null -eq $Value -or "$Value" -eq '') { return $null }
	if ($Value -is [datetime]) { return $Value.ToUniversalTime() }
	[datetimeoffset]::Parse("$Value", [cultureinfo]::InvariantCulture).UtcDateTime
}

function Format-UtcDate {
	param([Parameter(Position = 0)]$Value)
	$d = ConvertTo-UtcDate $Value
	if ($d) { $d.ToString('o', [cultureinfo]::InvariantCulture) } else { '' }
}

function Get-FixReportOutcome {
	param([Parameter(Position = 0)][AllowEmptyString()][AllowNull()][string]$Text)
	$m = [regex]::Match("$Text", '(?im)^\s*outcome:\s*(fixed|analysis-only|gave-up)\s*$')
	if ($m.Success) { $m.Groups[1].Value.ToLowerInvariant() } else { 'missing' }
}

#endregion

#region flaky tests

function Get-TestObservations {
	param([Parameter(Mandatory)]$Build, [object[]]$FailedResults = @(), [hashtable]$Runs = @{})
	$branch = Get-SourceBranch $Build
	$date = [datetime](Get-Prop $Build 'finishTime' ([datetime]::UtcNow))
	$nightly = (Test-NightlyBuild $Build)
	foreach ($f in @(Get-BuildFailures -Timeline ([pscustomobject]@{ records = @() }) -FailedResults $FailedResults -Runs $Runs)) {
		foreach ($r in @($f.Results | Group-Object Platform | ForEach-Object { $_.Group[0] })) {
			[pscustomobject]@{ Test = $f.TestName; Branch = $branch; BuildId = [int]$Build.id; Platform = $r.Platform; Date = $date; RunId = $r.RunId; ResultId = $r.ResultId; Nightly = $nightly; Phases = @($f.Phases) }
		}
	}
}

function Get-TestMethod {
	param([string]$Name)
	$Name -replace '\(.*$', ''
}

function Test-NightlyBuild {
	param($Build)
	"$(Get-Prop $Build 'reason' '')" -eq 'schedule'
}

# Counts distinct source branches, not builds: a PR that breaks a test and is re-queued ten
# times is one broken branch, not a flaky test. Data rows of one method count as one test.
# Nightly-only lanes never run on PR branches, so there a test that failed in some of the
# nightlies that ran its lane but not all of them counts too.
# $NightlyRuns: the nightlies read, as { BuildId; PassedPhases }.
function Get-FlakyTests {
	param([AllowEmptyCollection()][object[]]$Observations = @(), [int]$MinBranches = 3, [string[]]$Exclude = @(), [AllowEmptyCollection()][object[]]$NightlyRuns = @(), [int]$MinNightlies = 2)
	$excluded = @($Exclude | ForEach-Object { Get-TestMethod $_ })
	# A lane with failed tests ran its tests, even though it didn't pass.
	$testPhases = @{}
	foreach ($o in @($Observations | Where-Object { Get-Prop $_ 'Nightly' $false })) {
		foreach ($p in @(Get-Prop $o 'Phases' @())) { $testPhases["$($o.BuildId)|$p"] = $true }
	}
	$Observations | Group-Object { Get-TestMethod $_.Test } | ForEach-Object {
		if ($excluded -contains $_.Name) { return }
		$branches = @($_.Group.Branch | Sort-Object -Unique)
		$nightlyObs = @($_.Group | Where-Object { Get-Prop $_ 'Nightly' $false })
		$nightlies = @($nightlyObs | ForEach-Object BuildId | Sort-Object -Unique).Count
		$lanes = @($nightlyObs | ForEach-Object { @(Get-Prop $_ 'Phases' @()) } | Where-Object { $_ } | Sort-Object -Unique)
		$ran = @($NightlyRuns | Where-Object {
				$run = $_
				$lanes.Count -eq 0 -or @($lanes | Where-Object { @($run.PassedPhases) -contains $_ -or $testPhases.ContainsKey("$($run.BuildId)|$_") }).Count -gt 0
			}).Count
		$intermittentNightly = $nightlies -ge $MinNightlies -and $nightlies -lt $ran
		if ($branches.Count -lt $MinBranches -and -not $intermittentNightly) { return }
		$method = $_.Name
		$last = $_.Group | Sort-Object Date -Descending | Select-Object -First 1
		[pscustomobject]@{
			Test        = $method
			Cases       = @($_.Group.Test | Sort-Object -Unique | ForEach-Object { $_.Substring($method.Length) } | Where-Object { $_ })
			Branches    = $branches.Count
			Builds      = @($_.Group.BuildId | Sort-Object -Unique).Count
			Nightlies   = $nightlies
			NightlyRuns = $ran
			Platforms   = @($_.Group.Platform | Sort-Object -Unique)
			OnMaster    = $branches -contains 'master'
			LastBuildId = $last.BuildId
			LastBranch  = $last.Branch
			LastDate    = $last.Date
		}
	} | Sort-Object @{ Expression = 'Branches'; Descending = $true }, @{ Expression = 'Builds'; Descending = $true }, Test
}

#endregion

#region flaky steps

# One build's failed steps that are not failed tests: a crash, a hang or a broken build step.
# Previous attempts count too, since a job that is retried until green leaves a green build.
function New-StepRecord {
	param([Parameter(Mandatory)]$Build, [Parameter(Mandatory)]$Timeline, [object[]]$PreviousTimelines = @(), [object[]]$FailedResults = @(), [hashtable]$Runs = @{})
	$toSteps = {
		param($t)
		foreach ($f in @(Get-BuildFailures -Timeline $t -FailedResults $FailedResults -Runs $Runs)) {
			if ($f.Kind -eq 'test') { continue }
			# Fails on a draft and passes once it's ready for review, on the same commit.
			if ($f.TaskName -eq 'Check draft pull request') { continue }
			[pscustomobject]@{
				Signature = $f.Signature
				Title     = Format-StepName $f
				Phases    = @($f.Phases)
				IsInfra   = $f.IsInfra
				Message   = $f.Messages | Select-Object -First 1
				Job       = $f.Jobs | Select-Object -First 1
				LogId     = $f.Logs | ForEach-Object LogId | Select-Object -First 1
			}
		}
	}
	[pscustomobject]@{
		BuildId  = [int]$Build.id
		Sha      = "$($Build.sourceVersion)"
		Branch   = Get-SourceBranch $Build
		Date     = [datetime](Get-Prop $Build 'finishTime' ([datetime]::UtcNow))
		Ran      = @(Get-RanPhases $Timeline)
		Final    = @(& $toSteps $Timeline)
		Previous = @(foreach ($p in $PreviousTimelines) { & $toSteps $p })
	}
}

# A step that failed and passed on the same commit, through a retry or a re-queued build, is
# flaky. Counting commits rather than branches keeps PRs that really break a step out.
function Get-FlakySteps {
	param([AllowEmptyCollection()][object[]]$Records = @(), [int]$MinCommits = 1, [string[]]$Exclude = @())
	$entries = [ordered]@{}
	foreach ($r in $Records) {
		foreach ($pair in @(@($r.Final | ForEach-Object { @{ F = $_; Retry = $false } }) + @($r.Previous | ForEach-Object { @{ F = $_; Retry = $true } }))) {
			if (-not $pair) { continue }
			$sig = $pair.F.Signature
			if ($Exclude -contains $sig) { continue }
			if (-not $entries.Contains($sig)) { $entries[$sig] = [System.Collections.Generic.List[object]]::new() }
			$entries[$sig].Add([pscustomobject]@{ Record = $r; Failure = $pair.F; Retry = $pair.Retry })
		}
	}
	$out = foreach ($sig in $entries.Keys) {
		$list = $entries[$sig]
		$phases = @($list[0].Failure.Phases)
		$passed = @($Records | Where-Object {
				$ran = @($_.Ran)
				@($phases | Where-Object { $ran -notcontains $_ }).Count -eq 0 -and @($_.Final | ForEach-Object Signature) -notcontains $sig
			})
		$passedShas = @($passed | ForEach-Object Sha | Sort-Object -Unique)
		$passedIds = @($passed | ForEach-Object BuildId)
		$commits = @($list.Record.Sha | Sort-Object -Unique | Where-Object { $passedShas -contains $_ })
		if ($commits.Count -lt $MinCommits) { continue }
		$last = $list | Sort-Object @{ Expression = { $_.Record.Date }; Descending = $true }, @{ Expression = { $_.Record.BuildId }; Descending = $true } | Select-Object -First 1
		[pscustomobject]@{
			Signature   = $sig
			Title       = $list[0].Failure.Title
			IsInfra     = [bool]($list.Failure | Where-Object IsInfra)
			Commits     = $commits.Count
			RetryPasses = @($list | Where-Object { $_.Retry -and $passedIds -contains $_.Record.BuildId } | ForEach-Object { $_.Record.BuildId } | Sort-Object -Unique).Count
			Failures    = $list.Count
			Runs        = @($Records | Where-Object { $ran = @($_.Ran); @($phases | Where-Object { $ran -notcontains $_ }).Count -eq 0 }).Count
			Branches    = @($list.Record.Branch | Sort-Object -Unique).Count
			Jobs        = @($list.Failure.Job | Where-Object { $_ } | Sort-Object -Unique)
			Messages    = @($list.Failure.Message | Where-Object { $_ } | Group-Object | Sort-Object Count -Descending | Select-Object -First 3 | ForEach-Object Name)
			LastBuildId = $last.Record.BuildId
			LastBranch  = $last.Record.Branch
			LastLogId   = $last.Failure.LogId
		}
	}
	@($out) | Sort-Object @{ Expression = 'Commits'; Descending = $true }, @{ Expression = 'RetryPasses'; Descending = $true }, @{ Expression = 'Failures'; Descending = $true }, Title
}

#endregion

#region flaky report

# "macOS Skia Runtime Tests" + "macOS WebGPU Runtime Tests" -> "Skia: macOS; WebGPU: macOS".
function Format-PlatformSummary {
	param([Parameter(Position = 0)][string[]]$Platforms = @(), [string]$Separator = '; ')
	$groups = [ordered]@{}
	$plain = [System.Collections.Generic.List[string]]::new()
	foreach ($p in $Platforms) {
		$name = ($p -replace '\s+Runtime Tests$', '').Trim()
		$parts = $name -split ' ', 2
		if ($parts.Count -lt 2) { Add-Unique $plain $name; continue }
		$os = $parts[0] -replace '^WebAssembly$', 'WASM'
		if (-not $groups.Contains($parts[1])) { $groups[$parts[1]] = New-StringList }
		Add-Unique $groups[$parts[1]] $os
	}
	$out = @($groups.Keys | Sort-Object | ForEach-Object { "${_}: $(@($groups[$_] | Sort-Object) -join ', ')" }) + @($plain | Sort-Object)
	$out -join $Separator
}

# The assertion message without the exception type and the stack trace.
function Get-ErrorSummary {
	param([Parameter(Position = 0)][AllowEmptyString()][AllowNull()][string]$Text, [int]$Max = 600)
	$lines = @("$Text" -split "`r?`n" | ForEach-Object { $_ } | Where-Object { $_ -notmatch '^\s+at ' -and $_ -notmatch '^--- End of' })
	$msg = (($lines | Select-Object -First 8) -join "`n").Trim() -replace '^[\w.]+Exception: ', ''
	if ($msg.Length -gt $Max) { $msg = $msg.Substring(0, $Max) + '…' }
	$msg
}

# Code blocks do not wrap on GitHub, so long assertion messages would scroll sideways.
function Format-Wrapped {
	param([Parameter(Position = 0)][AllowEmptyString()][string]$Text, [int]$Width = 100)
	$out = foreach ($line in $Text -split "`n") {
		$current = ''
		foreach ($word in $line -split ' ') {
			if ($current -and ($current.Length + 1 + $word.Length) -gt $Width) { $current; $current = $word }
			elseif ($current) { $current += " $word" }
			else { $current = $word }
		}
		$current
	}
	$out -join "`n"
}

function Format-FlakyReport {
	param(
		[AllowEmptyCollection()][object[]]$Flaky = @(),
		[hashtable]$Errors = @{},
		[AllowEmptyCollection()][object[]]$Steps = @(),
		[hashtable]$StepLogs = @{},
		[int]$Days = 7,
		[int]$BuildCount,
		[int]$NightlyBuilds = 0,
		[int]$MinNightlies = 2,
		[int]$MinBranches = 3,
		[int]$MinCommits = 1,
		[int]$MaxRows = 60,
		[string]$RunUrl)

	$lines = [System.Collections.Generic.List[string]]::new()
	$lines.Add("What failed intermittently in the last $Days days of ``Uno.UI - CI`` ($BuildCount builds, PRs included). Expand an entry for the details.")
	$lines.Add('')
	$lines.Add("<sub>Anything tracked by an open master-health issue is left out. Updated weekly; last week's report is in the edit history.</sub>")
	$lines.Add('')
	$lines.Add('## Runtime tests')
	$lines.Add('')
	$nightlyRule = if ($NightlyBuilds -gt 0) { ", or in at least $MinNightlies of the nightly builds that ran it (but not all of them), since only nightlies run some lanes" } else { '' }
	$lines.Add("Tests that failed on at least **$MinBranches different branches**$nightlyRule, most branches first. ★ = also failed on ``master``. A failure means all 3 in-harness attempts failed in that build.")
	$lines.Add('')
	if (@($Flaky).Count -eq 0) {
		$lines.Add('_Nothing crossed the threshold this week._ 🎉')
		$lines.Add('')
	}
	$rank = 0
	foreach ($f in @($Flaky | Select-Object -First $MaxRows)) {
		$rank++
		$cases = @(Get-Prop $f 'Cases' @())
		$caseNote = switch ($cases.Count) { 0 { '' } 1 { ' (1 case)' } default { " ($_ cases)" } }
		$star = if ($f.OnMaster) { ' ★' } else { '' }
		$branchNote = if ($f.Branches -eq 1) { '1 branch' } else { "$($f.Branches) branches" }
		$nightlies = [int](Get-Prop $f 'Nightlies' 0)
		$nightlyNote = if ($nightlies -gt 0 -and $NightlyBuilds -gt 0) { " · $nightlies/$(Get-Prop $f 'NightlyRuns' $NightlyBuilds) nightlies" } else { '' }
		$lines.Add("<details><summary><b>$rank. $([System.Net.WebUtility]::HtmlEncode((Get-ShortTestName $f.Test)))</b>$caseNote · $branchNote$star · $($f.Builds) builds$nightlyNote</summary>")
		$lines.Add('')
		$lines.Add("- **Platforms:** $(Format-PlatformSummary @($f.Platforms))")
		if ($cases.Count -gt 0) {
			$caseList = @($cases | ForEach-Object { '`' + $_ + '`' }) -join ', '
			$lines.Add("- **Cases:** $caseList")
		}
		$lines.Add("- **Full name:** ``$($f.Test)``")
		$lines.Add("- **Last failure:** [build $($f.LastBuildId)]($script:AdoBuildWeb$($f.LastBuildId)) on ``$(Get-Prop $f 'LastBranch' '?')``")
		$err = Get-ErrorSummary $Errors[$f.Test]
		if ($err) {
			$lines.Add('')
			$lines.Add((ConvertTo-FencedText (Format-Wrapped $err)))
		}
		$lines.Add('')
		$lines.Add('</details>')
		$lines.Add('')
	}
	$more = @($Flaky).Count - $MaxRows
	if ($more -gt 0) { $lines.Add("_…and $more more tests; see the workflow run summary._"); $lines.Add('') }

	$lines.Add('## CI steps')
	$lines.Add('')
	$lines.Add("Steps that failed without a failed test to show for it (a crash, a hang, a timeout, a flaky build step) and then passed on the **same commit**, through a retry or a re-queued build$(if ($MinCommits -gt 1) { ", on at least $MinCommits commits" }). Most commits first.")
	$lines.Add('')
	if (@($Steps).Count -eq 0) {
		$lines.Add('_No step failed and passed on the same commit often enough this week._ 🎉')
		$lines.Add('')
	}
	$rank = 0
	foreach ($s in @($Steps | Select-Object -First $MaxRows)) {
		$rank++
		$infra = if ($s.IsInfra) { ' (infra)' } else { '' }
		$retries = if ($s.RetryPasses -gt 0) { " · $($s.RetryPasses) passed on retry" } else { '' }
		$lines.Add("<details><summary><b>$rank. $([System.Net.WebUtility]::HtmlEncode($s.Title))</b>$infra · $($s.Commits) commit$(if ($s.Commits -ne 1) { 's' })$retries · failed $($s.Failures)× in $($s.Runs) builds</summary>")
		$lines.Add('')
		$lines.Add("- **Jobs:** $(@($s.Jobs) -join ', ')")
		$messages = @($s.Messages | ForEach-Object { '`' + ($_ -replace '`', "'") + '`' })
		if ($messages.Count -gt 0) { $lines.Add("- **Errors:** $($messages -join '; ')") }
		$lines.Add("- **Last failure:** [build $($s.LastBuildId)]($script:AdoBuildWeb$($s.LastBuildId)) on ``$($s.LastBranch)``")
		$log = $StepLogs[$s.Signature]
		if ($log) {
			$lines.Add('')
			$lines.Add((ConvertTo-FencedText $log))
		}
		$lines.Add('')
		$lines.Add('</details>')
		$lines.Add('')
	}
	$more = @($Steps).Count - $MaxRows
	if ($more -gt 0) { $lines.Add("_…and $more more steps; see the workflow run summary._"); $lines.Add('') }

	$lines.Add('---')
	$by = if ($RunUrl) { "[flaky tests workflow]($RunUrl)" } else { 'flaky tests workflow' }
	$lines.Add("_Generated by the $by._")
	$lines.Add('')
	$lines.Add($script:FlakyMarker)
	Limit-Text ($lines -join "`n") 60000
}

#endregion

#region Azure DevOps (anonymous REST)

function Invoke-AdoRequest {
	param([Parameter(Mandatory, Position = 0)][string]$Uri, [int]$Attempts = 4)
	for ($i = 1; ; $i++) {
		$code = 0
		try {
			$resp = Invoke-WebRequest -Uri $Uri -MaximumRedirection 0 -SkipHttpErrorCheck -ErrorAction Stop
			$code = [int]$resp.StatusCode
			if ($code -eq 200) { return $resp }
		}
		catch {
			if ($i -ge $Attempts) { throw }
		}
		if ($code -in 301, 302, 401, 403, 404 -or $i -ge $Attempts) { throw "GET $Uri failed: HTTP $code" }
		Start-Sleep -Seconds ([Math]::Min(60, 5 * $i))
	}
}

function Invoke-AdoJson {
	param([Parameter(Mandatory, Position = 0)][string]$Uri)
	(Invoke-AdoRequest $Uri).Content | ConvertFrom-Json -Depth 64
}

function Get-AdoBuilds {
	param([string]$Branch, [int]$Top = 10, [Nullable[datetime]]$MinTime, [string]$Reason)
	$q = "definitions=$script:DefinitionId&statusFilter=completed&queryOrder=finishTimeDescending&`$top=$Top&api-version=7.1"
	if ($Branch) { $q += "&branchName=$([uri]::EscapeDataString($Branch))" }
	if ($Reason) { $q += "&reasonFilter=$Reason" }
	if ($MinTime) { $q += "&minTime=$([uri]::EscapeDataString($MinTime.ToUniversalTime().ToString('o')))" }
	@((Invoke-AdoJson "$script:AdoApi/build/builds?$q").value)
}

function Get-AdoTimeline {
	param([Parameter(Mandatory)][int]$BuildId)
	Invoke-AdoJson "$script:AdoApi/build/builds/$BuildId/timeline?api-version=7.1"
}

# A retried job keeps only its last attempt in the build timeline; earlier ones have their own.
function Get-AdoPreviousTimelines {
	param([Parameter(Mandatory)][int]$BuildId, [Parameter(Mandatory)]$Timeline)
	$ids = @(Get-Prop $Timeline 'records' @() | Where-Object { $_.type -eq 'Job' } |
			ForEach-Object { @(Get-Prop $_ 'previousAttempts' @()) } | Where-Object { $_ } | ForEach-Object { "$($_.timelineId)" } | Sort-Object -Unique)
	foreach ($id in $ids) { Invoke-AdoJson "$script:AdoApi/build/builds/$BuildId/timeline/$id`?api-version=7.1" }
}

function Get-AdoFailedResults {
	param([Parameter(Mandatory)][int]$BuildId)
	$all = [System.Collections.Generic.List[object]]::new()
	$token = $null
	do {
		$uri = "$script:AdoTestApi/testresults/resultsbybuild?buildId=$BuildId&outcomes=Failed&`$top=1000&api-version=7.1-preview.1"
		if ($token) { $uri += "&continuationToken=$([uri]::EscapeDataString($token))" }
		$resp = Invoke-AdoRequest $uri
		foreach ($v in @(($resp.Content | ConvertFrom-Json -Depth 64).value)) { if ($v) { $all.Add($v) } }
		$token = @($resp.Headers['x-ms-continuationtoken']) | Select-Object -First 1
	} while ($token)
	$all.ToArray()
}

$script:RunCache = @{}
function Get-AdoTestRun {
	param([Parameter(Mandatory)][string]$RunId)
	if (-not $script:RunCache.ContainsKey($RunId)) {
		$script:RunCache[$RunId] = Invoke-AdoJson "$script:AdoApi/test/runs/$RunId`?api-version=7.1"
	}
	$script:RunCache[$RunId]
}

function Get-AdoTestResult {
	param([Parameter(Mandatory)][string]$RunId, [Parameter(Mandatory)][string]$ResultId)
	Invoke-AdoJson "$script:AdoApi/test/Runs/$RunId/results/$ResultId`?api-version=7.1"
}

function Get-AdoLog {
	param([Parameter(Mandatory)][int]$BuildId, [Parameter(Mandatory)][int]$LogId)
	"$((Invoke-AdoRequest "$script:AdoApi/build/builds/$BuildId/logs/$LogId`?api-version=7.1").Content)" -split "`r?`n"
}

function Get-RunsForResults {
	param([object[]]$Results = @())
	$runs = @{}
	foreach ($id in @($Results | Where-Object { $_ -and "$(Get-Prop $_ 'automatedTestStorage' '')" -notlike '*-screenshots' } | ForEach-Object { "$($_.runId)" } | Sort-Object -Unique)) {
		$runs[$id] = Get-AdoTestRun $id
	}
	$runs
}

function Get-BuildSnapshot {
	param([Parameter(Mandatory)]$Build)
	$timeline = Get-AdoTimeline $Build.id
	$results = @(if ($Build.result -ne 'succeeded') { Get-AdoFailedResults $Build.id })
	New-BuildSnapshot -Build $Build -Timeline $timeline -FailedResults $results -Runs (Get-RunsForResults $results)
}

function Get-FailureEvidence {
	param([Parameter(Mandatory)]$Failure, [Parameter(Mandatory)]$Build, [int]$Max = 3)
	if ($Failure.Kind -eq 'test') {
		foreach ($r in @($Failure.Results | Group-Object Platform | ForEach-Object { $_.Group[0] } | Select-Object -First $Max)) {
			$text = try {
				$d = Get-AdoTestResult "$($r.RunId)" "$($r.ResultId)"
				@("$(Get-Prop $d 'errorMessage' '')", "$(Get-Prop $d 'stackTrace' '')") -join "`n"
			}
			catch { "(could not fetch the result: $($_.Exception.Message))" }
			[pscustomobject]@{ Label = $r.Platform; Text = $text.Trim() }
		}
		return
	}
	foreach ($l in @($Failure.Logs | Select-Object -First ([Math]::Min($Max, 2)))) {
		$text = try { Get-LogExcerpt -Lines (Get-AdoLog $Build.Id $l.LogId) }
		catch { "(could not fetch the log: $($_.Exception.Message))" }
		[pscustomobject]@{ Label = "$($l.Job) - $($Failure.TaskName ?? 'job log')"; Text = $text }
	}
}

function Get-SourceBranch {
	param($Build)
	$pr = Get-Prop (Get-Prop $Build 'triggerInfo') 'pr.sourceBranch'
	$branch = if ($pr) { $pr } else { "$($Build.sourceBranch)" }
	$branch -replace '^refs/heads/', ''
}

#endregion

#region GitHub

# A matrix needs a flat JSON array; -AsArray on an array input nests it in a second one.
$script:ContainsCache = @{}

# What GitHub says about $Head relative to $Base: its status and the files it changes. Only real
# answers are cached; a failed call is reported and retried, never remembered as "no".
function Get-CommitComparison {
	param([Parameter(Mandatory)][string]$Base, [Parameter(Mandatory)][string]$Head, [string]$Repo = 'unoplatform/uno')
	$key = "$Base...$Head"
	if (-not $script:ContainsCache.ContainsKey($key)) {
		$json = & gh api "repos/$Repo/compare/$key" --jq '{status: .status, files: [.files[].filename]}' 2>&1
		if ($LASTEXITCODE -ne 0) {
			Write-Warning "Could not compare $key ($LASTEXITCODE): $json"
			return $null
		}
		$script:ContainsCache[$key] = "$json" | ConvertFrom-Json
	}
	$script:ContainsCache[$key]
}

# Whether $Head (e.g. a PR's merge commit) includes $Base. Unknown counts as no, which only
# makes a failure less likely to pass as intermittent.
function Test-CommitContains {
	param([Parameter(Mandatory)][string]$Base, [Parameter(Mandatory)][string]$Head, [string]$Repo = 'unoplatform/uno')
	$c = Get-CommitComparison -Base $Base -Head $Head -Repo $Repo
	[bool]$c -and $c.status -in 'ahead', 'identical'
}

# A passing build only says the break is intermittent if it did not touch what broke: a PR that
# fixes the regression passes too. Unknown files (no good build, failed or truncated compare)
# count as touching.
function Test-IndependentOfBreak {
	param($BreakFiles, $Comparison)
	if ($null -eq $BreakFiles -or -not $Comparison) { return $false }
	$files = @($Comparison.files)
	# The compare API stops listing files at 300, so a list that long may be missing some.
	if ($files.Count -ge 300 -or @($BreakFiles).Count -ge 300) { return $false }
	@($files | Where-Object { @($BreakFiles) -contains $_ }).Count -eq 0
}

function ConvertTo-JsonArray {
	param([AllowEmptyCollection()][object[]]$Items = @())
	if ($Items.Count -eq 0) { return '[]' }
	ConvertTo-Json -InputObject $Items -Compress -Depth 5
}


function Invoke-Gh {
	param([Parameter(Mandatory)][string[]]$GhArgs)
	$out = & gh @GhArgs
	if ($LASTEXITCODE -ne 0) { throw "gh $($GhArgs[0..1] -join ' ') failed ($LASTEXITCODE)" }
	$out
}

function Write-BodyFile {
	param([string]$Body)
	$file = Join-Path ([System.IO.Path]::GetTempPath()) "master-health-$([guid]::NewGuid().ToString('N')).md"
	[System.IO.File]::WriteAllText($file, $Body)
	$file
}

function Write-Summary {
	param([string]$Line)
	if ($env:GITHUB_STEP_SUMMARY) { Add-Content -LiteralPath $env:GITHUB_STEP_SUMMARY -Value $Line }
	Write-Host $Line
}

function Set-Output {
	param([string]$Name, [string]$Value)
	if ($env:GITHUB_OUTPUT) {
		$delimiter = "EOF_$([guid]::NewGuid().ToString('N'))"
		Add-Content -LiteralPath $env:GITHUB_OUTPUT -Value @("$Name<<$delimiter", $Value, $delimiter)
	}
}

#endregion

Export-ModuleMember -Function *
