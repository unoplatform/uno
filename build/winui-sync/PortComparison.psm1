Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'

# Compares a C# port with its C++ source, member by member. It reads text, not syntax trees: good enough
# to point a reviewer at the members worth reading, not a proof that the rest is right.

$script:Noise = [regex]'(?s)//[^\n]*|/\*.*?\*/|"(?:\\.|[^"\\\n])*"|''(?:\\.|[^''\\\n]){1,8}'''
$script:Blank = [System.Text.RegularExpressions.MatchEvaluator] { param($m) $m.Value -replace '[^\n]', ' ' }
$script:Marker = '\b(Uno|UNO)\b|\bHAS_UNO'
$script:NotMethods = '^(if|for|while|switch|return|sizeof|catch|public|private|protected|internal|static|override|virtual|sealed|abstract|partial|async|new|unsafe|extern|readonly|required|_\w+_|__\w+|[A-Z][A-Z0-9_]+_?)$'
# COM and code generator plumbing that a C# port has no use for.
$script:Plumbing = '^(QueryInterfaceImpl|GetTrackerSource|OnReferenceTrackerWalk|GetRuntimeClassName|CreateInstance\w*|CreateActivationFactory_\w+|GetTypeIndex(Static)?|Event(Add|Remove)HandlerByIndex|Get\w+EventSourceNoRef|EnsureProperties|ClearProperties)$'
# WinUI's generated code only tells which properties and events exist; its bodies are plumbing.
$script:Accessor = '^(get|put|add|remove)_'

#region reading

