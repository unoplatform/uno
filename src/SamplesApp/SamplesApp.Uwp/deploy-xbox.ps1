#requires -Version 7.0
<#
.SYNOPSIS
  Deploys SamplesApp.Uwp to an Xbox in Developer Mode through Windows Device Portal (curl.exe flow),
  launches it and saves a screenshot and the app's uno.log to shots\.

.DESCRIPTION
  Device Portal can't pass launch arguments, so -LaunchArgs is written to LocalState\launch-arguments.txt, which
  the app reads when its activation has no arguments. Without -LaunchArgs that file is removed.

.EXAMPLE
  .\deploy-xbox.ps1 -XboxIp 192.0.2.10
  .\deploy-xbox.ps1 -XboxIp 192.0.2.10 -SkipInstall -LaunchArgs 'sample=Buttons/Button_Events'
  .\deploy-xbox.ps1 -XboxIp 192.0.2.10 -SkipInstall -TraceInput   # then get-xbox-file.ps1 -Name input-trace.log
  .\deploy-xbox.ps1 -XboxIp 192.0.2.10 -SkipInstall -RenderStats -LaunchArgs 'sample=Performance/RenderStress_Shadows'
#>
param(
    [Parameter(Mandatory)] [string] $XboxIp,
    [int] $Port = 11443,
    [string] $PackageDir,
    [string] $OutDir = "$PSScriptRoot\shots",
    [int] $LaunchWaitSeconds = 30,
    [string] $PackageName = 'UnoPlatform.SamplesApp.Uwp',
    [string] $LaunchArgs,
    # Relaunch what's installed instead of uploading the .msix again.
    [switch] $SkipInstall,
    # Have the host log keys and focus to LocalState\input-trace.log (starts a fresh log).
    [switch] $TraceInput,
    # Have the host log the active renderer and frame times to LocalState\render-stats.log, fetched into -OutDir.
    [switch] $RenderStats,
    # Render on the CPU instead of the GPU (ANGLE), for A/B comparisons.
    [switch] $SoftwareRendering,
    # Render with Uno's WebGPU renderer (wgpu-native on D3D12) instead of Skia, falling back to Skia without it.
    [switch] $WebGpu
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
function Get-InstalledPackage {
    ((Invoke-Wdp @("$base/api/app/packagemanager/packages")) | ConvertFrom-Json).InstalledPackages |
        Where-Object { $_.PackageFullName -like "${PackageName}_*" } | Select-Object -First 1
}

if (-not $SkipInstall) {
    if (-not $PackageDir) {
        $PackageDir = (Get-ChildItem "$PSScriptRoot\AppPackages" -Directory -Filter 'SamplesApp.Uwp_*_x64_Test' |
            Sort-Object LastWriteTime | Select-Object -Last 1).FullName
    }
    $msix = Get-ChildItem $PackageDir -Filter '*.msix' | Select-Object -First 1
    if (-not $msix) { throw "No .msix in $PackageDir. Run build-local.ps1 -Msix first." }

    # Reinstalling over a previous build leaves the app "Not ready yet", so remove it first.
    $old = Get-InstalledPackage
    if ($old) {
        Write-Host "Removing $($old.PackageFullName)..."
        Invoke-Wdp @('-X', 'DELETE', "$base/api/taskmanager/app?package=$([uri]::EscapeDataString((ConvertTo-B64 $old.PackageFullName)))") | Out-Null
        Invoke-Wdp @('-X', 'DELETE', "$base/api/app/packagemanager/package?package=$([uri]::EscapeDataString($old.PackageFullName))") | Out-Null
        Start-Sleep -Seconds 10
    }

    $deps = @(Get-ChildItem "$PackageDir\Dependencies\x64" -Filter '*.appx' -ErrorAction SilentlyContinue)
    Write-Host "Uploading $($msix.Name) ($([math]::Round($msix.Length / 1MB)) MB) with $($deps.Count) dependenc(ies)..."
    $started = Get-Date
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
            break
        }
        if ((Get-Date) -gt $deadline) { throw 'Install timed out' }
    }
}

