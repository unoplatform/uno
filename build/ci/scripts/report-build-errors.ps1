<#
.SYNOPSIS
    Turns the MSBuild errors recorded in binlogs into Azure Pipelines error annotations.

.DESCRIPTION
    A `dotnet build` run from a script step only fails with "PowerShell exited with code '1'": the
    compiler errors stay in the log, and the GitHub check shows nothing useful. Run this after such a
    step fails: it replays each binlog under -Path into an errors-only file log and prints one
    `##vso[task.logissue type=error]` per distinct error (the same error from several TFMs or
    projects is reported once), at most -MaxErrors of them.

    Outside Azure Pipelines (no TF_BUILD) it prints the errors as plain text instead.
#>
param(
	[Parameter(Mandatory)]
	[string] $Path,
	[int] $MaxErrors = 20
)

$ErrorActionPreference = 'Stop'

$isAzurePipelines = $env:TF_BUILD -eq 'True'
$sourcesDirectory = if ($env:BUILD_SOURCESDIRECTORY) { $env:BUILD_SOURCESDIRECTORY } else { (Get-Location).Path }

function Format-Property([string] $value)
{
	$value.Replace('%', '%AZP25').Replace(';', '%3B').Replace("`r", '%0D').Replace("`n", '%0A').Replace(']', '%5D')
}

function Format-Message([string] $value)
{
	$value.Replace('%', '%AZP25').Replace("`r", '%0D').Replace("`n", '%0A')
}

$binlogs = @(Get-ChildItem -Path $Path -Filter *.binlog -Recurse -File -ErrorAction SilentlyContinue)
if ($binlogs.Count -eq 0)
{
	Write-Host "No binlog found under '$Path'."
	return
}

# path(line,col[,endLine,endCol]): error CODE: message [project::TargetFramework=...]
$located = '^(?<file>.+?)\((?<line>\d+)(?:,(?<col>\d+))?(?:,\d+,\d+)?\)\s*:\s*error\s+(?<code>[^:\s]*)\s*:\s*(?<msg>.*?)(?:\s+\[[^\]]+\])?$'
# file-less: path : error CODE: message [project]   or   error CODE: message
$unlocated = '^(?:(?<file>.+?)\s*:\s*)?error\s+(?<code>[^:\s]*)\s*:\s*(?<msg>.*?)(?:\s+\[[^\]]+\])?$'

$errors = [System.Collections.Generic.List[object]]::new()
$seen = [System.Collections.Generic.HashSet[string]]::new()

foreach ($binlog in $binlogs)
{
	$errorLog = Join-Path ([System.IO.Path]::GetTempPath()) "build-errors-$([guid]::NewGuid().ToString('N')).log"
	try
	{
		# Replaying a binlog needs no build, only MSBuild's loggers.
		& dotnet msbuild $binlog.FullName -nologo -noconlog "-flp:errorsonly;logfile=$errorLog;encoding=utf-8" | Out-Null
		if (-not (Test-Path $errorLog))
		{
			Write-Host "Could not replay '$($binlog.FullName)'."
			continue
		}

		foreach ($line in Get-Content $errorLog -Encoding utf8)
		{
			# Replayed lines carry an MSBuild node prefix, e.g. "1:16>".
			$line = ($line -replace '^\s*\d+(?::\d+)?>', '').Trim()
			if (-not $line)
			{
				continue
			}

			$entry = $null
			if ($line -match $located)
			{
				$entry = [pscustomobject]@{ File = $Matches.file; Line = $Matches.line; Column = $Matches.col; Code = $Matches.code; Message = $Matches.msg }
			}
			elseif ($line -match $unlocated)
			{
				$entry = [pscustomobject]@{ File = $Matches.file; Line = $null; Column = $null; Code = $Matches.code; Message = $Matches.msg }
			}
			else
			{
				$entry = [pscustomobject]@{ File = $null; Line = $null; Column = $null; Code = $null; Message = $line }
			}

			if ($entry.File)
			{
				$full = $entry.File.Trim()
				if ($full.StartsWith($sourcesDirectory, [StringComparison]::OrdinalIgnoreCase))
				{
					$full = $full.Substring($sourcesDirectory.Length).TrimStart('/', '\')
				}

				$entry.File = $full.Replace('\', '/')
			}

			if ($seen.Add("$($entry.File)|$($entry.Line)|$($entry.Column)|$($entry.Code)|$($entry.Message)"))
			{
				$errors.Add($entry)
			}
		}
	}
	finally
	{
		Remove-Item $errorLog -ErrorAction SilentlyContinue
	}
}

if ($errors.Count -eq 0)
{
	Write-Host "No MSBuild error found in $($binlogs.Count) binlog(s)."
	return
}

foreach ($entry in ($errors | Select-Object -First $MaxErrors))
{
	$location = if ($entry.File)
	{
		if ($entry.Line) { "$($entry.File)($($entry.Line)$(if ($entry.Column) { ",$($entry.Column)" })): " } else { "$($entry.File): " }
	}
	$code = if ($entry.Code) { "$($entry.Code): " }
	$text = "$location$code$($entry.Message)"

	if (-not $isAzurePipelines)
	{
		Write-Host "error: $text"
		continue
	}

	$properties = @('type=error')
	if ($entry.File) { $properties += "sourcepath=$(Format-Property $entry.File)" }
	if ($entry.Line) { $properties += "linenumber=$($entry.Line)" }
	if ($entry.Column) { $properties += "columnnumber=$($entry.Column)" }
	if ($entry.Code) { $properties += "code=$(Format-Property $entry.Code)" }

	Write-Host "##vso[task.logissue $($properties -join ';')]$(Format-Message $text)"
}

if ($errors.Count -gt $MaxErrors)
{
	$more = "$($errors.Count - $MaxErrors) more build error(s); see the build log or the binlog artifact."
	if ($isAzurePipelines) { Write-Host "##vso[task.logissue type=error]$more" } else { Write-Host "error: $more" }
}
