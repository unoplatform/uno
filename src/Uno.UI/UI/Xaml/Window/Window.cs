#nullable enable

using System;
using System.Threading;
using Microsoft.UI;
using Uno.Disposables;
using Uno.Foundation.Logging;
using Uno.UI.Xaml;
using Uno.UI.Xaml.Controls;
using Uno.UI.Xaml.Core;
using Windows.ApplicationModel.Activation;
using Windows.ApplicationModel.DataTransfer.DragDrop.Core;
using Windows.Foundation;
using Windows.UI.Composition;
using Windows.UI.Core;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Markup;
using Microsoft.UI.Xaml.Media;
using WinUICoreServices = Uno.UI.Xaml.Core.CoreServices;
using AppWindow = Microsoft.UI.Windowing.AppWindow;
using System.Collections.Concurrent;
using System.Diagnostics;
using System.Reflection;
using System.Runtime.CompilerServices;
using Uno.UI;
using Windows.ApplicationModel.Core;
using Windows.Devices.PointOfService;

namespace Microsoft.UI.Xaml;

/// <summary>
/// Represents an application window.
/// </summary>
[ContentProperty(Name = nameof(Content))]
public partial class Window
{
	private static readonly ConcurrentDictionary<AppWindow, Window> _appWindowMap = new();
	private static Window? _current;

	private readonly IWindowImplementation _windowImplementation;

	private bool _initialized;
	private Brush? _background;
	private WindowType _windowType;

	private WeakEventHelper.WeakEventCollection? _sizeChangedHandlers;

	internal Window(WindowType windowType, Assembly? callingAssembly = null)
	{
		// The real caller is captured by the public parameterless ctor, which guards
		// Assembly.GetCallingAssembly behind ContentHostOverride because it throws
		// PlatformNotSupportedException on AOT/mobile. Resolving it here would only ever
		// yield Uno.UI (and crash on those platforms), so we rely on what's passed in.
		CaptureOwnerAssemblyLoadContext(callingAssembly);

#if !__SKIA__
		if (_current is null && CoreApplication.IsFullFledgedApp)
		{
			windowType = WindowType.CoreWindow;
		}
#else
		windowType = WindowType.DesktopXamlSource; // Skia always uses "Desktop" windows.
#endif

		if (this.Log().IsEnabled(LogLevel.Trace))
		{
			this.Log().Trace($"Creating new window (type:{windowType})");
		}

		InitialWindow ??= this;
		_current ??= this; // TODO:MZ: Do we want this?

		AppWindow = new AppWindow();
		_appWindowMap[AppWindow] = this;

		if (
			!NativeWindowFactory.SupportsMultipleWindows

			// When a second ALC is defined with a Window, we allow it
			// even on single-window platforms
			&& Window.ContentHostOverride == null
		)
		{
			if (_current is not null && _current != this)
			{
				throw new InvalidOperationException(
					"Creating secondary windows on this platform is not allowed. " +
					"Ensure you either use Window.Current only, or that you only create a single " +
					"window instance and use it throughout your application.");
			}
		}

		_windowType = windowType;

		_windowImplementation = windowType switch
		{
			WindowType.CoreWindow => new CoreWindowWindow(this),
			WindowType.DesktopXamlSource => new DesktopWindow(this),
			_ => throw new InvalidOperationException("Unsupported window type")
		};

		if (ContentHostOverride is not null)
		{
			// Called only when a secondary ALC is setting content

			InitializeAlcState(callingAssembly);
		}

		Compositor = Microsoft.UI.Composition.Compositor.GetSharedCompositor();

		InitializeWindowingFlavor();

		SizeChanged += OnWindowSizeChanged;

		// Eagerly initialize if possible.
		if (Application.Current?.InitializationComplete == true)
		{
			Initialize();
		}

		// We set up the DisplayInformation instance after Initialize so that we have an actual window to bind to.
		// A hosted-ALC window has no native window (Initialize skips it), so skip this too. On macOS the
		// DisplayInformation extension subscribes to MacOSWindowNative.NativeWindowReady and only unsubscribes
		// when a native window is created — which never happens here — leaking the extension (pinning the ALC)
		// and letting it bind to the next unrelated native window.
		if (!IsHostedAlcWindow)
		{
			global::Windows.Graphics.Display.DisplayInformation.GetOrCreateForWindowId(AppWindow.Id);
		}
	}

