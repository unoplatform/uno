BeforeAll {
	Import-Module "$PSScriptRoot/../WinUISync.psm1" -Force
	. "$PSScriptRoot/TestRepos.ps1"

	$script:Area = [pscustomobject]@{
		id       = 'foo'
		title    = 'Foo'
		baseline = ('a' * 40)
		upstream = [pscustomobject]@{ sources = @('controls/dev/Foo'); tests = @(); strings = 'controls/dev/Foo/Strings' }
		uno      = [pscustomobject]@{ sources = @('src/Foo'); tests = @('tests/Foo'); strings = 'src/Foo/Strings' }
	}

	function New-Report {
		param([bool]$BuildPassed = $true, [int]$Skipped = 0, [string]$Body = "## Ported`n- thing")
		[pscustomobject]@{ BuildPassed = $BuildPassed; SkippedCount = $Skipped; Body = $Body }
	}

	# Upstream (Foo v1 -> v2 tagged 1.1.0, one string changed), a bare Uno "origin", and a clone of it.
	function New-PublishFixture {
		$root = Join-Path $TestDrive "pub-$([guid]::NewGuid().ToString('N'))"
		$up = New-TestUpstream -Path "$root/up"
		$base = Add-TestCommit $up @{ 'controls/dev/Foo/Foo.cpp' = 'v1'; 'controls/dev/Foo/Strings/en-us/Resources.resw' = 'en v1' } -Tag 'winui3/release/1.0.0'
		$target = Add-TestCommit $up @{ 'controls/dev/Foo/Foo.cpp' = 'v2'; 'controls/dev/Foo/Strings/en-us/Resources.resw' = 'en v2' } -Tag 'winui3/release/1.1.0'

		$seed = New-TestRepo -Path "$root/seed"
		$area = New-TestArea -Id 'foo' -Baseline $base -Extra @{
			title    = 'Foo'
			upstream = [ordered]@{ sources = @('controls/dev/Foo'); strings = 'controls/dev/Foo/Strings' }
			uno      = [ordered]@{ sources = @('src/Foo'); tests = @('src/Tests/Foo'); strings = 'src/Foo/Strings' }
		}
		$master = Add-TestCommit $seed @{
			'build/winui-sync/areas/foo.json'      = (ConvertTo-TestAreaJson $area)
			'src/Foo/Foo.cs'                       = "// MUX Reference Foo.cpp, commit $($base.Substring(0, 9))`nclass Foo { /* v1 */ }`n"
			'src/Tests/Foo/FooTests.cs'            = "class FooTests { }`n"
			'src/Foo/Strings/en-US/Resources.resw' = 'en v1'
		}
		git init -q --bare -b main "$root/origin.git" | Out-Null
		Invoke-TestGit $seed push -q "$root/origin.git" main | Out-Null
		git clone -q "$root/origin.git" "$root/work" 2>&1 | Out-Null
		$work = (Resolve-Path "$root/work").Path
		foreach ($kv in @('user.email', 'test@example.invalid'), @('user.name', 'Test'), @('core.autocrlf', 'false'), @('commit.gpgsign', 'false')) {
			Invoke-TestGit $work config $kv[0] $kv[1] | Out-Null
		}

		# The patch an agent would have produced on top of master.
		[System.IO.File]::WriteAllText("$work/src/Foo/Foo.cs", "// MUX Reference Foo.cpp, tag winui3/release/1.1.0`nclass Foo { /* v2 */ }`n")
		[System.IO.File]::WriteAllText("$work/src/Tests/Foo/FooTests.cs", "class FooTests { /* v2 */ }`n")
		$patch = "$root/sync.patch"
		Invoke-TestGit $work add -A | Out-Null
		Invoke-TestGit $work diff --cached --binary "--output=$patch" HEAD | Out-Null
		Invoke-TestGit $work reset -q --hard HEAD | Out-Null

		$report = "$root/sync-report.md"
		[System.IO.File]::WriteAllText($report, "build: passed`nskipped: 0`n---`n## Ported`n- Fix (#12086) by @alice`n")

		@{
			Root = $root; Upstream = $up; Base = $base; Target = $target; Origin = "$root/origin.git"; Work = $work
			Master = $master; Patch = $patch; Report = $report; Manifest = "$work/build/winui-sync/areas"
		}
	}

	function Invoke-Publish {
		param($Fx, [hashtable]$Override = @{})
		$params = @{
			RepoRoot = $Fx.Work; ManifestPath = $Fx.Manifest; Id = 'foo'; TargetTag = 'winui3/release/1.1.0'; TargetSha = $Fx.Target
			MasterSha = $Fx.Master; UpstreamRepo = $Fx.Upstream; PatchPath = $Fx.Patch; ReportPath = $Fx.Report
			CodeChanged = $true; StringsChanged = $true; BaseBranch = 'main'
		}
		foreach ($k in $Override.Keys) { $params[$k] = $Override[$k] }
		Publish-SyncArea @params
	}

	function Get-OriginBranchSha {
		param($Fx)
		@(git -C $Fx.Origin rev-parse --verify --quiet refs/heads/sync/winui/foo 2>$null)[0]
	}

	function Mock-GitHub {
		param([int]$ExistingIssue = 0)
		$found = if ($ExistingIssue) { $ExistingIssue } else { $null }
		Mock -ModuleName WinUISync Find-SyncIssue { $found }.GetNewClosure()
		Mock -ModuleName WinUISync New-GitHubIssue { 7 }
		Mock -ModuleName WinUISync Update-GitHubIssue { }
		Mock -ModuleName WinUISync New-GitHubPr { 99 }
		Mock -ModuleName WinUISync Update-GitHubPr { }
		Mock -ModuleName WinUISync Add-GitHubPrComment { }
	}
}

