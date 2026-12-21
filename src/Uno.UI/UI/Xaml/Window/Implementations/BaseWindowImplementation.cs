#nullable enable

using System;
using System.Diagnostics.CodeAnalysis;
using Uno.Foundation.Logging;
using Windows.Foundation;
using Windows.UI.Core;
using Microsoft.UI.Xaml;
using Windows.UI.ViewManagement;
using Uno.Helpers.Theming;
using Uno.UI.Core;
using Microsoft.UI.Windowing;
using Uno.Disposables;

using WindowSizeChangedEventArgs = Microsoft.UI.Xaml.WindowSizeChangedEventArgs;
using WindowActivatedEventArgs = Microsoft.UI.Xaml.WindowActivatedEventArgs;
using Microsoft.UI.Input;

namespace Uno.UI.Xaml.Controls;

internal abstract partial class BaseWindowImplementation : IWindowImplementation
{
	private CoreWindowActivationState _lastActivationState = CoreWindowActivationState.Deactivated;
	private Size _lastSize = new Size(-1, -1);

	private bool _isClosing;
	private bool _isClosed;

	private bool _contentLoaded;
	private bool _activationRequested;
	private bool _splashDismissed;

	private AppWindowClosingEventArgs? _appWindowClosingEventArgs;

#pragma warning disable CS0649
	public BaseWindowImplementation(Window window)
	{
		Window = window ?? throw new System.ArgumentNullException(nameof(window));

		ApplicationHelper.AddWindow(window);
	}

	public event TypedEventHandler<object, Microsoft.UI.Xaml.WindowSizeChangedEventArgs>? SizeChanged;
	public event TypedEventHandler<object, Microsoft.UI.Xaml.WindowActivatedEventArgs>? Activated;
	public event TypedEventHandler<object, WindowEventArgs>? Closed;
	public event TypedEventHandler<object, Microsoft.UI.Xaml.WindowVisibilityChangedEventArgs>? VisibilityChanged;

	public void RaiseActivated(WindowActivatedEventArgs args)
		=> Activated?.Invoke(Window, args);

	public void RaiseClosed(WindowEventArgs args)
		=> Closed?.Invoke(Window, args);

	public void RaiseSizeChanged(WindowSizeChangedEventArgs args)
		=> SizeChanged?.Invoke(Window, args);

	public void RaiseVisibilityChanged(Microsoft.UI.Xaml.WindowVisibilityChangedEventArgs args)
		=> VisibilityChanged?.Invoke(Window, args);

	protected Window Window { get; }

	public INativeWindowWrapper? NativeWindowWrapper { get; private set; }

	public abstract CoreWindow? CoreWindow { get; }

	public bool Visible => NativeWindowWrapper?.IsVisible ?? false;

	public bool IsClosing => _isClosing;

	private bool IsClosingCancellable =>
		NativeWindowWrapper?.IsClosingCancellable ?? NativeWindowFactory.SupportsClosingCancellation;

	public abstract UIElement? Content { get; set; }

	public abstract XamlRoot? XamlRoot { get; }

	public string Title
	{
		get => NativeWindowWrapper is { } wrapper ? wrapper.Title : Window.AppWindow.Title;
		set
		{
			if (NativeWindowWrapper is { } wrapper)
			{
				wrapper.Title = value;
			}
			else
			{
				// No native window yet (or none at all for a hosted ALC window): AppWindow caches the
				// title and applies it if a native window is attached later.
				Window.AppWindow.Title = value;
			}
		}
	}

	public Rect Bounds => NativeWindowWrapper?.Bounds ?? default;

	public object? NativeWindow => NativeWindowWrapper?.NativeWindow;

	public virtual void Initialize()
	{
		InitializeNativeWindow();
	}

	public virtual void Activate()
	{
		if (NativeWindowFactory.SupportsMultipleWindows && _isClosed)
		{
			throw new InvalidOperationException("Cannot reactivate a closed window.");
		}

		if (NativeWindowWrapper is null)
		{
			throw new InvalidOperationException("Native window is not initialized.");
		}

		if (!NativeWindowWrapper.WasShown)
		{
			SetVisibleBoundsFromNative();
		}

		_activationRequested = true;
		TryActivate();
	}

