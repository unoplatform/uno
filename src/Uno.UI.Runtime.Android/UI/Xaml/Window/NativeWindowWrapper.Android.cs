#nullable disable

using System;
using System.Threading;
using Android.App;
using Android.Runtime;
using Android.Util;
using Android.Views;
using AndroidX.Core.View;
using Uno.Disposables;
using Uno.Foundation.Logging;
using Uno.UI.Extensions;
using Windows.ApplicationModel.Core;
using Windows.Foundation;
using Windows.Graphics.Display;
using Windows.UI.Core;
using Windows.UI.ViewManagement;
using Size = Windows.Foundation.Size;
using MUX = Microsoft.UI.Xaml;
using Microsoft.UI.Xaml;
using Uno.UI.Runtime.Android;

namespace Uno.UI.Xaml.Controls;

internal class NativeWindowWrapper : NativeWindowWrapperBase, INativeWindowWrapper
{
	private ApplicationActivity _activity;
	private readonly bool _isMainWindow;
	private bool _launchPending;
	private bool _launchMayBeBlocked;
	private bool _activateOnShow;
	private bool _closeRequested;
	private bool _released;
	private string _title;
	private readonly ActivationPreDrawListener _preDrawListener;
	private readonly DisplayInformation _displayInformation;
	private bool _contentViewAttachedToWindow;
	private bool _observesContentViewAttach;

	// Armed on every ApplicationActivity creation so its window's draws wait for a Skia frame; released by the render
	// view once that frame is presented. It lives on the wrapper, which outlives a recreated Activity, so each
	// activity must re-arm it rather than inherit an "already signaled" state.
	private int _awaitingFirstFrame;

	// Set once the main window's first frame is committed, re-armed with the gate. The activity's other windows wait for
	// it: Android removes the splash when any of them draws, and the main window can draw well after the gate releases.
	private int _awaitingMainWindowFrame;

	private Rect _previousTrueVisibleBounds;

	/// <summary>
	/// Creates a wrapper for the window an existing activity already drives.
	/// </summary>
	public NativeWindowWrapper(ApplicationActivity activity)
		: this()
	{
		_activity = activity;
		_isMainWindow = true;
	}

	/// <summary>
	/// Creates a wrapper for a window whose hosting activity does not exist yet. <see cref="ShowCore"/>
	/// launches one, and <see cref="CurrentActivity"/> is set once it adopts this window.
	/// </summary>
	public NativeWindowWrapper()
	{
		_preDrawListener = new ActivationPreDrawListener(this);
		CoreApplication.GetCurrentView().TitleBar.ExtendViewIntoTitleBarChanged += RaiseNativeSizeChanged;

		_displayInformation = DisplayInformation.GetForCurrentViewSafe() ?? throw new InvalidOperationException("DisplayInformation must be available when the window is initialized");
		_displayInformation.DpiChanged += OnDpiChanged;
		DispatchDpiChanged();
	}

	/// <summary>
	/// The main window only hides when closed, as on single-window targets: Android keeps the process,
	/// and the next launch of the app shows it again rather than starting over. Every other window
	/// lives in a task of its own and is gone with it.
	/// </summary>
	public override bool ClosesPermanently => !_isMainWindow;

	internal bool IsMainWindow => _isMainWindow;

	public override object NativeWindow => _activity?.Window;

	/// <summary>
	/// The activity currently driving this window. Updated on activity re-creation, since the
	/// managed Window (and this wrapper) outlive individual activities on Android.
	/// </summary>
	internal ApplicationActivity CurrentActivity
	{
		get => _activity;
		set
		{
			if (ReferenceEquals(_activity, value))
			{
				return;
			}

			var previous = _activity;
			_activity = value;

			// The attach state belongs to the activity's own content view, so a re-created activity starts over.
			if (_observesContentViewAttach)
			{
				if (previous is not null)
				{
					previous.ContentViewAttachedToWindow -= Instance_ContentViewAttachedToWindow;
				}

				if (value is not null)
				{
					value.ContentViewAttachedToWindow += Instance_ContentViewAttachedToWindow;
				}

				_contentViewAttachedToWindow = value?.IsContentViewAttachedToWindow ?? false;
			}

			// A title set before the window had an activity to show it on.
			if (value is not null && _title is not null)
			{
				value.Title = _title;
			}

			CurrentActivityChanged?.Invoke(this, EventArgs.Empty);
		}
	}

	/// <summary>
	/// Raised when another activity takes over this window, so state bound to the previous
	/// activity's render view (such as an active IME session) can rebind.
	/// </summary>
	internal event EventHandler CurrentActivityChanged;

