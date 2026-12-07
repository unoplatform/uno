#nullable enable

using System;

namespace Uno.UI.Xaml.Controls;

/// <summary>
/// A response the page received, as far as the backend could observe it.
/// </summary>
/// <param name="Uri">The request URI.</param>
/// <param name="Method">The HTTP method.</param>
/// <param name="StatusCode">The response status code.</param>
/// <param name="ReasonPhrase">The response reason phrase, empty when the backend has none.</param>
/// <param name="Headers">Response headers, one <c>Name: value</c> pair per line.</param>
/// <param name="Body">The response body as bytes; empty when the backend could not read it.</param>
internal sealed record WebResourceResponseInfo(
	string Uri,
	string Method,
	int StatusCode,
	string ReasonPhrase,
	string Headers,
	byte[] Body);

/// <summary>
/// The parts of <c>CoreWebView2.WebResourceResponseReceived</c> a native backend can provide.
/// </summary>
/// <remarks>
/// Backends that cannot see response bodies natively can still report script-initiated ones by
/// observing the page's own <c>fetch</c>/<c>XMLHttpRequest</c>. Capture is therefore switched on only
/// while the app listens, so pages that never subscribe pay nothing.
/// </remarks>
internal interface ISupportsWebResourceResponseReceived
{
	event EventHandler<WebResourceResponseInfo> WebResourceResponseReceived;

	/// <summary>Starts or stops capturing responses.</summary>
	void SetWebResourceResponseCapture(bool enabled);
}