	internal INativeWindowWrapper? NativeWrapper => _windowImplementation.NativeWindowWrapper;

	internal IWindowImplementation WindowImplementation => _windowImplementation;

	internal static Window GetFromAppWindow(AppWindow appWindow)
	{
		if (!_appWindowMap.TryGetValue(appWindow, out var window))
		{
			throw new InvalidOperationException("Window not found");
		}
		return window;
	}

	partial void InitializeWindowingFlavor();
	partial void InitializeAlcState(Assembly? callingAssembly);
	partial void CaptureOwnerAssemblyLoadContext(Assembly? callingAssembly);
	internal partial bool TryGetContentFromSecondaryAlc(out UIElement? content);
	private partial bool TrySetContentFromSecondaryAlc(UIElement? value, ContentControl host, Assembly callingAssembly);

#pragma warning disable 67
	/// <summary>
	/// Occurs when the window has successfully been activated.
	/// </summary>
	public event TypedEventHandler<object, WindowActivatedEventArgs> Activated
	{
		add
		{
			_windowImplementation.Activated += value;
		}
		remove
		{
			_windowImplementation.Activated -= value;
		}
	}

	/// <summary>
	/// Occurs when the app window has first rendered or has changed its rendering size.
	/// </summary>
	public event TypedEventHandler<object, WindowSizeChangedEventArgs> SizeChanged
	{
		add
		{
			_windowImplementation.SizeChanged += value;
		}
		remove
		{
			_windowImplementation.SizeChanged -= value;
		}
	}

	/// <summary>
	/// Occurs when the value of the Visible property changes.
	/// </summary>
	public event TypedEventHandler<object, WindowVisibilityChangedEventArgs> VisibilityChanged
	{
		add
		{
			_windowImplementation.VisibilityChanged += value;
		}
		remove
		{
			_windowImplementation.VisibilityChanged -= value;
		}
	}

	public AppWindow AppWindow
	{ get; }

	/// <summary>
	/// Gets a Rect value containing the height and width of the application window in units of effective (view) pixels.
	/// </summary>
	public Rect Bounds => _alcState is not null ? GetAlcWindowBounds() : _windowImplementation.Bounds;

	/// <summary>
	/// Gets the Compositor for this window.
	/// </summary>
	public Microsoft.UI.Composition.Compositor Compositor { get; private set; }

	/// <summary>
	/// Gets or sets the visual root of an application window.
	/// </summary>
	public UIElement? Content
	{
		get
		{
			return TryGetContentFromSecondaryAlc(out var alcContent)
				? alcContent
				: _windowImplementation.Content;
		}

		[MethodImpl(MethodImplOptions.NoInlining)] // No inlining to keep Assembly.GetCallingAssembly accurate
		set
		{
			if (!ReferenceEquals(value, Content))
			{
				// As WinUI, before anything changes: the main window's root takes its content without a content property.
				UIElement.EnsureCanBeChild(value, isContentProperty: true);
			}

			var host = ContentHostOverride;
			if (host is not null)
			{
				// Capture the caller *before* delegating to keep the stack frame stable for secondary ALC detection
				var callingAssembly = Assembly.GetCallingAssembly();
				if (TrySetContentFromSecondaryAlc(value, host, callingAssembly))
				{
					OnContentChanged();
					return;
				}
			}

			_windowImplementation.Content = value;
			OnContentChanged();
		}
	}

	/// <summary>
	/// Raised after <see cref="Content"/> is replaced or cleared.
	/// </summary>
	internal event EventHandler? ContentChanged;

	private void OnContentChanged()
	{
#if __SKIA__
		UpdateBackdropThemeSource();
#endif
		ContentChanged?.Invoke(this, EventArgs.Empty);
	}

	/// <summary>
	/// Gets or sets an internal <c>static</c> content host override for scenarios like secondary AssemblyLoadContext (ALC) hosting.
	/// </summary>
	/// <remarks>
	/// Global effect: This property is <c>static</c> and affects all <see cref="Window"/> instances in the application.
	/// Usage: When set, <see cref="Window.Content"/> from secondary ALCs will redirect to this <see cref="ContentControl"/>.
	/// </remarks>
	internal static ContentControl? ContentHostOverride { get; set; }

