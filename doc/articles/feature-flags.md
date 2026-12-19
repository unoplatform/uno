---
uid: Uno.Development.FeatureFlags
---

# Configuring Uno's behavior globally

Uno provides a set of feature flags that can be set early in an app's startup to control its behavior. Some of these flags are for backward compatibility, some of them provide fine-grained customizability of a particular feature, and some of them allow to toggle between more 'WinUI-like' and more 'native-like' behavior in a particular context.

## Disabling accessibility text scaling (Android and iOS)

By default, Uno automatically enables accessibility text scaling on iOS and Android devices. However, to have more control, the feature flag `Uno.UI.FeatureConfiguration.Font.IgnoreTextScaleFactor` was added to control.

## Giving a maximum text scaling value (Android and iOS)

By default, Android has a limit of 200% for the text scaling which is not the case for iOS.

Use `Uno.UI.FeatureConfiguration.Font.MaximumTextScaleFactor` to control this.

## Rendering backend (Skia)

The rendering backend for the Skia renderer can be configured per platform. On desktop (X11, Win32) it is configured through the [host builder API](xref:Uno.Skia.Vulkan) (`ForceRenderingBackend` / `DisableRenderingBackends`), not feature flags. The feature flags below apply to platforms (like Android) that don't use a host builder.

- `Uno.UI.FeatureConfiguration.Rendering.UseVulkanOnSkiaAndroid` — Enables Vulkan rendering on Android (Skia). Default: `true` since Uno Platform 7.0. Set to `false` to fall back to OpenGL ES.
- `Uno.UI.FeatureConfiguration.Rendering.UseOpenGLOnSkiaAndroid` — Enables OpenGL ES rendering on Android (Skia). Default: `true`.

For details, see [Vulkan Rendering Backend](xref:Uno.Skia.Vulkan).

## Skipping visual tree painting (Skia)

Set `Uno.UI.FeatureConfiguration.Rendering.SkipVisualTreePainting` to `true` to skip painting of the visual tree entirely, producing frames with no visual output. Frame scheduling, rendering events, composition animations and `RenderTargetBitmap` keep working as usual. This is intended for scenarios where the visual output is of no interest (e.g. automated tests) to save CPU/GPU. Default: `false`.

## Images (Skia)

### Memory kept for undisplayed images

A decoded image that nothing displays anymore (its `Image` was unloaded or given another source) keeps its pixels for 1 second, as on WinUI, so that it shows them at once if it comes back. `Uno.UI.FeatureConfiguration.Image.MaxUndisplayedImageBytes` bounds the memory these images hold: past it, the oldest are released first at the end of the next layout pass, and with `0` every one of them is. An image counts 4 bytes per pixel of its decoded frames. Where the renderer keeps a separate copy for the texture (e.g. WebGPU), it counts too. An image shared through the bitmap cache counts once. Defaults: 128 MB on desktop, 64 MB on Android, iOS and tvOS, 32 MB on WebAssembly.

Uno decodes an image at its full size unless `DecodePixelWidth` or `DecodePixelHeight` is set, where WinUI decodes it at its rendered size by default, so the same images can hold far more memory than on WinUI. Set the limit to the app's memory budget: a higher one keeps more recently shown images ready to show again, a lower one (down to `0`) frees them sooner. A decode size reduces what each image holds in the first place.

### Bitmap cache

With `Uno.UI.FeatureConfiguration.Image.EnableBitmapImageCache` set (the default), the `BitmapImage`s that load the same `UriSource` with the same decode size share one decode, as on WinUI, and one download while it is in flight; other decode sizes of a downloaded image reuse its kept bytes. A shared decode is released like any other once nothing displays it (see above), and the next `Image` that shows it decodes it again.

So that such an image is not downloaded again, a `BitmapImage` keeps the encoded bytes of the image it downloaded over `http` or `https` for as long as its `UriSource` stays, whatever the caching headers say, as on WinUI: decoding it again needs no network. Those are the whole downloaded file, whatever the decode size: without one they are usually a fraction of the decoded image, with one they can be larger, as on WinUI. An app that keeps many `BitmapImage`s of large files alive keeps their bytes too, which counts on WebAssembly, whose memory is capped at 2 GB by default.