Describe 'ConvertTo-SafeReport' {
	It 'neutralises mentions' { ConvertTo-SafeReport 'thanks @alice' | Should -Be 'thanks `@alice`' }
	It 'neutralises team mentions' { ConvertTo-SafeReport 'cc @microsoft/winui' | Should -Be 'cc `@microsoft/winui`' }
	It 'leaves e-mail addresses alone' { ConvertTo-SafeReport 'a@b.com' | Should -Be 'a@b.com' }
	It 'qualifies bare refs' { ConvertTo-SafeReport 'Fix scroll (#12086)' | Should -Be 'Fix scroll (microsoft/microsoft-ui-xaml#12086)' }
	It 'qualifies GH- refs' { ConvertTo-SafeReport 'see GH-42' | Should -Be 'see microsoft/microsoft-ui-xaml#42' }
	It 'keeps qualified refs' { ConvertTo-SafeReport 'see unoplatform/uno#5' | Should -Be 'see unoplatform/uno#5' }
	It 'does not touch code spans' { ConvertTo-SafeReport '`@x` and `#1`' | Should -Be '`@x` and `#1`' }
	It 'does not touch fenced code' { ConvertTo-SafeReport "``````cpp`n#1 @x`n``````" | Should -Be "``````cpp`n#1 @x`n``````" }
	It 'does not touch markdown headings' { ConvertTo-SafeReport '## Ported' | Should -Be '## Ported' }
}

Describe 'Read-SyncReport' {
	It 'parses the front block and sanitises the body' {
		$p = Join-Path $TestDrive 'ok.md'
		Set-Content $p "build: passed`nskipped: 2`n---`n## Ported`nby @bob"
		$r = Read-SyncReport -Path $p
		$r.Valid | Should -BeTrue
		$r.BuildPassed | Should -BeTrue
		$r.SkippedCount | Should -Be 2
		$r.Body | Should -Match '## Ported'
		$r.Body | Should -Match '`@bob`'
		$r.Body | Should -Not -Match 'build:'
	}

	It 'reads a failed build' {
		$p = Join-Path $TestDrive 'failed.md'
		Set-Content $p "build: failed`nskipped: 0`n---`nbody"
		(Read-SyncReport -Path $p).BuildPassed | Should -BeFalse
	}

	It 'fails closed on a missing file' {
		$r = Read-SyncReport -Path (Join-Path $TestDrive 'nope.md')
		$r.Valid | Should -BeFalse
		$r.BuildPassed | Should -BeFalse
		$r.SkippedCount | Should -Be 1
		$r.Body | Should -Match 'report'
	}

	It 'fails closed on a malformed block and keeps the text' {
		$p = Join-Path $TestDrive 'bad.md'
		Set-Content $p "I ported everything, trust me.`nbuild: passed"
		$r = Read-SyncReport -Path $p
		$r.BuildPassed | Should -BeFalse
		$r.SkippedCount | Should -Be 1
		$r.Body | Should -Match 'trust me'
	}
}

Describe 'New-SyncIssue' {
	It 'has the marker, the range and the report' {
		$strings = [pscustomobject]@{ Added = @('de-DE/Resources.resw'); Removed = @(); Changed = @('en-US/Resources.resw') }
		$i = New-SyncIssue -Area $Area -TargetTag 'winui3/release/2.6.5' -TargetSha ('b' * 40) -Report (New-Report) -StringsChanges $strings
		$i.Title | Should -Be '[WinUI Sync] Foo → WinUI 2.6.5'
		$i.Body | Should -Match ([regex]::Escape('<!-- winui-sync:foo -->'))
		$i.Body | Should -Match 'aaaaaaaaaa'
		$i.Body | Should -Match 'bbbbbbbbbb'
		$i.Body | Should -Match '## Ported'
		$i.Body | Should -Match 'de-DE/Resources.resw'
	}

	It 'stays under the GitHub body limit' {
		$i = New-SyncIssue -Area $Area -TargetTag 'winui3/release/2.6.5' -TargetSha ('b' * 40) -Report (New-Report -Body ('x' * 200000)) -StringsChanges $null
		$i.Body.Length | Should -BeLessThan 65000
		$i.Body | Should -Match 'truncated'
	}
}

