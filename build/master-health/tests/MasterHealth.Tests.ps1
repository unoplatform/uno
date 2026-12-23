BeforeAll {
	Import-Module "$PSScriptRoot/../MasterHealth.psm1" -Force

	function New-Rec {
		param($Id, $Parent, $Type, $Name, $Result = 'succeeded', $Identifier, [object[]]$Issues = @(), $Log)
		[pscustomobject]@{
			id         = $Id
			parentId   = $Parent
			type       = $Type
			name       = $Name
			state      = 'completed'
			result     = $Result
			identifier = $Identifier
			issues     = @($Issues | ForEach-Object { [pscustomobject]$_ })
			log        = if ($Log) { [pscustomobject]@{ id = $Log } } else { $null }
		}
	}

	function New-Err { param($Message, $Type = 'error') @{ type = $Type; message = $Message } }

	function New-Run {
		param($Id, $Name, $Stage, $Phase, $Job = '__default')
		[pscustomobject]@{
			id                = $Id
			name              = $Name
			pipelineReference = [pscustomobject]@{
				stageReference = [pscustomobject]@{ stageName = $Stage }
				phaseReference = [pscustomobject]@{ phaseName = $Phase }
				jobReference   = [pscustomobject]@{ jobName = $Job }
			}
		}
	}

	function New-Result {
		param($Id, $RunId, $Name, $Storage = 'SamplesApp')
		[pscustomobject]@{ id = $Id; runId = $RunId; automatedTestName = $Name; automatedTestStorage = $Storage; outcome = 'Failed' }
	}

	function New-AdoBuild {
		param($Id, $Sha = "sha$Id", $Result = 'failed')
		[pscustomobject]@{
			id            = $Id
			buildNumber   = "7.1-dev.$Id"
			result        = $Result
			queueTime     = '2026-12-04T08:00:00Z'
			finishTime    = '2026-12-04T09:05:12Z'
			sourceVersion = $Sha
			sourceBranch  = 'refs/heads/master'
		}
	}

	# Shapes taken from master build 251513.
	function New-SampleTimeline {
		New-Timeline @(
			New-Rec 's1' $null 'Stage' 'Tests - Templates' -Identifier 'packages_tests' -Result 'failed'
			New-Rec 'p1' 's1' 'Phase' 'DevServer CLI Tests' -Identifier 'packages_tests.DevServer' -Result 'failed'
			foreach ($os in 'Linux', 'Windows', 'macOS') {
				New-Rec "j-$os" 'p1' 'Job' "DevServer CLI Tests $os" -Identifier "packages_tests.DevServer.$os" -Result 'failed'
				New-Rec "t-$os" "j-$os" 'Task' 'Run DevServer Tests' -Result 'failed' -Issues @(New-Err "PowerShell exited with code '1'.") -Log 684
			}

			New-Rec 's2' $null 'Stage' 'Tests - Desktop macOS' -Identifier 'runtime_tests_skia_macos' -Result 'failed'
			New-Rec 'p2' 's2' 'Phase' 'Skia Runtime Tests' -Identifier 'runtime_tests_skia_macos.Build' -Result 'failed'
			New-Rec 'j2' 'p2' 'Job' 'Skia Runtime Tests' -Identifier 'runtime_tests_skia_macos.Build.__default' -Result 'failed'
			New-Rec 't2a' 'j2' 'Task' 'Run Runtime Tests' -Result 'failed' -Issues @(New-Err 'Bash exited with code 1')
			New-Rec 't2b' 'j2' 'Task' 'PublishTestResults' -Result 'failed' -Issues @(New-Err 'There are one or more test failures detected in result files.')

			New-Rec 's3' $null 'Stage' 'Tests - WinAppSDK' -Identifier 'wasdk_tests' -Result 'skipped'
			New-Rec 'p3' 's3' 'Phase' 'WinAppSDK' -Identifier 'wasdk_tests.WinAppSDK' -Result 'skipped'

			New-Rec 's4' $null 'Stage' 'Build' -Identifier 'build' -Result 'succeeded'
			New-Rec 'p4' 's4' 'Phase' 'Build' -Identifier 'build.Build' -Result 'succeeded'
		)
	}

	function New-Timeline { param([object[]]$Records) [pscustomobject]@{ records = $Records } }

	function New-SampleRuns {
		@{
			'10' = New-Run 10 'macOS Skia Runtime Tests' 'runtime_tests_skia_macos' 'Build'
			'11' = New-Run 11 'Screenshots Compare Test Run_1' 'test_finalization' 'UITests_Screenshots_Compare'
		}
	}

	function New-SampleResults {
		@(
			New-Result 1 10 'Uno.UI.RuntimeTests.Tests.Given_ListViewItemPresenter.When_Selection()'
			New-Result 2 11 'skia-windows-screenshots-Buttons.png' 'skia-windows-screenshots'
		)
	}

	function New-SampleSnapshot {
		param($Id = 100, [string[]]$Without = @())
		$timeline = New-SampleTimeline
		$timeline.records = @($timeline.records | Where-Object { $Without -notcontains $_.id })
		if ($Without -contains 'tests') { $timeline.records | Where-Object id -EQ 'p2' | ForEach-Object { $_.result = 'succeeded' } }
		$results = if ($Without -contains 'tests') { @() } else { New-SampleResults }
		New-BuildSnapshot -Build (New-AdoBuild $Id) -Timeline $timeline -FailedResults $results -Runs (New-SampleRuns)
	}
}

Describe 'Get-BuildFailures' {
	BeforeAll {
		$script:failures = @(Get-BuildFailures -Timeline (New-SampleTimeline) -FailedResults (New-SampleResults) -Runs (New-SampleRuns))
	}

	It 'groups the jobs of one phase failing on the same step into one failure' {
		$f = @($failures | Where-Object Kind -EQ 'task')
		$f.Count | Should -Be 1
		$f[0].Signature | Should -Be 'task:packages_tests.DevServer|Run DevServer Tests'
		$f[0].StageName | Should -Be 'Tests - Templates'
		$f[0].Jobs | Should -Be @('DevServer CLI Tests Linux', 'DevServer CLI Tests Windows', 'DevServer CLI Tests macOS')
		$f[0].Logs.Count | Should -Be 3
	}

	It 'reports failed runtime tests by name and platform instead of the test steps' {
		$f = @($failures | Where-Object Kind -EQ 'test')
		$f.Count | Should -Be 1
		$f[0].Signature | Should -Be 'test:Uno.UI.RuntimeTests.Tests.Given_ListViewItemPresenter.When_Selection'
		$f[0].Platforms | Should -Be @('macOS Skia Runtime Tests')
		$f[0].Phases | Should -Be @('runtime_tests_skia_macos.Build')
		$failures.Signature | Should -Not -Contain 'task:runtime_tests_skia_macos.Build|Run Runtime Tests'
	}

	It 'ignores screenshot comparisons' {
		$failures.Signature | Where-Object { $_ -like '*screenshots*' } | Should -BeNullOrEmpty
	}

	It 'keeps the failing step of a test job that published no failed tests' {
		$f = @(Get-BuildFailures -Timeline (New-SampleTimeline) -FailedResults @() -Runs @{})
		$f.Signature | Should -Contain 'task:runtime_tests_skia_macos.Build|Run Runtime Tests'
		$f.Signature | Should -Not -Contain 'task:runtime_tests_skia_macos.Build|PublishTestResults'
	}

	It 'reports a job that failed without a failed step' {
		$timeline = New-Timeline @(
			New-Rec 's' $null 'Stage' 'Tests - Android' -Identifier 'android'
			New-Rec 'p' 's' 'Phase' 'Android' -Identifier 'android.Tests'
			New-Rec 'j' 'p' 'Job' 'Android 1' -Identifier 'android.Tests.Job1' -Result 'failed' -Issues @(New-Err 'The job running on agent X ran longer than the maximum time of 60 minutes.')
		)
		$f = @(Get-BuildFailures -Timeline $timeline)
		$f.Signature | Should -Be @('job:android.Tests')
		$f[0].Messages | Should -Be @('The job running on agent X ran longer than the maximum time of 60 minutes.')
		$f[0].IsInfra | Should -BeFalse
	}

	It 'marks a step with an infrastructure message as infra' {
		$timeline = New-Timeline @(
			New-Rec 's' $null 'Stage' 'Tests' -Identifier 'webgpu'
			New-Rec 'p' 's' 'Phase' 'WebGPU' -Identifier 'webgpu.Tests'
			New-Rec 'j' 'p' 'Job' 'WebGPU Runtime Tests' -Identifier 'webgpu.Tests.__default' -Result 'failed'
			New-Rec 't' 'j' 'Task' 'Run WebGPU Runtime Tests' -Result 'failed' -Issues @(
				New-Err 'Free disk space on / is lower than 5%; Currently used: 96.01%' 'warning'
				New-Err 'Bash exited with code 1')
		)
		(Get-BuildFailures -Timeline $timeline)[0].IsInfra | Should -BeTrue
	}
}

Describe 'Test-InfraMessage' {
	It 'recognizes <Message>' -ForEach @(
		@{ Message = 'Failed to publish telemetry data. Error No route to host (dev.azure.com:443)' }
		@{ Message = 'Git fetch failed with exit code 128, back off 1.18 seconds before retry.' }
		@{ Message = 'We stopped hearing from agent Azure Pipelines 12.' }
		@{ Message = 'Unable to load the service index for source https://api.nuget.org/v3/index.json.' }
	) {
		Test-InfraMessage $Message | Should -BeTrue
	}

	It 'does not treat test or build failures as infra' {
		Test-InfraMessage "PowerShell exited with code '1'." | Should -BeFalse
		Test-InfraMessage 'error CS0103: The name x does not exist' | Should -BeFalse
	}
}

Describe 'New-BuildSnapshot' {
	It 'lists signatures and the phases that ran' {
		$s = New-SampleSnapshot
		$s.Id | Should -Be 100
		$s.Sha | Should -Be 'sha100'
		$s.Url | Should -BeLike '*buildId=100'
		$s.QueueTime | Should -Be '2026-12-04T08:00:00.0000000Z'
		$s.Signatures.Count | Should -Be 2
		$s.RanPhases | Should -Contain 'build.Build'
		$s.RanPhases | Should -Not -Contain 'wasdk_tests.WinAppSDK'
	}
}

Describe 'New-BuildSnapshot queue time' {
	It 'stores an already-parsed date as ISO UTC, not in the culture format' {
		$build = New-AdoBuild 5
		$build.queueTime = [datetime]::SpecifyKind([datetime]'2026-12-04T07:46:02', 'Utc')
		(New-BuildSnapshot -Build $build -Timeline (New-SampleTimeline)).QueueTime | Should -Be '2026-12-04T07:46:02.0000000Z'
	}
}

