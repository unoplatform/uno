#nullable enable

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Net.Sockets;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Web.WebView2.Core;
using Microsoft.Extensions.Logging;
using Uno.Extensions;
using Uno.Logging;
using Uno.UI.Xaml.Controls;
using Windows.Foundation;
using Windows.Storage.Streams;

namespace Uno.UI.WebView.X11;

/// <summary>
/// <c>WebResourceRequested</c> for the X11 backend.
/// WebKitGTK cannot replace a response body: <c>WebKitResponsePolicyDecision</c> only allows, ignores or
/// downloads the request, and a custom URI scheme only covers non-http schemes. What it can do is answer a
/// request we hand it, so this backend runs a loopback HTTP endpoint of its own: a filtered navigation is
/// rewritten to that endpoint, every request arriving there is raised as <c>WebResourceRequested</c>, and a
/// request nobody answers is proxied to the original URL unchanged.
/// </summary>
public partial class X11NativeWebView : ISupportsWebResourceRequested
{
	/// <summary>Suffix that carries the original host in a loopback request.</summary>
	private const string LoopbackSuffix = ".localhost";

	private static readonly HttpClient ProxyClient = new(new SocketsHttpHandler { AllowAutoRedirect = true, AutomaticDecompression = DecompressionMethods.All });

	private readonly List<WebResourceFilter> _webResourceFilters = [];
	private readonly Dictionary<string, bool> _interceptedHosts = new(StringComparer.OrdinalIgnoreCase);
	private InterceptServer? _interceptServer;
	private bool _raisingWebResourceRequested;

	public event EventHandler<CoreWebView2WebResourceRequestedEventArgs>? WebResourceRequested;

	public void AddWebResourceRequestedFilter(
		string uri,
		CoreWebView2WebResourceContext resourceContext,
		CoreWebView2WebResourceRequestSourceKinds requestSourceKinds)
	{
		lock (_webResourceFilters)
		{
			_webResourceFilters.Add(new WebResourceFilter(uri, resourceContext, requestSourceKinds));
		}

		_interceptServer ??= InterceptServer.Start(this);
	}

	public void RemoveWebResourceRequestedFilter(
		string uri,
		CoreWebView2WebResourceContext resourceContext,
		CoreWebView2WebResourceRequestSourceKinds requestSourceKinds)
	{
		lock (_webResourceFilters)
		{
			_webResourceFilters.RemoveAll(f => f.Matches(uri, resourceContext, requestSourceKinds));
		}
	}

	/// <summary>
	/// Called by <see cref="ProcessNavigation(Uri)"/>: a URI that some filter covers is replaced by the
	/// loopback form, which keeps the original host in the first path segment so every subresource the page
	/// loads comes back through the endpoint as well.
	/// </summary>
	internal bool TryRewriteForInterception(Uri uri, out Uri rewritten)
	{
		rewritten = uri;

		WebResourceFilter[] filters;
		lock (_webResourceFilters)
		{
			filters = [.. _webResourceFilters];
		}

		if (filters.Length == 0 || _interceptServer is not { } server)
		{
			return false;
		}

		var url = uri.AbsoluteUri;
		if (!filters.Any(f => f.MatchesUrl(url)))
		{
			return false;
		}

		_interceptedHosts[uri.Host] = uri.Scheme.Equals("http", StringComparison.OrdinalIgnoreCase);
		rewritten = new Uri($"http://{uri.Host}{LoopbackSuffix}:{server.Port}{uri.PathAndQuery}");
		return true;
	}

	/// <summary>Rebuilds the URL the app asked for from a loopback request.</summary>
	internal Uri? RebuildOriginalUri(Uri loopbackUri)
	{
		// The original host rides in the loopback host name (<host>.localhost), not in the path: a page
		// that loads "/s.js" resolves against the origin root, and a path prefix would be lost there.
		var host = loopbackUri.Host;
		if (host.EndsWith(LoopbackSuffix, StringComparison.OrdinalIgnoreCase))
		{
			host = host[..^LoopbackSuffix.Length];
		}

		if (string.IsNullOrEmpty(host))
		{
			return null;
		}

		var scheme = _interceptedHosts.TryGetValue(host, out var plain) && plain ? "http" : "https";
		return new Uri($"{scheme}://{host}{loopbackUri.AbsolutePath}{loopbackUri.Query}");
	}