Describe 'New-SyncPr' {
	It 'closes the issue only when build passed and nothing skipped' {
		$pr = New-SyncPr -Area $Area -TargetTag 'winui3/release/2.6.5' -Report (New-Report) -IssueNumber 7
		$pr.Title | Should -Be 'fix(foo): Sync Foo with WinUI 2.6.5'
		($pr.Body -split "`n")[0] | Should -Be '**GitHub Issue:** closes #7'
	}

	It 'flags an incomplete port in the title and the first lines' {
		$pr = New-SyncPr -Area $Area -TargetTag 'winui3/release/2.6.5' -Report (New-Report) -IssueNumber 7 -Incomplete
		$pr.Title | Should -Be '[port incomplete] fix(foo): Sync Foo with WinUI 2.6.5'
		($pr.Body -split "`n")[0] | Should -Be '**GitHub Issue:** related to #7'
		$pr.Body | Should -Match 'Do not merge'
		$pr.Body | Should -Not -Match 'moves its sync baseline'
	}

	It 'uses related-to when something was skipped' {
		$pr = New-SyncPr -Area $Area -TargetTag 'winui3/release/2.6.5' -Report (New-Report -Skipped 1) -IssueNumber 7
		($pr.Body -split "`n")[0] | Should -Be '**GitHub Issue:** related to #7'
		$pr.Title | Should -Not -Match 'build failing'
	}

	It 'uses related-to and flags the title when the build failed' {
		$pr = New-SyncPr -Area $Area -TargetTag 'winui3/release/2.6.5' -Report (New-Report -BuildPassed $false) -IssueNumber 7
		($pr.Body -split "`n")[0] | Should -Be '**GitHub Issue:** related to #7'
		$pr.Title | Should -Be '[build failing] fix(foo): Sync Foo with WinUI 2.6.5'
	}

	It 'carries the marker and the template sections' {
		$pr = New-SyncPr -Area $Area -TargetTag 'winui3/release/2.6.5' -Report (New-Report) -IssueNumber 7
		$pr.Body | Should -Match ([regex]::Escape('<!-- winui-sync:foo -->'))
		$pr.Body | Should -Match '## PR Type:'
		$pr.Body | Should -Match ([regex]::Escape('- [x] 🪟 WinUI port or alignment'))
		$pr.Body | Should -Match '## What changed\?'
		$pr.Body | Should -Match '## PR Checklist'
	}

	It 'uses the checklist of the PR template, without its comments' {
		$template = Get-Content "$PSScriptRoot/../../../.github/pull_request_template.md" -Raw -Encoding utf8
		$boxes = @([regex]::Matches(($template -split '## PR Checklist')[1], '(?m)^- \[ \] .+$') | ForEach-Object { $_.Value.TrimEnd() })
		$boxes.Count | Should -BeGreaterThan 0

		$pr = New-SyncPr -Area $Area -TargetTag 'winui3/release/2.6.5' -Report (New-Report) -IssueNumber 7
		$checklist = ($pr.Body -split '## PR Checklist')[1]
		foreach ($box in $boxes) {
			$checklist | Should -Match ([regex]::Escape($box))
		}
		$checklist | Should -Not -Match '<!--'
		$checklist | Should -Not -Match 'Screenshots Compare'
	}
}

Describe 'Get-CommitGroups' {
	It 'splits logic, tests, strings, manifest in that order and omits empty groups' {
		$files = @('build/winui-sync/areas/foo.json', 'build/winui-sync/reports/foo.md', 'src/Foo/Strings/en-US/Resources.resw', 'tests/Foo/FooTests.cs', 'src/Foo/Foo.cs', 'src/Other/Dep.cs')
		$g = @(Get-CommitGroups -Area $Area -TargetTag 'winui3/release/2.6.5' -ChangedFiles $files -ManifestRelativePath 'build/winui-sync/areas')

		$g.Message | Should -Be @(
			'fix(foo): Sync Foo with WinUI 2.6.5',
			'test(foo): Sync Foo tests with WinUI 2.6.5',
			'chore(foo): Update Foo strings from WinUI 2.6.5',
			'chore(foo): Bump WinUI sync baseline to 2.6.5')
		$g[0].Files | Should -Be @('src/Foo/Foo.cs', 'src/Other/Dep.cs')
		$g[1].Files | Should -Be @('tests/Foo/FooTests.cs')

		$g[3].Files | Should -Be @('build/winui-sync/areas/foo.json', 'build/winui-sync/reports/foo.md')

		$only = @(Get-CommitGroups -Area $Area -TargetTag 'winui3/release/2.6.5' -ChangedFiles @('build/winui-sync/areas/foo.json') -ManifestRelativePath 'build/winui-sync/areas')
		$only.Count | Should -Be 1
	}
}

Describe 'Invoke-ApplyPatch' {
	It 'returns false and leaves a clean tree when the patch does not apply' {
		$fx = New-PublishFixture
		Add-TestCommit $fx.Work @{ 'src/Foo/Foo.cs' = "completely different`n" } | Out-Null

		Invoke-ApplyPatch -RepoRoot $fx.Work -PatchPath $fx.Patch | Should -BeFalse

		Invoke-TestGit $fx.Work status --porcelain | Should -BeNullOrEmpty
	}

	It 'applies a good patch into the index' {
		$fx = New-PublishFixture
		Invoke-ApplyPatch -RepoRoot $fx.Work -PatchPath $fx.Patch | Should -BeTrue
		@(Invoke-TestGit $fx.Work diff --cached --name-only) | Should -Be @('src/Foo/Foo.cs', 'src/Tests/Foo/FooTests.cs')
	}

	It 'treats an empty patch as success' {
		$fx = New-PublishFixture
		$empty = Join-Path $fx.Root 'empty.patch'
		Set-Content $empty '' -NoNewline
		Invoke-ApplyPatch -RepoRoot $fx.Work -PatchPath $empty | Should -BeTrue
		Invoke-ApplyPatch -RepoRoot $fx.Work -PatchPath (Join-Path $fx.Root 'absent.patch') | Should -BeTrue
	}
}

