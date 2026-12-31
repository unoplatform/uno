# AGENTS.md

This file provides guidance to AI Agents when working with code in this repository.

## Project Overview

Uno Platform is an open-source .NET UI cross-platform framework for building .NET applications from a single codebase using the WinUI 3 API. It targets Web (WebAssembly), Desktop (Windows, macOS, Linux), and Mobile (iOS, tvOS, Android). On Windows it can also run on WinAppSDK, where WinUI itself draws the UI.

**Reference these instructions first**, then lean on skills (workflows) and the path-scoped rules below.

#### Claude Code Skills (invoke via `/skill-name`)

| Skill | Command | Use For |
|-------|---------|---------|
| Add Sample | `/add-sample` | Creating SamplesApp sample pages with correct registration |
| Runtime Tests | `/runtime-tests` | Building and running Uno runtime tests (Skia Desktop/WASM) |
| WinUI Runtime Tests | `/winui-runtime-tests` | Running runtime tests against native WinUI on Windows (via `winapp run` — no MSIX packaging, signing or elevation) |
| WinUI Porting | `/winui-port` | Porting WinUI C++ code to Uno Platform C# (full deep reference) |
| WinUI Sync Onboarding | `/winui-sync-onboard` | Adding a ported control or feature area to the weekly WinUI port sync (`build/winui-sync/areas/`) |
| DevServer | `/devserver` | DevServer CLI/Host build, test, MCP proxy, add-in discovery |
| Docs Build | `/docs-build` | Building, previewing & validating the docs website (DocFX), incl. external-doc commit bumps in `import_external_docs.ps1` |

#### Pre-commit review (invoke via `/review-panel`)

`/review-panel [scope]` runs an eight-lens reviewer panel (architect, contract, skeptic, performance, operability, quality, security, jerome) in parallel and synthesizes one report with a `ship` / `fix-first` / `block-merge` verdict. Run it before you commit or open a PR — pass a scope (`master..HEAD`, a `#PR`, `HEAD~1`) or omit it to auto-detect uncommitted changes / branch-vs-`master`. The panel learns from corrections recorded in `specs/lessons.md`. Lenses, scopes, and loop recipes: `.claude/review-panel-cheatsheet.md`.

#### Path-scoped rules (`.claude/rules/`)

These load **automatically** when you touch matching files — you don't invoke them. They hold the non-obvious, subsystem-specific conventions so this always-loaded file stays lean:

| Rule | Applies to | Covers |
|------|-----------|--------|
| `code-style.md` | `src/**/*.cs` | nullable, file headers (MUX/MIT), logging, `[Uno.NotImplemented]`, events, public API changes |
| `platform-targeting.md` | `src/**/*.cs` | file-suffix vs `#if` vs `OperatingSystem.IsX()` vs `ApiExtensibility` |
| `debugging-discipline.md` | `src/**/*.cs` | full root-cause/validation/diagnosis-bias protocols |
| `dependency-properties.md` | `src/Uno.UI/**` | `[GeneratedDependencyProperty]` partial properties, metadata, callbacks |
| `runtime-tests.md` | `src/Uno.UI.RuntimeTests/**` | `[RunsOnUIThread]`, `[PlatformCondition]`, `UITestHelper` |
| `unit-tests.md` | `src/Uno.UI.UnitTests/**` | MSTest, no-visual-tree logic tests |
| `source-generators.md` | `src/SourceGenerators/**` | incremental gens, LOH/perf, cancellation |
| `samples.md` | `src/SamplesApp/**` | `[Sample]`, theming, XamlStyler |
| `build-system.md` | `src/**/*.{csproj,props,targets}` | TFMs, output paths, package versions |

**Which to reach for:** the relevant `.claude/rules/*.md` is already in context (path-scoped) — use it as the checklist. Use a `/skill` for the actual build/run/scaffold/port workflow (and its deep reference).

---

## Quick Reference

### Technology Stack

| Technology | Purpose |
|------------|---------|
| .NET (`NetCurrent`/`NetPrevious`) | Multi-target framework; the exact TFMs are branch-specific, read them from `Directory.Build.props` |
| C# & XAML | Primary languages |
| TypeScript | Browser host interop only (`Uno.UI.Runtime.WebAssembly.Browser`, WebGPU init) |
| Skia / WebGPU | Pluggable renderers for the Uno-drawn UI |
| MSBuild | Build orchestration |
| Roslyn | Source generators |

### Platform File Suffixes

