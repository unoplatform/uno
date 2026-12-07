#nullable enable

using System;
using System.Collections.Generic;
using Microsoft.Extensions.Logging;
using Uno.Extensions;
using Uno.Logging;
using WebKit;

namespace Uno.UI.WebView.X11;

/// <summary>
/// The message API of WebView2, implemented over WebKitGTK.
/// </summary>
/// <remarks>
/// WebView2 pages reach their host through <c>window.chrome.webview</c> and are written for Edge,
/// which provides that object. WebKitGTK instead gives an embedder a script message handler named
/// by the host, so pages written for WebView2 would silently find nothing. The shim below defines
/// <c>window.chrome.webview</c> in terms of the handler, and mirrors the two directions:
/// <list type="bullet">
/// <item>page to host: <c>postMessage</c> forwards to the registered WebKit handler, whose message
/// arrives as a string and is raised as <c>WebMessageReceived</c>;</item>
/// <item>host to page: <c>PostWebMessage</c> calls back into the shim, which replays the message to
/// the listeners the page registered.</item>
/// </list>
/// It runs as a user script at document start so it exists before any page script.
/// </remarks>
public partial class X11NativeWebView
{
	private const string ScriptMessageHandlerName = "unoWebView";

	/// <summary>
	/// The <c>chrome.webview</c> shim. Kept as one IIFE so it can also run twice without throwing.
	/// </summary>
	private static readonly string WebMessageShim = """
		(function () {
			if (window.chrome && window.chrome.webview && window.chrome.webview.__unoShim) { return; }
			var listeners = [];
			var dispatch = function (data) {
				for (var i = 0; i < listeners.length; i++) {
					try { listeners[i]({ data: data }); } catch (e) { console.error('uno webview listener threw', e); }
				}
			};
			window.chrome = window.chrome || {};
			window.chrome.webview = {
				__unoShim: true,
				__dispatch: dispatch,
				postMessage: function (message) {
					var body = typeof message === 'string' ? message : JSON.stringify(message);
					try {
						window.webkit.messageHandlers.__HANDLER__.postMessage(body);
					} catch (e) {
						console.error('uno webview postMessage failed', e);
					}
				},
				addEventListener: function (type, listener) {
					if (type === 'message' && typeof listener === 'function') { listeners.push(listener); }
				},
				removeEventListener: function (type, listener) {
					if (type !== 'message') { return; }
					var index = listeners.indexOf(listener);
					if (index >= 0) { listeners.splice(index, 1); }
				}
			};
		})();
		""";


	private readonly Dictionary<string, UserScript> _userScripts = new();
	private readonly object _userScriptsGate = new();

	/// <summary>Installs the shim; called once, while the webview is being created.</summary>
	private void InstallWebMessageShim()
	{
		// The handler name is substituted rather than interpolated: the shim is plain JavaScript, and
		// a raw interpolated string would make every brace in it an interpolation hole.
		var source = WebMessageShim.Replace("__HANDLER__", ScriptMessageHandlerName);
		var script = new UserScript(source, UserContentInjectedFrames.AllFrames, UserScriptInjectionTime.Start, null, null);
		_webview.UserContentManager.AddScript(script);
	}

	/// <inheritdoc />
	public string AddScriptToExecuteOnDocumentCreated(string script)
	{
		var id = Guid.NewGuid().ToString("N");
		var userScript = RunOnGtkThread(() =>
		{
			var added = new UserScript(script, UserContentInjectedFrames.AllFrames, UserScriptInjectionTime.Start, null, null);
			_webview.UserContentManager.AddScript(added);
			return added;
		});

		lock (_userScriptsGate)
		{
			_userScripts[id] = userScript;
		}

		return id;
	}

	/// <inheritdoc />
	public void RemoveScriptToExecuteOnDocumentCreated(string id)
	{
		UserScript? userScript;
		lock (_userScriptsGate)
		{
			if (!_userScripts.Remove(id, out userScript))
			{
				return;
			}
		}

		RunOnGtkThread(() => _webview.UserContentManager.RemoveScript(userScript));
	}

	/// <inheritdoc />
	public void PostWebMessage(string message, bool isJson)
	{
		// The shim parses JSON itself, so both shapes travel the same way; a plain string was already
		// quoted by the caller to be valid JSON.
		RunOnGtkThread(() =>
		{
			try
			{
				_webview.RunJavascript($"window.chrome && window.chrome.webview && window.chrome.webview.__dispatch({message});");
			}
			catch (Exception e)
			{
				if (this.Log().IsEnabled(LogLevel.Error))
				{
					this.Log().Error("Couldn't deliver a message to the page.", e);
				}
			}
		});
	}
}
