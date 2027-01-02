# Android multi-window-ready architecture

Tracking: multi-window support (public issue **#8341**); the Android-specific issue
**#13827** was folded into it as a duplicate.

## Goal & scope

Skia-on-Android currently bakes "one window" into three process-wide static anchors.
This work **de-singletons** those anchors so Android converges onto the same
per-window ownership pattern the Skia desktop runtimes (Win32/X11/macOS) and the
Apple UIKit runtime already use, making the architecture **multi-window-ready**.

**In scope (this work):**
- `NativeWindowWrapper` instances bound to the activity driving a window, not a `Lazy<>`
  singleton. Note this lands as **per-activity**, not yet strictly per-`Window`: the activity
  still adopts the wrapper through the ambient current window, because an explicit
  activity⇄window binding needs the lifecycle orchestration deferred below. Marked `TODO #8341`.
- Per-window render stack on `ApplicationActivity` (render view, native-layer host,
  root layout) — instance state, not `static`.
- A per-window `IXamlRootHost` that resolves its own `RootElement`, render view and
  input sources instead of reaching `Window.Current` / `ApplicationActivity.Instance`.
- Per-window input sources (pointer + keyboard), resolved from the host (the Win32 pattern).
- `ContextHelper` **split**: an explicit app-global `ApplicationContext`, and `Current` that
  tracks the most recently active live activity via the existing `BaseActivity` registry (fixing today's
  sticky "last-ever-set" behaviour). `Current` stays **activity-scoped and does not fall back
  to the application context** — falling back would break the `(Activity)Current` hard-casts and
  `Current == null` guards in existing callers — and is typed `Context?` to say so honestly.

**Out of scope of the de-singletoning work, delivered by the follow-up on this branch:**
- Flipping `SupportsMultipleWindows` to `true` and driving a *live* second Activity —
  it needs Activity↔Window lifecycle orchestration and on-device validation, and
  mirrors how iOS staged its own multi-window behind scene adoption (#8341). The
  orchestration (`LaunchForWindow`/`ResolveWrapper`/`CompleteDeferredShow`, per-task
  activities, caption-bar insets, foreground handover on top-resume) and a
  `MultiWindowShowcase` sample now land here; see the validation section for what that
  flip was and was not exercised against.
- Threading an explicit owning-window `Context` through every `Uno.WinRT`/AddIn
  `ContextHelper.Current` consumer. While only one window is live this is a no-op;
  those callers stay on the most recently active live activity until live multi-window lands;
  purely app-scoped ones (system services, package info) use `ApplicationContext`.
- `XamlRootMap.Unregister` on window close. There is no window-close path while
  `SupportsMultipleWindows` is false (the app keeps one window for its lifetime). The follow-up
  adds that path: a permanently closed secondary window unregisters its `XamlRoot` and drops its
  native elements and process-wide subscriptions. The main window only hides when closed, as on
  single-window targets, because Android keeps the process and the next launch shows it again.

### Release split

The de-singletoning (#24042) ships in **7.0** as *multi-window ready*: every public-surface change
live multi-window needs is made there, so that live multi-window (#24397) can land in **7.1+**
without a binary break. The rest of the multi-window surface is additive (`InitializeWithWindow`
for pickers, share, web authentication and store; a per-window context accessor keyed on
`WindowId`; per-window overloads for `PermissionsHelper`, MSAL and the add-ins).

Known gaps of the live multi-window follow-up, each still process-wide or main-window-bound:

- `SystemNavigationManager` is a process-wide singleton, so back is only routed to it from the
  main window; a secondary window keeps the system behavior (back closes it).
- IME: a `TextBox` focused before its window's activity exists binds to the main window's input
  plugin (`AndroidSkiaTextBoxNotificationsProviderSingleton`, `AndroidImeTextBoxExtension`).
- `InputPane` occlusion is one value for all windows and only scrolls the initial window.
- `DisplayInformation` (size, orientation, density) is refreshed from whichever activity last
  changed configuration.
- `StatusBar`'s insets listener follows the newest activity.
- A deep link or jump-list intent can be re-handled when the main activity restarts after a
  secondary window started (`NativeApplication` keeps one last-handled intent).
- Native views adopted by a re-created activity keep the destroyed activity as their `Context`.
  The additive fix is Flutter's platform-view contract: create them against a
  `MutableContextWrapper` and repoint its base context on adoption.
- Tests that activate a secondary window are skipped on the Android lane: the new task
  backgrounds the test runner.
- After process death, a restored secondary task that is resumed before the main task hosts the
  main window, as nothing else does yet. Returning to the main task later then adopts that same
  window. Telling the real main task apart would need state persisted across process death;
  until then the restored windows share one wrapper.
- An activity declared `SingleTask`, which the protocol activation docs ask for, can't host a secondary
  window: Android ignores `NewDocument | MultipleTask` for it and hands the intent to the running
  instance, so the window never opens. The samples app declares it too.
- Activating the main window after its activity finished doesn't bring it back; the next launch does.
- Activating a secondary window that is already shown doesn't bring its task to the front
  (`MoveTaskToFront` needs the `REORDER_TASKS` permission).
- Android silently drops a secondary window launched from the background. Activating the window again
  once the app is in the foreground asks for it anew.
- The foldable spanning helper belongs to the activity that created it, so a secondary window reports
  no spanning.

The de-singletoning work keeps `SupportsMultipleWindows` **`false`**; the follow-up above flips
it to `true`. Definition of done for the de-singletoning is **per-window instances everywhere,
and zero single-window regressions**; the follow-up adds **a live second Activity that neither
disturbs the first window nor leaks it**.

## Current architecture — the three anchors

The framework layer (`Window → DesktopWindow → DesktopWindowXamlSource → XamlIslandRoot →
ContentRoot/VisualTree → XamlRoot`, plus `XamlRootMap` and `NativeWindowWrapperBase`) is
**already per-window**. Single-window-ness lives entirely in:

1. **`NativeWindowWrapper.Instance`** — `Lazy<>` singleton in
   `src/Uno.UI.Runtime.Android/UI/Xaml/Window/NativeWindowWrapper.Android.cs`,
   returned by `AndroidSkiaWindowFactory.CreateWindow` for *every* window; its
   `NativeWindow`/`Title`/`ShowCore` defer to `ApplicationActivity.Instance`.
2. **`ApplicationActivity.Instance`** + `static _renderView` / `_renderViewAsView` /
   `_nativeLayerHost` / `RelativeLayout` / `_started`
   (`src/Uno.UI.Runtime.Android/ApplicationActivity.cs`).
3. **`ContextHelper.Current`** — app-global `Android.Content.Context`
   (`src/Uno.WinRT/ContextHelper.cs`); ~40 activity-specific reads, ~55 app-context reads.

`BaseActivity` (`src/Uno.UI.Runtime.Android/UI/Xaml/Controls/BaseActivity.cs`) already
maintains a multi-activity registry (`_instances`, `Current`, `CurrentChanged`) — the seed
the foreground fallback and per-window ownership build on.

Reference: native Android UI is dropped on this branch — this is purely a Skia-Android host
consolidation; the `Uno.WinRT`/`Uno.Foundation` Android assemblies must keep compiling.

## Target shape (mirrors Win32/X11/iOS)

- `AndroidSkiaWindowFactory.CreateWindow(window, xamlRoot)` → `new NativeWindowWrapper(...)`
  bound to the owning `ApplicationActivity`, registered in `XamlRootMap` via a per-window
  `AndroidSkiaXamlRootHost`.
- `AndroidSkiaXamlRootHost` owns/references its window's `ApplicationActivity`, render view,
  native-layer host and input sources; `RootElement => <its window>.RootElement`;
  `InvalidateRender()` invalidates *its* view.
- Consumers (`ContentPresenter` native hosting, TextBox notifications, IME) resolve the owning
  activity/render view via `XamlRoot → XamlRootMap.GetHostForRoot → host`.
- Input sources registered `ApiExtensibility.Register<IXamlRootHost>(typeof(IUnoCorePointerInputSource), host => …)`.
- `ContextHelper`: `ApplicationContext` (app-global) + `Current` = most recently active live activity
  (registry-backed), typed `Context?`, no app-context fallback.

## Phases (each compiles for `net10.0-android`; committed separately)

1. **ContextHelper split.** `ContextHelper.ApplicationContext`; faithful foreground tracking
   driven from `BaseActivity` (`SetAsCurrent`/`ResignCurrent` repoint to the next live activity
   only, so single-window keeps last-activity behaviour).
2. **Per-window host.** `AndroidSkiaXamlRootHost` captures its `Window` + `ApplicationActivity`;
   `RootElement`/`InvalidateRender` become per-window; `AndroidSkiaWindowFactory` wires owner.
3. **Per-window wrapper.** `NativeWindowWrapper.Android` singleton → instance bound to its
   activity; drop `Instance`; `BaseActivity` lifecycle drives *its* wrapper (activity→wrapper map).
4. **De-static the render stack.** `ApplicationActivity` `Instance`/render fields → instance;
   native-element hosting, TextBox provider, IME resolve via `XamlRoot`→host.
5. **Per-window input sources.** Host owns pointer + keyboard sources; register keyed on
   `IXamlRootHost`; `ApplicationActivity` dispatch targets its own host.
6. **Validate.** `net10.0-android` compile after every phase; unit tests for the registry /
   foreground-fallback / resolution logic; single-window runtime smoke where a device is
   available. Live two-window validation is explicitly deferred (see out of scope).

## Validation strategy

- **Compile:** `dotnet build …Skia.Android.csproj -p:UnoTargetFrameworkOverride=net10.0-android`
  after each phase (the only assembly that compiles `__ANDROID__` Skia code).
- **Unit:** the foreground-repoint and context-split logic lives on Android types
  (`BaseActivity : AppCompatActivity`, `Android.Content.Context`) that the net-based
  `Uno.UI.UnitTests` cannot instantiate, so it is not unit-testable off-device.
- **Runtime tests:** the `XamlRoot→host` resolution *is* coverable — CI runs an Android Skia
  runtime-test lane (`build/ci/tests/.azure-devops-tests-android-skia.yml`), so
  `Given_AndroidSkiaXamlRootHost` asserts host registration, activity resolution and per-window
  input-source identity under `[PlatformCondition(… RuntimeTestPlatforms.SkiaAndroid)]`.
- **Runtime:** single-window smoke on an emulator/device — validated on a Pixel Tablet emulator
  (API 35) before the rebase onto the `Uno.UI.Runtime.Android` host-namespace move; to be re-run
  after it. Run with `dotnet run --project src/SamplesApp/SamplesApp -f net10.0-android`.
  Exercise: launch/render, touch + text input (soft keyboard, IME composition), rotation,
  background→foreground, and a config-change re-creation (system font-size/locale change).
  Two live windows is a follow-up.
