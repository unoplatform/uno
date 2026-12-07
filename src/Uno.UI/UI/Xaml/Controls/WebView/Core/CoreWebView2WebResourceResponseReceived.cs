#nullable enable

using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Threading.Tasks;
using Uno.UI.Xaml.Controls;
using Windows.Foundation;
using Windows.Storage.Streams;

namespace Microsoft.Web.WebView2.Core;

/// <summary>
/// The response side of <see cref="CoreWebView2.WebResourceResponseReceived"/>, built from what the
/// backend could observe. Backends that cannot read bodies natively report an empty one.
/// </summary>
public partial class CoreWebView2WebResourceResponseView
{
	private readonly WebResourceResponseInfo _info;

	internal CoreWebView2WebResourceResponseView(WebResourceResponseInfo info)
	{
		_info = info;
		Headers = new CoreWebView2HttpResponseHeaders(new ObservedResponseHeaders(info.Headers));
	}

	public int StatusCode => _info.StatusCode;

	public string ReasonPhrase => _info.ReasonPhrase;

	public CoreWebView2HttpResponseHeaders Headers { get; }

	public IAsyncOperation<IRandomAccessStream> GetContentAsync() =>
		AsyncOperation.FromTask<IRandomAccessStream>(_ =>
		{
			var stream = new InMemoryRandomAccessStream();
			if (_info.Body.Length > 0)
			{
				var writer = new DataWriter(stream);
				writer.WriteBytes(_info.Body);
				writer.StoreAsync().AsTask().GetAwaiter().GetResult();
				writer.DetachStream();
				stream.Seek(0);
			}
			return Task.FromResult<IRandomAccessStream>(stream);
		});

	/// <summary>Headers of a response the backend observed, kept as received.</summary>
	private sealed class ObservedResponseHeaders : INativeHttpResponseHeaders
	{
		private readonly Dictionary<string, List<string>> _headers = new(StringComparer.OrdinalIgnoreCase);

		public ObservedResponseHeaders(string block)
		{
			foreach (var line in block.Split('\n', StringSplitOptions.RemoveEmptyEntries))
			{
				var separator = line.IndexOf(':');
				if (separator <= 0)
				{
					continue;
				}
				var name = line[..separator].Trim();
				var value = line[(separator + 1)..].Trim();
				if (!_headers.TryGetValue(name, out var values))
				{
					values = new List<string>();
					_headers[name] = values;
				}
				values.Add(value);
			}
		}

		public void AppendHeader(string name, string value)
		{
			if (!_headers.TryGetValue(name, out var values))
			{
				values = new List<string>();
				_headers[name] = values;
			}
			values.Add(value);
		}

		public bool Contains(string name) => _headers.ContainsKey(name);

		public string GetHeader(string name) =>
			_headers.TryGetValue(name, out var values) && values.Count > 0 ? values[0] : string.Empty;

		public object GetHeaders(string name)
		{
			if (!_headers.TryGetValue(name, out var values))
			{
				return new List<KeyValuePair<string, string>>();
			}

			var pairs = new List<KeyValuePair<string, string>>(values.Count);
			foreach (var value in values)
			{
				pairs.Add(new KeyValuePair<string, string>(name, value));
			}
			return pairs;
		}

		public IEnumerator<KeyValuePair<string, string>> GetEnumerator()
		{
			foreach (var header in _headers)
			{
				foreach (var value in header.Value)
				{
					yield return new KeyValuePair<string, string>(header.Key, value);
				}
			}
		}

		IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();
	}
}

/// <summary>The arguments of <see cref="CoreWebView2.WebResourceResponseReceived"/>.</summary>
public partial class CoreWebView2WebResourceResponseReceivedEventArgs
{
	internal CoreWebView2WebResourceResponseReceivedEventArgs(WebResourceResponseInfo info)
	{
		Request = new CoreWebView2WebResourceRequest(new ObservedRequest(info.Uri, info.Method));
		Response = new CoreWebView2WebResourceResponseView(info);
	}

	public CoreWebView2WebResourceRequest Request { get; }

	public CoreWebView2WebResourceResponseView Response { get; }

	/// <summary>A request the backend observed, with the body left unread.</summary>
	private sealed class ObservedRequest : INativeWebResourceRequest
	{
		public ObservedRequest(string uri, string method)
		{
			Uri = uri;
			Method = method;
			Content = new InMemoryRandomAccessStream();
			Headers = new EmptyHeaders();
		}

		public string Uri { get; set; }

		public string Method { get; set; }

		public IRandomAccessStream Content { get; set; }

		public INativeHttpRequestHeaders Headers { get; }

		/// <summary>
		/// Request headers are not part of what the backend reports here; the empty set keeps the
		/// property usable instead of throwing.
		/// </summary>
		private sealed class EmptyHeaders : INativeHttpRequestHeaders
		{
			public string GetHeader(string name) => string.Empty;

			public INativeHttpHeadersCollectionIterator GetHeaders(string name) => new EmptyIterator();

			public bool Contains(string name) => false;

			public void SetHeader(string name, string value) { }

			public void RemoveHeader(string name) { }

			public IEnumerator<KeyValuePair<string, string>> GetEnumerator() =>
				((IEnumerable<KeyValuePair<string, string>>)Array.Empty<KeyValuePair<string, string>>()).GetEnumerator();

			IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();

			private sealed class EmptyIterator : INativeHttpHeadersCollectionIterator
			{
				public object Current => new KeyValuePair<string, string>(string.Empty, string.Empty);

				public bool HasCurrent => false;

				public bool MoveNext() => false;

				public uint GetMany(object items) => 0;
			}
		}
	}
}
