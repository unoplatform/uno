#!/usr/bin/env pwsh
<#
.SYNOPSIS
    Fails a pull request build that produces a package ID nuget.org doesn't know yet.

.DESCRIPTION
    The master nuget.org push can't create new package IDs (its API key only pushes new versions),
    and it stops before pushing anything when it meets one. Catching the new ID on the pull request
    keeps it from stopping every master push after the merge.
    A package that can't be checked (nuget.org unreachable) only raises a warning.

.PARAMETER PackagesPath
    Folder searched recursively for the built .nupkg files.
#>
param(
    [Parameter(Mandatory)]
    [string]$PackagesPath
)

$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName System.IO.Compression.FileSystem

$http = [System.Net.Http.HttpClient]::new()

# Returns $true (listed), $false (404) or $null (couldn't tell).
function Test-NuGetOrgId([string]$id) {
    $url = "https://api.nuget.org/v3-flatcontainer/$($id.ToLowerInvariant())/index.json"
    for ($attempt = 1; $attempt -le 3; $attempt++) {
        try {
            $response = $http.GetAsync($url).GetAwaiter().GetResult()
            if ($response.StatusCode -eq [System.Net.HttpStatusCode]::NotFound) { return $false }
            if ($response.IsSuccessStatusCode) { return $true }
            if ([int]$response.StatusCode -lt 500 -and [int]$response.StatusCode -ne 429) { break }
        }
        catch { }
        Start-Sleep -Seconds 5
    }
    return $null
}

$packages = Get-ChildItem $PackagesPath -Recurse -Filter *.nupkg | Where-Object { $_.Name -notlike '*.symbols.nupkg' }
if (-not $packages) { throw "No .nupkg file under $PackagesPath." }

$new = @()
foreach ($package in $packages) {
    $zip = [System.IO.Compression.ZipFile]::OpenRead($package.FullName)
    try {
        $nuspec = $zip.Entries | Where-Object { $_.FullName -eq $_.Name -and $_.Name -like '*.nuspec' } | Select-Object -First 1
        if (-not $nuspec) { throw "No .nuspec at the root of $($package.FullName)." }
        $reader = [System.IO.StreamReader]::new($nuspec.Open())
        try { $id = ([xml]$reader.ReadToEnd()).package.metadata.id }
        finally { $reader.Dispose() }
    }
    finally { $zip.Dispose() }

    $listed = Test-NuGetOrgId $id
    if ($null -eq $listed) {
        Write-Host "##vso[task.logissue type=warning]Couldn't check $id on nuget.org."
    }
    elseif (-not $listed) {
        $new += [pscustomobject]@{ Id = $id; File = $package.Name }
    }
}

if (-not $new) {
    Write-Host "All $($packages.Count) package IDs are already on nuget.org."
    exit 0
}

foreach ($package in $new) {
    Write-Host "##vso[task.logissue type=error]New package $($package.Id) isn't on nuget.org yet. CI can't create package IDs, so after this merges every master build would stop before its nuget.org push. Before merging, a unoplatform owner uploads $($package.File) from this build's nuget-packages artifact at https://www.nuget.org/packages/manage/upload (it only has to reserve the ID: unlist that version once it's validated), checks that the 'nuget.org uno packages' API key's glob covers the ID, then re-runs this job."
}
exit 1
