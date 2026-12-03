#requires -Version 7.0
<#
.SYNOPSIS
  Downloads a file from SamplesApp.Uwp's LocalState on the Xbox (e.g. input-trace.log, uno.log) without
  touching the running app.

.EXAMPLE
  .\get-xbox-file.ps1 -XboxIp 192.0.2.10 -Name input-trace.log
#>
param(
    [Parameter(Mandatory)] [string] $XboxIp,
    [Parameter(Mandatory)] [string] $Name,
    [int] $Port = 11443,
    [string] $OutDir = "$PSScriptRoot\shots",
    [string] $PackageName = 'UnoPlatform.SamplesApp.Uwp'
)
$ErrorActionPreference = 'Stop'
$base = "https://${XboxIp}:$Port"
$jar = Join-Path ([IO.Path]::GetTempPath()) "wdp-$([guid]::NewGuid()).jar"

curl.exe -sk -c $jar "$base/api/os/info" | Out-Null
$csrf = (Get-Content $jar | Where-Object { $_ -match 'CSRF-Token' } | Select-Object -First 1) -split "`t" | Select-Object -Last 1
Remove-Item $jar -ErrorAction SilentlyContinue
if (-not $csrf) { throw 'No CSRF-Token cookie from the console. Is Device Portal on?' }
$auth = @('-H', "X-CSRF-Token: $csrf", '-H', "Cookie: CSRF-Token=$csrf")

$pkg = ((curl.exe -sk @auth "$base/api/app/packagemanager/packages") | ConvertFrom-Json).InstalledPackages |
    Where-Object { $_.PackageFullName -like "${PackageName}_*" } | Select-Object -First 1
if (-not $pkg) { throw "$PackageName isn't installed" }

New-Item -ItemType Directory -Force $OutDir | Out-Null
$out = Join-Path $OutDir $Name
$localState = "knownfolderid=LocalAppData&packagefullname=$([uri]::EscapeDataString($pkg.PackageFullName))&path=%5CLocalState"
$code = curl.exe -sk @auth -o $out -w '%{http_code}' "$base/api/filesystem/apps/file?$localState&filename=$([uri]::EscapeDataString($Name))"
if ($code -ne '200') { throw "HTTP $code for $Name" }
Write-Host $out
