---
description: Non-obvious C# style/idiom conventions for Uno.UI / Uno.WinRT / Uno.Foundation source. Auto-loaded when editing src C# files.
paths:
  - "src/**/*.cs"
---

# C# code style (Uno)

Indentation is **tabs** (see `.editorconfig`), braces always, `new_line_before_open_brace = all` (Allman). These are enforced by analyzers on CI — `UnoFastDevBuild=true` skips them locally but they still gate the PR. A clean local build therefore doesn't prove IDE0055 (formatting) is clean: Debug also lists it in `WarningsNotAsErrors`, so only `-c Release` without `UnoFastDevBuild` fails on it.

## File headers
- **Ported WinUI/MUX code** carries, in this order:
  ```csharp
  // Copyright (c) Microsoft Corporation. All rights reserved.
  // Licensed under the MIT License.

  // MUX Reference AnimatedIcon.properties.cpp, tag winui3/release/1.7.1, commit f4d781d
  ```
  Keep the `// MUX Reference <file>, tag <tag>, commit <hash>` line accurate — it pins the upstream source. **Uno-native** code omits both the MS copyright and the MUX line.
  **Exception:** in an area tracked by the WinUI port sync (`build/winui-sync/areas/`), the header names only the upstream file (`// MUX Reference AnimatedIcon.properties.cpp`), with no tag or commit: the area's `baseline` records the version.
  Below the MUX line, a ported source file can carry a `// Port status: …` line and an `// Uno differences:` list (how complete the port is, and how it differs from WinUI). The format and the counting rules are in the `/winui-port` skill, section 2.2.1. When you change a ported member in a file that has a status, update it; never estimate one.
- Don't add a `_Mux` suffix to ported members — use the natural WinUI name. (See the `/winui-port` skill for the full porting rules.)

## Idioms
- **Prefer expression-bodied members** (`=>`) for one-line methods, properties, accessors, and constructors where it reads cleanly. Don't force it onto multi-statement logic or expressions that wrap awkwardly — a block body wins when it's clearer.
- **`#nullable enable`** is per-file (top of file), not global. New/refactored files should enable it; large legacy files (e.g. `FrameworkElement.cs`) often don't — don't bulk-flip them.
- **File-scoped namespaces** (`namespace X;`) for new files; don't force-convert existing braced-namespace partials unless rewriting the whole file.
- **Extension methods are `internal`** and live in `[TypeName]Extensions.cs` in the same namespace. Public cross-assembly extensions are the rare exception.
- **Logging**: guard with `this.Log().IsEnabled(LogLevel.X)` before building the message, then `this.Log().Debug(...)`/`.Error(...)`. `LogLevel` is `Uno.Foundation.Logging.LogLevel`.
- **Unimplemented members** are marked `[Uno.NotImplemented]` — never `throw new NotImplementedException()`. Generated stubs in `Generated/` folders already use the attribute; never edit those files.
- Suppress analyzer warnings narrowly with `#pragma warning disable <CODE>` / `restore <CODE>` (e.g. `CS0618` obsolete, `CA1422` platform-compat), not project-wide.

## Comments
- **Default to no comment.** Add one only when it earns its place — explain the non-obvious **why**, not the **what** the code already states plainly. Let clear names and small methods carry the *what*.
- **Keep them short — a line or two. Never a wall of text:** no paragraph-length blocks, no line-by-line narration of what a method does. A comment growing long usually means the code needs a better name or to be split, not a longer comment.
- **Don't narrate code removal or change history** — no "removed X", "used to do Y", "no longer needed". A comment states the present reason a line exists; git carries the history. (Rare exception: a genuinely useful note about why something is intentionally *absent*.)
- **Longer comments are allowed only when:** the user explicitly asks for them; you're **porting from WinUI/MUX** and the upstream source carries explanatory comments (keep those verbatim — fidelity to the original is the point, see the `/winui-port` skill); or a genuinely subtle invariant/algorithm can't be conveyed in a line or two. When in doubt, shorter.
- A `// MUX Reference …` attribution line and the port status block below it (above) are not history comments or walls of text — keep them.
- A `// TODO Uno:` (or `// UNO TODO`) marker, and the `#if HAS_UNO` gate around it, records a deliberate, un-ported divergence from WinUI — not a history comment, so the rule above never justifies deleting one. When touching the surrounding code, check upstream: if it's now genuinely 1:1 with WinUI, drop the marker and match verbatim; if the gap is real, leave it.