| Suffix | Platform |
|--------|----------|
| `.Android.cs` | Android |
| `.iOS.cs` | iOS |
| `.UIKit.cs` | iOS & tvOS |
| `.wasm.cs` | WebAssembly |
| `.tvOS.cs` | tvOS |
| `.skia.cs` | `Generic` variant (the only variant `Uno.UI` builds) |
| `.reference.cs` | Reference variant (WinRT layer only) |
| `.crossruntime.cs` | Generic + Wasm + Reference variants (shared) |

Only projects that build per-platform variants compile the platform suffixes: the WinRT layer (`Uno.WinRT`, `Uno.Foundation`, `Uno.UI.Dispatching`) and platform-specific runtime or add-in projects. The `Uno.UI` project builds once, for every platform, and excludes `.Android.cs`, `.UIKit.cs` and `.wasm.cs` files by default. A platform runtime project can still link such a file from under `src/Uno.UI`: `Uno.UI.Runtime.WebAssembly.Browser` compiles the `NativeWebView` and TextBox input-scope `.wasm.cs` partials. Judge a file by the MSBuild project that compiles it, not by its path.

### Key Source Directories

- `src/Uno.UI/` - Core UI framework (WinUI controls, layout, XAML runtime)
- `src/Uno.WinRT/` - Non-UI WinRT APIs (platform-specific assemblies)
- `src/Uno.Foundation/` - Foundation APIs (platform-specific assemblies)
- `src/Uno.UI.Runtime.*/` - Skia platform runtimes
- `src/SourceGenerators/` - XAML parser, DependencyProperty generator
- `src/SamplesApp/` - Sample app for validation and tests
- `src/Uno.UI.RuntimeTests/` - Platform runtime tests
- `src/Uno.UI.DevServer.Cli/` - DevServer CLI tool
- `src/Uno.UI.RemoteControl.Host/` - DevServer Host process

### Build Setup (Required)

**1. Setup cross-targeting override:**
```bash
cd src
cp crosstargeting_override.props.sample crosstargeting_override.props
```

**2. Edit `crosstargeting_override.props`** (recommended fast-iteration config):
```xml
<Project>
  <PropertyGroup>
    <!-- Choose ONE target: -->
    <UnoTargetFrameworkOverride>$(NetCurrent)</UnoTargetFrameworkOverride>                  <!-- Desktop -->
    <!-- <UnoTargetFrameworkOverride>$(NetCurrent)-browserwasm</UnoTargetFrameworkOverride>  WebAssembly -->
    <!-- <UnoTargetFrameworkOverride>$(NetCurrent)-android</UnoTargetFrameworkOverride>      Android -->
    <!-- <UnoTargetFrameworkOverride>$(NetCurrent)-ios</UnoTargetFrameworkOverride>          iOS -->
    <!-- <UnoTargetFrameworkOverride>$(NetCurrentWinAppSDK)</UnoTargetFrameworkOverride>     Windows (WinAppSDK) -->

    <!-- Disables analyzers + code-style enforcement for local builds. No effect on CI. -->
    <UnoFastDevBuild>true</UnoFastDevBuild>
  </PropertyGroup>
</Project>
```

The file is imported after the root `Directory.Build.props`, so `$(NetCurrent)` expands there. Or pass the same flags per-build instead — a `-p:` flag needs the literal TFM (the `NetCurrent` value from `Directory.Build.props`):

```bash
dotnet build … -p:UnoTargetFrameworkOverride=net11.0 -p:UnoFastDevBuild=true
```

**Why these flags:**
- `UnoTargetFrameworkOverride` — restricts cross-targeted projects to a single TFM, skipping the redundant `NetPrevious` outputs while you iterate on `NetCurrent` (or vice versa). Every non-Windows value builds the same `Uno.UI`; the platform part only picks the host and the WinRT-layer variant.
- `UnoFastDevBuild` — disables `RunAnalyzersDuringBuild`, `EnforceCodeStyleInBuild`, and the `Microsoft.CodeAnalysis.NetAnalyzers` package for local builds. **Guarded by `ContinuousIntegrationBuild`, so CI is never affected** — analyzer-strict checks still run on every PR. Set persistently via the `UNO_FAST_DEV_BUILD=true` environment variable if you'd rather not edit the file.