	internal AndroidSkiaXamlRootHost XamlRootHost { get; set; }

	/// <summary>
	/// Raises <see cref="CurrentActivityChanged"/> again once the activity holding this window has
	/// built its render view. The handover itself happens in OnCreate, before anything bound to the
	/// render view (such as the IME plugin) exists to rebind to.
	/// </summary>
	internal void NotifyDrivingActivityReady() => CurrentActivityChanged?.Invoke(this, EventArgs.Empty);

	// Per-window input sources, resolved by each window's InputManager via its IXamlRootHost
	// and fed by the driving activity's native event dispatch.
	internal AndroidCorePointerInputSource PointerSource { get; } = new();

	internal AndroidKeyboardInputSource KeyboardSource { get; } = new();

	private void OnDpiChanged(DisplayInformation sender, object args) => DispatchDpiChanged();

	private void DispatchDpiChanged() =>
		RasterizationScale = (float)_displayInformation.RawPixelsPerViewPixel;

	public override string Title
	{
		get => _title ?? _activity?.Title ?? string.Empty;
		set
		{
			_title = value;

			if (_activity is { } activity)
			{
				activity.Title = value;
			}
		}
	}

	internal int SystemUiVisibility { get; set; }

	internal void OnNativeVisibilityChanged(bool visible) => IsVisible = visible;

	internal void OnActivityCreated() => AddPreDrawListener();

	internal void OnNativeActivated(CoreWindowActivationState state) => ActivationState = state;

	/// <summary>
	/// Called when the activity driving this window finishes. A close the app requested itself has
	/// already run, so only a close by the system (back, recents) is reported to the window.
	/// </summary>
	internal void OnNativeClosed()
	{
		if (!_closeRequested)
		{
			RaiseClosing();
		}

		if (ClosesPermanently)
		{
			Release();
		}
		else
		{
			_closeRequested = false;
		}
	}

	/// <summary>
	/// Closing a window finishes the activity hosting it: a secondary window's task is removed with
	/// it, while the main window's task stays in recents to be launched again.
	/// </summary>
	protected override void CloseCore()
	{
		_closeRequested = true;

		if (_launchPending)
		{
			// Android may still start the activity; it then finds no window to adopt and finishes.
			_launchPending = false;
			ApplicationActivity.CancelLaunch(this);
		}

		if (_activity is { } activity)
		{
			if (!activity.IsFinishing)
			{
				if (_isMainWindow)
				{
					activity.Finish();
				}
				else
				{
					activity.FinishAndRemoveTask();
				}
			}
		}
		else
		{
			// No activity ever adopted this window, so no OnDestroy will release it.
			Release();
		}
	}

	/// <summary>
	/// Drops everything that keeps a permanently closed window reachable from process-wide state.
	/// </summary>
	private void Release()
	{
		if (_released)
		{
			return;
		}

		_released = true;

		CoreApplication.GetCurrentView().TitleBar.ExtendViewIntoTitleBarChanged -= RaiseNativeSizeChanged;
		_displayInformation.DpiChanged -= OnDpiChanged;
		if (MUX.Application.Current is { } application)
		{
			application.RequestedThemeChanged -= OnRequestedThemeChanged;
		}

		if (XamlRoot is { } xamlRoot)
		{
			AndroidSkiaNativeElementHostingExtension.ReleaseNativeElements(xamlRoot);
		}

		// Also unregisters the XamlRoot and releases the window's accessibility adapter.
		XamlRootHost?.Dispose();

		RemovePreDrawListener();

		if (_observesContentViewAttach && _activity is { } activity)
		{
			activity.ContentViewAttachedToWindow -= Instance_ContentViewAttachedToWindow;
		}

		_activity = null;
	}

	internal void RaiseNativeSizeChanged()
	{
		var (windowSize, visibleBounds) = GetVisualBounds();

		var size = new Windows.Graphics.SizeInt32((int)(windowSize.Width * RasterizationScale), (int)(windowSize.Height * RasterizationScale));
		SetGeometry(size, size, new Rect(default, windowSize), visibleBounds);
		ApplySystemOverlaysTheming();

		if (_previousTrueVisibleBounds != visibleBounds)
		{
			_previousTrueVisibleBounds = visibleBounds;

			// Per window: GetForCurrentView() resolves the main window, which would let a
			// secondary window overwrite the main window's visible bounds.
			if (Window?.AppWindow is { } appWindow)
			{
				ApplicationView.GetOrCreateForWindowId(appWindow.Id).SetTrueVisibleBounds(visibleBounds);
			}
		}
	}

