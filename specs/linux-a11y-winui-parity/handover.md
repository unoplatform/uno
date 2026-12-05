# Linux (X11 / AT-SPI2) accessibility: handover

This picks up where the cloud session stopped. Read [`audit.md`](audit.md) first: finding ids (A1, C3, D1, …) refer to it.

## 0. First: get the commits and push them

The cloud session could not push (GitHub answered 403), so the commits reached you as a `git format-patch` series
(`0001-…patch` to `0004-…patch`). Apply them on the master commit they were made on, then push:

```bash
git fetch origin
git switch -c claude/stoic-pascal-h23ze6 dd97c1c90
git am /path/to/patches/*.patch
git push -u origin claude/stoic-pascal-h23ze6
```

They should also apply on a newer master (`git am -3` if one doesn't). The series holds, on top of `dd97c1c90`:

| Commit | What |
|---|---|
| `docs(a11y): Audit Linux AT-SPI bridge vs WinUI` | `audit.md` |
| `fix(x11): Map AT-SPI actions and states from peers` | the code and unit tests below |
| `docs(a11y): Correct Linux automation tree docs` | `automation-peers.md`, audit status |
| `docs(a11y): Add Linux a11y parity handover` | this file |

No issue covers this work yet. Before opening a PR, file one from `.github/ISSUE_TEMPLATE/bug-report.yml` (radio state, ComboBox
item names and links/menu items that can't be activated from Orca are each user-visible bugs), then use the PR template with
`**GitHub Issue:** closes #<new>`. Run `/review-panel master..HEAD` first.

## 1. What was fixed

All in `src/Uno.UI.Runtime.X11/Accessibility/`. The peer-to-node mapping moved out of `X11Accessibility` into a new,
unit-testable `AtspiPeerMapper`, and actions come from a new `AtspiActionMap`. The tree is still the visual-tree snapshot (A1/B1
are untouched).

| Finding | Before | After |
|---|---|---|
| **C3** radio checked state | `IsSelected` changes updated `SELECTED` only; `CHECKED` came from `AriaMapper` at build time and went stale until the next rebuild. | A `RadioButton` peer's `SelectionItem` is published as `CHECKABLE` / `CHECKED` (not `SELECTABLE` / `SELECTED`), on build (`AtspiPeerMapper.PopulateNode`) and on change (`ApplySelected` → `state-changed:checked`, no parent `selection-changed`). Same mapping as `AriaMapper` uses for WASM and as GTK/Qt use. |
| **C2** ComboBox item names | `ToString()` of the content: a type name for UIElement content, `"item N"` (unlocalized) when null. | `GetComboBoxItemName`: the container peer's name (`AutomationProperties.Name` → `LabeledBy` → `GetPlainText`), else `FrameworkElement.GetStringFromObject(item)` — the `ItemAutomationPeer::GetNameCore` chain. No invented name. |
| **D1** actions from role names | `Actionable` = `HasToggle \|\| Selectable \|\| role is push button / combo box`; one action at most; links, menu items, expanders, tree items, split buttons and custom `IInvokeProvider` peers couldn't be activated. | One action per pattern: Invoke → `click`, Toggle → `toggle`, ExpandCollapse → `expand or collapse`, SelectionItem (or a selectable list container) → `select`. Index 0 is the first of those, as before. `DoAction(i)` performs action *i* through its pattern, re-read on the UI thread (`DoActionOnUiThread`). |
| **C8** (part) | `LeafNode` was reported `EXPANDABLE`. | Not expandable, no expand action; `Expand()` isn't called on a leaf. |
| **F3** docs | "each peer becomes a node" for X11. | `automation-peers.md` describes the visual-tree walk and the action/radio mapping. |

Behavior changes a reviewer should know about:

- A panel whose children are radio buttons no longer publishes the `Selection` interface: radios aren't `SELECTABLE` any more.
  WinUI has no Selection pattern there either.
- `ToggleButton`'s action was named `activate`; it is now `toggle`.
- `SplitButton` and similar now report 2 actions; `DoAction(1)` is valid.

## 2. Evidence

- **Code review:** the new mapping was checked against `RadioButtonAutomationPeer` (SelectionItem only, raises
  `IsSelectedProperty`, not `ToggleState`), `RadioButton.mux.cs`, `ItemAutomationPeer.GetNameCore`, `FrameworkElementAutomationPeer.GetNameCore`
  and `AriaMapper`.
- **Compile:** `Uno.UI.Runtime.X11` and `Uno.UI.UnitTests` (net11.0, .NET SDK 11.0.100) build with no warnings, with
  `UnoFastDevBuild=true` and again with analyzers and code style on (`UnoFastDevBuild=false`). With analyzers on, the unit-test project
  was compiled on its own (`-p:BuildProjectReferences=false`): a full build stops on two CA1830 errors in the untouched
  `Uno.UI.Extras/Extensions/VisualTreeExtensions.TreeGraph.cs` with this SDK. CI is the final word on that.
- **Unit tests:** 11 new tests (`Given_AtspiActionMap`, `Given_AtspiPeerMapper`); all 24 `Windows_UI_Xaml_Automation` tests pass.
  Negative control: with the radio and ComboBox fixes reverted, 3 of the 7 `Given_AtspiPeerMapper` tests fail. The `TextBlock` item
  was named `Microsoft.UI.Xaml.Controls.TextBlock`.
- **Full `Uno.UI.UnitTests` run:** 17 failures and a test-host abort (`libHarfBuzzSharp` not loadable in that container: theme,
  resource and text-layout tests). The identical 17 fail on the baseline with the changes stashed, so they are environmental.
- **Runtime: not done.** The container had no X server, session bus, AT-SPI registry or Orca. §3 is the check to run.

Reproduce:

```bash
cd src
cp crosstargeting_override.props.sample crosstargeting_override.props   # then set UnoTargetFrameworkOverride to $(NetCurrent)
dotnet build Uno.UI.Runtime.X11/Uno.UI.Runtime.X11.csproj -p:UnoTargetFrameworkOverride=net11.0 -p:UnoFastDevBuild=true
dotnet build Uno.UI.UnitTests/Uno.UI.UnitTests.csproj -p:UnoTargetFrameworkOverride=net11.0 -p:UnoFastDevBuild=true
dotnet test Uno.UI.UnitTests/Uno.UI.UnitTests.csproj --no-build -p:UnoTargetFrameworkOverride=net11.0 --filter "FullyQualifiedName~Windows_UI_Xaml_Automation"
```

(With the testing platform used here, adding `--logger "console;verbosity=detailed"` to a filtered run selected 0 tests; leave it off.)

## 3. Runtime validation to do

On a Linux desktop with Orca, or headless:

```bash
sudo apt-get install -y xvfb at-spi2-core python3-gi gir1.2-atspi-2.0
dbus-run-session -- bash -c '
  Xvfb :99 & export DISPLAY=:99
  /usr/libexec/at-spi-bus-launcher --launch-immediately &
  sleep 1
  busctl --user set-property org.a11y.Bus /org/a11y/bus org.a11y.Status IsEnabled b true
  dotnet run --project src/SamplesApp/SamplesApp -f net11.0-desktop -- sample=<Category>/<Sample> &
  sleep 20
  python3 dump_atspi.py
'
```

`dump_atspi.py` (walk the app and print role, name, states and actions):

```python
import gi
gi.require_version("Atspi", "2.0")
from gi.repository import Atspi

def walk(node, depth=0):
    actions = []
    try:
        action = node.get_action_iface()
        if action:
            actions = [action.get_action_name(i) for i in range(action.get_n_actions())]
    except Exception:
        pass
    states = [s.value_nick for s in node.get_state_set().get_states()]
    print("  " * depth + f"{node.get_role_name()} '{node.get_name()}' {states} {actions}")
    for i in range(node.get_child_count()):
        walk(node.get_child_at_index(i), depth + 1)

desktop = Atspi.get_desktop(0)
for i in range(desktop.get_child_count()):
    app = desktop.get_child_at_index(i)
    if "Samples" in (app.get_name() or ""):
        walk(app)
```

Check:

- **RadioButton group:** exactly one `radio button` has `checked`; none has `selectable`/`selected`. Arrow to another radio (or call
  `do_action(0)` on it) and re-read: `checked` moved, and an `object:state-changed:checked` event fired (`Atspi.EventListener`).
- **ComboBox** with `ComboBoxItem` content (`TextBlock`, `StackPanel`) and with data items: open it and check the `list item`
  names are the visible text, never a type name or `item N`. `do_action(0)` (`select`) on an item selects it.
- **HyperlinkButton**, **MenuFlyoutItem**, **Expander**, **SplitButton**, **TreeViewItem** (leaf and parent): actions are
  `click` / `expand or collapse` / `select` as in §1, and each one does what it says. A leaf tree item isn't `expandable`.
- **Orca:** a radio group announces "checked / not checked" while arrowing, and a link activates with Orca's
  "perform default action".

## 4. Remaining work, in priority order

### 4.1 The peer tree with live answers (A1, A2, A3, A5, A6, B1, B2, R3)

This is the change that brings the most parity; most other findings get easier after it.

1. Factor the platform-neutral part of `Win32RawElementProvider` (child caching, invalidation cascade, `EventsSource` resolution, root
   and popup composition) into `src/Uno.UI.Runtime/Accessibility/`, so Win32 and X11 share one WinUI-faithful model.
2. On X11, replace the `AtspiNode` snapshot with an `AtspiProvider` per `AutomationPeer`:
   - created lazily and cached weakly;
   - a stable D-Bus path for its lifetime, released and reported `defunct` when the peer is invalidated (A5);
   - children from `peer.GetChildren()` with `EventsSource` substitution, flattening `!IsControlElement()` peers (A2);
   - open popups first under the root, plus the light-dismiss target (A3).
3. Answer each AT-SPI call on the UI thread. `AtspiServer.HandleMethodAsync` can `await` a `DispatcherQueue` hop before replying, the
   same model at-spi2-atk uses on the GTK main loop. Keep only a hit-test cache.
4. Then delete the bridge special cases (R3): `PopulateComboBoxItems`, the ContentDialog/PasswordBox cases, `SelectItemOnUiThread`'s
   Selector fallback, and the `ResolveLabel` fallback in `AtspiPeerMapper.ResolveName`. Fix gaps in the peers instead.
   `AtspiPeerMapper` and `AtspiActionMap` keep working on a provider: they take a peer.

### 4.2 Text from `ITextProvider` (D2, D3)

Serve AT-SPI Text from `TextAdapter` / `TextRangeAdapter`, as `Win32AccessibilityPatterns.cs` does (table in audit D2). Publish Text
only for Text-pattern peers; other Value peers get no Text interface (D3). This needs the UI-thread replies from 4.1 step 3, or an
equivalent async reply in `HandleMethodAsync`, because ranges are computed on demand.

### 4.3 One application per process (A4)

One process-wide `AtspiServer` with one `frame` per window, instead of one D-Bus connection and `Embed` per `X11Accessibility`.
Update `doc/articles/features/accessibility/testing-with-screen-readers.md` (it lists this as a limitation).

### 4.4 Quick wins that don't need 4.1

Each is small and can be unit-tested through `AtspiPeerMapper` (the tests show how to build a node from a real control):

- **C4** roles: the §5 table into `AtspiRoleMap.GetRole`; `SWITCH` 130 for ToggleSwitch, `PUSH_BUTTON_MENU` 129 for DropDown/SplitButton.
  Keep interactive roles when a heading level or landmark is set.
- **C8** states: `MULTISELECTABLE` (`AriaMapper.MultiSelectable` is already computed), `INVALID_ENTRY`, `HAS_POPUP`,
  `HORIZONTAL`/`VERTICAL`, `COLLAPSED`.
- **D4** `MinimumIncrement` = `IRangeValueProvider.SmallChange` (`AtspiServer.cs`, `MinimumIncrementProperty`).
- **C7** `AccessibleId` (AutomationId or `x:Name`), `Locale` (`peer.GetCulture()`), `HelpText`, `ToolkitVersion`.
- **C6** relations from `LabeledBy`, `DescribedBy`, `ControlledPeers`, `FlowsTo`/`FlowsFrom`; Win32 already serves them.
- **C10** key bindings from `AccessKey` / `AcceleratorKey`.
- **C5** `GetLocalizedRoleName` from `peer.GetLocalizedControlType()`; `GetLocalizedName` for actions also returns the English name today.
- **E1** route `ItemStatus` and the other dropped properties in `SkiaAccessibilityBase.NotifyPropertyChangedEventCore`.

### 4.5 Integration tests (F2)

Turn §3 into a Linux CI job: `dbus-run-session`, `at-spi-bus-launcher`, Xvfb, the SamplesApp, and a Python `Atspi` script that
asserts roles, names, states and actions per sample.

## 5. Notes for the next agent

- New pure X11 helpers can be unit-tested by linking them into `Uno.UI.UnitTests.csproj` (see the `AtspiNode`, `AtspiActionMap` and
  `AtspiPeerMapper` entries). Controls and peers can be created there without a visual tree after `UnitTestsApp.App.EnsureApplication()`.
- `CS0162` (unreachable code) is an error in these builds; use a run-time false condition when you temporarily disable code for a negative control.
- Never commit `src/crosstargeting_override.props`.