Describe 'Get-ConfirmedFailures' {
	It 'confirms only what failed in the two newest builds' {
		$builds = @((New-SampleSnapshot 3), (New-SampleSnapshot 2 -Without 'tests'), (New-SampleSnapshot 1))
		$c = @(Get-ConfirmedFailures -Builds $builds)
		$c.Signature | Should -Be @('task:packages_tests.DevServer|Run DevServer Tests')
		$c[0].FailingBuilds | Should -Be @(3, 2, 1)
	}

	It 'needs three builds in a row for an infra failure' {
		$timeline = New-Timeline @(
			New-Rec 's' $null 'Stage' 'Tests' -Identifier 'webgpu'
			New-Rec 'p' 's' 'Phase' 'WebGPU' -Identifier 'webgpu.Tests' -Result 'failed'
			New-Rec 'j' 'p' 'Job' 'WebGPU' -Identifier 'webgpu.Tests.__default' -Result 'failed'
			New-Rec 't' 'j' 'Task' 'Checkout' -Result 'failed' -Issues @(New-Err 'Git fetch failed with exit code 128')
		)
		$snap = { param($id) New-BuildSnapshot -Build (New-AdoBuild $id) -Timeline $timeline }
		@(Get-ConfirmedFailures -Builds @((& $snap 2), (& $snap 1))) | Should -BeNullOrEmpty
		@(Get-ConfirmedFailures -Builds @((& $snap 3), (& $snap 2), (& $snap 1))).Count | Should -Be 1
	}

	It 'confirms nothing from a single build' {
		@(Get-ConfirmedFailures -Builds @((New-SampleSnapshot 1))) | Should -BeNullOrEmpty
	}

	It 'skips builds that did not run the failing phase, like push builds between nightlies' {
		$noPhase = 'p1', 'j-Linux', 'j-Windows', 'j-macOS', 't-Linux', 't-Windows', 't-macOS'
		$builds = @((New-SampleSnapshot 4 -Without $noPhase), (New-SampleSnapshot 3), (New-SampleSnapshot 2 -Without $noPhase), (New-SampleSnapshot 1))
		$c = @(Get-ConfirmedFailures -Builds $builds | Where-Object Kind -EQ 'task')
		$c.Count | Should -Be 1
		$c[0].FailingBuilds | Should -Be @(3, 1)
	}

	It 'does not confirm when a build that ran the phase passed in between' {
		$builds = @((New-SampleSnapshot 3), (New-SampleSnapshot 2 -Without 'j-Linux', 'j-Windows', 'j-macOS', 't-Linux', 't-Windows', 't-macOS'), (New-SampleSnapshot 1))
		@(Get-ConfirmedFailures -Builds $builds | Where-Object Kind -EQ 'task') | Should -BeNullOrEmpty
	}
}

Describe 'Get-SuspectRange' {
	It 'finds the last build where the failing phase ran clean' {
		$builds = @(
			(New-SampleSnapshot 4), (New-SampleSnapshot 3),
			(New-SampleSnapshot 2 -Without 'j-Linux', 'j-Windows', 'j-macOS', 't-Linux', 't-Windows', 't-macOS'),
			(New-SampleSnapshot 1))
		$f = $builds[0].Failures | Where-Object Kind -EQ 'task'
		$r = Get-SuspectRange -Builds $builds -Failure $f
		$r.FirstBad.Id | Should -Be 3
		$r.Good.Id | Should -Be 2
	}

	It 'has no good build when the phase did not run before the streak' {
		$builds = @((New-SampleSnapshot 3), (New-SampleSnapshot 2 -Without 'p1', 'j-Linux', 'j-Windows', 'j-macOS', 't-Linux', 't-Windows', 't-macOS'))
		$f = $builds[0].Failures | Where-Object Kind -EQ 'task'
		$r = Get-SuspectRange -Builds $builds -Failure $f
		$r.FirstBad.Id | Should -Be 3
		$r.Good | Should -BeNullOrEmpty
	}

	It 'looks past builds that did not run the phase' {
		$noPhase = 'p1', 'j-Linux', 'j-Windows', 'j-macOS', 't-Linux', 't-Windows', 't-macOS'
		$builds = @(
			(New-SampleSnapshot 5), (New-SampleSnapshot 4 -Without $noPhase), (New-SampleSnapshot 3),
			(New-SampleSnapshot 2 -Without $noPhase), (New-SampleSnapshot 1 -Without 'j-Linux', 'j-Windows', 'j-macOS', 't-Linux', 't-Windows', 't-macOS'))
		$f = $builds[0].Failures | Where-Object Kind -EQ 'task'
		$r = Get-SuspectRange -Builds $builds -Failure $f
		$r.FirstBad.Id | Should -Be 3
		$r.Good.Id | Should -Be 1
	}
}

Describe 'Test-Recovered' {
	BeforeAll {
		$script:sig = 'test:Uno.UI.RuntimeTests.Tests.Given_ListViewItemPresenter.When_Selection'
		$script:phases = @('runtime_tests_skia_macos.Build')
	}

	It 'is true once the newest builds ran the phase without the failure' {
		$builds = @((New-SampleSnapshot 3 -Without 'tests'), (New-SampleSnapshot 2 -Without 'tests'), (New-SampleSnapshot 1))
		Test-Recovered -Builds $builds -Signature $sig -Phases $phases | Should -BeTrue
	}

	It 'is false while the failure is in one of the newest builds' {
		$builds = @((New-SampleSnapshot 3 -Without 'tests'), (New-SampleSnapshot 2))
		Test-Recovered -Builds $builds -Signature $sig -Phases $phases | Should -BeFalse
	}

	It 'is false when the phase did not run' {
		$builds = @((New-SampleSnapshot 3 -Without 'tests', 'p2'), (New-SampleSnapshot 2 -Without 'tests'))
		Test-Recovered -Builds $builds -Signature $sig -Phases $phases | Should -BeFalse
	}

	It 'is false without enough builds' {
		Test-Recovered -Builds @((New-SampleSnapshot 3 -Without 'tests')) -Signature $sig -Phases $phases | Should -BeFalse
	}

	It 'counts only the builds that ran the phase' {
		$builds = @((New-SampleSnapshot 4 -Without 'tests', 'p2'), (New-SampleSnapshot 3 -Without 'tests'), (New-SampleSnapshot 2 -Without 'tests', 'p2'), (New-SampleSnapshot 1 -Without 'tests'))
		Test-Recovered -Builds $builds -Signature $sig -Phases $phases | Should -BeTrue
		@(Get-BuildsThatRan -Builds $builds -Phases $phases).Id | Should -Be @(3, 1)
	}
}

Describe 'Issue text' {
	BeforeAll {
		$script:builds = @((New-SampleSnapshot 3), (New-SampleSnapshot 2), (New-SampleSnapshot 1 -Without 'tests'))
		$script:test = $builds[0].Failures | Where-Object Kind -EQ 'test'
		$script:task = $builds[0].Failures | Where-Object Kind -EQ 'task'
	}

	It 'titles a test failure with the class, method and platforms' {
		Format-IssueTitle $test | Should -Be 'Master CI: Given_ListViewItemPresenter.When_Selection fails (macOS Skia Runtime Tests)'
	}

	It 'titles a step failure with its stage, phase and step' {
		Format-IssueTitle $task | Should -Be 'Master CI: Tests - Templates > DevServer CLI Tests > Run DevServer Tests fails'
	}

	It 'writes break details with the evidence and the suspect range' {
		$range = Get-SuspectRange -Builds $builds -Failure $test
		$evidence = @([pscustomobject]@{ Label = 'macOS Skia Runtime Tests'; Text = "Assert failed`n``````nnot a fence" })
		$body = Format-BreakDetails -Failure $test -Builds $builds -Range $range -Evidence $evidence -Repo 'unoplatform/uno'

		$body | Should -BeLike '*Uno.UI.RuntimeTests.Tests.Given_ListViewItemPresenter.When_Selection*'
		$body | Should -BeLike '*https://github.com/unoplatform/uno/compare/sha1...sha2*'
		$body | Should -BeLike '*Assert failed*'
		$body | Should -BeLike '*2 consecutive*'
		([regex]::Matches($body, '(?m)^```')).Count % 2 | Should -Be 0
	}

	It 'links the newest build that ran the failing phase, not a newer one that skipped it' {
		$noTests = @((New-SampleSnapshot 4 -Without 'tests', 'p2'), (New-SampleSnapshot 3), (New-SampleSnapshot 2 -Without 'tests', 'p2'), (New-SampleSnapshot 1))
		$f = @(Get-ConfirmedFailures -Builds $noTests | Where-Object Kind -EQ 'test')[0]
		$body = Format-BreakDetails -Failure $f -Builds $noTests -Range (Get-SuspectRange -Builds $noTests -Failure $f)
		$body | Should -BeLike '*2 consecutive* builds that ran it. Latest: `[7.1-dev.3`]*'
		Get-NewestFailingBuild -Builds $noTests -Failure $f | ForEach-Object Id | Should -Be 3
	}

	It 'reads no marker from an unrelated body' {
		Read-IssueMarker 'Some issue' | Should -BeNullOrEmpty
		Read-StatusMarker 'Some issue' | Should -BeNullOrEmpty
	}
}

Describe 'Get-LogExcerpt' {
	It 'keeps error lines and the tail, without timestamps' {
		$log = @(
			'2026-12-04T08:21:02.3020713Z ##[section]Starting: Run DevServer Tests'
			1..50 | ForEach-Object { "2026-12-04T08:21:03.0000000Z noise $_" }
			'2026-12-04T08:23:59.3833711Z [devserver-cli-test] ERROR: Codex selection flow failed after 3 attempts.'
			1..50 | ForEach-Object { "2026-12-04T08:24:00.0000000Z more $_" }
		)
		$x = Get-LogExcerpt -Lines $log -TailLines 5
		$x | Should -BeLike '*ERROR: Codex selection flow failed after 3 attempts.*'
		$x | Should -BeLike '*more 50*'
		$x | Should -Not -BeLike '*noise 10*'
		$x | Should -Not -BeLike '*2026-12-04T*'
	}
}