	/// <summary>
	/// Answers one loopback request. A matching filter gets the app's response when the app sets one;
	/// everything else is proxied verbatim, so a page keeps working for the resources nobody intercepts.
	/// </summary>
	internal async Task ServeAsync(HttpListenerContext context, CancellationToken token)
	{
		var loopbackUri = context.Request.Url;
		var originalUri = loopbackUri is null ? null : RebuildOriginalUri(loopbackUri);
		if (originalUri is null)
		{
			context.Response.StatusCode = 400;
			context.Response.Close();
			return;
		}

		if (MatchesFilter(originalUri.AbsoluteUri, WebResourceContextHelper.DetermineResourceContext(originalUri.AbsoluteUri)))
		{
			var response = await RaiseWebResourceRequestedAsync(context, originalUri, token);
			if (this.Log().IsEnabled(LogLevel.Trace))
			{
				this.Log().Trace($"[webres] answered {originalUri}: {(response is null ? "the app left it to the network" : "content supplied by the app")}");
			}
			if (response is not null)
			{
				await WriteAsync(context, response, token);
				return;
			}
		}

		await ProxyAsync(context, originalUri, token);
	}

	private bool MatchesFilter(string url, CoreWebView2WebResourceContext resourceContext)
	{
		lock (_webResourceFilters)
		{
			return _webResourceFilters.Any(f => f.MatchesUrl(url) && (f.ResourceContext == resourceContext || f.ResourceContext == CoreWebView2WebResourceContext.All));
		}
	}

	private async Task<NativeWebResourceResponse?> RaiseWebResourceRequestedAsync(HttpListenerContext context, Uri originalUri, CancellationToken token)
	{
		if (WebResourceRequested is not { } handler || _raisingWebResourceRequested)
		{
			return null;
		}

		var args = new InterceptedArgs(new InterceptedRequest(originalUri, context.Request));
		_raisingWebResourceRequested = true;
		try
		{
			// The handler runs on the thread that serves the request; the loopback endpoint is not the UI
			// thread, so a handler that needs the UI has to marshal (same as any other background callback).
			handler(this, new CoreWebView2WebResourceRequestedEventArgs(args));
		}
		catch (Exception ex)
		{
			if (this.Log().IsEnabled(LogLevel.Error))
			{
				this.Log().Error($"WebResourceRequested handler failed for {originalUri}", ex);
			}
			return null;
		}
		finally
		{
			_raisingWebResourceRequested = false;
		}

		await args.WaitForCompletionAsync(token);
		return args.Response as NativeWebResourceResponse;
	}

	private static async Task WriteAsync(HttpListenerContext context, NativeWebResourceResponse response, CancellationToken token)
	{
		var target = context.Response;
		target.StatusCode = response.StatusCode;
		if (!string.IsNullOrEmpty(response.ReasonPhrase))
		{
			target.StatusDescription = response.ReasonPhrase;
		}

		foreach (var header in response.Headers)
		{
			try
			{
				target.Headers[header.Key] = header.Value;
			}
			catch (ArgumentException)
			{
				// Restricted headers (Content-Length, Transfer-Encoding) are owned by HttpListener.
			}
		}

		ApplyCors(context);
		if (response.Content is not null)
		{
			await using var body = response.Content.AsStreamForRead();
			await body.CopyToAsync(target.OutputStream, token);
		}

		target.Close();
	}

	/// <summary>
	/// Makes the loopback response readable from the page that asked for it. The page's own origin is
	/// the loopback name, so everything it requests from the real host is cross-origin; without these
	/// headers the browser hands the page a CORS failure and its login call reports a network error.
	/// </summary>
	private static void ApplyCors(HttpListenerContext context)
	{
		var origin = context.Request.Headers["Origin"];
		if (string.IsNullOrEmpty(origin))
		{
			return;
		}

		try
		{
			context.Response.Headers["Access-Control-Allow-Origin"] = origin;
			context.Response.Headers["Access-Control-Allow-Credentials"] = "true";
			context.Response.Headers["Access-Control-Allow-Headers"] = context.Request.Headers["Access-Control-Request-Headers"] ?? "*";
			context.Response.Headers["Access-Control-Allow-Methods"] = "GET, POST, PUT, DELETE, OPTIONS";
			context.Response.Headers["Access-Control-Expose-Headers"] = "*";
			context.Response.Headers["Vary"] = "Origin";
		}
		catch (ArgumentException)
		{
			// A restricted header; the response is still readable for simple requests.
		}
	}