Describe 'Initialize-SyncBranch' {
	It 'creates a fresh branch from master when there is no open PR' {
		$fx = New-PublishFixture
		Initialize-SyncBranch -RepoRoot $fx.Work -Id foo -MasterSha $fx.Master | Should -Be 'ready'
		Invoke-TestGit $fx.Work rev-parse --abbrev-ref HEAD | Should -Be 'sync/winui/foo'
		Invoke-TestGit $fx.Work rev-parse HEAD | Should -Be $fx.Master
	}

	It 'keeps a maintainer commit on the sync branch after merging master' {
		$fx = New-PublishFixture
		Invoke-TestGit $fx.Work checkout -q -b sync/winui/foo | Out-Null
		$maintainer = Add-TestCommit $fx.Work @{ 'src/Foo/Review.cs' = 'review fix' }
		Invoke-TestGit $fx.Work push -q origin sync/winui/foo | Out-Null
		Invoke-TestGit $fx.Work checkout -q main | Out-Null
		$newMaster = Add-TestCommit $fx.Work @{ 'README.md' = 'moved on' }
		git -C $fx.Work branch -q -D sync/winui/foo | Out-Null

		Initialize-SyncBranch -RepoRoot $fx.Work -Id foo -MasterSha $newMaster -HasOpenPr | Should -Be 'ready'

		Test-Path "$($fx.Work)/src/Foo/Review.cs" | Should -BeTrue
		Test-Path "$($fx.Work)/README.md" | Should -BeTrue
		Invoke-TestGit $fx.Work merge-base --is-ancestor $maintainer HEAD
	}

	It 'reports conflict and leaves no merge in progress' {
		$fx = New-PublishFixture
		Invoke-TestGit $fx.Work checkout -q -b sync/winui/foo | Out-Null
		Add-TestCommit $fx.Work @{ 'src/Foo/Foo.cs' = "branch side`n" } | Out-Null
		Invoke-TestGit $fx.Work push -q origin sync/winui/foo | Out-Null
		Invoke-TestGit $fx.Work checkout -q main | Out-Null
		$newMaster = Add-TestCommit $fx.Work @{ 'src/Foo/Foo.cs' = "master side`n" }

		Initialize-SyncBranch -RepoRoot $fx.Work -Id foo -MasterSha $newMaster -HasOpenPr | Should -Be 'conflict'

		Invoke-TestGit $fx.Work status --porcelain | Should -BeNullOrEmpty
		Test-Path "$($fx.Work)/.git/MERGE_HEAD" | Should -BeFalse
	}
}