Other decode sizes and other `BitmapImage`s reuse the bytes through the cache, which keeps them, as WinUI's system HTTP cache would, up to `Uno.UI.FeatureConfiguration.Image.MaxBitmapImageCacheBytes` bytes; past it, the least recently used are dropped first, and bytes unused for 5 minutes are dropped, sooner under memory pressure on desktop, Android and WebAssembly. Lowering the setting drops what no longer fits, and turning `EnableBitmapImageCache` off drops them all; a `BitmapImage` that opens while it is off keeps none, and one that kept some keeps them until it opens again or its source changes. Defaults: 64 MB on desktop, 32 MB on Android, iOS, tvOS and WebAssembly. The cache keeps only a successful response, and not one with `Cache-Control: no-store` or `no-cache`, with `Pragma: no-cache` and no `Cache-Control`, or one that was redirected (except on WebAssembly, where the browser does not expose the redirect), and uses it only for its `max-age`, or else its `Expires` date less its `Date`, or else a tenth of the time since its `Last-Modified` date, as browsers do, less its `Age`: an `Expires` that is invalid, such as `0`, means already expired, and a response with none of these is not kept. Other freshness rules are not checked. App assets (`ms-appx:///`), app data and local files are read again instead. A `BitmapImage` with `BitmapCreateOptions.IgnoreImageCache` uses neither the shared decodes nor the bytes in the cache, only its own.

`MaxBitmapImageCacheCount`, which bounded the number of decoded images the cache kept, is obsolete and has no effect.

## Accent color

### Overriding the system accent color

By default, the `SystemAccentColor` theme resources and `UISettings.GetColorValue(UIColorType.Accent)` follow the accent color of the operating system, see [View Management](xref:Uno.Features.WinUIViewManagement). To force a specific accent regardless of the OS, for example to enforce a brand color or to get deterministic screenshots in tests, set `Uno.UI.FeatureConfiguration.AccentColor.OverrideAccentColor` before the UI is created, typically in the `App` constructor:

```csharp
#if HAS_UNO
Uno.UI.FeatureConfiguration.AccentColor.OverrideAccentColor = Windows.UI.Color.FromArgb(0xFF, 0x10, 0x7C, 0x10);
#endif
```

The lighter and darker shades are derived from the color you provide, using the same algorithm as Windows. Set the property back to `null` to follow the operating system again. Changing the override at runtime raises `UISettings.ColorValuesChanged` and updates `{ThemeResource}` references to the accent resources.

### Normalizing the accent color

When a color is picked as the accent in Windows Settings, Windows may adjust its lightness before deriving the shades, for example very light or very dark colors are moved toward a medium lightness. By default, Uno Platform keeps the accent exactly as provided, both for `OverrideAccentColor` and for the accent reported by platforms that expose a single color (macOS, Linux, Android). Set `Uno.UI.FeatureConfiguration.AccentColor.NormalizeAccentColor` to `true` to apply the same adjustment as Windows:

```csharp
#if HAS_UNO
Uno.UI.FeatureConfiguration.AccentColor.NormalizeAccentColor = true;
#endif
```

Changing this setting at runtime re-derives the palette and raises `UISettings.ColorValuesChanged`. It does not affect the palette read from Windows, which the operating system already provides in full. Default: `false`.

## ComboBox

### Default preferred placement

By default, `ComboBox` popup is placed in such a way that the currently selected item is centered above the `ComboBox`. If you want to adjust this behavior on non-Windows targets, set the `Uno.UI.FeatureConfiguration.ComboBox.DefaultDropDownPreferredPlacement` property.

## Gestures

### Touch and pen holds

As on WinUI, a touch or pen hold is a right-tap: it raises no `Tapped` nor `DoubleTapped`, and a `ListView` or `GridView` item raises no `ItemClick` nor selection when it is released. Set `Uno.WinRTFeatureConfiguration.GestureRecognizer.SuppressTapOnHold` to `false` at startup to report a hold as a tap, and to raise `ItemClick` and selection on its release, as earlier versions of Uno Platform did. Default: `true`.

## Input validation