	/// <summary>
	/// Gets the window of the current thread.
	/// </summary>
	public CoreWindow? CoreWindow => _windowImplementation.CoreWindow;

#pragma warning disable RS0030 // CoreWindow is banned
	/// <summary>
	/// Use this instead of Window.Current throughout this codebase
	/// to prove it is intentional (the property is null throughout Uno.WinUI).
	/// </summary>
	internal CoreWindow? CoreWindowSafe => CoreWindow;
#pragma warning restore RS0030

	/// <summary>
	/// Gets the window of the current thread.		
	/// </summary>
	public static Window? Current
	{
		get
		{
			if (_current is null && CoreApplication.IsFullFledgedApp)
			{
				EnsureWindowCurrent();
			}

			return _current;
		}
	}

#pragma warning disable RS0030 // Current is banned
	/// <summary>
	/// Use this instead of Window.Current throughout this codebase
	/// to prove it is intentional (the property is null throughout Uno.WinUI).
	/// </summary>
	internal static Window? CurrentSafe => _current;
#pragma warning restore RS0030

	/// <summary>
	/// Use this only as a temporary measure on single-window targets.
	/// </summary>
	internal static Window? InitialWindow { get; private set; }

	internal object? NativeWindow => _windowImplementation.NativeWindow;

	/// <summary>
	/// This is run when Application.Current is set and the UI framework is ready to construct
	/// visual elements (this is important for eample for Andorid where trying to construct
	/// UI during Application ctor will fail).
	/// </summary>
	internal void Initialize()
	{
		if (Application.Current?.InitializationComplete != true)
		{
			throw new InvalidOperationException("Application was not yet initialized.");
		}

		if (_initialized)
		{
			return;
		}

		_initialized = true;

		if (_windowType is WindowType.CoreWindow)
		{
			WinUICoreServices.Instance.InitCoreWindowContentRoot();
		}

		_windowImplementation.Initialize();

		if (IsHostedAlcWindow)
		{
			// No native window backs a hosted ALC window, so Activate/Close must take the ALC paths
			// even before its content is set.
			InitializeAlcWindowMode();
		}

#if __SKIA__
		if (_systemBackdrop is not null)
		{
			// A backdrop set before the native window existed never reached it.
			ApplySystemBackdrop(_systemBackdrop);
		}
#endif
	}

	internal static void EnsureWindowCurrent()
	{
		if (_current is not null)
		{
			return;
		}

		_current = new Window(WindowType.CoreWindow);
		InitialWindow = _current;
	}

	/// <summary>
	/// Gets the CoreDispatcher object for the Window, which is generally the CoreDispatcher for the UI thread.
	/// </summary>
	public CoreDispatcher Dispatcher => CoreDispatcher.Main;

	public global::Microsoft.UI.Dispatching.DispatcherQueue DispatcherQueue => global::Microsoft.UI.Dispatching.DispatcherQueue.Main;

	/// <summary>
	/// Gets a value that reports whether the window is visible.
	/// </summary>
	public bool Visible => _alcState is not null ? GetAlcWindowVisible() : _windowImplementation.Visible;

	/// <summary>
	/// This is the real root of the **managed** visual tree.
	/// This means its the root panel which contains the <see cref="Content"/>
	/// but also the PopupRoot, the DragRoot and all other internal UI elements.
	/// On platforms like iOS and Android, we might still have few native controls above this.
	/// </summary>
	/// <remarks>This element is flagged with IsVisualTreeRoot.</remarks>
	internal UIElement? RootElement => _windowImplementation.XamlRoot?.VisualTree?.RootElement;

	internal PopupRoot? PopupRoot => _windowImplementation.XamlRoot?.VisualTree?.PopupRoot;

	internal FullWindowMediaRoot? FullWindowMediaRoot => _windowImplementation.XamlRoot?.VisualTree?.FullWindowMediaRoot;

	internal Canvas? FocusVisualLayer => _windowImplementation.XamlRoot?.VisualTree?.FocusVisualRoot;

	public void Activate()
	{
		if (_alcState is not null)
		{
			ActivateAlcWindow();
			return;
		}

		_windowImplementation.Activate();
	}