# One state per line: 'on', 'uno' (only in Uno), 'off' (compiled out in Uno), 'debug' or 'directive'.
function Get-LineStates {
	param([string[]]$Lines)
	$stack = [System.Collections.Generic.List[string]]::new()
	$continued = $false
	foreach ($line in $Lines) {
		$isDirective = $continued -or $line -match '^\s*#'
		$continued = $isDirective -and $line.TrimEnd().EndsWith('\')
		if ($line -notmatch '^\s*#\s*(if|ifdef|ifndef|elif|else|endif)\b(.*)') {
			if ($isDirective) { 'directive' }
			elseif ($stack.Count -eq 0) { 'on' }
			elseif ($stack.Contains('off')) { 'off' }
			elseif ($stack.Contains('debug')) { 'debug' }
			elseif ($stack.Contains('uno')) { 'uno' }
			else { 'on' }
			continue
		}
		$keyword = $Matches[1]
		$condition = ($Matches[2] -replace '//.*').Trim()
		if ($keyword -like 'if*') { $stack.Add((Get-ConditionState $condition ($keyword -eq 'ifndef'))) }
		elseif ($stack.Count -gt 0) {
			$previous = $stack[$stack.Count - 1]
			$stack.RemoveAt($stack.Count - 1)
			if ($keyword -eq 'else') { $stack.Add((@{ on = 'on'; uno = 'off'; off = 'uno'; debug = 'on' }[$previous])) }
			elseif ($keyword -eq 'elif') { $stack.Add($(if ($previous -eq 'uno') { 'off' } else { Get-ConditionState $condition $false })) }
		}
		'directive'
	}
}

function Get-ConditionState {
	param([string]$Condition, [bool]$Negated)
	$uno = 'HAS_UNO|HAS_UNO_WINUI|__SKIA__|true'
	$other = 'false|0|WINAPPSDK|WINDOWS_WINUI|__ANDROID__|__IOS__|__TVOS__|__APPLE_UIKIT__|__WASM__'
	$state = switch -Regex ($Condition) {
		"^(!($uno)|$other)(\s*&&.*)?$" { 'off'; break }
		"^($uno|!($other))$" { 'uno'; break }
		'^(DEBUG|DBG|\w+_(DEBUG|DBG)|defined\s*\(?\s*(DBG|DEBUG)\s*\)?)$' { 'debug'; break }
		default { 'on' }
	}
	if (-not $Negated) { return $state }
	@{ on = 'on'; uno = 'off'; off = 'uno'; debug = 'on' }[$state]
}

# A file's text, its line states, and a same-length copy without comments, strings, directives and debug code.
function Read-PortFile {
	param([Parameter(Mandatory)]$File)
	$text = $File.Text.Replace("`r", '')
	$lines = $text.Split("`n")
	$states = @(Get-LineStates $lines)
	$codeLines = $script:Noise.Replace($text, $script:Blank).Split("`n")
	$starts = [int[]]::new($lines.Count)
	$offset = 0
	for ($i = 0; $i -lt $lines.Count; $i++) {
		$starts[$i] = $offset
		$offset += $lines[$i].Length + 1
		if ($states[$i] -in 'directive', 'debug') { $codeLines[$i] = ' ' * $lines[$i].Length }
	}
	[pscustomobject]@{ Path = $File.Path; Lines = $lines; CodeLines = $codeLines; Code = $codeLines -join "`n"; States = $states; Starts = $starts }
}

function Get-LineIndex {
	param([int[]]$Starts, [int]$Position)
	$i = [array]::BinarySearch($Starts, $Position)
	if ($i -ge 0) { $i } else { -$i - 2 }
}

# The index of the ';' that ends the statement at token <Index>, or -1 if its enclosing block ends first.
function Find-StatementEnd {
	param($Tokens, [int]$Index)
	$depth = 0
	for ($i = $Index; $i -lt $Tokens.Count; $i++) {
		switch ($Tokens[$i].Value) {
			{ $_ -in '(', '[', '{' } { $depth++; break }
			{ $_ -in ')', ']', '}' } { if (--$depth -lt 0) { return -1 }; break }
			';' { if ($depth -eq 0) { return $i } }
		}
	}
	-1
}

# The members of a file: @{ Type; Name; First; Last; HasBody }, lines counted from 0.
function Get-PortMembers {
	param([Parameter(Mandatory)]$Source, [Parameter(Mandatory)][ValidateSet('cpp', 'cs')][string]$Language, [System.Collections.Generic.List[string]]$Unreadable)
	$code = $Source.Code
	# Tokenize once: PowerShell on Windows scans every string argument of a .NET call for malware, so
	# passing a whole file to a regex per member takes most of the run.
	$tokens = [regex]::Matches($code, '[{}()\[\];]|=>')
	$closing = @{}
	$open = [System.Collections.Generic.Stack[int]]::new()
	for ($i = 0; $i -lt $tokens.Count; $i++) {
		if ($tokens[$i].Value -eq '{') { $open.Push($i) }
		elseif ($tokens[$i].Value -eq '}' -and $open.Count -gt 0) { $closing[$open.Pop()] = $i }
	}
	$types = [System.Collections.Generic.Stack[string]]::new()
	$position = 0
	$headStart = 0
	for ($index = 0; $index -lt $tokens.Count; $index++) {
		$m = $tokens[$index]
		if ($m.Value -notin '{', '}', ';' -and ($Language -eq 'cpp' -or $m.Value -ne '=>')) { continue }
		$position = $m.Index + $m.Length
		if ($m.Value -eq '}') { if ($types.Count -gt 0) { [void]$types.Pop() }; $headStart = $position; continue }

		# C++ declarations: only members with a body are compared.
		if ($Language -eq 'cpp' -and $m.Value -eq ';') { $headStart = $position; continue }

		$raw = $code.Substring($headStart, $m.Index - $headStart)
		$start = $headStart + $raw.Length - $raw.TrimStart().Length
		# Blanked comments leave long runs of spaces, which make the patterns below slow.
		$head = $raw.Trim() -replace '\s+', ' '
		if ($Language -eq 'cs') {
			while ($head -match '^\[(?>[^\[\]]+|\[(?<d>)|\](?<-d>))*(?(d)(?!))\]\s*') { $head = $head.Substring($Matches[0].Length) }
			$head = $head -replace '\bwhere\s+\w+\s*:[\s\S]*$'
		}
		else {
			$head = $head -replace '__declspec\s*\([^()]*(\([^()]*\))?[^()]*\)|\b(public|private|protected)\s*:(?!:)' -replace '^\s*template\s*<[^{;()]*?>\s*(?=\w)'
		}
		$head = $head.Trim()

		if ($m.Value -eq '{') {
			if ($head -match '^[^(=]*\b(namespace|extern)\b[^(=]*$') { $types.Push($(if ($types.Count) { $types.Peek() } else { '' })); $headStart = $position; continue }
			if ($head -match '^PARTIAL_CLASS\s*\(\s*(\w+)\s*\)') { $types.Push($Matches[1]); $headStart = $position; continue }
			if ($head -notmatch '\benum\b' -and $head -match '^(?:[\w\s]|<[^>]*>)*?\b(?:class|struct|interface|record)\s+(?:\w+\s+(?=(?!final\b|sealed\b)\w+\s*(?:final|sealed)?\s*(?::|$)))?((?!final\b|sealed\b)\w+)(?:\s*<[^{]*>)?\s*(?:final|sealed)?\s*(?:\([^{]*\)\s*)?(?::(?!:)[\s\S]*)?$') {
				$types.Push($Matches[1]); $headStart = $position; continue
			}
			if (-not $closing.ContainsKey($index)) {
				if ($null -ne $Unreadable) { $Unreadable.Add("$($Source.Path):$((Get-LineIndex $Source.Starts $m.Index) + 1)") }
				return
			}
			$index = $closing[$index]
			$position = $tokens[$index].Index + 1
			# Braces in a constructor's initializer list are not its body.
			if ($Language -eq 'cpp' -and $head -match '\)[^)]*?:(?!:)' -and $code.Substring($position, [Math]::Min(200, $code.Length - $position)) -match '^\s*[,{)]') { continue }
		}
		elseif ($m.Value -eq '=>') {
			$end = Find-StatementEnd $tokens ($index + 1)
			if ($end -lt 0) { $headStart = $position; continue }
			$index = $end
			$position = $tokens[$index].Index + 1
		}
		$headStart = $position

		# An initializer: nothing before the '=' means it follows a property's accessors.
		$bare = $head -replace '\((?>[^()]+|\((?<d>)|\)(?<-d>))*(?(d)(?!))\)', '()'
		$isInitializer = $bare -match '(?<![=!<>])=(?![=>])'
		if ($isInitializer -and $m.Value -eq '{') {
			$end = Find-StatementEnd $tokens ($index + 1)
			if ($end -ge 0) { $index = $end; $position = $tokens[$index].Index + 1; $headStart = $position }
		}
		if (-not $head -or $head.StartsWith('=')) { continue }

		$type = if ($types.Count) { $types.Peek() } else { '' }
		$name = $null
		if ($isInitializer) { if ($bare -match '(\w+)\s*(?:\[[^\]]*\]\s*)?=') { $name = $Matches[1] } }
		elseif ($Language -eq 'cpp' -and $head -match '(\w+)(?:<[^<>()]*>)?\s*::\s*(~?\w+)\s*\(') { $type = $Matches[1]; $name = $Matches[2] }
		else {
			foreach ($call in [regex]::Matches($head, '(~?\w+)(?:<[^<>()]*>)?\s*\(')) {
				if ($call.Groups[1].Value -cnotmatch $script:NotMethods) { $name = $call.Groups[1].Value; break }
			}
			if (-not $name -and $Language -eq 'cs' -and $bare -match '(\w+)\s*(?:\[[^\]]*\])?$') { $name = $Matches[1] }
		}
		if (-not $name) { continue }
		if ($Language -eq 'cpp' -and ($isInitializer -or $head -match '\boperator\b' -or $name.StartsWith('~') -or $name -match $script:Plumbing)) { continue }
		if ($Source.Path -match '\.g\.(cpp|h)$' -and $name -notmatch $script:Accessor) { continue }
		[pscustomobject]@{
			Type    = $type
			Name    = $name
			First   = Get-LineIndex $Source.Starts $start
			Last    = Get-LineIndex $Source.Starts ($position - 1)
			HasBody = $m.Value -ne ';'
			Start   = $start
			End     = $position
			Source  = $Source
		}
	}
}

#endregion

#region comparing

# The code of a member that runs in Uno.
function Get-ActiveCode {
	param($Member)
	$s = $Member.Source
	if ($Member.First -eq $Member.Last) { return $s.Code.Substring($Member.Start, $Member.End - $Member.Start) }
	(@(for ($i = $Member.First; $i -le $Member.Last; $i++) { if ($s.States[$i] -ne 'off') { $s.CodeLines[$i] } }) -join "`n")
}

function Get-Logic {
	param([string]$Code, [string]$Language)
	if ($Language -eq 'cpp') { $Code = $Code -replace '\bIFC\w*\s*\(', '(' -replace '\bif\s*\(\s*(SUCCEEDED|FAILED)\b', '(' }
	$count = { param($pattern) [regex]::Matches($Code, $pattern).Count }
	$numbers = @{}
	foreach ($n in [regex]::Matches($Code, '(?<![\w.])\d+(?:\.\d+)?(?=[fFuUlLdD]*\b)')) {
		$value = $n.Value -replace '\.0+$'
		if ($value -notin '0', '1') { $numbers[$value] = 1 + $numbers[$value] }
	}
	[pscustomobject]@{
		Counts  = [ordered]@{
			'if'   = (& $count '\bif\b') + (& $count '(?<![?\w<>\])])\s\?\s|(?<=[\w)\]])\s\?\s')
			'loop' = & $count '\b(for|foreach|while)\b'
			'case' = & $count '\bcase\b'
			'&&'   = & $count '(?<=\s)(?<!\bauto\s+)&&'
			'||'   = & $count '\|\|'
		}
		Numbers = $numbers
	}
}

function Compare-Logic {
	param($Upstream, $Uno)
	foreach ($key in $Upstream.Counts.Keys) {
		if ($Upstream.Counts[$key] -ne $Uno.Counts[$key]) { "$key $($Upstream.Counts[$key]) -> $($Uno.Counts[$key])" }
	}
	$gone = @($Upstream.Numbers.Keys | Where-Object { $Upstream.Numbers[$_] -ne $Uno.Numbers[$_] } | Sort-Object)
	$new = @($Uno.Numbers.Keys | Where-Object { -not $Upstream.Numbers.ContainsKey($_) } | Sort-Object)
	if ($gone) { "numbers in C++: $($gone -join ', ')" }
	if ($new) { "numbers only in C#: $($new -join ', ')" }
}

function Get-MatchName {
	param([string]$Name, [switch]$Loose)
	$n = $Name -creplace '^(get|put|set|add|remove)_'
	if ($Loose) { $n = $n -creplace '(Impl|NoRef|Protected|Internal|Static|Core)+$' -creplace '^(Get|Set|Is|Has)(?=[A-Z])' }
	$n.ToLowerInvariant()
}

function Get-Words {
	param([string]$Code)
	$words = [System.Collections.Generic.HashSet[string]]::new([StringComparer]::OrdinalIgnoreCase)
	foreach ($w in [regex]::Matches($Code, '[A-Za-z]\w{3,}')) { [void]$words.Add(($w.Value -creplace '^(get|put)_')) }
	, $words
}

# Whether a member carries a Uno marker: in it, or in the comments and attributes right above it.
function Test-Marked {
	param($Member)
	$s = $Member.Source
	if ((Split-Path $s.Path -Leaf) -match '\.uno\.cs$' -or $s.States[$Member.First] -eq 'uno') { return $true }
	$first = $Member.First
	while ($first -gt 0 -and $s.Lines[$first - 1] -match '^\s*(//|\[)') { $first-- }
	($s.Lines[$first..$Member.Last] -join "`n") -cmatch $script:Marker
}

<#
.SYNOPSIS
Compares upstream C++ files with the Uno C# files they were ported to. Both are lists of @{ Path; Text }.
.DESCRIPTION
Each upstream method gets one Status: 'same' (as many branches, loops and conditions, and the same numbers),
'marked' or 'differs' (not the same, with or without a Uno marker), 'off' (compiled out) or 'missing'.
Methods are matched by name within their type, so a member of another type never hides a missing one. Free
functions may be in any type. An .idl file only tells which members are not Uno's own.
#>
function Compare-Port {
	param([Parameter(Mandatory)][AllowEmptyCollection()][object[]]$Upstream, [Parameter(Mandatory)][AllowEmptyCollection()][object[]]$Uno)
	$unreadable = [System.Collections.Generic.List[string]]::new()
	$unoSources = @($Uno | ForEach-Object { Read-PortFile $_ })
	$unoMembers = @($unoSources | ForEach-Object { Get-PortMembers -Source $_ -Language cs -Unreadable $unreadable })
	$upstreamSources = @($Upstream | Where-Object Path -NotLike '*.idl' | ForEach-Object { Read-PortFile $_ })

	$index = @{}
	$unoTypes = @{}
	foreach ($member in $unoMembers) {
		$type = $member.Type.ToLowerInvariant()
		$unoTypes[$type] = $true
		foreach ($key in "$type|$(Get-MatchName $member.Name)", "$type|~$(Get-MatchName $member.Name -Loose)", "*|$(Get-MatchName $member.Name)") {
			if (-not $index.ContainsKey($key)) { $index[$key] = [System.Collections.Generic.List[object]]::new() }
			$index[$key].Add($member)
		}
	}
	foreach ($s in $unoSources) { foreach ($t in [regex]::Matches($s.Code, '\b(?:class|struct|interface|record)\s+(\w+)')) { $unoTypes[$t.Groups[1].Value.ToLowerInvariant()] = $true } }

	$known = [System.Collections.Generic.HashSet[string]]::new()
	foreach ($text in @($upstreamSources | ForEach-Object Code) + @($Upstream | Where-Object Path -Like '*.idl' | ForEach-Object { $script:Noise.Replace($_.Text, $script:Blank) })) {
		foreach ($w in [regex]::Matches($text, '\w+')) { [void]$known.Add((Get-MatchName $w.Value -Loose)) }
	}
	$isKnown = {
		param($name)
		$known.Contains((Get-MatchName $name -Loose)) -or
		$known.Contains((Get-MatchName ($name -creplace '^On(?=\w+PropertyChanged$)' -creplace '(PropertyChanged|Property|DefaultValue)$') -Loose))
	}
	$methods = @(foreach ($source in $upstreamSources) {
			foreach ($method in Get-PortMembers -Source $source -Language cpp -Unreadable $unreadable) {
				$isAccessor = $method.Name -match $script:Accessor
				$typeNames = @($method.Type; $method.Type -creplace '^C(?=[A-Z][a-z])'; $method.Type -creplace '(Factory|Generated)$') | ForEach-Object ToLowerInvariant
				$type = if ($method.Type) { $typeNames | Where-Object { $unoTypes.ContainsKey($_) } | Select-Object -First 1 } else { '*' }
				$name = if ($method.Name -ceq $method.Type) { "$type" } else { $method.Name }
				$candidates = @()
				if ($type) {
					$keys = @("$type|$(Get-MatchName $name)", "$type|~$(Get-MatchName $name -Loose)")
					# [GeneratedDependencyProperty] declares XProperty for a property X.
					if ($isAccessor) { $keys += "$type|$((Get-MatchName $name) -replace 'property$')" }
					foreach ($key in $keys) {
						if ($index.ContainsKey($key)) { $candidates = @($index[$key]); break }
					}
				}
				# C# has an implicit constructor where C++ spells out an empty one.
				if ($candidates.Count -eq 0 -and $method.Name -ceq $method.Type -and $source.Code.Substring($method.Start, $method.End - $method.Start) -match '\{\s*\}$') { continue }
				$status = 'missing'; $detail = ''; $match = $null
				if ($candidates.Count -gt 0) {
					$code = Get-ActiveCode $method
					$match = $candidates[0]
					if ($candidates.Count -gt 1) {
						$words = Get-Words $code
						$match = $candidates | Sort-Object -Descending -Stable {
							$other = Get-Words $_.Source.Code.Substring($_.Start, $_.End - $_.Start)
							$common = @($words | Where-Object { $other.Contains($_) }).Count
							$common / [Math]::Max(1, $words.Count + $other.Count - $common)
						} | Select-Object -First 1
					}
					if ($match.Source.States[$match.First] -eq 'off') { $status = 'off' }
					elseif ($isAccessor -and (-not $match.HasBody -or $source.Path -match '\.g\.(cpp|h)$' -or $method.Name -match '^(add|remove)_')) { $status = 'same' }
					else {
						$detail = @(Compare-Logic (Get-Logic $code 'cpp') (Get-Logic (Get-ActiveCode $match) 'cs')) -join '; '
						$status = if (-not $detail) { 'same' } elseif (Test-Marked $match) { 'marked' } else { 'differs' }
					}
				}
				[pscustomobject]@{
					File        = $source.Path
					Type        = $method.Type
					HasUnoType  = [bool]$type
					Name        = if ($method.Type) { "$($method.Type)::$($method.Name)" } else { $method.Name }
					Line        = $method.First + 1
					Lines       = $method.Last - $method.First + 1
					Status      = $status
					Detail      = $detail
					UnoLocation = if ($match) { "$($match.Source.Path):$($match.First + 1)" } else { '' }
				}
			}
		})

	$unoOnly = @($unoMembers | Where-Object { $_.HasBody -and $_.Source.States[$_.First] -ne 'off' -and -not (& $isKnown $_.Name) })
	$files = @(foreach ($s in $unoSources) {
			$isUnoFile = (Split-Path $s.Path -Leaf) -match '\.uno\.cs$'
			$own = [System.Collections.Generic.HashSet[int]]::new()
			foreach ($member in $unoOnly) { if ([object]::ReferenceEquals($member.Source, $s)) { for ($i = $member.First; $i -le $member.Last; $i++) { [void]$own.Add($i) } } }
			$lines = 0; $unoLines = 0; $offLines = 0
			for ($i = 0; $i -lt $s.CodeLines.Count; $i++) {
				if ($s.States[$i] -in 'directive', 'debug' -or $s.CodeLines[$i] -notmatch '[^\s{}]' -or $s.CodeLines[$i] -match '^\s*(using|namespace)\b[^(]*;') { continue }
				if ($s.States[$i] -eq 'off') { $offLines++; continue }
				$lines++
				if ($isUnoFile -or $s.States[$i] -eq 'uno' -or $own.Contains($i)) { $unoLines++ }
			}
			[pscustomobject]@{ File = $s.Path; Lines = $lines; UnoLines = $unoLines; OffLines = $offLines; Markers = @($s.Lines | Where-Object { $_ -cmatch '//.*\b(Uno|UNO)\b' }).Count }
		})
	[pscustomobject]@{
		Methods       = $methods
		UpstreamFiles = @($upstreamSources | ForEach-Object Path)
		UnoFiles      = $files
		UnoOnly       = @($unoOnly | Where-Object { -not (Test-Marked $_) } | ForEach-Object {
				[pscustomobject]@{ Name = "$($_.Type).$($_.Name)"; Location = "$($_.Source.Path):$($_.First + 1)"; Lines = $_.Last - $_.First + 1 }
			})
		Unreadable    = @($unreadable)
	}
}

#endregion

#region areas and report

# The C++ files an area maps at <Ref>, without its tests and strings: @{ Path; Text }, paths as in the manifest.
function Get-AreaUpstreamCode {
	param([Parameter(Mandatory)]$Area, [Parameter(Mandatory)][string]$UpstreamRepo, [Parameter(Mandatory)][string]$Ref)
	$sources = @($Area.upstream.sources | ForEach-Object { $_.Trim('/') })
	if ($sources.Count -eq 0) { return }
	# Same lookup as Resolve-UpstreamPath, in one git call: an area can list well over a hundred files.
	$found = @(Invoke-Git $UpstreamRepo (@('-c', 'core.quotePath=false', 'ls-tree', '--name-only', $Ref, '--') + @($sources | ForEach-Object { $_; "src/$_" })))
	$roots = @(foreach ($path in $sources) {
			if ($found -contains $path) { $path }
			elseif ($found -contains "src/$path") { "src/$path" }
			else { throw "area '$($Area.id)': upstream path '$path' not found at $Ref" }
		})
	$skip = @(@($Area.upstream.tests) + @($Area.upstream.strings) | Where-Object { $_ } | ForEach-Object { $_.Trim('/') })
	$tmp = New-TempDirectory
	try {
		$zip = Join-Path $tmp 'code.zip'
		Invoke-Git $UpstreamRepo (@('-c', 'core.autocrlf=false', 'archive', '--format=zip', '-o', $zip, $Ref, '--') + $roots) | Out-Null
		$dir = Join-Path $tmp 'code'
		Expand-Archive -LiteralPath $zip -DestinationPath $dir
		foreach ($file in Get-ChildItem -LiteralPath $dir -Recurse -File | Where-Object Extension -In '.cpp', '.h', '.idl' | Sort-Object FullName) {
			$path = [System.IO.Path]::GetRelativePath($dir, $file.FullName).Replace('\', '/') -replace '^src/'
			if ($path -match '/InteractionTests/' -or @($skip | Where-Object { $path -eq $_ -or $path.StartsWith("$_/") }).Count -gt 0) { continue }
			[pscustomobject]@{ Path = $path; Text = [System.IO.File]::ReadAllText($file.FullName) }
		}
	}
	finally {
		Remove-Item -Recurse -Force -LiteralPath $tmp -ErrorAction SilentlyContinue
	}
}

function Get-AreaUnoCode {
	param([Parameter(Mandatory)]$Area, [Parameter(Mandatory)][string]$UnoRoot)
	$tests = @($Area.uno.tests | ForEach-Object { $_.Trim('/') })
	$seen = @{}
	foreach ($source in $Area.uno.sources) {
		$full = Join-Path $UnoRoot $source
		if (-not (Test-Path -LiteralPath $full)) { throw "area '$($Area.id)': Uno path '$source' does not exist" }
		foreach ($file in Get-ChildItem -LiteralPath $full -Recurse -File | Where-Object Extension -EQ '.cs' | Sort-Object FullName) {
			$path = [System.IO.Path]::GetRelativePath($UnoRoot, $file.FullName).Replace('\', '/')
			if ($seen[$path] -or @($tests | Where-Object { $path -eq $_ -or $path.StartsWith("$_/") }).Count -gt 0) { continue }
			$seen[$path] = $true
			[pscustomobject]@{ Path = $path; Text = [System.IO.File]::ReadAllText($file.FullName) }
		}
	}
}

function Format-PortComparison {
	param([Parameter(Mandatory)]$Comparison, [Parameter(Mandatory)][string]$Title, [Parameter(Mandatory)][string]$Tag)
	$leaf = { param($path) $path -replace '^.*/' }
	$count = { param($methods, $status) @($methods | Where-Object Status -EQ $status).Count }
	"# $Title compared with $Tag"
	''
	'| Upstream file | Methods | Same logic | Differs, marked | Differs, unmarked | Compiled out | Missing |'
	'|---|---:|---:|---:|---:|---:|---:|'
	foreach ($file in $Comparison.UpstreamFiles) {
		$m = @($Comparison.Methods | Where-Object File -EQ $file)
		if ($m.Count -gt 0) { "| ``$(& $leaf $file)`` | $($m.Count) | $(& $count $m 'same') | $(& $count $m 'marked') | $(& $count $m 'differs') | $(& $count $m 'off') | $(& $count $m 'missing') |" }
	}
	foreach ($section in @(
			@{ Status = 'missing'; Title = 'Missing'; Note = 'No member with this name in the same type: not ported, renamed, or in a Uno file the area does not map.' }
			@{ Status = 'differs'; Title = 'Differs, unmarked'; Note = 'Counts are C++ -> C#. Often a harmless rewrite; read each one.' }
			@{ Status = 'off'; Title = 'Compiled out'; Note = 'Ported, but excluded from the build.' }
			@{ Status = 'marked'; Title = 'Differs, marked'; Note = 'Carries a Uno marker.' })) {
		$found = @($Comparison.Methods | Where-Object Status -EQ $section.Status)
		if ($found.Count -eq 0) { continue }
		''
		"## $($section.Title) ($($found.Count))"
		''
		$section.Note
		''
		# A type Uno does not have at all is one finding, not one per method.
		foreach ($g in $found | Where-Object { -not $_.HasUnoType } | Group-Object File, Type) {
			"- whole type ``$($g.Group[0].Type)``, $($g.Count) method$(if ($g.Count -ne 1) { 's' }) (``$(& $leaf $g.Group[0].File)``)"
		}
		foreach ($m in $found | Where-Object HasUnoType) {
			$to = if ($m.UnoLocation) { " -> ``$(& $leaf $m.UnoLocation)``" } else { '' }
			$detail = if ($m.Detail) { ": $($m.Detail)" } else { '' }
			"- ``$($m.Name)`` (``$(& $leaf $m.File):$($m.Line)``, $($m.Lines) line$(if ($m.Lines -ne 1) { 's' }))$to$detail"
		}
	}
	''
	'## Uno-specific code'
	''
	'| Uno file | Lines | Uno-only | Compiled out | Uno comments |'
	'|---|---:|---:|---:|---:|'
	foreach ($f in $Comparison.UnoFiles) { "| ``$(& $leaf $f.File)`` | $($f.Lines) | $($f.UnoLines) | $($f.OffLines) | $($f.Markers) |" }
	if ($Comparison.UnoOnly.Count -gt 0) {
		''
		"### Uno-only members without a marker ($($Comparison.UnoOnly.Count))"
		''
		foreach ($m in $Comparison.UnoOnly) { "- ``$($m.Name)`` (``$(& $leaf $m.Location)``, $($m.Lines) line$(if ($m.Lines -ne 1) { 's' }))" }
	}
	if ($Comparison.Unreadable.Count -gt 0) {
		''
		'## Not read to the end'
		''
		'Unbalanced braces, usually from `#if` branches. Everything after these lines was skipped, so review it by hand.'
		''
		foreach ($u in $Comparison.Unreadable) { "- ``$u``" }
	}
}

#endregion

Export-ModuleMember -Function Compare-Port, Get-AreaUpstreamCode, Get-AreaUnoCode, Format-PortComparison
