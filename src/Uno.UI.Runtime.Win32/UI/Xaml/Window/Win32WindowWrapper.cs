using System;
using Uno.UI.Composition.Drawing;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.UI.Input;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Media;
using Uno.Disposables;
using Uno.Foundation.Logging;
using Uno.Helpers.Theming;
using Uno.UI.Hosting;
using Uno.UI.NativeElementHosting;
using Uno.UI.Runtime;
using Uno.UI.Runtime.Win32.UI.Xaml.Window;
using Uno.UI.Xaml.Controls;
using Uno.UI.Xaml.Core;
using Windows.Devices.Input;
using Windows.Foundation;
using Windows.Graphics;
using Windows.UI.Core;
using Windows.UI.ViewManagement;
using Windows.Win32;
using Windows.Win32.Foundation;
using Windows.Win32.Graphics.Dwm;
using Windows.Win32.Graphics.Gdi;
using Windows.Win32.UI.HiDpi;
using Windows.Win32.UI.WindowsAndMessaging;
using Uno.UI.Dispatching;
using Point = System.Drawing.Point;


namespace Uno.UI.Runtime.Win32;

internal partial class Win32WindowWrapper : NativeWindowWrapperBase, IXamlRootHost, IAccessibilityOwner
{
	private const string WindowClassName = "UnoPlatformRegularWindow";

	// _windowClass must be statically stored, otherwise lpfnWndProc will get collected and the CLR will throw some weird exceptions
	// ReSharper disable once PrivateFieldCanBeConvertedToLocalVariable
	private static readonly WNDCLASSEXW _windowClass;

	// This is necessary to be able to direct the very first WndProc call of a window to the correct window wrapper.
	// That first call is inside CreateWindow, so we don't have a HWND yet. The alternative would be to create a new
	// window class (and a new WndProc) per window, but that sounds excessive.
	private static Win32WindowWrapper? _wrapperForNextCreateWindow;
	private static readonly Dictionary<HWND, Win32WindowWrapper> _hwndToWrapper = new();

	private readonly HWND _hwnd;

	// The negotiated backend's drawing factory, so native-element hosting composes clip geometry through the
	// same factory the renderer uses (rather than the global DrawingFactory.Current).
	internal IDrawingFactory GraphicsFactory { get; private set; } = null!;
	private FrameworkElement? _frameThemeSource;

	// The window's CompositionTarget reads this when it first needs a backend, so it never records under
	// one and presents under another.
	IDrawingFactory? IXamlRootHost.Renderer => _renderer;

	private Win32Accessibility? _accessibility;
	private bool _rendererDisposed;
	private bool _forcePaintOnNextEraseBkgndOrNcPaint = true;

	private string? _iconPath;
	private HICON _smallIcon;
	private HICON _bigIcon;
	private static readonly int s_taskbarIconSize = Environment.OSVersion.Version.Major >= 10 ? 24 : 32;

	static unsafe Win32WindowWrapper()
	{
		using var lpClassName = new Win32Helper.NativeNulTerminatedUtf16String(WindowClassName);

		_windowClass = new WNDCLASSEXW
		{
			cbSize = (uint)Marshal.SizeOf<WNDCLASSEXW>(),
			lpfnWndProc = &WndProc,
			hInstance = Win32Helper.GetHInstance(),
			lpszClassName = lpClassName,
			style = WNDCLASS_STYLES.CS_HREDRAW | WNDCLASS_STYLES.CS_VREDRAW // https://learn.microsoft.com/en-us/windows/win32/winmsg/window-class-styles
		};

		var classAtom = PInvoke.RegisterClassEx(_windowClass);
		if (classAtom is 0)
		{
			throw new InvalidOperationException($"{nameof(PInvoke.RegisterClassEx)} failed: {Win32Helper.GetErrorMessage()}");
		}
	}

	private bool _launchWindowingModeApplied;

	// https://learn.microsoft.com/en-us/windows/win32/learnwin32/creating-a-window
	public Win32WindowWrapper(Window window, XamlRoot xamlRoot) : base(window, xamlRoot)
	{
		var success = PInvoke.SetThreadDpiAwarenessContext(DPI_AWARENESS_CONTEXT.DPI_AWARENESS_CONTEXT_PER_MONITOR_AWARE_V2) != 0;
		if (!success) { this.LogError()?.Error($"{nameof(PInvoke.SetThreadDpiAwarenessContext)} failed: {Win32Helper.GetErrorMessage()}"); }

		_hwnd = CreateWindow();

		window.AppWindow.SetNativeWindow(this);

		XamlRootMap.Register(xamlRoot, this);

		Win32SystemThemeHelperExtension.Instance.SystemThemeChanged += OnSystemThemeChanged;
		window.ContentChanged += OnWindowContentChanged;
		OnSystemThemeChanged(Win32SystemThemeHelperExtension.Instance, EventArgs.Empty);

		UpdateWindowPropertiesFromPackage();

		Win32Host.RegisterWindow(_hwnd);

		// Register the per-kind window+context factory and negotiate; the app-registered backend owns the kind order.
		GraphicsRegistry.ContextFactory = kind => Task.FromResult(CreateWindowAndContext(kind));

		var init = GraphicsRegistry.Initialize();
		_context = init.Context;
		GraphicsFactory = init.DrawingFactory;
		_renderer = init.Renderer;

		Microsoft.UI.Composition.Compositor.GetSharedCompositor().IsSoftwareRenderer = init.Context.Kind == GraphicsContextKind.Software;

		InitializeRenderThread();


		PointerCursor = new CoreCursor(CoreCursorType.Arrow, 0);

		// synchronously initialize Position and Size here before anyone reads their values
		OnWindowSizeOrLocationChanged();
		var dpiChanged = UpdateDisplayInfo();
		PublishChanges();
		if (dpiChanged)
		{
			_displayInformation?.NotifyDpiChanged();
		}
		if (Win32DisplayScale.Override is { } scaleOverride)
		{
			ResizeForDisplayScaleOverride(scaleOverride);
		}
		else if (RasterizationScale != 1)
		{
			// https://github.com/unoplatform/uno/issues/20021
			Resize(new SizeInt32((int)(Size.Width * RasterizationScale), (int)(Size.Height * RasterizationScale)));
		}

		window.AppWindow.TitleBar.Changed += OnAppWindowTitleBarChanged;
		UpdateClientAreaExtension();

		InitializeAccessibility();
	}

	private void OnAppWindowTitleBarChanged(object? sender, EventArgs e)
	{
		if (_window is null)
		{
			throw new InvalidOperationException("Cannot extend client area before the Window is set.");
		}

		if (!WasShown)
		{
			return;
		}

		UpdateClientAreaExtension();
	}

	public static IEnumerable<HWND> GetHwnds() => _hwndToWrapper.Keys;

	public static void CloseAllWindows()
	{
		foreach (var hwnd in _hwndToWrapper.Keys.ToList())
		{
			if (_hwndToWrapper.TryGetValue(hwnd, out var wrapper))
			{
				wrapper.CloseCore();
			}
		}
	}

	private void OnSystemThemeChanged(object? _, EventArgs __) => UpdateFrameTheme();

	private bool _canRevealBackdrop = true;
	private HMONITOR _backdropMonitor;

	private void OnContentActualThemeChanged(FrameworkElement sender, object args) => UpdateFrameTheme();