	public void Close()
	{
		if (_alcState is not null)
		{
			CloseAlcWindow();
			return;
		}

		_windowImplementation.Close();
	}

	// The parameter name differs between UWP and WinUI.
	// UWP: https://learn.microsoft.com/en-us/uwp/api/windows.ui.xaml.window.settitlebar?view=winrt-22621
	// WinUI: https://learn.microsoft.com/en-us/windows/windows-app-sdk/api/winrt/microsoft.ui.xaml.window.settitlebar?view=windows-app-sdk-1.3
	public void SetTitleBar(UIElement? titleBar) => _windowImplementation.SetTitleBar(titleBar);

	public bool ExtendsContentIntoTitleBar
	{
		get => AppWindow.TitleBar.ExtendsContentIntoTitleBar;
		set
		{
			var titleBar = AppWindow.TitleBar;
			titleBar.ExtendsContentIntoTitleBar = value;

			// Like CWindowChrome::ConfigureWindowChrome, the first opt-in makes the caption button backgrounds transparent,
			// and only the first one, so colors set later survive turning it off and on again.
			if (value && !_captionButtonBackgroundsDefaulted)
			{
				_captionButtonBackgroundsDefaulted = true;
				titleBar.ButtonBackgroundColor = Microsoft.UI.Colors.Transparent;
				titleBar.ButtonInactiveBackgroundColor = Microsoft.UI.Colors.Transparent;
			}
		}
	}

	private bool _captionButtonBackgroundsDefaulted;

	internal bool HasSupportedSystemBackdrop
	{
		get
		{
#if __SKIA__
			return IsBackdropSupported(_systemBackdrop);
#else
			return false;
#endif
		}
	}

#if __SKIA__
	private Microsoft.UI.Xaml.Media.SystemBackdrop? _systemBackdrop;
	private FrameworkElement? _backdropThemeSource;

	/// <summary>
	/// Gets or sets the system backdrop used to render materials like Mica and Acrylic.
	/// </summary>
	public Microsoft.UI.Xaml.Media.SystemBackdrop? SystemBackdrop
	{
		get => _systemBackdrop;
		set
		{
			_systemBackdrop = value;

			if (value is not null)
			{
				if (!IsBackdropImplemented(value))
				{
					this.LogWarn()?.Warn($"{nameof(SystemBackdrop)} currently supports only {nameof(Media.MicaBackdrop)} and {nameof(Media.DesktopAcrylicBackdrop)} on Skia. '{value.GetType().Name}' will not be applied natively.");
				}
				else if (!IsBackdropSupported(value))
				{
					this.LogInfo()?.Info($"'{value.GetType().Name}' is not supported on this platform. As documented for WinUI, a solid themed color is used instead of the material.");
				}
			}

			ApplySystemBackdrop(value);
		}
	}

	private void ApplySystemBackdrop(Media.SystemBackdrop? backdrop)
	{
		NativeWrapper?.SetSystemBackdrop(backdrop);
		UpdateRootVisualBackgroundForBackdrop(backdrop);
		UpdateBackdropThemeSource();
	}

	/// <summary>
	/// Tracks the content's theme while a backdrop is set, so the fallback colour follows
	/// <c>Content.ActualTheme</c> as MUX's SystemBackdrop does, retargeting when the content changes.
	/// </summary>
	private void UpdateBackdropThemeSource()
	{
		var source = _systemBackdrop is not null ? Content as FrameworkElement : null;
		if (!ReferenceEquals(source, _backdropThemeSource))
		{
			if (_backdropThemeSource is not null)
			{
				_backdropThemeSource.ActualThemeChanged -= OnBackdropThemeSourceActualThemeChanged;
			}

			_backdropThemeSource = source;
			if (source is not null)
			{
				source.ActualThemeChanged += OnBackdropThemeSourceActualThemeChanged;
			}
		}

		RefreshBackdropFallback();
	}

	private void OnBackdropThemeSourceActualThemeChanged(FrameworkElement sender, object args) => RefreshBackdropFallback();

	private void RefreshBackdropFallback()
	{
		if (RootElement is Uno.UI.Xaml.Islands.XamlIslandRoot islandRoot)
		{
			islandRoot.RefreshBackdropBackground();
		}
	}

