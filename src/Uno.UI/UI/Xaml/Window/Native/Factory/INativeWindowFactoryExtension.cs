using Microsoft.UI.Xaml;

namespace Uno.UI.Xaml.Controls;

/// <summary>
/// Extension providing the ability to create a native window wrapper.
/// </summary>
internal interface INativeWindowFactoryExtension
{
	bool SupportsMultipleWindows { get; }

	bool SupportsClosingCancellation { get; }

	/// <summary>
	/// Whether the host ends the app when its last window closes with <see cref="DispatcherShutdownMode.OnLastWindowClose"/>,
	/// as WinUI desktop apps do. <see cref="Application.Exit"/> then closes the windows itself before the app quits.
	/// </summary>
	bool SupportsDispatcherShutdownMode { get; }

	INativeWindowWrapper CreateWindow(Microsoft.UI.Xaml.Window window, XamlRoot xamlRoot);
}