	[MemberNotNull(nameof(NativeWindowWrapper))]
	protected void InitializeNativeWindow()
	{
		if (XamlRoot is null)
		{
			throw new InvalidOperationException("XamlRoot is not initialized for this window.");
		}

		var nativeWindow = NativeWindowFactory.CreateWindow(Window, XamlRoot);

		if (nativeWindow is null)
		{
			throw new InvalidOperationException("This platform does not support creating secondary windows yet.");
		}

		nativeWindow.ActivationChanged += OnNativeActivationChanged;
		nativeWindow.VisibilityChanged += OnNativeVisibilityChanged;
		nativeWindow.SizeChanged += OnNativeSizeChanged;
		nativeWindow.Closing += OnNativeClosing;
		nativeWindow.Shown += OnNativeShown;
		nativeWindow.VisibleBoundsChanged += OnNativeVisibleBoundsChanged;

		NativeWindowWrapper = nativeWindow;
		Window.AppWindow.SetNativeWindow(nativeWindow);
		InputNonClientPointerSource.EnsureForAppWindow(Window.AppWindow);
		OnNativeSizeChanged(null, new Size(nativeWindow.Bounds.Width, nativeWindow.Bounds.Height));
		SetVisibleBoundsFromNative();
	}

	private void OnNativeClosing(object? sender, Microsoft.UI.Windowing.AppWindowClosingEventArgs e)
	{
		// Only raise AppWindow.Closing if the window is not closed programmatically.
		if (!_isClosing)
		{
			using var cleanup = Disposable.Create(() =>
			{
				_appWindowClosingEventArgs = null;
			});

			_appWindowClosingEventArgs = e;

			Window.AppWindow.RaiseClosing(e);

			if (_isClosed)
			{
				// A handler closed the window (Window.Close(), Application.Exit()), leaving its native close to this request.
				e.Cancel = false;
				return;
			}

			if (e.Cancel && IsClosingCancellable)
			{
				return;
			}

			if (e.Cancel && !IsClosingCancellable)
			{
				if (this.Log().IsWarningEnabled())
				{
					this.Log().Warn("Closing event was cancelled, but the platform does not support cancellation.");
				}
			}


			// If the closing event was not cancelled, close the window.
			e.Cancel = !Close();
		}
	}

	private void OnNativeShown(object? sender, EventArgs e) => ContentManager.TryLoadRootVisual(XamlRoot!);

	private void OnNativeSizeChanged(object? sender, Size size)
	{
		if (_lastSize == size)
		{
			return;
		}

		_lastSize = size;

		OnSizeChanged(size);
		// The wrapper stages the visible bounds with the size: apply them before any event, so that
		// ApplicationView.VisibleBoundsChanged, Window.SizeChanged and XamlRoot.Changed all see both.
		SetVisibleBoundsFromNative();
#if __SKIA__
		XamlRoot?.InvalidateMeasure(); //TODO:MZ: Should notify before or after?
#endif
		var windowSizeChanged = new WindowSizeChangedEventArgs(size);
		// There are two "versions" of WindowSizeChangedEventArgs in Uno currently
		// when using WinUI, we need to use "legacy" version to work with CoreWindow
		// (which will eventually be removed as a legacy API as well.
		var coreWindowSizeChangedEventArgs = new Windows.UI.Core.WindowSizeChangedEventArgs(size);

		RaiseSizeChanged(windowSizeChanged);
	}

	private void OnNativeVisibleBoundsChanged(object? sender, Rect args) => SetVisibleBoundsFromNative();

	private void SetVisibleBoundsFromNative()
	{
		if (XamlRoot?.VisualTree is { } visualTree && NativeWindowWrapper is { } wrapper)
		{
			visualTree.VisibleBounds = wrapper.VisibleBounds;
		}
	}

	protected virtual void OnSizeChanged(Size newSize) { }

	private void OnNativeVisibilityChanged(object? sender, bool isVisible)
	{
		if (NativeWindowWrapper is not { WasShown: true })
		{
			return;
		}

		if (this.Log().IsEnabled(LogLevel.Debug))
		{
			this.Log().LogDebug($"Window visibility changing to {isVisible}");
		}

		RaiseWindowVisibilityChangedEvent(isVisible);
		SystemThemeHelper.RefreshSystemTheme();
	}

	private void OnNativeActivationChanged(object? sender, CoreWindowActivationState state)
	{
		if (NativeWindowWrapper is not { WasShown: true })
		{
			return;
		}

		OnActivationStateChanged(state);
	}

