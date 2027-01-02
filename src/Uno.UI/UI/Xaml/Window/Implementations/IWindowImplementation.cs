#nullable enable

using Microsoft.UI.Xaml;
using Windows.Foundation;
using Windows.UI.Core;

namespace Uno.UI.Xaml.Controls;

internal interface IWindowImplementation
{
	INativeWindowWrapper? NativeWindowWrapper { get; }

	bool Visible { get; }

	/// <summary>
	/// Whether <see cref="Close"/> runs: from raising <see cref="Closed"/> until the window is closed or kept open.
	/// </summary>
	bool IsClosing { get; }

	string Title { get; set; }

	XamlRoot? XamlRoot { get; }

	Rect Bounds { get; }

	CoreWindow? CoreWindow { get; }

	UIElement? Content { get; set; }

	object? NativeWindow { get; }

	event TypedEventHandler<object, Microsoft.UI.Xaml.WindowActivatedEventArgs>? Activated;

	event TypedEventHandler<object, WindowEventArgs>? Closed;

	event TypedEventHandler<object, Microsoft.UI.Xaml.WindowSizeChangedEventArgs>? SizeChanged;

	event TypedEventHandler<object, Microsoft.UI.Xaml.WindowVisibilityChangedEventArgs>? VisibilityChanged;

	void RaiseActivated(Microsoft.UI.Xaml.WindowActivatedEventArgs args);

	void RaiseClosed(WindowEventArgs args);

	void RaiseSizeChanged(Microsoft.UI.Xaml.WindowSizeChangedEventArgs args);

	void RaiseVisibilityChanged(Microsoft.UI.Xaml.WindowVisibilityChangedEventArgs args);

	void Initialize();

	void Activate();

	bool Close();

	void NotifyContentLoaded();

	void SetTitleBar(UIElement? titleBar);
}
