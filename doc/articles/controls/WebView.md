---
uid: Uno.Controls.WebView2
---

# WebView2 (WebView)

> Uno Platform supports two `WebView` controls - the `WebView2` control and the legacy `WebView`. For new development, we strongly recommend `WebView2` as it will get further improvements in the future.

`WebView2` is supported on all Uno Platform targets.

## Basic usage

You can include the `WebView2` control anywhere in XAML:

```xaml
<WebView2 x:Name="MyWebView" Source="https://platform.uno/" />
```

To manipulate the control from C#, first ensure that you call its `EnsureCoreWebView2Async` method:

```csharp
await MyWebView.EnsureCoreWebView2Async();
```

Afterward, you can perform actions such as navigating to an HTML string:

```csharp
MyWebView.NavigateToString("<html><body><p>Hello world!</p></body></html>");
```

## Closing a WebView2

On WebAssembly, `Close()` releases the web view: it removes the `<iframe>` from the page. Afterwards, as in WinUI, `CoreWebView2` is `null`, setting `Source`, `NavigateToString` and `Reload` throw an exception, and `EnsureCoreWebView2Async` and `ExecuteScriptAsync` fail. A script that was still waiting to run completes with an empty string, which is what WinUI's code returns once the browser is gone. Other targets don't implement it yet: the build reports [`UNO0001`](xref:Build.Solution.error-codes#uno0001) for calls to `Close()` there, and once the web view has been created, `Close()` reports itself as not implemented at run time, as other unimplemented members do, and the control keeps working. Called before the control has created its web view, `Close()` closes the control on every target, and the control never creates one.

## Desktop support

To enable `WebView` on the `-desktop` target, add the `WebView` Uno Feature in your `.csproj`:

```diff
<UnoFeatures>
<!-- Existing features -->
+  WebView;
</UnoFeatures>
```

## WebAssembly support

In case of WebAssembly, the control is supported via a native `<iframe>` element. This means all `<iframe>` browser security considerations and limitations also apply to `WebView`:

- The [`frame-ancestors` Content Security Policy](https://developer.mozilla.org/en-US/docs/Web/HTTP/Headers/Content-Security-Policy/frame-ancestors) can be used to allow embedding a site you have control over, while at the same time blocking third-party sites from embedding
- External site you are embedding must not block embedding via [`X-FRAME-OPTIONS` header](https://developer.mozilla.org/en-US/docs/Web/HTTP/Headers/X-Frame-Options)

### Limitations

The browser hides a page from another origin (another site, a `data:` URL, or a page in a sandboxed frame) from the app that shows it, which limits what `WebView2` can report and do on WebAssembly:

- After going back or forward to a page from another origin, or after a page moves to a page from another origin by itself (through a link, a script or a server redirect), `Source` can be an earlier URL: the page before it or, after a redirect, the URL before the redirect.
- `NavigationCompleted` reports success for pages that refuse to be shown in a frame (`X-Frame-Options`, CSP `frame-ancestors`) and for network errors, where the browser shows its own error page.
- For pages from another origin, `DocumentTitle` is empty, `GoBack`, `GoForward`, `Reload` and `Stop` throw an exception, and `ExecuteScriptAsync` fails.
- Pages from another origin never raise `NewWindowRequested`, so the new windows their links and scripts open can't be handled by the app.
- Pages shown through `SetVirtualHostNameToFolderMapping` report the URL of the file in the app's package (`.../package_<hash>/<folder>/...`) rather than the virtual host URL (such as `http://UnoNativeAssets/index.html`).

### Browser features available to pages

Pages shown in a `WebView2` can play media automatically, go fullscreen, play protected (DRM) media, copy to the clipboard and use passkeys, as they could in a browser tab, whatever site they come from. By default, pages from other sites can't use features that need the user's permission, such as the camera, the microphone or the location.

To change which features pages from other sites can use, edit `Uno.UI.FeatureConfiguration.WebView2.PermissionsPolicy` during application startup, before any `WebView2` is created or shown. For example, this stops pages from other sites from playing media automatically and lets pages from `https://example.com` use the camera:

```csharp
public App()
{
    Uno.UI.FeatureConfiguration.WebView2.PermissionsPolicy.Remove("autoplay");
    Uno.UI.FeatureConfiguration.WebView2.PermissionsPolicy.Add("camera https://example.com");
    this.InitializeComponent();
}
```

Each entry is a [Permissions Policy](https://developer.mozilla.org/en-US/docs/Web/HTTP/Guides/Permissions_Policy) directive in the syntax of the [`allow` attribute](https://developer.mozilla.org/en-US/docs/Web/HTML/Reference/Elements/iframe#allow) (`feature allowlist`), not that of the `Permissions-Policy` header (`feature=(allowlist)`). The entries are written to the `allow` attribute of the `<iframe>` that shows the web content when a `WebView2` applies its template:

- By default, the list holds `autoplay`, `fullscreen`, `encrypted-media`, `clipboard-write`, `publickey-credentials-get` and `publickey-credentials-create`.
- `publickey-credentials-get` lets pages sign in with a passkey, and `publickey-credentials-create` lets them create one. Chromium and Firefox support both in a frame from another site (creating a passkey there since Chrome 123 and Firefox 123), and creating one there also needs a click in that page. Safari lets a page from another site sign in with a passkey, but never lets it create one: WebKit only creates passkeys in a document that's same-origin with the pages that contain it.
- A feature name alone applies to every page the web view shows, including any site its links and redirects lead to.
- A feature name followed by an allowlist, such as `camera https://example.com`, is written as is.
- A later entry for a feature replaces an earlier one, so adding `autoplay 'none'` overrides the default `autoplay` entry and blocks autoplay for every page.
- A feature without an entry gets the browser's default, which for most features lets pages from the app's own origin use it, such as content shown with `NavigateToString`.
- When `fullscreen` applies to every page, it's written as the `<iframe>`'s `allowfullscreen` attribute, which browsers read as `fullscreen *`.
- If the app's server sends a `Permissions-Policy` header that lists a feature, the header's allowlist for it must also include the origins of the pages it's passed to, for example `camera=(self "https://example.com")`. A feature that the header limits to `self` can't be passed to pages from other sites. Features the header doesn't list aren't affected.
- The setting has no effect on other targets.

> [!IMPORTANT]
> Chromium and Firefox show and remember a permission request from these pages as a request from the app's own origin. If the user already allowed the app to use a feature, such as the camera, a page that the feature is passed to can use it without being asked. For features that need the user's permission, list the origins that may use them, such as `camera https://example.com`, rather than the feature name alone.

## Executing JavaScript

When a page is loaded inside the `WebView2` control, you can execute custom JavaScript code. To do this, call the `ExecuteScriptAsync` method:

```csharp
webView.NavigateToString("<div id='test' style='width: 10px; height: 10px; background-color: blue;'></div>");
// Renders a blue <div>

await webView.ExecuteScriptAsync("document.getElementById('test').style.backgroundColor = 'red';");
// The <div> is now red.
```

The method can also return a string result, with returned values being JSON-encoded:

```csharp
await webView.ExecuteScriptAsync("1 + 1"); // Returns a string containing 2
await webView.ExecuteScriptAsync($"(1 + 1).toString()"); // Returns a string containing "2"
await webView.ExecuteScriptAsync("eval({'test': 1})"); // Returns a string containing {"test":1}
```

## JavaScript to C# communication

`WebView2` enables sending web messages from JavaScript to C# on all supported targets. In your web page, include code that sends a message to the `WebView2` control if available. Since Uno Platform runs on multiple targets, you need to use the correct approach for each. We recommend creating a reusable function like the following:

```javascript
function postWebViewMessage(message){
    try{
        if (window.hasOwnProperty("chrome") && typeof chrome.webview !== 'undefined') {
            // Windows
            chrome.webview.postMessage(message);
        } else if (window.hasOwnProperty("unoWebView")) {
            // Android
            unoWebView.postMessage(JSON.stringify(message));
        } else if (window.hasOwnProperty("webkit") && typeof webkit.messageHandlers !== 'undefined') {
            // iOS and macOS
            webkit.messageHandlers.unoWebView.postMessage(JSON.stringify(message));
        }
    }
    catch (ex){
        alert("Error occurred: " + ex);
    }
}

// Usage:
postWebViewMessage("hello world");
postWebViewMessage({"some": ['values',"in","json",1]});
```

> **Note:** Make sure not to omit the `JSON.stringify` calls for Android, iOS, and macOS as seen in the snippet above, as they are crucial to transfer data correctly.

To receive the message in C#, subscribe to the `WebMessageReceived` event:

```csharp
webView.WebMessageReceived += (s, e) =>
{
    Debug.WriteLine(e.WebMessageAsJson);
};
```

The `WebMessageAsJson` property contains a JSON-encoded string of the data passed to `postWebViewMessage` above.

## Navigating to web content in the application package

To load local web content bundled with the application, you can use the `SetVirtualHostNameToFolderMapping` method. This allows you to set a virtual hostname that maps to a folder within the package, from which the web content will be loaded:

```csharp
await webView.EnsureCoreWebView2Async();
webView.CoreWebView2.SetVirtualHostNameToFolderMapping(
    "UnoNativeAssets",
    "WebContent",
    CoreWebView2HostResourceAccessKind.Allow);
webView.CoreWebView2.Navigate("http://UnoNativeAssets/index.html");
```

This will navigate to the `index.html` file stored in the `WebContent` folder. This folder must be included in a platform-specific location on each platform:

- On Windows, it should be directly in the root of the `YourApp.Windows` project and all its contents should be set to `Content` build action
- On iOS, it should be inside the `Resources` folder and all its contents should be set to `BundleResource` build action
- On Android, it should be inside the `Assets` folder and all its contents should be set to `AndroidAsset` build action

To avoid duplication, you can put the files in a non-project-specific location and add them via linking, e.g.:

```xml
<BundleResource Include="..\LinkedFiles\WebContent\css\site.css" Link="iOS\Resources\WebContent\css\site.css" />
```

The web files can reference each other in a relative path fashion, for example, the following HTML file:

```html
<html>
<head>
    <script src="js/site.js" type="text/javascript"></script>
</head>
<body>
    ...
</body>
</html>
```

Is referencing a `site.js` file inside the `js` subfolder.

## Enabling native developer tools

Set `Uno.UI.FeatureConfiguration.WebView2.EnableDevTools` during application startup, before any `WebView2` is materialized, to enable the platform-native developer tools for the underlying web engine:

```csharp
public App()
{
    Uno.UI.FeatureConfiguration.WebView2.EnableDevTools = true;
    this.InitializeComponent();
}
```

The flag defaults to `false`.

| Platform | What it enables | How to open |
| ---------- | ----------------- | ------------- |
| **Windows / Linux (Skia)** | Chromium DevTools | Right-click inside the WebView and choose **Inspect**, or press <kbd>F12</kbd>. |
| **iOS / macOS** | Safari Web Inspector against the `WKWebView` (iOS 16.4+, macOS 13.3+) | In Safari, enable the **Develop** menu, then pick the device → page. See Apple's [Inspecting iOS](https://developer.apple.com/documentation/safari-developer-tools/inspecting-ios) guide. |
| **Android** | Chrome DevTools remote debugging | Open `chrome://inspect` in desktop Chrome with the device connected. |
| **WebAssembly** | N/A | Use the host browser's developer tools (<kbd>F12</kbd>). |

> [!IMPORTANT]
> On Apple platforms the OS gates inspection to apps signed with the get-task-allow entitlement (DEBUG / development builds). Setting the flag in a RELEASE build has no visible effect.

## Customizing the WebView2 environment (Windows)

On Windows (Skia Desktop) the `WebView2` is backed by the Microsoft Edge WebView2 runtime. A couple of environment-level options can be configured through `Uno.UI.FeatureConfiguration.WebView2` during application startup, before any `WebView2` is materialized. These are Windows-only and have no effect on other targets or on the Windows App SDK target (use `CoreWebView2EnvironmentOptions` directly there).

### Single sign-on with the OS primary account

Set `AllowSingleSignOnUsingOSPrimaryAccount` to `true` to let the `WebView2` use the OS primary account (for example, the Microsoft Entra ID / Azure AD account the user is signed into Windows with) for single sign-on against supporting resources:

```csharp
public App()
{
    Uno.UI.FeatureConfiguration.WebView2.AllowSingleSignOnUsingOSPrimaryAccount = true;
    this.InitializeComponent();
}
```

> [!NOTE]
> In a heavily managed environment the flag is necessary but may not be sufficient: device-registration state and administrator policy can still gate Entra ID SSO. Confirm with the environment's administrators that WebView2 AAD SSO is permitted.

### Additional browser arguments

Set `AdditionalBrowserArguments` to pass extra command-line switches (such as proxy configuration or Chromium feature flags) to the underlying browser process, which is often required in locked-down environments:

```csharp
public App()
{
    Uno.UI.FeatureConfiguration.WebView2.AdditionalBrowserArguments = "--proxy-server=http://proxy.example:8080";
    this.InitializeComponent();
}
```

## Querying the environment and the profile (Windows)

On Windows (Skia Desktop) a subset of `CoreWebView2Environment` and `CoreWebView2Profile` is implemented. On every other target these members throw `NotImplementedException`, as they did before.

> [!NOTE]
> This requires .NET 10 or later. An app targeting .NET 9 keeps the previous `NotImplementedException` behavior for all of the members below.

### Which browser is installed

`CoreWebView2Environment.GetAvailableBrowserVersionString` and `CompareBrowserVersionString` are static and need no `WebView2` at all, so they can be used as a preflight check before showing any web content:

```csharp
try
{
    var version = CoreWebView2Environment.GetAvailableBrowserVersionString();
    var isRecentEnough = CoreWebView2Environment.CompareBrowserVersionString(version, "110.0.0.0") >= 0;
}
catch (FileNotFoundException)
{
    // No WebView2 Runtime is installed.
}
```

Passing a `browserExecutableFolder` is authoritative: if no browser is found there, the call fails rather than falling back to the installed one. The version string carries a channel suffix on non-stable channels (for example `120.0.2210.91 beta`), so parse only the leading token. Note that these are static members, resolved through the Skia host — call them after the application host has started.

The overload taking `CoreWebView2EnvironmentOptions` is **not** implemented, because that options type is itself unimplemented and could not be honored.

### Environment and profile of a running WebView2

`CoreWebView2.Environment`, `CoreWebView2.Profile` and `CoreWebView2.BrowserProcessId` become available once the WebView is initialized:

```csharp
await webView.EnsureCoreWebView2Async();

var environment = webView.CoreWebView2.Environment;
// environment.BrowserVersionString, environment.UserDataFolder, environment.FailureReportFolderPath
// environment.GetProcessInfos() returns a snapshot of the browser, renderer and GPU processes.

var profile = webView.CoreWebView2.Profile;
// profile.ProfileName, profile.ProfilePath, profile.IsInPrivateModeEnabled,
// profile.DefaultDownloadFolderPath, profile.PreferredColorScheme
```

`FailureReportFolderPath` is created lazily by the browser, so the directory may not exist yet.

> [!NOTE]
> `ProfileName` is currently always empty on Windows. Uno creates the WebView without controller options, so no profile name is requested — the profile still resolves to the default one, and `ProfilePath` (a directory under `UserDataFolder`) is the reliable way to identify it.

### Clearing browsing data

`ClearBrowsingDataAsync` removes stored state for the profile, which is what a sign-out flow usually needs:

```csharp
// Everything the profile holds.
await webView.CoreWebView2.Profile.ClearBrowsingDataAsync();

// Just cookies. AllSite and AllProfile include cookies too.
await webView.CoreWebView2.Profile.ClearBrowsingDataAsync(CoreWebView2BrowsingDataKinds.Cookies);

// Only what was created in the last hour.
await webView.CoreWebView2.Profile.ClearBrowsingDataAsync(
    CoreWebView2BrowsingDataKinds.Cookies,
    DateTimeOffset.UtcNow.AddHours(-1),
    DateTimeOffset.UtcNow);
```

Clearing a large profile can take several seconds and the displayed content may reload underneath. `CoreWebView2CookieManager` is not implemented, so reading cookies or deleting an individual cookie by name is not available — only bulk clearing.

## Linux specifics

In order to use WebView2 on Linux, you'll need to install `libwebkit2gtk` and `libgtk3-0`:

- On Ubuntu 22.04:

  ```bash
  sudo apt install libwebkit2gtk-4.0-37
  ```

- On Ubuntu 24.04:

  ```bash
  sudo apt install libgtk-3-0 libwebkit2gtk-4.1-dev
  ```

It's overall preferable to use libwebkit2gtk 4.1 whenever possible in order to get http headers support, if your environment allows for it.

### Wayland support

When running on a Wayland environment, the `WebView` control requires the environment variable `GDK_BACKEND` to be set to `x11` to function correctly.

```bash
export GDK_BACKEND=x11
dotnet run
```

## WebResourceRequested

The `WebResourceRequested` event allows you to intercept and modify HTTP requests made by the WebView. This is useful for scenarios like injecting custom headers, implementing authentication, or modifying request/response content.

### Basic usage

To use `WebResourceRequested`, you must first add a filter specifying which URLs should trigger the event, then subscribe to the event:

```csharp
await webView.EnsureCoreWebView2Async();

// Add a filter for all requests
webView.CoreWebView2.AddWebResourceRequestedFilter(
    "*", 
    CoreWebView2WebResourceContext.All,
    CoreWebView2WebResourceRequestSourceKinds.All);

// Subscribe to the event
webView.CoreWebView2.WebResourceRequested += (sender, args) =>
{
    // Access request information
    var uri = args.Request.Uri;
    var method = args.Request.Method;
    
    // Modify headers
    args.Request.Headers.SetHeader("Authorization", "Bearer my-token");
    args.Request.Headers.SetHeader("X-Custom-Header", "custom-value");
    
    // Optionally provide a custom response
    // args.Response = new CoreWebView2WebResourceResponse(...);
};
```

### Filter parameters

The `AddWebResourceRequestedFilter` method accepts three parameters:

- **uri**: A URI pattern with wildcard support (e.g., `"*"` for all URLs, `"https://api.example.com/*"` for specific domains)
- **resourceContext**: The type of resource to filter (`All`, `Document`, `Image`, `Script`, etc.)
- **requestSourceKinds**: The source of requests to filter (`All`, `Document`, etc.)

### Platform limitations

> [!IMPORTANT]
> `WebResourceRequested` has significant platform-specific limitations. Review the table below to understand what is supported on each platform.

| Platform | Support Level | Header Read | Header Modify | Custom Response | Notes |
| ---------- | -------------- | ------------- | --------------- | ----------------- | ------- |
| **Windows (Win32/WinAppSDK)** | ✅ Full | ✅ | ✅ | ✅ | Full WebView2 support |
| **Android** | ⚠️ Partial | ✅ | ⚠️ | ✅ | Header modification requires re-fetching the resource with HttpClient (only safe for GET/HEAD requests). Session cookies are automatically synchronized. POST request bodies cannot be reliably re-fetched and are not reissued by the implementation, so header changes for POST requests are unsupported. |
| **iOS** | ⚠️ Limited | ✅ | ⚠️ | ❌ | Navigation request headers cannot be modified. However, JavaScript-initiated requests (`fetch`/`XMLHttpRequest`) support custom header injection. Only fires for main document navigation, not sub-resources. |
| **macOS** | ⚠️ Limited | ✅ | ⚠️ | ❌ | Header injection is supported for new requests only. Cannot modify existing request headers. |
| **WebAssembly** | ⚠️ Limited | ✅ | ⚠️ | ❌ | Only `fetch`/`XMLHttpRequest` requests can be intercepted. Standard HTML elements (`img`, `script`, `link`, etc.) cannot have headers modified. Same-origin policy and CORS restrictions apply. May miss requests made during initial page load. |
| **Linux (X11)** | ❌ None | ❌ | ❌ | ❌ | Not implemented. |

### Platform-specific behavior

#### iOS/macOS (WKWebView)

The implementation uses two mechanisms:

1. **Navigation interception**: Fires `WebResourceRequested` for main document navigation (read-only headers)
2. **JavaScript injection**: Automatically injects a script that overrides `window.fetch()` and `XMLHttpRequest.prototype` to apply custom headers to AJAX requests

This means you can inject authentication tokens into API calls made via JavaScript:

```csharp
webView.CoreWebView2.WebResourceRequested += (sender, args) =>
{
    // This will be applied to fetch() and XMLHttpRequest calls
    args.Request.Headers.SetHeader("Authorization", "Bearer my-token");
};
```

#### Android

When headers are modified, the resource is re-fetched using `HttpClient`. The implementation includes:

- **Cookie synchronization**: Session cookies from the WebView are automatically included in re-fetched requests
- **Set-Cookie handling**: Response cookies are synchronized back to the WebView's `CookieManager`

This ensures authenticated sessions work correctly when using `WebResourceRequested`.

#### WebAssembly

For HTML element requests that cannot be intercepted:

- Use Service Workers for more comprehensive request interception
- Proxy requests through your server
- Use JavaScript-based loading for resources that need custom headers

## Accessing the underlying native control

In some advanced scenarios, you may need to access the platform-specific native web view control directly — for example, to configure settings not exposed by the Uno Platform abstraction.

The `WebView2` control template contains a single `ContentPresenter` named `WebViewTemplateRoot`. Each platform sets the `Content` of this presenter to its native web view control. You can retrieve it using `VisualTreeHelper`:

```csharp
await myWebView.EnsureCoreWebView2Async();

var presenter = (ContentPresenter)VisualTreeHelper.GetChild(myWebView, 0);
var nativeControl = presenter.Content;
```

The type of `nativeControl` varies per platform:

| Platform | Native Control Type | Notes |
| ---------- | ------------------- | ------- |
| **Android** | `Android.Webkit.WebView` | Standard Android WebView |
| **iOS** | `WebKit.WKWebView` | Via `UnoWKWebView`, which extends `WKWebView` |
| **macOS (Skia)** | `MacOSNativeWebView` | Internal wrapper using native WebKit via P/Invoke |
| **Windows (Win32/Skia)** | N/A | Uses a native HWND; not directly accessible via `Content` |
| **Linux (X11)** | N/A | Uses a GTK `WebKit.WebView` hosted in a separate window |
| **WebAssembly** | `BrowserHtmlElement` | An HTML `<iframe>` element |

### Example: Configuring the native Android WebView

```csharp
#if __ANDROID__
await myWebView.EnsureCoreWebView2Async();

var presenter = (ContentPresenter)VisualTreeHelper.GetChild(myWebView, 0);

if (presenter.Content is Android.Webkit.WebView androidWebView)
{
    // Access native Android WebView settings
    androidWebView.Settings.BuiltInZoomControls = true;
    androidWebView.Settings.DisplayZoomControls = false;
}
#endif
```

### Example: Configuring the native iOS WKWebView

```csharp
#if __IOS__
await myWebView.EnsureCoreWebView2Async();

var presenter = (ContentPresenter)VisualTreeHelper.GetChild(myWebView, 0);

if (presenter.Content is WebKit.WKWebView wkWebView)
{
    // Access native WKWebView configuration
    wkWebView.AllowsBackForwardNavigationGestures = true;
}
#endif
```

> [!NOTE]
> The native control is only available after calling `EnsureCoreWebView2Async()` and the control template has been applied. The internal types and access patterns may change in future releases.

## WinAppSDK Specifics

When using the WebView2 and running on WinAppSDK, make sure to create an `x64` or `ARM64` configuration:

- In the Visual Studio configuration manager, create an `x64` or `ARM64` solution configuration
- Assign it to the Uno Platform project
- Debug your application using the configuration relevant to your current environment

## Windows Specifics

`WebView2Aot` is the only backend on Windows, and is required in order to use WebView2 with [Native AOT](xref:Uno.Features.NativeAOT). Uno 6.7 also shipped a `Microsoft.Web.WebView2` backend, selectable through the `UNO_WEBVIEW2_BACKEND` environment variable; that backend was removed in Uno 7.0 — `WebView2Aot` is used regardless of the variable's value, and setting it to anything other than `webview2aot` logs a warning instead of switching backends.

If you encounter issues with the WebView2 control on Windows, please file an issue.