	private void OnActivationStateChanged(CoreWindowActivationState state)
	{
		if (_lastActivationState == state)
		{
			return;
		}

		if (this.Log().IsEnabled(LogLevel.Debug))
		{
			this.Log().LogDebug($"Window activating with {state} state.");
		}

		_lastActivationState = state;
		var activatedEventArgs = new WindowActivatedEventArgs((WindowActivationState)state);
		// There are two "versions" of WindowActivatedEventArgs in Uno currently
		// when using WinUI, we need to use "legacy" version to work with CoreWindow
		// (which will eventually be removed as a legacy API as well.
		var coreWindowActivatedEventArgs = new Windows.UI.Core.WindowActivatedEventArgs(state);
		CoreWindow?.OnActivated(coreWindowActivatedEventArgs);
		InputActivationListener.SetStateForWindowId(
			Window.AppWindow.Id,
			state == CoreWindowActivationState.Deactivated ? InputActivationState.Deactivated : InputActivationState.Activated);
		RaiseActivated(activatedEventArgs);
		SystemThemeHelper.RefreshSystemTheme();
		if (!FeatureConfiguration.DebugOptions.PreventKeyboardStateTrackerFromResettingOnWindowActivationChange)
		{
			KeyboardStateTracker.Reset();
		}
	}

	public bool Close()
	{
		if (!_isClosed && !_isClosing)
		{
			bool cancelGuard = false;
			bool closedRaised = false;
			using var guard = Disposable.Create(() =>
			{
				_isClosing = false;

				if (!cancelGuard)
				{
					// in case of any failure, closing and closed states
					// will reset so that closing operation can be attempted again
					_isClosed = false;
				}

				// An Application.Exit() called from a Closed handler decides whether the app quits once the window is done closing.
				Application.Current?.OnWindowCloseEnded(Window, closedHandlerFailed: !closedRaised);
			});

			_isClosing = true;
			// Create and populate the window closed event args
			WindowEventArgs windowClosedEventArgs = new WindowEventArgs();
			windowClosedEventArgs.Handled = false;

			// Raise the window closed event
			RaiseClosed(windowClosedEventArgs);
			closedRaised = true;

			if (windowClosedEventArgs.Handled)
			{
				// don't proceed to close if closing event has been handled
				// _isClosing will get reset to false

				if (!IsClosingCancellable)
				{
					if (this.Log().IsWarningEnabled())
					{
						this.Log().Warn("Window.Closed event was cancelled, but the platform does not support cancellation.");
					}
				}
				else
				{
					return false;
				}
			}

			// Window.PrepareToClose();

			if (NativeWindowFactory.SupportsMultipleWindows)
			{
				// set these to null before marking window as closed as they fail if called after m_bIsClosed is set
				// because they check if window is closed already
				Window.SetTitleBar(null);
				Window.Content = null;

				// _windowChrome.SetDesktopWindow(null);

				// Mark Desktop Window instance as 'closed'
				_isClosed = true;
			}

			cancelGuard = true; // success, no need to reset closing and closed states

			// if (!_minimizedOrHidden)
			{
				// if this call fails, we don't want to reset shutdown status
				// beter to crash
				RaiseWindowVisibilityChangedEvent(false);
			}


			// Close native window, cleanup, and unregister from hwnd mapping from DXamlCore
			Shutdown();

			return true;
		}

		return false;
	}

	private void Shutdown()
	{
		if (NativeWindowFactory.SupportsMultipleWindows)
		{
			ApplicationHelper.RemoveWindow(Window);
		}

		if (NativeWindowWrapper is null)
		{
			throw new InvalidOperationException("Native window is not initialized.");
		}

		NativeWindowWrapper.Hide();

		// Allow the window to be re-shown on single-window targets.
		if (!NativeWindowFactory.SupportsMultipleWindows)
		{
			NativeWindowWrapper.WasShown = false;
		}

		// If AppWindow closing is in progress, it means the native window
		// itself triggered the closure and is already being closed.
		if (_appWindowClosingEventArgs is null)
		{
			NativeWindowWrapper.Close();
		}
	}

	private void RaiseWindowVisibilityChangedEvent(bool isVisible)
	{
		CoreWindow?.OnVisibilityChanged(new VisibilityChangedEventArgs() { Visible = isVisible });
		RaiseVisibilityChanged(new Microsoft.UI.Xaml.WindowVisibilityChangedEventArgs(isVisible));
	}

	public void NotifyContentLoaded()
	{
		_contentLoaded = true;

		TryActivate();
	}

	private void TryActivate()
	{
		// To actually activate, both conditions must be true:
		// 1. The content must be loaded
		// 2. The activation must be requested by the user
		if (_contentLoaded && _activationRequested)
		{
			NativeWindowWrapper?.Show(true);

			OnActivationStateChanged(CoreWindowActivationState.CodeActivated);

			if (!_splashDismissed)
			{
				DismissSplashScreenPlatform();
				_splashDismissed = true;
			}
		}
	}

	partial void DismissSplashScreenPlatform();

	public virtual void SetTitleBar(UIElement? titleBar) { }
}
