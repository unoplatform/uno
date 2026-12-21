---
uid: Uno.Contributing.Wayland.Protocols
---

# Updating the vendored Wayland protocols

The Wayland host (`Uno.UI.Runtime.Wayland`) talks to the compositor using protocol bindings that are generated at build time from protocol XML files checked into the repository. This article explains where those files come from and how to refresh them.

## How the bindings are generated

- The XML files live in `src/Uno.UI.Runtime.Wayland/Protocols`. There are no checked-in `.g.cs` files: the bindings are produced on every build.
- `src/Uno.UI.Runtime.Wayland.Scanner` is a small console tool (`Program.cs`) that reads every `*.xml` in a directory and writes the C# bindings plus a `ProtocolCatalog.g.cs`.
- `Uno.UI.Runtime.Wayland.csproj` includes `Protocols/*.xml` as `WaylandProtocol` items, and the `GenerateWaylandProtocols` target (hooked before `CoreCompile`) runs the scanner. The output goes to `$(IntermediateOutputPath)WaylandProtocols/` and is compiled from there. The target is incremental: it reruns when the scanner or any XML changes.
- A new XML file is therefore picked up automatically, with no project edits. Interfaces the host doesn't use are skipped through `OmittedInterfaces` in `Program.cs` (for example `wl_shell`, `xdg_popup`, `xdg_positioner`, the xdg-foreign importer).

## Vendored files

The files are byte-identical to the upstream files at the tags below. Wayland core comes from [wayland](https://gitlab.freedesktop.org/wayland/wayland), all other files from [wayland-protocols](https://gitlab.freedesktop.org/wayland/wayland-protocols). All files are under the MIT license (see the copyright header of each file, `Protocols/LICENSE.txt` and `THIRD-PARTY-NOTICES.md`).

| File | Upstream project | Upstream path | Version |
|------|------------------|---------------|---------|
| `wayland.xml` | wayland | `protocol/wayland.xml` | 1.26.0 (also identical in 1.25.91) |
| `xdg-shell.xml` | wayland-protocols | `stable/xdg-shell/` | 1.49 (differs in 1.50) |
| `viewporter.xml` | wayland-protocols | `stable/viewporter/` | 1.49 (unchanged since 1.37) |
| `fractional-scale-v1.xml` | wayland-protocols | `staging/fractional-scale/` | 1.49 (unchanged since 1.31) |
| `cursor-shape-v1.xml` | wayland-protocols | `staging/cursor-shape/` | 1.49 (unchanged since 1.42) |
| `xdg-activation-v1.xml` | wayland-protocols | `staging/xdg-activation/` | 1.49 (unchanged since 1.32) |
| `xdg-toplevel-icon-v1.xml` | wayland-protocols | `staging/xdg-toplevel-icon/` | 1.49 (unchanged since 1.48) |
| `xdg-decoration-unstable-v1.xml` | wayland-protocols | `unstable/xdg-decoration/` | 1.49 (unchanged since 1.48) |
| `text-input-unstable-v3.xml` | wayland-protocols | `unstable/text-input/` | 1.49 (identical in 1.48) |
| `xdg-foreign-unstable-v2.xml` | wayland-protocols | `unstable/xdg-foreign/` | 1.49 (unchanged since 1.21) |

The versions were determined by comparing the git blob of each file with the file at every upstream tag. A file is only listed as "unchanged since X" because it is identical across those tags. If you update a file, update this table too.

## Refreshing a protocol

1. Pick the upstream release (a tag such as `1.50` in wayland-protocols, or a wayland release tag). Prefer released tags over `main`, so that the "version" column stays meaningful.
2. Download the file from the tagged tree, for example:

   ```bash
   curl -fLo src/Uno.UI.Runtime.Wayland/Protocols/xdg-shell.xml \
     https://gitlab.freedesktop.org/wayland/wayland-protocols/-/raw/1.50/stable/xdg-shell/xdg-shell.xml
   ```

   For `wayland.xml` use `https://gitlab.freedesktop.org/wayland/wayland/-/raw/<tag>/protocol/wayland.xml`. Do not edit the downloaded file; keep the upstream copyright header intact.
3. If a protocol moved between directories upstream (for example from `unstable/` to `staging/`), keep the existing file name unless there is a reason to rename it, and update the "Upstream path" column.
4. If a new protocol is added, also add its license notice to `Protocols/LICENSE.txt` and `THIRD-PARTY-NOTICES.md` (section *License notices for Wayland and wayland-protocols*), using the copyright header of the XML file.
5. Regenerate by building `Uno.UI.Runtime.Wayland`. Nothing needs to be run by hand: the scanner runs as part of the build. To inspect the output locally, run the scanner directly:

   ```bash
   dotnet run --project src/Uno.UI.Runtime.Wayland.Scanner -- \
     src/Uno.UI.Runtime.Wayland/Protocols /tmp/wayland-out
   ```

6. Fix compile errors. Removed or renamed requests and events are the usual cause; version bumps of existing interfaces are normally backward compatible, but check the new `since` versions if the host binds a higher interface version than before.
7. Update the table above and, if a copyright header changed, the notices.

## What to check afterwards

- The Wayland host builds on Linux.
- The **Linux Wayland Skia Runtime Tests** CI lane (`Skia_Linux_Wayland`, defined with `useWeston: 'true'` in `build/ci/tests/.azure-devops-tests-runtime-stages.yml`) passes. It runs the runtime tests on the Wayland host under a headless Weston compositor.
- Weston is the only compositor covered by CI. For changes to protocols that behave differently between compositors (text input, cursor shape, activation, decorations), try the result on a GNOME or KDE session if possible.
