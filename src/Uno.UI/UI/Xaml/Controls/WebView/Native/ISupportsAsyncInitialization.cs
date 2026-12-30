#nullable enable

using System.Threading.Tasks;

namespace Uno.UI.Xaml.Controls;

/// <summary>
/// A native WebView whose browser is created after its constructor returns, so creating it doesn't block the UI thread.
/// </summary>
internal interface ISupportsAsyncInitialization
{
	/// <summary>
	/// Completes on the UI thread once the browser exists and the native WebView can be used, or faults if it could not be created.
	/// </summary>
	Task Initialization { get; }
}