Describe 'Publish-SyncArea' {
	It 'pushes grouped commits and opens an issue and a draft PR that closes it' {
		$fx = New-PublishFixture
		Mock-GitHub

		$r = Invoke-Publish $fx

		$r.Outcome | Should -Be 'published'
		$subjects = @(git -C $fx.Origin log --format=%s "$($fx.Master)..refs/heads/sync/winui/foo")
		[array]::Reverse($subjects)
		$subjects | Should -Be @(
			'fix(foo): Sync Foo with WinUI 1.1.0',
			'test(foo): Sync Foo tests with WinUI 1.1.0',
			'chore(foo): Update Foo strings from WinUI 1.1.0',
			'chore(foo): Bump WinUI sync baseline to 1.1.0')
		$manifest = (git -C $fx.Origin show 'refs/heads/sync/winui/foo:build/winui-sync/areas/foo.json') -join "`n"
		(ConvertFrom-SyncAreaJson -Json $manifest).baseline | Should -Be $fx.Target
		(git -C $fx.Origin show 'refs/heads/sync/winui/foo:src/Foo/Strings/en-US/Resources.resw') | Should -Be 'en v2'

		Should -Invoke -ModuleName WinUISync New-GitHubIssue -Times 1 -Exactly -ParameterFilter {
			$Title -eq '[WinUI Sync] Foo → WinUI 1.1.0' -and $Body -match 'microsoft/microsoft-ui-xaml#12086' -and $Body -match '`@alice`'
		}
		Should -Invoke -ModuleName WinUISync New-GitHubPr -Times 1 -Exactly -ParameterFilter {
			$Head -eq 'sync/winui/foo' -and $Base -eq 'main' -and $Body.StartsWith('**GitHub Issue:** closes #7')
		}
		Should -Invoke -ModuleName WinUISync Update-GitHubPr -Times 0 -Exactly
	}

	It 'empty patch with code changed still bumps the baseline and opens issue and PR' {
		$fx = New-PublishFixture
		Mock-GitHub
		Set-Content $fx.Patch '' -NoNewline

		$r = Invoke-Publish $fx @{ StringsChanged = $false }

		$r.Outcome | Should -Be 'published'
		$manifest = (git -C $fx.Origin show 'refs/heads/sync/winui/foo:build/winui-sync/areas/foo.json') -join "`n"
		(ConvertFrom-SyncAreaJson -Json $manifest).baseline | Should -Be $fx.Target
		Should -Invoke -ModuleName WinUISync New-GitHubIssue -Times 1 -Exactly
		Should -Invoke -ModuleName WinUISync New-GitHubPr -Times 1 -Exactly
	}

	It 'does not push or touch GitHub when the patch fails to apply' {
		$fx = New-PublishFixture
		Mock-GitHub
		Set-Content $fx.Patch "diff --git a/src/Foo/Foo.cs b/src/Foo/Foo.cs`n--- a/src/Foo/Foo.cs`n+++ b/src/Foo/Foo.cs`n@@ -1,1 +1,1 @@`n-not there`n+x`n"

		$r = Invoke-Publish $fx

		$r.Outcome | Should -Match '^skipped'
		Get-OriginBranchSha $fx | Should -BeNullOrEmpty
		Should -Invoke -ModuleName WinUISync New-GitHubIssue -Times 0 -Exactly
		Should -Invoke -ModuleName WinUISync New-GitHubPr -Times 0 -Exactly
	}

	It 'does not publish when the port job produced nothing for a code change' {
		$fx = New-PublishFixture
		Mock-GitHub

		$r = Invoke-Publish $fx @{ PortStatus = 'missing' }

		$r.Outcome | Should -Match '^skipped'
		Get-OriginBranchSha $fx | Should -BeNullOrEmpty
	}

	It 'updates the existing issue and PR and keeps maintainer commits' {
		$fx = New-PublishFixture
		Invoke-TestGit $fx.Work checkout -q -b sync/winui/foo | Out-Null
		$maintainer = Add-TestCommit $fx.Work @{ 'src/Foo/Review.cs' = 'review fix' }
		Invoke-TestGit $fx.Work push -q origin sync/winui/foo | Out-Null
		Invoke-TestGit $fx.Work checkout -q main | Out-Null
		git -C $fx.Work branch -q -D sync/winui/foo | Out-Null
		Mock-GitHub -ExistingIssue 7

		$r = Invoke-Publish $fx @{ PrNumber = 42 }

		$r.Outcome | Should -Be 'published'
		git -C $fx.Origin merge-base --is-ancestor $maintainer refs/heads/sync/winui/foo
		$LASTEXITCODE | Should -Be 0
		Should -Invoke -ModuleName WinUISync Update-GitHubIssue -Times 1 -Exactly -ParameterFilter { $Number -eq 7 }
		Should -Invoke -ModuleName WinUISync Update-GitHubPr -Times 1 -Exactly -ParameterFilter { $Number -eq 42 }
		Should -Invoke -ModuleName WinUISync New-GitHubIssue -Times 0 -Exactly
		Should -Invoke -ModuleName WinUISync New-GitHubPr -Times 0 -Exactly
	}

	It 'replaces a stale branch left by a closed PR' {
		$fx = New-PublishFixture
		Invoke-TestGit $fx.Work checkout -q -b sync/winui/foo | Out-Null
		$stale = Add-TestCommit $fx.Work @{ 'src/Foo/Stale.cs' = 'rejected work' }
		Invoke-TestGit $fx.Work push -q origin sync/winui/foo | Out-Null
		Invoke-TestGit $fx.Work checkout -q main | Out-Null
		git -C $fx.Work branch -q -D sync/winui/foo | Out-Null
		Mock-GitHub

		$r = Invoke-Publish $fx

		$r.Outcome | Should -Be 'published'
		git -C $fx.Origin merge-base --is-ancestor $stale refs/heads/sync/winui/foo
		$LASTEXITCODE | Should -Be 1
	}

	It 'comments on the open PR and pushes nothing on a merge conflict' {
		$fx = New-PublishFixture
		Invoke-TestGit $fx.Work checkout -q -b sync/winui/foo | Out-Null
		$branchSha = Add-TestCommit $fx.Work @{ 'src/Foo/Foo.cs' = "branch side`n" }
		Invoke-TestGit $fx.Work push -q origin sync/winui/foo | Out-Null
		Invoke-TestGit $fx.Work checkout -q main | Out-Null
		$newMaster = Add-TestCommit $fx.Work @{ 'src/Foo/Foo.cs' = "master side`n" }
		Mock-GitHub -ExistingIssue 7

		$r = Invoke-Publish $fx @{ PrNumber = 42; MasterSha = $newMaster }

		$r.Outcome | Should -Match '^skipped'
		Get-OriginBranchSha $fx | Should -Be $branchSha
		Should -Invoke -ModuleName WinUISync Add-GitHubPrComment -Times 1 -Exactly -ParameterFilter { $Number -eq 42 }
		Should -Invoke -ModuleName WinUISync Update-GitHubPr -Times 0 -Exactly
	}

	It 'dry run commits locally but pushes nothing and calls no GitHub API' {
		$fx = New-PublishFixture
		Mock-GitHub

		$r = Invoke-Publish $fx @{ DryRun = $true }

		$r.Outcome | Should -Be 'dry-run'
		$r.PrTitle | Should -Be 'fix(foo): Sync Foo with WinUI 1.1.0'
		Get-OriginBranchSha $fx | Should -BeNullOrEmpty
		@(Invoke-TestGit $fx.Work log --format=%s "$($fx.Master)..HEAD").Count | Should -Be 4
		Should -Invoke -ModuleName WinUISync Find-SyncIssue -Times 0 -Exactly
		Should -Invoke -ModuleName WinUISync New-GitHubIssue -Times 0 -Exactly
	}

	It 'mirror-only change copies the file, without an agent, and names the Uno files to check' {
		$root = Join-Path $TestDrive "pub-mirror-$([guid]::NewGuid().ToString('N'))"
		$up = New-TestUpstream -Path "$root/up"
		$base = Add-TestCommit $up @{ 'dxaml/themes/generic.xaml' = "<!-- Copyright -->`n<Root>v1</Root>`n" } -Tag 'winui3/release/1.0.0'
		$target = Add-TestCommit $up @{ 'dxaml/themes/generic.xaml' = "<!-- Copyright -->`n<Root>v2</Root>`n" } -Tag 'winui3/release/1.1.0'
		$seed = New-TestRepo -Path "$root/seed"
		$area = New-TestArea -Id 'foo' -Baseline $base -Extra @{
			title    = 'Foo'
			upstream = [ordered]@{ sources = @() }
			uno      = [ordered]@{ sources = @('src/Overlay.xaml') }
			mirror   = @([ordered]@{ upstream = 'dxaml/themes/generic.xaml'; uno = 'src/Generic.xaml' })
		}
		$master = Add-TestCommit $seed @{
			'build/winui-sync/areas/foo.json' = (ConvertTo-TestAreaJson $area)
			'src/Generic.xaml'            = "<!-- Copyright -->`n<!-- MUX Reference dxaml\themes\generic.xaml -->`n<Root>v1</Root>`n"
			'src/Overlay.xaml'            = "<Overlay />`n"
		}
		git init -q --bare -b main "$root/origin.git" | Out-Null
		Invoke-TestGit $seed push -q "$root/origin.git" main | Out-Null
		# Cloning without autocrlf keeps the checkout LF, so files publish does not touch stay unchanged.
		git clone -q -c core.autocrlf=false "$root/origin.git" "$root/work" 2>&1 | Out-Null
		$work = (Resolve-Path "$root/work").Path
		foreach ($kv in @('user.email', 'test@example.invalid'), @('user.name', 'Test'), @('commit.gpgsign', 'false')) {
			Invoke-TestGit $work config $kv[0] $kv[1] | Out-Null
		}
		Mock-GitHub

		$r = Publish-SyncArea -RepoRoot $work -ManifestPath "$work/build/winui-sync/areas" -Id 'foo' -TargetTag 'winui3/release/1.1.0' -TargetSha $target `
			-MasterSha $master -UpstreamRepo $up -CodeChanged $false -StringsChanged $false -PortStatus 'missing' -BaseBranch 'main' -DryRun $true

		$r.Outcome | Should -Be 'dry-run'
		@(Invoke-TestGit $work log --format=%s "$master..HEAD") | Should -Be @('chore(foo): Bump WinUI sync baseline to 1.1.0', 'chore(foo): Copy Foo from WinUI 1.1.0')
		[System.IO.File]::ReadAllText("$work/src/Generic.xaml") | Should -Be "<!-- Copyright -->`n<!-- MUX Reference dxaml\themes\generic.xaml -->`n<Root>v2</Root>`n"
		(Get-SyncArea -ManifestPath "$work/build/winui-sync/areas" -Id 'foo').baseline | Should -Be $target
		$r.PrBody | Should -Match ([regex]::Escape('src/Generic.xaml'))
		$r.PrBody | Should -Match ([regex]::Escape('src/Overlay.xaml'))
	}

	It 'strings-only change publishes without a patch or report' {
		$fx = New-PublishFixture
		Mock-GitHub

		$r = Invoke-Publish $fx @{ CodeChanged = $false; PatchPath = (Join-Path $fx.Root 'none.patch'); ReportPath = (Join-Path $fx.Root 'none.md'); PortStatus = 'missing' }

		$r.Outcome | Should -Be 'published'
		Should -Invoke -ModuleName WinUISync New-GitHubPr -Times 1 -Exactly -ParameterFilter { $Body.StartsWith('**GitHub Issue:** closes #7') }
	}

	It 'keeps the skipped items of an earlier run when a later run on the same PR skips nothing' {
		$fx = New-PublishFixture
		Mock-GitHub
		[System.IO.File]::WriteAllText($fx.Report, "build: passed`nskipped: 1`n---`n## Skipped`n- big dependency from the first run`n")
		(Invoke-Publish $fx @{ StringsChanged = $false }).Outcome | Should -Be 'published'

		# Second run a week later: a newer upstream tag, same open PR, nothing skipped this time.
		$target2 = Add-TestCommit $fx.Upstream @{ 'controls/dev/Foo/Foo.cpp' = 'v3' } -Tag 'winui3/release/1.2.0'
		Invoke-TestGit $fx.Work fetch -q origin | Out-Null
		Invoke-TestGit $fx.Work checkout -q --detach $fx.Master | Out-Null
		[System.IO.File]::WriteAllText($fx.Report, "build: passed`nskipped: 0`n---`n## Ported`n- second run change`n")
		$empty = Join-Path $fx.Root 'empty.patch'; Set-Content $empty '' -NoNewline
		Mock-GitHub -ExistingIssue 7

		$r = Invoke-Publish $fx @{ StringsChanged = $false; PrNumber = 99; TargetTag = 'winui3/release/1.2.0'; TargetSha = $target2; PatchPath = $empty }

		$r.Outcome | Should -Be 'published'
		Should -Invoke -ModuleName WinUISync Update-GitHubPr -Times 1 -Exactly -ParameterFilter {
			$Body.StartsWith('**GitHub Issue:** related to #7') -and $Body -match 'big dependency from the first run' -and $Body -match 'second run change'
		}
		Should -Invoke -ModuleName WinUISync Update-GitHubIssue -Times 1 -Exactly -ParameterFilter {
			$Title -eq '[WinUI Sync] Foo → WinUI 1.2.0' -and $Body -match 'big dependency from the first run'
		}
	}

	It 'starts the report afresh on a new branch even if an old report file is on the default branch' {
		$fx = New-PublishFixture
		Mock-GitHub
		$master2 = Add-TestCommit $fx.Work @{ 'build/winui-sync/reports/foo.md' = "<!-- winui-sync-run target=winui3/release/0.9.0 build=passed skipped=3 -->`nold merged report`n" }

		$r = Invoke-Publish $fx @{ MasterSha = $master2 }

		$r.Outcome | Should -Be 'published'
		Should -Invoke -ModuleName WinUISync New-GitHubPr -Times 1 -Exactly -ParameterFilter {
			$Body.StartsWith('**GitHub Issue:** closes #7') -and $Body -notmatch 'old merged report'
		}
	}

	It 'does not publish when the agent failed without changing anything' {
		$fx = New-PublishFixture
		Mock-GitHub
		$empty = Join-Path $fx.Root 'empty.patch'; [System.IO.File]::WriteAllText($empty, '')

		$r = Invoke-Publish $fx @{ PortStatus = 'agent failure'; PatchPath = $empty }

		$r.Outcome | Should -Match '^skipped'
		Get-OriginBranchSha $fx | Should -BeNullOrEmpty
	}

	It 'does not publish the leftovers of a cancelled agent' {
		$fx = New-PublishFixture
		Mock-GitHub

		$r = Invoke-Publish $fx @{ PortStatus = 'agent cancelled' }

		$r.Outcome | Should -Match '^skipped'
		Get-OriginBranchSha $fx | Should -BeNullOrEmpty
	}

	It 'publishes the partial work of a failed agent as an incomplete draft and keeps the baseline' {
		$fx = New-PublishFixture
		Mock-GitHub

		$r = Invoke-Publish $fx @{ PortStatus = 'agent failure'; ReportPath = (Join-Path $fx.Root 'none.md') }

		$r.Outcome | Should -Be 'published incomplete'
		(git -C $fx.Origin show 'refs/heads/sync/winui/foo:src/Foo/Foo.cs') -join "`n" | Should -Match 'v2'
		$manifest = (git -C $fx.Origin show 'refs/heads/sync/winui/foo:build/winui-sync/areas/foo.json') -join "`n"
		(ConvertFrom-SyncAreaJson -Json $manifest).baseline | Should -Be $fx.Base
		Should -Invoke -ModuleName WinUISync New-GitHubPr -Times 1 -Exactly -ParameterFilter {
			$Title.StartsWith('[port incomplete] ') -and $Body.StartsWith('**GitHub Issue:** related to #7') -and $Body -match 'did not finish' -and $Body -match 'Do not merge'
		}
		Should -Invoke -ModuleName WinUISync New-GitHubIssue -Times 1 -Exactly -ParameterFilter { $Body -match 'did not finish' }
	}

	It 'finishes an incomplete port on a later run' {
		$fx = New-PublishFixture
		Mock-GitHub
		Invoke-Publish $fx @{ PortStatus = 'agent failure'; ReportPath = (Join-Path $fx.Root 'none.md') } | Out-Null
		$empty = Join-Path $fx.Root 'empty.patch'; [System.IO.File]::WriteAllText($empty, '')

		$r = Invoke-Publish $fx @{ PrNumber = 99; PatchPath = $empty }

		$r.Outcome | Should -Be 'published'
		$manifest = (git -C $fx.Origin show 'refs/heads/sync/winui/foo:build/winui-sync/areas/foo.json') -join "`n"
		(ConvertFrom-SyncAreaJson -Json $manifest).baseline | Should -Be $fx.Target
		Should -Invoke -ModuleName WinUISync Update-GitHubPr -Times 1 -Exactly -ParameterFilter {
			$Title -eq 'fix(foo): Sync Foo with WinUI 1.1.0' -and $Body.StartsWith('**GitHub Issue:** closes #7')
		}
	}

	It 'does not publish a code change whose report is missing or malformed' {
		$fx = New-PublishFixture
		Mock-GitHub
		Set-Content $fx.Report 'I ported everything.'

		$r = Invoke-Publish $fx

		$r.Outcome | Should -Match '^skipped'
		Get-OriginBranchSha $fx | Should -BeNullOrEmpty
		Should -Invoke -ModuleName WinUISync New-GitHubPr -Times 0 -Exactly
	}

	It 'does not publish a port that changed nothing and did not build' {
		$fx = New-PublishFixture
		Mock-GitHub
		$empty = Join-Path $fx.Root 'empty.patch'; [System.IO.File]::WriteAllText($empty, '')
		[System.IO.File]::WriteAllText($fx.Report, "build: failed`nskipped: 0`n---`n## Ported`nNone. The upstream diff could not be read.`n")

		$r = Invoke-Publish $fx @{ PatchPath = $empty }

		$r.Outcome | Should -Match '^skipped'
		Get-OriginBranchSha $fx | Should -BeNullOrEmpty
		Should -Invoke -ModuleName WinUISync New-GitHubPr -Times 0 -Exactly
		Should -Invoke -ModuleName WinUISync New-GitHubIssue -Times 0 -Exactly
	}

	It 'refuses a patch that touches files a port may not change' {
		$fx = New-PublishFixture
		Mock-GitHub
		[System.IO.File]::WriteAllText("$($fx.Work)/build/winui-sync/areas/foo.json", '{}')
		New-Item -ItemType Directory -Force "$($fx.Work)/.github/workflows" | Out-Null
		Set-Content "$($fx.Work)/.github/workflows/evil.yml" 'on: push'
		Invoke-TestGit $fx.Work add -A | Out-Null
		Invoke-TestGit $fx.Work diff --cached --binary "--output=$($fx.Patch)" HEAD | Out-Null
		Invoke-TestGit $fx.Work reset -q --hard HEAD | Out-Null

		$r = Invoke-Publish $fx

		$r.Outcome | Should -Match '^skipped'
		$r.Outcome | Should -Match ([regex]::Escape('.github/workflows/evil.yml'))
		Get-OriginBranchSha $fx | Should -BeNullOrEmpty
		Invoke-TestGit $fx.Work status --porcelain | Should -BeNullOrEmpty
	}
}

