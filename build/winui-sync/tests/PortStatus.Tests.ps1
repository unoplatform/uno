BeforeAll {
	Import-Module "$PSScriptRoot/../WinUISync.psm1" -Force
	. "$PSScriptRoot/TestRepos.ps1"

	function New-SourceFile {
		param([string]$Path, [string[]]$Header)
		New-Item -ItemType Directory -Force -Path (Split-Path $Path) | Out-Null
		[System.IO.File]::WriteAllText($Path, (@('// Copyright') + $Header + @('', 'class Foo { }') -join "`r`n"), [System.Text.UTF8Encoding]::new($true))
		$Path
	}
}

Describe 'Read-PortStatusHeader' {
	BeforeEach { $script:file = Join-Path $TestDrive "$([guid]::NewGuid()).cs" }

	It 'reads a status with every kind of member' {
		New-SourceFile $file @(
			'// MUX Reference Foo_Partial.cpp'
			'// Port status: 74% complete (155 members: 98 exact, 15 adapted, 6 partial, 36 missing)'
			'// Uno differences:'
			'// - OnLoaded: hooked on Loaded.'
			'// - [partial] Popup layout: no carousel support.'
			'// - [missing] Carousel panel (36 members).') | Out-Null

		$r = Read-PortStatusHeader $file

		$r.Errors | Should -BeNullOrEmpty
		$r.Kind | Should -Be 'assessed'
		@($r.Percent, $r.Total, $r.Exact, $r.Adapted, $r.Partial, $r.Missing) | Should -Be @(74, 155, 98, 15, 6, 36)
	}

	It 'accepts an exact port without a differences list' {
		New-SourceFile $file @('// MUX Reference Foo.cpp', '// Port status: 100% complete (1 member: 1 exact)') | Out-Null
		(Read-PortStatusHeader $file).Errors | Should -BeNullOrEmpty
	}

	It 'accepts a file that only declares the type' {
		New-SourceFile $file @('// MUX Reference Foo.idl', '// Port status: declaration only') | Out-Null
		$r = Read-PortStatusHeader $file
		$r.Kind | Should -Be 'declaration'
		$r.Errors | Should -BeNullOrEmpty
	}

	It 'tells a file that was not assessed from one that is not a port' {
		New-SourceFile $file @('// MUX Reference Foo.cpp') | Out-Null
		(Read-PortStatusHeader $file).Kind | Should -Be 'not assessed'
		New-SourceFile $file @('// Uno only') | Out-Null
		(Read-PortStatusHeader $file).Kind | Should -Be 'none'
	}

	It 'finds a header below a banner and usings, but not a citation inside the code' {
		New-SourceFile $file (@('using System;') * 30 + @('// MUX Reference Foo.cpp', '// Port status: 100% complete (1 member: 1 exact)')) | Out-Null
		$r = Read-PortStatusHeader $file
		$r.Kind | Should -Be 'assessed'
		$r.Errors | Should -BeNullOrEmpty
		New-SourceFile $file (@('using System;') * 20 + @("`t`t// MUX Reference: Foo.cpp Bar.")) | Out-Null
		(Read-PortStatusHeader $file).Kind | Should -Be 'none'
	}

	It 'rejects <Because>' -ForEach @(
		@{ Because = 'a percentage that does not follow from the counts'; Expected = '*99%*98%*'; Header = @('// MUX Reference Foo.cpp', '// Port status: 99% complete (51 members: 50 exact, 1 missing)', '// Uno differences:', '// - [missing] Bar.') }
		@{ Because = 'counts that do not add up'; Expected = '*add up to 9*'; Header = @('// MUX Reference Foo.cpp', '// Port status: 100% complete (10 members: 9 exact)') }
		@{ Because = 'adapted members nobody explains'; Expected = '*Uno differences*'; Header = @('// MUX Reference Foo.cpp', '// Port status: 100% complete (2 members: 1 exact, 1 adapted)') }
		@{ Because = 'missing members without a missing line'; Expected = '*[[]missing]*'; Header = @('// MUX Reference Foo.cpp', '// Port status: 50% complete (2 members: 1 exact, 1 missing)', '// Uno differences:', '// - Bar: other.') }
		@{ Because = 'free text'; Expected = '*cannot be read*'; Header = @('// MUX Reference Foo.cpp', '// Port status: mostly done') }
		@{ Because = 'a status without a reference'; Expected = '*MUX Reference*'; Header = @('// Port status: 100% complete (1 member: 1 exact)') }
		@{ Because = 'two statuses'; Expected = '*more than one*'; Header = @('// MUX Reference Foo.cpp', '// Port status: declaration only', '// Port status: declaration only') }
	) {
		New-SourceFile $file $Header | Out-Null
		(Read-PortStatusHeader $file).Errors -join "`n" | Should -BeLike $Expected
	}
}

