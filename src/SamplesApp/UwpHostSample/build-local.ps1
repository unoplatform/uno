#requires -Version 7.0
<#
.SYNOPSIS
  Builds the UWP host sample with Visual Studio's MSBuild (dotnet build compiles but doesn't package).

.DESCRIPTION
  Default: a Debug build, then registers the loose layout (Developer Mode) and launches it on this PC.
  -Msix: a Release (NativeAOT) build that produces a test-signed .msix under AppPackages, for deploy-xbox.ps1.
  It signs with -Thumbprint, or else with a self-signed certificate in CurrentUser\My whose subject is the
  manifest Publisher (CN=UnoUwpHostSampleTest), created on first use.
#>
param(
    [switch] $Msix,
    [string] $Thumbprint = $env:UNO_UWP_CERT_THUMBPRINT,
    [switch] $NoLaunch
)
$ErrorActionPreference = 'Stop'
$root = $PSScriptRoot
$src = Resolve-Path "$root\..\.."
$env:MSBUILDDISABLENODEREUSE = '1'
# ILC's findvcvarsall calls a bare 'vswhere.exe'.
$env:PATH = "${env:ProgramFiles(x86)}\Microsoft Visual Studio\Installer;$env:PATH"
$msbuild = 'C:\Program Files\Microsoft Visual Studio\18\Enterprise\MSBuild\Current\Bin\MSBuild.exe'
$project = "$root\UwpHostSample.csproj"
$config = if ($Msix) { 'Release' } else { 'Debug' }
# Local audit findings in transitive packages would otherwise fail a Release restore.
$noAudit = @('/p:NuGetAudit=false', '/p:TreatWarningsAsErrors=false')
$common = @('/restore', '/p:Platform=x64', '/p:RuntimeIdentifier=win-x64', "/p:Configuration=$config", '/m', '/nr:false', '/v:m') + $noAudit

# Visual Studio's MSBuild can't build Uno's XAML generators and tasks (netstandard2.0), so dotnet builds the
# Uno libraries first and MSBuild.exe only has to package the head.
# -restore builds the post-restore evaluation ('/t:Restore;Build' gives CS0518 in a fresh worktree). The generators
# go first: Uno.UI picks up their dlls when it is evaluated.
foreach ($generator in 'Uno.UI.SourceGenerators', 'Uno.UI.Tasks') {
    dotnet msbuild "$src\SourceGenerators\$generator\$generator.csproj" -restore /t:Build "/p:Configuration=$config" /p:TargetFramework=netstandard2.0 '/p:RuntimeIdentifier=' /nr:false /v:q
    if ($LASTEXITCODE -ne 0) { throw "$generator failed ($LASTEXITCODE)" }
}
dotnet build "$src\SamplesApp\UwpHostSample.App\UwpHostSample.App.csproj" -c $config @noAudit /v:q
if ($LASTEXITCODE -ne 0) { throw "UwpHostSample.App failed ($LASTEXITCODE)" }

if ($Msix) {
    if (-not $Thumbprint) {
        $subject = 'CN=UnoUwpHostSampleTest'
        $cert = Get-ChildItem Cert:\CurrentUser\My | Where-Object { $_.Subject -eq $subject -and $_.NotAfter -gt (Get-Date) } | Select-Object -First 1
        if (-not $cert) {
            # Code signing EKU plus "not a CA", as MSIX signing requires.
            $cert = New-SelfSignedCertificate -Type Custom -Subject $subject -KeyUsage DigitalSignature -FriendlyName 'Uno UWP host sample (test)' `
                -CertStoreLocation Cert:\CurrentUser\My -TextExtension @('2.5.29.37={text}1.3.6.1.5.5.7.3.3', '2.5.29.19={text}')
            Write-Host "Created test certificate $($cert.Thumbprint)"
        }
        $Thumbprint = $cert.Thumbprint
    }
    $started = Get-Date
    & $msbuild $project @common /t:Publish /p:GenerateAppxPackageOnBuild=true /p:AppxPackageSigningEnabled=true `
        "/p:PackageCertificateThumbprint=$Thumbprint" "/bl:$root\msbuild-release.binlog"

    # The symbol package step can fail (mspdbcmf.exe) after the .msix is written, so judge by the file.
    $package = Get-ChildItem "$root\AppPackages" -Recurse -Filter *.msix | Sort-Object LastWriteTime | Select-Object -Last 1
    if (-not $package -or $package.LastWriteTime -lt $started) { throw "MSBuild failed ($LASTEXITCODE), no new .msix" }
    if ($LASTEXITCODE -ne 0) { Write-Warning "MSBuild exited with $LASTEXITCODE after writing the .msix" }
    Write-Host "MSIX: $($package.FullName)"
    return
}

& $msbuild $project @common "/bl:$root\msbuild-debug.binlog"
if ($LASTEXITCODE -ne 0) { throw "MSBuild failed ($LASTEXITCODE)" }

# Register the loose layout: same bits as the package, no signing needed, Developer Mode required.
$manifest = Get-ChildItem "$root\bin\x64\Debug" -Recurse -Filter AppxManifest.xml | Select-Object -First 1 -ExpandProperty FullName
if (-not $manifest) { throw 'No AppxManifest.xml under bin\x64\Debug' }

# Hard-linked output keeps the ACLs of the original files, which an AppContainer can't read: grant ALL APPLICATION PACKAGES.
Get-ChildItem (Split-Path $manifest) -File -Recurse | ForEach-Object { icacls $_.FullName /grant '*S-1-15-2-1:(RX)' /C /Q | Out-Null }
Get-AppxPackage UnoPlatform.UwpHostSample | Remove-AppxPackage
Add-AppxPackage -Register $manifest
$pkg = Get-AppxPackage UnoPlatform.UwpHostSample
Write-Host "PFN: $($pkg.PackageFamilyName)"
if (-not $NoLaunch) { Start-Process "shell:AppsFolder\$($pkg.PackageFamilyName)!App" }
