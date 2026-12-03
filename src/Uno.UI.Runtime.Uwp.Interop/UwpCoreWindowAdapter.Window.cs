#nullable enable

using System;
using Windows.Foundation;
using Windows.UI.Core;
using Windows.UI.ViewManagement;

namespace Uno.UI.Runtime.Uwp.Interop;

internal sealed partial class UwpCoreWindowAdapter
{
	public UwpRect Bounds { get; private set; }

	public UwpRect VisibleBounds { get; private set; }

	public bool IsVisible { get; private set; } = true;

	public bool IsFullScreen { get; private set; }

	public event EventHandler? SizeChanged;

	public event EventHandler<UwpActivationState>? Activated;

	public event EventHandler<bool>? VisibilityChanged;

	public event EventHandler? Closed;

	public bool TryEnterFullScreen()
	{
		var entered = _view?.TryEnterFullScreenMode() ?? false;
		RefreshWindow();
		return entered;
	}

	public void ExitFullScreen()
	{
		_view?.ExitFullScreenMode();
		RefreshWindow();
	}

	public bool TryResize(double width, double height) => _view?.TryResizeView(new Size(width, height)) ?? false;

	public void SetTitle(string title)
	{
		if (_view is not null)
		{
			_view.Title = title;
		}
	}

	public void SetPointerCursor(int? cursorType)
		=> _window.PointerCursor = cursorType is { } type ? new CoreCursor((CoreCursorType)type, 0) : null;

	public void SetPointerCapture() => _window.SetPointerCapture();

	public void ReleasePointerCapture() => _window.ReleasePointerCapture();

	public bool TryShowInputPane() => TryInputPane(show: true);

	public bool TryHideInputPane() => TryInputPane(show: false);

	private static bool TryInputPane(bool show)
	{
		try
		{
			var pane = InputPane.GetForCurrentView();
			return show ? pane.TryShow() : pane.TryHide();
		}
		catch
		{
			return false;
		}
	}

	private void RefreshWindow()
	{
		Bounds = ToRect(_window.Bounds);
		VisibleBounds = _view is null ? Bounds : ToRect(_view.VisibleBounds);
		IsVisible = _window.Visible;
		IsFullScreen = _view?.IsFullScreenMode ?? false;
	}

	private void SubscribeWindow()
	{
		_window.SizeChanged += OnWindowSizeChanged;
		_window.Activated += OnWindowActivated;
		_window.VisibilityChanged += OnWindowVisibilityChanged;
		_window.Closed += OnWindowClosed;
		_view!.VisibleBoundsChanged += OnVisibleBoundsChanged;
	}

	private void UnsubscribeWindow()
	{
		_window.SizeChanged -= OnWindowSizeChanged;
		_window.Activated -= OnWindowActivated;
		_window.VisibilityChanged -= OnWindowVisibilityChanged;
		_window.Closed -= OnWindowClosed;
		_view!.VisibleBoundsChanged -= OnVisibleBoundsChanged;
	}

	private void OnWindowSizeChanged(CoreWindow sender, WindowSizeChangedEventArgs args)
	{
		RefreshWindow();
		SizeChanged?.Invoke(this, EventArgs.Empty);
	}

	private void OnVisibleBoundsChanged(ApplicationView sender, object args)
	{
		RefreshWindow();
		SizeChanged?.Invoke(this, EventArgs.Empty);
	}

	private void OnWindowActivated(CoreWindow sender, WindowActivatedEventArgs args)
		=> Activated?.Invoke(this, (UwpActivationState)(int)args.WindowActivationState);

	private void OnWindowVisibilityChanged(CoreWindow sender, VisibilityChangedEventArgs args)
	{
		IsVisible = args.Visible;
		VisibilityChanged?.Invoke(this, args.Visible);
	}

	private void OnWindowClosed(CoreWindow sender, CoreWindowEventArgs args)
		=> Closed?.Invoke(this, EventArgs.Empty);
}
