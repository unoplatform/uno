#requires -Version 7.0
<#
.SYNOPSIS
  Builds SamplesApp for the UWP CoreWindow host: publishes the SamplesApp desktop payload with dotnet, then
  packages it with Visual Studio's MSBuild (dotnet build compiles but doesn't package).

.DESCRIPTION
  Default: registers the loose layout (Developer Mode) and launches it on this PC.
  -Msix: a test-signed .msix under AppPackages, for deploy-xbox.ps1. It signs with -Thumbprint, or else with a
  self-signed certificate in CurrentUser\My whose subject is the manifest Publisher (CN=UnoUwpHostSampleTest),
  created on first use.

.EXAMPLE
  .\build-local.ps1 -Configuration Release        # loose layout on this PC, reusing the Release payload
  .\build-local.ps1 -Msix
#>
param(
    [switch] $Msix,
    [ValidateSet('Debug', 'Release')] [string] $Configuration = $(if ($Msix) { 'Release' } else { 'Debug' }),
    [string] $Thumbprint = $env:UNO_UWP_CERT_THUMBPRINT,
    [switch] $SkipPayload,
    [switch] $NoLaunch
)
$ErrorActionPreference = 'Stop'
$root = $PSScriptRoot
$src = Resolve-Path "$root\..\.."
$env:MSBUILDDISABLENODEREUSE = '1'
$msbuild = 'C:\Program Files\Microsoft Visual Studio\18\Enterprise\MSBuild\Current\Bin\MSBuild.exe'
$project = "$root\SamplesApp.Uwp.csproj"
$payload = "$root\obj\SamplesAppPayload\$Configuration\"
# Local audit findings in transitive packages would otherwise fail a Release restore.
$noAudit = @('/p:NuGetAudit=false', '/p:TreatWarningsAsErrors=false')
$common = @('/restore', '/p:Platform=x64', '/p:RuntimeIdentifier=win-x64', "/p:Configuration=$Configuration", '/m', '/nr:false', '/v:m') + $noAudit

# Visual Studio's MSBuild can't build Uno's XAML generators and tasks (netstandard2.0), so dotnet builds them first.
# -restore builds the post-restore evaluation ('/t:Restore;Build' gives CS0518 in a fresh worktree). The generators
# go first: Uno.UI picks up their dlls when it is evaluated.
foreach ($generator in 'Uno.UI.SourceGenerators', 'Uno.UI.Tasks') {
    dotnet msbuild "$src\SourceGenerators\$generator\$generator.csproj" -restore /t:Build "/p:Configuration=$Configuration" /p:TargetFramework=netstandard2.0 '/p:RuntimeIdentifier=' /nr:false /v:q
    if ($LASTEXITCODE -ne 0) { throw "$generator failed ($LASTEXITCODE)" }
}

function Get-NetPrevious {
    $props = [xml](Get-Content "$src\..\Directory.Build.props")
    ($props.Project.PropertyGroup.NetPrevious | Where-Object { $_ } | Select-Object -First 1).Trim()
}

if (-not $SkipPayload) {
    # The desktop target of SamplesApp, on the same .NET as this head, framework-dependent: the head brings the runtime.
    dotnet publish "$src\SamplesApp\SamplesApp\SamplesApp.csproj" -f "$(Get-NetPrevious)-desktop" -c $Configuration -r win-x64 --self-contained false `
        "-p:UnoTargetFrameworkOverride=$(Get-NetPrevious)-desktop" @noAudit -o $payload /v:q
    if ($LASTEXITCODE -ne 0) { throw "SamplesApp payload failed ($LASTEXITCODE)" }
}


if (-not (Test-Path "$root\obj\xbox-wgpu-shims\opengl32.dll")) {
    & "$root\build-xbox-wgpu-shims.ps1"
}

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
        "/p:PackageCertificateThumbprint=$Thumbprint" "/bl:$root\msbuild-msix.binlog"
    if ($LASTEXITCODE -ne 0) { throw "MSBuild failed ($LASTEXITCODE)" }

    $package = Get-ChildItem "$root\AppPackages" -Recurse -Filter *.msix | Sort-Object LastWriteTime | Select-Object -Last 1
    if (-not $package -or $package.LastWriteTime -lt $started) { throw 'MSBuild wrote no new .msix' }
    Write-Host "MSIX: $($package.FullName) ($([math]::Round($package.Length / 1MB)) MB)"
    return
}

& $msbuild $project @common "/bl:$root\msbuild-$($Configuration.ToLowerInvariant()).binlog"
if ($LASTEXITCODE -ne 0) { throw "MSBuild failed ($LASTEXITCODE)" }

# Register the loose layout: same bits as the package, no signing needed, Developer Mode required.
$manifest = Get-ChildItem "$root\bin\x64\$Configuration" -Recurse -Filter AppxManifest.xml | Select-Object -First 1 -ExpandProperty FullName
if (-not $manifest) { throw "No AppxManifest.xml under bin\x64\$Configuration" }

# Hard-linked output keeps the ACLs of the original files, which an AppContainer can't read: grant ALL APPLICATION PACKAGES.
icacls (Split-Path $manifest) /grant '*S-1-15-2-1:(OI)(CI)(RX)' /T /C /Q | Out-Null
Get-AppxPackage UnoPlatform.SamplesApp.Uwp | Remove-AppxPackage
Add-AppxPackage -Register $manifest
$pkg = Get-AppxPackage UnoPlatform.SamplesApp.Uwp
Write-Host "PFN: $($pkg.PackageFamilyName)"
if (-not $NoLaunch) { Start-Process "shell:AppsFolder\$($pkg.PackageFamilyName)!App" }
