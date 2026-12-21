---
uid: Uno.Features.DevServerDisco
---

# Dev Server Diagnostics (`disco`)

<p align="center">
  <img src="../Assets/features/devserver/disco-ball.gif" height="120" alt="disco ball" />
</p>

The `disco` command inspects your development environment and reports what it finds — without invoking MSBuild. It is the fastest way to verify that the Dev Server can locate all the components it needs: the Uno SDK, the DevServer host process, add-ins, and the .NET runtime.

## When to use it

- The Dev Server does not start or Hot Reload is not working
- The App MCP fails to connect
- You want to verify your environment after installing or updating packages
- You need machine-readable output for CI or AI agents

## Prerequisites

The `disco` command is part of the Dev Server CLI. You can run it in two ways:

### [**.NET 10+**](#tab/net10)

No installation needed — use `dotnet dnx` to run it directly:

```bash
dotnet dnx -y uno.devserver disco
```

### [**.NET 9**](#tab/net9)

Install the CLI as a global tool, then run it:

```bash
dotnet tool install -g uno.devserver
uno-devserver disco
```

To update an existing installation:

```bash
dotnet tool update -g uno.devserver
```

---

> [!IMPORTANT]
> Keep the CLI up to date. An older version may not report all fields or may not resolve add-ins correctly.

## Syntax

```bash
uno-devserver disco [--json] [--addins-only] [--solution <path>]
```

| Option | Description |
|--------|-------------|
| *(none)* | Display a human-readable table with colored output |
| `--json` | Emit the full discovery result as a JSON object |
| `--addins-only` | Output only resolved add-in paths (semicolon-separated, or JSON array with `--json`) |
| `--solution <path>` | Inspect the workspace of this `.sln`/`.slnx` instead of discovering it from the folder. Use it when the folder holds several solutions. A value that cannot be used is ignored, with a warning |

## Reading the output

The table is grouped into sections. Each row shows a **key** and a **value**. When a value could not be resolved, it appears as `<null>` with a hint about what is missing.

### Uno SDK