Set `Uno.UI.FeatureConfiguration.InputValidation.IsEnabled` to `true` at startup, before any page is created, to surface the `INotifyDataErrorInfo` errors of a binding source on the bound control. Default: `false`. The `Uno.UI.FeatureConfiguration.InputValidation.ValidationProperties` map selects which property of a control type is validated. See [Input validation](xref:Uno.Features.InputValidation).

## Surfacing swallowed errors

By default, Uno Platform catches and logs some errors that WinUI would report. An exception thrown by an input event handler, a dispatcher callback or a missing resource key then looks like a control that does nothing, instead of a crash. The flags below make Uno Platform behave like WinUI: the error is reported and, if nobody handles it, the app fails. All of them default to `false`, and are best turned on while developing to find latent bugs. Set them before any UI is created, typically in the `App` constructor:

```csharp
#if HAS_UNO
Uno.UI.FeatureConfiguration.UnhandledExceptionHandling.PropagateInputExceptions = true;
Uno.UI.FeatureConfiguration.UnhandledExceptionHandling.PropagateDispatcherExceptions = true;
Uno.UI.FeatureConfiguration.ResourceResolution.ThrowOnUnresolvedResource = true;
#endif
```

### Input event handlers

`Uno.UI.FeatureConfiguration.UnhandledExceptionHandling.PropagateInputExceptions` reports every exception thrown by an app handler of an input event (pointer, keyboard, tapped, ...) through `Application.UnhandledException`, once per failing handler. If a subscriber sets `e.Handled = true`, the event keeps routing to the remaining handlers, as WinUI does. Otherwise the exception propagates. Exceptions thrown by the framework's own class handlers are still caught and logged.

```csharp
public App()
{
    InitializeComponent();
#if HAS_UNO
    Uno.UI.FeatureConfiguration.UnhandledExceptionHandling.PropagateInputExceptions = true;
#endif
    UnhandledException += (s, e) =>
    {
        Log(e.Exception);
        e.Handled = true; // keep running; leave it false to let the app fail
    };
}
```

### Dispatcher callbacks

`Uno.UI.FeatureConfiguration.UnhandledExceptionHandling.PropagateDispatcherExceptions` raises `Application.UnhandledException` for exceptions thrown by work scheduled on the `DispatcherQueue` or `CoreDispatcher`. The exception only propagates (and typically crashes the app) when it is left unhandled; setting `e.Handled = true` swallows it, as before.

### Unresolved resources

`Uno.UI.FeatureConfiguration.ResourceResolution.ThrowOnUnresolvedResource` turns resource lookup failures into exceptions, which catches typos in resource keys and keys missing from a theme dictionary:

- A `{StaticResource}` that is still unresolved when its owner loads throws a `XamlParseException`. WinUI throws while parsing the XAML (`0x802B000A`); Uno Platform resolves some keys later, once the tree scope is known, so an earlier miss is not reported.
- A `{ThemeResource}` throws a `XamlParseException` only if its reference never resolved.
- A missing `Converter` of a `{Binding}` or `{x:Bind}` throws a `XamlParseException` right away, usually from `InitializeComponent()`.
- When a theme switch (for example setting `RequestedTheme`) lands on a dictionary that lacks the key a `{ThemeResource}` is pinned to, the setter throws a `COMException` (`0x800F1000`), as WinUI does. Like WinUI, the lookup first falls back to the global and system theme resources.

Exceptions found while an element loads are reported through `Application.UnhandledException` first. If no handler sets `e.Handled = true`, they are thrown from the layout pass, where only `PropagateDispatcherExceptions` lets them fail the app, so turn on both flags to make a missing key impossible to overlook.

Without the flag, these failures are only logged and the property keeps its previous value.

> [!NOTE]
> These flags only exist on Uno Platform targets, so guard them with `#if HAS_UNO` in code shared with WinAppSDK. The defaults may change in a future release.

## Popups

### Constraining by visible bounds

By default we don't constrain popups by the visible bounds of the application view, so a popup can flow below the system UI (e.g. mobile device status bar or navigation bar). The `ConstrainByVisibleBounds` property allows you to control this behavior. Please note that in case the property is set to `false` (which is the default), you are responsible for ensuring the content of your popups has appropriate padding around its content. This can be achieved using the [`SafeArea` control in Uno Toolkit](xref:Toolkit.Controls.SafeArea).

