# Hot-Reload Workspace: Property Whitelist & Runtime-Reported TFM Filtering

## Overview & Objectives

The dev-server initializes its Roslyn `MSBuildWorkspace` by replicating the *build-time*
environment of the connecting application: ~20 MSBuild properties captured at build by the
`RemoteControlGenerator` (`ProjectConfigurationAttribute`), sent through `ConfigureServer`,
and re-applied as **global properties** on the workspace. The head project's TFM travels the
most fragile path of all: `TargetFramework` (captured) → renamed to
`UnoHotReloadTargetFramework` (server, `GetWorkspaceProperties`) → promoted back to
`TargetFramework` during evaluation by `buildTransitive/Uno.WinUI.DevServer.props`
(app-side package import, `UnoIsHotReloadHost` gated).

When **any** link of that chain fails, the evaluated `TargetFramework` is empty and Roslyn's
`MSBuildWorkspace` enumerates **every** entry of `TargetFrameworks` — one project per TFM —
so the workspace contains `net10.0-android`, `net10.0-ios`, `net10.0-browserwasm` *and*
`net10.0-desktop` flavors of the head while a desktop app is being debugged. Two failure
modes follow:

1. **Blocked updates** — the non-running flavors fail to compile in the workspace context
   (e.g. Android: `error CS0433: The type 'ApplicationActivity' exists in both
   'Uno.UI.Runtime.Skia.Android' and 'Uno.UI'`), and since
   `HotReloadManager.GetCompilationErrors` scans **all** projects of the solution, every
   cycle ends with `Hot reload blocked by N compilation error(s)`.
2. **Dead init** — flavors that were never built have no output assembly
   (`CompilationOutputInfo.AssemblyPath` missing/null), which forces
   `EmitCompilationOutputAsync` over the whole solution at init; the broken flavor fails the
   emit and hot-reload never comes up.

