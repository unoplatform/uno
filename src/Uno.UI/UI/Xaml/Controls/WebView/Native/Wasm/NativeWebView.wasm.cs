#nullable enable

using System;
using System.Collections.Concurrent;
using System.Net.Http;
using System.Runtime.InteropServices.JavaScript;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Web.WebView2.Core;
using Uno.UI;
using Uno.UI.Xaml.Controls;
using Windows.Storage;
using Windows.Storage.Helpers;
using static __Microsoft.UI.Xaml.Controls.NativeWebView;

#if WASM_SKIA
using ElementId = System.String;
#else
using ElementId = System.IntPtr;
#endif

namespace Microsoft.UI.Xaml.Controls;

internal partial class NativeWebView : ICleanableNativeWebView, ISupportsClose
{
	private readonly CoreWebView2 _coreWebView;
	private readonly ElementId _elementId;
	private readonly Action _removeElement;
	private bool _isDisposed;
	private static readonly ConcurrentDictionary<ElementId, NativeWebView> _elementIdToNativeWebView = new();

	/// <param name="removeElement">Removes the iframe from the page when the WebView2 is closed or retemplated.</param>
	public NativeWebView(CoreWebView2 coreWebView, ElementId elementId, Action removeElement)
	{
		NativeMethods.BuildImports(
#if WASM_SKIA
			"Uno.UI.Runtime.WebAssembly.Browser"
#else
			"Uno.UI"
#endif
			);
		_coreWebView = coreWebView;
		_elementId = elementId;
		_removeElement = removeElement;

		if (FeatureConfiguration.WebView2.Credentialless ?? Uno.Foundation.WebAssemblyThreading.IsThreadingEnabled)
		{
			NativeMethods.EnableCredentialless(elementId);
		}

		NativeMethods.InitializeStyling(elementId);
		NativeMethods.SetupEvents(elementId);
	}

	[JSExport]
	internal static bool DispatchNewWindowRequested(ElementId elementId, string targetUrl, string refererUrl)
	{
		if (_elementIdToNativeWebView.TryGetValue(elementId, out var nativeWebView))
		{
			Uri refererUri;
			if (string.IsNullOrEmpty(refererUrl) || !Uri.TryCreate(refererUrl, UriKind.Absolute, out refererUri!))
			{
				refererUri = CoreWebView2.BlankUri;
			}

			nativeWebView._coreWebView.RaiseNewWindowRequested(
				targetUrl,
				refererUri,
				out bool handled);

			return handled;
		}

		return false;
	}

	[JSExport]
	internal static Task<bool> DispatchNewWindowRequestedAsync(ElementId elementId, string targetUrl, string refererUrl)
		=> Task.FromResult(DispatchNewWindowRequested(elementId, targetUrl, refererUrl));

	[JSExport]
	internal static void DispatchLoadEvent(ElementId elementId, string? absoluteUrl)
	{
		if (_elementIdToNativeWebView.TryGetValue(elementId, out var nativeWebView))
		{
			nativeWebView.OnNavigationCompleted(nativeWebView._coreWebView, absoluteUrl);
		}
	}

	[JSExport]
	internal static Task DispatchLoadEventAsync(ElementId elementId, string? absoluteUrl)
	{
		DispatchLoadEvent(elementId, absoluteUrl);

		return Task.CompletedTask;
	}

	public string DocumentTitle => NativeMethods.GetDocumentTitle(_elementId) ?? "";

	private void OnNavigationCompleted(object sender, string? absoluteUrl)
	{
		if (_coreWebView is null)
		{
			return;
		}

		var uriString = string.IsNullOrEmpty(absoluteUrl) ? NativeMethods.GetAttribute(_elementId, "src") : absoluteUrl;
		Uri uri = CoreWebView2.BlankUri;

		// As in WinUI, a NavigateToString page is reported as about:blank, rather than as the iframe's about:srcdoc.
		if (!string.IsNullOrEmpty(uriString) && uriString != "about:srcdoc")
		{
			uri = new Uri(uriString);
		}

		_coreWebView.OnDocumentTitleChanged();
		_coreWebView.RaiseNavigationCompleted(uri, true, 200, CoreWebView2WebErrorStatus.Unknown);
	}

