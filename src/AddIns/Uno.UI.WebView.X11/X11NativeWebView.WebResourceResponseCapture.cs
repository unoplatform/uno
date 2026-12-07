#nullable enable

using System;
using System.Collections.Generic;
using System.Text;
using Microsoft.Extensions.Logging;
using Uno.Extensions;
using Uno.Logging;
using Uno.UI.Xaml.Controls;

namespace Uno.UI.WebView.X11;

/// <summary>
/// <c>WebResourceResponseReceived</c> for a backend that cannot read response bodies itself.
/// </summary>
/// <remarks>
/// WebKitGTK hands an embedder no response body: <c>WebKitWebResource</c> only exposes the URI and the
/// response headers, and the data signal is a raw async API without a managed wrapper. What the page
/// itself can see, though, is every response its own <c>fetch</c> and <c>XMLHttpRequest</c> calls get,
/// so the shim below wraps those two and reports each response back through the same script message
/// channel the page uses. Capture is installed only while the app listens for the event.
/// </remarks>
public partial class X11NativeWebView
{
	private const string ResponseCaptureKind = "__uno_response";

	private static readonly string ResponseCaptureScript = """
		(function () {
			if (window.__unoResponseCaptureInstalled) { return; }
			window.__unoResponseCaptureInstalled = true;

			var LIMIT = 512 * 1024;

			function report(url, method, status, headers, body, via) {
				try {
					window.webkit.messageHandlers.unoWebView.postMessage(JSON.stringify({
						kind: '__uno_response',
						via: String(via || ''),
						url: String(url),
						method: String(method || 'GET'),
						status: status | 0,
						headers: String(headers || ''),
						body: body ? btoa(unescape(encodeURIComponent(body.slice(0, LIMIT)))) : ''
					}));
				} catch (e) { }
			}

			function headerBlock(xhr) {
				try { return xhr.getAllResponseHeaders() || ''; } catch (e) { return ''; }
			}

			var nativeFetch = window.fetch;
			if (nativeFetch) {
				window.fetch = function (input, init) {
					var url = (typeof input === 'string') ? input : (input && input.url) || '';
					var method = (init && init.method) || (input && input.method) || 'GET';
					return nativeFetch.apply(this, arguments).then(function (response) {
						try {
							var headers = '';
							response.headers.forEach(function (value, name) { headers += name + ': ' + value + '\n'; });
							if (response.status > 0) {
								response.clone().text().then(function (text) {
									report(url, method, response.status, headers, text, 'fetch');
								}).catch(function () { report(url, method, response.status, headers, '', 'fetch'); });
							}
						} catch (e) { }
						return response;
					});
				};
			}

			var nativeOpen = XMLHttpRequest.prototype.open;
			var nativeSend = XMLHttpRequest.prototype.send;
			XMLHttpRequest.prototype.open = function (method, url) {
				this.__unoRequest = { method: method, url: url };
				return nativeOpen.apply(this, arguments);
			};
			XMLHttpRequest.prototype.send = function () {
				var xhr = this;
				xhr.addEventListener('loadend', function () {
					try {
						var info = xhr.__unoRequest || { method: 'GET', url: '' };
						var body = '';
						if (!xhr.responseType || xhr.responseType === 'text') { body = xhr.responseText || ''; }
						if (xhr.status > 0) {
							report(xhr.responseURL || info.url, info.method, xhr.status, headerBlock(xhr), body, 'xhr:' + xhr.readyState);
						}
					} catch (e) { }
				});
				return nativeSend.apply(this, arguments);
			};

		})();
		""";

	private bool _responseCaptureEnabled;
	private WebKit.UserScript? _responseCaptureUserScript;

	private EventHandler<WebResourceResponseInfo>? _webResourceResponseReceived;

