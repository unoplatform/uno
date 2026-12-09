---
uid: Uno.Contributing.PortingFromWinUI
---

# Porting from WinUI

Uno Platform implements the WinUI API, and for a growing part of the framework it runs the same code as WinUI, ported from C++ to C#. This guide covers how to find the WinUI sources, how to port them and how to keep a port up to date. It also applies when you fix a bug in code that was ported from WinUI.

## WinUI is the reference

When Uno and WinUI behave differently, change Uno to match WinUI. Don't adapt or simplify the WinUI logic to fit existing Uno code.

- **Check the actual WinUI behavior**, don't assume it. Run the same scenario on WinUI with the Windows (WinAppSDK) head of the SamplesApp, or run the runtime tests against WinUI (see [Creating tests](creating-tests.md)).
- **Fix bugs in ported code the WinUI way.** If the ported code differs from WinUI, aligning it is usually the fix. A local patch on top of ported code makes the next sync harder.
- When a deviation is unavoidable, keep it small, mark it (see [How to port](#how-to-port)) and explain why.

## Where to find the WinUI sources

WinUI is open source: [microsoft/microsoft-ui-xaml](https://github.com/microsoft/microsoft-ui-xaml).

**Always port from the latest stable release tag**, `winui3/release/X.Y.Z` (see the [list of tags](https://github.com/microsoft/microsoft-ui-xaml/tags)):

- Not `main`: it can be missing fixes that only exist in the release tags.
- Not tags with a suffix, such as `-experimental`.
- Not the older `1.x` servicing tags, even when they are newer by date.

In the 2.x release tags, the sources are under `src/`:

| What | Where |
|------|-------|
| Controls that came from WinUI 2 (Expander, InfoBar, NavigationView, ...) | `src/controls/dev/<Control>/` |
| Their API tests and interaction tests | `src/controls/dev/<Control>/APITests/`, `.../InteractionTests/` |
| Framework controls (Button, ListView, TextBox, ...) | `src/dxaml/xcp/dxaml/lib/<Control>_Partial.cpp` and `.h` |
| Core framework (layout, elements, theming, resources, ...) | `src/dxaml/xcp/core/` and `src/dxaml/xcp/components/` |

The release tags are squashed snapshots without per-change history. A change gated by a `WINAPPSDK_CHANGEID_<number>` check in the source is the only trace of an individual fix. Port the enabled code path.

## How to port

- **One C++ file maps to one C# file**, named after it:

  | C++ | C# |
  |-----|----|
  | `Control.cpp` | `Control.mux.cs` |
  | `Control.h` | `Control.h.mux.cs` |
  | `Control_Partial.cpp` | `Control.partial.mux.cs` |
  | `Control_Partial.h` | `Control.partial.h.mux.cs` |

- **Start each file with the license and a `MUX Reference` header** naming the source file and the tag or commit it was ported from:

  ```csharp
  // Copyright (c) Microsoft Corporation. All rights reserved.
  // Licensed under the MIT License. See LICENSE in the project root for license information.
  // MUX Reference Expander.cpp, tag winui3/release/2.7.2
  ```

- **Keep the structure**: the same member order as the C++ source, and its comments kept as they are. This makes it possible to diff the port against the next WinUI release.
- **Mark every deviation**: Uno-only code goes in `#if HAS_UNO`. WinUI code that can't work in Uno yet stays in the file inside `#if !HAS_UNO`, with a `// TODO Uno:` comment explaining what is missing. Don't delete it.
- **Port the tests too.** WinUI's API tests become runtime tests in `src/Uno.UI.RuntimeTests` (ported test files also use the `.mux.cs` suffix). See [Creating tests](creating-tests.md).

The complete rules are in the [WinUI porting skill](https://github.com/unoplatform/uno/blob/master/.claude/skills/winui-port/SKILL.md). It is written for AI agents, but it is the most detailed reference for people too.

## Keeping ports up to date

The WinUI port sync keeps ported code in step with the latest stable WinUI release. Each ported control or feature area tracked by the sync has a file in [`build/winui-sync/areas/`](https://github.com/unoplatform/uno/tree/master/build/winui-sync/areas) that records the WinUI version it is synced to. Every week, a workflow opens one PR per area with the upstream changes ported. See the [WinUI port sync README](https://github.com/unoplatform/uno/blob/master/build/winui-sync/README.md) for how it works and how to review its PRs.

- If you change code in a tracked area, keep it aligned with the area's recorded WinUI version, so the next sync applies cleanly.
- After porting a new control, consider adding it to the sync. The README explains how.

## Using AI agents

The repository contains agent skills that follow this guide:

- `/winui-port` ports C++ code to C#, either a whole control or a single method.
- `/winui-sync-onboard` brings a port up to the latest stable release and adds it to the WinUI port sync.
- `/winui-runtime-tests` runs the runtime tests against WinUI to confirm the behavior matches.

As with any AI-assisted change, you are responsible for the result. See the [AI contribution policy](https://github.com/unoplatform/uno/blob/master/AI_POLICY.md).