### Prevent light dismiss on window deactivation

By default all light-dismissible elements are dismissed when window deactivates. This happens in various situations, including hitting a breakpoint while debugging. Setting the `Popup.PreventLightDismissOnWindowDeactivated` flag to `true` prevents this behavior. We strongly recommend setting this only when debugging.

## MessageDialog

By default, `MessageDialog` in Uno Platform targets displays using `ContentDialog` on WebAssembly and Skia, whereas it uses native dialog UI on Android, iOS, and macOS. The native dialogs are familiar to the users of the target platform, whereas the `ContentDialog` version offers the same UI on all targets. The `WinRTFeatureConfiguration.MessageDialog.UseNativeDialog` flag allows you to either disable or enable the use of native dialog UI. The default value of the flag depends on the target platform and changing the value of the flag on Skia has no effect (only `ContentDialog` version is available there):

| Feature        | Android | iOS | macOS | WASM | Skia |
|----------------|---------|-----|-------|------| --- |
| Default value of `UseNativeDialog`     | `true` | `true` |  `true`   | `false` | `false` |
| Native version available     | ✅ | ✅ |  ✅   | ✅(*) | ❌ |
| `ContentDialog` version available     | ✅ | ✅ |  ✅   | ✅ | ✅ |

(*) Native WebAssembly implementation uses `alert()` and is very limited.

When `ContentDialog` version is used, it uses the default `ContentDialog` style. If you want to customize the UI, you can declare your own `Style` on the application resource level and then set the `StyleOverride` flag to the resource key:

```xml
<Application.Resources>
    <Style x:Key="CustomMessageDialogStyle" TargetType="ContentDialog">
    ...
    </Style>
</Application.Resources>
```

```c#
WinRTFeatureConfiguration.MessageDialog.StyleOverride = "CustomMessageDialogStyle";
```

## TextBox

### Disable the iPadOS 26 floating number pad popover (iOS)

On iPadOS 26, `UITextField` displays the numeric keyboard as a floating popover instead of a docked keyboard. Setting `Uno.UI.FeatureConfiguration.TextBox.DisableNumberPadPopover` to `true` opts out of this behavior and restores the docked keyboard:

```csharp
Uno.UI.FeatureConfiguration.TextBox.DisableNumberPadPopover = true;
```

The flag only takes effect on iOS Skia, on iOS 26 or later, and only affects `TextBox` instances configured for a numeric keyboard on iPad. It has no effect on other platforms, on iOS versions prior to 26, or on non-numeric keyboards. Defaults to `false`.

### Text magnifier when dragging the caret (iOS)

On iOS, and in WebAssembly apps running in a browser on iPhone or iPad, a magnifier shows over the text while the caret (touch and hold) or a selection handle is dragged, as in native iOS text fields. Two flags control it:

- `Uno.UI.FeatureConfiguration.TextBox.UseNativeTextLoupe` uses the system magnifier (`UITextLoupeSession`). It only takes effect on iOS Skia, on iOS 17 or later.
- `Uno.UI.FeatureConfiguration.TextBox.UseManagedTextLoupe` uses a magnifier drawn by Uno where the system one isn't used: in the browser, on iOS versions prior to 17, or when `UseNativeTextLoupe` is `false`.

Both default to `true`. To turn the magnifier off, set both to `false`:

```csharp
Uno.UI.FeatureConfiguration.TextBox.UseNativeTextLoupe = false;
Uno.UI.FeatureConfiguration.TextBox.UseManagedTextLoupe = false;
```

## ToolTips

Starting with Uno Platform 7.0, `ToolTips` are enabled by default on every Uno Platform target. To disable them, set the `UseToolTips` configuration flag to `false`. You can add the following in the end of the `App` constructor:

```csharp
Uno.UI.FeatureConfiguration.ToolTip.UseToolTips = false;
```

It is also possible to adjust the delay in milliseconds (`Uno.UI.FeatureConfiguration.ToolTip.ShowDelay` - defaults to `1000`) and show duration in milliseconds (`Uno.UI.FeatureConfiguration.ToolTip.ShowDuration` - defaults to `5000`). This configuration only applies to Uno Platform targets. Windows App SDK (WinUI) will not adhere to this configuration.