	protected override void ShowCore()
	{
		// Skip attaching content to the shared Activity window when a secondary ALC
		// is being hosted (Window.ContentHostOverride != null). EnsureContentView()
		// swaps the Activity's content view, so an ALC window driving ShowCore would
		// take over the host's content. ALC-mode windows normally never reach ShowCore
		// (Window.Activate routes to ActivateAlcWindow once _alcState is set), so this
		// is defensive hardening that mirrors the gating on the iOS window wrappers.
		if (MUX.Window.ContentHostOverride is not null)
		{
			return;
		}

		if (_activity is { } activity)
		{
			ShowForActivity(activity);
		}
	}

	public override void Show(bool activateWindow)
	{
		if (_activity is null && !WasShown && MUX.Window.ContentHostOverride is null)
		{
			// A secondary window has no activity until Android hands it one. Ask for a task to host
			// it, and only report the window shown once an activity adopted it (CompleteDeferredShow):
			// there is no native window before that, and a close could not undo a reported show.
			_activateOnShow |= activateWindow;
			var isForeground = Uno.UI.BaseActivity.Current is not null;
			if (_launchPending && _launchMayBeBlocked && isForeground)
			{
				// Android silently drops activities started from the background, so ask again.
				_launchPending = false;
				ApplicationActivity.CancelLaunch(this);
			}

			if (!_launchPending && !_closeRequested)
			{
				ApplicationActivity.LaunchForWindow(this);
				_launchPending = true;
				_launchMayBeBlocked = !isForeground;
			}

			return;
		}

		base.Show(activateWindow);
	}

	/// <summary>
	/// Runs a show that <see cref="Show"/> deferred because the window had no activity yet.
	/// Called by the adopting activity once its render stack exists; a no-op otherwise.
	/// </summary>
	/// <returns>Whether a deferred show ran.</returns>
	internal bool CompleteDeferredShow()
	{
		if (_launchPending && _activity is not null)
		{
			_launchPending = false;
			var activate = _activateOnShow;
			_activateOnShow = false;
			Show(activate);
			return true;
		}

		return false;
	}

	private void ShowForActivity(ApplicationActivity activity)
	{
		// The main window is shown again after each close, so keep the subscription single.
		MUX.Application.Current.RequestedThemeChanged -= OnRequestedThemeChanged;
		MUX.Application.Current.RequestedThemeChanged += OnRequestedThemeChanged;

		AttachContentView(activity);
	}

	private void OnRequestedThemeChanged(object sender, EventArgs args)
	{
		if (MUX.Application.Current.InitializationComplete)
		{
			ApplySystemOverlaysTheming();
		}
	}

	private void AttachContentView(ApplicationActivity activity)
	{
		// The main window is shown again after each close, so keep the subscription single.
		activity.ContentViewAttachedToWindow -= Instance_ContentViewAttachedToWindow;
		activity.ContentViewAttachedToWindow += Instance_ContentViewAttachedToWindow;
		_observesContentViewAttach = true;
		activity.EnsureContentView();

		// The activity attaches its own surface in OnStart when it adopts an existing window, so the
		// attach can already have happened before this subscription and the event fired with nobody
		// listening. The pre-draw listener holds back every draw pass until this flag is set -- and a
		// window that never draws also never gets its SurfaceView z-ordered behind it -- so seed the
		// flag from the activity's current state rather than relying on the event alone.
		_contentViewAttachedToWindow |= activity.IsContentViewAttachedToWindow;

		ApplySystemOverlaysTheming();
	}

	private void Instance_ContentViewAttachedToWindow(object sender, EventArgs e) =>
		_contentViewAttachedToWindow = true;