	// Explicit, because WebResourceResponseInfo is internal to Uno.UI while this provider is a
	// separate assembly: the interface carries the accessibility, the implementation does not have to.
	event EventHandler<WebResourceResponseInfo>? ISupportsWebResourceResponseReceived.WebResourceResponseReceived
	{
		add => _webResourceResponseReceived += value;
		remove => _webResourceResponseReceived -= value;
	}

	/// <inheritdoc />
	public void SetWebResourceResponseCapture(bool enabled)
	{
		if (_responseCaptureEnabled == enabled)
		{
			return;
		}
		_responseCaptureEnabled = enabled;

		if (enabled)
		{
			var script = RunOnGtkThread(() =>
			{
				var added = new WebKit.UserScript(ResponseCaptureScript, WebKit.UserContentInjectedFrames.AllFrames, WebKit.UserScriptInjectionTime.Start, null, null);
				_webview.UserContentManager.AddScript(added);
				return added;
			});
			_responseCaptureUserScript = script;
		}
		else if (_responseCaptureUserScript is { } installed)
		{
			_responseCaptureUserScript = null;
			RunOnGtkThread(() => _webview.UserContentManager.RemoveScript(installed));
		}
	}

	/// <summary>
	/// Turns one captured response into the event, and tells the caller whether the message was ours.
	/// </summary>
	private bool TryHandleResponseCapture(string payload)
	{
		if (!payload.Contains(ResponseCaptureKind, StringComparison.Ordinal))
		{
			return false;
		}

		try
		{
			using var document = System.Text.Json.JsonDocument.Parse(payload);
			var root = document.RootElement;

			// The payload may arrive as a JSON string that holds the JSON object, depending on how the
			// page handed it to postMessage.
			if (root.ValueKind == System.Text.Json.JsonValueKind.String)
			{
				using var inner = System.Text.Json.JsonDocument.Parse(root.GetString() ?? "{}");
				WebResourceResponseReceived_Invoke(inner.RootElement);
				return true;
			}
			WebResourceResponseReceived_Invoke(root);
		}
		catch (Exception e) when (e is System.Text.Json.JsonException or InvalidOperationException or FormatException)
		{
			if (this.Log().IsEnabled(LogLevel.Warning))
			{
				this.Log().Warn("Couldn't decode a captured response.", e);
			}
		}

		return true;
	}

	private void WebResourceResponseReceived_Invoke(System.Text.Json.JsonElement root)
	{
		var body = root.TryGetProperty("body", out var bodyElement) ? bodyElement.GetString() ?? string.Empty : string.Empty;
		var info = new WebResourceResponseInfo(
			root.GetProperty("url").GetString() ?? string.Empty,
			root.GetProperty("method").GetString() ?? "GET",
			root.GetProperty("status").GetInt32(),
			string.Empty,
			root.TryGetProperty("headers", out var headersElement) ? headersElement.GetString() ?? string.Empty : string.Empty,
			DecodeBody(body));

		if (info.StatusCode <= 0)
		{
			// A request the page itself cancelled, or one the network layer refused. Worth knowing
			// about when a page shows its own error state, worth nothing to the app.
			if (Environment.GetEnvironmentVariable("UNO_WEBRES_DEBUG") is { Length: > 0 })
			{
				Console.Error.WriteLine($"[webres] no-response {info.Method} {info.Uri}");
			}
			return;
		}

		if (Environment.GetEnvironmentVariable("UNO_WEBRES_DEBUG") is { Length: > 0 })
		{
			Console.Error.WriteLine($"[webres] raising {info.StatusCode} {info.Method} {info.Uri} ({info.Body.Length} bytes)");
		}

		_webResourceResponseReceived?.Invoke(this, info);
	}

	private static byte[] DecodeBody(string base64)
	{
		if (string.IsNullOrEmpty(base64))
		{
			return Array.Empty<byte>();
		}
		try
		{
			return Convert.FromBase64String(base64);
		}
		catch (FormatException)
		{
			return Array.Empty<byte>();
		}
	}
}