Describe 'Get-FlakyTests' {
	BeforeAll {
		function New-Obs { param($Test, $Branch, $Build, $Platform = 'Skia Windows', $Date = '2026-12-01') [pscustomobject]@{ Test = $Test; Branch = $Branch; BuildId = $Build; Platform = $Platform; Date = [datetime]$Date } }
	}

	It 'ranks by distinct branches, not by builds' {
		$obs = @(
			1..9 | ForEach-Object { New-Obs 'Broken.OnOneBranch' 'feature/x' $_ }
			New-Obs 'Flaky.A' 'a' 1; New-Obs 'Flaky.A' 'b' 2; New-Obs 'Flaky.A' 'master' 3 'Skia Linux' '2026-12-03'; New-Obs 'Flaky.A' 'master' 4
			New-Obs 'Flaky.B' 'a' 1; New-Obs 'Flaky.B' 'b' 2; New-Obs 'Flaky.B' 'c' 3; New-Obs 'Flaky.B' 'd' 4
		)
		$f = @(Get-FlakyTests -Observations $obs -MinBranches 3)
		$f.Test | Should -Be @('Flaky.B', 'Flaky.A')
		$f[1].Branches | Should -Be 3
		$f[1].Builds | Should -Be 4
		$f[1].OnMaster | Should -BeTrue
		$f[1].Platforms | Should -Be @('Skia Linux', 'Skia Windows')
		$f[1].LastBuildId | Should -Be 3
		$f[1].LastBranch | Should -Be 'master'
	}

	It 'groups the data rows of one method' {
		$obs = @((New-Obs 'Ns.C.M(a, 1)' 'a' 1), (New-Obs 'Ns.C.M(b)' 'b' 2), (New-Obs 'Ns.C.M(a, 1)' 'c' 3))
		$f = @(Get-FlakyTests -Observations $obs -MinBranches 3)
		$f.Test | Should -Be @('Ns.C.M')
		$f[0].Cases | Should -Be @('(a, 1)', '(b)')
		$f[0].Branches | Should -Be 3
	}

	It 'counts a test that failed in some but not all nightlies, wherever else it ran' {
		$nightly = { param($Test, $Build) (New-Obs $Test 'master' $Build) | Add-Member -NotePropertyName Nightly -NotePropertyValue $true -PassThru }
		$obs = @(
			(& $nightly 'Nightly.Flaky' 1); (& $nightly 'Nightly.Flaky' 3)
			(& $nightly 'Nightly.Broken' 1); (& $nightly 'Nightly.Broken' 2); (& $nightly 'Nightly.Broken' 3)
			(& $nightly 'Nightly.Once' 2)
		)
		$runs = @(1..3 | ForEach-Object { [pscustomobject]@{ BuildId = $_; PassedPhases = @() } })
		$f = @(Get-FlakyTests -Observations $obs -MinBranches 3 -NightlyRuns $runs)
		$f.Test | Should -Be @('Nightly.Flaky')
		$f[0].Nightlies | Should -Be 2
		$f[0].NightlyRuns | Should -Be 3
	}

	Context 'nightlies that ran the lane' {
		BeforeAll {
			function New-NightlyObs { param($Test, $Build, $Phase = 'aot.Android') (New-Obs $Test 'master' $Build) | Add-Member -NotePropertyName Nightly -NotePropertyValue $true -PassThru | Add-Member -NotePropertyName Phases -NotePropertyValue @($Phase) -PassThru }
			function New-NightlyRun { param($Build, [string[]]$Passed = @()) [pscustomobject]@{ BuildId = $Build; PassedPhases = $Passed } }
		}

		It 'leaves out nightlies that did not run the lane, so failing in every one that did is a break' {
			$obs = @((New-NightlyObs 'Aot.Broken' 1); (New-NightlyObs 'Aot.Broken' 2))
			$runs = @((New-NightlyRun 1); (New-NightlyRun 2); (New-NightlyRun 3 @('other.Lane')))
			@(Get-FlakyTests -Observations $obs -MinBranches 3 -NightlyRuns $runs) | Should -BeNullOrEmpty
		}

		It 'counts a nightly whose lane passed, or failed on other tests, as one that ran the test' {
			$obs = @((New-NightlyObs 'Aot.Flaky' 1); (New-NightlyObs 'Aot.Flaky' 2); (New-NightlyObs 'Aot.Other' 3))
			$runs = @((New-NightlyRun 1); (New-NightlyRun 2); (New-NightlyRun 3); (New-NightlyRun 4 @('aot.Android')); (New-NightlyRun 5))
			$f = @(Get-FlakyTests -Observations $obs -MinBranches 3 -NightlyRuns $runs)
			$f.Test | Should -Be @('Aot.Flaky')
			$f[0].NightlyRuns | Should -Be 4
		}

		It 'leaves out nightlies that could not be read' {
			$obs = @((New-NightlyObs 'Aot.Broken' 1); (New-NightlyObs 'Aot.Broken' 2))
			$runs = @((New-NightlyRun 1); (New-NightlyRun 2))
			@(Get-FlakyTests -Observations $obs -MinBranches 3 -NightlyRuns $runs) | Should -BeNullOrEmpty
		}
	}

	It 'skips excluded tests, whatever their data row' {
		$obs = @('a', 'b', 'c' | ForEach-Object { New-Obs 'T.M(a)' $_ 1; New-Obs 'T.M(b)' $_ 2 })
		@(Get-FlakyTests -Observations $obs -MinBranches 3 -Exclude 'T.M(a)') | Should -BeNullOrEmpty
	}
}

Describe 'Format-PlatformSummary' {
	It 'groups platforms by renderer' {
		$p = @('Android WebGPU Runtime Tests', 'iOS WebGPU Runtime Tests', 'macOS Skia Runtime Tests', 'WebAssembly Skia Threads Runtime Tests', 'WinUI Runtime Tests', 'Android+NativeAOT Skia Runtime Tests')
		Format-PlatformSummary $p | Should -Be 'Skia: Android+NativeAOT, macOS; Skia Threads: WASM; WebGPU: Android, iOS; WinUI'
	}
}

Describe 'Get-ErrorSummary' {
	It 'keeps the message and drops the exception type and stack' {
		$e = "Microsoft.VisualStudio.TestTools.UnitTesting.AssertFailedException: Assert.AreEqual failed.`nExpected:<1>. Actual:<2>.`n   at Ns.C.M() in D:\a\C.cs:line 4`n   at Next()"
		Get-ErrorSummary $e | Should -Be "Assert.AreEqual failed.`nExpected:<1>. Actual:<2>."
	}

	It 'caps long messages' {
		(Get-ErrorSummary ('x' * 2000)).Length | Should -BeLessOrEqual 601
	}
}

Describe 'Format-Wrapped' {
	It 'wraps long lines on spaces and keeps short ones' {
		$long = (1..40 | ForEach-Object { "word$_" }) -join ' '
		$w = Format-Wrapped "short`n$long" -Width 60
		$lines = $w -split "`n"
		$lines[0] | Should -Be 'short'
		$lines | ForEach-Object { $_.Length | Should -BeLessOrEqual 60 }
		($lines[1..($lines.Count - 1)] -join ' ') | Should -Be $long
	}
}

Describe 'Format-FlakyReport' {
	BeforeAll {
		$script:flaky = 1..5 | ForEach-Object {
			[pscustomobject]@{ Test = "Ns.Class.Test$_"; Cases = @(); Branches = 3; Builds = 4; Platforms = @('Windows Skia Runtime Tests'); OnMaster = $_ -eq 1; LastBuildId = 9; LastBranch = 'dev/x'; LastDate = [datetime]'2026-12-01' }
		}
		$flaky[1].Cases = @('(a)', '(b)', '(c)')
		$flaky[2].Cases = @('(only)')
		$script:report = Format-FlakyReport -Flaky $flaky -Errors @{ 'Ns.Class.Test1' = "Timed out`n   at Foo.Bar()" } -Days 7 -BuildCount 300 -MaxRows 3 -RunUrl 'https://run'
	}

	It 'uses no table, which GitHub sizes to the longest test name' {
		$report | Should -Not -Match '(?m)^\|'
	}

	It 'puts each test in a collapsible entry with its short name and counts' {
		$report | Should -BeLike '*<summary><b>1. Class.Test1</b> · 3 branches ★ · 4 builds</summary>*'
		$report | Should -BeLike '*<summary><b>2. Class.Test2</b> (3 cases) · 3 branches · 4 builds</summary>*'
		$report | Should -BeLike '*<b>3. Class.Test3</b> (1 case) · *'
		$report | Should -Match '</details>\n\n<details>'
	}

	It 'expands to the platforms, cases, full name, last failure and trimmed error' {
		$report | Should -BeLike '*Skia: Windows*'
		$report | Should -Match '`\(a\)`, `\(b\)`, `\(c\)`'
		$report | Should -Match '`Ns\.Class\.Test1`'
		$report | Should -Match 'buildId=9\) on `dev/x`'
		$report | Should -BeLike '*Timed out*'
		$report | Should -Not -BeLike '*Foo.Bar*'
	}

	It 'explains the nightly criterion and counts failed nightlies' {
		$nightly = [pscustomobject]@{ Test = 'Ns.Class.Aot'; Cases = @(); Branches = 1; Builds = 2; Nightlies = 2; NightlyRuns = 5; Platforms = @('Android Skia Runtime Tests'); OnMaster = $true; LastBuildId = 9; LastBranch = 'master'; LastDate = [datetime]'2026-12-01' }
		$r = Format-FlakyReport -Flaky @($nightly) -Days 7 -BuildCount 300 -NightlyBuilds 7
		$r | Should -BeLike '*or in at least 2 of the nightly builds that ran it (but not all of them)*'
		$r | Should -BeLike '*<summary><b>1. Class.Aot</b> · 1 branch ★ · 2 builds · 2/5 nightlies</summary>*'
	}

	It 'caps the entries and keeps the marker' {
		$report | Should -Not -BeLike '*Class.Test4*'
		$report | Should -BeLike '*2 more*'
		$report | Should -BeLike '*<!-- master-health-flaky -->*'
	}
}

Describe 'Get-FixReportOutcome' {
	It 'reads <Expected>' -ForEach @(
		@{ Text = "Outcome: fixed`n## Root cause"; Expected = 'fixed' }
		@{ Text = "  outcome: Analysis-only `n"; Expected = 'analysis-only' }
		@{ Text = 'I fixed it'; Expected = 'missing' }
		@{ Text = ''; Expected = 'missing' }
	) {
		Get-FixReportOutcome $Text | Should -Be $Expected
	}
}

Describe 'ConvertTo-SafeMarkdown' {
	It 'defuses mentions outside code only' {
		$s = ConvertTo-SafeMarkdown "ping @someone and @org/team`n``@kept``"
		$s | Should -Match '`@someone`'
		$s | Should -Match '`@org/team`'
		$s | Should -Match '(?<!`)`@kept`(?!`)'
	}
}

