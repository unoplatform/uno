Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'

$script:UpstreamSlug = 'microsoft/microsoft-ui-xaml'
$script:StableTagPattern = '^winui3/release/(\d+\.\d+\.\d+)$'

#region git

# Runs git and returns stdout lines. Throws on a non-zero exit code unless it is listed in -AllowExitCodes.
function Invoke-Git {
	param(
		[Parameter(Mandatory, Position = 0)][string]$Repo,
		[Parameter(Mandatory, Position = 1)][string[]]$GitArgs,
		[int[]]$AllowExitCodes = @())
	$all = & git -C $Repo @GitArgs 2>&1
	$code = $LASTEXITCODE
	$script:LastGitExitCode = $code
	if ($code -ne 0 -and $AllowExitCodes -notcontains $code) {
		throw "git $($GitArgs -join ' ') failed ($code): $($all -join "`n")"
	}
	$all | Where-Object { $_ -isnot [System.Management.Automation.ErrorRecord] } | ForEach-Object { "$_" }
}

function Get-LastGitExitCode { $script:LastGitExitCode }

#endregion

#region tags and manifest

function Get-LatestStableTag {
	param([Parameter(Mandatory)][string]$UpstreamRepo)
	$stable = @(Invoke-Git $UpstreamRepo @('tag', '-l', 'winui3/release/*') |
			Where-Object { $_ -match $script:StableTagPattern } |
			ForEach-Object { [pscustomobject]@{ Tag = $_; Version = [version]($_ -replace $script:StableTagPattern, '$1') } } |
			Sort-Object Version)
	if ($stable.Count -eq 0) { throw "no stable winui3/release/X.Y.Z tag found in $UpstreamRepo" }
	$latest = $stable[-1]
	[pscustomobject]@{
		Tag     = $latest.Tag
		Version = $latest.Version.ToString()
		Sha     = (Invoke-Git $UpstreamRepo @('rev-list', '-n1', $latest.Tag))
	}
}

function Get-OptionalProperty {
	param($Object, [string]$Name)
	if ($null -ne $Object -and $Object.PSObject.Properties[$Name]) { $Object.$Name } else { $null }
}

# An area's mirror pairs; empty (never a single $null) when it has none.
function Get-AreaMirror {
	param($Area)
	@(@(Get-OptionalProperty $Area 'mirror') | Where-Object { $null -ne $_ })
}

function ConvertTo-SyncArea {
	param($Raw)
	$id = Get-OptionalProperty $Raw 'id'
	if (-not $id) { throw 'manifest entry is missing id' }
	$baseline = Get-OptionalProperty $Raw 'baseline'
	if ("$baseline" -notmatch '^[0-9a-f]{40}$') { throw "area '$id': baseline must be a full 40-character commit SHA" }
	$upstream = Get-OptionalProperty $Raw 'upstream'
	$uno = Get-OptionalProperty $Raw 'uno'
	# Files Uno keeps as verbatim copies: the sync replaces them with upstream's, without an agent.
	$mirror = @(@(Get-OptionalProperty $Raw 'mirror') | Where-Object { $null -ne $_ } | ForEach-Object {
			$from = Get-OptionalProperty $_ 'upstream'
			$to = Get-OptionalProperty $_ 'uno'
			if (-not $from -or -not $to) { throw "area '$id': each mirror entry needs an upstream and a uno path" }
			[pscustomobject][ordered]@{ upstream = [string]$from; uno = [string]$to }
		})
	$sides = [ordered]@{}
	foreach ($side in @(@{ Name = 'upstream'; Value = $upstream }, @{ Name = 'uno'; Value = $uno })) {
		$sources = @(Get-OptionalProperty $side.Value 'sources' | Where-Object { $_ })
		if ($sources.Count -eq 0 -and -not ($side.Name -eq 'upstream' -and $mirror.Count -gt 0)) { throw "area '$id': $($side.Name).sources must list at least one path" }
		$sides[$side.Name] = [pscustomobject][ordered]@{
			sources = $sources
			tests   = @(Get-OptionalProperty $side.Value 'tests' | Where-Object { $_ })
			strings = (Get-OptionalProperty $side.Value 'strings')
		}
	}
	$title = Get-OptionalProperty $Raw 'title'
	[pscustomobject][ordered]@{
		id       = [string]$id
		title    = if ($title) { [string]$title } else { [string]$id }
		baseline = [string]$baseline
		model    = (Get-OptionalProperty $Raw 'model')
		upstream = $sides['upstream']
		uno      = $sides['uno']
		mirror   = $mirror
	}
}

# The manifest is a folder holding one <id>.json per area, so PRs for different areas never edit the same file.
function Get-SyncAreaFile {
	param([Parameter(Mandatory, Position = 0)][string]$ManifestPath, [Parameter(Mandatory, Position = 1)][string]$Id)
	Join-Path $ManifestPath "$Id.json"
}

function ConvertFrom-SyncAreaJson {
	param([Parameter(Mandatory)][string]$Json)
	ConvertTo-SyncArea ($Json | ConvertFrom-Json)
}

function Get-SyncAreas {
	param([Parameter(Mandatory, Position = 0)][string]$ManifestPath)
	if (-not (Test-Path -LiteralPath $ManifestPath -PathType Container)) { throw "manifest folder not found: $ManifestPath" }
	$areas = @(foreach ($file in Get-ChildItem -LiteralPath $ManifestPath -Filter '*.json' -File | Sort-Object Name) {
			$area = try { ConvertFrom-SyncAreaJson -Json (Get-Content -Raw -LiteralPath $file.FullName) }
			catch { throw "$($file.Name): $($_.Exception.Message)" }
			if ($area.id -ne $file.BaseName) { throw "$($file.Name): area id '$($area.id)' does not match the file name" }
			$area
		})
	$dupes = @($areas | Group-Object id | Where-Object Count -GT 1)
	if ($dupes.Count -gt 0) { throw "duplicate area id: $($dupes.Name -join ', ')" }
	$areas
}

# One area, or $null when the manifest has no file for it.
function Get-SyncArea {
	param([Parameter(Mandatory)][string]$ManifestPath, [Parameter(Mandatory)][string]$Id)
	$file = Get-SyncAreaFile $ManifestPath $Id
	if (-not (Test-Path -LiteralPath $file -PathType Leaf)) { return $null }
	ConvertFrom-SyncAreaJson -Json (Get-Content -Raw -LiteralPath $file)
}

# The single-file manifest used before the folder. Sync branches opened before the split still carry it.
function Get-SyncAreasFromJson {
	param([Parameter(Mandatory)][string]$Json)
	$doc = $Json | ConvertFrom-Json
	$areas = @(@(Get-OptionalProperty $doc 'areas') | Where-Object { $null -ne $_ } | ForEach-Object { ConvertTo-SyncArea $_ })
	$dupes = @($areas | Group-Object id | Where-Object Count -GT 1)
	if ($dupes.Count -gt 0) { throw "duplicate area id: $($dupes.Name -join ', ')" }
	$areas
}

# An area's entry as committed at <Ref>, or $null. Falls back to the single-file manifest next to the folder.
function Get-SyncAreaAtRef {
	param([Parameter(Mandatory)][string]$Repo, [Parameter(Mandatory)][string]$Ref, [Parameter(Mandatory)][string]$ManifestRelativePath, [Parameter(Mandatory)][string]$Id)
	$json = (Invoke-Git $Repo @('show', "${Ref}:$ManifestRelativePath/$Id.json") -AllowExitCodes 128) -join "`n"
	if ((Get-LastGitExitCode) -eq 0 -and $json) { return ConvertFrom-SyncAreaJson -Json $json }
	$legacy = "$(Split-Path $ManifestRelativePath)/areas.json".Replace('\', '/')
	$json = (Invoke-Git $Repo @('show', "${Ref}:$legacy") -AllowExitCodes 128) -join "`n"
	if ((Get-LastGitExitCode) -eq 0 -and $json) { return @(Get-SyncAreasFromJson -Json $json | Where-Object id -EQ $Id) | Select-Object -First 1 }
	$null
}

# Each area file is always written in this one canonical shape, so diffs stay minimal.
function Write-SyncArea {
	param([Parameter(Mandatory)][string]$ManifestPath, [Parameter(Mandatory)]$Area)
	if ("$($Area.id)" -notmatch '^[a-z0-9]+$') { throw "area id must be lower case letters and digits only, got '$($Area.id)'" }
	$entry = [ordered]@{ id = $Area.id; title = $Area.title; baseline = $Area.baseline }
	if ($Area.model) { $entry.model = $Area.model }
	foreach ($side in 'upstream', 'uno') {
		$s = [ordered]@{ sources = @($Area.$side.sources) }
		if (@($Area.$side.tests).Count -gt 0) { $s.tests = @($Area.$side.tests) }
		if ($Area.$side.strings) { $s.strings = $Area.$side.strings }
		$entry[$side] = $s
	}
	if (@(Get-AreaMirror $Area).Count -gt 0) { $entry.mirror = @((Get-AreaMirror $Area) | ForEach-Object { [ordered]@{ upstream = $_.upstream; uno = $_.uno } }) }
	$json = ($entry | ConvertTo-Json -Depth 6) -replace "`r`n", "`n"
	# .NET resolves relative paths against the process directory, not the PowerShell location.
	$folder = $ExecutionContext.SessionState.Path.GetUnresolvedProviderPathFromPSPath($ManifestPath)
	New-Item -ItemType Directory -Force -Path $folder | Out-Null
	[System.IO.File]::WriteAllText((Get-SyncAreaFile $folder $Area.id), $json + "`n")
}

function Write-SyncAreas {
	param([Parameter(Mandatory)][string]$ManifestPath, [object[]]$Areas)
	foreach ($a in @($Areas)) { Write-SyncArea -ManifestPath $ManifestPath -Area $a }
}

function Set-AreaBaseline {
	param([Parameter(Mandatory)][string]$ManifestPath, [Parameter(Mandatory)][string]$Id, [Parameter(Mandatory)][string]$Sha)
	if ($Sha -notmatch '^[0-9a-f]{40}$') { throw "baseline must be a full 40-character commit SHA, got '$Sha'" }
	$area = Get-SyncArea -ManifestPath $ManifestPath -Id $Id
	if (-not $area) { throw "area '$Id' not found in $ManifestPath" }
	$area.baseline = $Sha
	Write-SyncArea -ManifestPath $ManifestPath -Area $area
}

#endregion

#region seeding

function Get-MuxReferences {
	param([Parameter(Mandatory)][string[]]$Paths)
	$pattern = [regex]::new('MUX Reference\b.*?\b(commit|tag)\s*:?\s*(winui3/release/[\w.\-]+|[0-9a-f]{7,40}\b)', 'IgnoreCase')
	foreach ($file in Get-ChildItem -LiteralPath $Paths -Recurse -File -Include *.cs, *.xaml | Sort-Object FullName) {
		$seen = [ordered]@{}
		foreach ($m in $pattern.Matches((Get-Content -Raw -LiteralPath $file.FullName))) {
			$kind = $m.Groups[1].Value.ToLowerInvariant()
			$ref = $m.Groups[2].Value.TrimEnd('.')
			if ($kind -eq 'commit') { $ref = $ref.ToLowerInvariant() }
			$seen["$kind $ref"] = [pscustomobject]@{ File = $file.FullName; Kind = $kind; Ref = $ref }
		}
		# A XAML file without a header is usually a test page or an Uno-only dictionary, not a port.
		if ($seen.Count -eq 0 -and $file.Extension -ne '.xaml') {
			[pscustomobject]@{ File = $file.FullName; Kind = 'none'; Ref = $null }
		}
		else {
			$seen.Values
		}
	}
}

# In a tracked area, MUX Reference headers name only upstream files: the area's baseline records the
# version. Drops ", tag <ref>" and ", commit <sha>" from header comments (the first lines of .cs and
# .xaml files), keeping each file's BOM and line endings. Returns the files it changed.
function Remove-MuxReferenceVersion {
	param([Parameter(Mandatory)][string[]]$Paths, [int]$HeaderLines = 15)
	$version = [regex]::new('\s*,?\s*\b(?:tag|commit)\b\s*:?\s*(?:winui3/release/[\w.\-]+?|[0-9a-f]{7,40})\.?(?=\s*(?:,|-->|$))', 'IgnoreCase')
	foreach ($file in Get-ChildItem -LiteralPath $Paths -Recurse -File -Include *.cs, *.xaml | Sort-Object FullName) {
		$bytes = [System.IO.File]::ReadAllBytes($file.FullName)
		$bom = $bytes.Length -ge 3 -and $bytes[0] -eq 0xEF -and $bytes[1] -eq 0xBB -and $bytes[2] -eq 0xBF
		$offset = if ($bom) { 3 } else { 0 }
		$text = [System.Text.UTF8Encoding]::new($false).GetString($bytes, $offset, $bytes.Length - $offset)
		$lines = [regex]::Split($text, '(?<=\n)')
		$changed = $false
		for ($i = 0; $i -lt [Math]::Min($HeaderLines, $lines.Count); $i++) {
			if ($lines[$i] -notmatch '^\s*(//|<!--)') { continue }
			$updated = $version.Replace($lines[$i], '')
			if ($updated -ne $lines[$i]) { $lines[$i] = $updated; $changed = $true }
		}
		if ($changed) {
			[System.IO.File]::WriteAllText($file.FullName, ($lines -join ''), [System.Text.UTF8Encoding]::new($bom))
			$file.FullName
		}
	}
}

# Theme XAML that belongs to an area: Uno's FluentTheme copies of the control's styles (Uno) and,
# for core controls, the shared upstream CommonStyles file they are ported from (Upstream, else $null).
# A file belongs when its MUX Reference header names an upstream file of the area, or by name.
function Find-AreaThemeXaml {
	param(
		[Parameter(Mandatory)][string]$UpstreamRepo,
		[Parameter(Mandatory)][string]$Ref,
		[Parameter(Mandatory)][string]$UnoRoot,
		[Parameter(Mandatory)][string[]]$UpstreamSources,
		[string]$ThemeRoot = 'src/Uno.UI.FluentTheme/Resources')
	$themeDir = Join-Path $UnoRoot $ThemeRoot
	if (-not (Test-Path -LiteralPath $themeDir)) { return }

	$sources = @($UpstreamSources | Where-Object { $_ } | ForEach-Object { $_.Trim('/') })
	$folders = [System.Collections.Generic.List[string]]::new()
	$files = [System.Collections.Generic.HashSet[string]]::new([StringComparer]::OrdinalIgnoreCase)
	# XAML file name (lower case) -> the upstream path it comes from.
	$byName = @{}
	$commonStyles = $null
	foreach ($source in $sources) {
		$entry = Resolve-UpstreamEntry -UpstreamRepo $UpstreamRepo -Ref $Ref -Path $source
		if (-not $entry) { continue }
		if ($entry.Kind -eq 'tree') {
			$folders.Add($source)
			# Only the folder's own XAML: test pages live in subfolders.
			foreach ($name in Invoke-Git $UpstreamRepo @('ls-tree', '--name-only', "${Ref}:$($entry.Path)")) {
				if ($name -like '*.xaml') { $byName[$name.ToLowerInvariant()] = "$source/$name" }
			}
			continue
		}
		[void]$files.Add($source)
		if ($source -match '(^|/)(\w+?)_Partial\.(cpp|h)$') {
			if ($null -eq $commonStyles) {
				$dir = Resolve-UpstreamPath -UpstreamRepo $UpstreamRepo -Ref $Ref -Path 'controls/dev/CommonStyles'
				$commonStyles = if ($dir) { @(Invoke-Git $UpstreamRepo @('ls-tree', '--name-only', "${Ref}:$dir")) } else { @() }
			}
			$name = $Matches[2]
			# An item presenter's styles live under its item's name (GridViewItemPresenter -> GridViewItem).
			$wanted = @("${name}_themeresources.xaml") + @(if ($name -match '^(\w+)Presenter$') { "$($Matches[1])_themeresources.xaml" })
			$match = $wanted | ForEach-Object { $w = $_; $commonStyles | Where-Object { $_ -ieq $w } } | Select-Object -First 1
			if ($match) { $byName[$match.ToLowerInvariant()] = "controls/dev/CommonStyles/$match" }
		}
	}
	$isAreaPath = {
		param($path)
		$files.Contains($path) -or [bool]($folders | Where-Object { $path.StartsWith("$_/", [StringComparison]::OrdinalIgnoreCase) })
	}

	$header = [regex]::new('MUX Reference\s+(?:src[\\/])?([^\s,]+\.xaml)', 'IgnoreCase')
	foreach ($file in Get-ChildItem -LiteralPath $themeDir -Recurse -File -Filter *.xaml | Sort-Object FullName) {
		$upstream = $null
		$m = $header.Match((Get-Content -Raw -LiteralPath $file.FullName))
		if ($m.Success) {
			$named = $m.Groups[1].Value.Replace('\', '/')
			if (& $isAreaPath $named) { $upstream = $named }
			elseif ($byName.Values -contains $named) { $upstream = $named }
			else { continue }
		}
		elseif ($byName.ContainsKey($file.Name.ToLowerInvariant())) {
			$upstream = $byName[$file.Name.ToLowerInvariant()]
		}
		else { continue }
		[pscustomobject]@{
			Uno      = [System.IO.Path]::GetRelativePath($UnoRoot, $file.FullName).Replace('\', '/')
			Upstream = if (& $isAreaPath $upstream) { $null } else { $upstream }
		}
	}
}

function Resolve-AreaBaseline {
	param([Parameter(Mandatory)][string]$UpstreamRepo, [Parameter(Mandatory)][AllowEmptyCollection()][object[]]$References)
	$resolved = [ordered]@{}
	$unresolved = [System.Collections.Generic.List[string]]::new()
	foreach ($r in $References | Where-Object Kind -NE 'none' | Sort-Object Ref -Unique) {
		$spec = if ($r.Kind -eq 'tag') { "refs/tags/$($r.Ref)^{commit}" } else { "$($r.Ref)^{commit}" }
		$sha = @(Invoke-Git $UpstreamRepo @('rev-parse', '--verify', '--quiet', $spec) -AllowExitCodes 1, 128)
		if ((Get-LastGitExitCode) -eq 0 -and $sha.Count -eq 1) { $resolved[$r.Ref] = $sha[0] } else { $unresolved.Add($r.Ref) }
	}

	$candidates = @($resolved.Values | Sort-Object -Unique)
	$baseline = $null
	foreach ($c in $candidates) {
		$isAncestorOfAll = $true
		foreach ($o in $candidates) {
			Invoke-Git $UpstreamRepo @('merge-base', '--is-ancestor', $c, $o) -AllowExitCodes 1 | Out-Null
			if ((Get-LastGitExitCode) -ne 0) { $isAncestorOfAll = $false; break }
		}
		if ($isAncestorOfAll) { $baseline = $c; break }
	}
	if (-not $baseline -and $candidates.Count -gt 0) {
		$baseline = $candidates | Sort-Object { [long](Invoke-Git $UpstreamRepo @('log', '-1', '--format=%ct', $_)) } | Select-Object -First 1
	}

	[pscustomobject]@{
		Baseline   = $baseline
		Resolved   = $resolved
		Unresolved = @($unresolved)
		NoRef      = @($References | Where-Object Kind -EQ 'none' | ForEach-Object File)
	}
}

#endregion

#region detection

function New-TempDirectory {
	$dir = Join-Path ([System.IO.Path]::GetTempPath()) "winui-sync-$([guid]::NewGuid().ToString('N'))"
	New-Item -ItemType Directory -Path $dir | Out-Null
	$dir
}

# Extracts <Path> of <Repo> at <Ref> and returns the extracted folder. Throws if the path does not exist there.
function Export-GitTree {
	param([Parameter(Mandatory)][string]$Repo, [Parameter(Mandatory)][string]$Ref, [Parameter(Mandatory)][string]$Path, [Parameter(Mandatory)][string]$Destination)
	$Path = $Path.TrimEnd('/')
	$found = @(Invoke-Git $Repo @('ls-tree', '-d', $Ref, '--', $Path))
	if ($found.Count -eq 0) { throw "path '$Path' not found at $Ref" }
	$zip = Join-Path $Destination 'tree.zip'
	Invoke-Git $Repo @('-c', 'core.autocrlf=false', 'archive', '--format=zip', '-o', $zip, $Ref, '--', $Path) | Out-Null
	Expand-Archive -LiteralPath $zip -DestinationPath $Destination
	Remove-Item -LiteralPath $zip
	Join-Path $Destination $Path
}

function Get-TreeFingerprint {
	param([string]$Dir)
	$map = @{}
	if (-not $Dir -or -not (Test-Path -LiteralPath $Dir)) { return $map }
	$root = (Resolve-Path -LiteralPath $Dir).Path
	$sha = [System.Security.Cryptography.SHA256]::Create()
	foreach ($file in Get-ChildItem -LiteralPath $root -Recurse -File) {
		$rel = [System.IO.Path]::GetRelativePath($root, $file.FullName).Replace('\', '/')
		# Line endings are whatever each repo's attributes make them; they are not a content change.
		$bytes = [System.IO.File]::ReadAllBytes($file.FullName) | Where-Object { $_ -ne 13 }
		$map[$rel.ToLowerInvariant()] = [pscustomobject]@{ Path = $rel; Hash = [System.Convert]::ToHexString($sha.ComputeHash([byte[]]@($bytes))) }
	}
	$map
}

# Differences that replacing <UnoDir> with <UpstreamDir> would make. Paths compare case-insensitively.
function Compare-StringsTree {
	param([Parameter(Mandatory)][string]$UpstreamDir, [string]$UnoDir)
	$up = Get-TreeFingerprint $UpstreamDir
	$uno = Get-TreeFingerprint $UnoDir
	[pscustomobject]@{
		Added   = @($up.Keys | Where-Object { -not $uno.ContainsKey($_) } | ForEach-Object { $up[$_].Path } | Sort-Object)
		Removed = @($uno.Keys | Where-Object { -not $up.ContainsKey($_) } | ForEach-Object { $uno[$_].Path } | Sort-Object)
		Changed = @($up.Keys | Where-Object { $uno.ContainsKey($_) -and $uno[$_].Hash -ne $up[$_].Hash } | ForEach-Object { $up[$_].Path } | Sort-Object)
	}
}

function Test-StringsDiffer {
	param(
		[Parameter(Mandatory)][string]$UpstreamRepo,
		[Parameter(Mandatory)][string]$Ref,
		[Parameter(Mandatory)][string]$UpstreamStrings,
		[Parameter(Mandatory)][string]$UnoStrings)
	$tmp = New-TempDirectory
	try {
		$resolved = Resolve-UpstreamPath -UpstreamRepo $UpstreamRepo -Ref $Ref -Path $UpstreamStrings
		if (-not $resolved) { throw "upstream strings path '$UpstreamStrings' not found at $Ref" }
		$upstreamDir = Export-GitTree -Repo $UpstreamRepo -Ref $Ref -Path $resolved -Destination $tmp
		$diff = Compare-StringsTree -UpstreamDir $upstreamDir -UnoDir $UnoStrings
		($diff.Added.Count + $diff.Removed.Count + $diff.Changed.Count) -gt 0
	}
	finally {
		Remove-Item -Recurse -Force -LiteralPath $tmp -ErrorAction SilentlyContinue
	}
}

# Upstream moved everything under src/ at some point, and release tags are not descendants of
# older baselines. Manifest paths are layout-neutral; this finds where one lives at a given commit.
function Resolve-UpstreamPath {
	param([Parameter(Mandatory)][string]$UpstreamRepo, [Parameter(Mandatory)][string]$Ref, [Parameter(Mandatory)][string]$Path)
	$Path = $Path.Trim('/')
	foreach ($candidate in $Path, "src/$Path") {
		if (@(Invoke-Git $UpstreamRepo @('ls-tree', '-d', $Ref, '--', $candidate)).Count -gt 0) { return $candidate }
	}
	$null
}

# Like Resolve-UpstreamPath, for a folder or a single file: @{ Path; Kind = 'tree' | 'blob' }, or $null.
function Resolve-UpstreamEntry {
	param([Parameter(Mandatory)][string]$UpstreamRepo, [Parameter(Mandatory)][string]$Ref, [Parameter(Mandatory)][string]$Path)
	$Path = $Path.Trim('/')
	foreach ($candidate in $Path, "src/$Path") {
		$entry = @(Invoke-Git $UpstreamRepo @('ls-tree', $Ref, '--', $candidate))
		if ($entry.Count -eq 1 -and $entry[0] -match '^\d+ (tree|blob) ') { return @{ Path = $candidate; Kind = $Matches[1] } }
	}
	$null
}

# One comparison per top-level area path: @{ Path; Kind; Base; Target; Exclude }.
# Strings and mirrored files are left out: the sync copies them from upstream, so they are not code to port.
# Kind 'tree' (a folder): Base/Target are '<sha>:<path>' tree-ish specs, the empty tree when absent on that side.
# Kind 'blob' (a single file): Base/Target are '<sha>:<path>' blob specs, $null when absent on that side.
function Get-AreaTreeDiffs {
	param([Parameter(Mandatory)]$Area, [Parameter(Mandatory)][string]$UpstreamRepo, [Parameter(Mandatory)][string]$TargetSha)
	$emptyTree = '4b825dc642cb6eb9a060e54bf8d69288fbee4904'
	$mirrored = @((Get-AreaMirror $Area) | ForEach-Object { $_.upstream.Trim('/') })
	$all = @(@($Area.upstream.sources) + @($Area.upstream.tests) | Where-Object { $_ } | ForEach-Object { $_.Trim('/') } | Where-Object { $mirrored -notcontains $_ } | Sort-Object -Unique)
	$resolved = @{}
	foreach ($path in $all) {
		$resolved[$path] = @{
			Base   = Resolve-UpstreamEntry -UpstreamRepo $UpstreamRepo -Ref $Area.baseline -Path $path
			Target = Resolve-UpstreamEntry -UpstreamRepo $UpstreamRepo -Ref $TargetSha -Path $path
		}
		# A mistyped path would otherwise read as "nothing ever changes here".
		if (-not $resolved[$path].Base -and -not $resolved[$path].Target) {
			throw "area '$($Area.id)': upstream path '$path' exists at neither $($Area.baseline) nor $TargetSha"
		}
	}
	$roots = @($all | Where-Object { $p = $_; -not ($all | Where-Object { $p.StartsWith("$_/") }) })
	foreach ($path in $roots) {
		$atBase = $resolved[$path].Base
		$atTarget = $resolved[$path].Target
		$kind = if ($atTarget) { $atTarget.Kind } else { $atBase.Kind }
		if ($atBase -and $atTarget -and $atBase.Kind -ne $atTarget.Kind) {
			throw "area '$($Area.id)': upstream path '$path' is a file at one commit and a folder at the other"
		}
		$absent = if ($kind -eq 'tree') { $emptyTree } else { $null }
		$strings = if ($Area.upstream.strings) { $Area.upstream.strings.Trim('/') } else { $null }
		$nested = if ($kind -eq 'tree') { @(@($strings) + $mirrored | Where-Object { $_ -and $_.StartsWith("$path/") }) } else { @() }
		$exclude = @($nested | ForEach-Object { ":(exclude)$($_.Substring($path.Length + 1))" })
		[pscustomobject]@{
			Path    = $path
			Kind    = $kind
			Base    = if ($atBase) { "$($Area.baseline):$($atBase.Path)" } else { $absent }
			Target  = if ($atTarget) { "${TargetSha}:$($atTarget.Path)" } else { $absent }
			Exclude = $exclude
		}
	}
}

function Get-AreaSyncState {
	param(
		[Parameter(Mandatory)]$Area,
		[Parameter(Mandatory)][string]$UpstreamRepo,
		[Parameter(Mandatory)][string]$TargetSha,
		[Parameter(Mandatory)][string]$UnoRoot,
		# Compare strings against this folder instead of <UnoRoot>/<uno.strings> (used when a sync branch is open).
		[string]$UnoStringsDir,
		# Read mirrored Uno files under this root instead of <UnoRoot> (used when a sync branch is open).
		[string]$UnoMirrorRoot)
	Invoke-Git $UpstreamRepo @('cat-file', '-e', "$($Area.baseline)^{commit}") -AllowExitCodes 1, 128 | Out-Null
	if ((Get-LastGitExitCode) -ne 0) { throw "area '$($Area.id)': baseline $($Area.baseline) is not a commit in $UpstreamRepo" }

	$codeChanged = $false
	$stats = @()
	foreach ($d in Get-AreaTreeDiffs -Area $Area -UpstreamRepo $UpstreamRepo -TargetSha $TargetSha) {
		if (-not $d.Base -or -not $d.Target) {
			$codeChanged = $true
			$stats += "$($d.Path) $(if ($d.Target) { 'added' } else { 'removed' }) upstream"
			continue
		}
		$tail = if ($d.Exclude) { @('--', '.') + $d.Exclude } else { @() }
		Invoke-Git $UpstreamRepo (@('diff', '--quiet', $d.Base, $d.Target) + $tail) -AllowExitCodes 1 | Out-Null
		if ((Get-LastGitExitCode) -eq 1) {
			$codeChanged = $true
			$stats += "$(Invoke-Git $UpstreamRepo (@('diff', '--shortstat', $d.Base, $d.Target) + $tail))".Trim()
		}
	}
	$diffStat = $stats -join '; '

	$stringsChanged = $false
	if ($Area.upstream.strings -and $Area.uno.strings) {
		$unoDir = if ($UnoStringsDir) { $UnoStringsDir } else { Join-Path $UnoRoot $Area.uno.strings }
		$stringsChanged = Test-StringsDiffer -UpstreamRepo $UpstreamRepo -Ref $TargetSha -UpstreamStrings $Area.upstream.strings -UnoStrings $unoDir
	}

	$mirrorRoot = if ($UnoMirrorRoot) { $UnoMirrorRoot } else { $UnoRoot }
	$differing = @(foreach ($m in (Get-AreaMirror $Area)) {
			$upstream = ConvertFrom-FileBytes (Get-UpstreamFileBytes -UpstreamRepo $UpstreamRepo -Ref $TargetSha -Path $m.upstream)
			$path = Join-Path $mirrorRoot $m.uno
			if (-not (Test-Path -LiteralPath $path)) { $m.uno; continue }
			$current = ConvertFrom-FileBytes ([System.IO.File]::ReadAllBytes($path))
			if ((Get-MirrorComparable $current.Text -DropHeader) -ne (Get-MirrorComparable $upstream.Text)) { $m.uno }
		})
	if ($differing.Count -gt 0) { $diffStat = (@($diffStat, "$($differing.Count) copied file(s) differ from upstream") | Where-Object { $_ }) -join '; ' }

	[pscustomobject]@{ id = $Area.id; codeChanged = $codeChanged; stringsChanged = $stringsChanged; mirrorChanged = ($differing.Count -gt 0); diffStat = $diffStat }
}

function Select-SyncMatrix {
	param([Parameter(Mandatory)][object[]]$States, [Parameter(Mandatory)][object[]]$Areas, [Parameter(Mandatory)][string]$UpstreamRepo, [int]$MaxAreas = 10)
	$changed = @($States | Where-Object { $_.codeChanged -or $_.stringsChanged -or (Get-OptionalProperty $_ 'mirrorChanged') } | ForEach-Object {
			$id = $_.id
			$area = $Areas | Where-Object id -EQ $id | Select-Object -First 1
			[pscustomobject]@{ id = $id; date = [long](Invoke-Git $UpstreamRepo @('log', '-1', '--format=%ct', $area.baseline)) }
		} | Sort-Object date, id)
	[pscustomobject]@{
		Selected = @($changed | Select-Object -First $MaxAreas | ForEach-Object id)
		Deferred = @($changed | Select-Object -Skip $MaxAreas | ForEach-Object id)
	}
}

function Get-SyncBranchName {
	param([Parameter(Mandatory)][string]$Id)
	"sync/winui/$Id"
}

# Anyone can open a PR from a fork whose head branch has the same name; those are not ours.
function Select-OpenSyncPr {
	param([Parameter(Mandatory)][string]$Json)
	$own = @($Json | ConvertFrom-Json | Where-Object { $_ -and -not $_.isCrossRepository } | Sort-Object number)
	if ($own.Count -gt 0) { [int]$own[0].number } else { $null }
}

function Get-OpenSyncPr {
	param([Parameter(Mandatory)][string]$Id)
	$json = & gh pr list --head (Get-SyncBranchName $Id) --state open --json 'number,isCrossRepository'
	if ($LASTEXITCODE -ne 0) { throw "gh pr list failed for area '$Id'" }
	Select-OpenSyncPr -Json ($json -join "`n")
}

function Get-SyncPlan {
	param(
		[Parameter(Mandatory)][string]$UpstreamRepo,
		[Parameter(Mandatory)][string]$UnoRoot,
		[Parameter(Mandatory)][string]$ManifestPath,
		[string]$AreaFilter,
		[string]$TargetTag,
		[int]$MaxAreas = 10,
		[string]$DefaultModel = 'claude-sonnet-5-5')
	$target = if ($TargetTag) {
		[pscustomobject]@{ Tag = $TargetTag; Sha = (Invoke-Git $UpstreamRepo @('rev-list', '-n1', "refs/tags/$TargetTag")) }
	}
	else { Get-LatestStableTag -UpstreamRepo $UpstreamRepo }
	$masterSha = Invoke-Git $UnoRoot @('rev-parse', 'HEAD')
	$manifestRel = [System.IO.Path]::GetRelativePath((Resolve-Path -LiteralPath $UnoRoot).Path, (Resolve-Path -LiteralPath $ManifestPath).Path).Replace('\', '/')

	$areas = @(Get-SyncAreas -ManifestPath $ManifestPath | Where-Object { -not $AreaFilter -or $_.id -eq $AreaFilter })
	$states = @()
	$prs = @{}
	$errors = [ordered]@{}
	foreach ($area in $areas) {
		$tmp = $null
		try {
			$stringsDir = $null
			$mirrorRoot = $null
			$pr = Get-OpenSyncPr -Id $area.id
			if ($pr) {
				# An open sync PR already carries part of the work: continue from its baseline and strings.
				$prs[$area.id] = $pr
				$branchRef = "origin/$(Get-SyncBranchName $area.id)"
				$onBranch = Get-SyncAreaAtRef -Repo $UnoRoot -Ref $branchRef -ManifestRelativePath $manifestRel -Id $area.id
				if ($onBranch) { $area.baseline = $onBranch.baseline }
				if ($area.uno.strings) {
					$tmp = New-TempDirectory
					$stringsDir = try { Export-GitTree -Repo $UnoRoot -Ref $branchRef -Path $area.uno.strings -Destination $tmp } catch { Join-Path $tmp 'missing' }
				}
				if (@(Get-AreaMirror $area).Count -gt 0) {
					if (-not $tmp) { $tmp = New-TempDirectory }
					$mirrorRoot = Join-Path $tmp 'mirror'
					foreach ($m in (Get-AreaMirror $area)) {
						$bytes = $null
						try { $bytes = Get-UpstreamFileBytes -UpstreamRepo $UnoRoot -Ref $branchRef -Path $m.uno } catch { $bytes = $null }
						if ($null -eq $bytes) { continue }
						$dest = Join-Path $mirrorRoot $m.uno
						New-Item -ItemType Directory -Force -Path (Split-Path $dest) | Out-Null
						[System.IO.File]::WriteAllBytes($dest, $bytes)
					}
				}
			}
			$states += Get-AreaSyncState -Area $area -UpstreamRepo $UpstreamRepo -TargetSha $target.Sha -UnoRoot $UnoRoot -UnoStringsDir $stringsDir -UnoMirrorRoot $mirrorRoot
		}
		catch {
			$errors[$area.id] = ($_.Exception.Message -split "`n")[0]
		}
		finally {
			if ($tmp) { Remove-Item -Recurse -Force -LiteralPath $tmp -ErrorAction SilentlyContinue }
		}
	}

	$selection = if ($states.Count -gt 0) { Select-SyncMatrix -States $states -Areas $areas -UpstreamRepo $UpstreamRepo -MaxAreas $MaxAreas } else { [pscustomobject]@{ Selected = @(); Deferred = @() } }
	$matrix = @(foreach ($id in $selection.Selected) {
			$area = $areas | Where-Object id -EQ $id
			$state = $states | Where-Object id -EQ $id
			[pscustomobject][ordered]@{
				id             = $id
				title          = $area.title
				model          = if ($area.model) { $area.model } else { $DefaultModel }
				baseline       = $area.baseline
				codeChanged    = [bool]$state.codeChanged
				stringsChanged = [bool]$state.stringsChanged
				mirrorChanged  = [bool](Get-OptionalProperty $state 'mirrorChanged')
				branch         = Get-SyncBranchName $id
				prNumber       = if ($prs.ContainsKey($id)) { [int]$prs[$id] } else { 0 }
			}
		})
	$rows = @(foreach ($state in $states) {
			$area = $areas | Where-Object id -EQ $state.id
			[pscustomobject]@{
				id       = $state.id
				baseline = $area.baseline
				status   = if ($selection.Deferred -contains $state.id) { 'deferred' }
				else {
					$parts = @(if ($state.codeChanged) { 'code' }; if ($state.stringsChanged) { 'strings' }; if ((Get-OptionalProperty $state 'mirrorChanged')) { 'copied files' })
					if ($parts) { "$($parts -join ' + ') changed" } else { 'up to date' }
				}
				diffStat = $state.diffStat
				prNumber = if ($prs.ContainsKey($state.id)) { [int]$prs[$state.id] } else { 0 }
			}
		})
	$rows += @(foreach ($id in $errors.Keys) {
			$area = $areas | Where-Object id -EQ $id
			[pscustomobject]@{ id = $id; baseline = $area.baseline; status = "error: $($errors[$id])"; diffStat = ''; prNumber = if ($prs.ContainsKey($id)) { [int]$prs[$id] } else { 0 } }
		})

	[pscustomobject]@{ TargetTag = $target.Tag; TargetSha = $target.Sha; MasterSha = $masterSha; Matrix = $matrix; Rows = $rows; Errors = @($errors.Keys) }
}

#endregion

#region strings

# Makes <UnoStrings> match upstream's Strings folder at <Ref>: content replaced, new files added,
# files upstream no longer has removed. Nothing is touched unless the upstream folder was read successfully.
function Sync-AreaStrings {
	param(
		[Parameter(Mandatory)][string]$UpstreamRepo,
		[Parameter(Mandatory)][string]$Ref,
		[Parameter(Mandatory)][string]$UpstreamStrings,
		[Parameter(Mandatory)][string]$UnoStrings)
	$tmp = New-TempDirectory
	try {
		$resolved = Resolve-UpstreamPath -UpstreamRepo $UpstreamRepo -Ref $Ref -Path $UpstreamStrings
		if (-not $resolved) { throw "upstream strings path '$UpstreamStrings' not found at $Ref" }
		$upstreamDir = Export-GitTree -Repo $UpstreamRepo -Ref $Ref -Path $resolved -Destination $tmp
		$up = Get-TreeFingerprint $upstreamDir
		if ($up.Count -eq 0) { throw "upstream strings path '$UpstreamStrings' is empty at $Ref" }
		$uno = Get-TreeFingerprint $UnoStrings

		New-Item -ItemType Directory -Force -Path $UnoStrings | Out-Null
		$unoRoot = (Resolve-Path -LiteralPath $UnoStrings).Path
		# Existing folders keep their casing (en-US vs upstream's en-us), so a sync never renames every locale.
		$dirCasing = @{}
		foreach ($dir in Get-ChildItem -LiteralPath $unoRoot -Recurse -Directory) {
			$rel = [System.IO.Path]::GetRelativePath($unoRoot, $dir.FullName).Replace('\', '/')
			$dirCasing[$rel.ToLowerInvariant()] = $rel
		}

		$added = @(); $changed = @(); $removed = @()
		foreach ($key in $up.Keys | Sort-Object) {
			$source = Join-Path $upstreamDir $up[$key].Path
			if ($uno.ContainsKey($key)) {
				if ($uno[$key].Hash -eq $up[$key].Hash) { continue }
				Copy-Item -LiteralPath $source -Destination (Join-Path $unoRoot $uno[$key].Path) -Force
				$changed += $uno[$key].Path
			}
			else {
				$relDir = [System.IO.Path]::GetDirectoryName($up[$key].Path).Replace('\', '/')
				if ($relDir -and $dirCasing.ContainsKey($relDir.ToLowerInvariant())) { $relDir = $dirCasing[$relDir.ToLowerInvariant()] }
				$rel = if ($relDir) { "$relDir/$([System.IO.Path]::GetFileName($up[$key].Path))" } else { $up[$key].Path }
				$dest = Join-Path $unoRoot $rel
				New-Item -ItemType Directory -Force -Path (Split-Path $dest) | Out-Null
				Copy-Item -LiteralPath $source -Destination $dest -Force
				$added += $rel
			}
		}
		foreach ($key in $uno.Keys | Where-Object { -not $up.ContainsKey($_) } | Sort-Object) {
			Remove-Item -LiteralPath (Join-Path $unoRoot $uno[$key].Path) -Force
			$removed += $uno[$key].Path
		}
		Get-ChildItem -LiteralPath $unoRoot -Recurse -Directory | Sort-Object { $_.FullName.Length } -Descending |
			Where-Object { -not (Get-ChildItem -LiteralPath $_.FullName -Force) } | Remove-Item -Force

		[pscustomobject]@{ Added = @($added); Removed = @($removed); Changed = @($changed) }
	}
	finally {
		Remove-Item -Recurse -Force -LiteralPath $tmp -ErrorAction SilentlyContinue
	}
}

#endregion

#region mirrored files

# The exact bytes of one upstream file at <Ref>. Throws if it does not exist there.
function Get-UpstreamFileBytes {
	param([Parameter(Mandatory)][string]$UpstreamRepo, [Parameter(Mandatory)][string]$Ref, [Parameter(Mandatory)][string]$Path)
	$entry = Resolve-UpstreamEntry -UpstreamRepo $UpstreamRepo -Ref $Ref -Path $Path
	if (-not $entry -or $entry.Kind -ne 'blob') { throw "upstream file '$Path' not found at $Ref" }
	$tmp = New-TempDirectory
	try {
		$zip = Join-Path $tmp 'file.zip'
		Invoke-Git $UpstreamRepo @('-c', 'core.autocrlf=false', 'archive', '--format=zip', '-o', $zip, $Ref, '--', $entry.Path) | Out-Null
		Expand-Archive -LiteralPath $zip -DestinationPath $tmp
		, [System.IO.File]::ReadAllBytes((Join-Path $tmp $entry.Path))
	}
	finally {
		Remove-Item -Recurse -Force -LiteralPath $tmp -ErrorAction SilentlyContinue
	}
}

function ConvertFrom-FileBytes {
	param([Parameter(Mandatory)][AllowEmptyCollection()][byte[]]$Bytes)
	$bom = $Bytes.Length -ge 3 -and $Bytes[0] -eq 0xEF -and $Bytes[1] -eq 0xBB -and $Bytes[2] -eq 0xBF
	$offset = if ($bom) { 3 } else { 0 }
	$text = [System.Text.UTF8Encoding]::new($false).GetString($Bytes, $offset, $Bytes.Length - $offset)
	[pscustomobject]@{ Bom = $bom; Crlf = $text.Contains("`r`n"); Text = $text }
}

# Index of the MUX Reference line among a file's first lines (LF-split), or -1.
function Find-MuxReferenceLine {
	param([string[]]$Lines, [int]$HeaderLines = 15)
	for ($i = 0; $i -lt [Math]::Min($HeaderLines, $Lines.Count); $i++) {
		if ($Lines[$i] -match 'MUX Reference') { return $i }
	}
	-1
}

# Text as compared between upstream and a Uno copy: LF line endings, and Uno's own MUX Reference line dropped.
function Get-MirrorComparable {
	param([string]$Text, [switch]$DropHeader)
	$lines = [System.Collections.Generic.List[string]]::new([string[]]($Text.Replace("`r`n", "`n") -split "`n"))
	if ($DropHeader) {
		$index = Find-MuxReferenceLine -Lines $lines
		if ($index -ge 0) { $lines.RemoveAt($index) }
	}
	$lines -join "`n"
}

# Replaces each mirrored Uno file with upstream's version at <Ref>. The Uno file keeps its MUX Reference
# line (at the same position), its BOM and its line endings. Every upstream file is read before anything is
# written, so a missing one changes nothing. Returns the Uno paths it changed.
function Sync-AreaMirror {
	param(
		[Parameter(Mandatory)][string]$UpstreamRepo,
		[Parameter(Mandatory)][string]$Ref,
		[Parameter(Mandatory)][string]$UnoRoot,
		[object[]]$Mirror = @())
	$plans = @(foreach ($m in @($Mirror)) {
			[pscustomobject]@{ Uno = $m.uno; Upstream = ConvertFrom-FileBytes (Get-UpstreamFileBytes -UpstreamRepo $UpstreamRepo -Ref $Ref -Path $m.upstream) }
		})
	foreach ($plan in $plans) {
		$path = Join-Path $UnoRoot $plan.Uno
		$current = if (Test-Path -LiteralPath $path) { ConvertFrom-FileBytes ([System.IO.File]::ReadAllBytes($path)) } else { $null }
		$lines = [System.Collections.Generic.List[string]]::new([string[]]($plan.Upstream.Text.Replace("`r`n", "`n") -split "`n"))
		if ($current) {
			$currentLines = [string[]]($current.Text.Replace("`r`n", "`n") -split "`n")
			$index = Find-MuxReferenceLine -Lines $currentLines
			if ($index -ge 0) { $lines.Insert([Math]::Min($index, $lines.Count), $currentLines[$index]) }
		}
		$text = $lines -join "`n"
		$crlf = if ($current) { $current.Crlf } else { $plan.Upstream.Crlf }
		if ($crlf) { $text = $text.Replace("`n", "`r`n") }
		$bom = if ($current) { $current.Bom } else { $plan.Upstream.Bom }
		if ($current -and $current.Text -eq $text -and $current.Bom -eq $bom) { continue }
		New-Item -ItemType Directory -Force -Path (Split-Path $path) | Out-Null
		[System.IO.File]::WriteAllText($path, $text, [System.Text.UTF8Encoding]::new($bom))
		$plan.Uno
	}
}

function Format-MirrorChanges {
	param([string[]]$Copied = @(), [Parameter(Mandatory)]$Area)
	if (@($Copied).Count -eq 0) { return '' }
	$tick = { param($items) (@($items) | ForEach-Object { '`' + $_ + '`' }) -join ', ' }
	$copiedList = & $tick $Copied
	$others = @($Area.uno.sources | Where-Object { @((Get-AreaMirror $Area) | ForEach-Object { $_.uno }) -notcontains $_ })
	$lines = @(
		'### Copied from upstream'
		''
		"Replaced with the upstream version: $copiedList. These files are verbatim copies, so nothing in them was ported by hand."
	)
	if ($others.Count -gt 0) {
		$otherList = & $tick $others
		$lines += ''
		$lines += "**Check by hand** that the area's other Uno files still fit the new version: $otherList."
	}
	$lines -join "`n"
}

#endregion

#region report and bodies

$script:BodyLimit = 60000

function Get-TagVersion {
	param([Parameter(Mandatory)][string]$TargetTag)
	if ($TargetTag -match $script:StableTagPattern) { $Matches[1] } else { $TargetTag }
}

# Upstream text must not ping people or link to this repository's issues when posted here.
function ConvertTo-SafeReport {
	param([Parameter(Position = 0)][AllowEmptyString()][string]$Text)
	$parts = [regex]::Split($Text, '(```[\s\S]*?```|`[^`\n]*`)')
	$out = for ($i = 0; $i -lt $parts.Count; $i++) {
		$part = $parts[$i]
		if ($i % 2 -eq 1) { $part; continue }
		$part = [regex]::Replace($part, '(?<![\w`/.@])@([A-Za-z0-9][A-Za-z0-9-]*(?:/[A-Za-z0-9._-]+)?)', '`@$1`')
		$part = [regex]::Replace($part, '(?<![\w/#&])#(\d+)\b', "$script:UpstreamSlug#`$1")
		[regex]::Replace($part, '(?<![\w-])GH-(\d+)\b', "$script:UpstreamSlug#`$1")
	}
	-join $out
}

# Anything other than a well-formed report counts as "build failed, something skipped",
# so a broken agent run can never produce a PR that closes its issue.
function Read-SyncReport {
	param([Parameter(Mandatory)][string]$Path)
	if (-not (Test-Path -LiteralPath $Path)) {
		return [pscustomobject]@{ Valid = $false; BuildPassed = $false; SkippedCount = 1; Body = '_The port step did not produce a report. Treat this sync as unverified._' }
	}
	$text = (Get-Content -Raw -LiteralPath $Path) -replace "`r`n", "`n"
	$m = [regex]::Match($text, '\A\s*build:\s*(passed|failed)\s*\n\s*skipped:\s*(\d+)\s*\n\s*---[ \t]*\n?')
	if (-not $m.Success) {
		return [pscustomobject]@{
			Valid        = $false
			BuildPassed  = $false
			SkippedCount = 1
			Body         = "_The report did not follow the expected format. Treat this sync as unverified._`n`n" + (ConvertTo-SafeReport $text)
		}
	}
	[pscustomobject]@{
		Valid        = $true
		BuildPassed  = $m.Groups[1].Value -eq 'passed'
		SkippedCount = [int]$m.Groups[2].Value
		Body         = (ConvertTo-SafeReport $text.Substring($m.Length)).Trim()
	}
}

# Reads the per-branch report file: every run on the branch is one section, newest first.
function Get-SyncRunSummary {
	param([AllowEmptyString()][string]$Text)
	$runs = [regex]::Matches("$Text", '<!-- winui-sync-run target=(\S+) build=(passed|failed) skipped=(\d+) -->')
	$skipped = 0
	foreach ($run in $runs) { $skipped += [int]$run.Groups[3].Value }
	[pscustomobject]@{
		Valid        = $true
		# The newest build covers everything on the branch; skipped items add up until someone ports them.
		BuildPassed  = $runs.Count -gt 0 -and $runs[0].Groups[2].Value -eq 'passed'
		SkippedCount = $skipped
		Body         = "$Text".Trim()
	}
}

# Adds this run to the area's report file and returns the summary of all runs on the branch.
function Add-SyncRunReport {
	param(
		[Parameter(Mandatory)][string]$Path,
		[Parameter(Mandatory)]$Area,
		[Parameter(Mandatory)][string]$TargetTag,
		[Parameter(Mandatory)][string]$TargetSha,
		[Parameter(Mandatory)]$Report,
		# A new branch starts a new report; a file inherited from the default branch belongs to a merged sync.
		[bool]$Reset)
	$earlier = if (-not $Reset -and (Test-Path -LiteralPath $Path)) { ((Get-Content -Raw -LiteralPath $Path) -replace "`r`n", "`n").Trim() } else { '' }
	$section = @(
		"<!-- winui-sync-run target=$TargetTag build=$(if ($Report.BuildPassed) { 'passed' } else { 'failed' }) skipped=$($Report.SkippedCount) -->"
		"**Sync to WinUI $(Get-TagVersion $TargetTag)** (``$($Area.baseline.Substring(0, 10))`` → ``$($TargetSha.Substring(0, 10))``)"
		''
		$Report.Body.Trim()
	) -join "`n"
	$text = if ($earlier) { "$section`n`n---`n`n$earlier" } else { $section }
	New-Item -ItemType Directory -Force -Path (Split-Path $Path) | Out-Null
	[System.IO.File]::WriteAllText($Path, $text + "`n")
	Get-SyncRunSummary -Text $text
}

function Limit-BodyText {
	param([string]$Text, [int]$Max)
	if ($Text.Length -le $Max) { return $Text }
	$Text.Substring(0, $Max) + "`n`n_…truncated; see the workflow run for the full report._"
}

function Format-StringsChanges {
	param($StringsChanges)
	if (-not $StringsChanges) { return '' }
	$total = @($StringsChanges.Added).Count + @($StringsChanges.Removed).Count + @($StringsChanges.Changed).Count
	if ($total -eq 0) { return '' }
	$lines = @('### Translations', '', "Replaced from upstream: $(@($StringsChanges.Changed).Count) changed, $(@($StringsChanges.Added).Count) added, $(@($StringsChanges.Removed).Count) removed.", '')
	foreach ($kind in 'Added', 'Removed', 'Changed') {
		$files = @($StringsChanges.$kind)
		if ($files.Count -eq 0) { continue }
		$shown = @($files | Select-Object -First 20 | ForEach-Object { "``$_``" }) -join ', '
		$more = if ($files.Count -gt 20) { " and $($files.Count - 20) more" } else { '' }
		$lines += "- **${kind}:** $shown$more"
	}
	$lines -join "`n"
}

function Get-SyncMarker {
	param([Parameter(Mandatory)][string]$Id)
	"<!-- winui-sync:$Id -->"
}

function New-SyncIssue {
	param([Parameter(Mandatory)]$Area, [Parameter(Mandatory)][string]$TargetTag, [Parameter(Mandatory)][string]$TargetSha, [Parameter(Mandatory)]$Report, $StringsChanges)
	$version = Get-TagVersion $TargetTag
	$strings = Format-StringsChanges $StringsChanges
	$head = @(
		(Get-SyncMarker $Area.id)
		'### What would you like to be added? 💡'
		''
		"Sync the Uno port of **$($Area.title)** with WinUI ``$version``."
		''
		"Upstream range: ``$($Area.baseline.Substring(0, 10))`` → ``$($TargetSha.Substring(0, 10))`` (``$TargetTag``) · [compare](https://github.com/$script:UpstreamSlug/compare/$($Area.baseline)...$TargetSha)"
		"Port build: **$(if ($Report.BuildPassed) { 'passed' } else { 'failed or not verified' })** · Skipped items: **$($Report.SkippedCount)**"
		''
		''
	) -join "`n"
	$tail = @(
		''
		$strings
		''
		'### Why is this needed? 🤔'
		''
		"Keeps $($Area.title) aligned with the latest stable WinUI release."
		''
		'### For which platforms 📱💻🖥️'
		''
		'All'
		''
		'### Anything else we need to know? 💬'
		''
		'Generated by the WinUI port sync workflow. This issue stays open while anything is listed as skipped or the port build is failing.'
	) -join "`n"
	[pscustomobject]@{
		Title = "[WinUI Sync] $($Area.title) → WinUI $version"
		Body  = $head + (Limit-BodyText $Report.Body ($script:BodyLimit - $head.Length - $tail.Length)) + "`n" + $tail
	}
}

# The PR Checklist section of the repository's PR template, so sync PRs never drift from it.
function Get-TemplateChecklist {
	$template = Get-Content (Join-Path $PSScriptRoot '../../.github/pull_request_template.md') -Raw -Encoding utf8
	$section = [regex]::Match($template, '(?ms)^## PR Checklist.*').Value
	if (-not $section) { throw 'The PR template has no "## PR Checklist" section.' }
	(($section -replace '(?s)<!--.*?-->', '') -replace '\r', '' -replace '\n{3,}', "`n`n").Trim()
}

function New-SyncPr {
	param(
		[Parameter(Mandatory)]$Area, [Parameter(Mandatory)][string]$TargetTag, [Parameter(Mandatory)]$Report, [Parameter(Mandatory)][int]$IssueNumber,
		# The agent stopped part-way: the branch holds partial work and the baseline has not moved.
		[switch]$Incomplete)
	$version = Get-TagVersion $TargetTag
	$complete = -not $Incomplete -and $Report.BuildPassed -and $Report.SkippedCount -eq 0
	$title = "fix($($Area.id)): Sync $($Area.title) with WinUI $version"
	if ($Incomplete) { $title = "[port incomplete] $title" }
	elseif (-not $Report.BuildPassed) { $title = "[build failing] $title" }
	$what = if ($Incomplete) {
		"**Incomplete port. Do not merge.** The port of **$($Area.title)** to WinUI ``$version`` did not finish; this branch holds the partial work. The sync baseline has not moved, so the next run continues the port here."
	}
	else { "Ports the upstream changes to **$($Area.title)** up to WinUI ``$version`` and moves its sync baseline." }
	$head = @(
		"**GitHub Issue:** $(if ($complete) { 'closes' } else { 'related to' }) #$IssueNumber"
		''
		(Get-SyncMarker $Area.id)
		''
		'## PR Type:'
		''
		'- [x] 🪟 WinUI port or alignment'
		''
		'## What changed? 🚀'
		''
		$what
		''
		"- Port build: **$(if ($Report.BuildPassed) { 'passed' } else { 'failed or not verified' })** (no tests were run)"
		"- Skipped items: **$($Report.SkippedCount)**$(if (-not $complete) { " — #$IssueNumber stays open to track what is left" })"
		''
		''
	) -join "`n"
	$tail = "`n" + (Get-TemplateChecklist)
	[pscustomobject]@{
		Title = $title
		Body  = $head + (Limit-BodyText $Report.Body ($script:BodyLimit - $head.Length - $tail.Length)) + "`n" + $tail
	}
}

function Get-CommitGroups {
	param([Parameter(Mandatory)]$Area, [Parameter(Mandatory)][string]$TargetTag, [string[]]$ChangedFiles = @(), [Parameter(Mandatory)][string]$ManifestRelativePath, [switch]$Incomplete)
	$version = Get-TagVersion $TargetTag
	$under = { param($file, $roots) [bool](@($roots) | Where-Object { $_ -and ($file -eq $_.Trim('/') -or $file.StartsWith("$($_.Trim('/'))/")) }) }
	$buckets = [ordered]@{ logic = @(); tests = @(); strings = @(); mirror = @(); manifest = @() }
	foreach ($file in @($ChangedFiles) | Where-Object { $_ } | Sort-Object) {
		$reports = "$(Split-Path $ManifestRelativePath)/reports/".Replace('\', '/')
		$kind = if ($file -eq $ManifestRelativePath -or $file.StartsWith("$ManifestRelativePath/") -or $file.StartsWith($reports)) { 'manifest' }
		elseif (@((Get-AreaMirror $Area) | ForEach-Object { $_.uno }) -contains $file) { 'mirror' }
		elseif (& $under $file @($Area.uno.strings)) { 'strings' }
		elseif (& $under $file @($Area.uno.tests)) { 'tests' }
		else { 'logic' }
		$buckets[$kind] += $file
	}
	$messages = @{
		logic    = "fix($($Area.id)): Sync $($Area.title) with WinUI $version"
		tests    = "test($($Area.id)): Sync $($Area.title) tests with WinUI $version"
		strings  = "chore($($Area.id)): Update $($Area.title) strings from WinUI $version"
		mirror   = "chore($($Area.id)): Copy $($Area.title) from WinUI $version"
		manifest = "chore($($Area.id)): Bump WinUI sync baseline to $version"
	}
	if ($Incomplete) {
		$messages.logic = "fix($($Area.id)): Partial sync of $($Area.title) with WinUI $version"
		$messages.tests = "test($($Area.id)): Partial sync of $($Area.title) tests with WinUI $version"
		$messages.manifest = "chore($($Area.id)): Record unfinished WinUI $version sync"
	}
	foreach ($kind in $buckets.Keys) {
		if ($buckets[$kind].Count -gt 0) { [pscustomobject]@{ Message = $messages[$kind]; Files = @($buckets[$kind]) } }
	}
}

#endregion

#region prompt

function Expand-SyncPrompt {
	param(
		[Parameter(Mandatory)][string]$TemplatePath,
		[Parameter(Mandatory)]$Area,
		[Parameter(Mandatory)][string]$TargetTag,
		[Parameter(Mandatory)][string]$TargetSha,
		# Clone used to resolve paths; -UpstreamDir is how the agent should refer to it.
		[Parameter(Mandatory)][string]$UpstreamRepo,
		[Parameter(Mandatory)][string]$UpstreamDir)
	$commands = foreach ($d in Get-AreaTreeDiffs -Area $Area -UpstreamRepo $UpstreamRepo -TargetSha $TargetSha) {
		$tail = if ($d.Exclude) { " -- . " + (($d.Exclude | ForEach-Object { "'$_'" }) -join ' ') } else { '' }
		if (-not $d.Base) { "      git -C $UpstreamDir show $($d.Target)   # new upstream file" }
		elseif (-not $d.Target) { "      git -C $UpstreamDir show $($d.Base)   # removed upstream" }
		else { "      git -C $UpstreamDir diff $($d.Base) $($d.Target)$tail" }
	}
	$list = { param($items) if (@($items).Count -gt 0) { (@($items) | ForEach-Object { "``$_``" }) -join ', ' } else { '_none_' } }
	$values = @{
		id            = $Area.id
		title         = $Area.title
		baseline      = $Area.baseline
		target_tag    = $TargetTag
		target_sha    = $TargetSha
		upstream_dir  = $UpstreamDir
		diff_commands = $commands -join "`n"
		uno_sources   = & $list $Area.uno.sources
		uno_tests     = & $list $Area.uno.tests
		mirror_files  = & $list @((Get-AreaMirror $Area) | ForEach-Object { $_.uno })
	}
	$text = (Get-Content -Raw -LiteralPath $TemplatePath) -replace "`r`n", "`n"
	$text = [regex]::Replace($text, '\{\{(\w+)\}\}', {
			param($m)
			$name = $m.Groups[1].Value
			if (-not $values.ContainsKey($name)) { throw "unknown placeholder {{$name}} in $TemplatePath" }
			[string]$values[$name]
		})
	$text
}

#endregion

#region branch and publish

# 'ok' only when the port job's result can be trusted for this area.
function Get-PortStatus {
	param([string]$ArtifactDir, [bool]$CodeChanged)
	$statusFile = if ($ArtifactDir) { Join-Path $ArtifactDir 'status.json' } else { $null }
	if (-not $statusFile -or -not (Test-Path -LiteralPath $statusFile)) { return 'missing' }
	$status = Get-Content -Raw -LiteralPath $statusFile | ConvertFrom-Json
	if ("$(Get-OptionalProperty $status 'conflict')" -eq 'true') { return 'conflict' }
	$agent = "$(Get-OptionalProperty $status 'agentOutcome')"
	# Not 'ok' means the port is partial. Publish-SyncArea shows a failed agent's work as an incomplete draft and drops the rest.
	if ($CodeChanged -and $agent -ne 'success') { return "agent $agent".Trim() }
	'ok'
}

# Returns the files a port patch may not contain. The port job filters too, but that job runs the agent;
# this check runs where the write token is.
function Test-SyncPatchPaths {
	param([string[]]$Files = @())
	@($Files | Where-Object { $_ } | Where-Object {
			-not $_.StartsWith('src/') -or
			$_ -match '(^|/)Strings/.+\.resw$' -or
			# Build inputs: they run or configure code on every later build.
			$_ -match '(^|/)(Directory\.[^/]+|global\.json|nuget\.config|\.editorconfig|\.globalconfig)$' -or
			$_ -match '\.(csproj|vbproj|fsproj|proj|shproj|projitems|props|targets|tasks|sln|slnf|slnx|rsp)$'
		})
}

function Invoke-ApplyPatch {
	param([Parameter(Mandatory)][string]$RepoRoot, [Parameter(Mandatory)][string]$PatchPath)
	if (-not (Test-Path -LiteralPath $PatchPath) -or (Get-Item -LiteralPath $PatchPath).Length -eq 0) { return $true }
	$head = Invoke-Git $RepoRoot @('rev-parse', 'HEAD')
	Invoke-Git $RepoRoot @('apply', '--index', '--binary', (Resolve-Path -LiteralPath $PatchPath).Path) -AllowExitCodes 1, 128 | Out-Null
	if ((Get-LastGitExitCode) -eq 0) { return $true }
	Invoke-Git $RepoRoot @('reset', '-q', '--hard', $head) | Out-Null
	$false
}

# Puts the working tree on the area's sync branch. Returns 'ready' or 'conflict'. Never pushes.
function Initialize-SyncBranch {
	param([Parameter(Mandatory)][string]$RepoRoot, [Parameter(Mandatory)][string]$Id, [Parameter(Mandatory)][string]$MasterSha, [switch]$HasOpenPr)
	$branch = Get-SyncBranchName $Id
	if (-not $HasOpenPr) {
		# No open PR: whatever is on the remote branch belongs to a closed PR and is not continued.
		Invoke-Git $RepoRoot @('checkout', '-q', '-B', $branch, $MasterSha) | Out-Null
		return 'ready'
	}
	Invoke-Git $RepoRoot @('checkout', '-q', '-B', $branch, "origin/$branch") | Out-Null
	$identity = @('-c', 'user.name=github-actions[bot]', '-c', 'user.email=41898282+github-actions[bot]@users.noreply.github.com')
	Invoke-Git $RepoRoot ($identity + @('merge', '-q', '--no-edit', $MasterSha)) -AllowExitCodes 1, 128 | Out-Null
	if ((Get-LastGitExitCode) -eq 0) { return 'ready' }
	Invoke-Git $RepoRoot @('merge', '--abort') -AllowExitCodes 1, 128 | Out-Null
	Invoke-Git $RepoRoot @('reset', '-q', '--hard', "origin/$branch") | Out-Null
	'conflict'
}

function Invoke-Gh {
	param([Parameter(Mandatory)][string[]]$GhArgs)
	$out = & gh @GhArgs
	if ($LASTEXITCODE -ne 0) { throw "gh $($GhArgs[0..1] -join ' ') failed ($LASTEXITCODE)" }
	$out
}

function Find-SyncIssue {
	param([Parameter(Mandatory)][string]$Id)
	$marker = Get-SyncMarker $Id
	$issues = Invoke-Gh @('issue', 'list', '--state', 'open', '--label', 'winui-sync', '--limit', '200', '--json', 'number,body') | ConvertFrom-Json
	$match = @($issues | Where-Object { "$($_.body)".Contains($marker) } | Sort-Object number)
	if ($match.Count -gt 0) { [int]$match[0].number } else { $null }
}

function Write-BodyFile {
	param([string]$Body)
	$file = Join-Path ([System.IO.Path]::GetTempPath()) "winui-sync-body-$([guid]::NewGuid().ToString('N')).md"
	[System.IO.File]::WriteAllText($file, $Body)
	$file
}

function New-GitHubIssue {
	param([string]$Title, [string]$Body)
	$url = Invoke-Gh @('issue', 'create', '--title', $Title, '--body-file', (Write-BodyFile $Body), '--label', 'winui-sync', '--label', 'kind/enhancement')
	[int](("$url".Trim() -split '/')[-1])
}

function Update-GitHubIssue {
	param([int]$Number, [string]$Title, [string]$Body)
	Invoke-Gh @('issue', 'edit', "$Number", '--title', $Title, '--body-file', (Write-BodyFile $Body)) | Out-Null
}

function New-GitHubPr {
	param([string]$Title, [string]$Body, [string]$Head, [string]$Base)
	$url = Invoke-Gh @('pr', 'create', '--draft', '--title', $Title, '--body-file', (Write-BodyFile $Body), '--head', $Head, '--base', $Base, '--label', 'winui-sync')
	[int](("$url".Trim() -split '/')[-1])
}

function Update-GitHubPr {
	param([int]$Number, [string]$Title, [string]$Body)
	Invoke-Gh @('pr', 'edit', "$Number", '--title', $Title, '--body-file', (Write-BodyFile $Body)) | Out-Null
}

function Add-GitHubPrComment {
	param([int]$Number, [string]$Body)
	Invoke-Gh @('pr', 'comment', "$Number", '--body-file', (Write-BodyFile $Body)) | Out-Null
}

function Push-SyncBranch {
	param([string]$RepoRoot, [string]$Branch, [switch]$ReplaceRemote)
	$pushArgs = @('push', '-q', 'origin', "HEAD:refs/heads/$Branch")
	if ($ReplaceRemote) { $pushArgs += '--force-with-lease' }
	Invoke-Git $RepoRoot $pushArgs | Out-Null
}

function Write-SyncSummary {
	param([string]$Line)
	if ($env:GITHUB_STEP_SUMMARY) { Add-Content -LiteralPath $env:GITHUB_STEP_SUMMARY -Value $Line }
	Write-Host $Line
}

# Applies one area's port result to its sync branch and creates or updates its issue and draft PR.
function Publish-SyncArea {
	param(
		[Parameter(Mandatory)][string]$RepoRoot,
		[Parameter(Mandatory)][string]$ManifestPath,
		[Parameter(Mandatory)][string]$Id,
		[Parameter(Mandatory)][string]$TargetTag,
		[Parameter(Mandatory)][string]$TargetSha,
		[Parameter(Mandatory)][string]$MasterSha,
		[Parameter(Mandatory)][string]$UpstreamRepo,
		[string]$PatchPath,
		[string]$ReportPath,
		[int]$PrNumber = 0,
		[bool]$CodeChanged = $false,
		[bool]$StringsChanged = $false,
		# 'ok' when the port job delivered its artifact; anything else means there is no patch to trust.
		[string]$PortStatus = 'ok',
		[string]$BaseBranch = 'master',
		[bool]$DryRun = $false)
	$branch = Get-SyncBranchName $Id
	$skip = {
		param($reason)
		Write-SyncSummary "- **$Id**: not published — $reason"
		if ($PrNumber -and -not $DryRun) { Add-GitHubPrComment -Number $PrNumber -Body "The WinUI sync run for ``$TargetTag`` could not update this PR: $reason" }
		[pscustomobject]@{ Outcome = "skipped: $reason"; IssueNumber = 0; PrNumber = $PrNumber }
	}

	# A failed agent (crash, spend cap) may leave real work behind; that is published as an incomplete draft.
	$incomplete = $CodeChanged -and $PortStatus -eq 'agent failure' -and $PatchPath -and (Test-Path -LiteralPath $PatchPath) -and (Get-Item -LiteralPath $PatchPath).Length -gt 0
	if ($CodeChanged -and $PortStatus -ne 'ok' -and -not $incomplete) { return & $skip "the port job did not deliver a result ($PortStatus)." }
	if ((Initialize-SyncBranch -RepoRoot $RepoRoot -Id $Id -MasterSha $MasterSha -HasOpenPr:([bool]$PrNumber)) -eq 'conflict') {
		return & $skip "merging the default branch into ``$branch`` conflicts. Resolve the conflict on the branch; the next run continues from there."
	}
	$area = Get-SyncArea -ManifestPath $ManifestPath -Id $Id
	if (-not $area) { return & $skip "area is not in the manifest on ``$branch``." }

	$report = [pscustomobject]@{ Valid = $true; BuildPassed = $true; SkippedCount = 0; Body = 'No upstream code changes in this range; translations only.' }
	if ($CodeChanged) {
		if ($incomplete) {
			# Nothing is counted as skipped here: the baseline stays, so the next run still sees every change.
			$report = [pscustomobject]@{
				Valid = $true; BuildPassed = $false; SkippedCount = 0
				Body  = "**This port did not finish.** The port agent failed or reached its spend cap before it was done, and it left no report. The branch holds whatever it had changed by then; that code is unreviewed and was not built. The sync baseline has not moved, so the next run continues from this branch."
			}
		}
		else { $report = Read-SyncReport -Path $ReportPath }
		if (-not $report.Valid) { return & $skip 'the port did not produce a well-formed report, so what it covered is unknown. The next run redoes the port.' }
		if (-not (Invoke-ApplyPatch -RepoRoot $RepoRoot -PatchPath $PatchPath)) {
			return & $skip 'the ported patch no longer applies to the branch. The next run redoes the port.'
		}
		$ported = @(Invoke-Git $RepoRoot @('diff', '--cached', '--name-only', '--no-renames', 'HEAD') | Where-Object { $_ })
		# Publishing would move the baseline past changes nobody ported.
		if ($ported.Count -eq 0 -and -not $report.BuildPassed) {
			return & $skip 'the port changed no files and its build did not pass, so nothing was ported. The next run redoes the port.'
		}
		$refused = @(Test-SyncPatchPaths -Files $ported)
		if ($refused.Count -gt 0) {
			Invoke-Git $RepoRoot @('reset', '-q', '--hard', 'HEAD') | Out-Null
			return & $skip "the ported patch touches files a port may not change: $(($refused | Select-Object -First 10) -join ', ')."
		}
	}

	$strings = $null
	if ($area.upstream.strings -and $area.uno.strings) {
		$strings = Sync-AreaStrings -UpstreamRepo $UpstreamRepo -Ref $TargetSha -UpstreamStrings $area.upstream.strings -UnoStrings (Join-Path $RepoRoot $area.uno.strings)
	}
	$copied = @(if (@(Get-AreaMirror $area).Count -gt 0) { Sync-AreaMirror -UpstreamRepo $UpstreamRepo -Ref $TargetSha -UnoRoot $RepoRoot -Mirror (Get-AreaMirror $area) })
	if ($copied.Count -gt 0) {
		$intro = if ($CodeChanged) { $report.Body.TrimEnd() } else { 'No upstream code to port in this range.' }
		$report.Body = "$intro`n`n$(Format-MirrorChanges -Copied $copied -Area $area)"
	}
	# From here on $report covers every run on this branch, not just this one.
	$report = Add-SyncRunReport -Path (Join-Path (Split-Path $ManifestPath) "reports/$Id.md") -Area $area -TargetTag $TargetTag -TargetSha $TargetSha -Report $report -Reset (-not $PrNumber)
	$issue = New-SyncIssue -Area $area -TargetTag $TargetTag -TargetSha $TargetSha -Report $report -StringsChanges $strings
	if (-not $incomplete) { Set-AreaBaseline -ManifestPath $ManifestPath -Id $Id -Sha $TargetSha }

	Invoke-Git $RepoRoot @('add', '-A') | Out-Null
	$changed = @(Invoke-Git $RepoRoot @('diff', '--cached', '--name-only', 'HEAD'))
	Invoke-Git $RepoRoot @('reset', '-q') | Out-Null
	$manifestRel = [System.IO.Path]::GetRelativePath((Resolve-Path -LiteralPath $RepoRoot).Path, (Resolve-Path -LiteralPath $ManifestPath).Path).Replace('\', '/')
	$identity = @('-c', 'user.name=github-actions[bot]', '-c', 'user.email=41898282+github-actions[bot]@users.noreply.github.com', '-c', 'commit.gpgsign=false')
	foreach ($group in Get-CommitGroups -Area $area -TargetTag $TargetTag -ChangedFiles $changed -ManifestRelativePath $manifestRel -Incomplete:$incomplete) {
		Invoke-Git $RepoRoot (@('add', '-A', '--') + $group.Files) | Out-Null
		Invoke-Git $RepoRoot ($identity + @('commit', '-q', '-m', $group.Message)) | Out-Null
	}

	if ($DryRun) {
		$pr = New-SyncPr -Area $area -TargetTag $TargetTag -Report $report -IssueNumber 0 -Incomplete:$incomplete
		return [pscustomobject]@{ Outcome = 'dry-run'; IssueNumber = 0; PrNumber = $PrNumber; IssueTitle = $issue.Title; IssueBody = $issue.Body; PrTitle = $pr.Title; PrBody = $pr.Body }
	}

	Push-SyncBranch -RepoRoot $RepoRoot -Branch $branch -ReplaceRemote:(-not $PrNumber)

	$issueNumber = Find-SyncIssue -Id $Id
	if ($issueNumber) { Update-GitHubIssue -Number $issueNumber -Title $issue.Title -Body $issue.Body }
	else { $issueNumber = New-GitHubIssue -Title $issue.Title -Body $issue.Body }

	$pr = New-SyncPr -Area $area -TargetTag $TargetTag -Report $report -IssueNumber $issueNumber -Incomplete:$incomplete
	if ($PrNumber) { Update-GitHubPr -Number $PrNumber -Title $pr.Title -Body $pr.Body }
	else { $PrNumber = New-GitHubPr -Title $pr.Title -Body $pr.Body -Head $branch -Base $BaseBranch }

	Write-SyncSummary "- **$Id**: $(if ($incomplete) { 'published as INCOMPLETE (the port agent failed)' } else { 'published' }) — issue #$issueNumber, PR #$PrNumber ($($pr.Title))"
	[pscustomobject]@{ Outcome = $(if ($incomplete) { 'published incomplete' } else { 'published' }); IssueNumber = $issueNumber; PrNumber = $PrNumber }
}

#endregion

#region port status headers

$script:PortStatusPattern = '^\s*//\s*Port status:\s*(.*?)\s*$'
$script:MirrorMarker = '1:1 mirror copy'

# Reads the port status at the top of a ported .cs file. The format is defined in
# .claude/skills/winui-port/SKILL.md. Kind is 'assessed', 'declaration', 'not assessed' (a port without
# a status) or 'none' (not a port).
function Read-PortStatusHeader {
	param([Parameter(Mandatory)][string]$Path, [int]$HeaderLines = 60)
	$lines = [string[]]((ConvertFrom-FileBytes ([System.IO.File]::ReadAllBytes($Path))).Text.Replace("`r`n", "`n") -split "`n" | Select-Object -First $HeaderLines)
	# Some headers sit below a generated banner or the usings. An indented line that far down only cites upstream.
	$isPort = (Find-MuxReferenceLine -Lines $lines) -ge 0 -or @($lines -match '^//\s*MUX Reference').Count -gt 0
	$found = @(0..($lines.Count - 1) | Where-Object { $lines[$_] -match $script:PortStatusPattern })
	$errors = [System.Collections.Generic.List[string]]::new()
	$result = [pscustomobject]@{
		Path = $Path; Kind = $(if ($isPort) { 'not assessed' } else { 'none' })
		Percent = $null; Total = 0; Exact = 0; Adapted = 0; Partial = 0; Missing = 0; Errors = $errors
	}
	if ($found.Count -eq 0) { return $result }
	if (-not $isPort) { $errors.Add('has a port status but no MUX Reference header') }
	if ($found.Count -gt 1) { $errors.Add('has more than one port status'); return $result }

	$status = [regex]::Match($lines[$found[0]], $script:PortStatusPattern).Groups[1].Value
	if ($status -eq 'declaration only') { $result.Kind = 'declaration'; return $result }
	$match = [regex]::Match($status, '^(\d+)% complete \((\d+) members?: (\d+ (?:exact|adapted|partial|missing)(?:, \d+ (?:exact|adapted|partial|missing))*)\)$')
	if (-not $match.Success -or [int]$match.Groups[2].Value -eq 0) { $errors.Add("port status cannot be read: '$status'"); return $result }

	$result.Kind = 'assessed'
	$result.Percent = [int]$match.Groups[1].Value
	$result.Total = [int]$match.Groups[2].Value
	foreach ($part in $match.Groups[3].Value -split ', ') {
		$count, $name = $part -split ' '
		$result.$name += [int]$count
	}
	$sum = $result.Exact + $result.Adapted + $result.Partial + $result.Missing
	if ($sum -ne $result.Total) { $errors.Add("port status says $($result.Total) members, but its counts add up to $sum"); return $result }
	$percent = Get-PortPercent $result
	if ($percent -ne $result.Percent) { $errors.Add("port status says $($result.Percent)%, but its counts give $percent%") }

	# The comment lines right below the status.
	$notes = @(for ($i = $found[0] + 1; $i -lt $lines.Count -and $lines[$i] -match '^\s*//'; $i++) { $lines[$i] })
	$hasNotes = @($notes -match '^\s*//\s*Uno differences:').Count -gt 0 -and @($notes -match '^\s*//\s*- ').Count -gt 0
	if ($result.Exact -lt $sum -and -not $hasNotes) { $errors.Add("members differ from WinUI, but no 'Uno differences:' list says how") }
	foreach ($name in 'partial', 'missing') {
		if ($hasNotes -and $result.$name -gt 0 -and @($notes -match "^\s*//\s*- \[$name\]").Count -eq 0) { $errors.Add("has $name members, but no '- [$name]' line") }
	}
	$result
}

# How complete a port is: a partial member counts half. Rounded down, so 100 always means nothing is missing.
function Get-PortPercent {
	param([Parameter(Mandatory)]$Counts)
	$total = $Counts.Exact + $Counts.Adapted + $Counts.Partial + $Counts.Missing
	if ($total -eq 0) { return $null }
	[int][math]::Floor((2 * ($Counts.Exact + $Counts.Adapted) + $Counts.Partial) * 100 / (2 * $total))
}

# Adds up the port status of an area's ported .cs sources and checks the headers of its mirrored files.
function Get-AreaPortStatus {
	param([Parameter(Mandatory)]$Area, [Parameter(Mandatory)][string]$UnoRoot)
	$errors = [System.Collections.Generic.List[string]]::new()
	$mirrored = @((Get-AreaMirror $Area) | ForEach-Object { $_.uno })
	$isMarked = {
		param($file)
		$lines = [string[]](Get-Content -LiteralPath $file -TotalCount 15)
		$index = if ($lines) { Find-MuxReferenceLine -Lines $lines } else { -1 }
		if ($index -lt 0) { return $null }
		$lines[$index].Contains($script:MirrorMarker)
	}
	foreach ($uno in $mirrored) {
		$path = Join-Path $UnoRoot $uno
		if ((Test-Path -LiteralPath $path) -and (& $isMarked $path) -eq $false) { $errors.Add("${uno}: mirrored by the sync, so its MUX Reference line should end with ', $script:MirrorMarker'") }
	}

	$roots = @($Area.uno.sources | ForEach-Object { Join-Path $UnoRoot $_ } | Where-Object { Test-Path -LiteralPath $_ })
	$files = @(if ($roots) { Get-ChildItem -LiteralPath $roots -Recurse -File -Include *.cs, *.xaml | Sort-Object FullName -Unique })
	$details = @(foreach ($file in $files) {
			$relative = [System.IO.Path]::GetRelativePath($UnoRoot, $file.FullName).Replace('\', '/')
			if ($mirrored -notcontains $relative -and (& $isMarked $file.FullName)) { $errors.Add("${relative}: says '$script:MirrorMarker', but is not listed under the area's mirror") }
			if ($file.Extension -ne '.cs') { continue }
			$status = Read-PortStatusHeader $file.FullName
			$status.Path = $relative
			foreach ($e in $status.Errors) { $errors.Add("${relative}: $e") }
			if ($status.Kind -ne 'none') { $status }
		})
	$result = [pscustomobject]@{
		Id = $Area.id; Files = $details.Count; Assessed = @($details | Where-Object Kind -NE 'not assessed').Count
		Percent = $null; Total = 0; Exact = 0; Adapted = 0; Partial = 0; Missing = 0; Details = $details; Errors = $errors
	}
	foreach ($d in $details) { foreach ($name in 'Total', 'Exact', 'Adapted', 'Partial', 'Missing') { $result.$name += $d.$name } }
	$result.Percent = Get-PortPercent $result
	$result
}

#endregion

Export-ModuleMember -Function *-*