	// MUX retargets the backdrop theme source on XamlRoot.Changed (SystemBackdrop_Partial.cpp).
	private void OnWindowContentChanged(object? sender, EventArgs args) => UpdateFrameTheme();

	/// <summary>
	/// Applies the theme DWM uses for this window's caption and, on Windows 11, for the tint of a
	/// system backdrop.
	/// </summary>
	/// <remarks>
	/// MUX drives <c>SystemBackdropConfiguration.Theme</c> from <c>XamlRoot.Content.ActualTheme</c>
	/// (SystemBackdrop_Partial.cpp), so an app running light on a dark desktop gets a light material.
	/// DWM exposes a single per-window flag for both the material tint and the caption, so this follows
	/// the content's theme rather than the desktop's.
	/// </remarks>
	private unsafe void UpdateFrameTheme()
	{
		var content = _window?.Content as FrameworkElement;
		if (!ReferenceEquals(content, _frameThemeSource))
		{
			if (_frameThemeSource is not null)
			{
				_frameThemeSource.ActualThemeChanged -= OnContentActualThemeChanged;
			}

			_frameThemeSource = content;
			if (content is not null)
			{
				content.ActualThemeChanged += OnContentActualThemeChanged;
			}
		}

		BOOL value = _frameThemeSource is { } themeSource
			? themeSource.ActualTheme == ElementTheme.Dark
			: Application.Current?.RequestedTheme == ApplicationTheme.Dark;

		var hResult = PInvoke.DwmSetWindowAttribute(_hwnd, DWMWINDOWATTRIBUTE.DWMWA_USE_IMMERSIVE_DARK_MODE, &value, (uint)Marshal.SizeOf(value));
		if (hResult.Failed)
		{
			this.LogError()?.Error($"{nameof(PInvoke.DwmSetWindowAttribute)} failed: {Win32Helper.GetErrorMessage(hResult)}");
		}
	}

	// Applied when the window is first shown: AppWindow.SetNativeWindow resets the presenter after the wrapper is constructed.
	private void ApplyPreferredLaunchWindowingMode()
	{
		if (Window is not { } window)
		{
			return;
		}

		// The main window is Window.InitialWindow, the first window created: a late Window.Current call can replace it.
		var mode = ApplicationView.PreferredLaunchWindowingMode;
		var decision = LaunchWindowingModeResolver.Resolve(
			mode,
			isMainWindow: window == Window.InitialWindow,
			_launchWindowingModeApplied,
			hasOverlappedPresenter: window.AppWindow.Presenter is OverlappedPresenter);

		if (decision is not (LaunchWindowingDecision.NotMainWindow or LaunchWindowingDecision.AlreadyApplied))
		{
			_launchWindowingModeApplied = true;
		}

		try
		{
			switch (decision)
			{
				case LaunchWindowingDecision.NotMainWindow:
					this.LogDebug()?.Debug("Skipping the preferred launch windowing mode: not the main window.");
					break;
				case LaunchWindowingDecision.AlreadyApplied:
					this.LogDebug()?.Debug("Skipping the preferred launch windowing mode: already applied.");
					break;
				case LaunchWindowingDecision.CustomPresenter:
					this.LogDebug()?.Debug($"Skipping the preferred launch windowing mode: the app set a {window.AppWindow.Presenter.Kind} presenter.");
					break;
				case LaunchWindowingDecision.FullScreen:
					window.AppWindow.SetPresenter(AppWindowPresenterKind.FullScreen);
					break;
				case LaunchWindowingDecision.Maximize:
					_pendingState ??= OverlappedPresenterState.Maximized;
					break;
				case LaunchWindowingDecision.CompactOverlayUnsupported:
					this.LogWarn()?.Warn($"{nameof(ApplicationViewWindowingMode.CompactOverlay)} launch mode is not supported on Win32, using {nameof(ApplicationViewWindowingMode.Auto)}.");
					break;
			}
		}
		catch (Exception e)
		{
			this.LogError()?.Error($"Failed to apply the preferred launch windowing mode {mode}.", e);
			RestoreDefaultPresenter(window);
		}
	}

	// The launch mode is only applied over the default overlapped presenter, so that is what a failed attempt goes back to.
	private void RestoreDefaultPresenter(Window window)
	{
		try
		{
			if (window.AppWindow.Presenter is not OverlappedPresenter)
			{
				window.AppWindow.SetPresenter(AppWindowPresenterKind.Default);
			}
		}
		catch (Exception e)
		{
			this.LogError()?.Error("Failed to restore the default presenter after the launch windowing mode failed.", e);
		}
	}

	private unsafe HWND CreateWindow()
	{
		using var title = new Win32Helper.NativeNulTerminatedUtf16String("Uno Platform");

		var preferredWindowSize = ApplicationView.PreferredLaunchViewSize;
		if (preferredWindowSize.IsEmpty)
		{
			preferredWindowSize = new Size(InitialWidth, InitialHeight);
		}

		using var lpClassName = new Win32Helper.NativeNulTerminatedUtf16String(WindowClassName);

		_wrapperForNextCreateWindow = this;
		var hwnd = PInvoke.CreateWindowEx(
			0,
			lpClassName,
			title,
			WINDOW_STYLE.WS_OVERLAPPEDWINDOW,
			PInvoke.CW_USEDEFAULT,
			PInvoke.CW_USEDEFAULT,
			(int)preferredWindowSize.Width,
			(int)preferredWindowSize.Height,
			HWND.Null,
			HMENU.Null,
			Win32Helper.GetHInstance(),
			null);
		_wrapperForNextCreateWindow = null;

		if (hwnd == HWND.Null)
		{
			throw new InvalidOperationException($"{nameof(PInvoke.CreateWindowEx)} failed: {Win32Helper.GetErrorMessage()}");
		}

		var success = PInvoke.RegisterTouchWindow(hwnd, 0);
		if (!success) { this.LogError()?.Error($"{nameof(PInvoke.RegisterTouchWindow)} failed: {Win32Helper.GetErrorMessage()}"); }
		var success2 = PInvoke.EnableMouseInPointer(true);
		if (!success2) { this.LogError()?.Error($"{nameof(PInvoke.EnableMouseInPointer)} failed: {Win32Helper.GetErrorMessage()}"); }
		return hwnd;
	}