Combined impact on the `SamplesApp` desktop head (Windows, 32-core, warm NuGet cache): clean build ~3:23 → ~1:59, incremental rebuild after a Uno.UI edit ~2:23 → ~0:58. The `/runtime-tests` skill passes both flags by default (use `strict` to opt out for CI-equivalent coverage).

**Do not commit `crosstargeting_override.props`** — it is per-developer config and is intentionally `.gitignore`d.

**3. Use matching solution filter:**

| Platform | Solution Filter |
|----------|-----------------|
| Uno (Desktop, WebAssembly, Android, iOS) | `Uno.UI-Uno-only.slnf` |
| Windows | `Uno.UI-Windows-only.slnf` |
| Reference API | `Uno.UI-Reference-Only.slnf` |
| Unit Tests | `Uno.UI-UnitTests-only.slnf` |

**4. Build commands:**
```bash
cd src
dotnet restore Uno.UI-Uno-only.slnf                     # Restore (50-60s)
dotnet build Uno.UI-Uno-only.slnf --no-restore          # Build (3-5min)
dotnet test Uno.UI.UnitTests/Uno.UI.UnitTests.csproj    # Unit tests (40-60s)
```

**CRITICAL**: **NEVER CANCEL** builds. Set timeouts to 15+ minutes. Favor the desktop target for faster builds.

---

## Architecture Overview

### Platform Abstraction

Single C#/XAML codebase → WinUI 3 API → one shared managed UI layer (`Uno.UI` + `Uno.UI.Composition`) → a pluggable renderer, inside a platform host (`Uno.UI.Runtime.*`: Win32, macOS, X11, framebuffer, Android, iOS/tvOS, WebAssembly).

### Rendering

- **Uno draws the UI itself on every Uno target.** The managed UI layer builds a composition visual tree; a **renderer** draws it. Renderers are pluggable and picked at run time: **Skia** (`Uno.UI.Composition.Skia`, the default) or **WebGPU** (`Uno.UI.Composition.WebGpu`).
- The renderer sits behind the neutral `Uno.UI.Composition.Drawing` abstractions (`IDrawingFactory`, `IRenderer`, `IGraphicsProvider`). `GraphicsRegistry` negotiates the renderer with the host's graphics context (Vulkan, OpenGL/ES, Software, WebGPU, …). Design: `doc/uno-drawing-backend-design.md`.
- **Keep the managed layer renderer-neutral**: `Uno.UI` and `Uno.UI.Composition` don't reference SkiaSharp. Drawing goes through the `Drawing` abstractions; Skia- or WebGPU-specific code belongs in its renderer project.
- The native renderers (Android Views, UIKit, WASM DOM) were removed in 7.0. A native view can still be embedded alongside the Uno-drawn tree through the host embedding APIs (`doc/articles/native-views.md`).
- **"Skia" in names usually means "Uno-drawn", not the Skia renderer**: `__SKIA__`, `*.skia.cs`, `NetSkia*` properties and "Skia Desktop" predate WebGPU and mean "not WinAppSDK" (see `specs/056-platform-targeting-vocabulary/spec.md`). The meaningful platform split is **Uno targets vs. the WinAppSDK target**.

### Development scope: one managed UI layer (IMPORTANT)

**The UI layer (`Uno.UI` and everything built on it) is a single managed build shared by every Uno target.** There are no native UI renderers to maintain or extend. Don't reintroduce native-view inheritance, DOM rendering or per-platform UI partials. Put platform-specific UI behavior behind `OperatingSystem.IsX()` checks or `ApiExtensibility`, as described in `.claude/rules/platform-targeting.md`.

This covers the UI layer, *not* platform APIs. **Platform-specific non-UI WinRT APIs (in `Uno.WinRT`/`Uno.Foundation`) keep per-platform implementations and are still actively enhanced**, because Uno apps consume them (e.g. an Android app uses the Android implementation of a file picker, sensor, contacts, etc.).

### Platform Base Classes

`UIElement` derives from `DependencyObject` (a **class**, as in WinUI — inherit from it directly) on every target; there is no native view base class. Each element's composition `Visual` is drawn by the active renderer onto a surface supplied by the platform's host.

### XAML Compilation

XAML files are parsed to C# via source generators (`XamlFileGenerator` in `Uno.UI.SourceGenerators`), not .xbf like WinUI. Generates `InitializeComponent()`, named fields, and x:Bind expressions.

### Project Organization