Describe 'Get-TestObservations' {
	It 'turns failed results into one observation per test, build and platform' {
		$build = [pscustomobject]@{ id = 7; sourceBranch = 'refs/pull/1/merge'; finishTime = '2026-12-01T00:00:00Z'; triggerInfo = [pscustomobject]@{ 'pr.sourceBranch' = 'dev/x' } }
		$o = @(Get-TestObservations -Build $build -FailedResults (New-SampleResults) -Runs (New-SampleRuns))
		$o.Count | Should -Be 1
		$o[0].Test | Should -Be 'Uno.UI.RuntimeTests.Tests.Given_ListViewItemPresenter.When_Selection'
		$o[0].Branch | Should -Be 'dev/x'
		$o[0].Platform | Should -Be 'macOS Skia Runtime Tests'
		$o[0].BuildId | Should -Be 7
	}

	It 'marks observations from scheduled builds as nightly' {
		$build = [pscustomobject]@{ id = 8; reason = 'schedule'; sourceBranch = 'refs/heads/master'; finishTime = '2026-12-01T00:00:00Z' }
		@(Get-TestObservations -Build $build -FailedResults (New-SampleResults) -Runs (New-SampleRuns))[0].Nightly | Should -BeTrue
	}

	It 'records the lane the test failed in' {
		$build = [pscustomobject]@{ id = 8; reason = 'schedule'; sourceBranch = 'refs/heads/master'; finishTime = '2026-12-01T00:00:00Z' }
		@(Get-TestObservations -Build $build -FailedResults (New-SampleResults) -Runs (New-SampleRuns))[0].Phases | Should -Be @('runtime_tests_skia_macos.Build')
	}
}

Describe 'Get-ShortTestName' {
	It 'keeps the class, method and data row' {
		Get-ShortTestName 'Ns.Inner.Given_X.When_Y(LTR-Left, 2)' | Should -Be 'Given_X.When_Y(LTR-Left, 2)'
		Get-ShortTestName 'Ns.Given_X.When_Y' | Should -Be 'Given_X.When_Y'
	}
}

Describe 'Get-PlatformName' {
	It 'drops the shard number' {
		Get-PlatformName 'WebAssembly Skia Threads Runtime Tests 8' | Should -Be 'WebAssembly Skia Threads Runtime Tests'
		Get-PlatformName 'macOS Skia Runtime Tests' | Should -Be 'macOS Skia Runtime Tests'
	}
}

Describe 'Get-BuildSnapshot' {
	It 'reads a succeeded build without fetching test results' {
		Mock -ModuleName MasterHealth Get-AdoTimeline { New-Timeline @(New-Rec 'p' $null 'Phase' 'Build' -Identifier 'build.Build') }
		Mock -ModuleName MasterHealth Get-AdoFailedResults { throw 'should not be called' }
		$s = Get-BuildSnapshot (New-AdoBuild 7 -Result 'succeeded')
		$s.Signatures | Should -BeNullOrEmpty
		$s.RanPhases | Should -Be @('build.Build')
	}
}

Describe 'Get-RunsForResults' {
	It 'returns no runs for no results' {
		(Get-RunsForResults $null).Count | Should -Be 0
		(Get-RunsForResults @()).Count | Should -Be 0
	}
}

Describe 'ConvertTo-JsonArray' {
	It 'writes a flat array for <Count> items' -ForEach @(
		@{ Count = 0; Expected = '[]' }
		@{ Count = 1; Expected = '[{"issue":1}]' }
		@{ Count = 2; Expected = '[{"issue":1},{"issue":2}]' }
	) {
		$items = @(1..2 | Select-Object -First $Count | ForEach-Object { [ordered]@{ issue = $_ } })
		ConvertTo-JsonArray $items | Should -Be $Expected
	}
}

Describe 'Get-BuildFailures across attempts' {
	It 'keeps the crash of a retry whose first attempt had failed tests' {
		$timeline = New-Timeline @(
			New-Rec 'p' $null 'Phase' 'Android Tests' -Identifier 'android.Tests' -Result 'failed'
			[pscustomobject]@{ id = 'j'; parentId = 'p'; type = 'Job'; name = 'Android Tests 4'; state = 'completed'; result = 'failed'; identifier = 'android.Tests.Job4'; attempt = 2; issues = @(); log = $null }
			New-Rec 't' 'j' 'Task' 'Run Runtime Tests' -Result 'failed' -Issues @(New-Err "Bash exited with code '134'.")
		)
		$run = New-Run 20 'Android Skia Runtime Tests 4' 'android' 'Tests' 'Job4'
		$run.pipelineReference.jobReference | Add-Member attempt 1
		$f = @(Get-BuildFailures -Timeline $timeline -FailedResults @(New-Result 1 20 'Ns.C.M()') -Runs @{ '20' = $run })
		$f.Signature | Should -Be @('test:Ns.C.M', 'task:android.Tests|Run Runtime Tests')
	}
}

Describe 'Flaky steps' {
	BeforeAll {
		function New-StepFailure {
			param($Signature = 'task:android.Tests|Run Runtime Tests', $Message = "Bash exited with code '134'.", $Job = 'Android Tests 4')
			[pscustomobject]@{ Signature = $Signature; Title = "Tests - Android > Android Tests > Run Runtime Tests"; Phases = @('android.Tests'); IsInfra = $false; Message = $Message; Job = $Job; LogId = 12 }
		}
		function New-StepRun {
			param($Id, $Sha, $Branch = "pr/$Sha", [object[]]$Final = @(), [object[]]$Previous = @(), [string[]]$Ran = @('android.Tests'), $Date = '2026-12-01')
			[pscustomobject]@{ BuildId = $Id; Sha = $Sha; Branch = $Branch; Date = [datetime]$Date; Ran = $Ran; Final = $Final; Previous = $Previous }
		}
	}

	It 'records the step failures of the final and the previous attempts, without tests' {
		$build = New-AdoBuild 300 -Result 'succeeded'
		$final = New-Timeline @(New-Rec 'p' $null 'Phase' 'Android Tests' -Identifier 'android.Tests')
		$previous = New-Timeline @(
			New-Rec 'p' $null 'Phase' 'Android Tests' -Identifier 'android.Tests' -Result 'failed'
			New-Rec 'j' 'p' 'Job' 'Android Tests 4' -Identifier 'android.Tests.Job4' -Result 'failed'
			New-Rec 't' 'j' 'Task' 'Run Runtime Tests' -Result 'failed' -Issues @(New-Err "Bash exited with code '134'.") -Log 12
		)
		$r = New-StepRecord -Build $build -Timeline $final -PreviousTimelines @($previous)
		$r.BuildId | Should -Be 300
		$r.Sha | Should -Be 'sha300'
		$r.Branch | Should -Be 'master'
		$r.Ran | Should -Be @('android.Tests')
		$r.Final | Should -BeNullOrEmpty
		$r.Previous.Signature | Should -Be @('task:android.Tests|Run Runtime Tests')
		$r.Previous[0].Message | Should -Be "Bash exited with code '134'."
		$r.Previous[0].Job | Should -Be 'Android Tests 4'
		$r.Previous[0].LogId | Should -Be 12
	}

	It 'leaves out the draft check, which passes on the same commit once the pull request is ready' {
		$timeline = New-Timeline @(
			New-Rec 'p' $null 'Phase' 'Determine Test Scope' -Identifier 'Setup.DetermineScope' -Result 'failed'
			New-Rec 'j' 'p' 'Job' 'Determine Test Scope' -Identifier 'Setup.DetermineScope.__default' -Result 'failed'
			New-Rec 't' 'j' 'Task' 'Check draft pull request' -Result 'failed' -Issues @(New-Err 'This pull request is a draft.')
		)
		(New-StepRecord -Build (New-AdoBuild 300 -Result 'failed') -Timeline $timeline).Final | Should -BeNullOrEmpty
	}

	It 'ranks steps that failed and passed on the same commit' {
		$fail = New-StepFailure
		$runs = @(
			New-StepRun 1 'a' -Previous @($fail)                 # passed on retry
			New-StepRun 2 'b' -Final @($fail); New-StepRun 3 'b' # re-queued and passed
			New-StepRun 4 'c' -Final @($fail); New-StepRun 5 'c' -Final @($fail) # consistently broken
			New-StepRun 6 'd'
		)
		$f = @(Get-FlakySteps -Records $runs -MinCommits 2)
		$f.Count | Should -Be 1
		$f[0].Signature | Should -Be $fail.Signature
		$f[0].Title | Should -Be $fail.Title
		$f[0].Commits | Should -Be 2
		$f[0].RetryPasses | Should -Be 1
		$f[0].Failures | Should -Be 4
		$f[0].Runs | Should -Be 6
		$f[0].Branches | Should -Be 3
		$f[0].Jobs | Should -Be @('Android Tests 4')
		$f[0].LastBuildId | Should -Be 5
		$f[0].Messages | Should -Be @("Bash exited with code '134'.")
	}

	It 'ignores a step that fails every time on its commits' {
		$fail = New-StepFailure
		$runs = @(New-StepRun 1 'a' -Final @($fail); New-StepRun 2 'a' -Final @($fail); New-StepRun 3 'b' -Final @($fail))
		@(Get-FlakySteps -Records $runs -MinCommits 1) | Should -BeNullOrEmpty
	}

	It 'does not count a run where the phase did not run as a pass' {
		$fail = New-StepFailure
		$runs = @(New-StepRun 1 'a' -Final @($fail); New-StepRun 2 'a' -Ran @())
		@(Get-FlakySteps -Records $runs -MinCommits 1) | Should -BeNullOrEmpty
	}

	It 'skips excluded signatures' {
		$fail = New-StepFailure
		@(Get-FlakySteps -Records @(New-StepRun 1 'a' -Previous @($fail)) -MinCommits 1 -Exclude $fail.Signature) | Should -BeNullOrEmpty
	}
}