Describe 'Test-SyncPatchPaths' {
	It 'allows product and test code under src and nothing else' {
		$bad = Test-SyncPatchPaths -Files @(
			'src/Uno.UI/UI/Xaml/Controls/Foo/Foo.cs',
			'src/Uno.UI.RuntimeTests/Tests/FooTests.cs',
			'src/Uno.UI/UI/Xaml/Controls/Foo/Strings/en-US/Resources.resw',
			'build/winui-sync/areas/foo.json',
			'.github/workflows/x.yml',
			'.claude/rules/code-style.md',
			'AGENTS.md',
			'global.json')
		$bad | Should -Be @(
			'src/Uno.UI/UI/Xaml/Controls/Foo/Strings/en-US/Resources.resw',
			'build/winui-sync/areas/foo.json',
			'.github/workflows/x.yml',
			'.claude/rules/code-style.md',
			'AGENTS.md',
			'global.json')
	}

	It 'refuses files that can run code during a build, wherever they are' {
		$buildFiles = @(
			'src/Uno.UI/Uno.UI.csproj',
			'src/Directory.Build.props',
			'src/Directory.Packages.props',
			'src/Uno.UI/Directory.Build.targets',
			'src/Uno.UI/Directory.Build.rsp',
			'src/Uno.UI/build/Evil.TARGETS',
			'src/Uno.UI/Shared.projitems',
			'src/Uno.UI/Shared.shproj',
			'src/Uno.UI/Extra.proj',
			'src/Uno.UI/Extra.tasks',
			'src/Uno.UI-Skia-only.slnf',
			'src/Uno.UI.sln',
			'src/Uno.UI.slnx',
			'src/global.json',
			'src/NuGet.Config',
			'src/Uno.UI/.editorconfig',
			'src/.globalconfig')
		Test-SyncPatchPaths -Files (@('src/Uno.UI/UI/Xaml/Controls/Foo/Foo.props.cs', 'src/Uno.UI/UI/Xaml/Controls/Foo/Foo.xaml') + $buildFiles) | Should -Be $buildFiles
	}
}