	public async Task<string?> ExecuteScriptAsync(string script, CancellationToken token)
	{
		await Task.Yield();

		// A script still waiting when the WebView2 is closed, or retemplated, completes with an empty string, as WinUI's code
		// returns once the browser is gone.
		if (_isDisposed)
		{
			return "";
		}

		var result = NativeMethods.ExecuteScript(_elementId, script);

		// String needs to be wrapped in quotes to match Windows behavior
		return $"\"{result?.Replace("\"", "\\\"")}\"";
	}

	public Task<string?> InvokeScriptAsync(string script, string[]? arguments, CancellationToken token) =>
		throw new NotSupportedException("InvokeScriptAsync with arguments is not yet supported on this platform.");

	private void ScheduleNavigationStarting(string? url, Action loadAction)
	{
		_ = _coreWebView.Owner.Dispatcher.RunAsync(global::Windows.UI.Core.CoreDispatcherPriority.High, () =>
		{
			if (_isDisposed)
			{
				return;
			}

			_coreWebView.RaiseNavigationStarting(url, out var cancel);

			// A NavigationStarting handler may have closed the WebView2.
			if (!cancel && !_isDisposed)
			{
				loadAction?.Invoke();
			}
		});
	}

	public void ProcessNavigation(Uri uri)
	{
		var uriString = uri.OriginalString;

		// Handle virtual host mapping for local assets
		if (!string.IsNullOrEmpty(uri.Host) &&
			_coreWebView.HostToFolderMap.TryGetValue(uri.Host.ToLowerInvariant(), out var folderName))
		{
			var relativePath = uri.AbsolutePath.TrimStart('/');
			var mappedPath = $"{folderName.TrimEnd('/')}/{relativePath}";

			if (!string.IsNullOrEmpty(relativePath))
			{
				var packageBase = NativeMethods.GetPackageBase();
				uriString = $"{packageBase.TrimEnd('/')}/{mappedPath.TrimStart('/')}";

				if (!string.IsNullOrEmpty(uri.Query))
				{
					uriString += uri.Query;
				}
				if (!string.IsNullOrEmpty(uri.Fragment))
				{
					uriString += uri.Fragment;
				}
			}
		}

		ScheduleNavigationStarting(uriString, () => NativeMethods.Navigate(_elementId, uriString));
		OnNavigationCompleted(this, null);
	}

	public void ProcessNavigation(string html)
	{
		ScheduleNavigationStarting(null, () => NativeMethods.NavigateToString(_elementId, html));
		OnNavigationCompleted(this, null);
	}

	public void ProcessNavigation(HttpRequestMessage httpRequestMessage)
	{
	}

	public void Reload() => NativeMethods.Reload(_elementId);

	public void Stop() => NativeMethods.Stop(_elementId);

	public void GoBack() => NativeMethods.GoBack(_elementId);

	public void GoForward() => NativeMethods.GoForward(_elementId);

	public void SetScrollingEnabled(bool isScrollingEnabled) { }

	void ISupportsClose.Close() => Dispose();

	public void Dispose()
	{
		if (_isDisposed)
		{
			return;
		}

		_isDisposed = true;
		_elementIdToNativeWebView.TryRemove(_elementId, out _);

		try
		{
			NativeMethods.CleanupEvents(_elementId);
		}
		finally
		{
			_removeElement();
		}
	}

	public void OnLoaded()
	{
		_elementIdToNativeWebView.TryAdd(_elementId, this);
		NativeMethods.SetupEvents(_elementId);

		// The frame may already show a document, as after a reparent, so report its URL rather than the src attribute's.
		DispatchLoadEvent(_elementId, NativeMethods.GetCurrentUrl(_elementId));
	}

	public void OnUnloaded()
	{
		NativeMethods.CleanupEvents(_elementId);
		_elementIdToNativeWebView.TryRemove(_elementId, out var _);
	}
}
