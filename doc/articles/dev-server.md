---
uid: Uno.DevServer
---

# Dev Server

The Dev Server is the local development companion that enables productive inner-loop features in Uno Platform, such as Hot Reload, design-time updates, and IDE integration. It runs as a lightweight HTTP process and maintains a bidirectional channel with the IDE and the running application.

## Overview

- Provides a transport between the IDE and the running application to exchange development-time messages
- Powers Hot Reload and Hot Design experiences by delivering code and XAML updates
- Starts automatically and stays out of the way; you usually do not have to configure it

## Prerequisites

- Requires .NET SDK, [same version as uno](xref:Uno.Development.NetVersionSupport)
- Works in Debug builds, where connection information is embedded so the app can reach the Dev Server

## When and how the Dev Server starts

> [!NOTE]
> The Dev Server starts only when Uno Platform packages are referenced by your project(s).
>
> [!NOTE]
> The Dev Server won't start until NuGet package restore has completed successfully (a failed or pending restore prevents startup).

1. Open the solution (or, for solution-less workspaces, the folder containing your project): the IDE reserves a free TCP port and writes it to each project's .csproj.user file under the UnoRemoteControlPort property.
2. Build/run in Debug: the app is built with the Dev Server connection information.
3. Launch the app (Debug): the app connects back to the Dev Server.
4. Develop: the IDE and app exchange development-time messages (e.g., Hot Reload updates).

## Command-line (advanced usage for specific scenarios)

You can manage the Dev Server from the command line using the dotnet tool `Uno.DevServer` (command: uno-devserver):

- `uno-devserver start`: Start the Dev Server for the current folder: its solution, or its Uno app project when there is no solution
- `uno-devserver stop`: Stop the Dev Server attached to the current directory
- `uno-devserver list`: List running Dev Server instances
- `uno-devserver disco`: Inspect the environment — see [Diagnostics (disco)](xref:Uno.Features.DevServerDisco)
- `uno-devserver app <verb>`: Call one App MCP tool from a shell, with an exit code (start the app, find elements, click, screenshot, Hot Reload status) — see [Driving the app from a shell](xref:Uno.Features.DevServerAppCommands)
- `uno-devserver cleanup`: Terminate stale Dev Server processes
- `uno-devserver login`: Open the Uno Platform settings application
- `uno-devserver mcp status [<client>]`: Inspect Uno MCP registration state across supported clients
- `uno-devserver mcp install <client> | --all-ides`: Register the Uno MCP entries for a supported client (or all detected clients)
- `uno-devserver mcp uninstall <client> | --all-ides`: Remove the Uno MCP entries for a supported client (or all detected clients)

  These commands accept additional flags: `--workspace`, `--channel`, `--tool-version`, `--servers`, `--all-scopes`, `--dry-run`, `--json`. When the target agent provides a CLI (Claude Code, Codex, Gemini), `mcp install` delegates to the agent's own `mcp add` command automatically, falling back to file-based registration when the CLI is not available. See [The Uno Platform MCPs — Command reference](xref:Uno.Features.Uno.MCPs) for details.