	private static async Task ProxyAsync(HttpListenerContext context, Uri originalUri, CancellationToken token)
	{
		if (context.Request.HttpMethod.Equals("OPTIONS", StringComparison.OrdinalIgnoreCase)
			&& context.Request.Headers["Access-Control-Request-Method"] is { Length: > 0 })
		{
			context.Response.StatusCode = 204;
			ApplyCors(context);
			context.Response.Close();
			return;
		}

		try
		{
			using var request = new HttpRequestMessage(new HttpMethod(context.Request.HttpMethod), originalUri);
			foreach (var headerName in context.Request.Headers.AllKeys)
			{
				if (string.IsNullOrEmpty(headerName)
					|| headerName.Equals("Host", StringComparison.OrdinalIgnoreCase)
					|| headerName.Equals("Origin", StringComparison.OrdinalIgnoreCase)
					|| headerName.Equals("Referer", StringComparison.OrdinalIgnoreCase)
					|| headerName.Equals("Accept-Encoding", StringComparison.OrdinalIgnoreCase))
				{
					continue;
				}

				if (context.Request.Headers.GetValues(headerName) is { } values)
				{
					request.Headers.TryAddWithoutValidation(headerName, values);
				}
			}

			request.Headers.TryAddWithoutValidation("Referer", originalUri.GetLeftPart(UriPartial.Authority) + "/");
			request.Headers.TryAddWithoutValidation("Origin", originalUri.GetLeftPart(UriPartial.Authority));
			using var upstream = await ProxyClient.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, token);
			context.Response.StatusCode = (int)upstream.StatusCode;
			foreach (var header in upstream.Headers.Concat(upstream.Content.Headers))
			{
				try
				{
					context.Response.Headers[header.Key] = string.Join(",", header.Value);
				}
				catch (ArgumentException)
				{
					// Restricted headers, see above.
				}
			}

			ApplyCors(context);
			await using var stream = await upstream.Content.ReadAsStreamAsync(token);
			await stream.CopyToAsync(context.Response.OutputStream, token);
			context.Response.Close();
		}
		catch (Exception ex)
		{
			if (typeof(X11NativeWebView).Log().IsEnabled(LogLevel.Warning))
			{
				typeof(X11NativeWebView).Log().Warn($"proxying {originalUri} failed: {ex.Message}");
			}
			try
			{
				context.Response.StatusCode = 502;
				context.Response.Close();
			}
			catch (Exception)
			{
				// The client is already gone; nothing left to report to.
			}
		}
	}

	private sealed record WebResourceFilter(string Uri, CoreWebView2WebResourceContext ResourceContext, CoreWebView2WebResourceRequestSourceKinds SourceKinds)
	{
		public bool MatchesUrl(string url) => Wildcard(Uri, url);

		public bool Matches(string uri, CoreWebView2WebResourceContext context, CoreWebView2WebResourceRequestSourceKinds kinds)
			=> string.Equals(Uri, uri, StringComparison.OrdinalIgnoreCase) && ResourceContext == context && SourceKinds == kinds;

		private static bool Wildcard(string pattern, string url)
		{
			if (string.IsNullOrEmpty(pattern))
			{
				return true;
			}

			var segments = pattern.Split('*');
			var index = 0;
			foreach (var segment in segments)
			{
				if (segment.Length == 0)
				{
					continue;
				}
				var found = url.IndexOf(segment, index, StringComparison.OrdinalIgnoreCase);
				if (found < 0)
				{
					return false;
				}
				index = found + segment.Length;
			}
			return true;
		}
	}

	/// <summary>The loopback endpoint. One per provider; it dies with the provider.</summary>
	private sealed class InterceptServer
	{
		private readonly HttpListener _listener;
		private readonly CancellationTokenSource _cts = new();

		private InterceptServer(X11NativeWebView owner, int port)
		{
			_listener = new HttpListener();
			_listener.Prefixes.Add($"http://*:{port}/");
			_listener.Start();
			_ = Task.Run(() => LoopAsync(owner));
		}

		public int Port { get; private set; }

		public static InterceptServer Start(X11NativeWebView owner)
		{
			var port = FreePort();
			var server = new InterceptServer(owner, port) { Port = port };
			if (owner.Log().IsEnabled(LogLevel.Debug))
			{
				owner.Log().Debug($"WebResourceRequested loopback endpoint on 127.0.0.1:{port}");
			}
			return server;
		}

		private static int FreePort()
		{
			var probe = new TcpListener(IPAddress.Loopback, 0);
			probe.Start();
			var port = ((IPEndPoint)probe.LocalEndpoint).Port;
			probe.Stop();
			return port;
		}

		private async Task LoopAsync(X11NativeWebView owner)
		{
			while (!_cts.IsCancellationRequested)
			{
				HttpListenerContext context;
				try
				{
					context = await _listener.GetContextAsync();
				}
				catch (Exception) when (_cts.IsCancellationRequested)
				{
					return;
				}
				catch (Exception ex)
				{
					if (this.Log().IsEnabled(LogLevel.Warning))
					{
						this.Log().Warn($"loopback endpoint stopped: {ex.Message}");
					}
					return;
				}

				_ = Task.Run(async () =>
				{
					try
					{
						await owner.ServeAsync(context, _cts.Token);
					}
					catch (Exception ex)
					{
						if (this.Log().IsEnabled(LogLevel.Error))
						{
							this.Log().Error("serving an intercepted request failed", ex);
						}
					}
				});
			}
		}
	}

	/// <summary>The request as the app sees it; the loopback context supplies method and headers.</summary>
	private sealed class InterceptedRequest(Uri uri, HttpListenerRequest request) : INativeWebResourceRequest
	{
		public string Uri { get; set; } = uri.AbsoluteUri;

		public string Method { get; set; } = request.HttpMethod;

		public IRandomAccessStream Content { get; set; } = new MemoryStream().AsRandomAccessStream();

		public INativeHttpRequestHeaders Headers { get; } = new InterceptedHeaders(request);
	}

	private sealed class InterceptedHeaders(HttpListenerRequest request) : INativeHttpRequestHeaders
	{
		public string GetHeader(string name) => request.Headers[name] ?? string.Empty;

		public INativeHttpHeadersCollectionIterator GetHeaders(string name)
		{
			var values = request.Headers.GetValues(name) ?? [];
			return new InterceptedHeaderIterator(values);
		}

		public bool Contains(string name) => request.Headers[name] is not null;

		public void SetHeader(string name, string value) => throw new NotSupportedException("A served request cannot be rewritten.");

		public void RemoveHeader(string name) => throw new NotSupportedException("A served request cannot be rewritten.");

		public IEnumerator<KeyValuePair<string, string>> GetEnumerator()
		{
			foreach (var headerName in request.Headers.AllKeys)
			{
				if (!string.IsNullOrEmpty(headerName))
				{
					foreach (var value in request.Headers.GetValues(headerName) ?? [])
					{
						yield return new KeyValuePair<string, string>(headerName, value);
					}
				}
			}
		}

		System.Collections.IEnumerator System.Collections.IEnumerable.GetEnumerator() => GetEnumerator();
	}

	private sealed class InterceptedHeaderIterator(string[] values) : INativeHttpHeadersCollectionIterator
	{
		private int _index = -1;

		public object Current => values[_index];

		public bool HasCurrent => _index >= 0 && _index < values.Length;

		public bool MoveNext() => ++_index < values.Length;

		public uint GetMany(object items) => throw new NotSupportedException();
	}

	/// <summary>Event args whose deferral keeps the loopback connection open until the app answers.</summary>
	private sealed class InterceptedArgs(INativeWebResourceRequest request) : INativeWebResourceRequestedEventArgs
	{
		private readonly TaskCompletionSource _completed = new(TaskCreationOptions.RunContinuationsAsynchronously);
		private Deferral? _deferral;

		public INativeWebResourceRequest Request { get; } = request;

		public INativeWebResourceResponse? Response { get; set; }

		public CoreWebView2WebResourceContext ResourceContext => WebResourceContextHelper.DetermineResourceContext(Request.Uri);

		public CoreWebView2WebResourceRequestSourceKinds RequestedSourceKind => CoreWebView2WebResourceRequestSourceKinds.All;

		public Deferral GetDeferral()
		{
			_deferral ??= new Deferral(() => _completed.TrySetResult());
			return _deferral;
		}

		/// <summary>Waits for the deferred work, if the handler asked for one.</summary>
		public Task WaitForCompletionAsync(CancellationToken token)
			=> _deferral is null ? Task.CompletedTask : _completed.Task.WaitAsync(TimeSpan.FromSeconds(30), token);
	}
}