Describe 'Get-AreaPortStatus' {
	BeforeEach {
		$script:uno = Join-Path $TestDrive "uno-$([guid]::NewGuid())"
		$script:area = [pscustomobject]@{
			id     = 'foo'
			uno    = [pscustomobject]@{ sources = @('src/Foo', 'src/Foo/Foo.mux.cs'); tests = @('src/Tests') }
			mirror = @([pscustomobject]@{ upstream = 'controls/Foo.xaml'; uno = 'src/Theme/Foo.xaml' })
		}
		New-SourceFile "$uno/src/Foo/Foo.mux.cs" @('// MUX Reference Foo.cpp', '// Port status: 75% complete (4 members: 3 exact, 1 missing)', '// Uno differences:', '// - [missing] Bar.') | Out-Null
		New-SourceFile "$uno/src/Foo/Foo.h.mux.cs" @('// MUX Reference Foo.h', '// Port status: 100% complete (6 members: 6 exact)') | Out-Null
		New-SourceFile "$uno/src/Foo/Foo.Properties.cs" @('// MUX Reference Foo.properties.cpp') | Out-Null
		New-SourceFile "$uno/src/Foo/Foo.uno.cs" @() | Out-Null
		New-SourceFile "$uno/src/Tests/FooTests.cs" @('// MUX Reference FooTests.cs') | Out-Null
	}

	It 'adds up the ported sources, each file once' {
		$r = Get-AreaPortStatus -Area $area -UnoRoot $uno
		@($r.Files, $r.Assessed, $r.Total, $r.Percent) | Should -Be @(3, 2, 10, 90)
		$r.Errors | Should -BeNullOrEmpty
	}

	It 'wants a mirrored file''s header to say so, but not a header where there is none' {
		New-SourceFile "$uno/src/Theme/Foo.xaml" @('<Root />') | Out-Null
		(Get-AreaPortStatus -Area $area -UnoRoot $uno).Errors | Should -BeNullOrEmpty
		New-SourceFile "$uno/src/Theme/Foo.xaml" @('<!-- MUX Reference controls\Foo.xaml -->') | Out-Null
		(Get-AreaPortStatus -Area $area -UnoRoot $uno).Errors | Should -BeLike '*src/Theme/Foo.xaml*1:1 mirror copy*'
		New-SourceFile "$uno/src/Theme/Foo.xaml" @('<!-- MUX Reference controls\Foo.xaml, 1:1 mirror copy -->') | Out-Null
		(Get-AreaPortStatus -Area $area -UnoRoot $uno).Errors | Should -BeNullOrEmpty
	}

	It 'rejects a mirror marker on a file the sync does not mirror' {
		New-SourceFile "$uno/src/Foo/Foo.xaml" @('<!-- MUX Reference controls\Foo.xaml, 1:1 mirror copy -->') | Out-Null
		(Get-AreaPortStatus -Area $area -UnoRoot $uno).Errors | Should -BeLike '*src/Foo/Foo.xaml*not listed*'
	}
}

Describe 'the mirror marker' {
	It 'survives a mirror sync and the removal of versions' {
		$up = New-TestUpstream -Path (Join-Path $TestDrive 'marker-up')
		$sha = Add-TestCommit $up @{ 'controls/Foo.xaml' = "<!-- Copyright -->`n<Root>v2</Root>`n" }
		$path = Join-Path $TestDrive 'marker-uno/src/Foo.xaml'
		New-Item -ItemType Directory -Force -Path (Split-Path $path) | Out-Null
		[System.IO.File]::WriteAllText($path, "<!-- Copyright -->`n<!-- MUX Reference controls\Foo.xaml, tag winui3/release/2.7.2, 1:1 mirror copy -->`n<Root>v1</Root>`n")

		Sync-AreaMirror -UpstreamRepo $up -Ref $sha -UnoRoot (Join-Path $TestDrive 'marker-uno') -Mirror @([pscustomobject]@{ upstream = 'controls/Foo.xaml'; uno = 'src/Foo.xaml' }) | Out-Null
		Remove-MuxReferenceVersion -Paths $path | Out-Null

		[System.IO.File]::ReadAllText($path) | Should -Be "<!-- Copyright -->`n<!-- MUX Reference controls\Foo.xaml, 1:1 mirror copy -->`n<Root>v2</Root>`n"
	}
}

Describe 'check-port-status.ps1' {
	# Uses its own files, not the repository's: these tests gate the sync, a broken header must not.
	It 'prints the table, and fails only when a header is wrong' {
		$uno = Join-Path $TestDrive 'script-uno'
		$manifest = Write-TestManifest (Join-Path $TestDrive 'script-areas') @((New-TestArea -Id 'foo'))
		$run = { & pwsh -NoProfile -File "$PSScriptRoot/../check-port-status.ps1" -UnoRoot $uno -ManifestPath $manifest -Detailed }

		New-SourceFile "$uno/src/foo/Foo.cs" @('// MUX Reference Foo.cpp', '// Port status: 100% complete (3 members: 3 exact)') | Out-Null
		$output = (& $run) -join "`n"
		$LASTEXITCODE | Should -Be 0
		$output | Should -BeLike '*| foo | 1 of 1 | 100% | 3 | 0 | 0 | 0 |*src/foo/Foo.cs | assessed |*'

		New-SourceFile "$uno/src/foo/Foo.cs" @('// MUX Reference Foo.cpp', '// Port status: 100% complete (4 members: 3 exact)') | Out-Null
		$output = (& $run) -join "`n"
		$LASTEXITCODE | Should -Be 1
		$output | Should -BeLike '*src/foo/Foo.cs*add up to 3*'
	}
}
