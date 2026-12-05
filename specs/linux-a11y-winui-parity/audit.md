# Linux (X11 / AT-SPI2) accessibility: WinUI parity audit

**Scope:** the Linux accessibility bridge (`src/Uno.UI.Runtime.X11/Accessibility/*`, about 3.6k lines) and the parts of the shared
Skia layer it relies on (`SkiaAccessibilityBase`, `AriaMapper`). The automation peers in `Uno.UI` are out of scope, except
where the bridge bypasses them.

**Baselines:**

- Uno `dd97c1c900aa`.
- WinUI [`microsoft/microsoft-ui-xaml@63a885f3`][mux]. WinUI paths below are relative to `dxaml/xcp/`.
- at-spi2-core `0a784eb` (2.62). All AT-SPI role and state ordinals were checked against `atspi/atspi-constants.h`.

**Evidence level:** this is a **code-review assessment** only. Nothing was compiled or run against Orca or Accerciser for
this audit. The validation plan at the end lists the runtime checks each fix needs.

**Status:** C2, C3, D1, F3 and the `LeafNode` part of C8 have since been fixed. Line references below are to the baseline.
[`handover.md`](handover.md) lists what changed and what remains.

[mux]: https://github.com/microsoft/microsoft-ui-xaml/tree/63a885f3d686cad8348ede1115110efa6a08a52d/dxaml/xcp

---

## 1. Summary

