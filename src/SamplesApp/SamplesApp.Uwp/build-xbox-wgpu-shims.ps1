#requires -Version 7.0
<#
.SYNOPSIS
  Builds what webgpu.dll (prebuilt wgpu-native) needs to load on Xbox into obj\xbox-wgpu-shims\, which the head
  packages when present: a stub opengl32.dll and the OneCore build of vcruntime140.dll. Needs Visual Studio's C++ tools.
#>
$ErrorActionPreference = 'Stop'
$out = "$PSScriptRoot\obj\xbox-wgpu-shims"
New-Item -ItemType Directory -Force $out | Out-Null

$vswhere = "${env:ProgramFiles(x86)}\Microsoft Visual Studio\Installer\vswhere.exe"
$vs = & $vswhere -latest -prerelease -products * -requires Microsoft.VisualStudio.Component.VC.Tools.x86.x64 -property installationPath
if (-not $vs) { throw 'No Visual Studio with the C++ x64 tools' }
# vcvars calls a bare vswhere.exe.
$env:PATH = "$(Split-Path $vswhere);$env:PATH"

cmd /c "`"$vs\VC\Auxiliary\Build\vcvars64.bat`" >nul && cd /d `"$out`" && cl /nologo /O2 /LD /GS- `"$PSScriptRoot\XboxWgpuShims\opengl32_stub.c`" /link /NOENTRY /NODEFAULTLIB /OUT:opengl32.dll"
if ($LASTEXITCODE -ne 0) { throw "cl failed ($LASTEXITCODE)" }

# The desktop vcruntime140.dll imports kernel32 directly; the OneCore one only uses API sets an Xbox has.
$crt = Get-ChildItem "$vs\VC\Redist\MSVC" -Recurse -Filter vcruntime140.dll |
    Where-Object FullName -Match '\\onecore\\x64\\Microsoft\.VC\d+\.CRT\\' | Sort-Object FullName | Select-Object -Last 1
if (-not $crt) { throw 'No OneCore x64 vcruntime140.dll in the Visual Studio redist' }
Copy-Item $crt.FullName $out -Force
Write-Host "Shims in $out (vcruntime140 from $($crt.FullName))"