	private (Size windowSize, Rect visibleBounds) GetVisualBounds()
	{
		if (_activity is not { Window: not null } activity)
		{
			return default;
		}

		var windowInsets = GetWindowInsets(activity);

		var insetsTypes = WindowInsetsCompat.Type.SystemBars() | WindowInsetsCompat.Type.DisplayCutout(); // == WindowInsets.Type.StatusBars() | WindowInsets.Type.NavigationBars() | WindowInsets.Type.CaptionBar();
		Rect windowBounds;
		Rect visibleBounds;

		var decorView = activity.Window.DecorView;
		var fitsSystemWindows = decorView.FitsSystemWindows;

		var insets = windowInsets?.GetInsets(insetsTypes).ToThickness() ?? default;

		if (this.Log().IsEnabled(LogLevel.Debug))
		{
			this.Log().LogDebug($"Insets: {insets}");
		}

		if (StatusBar.GetForCurrentView().BackgroundColor is { } && (int)Android.OS.Build.VERSION.SdkInt >= 35)
		{
			// quick refresher:
			// - windowBounds: size of the rendered area, its location is ignored/unused
			// - visibleBounds: area WITHIN windowBounds that isn't occluded/blocked by system overlays (status-bar, navigation-bar, etc.)
			//		^ since VB calculated from WB, it is important that WB doesn't have an location/offset to be inherited by VB.

			// see: StatusBar.SetStatusBarBackgroundColor (StatusBar.Android.cs)
			// Setting a non-null StatusBar.Background in v35, will add a padding to the decor-view.
			// This will move down the coordinates system for both windowBounds and visibleBounds,
			// their zero(0,0) will be (0, inset.top) on the physical display.

			var size = GetWindowSize();
			windowBounds = new Rect(0, 0, size.Width, size.Height - insets.Top); // exclude top inset from rendering area
			visibleBounds = windowBounds.DeflateBy(insets with { Top = 0 }); // apply the rest of the insets, skipping Top that is already excluded
		}
		else
		{
			windowBounds = new Rect(default, GetWindowSize());
			visibleBounds = windowBounds.DeflateBy(insets);
		}

		if (this.Log().IsEnabled(LogLevel.Debug))
		{
			this.Log().LogDebug($"WindowBounds: {windowBounds}, VisibleBounds {visibleBounds}");
		}

		var windowBoundsLogical = windowBounds.PhysicalToLogicalPixels();
		var visibleBoundsLogical = visibleBounds.PhysicalToLogicalPixels();

		return (windowBoundsLogical.Size, visibleBoundsLogical);
	}

	private WindowInsetsCompat GetWindowInsets(Activity activity)
	{
		// Prefer the attached window's own insets. CurrentWindowMetrics reports them as if the window
		// filled the display, so in multi-window and freeform it misses the caption bar the system
		// draws over the window -- and the app then lays out underneath it.
		if (activity.Window?.DecorView is { IsAttachedToWindow: true } decorView
			&& ViewCompat.GetRootWindowInsets(decorView) is { } rootInsets)
		{
			return rootInsets;
		}

		if (Android.OS.Build.VERSION.SdkInt >= Android.OS.BuildVersionCodes.R)
		{
			return WindowInsetsCompat.ToWindowInsetsCompat(activity.WindowManager?.CurrentWindowMetrics.WindowInsets);
		}

		return null;
	}

	internal void ApplySystemOverlaysTheming()
	{
		// Only apply theming if the app hasn't explicitly set a foreground
		if (StatusBar.GetForCurrentView().ForegroundColor is null)
		{
			// In edge-to-edge experience we want to adjust the theming of status bar to match the app theme.
			if (Microsoft.UI.Xaml.Application.Current is { } application &&
				_activity?.Window is { DecorView: { FitsSystemWindows: false } decorView } nativeWindow)
			{
				var requestedTheme = application.RequestedTheme;

				var insetsController = WindowCompat.GetInsetsController(nativeWindow, decorView);

				// "appearance light" refers to status bar set to light theme == dark foreground
				insetsController.AppearanceLightStatusBars = requestedTheme == Microsoft.UI.Xaml.ApplicationTheme.Light;
			}
		}
	}

	private Size GetWindowSize()
	{
		if (_activity is not { Window: not null } activity)
		{
			return default;
		}

		Size displaySize = default;

		if (Android.OS.Build.VERSION.SdkInt >= Android.OS.BuildVersionCodes.R)
		{
			var windowMetrics = activity.WindowManager?.CurrentWindowMetrics;
			if (windowMetrics is null)
			{
				return default;
			}

			displaySize = new Size(windowMetrics.Bounds.Width(), windowMetrics.Bounds.Height());
		}
		else
		{
			using var realMetrics = new DisplayMetrics();

#pragma warning disable 618
#pragma warning disable CA1422 // Validate platform compatibility
			activity.WindowManager?.DefaultDisplay.GetRealMetrics(realMetrics);
#pragma warning restore CA1422 // Validate platform compatibility
#pragma warning restore 618

			displaySize = new Size(realMetrics.WidthPixels, realMetrics.HeightPixels);
		}

		return displaySize;
	}

	protected override IDisposable ApplyFullScreenPresenter()
	{
		UpdateFullScreenMode(true);
		return Disposable.Create(() => UpdateFullScreenMode(false));
	}

