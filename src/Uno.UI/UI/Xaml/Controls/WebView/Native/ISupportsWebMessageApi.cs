#nullable enable

namespace Uno.UI.Xaml.Controls;

/// <summary>
/// The parts of the WebView2 message API a native backend can provide: injecting script at document
/// start, and pushing a message into the page.
/// </summary>
/// <remarks>
/// WebView2 pages talk to their host through <c>window.chrome.webview</c>. A backend that is not
/// Edge cannot offer that object for free, so it does two things: defines the object in a script
/// injected before any page script runs, and reaches back into it when the host posts a message.
/// </remarks>
internal interface ISupportsWebMessageApi
{
	/// <summary>Runs <paramref name="script"/> in every document before the page's own scripts, and
	/// returns the id needed to remove it again.</summary>
	string AddScriptToExecuteOnDocumentCreated(string script);

	/// <summary>Removes a script previously added, by the id that call returned.</summary>
	void RemoveScriptToExecuteOnDocumentCreated(string id);

	/// <summary>Delivers a message to the page's <c>chrome.webview</c> listeners.</summary>
	/// <param name="message">The message body.</param>
	/// <param name="isJson">
	/// True when the body is already JSON and the page should receive the parsed value, false when it
	/// is a plain string literal.
	/// </param>
	void PostWebMessage(string message, bool isJson);
}
