#requires -Version 7.0
<#
.SYNOPSIS
  Builds the UWP host sample with Visual Studio's MSBuild (dotnet build compiles but doesn't package).

.DESCRIPTION
  Default: a Debug build, then registers the loose layout (Developer Mode) and launches it on this PC.
  -Msix: a Release (NativeAOT) build that produces a test-signed .msix under AppPackages, for deploy-xbox.ps1.
  The signing certificate must be in CurrentUser\My and its subject must match the manifest Publisher
  (CN=MZXboxSkiaProbeTest), so pass its thumbprint with -Thumbprint.
#>
param(
    [switch] $Msix,
    [string] $Thumbprint = $env:UNO_UWP_CERT_THUMBPRINT,
    [switch] $NoLaunch
)
$ErrorActionPreference = 'Stop'
$root = $PSScriptRoot
$env:MSBUILDDISABLENODEREUSE = '1'
# ILC's findvcvarsall calls a bare 'vswhere.exe'.
$env:PATH = "${env:ProgramFiles(x86)}\Microsoft Visual Studio\Installer;$env:PATH"
$msbuild = 'C:\Program Files\Microsoft Visual Studio\18\Enterprise\MSBuild\Current\Bin\MSBuild.exe'
$project = "$root\UwpHostSample.csproj"
$common = @('/restore', '/p:Platform=x64', '/p:RuntimeIdentifier=win-x64', '/m', '/nr:false', '/v:m')

if ($Msix) {
    if (-not $Thumbprint) { throw 'Pass -Thumbprint (or set UNO_UWP_CERT_THUMBPRINT) for the signing certificate.' }
    & $msbuild $project @common /t:Publish /p:Configuration=Release /p:GenerateAppxPackageOnBuild=true `
        /p:AppxPackageSigningEnabled=true "/p:PackageCertificateThumbprint=$Thumbprint" "/bl:$root\msbuild-release.binlog"
    if ($LASTEXITCODE -ne 0) { throw "MSBuild failed ($LASTEXITCODE)" }

    $pkgDir = Get-ChildItem "$root\AppPackages" -Directory -Filter 'UwpHostSample_*_x64_Test' | Sort-Object LastWriteTime | Select-Object -Last 1
    Write-Host "MSIX: $((Get-ChildItem $pkgDir.FullName -Filter *.msix | Select-Object -First 1).FullName)"
    return
}

& $msbuild $project @common /p:Configuration=Debug "/bl:$root\msbuild-debug.binlog"
if ($LASTEXITCODE -ne 0) { throw "MSBuild failed ($LASTEXITCODE)" }

# Register the loose layout: same bits as the package, no signing needed, Developer Mode required.
$manifest = Get-ChildItem "$root\bin\x64\Debug" -Recurse -Filter AppxManifest.xml | Select-Object -First 1 -ExpandProperty FullName
if (-not $manifest) { throw 'No AppxManifest.xml under bin\x64\Debug' }
# Hard-linked output keeps the ACLs of the original files, which an AppContainer can't read: grant ALL APPLICATION PACKAGES.
Get-ChildItem (Split-Path $manifest) -File -Recurse | ForEach-Object { icacls $_.FullName /grant '*S-1-15-2-1:(RX)' /C /Q | Out-Null }
Get-AppxPackage MZ.UnoUwpHostSample | Remove-AppxPackage
Add-AppxPackage -Register $manifest
$pkg = Get-AppxPackage MZ.UnoUwpHostSample
Write-Host "PFN: $($pkg.PackageFamilyName)"
if (-not $NoLaunch) { Start-Process "shell:AppsFolder\$($pkg.PackageFamilyName)!App" }