Describe 'Format-FlakyReport steps' {
	BeforeAll {
		$steps = @(
			[pscustomobject]@{ Signature = 'task:android.Tests|Run Runtime Tests'; Title = 'Tests - Android > Android Tests > Run Runtime Tests'; IsInfra = $false; Commits = 6; RetryPasses = 4; Failures = 9; Runs = 120; Branches = 5; Jobs = @('Android Tests 4', 'Android Tests 5'); Messages = @("Bash exited with code '134'."); LastBuildId = 77; LastBranch = 'dev/y'; LastLogId = 12 }
			[pscustomobject]@{ Signature = 'job:ios.Tests'; Title = 'Tests - iOS > iOS Tests'; IsInfra = $true; Commits = 2; RetryPasses = 0; Failures = 2; Runs = 50; Branches = 2; Jobs = @('iOS Tests 1'); Messages = @('We stopped hearing from agent X.'); LastBuildId = 78; LastBranch = 'master'; LastLogId = $null }
		)
		$script:stepReport = Format-FlakyReport -Flaky @() -Steps $steps -StepLogs @{ 'task:android.Tests|Run Runtime Tests' = "Abort trap: 6`nSIGABRT" } -Days 7 -BuildCount 300 -MinCommits 2
	}

	It 'puts tests and steps under their own headings' {
		$stepReport | Should -Match '(?s)## Runtime tests.*## CI steps'
		$stepReport | Should -BeLike '*Nothing crossed the threshold this week*'
	}

	It 'summarizes each step with its commits, retries and failure rate' {
		$stepReport | Should -BeLike '*<summary><b>1. Tests - Android &gt; Android Tests &gt; Run Runtime Tests</b> · 6 commits · 4 passed on retry · failed 9× in 120 builds</summary>*'
		$stepReport | Should -BeLike '*<summary><b>2. Tests - iOS &gt; iOS Tests</b> (infra) · 2 commits · failed 2× in 50 builds</summary>*'
	}

	It 'expands to the jobs, errors, last failure and log excerpt' {
		$stepReport | Should -BeLike '*Android Tests 4, Android Tests 5*'
		$stepReport | Should -Match "``Bash exited with code '134'\.``"
		$stepReport | Should -Match 'buildId=77\) on `dev/y`'
		$stepReport | Should -BeLike '*SIGABRT*'
	}

	It 'says so when no step crossed the threshold' {
		Format-FlakyReport -Flaky @() -Steps @() -Days 7 -BuildCount 1 | Should -BeLike '*No step failed and passed on the same commit*'
	}
}

Describe 'Flaky steps edge cases' {
	It 'records a failed job with no error message or log' {
		$t = New-Timeline @(
			New-Rec 'p' $null 'Phase' 'Build' -Identifier 'build.Build' -Result 'failed'
			New-Rec 'j' 'p' 'Job' 'Build' -Identifier 'build.Build.__default' -Result 'failed'
		)
		$r = New-StepRecord -Build (New-AdoBuild 1) -Timeline $t
		$r.Final.Signature | Should -Be @('job:build.Build')
		$r.Final[0].Message | Should -BeNullOrEmpty
		$r.Final[0].LogId | Should -BeNullOrEmpty
	}

	It 'gives a step the same signature on every pull request' {
		$t = { param($pr) New-Timeline @(
				New-Rec 'p' $null 'Phase' 'iOS' -Identifier 'ios.Tests' -Result 'failed'
				New-Rec 'j' 'p' 'Job' 'iOS' -Identifier 'ios.Tests.__default' -Result 'failed'
				New-Rec 't' 'j' 'Task' "Checkout unoplatform/uno@refs/pull/$pr/merge to s" -Result 'failed'
			) }
		$a = (Get-BuildFailures -Timeline (& $t 27010)).Signature
		$b = (Get-BuildFailures -Timeline (& $t 26001)).Signature
		$a | Should -Be $b
	}

	It 'writes 1 commit, not 1 commits' {
		$s = [pscustomobject]@{ Signature = 'job:x'; Title = 'X'; IsInfra = $false; Commits = 1; RetryPasses = 1; Failures = 1; Runs = 5; Branches = 1; Jobs = @('X'); Messages = @(); LastBuildId = 1; LastBranch = 'b'; LastLogId = $null }
		Format-FlakyReport -Steps @($s) -BuildCount 5 | Should -BeLike '*· 1 commit · 1 passed on retry ·*'
	}
}

Describe 'Get-BuildFailures first failed step' {
	It 'reports only the first failed step of a job, not the ones that followed from it' {
		$t = New-Timeline @(
			New-Rec 'p' $null 'Phase' 'Compat' -Identifier 'templates.Compat' -Result 'failed'
			New-Rec 'j' 'p' 'Job' 'Compat' -Identifier 'templates.Compat.__default' -Result 'failed'
			(New-Rec 't3' 'j' 'Task' 'Post-job: Checkout unoplatform/uno@refs/pull/27031/merge to s' -Result 'failed') | Add-Member order 9 -PassThru
			(New-Rec 't1' 'j' 'Task' 'Setup local package feed' -Result 'failed') | Add-Member order 3 -PassThru
			(New-Rec 't2' 'j' 'Task' 'Run DevServer Compat Tests' -Result 'failed') | Add-Member order 5 -PassThru
		)
		(Get-BuildFailures -Timeline $t).Signature | Should -Be @('task:templates.Compat|Setup local package feed')
	}

	It 'names a checkout step without its pull request number' {
		$t = New-Timeline @(
			New-Rec 'p' $null 'Phase' 'iOS' -Identifier 'ios.Tests' -Result 'failed'
			New-Rec 'j' 'p' 'Job' 'iOS' -Identifier 'ios.Tests.__default' -Result 'failed'
			New-Rec 't' 'j' 'Task' 'Checkout unoplatform/uno@refs/pull/27010/merge to s' -Result 'failed'
		)
		(Get-BuildFailures -Timeline $t)[0].TaskName | Should -Be 'Checkout unoplatform/uno@refs/pull/N/merge to s'
	}
}

Describe 'Grouped failures' {
	BeforeAll {
		function New-TestFailure {
			param($Name, $Phase = 'linux.Build', $Platform = 'Linux Runtime Tests')
			$f = New-Failure "test:$Name" 'test'
			$f.TestName = $Name
			$f.Phases.Add($Phase)
			$f.Platforms.Add($Platform)
			$f
		}
		function New-GroupBuild { param($Id, [string[]]$Sigs, [string[]]$Ran = @('linux.Build', 'mac.Build')) [pscustomobject]@{ Id = $Id; Number = "n$Id"; Url = "u$Id"; Sha = "sha$Id"; Signatures = $Sigs; RanPhases = $Ran } }
	}

	It 'puts failures that broke in the same lane between the same builds in one group' {
		$a = New-TestFailure 'N.Given_Keyboard.When_A'
		$b = New-TestFailure 'N.Given_Keyboard.When_B'
		$c = New-TestFailure 'N.Given_Other.When_C' -Phase 'mac.Build' -Platform 'macOS Runtime Tests'
		$builds = @((New-GroupBuild 3 @($a.Signature, $b.Signature, $c.Signature)), (New-GroupBuild 2 @($a.Signature, $b.Signature, $c.Signature)), (New-GroupBuild 1 @()))
		$groups = @(Group-ConfirmedFailures -Failures @($a, $b, $c) -Builds $builds)
		$groups.Count | Should -Be 2
		@($groups[0].Failures).Signature | Should -Be @($a.Signature, $b.Signature)
		$groups[0].Range.Good.Id | Should -Be 1
	}

	It 'keeps failures that started in different builds apart' {
		$a = New-TestFailure 'N.Given_Keyboard.When_A'
		$b = New-TestFailure 'N.Given_Keyboard.When_B'
		$builds = @((New-GroupBuild 3 @($a.Signature, $b.Signature)), (New-GroupBuild 2 @($a.Signature, $b.Signature)), (New-GroupBuild 1 @($a.Signature)), (New-GroupBuild 0 @()))
		@(Group-ConfirmedFailures -Failures @($a, $b) -Builds $builds).Count | Should -Be 2
	}

	It 'titles a group by its shared test class' {
		$title = Format-GroupTitle @((New-TestFailure 'N.Given_Keyboard.When_A'), (New-TestFailure 'N.Given_Keyboard.When_B'))
		$title | Should -Be 'Master CI: 2 Given_Keyboard tests fail (Linux Runtime Tests)'
	}

	It 'titles a group of one like a single failure' {
		$f = New-TestFailure 'N.Given_Keyboard.When_A'
		Format-GroupTitle @($f) | Should -Be (Format-IssueTitle $f)
	}

	It 'lists the related failures' {
		$a = New-TestFailure 'N.Given_Keyboard.When_A'
		$b = New-TestFailure 'N.Given_Keyboard.When_B'
		$builds = @((New-GroupBuild 2 @($a.Signature, $b.Signature)), (New-GroupBuild 1 @($a.Signature, $b.Signature)))
		Format-BreakDetails -Failure $a -Related @($b) -Builds $builds | Should -BeLike '*Failing alongside it (1)*N.Given_Keyboard.When_B*'
	}

}

