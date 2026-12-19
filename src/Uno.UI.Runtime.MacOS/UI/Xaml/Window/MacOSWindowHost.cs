using Uno.UI.Composition.Drawing;
using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Input;
using Uno.Extensions;
using Uno.Foundation.Extensibility;
using Uno.Foundation.Logging;
using Uno.UI.Dispatching;
using Uno.UI.Helpers;
using Uno.UI.Hosting;
using Uno.UI.Runtime.Hosting;
using Windows.Devices.Input;
using Windows.Foundation;
using Windows.Graphics;
using Windows.Graphics.Display;
using Windows.System;
using Windows.UI.Core;
using Microsoft.UI.Input;
using Uno.UI.UI.Input.Internal;
using Microsoft.UI.Xaml.Media;
using Window = Microsoft.UI.Xaml.Window;
using PointerEventArgs = global::Windows.UI.Core.PointerEventArgs;
using KeyEventArgs = global::Windows.UI.Core.KeyEventArgs;
using PointerDeviceType = global::Windows.Devices.Input.PointerDeviceType;
using CharacterReceivedEventArgs = global::Windows.UI.Core.CharacterReceivedEventArgs;

namespace Uno.UI.Runtime.MacOS;

internal class MacOSWindowHost : IXamlRootHost, IUnoKeyboardInputSource, IUnoCorePointerInputSource, IAccessibilityOwner
{
	private readonly FrameRenderHelper.FpsHelper _fpsHelper = new();
	private readonly MacOSWindowNative _nativeWindow;
	private readonly Window _winUIWindow;
	private readonly XamlRoot _xamlRoot;
	private readonly DisplayInformation _displayInformation;
	// The negotiated graphics context (Skia-on-Metal, software, or WebGPU on the CAMetalLayer).
	private ISwapChain _context = null!;
	// The per-window backend factory, installed on this window's CompositionTarget each frame.
	private IDrawingFactory _renderer = null!;

	// Read by this window's CompositionTarget when it first needs a backend, so a frame is never recorded
	// under one backend and presented under another.
	IDrawingFactory? IXamlRootHost.Renderer => _renderer;
	private MacOSRenderThread? _metalRenderThread;
	// Written by the software/legacy draw paths on the main thread and by the Metal render thread.
	private volatile bool _initializationCompleted;
	// The native element areas last sent, so a frame presented again isn't sent again. Cleared from the main thread
	// when an element couldn't be masked yet (not attached or arranged), so the next present retries.
	private volatile object? _lastSentNativeElementRegions;
	private Size _nativeWindowSize;
	private MacOSAccessibility? _accessibility;
	private bool _accessibilityBuildQueued;

	public MacOSWindowHost(MacOSWindowNative nativeWindow, Window winUIWindow, XamlRoot xamlRoot)
	{
		_nativeWindow = nativeWindow ?? throw new ArgumentNullException(nameof(nativeWindow));
		_winUIWindow = winUIWindow ?? throw new ArgumentNullException(nameof(winUIWindow));
		_xamlRoot = xamlRoot ?? throw new ArgumentNullException(nameof(xamlRoot));
		_displayInformation = DisplayInformation.GetOrCreateForWindowId(winUIWindow.AppWindow.Id);

		// RegisterForBackgroundColor();

		// Neutral graphics pipeline: the host registers a per-kind context factory and negotiates; the app-registered backend owns the kind order.
		var host = MacOSHost.Current;
		GraphicsRegistry.ContextFactory = kind => Task.FromResult(CreateContext(kind, host.RenderSurfaceType));

		var init = GraphicsRegistry.Initialize();
		_context = init.Context;
		_renderer = init.Renderer;

		// Skia-on-Metal and WebGPU present from our own render thread: acquiring a drawable can block for a second, which
		// on the main thread starves the dispatcher for as long as frames keep coming. Any other context that owns the
		// layer's present is ticked from the native draw instead, without contending for the layer's drawables.
		if (_context is MacOSMetalGraphicsContext or global::Uno.UI.Composition.WebGpu.WebGpuSwapChainContext)
		{
			InitializeMetalRenderThread();
		}
		else if (host.RenderSurfaceType != RenderSurfaceType.Software)
		{
			NativeUno.uno_window_set_external_present(_nativeWindow.Handle, true);
		}
	}

	/// <summary>
	/// Creates the macOS context for a requested kind: Skia-on-Metal from the NSWindow device/queue, software from a CPU
	/// framebuffer, WebGpu from the view's CAMetalLayer. GPU kinds are declined when configured for software.
	/// </summary>
	private ISwapChain? CreateContext(GraphicsContextKind kind, RenderSurfaceType surfaceType)
	{
		var software = surfaceType == RenderSurfaceType.Software;
		var scale = (float)_displayInformation.RawPixelsPerViewPixel;
		if (scale <= 0) { scale = 1; }

		switch (kind)
		{
			case GraphicsContextKind.Metal when !software:
				NativeUno.uno_window_get_metal_handles(_nativeWindow.Handle, out var device, out var queue);
				return new MacOSMetalGraphicsContext(_nativeWindow.Handle, device, queue);
			case GraphicsContextKind.WebGpu when !software:
				var layer = NativeUno.uno_window_get_metal_layer(_nativeWindow.Handle);
				return layer == 0 ? null : global::Uno.UI.Composition.WebGpu.WebGpuContext.CreateMetal(layer, scale);
			case GraphicsContextKind.Software:
				return new MacOSSoftwareGraphicsContext();
			default:
				return null;
		}
	}

	// Display

	internal event EventHandler<PointInt32>? PositionChanged;

	internal event EventHandler<Size>? SizeChanged;

	internal event EventHandler? RasterizationScaleChanged;

	internal double RasterizationScale => _displayInformation.RawPixelsPerViewPixel;

	private void UpdateWindowSize(double nativeWidth, double nativeHeight)
	{
		_nativeWindowSize = new Size(nativeWidth, nativeHeight);
		SizeChanged?.Invoke(this, _nativeWindowSize);
	}

