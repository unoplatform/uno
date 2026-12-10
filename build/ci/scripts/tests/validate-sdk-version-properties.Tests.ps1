BeforeAll {
    $script:Validator = Join-Path $PSScriptRoot '../validate-sdk-version-properties.ps1'
    $script:Pwsh = (Get-Process -Id $PID).Path

    # A small repository tree that passes. It also holds the traps the validator must get right:
    # commented-out calls and elements, a "dir/*" string before a /* */ comment, a single-quoted
    # attribute, an XxxVersion attribute on another task, and property mentions outside the tables.
    $script:CleanTree = @{
        'src/Uno.Sdk/Tasks/ImplicitPackagesResolver.cs'     = @'
public sealed class ImplicitPackagesResolver_v0
{
	private void SetupRuntimePackageManifestUpdates(PackageManifest manifest)
	{
		var glob = "packages/*.json"; var help = "https://aka.platform.uno/UNOB0009";
		manifest.UpdateManifest(PackageManifest.Group.Toolkit, UnoToolkitVersion)
			.UpdateManifest(PackageManifest.Group.SkiaSharp, SkiaSharpVersion)
			// .UpdateManifest(PackageManifest.Group.Retired, UnoRetiredVersion)
			.UpdateManifest(PackageManifest.Group.Maui, MauiVersion)
			/* .UpdateManifest(PackageManifest.Group.Retired, UnoRetiredVersion) */
			.UpdateManifest(PackageManifest.Group.MauiCompatibility, MauiVersion);
	}
}
'@
        'src/Uno.Sdk/targets/Uno.Implicit.Packages.targets' = @'
<Project>
	<!-- <ImplicitPackagesResolver_v0 UnoRetiredVersion="$(UnoRetiredVersion)" /> -->
	<Target Name="_UnoImplicitPackages">
		<OtherTask UnoOtherVersion="$(UnoOtherVersion)" />
		<ImplicitPackagesResolver_v0
				TargetFramework="$(TargetFramework)"
				UnoToolkitVersion="$(UnoToolkitVersion)"
				SkiaSharpVersion='$(SkiaSharpVersion)'
				MauiVersion="$(MauiVersion)"
				Condition=" '$(TargetFramework)' != '' ">
			<Output ItemName="_UnoImplicitPackageReference" TaskParameter="ImplicitPackages" />
		</ImplicitPackagesResolver_v0>
	</Target>
</Project>
'@
        'src/Uno.Sdk/packages.json'                         = @'
[
	{ "group": "Core", "version": "DefaultUnoVersion", "packages": [ "Uno.WinUI" ] },
	{ "group": "Toolkit", "version": "8.0.0", "packages": [ "Uno.Toolkit.WinUI", "Uno.Toolkit.Skia.WinUI" ], "versionProperty": "UnoToolkitVersion" },
	{ "group": "SkiaSharp", "version": "3.119.0", "packages": [ "SkiaSharp.Skottie", "SkiaSharp.Views.WinUI" ], "versionProperty": "SkiaSharpVersion" },
	{ "group": "Maui", "version": "10.0.1", "packages": [ "Microsoft.Maui.Controls" ], "versionProperty": "MauiVersion" },
	{ "group": "MauiCompatibility", "version": "10.0.1", "packages": [ "Microsoft.Maui.Controls.Compatibility" ], "versionProperty": "MauiVersion" }
]
'@
        'src/Uno.Sdk/Sdk/Sdk.props.buildschema.json'        = @'
{
	"properties": {
		"UnoToolkitVersion": { "type": "nuget-version" },
		"SkiaSharpVersion": { "type": "nuget-version" },
		"MauiVersion": { "type": "nuget-version" }
	}
}
'@
        'doc/articles/features/using-the-uno-sdk.md'        = @'
# Using the Uno.Sdk

## Implicit Packages

| Property            | NuGet Package(s) | Description |
|---------------------|------------------|-------------|
| `UnoToolkitVersion` | [Uno.Toolkit.WinUI](https://www.nuget.org/packages/Uno.Toolkit.WinUI) and similar packages | Toolkit. |

> [!NOTE]
> You must provide a value for `UnoToolkitVersion`.

| Property           | NuGet Package(s) | Description |
|--------------------|------------------|-------------|
| `MauiVersion`      | [Microsoft.Maui.Controls](https://www.nuget.org/packages/Microsoft.Maui.Controls) and [Microsoft.Maui.Controls.Compatibility](https://www.nuget.org/packages/Microsoft.Maui.Controls.Compatibility) | MAUI. |
| `SkiaSharpVersion` | [SkiaSharp.*](https://www.nuget.org/packages?q=SkiaSharp) | Skia. |

```xml
<UnoToolkitVersion>8.0.0</UnoToolkitVersion>
```

## Using Central Package Management with implicit packages
'@
    }

    function New-Fixture {
        $root = Join-Path $TestDrive ([guid]::NewGuid())
        foreach ($path in $CleanTree.Keys) {
            $file = Join-Path $root $path
            New-Item -ItemType Directory -Force -Path (Split-Path $file) | Out-Null
            [System.IO.File]::WriteAllText($file, $CleanTree[$path].Replace("`r`n", "`n"))
        }
        $root
    }

    # Replaces text in one fixture file; throws when the text isn't there, so a test can't pass
    # because its mutation silently did nothing.
    function Edit-Fixture([string]$Root, [string]$Path, [string]$Old, [string]$New) {
        $file = Join-Path $Root $Path
        $text = [System.IO.File]::ReadAllText($file)
        if (-not $text.Contains($Old)) { throw "$Path doesn't contain '$Old'." }
        [System.IO.File]::WriteAllText($file, $text.Replace($Old, $New))
    }

    # Runs the validator as CI does (pwsh -File) with TF_BUILD set or cleared.
    function Invoke-Validator([string]$Root, [switch]$TfBuild) {
        $saved = $env:TF_BUILD
        try {
            $env:TF_BUILD = if ($TfBuild) { 'True' } else { $null }
            $output = @(& $Pwsh -NoProfile -File $Validator -RepoRoot $Root 2>&1 | ForEach-Object { "$_" -replace '\e\[[0-9;]*m', '' })
            [pscustomobject]@{
                ExitCode = $LASTEXITCODE
                Output   = $output -join "`n"
                Errors   = @($output | Where-Object { $_ -match '^  - ' } | ForEach-Object { $_.Substring(4) })
            }
        }
        finally {
            $env:TF_BUILD = $saved
        }
    }
}

Describe 'validate-sdk-version-properties.ps1' {
    BeforeEach {
        $script:root = New-Fixture
    }

    It 'passes on a clean tree and reports the pair, property and row counts' {
        $result = Invoke-Validator $root
        $result.Output | Should -Match 'in sync: 4 group/property pairs, 3 properties, 3 documented rows\.'
        $result.ExitCode | Should -Be 0
    }

    It 'fails when a group with an UpdateManifest call has no versionProperty' {
        Edit-Fixture $root 'src/Uno.Sdk/packages.json' ', "versionProperty": "UnoToolkitVersion"' ''
        $result = Invoke-Validator $root
        $result.ExitCode | Should -Be 1
        $result.Errors | Should -HaveCount 1
        $result.Errors[0] | Should -BeLike "*group 'Toolkit' has no ""versionProperty""*"
    }

    It 'fails on a versionProperty key with the wrong case' {
        Edit-Fixture $root 'src/Uno.Sdk/packages.json' '"versionProperty": "UnoToolkitVersion"' '"VersionProperty": "UnoToolkitVersion"'
        $result = Invoke-Validator $root
        $result.ExitCode | Should -Be 1
        $result.Errors | Should -HaveCount 1
        $result.Errors[0] | Should -BeLike "*group 'Toolkit' has a ""VersionProperty"" key*"
    }

    It 'fails on a versionProperty value that is not a string' {
        Edit-Fixture $root 'src/Uno.Sdk/packages.json' '"versionProperty": "UnoToolkitVersion"' '"versionProperty": [ "UnoToolkitVersion" ]'
        $result = Invoke-Validator $root
        $result.ExitCode | Should -Be 1
        $result.Errors | Should -HaveCount 1
        $result.Errors[0] | Should -BeLike '*group ''Toolkit'' has "versionProperty": `["UnoToolkitVersion"`]; it must be*'
    }

    It 'fails when the targets pass a new property that no UpdateManifest call uses' {
        Edit-Fixture $root 'src/Uno.Sdk/targets/Uno.Implicit.Packages.targets' 'MauiVersion="$(MauiVersion)"' "MauiVersion=`"`$(MauiVersion)`"`n`t`t`t`tUnoNewVersion='`$(UnoNewVersion)'"
        $result = Invoke-Validator $root
        $result.ExitCode | Should -Be 1
        $result.Errors | Should -HaveCount 1
        $result.Errors[0] | Should -BeLike 'UnoNewVersion is passed to ImplicitPackagesResolver*no UpdateManifest*'
    }

    It 'reports an UpdateManifest call it cannot read, with its line' {
        Edit-Fixture $root 'src/Uno.Sdk/Tasks/ImplicitPackagesResolver.cs' 'Group.SkiaSharp, SkiaSharpVersion)' 'Group.SkiaSharp, GetSkiaVersion())'
        $result = Invoke-Validator $root
        $result.ExitCode | Should -Be 1
        $result.Errors | Should -Contain "ImplicitPackagesResolver.cs line 7: this script can't read 'UpdateManifest(PackageManifest.Group.SkiaSharp, GetSkiaVersion())'. Use UpdateManifest(PackageManifest.Group.X, XxxVersion), or update the script."
    }

    It 'fails when a property is missing from the build schema' {
        Edit-Fixture $root 'src/Uno.Sdk/Sdk/Sdk.props.buildschema.json' '"MauiVersion": { "type": "nuget-version" }' '"MauiVersionX": { "type": "nuget-version" }'
        $result = Invoke-Validator $root
        $result.ExitCode | Should -Be 1
        $result.Errors | Should -HaveCount 1
        $result.Errors[0] | Should -BeLike 'MauiVersion is missing from src/Uno.Sdk/Sdk/Sdk.props.buildschema.json*'
    }

    It 'fails when a table row is removed even though the page still mentions the property' {
        Edit-Fixture $root 'doc/articles/features/using-the-uno-sdk.md' "| ``UnoToolkitVersion`` | [Uno.Toolkit.WinUI](https://www.nuget.org/packages/Uno.Toolkit.WinUI) and similar packages | Toolkit. |`n" ''
        $result = Invoke-Validator $root
        $result.ExitCode | Should -Be 1
        $result.Errors | Should -HaveCount 1
        $result.Errors[0] | Should -BeLike "UnoToolkitVersion has no row in the 'Implicit Packages' tables*"
    }

    It 'fails when no table row can be parsed' {
        Edit-Fixture $root 'doc/articles/features/using-the-uno-sdk.md' '| `' '| '
        $result = Invoke-Validator $root
        $result.ExitCode | Should -Be 1
        $result.Errors | Should -HaveCount 1
        $result.Errors[0] | Should -BeLike "*rows found in 'Implicit Packages'*"
    }

    It 'fails when a row links one right and one wrong package' {
        Edit-Fixture $root 'doc/articles/features/using-the-uno-sdk.md' '[Microsoft.Maui.Controls.Compatibility](https://www.nuget.org/packages/Microsoft.Maui.Controls.Compatibility)' '[Uno.Maui.Embedding](https://www.nuget.org/packages/Uno.Maui.Embedding)'
        $result = Invoke-Validator $root
        $result.ExitCode | Should -Be 1
        $result.Errors | Should -HaveCount 1
        $result.Errors[0] | Should -BeLike '*the MauiVersion row links to Uno.Maui.Embedding, but*'
    }

    It 'fails when a row lists a property the SDK no longer has' {
        Edit-Fixture $root 'doc/articles/features/using-the-uno-sdk.md' "| ``SkiaSharpVersion``" "| ``UnoRetiredVersion`` | [Uno.Retired](https://www.nuget.org/packages/Uno.Retired) | Gone. |`n| ``SkiaSharpVersion``"
        $result = Invoke-Validator $root
        $result.ExitCode | Should -Be 1
        $result.Errors | Should -HaveCount 1
        $result.Errors[0] | Should -BeLike "*lists UnoRetiredVersion in 'Implicit Packages', but it isn't an Uno.Sdk version property*"
    }

    It 'fails on a new group with neither a versionProperty nor an UpdateManifest call' {
        Edit-Fixture $root 'src/Uno.Sdk/packages.json' "`n]" ",`n`t{ `"group`": `"NewThing`", `"version`": `"1.0.0`", `"packages`": [ `"Uno.NewThing`" ] }`n]"
        $result = Invoke-Validator $root
        $result.ExitCode | Should -Be 1
        $result.Errors | Should -HaveCount 1
        $result.Errors[0] | Should -BeLike "*group 'NewThing' has no ""versionProperty"" and no UpdateManifest call*"
    }

    It 'annotates each error for Azure DevOps when TF_BUILD is set' {
        Edit-Fixture $root 'src/Uno.Sdk/Sdk/Sdk.props.buildschema.json' '"MauiVersion": { "type": "nuget-version" }' '"MauiVersionX": { "type": "nuget-version" }'
        (Invoke-Validator $root).Output | Should -Not -Match '##vso'
        $result = Invoke-Validator $root -TfBuild
        $result.ExitCode | Should -Be 1
        $result.Output | Should -Match '(?m)^##vso\[task\.logissue type=error\]MauiVersion is missing from src/Uno\.Sdk/Sdk/Sdk\.props\.buildschema\.json'
    }
}
