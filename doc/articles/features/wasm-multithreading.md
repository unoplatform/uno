---
uid: Uno.Features.WasmMultithreading
---

# WebAssembly Multithreading

> [!WARNING]
> Uno Platform supports WebAssembly multithreading, but the underlying .NET feature is still in [preview](https://github.com/dotnet/runtime/blob/main/src/mono/wasm/features.md#multi-threading). Its behavior and its APIs may change between .NET releases, and it is not recommended for production apps yet.

By default, a WebAssembly app runs all of its managed code on the browser's main thread. With multithreading enabled, the .NET runtime uses [web workers](https://developer.mozilla.org/docs/Web/API/Web_Workers_API) and shared memory to run managed threads: `Task.Run`, `Thread`, the thread pool, and blocking synchronization primitives behave as they do on the other targets, and the UI is rendered away from the thread that runs the app's code.

## Enabling multithreading

> [!IMPORTANT]
> Multithreading is supported on `net10.0-browserwasm` only for now. It does not work on `net11.0-browserwasm` at this time.

To create a new app with multithreading enabled, pass the `--wasm-multi-threading` option to the [`unoapp` template](xref:Uno.GetStarted.dotnet-new):

```bash
dotnet new unoapp -o MyApp --wasm-multi-threading
```

In an existing app, add the `WasmMultithreading` [Uno Feature](xref:Uno.Features.Uno.Sdk#uno-platform-features) to the app's project:

```xml
<UnoFeatures>
  WasmMultithreading;
</UnoFeatures>
```

The feature only applies to the WebAssembly target, so it can be listed in a project that also builds for other platforms. The `Uno.Sdk` then sets the `WasmEnableThreads` property for that target. On `net11.0-browserwasm`, the app still builds with multithreading enabled, but does not work at this time, and the build reports the [UNOB0038](xref:Build.Solution.error-codes#unob0038-webassembly-multithreading-does-not-work-on-this-target-framework-yet) warning.

To turn multithreading off without removing the feature, for a target framework or for a single build, set `WasmEnableThreads` to `false`:

```bash
dotnet publish -c Release -f net10.0-browserwasm -p:WasmEnableThreads=false
```

The `wasm-tools` workload of the targeted .NET version must be installed, as the runtime is relinked for threading.

When multithreading is enabled, the Uno Platform build also:

- deploys the script of the render worker (`render-worker.js`) next to the app;
- sets `MONO_INTERPRETER_OPTIONS=-ssa`, which turns off SSA optimizations of the .NET interpreter that hang multithreaded apps on .NET 10 (see [dotnet/runtime#122529](https://github.com/dotnet/runtime/issues/122529)).

## Serving the app

Threads rely on [`SharedArrayBuffer`](https://developer.mozilla.org/docs/Web/JavaScript/Reference/Global_Objects/SharedArrayBuffer), which browsers only expose to pages that are **cross-origin isolated**. The server must send these two headers with the app's page, including when it is served locally:

```text
Cross-Origin-Opener-Policy: same-origin
Cross-Origin-Embedder-Policy: require-corp
```

The page must also be served from a secure context, meaning HTTPS or `localhost`.

To validate the setup, evaluate `crossOriginIsolated` in the console of the browser's developer tools. It must return `true`.

With ASP.NET Core, the headers can be added with a middleware placed before the one that serves the app's files:

```csharp
app.Use(async (context, next) =>
{
    context.Response.Headers["Cross-Origin-Opener-Policy"] = "same-origin";
    context.Response.Headers["Cross-Origin-Embedder-Policy"] = "require-corp";
    await next();
});
```

See [Hosting a WebAssembly app](xref:Uno.Development.HostWebAssemblyApp) for the other hosting options. Each of them has its own way of declaring response headers.

> [!NOTE]
> Cross-origin isolation applies to everything the page loads. An image, a script, a font or a frame coming from another origin is blocked unless that origin allows it, either with a `Cross-Origin-Resource-Policy` header or through CORS. Content hosted with the app is not affected.

## Threading model

A multithreaded Uno Platform app uses the following threads:

| Thread | Role |
| ------ | ---- |
| Browser main thread | Owns the DOM and runs JavaScript. It does not run the app's managed code. |
| Deputy thread | The managed UI thread. It runs `Main`, the dispatcher, the XAML and layout code, and the app's event handlers. |
| Render worker | A dedicated worker that owns the WebGL context and draws the frames. |
| Thread pool | Regular managed threads, used by `Task.Run`, timers and `async` continuations that do not capture the UI context. |

The **deputy thread** is the "UI thread" from the app's point of view: `DispatcherQueue.GetForCurrentThread()` returns the UI dispatcher there, and UI objects must be used from it. It is a worker, so it has no direct access to the DOM. Every interaction with the browser goes through the main thread.

A long operation on the deputy thread delays layout and input handling, as it does on the other targets. Rendering and the browser itself stay responsive, as they run on other threads.

### Blocking mode

Uno Platform uses the default blocking mode of the .NET runtime, `PreventSynchronousJSExport`. It determines how managed code and JavaScript can call each other:

- **JavaScript to C#, from the browser main thread:** only `[JSExport]` methods that return a `Task` can be called. They return a `Promise` to JavaScript. Calling a synchronous `[JSExport]` method throws `Cannot call synchronous C# methods.`
- **C# to JavaScript, from the deputy thread:** a `[JSImport]` method that returns `void` or a value runs on the browser main thread, and the deputy thread **blocks** until it completes. A `[JSImport]` method that returns a `Task` is posted to the main thread and does not block.
- **Blocking waits:** `Task.Wait()`, `lock` and the other blocking primitives are allowed on the deputy thread and on the thread pool, since the browser main thread never runs managed code. Blocking the deputy thread still freezes the app's UI.

Prefer `Task`-returning imports for calls that do not need an answer right away. Each synchronous import makes the deputy thread wait for the main thread, which takes longer when the browser is busy.

### Conditional `JSExport`

Since JavaScript cannot call a synchronous `[JSExport]` method in a multithreaded app, and an asynchronous one costs more in a single-threaded app, code that supports both modes exposes the two versions and picks one at run time:

```csharp
[JSExport]
internal static bool OnKeyDown(string key)
    => HandleKey(key);

[JSExport]
internal static Task<bool> OnKeyDownAsync(string key)
    => Task.FromResult(HandleKey(key));
```

```javascript
function onKeyDown(evt) {
    if (isThreadingEnabled) {
        // The answer arrives once the event has been dispatched: it is too late to call preventDefault().
        exports.OnKeyDownAsync(evt.key);
    } else if (exports.OnKeyDown(evt.key)) {
        evt.preventDefault();
    }
}
```

On the managed side, `WebAssemblyThreadingHelper.IsThreadingEnabled` (in `Uno.UI.Helpers`) tells which mode the app runs in: it returns `true` in the browser with multithreading enabled, and `false` everywhere else. Pass its value to the JavaScript code when setting it up.

This pattern has limitations:

- **No synchronous answer.** The browser needs some answers before the event handler returns, such as `preventDefault()`, the return value of `window.open()` or the `dropEffect` of a drag operation. The asynchronous version cannot provide them: the JavaScript code has to choose a default first, and correct it once the `Promise` completes when that is possible.
- **Ordering.** Asynchronous calls are queued to the deputy thread. They run in the order they were made, but the page keeps running in the meantime, so the state read by the managed code may be newer than the event it is handling.
- **Errors.** A failure rejects the `Promise` instead of throwing in the caller. Add a `catch` handler where the JavaScript code needs to react to it.
- **Two code paths.** An app that only runs in one mode needs a single version. Code that supports both modes, which is mostly the case of libraries, has to keep the two versions in sync and to test each mode.

## Limitations

### Rendering

- Only WebGL rendering is available. The software renderer and the [WebGPU rendering backend](xref:uno.features.renderer.webgpu) are not supported, and there is no fallback: the app stays blank when a WebGL context cannot be created or when software rendering is forced.

### Input

- Every keyboard event that reaches the document is canceled before the managed code can tell if it handled it. Browser shortcuts such as reload, find or keyboard zoom do not work while the app has the focus, and native inputs hosted in the app may not receive typed text.
- Pointer and wheel events are canceled the same way. When browser zoom is enabled, <kbd>Ctrl</kbd> + wheel always zooms the page, even if the app handles it as well.
- The negotiation between a native scrollable element and the app's scrolling answers one event late, as does the `dropEffect` of a drag-and-drop operation.

### WebView2

- Cross-origin isolation blocks a frame that shows a page from another origin, unless that page sends the matching `Cross-Origin-Resource-Policy` and `Cross-Origin-Embedder-Policy` headers. Most sites do not.
- To work around it, `WebView2` uses a [credentialless frame](https://developer.mozilla.org/docs/Web/Security/IFrame_credentialless) by default when multithreading is enabled. The page then loads without its cookies and storage, so it behaves as a logged-out session.
- Credentialless frames are only supported by Chromium-based browsers. On the other browsers, such pages stay blocked.
- The default can be changed once, at startup, with `FeatureConfiguration.WebView2.Credentialless`: `false` never uses a credentialless frame, for content served with the required headers that needs its credentials, and `true` always uses one, including in single-threaded apps.
- `window.open()` always returns `null` to the page, as `NewWindowRequested` is raised asynchronously. When the event is not handled, the window is opened afterward, which a popup blocker may prevent.

### Authentication

Cross-origin isolation changes how the app can talk to an identity provider hosted on another origin:

- **Popup windows:** `Cross-Origin-Opener-Policy: same-origin` cuts the link between the app and a window showing another origin. Flows that open the sign-in page in a popup and wait for it to redirect or to post a message back, including the default mode of [`WebAuthenticationBroker`](xref:Uno.Features.WAB), cannot observe the result.
- **Frames:** a sign-in page shown in a frame, or in a `WebView2`, is blocked unless the identity provider sends the required headers. In a credentialless frame the page loads, but without the provider's cookies: single sign-on and silent token renewal do not work.

Use a flow that navigates the whole page to the identity provider and back to the app, or host the sign-in pages on the same origin as the app.