	private void InitializeMetalRenderThread()
	{
		var screenFps = NativeUno.uno_window_get_refresh_rate(_nativeWindow.Handle);
		var targetFps = ResolveTargetFps(screenFps);

		// Information rather than Trace on purpose: on a CI agent this is the only record of what the
		// render clock is actually running at, and a screen reporting an unexpected rate (or none)
		// is the first thing to check when frames stall.
		if (this.Log().IsEnabled(LogLevel.Information))
		{
			this.Log().Info(
				$"macOS render thread starting for window {_nativeWindow.Handle}: " +
				$"surface={MacOSHost.Current.RenderSurfaceType}, " +
				$"screen refresh rate={(screenFps > 0 ? screenFps.ToString("0.##", CultureInfo.InvariantCulture) + "Hz" : "unknown")}, " +
				$"pacing at {targetFps.ToString("0.##", CultureInfo.InvariantCulture)} fps.");
		}

		_metalRenderThread = new MacOSRenderThread(_nativeWindow.Handle, RenderThreadMetalDraw, targetFps);
	}

	/// <summary>
	/// Frame rate the render thread should be paced at: the screen's refresh rate when it is known
	/// and <see cref="FeatureConfiguration.CompositionTarget.SetFrameRateAsScreenRefreshRate"/> is set,
	/// otherwise the configured rate.
	/// </summary>
	private static double ResolveTargetFps(double screenFps)
		=> FeatureConfiguration.CompositionTarget.SetFrameRateAsScreenRefreshRate && screenFps > 0
			? screenFps
			: FeatureConfiguration.CompositionTarget.FrameRate;

	/// <summary>
	/// Called on the render thread. Composes the frame into the context's own texture and presents it,
	/// and reports whether the frame reached the screen.
	/// </summary>
	private bool RenderThreadMetalDraw(double nativeWidth, double nativeHeight)
	{
		if (this.Log().IsEnabled(LogLevel.Trace))
		{
			this.Log().Trace($"Window {_nativeWindow.Handle} render thread drawing {nativeWidth}x{nativeHeight}");
		}

		if (RootElement?.Visual.CompositionTarget is not CompositionTarget ct)
		{
			return false;
		}

		// FIXME: we get the first (native) updates for window sizes before we have completed the (managed)
		// host initialization — https://github.com/unoplatform/uno-private/issues/319
		// The non-threaded path re-delivers the size from every draw until the managed host has subscribed
		// to SizeChanged. Without that here, a size that arrives too early is simply lost and XamlRoot.Bounds
		// stays 0x0 — and CoreServices.RequestAdditionalFrame silently does nothing while bounds are zero
		// (CoreServices.cs:67), so UpdateLayout and RaiseLoadedEvent never run for that window. Every
		// WaitForLoaded against it then burns its full timeout, three times over, and the test fails.
		if (!_initializationCompleted)
		{
			// UpdateWindowSize raises SizeChanged into the managed tree, so it must run on the UI thread.
			NativeDispatcher.Main.Enqueue(() =>
			{
				// Read the size again: the one this frame was drawn at can predate a resize applied since then
				// (e.g. AppWindow.Resize before Activate), which must not be reverted.
				if (_nativeWindow.Handle != 0 && NativeUno.uno_window_get_drawable_size(_nativeWindow.Handle, out var width, out var height))
				{
					var scale = (float)_xamlRoot.RasterizationScale;
					UpdateWindowSize(width / scale, height / scale);
					_initializationCompleted = SizeChanged is not null;
				}

				// Nothing else will ask for the next frame while we are still bootstrapping, and the
				// request is paced, so this cannot spin.
				_metalRenderThread?.RequestFrame();
			}, NativeDispatcherPriority.Normal);

			return false;
		}

		// Present (drawable acquire + blit) happens inside this call, through the context.
		ct.OnNativePlatformFrameRequested(_context);

		SendNativeElementMasks(ct, onMainThread: false);

		return _context switch
		{
			MacOSMetalGraphicsContext metal => metal.LastPresentSucceeded,
			global::Uno.UI.Composition.WebGpu.WebGpuSwapChainContext webGpu => webGpu.LastPresentSucceeded,
			_ => false,
		};
	}

	// Each native element is masked to its own visible area: the frame's single native clip also covers the elements
	// above it, through whose unpainted parts (a video's letterbox) an element below would show.
	private void SendNativeElementMasks(CompositionTarget ct, bool onMainThread)
	{
		if (ct.PresentedNativeElementRegions is not { } regions || ReferenceEquals(regions, _lastSentNativeElementRegions))
		{
			return;
		}

		_lastSentNativeElementRegions = regions;

		// Converted here: the target replaces its areas at its next present, which may come before the main thread runs.
		var masks = new (Microsoft.UI.Composition.Visual Visual, string? Svg)[regions.Count];
		for (var i = 0; i < masks.Length; i++)
		{
			var (visual, region) = regions[i];
			masks[i] = (visual, region.IsEmpty ? null : region.ToSvgPathData());
		}

		// AppKit layers are touched only on the main thread.
		if (onMainThread)
		{
			ApplyNativeElementMasks(masks, regions);
		}
		else
		{
			NativeDispatcher.Main.Enqueue(() => ApplyNativeElementMasks(masks, regions), NativeDispatcherPriority.Normal);
		}
	}

	private void ApplyNativeElementMasks((Microsoft.UI.Composition.Visual Visual, string? Svg)[] masks, object sent)
	{
		var complete = true;
		foreach (var (visual, svg) in masks)
		{
			// No live view (disposed, or its attach failed): nothing to mask, and nothing a later present would change.
			var handle = MacOSNativeElementHostingExtension.GetAttachedHandle(Microsoft.UI.Xaml.Controls.ContentPresenter.GetNativeHostContent(visual));
			if (handle != 0)
			{
				// false: the view isn't arranged yet, so the next present retries.
				complete &= NativeUno.uno_window_clip_view_svg(_nativeWindow.Handle, handle, svg);
			}
		}

		if (!complete && ReferenceEquals(_lastSentNativeElementRegions, sent))
		{
			_lastSentNativeElementRegions = null;
		}
	}

	private void MetalDraw(double nativeWidth, double nativeHeight, nint texture)
	{
		if (_metalRenderThread is not null)
		{
			// The render thread owns the graphics context on the Metal path. AppKit should not reach
			// this (the view is paused), but bail out rather than risk drawing from the main thread
			// concurrently with it.
			return;
		}

		if (this.Log().IsEnabled(LogLevel.Trace))
		{
			this.Log().Trace($"Window {_nativeWindow.Handle} drawing {nativeWidth}x{nativeHeight} texture: {texture}");
		}

		var scale = (float)_xamlRoot.RasterizationScale;

		// FIXME: we get the first (native) updates for window sizes before we have completed the (managed) host initialization
		// https://github.com/unoplatform/uno-private/issues/319
		if (!_initializationCompleted)
		{
			UpdateWindowSize(nativeWidth / scale, nativeHeight / scale);
			_initializationCompleted = SizeChanged is not null;
			if (!_initializationCompleted)
			{
				RequestFrameAfterThisPass();
				return; // not yet...
			}
		}

		var ct = (CompositionTarget)RootElement!.Visual.CompositionTarget!;
		ct.OnNativePlatformFrameRequested(_context);
		SendNativeElementMasks(ct, onMainThread: true);
	}

	private unsafe void SoftDraw(double nativeWidth, double nativeHeight, nint* data, int* rowBytes, int* size)
	{
		if (this.Log().IsEnabled(LogLevel.Trace))
		{
			this.Log().Trace($"Window {_nativeWindow.Handle} drawing {nativeWidth}x{nativeHeight}");
		}

		var scale = (float)_xamlRoot.RasterizationScale;

		// FIXME: we get the first (native) updates for window sizes before we have completed the (managed) host initialization
		// https://github.com/unoplatform/uno-private/issues/319
		if (!_initializationCompleted)
		{
			UpdateWindowSize(nativeWidth, nativeHeight);
			_initializationCompleted = SizeChanged is not null;
			if (!_initializationCompleted)
			{
				RequestFrameAfterThisPass();
				return; // not yet...
			}
		}

		// The rendered buffer is read back out of the context's target and handed to the native SoftDraw.
		var ct = (CompositionTarget)RootElement!.Visual.CompositionTarget!;
		ct.OnNativePlatformFrameRequested(_context);
		var softwareTarget = (_context as MacOSSoftwareGraphicsContext)?.CurrentTarget;
		SendNativeElementMasks(ct, onMainThread: true);

		if (softwareTarget is not null)
		{
			*data = softwareTarget.Pixels;
			*size = softwareTarget.Height * softwareTarget.RowBytes;
			*rowBytes = softwareTarget.RowBytes;
		}
	}

	// Window management

	private static readonly Dictionary<nint, WeakReference<MacOSWindowHost>> _windows = [];

	public static unsafe void Register()
	{
		NativeUno.uno_set_drawing_callbacks(&MetalDraw, &SoftDraw, &Resize);

		NativeUno.uno_set_window_events_callbacks(&OnRawKeyDown, &OnRawKeyUp, &OnMouseEvent, &OnMoveEvent, &Resize);
		ApiExtensibility.Register<IXamlRootHost>(typeof(IUnoKeyboardInputSource), o => (o as IUnoKeyboardInputSource)!);
		ApiExtensibility.Register<IXamlRootHost>(typeof(IUnoCorePointerInputSource), o => (o as IUnoCorePointerInputSource)!);

		NativeUno.uno_set_window_close_callbacks(&WindowShouldClose, &WindowClose);
		NativeUno.uno_set_window_activation_changed_callback(&WindowActivationChanged);
		NativeUno.uno_set_window_non_client_hit_test_callback(&WindowNonClientHitTest);
		ApiExtensibility.Register<AppWindow>(typeof(INativeInputNonClientPointerSource), appWindow => (appWindow.NativeAppWindow as MacOSWindowWrapper)!);

		NativeUno.uno_set_ime_callbacks(&OnImeInsertText, &OnImeSetMarkedText, &OnImeUnmarkText, &OnImeGetCaretRect);

		NativeUno.uno_set_window_screen_change_callbacks(&ScreenChanged, &ScreenParametersChanged);
		ApiExtensibility.Register(typeof(IDisplayInformationExtension), o => new MacOSDisplayInformationExtension(o));
	}

	public UIElement? RootElement => _winUIWindow.RootElement;

	public SkiaAccessibilityBase? Accessibility => _accessibility;

	internal nint NativeWindowHandle => _nativeWindow.Handle;

	internal void InitializeAccessibility()
	{
		if (_accessibility is not null || _nativeWindow.Handle == nint.Zero)
		{
			return;
		}

		_accessibility = new MacOSAccessibility(_nativeWindow.Handle)
		{
			RootElementProvider = () => _winUIWindow.RootElement,
		};

		if (_winUIWindow.RootElement is { } rootElement)
		{
			QueueTreeBuild(rootElement);
		}
		else
		{
			// Defer the tree build until the window is activated and has content.
			_winUIWindow.Activated += OnWinUIWindowActivatedForAccessibility;
		}
	}

	private void OnWinUIWindowActivatedForAccessibility(object sender, Microsoft.UI.Xaml.WindowActivatedEventArgs args)
	{
		// Sticky active-owner tracking (FR-007, research Decision 3): update on
		// Activated (WA_ACTIVE / NSWindowDidBecomeMainNotification analog), never
		// clear on Deactivated.
		if (args.WindowActivationState != Microsoft.UI.Xaml.WindowActivationState.Deactivated &&
			_accessibility is not null)
		{
			AccessibilityRouter.SetActive(this);
		}

		if (_accessibility is not { IsAccessibilityEnabled: true })
		{
			return;
		}

		if (_winUIWindow.RootElement is { } rootElement)
		{
			QueueTreeBuild(rootElement);
		}
	}

	private void QueueTreeBuild(UIElement rootElement)
	{
		if (_accessibilityBuildQueued)
		{
			return;
		}
		_accessibilityBuildQueued = true;

		_ = rootElement.Dispatcher.RunAsync(
			Windows.UI.Core.CoreDispatcherPriority.Low,
			() =>
			{
				_accessibilityBuildQueued = false;
				if (_accessibility is { IsAccessibilityEnabled: true })
				{
					_accessibility.BuildTree(rootElement);
				}
			});
	}

	internal void DisposeAccessibility()
	{
		if (_accessibility is not { } accessibility)
		{
			return;
		}

		_accessibility = null;
		_winUIWindow.Activated -= OnWinUIWindowActivatedForAccessibility;
		accessibility.Dispose();
		AccessibilityRouter.NotifyDisposed(this);
	}

	// This display pass consumed the window's needsDisplay without a frame, so ask again from a later turn: invalidating
	// from inside the pass would be cleared when it ends.
	private void RequestFrameAfterThisPass()
		=> NativeDispatcher.Main.Enqueue(() =>
		{
			if (_nativeWindow.Handle != 0)
			{
				NativeUno.uno_window_invalidate(_nativeWindow.Handle);
			}
		});

	void IXamlRootHost.InvalidateRender()
	{
		if (_metalRenderThread is not null)
		{
			// Metal path: ask the dedicated render thread for a frame so draw + present run off the
			// UI thread. The request is paced, so repeated invalidations inside one frame interval
			// coalesce instead of each costing a drawable acquisition.
			_metalRenderThread.RequestFrame();
		}
		else
		{
			// Software path: drive AppKit's display loop on the UI thread.
			NativeUno.uno_window_invalidate(_nativeWindow.Handle);
		}
	}

	void IXamlRootHost.ResignNativeFocus() => NativeUno.uno_window_resign_native_first_responder(_nativeWindow.Handle);

	public static void Register(nint handle, XamlRoot xamlRoot, MacOSWindowHost host)
	{
		XamlRootMap.Register(xamlRoot, host);
		_windows.Add(handle, new WeakReference<MacOSWindowHost>(host));
	}

	private static void Unregister(nint handle) => _windows.Remove(handle);

	/// <summary>
	/// Returns the native window handle for the given XamlRoot, or 0 if not found.
	/// Used by IME extension to activate/deactivate native IME routing.
	/// </summary>
	internal static nint GetNativeHandleForXamlRoot(XamlRoot? xamlRoot)
	{
		if (xamlRoot is null)
		{
			return 0;
		}

		foreach (var (handle, weak) in _windows)
		{
			if (weak.TryGetTarget(out var host) && host._xamlRoot == xamlRoot)
			{
				return handle;
			}
		}

		return 0;
	}

	private static MacOSWindowHost? GetWindowHost(nint handle)
	{
		if (_windows.TryGetValue(handle, out var weak))
		{
			weak.TryGetTarget(out var window);
			return window;
		}
		return null;
	}

	[UnmanagedCallersOnly(CallConvs = new[] { typeof(CallConvCdecl) })]
	private static void MetalDraw(nint handle, double width, double height, nint texture)
	{
		// This runs directly from a native callback, so an escaping managed exception would
		// fail-fast the process. Route it through the recoverable handler like the other hosts.
		try
		{
			var window = GetWindowHost(handle);
			window?.MetalDraw(width, height, texture);
		}
		catch (Exception e)
		{
			ApplicationExtensions.RaiseRecoverableUnhandledExceptionOrLog(Application.Current, e, typeof(MacOSWindowHost));
		}
	}

	[UnmanagedCallersOnly(CallConvs = new[] { typeof(CallConvCdecl) })]
	private static unsafe void SoftDraw(nint handle, double width, double height, nint* data, int* rowBytes, int* size)
	{
		try
		{
			var window = GetWindowHost(handle);
			window?.SoftDraw(width, height, data, rowBytes, size);
		}
		catch (Exception e)
		{
			ApplicationExtensions.RaiseRecoverableUnhandledExceptionOrLog(Application.Current, e, typeof(MacOSWindowHost));
		}
	}

	[UnmanagedCallersOnly(CallConvs = new[] { typeof(CallConvCdecl) })]
	private static void Resize(nint handle, double width, double height)
	{
		var window = GetWindowHost(handle);
		if (window is not null)
		{
			window.UpdateWindowSize(width, height);
		}
		else if (typeof(MacOSWindowHost).Log().IsEnabled(LogLevel.Warning))
		{
			// _initializationCompleted takes care of some legit cases where this can happen, e.g. the NSView.window might not yet be set when the view is created but not yet assigned
			typeof(MacOSWindowHost).Log().Warn($"MacOSWindowHost.Resize could not map 0x{handle:X} with an NSWindow");
		}
	}

	[UnmanagedCallersOnly(CallConvs = new[] { typeof(CallConvCdecl) })]
	private static void OnMoveEvent(nint handle, double x, double y)
	{
		var window = GetWindowHost(handle);
		if (window is not null)
		{
			window.PositionChanged?.Invoke(window, new PointInt32((int)x, (int)y));
		}
		// the first event occurs before the managed side is ready to handle it
		// this special case is handled inside MacOSWindowWrapper constructor
	}

	// IUnoKeyboardInputSource

	public event TypedEventHandler<object, KeyEventArgs>? KeyDown;
	public event TypedEventHandler<object, KeyEventArgs>? KeyUp;
	event TypedEventHandler<object, CharacterReceivedEventArgs>? IUnoKeyboardInputSource.CharacterReceived { add { } remove { } }

	private static KeyEventArgs CreateArgs(VirtualKey key, VirtualKeyModifiers mods, uint scanCode, ushort unicode, bool wasKeyDown)
	{
		// Like WM_KEYDOWN/WM_KEYUP on Windows: one key stroke per event; native reports an auto-repeat or a key-up as previously down.
		var status = new CorePhysicalKeyStatus
		{
			ScanCode = scanCode,
			RepeatCount = 1,
			WasKeyDown = wasKeyDown,
		};
		return new KeyEventArgs("keyboard", key, mods, status, GetCharacter(key, mods, unicode));
	}

	// macOS gives a character to keys Windows sends no WM_CHAR for, and a TextBox typed it: 0x10 for every function
	// key, 0x1C-0x1F for the arrows, 0x0B for Page Up. Keep the characters Windows sends, Backspace, Tab, Escape and
	// Return included, as WinUI raises CharacterReceived for them, and the control code of a key pressed with Control
	// (0x03 for Ctrl+C). Other control codes come from keys the host doesn't map (0x10 for the JIS Eisu and Kana keys),
	// which Windows sends none for either.
	private static char? GetCharacter(VirtualKey key, VirtualKeyModifiers mods, ushort unicode)
		=> unicode == 0 || IsKeyWithoutCharacter(key) ? null
			// the keypad's Enter gives 0x03, for which Windows sends '\r'
			: key == VirtualKey.Enter && unicode == 0x03 ? '\r'
			: mods.HasFlag(VirtualKeyModifiers.Control) ? (char)unicode
			: char.IsControl((char)unicode) && unicode is not ('\b' or '\t' or '\r' or 0x1B) ? null
			: (char)unicode;

	private static bool IsKeyWithoutCharacter(VirtualKey key)
		=> key is (>= VirtualKey.F1 and <= VirtualKey.F24)
			or VirtualKey.Left or VirtualKey.Up or VirtualKey.Right or VirtualKey.Down
			or VirtualKey.Home or VirtualKey.End or VirtualKey.PageUp or VirtualKey.PageDown
			or VirtualKey.Insert or VirtualKey.Delete or VirtualKey.Help or VirtualKey.Clear;

	// What OnRawKeyDown returns to the native side (UNOWindow.m, sendEvent:).
	private const int KeyDownNotHandled = 0;
	private const int KeyDownHandled = 1;
	// A PasswordBox types without an input method session, so the native side has no command to decide an unhandled
	// key with, and would answer every such key with the error sound.
	private const int KeyDownNotHandledInTextInput = 2;

	[UnmanagedCallersOnly(CallConvs = new[] { typeof(CallConvCdecl) })]
	private static int OnRawKeyDown(nint handle, VirtualKey key, VirtualKeyModifiers mods, uint scanCode, ushort unicode, byte wasKeyDown)
	{
		try
		{
			if (typeof(MacOSWindowHost).Log().IsEnabled(LogLevel.Trace))
			{
				typeof(MacOSWindowHost).Log().Trace($"OnRawKeyDown '${key}', mods: '{mods}', scanCode: {scanCode}, unicode: {unicode}, wasKeyDown: {wasKeyDown}");
			}

			var window = GetWindowHost(handle);

			// if fullscreen then the OS will return to the default, overlapped window and we need to dispose the current presenter
			if ((key == VirtualKey.Escape) && NativeUno.uno_window_is_full_screen(handle))
			{
				window?._winUIWindow?.AppWindow?.SetPresenter(AppWindowPresenterKind.Default);
				// also notify media player(s) that could be running in (the soon to be not so) full screen
				MacOSMediaPlayerPresenterExtension.OnEscapingFullScreen();
			}

			var keyDown = window?.KeyDown;
			if (keyDown is null)
			{
				return KeyDownNotHandled;
			}
			// Taken before the handlers run: one that moves focus on Return (a sign-in form) leaves the key unhandled.
			var inPasswordBox = FocusManager.GetFocusedElement(window!._xamlRoot) is Microsoft.UI.Xaml.Controls.PasswordBox;
			var args = CreateArgs(key, mods, scanCode, unicode, wasKeyDown != 0);
			keyDown.Invoke(window!, args);
			if (args.Handled || args.ContextRequestHandled)
			{
				return KeyDownHandled;
			}

			return inPasswordBox ? KeyDownNotHandledInTextInput : KeyDownNotHandled;
		}
		catch (Exception e)
		{
			Application.Current.RaiseRecoverableUnhandledException(e);
			return 0;
		}
	}

	[UnmanagedCallersOnly(CallConvs = new[] { typeof(CallConvCdecl) })]
	private static int OnRawKeyUp(nint handle, VirtualKey key, VirtualKeyModifiers mods, uint scanCode, ushort unicode, byte wasKeyDown)
	{
		try
		{
			if (typeof(MacOSWindowHost).Log().IsEnabled(LogLevel.Trace))
			{
				typeof(MacOSWindowHost).Log().Trace($"OnRawKeyUp '${key}', mods: '{mods}', scanCode: {scanCode}, unicode: {unicode}");
			}

			var window = GetWindowHost(handle);
			var keyUp = window?.KeyUp;
			if (keyUp is null)
			{
				return 0;
			}
			var args = CreateArgs(key, mods, scanCode, unicode, wasKeyDown != 0);
			keyUp.Invoke(window!, args);
			return args.Handled ? 1 : 0;
		}
		catch (Exception e)
		{
			Application.Current.RaiseRecoverableUnhandledException(e);
			return 0;
		}
	}

	// IME (Input Method Editor) callbacks for NSTextInputClient composition support

	[UnmanagedCallersOnly(CallConvs = new[] { typeof(CallConvCdecl) })]
	private static unsafe void OnImeInsertText(nint handle, ushort* textPtr, int length)
	{
		try
		{
			var text = new string((char*)textPtr, 0, length);
			if (typeof(MacOSWindowHost).Log().IsEnabled(LogLevel.Trace))
			{
				typeof(MacOSWindowHost).Log().Trace($"OnImeInsertText: '{text}'");
			}
			MacOSImeTextBoxExtension.Instance.OnInsertText(text);
		}
		catch (Exception e)
		{
			Application.Current.RaiseRecoverableUnhandledException(e);
		}
	}

	[UnmanagedCallersOnly(CallConvs = new[] { typeof(CallConvCdecl) })]
	private static unsafe void OnImeSetMarkedText(nint handle, ushort* textPtr, int length, int selectedStart, int selectedLength)
	{
		try
		{
			var text = length > 0 ? new string((char*)textPtr, 0, length) : string.Empty;
			if (typeof(MacOSWindowHost).Log().IsEnabled(LogLevel.Trace))
			{
				typeof(MacOSWindowHost).Log().Trace($"OnImeSetMarkedText: '{text}' selected: [{selectedStart}..{selectedStart + selectedLength}]");
			}
			MacOSImeTextBoxExtension.Instance.OnSetMarkedText(text, selectedStart, selectedLength);
		}
		catch (Exception e)
		{
			Application.Current.RaiseRecoverableUnhandledException(e);
		}
	}

	[UnmanagedCallersOnly(CallConvs = new[] { typeof(CallConvCdecl) })]
	private static void OnImeUnmarkText(nint handle)
	{
		try
		{
			if (typeof(MacOSWindowHost).Log().IsEnabled(LogLevel.Trace))
			{
				typeof(MacOSWindowHost).Log().Trace("OnImeUnmarkText");
			}
			MacOSImeTextBoxExtension.Instance.OnUnmarkText();
		}
		catch (Exception e)
		{
			Application.Current.RaiseRecoverableUnhandledException(e);
		}
	}

	[UnmanagedCallersOnly(CallConvs = new[] { typeof(CallConvCdecl) })]
	private static unsafe void OnImeGetCaretRect(nint handle, double* x, double* y, double* width, double* height)
	{
		try
		{
			var rect = MacOSImeTextBoxExtension.Instance.GetCaretRect();
			*x = rect.X;
			*y = rect.Y;
			*width = rect.Width;
			*height = rect.Height;
		}
		catch (Exception e)
		{
			*x = *y = *width = *height = 0;
			Application.Current.RaiseRecoverableUnhandledException(e);
		}
	}

	// IUnoCorePointerInputSource

	// https://developer.apple.com/documentation/appkit/nseventtype
	private const int NSEventTypeLeftMouseDown = 1;
	private const int NSEventTypeRightMouseDown = 2;
	private const int NSEventTypeOtherMouseDown = 25;

	private CoreCursor? _pointerCursor = new(CoreCursorType.Arrow, 0);

	private static Point _previousPosition;
	private static PointerPointProperties? _previousProperties;

	[NotImplemented] public bool HasCapture => false;

	public CoreCursor? PointerCursor
	{
		get => _pointerCursor;
		set
		{
			if (value is null)
			{
				if (_pointerCursor is not null)
				{
					NativeUno.uno_cursor_hide();
					_pointerCursor = null;
				}
			}
			else
			{
				if (_pointerCursor is null)
				{
					NativeUno.uno_cursor_show();
				}
				_pointerCursor = value;
				if (!NativeUno.uno_cursor_set(_pointerCursor.Type))
				{
					if (this.Log().IsEnabled(LogLevel.Warning))
					{
						this.Log().LogWarning($"Cursor type '{_pointerCursor.Type}' is not supported on macOS. Closest approximation or default cursor is used instead.");
					}
				}
			}
		}
	}

	public Point PointerPosition => _previousPosition;

#pragma warning disable CS0067
	public event TypedEventHandler<object, PointerEventArgs>? PointerCaptureLost;
#pragma warning restore CS0067
	public event TypedEventHandler<object, PointerEventArgs>? PointerEntered;
	public event TypedEventHandler<object, PointerEventArgs>? PointerExited;
	public event TypedEventHandler<object, PointerEventArgs>? PointerMoved;
	public event TypedEventHandler<object, PointerEventArgs>? PointerPressed;
	public event TypedEventHandler<object, PointerEventArgs>? PointerReleased;
	public event TypedEventHandler<object, PointerEventArgs>? PointerWheelChanged;
#pragma warning disable CS0067
	public event TypedEventHandler<object, PointerEventArgs>? PointerCancelled; // Uno Only
#pragma warning restore CS0067

	[UnmanagedCallersOnly(CallConvs = new[] { typeof(CallConvCdecl) })]
	internal static unsafe int OnMouseEvent(nint handle, NativeMouseEventData* data)
	{
		try
		{
			var window = GetWindowHost(handle);
			if (window is null)
			{
				return 0; // unhandled
			}

			TypedEventHandler<object, PointerEventArgs>? mouseEvent = null;
			switch (data->EventType)
			{
				case NativeMouseEvents.Entered:
					mouseEvent = window.PointerEntered;
					break;
				case NativeMouseEvents.Exited:
					mouseEvent = window.PointerExited;
					break;
				case NativeMouseEvents.Down:
					mouseEvent = window.PointerPressed;
					break;
				case NativeMouseEvents.Up:
					mouseEvent = window.PointerReleased;
					break;
				case NativeMouseEvents.Moved:
					mouseEvent = window.PointerMoved;
					break;
				case NativeMouseEvents.ScrollWheel:
					mouseEvent = window.PointerWheelChanged;
					break;
			}
			if (mouseEvent is null)
			{
				return 0; // unhandled
			}

			mouseEvent(window, BuildPointerArgs(*data));
			// always let the native side know about the mouse events, e.g. setting keyWindow, embedded native controls
			return 0;
		}
		catch (Exception e)
		{
			Application.Current.RaiseRecoverableUnhandledException(e);
			return 0;
		}
	}

	private static PointerEventArgs BuildPointerArgs(NativeMouseEventData data)
	{
		var position = new Point(data.X, data.Y);
		var pointerDevice = PointerDevice.For(data.PointerDeviceType);
		var properties = GetPointerProperties(data).SetUpdateKindFromPrevious(_previousProperties);

		var point = new PointerPoint(data.FrameId, data.Timestamp, pointerDevice, data.Pid, position, position, data.InContact, properties);
		var args = new PointerEventArgs(point, data.KeyModifiers);

		_previousPosition = position;
		_previousProperties = properties;

		return args;
	}

	private static PointerPointProperties GetPointerProperties(NativeMouseEventData data)
	{
		var properties = new PointerPointProperties()
		{
			IsInRange = true,
			IsPrimary = true,
			IsLeftButtonPressed = (data.MouseButtons & NSEventTypeLeftMouseDown) == NSEventTypeLeftMouseDown,
			IsRightButtonPressed = (data.MouseButtons & NSEventTypeRightMouseDown) == NSEventTypeRightMouseDown,
			IsMiddleButtonPressed = (data.MouseButtons & NSEventTypeOtherMouseDown) == NSEventTypeOtherMouseDown,
		};

		if (data.PointerDeviceType == PointerDeviceType.Pen)
		{
			properties.XTilt = data.TiltX;
			properties.YTilt = data.TiltY;
			properties.Pressure = data.Pressure;
		}

		if (data.EventType == NativeMouseEvents.ScrollWheel)
		{
			var y = data.ScrollingDeltaY;
			if (y == 0)
			{
				// Note: if X and Y are != 0, we should raise 2 events!
				properties.IsHorizontalMouseWheel = true;
				properties.MouseWheelDelta = data.ScrollingDeltaX;
			}
			else
			{
				properties.MouseWheelDelta = y;
			}
		}

		return properties;
	}

	public void ReleasePointerCapture() => LogNotSupported();
	public void ReleasePointerCapture(PointerIdentifier p) => LogNotSupported();
	public void SetPointerCapture() => LogNotSupported();
	public void SetPointerCapture(PointerIdentifier p) => LogNotSupported();

	private void LogNotSupported([CallerMemberName] string member = "")
	{
		if (this.Log().IsEnabled(LogLevel.Debug))
		{
			this.Log().Debug($"{member} not supported on macOS.");
		}
	}

	// Window

	internal event EventHandler<CancelEventArgs>? Closing;

	[UnmanagedCallersOnly(CallConvs = new[] { typeof(CallConvCdecl) })]
	// System.Boolean is not blittable / https://learn.microsoft.com/en-us/dotnet/framework/interop/blittable-and-non-blittable-types
	internal static int WindowShouldClose(nint handle)
	{
		try
		{
			var window = GetWindowHost(handle);
			var cancel = new CancelEventArgs();
			window?.Closing?.Invoke(window, cancel);
			if (cancel.Cancel && typeof(MacOSWindowHost).Log().IsEnabled(LogLevel.Debug))
			{
				// a cancelled quit leaves no other trace
				typeof(MacOSWindowHost).Log().Debug($"AppWindow.Closing cancelled the close of window 0x{handle:X}, and the application's quit if one was in progress.");
			}
			return cancel.Cancel ? 0 : 1;
		}
		catch (Exception e)
		{
			if (typeof(MacOSWindowHost).Log().IsEnabled(LogLevel.Error))
			{
				typeof(MacOSWindowHost).Log().Error($"An AppWindow.Closing handler of window 0x{handle:X} threw, so the window stays open, and the application's quit if one was in progress is cancelled.", e);
			}
			Application.Current.RaiseRecoverableUnhandledException(e);
			return 0;
		}
	}

	/// <summary>
	/// Raised when the native window becomes (true) or stops being (false) the key window.
	/// </summary>
	internal event EventHandler<(bool IsActive, bool ByPointer)>? ActivationChanged;

	[UnmanagedCallersOnly(CallConvs = new[] { typeof(CallConvCdecl) })]
	internal static void WindowActivationChanged(nint handle, int isActive, int byPointer)
	{
		try
		{
			var window = GetWindowHost(handle);
			window?.ActivationChanged?.Invoke(window, (isActive != 0, byPointer != 0));
		}
		catch (Exception e)
		{
			Application.Current.RaiseRecoverableUnhandledException(e);
		}
	}

	/// <summary>
	/// Resolves what a left-button press at a content point (in logical pixels) does while the content extends into the title bar.
	/// </summary>
	internal Func<double, double, MacOSNonClientPointerAction>? NonClientHitTest { get; set; }

	[UnmanagedCallersOnly(CallConvs = new[] { typeof(CallConvCdecl) })]
	internal static MacOSNonClientPointerAction WindowNonClientHitTest(nint handle, double x, double y)
	{
		try
		{
			return GetWindowHost(handle)?.NonClientHitTest?.Invoke(x, y) ?? MacOSNonClientPointerAction.Client;
		}
		catch (Exception e)
		{
			Application.Current.RaiseRecoverableUnhandledException(e);
			return MacOSNonClientPointerAction.Client;
		}
	}

	internal event EventHandler<EventArgs>? Closed;

	[UnmanagedCallersOnly(CallConvs = new[] { typeof(CallConvCdecl) })]
	internal static void WindowClose(nint handle)
	{
		try
		{
			var window = GetWindowHost(handle);
			if (window is not null)
			{
				// Stop the render thread before tearing down the native window / graphics context.
				window._metalRenderThread?.Dispose();
				window._metalRenderThread = null;
				(window.RootElement?.Visual.CompositionTarget as CompositionTarget)?.ReleasePresentedNativeElementRegions();
				Unregister(handle);
				window._nativeWindow.Destroyed();
				// After Destroyed(), which tears down accessibility while the map is still well-formed. This is what
				// releases the closed target's frame drivers.
				XamlRootMap.Unregister(window._xamlRoot);
				window.Closed?.Invoke(window, EventArgs.Empty);
				// Before the context it is bound to, and safe even though DrawingFactory.Current may still point
				// here: Dispose frees only the GPU contexts, while everything reached through Current is CPU-side.
				(window._renderer as IDisposable)?.Dispose();
				window._context?.Dispose();
			}
		}
		catch (Exception e)
		{
			Application.Current.RaiseRecoverableUnhandledException(e);
		}
	}

	// DisplayInformation

	public MacOSDisplayInformationExtension? DisplayInformationExtension { get; set; }

	[UnmanagedCallersOnly(CallConvs = new[] { typeof(CallConvCdecl) })]
	internal static void ScreenChanged(nint handle, uint width, uint height, double scaleFactor)
	{
		if (typeof(MacOSWindowHost).Log().IsEnabled(LogLevel.Trace))
		{
			typeof(MacOSWindowHost).Log().Trace($"MacOSWindowHost.ScreenChanged window: {handle} size {width} x {height} @ {scaleFactor}x");
		}

		try
		{
			var window = GetWindowHost(handle);
			window?.DisplayInformationExtension?.Update(width, height, scaleFactor);
			window?.RasterizationScaleChanged?.Invoke(window, EventArgs.Empty);

			if (window?._metalRenderThread is { } renderThread)
			{
				// Moving between screens can change the refresh rate (e.g. 120Hz laptop -> 60Hz external).
				renderThread.UpdateTargetFps(ResolveTargetFps(NativeUno.uno_window_get_refresh_rate(handle)));
			}
		}
		catch (Exception e)
		{
			Application.Current.RaiseRecoverableUnhandledException(e);
		}
	}

	[UnmanagedCallersOnly(CallConvs = new[] { typeof(CallConvCdecl) })]
	internal static void ScreenParametersChanged(nint handle)
	{
		if (typeof(MacOSWindowHost).Log().IsEnabled(LogLevel.Trace))
		{
			typeof(MacOSWindowHost).Log().Trace($"MacOSWindowHost.ScreenParametersChanged window: {handle}");
		}

		try
		{
			var window = GetWindowHost(handle);
			window?._displayInformation.NotifyDpiChanged();
			window?.RasterizationScaleChanged?.Invoke(window, EventArgs.Empty);
		}
		catch (Exception e)
		{
			Application.Current.RaiseRecoverableUnhandledException(e);
		}
	}

	// --- Render thread ---

	/// <summary>
	/// Dedicated render thread for macOS Metal: draws the recorded SKPicture into the context's
	/// texture, then presents it onto a freshly acquired drawable — all off the UI thread so a slow
	/// present / VSync wait never blocks input or layout. Mirrors the Win32 render thread and the iOS
	/// CADisplayLink render thread.
	/// </summary>
	/// <remarks>
	/// Frame requests are paced by a <see cref="FramePacer"/>, exactly as X11 paces its render
	/// thread. This is not an optimization: <c>nextDrawable</c> blocks for ~1s and then returns nil
	/// once the layer's pool is exhausted, so an unpaced loop that acquires as fast as it is
	/// signalled outruns the compositor and turns every frame into a one-second stall. Pacing keeps
	/// acquisitions at most one per refresh interval, which is the rate the compositor recycles at.
	/// A timer drives the pace rather than the display, so the render clock keeps ticking even when
	/// the display does not (occluded window, headless CI agent).
	/// </remarks>
	private sealed class MacOSRenderThread : IDisposable
	{
		/// <summary>
		/// Consecutive unpresentable frames tolerated at the normal pace before retries start
		/// backing off. Brief failures are expected (a zero-sized layer during window setup, a
		/// drawable still held across a resize) and should recover within a frame or two.
		/// </summary>
		private const int UnthrottledRetries = 3;

		private const int InitialBackoffMs = 16;
		private const int MaxBackoffMs = 1000;

		/// <summary>Minimum interval between "still cannot present" warnings.</summary>
		private const int FailureLogIntervalMs = 5000;

		/// <summary>A presented frame slower than this is worth reporting.</summary>
		private const int SlowFrameMs = 100;

		private readonly Thread _thread;
		private readonly AutoResetEvent _frameSignal = new(false);
		private readonly ManualResetEventSlim _presentedEvent = new(false);
		private readonly ManualResetEventSlim _shutdown = new(false);
		private readonly FramePacer _framePacer;
		private readonly nint _windowHandle;
		/// <summary>Draws and presents one frame at the given pixel size; false when it could not be presented.</summary>
		private readonly Func<double, double, bool> _drawFrame;
		private volatile bool _disposed;

		// Render-thread only.
		private int _consecutiveFailures;
		private long _firstFailureTimestamp;
		private long _lastFailureLogTimestamp;
		private long _lastFrameLogTimestamp;

		internal MacOSRenderThread(nint windowHandle, Func<double, double, bool> drawFrame, double targetFps)
		{
			_windowHandle = windowHandle;
			_drawFrame = drawFrame;
			_framePacer = new FramePacer(targetFps, SignalFrameDue);
			_thread = new Thread(RenderLoop) { Name = "Uno macOS Render Thread", IsBackground = true };
			_thread.Start();
		}

		/// <summary>
		/// Pacer callback: the frame deadline has arrived, so let the render loop run.
		/// </summary>
		/// <remarks>
		/// <see cref="Dispose"/> stops the pacer before disposing the events, but a timer callback
		/// already in flight can still land afterwards — swallow that rather than let it surface as
		/// an unhandled exception on a timer thread during window teardown.
		/// </remarks>
		private void SignalFrameDue()
		{
			try
			{
				_frameSignal.Set();
			}
			catch (ObjectDisposedException)
			{
			}
		}

		/// <summary>
		/// Asks for a frame. Requests made within the same frame interval coalesce into one
		/// wake-up. Resets the present-completion event first so a <see cref="WaitForNextPresent"/>
		/// caller can never observe a previous present.
		/// </summary>
		internal void RequestFrame()
		{
			_presentedEvent.Reset();
			_framePacer.RequestFrame();
		}

		/// <summary>
		/// Retargets the pace, e.g. when the window moves to a screen with a different refresh rate.
		/// </summary>
		internal void UpdateTargetFps(double fps)
		{
			if (fps > 0)
			{
				_framePacer.UpdateTargetFps(fps);
			}
		}

		/// <summary>
		/// Blocks until the render thread finishes presenting the current frame, and returns
		/// <see langword="false"/> if the timeout elapsed first.
		/// </summary>
		/// <remarks>
		/// Currently unused. It mirrors the Win32 render-thread contract, where the UI thread waits for
		/// a present during a synchronous resize/show (Win32WindowWrapper.SynchronousRenderAndDraw).
		/// </remarks>
		internal bool WaitForNextPresent(TimeSpan timeout) => _presentedEvent.Wait(timeout);

		private void RenderLoop()
		{
			while (!_disposed)
			{
				_frameSignal.WaitOne();
				if (_disposed)
				{
					break;
				}

				_framePacer.OnFrameStart();

				var framePresented = false;
				// The present path calls into AppKit and Core Animation (wgpu reads the layer's view and window), and this
				// thread has no autorelease pool: without one, what they autorelease piles up until the thread exits during
				// window close, and dropping a view's last reference there deallocates it off the main thread.
				var pool = NativeMac.objc_autoreleasePoolPush();
				try
				{
					if (NativeUno.uno_window_get_drawable_size(_windowHandle, out var width, out var height))
					{
						// Timed: the draw ends in a nextDrawable wait, and whether that blocks (and for how
						// long) on a given machine is the single fact that separates "the render thread is
						// stuck" from "the render thread is idle and something else is slow".
						var frameStart = Stopwatch.GetTimestamp();
						framePresented = _drawFrame(width, height);
						ReportFrame(framePresented, ElapsedMsSince(frameStart));
					}

					if (framePresented)
					{
						// Only a frame that actually reached the screen may release a waiter.
						_presentedEvent.Set();
					}
				}
				catch (Exception ex)
				{
					// Intentionally broad: the loop must survive any per-frame Skia or interop failure.
					// Letting an exception escape would end the thread and stop rendering permanently.
					if (this.Log().IsEnabled(LogLevel.Error))
					{
						this.Log().Error($"macOS render thread error: {ex}");
					}
				}
				finally
				{
					NativeMac.objc_autoreleasePoolPop(pool);
				}

				if (framePresented)
				{
					OnFramePresented();
				}
				else if (!_disposed)
				{
					RetryFrame();
				}
			}
		}

		private void OnFramePresented()
		{
			if (_consecutiveFailures == 0)
			{
				return;
			}

			if (this.Log().IsEnabled(LogLevel.Information))
			{
				this.Log().Info(
					$"macOS render thread presented a frame again after {_consecutiveFailures} failed " +
					$"attempt(s) over {ElapsedMsSince(_firstFailureTimestamp)}ms.");
			}

			_consecutiveFailures = 0;
			_lastFailureLogTimestamp = 0;
		}

		/// <summary>
		/// Re-arms a frame that could not be presented. The request must not be dropped:
		/// <see cref="CompositionTarget.RequestNewFrame"/> latches its render-requested flag and only
		/// clears it once a frame is actually drawn, so it will not signal us again on its own, and
		/// anything awaiting a render (RenderTargetBitmap jobs, composition animations) would hang.
		/// Retries are paced, and back off once failures persist so a window that can never present
		/// (minimized, or a compositor that stopped recycling drawables) does not spin the GPU.
		/// </summary>
		private void RetryFrame()
		{
			if (_consecutiveFailures == 0)
			{
				_firstFailureTimestamp = Stopwatch.GetTimestamp();
			}

			_consecutiveFailures++;
			ReportPersistentFailure();

			var backoff = BackoffDelayMs(_consecutiveFailures);
			if (backoff > 0 && _shutdown.Wait(backoff))
			{
				// Disposed while backing off.
				return;
			}

			_framePacer.RequestFrame();
		}

		/// <summary>
		/// Surfaces a frame that could not be presented, or was presented but slow. Both are reported the
		/// first time and then at most once per <see cref="FailureLogIntervalMs"/>, so a pathological
		/// agent shows up in the log immediately instead of only after several consecutive failures.
		/// </summary>
		private void ReportFrame(bool presented, long elapsedMs)
		{
			if (presented && elapsedMs < SlowFrameMs)
			{
				return;
			}

			if (!this.Log().IsEnabled(LogLevel.Warning))
			{
				return;
			}

			if (_lastFrameLogTimestamp != 0 && ElapsedMsSince(_lastFrameLogTimestamp) < FailureLogIntervalMs)
			{
				return;
			}

			_lastFrameLogTimestamp = Stopwatch.GetTimestamp();
			this.Log().Warn(
				$"macOS render thread frame {(presented ? "was slow" : "was not presented")} for window "
				+ $"{_windowHandle}: draw and present took {elapsedMs}ms.");
		}

		private void ReportPersistentFailure()
		{
			if (!this.Log().IsEnabled(LogLevel.Warning))
			{
				return;
			}

			if (_consecutiveFailures <= UnthrottledRetries)
			{
				// Still inside the tolerated window — a frame or two of failure is routine.
				return;
			}

			if (_consecutiveFailures > UnthrottledRetries + 1
				&& ElapsedMsSince(_lastFailureLogTimestamp) < FailureLogIntervalMs)
			{
				return;
			}

			_lastFailureLogTimestamp = Stopwatch.GetTimestamp();
			this.Log().Warn(
				$"macOS render thread could not present {_consecutiveFailures} consecutive frame(s) over " +
				$"{ElapsedMsSince(_firstFailureTimestamp)}ms for window {_windowHandle}: the layer vended no " +
				$"drawable. Retrying with backoff; rendering for this window is stalled until one is available.");
		}

		private static long ElapsedMsSince(long timestamp)
			=> timestamp == 0 ? 0 : (long)Stopwatch.GetElapsedTime(timestamp).TotalMilliseconds;

		private static int BackoffDelayMs(int consecutiveFailures)
		{
			if (consecutiveFailures <= UnthrottledRetries)
			{
				// Still within the tolerated window: retry at the normal pace.
				return 0;
			}

			// Double from InitialBackoffMs, capped — the shift is bounded so it cannot overflow.
			var steps = Math.Min(consecutiveFailures - UnthrottledRetries - 1, 8);
			return Math.Min(MaxBackoffMs, InitialBackoffMs << steps);
		}

		/// <summary>
		/// Stops the render thread, waits for it to exit, then releases its synchronization
		/// primitives. The join is intentionally unbounded, matching the Win32 render thread: the
		/// loop only delays observing <see cref="_disposed"/> while a frame is in flight, and both
		/// <c>nextDrawable</c> and the present complete in bounded time (a vsync wait, or ~1s and a
		/// nil drawable when the window is occluded), so the thread always exits. A retry backoff
		/// waits on <see cref="_shutdown"/> rather than sleeping, so it is cut short here. The caller
		/// tears down the native window and the graphics context right after this returns, and
		/// the render thread is their sole other user, so it must be guaranteed stopped first.
		/// </summary>
		public void Dispose()
		{
			_disposed = true;
			_shutdown.Set();
			_frameSignal.Set();
			_thread.Join();

			_framePacer.Dispose();
			_frameSignal.Dispose();
			_presentedEvent.Dispose();
			_shutdown.Dispose();
		}
	}
}
