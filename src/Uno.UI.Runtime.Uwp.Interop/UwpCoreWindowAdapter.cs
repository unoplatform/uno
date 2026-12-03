#nullable enable

using System;
using Windows.ApplicationModel.Core;
using Windows.Foundation;
using Windows.UI.Core;
using Windows.UI.ViewManagement;
using WinRT;

namespace Uno.UI.Runtime.Uwp.Interop;

/// <summary>
/// The real-WinRT side of <see cref="IUwpCoreWindowAdapter"/>. Caches what the host reads so properties are
/// safe from any thread, and raises events on the view thread.
/// </summary>
internal sealed partial class UwpCoreWindowAdapter : IUwpCoreWindowAdapter, IDisposable
{
	private readonly CoreWindow _window;
	private readonly CoreDispatcher _dispatcher;
	private readonly int _viewThreadId;

	private ApplicationView? _view;
	private bool _activated;

	public UwpCoreWindowAdapter(CoreWindow window)
	{
		_window = window;
		_dispatcher = window.Dispatcher;
		_viewThreadId = Environment.CurrentManagedThreadId;

		// The projected CoreWindow's native object is an IInspectable, which is the IUnknown DXGI wants.
		CoreWindowUnknown = ((IWinRTObject)window).NativeObject.ThisPtr;

		Bounds = ToRect(window.Bounds);
		VisibleBounds = Bounds;
	}

	/// <summary>Called on the view thread right before the host takes over.</summary>
	internal void Activate(string launchArguments)
	{
		LaunchArguments = launchArguments;

		_view = ApplicationView.GetForCurrentView();
		_view.SetDesiredBoundsMode(ApplicationViewBoundsMode.UseCoreWindow);

		_window.Activate();
		_activated = true;

		RefreshWindow();
		RefreshDisplay();
		RefreshSystem();
		RefreshTheme();

		SubscribeWindow();
		SubscribeDisplay();
		SubscribeSystem();
		SubscribeLifecycle();
		SubscribeInput();
	}

	public nint CoreWindowUnknown { get; }

	public bool HasThreadAccess => Environment.CurrentManagedThreadId == _viewThreadId;

	public void Post(Action action)
		=> _ = _dispatcher.RunAsync(CoreDispatcherPriority.Normal, () => action());

	public void RunMessageLoop() => _dispatcher.ProcessEvents(CoreProcessEventsOption.ProcessUntilQuit);

	public void ProcessPendingEvents() => _dispatcher.ProcessEvents(CoreProcessEventsOption.ProcessAllIfPresent);

	public void Exit() => CoreApplication.Exit();

	public void Dispose()
	{
		if (!_activated)
		{
			return;
		}

		_activated = false;
		UnsubscribeInput();
		UnsubscribeLifecycle();
		UnsubscribeSystem();
		UnsubscribeDisplay();
		UnsubscribeWindow();
	}

	private static UwpRect ToRect(Rect rect) => new(rect.X, rect.Y, rect.Width, rect.Height);

	// WinRT callbacks that arrive on another thread (UISettings, DisplayInformation) hop to the view thread.
	private void RaiseOnViewThread(Action action)
	{
		if (HasThreadAccess)
		{
			action();
		}
		else
		{
			Post(action);
		}
	}
}
