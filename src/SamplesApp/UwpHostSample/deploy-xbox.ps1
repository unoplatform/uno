#requires -Version 7.0
<#
.SYNOPSIS
  Deploys the UWP host sample to an Xbox in Developer Mode through Windows Device Portal (curl.exe flow),
  launches it and saves a screenshot to shots\.

.EXAMPLE
  .\deploy-xbox.ps1 -XboxIp 192.0.2.10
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
# Reinstalling over a previous build leaves the app "Not ready yet", so remove it first.
$existing = ((Invoke-Wdp @("$base/api/app/packagemanager/packages")) | ConvertFrom-Json).InstalledPackages |
    Where-Object { $_.PackageFullName -like 'UnoPlatform.UwpHostSample_*' }
foreach ($old in $existing) {
    Write-Host "Removing $($old.PackageFullName)..."
    Invoke-Wdp @('-X', 'DELETE', "$base/api/app/packagemanager/package?package=$([uri]::EscapeDataString($old.PackageFullName))") | Out-Null
    Start-Sleep -Seconds 10
}

$deps = @(Get-ChildItem "$PackageDir\Dependencies\x64" -Filter '*.appx' -ErrorAction SilentlyContinue)
Write-Host "Uploading $($msix.Name) with $($deps.Count) dependenc(ies)..."

$files = @('-F', "$($msix.Name)=@$($msix.FullName)")
foreach ($d in $deps) { $files += @('-F', "$($d.Name)=@$($d.FullName)") }
$code = curl.exe -sk -o NUL -w '%{http_code}' @auth @files "$base/api/app/packagemanager/package?package=$([uri]::EscapeDataString($msix.Name))"
if ($code -notin '200', '202') { throw "Upload failed: HTTP $code" }

Start-Sleep -Seconds 3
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

# The state endpoint can report the previous operation's success, so wait for the package itself.
$pkg = $null
while (-not $pkg) {
    if ((Get-Date) -gt $deadline) { throw 'UnoPlatform.UwpHostSample never showed up in InstalledPackages' }
    $installed = (Invoke-Wdp @("$base/api/app/packagemanager/packages")) | ConvertFrom-Json
    $pkg = $installed.InstalledPackages | Where-Object { $_.PackageFullName -like 'UnoPlatform.UwpHostSample_*' } | Select-Object -First 1
    if (-not $pkg) { Start-Sleep -Seconds 3 }
}
Write-Host "PackageFullName: $($pkg.PackageFullName)  PRAID: $($pkg.PackageRelativeId)"

# Launch fails with 0x80270300 ("Not ready yet") until the console finishes registering the app.
$appId = [uri]::EscapeDataString((ConvertTo-B64 $pkg.PackageRelativeId))
$pkgB64 = [uri]::EscapeDataString((ConvertTo-B64 $pkg.PackageFullName))
$launchDeadline = (Get-Date).AddMinutes(3)
while ($true) {
    $reply = Invoke-Wdp @('-X', 'POST', '-d', '', '-w', ' [%{http_code}]', "$base/api/taskmanager/app?appid=$appId&package=$pkgB64")
    if ($reply -match '\[2\d\d\]$') { break }
    if ((Get-Date) -gt $launchDeadline) { throw "Launch failed: $reply" }
    Start-Sleep -Seconds 5
}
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