Describe 'Get-PortStatus' {
	It 'is ok only when the agent succeeded without a conflict' {
		$dir = Join-Path $TestDrive "art-$([guid]::NewGuid())"; New-Item -ItemType Directory $dir | Out-Null
		Set-Content "$dir/status.json" '{"conflict":"false","agentOutcome":"success"}'
		Get-PortStatus -ArtifactDir $dir -CodeChanged $true | Should -Be 'ok'
		Set-Content "$dir/status.json" '{"conflict":"false","agentOutcome":"failure"}'
		Get-PortStatus -ArtifactDir $dir -CodeChanged $true | Should -Be 'agent failure'
		Set-Content "$dir/status.json" '{"conflict":"false","agentOutcome":"cancelled"}'
		Get-PortStatus -ArtifactDir $dir -CodeChanged $true | Should -Be 'agent cancelled'
		Set-Content "$dir/status.json" '{"conflict":"true","agentOutcome":"skipped"}'
		Get-PortStatus -ArtifactDir $dir -CodeChanged $true | Should -Be 'conflict'
	}

	It 'does not need an agent run for a strings-only area' {
		$dir = Join-Path $TestDrive "art-$([guid]::NewGuid())"; New-Item -ItemType Directory $dir | Out-Null
		Set-Content "$dir/status.json" '{"conflict":"false","agentOutcome":"skipped"}'
		Get-PortStatus -ArtifactDir $dir -CodeChanged $false | Should -Be 'ok'
	}

	It 'is missing without an artifact' {
		Get-PortStatus -ArtifactDir (Join-Path $TestDrive 'no-such-dir') -CodeChanged $true | Should -Be 'missing'
	}
}