	/// <summary>
	/// Follows MUX DesktopWindowImpl::SetXamlIslandRootBackground: a window with a backdrop drops the
	/// island root's solid background so the material shows through. App content is left alone, so an
	/// opaque page still hides the material - as it does in WinUI.
	/// </summary>
	/// <remarks>
	/// Uno diverges from MUX by gating on <see cref="IsBackdropSupported"/>. MUX transparentizes on the
	/// mere presence of a SystemBackdrop, because its MicaController always hands the target a brush -
	/// painting FallbackColor when the material can't be rendered. Uno has no such controller: the
	/// material comes from the native window (DWM on Win32, NSVisualEffectView on macOS), and every
	/// other head has no implementation at all. Transparentizing there would leave nothing behind the
	/// root, so keeping the themed background is Uno's equivalent of MUX's FallbackColor.
	/// </remarks>
	private void UpdateRootVisualBackgroundForBackdrop(Media.SystemBackdrop? backdrop)
	{
		if (RootElement is Uno.UI.Xaml.Islands.XamlIslandRoot islandRoot)
		{
			islandRoot.SetBackdropBackground(
				backdrop is null
					? Uno.UI.Xaml.Islands.BackdropBackgroundMode.None
					: IsBackdropSupported(backdrop)
						? Uno.UI.Xaml.Islands.BackdropBackgroundMode.Transparent
						: Uno.UI.Xaml.Islands.BackdropBackgroundMode.Fallback);
		}
	}

	/// <summary>
	/// Re-evaluates what the root paints after the native window's ability to render the backdrop changed.
	/// </summary>
	internal void RefreshSystemBackdropSupport() => UpdateRootVisualBackgroundForBackdrop(_systemBackdrop);

	private static bool IsBackdropImplemented(Media.SystemBackdrop? backdrop) => backdrop switch
	{
		null => true,
		Media.MicaBackdrop => true,
		Media.DesktopAcrylicBackdrop => true,
		_ => false,
	};

	/// <summary>
	/// Asks the native window whether it can actually render <paramref name="backdrop"/>.
	/// </summary>
	/// <remarks>
	/// The OS-level <c>MicaController.IsSupported()</c> is not enough on its own: it answers for the
	/// operating system, not for this head. Headless, X11, FrameBuffer, Android, iOS and WASM all
	/// inherit a no-op SetSystemBackdrop, so on Windows 11 they would pass an OS-version check and then
	/// render no material at all.
	/// </remarks>
	private bool IsBackdropSupported(Media.SystemBackdrop? backdrop)
		=> backdrop is not null && NativeWrapper?.IsSystemBackdropSupported(backdrop) is true;
#endif

	internal Brush? Background
	{
		get => _background;
		set
		{
			_background = value;

			// The frame clear reads this at present time, so an otherwise idle window needs a frame to show it.
			if (_windowImplementation.XamlRoot is { } xamlRoot)
			{
				global::Uno.UI.Hosting.XamlRootMap.GetHostForRoot(xamlRoot)?.InvalidateRender();
			}
		}
	}

	internal void NotifyContentLoaded()
	{
		_windowImplementation.NotifyContentLoaded();

#if __SKIA__
		// Re-apply pending system backdrop now that the root visual is available.
		if (_systemBackdrop is not null)
		{
			UpdateRootVisualBackgroundForBackdrop(_systemBackdrop);
			UpdateBackdropThemeSource();
		}
#endif
	}

	/// <summary>
	/// Provides a memory-friendly registration to the <see cref="SizeChanged" /> event.
	/// </summary>
	/// <returns>A disposable instance that will cancel the registration.</returns>
	internal IDisposable RegisterSizeChangedEvent(TypedEventHandler<object, WindowSizeChangedEventArgs> handler)
	{
		return WeakEventHelper.RegisterEvent(
			_sizeChangedHandlers ??= new(),
			handler,
			(h, s, e) =>
				(h as TypedEventHandler<object, WindowSizeChangedEventArgs>)?.Invoke(s, (WindowSizeChangedEventArgs)e!)
		);
	}

	private void OnWindowSizeChanged(object sender, WindowSizeChangedEventArgs e) => _sizeChangedHandlers?.Invoke(this, e);

}