The WinRT layer (`Uno.WinRT`, `Uno.Foundation`, `Uno.UI.Dispatching`) keeps per-platform variants: Reference, Generic (the `*.Generic.csproj` projects), WebAssembly, NetCoreMobile. From `Uno.UI` upwards the UI layer ships a single build, which also serves as the compile reference — there is no `.Reference` variant of those projects.

### Runtime Target Selection

`Uno.UI` and everything above it ship one build in `lib/netX.0`, used as-is on every platform. Only the WinRT layer (`Uno.WinRT`, `Uno.Foundation`, `Uno.UI.Dispatching`) has per-platform implementations, and `RuntimeAssetsSelectorTask` swaps in the one matching the head's platform. Use runtime checks like `OperatingSystem.IsAndroid()` for platform-specific behavior in `Uno.UI` and the libraries above it, or use `ApiExtensibility` with platform-specific implementations in `Uno.UI.Runtime.*` projects.

### NotImplemented Stubs

Auto-generated stubs marked with `[Uno.NotImplemented]` allow compilation but warn if used. Located in `Generated` folders - never edit these files.

---

## Development Workflow

### Public Documentation and Spec References (MANDATORY)

These rules cover files committed to the repo: specifications, documentation, and other repo-tracked design artifacts intended to be shareable. They do not cover pull request descriptions or PR and issue comments, which may link to private issues, pull requests, and repositories (see [Pull Requests & Issues](#pull-requests--issues)).

When editing those files:

1. **Do not reference private artifacts** from the document.
   - Do not link to private issues, private pull requests, private boards, private docs, or private repositories.
   - If related work is tracked privately, mention it only in generic terms.

2. **Public specs are source-of-truth documents**.
   - Public or repo-local specs may be referenced by private trackers.
   - Private trackers must not be required to understand the public spec.

3. **Keep the dependency direction one-way**.
   - Allowed: private issues/PRs referencing a public spec in this repo.
   - Not allowed: a public spec in this repo referencing a private issue/PR/doc as normative context.

4. **If implementation follow-up exists in private repos**, describe it as alignment or downstream tracking work without identifiers or URLs.

### Debugging & Validation (MANDATORY — summary)

When fixing crashes, rendering, or selection/indexing bugs: **reproduce first → name the broken invariant → fix the root cause (and the mutation point) before adding guards → prove it with a test that fails-before/passes-after → validate at runtime, not compile-only.** Label every proposed change `root-cause fix` or `defensive hardening`; a guard-only change is never a complete resolution. Report validation evidence with explicit labels — **Code review** (by inspection) vs **Compile** (which project built) vs **Runtime** (which test/app ran) — and never present compile-only as runtime validation.

The full protocol (root-cause steps, diagnosis-bias checks, evidence rules) auto-loads from `.claude/rules/debugging-discipline.md` when editing `src/**/*.cs`.

### Validation Checklist

Run these after making changes:

1. **Build**: `dotnet build Uno.UI-UnitTests-only.slnf --no-restore`
2. **Unit tests**: `dotnet test Uno.UI.UnitTests/Uno.UI.UnitTests.csproj --no-build`. Touched `src/SourceGenerators/**`? Also run `SourceGenerators/Uno.UI.SourceGenerators.Tests` — the csproj above skips the generator golden tests.
3. **Runtime tests** (UI changes): Use `/runtime-tests` skill (Skia Desktop default, pass test class/method name as argument)
4. **WinUI parity** (validate against native WinUI): Use `/winui-runtime-tests` skill
5. **Sample app** (visual changes): `dotnet run --project src/SamplesApp/SamplesApp -f net11.0-desktop`. To jump straight to one sample instead of the picker, append `-- sample=<Category>/<SampleName>` (category optional — a bare sample name or its fully-qualified type name also resolves), e.g. `-- sample=Buttons/Button_Events`. Console output confirms a match or reports why none was found.
6. **XAML formatting** (SamplesApp changes): `dotnet xstyler -d src/SamplesApp -r`

### Samples and Runtime Tests

- **Samples**: scaffold with `/add-sample`. Files anywhere under `src/SamplesApp/SamplesApp.Samples/` are auto-discovered; conventions (attribute, theming, XamlStyler) auto-load from `.claude/rules/samples.md`.
- **Runtime tests** (preferred for UI) live in `src/Uno.UI.RuntimeTests`. Build and run them with `/runtime-tests`; authoring conventions auto-load from `.claude/rules/runtime-tests.md`.

### Common Build Issues

| Issue | Solution |
|-------|----------|
| "Assets file doesn't have a target" | Delete `obj/`, `bin/`, restore |
| "Windows XAML targets not found" | The WinAppSDK target needs Windows; use `Uno.UI-Uno-only.slnf` on Linux/macOS |
| Solution filter fails | Ensure `crosstargeting_override.props` matches filter |
| Persistent issues | Close VS, delete `src/.vs`, rebuild |
| `NETSDK1147` (missing android/ios workload) on a desktop/WASM build | Restore walks every TFM; set `UnoTargetFrameworkOverride`, or pass `-p:TargetFramework=<tfm>` (`dotnet restore -f` doesn't exist) |
| `NETSDK1005` on System.Xaml (`no target netstandard2.0`) | `Uno.Xaml.csproj` and `System.Xaml-net_4_x.csproj` share one `obj/`; `dotnet restore src/SourceGenerators/System.Xaml/Uno.Xaml.csproj` and rebuild |
| Last resort | `git clean -fdx` (close VS first) |

### CI Investigation (Azure DevOps)

CI runs in org `uno-platform`, project `Uno Platform` (URL-encode it; `uno` doesn't resolve). Prefer an Azure DevOps MCP server or `az pipelines` / `az devops invoke` over hand-rolled `curl`. Filter every response to what you need (`--query`, or `jq '.records[] | select(.result=="failed")'`) — never print a full timeline or log JSON into the transcript; they routinely exceed 500 KB.

### Key Build Properties

| Property | Purpose |
|----------|---------|
| `UnoTargetFrameworkOverride` | Single platform target |
| `UnoNugetOverrideVersion` | Debug with NuGet override |
| `UnoUISourceGeneratorDebuggerBreak` | Attach debugger to generators |
| `XamlSourceGeneratorTracingFolder` | Dump generator diagnostics |

---

## Code Conventions

### Partial Classes

Extensive use for:
- Platform-specific code in per-platform projects: `MyApi.Android.cs`, `MyApi.UIKit.cs`
- Generated code: `MyPage.xaml.g.cs`
- Logical separation: `MyControl.Properties.cs` for DependencyProperties

### DependencyProperty Pattern

Prefer `[GeneratedDependencyProperty]` for new Uno-authored properties, on a partial property (`public partial double Spacing { get; set; }`) or, for an attached property, on a static partial `GetX` method. The generator declares and registers `XProperty` — don't hand-write it. Properties ported from WinUI keep the 1:1 manual `DependencyProperty.Register` form (`/winui-port`). Conventions auto-load from `.claude/rules/dependency-properties.md` (full reference: `doc/articles/uno-development/Internal-DependencyProperty-Generator.md`); for full templates copy from existing controls (`StackPanel`, `Canvas`, `RangeBase`, `Button`).

### Code Style

Tabs, Allman braces (always), expression-bodied members for one-liners, `internal` extension methods in `[Type]Extensions.cs`, `#nullable enable` per-file, MUX/MIT headers on ported code. Comments only when they add value — short (a line or two, never a wall of text), explaining the non-obvious *why*, never narrating code removal/history; longer is OK only when explicitly requested, actually needed for code understanding, or carried verbatim from a WinUI port. Details auto-load from `.claude/rules/code-style.md`. Style is analyzer-enforced on CI even when `UnoFastDevBuild=true` skips it locally.

### Events

🚫 **NEVER declare `event Action` or `event Action<T>`** — use `EventHandler`/`EventHandler<TEventArgs>`. Rationale and example: `.claude/rules/code-style.md`.

### Implementing New WinUI Features

1. Find generated stub: `src/Uno.UI/Generated/3.0.0.0/Microsoft.UI.*/ClassName.cs` (UI) or `src/Uno.WinRT/Generated/3.0.0.0/Windows.*/ClassName.cs` (non-UI WinRT)
2. Copy to non-generated location
3. Remove implemented platforms from `[NotImplemented]` attribute
4. In `Uno.UI`, branch per platform with `OperatingSystem.IsX()` or `ApiExtensibility`; platform suffixes apply only in per-platform projects (WinRT layer, runtime hosts)

---

## Common Pitfalls

1. **Generated files are regenerated** - never edit `Generated/` folders
2. **Partial methods** used for extensibility: `OnLoaded()`, `OnUnloaded()`
3. **NuGet cache corruption** - delete the `uno.winui` folder under your NuGet global packages folder (`NUGET_PACKAGES` if set, else `%USERPROFILE%\.nuget\packages`) if debugging fails
4. **Long paths on Windows** - enable via registry if needed

---

## Commit Guidelines

**MANDATORY**: All commits MUST follow [Conventional Commits](https://www.conventionalcommits.org/).

### Format
```
<type>[optional scope]: <description>
```

### Common Types

| Type | Purpose | Version Impact |
|------|---------|----------------|
| `fix` | Bug fixes | PATCH |
| `feat` | New features | MINOR |
| `docs` | Documentation | - |
| `test` | Tests | - |
| `chore` | Maintenance | - |
| `feat!` | Breaking change | MAJOR |

### Examples
```bash
git commit -m "chore: Initial work"
git commit -m "fix: Resolve null reference in TextBox"
git commit -m "feat(ios): Implement native picker control"
git commit -m "feat!: Remove deprecated API methods"
```

Guidelines:
- Keep description under 50 characters
- Use imperative mood ("Add" not "Added")
- Reference issues: `fix: Resolve layout issue (fixes #12345)`
- **Commit cadence**: when the user asks, or when working autonomously on a larger feature, commit in **logical groups** — one focused, Conventional-Commit-formatted commit per coherent chunk that builds clean, rather than one batch at the end. On complex work, these incremental commits also let reviewers follow the progression of the change rather than facing one giant diff. For small one-off edits in an interactive session, leave changes uncommitted unless asked.

### Pull Requests & Issues

When asked to open a PR or file an issue, **base it on the repo's existing templates** (filled out accordingly) — don't free-form:
- **PRs** → fill out every section of `.github/pull_request_template.md` and submit it as the body (e.g. `gh pr create --body-file <filled>.md`).
- **Visual or UX changes** → put before/after screenshots (or a short video for motion/interaction) under the template's *Screenshots or recordings* section, attached with `gh pr create|edit --attach <file>`: a local path referenced in the body is rewritten to the uploaded URL. Uploads are public; capture only the app.
- **Issues** → pick the matching GitHub issue **form** under `.github/ISSUE_TEMPLATE/` (`bug-report`, `enhancement`, `documentation-issue`/`-request`, `samples-issue`/`-request`, `feedback`, `support-request`, `success-story`) and fill its required fields (`gh issue create --template <name>.yml`).
- **Every PR must reference an associated issue** (unless it's a pure-documentation change). Before opening the PR, settle the issue: use the one identified in the conversation; else search for an existing match (`gh issue list --search "<keywords>"`); else create one from the forms above. Put its number on the template's first line — `**GitHub Issue:** closes #XYZ` — so merging the PR auto-closes the issue.
- **CI triggers** — the "Uno.UI - CI" Azure Pipelines build runs automatically only for pushes to, and PRs targeting, `master`, `release/beta/*`, `release/stable/*` and `feature/*`. On those PRs it starts on every push, except a contributor's PR, which waits for a team member to comment `/azp run`; don't comment it on your own PRs. Draft PRs build only with the `ci/run-on-draft` label, which applies from the next push. Builds for other branches (`servicing/*`, `legacy/*`, stacked PRs on `dev/*`) are queued manually. Each platform stage publishes a `samplesapp-*-logs` artifact with the `.binlog`.
- **The associated issue may live in a private repository.** Link it rather than creating a public duplicate, using the `owner/repo#N` form (e.g. `closes unoplatform/<private-repo>#123`) so GitHub resolves it across repositories. PR descriptions and comments may also link related private pull requests.

---

## References

### Documentation
- [Building Uno](https://platform.uno/docs/articles/uno-development/building-uno-ui.html)
- [Contributing Guide](https://platform.uno/docs/articles/uno-development/contributing-intro.html)
- [Creating Tests](https://platform.uno/docs/articles/contributing/guidelines/creating-tests.html)

### In-Repo Docs
- Build guide: `doc/articles/uno-development/building-uno-ui.md`
- Samples guide: `doc/articles/uno-development/working-with-the-samples-apps.md`

### Subsystem deep dives
- `/winui-port` skill - WinUI C++ → C# porting
- `/devserver` skill - DevServer CLI/Host maintenance
- `/runtime-tests` skill + `.claude/rules/runtime-tests.md` - runtime test execution & authoring
- `.claude/rules/dependency-properties.md` - DependencyProperty patterns
- `.claude/rules/source-generators.md` - XAML and DependencyProperty generators

### Community
- [Discord](https://platform.uno/discord)
- [Samples App](https://aka.platform.uno/wasm-samples-app)