Describe 'Breaks vs flickers' {
	BeforeAll {
		function New-LaneFailure {
			param($Sig, $Phase)
			$f = New-Failure $Sig 'test'
			$f.TestName = $Sig
			$f.Phases.Add($Phase)
			$f
		}
		function New-LaneBuild {
			param($Id, [object[]]$Failures = @(), [string[]]$Ran = @('linux.Skia', 'linux.WebGpu'), $QueueTime = '2026-12-05T10:00:00Z', [string[]]$Passed)
			if ($null -eq $Passed) { $Passed = @($Ran | Where-Object { $p = $_; @($Failures | Where-Object { @($_.Phases) -contains $p }).Count -eq 0 }) }
			[pscustomobject]@{ Id = $Id; Number = "n$Id"; Url = "u$Id"; Sha = "sha$Id"; QueueTime = $QueueTime; Failures = $Failures; Signatures = @($Failures | ForEach-Object Signature); RanPhases = $Ran; PassedPhases = $Passed }
		}
	}

	It 'does not count a failure in another lane' {
		$b = New-LaneBuild 1 @((New-LaneFailure 'test:x' 'linux.Skia'))
		Test-HasSignature $b 'test:x' @('linux.WebGpu') | Should -BeFalse
		Test-HasSignature $b 'test:x' @('linux.Skia') | Should -BeTrue
		Test-HasSignature ([pscustomobject]@{ Signatures = @('test:x') }) 'test:x' @('linux.WebGpu') | Should -BeTrue
	}

	It 'does not confirm a test that fails in a different lane each build' {
		$builds = @(
			(New-LaneBuild 2 @((New-LaneFailure 'test:x' 'linux.WebGpu'))),
			(New-LaneBuild 1 @((New-LaneFailure 'test:x' 'linux.Skia'))))
		@(Get-ConfirmedFailures -Builds $builds) | Should -BeNullOrEmpty
	}

	It 'counts later builds that ran the lane cleanly' {
		$builds = @(
			(New-LaneBuild 10 @() -QueueTime '2026-12-05T12:00:00Z'),
			(New-LaneBuild 11 @((New-LaneFailure 'test:x' 'linux.WebGpu')) -QueueTime '2026-12-05T12:00:00Z'),
			(New-LaneBuild 12 @() -Ran @('mac.Skia') -QueueTime '2026-12-05T12:00:00Z'),
			(New-LaneBuild 13 @() -QueueTime '2026-12-05T08:00:00Z'))
		$p = Get-LanePasses -Signatures @('test:x') -Phases @('linux.WebGpu') -Builds $builds -After '2026-12-05T10:00:00Z'
		$p.Ran | Should -Be 2
		$p.Passed | Should -Be 1
		$p.Builds.Id | Should -Be @(10)
	}

	It 'ignores a lane that failed before running its tests' {
		$setupFailed = New-LaneBuild 10 @() -Passed @('linux.Skia') -QueueTime '2026-12-05T12:00:00Z'
		$p = Get-LanePasses -Signatures @('test:x') -Phases @('linux.WebGpu') -Builds @($setupFailed)
		$p.Ran | Should -Be 0
	}

	It 'counts a lane whose only failures are other tests' {
		$other = New-LaneBuild 10 @((New-LaneFailure 'test:other' 'linux.WebGpu'))
		(Get-LanePasses -Signatures @('test:x') -Phases @('linux.WebGpu') -Builds @($other)).Passed | Should -Be 1
	}

	It 'recovers over the newest builds that ran the lane, ignoring other lanes' {
		$builds = @(
			(New-LaneBuild 4 @((New-LaneFailure 'test:x' 'mac.Skia')) -Ran @('mac.Skia')),
			(New-LaneBuild 3 @() -Ran @('mac.Skia')),
			(New-LaneBuild 2),
			(New-LaneBuild 1))
		Test-Recovered -Builds $builds -Signature 'test:x' -Phases @('linux.WebGpu') | Should -BeTrue
		Test-Recovered -Builds @($builds[0], $builds[2]) -Signature 'test:x' -Phases @('linux.WebGpu') | Should -BeFalse
	}

	It 'needs every tracked phase to have run tests' {
		$linuxOnly = New-LaneBuild 10 @() -Ran @('linux.Skia', 'mac.Skia') -Passed @('linux.Skia')
		(Get-LanePasses -Signatures @('test:x') -Phases @('linux.Skia', 'mac.Skia') -Builds @($linuxOnly)).Ran | Should -Be 0
		(Get-LanePasses -Signatures @('test:x') -Phases @('linux.Skia') -Builds @($linuxOnly)).Ran | Should -Be 1
	}

	It 'does not recover over builds that failed before running the tests' {
		$builds = @(
			(New-LaneBuild 3 @() -Passed @('linux.Skia')),
			(New-LaneBuild 2 @() -Passed @('linux.Skia')))
		Test-Recovered -Builds $builds -Signature 'test:x' -Phases @('linux.WebGpu') | Should -BeFalse
	}

	It 'ignores comparisons that touch the files of the break or are unknown' {
		$clean = [pscustomobject]@{ files = @('src/other.cs') }
		Test-IndependentOfBreak -BreakFiles @('src/a.cs') -Comparison $clean | Should -BeTrue
		Test-IndependentOfBreak -BreakFiles @('src/a.cs') -Comparison ([pscustomobject]@{ files = @('src/a.cs') }) | Should -BeFalse
		Test-IndependentOfBreak -BreakFiles $null -Comparison $clean | Should -BeFalse
		Test-IndependentOfBreak -BreakFiles @('src/a.cs') -Comparison $null | Should -BeFalse
	}

	It 'confirms each lane of a failure on its own' {
		$both = New-LaneFailure 'test:x' 'linux.Skia'
		$both.Phases.Add('mac.Skia')
		$builds = @(
			(New-LaneBuild 3 @($both) -Ran @('linux.Skia', 'mac.Skia')),
			(New-LaneBuild 2 @((New-LaneFailure 'test:x' 'linux.Skia')) -Ran @('linux.Skia', 'mac.Skia')),
			(New-LaneBuild 1 @((New-LaneFailure 'test:x' 'mac.Skia')) -Ran @('mac.Skia')))
		$c = @(Get-ConfirmedFailures -Builds $builds)
		$c.Count | Should -Be 1
		@($c[0].Phases) | Should -Be @('linux.Skia')
	}

	It 'does not trust a truncated list of the files of the break' {
		$clean = [pscustomobject]@{ files = @('src/other.cs') }
		Test-IndependentOfBreak -BreakFiles @(1..300 | ForEach-Object { "f$_.cs" }) -Comparison $clean | Should -BeFalse
	}

	It 'groups failures without a last good build only within one test class' {
		$a = New-LaneFailure 'N.Given_A.When_1' 'linux.WebGpu'
		$b = New-LaneFailure 'N.Given_A.When_2' 'linux.WebGpu'
		$c = New-LaneFailure 'N.Given_B.When_1' 'linux.WebGpu'
		$all = @($a, $b, $c)
		$builds = @((New-LaneBuild 2 $all), (New-LaneBuild 1 $all))
		$groups = @(Group-ConfirmedFailures -Failures $all -Builds $builds)
		$groups.Count | Should -Be 2
		@($groups[0].Failures).Count | Should -Be 2
	}

	It 'titles an intermittent failure as flaky' {
		$f = New-LaneFailure 'N.Given_Keyboard.When_A' 'linux.WebGpu'
		$f.Platforms.Add('Linux WebGPU')
		Format-GroupTitle @($f) -Intermittent | Should -Be 'Master CI flaky: Given_Keyboard.When_A fails (Linux WebGPU)'
	}

	It 'notes the passing builds in the body' {
		$f = New-LaneFailure 'test:x' 'linux.WebGpu'
		$builds = @((New-LaneBuild 2 @($f)), (New-LaneBuild 1 @($f)))
		$passes = [pscustomobject]@{ Ran = 5; Passed = 4; Builds = @((New-LaneBuild 7)) }
		Format-BreakDetails -Failure $f -Builds $builds -LanePasses $passes | Should -BeLike '*Intermittent:** 4 of the 5 later builds*n7*'
	}
}

