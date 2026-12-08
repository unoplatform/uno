using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging;
using Microsoft.Web.WebView2.Core;
using Uno.Extensions;
using Uno.Logging;
using Uno.UI.Xaml.Controls;
using Windows.ApplicationModel;
using WebKit;

namespace Uno.UI.WebView.X11;

/// <summary>
/// Document-created scripts, web messaging and <c>DOMContentLoaded</c> through the shared <c>chrome.webview</c> bridge,
/// and virtual hosts served through a WebKitGTK URI scheme.
/// </summary>
/// <remarks>
/// The interfaces are implemented explicitly: they are internal to Uno.UI and this type is public.
/// <c>WebResourceRequested</c> is raised for virtual-host requests only, which are the ones this view serves itself.
/// </remarks>
public partial class X11NativeWebView :
	ISupportsDocumentCreatedScripts,
	ISupportsPostWebMessage,
	ISupportsDOMContentLoaded,
	ISupportsCustomSchemeVirtualHosts,
	ISupportsWebResourceRequested
{
	// Bridge messages share the legacy unoWebView channel; the prefix keeps them apart from what pages post directly.
	private const string BridgeMessagePrefix = "@@uno-webview/bridge:";

	// WebView2 raises CoreWebView2.WebMessageReceived for the top-level document only, and WebKitGTK does not report
	// the sending frame, so frames drop their messages before posting.
	private const string PostMessageFunction =
		"(function (m) { if (window.top === window) { window.webkit.messageHandlers.unoWebView.postMessage('" + BridgeMessagePrefix + "' + m); } })";

	private const int SoupMessageHeadersResponse = 1;

	private static readonly ConcurrentDictionary<IntPtr, WeakReference<X11NativeWebView>> _virtualHostViews = new();
	private static readonly HashSet<IntPtr> _schemeContexts = new();
	private static readonly URISchemeRequestCallback _uriSchemeRequestCallback = OnUriSchemeRequest;
	private static bool _hasWarnedAboutLegacyResponses;

	private readonly object _filtersGate = new();
	private readonly List<WebResourceFilter> _webResourceFilters = new();
	private ScriptBridge _scriptBridge = null!;
	private CustomSchemeResourceHandler _resourceHandler = null!;
	private EventHandler<CoreWebView2WebResourceRequestedEventArgs>? _webResourceRequested;

	[DllImport("libwebkit2gtk-4.1.so", CallingConvention = CallingConvention.Cdecl)]
	private static extern IntPtr webkit_uri_scheme_request_get_http_method(IntPtr request);

	[DllImport("libwebkit2gtk-4.1.so", CallingConvention = CallingConvention.Cdecl)]
	private static extern IntPtr webkit_uri_scheme_request_get_http_headers(IntPtr request);

	[DllImport("libwebkit2gtk-4.1.so", CallingConvention = CallingConvention.Cdecl)]
	private static extern IntPtr webkit_uri_scheme_request_get_http_body(IntPtr request);

	[DllImport("libwebkit2gtk-4.1.so", CallingConvention = CallingConvention.Cdecl)]
	private static extern IntPtr webkit_uri_scheme_response_new(IntPtr inputStream, long streamLength);

	[DllImport("libwebkit2gtk-4.1.so", CallingConvention = CallingConvention.Cdecl)]
	private static extern void webkit_uri_scheme_response_set_status(IntPtr response, uint statusCode, string? reasonPhrase);

	[DllImport("libwebkit2gtk-4.1.so", CallingConvention = CallingConvention.Cdecl)]
	private static extern void webkit_uri_scheme_response_set_content_type(IntPtr response, string contentType);

	[DllImport("libwebkit2gtk-4.1.so", CallingConvention = CallingConvention.Cdecl)]
	private static extern void webkit_uri_scheme_response_set_http_headers(IntPtr response, IntPtr headers);

	[DllImport("libwebkit2gtk-4.1.so", CallingConvention = CallingConvention.Cdecl)]
	private static extern void webkit_uri_scheme_request_finish_with_response(IntPtr request, IntPtr response);

	[DllImport("libsoup-3.0.so", CallingConvention = CallingConvention.Cdecl)]
	private static extern IntPtr soup_message_headers_new(int type);

	[DllImport("libsoup-3.0.so", CallingConvention = CallingConvention.Cdecl)]
	private static extern void soup_message_headers_iter_init(IntPtr iter, IntPtr headers);

	[DllImport("libsoup-3.0.so", CallingConvention = CallingConvention.Cdecl)]
	[return: MarshalAs(UnmanagedType.Bool)]
	private static extern bool soup_message_headers_iter_next(IntPtr iter, out IntPtr name, out IntPtr value);

	[DllImport("libglib-2.0.so.0", CallingConvention = CallingConvention.Cdecl)]
	private static extern IntPtr g_bytes_new(byte[] data, nuint size);

	[DllImport("libglib-2.0.so.0", CallingConvention = CallingConvention.Cdecl)]
	private static extern void g_bytes_unref(IntPtr bytes);

	[DllImport("libglib-2.0.so.0", CallingConvention = CallingConvention.Cdecl)]
	private static extern uint g_quark_from_string(string value);

	[DllImport("libglib-2.0.so.0", CallingConvention = CallingConvention.Cdecl)]
	private static extern IntPtr g_error_new_literal(uint domain, int code, string message);

	[DllImport("libglib-2.0.so.0", CallingConvention = CallingConvention.Cdecl)]
	private static extern void g_error_free(IntPtr error);

	[DllImport("libgobject-2.0.so.0", CallingConvention = CallingConvention.Cdecl)]
	private static extern void g_object_unref(IntPtr instance);

	[DllImport("libgio-2.0.so.0", CallingConvention = CallingConvention.Cdecl)]
	private static extern IntPtr g_memory_input_stream_new_from_bytes(IntPtr bytes);

	[DllImport("libgio-2.0.so.0", CallingConvention = CallingConvention.Cdecl)]
	[return: MarshalAs(UnmanagedType.Bool)]
	private static extern bool g_input_stream_read_all(IntPtr stream, byte[] buffer, nuint count, out nuint bytesRead, IntPtr cancellable, out IntPtr error);

	event EventHandler? ISupportsDOMContentLoaded.DOMContentLoaded
	{
		add => _scriptBridge.DOMContentLoaded += value;
		remove => _scriptBridge.DOMContentLoaded -= value;
	}

	event EventHandler<CoreWebView2WebResourceRequestedEventArgs>? ISupportsWebResourceRequested.WebResourceRequested
	{
		add => _webResourceRequested += value;
		remove => _webResourceRequested -= value;
	}

	Task<string> ISupportsDocumentCreatedScripts.AddScriptToExecuteOnDocumentCreatedAsync(string javaScript, CancellationToken ct)
		=> _scriptBridge.AddScriptToExecuteOnDocumentCreatedAsync(javaScript, ct);

	void ISupportsDocumentCreatedScripts.RemoveScriptToExecuteOnDocumentCreated(string id)
		=> _scriptBridge.RemoveScriptToExecuteOnDocumentCreated(id);

	void ISupportsPostWebMessage.PostWebMessageAsJson(string webMessageAsJson)
		=> _scriptBridge.PostWebMessageAsJson(webMessageAsJson);

	void ISupportsPostWebMessage.PostWebMessageAsString(string webMessageAsString)
		=> _scriptBridge.PostWebMessageAsString(webMessageAsString);

	void ISupportsCustomSchemeVirtualHosts.SetVirtualHostMap(WebViewVirtualHostMap map) => _resourceHandler.Map = map;

	void ISupportsWebResourceRequested.AddWebResourceRequestedFilter(string uri, CoreWebView2WebResourceContext resourceContext, CoreWebView2WebResourceRequestSourceKinds requestSourceKinds)
	{
		lock (_filtersGate)
		{
			_webResourceFilters.Add(new WebResourceFilter(uri, resourceContext, requestSourceKinds));
		}
	}

	void ISupportsWebResourceRequested.RemoveWebResourceRequestedFilter(string uri, CoreWebView2WebResourceContext resourceContext, CoreWebView2WebResourceRequestSourceKinds requestSourceKinds)
	{
		lock (_filtersGate)
		{
			_webResourceFilters.RemoveAll(f => f.Equals(uri, resourceContext, requestSourceKinds));
		}
	}

	private void InitializeScripting()
	{
		_scriptBridge = new ScriptBridge(this);
		_resourceHandler = new CustomSchemeResourceHandler(MatchesFilter, args => _webResourceRequested?.Invoke(this, args))
		{
			FolderBasePath = Package.Current.InstalledPath,
		};

		_scriptBridge.EnsureDocumentStartScriptsInstalled();
	}

	/// <summary>
	/// Registers the virtual host scheme with this view's web context, once per context. Runs on the GTK thread.
	/// </summary>
	private void RegisterVirtualHostView()
	{
		var context = _webview.Context;
		if (_schemeContexts.Add(context.Handle))
		{
			context.RegisterUriScheme(WebViewVirtualHostMap.NativeScheme, _uriSchemeRequestCallback);

			// Like https: a secure context (crypto.subtle, storage), and fetch/XHR between virtual hosts.
			context.SecurityManager.RegisterUriSchemeAsSecure(WebViewVirtualHostMap.NativeScheme);
			context.SecurityManager.RegisterUriSchemeAsCorsEnabled(WebViewVirtualHostMap.NativeScheme);
		}

		_virtualHostViews[_webview.Handle] = new WeakReference<X11NativeWebView>(this);
	}

	private void UnregisterVirtualHostView()
	{
		if (_webview is { } webview)
		{
			_virtualHostViews.TryRemove(webview.Handle, out _);
		}
	}

	private static bool TryGetBridgeMessage(string? raw, [NotNullWhen(true)] out string? message)
	{
		if (raw is not null && raw.StartsWith(BridgeMessagePrefix, StringComparison.Ordinal))
		{
			message = raw.Substring(BridgeMessagePrefix.Length);
			return true;
		}

		message = null;
		return false;
	}

	private void OnBridgeMessage(string message, string? source)
	{
		if (_scriptBridge.TryHandleBridgeMessage(message))
		{
			return;
		}

		_coreWebView.RaiseWebMessageReceived(message, source);
	}

	private bool MatchesFilter(string url, CoreWebView2WebResourceContext context)
	{
		lock (_filtersGate)
		{
			foreach (var filter in _webResourceFilters)
			{
				if (filter.MatchesUrl(url) && filter.MatchesContext(context))
				{
					return true;
				}
			}
		}

		return false;
	}

	// Runs on the GTK thread; the request is answered from there too, once the UI thread produced the response.
	private static void OnUriSchemeRequest(URISchemeRequest request)
	{
		try
		{
			if (request.WebView is not { } webview
				|| !_virtualHostViews.TryGetValue(webview.Handle, out var reference)
				|| !reference.TryGetTarget(out var view))
			{
				FinishWithError(request, "The WebView is not available.");
				return;
			}

			var schemeRequest = ReadRequest(request, webview.Uri);
			if (!view._presenter.DispatcherQueue.TryEnqueue(() => _ = view.ServeSchemeRequestAsync(request, schemeRequest)))
			{
				FinishWithError(request, "The WebView is shutting down.");
			}
		}
		catch (Exception e)
		{
			if (typeof(X11NativeWebView).Log().IsEnabled(LogLevel.Error))
			{
				typeof(X11NativeWebView).Log().Error($"Failed to start serving '{request.Uri}'.", e);
			}

			FinishWithError(request, e.Message);
		}
	}

	private async Task ServeSchemeRequestAsync(URISchemeRequest request, CustomSchemeRequest schemeRequest)
	{
		WebResourceResponseSnapshot response;
		try
		{
			response = await _resourceHandler.HandleAsync(schemeRequest, CancellationToken.None);
		}
		catch (Exception e)
		{
			if (this.Log().IsEnabled(LogLevel.Error))
			{
				this.Log().Error($"Failed to serve '{schemeRequest.Uri}'.", e);
			}

			response = CustomSchemeResourceHandler.CreateTextResponse(500, "Internal Server Error");
		}

		GLib.Idle.Add(() =>
		{
			FinishRequest(request, response);
			return false;
		});
	}

	private static CustomSchemeRequest ReadRequest(URISchemeRequest request, string? mainDocumentUri)
	{
		var method = "GET";
		var headers = new List<KeyValuePair<string, string>>();
		byte[]? body = null;

		if (_usingWebKit2Gtk41)
		{
			try
			{
				if (Marshal.PtrToStringUTF8(webkit_uri_scheme_request_get_http_method(request.Handle)) is { Length: > 0 } requestMethod)
				{
					method = requestMethod;
				}

				ReadHeaders(webkit_uri_scheme_request_get_http_headers(request.Handle), headers);
			}
			catch (EntryPointNotFoundException)
			{
				// WebKitGTK before 2.36 reports neither; the request is treated as a GET without headers.
			}

			body = ReadBody(request.Handle);
		}

		return new CustomSchemeRequest(request.Uri, method, headers, body, mainDocumentUri);
	}

	private static void ReadHeaders(IntPtr headers, List<KeyValuePair<string, string>> result)
	{
		if (headers == IntPtr.Zero)
		{
			return;
		}

		// SoupMessageHeadersIter is a struct of three pointers.
		var iter = Marshal.AllocHGlobal(IntPtr.Size * 3);
		try
		{
			soup_message_headers_iter_init(iter, headers);
			while (soup_message_headers_iter_next(iter, out var name, out var value))
			{
				if (Marshal.PtrToStringUTF8(name) is { } headerName)
				{
					result.Add(new(headerName, Marshal.PtrToStringUTF8(value) ?? string.Empty));
				}
			}
		}
		finally
		{
			Marshal.FreeHGlobal(iter);
		}
	}

	private static byte[]? ReadBody(IntPtr request)
	{
		IntPtr stream;
		try
		{
			stream = webkit_uri_scheme_request_get_http_body(request);
		}
		catch (EntryPointNotFoundException)
		{
			// WebKitGTK before 2.40.
			return null;
		}

		if (stream == IntPtr.Zero)
		{
			return null;
		}

		try
		{
			using var body = new MemoryStream();
			var chunk = new byte[16 * 1024];
			while (true)
			{
				if (!g_input_stream_read_all(stream, chunk, (nuint)chunk.Length, out var read, IntPtr.Zero, out var error))
				{
					if (error != IntPtr.Zero)
					{
						g_error_free(error);
					}

					break;
				}

				body.Write(chunk, 0, (int)read);

				// read_all only returns less than asked for at the end of the stream.
				if (read < (nuint)chunk.Length)
				{
					break;
				}
			}

			return body.Length == 0 ? null : body.ToArray();
		}
		finally
		{
			g_object_unref(stream);
		}
	}

	private static void FinishRequest(URISchemeRequest request, WebResourceResponseSnapshot response)
	{
		try
		{
			var contentType = GetHeader(response.Headers, "Content-Type");
			if (!_usingWebKit2Gtk41 || !TryFinishWithResponse(request.Handle, response, contentType))
			{
				FinishWithBody(request, response, contentType);
			}
		}
		catch (Exception e)
		{
			if (typeof(X11NativeWebView).Log().IsEnabled(LogLevel.Error))
			{
				typeof(X11NativeWebView).Log().Error($"Failed to answer '{request.Uri}'.", e);
			}
		}
	}

	/// <returns>false when WebKitGTK is older than 2.36, which cannot answer with a status and headers.</returns>
	private static bool TryFinishWithResponse(IntPtr request, WebResourceResponseSnapshot snapshot, string? contentType)
	{
		var stream = CreateInputStream(snapshot.Body);
		var response = IntPtr.Zero;
		try
		{
			response = webkit_uri_scheme_response_new(stream, snapshot.Body.Length);
			webkit_uri_scheme_response_set_status(response, (uint)snapshot.StatusCode, string.IsNullOrEmpty(snapshot.ReasonPhrase) ? null : snapshot.ReasonPhrase);
			if (contentType is not null)
			{
				webkit_uri_scheme_response_set_content_type(response, contentType);
			}

			var headers = soup_message_headers_new(SoupMessageHeadersResponse);
			foreach (var header in snapshot.Headers)
			{
				soup_message_headers_append(headers, header.Key, header.Value);
			}

			// Takes ownership of the headers.
			webkit_uri_scheme_response_set_http_headers(response, headers);
			webkit_uri_scheme_request_finish_with_response(request, response);
			return true;
		}
		catch (EntryPointNotFoundException)
		{
			return false;
		}
		finally
		{
			if (response != IntPtr.Zero)
			{
				g_object_unref(response);
			}

			g_object_unref(stream);
		}
	}

	private static void FinishWithBody(URISchemeRequest request, WebResourceResponseSnapshot snapshot, string? contentType)
	{
		if (!_hasWarnedAboutLegacyResponses)
		{
			_hasWarnedAboutLegacyResponses = true;
			if (typeof(X11NativeWebView).Log().IsEnabled(LogLevel.Warning))
			{
				typeof(X11NativeWebView).Log().Warn("WebKitGTK 2.36 with webkit2gtk-4.1 is required to send the status code and headers of WebResourceRequested responses; only their body and content type are used.");
			}
		}

		var stream = (GLib.InputStream)GLib.Object.GetObject(CreateInputStream(snapshot.Body), owned_ref: true);
		request.Finish(stream, snapshot.Body.Length, contentType);
	}

	private static void FinishWithError(URISchemeRequest request, string message)
	{
		var error = g_error_new_literal(g_quark_from_string("uno-webview"), 0, message);
		try
		{
			request.FinishError(error);
		}
		finally
		{
			g_error_free(error);
		}
	}

	private static IntPtr CreateInputStream(byte[] body)
	{
		var bytes = g_bytes_new(body, (nuint)body.Length);
		try
		{
			return g_memory_input_stream_new_from_bytes(bytes);
		}
		finally
		{
			g_bytes_unref(bytes);
		}
	}

	private static string? GetHeader(IReadOnlyList<KeyValuePair<string, string>> headers, string name)
	{
		foreach (var header in headers)
		{
			if (string.Equals(header.Key, name, StringComparison.OrdinalIgnoreCase))
			{
				return header.Value;
			}
		}

		return null;
	}

	private sealed class ScriptBridge(X11NativeWebView owner) : ScriptBridgeWebViewCapabilities(PostMessageFunction, WebViewScriptInjectionMode.DocumentStart)
	{
		protected override Task<string?> EvaluateScriptAsync(string script, CancellationToken ct)
			=> RunOnGtkThread(() => owner.ExecuteScriptAsync(script, ct));

		protected override void ApplyDocumentStartScripts(IReadOnlyList<string> scripts)
			=> RunOnGtkThread(() =>
			{
				var manager = owner._webview.UserContentManager;
				manager.RemoveAllScripts();
				foreach (var script in scripts)
				{
					// All frames, like WebView2's AddScriptToExecuteOnDocumentCreated.
					manager.AddScript(new UserScript(script, UserContentInjectedFrames.AllFrames, UserScriptInjectionTime.Start, null, null));
				}
			});
	}
}