A field regression made this chain break in practice (VS Code extension
[uno.vscode#1351](https://github.com/unoplatform/uno.vscode/pull/1351): `.csproj.user`
write/delete churn at dev-server startup interacting with the build-time property capture),
but the fragility is structural: the design couples workspace correctness to build-time
capture, IDE build orchestration, and app-side package imports — three things the server
does not control.

### Key objective

Make the hot-reload workspace initialization **deterministic and independent of build-time
property capture**:

1. Pass only a small **whitelist** of global properties to the workspace.
2. Let `MSBuildWorkspace` load the head project **naturally** (all TFM flavors).
3. Filter the resulting **solution snapshot**, keeping only the head flavor that matches the
   TFM the **running app reports at runtime** through `ConfigureServer`.
4. Retire the `UnoHotReloadTargetFramework` promotion machinery (server side).

---

## Verified facts (investigation grounding)

These were established empirically (Roslyn 4.14 `MSBuildWorkspace` + BuildHost, .NET 10 SDK)
and from source review; they constrain the design:

| # | Fact | Consequence |
|---|------|-------------|
| F1 | Roslyn enumerates per-TFM projects **iff** evaluated `TargetFramework` is empty and `TargetFrameworks` is non-empty (`ProjectFile.GetProjectFileInfosAsync`). | Empty/missing TFM ⇒ all-flavor load. Nothing in between. |
| F2 | The `UnoHotReloadTargetFramework` promotion works whenever the value reaches evaluation — including through `nuget.g.props`-style guarded imports and against conflicting `.csproj.user` content. | The server-side mechanism is not the weak link; the *value* is. Replacing capture with a runtime-reported value fixes the class. |
| F3 | `MSBuildWorkspace` is `sealed`; `CanApplyChange` does **not** support `ApplyChangesKind.RemoveProject`; no selective-removal API (verified against Roslyn 17.14 sources). | Flavor filtering must happen on **`Solution` snapshots**, not by mutating the workspace. |
| F4 | The Uno HR pipeline already operates on snapshots: `HotReloadManager` owns its `CurrentSolution`; `WatchHotReloadService.CreateAsync` captures `workspace.CurrentSolution` once; `EmitCompilationOutputAsync` has a `Solution` overload. The inner workspace is only used for services and `Dispose`. | Filtering once, right after `OpenProjectAsync`, propagates everywhere. |
| F5 | Uno source generators condition hot-reload codegen on **`Configuration`** (`_isHotReloadEnabled = _isDebug`) and the optional `UnoForceHotReloadCodeGen` override. `BuildingInsideVisualStudio` / `UnoPlatformIDE` are **telemetry-only** in generators. | `Configuration` is the only captured property that shapes compiled output. The VS-session echoes are safe to drop. |
| F6 | On the VS Code path, all VS-specific properties (`BuildingInsideVisualStudio`, `Solution*`, `LangID`, `DevEnvDir`, …) have been captured **empty** forever — that path already runs essentially property-less. | Dropping the VS echoes cannot regress anything VS Code-shaped; the exposure is VS/Rider only, and limited (see whitelist rationale). |

---

## Design

### D1 — Runtime-reported TFM in `ConfigureServer`

The running application knows its runtime; it must report it explicitly. A new field is
added to the `ConfigureServer` message, populated **at runtime** by the client — *not*
captured from MSBuild at build time.

- The `Uno.UI.RemoteControl` client ships per-flavor (`netcoremobile`, `Skia`, `Wasm`,
  `Reference`), so the **platform identifier** is compile-time knowledge of the client
  assembly (`android` / `ios` / `tvos` / `maccatalyst` / `browserwasm` / skia-desktop), and
  the **framework version** comes from the runtime (`Environment.Version`). One exception:
  the skia flavor serves every skia-rendering head — desktop **and** browser
  (`netX.0-browserwasm` with the skia renderer) — so it completes the compile-time knowledge
  with a runtime check (`OperatingSystem.IsBrowser()` → `browserwasm`, otherwise the
  skia-desktop pseudo-platform).
- The value is a *normalized runtime descriptor*, not a raw TFM string reconstruction —
  the skia client cannot (and must not) guess whether the head TFM was spelled
  `net10.0-desktop` or `net10.0`; the matching rules below treat those as equivalent.

Deriving the TFM from `HotReloadInfoPath` (which happens to embed
`obj/<Configuration>/<tfm>/…`) was considered and **rejected as a product mechanism**:
output paths are user-customizable. It remains acceptable as a *test-fixture* shortcut.

**Backward compatibility** (old client → new server): when the field is absent, fall back to
`ConfigureServer.MSBuildProperties["TargetFramework"]` (legacy capture). When that is also
missing/empty: keep **all** flavors and emit an explicit warning naming the situation and
its consequence (see D6) — never worse than today's behavior.

### D2 — Global-properties whitelist

Global-property handling switches from deny-list (`IsValidProperty`) to a **whitelist**,
applied in `CompilationWorkspaceProvider` (`_globalPropertiesAllowList`).
Properties passed to `MSBuildWorkspace.Create`:

| Property | Why it stays |
|----------|--------------|
| `UnoIsHotReloadHost` (server-set, `True`) | The one marker letting projects/packages adapt their evaluation to the HR workspace. |
| `Configuration` | The only capture that shapes compilation (F5): `DEBUG` constants, `Optimize`, generator HR gates. In practice HR is Debug-only (Release HR was attempted and abandoned; runtime support is gone), but keeping it is free insurance and keeps the workspace aligned with whatever the app was actually built as. |
| `Platform` | Companion of `Configuration`; `AnyCPU` default makes it near-inert, kept for symmetry with the app build. |
| `SolutionFileName`, `SolutionDir`, `SolutionExt`, `SolutionPath`, `SolutionName` | The workspace opens a *project*; these restore the solution context for projects whose evaluation references `$(SolutionDir)`-style anchors. Inert otherwise. |

Everything else is dropped, notably:

- `TargetFramework` / `UnoHotReloadTargetFramework` — replaced by D3. The server stops
  emitting the promotion property entirely (“drop the property”).
- `UnoHotReloadRuntimeIdentifier` — dropped. **Known-limitation note**: the Rider
  2024.3 + Android scenario where the app was built with `RuntimeIdentifier` +
  `AppendRuntimeIdentifierToOutputPath` (RID-suffixed output paths) loses the exact
  baseline-path match and falls back to baseline re-emission at init. That fallback does
  **not** keep the module identity (see D7: the emit's PDB format and compilation differ
  from the build's, so the MVID changes); the RID-specific baseline alignment of spec 051
  is what re-points the baseline in that case.
- `BuildingInsideVisualStudio`, `LangName`, `LangID`, `DevEnvDir`,
  `UseHostCompilerIfAvailable`, `DefineExplicitDefaults`,
  `VSIDEResolvedNonMSBuildProjectOutputs` — VS session echoes; telemetry-only in
  generators (F5); CLI-style evaluation is the more correct semantic for a headless
  design-time build.
- `UnoRemoteControlPort` — only shifts an attribute constant in the workspace's own
  generated `RemoteControl.g.cs`; EnC-neutral (deltas are computed between workspace
  snapshots, both of which carry the same generated content).
- `UnoRuntimeIdentifier` / `UnoWinRTRuntimeIdentifier` — recomputed by the Uno.Sdk during
  evaluation in single-project apps; captured value adds nothing (legacy non-single-project
  apps define them in their project files, which the workspace evaluates anyway).
- `OutputPath`, `IntermediateOutputPath`, `AppendRuntimeIdentifierToOutputPath`,
  `RuntimeIdentifier` — already excluded from globals today; they remain **read** server-side
  (file-watch filtering via `Trim`, diagnostics) from `ConfigureServer.MSBuildProperties`.
- `UnoHotReloadDiagnosticsLogPath` — consumed by the server before workspace creation;
  never needed to be a global property.
- `MSBuild*` — forbidden by Roslyn, unchanged.

**Package-props compatibility**: `buildTransitive/Uno.WinUI.DevServer.props` (the
`UnoIsHotReloadHost`-gated promotion block) ships with *applications* and must keep its
current content for now — an **older** dev-server talking to a newer app still sets
`UnoHotReloadTargetFramework` and needs the promotion. The new server simply never sets the
promoted properties, making the block inert. The props cleanup is a follow-up once servers
predating this spec are out of support.

### D3 — Post-load head-flavor filtering (solution snapshot)

After `OpenProjectAsync` succeeds:

1. **Identify head flavors**: projects whose `FilePath` equals `ConfigureServer.ProjectPath`
   (full-path normalized, `OrdinalIgnoreCase`). One project = nothing to do (fast path,
   including the current happy path for single-TFM heads).
2. **Resolve each flavor's TFM** with `Project.TryGetTargetFramework()` (see D5) and match
   it against the app-reported descriptor (D1) using the **matching rules** below.
3. **Filter the snapshot**: starting from `workspace.CurrentSolution`, remove every
   non-matching head flavor **and every project no longer reachable** from the kept head
   (transitive `ProjectReference` closure — a flushed `net10.0-android` head may have
   dragged in `lib(net10.0-android)` flavor projects that would otherwise keep polluting
   `GetCompilationErrors` and baseline emission).
4. Hand the **filtered snapshot** to the pipeline: initial emit-check
   (`EmitCompilationOutputAsync(solution)`), `WatchHotReloadService` session start, and
   `HotReloadManager.CurrentSolution` (F3/F4). The `MSBuildWorkspace` object remains solely
   the service/dispose owner.
5. `TemporarySolutionAddDetector` (file-add detection re-runs the same solution provider) sees
   the **same filtered snapshot**, because the provider delegate applies the filter on every call.

**Matching rules** (normalized comparison):

- Compare *(framework version, platform identifier)*; **ignore platform version**
  (`net10.0-ios26.0` ≡ `net10.0-ios`, `net10.0-android36.0` ≡ `net10.0-android`).
- The skia-desktop descriptor matches both `net10.0-desktop` and plain `net10.0` head
  flavors (a head defines only one of the two; `TryGetTargetFramework` disambiguates
  workspace-side via the `__DESKTOP__` define when present).
- A flavor whose `TryGetTargetFramework` returns `false` (typically: design-time load
  failed — missing workload — leaving no metadata references) is treated as non-matching.

**Failure policy**: if *no* flavor matches (or the descriptor is unavailable, D1 fallback
exhausted), keep **all** flavors and log an explicit warning describing what was reported,
what was found, and the likely consequence (blocked updates from foreign flavors). Never
fail the init on filtering itself.

### D4 — `UnoHotReloadRuntimeIdentifier` retirement

Covered in D2. Recorded here as its own decision per review: the property is flushed, the
Rider/Android RID-in-output-path scenario is documented as a known limitation, and no
replacement mechanism is introduced in this spec. (The original note assumed a re-emitted
baseline keeps its module identity through deterministic compilation; D7 records why it does
not, and spec 051 covers the RID-specific path.)

### D5 — `TryGetTargetFramework` resolver

The resolver derives a project's TFM from the project's **metadata references** (ref-pack
path classification: `Microsoft.<Platform>.Ref` / base packs) with **preprocessor symbols**
(`__WASM__`, `__DESKTOP__`) as tiebreaker — deliberately never consulting output paths
(user-customizable) nor project names. An existing, field-proven implementation is ported
into the product (`Uno.HotReload/Utils/`) together with its unit tests; the DevServer test
project (linked-source convention) validates the end-to-end behavior against multi-TFM
fixtures.

The classifier recognizes `Microsoft.Windows.SDK.NET.Ref` → `windows` (in `_platformPackPrefixes`,
covered by `TryParseRefPackPath_WindowsSdkRefPack_ParsesPlatform`, with the WinAppSDK base pack
covered by `TryParseRefPackPath_WindowsDesktopAppRef_BasePackRecognised`), so a WinAppSDK
`net10.0-windows10.x` head resolves to `windows` rather than plain `net10.0`. Windows targets do not
use the dev-server metadata-updates path (VS provides native hot reload), so this classification is a
safety net: it keeps the filter from silently flushing a windows head a future scenario might rely on.
No residual gap is known; should a windows ref-pack path outside the mapped prefix ever surface, add it
to `_platformPackPrefixes` (with a fixture) rather than leaning on the plain-`net10.0` fallback.

### D6 — Diagnostics

Init-time logging (all at info/debug level, one warning/error path):

- the runtime descriptor reported by the app (or the fallback used),
- the head flavors discovered (TFM each) and the kept/flushed decision,
- the applied global-properties whitelist,
- warning on keep-all fallback; explicit error when the head project itself cannot be
  found in the loaded solution.

### D7 — Initial emit-check keeps built outputs

The initial emit-check (D3 step 4) exists because Roslyn EnC needs a baseline assembly on
disk for every project of the snapshot: a project with no output is treated as *not built*.
It must **only fill that gap**:

- emit the projects whose `CompilationOutputInfo.AssemblyPath` does not exist, and **no
  other project**;
- never rewrite an output that is already on disk. That file is what the running app (or
  the build that produced it) was compiled from; its MVID is the module identity the client
  matches deltas against (`HotReloadAgent`: `moduleId == delta.ModuleId`).

Rewriting a built output breaks the session silently: the emit uses
`DebugInformationFormat.Embedded` and the workspace compilation, so the rewritten head gets
a new MVID; EnC takes it as the baseline; every delta then names a module the app never
loaded; the client finds no assembly, resolves no updated types and ignores the update
("Invalid metadata update, ignore it"). Nothing errors on either side.

Unbuilt projects are common even with D3 in place: when the head has a single flavor the
filter takes its fast path and keeps the whole solution, so a test project, a second head or
the other target-framework flavors of a multi-targeted library (never built by
`dotnet run -f <one tfm>`) are still present. D7 does not depend on why a project is missing.

**What D7 does not change or cover:**

- `forceEmitCompilationOutput` keeps emitting every project. A host that builds its own
  baseline (for example an in-browser build with no MSBuild output on disk) passes it so the
  baseline is the module it just produced; that path is unaffected.
- An output that exists but is not a valid assembly (no PE / metadata, e.g. truncated by an
  interrupted emit) counts as missing and is emitted. An output that exists but cannot be
  opened right now (an I/O or access error, e.g. a build writing it) is **kept**: treating it as
  missing would rewrite a real build output, which is the defect D7 removes. It is opened with
  read/write/delete sharing so a concurrent build is not blocked.
- A built output whose sources changed afterwards is kept on purpose: the baseline must be the
  module the app runs, because the client applies a delta only to the module whose MVID it
  names. (EnC diffs later edits against the workspace snapshot taken when the session starts, so
  edits made between the build and that snapshot are not sent either way; rebuilding the app is
  what picks them up.)
- A kept output's baseline PDB is the one beside it, read by EnC on the first edit of that
  module.
- Projects added to the solution later (`TemporarySolutionAddDetector`) are not part of the
  initial emit-check.
- A project emitted here lands in its `obj/` like before; a later MSBuild build may consider
  it up to date. That was already the case and is not addressed.

**Diagnostics:** the init reports, at Output level through the tracker, the names of the
projects it emitted (names only, never paths), and at Verbose level an output it found invalid or
could not open. Nothing is reported when every output exists and is readable.

Spec 051 (baseline identity handshake) covers the general case of a baseline whose MVID is not
the loaded module; this re-emission was one concrete cause of it.

**Considered and deferred:** applying D3's reachability reduction in the single-flavor fast
path would remove most unbuilt projects from the snapshot, but it changes what compile-error
checks and file-add detection see; it is tracked separately (#27787). D7 is needed either way,
since a reachable project can be unbuilt too.

---

## Compatibility matrix

| Client (app packages) | Server (devserver) | Behavior |
|---|---|---|
| new (sends descriptor) | new | D1–D3 nominal path. |
| old (no descriptor) | new | Fallback to captured `TargetFramework`; if absent → keep-all + warning (≈ today's broken case, but with an actionable message instead of cryptic CS0433s). |
| new | old | Old server ignores the new field; legacy promotion chain still applies (props kept, D2). No regression. |
| old | old | Unchanged. |

Other compatibility notes:

- **Release-HR runtime tests** (`UnoForceIncludeProjectConfiguration`): `Configuration`
  stays whitelisted → unchanged.
- **Init latency**: the all-flavor load costs one design-time build per TFM of the head at
  workspace init (only once; per-edit compiles operate on the filtered snapshot). If field
  feedback shows this matters on large heads, a future opt-in fast path can use the
  descriptor to pre-pin the TFM — out of scope here.
- **Memory**: the `MSBuildWorkspace` retains the unfiltered solution until dispose (lazy
  trees, mostly unrealized). Accepted.

---

## Implementation map

| Area | Change |
|---|---|
| `Uno.UI.RemoteControl/HotReload/Messages/ConfigureServer.cs` | New runtime-descriptor field (positional record addition, STJ-compatible). |
| `Uno.UI.RemoteControl/HotReload/ClientHotReloadProcessor.cs` (+ per-flavor partials) | Populate the descriptor at runtime (compile-time platform × runtime framework version). |
| `Uno.UI.RemoteControl.Server.Processors/HotReload/ServerHotReloadProcessor.MetadataUpdate.cs` | Resolve the runtime target framework (D1, with the build-time `TargetFramework` fallback for old clients); `LoadSolutionFromDisk` loads the workspace and applies the D3 filter before handing the snapshot to the manager. |
| `Uno.UI.RemoteControl.Server.Processors/Uno.Roslyn/MsBuild/CompilationWorkspaceProvider.cs` | Global-property whitelist (D2); returns the raw `MSBuildWorkspace` with no target-framework knowledge (the caller filters). |
| `Uno.HotReload/Utils/RoslynExtensions.TargetFrameworkFiltering.cs` | D3 filter logic: `FilterHeadProjectTargetFramework`, descriptor matching, reachability-based snapshot reduction, diagnostics (D6). |
| `Uno.HotReload/HotReloadManager.cs`, `Microsoft/WatchHotReloadService.uno.cs`, `Utils/RoslynExtensions.Emit.cs` | Operate exclusively on the filtered `Solution` (workspace kept for services/dispose only); the `Workspace`-based `CreateAsync` overloads are removed. |
| `Uno.HotReload/HotReloadManager.cs`, `Utils/RoslynExtensions.Emit.cs` (D7) | The initial emit-check emits only the projects without an output assembly; existing outputs are left untouched. |
| `Uno.HotReload/Diffing/TemporarySolutionAddDetector.cs` | Renamed from `TemporaryWorkspaceAddDetector`; operates on the (already-filtered) `Solution` returned by the shared provider. |
| `Uno.HotReload/Utils/` (phase 2) | `RoslynExtensions.TryGetTargetFramework` promoted from tests (D5). |
| `Uno.UI.RemoteControl/buildTransitive/Uno.WinUI.DevServer.props` | **Untouched** (old-server compatibility); cleanup deferred. |

---

## Test plan

**Unit (DevServer tests, linked sources):**

- `TryGetTargetFramework` port: ref-pack classification (android/ios+version/maccatalyst/
  base packs), `__WASM__`/`__DESKTOP__` tiebreakers, unresolved-references → `false`,
  windows-pack gap (D5).
- Descriptor matching rules: platform-version tolerance, `desktop`/plain-net equivalence,
  case-insensitivity.
- Snapshot filtering: multi-flavor head + per-flavor lib closure → only matched-head closure
  survives; keep-all fallback when nothing matches; single-project no-op fast path.

**Integration (DevServer tests):**

- Multi-TFM head fixture (e.g. `net10.0;net9.0` to stay workload-free on CI): workspace init
  with no TFM globals keeps only the descriptor-matched flavor; edits compile only that
  flavor; foreign-flavor compile errors no longer block.
- Legacy-client simulation: `ConfigureServer` without descriptor but with captured
  `TargetFramework` → same outcome via fallback; with neither → keep-all + warning asserted.
- Roslyn-behavior canary: guard F1 (per-TFM enumeration rule) so a Roslyn upgrade changing
  the loader's contract is caught by tests, not by users.

**Unit (`Uno.HotReload.Tests`, D7):**

- Two-project solution, one built with a known MVID and one never built: creating the manager
  emits the missing one and leaves the built file byte-identical.
- An edit of the built project after that init yields a delta whose `ModuleId` is the built
  MVID (the one the app loaded).
- An invalid output is emitted again; an output that cannot be opened is kept; the init names
  only the emitted projects; a forced emit still rewrites every output.

**Manual QA:**

- The original field repro: VS Code + multi-TFM template (`android;ios;browserwasm;desktop`),
  desktop debug, XAML/C# edits — no android CS0433, HR applies.
- VS and Rider smoke on the same template.
- Rider + Android with RID-suffixed output paths: observe the documented re-emission
  behavior (D4 note).

---

## Out of scope / follow-ups

- Opt-in fast path pre-pinning the TFM at load when the descriptor is available (init
  latency optimization).
- `Uno.WinUI.DevServer.props` promotion-block removal once pre-spec servers are out of
  support.
- `Microsoft.Windows.SDK.NET.Ref` classification in `TryGetTargetFramework` (or asserted
  limitation), per D5.
- uno.vscode-side hardening of `.csproj.user` handling (tracked in uno.vscode; the present
  spec removes the server's dependency on that chain entirely).