## Conditional symbols
`#if IS_UNIT_TESTS` is defined by three projects only — `Uno.UI.UnitTests`, `Uno.UI.Tests.ViewLibrary` and `Uno.UI.Tests.ViewLibraryProps` — and is **absent from `Uno.UI`'s define set**: those projects consume `Uno.UI` through a `ProjectReference`, so the symbol only reaches files they *Compile-link* (chiefly from `Uno.UI.RuntimeTests`). Never use it in `Uno.UI` source. Platform symbols are covered in `platform-targeting.md`. `src/Uno.UI/GlobalUsings.cs` only holds **Android** aliases (e.g. `AView`) under `#if __ANDROID__`, which `Uno.UI` never defines — no global aliases are in effect there. In the repository `UNO_REFERENCE_API` equals `__CROSSRUNTIME__` (Skia, WebAssembly and Reference flavors); only consumers get it as a legacy synonym of **`__UNO__`**. Outside the WinRT layer, prefer `__UNO__` in new code (`HAS_UNO` is identical) — see `doc/articles/uno-development/preprocessor-symbols.md`.

**A symbol being undefined does not make it deletable.** Before removing any `#if`, place it in one of these categories — the first four are deliberate and must be left alone:

| Category | Examples | Why it looks dead |
|---|---|---|
| **Parked ported code** | `ApplicableRangeType`, `LOOPING_SELECTOR_AVAILABLE`, `FOCUS_IMPLEMENTED`, `WIP` | Never defined *by design* — keeps un-ported WinUI visible but uncompiled. Usually carries a `// UNO TODO` |
| **Developer diagnostics** | `TRACE_HIT_TESTING`, `TRACE_LEAKS`, `DEBUG_VERBOSE`, `REPORT_FPS`, `CHECK_LAYOUTED` | Opt-in switches you define locally while debugging |
| **MUX port fidelity** | `MUX_PRERELEASE`, `USING_TAEF`, `MUX_DEBUG`, `MUX` | Carried verbatim from upstream; the porting rules require fidelity |
| **Vendored third-party** | the `NO_*` family and `NO_EXPOSED_NULLANNOTATIONS` (`WeCantSpell.Hunspell`), `SYSTEM_PRIVATE_CORELIB`, and everything under `System.Xaml*` / `XamlGenerationTests` | Still resynced from upstream — diverging makes the next merge harder |
| **Genuinely dead** | a platform Uno no longer targets, or a renderer removed in 7.0 | Safe to remove *only* after checking the code behind it isn't reachable by another route |

The last row is the trap: `SUPPORTS_NATIVE_DATEPICKER` looked dead but guarded a live Skia-Android path, so the undefined symbol was the bug, not the code. Symbols emitted by generators (`UNO_MIXIN_GENERATION`) or consumed via `[Conditional("X")]` (`IS_CI_OR_DEBUG`) are invisible to a plain `#if` search — grep for the string, not just the directive.

## Events
**Never declare `event Action` or `event Action<T>`.** Use `EventHandler` or `EventHandler<TEventArgs>`: raw `Action`/`Func` delegates as event fields bypass the standard `add`/`remove` contract and can't be reliably subscribed across assembly boundaries.

```csharp
public event EventHandler<MyEventArgs>? SomethingHappened; // correct
public event Action<MyData>? SomethingHappened;            // NEVER
```

## Public API surface changes
Renaming, moving or narrowing (`public` → `internal`, removing a member) anything shipped in a NuGet package must update `build/PackageDiffIgnore.xml` in the **same commit** — add the entry to the current release's `IgnoreSet` (see `doc/articles/contributing/guidelines/breaking-changes.md`). Don't leave it for a red `PackageDiff` check to find. If the release has a migration guide under `doc/articles/`, add the change there too.