- `--mcp-app`: Run an MCP proxy mode for integration with MCP-based tooling
- `--port | -p <int>`: Optional port value for MCP proxy mode
- `--mcp-wait-tools-list`: Wait for the upstream Uno App tools to become available before responding to clients. Use this when working with MCP agents that do not react to `tools/list_changed` (for example, Codex or Claude Code).
- `--force-roots-fallback`: Legacy explicit override. The DevServer auto-detects when the client does not advertise the MCP roots capability and exposes the `uno_app_initialize` tool automatically, so this flag is rarely needed.
- `--force-generate-tool-cache`: Deprecated (no-op). Kept for backward compatibility.
- `--workspace <path>`: The folder the Dev Server works in, instead of the current working directory: its solution, or its Uno app project when it has no solution (see [Solution-less workspaces](#solution-less-workspaces)). It can also name an app project (`--workspace MyApp/MyApp.csproj`): its folder is the one worked in, and that project is selected, even when other app projects sit next to it. Useful when starting the DevServer manually (e.g., CI agents). `--solution-dir <path>` is its former name and still works. The `mcp status`, `mcp install` and `mcp uninstall` commands keep their own `--workspace`, described above.
- `--solution <path>`: In MCP mode (`--mcp-app`, `mcp serve`), the `.sln`/`.slnx` the DevServer serves, wherever it is on a local drive. It is selected explicitly, as with the `uno_app_select_solution` tool, stays selected across file changes and MCP roots, and takes precedence over `--workspace`. A relative path is resolved against the current working directory. An unusable value (missing, repeated, not a `.sln`/`.slnx`, not found, or on a network share) stops the command with exit code 2; a solution no Uno.Sdk version applies to stays selected, and the DevServer starts once one does (`uno_health` reports why it waits).
- `--sdk-version <version>` and `--sdk-package <Uno.Sdk|Uno.Sdk.Private>`: The Uno.Sdk version to use when no app project has one, through its `Sdk` attribute or `global.json`. They don't apply to a solution with no project using the Uno.Sdk. They take precedence over the `UNO_SDK_VERSION` and `UNO_SDK_PACKAGE` environment variables, and are ignored, with a warning, when a file pins a version. With `app`, give them before it: what follows goes to the tool. See [Managing the Uno.Sdk version](xref:Uno.Features.Uno.Sdk#managing-the-unosdk-version) for the full order.

  `start`, `stop`, `disco` and `health` also take `--solution`, which Visual Studio and VS Code pass with the solution they opened. These commands use the workspace of that solution, even when `--workspace` names another folder, so a folder that holds several solutions sharing one `global.json` is not ambiguous. If the value cannot be used (missing, repeated, not a `.sln`/`.slnx`, or on a network share), or no Uno.Sdk version applies to the solution, the workspace is discovered from the folder as usual and a warning says why: `disco` and `health` report it in their output. `start` still passes an existing solution to the Dev Server.

### Solution-less workspaces

A solution file is not required to use the Dev Server, nor is a `global.json`. When no `.sln` or `.slnx` file is found in the folder or up to three levels below it, the Dev Server looks for Uno app projects the same way: `.csproj` files using the `Uno.Sdk` that set `OutputType` to `Exe` or `WinExe`. The one it finds is the workspace's project:

- Its `Uno.Sdk` version comes from its `Sdk` attribute (`<Project Sdk="Uno.Sdk/x.y.z">`), else from `global.json`, else from `--sdk-version` or `UNO_SDK_VERSION`. See [Managing the Uno.Sdk version](xref:Uno.Features.Uno.Sdk#managing-the-unosdk-version).
- The workspace is the folder of the `global.json` that declares the `Uno.Sdk`, if any, else the project's folder.
- Libraries are not candidates. A solution is used instead of the project when it lists the project from a folder above (up to the repository root), as when you start from a project folder of a solution, so the Dev Server is the one your IDE uses. A solution under the folder is used too, unless no `Uno.Sdk` version applies to it.
- In VS Code, C# Dev Kit opens a folder without a solution through a temporary one it keeps in VS Code's workspace storage, and the Uno Platform extension passes it as `--solution`. The Dev Server uses its app project instead, so the Dev Server VS Code starts is the one an agent or the CLI finds from the project's folder.
- The Dev Server writes its port to the project's `.csproj.user`, so the app built from it connects back, as it does for each project of a solution.

`uno-devserver disco` shows the project it picked as `selectedProjectPath`. When several app projects are equally close to the folder, none is picked (`resolutionKind` is `Ambiguous`, and `candidateProjects` lists them): run the command from the project's folder, or pass the project itself with `--workspace <path to its .csproj>`. A folder with no project can still be a workspace when you select it with `--workspace` and its own `global.json` declares the `Uno.Sdk`.

For example, with an app project that pins its `Uno.Sdk` version and no solution or `global.json`:

```bash
cd MyApp                         # MyApp.csproj: <Project Sdk="Uno.Sdk/6.6.29">
uno-devserver disco              # selectedProjectPath: ...\MyApp\MyApp.csproj
uno-devserver start              # writes UnoRemoteControlPort to MyApp.csproj.user
dotnet run -f net10.0-desktop    # the app connects to the Dev Server
# Edit MainPage.xaml or a .cs file: the change is applied to the running app.
uno-devserver stop
```

> [!NOTE]
> Hot Reload needs the app to run with the `DOTNET_MODIFIABLE_ASSEMBLIES` environment variable set to `debug`, which IDEs set when debugging. With `dotnet run`, add it to the launch profile in `Properties/launchSettings.json`, as below; without it, the app connects but every update fails with "The assembly can not be edited or changed".
>
> ```json
> "MyApp (Desktop)": {
>   "commandName": "Project",
>   "compatibleTargetFramework": "desktop",
>   "environmentVariables": {
>     "DOTNET_MODIFIABLE_ASSEMBLIES": "debug"
>   }
> }
> ```

> [!NOTE]
> Solution-less workspaces are supported starting with **Uno.Sdk 6.6**. On earlier versions the Dev Server starts, but Uno Platform Studio add-ins are not loaded.

For more information about Uno MCP registration, native-client alternatives, and supported MCP workflows, see [The Uno Platform MCPs](xref:Uno.Features.Uno.MCPs).

## Hot Reload

The Dev Server enables Hot Reload for a faster inner loop:

- C# Hot Reload for managed code changes
- XAML and resource updates without restarting the app
- Asset updates in supported scenarios

## Security

- Uses a random local port, making it hard to guess
- Intended for local development only and relies on your local network security
- Do not expose the Dev Server to untrusted networks

> [!IMPORTANT]
> The Dev Server is a development-time facility. It is not required nor recommended for production deployments.

## Troubleshooting

### [**Common issues**](#tab/common-issues)

> [!TIP]
> Run `uno-devserver disco` to inspect your Dev Server environment at a glance.
> Look for `<null>` values — they indicate missing components. See [Diagnostics (disco)](xref:Uno.Features.DevServerDisco) for details.

- The TCP port number used by the app to connect back to the IDE is located in the <UnoRemoteControlPort> property of the [ProjectName].csproj.user file. If the port number does not match with the one found in the Uno Platform - Hot Reload output window, restart your IDE.
- If the Dev Server does not start, ensure NuGet restore has completed successfully and Uno Platform packages are referenced by your project(s).

### [**Visual Studio**](#tab/vswints)

- The Output window in Visual Studio includes an output category named `Uno Platform`. Diagnostic messages from the Uno Platform VS extension appear there. To enable logging, set MSBuild project build output verbosity to at least "Normal" (above "Minimal"). These changes should take effect immediately without a restart; if you do not see additional logs, try restarting Visual Studio. For more details on build log verbosity, refer to the [official Visual Studio documentation](https://learn.microsoft.com/en-us/visualstudio/ide/how-to-view-save-and-configure-build-log-files?view=vs-2022#to-change-the-amount-of-information-included-in-the-build-log).  

    If you need to share logs when opening an issue on the GitHub [Uno Platform repository](https://github.com/unoplatform/uno), set verbosity to **Diagnostic** to provide the most detailed logs for investigation.

    **Steps to change MSBuild output verbosity:**
    1. Open **Tools > Options > Projects and Solutions > Build and Run**, then set **MSBuild output verbosity** to **Diagnostic** or the required level.

       ![MSBuild output verbosity drop-down](Assets/features/hotreload/vs-msbuild-output-verbosity.png)
    2. Restart Visual Studio, re-open your solution, and wait a few seconds.
    3. Go to **View > Output**.
    4. In the Output window, select `Uno Platform` from the drop-down.

       ![Uno Platform output drop-down](Assets/features/hotreload/vs-uno-platform-logs.png)

### [**Visual Studio Code**](#tab/vscodets)

- The Output window in Visual Studio Code includes an output category named `Uno Platform` in its drop-down menu. Diagnostic messages from the Uno Platform VS Code extension appear there.

    **Steps to see the `Uno Platform` output:**  
    1. In the status bar at the bottom left of VS Code, ensure `NameOfYourProject.csproj` is selected (by default `NameOfYourProject.sln` is selected).

       ![.csproj selection in Visual Studio Code](Assets/features/hotreload/vscode-csproj-selection.png)
    2. Wait a few seconds.
    3. Go to **View > Output**.
    4. In the Output window, select `Uno Platform` from the drop-down.

       ![`Uno Platform` output drop-down](Assets/features/hotreload/vs-code-uno-platform-hr-output.png)

### [**Rider**](#tab/riderts)

- The Output window in Rider includes an output category named `Uno Platform` in its sidebar. Diagnostic messages from the Uno Platform Rider plugin appear there.

    **Steps to see the Uno Platform output:**  
    1. In the sidebar at the bottom left of Rider, click on the Uno Platform logo.

       ![Uno Platform output logo](Assets/features/hotreload/rider-uno-platform-output.png)
    2. In the Output window, select **LEVEL: Trace** from the drop-down.

       ![Level output drop-down](Assets/features/hotreload/rider-output-level-trace.png)

---

## See also

- [The Uno Platform MCPs](xref:Uno.Features.Uno.MCPs) — how to register, inspect, and uninstall Uno MCP entries across supported agents.
- [Diagnostics (disco)](xref:Uno.Features.DevServerDisco) — inspect your environment and tool resolution.
- [Driving the app from a shell (`app`)](xref:Uno.Features.DevServerAppCommands) — call the App MCP tools from scripts, CI, and agent hooks.
- [Supported agents and features](xref:Uno.GetStarted#supported-agents-features) — per-agent capability summary.
- Per-agent setup guides: [Claude Code](xref:Uno.GetStarted.AI.Claude), [Codex CLI](xref:Uno.GetStarted.AI.Codex), [Cursor](xref:Uno.GetStarted.AI.Cursor), [GitHub Copilot CLI](xref:Uno.GetStarted.AI.CopilotCLI), [Google Antigravity](xref:Uno.GetStarted.AI.GoogleAntigravity).
- [Troubleshooting AI Agents](xref:Uno.UI.CommonIssues.AIAgents).
