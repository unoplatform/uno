#if __SKIA__
#nullable enable

using System;
using System.Collections;
using System.Collections.Generic;
using Windows.Storage.Streams;

namespace Microsoft.Web.WebView2.Core;

/// <summary>
/// Default <see cref="INativeWebResourceResponse"/> used by
/// <see cref="CoreWebView2Environment.CreateWebResourceResponse"/>. Platforms that answer
/// <c>WebResourceRequested</c> themselves can wrap their own object instead; this one exists so the
/// factory method works wherever the app only needs to describe a response.
/// </summary>
internal sealed class NativeWebResourceResponse : INativeWebResourceResponse
{
	private readonly NativeHttpResponseHeaders _headers = new();

	public NativeWebResourceResponse(IRandomAccessStream? content, int statusCode, string? reasonPhrase)
	{
		Content = content!;
		StatusCode = statusCode;
		ReasonPhrase = reasonPhrase ?? string.Empty;
	}

	public IRandomAccessStream Content { get; set; }

	public INativeHttpResponseHeaders Headers => _headers;

	public int StatusCode { get; set; }

	public string ReasonPhrase { get; set; }

	/// <summary>
	/// Applies one <c>Name: value</c> line. WinUI hands a newline separated header block to the factory,
	/// so malformed lines are skipped rather than failing the whole response.
	/// </summary>
	internal void AppendHeaderBlock(string? block)
	{
		if (string.IsNullOrWhiteSpace(block))
		{
			return;
		}

		foreach (var line in block!.Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries))
		{
			var separator = line.IndexOf(':');
			if (separator > 0)
			{
				_headers.AppendHeader(line[..separator].Trim(), line[(separator + 1)..].Trim());
			}
		}
	}

	private sealed class NativeHttpResponseHeaders : INativeHttpResponseHeaders
	{
		private readonly Dictionary<string, List<string>> _values = new(StringComparer.OrdinalIgnoreCase);

		public void AppendHeader(string name, string value)
		{
			if (!_values.TryGetValue(name, out var list))
			{
				_values[name] = list = [];
			}
			list.Add(value);
		}

		public bool Contains(string name) => _values.ContainsKey(name);

		public string GetHeader(string name) =>
			_values.TryGetValue(name, out var list) && list.Count > 0 ? list[0] : string.Empty;

		public object GetHeaders(string name) =>
			new List<string>(_values.TryGetValue(name, out var list) ? list : []);

		public IEnumerator<KeyValuePair<string, string>> GetEnumerator()
		{
			foreach (var pair in _values)
			{
				foreach (var value in pair.Value)
				{
					yield return new KeyValuePair<string, string>(pair.Key, value);
				}
			}
		}

		IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();
	}
}
#endif