Describe 'Status issue' {
	BeforeAll {
		function New-Break { param([string[]]$Sigs, $Title = "Master CI: $($Sigs[0]) fails", [switch]$Intermittent, [switch]$Infra) [pscustomobject]@{ key = "k$($Sigs[0])"; signature = $Sigs[0]; signatures = $Sigs; intermittent = [bool]$Intermittent; isInfra = [bool]$Infra; phases = @('a.b'); title = $Title; details = "Details of $($Sigs[0])"; goodSha = 'g'; badSha = 'b' } }
		function New-StatusIssue {
			param($Number, [object[]]$Breaks = @(), [string[]]$Attempted = @())
			[pscustomobject]@{ number = $Number; title = 'Master CI is failing: x'; body = "x`n$(Format-StatusMarker -Breaks $Breaks -Attempted $Attempted)" }
		}
		function New-LegacyIssue { param($Number, $Sig) [pscustomobject]@{ number = $Number; body = "x`n<!-- master-health {`"signature`":`"$Sig`",`"phases`":[`"a.b`"]} -->" } }
		function New-StateBuild { param($Id, [string[]]$Sigs = @()) [pscustomobject]@{ Id = $Id; Number = "n$Id"; Url = "u$Id"; Sha = "sha$Id"; Signatures = $Sigs; RanPhases = @('a.b'); PassedPhases = @('a.b') } }
	}

	It 'opens one issue for every break and attempts the new ones' {
		$p = Select-StatusAction -Confirmed @((New-Break 'x'), (New-Break 'y'), (New-Break 'z' -Infra))
		$p.Action | Should -Be 'create'
		$p.Breaks.Count | Should -Be 3
		$p.Fixes.key | Should -Be @('kx', 'ky')
		$p.Attempted | Should -Be @('a.b|x', 'a.b|y')
	}

	It 'does not open an issue for intermittent failures alone' {
		(Select-StatusAction -Confirmed @((New-Break 'x' -Intermittent))).Action | Should -Be 'none'
	}

	It 'rewrites the open issue and attempts only breaks it has not attempted' {
		$open = New-StatusIssue 5 -Breaks @((New-Break 'x')) -Attempted @('a.b|x', 'a.b|gone')
		$p = Select-StatusAction -Confirmed @((New-Break 'x'), (New-Break 'y', 'w')) -OpenIssues @($open)
		$p.Action | Should -Be 'update'
		$p.Number | Should -Be 5
		$p.Fixes.key | Should -Be @('ky')
		$p.Attempted | Should -Be @('a.b|x', 'a.b|y', 'a.b|w')
	}

	It 'keeps a break that is no longer confirmed until its lane passes twice' {
		$open = New-StatusIssue 5 -Breaks @((New-Break 'x'))
		$p = Select-StatusAction -OpenIssues @($open) -Builds @((New-StateBuild 2 @('x')), (New-StateBuild 1))
		$p.Action | Should -Be 'update'
		$p.Lingering.title | Should -Be @('Master CI: x fails')
	}

	It 'keeps the members of a break that have not recovered yet' {
		$open = New-StatusIssue 5 -Breaks @((New-Break 'x', 'y'))
		$p = Select-StatusAction -Confirmed @((New-Break 'x')) -OpenIssues @($open) -Builds @((New-StateBuild 2 @('x')), (New-StateBuild 1 @('x', 'y')))
		$p.Lingering.signatures | Should -Be @('y')
	}

	It 'attempts a fix again when the same test breaks in another lane' {
		$open = New-StatusIssue 5 -Breaks @((New-Break 'x')) -Attempted @('a.b|x')
		$other = New-Break 'x'
		$other.phases = @('c.d')
		$p = Select-StatusAction -Confirmed @($other) -OpenIssues @($open)
		$p.Fixes.Count | Should -Be 1
	}

	It 'keeps a break awaiting recovery in one lane when the same test is confirmed in another, without a second row' {
		$open = New-StatusIssue 5 -Breaks @((New-Break 'x'))
		$other = New-Break 'x'
		$other.phases = @('c.d')
		$p = Select-StatusAction -Confirmed @($other) -OpenIssues @($open) -Builds @((New-StateBuild 2 @('x')), (New-StateBuild 1 @('x')))
		$p.Lingering | Should -BeNullOrEmpty
		$p.Folded.phases | Should -Be @('a.b')
		$marker = Read-StatusMarker (Format-StatusBody -Breaks $p.Breaks -Lingering $p.Lingering -Folded $p.Folded)
		@($marker.breaks.phases) | Should -Be @('c.d', 'a.b')
	}

	It 'closes once every break passed again' {
		$open = New-StatusIssue 5 -Breaks @((New-Break 'x'))
		$p = Select-StatusAction -Confirmed @((New-Break 'q' -Intermittent)) -OpenIssues @($open) -Builds @((New-StateBuild 2), (New-StateBuild 1))
		$p.Action | Should -Be 'close'
		$p.Fixes | Should -BeNullOrEmpty
	}

	It 'starts a new issue with a clean fix history' {
		$p = Select-StatusAction -Confirmed @((New-Break 'x'))
		$p.Attempted | Should -Be @('a.b|x')
	}

	It 'closes per-failure issues from before and extra status issues' {
		$p = Select-StatusAction -Confirmed @((New-Break 'x')) -OpenIssues @((New-LegacyIssue 3 'x'), (New-StatusIssue 9 @((New-Break 'x'))), (New-StatusIssue 7 @((New-Break 'x'))))
		$p.Number | Should -Be 7
		$p.Legacy | Should -Be @(3)
		$p.Duplicates | Should -Be @(9)
	}

	It 'writes a body with every break, the intermittent ones and a marker it can read back' {
		$breaks = @((New-Break 'x' -Title 'Master CI: 2 Given_A tests fail (Linux)'), (New-Break 'y'))
		$body = Format-StatusBody -Breaks $breaks -Intermittent @((New-Break 'q' -Title 'Master CI flaky: Given_B.When_C fails (WASM)' -Intermittent)) -Attempted @('x') -Builds @((New-StateBuild 1)) -RunUrl 'https://run'
		$body | Should -BeLike '*failing: **2 breaks***'
		$body | Should -BeLike '*## 1. 2 Given_A tests fail (Linux)*Details of x*## 2. y fails*Details of y*'
		$body | Should -BeLike '*## Intermittent (1)*- Given_B.When_C fails (WASM)*'
		$marker = Read-StatusMarker $body
		@($marker.breaks).Count | Should -Be 2
		$marker.breaks[0].signatures | Should -Be @('x')
		$marker.attempted | Should -Be @('x')
	}

	It 'never cuts the marker, however long the breaks are' {
		$huge = New-Break @(1..400 | ForEach-Object { "test:Uno.UI.RuntimeTests.Tests.Some.Long.Namespace.Given_Something.When_Case_$_" })
		$huge.details = 'x' * 70000
		$body = Format-StatusBody -Breaks @($huge, (New-Break 'y'))
		$body.Length | Should -BeLessOrEqual 65000
		$marker = Read-StatusMarker $body
		@($marker.breaks).Count | Should -Be 2
		@($marker.breaks[0].signatures).Count | Should -Be 400
	}

	It 'keeps every signature of many large breaks within the size budget' {
		$breaks = @(1..20 | ForEach-Object { $n = $_; New-Break @(1..50 | ForEach-Object { "test:Uno.UI.RuntimeTests.Tests.Some.Long.Namespace.Given_Group$n.When_Case_$_" }) })
		$body = Format-StatusBody -Breaks $breaks
		$body.Length | Should -BeLessOrEqual 65536
		$marker = Read-StatusMarker $body
		@($marker.breaks).Count | Should -Be 20
		@($marker.breaks | ForEach-Object { @($_.signatures).Count } | Measure-Object -Sum).Sum | Should -Be 1000
	}

	It 'recovers a break whose signatures were shrunk to hashes' {
		$sigs = @(1..400 | ForEach-Object { "test:Uno.UI.RuntimeTests.Tests.Some.Long.Namespace.Given_Something.When_Case_$_" })
		$open = [pscustomobject]@{ number = 5; title = 't'; body = Format-StatusBody -Breaks @((New-Break $sigs)) }
		$builds = @((New-StateBuild 2 @($sigs[0])), (New-StateBuild 1))
		$p = Select-StatusAction -OpenIssues @($open) -Builds $builds
		$p.Action | Should -Be 'update'
		@($p.Lingering.signatures).Count | Should -Be 1
		(Select-StatusAction -OpenIssues @($open) -Builds @((New-StateBuild 2), (New-StateBuild 1))).Action | Should -Be 'close'
	}

	It 'keeps a title with --> from closing the marker' {
		$body = Format-StatusBody -Breaks @((New-Break 'x' -Title 'Master CI: a --> b fails'))
		(Read-StatusMarker $body).breaks[0].title | Should -Be 'Master CI: a --> b fails'
	}

	It 'keeps a nightly-only break open across the push builds that skip its lane' {
		$open = [pscustomobject]@{ number = 5; title = 't'; body = Format-StatusBody -Breaks @((New-Break 'x')) }
		$skipped = { param($Id) [pscustomobject]@{ Id = $Id; Number = "n$Id"; Url = "u$Id"; Sha = "sha$Id"; Signatures = @(); RanPhases = @(); PassedPhases = @() } }
		(Select-StatusAction -OpenIssues @($open) -Builds @((& $skipped 4), (& $skipped 3), (New-StateBuild 2), (New-StateBuild 1 @('x')))).Action | Should -Be 'update'
		(Select-StatusAction -OpenIssues @($open) -Builds @((& $skipped 4), (New-StateBuild 3), (& $skipped 2), (New-StateBuild 1))).Action | Should -Be 'close'
	}

	It 'titles the issue after the first break' {
		Format-StatusTitle @((New-Break 'x' -Title 'Master CI: 2 Given_A tests fail (Linux)'), (New-Break 'y')) | Should -Be 'Master CI is failing: 2 Given_A tests fail (Linux) (+1 more)'
	}

	It 'lists the signatures open issues track for the flaky report' {
		$tracked = @(Get-TrackedSignatures -OpenIssues @((New-StatusIssue 5 @((New-Break 'x', 'y'))), (New-LegacyIssue 3 'z'), [pscustomobject]@{ number = 1; body = 'unrelated' }))
		$tracked | Should -Be @('x', 'y', 'z')
	}
}

Describe 'Build window' {
	BeforeAll {
		function New-WindowFailure { param($Sig, $Phase) $f = New-Failure $Sig 'test'; $f.TestName = $Sig; $f.Phases.Add($Phase); $f }
		function New-WindowBuild {
			param($Id, $QueueTime, [string[]]$Ran, [object[]]$Failures = @())
			[pscustomobject]@{ Id = $Id; Number = "n$Id"; Url = "u$Id"; Sha = "sha$Id"; QueueTime = $QueueTime; Failures = $Failures; Signatures = @($Failures | ForEach-Object Signature); RanPhases = $Ran; PassedPhases = @() }
		}
	}

	It 'does not confirm a lane that only builds older than a week ran' {
		$x = New-WindowFailure 'test:x' 'android.Native'
		$builds = @(
			(New-WindowBuild 4 '2026-12-08T10:00:00Z' @('linux.Skia')),
			(New-WindowBuild 3 '2026-12-07T10:00:00Z' @('linux.Skia')),
			(New-WindowBuild 2 '2026-07-16T10:00:00Z' @('linux.Skia', 'android.Native') @($x)),
			(New-WindowBuild 1 '2026-04-02T10:00:00Z' @('linux.Skia', 'android.Native') @($x)))
		@(Get-ConfirmedFailures -Builds $builds) | Should -BeNullOrEmpty
	}

	It 'bounds the suspect range of a nightly break to the builds within the week' {
		$x = New-WindowFailure 'test:x' 'aot.Ios'
		$builds = @(
			(New-WindowBuild 5 '2026-12-08T10:00:00Z' @('linux.Skia')),
			(New-WindowBuild 4 '2026-12-08T02:00:00Z' @('linux.Skia', 'aot.Ios') @($x)),
			(New-WindowBuild 3 '2026-12-07T02:00:00Z' @('linux.Skia', 'aot.Ios') @($x)),
			(New-WindowBuild 2 '2026-07-16T10:00:00Z' @('linux.Skia', 'aot.Ios')))
		$c = @(Get-ConfirmedFailures -Builds $builds)
		$c.Count | Should -Be 1
		$r = Get-SuspectRange -Builds $builds -Failure $c[0]
		$r.FirstBad.Id | Should -Be 3
		$r.Good | Should -BeNullOrEmpty
	}

	It 'leaves out nightlies and manual builds a week older than the newest build' {
		$b = { param($Id, $Queued) [pscustomobject]@{ id = $Id; queueTime = $Queued } }
		$recent = @((& $b 5 '2026-12-08T09:00:00Z'), (& $b 4 '2026-12-07T08:00:00Z'))
		$nightly = @((& $b 3 '2026-12-08T02:00:00Z'), (& $b 2 '2026-07-16T02:00:00Z'), (& $b 1 '2026-04-02T02:00:00Z'))
		@(Select-HealthBuilds -Recent $recent -Nightly $nightly).id | Should -Be @(5, 3, 4)
	}
}

Describe 'A break on a push lane and its nightly twin' {
	BeforeAll {
		$script:push = 'android.Skia'
		$script:night = 'android.WebGpu'
		function New-TwinFailure { param([string[]]$Lanes) $f = New-Failure 'test:x' 'test'; $f.TestName = 'x'; foreach ($l in $Lanes) { $f.Phases.Add($l) }; $f }
		function New-TwinBuild {
			param($Id, [string[]]$Ran, [string[]]$Failing = @())
			$failures = @(if ($Failing.Count -gt 0) { New-TwinFailure $Failing })
			[pscustomobject]@{ Id = $Id; Number = "n$Id"; Url = "u$Id"; Sha = "sha$Id"; Failures = $failures; Signatures = @($failures | ForEach-Object Signature); RanPhases = $Ran; PassedPhases = @($Ran | Where-Object { $Failing -notcontains $_ }) }
		}
		function New-TwinBreak { param([string[]]$Lanes) [pscustomobject]@{ key = 'k'; signature = 'test:x'; signatures = @('test:x'); intermittent = $false; isInfra = $false; phases = $Lanes; title = 'Master CI: x fails'; details = 'd'; goodSha = 'g'; badSha = 'b' } }
		function Invoke-Run {
			param([object[]]$Confirmed, $Issue, [object[]]$Builds = @())
			$p = Select-StatusAction -Confirmed $Confirmed -OpenIssues @($Issue | Where-Object { $_ }) -Builds $Builds
			$body = Format-StatusBody -Breaks $p.Breaks -Lingering $p.Lingering -Folded $p.Folded -Attempted $p.Attempted
			[pscustomobject]@{ Plan = $p; Issue = [pscustomobject]@{ number = 5; title = 't'; body = $body } }
		}
	}

	It 'attempts one fix as the nightly lane joins and recovers first, with one row throughout' {
		$run1 = Invoke-Run -Confirmed @((New-TwinBreak @($push)))
		$run1.Plan.Fixes.Count | Should -Be 1

		$run2 = Invoke-Run -Confirmed @((New-TwinBreak @($push, $night))) -Issue $run1.Issue -Builds @((New-TwinBuild 3 @($push, $night) @($push, $night)), (New-TwinBuild 2 @($push) @($push)))
		$run2.Plan.Fixes | Should -BeNullOrEmpty
		$run2.Plan.Lingering | Should -BeNullOrEmpty

		# The fix merged: the push lane passes, the nightly lane fails until the next nightly.
		$run3 = Invoke-Run -Confirmed @((New-TwinBreak @($night))) -Issue $run2.Issue -Builds @((New-TwinBuild 6 @($push)), (New-TwinBuild 5 @($push)), (New-TwinBuild 4 @($push, $night) @($night)), (New-TwinBuild 3 @($push, $night) @($push, $night)))
		$run3.Plan.Fixes | Should -BeNullOrEmpty
		$run3.Plan.Lingering | Should -BeNullOrEmpty
		([regex]::Matches($run3.Issue.body, '(?m)^- x fails|^## \d+\. x fails')).Count | Should -Be 1
	}

	It 'keeps a push lane that has not recovered out of sight while the test is a break elsewhere' {
		$run1 = Invoke-Run -Confirmed @((New-TwinBreak @($push, $night)))
		$run2 = Invoke-Run -Confirmed @((New-TwinBreak @($night))) -Issue $run1.Issue -Builds @((New-TwinBuild 3 @($push)), (New-TwinBuild 2 @($push) @($push)))
		$run2.Plan.Fixes | Should -BeNullOrEmpty
		$run2.Plan.Lingering | Should -BeNullOrEmpty
		$run2.Plan.Folded.phases | Should -Be @($push)
		$run2.Issue.body | Should -Not -BeLike '*Waiting to recover*'
	}

	It 'takes the suspect range from the push lane, not from nightly to nightly' {
		$builds = @(
			(New-TwinBuild 5 @($push, $night) @($push, $night)),
			(New-TwinBuild 4 @($push) @($push)),
			(New-TwinBuild 3 @($push) @($push)),
			(New-TwinBuild 2 @($push)),
			(New-TwinBuild 1 @($push, $night)))
		$r = Get-SuspectRange -Builds $builds -Failure (New-TwinFailure @($push, $night))
		$r.FirstBad.Id | Should -Be 3
		$r.Good.Id | Should -Be 2
	}

	It 'recovers each lane over the builds that ran that lane' {
		$builds = @(
			(New-TwinBuild 4 @($push)),
			(New-TwinBuild 3 @($push)),
			(New-TwinBuild 2 @($push, $night)),
			(New-TwinBuild 1 @($push, $night) @($push)))
		Test-Recovered -Builds $builds -Signature 'test:x' -Phases @($push, $night) | Should -BeTrue
		Test-Recovered -Builds @($builds[2], $builds[3]) -Signature 'test:x' -Phases @($push, $night) | Should -BeFalse
	}
}

Describe 'Failure details of a confirmed lane' {
	BeforeAll {
		function New-LaneTestFailure {
			param($Phase, $Platform, $RunId)
			$f = New-Failure 'test:N.Given_A.When_B' 'test'
			$f.TestName = 'N.Given_A.When_B'
			$f.Phases.Add($Phase)
			$f.Platforms.Add($Platform)
			$f.Results.Add([pscustomobject]@{ RunId = $RunId; ResultId = 1; Platform = $Platform; Phase = $Phase })
			$f
		}
		function New-DetailBuild { param($Id, [string[]]$Ran, [object[]]$Failures) [pscustomobject]@{ Id = $Id; Number = "n$Id"; Url = "u$Id"; Sha = "sha$Id"; Failures = $Failures; Signatures = @($Failures | ForEach-Object Signature); RanPhases = $Ran; PassedPhases = @() } }
	}

	It 'takes the title, platforms and results from the lane that broke, not a newer flicker elsewhere' {
		$both = @('linux.Skia', 'ios.NativeAot')
		$builds = @(
			(New-DetailBuild 5 @('linux.Skia') @((New-LaneTestFailure 'linux.Skia' 'Linux (JIT) Skia' 50))),
			(New-DetailBuild 4 $both @((New-LaneTestFailure 'ios.NativeAot' 'iOS NativeAOT' 40))),
			(New-DetailBuild 3 $both @((New-LaneTestFailure 'ios.NativeAot' 'iOS NativeAOT' 30))))
		$c = @(Get-ConfirmedFailures -Builds $builds)
		$c.Count | Should -Be 1
		@($c[0].Phases) | Should -Be @('ios.NativeAot')
		@($c[0].Platforms) | Should -Be @('iOS NativeAOT')
		@($c[0].Results).RunId | Should -Be @(40)
		Format-IssueTitle $c[0] | Should -Be 'Master CI: Given_A.When_B fails (iOS NativeAOT)'
		(Get-NewestFailingBuild -Builds $builds -Failure $c[0]).Id | Should -Be 4
	}

	It 'keeps only the results of the confirmed lanes when one build failed it in several' {
		$f = New-LaneTestFailure 'ios.NativeAot' 'iOS NativeAOT' 40
		$f.Platforms.Add('Linux (JIT) Skia')
		$f.Phases.Add('linux.Skia')
		$f.Results.Add([pscustomobject]@{ RunId = 41; ResultId = 1; Platform = 'Linux (JIT) Skia'; Phase = 'linux.Skia' })
		$both = @('linux.Skia', 'ios.NativeAot')
		$builds = @((New-DetailBuild 4 $both @($f)), (New-DetailBuild 3 $both @((New-LaneTestFailure 'ios.NativeAot' 'iOS NativeAOT' 30))))
		$c = @(Get-ConfirmedFailures -Builds $builds)
		@($c[0].Platforms) | Should -Be @('iOS NativeAOT')
		@($c[0].Results).RunId | Should -Be @(40)
	}

	It 'records the lane of each failed test result' {
		$test = (New-SampleSnapshot 1).Failures | Where-Object Kind -EQ 'test'
		@($test.Results.Phase | Select-Object -Unique) | Should -Be @($test.Phases)
	}
}

Describe 'Nightly-only lanes that come and go' {
	BeforeAll {
		$script:aot = 'aot.Ios'
		$script:skia = 'linux.Skia'
		function New-NightlyBuild {
			param($Id, [string[]]$Ran, [string[]]$Failing = @(), $Reason = 'schedule')
			$failures = @(foreach ($l in $Failing) { $f = New-Failure 'test:x' 'test'; $f.TestName = 'x'; $f.Phases.Add($l); $f })
			[pscustomobject]@{ Id = $Id; Number = "n$Id"; Url = "u$Id"; Sha = "sha$Id"; Reason = $Reason; Failures = $failures; Signatures = @($failures | ForEach-Object Signature); RanPhases = $Ran; PassedPhases = @($Ran | Where-Object { $Failing -notcontains $_ }) }
		}
	}

	It 'calls a nightly lane that failed, passed and failed twice intermittent' {
		$builds = @(
			(New-NightlyBuild 6 @($skia) -Reason 'individualCI'),
			(New-NightlyBuild 5 @($skia, $aot) @($aot)),
			(New-NightlyBuild 4 @($skia, $aot) @($aot) -Reason 'manual'),
			(New-NightlyBuild 3 @($skia, $aot)),
			(New-NightlyBuild 2 @($skia, $aot) @($aot)))
		@(Get-ConfirmedFailures -Builds $builds).Count | Should -Be 1
		$p = Get-NightlyLanePasses -Signatures @('test:x') -Phases @($aot) -Builds $builds
		$p.Passed | Should -Be 1
		$p.Ran | Should -Be 3
		$p.Builds.Id | Should -Be @(3)
	}

	It 'does not confirm a nightly lane that failed, passed and failed' {
		$builds = @((New-NightlyBuild 3 @($aot) @($aot)), (New-NightlyBuild 2 @($aot)), (New-NightlyBuild 1 @($aot) @($aot)))
		@(Get-ConfirmedFailures -Builds $builds) | Should -BeNullOrEmpty
	}

	It 'leaves a break that passed before it started and failed in every nightly since confirmed' {
		$builds = @(
			(New-NightlyBuild 5 @($skia) -Reason 'individualCI'),
			(New-NightlyBuild 4 @($skia, $aot) @($aot)),
			(New-NightlyBuild 3 @($skia, $aot) @($aot)),
			(New-NightlyBuild 2 @($skia, $aot)),
			(New-NightlyBuild 1 @($skia, $aot)))
		@(Get-ConfirmedFailures -Builds $builds).Count | Should -Be 1
		(Get-NightlyLanePasses -Signatures @('test:x') -Phases @($aot) -Builds $builds).Passed | Should -Be 0
	}

	It 'leaves lanes that push builds run to the PR check' {
		$builds = @(
			(New-NightlyBuild 4 @($skia) @($skia) -Reason 'individualCI'),
			(New-NightlyBuild 3 @($skia, $aot) @($skia)),
			(New-NightlyBuild 2 @($skia, $aot)),
			(New-NightlyBuild 1 @($skia) @($skia) -Reason 'individualCI'))
		(Get-NightlyLanePasses -Signatures @('test:x') -Phases @($skia) -Builds $builds).Passed | Should -Be 0
	}

	It 'does not count a nightly that skipped the lane or failed before its tests' {
		$setupFailed = New-NightlyBuild 3 @($aot)
		$setupFailed.PassedPhases = @()
		$builds = @((New-NightlyBuild 4 @($aot) @($aot)), $setupFailed, (New-NightlyBuild 2 @($skia)), (New-NightlyBuild 1 @($aot) @($aot)))
		$p = Get-NightlyLanePasses -Signatures @('test:x') -Phases @($aot) -Builds $builds
		$p.Passed | Should -Be 0
		$p.Ran | Should -Be 1
	}

	It 'records why the build ran' {
		$b = New-AdoBuild 1
		$b | Add-Member -NotePropertyName reason -NotePropertyValue 'schedule'
		(New-BuildSnapshot -Build $b -Timeline (New-Timeline @())).Reason | Should -Be 'schedule'
	}
}

Describe 'Select-HealthBuilds' {
	It 'merges push and nightly builds newest first, without duplicates' {
		$b = { param($Id, $Queued) [pscustomobject]@{ id = $Id; queueTime = $Queued } }
		$recent = @((& $b 5 '2026-12-05T09:00:00Z'), (& $b 4 '2026-12-05T08:00:00Z'), (& $b 3 '2026-12-05T02:00:00Z'))
		$nightly = @((& $b 3 '2026-12-05T02:00:00Z'), (& $b 1 '2026-12-04T02:00:00Z'))
		@(Select-HealthBuilds -Recent $recent -Nightly $nightly).id | Should -Be @(5, 4, 3, 1)
	}
}
