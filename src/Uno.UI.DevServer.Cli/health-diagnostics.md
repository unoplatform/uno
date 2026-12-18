# Health & Diagnostics

`HealthService` exposes an always-available `uno_health` MCP tool and a `uno://health` resource so AI agents can inspect DevServer state even before the upstream Host is ready. The CLI also exposes `uno.devserver health`, with `--json` returning the same `HealthReport` payload. The bridge also exposes `uno_app_select_solution` (see [Solution selection](#solution-selection)).

## Active Server Ownership

`list`, `disco`, and `health` all need enough runtime detail to answer one practical question: **who started the DevServer that is currently running for this workspace?**

To support that, active server diagnostics should include:

- `ProcessId`
- `ParentProcessId`
- `IdeChannelId`
- a bounded **process ancestry chain** displayed ancestor-first (`IDE → ... → dotnet → Host`) with PID + process name (up to 8 levels)

The ancestry chain is diagnostic only. It helps callers distinguish:

- a host launched by the current IDE session
- a host launched by another IDE
- a host launched indirectly by an MCP server or shell

This is especially important when `uno.devserver start --ideChannel ...` reuses an existing Host and updates the active IDE channel in-place instead of killing the Host.

## Data Flow

```
DevServerMonitor.LastDiscoveryInfo
  --> DiscoveryIssueMapper.MapDiscoveryIssues()   (discovery issues)
  --> HealthService.BuildHealthReport()            (+ runtime issues)
  --> HealthReport { Status, Issues[] }
  --> DiscoverySummary { ..., ActiveServers[] }
```

## Key Files

| File | Role |
|------|------|
| `Mcp/HealthService.cs` | Produces `uno_health` tool and `uno://health` resource |
| `Mcp/HealthReport.cs` | Data model, `IssueCode` enum, `ValidationSeverity` enum |
| `Mcp/HealthReportFactory.cs` | Shared builder for MCP and CLI health reports |
| `Helpers/HealthReportFormatter.cs` | Plain-text / JSON rendering for CLI health output |
| `Mcp/DiscoveryIssueMapper.cs` | Static mapper: `DiscoveryInfo` --> `ValidationIssue[]` |

## Discovery-Time Issues (`DiscoveryIssueMapper`)

Static mapper that converts `DiscoveryInfo` fields into `ValidationIssue[]`. Issues are evaluated in order; some trigger an early exit (no further checks):

| IssueCode | Severity | Trigger | Early exit? |
|-----------|----------|---------|-------------|
| `WorkspaceNotResolved` | Fatal | Solutions exist, but no Uno.Sdk version applies to any of them; the message carries the reason (none pinned, an invalid `--sdk-package`, a file that can't be read) | Yes |
| `UnoSdkPinsConflict` | Fatal | The app projects use different Uno.Sdk versions, whether or not the workspace resolved; the message names both | Yes |
| `WorkspaceAmbiguous` | Warning | Multiple Uno workspaces match equally well | Yes |
| `UnoSdkVersionNotFound` | Fatal | The workspace resolved, but no project, `global.json`, flag or variable gives an Uno.Sdk version | Yes |
| `SdkNotInCache` | Fatal | `UnoSdkPath` is null | Yes |
| `PackagesJsonNotFound` | Warning | `PackagesJsonPath` is null | No |
| `DotNetNotFound` | Fatal | `DotNetVersion` is null | No |
| `DevServerPackageNotCached` | Fatal | Version known but path is null | No |
| `HostBinaryNotFound` | Fatal | Package path + TFM known but `HostPath` is null | No |
| `AddInPackageNotCached` | Warning | Settings version known but path is null | No |
| `AddInDiscoveryFallback` | Warning | `AddInDiscoveryFailed` is true | No |

Older versions of the CLI report `GlobalJsonNotFound` (no `global.json`) or `UnoSdkNotInGlobalJson` (it doesn't declare the Uno.Sdk) instead of `UnoSdkVersionNotFound`, from when only `global.json` could set the version.

## Runtime Issues (`HealthService`)

These are added directly by `HealthService.BuildHealthReport()`:

| IssueCode | Severity | Trigger |
|-----------|----------|---------|
| `HostNotStarted` | Fatal | DevServer not yet started |
| `NoSolutionFound` | Warning | No `.sln` or `.slnx` file found in working directory tree |
| `WorkspaceNotResolved` | Fatal | An explicitly selected solution is not served (see [Solution selection](#solution-selection)) |
| `HostCrashed` | Warning/Fatal | Connection state `Reconnecting` / `Degraded` |
| `HostUnreachable` | Warning | Started but not yet connected |
| `HostMcpEndpointNotAvailable` | Fatal | Host responds to HTTP but `/mcp` returns 404/400 — the host version predates MCP support (requires 6.6 or later). The MCP bridge cannot function without this endpoint. Remediation: upgrade the Uno.WinUI.DevServer package. |
| `UpstreamError` | Fatal | Upstream task faulted |

## Non-Mapped `IssueCode` Values

Three codes exist in the `IssueCode` enum but are **not currently mapped** in CLI code -- reserved for Host-side or future use:

- `DotNetVersionUnsupported`
- `AddInLoadFailed`
- `AddInBinaryNotFound`

## Uno.Sdk version

`UnoSdkVersionResolver` (shared with the Visual Studio extension) finds the Uno.Sdk version of a solution without running MSBuild:

1. The app projects decide (`OutputType` `Exe`/`WinExe` in the project file; every project when none sets it). Each uses its `Sdk` attribute (`Sdk="Uno.Sdk/x.y.z"`, or `<Sdk Name="Uno.Sdk" Version="x.y.z" />`), else the `msbuild-sdks` of the nearest `global.json` above the solution, as NuGet's SDK resolver does. App projects using different versions are an error naming both.
2. A library pinning another version, and a `global.json` entry an app's attribute overrides, are reported as warnings. Such a library needs fixing: MSBuild uses the first version it resolves for both (`MSB4240`), which is the app's when building the app, but can be the library's when building the solution.
3. `--sdk-version` / `--sdk-package`, else `UNO_SDK_VERSION` / `UNO_SDK_PACKAGE`, only when no app has a version; otherwise they are reported as ignored. They don't apply to a solution none of whose projects uses the Uno.Sdk, so a non-Uno solution next to an Uno one doesn't become a candidate.

A version that isn't a NuGet version (1 to 4 numbers, optional pre-release and build metadata) is ignored with a warning, from any source.

The workspace is the folder of the `global.json` declaring the Uno.Sdk, else the solution's folder. `disco` reports where the version came from as `sdkSource` (`project`, `global.json`, `environment`, `command-line`) and `sdkSourcePath`. Editing a `.csproj`, `global.json` or solution re-resolves the workspace, also for a project the solution lists from outside the workspace folder. While one of them can't be read, for example because an edit left it malformed, a running DevServer keeps its workspace and version, with a warning.

## Solution selection

`uno_app_select_solution` accepts the absolute local path of any `.sln`/`.slnx` an Uno.Sdk version applies to (see [Uno.Sdk version](#unosdk-version)), inside or outside the workspace: `candidateSolutions` are suggestions, not a filter. An explicit selection (that tool, or `--solution` at startup) stays in place across file changes and MCP roots until another one is made; while it is not served, health is unhealthy, still reports it as `SelectedSolutionPath`, and raises `WorkspaceNotResolved` (or `UnoSdkPinsConflict`) naming the cause (the file is missing, or no Uno.Sdk version applies to it, and why) in place of the `HostCrashed` / `HostUnreachable` advice to wait.

## Notable HealthReport Fields

| Field | Type | Description |
|-------|------|-------------|
| `DiscoveredSolutions` | `string[]?` | `.sln`/`.slnx` paths relative to the active monitor working directory, including the selected solution when the depth-limited scan does not reach it. This may be `null` when a caller omits the field, or an empty array when discovery completed with no candidates. |
| `ConnectionState` | `ConnectionState?` | Lifecycle state of the MCP bridge (see `Mcp/ConnectionState.cs` for state diagram) |
| `EffectiveWorkspaceDirectory` | `string?` | Resolved workspace directory used for discovery and cache identity |
| `SelectedSolutionPath` | `string?` | Solution selected for the current workspace |
| `SelectedProjectPath` | `string?` | Uno app project of a workspace without a solution, which the host is started with (`--solution`) |
| `CandidateProjects` | `string[]?` | Uno app projects found when the folder has no solution; several equally close ones make the workspace `Ambiguous` |
| `SelectionSource` | `WorkspaceSelectionSource?` | Whether the current selection was automatic, roots-confirmed, or explicitly user-selected |
| `ResolutionKind` | `WorkspaceResolutionKind?` | How the workspace was selected (`CurrentDirectory`, `AutoDiscovered`, `Ambiguous`, `NoValidWorkspace`, `NoCandidates`) |
| `Discovery` | `DiscoverySummary?` | Full discovery info including `ActiveServers[]` with `IsInWorkspace`, `IdeChannelId`, and process ancestry |

## `start --ideChannel` reuse semantics

When a Host already exists for the selected solution:

- `uno.devserver start` without `--ideChannel` keeps the existing "already running" behavior
- `uno.devserver start --ideChannel <id>` reuses the Host and replaces the active IDE channel without restarting the process

Because the Host stays alive, `health` and `disco` must show the updated `IdeChannelId` and current process ancestry so launchers can verify that the running instance was reused rather than respawned.

### IDE channel lifecycle logging

The Host emits the following diagnostic logs during channel operations:

| Log level | Message | When |
|-----------|---------|------|
| Information | `IDE channel rebind requested: {ChannelId}` | HTTP POST hits the rebind endpoint |
| Information | `IDE channel pipe created: \\.\pipe\{ChannelId}` | Named pipe server stream created |
| Information | `IDE channel {ChannelId}: waiting for client connection...` | `WaitForConnectionAsync` begins |
| Information | `IDE channel {ChannelId}: client connected, JsonRpc attached.` | Client connected, RPC active |
| Warning | `IDE channel {ChannelId}: session was superseded` | Another rebind replaced this session |
| Warning | `IDE channel {ChannelId}: wait for connection was cancelled.` | Session CTS was cancelled |
| Debug | `IDE channel {ChannelId} is already active, skipping rebind.` | Idempotent rebind (same channelId) |

The CLI also forwards the Host subprocess stdout/stderr at Debug level on success, so IDE extensions can see reuse decisions (`"A DevServer is already running..."`) and rebind POST results.

## Health Status

```
Fatal issue present --> Unhealthy
Warning(s) only     --> Degraded
No issues           --> Healthy
```

## Adding New IssueCode Values

1. Add the new value to the `IssueCode` enum in `Mcp/HealthReport.cs`
2. Add mapping logic in `DiscoveryIssueMapper.cs` (if discovery-related) or `HealthService.BuildHealthReport()` (if runtime-related)
3. Add test in `Given_DiscoveryIssueMapper.cs` verifying the trigger condition and severity