	[UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall)])]
	private static LRESULT WndProc(HWND hwnd, uint msg, WPARAM wParam, LPARAM lParam)
	{
		try
		{
			if (_wrapperForNextCreateWindow is { } wrapper)
			{
				_hwndToWrapper[hwnd] = _wrapperForNextCreateWindow;
			}
			else if (!_hwndToWrapper.TryGetValue(hwnd, out wrapper))
			{
				throw new Exception($"{nameof(WndProc)} was fired on a {nameof(HWND)} before it was added to, or after it was removed from, {nameof(_hwndToWrapper)}.");
			}
			return wrapper.WndProcInner(hwnd, msg, wParam, lParam);
		}
		catch (Exception e)
		{
			typeof(Win32WindowWrapper).LogError()?.Error($"An unhandled exception was thrown while processing win32 message 0x{msg:X4}.", e);
			return PInvoke.DefWindowProc(hwnd, msg, wParam, lParam);
		}
	}

	private unsafe LRESULT WndProcInner(HWND hwnd, uint msg, WPARAM wParam, LPARAM lParam)
	{
		Debug.Assert(_hwnd == HWND.Null || hwnd == _hwnd); // the null check is for when this method gets called inside CreateWindow before setting _hwnd

		// WinUI forwards every WM_GETOBJECT object id to UiaReturnRawElementProvider
		// (CJupiterWindow::WndProc -> CJupiterControl::HandleGetObjectMessage), which lets the
		// UIA-to-MSAA bridge answer legacy OBJID_CLIENT requests too.
		if (msg == Win32UIAutomationInterop.WM_GETOBJECT)
		{
			return Win32UIAutomationInterop.HandleGetObject(
				hwnd, wParam, lParam, _accessibility?.RootProvider);
		}

		if (TryHandleCustomCaptionMessage(hwnd, msg, wParam, lParam, out var customCaptionResult))
		{
			return customCaptionResult;
		}

		switch (msg)
		{
			case PInvoke.WM_NCPAINT:
				if (_forcePaintOnNextEraseBkgndOrNcPaint)
				{
					SynchronousRenderAndDraw(true);
				}
				break;
			case PInvoke.WM_ACTIVATE:
				OnWmActivate(wParam, lParam);
				return new LRESULT(0);
			case PInvoke.WM_CLOSE:
				if (OnWmClose())
				{
					return new LRESULT(0);
				}
				break;
			case PInvoke.WM_DESTROY:
				OnWmDestroy();
				return new LRESULT(0);
			case PInvoke.WM_DPICHANGED:
				OnWmDpiChanged(wParam, lParam);
				return new LRESULT(0);
			case PInvoke.WM_GETDPISCALEDSIZE when Win32DisplayScale.Override is not null:
				if (OnWmGetDpiScaledSize(wParam, lParam))
				{
					return new LRESULT(1);
				}
				break;
			case PInvoke.WM_DISPLAYCHANGE:
				UpdateDisplayInfo();
				UpdateCanRevealBackdrop(displaysChanged: true);
				// An idle window otherwise keeps its out-of-date swapchain until something else asks for a frame.
				_renderThread?.SignalNewFrame();
				break;
			case PInvoke.WM_SIZE:
				this.LogTrace()?.Trace($"WndProc received a {nameof(PInvoke.WM_SIZE)} message.");
				UpdateWindowState(wParam);
				OnGeometryChanged();
				// The largest overlap decides the window's monitor, so a resize can change it without a WM_MOVE.
				UpdateCanRevealBackdrop();
				return new LRESULT(0);
			case PInvoke.WM_MOVE:
				this.LogTrace()?.Trace($"WndProc received a {nameof(PInvoke.WM_MOVE)} message.");
				UpdateWindowStateFromWindow();
				OnGeometryChanged();
				UpdateCanRevealBackdrop();
				// No present here: the DWM backing surface survives the move, and the OS
				// invalidates any region needing repaint via WM_PAINT.
				return new LRESULT(0);
			case PInvoke.WM_PAINT:
				// Signal the render thread to re-blit the current frame; DefWindowProc
				// validates the update region via BeginPaint/EndPaint.
				_renderThread?.SignalNewFrame();
				break;
			case PInvoke.WM_GETMINMAXINFO:
				this.LogTrace()?.Trace($"WndProc received a {nameof(PInvoke.WM_GETMINMAXINFO)} message.");
				if (Window?.AppWindow?.Presenter is OverlappedPresenter overlappedPresenter)
				{
					int minWidth = overlappedPresenter.PreferredMinimumWidth ?? 0;
					int minHeight = overlappedPresenter.PreferredMinimumHeight ?? 0;
					int maxWidth = overlappedPresenter.PreferredMaximumWidth ?? int.MaxValue;
					int maxHeight = overlappedPresenter.PreferredMaximumHeight ?? int.MaxValue;

					MINMAXINFO* info = (MINMAXINFO*)lParam.Value;
					info->ptMinTrackSize = new Point(minWidth, minHeight);
					info->ptMaxTrackSize = new Point(maxWidth, maxHeight);
				}
				return new LRESULT(0);
			case PInvoke.WM_ERASEBKGND:
				this.LogTrace()?.Trace($"WndProc received a {nameof(PInvoke.WM_ERASEBKGND)} message.");
				if (_forcePaintOnNextEraseBkgndOrNcPaint)
				{
					_forcePaintOnNextEraseBkgndOrNcPaint = false;
					// Signal the render thread to re-blit. The first frame was already painted
					// by ShowCore (which waited for present), so the framebuffer has content.
					_renderThread?.SignalNewFrame();
					return new LRESULT(1);
				}
				else
				{
					// Painting on WM_ERASEBKGND causes severe flickering in hosted native windows so we
					// only do it the first time when we really need to
					return new LRESULT(0);
				}
			case PInvoke.WM_IME_STARTCOMPOSITION:
				Win32ImeTextBoxExtension.Instance.OnWmImeStartComposition();
				return new LRESULT(0);
			case PInvoke.WM_IME_COMPOSITION:
				Win32ImeTextBoxExtension.Instance.OnWmImeComposition(lParam);
				return new LRESULT(0);
			case PInvoke.WM_IME_ENDCOMPOSITION:
				Win32ImeTextBoxExtension.Instance.OnWmImeEndComposition();
				return new LRESULT(0);
			case PInvoke.WM_KEYDOWN:
				this.LogTrace()?.Trace($"WndProc received a {nameof(PInvoke.WM_KEYDOWN)} message.");
				OnKey(wParam, lParam, true);
				break;
			case PInvoke.WM_KEYUP:
				this.LogTrace()?.Trace($"WndProc received a {nameof(PInvoke.WM_KEYUP)} message.");
				OnKey(wParam, lParam, false);
				break;
			case PInvoke.WM_SYSKEYDOWN:
				// Handles Alt & F10 keys
				this.LogTrace()?.Trace($"WndProc received a {nameof(PInvoke.WM_SYSKEYDOWN)} message.");
				OnKey(wParam, lParam, true);
				break;
			case PInvoke.WM_SYSKEYUP:
				// Handles Alt & F10 keys
				this.LogTrace()?.Trace($"WndProc received a {nameof(PInvoke.WM_SYSKEYUP)} message.");
				OnKey(wParam, lParam, false);
				break;
			case PInvoke.WM_SYSCOMMAND:
				this.LogTrace()?.Trace($"WndProc received a {nameof(PInvoke.WM_SYSCOMMAND)} message.");
				// Disable system handling of Alt & F10 keys.
				// Per Win32 conventions, HIWORD(lParam) == 0 indicates a keyboard-generated system command.
				if (wParam == PInvoke.SC_KEYMENU && Win32Helper.HIWORD(lParam) == 0)
				{
					return new LRESULT(0);
				}
				break;
			case PInvoke.WM_POINTERDOWN or PInvoke.WM_POINTERUP or PInvoke.WM_POINTERWHEEL or PInvoke.WM_POINTERHWHEEL
				or PInvoke.WM_POINTERENTER or PInvoke.WM_POINTERLEAVE or PInvoke.WM_POINTERUPDATE:
				if (msg == PInvoke.WM_POINTERDOWN)
				{
					// Reclaim Win32 keyboard focus from any hosted native child (e.g. WebView2).
					// Clicking a Skia-rendered element does not automatically transfer Win32 focus
					// away from a cross-process child HWND; without this call, keyboard input keeps
					// going to WebView2's renderer even after Uno's logical focus has moved.
					// SetFocus is a no-op when _hwnd already has focus.
					PInvoke.SetFocus(_hwnd);
				}
				OnPointer(msg, wParam, _hwnd);
				return new LRESULT(0);
			case PInvoke.WM_POINTERCAPTURECHANGED:
				this.LogTrace()?.Trace($"WndProc received a {nameof(PInvoke.WM_POINTERCAPTURECHANGED)} message.");
				OnPointerCaptureChanged(wParam);
				return new LRESULT(0);
			case PInvoke.WM_SETCURSOR:
				this.LogTrace()?.Trace($"WndProc received a {nameof(PInvoke.WM_SETCURSOR)} message.");
				if ((uint)Win32Helper.LOWORD(lParam) is not (PInvoke.HTBOTTOM or PInvoke.HTBOTTOMLEFT or PInvoke.HTBOTTOMRIGHT
					or PInvoke.HTLEFT or PInvoke.HTRIGHT or PInvoke.HTTOP or PInvoke.HTTOPLEFT or PInvoke.HTTOPRIGHT))
				{
					SetCursor(PointerCursor);
					return new LRESULT(0);
				}
				break;
			case PInvoke.WM_NCCALCSIZE:
				if (wParam.Value == 1 && (!_hasBorder || !_hasTitleBar))
				{
					// Custom-chrome windows remove the system frame so content fills the whole window. When such
					// a window is maximized, Windows still positions it so the resize frame overhangs the monitor
					// on every edge; left uncorrected, content and the caption buttons would spill off-screen and
					// the reported client size would exceed the visible area. Inset the proposed client rect back
					// to the monitor work area so the chrome fills exactly the visible screen, matching WinUI.
					// FullScreenPresenter is excluded: it also reports a maximized window but must own the whole
					// monitor. IsZoomed reflects the live maximized state even before WM_SIZE arrives.
					if (Window?.AppWindow?.Presenter is OverlappedPresenter && PInvoke.IsZoomed(hwnd))
					{
						// rgrc[0] is the first field of NCCALCSIZE_PARAMS, so lParam can be read as its RECT.
						ref var client = ref *(RECT*)lParam.Value;
						ApplyMaximizedClientInset(ref client);
					}
					return new LRESULT(IntPtr.Zero);
				}
				break;
		}

		return PInvoke.DefWindowProc(hwnd, msg, wParam, lParam);
	}

	private void SynchronousRenderAndDraw(bool sizeChanged)
	{
		if (sizeChanged)
		{
			OnWindowSizeOrLocationChanged(); // In case the window size has changed but WM_SIZE is not fired yet. This happens specifically if the window is starting maximized using _pendingState
			XamlRoot!.VisualTree.RootElement.UpdateLayout(); // relayout in response to the new window size
		}
		// Force an early SKPicture record so the render thread has fresh content to present. The target resolves
		// its backend from this host on the way in, so the frame is recorded under the backend that presents it.
		(XamlRoot?.Content?.Visual.CompositionTarget as CompositionTarget)?.OnRenderFrameOpportunity();
		// Signal the render thread and wait briefly for the present to land.
		// Bounded so an unresponsive GPU does not stall WM_SIZE / WM_MOVE / ShowCore.
		_renderThread?.SignalNewFrame();
		var presentCompleted = _renderThread?.WaitForNextPresent(TimeSpan.FromMilliseconds(100));
		if (presentCompleted == false)
		{
			this.LogWarn()?.Warn(
				"Timed out waiting for the next present during synchronous render; " +
				"the window may be shown before the first frame is displayed.");
		}
	}

	private static System.Drawing.Point PointFromLParam(LPARAM lParam)
	{
		// Cast to short before converting to int to handle sign extension for negative coordinates.
		// This is necessary when the point is outside the primary monitor bounds.
		int x = (short)(lParam.Value & 0xFFFF);
		int y = (short)((lParam.Value >> 16) & 0xFFFF);
		return new System.Drawing.Point(x, y);
	}

	private bool TryHandleCustomCaptionMessage(HWND hWnd, uint msg, WPARAM wParam, LPARAM lParam, out LRESULT result)
	{
		var handled = PInvoke.DwmDefWindowProc(hWnd, msg, wParam, lParam, out result);
		switch (msg)
		{
			case PInvoke.WM_NCHITTEST:
				if (result == IntPtr.Zero)
				{
					var hittestResult = NonClientAreaHitTest(hWnd, wParam, lParam);

					if (hittestResult != Win32NonClientHitTestKind.HTNOWHERE)
					{
						result = new LRESULT((IntPtr)hittestResult);
						handled = true;
					}
				}
				break;
			case PInvoke.WM_NCPOINTERUPDATE:
				// Redirect pointer moves over the whole title bar (caption drag area + caption buttons) into XAML,
				// not just over the buttons. Caption-button hover (PointerOver) is driven by these redirected
				// moves; without redirecting caption moves, sliding off a button sideways into the drag area
				// delivers no move at the new position, so the button stays stuck in the hovered state.
				if (!handled
					&& IsOverTitleBar(NonClientAreaHitTest(hWnd, wParam, lParam)))
				{
					OnPointer(msg, wParam, hWnd);
					handled = true;
				}
				break;
			case PInvoke.WM_NCPOINTERDOWN:
			case PInvoke.WM_NCPOINTERUP:
				if (!handled
					&& ShouldRedirectNonClientInput(hWnd, wParam, lParam))
				{
					OnPointer(msg, wParam, hWnd);
					handled = true;
				}
				break;
		}

		return handled;
	}

	private unsafe void OnWmDpiChanged(WPARAM wParam, LPARAM lParam)
	{
		RECT rect = Unsafe.ReadUnaligned<RECT>(lParam.Value.ToPointer());
		this.LogTrace()?.Trace($"WndProc received a {nameof(PInvoke.WM_DPICHANGED)} message with LOWORD(wParam) == {Win32Helper.LOWORD(wParam)} and lParam = RECT {rect.ToRect()}");
		// the order of the next lines matters or else the canvas might not be resized correctly
		var dpiChanged = UpdateDisplayInfo();
		// Under a display scale override, the suggested rect has the size OnWmGetDpiScaledSize gave.
		var success = PInvoke.SetWindowPos(_hwnd, HWND.Null, rect.X, rect.Y, rect.Width, rect.Height, SET_WINDOW_POS_FLAGS.SWP_NOZORDER);
		if (!success) { this.LogError()?.Error($"{nameof(PInvoke.SetWindowPos)} failed: {Win32Helper.GetErrorMessage()}"); }
		// The WM_SIZE sent by SetWindowPos publishes the new scale with the new size; a DPI change that keeps the size
		// publishes it here.
		PublishChanges();
		if (dpiChanged)
		{
			_displayInformation?.NotifyDpiChanged();
		}
		RefreshIcon();
	}

	/// <summary>
	/// Under a display scale override, gives the window's size at another DPI: the size that keeps its client area.
	/// </summary>
	/// <remarks>
	/// Windows asks before moving a per-monitor aware window to a monitor with another DPI, and sizes a window
	/// dragged there from the answer, scaling it linearly when the window doesn't answer. Uno's scale doesn't change
	/// with the monitor under the override, so the client area keeps its size in pixels and the content isn't laid out
	/// again; only the frame, which Windows draws at the new DPI, changes.
	/// </remarks>
	private unsafe bool OnWmGetDpiScaledSize(WPARAM wParam, LPARAM lParam)
	{
		if (!PInvoke.GetWindowRect(_hwnd, out var rect))
		{
			this.LogError()?.Error($"{nameof(PInvoke.GetWindowRect)} failed: {Win32Helper.GetErrorMessage()}");
			return false;
		}

		var (width, height) = (rect.Width, rect.Height);

		// A custom-chrome window has no system frame (see WM_NCCALCSIZE): its client area is the whole window.
		if (_hasBorder && _hasTitleBar)
		{
			RECT frame = default, newFrame = default;
			if (!PInvoke.AdjustWindowRectExForDpi(ref frame, GetStyle(), false, 0, PInvoke.GetDpiForWindow(_hwnd))
				|| !PInvoke.AdjustWindowRectExForDpi(ref newFrame, GetStyle(), false, 0, (uint)wParam.Value))
			{
				this.LogError()?.Error($"{nameof(PInvoke.AdjustWindowRectExForDpi)} failed: {Win32Helper.GetErrorMessage()}");
				return false;
			}

			width += newFrame.Width - frame.Width;
			height += newFrame.Height - frame.Height;
		}

		// lParam points to a SIZE, two 32-bit integers.
		var size = (int*)lParam.Value;
		size[0] = width;
		size[1] = height;
		return true;
	}

	private void RefreshIcon()
	{
		if (_iconPath != null)
		{
			SetIcon(_iconPath);
		}
	}

	private void OnWmDestroy()
	{
		this.LogTrace()?.Trace($"WndProc received a {nameof(PInvoke.WM_DESTROY)} message.");
		Win32SystemThemeHelperExtension.Instance.SystemThemeChanged -= OnSystemThemeChanged;
		if (_window is not null)
		{
			_window.ContentChanged -= OnWindowContentChanged;
		}

		// Dispose the accessibility instance BEFORE unregistering from XamlRootMap
		// and before releasing the HWND. UIA clients must see a well-formed
		// disconnect rather than a dangling HWND. After disposal notify the router
		// so source-less announcement fallback picks a new active owner if this
		// window was the active one.
		if (_accessibility is { } accessibility)
		{
			accessibility.Dispose();
			AccessibilityRouter.NotifyDisposed(this);
			_accessibility = null;
		}

		Win32Host.UnregisterWindow(_hwnd);
		// Stop and join the render thread before touching its resources: once Dispose returns, the
		// thread — the sole user of the graphics context — has exited, so freeing it here cannot
		// race an in-flight present.
		StopRenderThread();
		// Before the context it is bound to: the factory owns this window's GRContext and cached GPU surfaces,
		// and disposing the context first would destroy the device out from under them. Safe even though
		// DrawingFactory.Current may still point here -- Dispose frees only the GPU contexts, and everything
		// reached through Current (recordings, textures, offscreens) is CPU-side.
		// On Vulkan every window shares one device and queue, and the GRContext's teardown waits on that queue, so it
		// runs under the device lock like the other windows' frames.
		using (_context is Win32VulkanGraphicsContext vulkan ? vulkan.LockDevice() : null)
		{
			(_renderer as IDisposable)?.Dispose();
		}
		_context.Dispose();
		_rendererDisposed = true;
		if (_frameThemeSource is not null)
		{
			_frameThemeSource.ActualThemeChanged -= OnContentActualThemeChanged;
			_frameThemeSource = null;
		}
		DestroyIcons();
		XamlRootMap.Unregister(XamlRoot!);
	}

	private void DestroyIcons()
	{
		if (_smallIcon != HICON.Null)
		{
			PInvoke.DestroyIcon(_smallIcon);
			_smallIcon = HICON.Null;
		}
		if (_bigIcon != HICON.Null)
		{
			PInvoke.DestroyIcon(_bigIcon);
			_bigIcon = HICON.Null;
		}
	}

	private bool OnWmClose()
	{
		this.LogTrace()?.Trace($"WndProc received a {nameof(PInvoke.WM_CLOSE)} message.");
		var closingArgs = RaiseClosing();
		if (closingArgs.Cancel)
		{
			return true;
		}
		// DefWindowProc destroys the window from here.
		StopRenderThread();
		return false;
	}

	private void OnWmActivate(WPARAM wParam, LPARAM lParam)
	{
		switch ((uint)Win32Helper.LOWORD(wParam))
		{
			case PInvoke.WA_ACTIVE:
				this.LogTrace()?.Trace($"WndProc received a {nameof(PInvoke.WM_ACTIVATE)} message with LOWORD(wParam) == {nameof(PInvoke.WA_ACTIVE)}");
				ActivationState = CoreWindowActivationState.CodeActivated;
				AccessibilityRouter.SetActive(this);
				break;
			case PInvoke.WA_CLICKACTIVE:
				this.LogTrace()?.Trace($"WndProc received a {nameof(PInvoke.WM_ACTIVATE)} message with LOWORD(wParam) == {nameof(PInvoke.WA_CLICKACTIVE)}");
				ActivationState = CoreWindowActivationState.PointerActivated;
				AccessibilityRouter.SetActive(this);
				break;
			case PInvoke.WA_INACTIVE:
				// lParam is the HWND being activated. If it's a descendant of our own window
				// (e.g. a hosted WebView2 child), the app hasn't truly lost focus to another app.
				var activatedHwnd = new HWND(lParam.Value);
				if (activatedHwnd != HWND.Null && PInvoke.IsChild(_hwnd, activatedHwnd))
				{
					break;
				}
				this.LogTrace()?.Trace($"WndProc received a {nameof(PInvoke.WM_ACTIVATE)} message with LOWORD(wParam) == {nameof(PInvoke.WA_INACTIVE)}");
				ActivationState = CoreWindowActivationState.Deactivated;
				break;
			default:
				this.LogError()?.Error($"WndProc received a {nameof(PInvoke.WM_ACTIVATE)} message but LOWORD(wParam) is {Win32Helper.LOWORD(wParam)}, not {nameof(PInvoke.WA_ACTIVE)}, {nameof(PInvoke.WA_CLICKACTIVE)} or {nameof(PInvoke.WA_INACTIVE)}.");
				break;
		}
	}

	// The scale and the geometry from one native change are published together.
	private void OnGeometryChanged()
	{
		var dpiChanged = UpdateDisplayInfo();
		OnWindowSizeOrLocationChanged();
		if (dpiChanged)
		{
			_displayInformation?.NotifyDpiChanged();
		}
	}

	private void OnWindowSizeOrLocationChanged()
	{
		if (!PInvoke.GetClientRect(_hwnd, out RECT clientRect))
		{
			this.LogError()?.Error($"{nameof(PInvoke.GetClientRect)} failed: {Win32Helper.GetErrorMessage()}");
			return;
		}

		if (!PInvoke.GetWindowRect(_hwnd, out RECT windowRect))
		{
			this.LogError()?.Error($"{nameof(PInvoke.GetWindowRect)} failed: {Win32Helper.GetErrorMessage()}");
			return;
		}

		var scale = RasterizationScale == 0 ? 1 : RasterizationScale;

		this.LogTrace()?.Trace($"Adjusting window dimensions to {windowRect.ToRect()} and client area dimensions to {clientRect.ToRect()}");

		// For things to work correctly with layoutting, Bounds and VisibleBounds need to start at (0,0) and have the
		// same size regardless of the reported top-left corner by Windows.
		// Bounds = new Rect(windowRect.left / scale, windowRect.top / scale, windowRect.Width / scale, windowRect.Height / scale);
		// VisibleBounds = new Rect(clientRect.left / scale, clientRect.top / scale, clientRect.Width / scale, clientRect.Height / scale);
		StageSizes(new SizeInt32(windowRect.Width, windowRect.Height), new SizeInt32(clientRect.Width, clientRect.Height));

		// Like WinUI, a minimized window keeps the bounds it had: its client area is empty, so the
		// content would otherwise be laid out at 0x0 and the adaptive triggers would flip.
		if (!PInvoke.IsIconic(_hwnd))
		{
			var bounds = new Rect(0, 0, clientRect.Width / scale, clientRect.Height / scale);
			StageVisibleBounds(bounds);
			StageBounds(bounds);
		}

		StagePosition(new PointInt32(windowRect.left, windowRect.top));
		PublishChanges();
	}

	public override object NativeWindow => new Win32NativeWindow(_hwnd);

	public override unsafe string Title
	{
		get
		{
			char* title = stackalloc char[1024];
			var readChars = PInvoke.GetWindowText(_hwnd, new PWSTR(title), 1024);
			if (readChars is 0) { this.LogError()?.Error($"{nameof(PInvoke.GetWindowText)} read 0 chars: {Win32Helper.GetErrorMessage()}"); }
			return Marshal.PtrToStringUni((IntPtr)title, readChars);
		}
		set
		{
			var success = PInvoke.SetWindowText(_hwnd, value);
			if (!success) { this.LogError()?.Error($"{nameof(PInvoke.SetWindowText)} failed: {Win32Helper.GetErrorMessage()}"); }
		}
	}

	protected internal override void Activate()
	{
		var success = PInvoke.SetActiveWindow(_hwnd) != HWND.Null;
		if (!success) { this.LogError()?.Error($"{nameof(PInvoke.SetActiveWindow)} failed: {Win32Helper.GetErrorMessage()}"); }
	}

	protected override void ShowCore()
	{
		UpdateClientAreaExtension();
		ApplyPreferredLaunchWindowingMode();
		if (Window?.AppWindow.Presenter is FullScreenPresenter)
		{
			// The window takes a split second to be rerendered with the fullscreen window size but
			// no fix has been found for this yet.
			SetWindowStyle(WINDOW_STYLE.WS_DLGFRAME, false);
			_ = PInvoke.ShowWindow(_hwnd, SHOW_WINDOW_CMD.SW_MAXIMIZE);
		}
		else if (Window?.AppWindow.Presenter is OverlappedPresenter)
		{
			switch (_pendingState)
			{
				case OverlappedPresenterState.Maximized:
					_ = PInvoke.ShowWindow(_hwnd, SHOW_WINDOW_CMD.SW_MAXIMIZE);
					break;
				case OverlappedPresenterState.Minimized:
					_ = PInvoke.ShowWindow(_hwnd, SHOW_WINDOW_CMD.SW_MINIMIZE);
					break;
				default:
					// This SynchronousRenderAndDraw call avoids showing the window with a blank first frame.
					// We call it here and not when handling WM_ERASEBKGND. The problem is that any minor delay
					// will cause a split-second white flash, so we're keeping the "time to blit" to a minimum by rendering
					// before the window is shown and then making a Render call on WM_ERASEBKGND.
					// For other pending states, SynchronousRenderAndDraw will still be called but slightly later after
					// the window has been resized (due to e.g. maximizing)
					SynchronousRenderAndDraw(true);
					PInvoke.ShowWindow(_hwnd, SHOW_WINDOW_CMD.SW_SHOWDEFAULT);
					break;
			}
		}
		else
		{
			throw new InvalidOperationException("Unsupported Window Presenter.");
		}
	}

	/// <summary>
	/// Stops the render thread. Called at every point where the window is known to be going away, BEFORE its HWND
	/// is destroyed: between DestroyWindow and the WM_DESTROY it raises, the render thread would otherwise still be
	/// presenting to a window that no longer exists. Skia fails those calls quietly, but wgpu answers a surface call
	/// on a destroyed window by aborting the process from inside the native library, where no error callback can
	/// intercept it.
	/// </summary>
	private void StopRenderThread()
	{
		_renderThread?.Dispose();
		_renderThread = null;
	}

	protected override void CloseCore()
	{
		this.LogInfo()?.Info($"Forcibly closing window {_hwnd.Value.ToString("X", CultureInfo.InvariantCulture)}");

		StopRenderThread();

		var success = PInvoke.DestroyWindow(_hwnd);
		if (!success) { this.LogError()?.Error($"{nameof(PInvoke.DestroyWindow)} failed: {Win32Helper.GetErrorMessage()}"); }
	}

	public override void Move(PointInt32 position)
	{
		var success = PInvoke.SetWindowPos(_hwnd, HWND.Null, position.X, position.Y, 0, 0, SET_WINDOW_POS_FLAGS.SWP_NOZORDER | SET_WINDOW_POS_FLAGS.SWP_NOSIZE);
		if (!success) { this.LogError()?.Error($"{nameof(PInvoke.SetWindowPos)} failed: {Win32Helper.GetErrorMessage()}"); }
	}

	/// <summary>
	/// Sizes the new window as a monitor at the override's scale would: its client area gets the same logical
	/// size, although Windows still draws the frame for the monitor's real DPI.
	/// </summary>
	private void ResizeForDisplayScaleOverride(float scaleOverride)
	{
		var frame = new RECT();
		if (!PInvoke.AdjustWindowRectExForDpi(ref frame, GetStyle(), false, 0, Win32DisplayScale.GetOverrideDpi(scaleOverride)))
		{
			this.LogError()?.Error($"{nameof(PInvoke.AdjustWindowRectExForDpi)} failed: {Win32Helper.GetErrorMessage()}");
			return;
		}

		var (width, height) = Win32DisplayScale.GetWindowSizeForOverride(
			(Size.Width, Size.Height),
			scaleOverride,
			(frame.Width, frame.Height),
			(Size.Width - ClientSize.Width, Size.Height - ClientSize.Height));
		Resize(new SizeInt32(width, height));
	}

	public override void Resize(SizeInt32 size)
	{
		var success = PInvoke.SetWindowPos(_hwnd, HWND.Null, 0, 0, size.Width, size.Height, SET_WINDOW_POS_FLAGS.SWP_NOZORDER | SET_WINDOW_POS_FLAGS.SWP_NOMOVE);
		if (!success) { this.LogError()?.Error($"{nameof(PInvoke.SetWindowPos)} failed: {Win32Helper.GetErrorMessage()}"); }
	}

	public override PointInt32 ConvertLocalToScreen(Windows.Foundation.Point localPoint)
		=> TryConvertLocalToScreen(localPoint, out var screenPoint)
			? screenPoint
			: base.ConvertLocalToScreen(localPoint);

	public override bool TryConvertLocalToScreen(Windows.Foundation.Point localPoint, out PointInt32 screenPoint)
	{
		var scale = RasterizationScale == 0 ? 1 : RasterizationScale;
		var point = new Point((int)Math.Round(localPoint.X * scale), (int)Math.Round(localPoint.Y * scale));
		var success = PInvoke.ClientToScreen(_hwnd, ref point);
		screenPoint = success ? new PointInt32(point.X, point.Y) : default;
		return success;
	}

	public override Windows.Foundation.Point ConvertScreenToLocal(PointInt32 screenPoint)
		=> TryConvertScreenToLocal(screenPoint, out var localPoint)
			? localPoint
			: base.ConvertScreenToLocal(screenPoint);

	public override bool TryConvertScreenToLocal(PointInt32 screenPoint, out Windows.Foundation.Point localPoint)
	{
		var point = new Point(screenPoint.X, screenPoint.Y);
		if (!PInvoke.ScreenToClient(_hwnd, ref point))
		{
			localPoint = default;
			return false;
		}

		var scale = RasterizationScale == 0 ? 1 : RasterizationScale;
		localPoint = new Windows.Foundation.Point(point.X / scale, point.Y / scale);
		return true;
	}

	private unsafe void UpdateWindowPropertiesFromPackage()
	{
		if (Windows.ApplicationModel.Package.Current.Logo is { } uri)
		{
			var basePath = uri.OriginalString.Replace('\\', Path.DirectorySeparatorChar);
			var iconPath = Path.Combine(Windows.ApplicationModel.Package.Current.InstalledPath, basePath);

			if (File.Exists(iconPath))
			{
				this.LogInfo()?.Info($"Loading icon file [{iconPath}] from Package.appxmanifest file");
				SetIcon(iconPath);
			}
			else if (Microsoft.UI.Xaml.Media.Imaging.BitmapImage.GetScaledPath(basePath) is { } scaledPath && File.Exists(scaledPath))
			{
				this.LogInfo()?.Info($"Loading icon file [{scaledPath}] scaled logo from Package.appxmanifest file");
				SetIcon(scaledPath);
			}
			else
			{
				this.LogWarn()?.Warn($"Unable to find icon file [{iconPath}] specified in the Package.appxmanifest file.");
			}
		}

		if (!string.IsNullOrEmpty(Windows.ApplicationModel.Package.Current.DisplayName))
		{
			Title = Windows.ApplicationModel.Package.Current.DisplayName;
		}
	}

	public override unsafe void SetIcon(string iconPath)
	{
		// https://github.com/libsdl-org/SDL/blob/fc12cc6dfd859a4e01376162a58f12208e539ac6/src/video/windows/SDL_windowswindow.c#L827
		// This software is provided 'as-is', without any express or implied
		// warranty.  In no event will the authors be held liable for any damages
		// arising from the use of this software.
		//
		// Permission is granted to anyone to use this software for any purpose,
		// including commercial applications, and to alter it and redistribute it
		// freely, subject to the following restrictions:
		//
		// 1. The origin of this software must not be misrepresented; you must not
		//    claim that you wrote the original software. If you use this software
		//    in a product, an acknowledgment in the product documentation would be
		//    appreciated but is not required.
		// 2. Altered source versions must be plainly marked as such, and must not be
		//    misrepresented as being the original software.
		// 3. This notice may not be removed or altered from any source distribution.

		_iconPath = iconPath;

		if (!File.Exists(iconPath))
		{
			this.LogError()?.Error($"Couldn't find icon file [{iconPath}].");
			return;
		}

		// Destroy existing icons before creating new ones
		DestroyIcons();

		// Create small icon (16px base) for titlebar and window list
		var smallIconSize = GetScaledIconSize(16);
		_smallIcon = CreateIconFromFile(iconPath, smallIconSize);

		// Create big icon (24px on Win10+, 32px on older) for taskbar and Alt+Tab
		var bigIconSize = GetScaledIconSize(s_taskbarIconSize);
		_bigIcon = CreateIconFromFile(iconPath, bigIconSize);

		if (_smallIcon != HICON.Null)
		{
			PInvoke.SendMessage(_hwnd, PInvoke.WM_SETICON, PInvoke.ICON_SMALL, _smallIcon.Value);
		}
		if (_bigIcon != HICON.Null)
		{
			PInvoke.SendMessage(_hwnd, PInvoke.WM_SETICON, PInvoke.ICON_BIG, _bigIcon.Value);
		}

		// Force taskbar to refresh the icon by setting a null overlay
		TaskBarList.SetOverlayIcon(_hwnd, HICON.Null, null);
	}

	private int GetScaledIconSize(int baseSize)
	{
		var scale = WindowDpiScale == 0 ? 1 : WindowDpiScale;
		return (int)(baseSize * scale);
	}

	private unsafe HICON CreateIconFromFile(string iconPath, int targetSize)
	{
		// Decode + resample to the target size via the image-decoder seam; the returned BGRA (premultiplied)
		// is exactly the icon color-bitmap format.
		using var fileStream = File.OpenRead(iconPath);
		if (!ImageEncoderDecoder.Current.TryDecode(fileStream, targetSize, targetSize, out var frames) || frames.Frames.Count == 0)
		{
			this.LogError()?.Error($"Couldn't decode icon file [{iconPath}].");
			return HICON.Null;
		}
		using var _framesDisposable = frames;

		var image = frames.Frames[0];
		var w = image.PixelWidth;
		var h = image.PixelHeight;
		var bgra = new byte[w * h * 4];
		image.CopyPixels(bgra);

		var maskLength = w * (h + 7) / 8;
		var imageSize = w * h * Marshal.SizeOf<uint>();
		var iconLength = Marshal.SizeOf<BITMAPINFOHEADER>() + imageSize + maskLength;
		var presBits = stackalloc byte[iconLength];

		var bmi = (BITMAPINFOHEADER*)presBits;
		bmi->biSize = (uint)Marshal.SizeOf<BITMAPINFOHEADER>();
		bmi->biWidth = w;
		bmi->biHeight = h * 2; // color bitmap + AND mask stacked; the icon's biHeight is 2x the image height
		bmi->biPlanes = 1;
		bmi->biBitCount = 32;
		bmi->biCompression = /* BI_RGB */ 0x0000;

		// Write the BGRA pixels bottom-up (DIB origin is bottom-left) into the color bitmap.
		var dst = presBits + Marshal.SizeOf<BITMAPINFOHEADER>();
		var stride = w * 4;
		for (int row = 0; row < h; row++)
		{
			var srcOffset = row * stride;
			var dstOffset = (h - 1 - row) * stride;
			Marshal.Copy(bgra, srcOffset, (IntPtr)(dst + dstOffset), stride);
		}

		// Write the AND mask (fully opaque; alpha in the 32-bit color bitmap carries transparency).
		new Span<byte>(presBits + iconLength - maskLength, maskLength).Fill(0xFF);

		var hIcon = PInvoke.CreateIconFromResource(presBits, (uint)iconLength, true, 0x00030000);
		if (hIcon == HICON.Null)
		{
			this.LogError()?.Error($"{nameof(PInvoke.CreateIconFromResource)} failed: {Win32Helper.GetErrorMessage()}");
		}

		return hIcon;
	}

	private void InitializeAccessibility()
	{
		// Router owns the framework's single-slot registrations; per-window
		// Win32Accessibility instances fan out via the router.
		AccessibilityRouter.EnsureInitialized();
		AccessibilityRouter.EnsureTreeNotifications();

		// Defer instance creation until the root element is available.
		// The root element may not be set yet at construction time.
		if (Window?.RootElement is { } rootElement)
		{
			CreateAccessibilityInstance(rootElement);
		}
		else if (Window is not null)
		{
			// Wait for the content to be set, then initialize
			Window.Activated += OnWindowActivatedForAccessibility;
		}
	}

	private void OnWindowActivatedForAccessibility(object sender, Microsoft.UI.Xaml.WindowActivatedEventArgs args)
	{
		if (Window is not null)
		{
			Window.Activated -= OnWindowActivatedForAccessibility;
			if (_accessibility is null && Window.RootElement is { } rootElement)
			{
				CreateAccessibilityInstance(rootElement);
			}
		}
	}

	private void CreateAccessibilityInstance(UIElement rootElement)
	{
		if (_accessibility is not null)
		{
			return;
		}

		_accessibility = new Win32Accessibility(_hwnd.Value, rootElement, rootElement.DispatcherQueue);
	}

	public SkiaAccessibilityBase? Accessibility => _accessibility;

	UIElement? IXamlRootHost.RootElement => Window?.RootElement;

	Windows.UI.Color? IXamlRootHost.BackgroundColor
	{
		get
		{
			switch (Window?.Background)
			{
				case Microsoft.UI.Xaml.Media.SolidColorBrush brush:
					return brush.Color;
				case not null:
					this.LogError()?.Error("This platform only supports SolidColorBrush for the Window background");
					return null;
				default:
					return null;
			}
		}
	}

	private unsafe float GetPrimaryMonitorScale()
	{
		// Get the handle to the primary monitor
		var primaryMonitor = PInvoke.MonitorFromPoint(new System.Drawing.Point(0, 0), MONITOR_FROM_FLAGS.MONITOR_DEFAULTTOPRIMARY);

		// Try getting the DPI using GetDpiForMonitor (Windows 8.1+)
		if (PInvoke.GetDpiForMonitor(primaryMonitor, Windows.Win32.UI.HiDpi.MONITOR_DPI_TYPE.MDT_EFFECTIVE_DPI, out uint dpiX, out uint dpiY) == 0)
		{
			return dpiX / (float)PInvoke.USER_DEFAULT_SCREEN_DPI;
		}
		else
		{
			// Fallback for older Windows versions
			var hdc = PInvoke.GetDC(HWND.Null);
			int dpi = PInvoke.GetDeviceCaps(hdc, GET_DEVICE_CAPS_INDEX.LOGPIXELSX);
			_ = PInvoke.ReleaseDC(HWND.Null, hdc);
			return dpi / (float)PInvoke.USER_DEFAULT_SCREEN_DPI;
		}
	}

	/// <remarks>
	/// Mirrors what <see cref="SetSystemBackdrop"/> actually honours: only Mica and Acrylic are mapped
	/// onto <c>DWMWA_SYSTEMBACKDROP_TYPE</c>, and that attribute needs Windows 11 build 22621.
	/// </remarks>
	public override bool IsSystemBackdropSupported(Microsoft.UI.Xaml.Media.SystemBackdrop backdrop)
		=> _canRevealBackdrop && backdrop switch
		{
			Microsoft.UI.Xaml.Media.MicaBackdrop
				=> Microsoft.UI.Composition.SystemBackdrops.MicaController.IsSupported(),
			Microsoft.UI.Xaml.Media.DesktopAcrylicBackdrop
				=> Microsoft.UI.Composition.SystemBackdrops.DesktopAcrylicController.IsSupported(),
			_ => false,
		};

	/// <summary>
	/// Every window shares one Vulkan device, so a window can end up on a display another adapter drives: the app was
	/// assigned another GPU, the window was dragged across, or its screen was unplugged. That swapchain loses the alpha
	/// DWM needs, so the window paints its fallback rather than black until it's back on the device's adapter.
	/// </summary>
	private void UpdateCanRevealBackdrop(bool displaysChanged = false)
	{
		if (_window?.SystemBackdrop is null)
		{
			return;
		}

		var monitor = PInvoke.MonitorFromWindow(_hwnd, MONITOR_FROM_FLAGS.MONITOR_DEFAULTTONEAREST);
		if (!displaysChanged && monitor == _backdropMonitor)
		{
			return;
		}

		_backdropMonitor = monitor;

		var canReveal = _context is not Win32VulkanGraphicsContext vulkan || vulkan.PresentsDirectlyTo(_hwnd);
		if (canReveal != _canRevealBackdrop)
		{
			_canRevealBackdrop = canReveal;
			this.LogInfo()?.Info($"The window's display {(canReveal ? "is" : "is not")} driven by the adapter rendering it, so its system backdrop {(canReveal ? "shows" : "falls back to the window background")}.");
			UpdateClientAreaExtension();
			_window.RefreshSystemBackdropSupport();
		}
	}

	public override unsafe void SetSystemBackdrop(Microsoft.UI.Xaml.Media.SystemBackdrop? backdrop)
	{
		if (!OperatingSystem.IsWindowsVersionAtLeast(10, 0, 22621))
		{
			if (backdrop is not null)
			{
				this.LogWarn()?.Warn($"System backdrops on Win32 currently require Windows 11 build 22621 or later. '{backdrop.GetType().Name}' was ignored.");
			}

			return;
		}

		if (backdrop is not null and not (Microsoft.UI.Xaml.Media.MicaBackdrop or Microsoft.UI.Xaml.Media.DesktopAcrylicBackdrop))
		{
			// Cleared with DWMSBT_NONE below: the window now paints its fallback, so a previously applied
			// material must not linger under the frame.
			this.LogWarn()?.Warn($"Only {nameof(Microsoft.UI.Xaml.Media.MicaBackdrop)} and {nameof(Microsoft.UI.Xaml.Media.DesktopAcrylicBackdrop)} are currently supported on Win32. '{backdrop.GetType().Name}' is not rendered natively.");
		}

		DWM_SYSTEMBACKDROP_TYPE backdropType = backdrop switch
		{
			null
				=> DWM_SYSTEMBACKDROP_TYPE.DWMSBT_NONE,
			Microsoft.UI.Xaml.Media.MicaBackdrop { Kind: Microsoft.UI.Composition.SystemBackdrops.MicaKind.BaseAlt }
				=> DWM_SYSTEMBACKDROP_TYPE.DWMSBT_TABBEDWINDOW,
			Microsoft.UI.Xaml.Media.MicaBackdrop
				=> DWM_SYSTEMBACKDROP_TYPE.DWMSBT_MAINWINDOW,
			Microsoft.UI.Xaml.Media.DesktopAcrylicBackdrop
				=> DWM_SYSTEMBACKDROP_TYPE.DWMSBT_TRANSIENTWINDOW,
			_ => DWM_SYSTEMBACKDROP_TYPE.DWMSBT_NONE,
		};

		var hResult = PInvoke.DwmSetWindowAttribute(
			_hwnd,
			DWMWINDOWATTRIBUTE.DWMWA_SYSTEMBACKDROP_TYPE,
			&backdropType,
			(uint)sizeof(DWM_SYSTEMBACKDROP_TYPE));

		if (hResult.Failed)
		{
			this.LogError()?.Error($"Failed to set system backdrop: {Win32Helper.GetErrorMessage(hResult)}");
		}

		// DWMWA_SYSTEMBACKDROP_TYPE only makes Mica/Acrylic appear under the non-client area unless the
		// DWM frame is also extended into the client area. Let the presenter recompute the extension:
		// when a backdrop is active its ApplyFrameExtension extends the frame across the whole client
		// area ("sheet of glass" MARGINS {-1,-1,-1,-1}) so the transparent client pixels reveal the
		// material instead of black; otherwise it restores the title-bar/border configuration. Keeping
		// this in the presenter avoids fighting it over the frame margins and corner preference.
		UpdateCanRevealBackdrop(displaysChanged: true);
		UpdateFrameTheme();
		UpdateClientAreaExtension();
	}
}