| Key | What it tells you |
|-----|-------------------|
| `sdkSource` | Where the SDK version comes from: `project` (an app project's `Sdk` attribute), `global.json`, `environment` (`UNO_SDK_VERSION`) or `command-line` (`--sdk-version`) |
| `sdkSourcePath` | Full path to the project or `global.json` that sets the version, or the name of the environment variable or option |
| `globalJsonPath` | Full path to the nearest `global.json`, if there is one |
| `sdkPackage` | SDK package id (`Uno.Sdk` or `Uno.Sdk.Private`) |
| `sdkVersion` | SDK version the app uses. See [Managing the Uno.Sdk version](xref:Uno.Features.Uno.Sdk#managing-the-unosdk-version) for how it is chosen |
| `sdkPath` | Resolved path in the NuGet cache |
| `packagesJsonPath` | Path to the SDK's `packages.json` manifest |

### DevServer

| Key | What it tells you |
|-----|-------------------|
| `devServerPackageVersion` | `Uno.WinUI.DevServer` version listed in `packages.json` |
| `devServerPackagePath` | Resolved package path in the NuGet cache |
| `devServerHostPath` | Path to the host executable (`Uno.UI.RemoteControl.Host`) the Dev Server will launch |

### Settings

| Key | What it tells you |
|-----|-------------------|
| `settingsPackageVersion` | `uno.settings.devserver` version listed in `packages.json` |
| `settingsPackagePath` | Resolved package path in the NuGet cache |
| `settingsPath` | Path to `Uno.Settings.dll` |

### .NET

| Key | What it tells you |
|-----|-------------------|
| `dotNetVersion` | Raw output of `dotnet --version` |
| `dotNetTfm` | Computed target framework moniker (e.g. `net10.0`) used to locate the host |

### Add-Ins

| Key | What it tells you |
|-----|-------------------|
| `discoveryMethod` | How add-ins were discovered (e.g. `targets`) |
| `discoveryDurationMs` | Time taken for add-in discovery |
| *(add-in rows)* | Each resolved add-in shows its package name and DLL path |

### Warnings and errors

Warnings (yellow) indicate non-critical issues — for example, the Settings package is not present. Errors (red) indicate problems that will prevent the Dev Server from starting.

## Interpreting `<null>` values

A `<null>` value means the component could not be resolved. Use the hint next to it to understand what is missing.

| Key shows `<null>` | What to check |
|---------------------|---------------|
| `globalJsonPath` | No `global.json` found. This is fine when the app project sets the version in its `Sdk` attribute |
| `sdkSource` / `sdkPackage` / `sdkVersion` | No usable `Uno.Sdk` version — `errors` says what was checked, see [No Uno.Sdk version found](#no-unosdk-version-found) |
| `sdkPath` | The SDK package is not restored — run `dotnet restore` |
| `packagesJsonPath` | SDK package is restored but `packages.json` is missing inside it — the package may be corrupted |
| `devServerPackageVersion` | `Uno.WinUI.DevServer` is not listed in `packages.json` |
| `devServerPackagePath` | The DevServer package is not in the NuGet cache — run `dotnet restore` |
| `devServerHostPath` | The host executable is not found for the current .NET TFM — your .NET version may not match the package |
| `dotNetVersion` / `dotNetTfm` | `dotnet --version` failed — verify your .NET SDK installation |
| `settingsPackageVersion` | `uno.settings.devserver` is not listed in `packages.json` (non-critical) |

## Exit code

| Code | Meaning |
|------|---------|
| `0` | All checks passed — no errors detected |
| `1` | One or more errors were reported |

## JSON mode

Pass `--json` to get the full discovery result as a JSON object, suitable for scripting, CI pipelines, or consumption by AI agents:

```bash
uno-devserver disco --json
```

The output contains all the same keys as the table, plus the `warnings` and `errors` arrays.

## Add-ins only mode

Pass `--addins-only` to output only the resolved add-in DLL paths:

```bash
# Semicolon-separated (default)
uno-devserver disco --addins-only

# JSON array
uno-devserver disco --addins-only --json
```

## Common diagnostic scenarios

### No Uno.Sdk version found

```text
sdkVersion         <null> (missing Uno.Sdk in a project's Sdk attribute or global.json's msbuild-sdks)
```

Either `disco` runs outside of an Uno Platform workspace, or nothing sets the `Uno.Sdk` version. Run it from the directory of your solution or app project, or name the solution with `--solution`. If no version is set, add it to the app project's `Sdk` attribute:

```xml
<Project Sdk="Uno.Sdk/6.6.29">
```

or to a `global.json` next to your solution or above it:

```json
{
  "msbuild-sdks": {
    "Uno.Sdk": "6.6.29"
  }
}
```

See [Updating the Uno Platform version](xref:Uno.Development.UpgradeUnoNuget) for details.

> [!NOTE]
> A solution file is not required: without one, `disco` reads the Uno app project it finds under the folder, reported as `selectedProjectPath` (see [Solution-less workspaces](xref:Uno.DevServer#solution-less-workspaces)). With no project either, set the version in `global.json`, or pass it with `--sdk-version` or `UNO_SDK_VERSION`.

### App projects using different versions

```text
errors:
- Workspace could not be resolved.
- The app projects use different Uno.Sdk versions: Uno.Sdk 6.6.29 in C:\src\MyApp\MyApp.csproj, and Uno.Sdk 6.5.36 in C:\src\Other\Other.csproj. Use the same version in every app project.
```

The Dev Server runs one `Uno.Sdk` version per solution, so it doesn't choose between them. Set the same version in both projects. A library using another version than the app is only a warning.

With `--json`, the reason is also in `unoSdkError`.

### Several solutions in the same folder

```text
errors:
- Workspace could not be resolved.
candidateSolutions:
- C:\src\MyApp\MyApp.sln
- C:\src\MyApp\MyApp-Copy.sln
```

`resolutionKind` is `Ambiguous`: more than one Uno Platform solution is equally close to the folder, and `disco` cannot tell which one you work with. A solution in the folder itself wins over those in its subfolders. Name it with `--solution`, for example `uno-devserver disco --solution MyApp.sln`. Visual Studio and VS Code pass the solution they opened, so they are not affected. If `--solution` cannot be used, `warnings` says why.

### Several app projects and no solution

```text
errors:
- Workspace could not be resolved.
candidateProjects:
- C:\src\MyApps\First\First.csproj
- C:\src\MyApps\Second\Second.csproj
```

`resolutionKind` is `Ambiguous`: the folder has no solution, and more than one Uno app project is equally close to it. Run `disco` from the folder of the project you work with, or pass the project with `--workspace`, for example `uno-devserver --workspace First/First.csproj disco`.

### SDK package not restored

```text
sdkPath            <null> (missing restored Uno.Sdk package in NuGet cache)
```

The Uno SDK version shown as `sdkVersion` has not been restored yet. Run `dotnet restore` and try again.

### Host not found for current .NET version

```text
devServerHostPath  <null> (missing Uno.WinUI.DevServer host for current dotnet TFM)
dotNetTfm          net11.0
```

The DevServer package does not contain a host for the .NET version you are running. Verify that the `dotNetTfm` shown matches the .NET version supported by your Uno SDK version.

### DevServer package version missing

```text
devServerPackageVersion  <null> (missing Uno.WinUI.DevServer entry in packages.json)
```

The SDK's `packages.json` does not reference `Uno.WinUI.DevServer`. This may indicate a corrupted or incomplete SDK package.

## See also

- [Dev Server overview](xref:Uno.DevServer)
- [Hot Reload](xref:Uno.Features.HotReload)
- [Issues related to AI Agents](xref:Uno.UI.CommonIssues.AIAgents)