	private void UpdateFullScreenMode(bool isFullscreen)
	{
		if (_activity is not { Window: not null } activity)
		{
			return;
		}

#pragma warning disable 618
#pragma warning disable CA1422 // Validate platform compatibility
		var uiOptions = (int)activity.Window.DecorView.SystemUiVisibility;
#pragma warning restore CA1422 // Validate platform compatibility

		if (isFullscreen)
		{
			uiOptions |= (int)SystemUiFlags.Fullscreen;
			uiOptions |= (int)SystemUiFlags.ImmersiveSticky;
			uiOptions |= (int)SystemUiFlags.HideNavigation;
			uiOptions |= (int)SystemUiFlags.LayoutHideNavigation;
		}
		else
		{
			uiOptions &= ~(int)SystemUiFlags.Fullscreen;
			uiOptions &= ~(int)SystemUiFlags.ImmersiveSticky;
			uiOptions &= ~(int)SystemUiFlags.HideNavigation;
			uiOptions &= ~(int)SystemUiFlags.LayoutHideNavigation;
		}

#pragma warning disable CA1422 // Validate platform compatibility
		activity.Window.DecorView.SystemUiVisibility = (StatusBarVisibility)uiOptions;
#pragma warning restore CA1422 // Validate platform compatibility
#pragma warning restore 618
	}

	internal void ArmFirstFrameGate()
	{
		Volatile.Write(ref _awaitingMainWindowFrame, 1);
		Volatile.Write(ref _awaitingFirstFrame, 1);
	}

	/// <summary>
	/// Called on the GL/Vulkan render thread after each presented frame.
	/// Returns true only for the frame that released an armed gate.
	/// </summary>
	internal bool TryReleaseFirstFrameGate()
		=> Volatile.Read(ref _awaitingFirstFrame) == 1 && Interlocked.Exchange(ref _awaitingFirstFrame, 0) == 1;

	/// <summary>
	/// Holds the draws of another window of the activity until the main window has drawn. Android removes the splash once
	/// any of the activity's windows draws, which would otherwise leave the main window on screen undrawn: black.
	/// </summary>
	internal void HoldDrawsUntilMainWindowDrawn(View view) => view.ViewTreeObserver.AddOnPreDrawListener(new MainWindowDrawHold(this, view));

	private void OnMainWindowDrawing(View decorView)
	{
		var drawn = new Java.Lang.Runnable(() => Volatile.Write(ref _awaitingMainWindowFrame, 0));
		if (OperatingSystem.IsAndroidVersionAtLeast(29))
		{
			decorView.ViewTreeObserver.RegisterFrameCommitCallback(drawn);
		}
		else
		{
			decorView.Post(drawn);
		}
	}

	private void AddPreDrawListener()
	{
		if (_activity?.Window?.DecorView is { } decorView)
		{
			decorView.ViewTreeObserver.AddOnPreDrawListener(_preDrawListener);
		}
	}

	private void RemovePreDrawListener()
	{
		if (_activity?.Window?.DecorView is { } decorView)
		{
			decorView.ViewTreeObserver.RemoveOnPreDrawListener(_preDrawListener);
		}
	}

	private sealed class ActivationPreDrawListener : Java.Lang.Object, ViewTreeObserver.IOnPreDrawListener
	{
		private readonly NativeWindowWrapper _windowWrapper;

		public ActivationPreDrawListener(NativeWindowWrapper windowWrapper)
		{
			_windowWrapper = windowWrapper;
		}

		public ActivationPreDrawListener(IntPtr handle, JniHandleOwnership transfer)
			: base(handle, transfer)
		{
		}

		public bool OnPreDraw()
		{
			if (_windowWrapper._contentViewAttachedToWindow
				&& Volatile.Read(ref _windowWrapper._awaitingFirstFrame) == 0)
			{
				_windowWrapper.RemovePreDrawListener();
				if (_windowWrapper._activity.Window?.DecorView is { } decorView)
				{
					_windowWrapper.OnMainWindowDrawing(decorView);
				}
				return true;
			}

			return false;
		}
	}

	private sealed class MainWindowDrawHold : Java.Lang.Object, ViewTreeObserver.IOnPreDrawListener
	{
		private readonly NativeWindowWrapper _windowWrapper;
		private readonly View _view;

		public MainWindowDrawHold(NativeWindowWrapper windowWrapper, View view)
		{
			_windowWrapper = windowWrapper;
			_view = view;
		}

		public MainWindowDrawHold(IntPtr handle, JniHandleOwnership transfer)
			: base(handle, transfer)
		{
		}

		public bool OnPreDraw()
		{
			if (Volatile.Read(ref _windowWrapper._awaitingMainWindowFrame) != 0)
			{
				return false;
			}

			_view.ViewTreeObserver.RemoveOnPreDrawListener(this);
			return true;
		}
	}
}
