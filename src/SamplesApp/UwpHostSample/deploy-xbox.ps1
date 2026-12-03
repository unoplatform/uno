#requires -Version 7.0
<#
.SYNOPSIS
  Deploys the UWP host sample to an Xbox in Developer Mode through Windows Device Portal (curl.exe flow),
  launches it and saves a screenshot to shots\.

.EXAMPLE
  .\deploy-xbox.ps1 -XboxIp 192.168.11.209
#>
param(
    [Parameter(Mandatory)] [string] $XboxIp,
    [int] $Port = 11443,
    [string] $PackageDir,
    [string] $OutDir = "$PSScriptRoot\shots",
    [int] $LaunchWaitSeconds = 15
)
$ErrorActionPreference = 'Stop'
$base = "https://${XboxIp}:$Port"
$jar = Join-Path ([IO.Path]::GetTempPath()) "wdp-$([guid]::NewGuid()).jar"

function ConvertTo-B64([string] $s) { [Convert]::ToBase64String([Text.Encoding]::UTF8.GetBytes($s)) }

# WDP wants the CSRF cookie echoed back as both a cookie and an X-CSRF-Token header.
curl.exe -sk -c $jar "$base/api/os/info" | Out-Null
$csrf = (Get-Content $jar | Where-Object { $_ -match 'CSRF-Token' } | Select-Object -First 1) -split "`t" | Select-Object -Last 1
if (-not $csrf) { throw 'No CSRF-Token cookie from the console. Is Device Portal on?' }
$auth = @('-H', "X-CSRF-Token: $csrf", '-H', "Cookie: CSRF-Token=$csrf")

function Invoke-Wdp([string[]] $CurlArgs) { curl.exe -sk @auth @CurlArgs }

if (-not $PackageDir) {
    $PackageDir = (Get-ChildItem "$PSScriptRoot\AppPackages" -Directory -Filter 'UwpHostSample_*_x64_Test' |
        Sort-Object LastWriteTime | Select-Object -Last 1).FullName
}
$msix = Get-ChildItem $PackageDir -Filter '*.msix' | Select-Object -First 1
if (-not $msix) { throw "No .msix in $PackageDir. Run build-local.ps1 -Msix first." }
Write-Host "Uploading $($msix.Name)..."

$code = curl.exe -sk -o NUL -w '%{http_code}' @auth -F "$($msix.Name)=@$($msix.FullName)" "$base/api/app/packagemanager/package?package=$([uri]::EscapeDataString($msix.Name))"
if ($code -notin '200', '202') { throw "Upload failed: HTTP $code" }

$deadline = (Get-Date).AddMinutes(5)
while ($true) {
    Start-Sleep -Seconds 2
    $tmp = New-TemporaryFile
    $status = curl.exe -sk -o $tmp -w '%{http_code}' @auth "$base/api/app/packagemanager/state"
    $body = Get-Content $tmp -Raw; Remove-Item $tmp
    if ($status -eq '200' -and $body) {
        $result = $body | ConvertFrom-Json
        if ($result.Success -eq $false -or ($result.Code -and $result.Code -ne 0)) { throw "Install failed: $($result.CodeText) $($result.Reason)" }
        Write-Host "Install finished: $($result.CodeText)"
        break
    }
    if ((Get-Date) -gt $deadline) { throw 'Install timed out' }
}

$installed = (Invoke-Wdp @("$base/api/app/packagemanager/packages")) | ConvertFrom-Json
$pkg = $installed.InstalledPackages | Where-Object { $_.PackageFamilyName -like 'MZ.UnoUwpHostSample_*' } | Select-Object -First 1
if (-not $pkg) { throw 'MZ.UnoUwpHostSample not found in InstalledPackages' }
Write-Host "PackageFullName: $($pkg.PackageFullName)  PRAID: $($pkg.PackageRelativeId)"

$appId = [uri]::EscapeDataString((ConvertTo-B64 $pkg.PackageRelativeId))
$pkgB64 = [uri]::EscapeDataString((ConvertTo-B64 $pkg.PackageFullName))
Invoke-Wdp @('-X', 'POST', '-d', '', "$base/api/taskmanager/app?appid=$appId&package=$pkgB64") | Out-Null
Write-Host "Launched; waiting $LaunchWaitSeconds s..."
Start-Sleep -Seconds $LaunchWaitSeconds

New-Item -ItemType Directory -Force $OutDir | Out-Null
$shot = Join-Path $OutDir "xbox-$(Get-Date -Format yyyyMMdd-HHmmss).png"
curl.exe -sk @auth -o $shot "$base/ext/screenshot?download=true"
Write-Host "Screenshot: $shot"

# Pull the app's log, if it wrote one.
$q = "knownfolderid=LocalAppData&packagefullname=$([uri]::EscapeDataString($pkg.PackageFullName))&filename=uno.log&path=%5CLocalState"
curl.exe -sk @auth -o (Join-Path $OutDir 'uno.log') "$base/api/filesystem/apps/file?$q"
Remove-Item $jar -ErrorAction SilentlyContinue