The Linux bridge is a working AT-SPI server. Its wire signatures, role and state ordinals, UTF-16 to code-point offsets,
`org.a11y.Status` gating, start-up retries, stable object paths, window activation, and text-changed / caret-moved ordering
(which Orca's typing echo depends on) are all correct.

Behaviorally, though, it follows the **macOS/WASM "visual-tree snapshot" model**, not the **WinUI "live automation-peer
tree" model**. The Win32 bridge already ports the WinUI model (`Win32RawElementProvider`). Almost every divergence below comes
from one of four root causes:

| # | Root cause | WinUI | Linux today |
|---|---|---|---|
| **R1** | Where the tree comes from | Built from `AutomationPeer.GetChildren()` / `GetParent()` only (`UIAWrapper.cpp` `NavigateImpl` 1012-1143; `FrameworkElementAutomationPeer_partial.cpp` 241-300). Elements without a peer are skipped and their peer descendants are hoisted up. | Built from `UIElement.GetChildren()` (`X11Accessibility.cs:443-472`). Every peerless `Grid`/`Border`/`ContentPresenter` becomes an unnamed `panel` node (`:476-479`). `GetChildrenCore` overrides are never consulted. |
| **R2** | When values are read | Live: each UIA query calls the peer's `*Core` method on the UI thread (`ProviderOptions_UseComThreading`, `UIAWrapper.cpp:169`; generated `SYNC_CALL_TO_APP`). Caches exist only for event diffing. | A snapshot built on the UI thread and served from the D-Bus thread (`AtspiServer.cs:397-402`). A value changes only if an `Update*` hook ran or the whole tree was rebuilt. |
| **R3** | Where control semantics live | In the peers. The bridge only forwards and converts values. | Special cases in the bridge: ComboBox items (`:718-766`), ContentDialog (`:509-519`), TextBox / PasswordBox (`:463`, `:521-527`), Selector selection (`:1490-1529`). Extra name fallbacks come from `AriaMapper.ResolveLabel` (`AriaMapper.cs:422-512`). |
| **R4** | Mapping coverage | Every property, pattern and event has a UIA equivalent. | 15 of 42 control types have a role. Relations, AccessibleId, Locale, key bindings and several states are hard-coded empty. Actions depend on the role, not the pattern. Text is built from `Value` with no layout. |

Uno already contains WinUI-faithful peers: `ItemsControlAutomationPeer.GetChildrenCore`, `ComboBoxAutomationPeer.GetChildrenCore`,
`TextBlockAutomationPeer.GetChildrenCore`, the ported `TextAdapter`/`TextRangeAdapter`, `ListViewItemDataAutomationPeer`,
`NamedContainerAutomationPeer` and `PopupAutomationPeer`. The Linux bridge simply doesn't use them. The fastest way to close the
gap is to **consume the peer tree the way Win32 does** (§4), not to add more special cases to the visual-tree walk.

---

## 2. Reference: how WinUI behaves

These are the points the findings refer to. Citations are WinUI files at `63a885f3`.

- **Navigation is peer-only.** Parent, children and siblings come from `GetParent()` and `GetChildren()`, and each returned
  peer is replaced by its `EventsSource` (`win/shared/UIAWrapper.cpp:1012-1143`, `:1100-1106`). A peer's parent is set as a side
  effect of `GetChildren` (`dxaml/lib/AutomationPeer_Partial.cpp:166-177`).
- **Default children** (`FrameworkElementAutomationPeer_partial.cpp:241-300`, `:810-831`):
  - the walk follows visual children;
  - a child is kept only if it is `Visible` and, for a Popup, open;
  - a peerless child is replaced by its own peer descendants.
  - AccessibilityView is **not** filtered here. It only sets `IsControlElement` / `IsContentElement` (`:558-583`); the UIA client's Control view does the filtering.
- **Root children** (`win/shared/UIAWindow.cpp:702-758`, `core/core/elements/uielement.cpp:5099-5204`):
  - open unparented popups come **first** (`:5119`), then the content;
  - when the topmost popup light-dismisses, a "Light Dismiss" `PopupRootAutomationPeer` comes **last** (`:5356`). It is a Button with Invoke, which closes the popup (`dxaml/lib/PopupRootAutomationPeer_Partial.cpp`).
  - A parented popup appears under its owner as a `PopupAutomationPeer` (ControlType Window, default name "Popup").
- **Name:** `AutomationProperties.Name`, then the `LabeledBy` peer's name, then `GetPlainText()` (`FrameworkElementAutomationPeer_partial.cpp:440-475`).
  The UIA wrapper adds **no** fallback. `TextBox` plain text is Header, then PlaceholderText (`dxaml/lib/TextBox_Partial.cpp:1050-1069`).
  **AutomationId** is `AutomationProperties.AutomationId`, else `x:Name` (`FrameworkElementAutomationPeer_partial.cpp:137-156`).
- **LocalizedControlType** defaults to a per-type localized resource string (`AutomationPeer_Partial.cpp:389-535`).
- **IsOffscreen and bounds come from the peer** (`core/core/elements/FrameworkElementAutomationPeer.cpp:175-258`;
  `FrameworkElementAutomationPeer_partial.cpp:183-239`). An offscreen element reports a 0×0 rectangle.
- **Hit test:** `ElementProviderFromPoint` hit-tests, walks up to the nearest peer, then calls `GetElementFromPoint` / `GetPeerFromPoint` (`UIAWindow.cpp:862-1155`).
  **Focus:** `GetFocus` uses the FocusManager's focused peer plus `GetFocusedElement` (`UIAWindow.cpp:1170-1267`).
  **SetFocus:** calls `peer.SetFocus()` (`UIAWrapper.cpp:1162-1173`).
- **Events:**
  - Gated by `UiaClientsAreListening` plus per-event advise counters (`UIAWindow.cpp:1569-1683`).
  - `RaiseAutomaticPropertyChanges` tracks exactly **IsEnabled, IsOffscreen, Name and ItemStatus** after layout (`core/core/elements/AutomationPeer.cpp:1774-1846`, `core/layout/LayoutManager.cpp:491-495`).
  - Structure changes are batched: above 20 changes they collapse into Invalidated / BulkAdded / BulkRemoved (`AutomationEventsHelper.cpp:107-172`).
  - LiveRegionChanged is raised **immediately**, with no debounce (`UIAWindow.cpp:1707-1726`).
- **ComboBox** (`dxaml/lib/ComboBoxAutomationPeer_Partial.cpp`): its children are the realized item peers **only while open** (plus a light-dismiss peer). It has the Value pattern **only when editable**, and the Window pattern only while open.
- **Text:** `TextBlock` and `RichTextBlock` expose `TextAdapter`; `TextBox` and `RichEditBox` use RichEdit's providers. Ranges give `GetBoundingRectangles` and
  `GetAttributeValue` (`core/text/common/textrangeadapter.cpp:599-652`, `:1960-2160`). TextBox raises TextSelectionChanged (`core/native/text/Controls/TextBox.cpp:568-579`).
- **RangeValue.SetValue** throws `E_INVALIDARG` when the value is out of range and `UIA_E_ELEMENTNOTENABLED` when disabled (`dxaml/lib/RangeBaseAutomationPeer_Partial.cpp:83-105`).

---

## 3. Findings

Severity: **High** means the screen-reader experience or the shape of the tree differs. **Medium** means a property, state or action is missing or wrong.
**Low** means polish or performance. Each finding is labelled as a root-cause fix (**RC**) or defensive hardening (**DH**).

### A. Tree shape and identity

**A1 · High · RC: the tree is the visual tree, not the peer tree (R1).**
Linux publishes every `UIElement`, whether or not it has a peer (`X11Accessibility.cs:443-479`). The consequences:

- Layout containers become unnamed `panel` nodes. Orca's flat review and `ChildCount`/`GetIndexInParent` see a tree WinUI never exposes.
- Template parts appear as children of controls, for example the `ContentPresenter`/`TextBlock` inside a Button.
- Peer-only children are unreachable:
  - ItemsControl data-item peers (`ListViewItemDataAutomationPeer`), and therefore their `SelectionItem` / `ScrollItem` patterns;
  - `TextBlockAutomationPeer` children (Hyperlinks);
  - `RichEditBoxTextObjectAutomationPeer`;
  - virtual peers in custom or toolkit controls (DataGrid rows and cells, LoopingSelector).
- `Collapsed` elements are published as non-showing nodes, where WinUI drops the whole subtree (`ChildIsAcceptable`).

*Fix:* navigate with `peer.GetChildren()` / `GetParent()`, falling back to the visual-tree collection only for the peerless root,
exactly as `Win32RawElementProvider.GetAutomationChildren` does (`Win32RawElementProvider.cs:826-890`). Apply `EventsSource` substitution to
every peer handed to the client.

**A2 · Medium · RC: the Raw filter reads the attached property and checks a type.**
`IsFlattened` checks `AutomationProperties.AccessibilityView == Raw` and `is PopupPanel` (`:439-441`).
AT-SPI has no Control/Content views, so flattening non-control elements is the right platform mapping. It should be driven by
`peer.IsControlElement()`, which custom peers can override (`IsControlElementCore`), and not by the attached property or a concrete type.

**A3 · Medium · RC: popups follow the visual tree.**
Popup content sits under an anonymous `PopupRoot` "panel" after the content.

- WinUI places unparented open popups **first** under the root, places parented popups under their owner's peer as a `Window`
  named "Popup" (or the dialog / flyout name), and adds a "Light Dismiss" invoke target last.
- Linux exposes none of these, so Orca can't reach a light-dismiss target and doesn't learn that a popup is a window.
- *Platform mapping:* follow WinUI's peer placement. Also give popup windows the `POPUP_FOR` relation to their owner, and
  `ATSPI_ROLE_WINDOW` / `DIALOG` (with `modal` when `IsDialog`).

**A4 · Medium · Platform: each window is its own AT-SPI application.**
Every `X11Accessibility` opens its own D-Bus connection and calls `Embed` (`X11Accessibility.cs:162`, `AtspiServer.cs:54-119`).
The documentation lists this as a limitation (`doc/articles/features/accessibility/testing-with-screen-readers.md:68`).
GTK and Qt publish **one** `application` per process with a `frame` per window. Orca's per-app settings, window lists and
"where am I" depend on that. *Fix:* use one process-wide `AtspiServer` whose root has one frame child per window.
WinUI's per-window UIA root maps onto the frame, not the application.

**A5 · Low · DH: `_pathsByHandle` is never pruned.**
The map (`X11Accessibility.cs:65`) grows with every element ever published. Paths should be released when a node is removed,
and the node should report `defunct` (`ATSPI_STATE_DEFUNCT`) to clients still holding it. That is the AT-SPI equivalent of
WinUI's `UIA_E_ELEMENTNOTAVAILABLE` after `CUIAWrapper::Invalidate`.

**A6 · Low (High for large or virtualized UIs) · RC: every structural change rebuilds the whole tree, and peers are created eagerly.**
Any child add or remove, structure event or InvalidatePeer queues `BuildTree` for the whole window (`:311-370`, `:903-914`). That calls
`GetOrCreateAutomationPeer`, `GetAriaAttributes` (many pattern queries) and `XTranslateCoordinates` for every element.
WinUI creates wrappers lazily as clients navigate, and doesn't create peers for unvisited elements.
A live, lazy, peer-based provider (R1 + R2) removes the rebuild altogether.

### B. Liveness and threading

**B1 · High · RC: answers come from a snapshot, not from the peers (R2).**
Any value that isn't pushed through an `Update*` hook goes stale until the next rebuild. Examples:

- `GetNameCore` overrides that don't raise a property change;
- `ItemStatus`, `AutomationId`, `FullDescription`, `LocalizedControlType` and `IsDataValidForForm`;
- the Value of anything that isn't a TextBox;
- scroll percentages and anything computed on demand.

WinUI (and Win32, through `UseComThreading`, `Win32RawElementProvider.cs:161`) answers each query by calling the peer.
*Fix:* answer AT-SPI calls on the UI thread. Tmds.DBus lets `HandleMethodAsync` await a `DispatcherQueue` hop before replying, which is
the same model at-spi2-atk uses (all ATK calls happen on the main loop). Keep at most a hit-test cache.

**B2 · Low · DH: snapshot fields are mutated on the UI thread while the D-Bus thread reads them.**
Examples: `X/Y` after a window move (`:918-953`), and `Text` / `Selection*` during edits. Single reads are atomic, but a multi-field reply
can mix states. This goes away with B1.

### C. Properties and states

**C1 · Medium · RC: the name has non-WinUI fallbacks.**
`ResolveName` uses `AriaMapper.ResolveLabel` (`X11Accessibility.cs:799-813`), which adds two fallbacks beyond `peer.GetName()`:

- `Content.ToString()` (`AriaMapper.cs:470-488`);
- the first child `TextBlock` (`:490-501`).

WinUI's provider layer adds none, and Win32 returns `peer.GetName()` only (`Win32RawElementProvider.cs:1376-1387`).
*Fix:* use `peer.GetName()`. If a peer misses WinUI's `GetPlainText` chain, fix the peer so every platform benefits.
(The bridge also invents a ContentDialog title fallback at `:515-518`. In WinUI the title reaches the dialog's popup peer as its Name.)

**C2 · Medium · RC: ComboBox item names use `ToString()`, which shows a type name for UIElement content.**
The code is `Name = (itemElement?.Content ?? item)?.ToString() ?? $"item {index}"` (`:745`).

- A `ComboBoxItem` whose content is a `StackPanel` or `TextBlock` is read as `"Microsoft.UI.Xaml.Controls.StackPanel"`. `DependencyObject.ToString()` returns the type name (`DependencyObject.cs:109`).
- The fallback `"item N"` is not localized.

WinUI names the item through `ItemAutomationPeer` (the container peer's name, then `GetStringFromObject(item)`). *Fix:* expose the
`ComboBoxAutomationPeer` children (A1); in the meantime use the item peer's `GetName()`.
*Status: fixed* with the same chain, in `AtspiPeerMapper.GetComboBoxItemName`. The children are still built by the bridge (A1).

**C3 · Medium · RC: a RadioButton's checked state goes stale.**
`RadioButtonAutomationPeer` exposes only `SelectionItem` (`RadioButtonAutomationPeer.cs:20-32`, matching WinUI). The node's
`Checked` is set only from `AriaMapper` at build time (`:686-690`). `UpdateSelected` updates `Selected` and emits `selected`, but never
touches `Checked` or emits `checked` (`:1153-1164`).

When the user arrows through a radio group, Orca reads `GetState` and hears the old checked state until the next rebuild.
*Fix:* for the radio-button role, map `IsSelected` onto `CHECKED` (not `SELECTED`) on both the build and update paths.
*Status: fixed* (`AtspiPeerMapper.PopulateNode` / `ApplySelected`). A radio button is `CHECKABLE` / `CHECKED`, not `SELECTABLE`, and emits
`state-changed:checked`.

**C4 · Medium · RC: the role mapping covers 15 of 42 control types.**
Everything else falls back to `panel` (`AtspiRoleMap.cs:35-53`). The index documentation calls this out for menus, trees and tooltips
(`index.md:22`). See §5 for the proposed table.

Other role issues:

- A heading level or landmark **replaces** the control's role (`X11Accessibility.cs:706-716`), so a Button with `HeadingLevel` stops being a button.
  Keep interactive roles and add the `level` / `xml-roles` attribute instead. Use `heading` / `landmark` only for non-interactive types
  (Text, Group, Custom, Pane).
- ToggleButton and ToggleSwitch are promoted from push button by pattern sniffing (`:641-644`). `ATSPI_ROLE_SWITCH` (130) is the platform
  role for ToggleSwitch (its WinUI LocalizedControlType is "toggle switch").

**C5 · Medium · RC: LocalizedControlType and LocalizedLandmarkType are dropped.**
`GetLocalizedRoleName` returns the English AT-SPI role name (`AtspiServer.cs:446-449`), and `UpdateRoleDescription` does nothing
(`X11Accessibility.cs:1166`).

- WinUI exposes `LocalizedControlType`, either authored or from a per-type localized default.
- *Fix:* return `peer.GetLocalizedControlType()` from `GetLocalizedRoleName`.
- When it is authored, also publish it as the `roledescription` object attribute, the Chromium convention Orca honors. `AriaMapper.RoleDescription` already computes this.

**C6 · Medium · RC: relations are always empty.**
`GetRelationSet` replies with an empty array (`AtspiServer.cs:474-476`). The peers already expose every relation, and the AT-SPI
relation types map one to one:

| Peer member | AT-SPI relation (+ inverse) |
|---|---|
| `LabeledBy` | `LABELLED_BY` (+ `LABEL_FOR`) |
| `DescribedBy` | `DESCRIBED_BY` (+ `DESCRIPTION_FOR`) |
| `ControlledPeers` | `CONTROLLER_FOR` (+ `CONTROLLED_BY`) |
| `FlowsTo` | `FLOWS_TO` |
| `FlowsFrom` | `FLOWS_FROM` |
| popup owner | `POPUP_FOR` |

Win32 already serves all of these (`Win32RawElementProvider.cs:364-368`).

**C7 · Medium · RC: AccessibleId, Locale, HelpText and the toolkit version are hard-coded.**

- `AccessibleId` is `""` (`AtspiServer.cs:958-960`). WinUI's AutomationId is the attached value or `x:Name`. AT-SPI test tooling (dogtail, Accerciser, pyatspi scripts) keys on it.
- `Locale` is `"C"` (`:971-973`). It should come from `peer.GetCulture()`, which is the AutomationProperties.Culture or `Language`; Orca switches voices on it.
- The `HelpText` property is `""` (`:974-976`), although at-spi2-core 2.62 defines it (`xml/Accessible.xml:91`). Serve `peer.GetHelpText()`.
- `ToolkitVersion` is `"1.0"` (`:1504`). It should be the Uno version.
- `Application.Id` (readwrite, `xml/Application.xml:64`) is not served.

**C8 · Medium · RC: several states the peers already know are missing.**

| AT-SPI state | Source |
|---|---|
| `INVALID_ENTRY` | `!IsDataValidForForm()`. `AriaMapper` computes `Invalid`, but it is never published. |
| `MULTISELECTABLE` | `ISelectionProvider.CanSelectMultiple` |
| `HORIZONTAL` / `VERTICAL` | `peer.GetOrientation()` |
| `COLLAPSED` | `ExpandCollapseState.Collapsed`. Also, `LeafNode` should not be `EXPANDABLE` (*fixed*). |
| `HAS_POPUP` | `AriaMapper.HasPopup`: ComboBox, DropDownButton, SplitButton, menu items |
| `SELECTABLE_TEXT` | TextBlock / RichTextBlock with `IsTextSelectionEnabled` |
| `FOCUSABLE` / `FOCUSED` | should come from `IsKeyboardFocusable()` / `HasKeyboardFocus()` on query (B1) |

**C9 · Medium · RC: bounds and offscreen are computed from geometry, not from the peer.**
`ApplyBounds` uses `GetGlobalBoundsWithOptions` (`X11Accessibility.cs:560-577`). WinUI uses `peer.GetBoundingRectangle()` and
`peer.IsOffscreen()`, which custom and virtual peers override and which cover closed popups and inactive ancestors.
Also, WinUI reports a 0×0 rectangle for an offscreen element, while Linux keeps the unclipped rectangle.

**C10 · Low · RC: key bindings are empty.**
`GetKeyBinding` returns `""` (`AtspiServer.cs:527-531`). Publish `AccessKey` as the mnemonic and `AcceleratorKey` as the shortcut,
in the AT-SPI `"<mnemonic>;<sequence>;<shortcut>"` format.

**C11 · Low · RC: ItemStatus, ItemType, LiveSetting, Level, PositionInSet and SizeOfSet are partly exposed.**

- `posinset`, `setsize` and the heading `level` are published.
- Tree-item `GetLevel()` is not.
- `LiveSetting` should become `live` / `container-live` object attributes (the Chromium convention).
- `ItemStatus` has no standard AT-SPI home. Expose it as an object attribute, as Chromium does for unmapped ARIA properties.

### D. Patterns mapped to interfaces

**D1 · High · RC: actions depend on the role name, not on patterns.**
`Actionable` is `HasToggle || Selectable || RoleName is "push button" or "combo box"` (`AtspiServer.cs:786-797`).
So a `Hyperlink` (link role), a `MenuItem`, a `TreeItem`, a `SplitButton` or any custom `IInvokeProvider` peer whose type isn't Button **cannot be
activated** from Orca. *Fix:* build the action list from the patterns, one action per pattern, as GTK and Chromium do:

| Pattern | Action |
|---|---|
| Invoke | `click` |
| Toggle | `toggle` |
| ExpandCollapse | `expand or collapse` (one action that flips the state; the name the combo box already used) |
| SelectionItem | `select` |
| ScrollItem | Component `ScrollTo` |

*Status: fixed* (`AtspiActionMap`), except ScrollItem. Index 0, the default action, is the first of Invoke, Toggle,
ExpandCollapse and SelectionItem.

**D2 · High · RC: the Text interface ignores the ported `ITextProvider`.**
AT-SPI Text is served from the `Value` string with custom segmentation (`AtspiTextSegmentation.cs`).

| What | Today |
|---|---|
| Lines | Only hard newlines |
| Sentences | Approximated as lines |
| Characters | Code points, not grapheme clusters |
| Character / range extents | The whole control (`AtspiServer.cs:632-654`) |
| `GetOffsetAtPoint` | `-1` (`:655-657`) |
| Text attributes | None (`:658-681`) |
| Caret tracking | TextBox only (`X11Accessibility.cs:1268-1337`). RichEditBox, PasswordBox and selectable TextBlock aren't tracked. |

Uno ships WinUI's `TextAdapter` / `TextRangeAdapter` (`TextBoxAutomationPeer.cs:47`, `TextBlockAutomationPeer.cs:32`,
`RichEditBoxAutomationPeer.uno.cs:29`). *Fix:* serve AT-SPI Text from them, as Win32 does (`Win32AccessibilityPatterns.cs`):

| AT-SPI Text request | Source |
|---|---|
| Granularity | `ExpandToEnclosingUnit(Character/Word/Line/Paragraph/Document)` |
| Extents | `GetBoundingRectangles` |
| `GetOffsetAtPoint` | `RangeFromPoint` |
| Selection and caret | `GetSelection` / `ITextProvider2.GetCaretRange` |
| Text attributes | `GetAttributeValue`. Map FontName/Size/Weight/IsItalic/Underline/Foreground to `family-name`, `size`, `weight`, `style`, `underline`, `fg-color`. |

**D3 · Medium · RC: any Value peer gets Text and EditableText.**
`PopulateNodeFromPeer` sets `HasText`/`Editable` for every `IValueProvider` (`X11Accessibility.cs:656-665`). In WinUI, Value and Text are
separate patterns: ComboBox has Value only when editable, and many controls have a read-only Value. *Fix:* publish Text only for
Text-pattern peers. For other Value peers use `Value.Text` (`xml/Value.xml:43`), or, for a read-only combo-like control, the name or selected child.

**D4 · Medium · RC: RangeValue diverges from WinUI.**

- `MinimumIncrement` is always 0 (`AtspiServer.cs:996-998`). It should be `IRangeValueProvider.SmallChange`.
- `SetValue` clamps silently (`X11Accessibility.cs:1564-1572`), whereas WinUI rejects out-of-range values with `E_INVALIDARG`. The AT-SPI equivalent is a D-Bus error on `Set(CurrentValue)`.

**D5 · Medium · RC: Selection is partial and bypasses the providers.**

- `DeselectChild`, `DeselectSelectedChild`, `SelectAll` and `ClearSelection` return `false` (`AtspiServer.cs:774-779`).
- `SelectChild` sets `Selector.SelectedItem` directly when the container peer has no SelectionItem (`X11Accessibility.cs:1512-1528`). That is because the data-item peers that carry `ISelectionItemProvider` are unreachable (A1).
- *Fix:* use `ISelectionProvider.GetSelection()` and the item peers' `Select` / `AddToSelection` / `RemoveFromSelection`.

**D6 · Medium · RC: interfaces with WinUI pattern equivalents are missing.**

| AT-SPI interface | WinUI pattern |
|---|---|
| `Table` / `TableCell` | `Grid` / `Table` / `GridItem` / `TableItem` (DataGrid, grid-style lists) |
| Component `ScrollTo` / `ScrollToPoint` | `ScrollItem` |
| `Image` | description and extents |
| `Hypertext` / `Hyperlink` | `TextBlock` hyperlinks |
| `Collection` | Orca uses it for fast structural navigation when it is present |

**D7 · Medium · RC: `GrabFocus` and the other writes bypass peer methods.**

- `GrabFocus` calls `element.Focus(Programmatic)` (`X11Accessibility.cs:1391-1400`) instead of `peer.SetFocus()`, so `SetFocusCore` overrides and item peers are skipped.
- A write to a disabled control replies `true` and is then dropped on the UI thread (`:1367-1374`). WinUI fails with `UIA_E_ELEMENTNOTENABLED`. AT-SPI should reply `false` (or an error) synchronously.

### E. Events

**E1 · Medium · RC: property-change routing covers a subset.**
`NotifyPropertyChangedEventCore` (`SkiaAccessibilityBase.cs:508-619`) drops these properties:

- `ItemStatus`, which WinUI raises automatically;
- `AutomationId`, `ControlType`, `LocalizedControlType`;
- `FullDescription`, `IsDataValidForForm`, `IsRequiredForForm`;
- `Orientation`, `CanSelectMultiple`, `Scroll*`, `LiveSetting`;
- the relation properties.

With B1 in place, these become plain `object:property-change:*` or `object:state-changed:*` signals.

**E2 · Medium · RC: peer structure events produce no AT-SPI signal.**
`StructureChanged` (ChildAdded/Removed/Invalidated/Bulk*), `LayoutInvalidated`, `AsyncContentLoaded`, `WindowOpened/Closed` and
`MenuOpened/Closed` all rebuild the tree (`SkiaAccessibilityBase.cs:699-708`). Only visual-tree adds and removes emit `children-changed`
(`X11Accessibility.cs:815-879`). *Fix:* emit `object:children-changed:add/remove` from the peer structure events, using WinUI's batching
(up to 20 children per change, otherwise one invalidation). Emit `window:create/destroy` for popups and `object:state-changed:showing` for
menus and tooltips; Orca needs these to announce a menu that opens.

**E3 · Low · Platform: live regions are debounced, throttled and suffixed with U+FEFF.**
See `SkiaAccessibilityBase.cs:29-32` and `:1255-1260`. WinUI raises LiveRegionChanged immediately and leaves the policy to the screen
reader. `object:announcement` (`AtspiServer.cs:183-184`) matches `xml/Event.xml:109-119`. Whether to keep the shared debounce is a
cross-platform decision. On Linux, also publish `live` / `container-live` attributes so Orca's web-style live-region handling works.

**E4 · Low · RC: there is no per-event listener gating.**
`ListenerExistsHelper` is true whenever the bridge runs (`SkiaAccessibilityBase.cs:820-821`). WinUI checks `UiaClientsAreListening`
and per-event advise counts. The AT-SPI equivalent is `org.a11y.atspi.Registry.GetRegisteredEvents` plus the `EventListenerRegistered` /
`EventListenerDeregistered` signals, which at-spi2-atk uses to skip unobserved events.

**E5 · Low · RC: bounds changes are never signalled.**
`object:bounds-changed` is never emitted. Magnifiers that track focus rely on it.

### F. Lifecycle, tests and documentation

- **F1 · Positive:** gating on `org.a11y.Status` (`AtspiEnablement.cs`) matches GTK and Qt. Consider an opt-in override (an environment variable or `FeatureConfiguration`) for automation tooling on headless CI.
- **F2 · Medium:** test coverage is thin. There are two unit-test files (role map and segmentation, 132 lines). No runtime or integration test exercises the AT-SPI tree, whereas Win32 has `Given_Win32Accessibility`.
- **F3 · Low:** the documentation states that on every Skia target, including Linux, "the accessibility tree is built from automation peers" (`automation-peers.md:55-66`). That is not true for X11 today (A1).
  *Status: fixed;* the Linux bullet now describes the visual-tree walk.

---

## 4. Recommended direction

**Port `CUIAWrapper`'s semantics to AT-SPI, reusing what Win32 already has.**

1. **Introduce an `AtspiProvider` per `AutomationPeer`** (R1, R2), created lazily and cached weakly, with a stable path for its lifetime. Port its behavior from WinUI:
   - **Navigation:** `peer.GetChildren()` / `GetParent()` with `EventsSource` substitution. The root's children are popups first, then the content, then the light-dismiss peer.
   - **Flattening:** skip peers whose `IsControlElement()` is false, hoisting their children (A2).
   - **Liveness:** every query is answered on the UI thread by awaiting the dispatcher inside `HandleMethodAsync` (B1).
   - **Disposal:** `InvalidatePeer` / structure events drop cached children. A removed provider reports `defunct` and frees its path (A5).
2. **Factor out the platform-neutral provider core.**
   Child caching, invalidation cascade, EventsSource resolution and root/popup composition live in `Win32RawElementProvider` today. Move them into
   `Uno.UI.Runtime/Accessibility` so Win32 and X11, and later macOS, share one WinUI-faithful model. That is the "all platforms converge" path.
3. **Delete the bridge-side control special cases** once the peer tree is in place (R3): ComboBox items, ContentDialog, the PasswordBox leaf, direct
   TextBox reads, Selector writes and the `ResolveLabel` fallbacks. Fix any gaps in the peers instead.
4. **Fill the mappings** (R4): roles (§5), states (C8), relations (C6), AccessibleId / Locale / HelpText (C7), pattern-driven actions (D1),
   Text from `ITextProvider` (D2), Value / RangeValue / Selection (D3-D5), Table / ScrollTo / Hypertext (D6), events (E1-E2).
5. **Platform specifics to keep:**
   - one application per process (A4);
   - `org.a11y.Status` gating;
   - the `placeholder-text`, `xml-roles`, `posinset` / `setsize` / `level` attribute conventions;
   - `object:announcement` for notifications;
   - code-point offsets.

### Quick wins that don't need the re-architecture

C3 (radio checked), C2 (ComboBox item names), C4 (role table), D1 (pattern-driven actions), C6 (relations), C7 (AccessibleId,
Locale, HelpText, toolkit version), C8 (states), D4 (`MinimumIncrement`), C10 (key bindings), E1 (route ItemStatus and the others), F3 (documentation).

---

## 5. Proposed `AutomationControlType` → AT-SPI role table

Ordinals were checked against at-spi2-core `atspi-constants.h`. Rows marked **(today)** are what Linux already does.

| AutomationControlType | AT-SPI role | Notes |
|---|---|---|
| Button | `PUSH_BUTTON` 43 **(today)** | Toggle pattern → `TOGGLE_BUTTON` 62 (today). DropDownButton / SplitButton → `PUSH_BUTTON_MENU` 129 + `HAS_POPUP`. |
| Calendar | `CALENDAR` 5 | |
| CheckBox | `CHECK_BOX` 7 **(today)** | |
| ComboBox | `COMBO_BOX` 11 **(today)** | |
| Edit | `ENTRY` 79 **(today)** | `MULTI_LINE` state when `AcceptsReturn`; `PASSWORD_TEXT` 40 when `IsPassword` (today) |
| Hyperlink | `LINK` 88 **(today)** | plus Action `click` (D1) |
| Image | `IMAGE` 27 **(today)** | plus the `Image` interface |
| List | `LIST_BOX` 98 when the Selection pattern is present, else `LIST` 31 | today `LIST` |
| ListItem | `LIST_ITEM` 32 **(today)** | |
| Menu | `MENU` 33 | `POPUP_MENU` 41 for a MenuFlyout presenter |
| MenuBar | `MENU_BAR` 34 | |
| MenuItem | `MENU_ITEM` 35 | Toggle → `CHECK_MENU_ITEM` 8; RadioMenuFlyoutItem → `RADIO_MENU_ITEM` 45 |
| ProgressBar | `PROGRESS_BAR` 42 **(today)** | |
| RadioButton | `RADIO_BUTTON` 44 **(today)** | `CHECKED` from `IsSelected` (C3) |
| ScrollBar | `SCROLL_BAR` 48 **(today)** | plus orientation state |
| Slider | `SLIDER` 51 **(today)** | plus orientation state |
| Spinner | `SPIN_BUTTON` 52 | |
| StatusBar | `STATUS_BAR` 54 | |
| Tab | `PAGE_TAB_LIST` 38 **(today)** | |
| TabItem | `PAGE_TAB` 37 **(today)** | |
| Text | `LABEL` 29 **(today)** | `heading` 83 when HeadingLevel is set (non-interactive only) |
| ToolBar, AppBar | `TOOL_BAR` 63 | |
| ToolTip | `TOOL_TIP` 64 | |
| Tree | `TREE` 65 | `TREE_TABLE` 66 with the Grid/Table pattern |
| TreeItem | `TREE_ITEM` 91 | plus `level` and expandable states |
| Group | `GROUPING` 99 | `NamedContainerAutomationPeer` reports Group |
| DataGrid, Table | `TABLE` 55 | plus the `Table` interface |
| DataItem | `TABLE_ROW` 90 inside a table, else `LIST_ITEM` 32 | |
| Header | `TABLE_ROW` 90 | header row |
| HeaderItem | `TABLE_COLUMN_HEADER` 57 | |
| Document | `DOCUMENT_TEXT` 94 | |
| SplitButton | `PUSH_BUTTON_MENU` 129 | |
| Window | `WINDOW` 69 | `DIALOG` 16 + `MODAL` when `IsDialog()` (replaces the `ContentDialog` type check) |
| Pane | `PANEL` 39 | `SCROLL_PANE` 49 when the Scroll pattern is present |
| TitleBar | `TITLE_BAR` 104 | |
| Separator | `SEPARATOR` 50 | |
| Thumb | `PANEL` 39 | normally not a control element |
| SemanticZoom, FlipView, Custom | `PANEL` 39 | with the `roledescription` attribute from LocalizedControlType (C5) |
| ToggleSwitch (Button) | `SWITCH` 130 | keyed on `ToggleSwitchAutomationPeer`, like DropDownButton in `AriaMapper` |

---

## 6. Validation plan for the fixes

- **Unit tests** (`Uno.UI.UnitTests`) for the pure mappings: the role table, state bits, the relation builder, the key-binding string, and Text granularity backed by `TextRangeAdapter`.
- **Integration tests** (Linux CI): start `dbus-daemon`, `at-spi-bus-launcher` and `at-spi2-registryd` headless, launch the SamplesApp under
  Xvfb with `org.a11y.Status.IsEnabled=true`, and assert the tree with the GObject-introspection `Atspi` bindings:
  - roles, names, states, actions and relations;
  - ComboBox open and closed;
  - radio arrowing;
  - ListView data items;
  - a Hyperlink in a TextBlock;
  - a flyout with light dismiss;
  - text extents.
- **Parity check:** run the same samples on WinUI (`/winui-runtime-tests`) and on the Win32 Skia head with a UIA dump. Compare the tree shape,
  names and control types per sample, the way the existing parity work compares Win32 against WinUI.
- **Manual check with Orca:** typing echo, word and line review, radio and checkbox announcements, opening menus and ComboBoxes, ContentDialog focus
  trapping, and live-region / notification speech.