# The state endpoint can report the previous operation's success, so wait for the package itself.
$deadline = (Get-Date).AddMinutes(5)
while (-not ($pkg = Get-InstalledPackage)) {
    if ($SkipInstall -or (Get-Date) -gt $deadline) { throw "$PackageName isn't installed" }
    Start-Sleep -Seconds 3
}
if (-not $SkipInstall) { Write-Host "Installed in $([int]((Get-Date) - $started).TotalSeconds) s" }
Write-Host "PackageFullName: $($pkg.PackageFullName)  PRAID: $($pkg.PackageRelativeId)"

$pkgB64 = [uri]::EscapeDataString((ConvertTo-B64 $pkg.PackageFullName))
$localState = "knownfolderid=LocalAppData&packagefullname=$([uri]::EscapeDataString($pkg.PackageFullName))&path=%5CLocalState"

# Stop a running instance, so the arguments apply.
Invoke-Wdp @('-X', 'DELETE', "$base/api/taskmanager/app?package=$pkgB64") | Out-Null
if ($LaunchArgs) {
    $argsFile = Join-Path ([IO.Path]::GetTempPath()) 'launch-arguments.txt'
    Set-Content $argsFile $LaunchArgs -NoNewline
    Invoke-Wdp @('-F', "launch-arguments.txt=@$argsFile", "$base/api/filesystem/apps/file?$localState") | Out-Null
    Remove-Item $argsFile
}
else {
    Invoke-Wdp @('-X', 'DELETE', "$base/api/filesystem/apps/file?$localState&filename=launch-arguments.txt") | Out-Null
}
function Set-LocalStateFlag([string] $Name, [bool] $On, [string] $Switch) {
    if (-not $On) {
        Invoke-Wdp @('-X', 'DELETE', "$base/api/filesystem/apps/file?$localState&filename=$Name") | Out-Null
        return
    }
    $flag = Join-Path ([IO.Path]::GetTempPath()) $Name
    Set-Content $flag '1' -NoNewline  # WDP drops an empty upload
    $code = Invoke-Wdp @('-o', 'NUL', '-w', '%{http_code}', '-F', "$Name=@$flag", "$base/api/filesystem/apps/file?$localState")
    Remove-Item $flag
    # LocalState only exists once the app has run, so a fresh install can't take the flag yet.
    if ($code -ne '200') { Write-Warning "Couldn't set $Name (HTTP $code). Run again with -SkipInstall $Switch." }
}

Invoke-Wdp @('-X', 'DELETE', "$base/api/filesystem/apps/file?$localState&filename=input-trace.log") | Out-Null
Invoke-Wdp @('-X', 'DELETE', "$base/api/filesystem/apps/file?$localState&filename=render-stats.log") | Out-Null
Set-LocalStateFlag 'uno-trace-input' $TraceInput '-TraceInput'
Set-LocalStateFlag 'uno-render-stats' $RenderStats '-RenderStats'
Set-LocalStateFlag 'uno-software-rendering' $SoftwareRendering '-SoftwareRendering'
Set-LocalStateFlag 'uno-webgpu' $WebGpu '-WebGpu'

# Launch fails with 0x80270300 ("Not ready yet") until the console finishes registering the app.
$appId = [uri]::EscapeDataString((ConvertTo-B64 $pkg.PackageRelativeId))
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
$name = if ($LaunchArgs) { ($LaunchArgs -replace '^sample=', '' -replace '[^\w]+', '-').Trim('-') } else { 'home' }
$shot = Join-Path $OutDir "xbox-$name-$(Get-Date -Format HHmmss).png"
curl.exe -sk @auth -o $shot "$base/ext/screenshot?download=true"
Write-Host "Screenshot: $shot"

curl.exe -sk @auth -o (Join-Path $OutDir 'uno.log') "$base/api/filesystem/apps/file?$localState&filename=uno.log"
if ($RenderStats) {
    $stats = Join-Path $OutDir "render-stats-$name-$(Get-Date -Format HHmmss).log"
    curl.exe -sk @auth -o $stats "$base/api/filesystem/apps/file?$localState&filename=render-stats.log"
    Write-Host "Render stats: $stats"
}
Remove-Item $jar -ErrorAction SilentlyContinue