## WebView2

### EnableDevTools

Toggles the platform-native developer tools for the underlying web engine of `WebView2` (Chromium DevTools on Windows / Linux Skia, Chrome DevTools remote debugging on Android, Safari Web Inspector on iOS / macOS). Defaults to `false`, in both `DEBUG` and `RELEASE` builds of an app. Set it during application startup before any `WebView2` is materialized:

```csharp
public App()
{
    Uno.UI.FeatureConfiguration.WebView2.EnableDevTools = true;
    this.InitializeComponent();
}
```

See [WebView2 → Enabling native developer tools](xref:Uno.Controls.WebView2#enabling-native-developer-tools) for the per-platform inspection workflow.

> [!IMPORTANT]
> On Apple platforms the OS only honors this flag for development-signed apps (DEBUG builds).

### AllowSingleSignOnUsingOSPrimaryAccount

Enables single sign-on using the OS primary account (for example, the Microsoft Entra ID / Azure AD account the user is signed into Windows with) when `WebView2` authenticates against supporting resources. This is **Windows (Skia Desktop) only**; it is a no-op on other targets and on the Windows App SDK target (configure SSO through `CoreWebView2EnvironmentOptions` there). Defaults to `false`. Set it during application startup, before any `WebView2` is materialized:

```csharp
public App()
{
    Uno.UI.FeatureConfiguration.WebView2.AllowSingleSignOnUsingOSPrimaryAccount = true;
    this.InitializeComponent();
}
```

> [!NOTE]
> The CoreWebView2 environment is shared process-wide per user-data folder, so this must be set before the first `WebView2` is created. In a managed tenant the flag may be necessary but not sufficient: device-registration state and administrator policy can still gate Entra ID SSO.

### AdditionalBrowserArguments

Additional command-line switches passed to the browser process backing `WebView2` (for example proxy configuration or Chromium feature flags), useful in locked-down or managed environments. **Windows (Skia Desktop) only**, applied when the environment is first created; a no-op elsewhere. Set it during application startup, before any `WebView2` is materialized:

```csharp
public App()
{
    Uno.UI.FeatureConfiguration.WebView2.AdditionalBrowserArguments = "--proxy-server=http://proxy.example:8080";
    this.InitializeComponent();
}
```

## `ApplicationData`

On Skia Desktop targets, it is possible to override the default `ApplicationData` folder locations using `WinRTFeatureConfiguration.ApplicationData` properties. For more information, see [related docs here](/articles/features/applicationdata.md#data-location-on-skia-desktop)

## Additional content folders (Skia)

On Skia targets that read the app's content from the file system, such as Skia Desktop, a file of an `ms-appx:///` URI is read from the app's install folder. An app whose install folder is read-only, such as an MSIX package, and that shows content it only has at run time, can keep that content in a folder it can write to and name the folder before that content is first requested:

```csharp
Uno.WinRTFeatureConfiguration.Package.AdditionalContentRoots = [contentFolder];
```

- The install folder is searched first, then each of these folders in order, so a file the app ships always wins.
- It applies to images, including their scaled variants, to font manifests, to `StorageFile.GetFileFromApplicationUriAsync` and to `RandomAccessStreamReference.CreateFromUri`.
- Each folder must be a fully qualified path. Name only folders that just the app's user can write to: a file found in one is used as the app's own content.
- The folders can gain files later: an image that is not found is looked for again the next time. A font that was requested before its file was there is not looked for again.
- A path resolved while no folder was named is kept for the life of the process.
- When a file is in none of the folders, a `Debug` line from `Windows.ApplicationModel.Package` lists the folders searched.
- It is meant for Skia Desktop. On Skia for iOS only images are looked up in these folders, and on Skia for Android only `LoadedImageSurface` is; on other targets it has no effect. Default: no additional folder.

## Android Settings

### Edge-to-edge UI

On Android, the [edge-to-edge UI behavior](https://developer.android.com/develop/ui/views/layout/edge-to-edge) is always enabled: the system UI (status bar and navigation bar) is transparent and the application expands below these overlays. To ensure all UI remains accessible to the user, apply proper safe area padding/margin using the [`SafeArea` control in Uno Toolkit](xref:Toolkit.Controls.SafeArea).
