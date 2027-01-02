using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using Uno.UI.Composition.Drawing;
using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using Windows.ApplicationModel.Core;
using Windows.Foundation;
using Windows.UI.ViewManagement;
using Uno.Foundation.Logging;
using Uno.UI.Hosting;
using Microsoft.UI.Xaml;
using Uno.Disposables;
using Uno.UI;
using Uno.UI.Xaml.Controls;

namespace Uno.UI.Runtime.X11;

internal partial class X11XamlRootHost : IXamlRootHost, IAccessibilityOwner
{
	private const int DefaultColorDepth = 32;
	private const int FallbackColorDepth = 24;

	// Note For KeyPress/KeyRelease: subscribing on the top window prevents key inputs from hitting when the pointer
	// is outside the window. https://github.com/unoplatform/uno/issues/19310
	private const IntPtr RootEventsMask =
		(IntPtr)EventMask.ExposureMask |
		(IntPtr)EventMask.StructureNotifyMask |
		(IntPtr)EventMask.VisibilityChangeMask |
		(IntPtr)EventMask.KeyPressMask |
		(IntPtr)EventMask.KeyReleaseMask |
		(IntPtr)EventMask.NoEventMask;
	private const IntPtr TopEventsMask =
		(IntPtr)EventMask.ExposureMask |
		(IntPtr)EventMask.ButtonPressMask |
		(IntPtr)EventMask.ButtonReleaseMask |
		(IntPtr)EventMask.PointerMotionMask |
		(IntPtr)EventMask.EnterWindowMask |
		(IntPtr)EventMask.LeaveWindowMask |
		(IntPtr)EventMask.FocusChangeMask |
		(IntPtr)EventMask.NoEventMask;
	// We only use XI2 for pointer stuff. We use the core protocol events for everything else.
	private const IntPtr EventsHandledByXI2Mask =
		(IntPtr)EventMask.ButtonPressMask |
		(IntPtr)EventMask.PointerMotionMask |
		(IntPtr)EventMask.EnterWindowMask |
		(IntPtr)EventMask.LeaveWindowMask |
		(IntPtr)EventMask.NoEventMask;

	private static readonly int[] _glxAttribs = {
		GlxConsts.GLX_X_RENDERABLE    , /* True */ 1,
		GlxConsts.GLX_DRAWABLE_TYPE   , GlxConsts.GLX_WINDOW_BIT,
		GlxConsts.GLX_RENDER_TYPE     , GlxConsts.GLX_RGBA_BIT,
		GlxConsts.GLX_X_VISUAL_TYPE   , GlxConsts.GLX_TRUE_COLOR,
		GlxConsts.GLX_RED_SIZE        , 8,
		GlxConsts.GLX_GREEN_SIZE      , 8,
		GlxConsts.GLX_BLUE_SIZE       , 8,
		GlxConsts.GLX_ALPHA_SIZE      , 8,
		GlxConsts.GLX_DEPTH_SIZE      , 8,
		GlxConsts.GLX_STENCIL_SIZE    , 8,
		GlxConsts.GLX_DOUBLEBUFFER    , /* True */ 1,
		(int)X11Helper.None
	};

	private static bool _firstWindowCreated;
	private static readonly object _x11WindowToXamlRootHostMutex = new();
	private static readonly Dictionary<X11Window, X11XamlRootHost> _x11WindowToXamlRootHost = new();
	private static readonly ConcurrentDictionary<Window, X11XamlRootHost> _windowToHost = new();

	private readonly TaskCompletionSource _closed; // To keep it simple, only SetResult if you have the lock
	private readonly ApplicationView _applicationView;
	private readonly X11WindowWrapper _wrapper;
	private readonly Window _window;

	private int _synchronizedShutDownTopWindowIdleCounter;
	private readonly X11TitleBarDecorations _titleBarDecorations = new();

	private X11Window? _x11Window;
	private X11Window? _x11TopWindow;
	private IX11Renderer? _renderer;
	private X11Accessibility? _accessibility;
	// This window's negotiated backend, read by its CompositionTarget when it first needs one.
	private Uno.UI.Composition.Drawing.IDrawingFactory? _drawingFactory;
	Uno.UI.Composition.Drawing.IDrawingFactory? IXamlRootHost.Renderer => _drawingFactory;

	private static readonly Stopwatch _stopwatch = Stopwatch.StartNew();

	private readonly DispatcherTimer _configureTimer = new DispatcherTimer();
	private long _lastConfigureTime;
	private int _configureScheduled;

	public X11Window RootX11Window => _x11Window!.Value;
	public X11Window TopX11Window => _x11TopWindow!.Value;

	public X11XamlRootHost(X11WindowWrapper wrapper, Window winUIWindow, XamlRoot xamlRoot, Action configureCallback, Action closingCallback, Action<bool> focusCallback, Action<bool> visibilityCallback)
	{
		_wrapper = wrapper;
		_window = winUIWindow;

		_closingCallback = closingCallback;
		_focusCallback = focusCallback;
		_visibilityCallback = visibilityCallback;
		_configureCallback = configureCallback;

		_closed = new TaskCompletionSource();
		Closed = _closed.Task;

		_configureTimer.Tick += (_, _) =>
		{
			_configureTimer.Stop();
			Interlocked.Exchange(ref _lastConfigureTime, _stopwatch.ElapsedMilliseconds);
			_configureScheduled = 0;
			_configureCallback();
		};

		_applicationView = ApplicationView.GetForWindowId(winUIWindow.AppWindow.Id);
		CoreApplication.GetCurrentView().TitleBar.ExtendViewIntoTitleBarChanged += UpdateWindowPropertiesFromCoreApplication;
		winUIWindow.AppWindow.TitleBar.ExtendsContentIntoTitleBarChanged += ExtendContentIntoTitleBar;

		Initialize();

		// Note: the timing of XamlRootMap.Register is very fragile. It needs to be early enough
		// so things like UpdateWindowPropertiesFromPackage can read the DPI, but also late enough so that
		// the X11Window is "initialized".
		// The frame pacer must exist before XamlRootMap.Register, which asks the new host for any frame already
		// requested, and before UpdateWindowPropertiesFromPackage: reading the DPI creates the DisplayInformation
		// extension, whose UpdateDetails reports the screen refresh rate through UpdateRenderTimerFps.
		_framePacer = CreateFramePacer();

		_windowToHost[winUIWindow] = this;
		XamlRootMap.Register(xamlRoot, this);

		UpdateWindowPropertiesFromPackage();

		// only start listening to events after we're done setting everything up
		InitializeX11EventsThread();
		_renderThread = InitRenderThread();

		Closed.ContinueWith(_ =>
		{
			using (X11Helper.XLock(RootX11Window.Display))
			{
				DisposeAccessibility();
				XamlRootMap.Unregister(xamlRoot);
				_windowToHost.Remove(winUIWindow, out var _);
				CoreApplication.GetCurrentView().TitleBar.ExtendViewIntoTitleBarChanged -= UpdateWindowPropertiesFromCoreApplication;
				winUIWindow.AppWindow.TitleBar.ExtendsContentIntoTitleBarChanged -= ExtendContentIntoTitleBar;
				_framePacer.Dispose();
				_renderRequested.Dispose();
				_renderer?.Dispose();
			}
		});
	}

	public static X11XamlRootHost? GetHostFromWindow(Window window)
		=> _windowToHost.TryGetValue(window, out var host) ? host : null;

	public Task Closed { get; }

	internal void UpdateWindowPropertiesFromCoreApplication()
	{
		if (Closed.IsCompleted)
		{
			return;
		}

		var coreApplicationView = CoreApplication.GetCurrentView();

		ExtendContentIntoTitleBar(coreApplicationView.TitleBar.ExtendViewIntoTitleBar);
	}

	internal void ExtendContentIntoTitleBar(bool extend)
		=> SetDecorations(_titleBarDecorations.ExtendContentIntoTitleBar(extend));

	internal void SetPresenterHasTitleBar(bool hasTitleBar)
		=> SetDecorations(_titleBarDecorations.SetPresenterHasTitleBar(hasTitleBar));

	private void SetDecorations(int decorations)
	{
		if (!Closed.IsCompleted)
		{
			X11Helper.SetMotifWMDecorationsWord(RootX11Window, decorations);
		}
	}

	private void UpdateWindowPropertiesFromPackage()
	{
		// Icon path resolution must stay on the UI thread: BitmapImage.GetScaledPath reads
		// DisplayInformation, and creating it from another thread races the one created for
		// the window (X11DisplayInformationExtension would then be "set twice"). Only the
		// decoding and the X11 calls are offloaded, inside SetWindowIcon.
		SetWindowIcon();

		if (!string.IsNullOrEmpty(Windows.ApplicationModel.Package.Current.DisplayName))
		{
			_applicationView.Title = Windows.ApplicationModel.Package.Current.DisplayName;
		}

		if (!string.IsNullOrEmpty(Windows.ApplicationModel.Package.Current.Id.Name))
		{
			SetWMClass(Windows.ApplicationModel.Package.Current.Id.Name);
		}
	}

	private void SetWindowIcon()
	{
		if (Closed.IsCompleted)
		{
			return;
		}

		if (Windows.ApplicationModel.Package.Current.Logo is { } uri)
		{
			var basePath = uri.OriginalString.Replace('\\', Path.DirectorySeparatorChar);
			var iconPath = Path.Combine(Windows.ApplicationModel.Package.Current.InstalledPath, basePath);

			if (File.Exists(iconPath))
			{
				if (this.Log().IsEnabled(LogLevel.Information))
				{
					this.Log().Info($"Loading icon file [{iconPath}] from Package.appxmanifest file");
				}

				BeginSetIconFromFile(iconPath);
			}
			else if (Microsoft.UI.Xaml.Media.Imaging.BitmapImage.GetScaledPath(basePath) is { } scaledPath && File.Exists(scaledPath))
			{
				if (this.Log().IsEnabled(LogLevel.Information))
				{
					this.Log().Info($"Loading icon file [{scaledPath}] scaled logo from Package.appxmanifest file");
				}

				BeginSetIconFromFile(scaledPath);
			}
			else
			{
				if (this.Log().IsEnabled(LogLevel.Warning))
				{
					this.Log().Warn($"Unable to find icon file [{iconPath}] specified in the Package.appxmanifest file.");
				}
			}
		}

		void BeginSetIconFromFile(string path) => Task.Run(() =>
		{
			try
			{
				SetIconFromFile(path);
			}
			catch (Exception e)
			{
				if (this.Log().IsEnabled(LogLevel.Error))
				{
					this.Log().Error($"Failed to set the window icon from [{path}].", e);
				}
			}
		});

		unsafe void SetIconFromFile(string iconPath)
		{
			// Decode through the neutral image-decoder seam so a WebGPU + managed build stays libSkiaSharp-free.
			// Pixels come back BGRA premultiplied.
			using var fileStream = File.OpenRead(iconPath);
			if (!ImageEncoderDecoder.Current.TryDecode(fileStream, null, null, out var frames) || frames.Frames.Count == 0)
			{
				if (this.Log().IsEnabled(LogLevel.Error))
				{
					this.Log().Error($"Unable to decode icon file [{iconPath}] specified in the Package.appxmanifest file.");
				}
				return;
			}
			using var _framesDisposable = frames;

			var image = frames.Frames[0];
			var width = image.PixelWidth;
			var height = image.PixelHeight;
			var count = width * height;
			var bgra = new byte[count * 4];
			image.CopyPixels(bgra);

			var data = Marshal.AllocHGlobal((count + 2) * sizeof(IntPtr));
			using var _freeDisposable = new DisposableStruct<IntPtr>(Marshal.FreeHGlobal, data);

			var ptr = (IntPtr*)data.ToPointer();
			*(ptr++) = width;
			*(ptr++) = height;
			for (int i = 0; i < count; i++)
			{
				// Source is BGRA premultiplied; _NET_WM_ICON wants non-premultiplied ARGB (0xAARRGGBB).
				byte b = bgra[i * 4 + 0], g = bgra[i * 4 + 1], r = bgra[i * 4 + 2], a = bgra[i * 4 + 3];
				if (a is not 0 and not 255)
				{
					r = (byte)Math.Min(255, r * 255 / a);
					g = (byte)Math.Min(255, g * 255 / a);
					b = (byte)Math.Min(255, b * 255 / a);
				}
				*(ptr++) = a << 24 | r << 16 | g << 8 | b << 0;
			}

			var display = RootX11Window.Display;
			using var lockDisposable = X11Helper.XLock(display);

			var wmIconAtom = X11Helper.GetAtom(display, X11Helper._NET_WM_ICON);
			var cardinalAtom = X11Helper.GetAtom(display, X11Helper.XA_CARDINAL);
			_ = XLib.XChangeProperty(
				display,
				RootX11Window.Window,
				wmIconAtom,
				cardinalAtom,
				32,
				PropertyMode.Replace,
				data,
				count + 2);

			_ = XLib.XFlush(display);
			_ = XLib.XSync(display, false); // wait until the pixels are actually copied
		}
	}

	private void SetWMClass(string name)
	{
		var resName = Marshal.StringToHGlobalAnsi(name);
		var resClass = Marshal.StringToHGlobalAnsi(name);
		try
		{
			var classHint = new XClassHint
			{
				res_name = resName,
				res_class = resClass,
			};

			var display = RootX11Window.Display;
			using var lockDisposable = X11Helper.XLock(display);
			_ = XLib.XSetClassHint(display, RootX11Window.Window, ref classHint);
			_ = XLib.XFlush(display);
		}
		finally
		{
			Marshal.FreeHGlobal(resName);
			Marshal.FreeHGlobal(resClass);
		}
	}

	public static X11XamlRootHost? GetXamlRootHostFromX11Window(X11Window window)
	{
		lock (_x11WindowToXamlRootHostMutex)
		{
			return _x11WindowToXamlRootHost.TryGetValue(window, out var root) ? root : null;
		}
	}

	public static void CloseAllWindows()
	{
		foreach (var window in _x11WindowToXamlRootHost.Keys.ToList())
		{
			Close(window);
		}
	}

	/// <summary>
	/// Removes entries from <see cref="_windowToHost"/> whose Window is marked as a secondary ALC window.
	/// Called during ALC teardown from <see cref="Window.CloseAlcWindows"/>.
	/// </summary>
	internal static void RemoveSecondaryAlcWindowEntries()
	{
		var keysToRemove = new List<Window>();
		foreach (var kvp in _windowToHost)
		{
			if (kvp.Key.IsAlcWindow)
			{
				keysToRemove.Add(kvp.Key);
			}
		}

		foreach (var key in keysToRemove)
		{
			_windowToHost.TryRemove(key, out _);
		}
	}

	public static bool AllWindowsDone()
	{
		// This probably doesn't need a lock, since it doesn't modify anything and reading outdated values is fine,
		// but let's be cautious.
		lock (_x11WindowToXamlRootHostMutex)
		{
			return _firstWindowCreated && _x11WindowToXamlRootHost.Count == 0;
		}
	}

	public static void Close(X11Window x11window)
	{
		lock (_x11WindowToXamlRootHostMutex)
		{
			if (!_x11WindowToXamlRootHost.Remove(x11window, out var host))
			{
				if (typeof(X11XamlRootHost).Log().IsEnabled(LogLevel.Error))
				{
					typeof(X11XamlRootHost).Log().Error($"{nameof(Close)} could not find X11Window {x11window}");
				}
				return;
			}

			// The rendering thread needs to be stopped before we destroy the window,
			// otherwise we might end up in a situation where the render thread is
			// trying to render on a destroyed window.
			host._renderLoopRunning = false;
			host._renderRequested.Set(); // wake up the render loop so it can see that it needs to exit
			host._renderThread.Join();

			host._closed.SetResult();
		}
	}

	private void Initialize()
	{
		using var _mutexDisposable = Disposable.Create(() =>
		{
			// set _firstWindowCreated even if we crash. This prevents the Main thread from being
			// kept alive forever even if the main window creation crashed.
			lock (_x11WindowToXamlRootHostMutex)
			{
				_firstWindowCreated = true;
			}
		});

		IntPtr display = XLib.XOpenDisplay(IntPtr.Zero);

		using var lockDisposable = X11Helper.XLock(display);

		if (display == IntPtr.Zero)
		{
			if (this.Log().IsEnabled(LogLevel.Error))
			{
				this.Log().Error("XLIB ERROR: Cannot connect to X server");
			}
			throw new InvalidOperationException("XLIB ERROR: Cannot connect to X server");
		}

		// Without this, the server reports auto-repeat as a KeyRelease/KeyPress pair, so a held key looks
		// like a rapid sequence of presses and releases and CoreWindow.GetKeyState reports it as not held
		// in between. Detectable auto-repeat delivers repeated key presses instead, as every other
		// platform does.
		if ((X11Helper.XkbSetDetectableAutoRepeat(display, 1, out var detectableAutoRepeatSupported) == 0 || detectableAutoRepeatSupported == 0)
			&& this.Log().IsEnabled(LogLevel.Warning))
		{
			this.Log().Warn("XLIB: detectable auto-repeat is unavailable, a held key will be reported as repeatedly pressed and released.");
		}

		int screen = XLib.XDefaultScreen(display);

		var size = ApplicationView.PreferredLaunchViewSize;
		if (size == Size.Empty)
		{
			size = new Size(NativeWindowWrapperBase.InitialWidth, NativeWindowWrapperBase.InitialHeight);
		}

		// For the root window (that does nothing but act as an anchor for children,
		// we don't bother with OpenGL, since we don't render on this window anyway.
		IntPtr rootXWindow = XLib.XRootWindow(display, screen);
		_x11Window = CreateSoftwareRenderWindow(display, screen, size, rootXWindow);
		var topWindowDisplay = XLib.XOpenDisplay(IntPtr.Zero);
		// Detectable auto-repeat is set per connection, and key events are read from whichever
		// connection owns the window they target.
		_ = X11Helper.XkbSetDetectableAutoRepeat(topWindowDisplay, 1, out _);

		// Neutral pipeline: the host registers a per-kind window+context factory and lets the backend negotiate; only window+context creation is X11-specific.
		GraphicsRegistry.ContextFactory = kind => Task.FromResult(CreateWindowAndContext(kind, topWindowDisplay, display, screen, size));

		var init = GraphicsRegistry.Initialize();
		// The renderer is installed per-window on the CompositionTarget by the render driver each frame (each X11
		// window owns a distinct GPU context, so the backend factory is per-window, never a process-wide singleton).
		_drawingFactory = init.Renderer;
		_renderer = new X11SoftwareGraphicsRenderer(this, TopX11Window, init.Context, init.Renderer);
		// Report whether the negotiated context rasterizes on the CPU (effect brushes read this while recording).
		Microsoft.UI.Composition.Compositor.GetSharedCompositor().IsSoftwareRenderer =
			init.Context.Kind == global::Uno.UI.Composition.Drawing.GraphicsContextKind.Software;

		// Only XI2.2 has touch events, and that's pretty much the only reason we're using XI2,
		// so to make our assumptions simpler, we assume XI >= 2.2 or no XI at all.
		var usingXi2 = GetXI2Details(display).version >= XIVersion.XI2_2;
		if (usingXi2)
		{
			var mask = XI2Mask;
			if (GetXI2Details(display).version >= XIVersion.XI2_2)
			{
				mask |= XI2_2Mask;
			}
			SetXIEventMask(TopX11Window.Display, TopX11Window.Window, mask);
		}

		XLib.XSelectInput(RootX11Window.Display, RootX11Window.Window, RootEventsMask);
		// to update dpi when X resources change
		XLib.XSelectInput(RootX11Window.Display, rootXWindow, (IntPtr)EventMask.PropertyChangeMask);
		// We make sure not to select events that will be handled by a corresponding XI2 event
		XLib.XSelectInput(TopX11Window.Display, TopX11Window.Window, usingXi2 ? TopEventsMask & ~EventsHandledByXI2Mask : TopEventsMask);

		// Tell the WM to send a WM_DELETE_WINDOW message before closing
		IntPtr deleteWindow = X11Helper.GetAtom(display, X11Helper.WM_DELETE_WINDOW);
		_ = XLib.XSetWMProtocols(RootX11Window.Display, RootX11Window.Window, new[] { deleteWindow }, 1);

		lock (_x11WindowToXamlRootHostMutex)
		{
			_firstWindowCreated = true;
			_x11WindowToXamlRootHost[RootX11Window] = this;
		}

		_ = X11Helper.XClearWindow(RootX11Window.Display, RootX11Window.Window); // the root window is never drawn, just always blank

		InitializeAccessibility();
	}

	/// <summary>
	/// Creates the top render window appropriate to a negotiated context kind (a GLX-visual window for
	/// <see cref="GraphicsContextKind.OpenGL"/>, a plain window otherwise) and returns the context, or null to
	/// decline (cleaning up any window it created).
	/// </summary>
	private ISwapChain? CreateWindowAndContext(GraphicsContextKind kind, IntPtr topWindowDisplay, IntPtr display, int screen, Size size)
	{
		// Which kinds are enabled is decided by the host builder and applied in negotiation (GraphicsRegistry skips the
		// excluded kinds); this factory just creates whatever kind it is asked for, declining only on creation failure.
		switch (kind)
		{
			case GraphicsContextKind.OpenGL:
				try
				{
					var glxWindow = CreateGLXWindow(topWindowDisplay, screen, size, RootX11Window.Window);
					_ = XLib.XSync(display, false);
					if (glxWindow.glXInfo is null)
					{
						_ = XLib.XDestroyWindow(glxWindow.Display, glxWindow.Window);
						return null;
					}
					_x11TopWindow = glxWindow;
					return new X11OpenGLGraphicsContext(glxWindow);
				}
				catch (Exception e)
				{
					this.Log().Info($"GLX OpenGL context creation failed ({e.Message}); falling through.");
					DestroyTopWindow();
					return null;
				}

			case GraphicsContextKind.OpenGLES:
				try
				{
					_x11TopWindow = CreateSoftwareRenderWindow(topWindowDisplay, screen, size, RootX11Window.Window);
					_ = XLib.XSync(display, false);
					return new X11EGLGraphicsContext(TopX11Window);
				}
				catch (Exception e)
				{
					this.Log().Info($"EGL OpenGL ES context creation failed ({e.Message}); falling through.");
					DestroyTopWindow();
					return null;
				}

			case GraphicsContextKind.WebGpu:
				try
				{
					// No window transparency on Dawn: its Vulkan swapchain needs a visual without alpha.
					var depth = global::Uno.UI.Composition.WebGpu.WebGpuContext.NeedsOpaqueX11Window ? FallbackColorDepth : DefaultColorDepth;
					_x11TopWindow = CreateSoftwareRenderWindow(topWindowDisplay, screen, size, RootX11Window.Window, depth);
					_ = XLib.XSync(display, false);
					var scale = (float)(_wrapper.RasterizationScale <= 0 ? 1 : _wrapper.RasterizationScale);
					return global::Uno.UI.Composition.WebGpu.WebGpuContext.CreateX11(TopX11Window.Display, TopX11Window.Window, scale);
				}
				catch (Exception e)
				{
					this.Log().Warn($"WebGPU context creation failed ({e.Message}); falling through.");
					DestroyTopWindow();
					return null;
				}

			case GraphicsContextKind.Vulkan:
				try
				{
					_x11TopWindow = CreateSoftwareRenderWindow(topWindowDisplay, screen, size, RootX11Window.Window);
					_ = XLib.XSync(display, false);
					return new X11VulkanGraphicsContext(TopX11Window);
				}
				catch (Exception e)
				{
					this.Log().Info($"Vulkan context creation failed ({e.Message}); falling through.");
					DestroyTopWindow();
					return null;
				}

			case GraphicsContextKind.Software:
				_x11TopWindow = CreateSoftwareRenderWindow(topWindowDisplay, screen, size, RootX11Window.Window);
				return new X11SoftwareGraphicsContext(TopX11Window);

			default:
				return null;
		}
	}

	private void DestroyTopWindow()
	{
		if (_x11TopWindow is not null)
		{
			_ = XLib.XDestroyWindow(_x11TopWindow.Value.Display, _x11TopWindow.Value.Window);
			_x11TopWindow = null;
		}
	}

	// https://github.com/gamedevtech/X11OpenGLWindow/blob/4a3d55bb7aafd135670947f71bd2a3ee691d3fb3/README.md
	// https://learnopengl.com/Advanced-OpenGL/Framebuffers
	private unsafe static X11Window CreateGLXWindow(IntPtr display, int screen, Size size, IntPtr parent)
	{
		if (!GlxInterface.glXQueryExtension(display, out _, out _))
		{
			throw new InvalidOperationException($"{nameof(GlxInterface.glXQueryExtension)} returned false");
		}

		IntPtr bestFbc = IntPtr.Zero;
		XVisualInfo* visual = null;
		var ptr = GlxInterface.glXChooseFBConfig(display, screen, _glxAttribs, out var count);
		if (ptr == null || *ptr == IntPtr.Zero)
		{
			throw new InvalidOperationException($"{nameof(GlxInterface.glXChooseFBConfig)} failed to retrieve GLX frambuffer configurations.");
		}
		for (var c = 0; c < count; c++)
		{
			XVisualInfo* visual_ = GlxInterface.glXGetVisualFromFBConfig(display, ptr[c]);
			if (visual_->depth == 32) // 24bit color + 8bit stencil as requested above
			{
				bestFbc = ptr[c];
				visual = visual_;
				break;
			}
		}

		if (visual == null)
		{
			throw new InvalidOperationException("Could not create correct visual window.\n");
		}

		// The server can reject the context (e.g. BadValue on X_GLXCreateNewContext) after the driver already returned
		// a handle; the error only arrives on the next round trip, and our error handler doesn't exit the process.
		var errorsBefore = X11ApplicationHost.X11ErrorCount;
		IntPtr context = GlxInterface.glXCreateNewContext(display, bestFbc, GlxConsts.GLX_RGBA_TYPE, IntPtr.Zero, /* True */ 1);
		if (context == IntPtr.Zero)
		{
			throw new InvalidOperationException($"{nameof(GlxInterface.glXCreateNewContext)} failed and returned a null context.\n");
		}
		_ = XLib.XSync(display, false);
		if (X11ApplicationHost.X11ErrorCount != errorsBefore)
		{
			GlxInterface.glXDestroyContext(display, context);
			throw new InvalidOperationException($"{nameof(GlxInterface.glXCreateNewContext)} was rejected by the X server.");
		}

		XSetWindowAttributes attribs = default;
		// Setting the colormap here is necessary, otherwise we get a GLX error on some environments. cf. https://github.com/unoplatform/uno/issues/21285
		attribs.colormap = XLib.XCreateColormap(display, parent, visual->visual, /* AllocNone */ 0);
		var window = XLib.XCreateWindow(
			display,
			parent,
			0,
			0,
			(int)size.Width,
			(int)size.Height,
			0,
			(int)visual->depth,
			/* InputOutput */ 1,
			visual->visual,
			(UIntPtr)XCreateWindowFlags.CWColormap,
			ref attribs);

		// A context that can't be made current would only fail on every frame, so decline it here and let the
		// negotiation fall back to the next backend.
		var madeCurrent = GlxInterface.glXMakeCurrent(display, window, context);
		_ = GlxInterface.glXMakeCurrent(display, X11Helper.None, IntPtr.Zero);
		_ = XLib.XSync(display, false);
		if (!madeCurrent || X11ApplicationHost.X11ErrorCount != errorsBefore)
		{
			GlxInterface.glXDestroyContext(display, context);
			_ = XLib.XDestroyWindow(display, window);
			throw new InvalidOperationException($"{nameof(GlxInterface.glXMakeCurrent)} failed on the new GLX context.");
		}

		_ = GlxInterface.glXGetFBConfigAttrib(display, bestFbc, GlxConsts.GLX_STENCIL_SIZE, out var stencil);
		_ = GlxInterface.glXGetFBConfigAttrib(display, bestFbc, GlxConsts.GLX_SAMPLES, out var samples);
		return new X11Window(display, window, (stencil, samples, context));
	}

	private static X11Window CreateSoftwareRenderWindow(IntPtr display, int screen, Size size, IntPtr parent, int preferredDepth = DefaultColorDepth)
	{
		var matchVisualInfoResult = XLib.XMatchVisualInfo(display, screen, preferredDepth, 4, out var info);
		var success = matchVisualInfoResult != 0;
		if (!success)
		{
			matchVisualInfoResult = XLib.XMatchVisualInfo(display, screen, FallbackColorDepth, 4, out info);

			success = matchVisualInfoResult != 0;
			if (!success)
			{
				if (typeof(X11XamlRootHost).Log().IsEnabled(LogLevel.Error))
				{
					typeof(X11XamlRootHost).Log().Error("XLIB ERROR: Cannot match visual info");
				}
				throw new InvalidOperationException("XLIB ERROR: Cannot match visual info");
			}
		}

		var visual = info.visual;
		var depth = info.depth;

		var xSetWindowAttributes = new XSetWindowAttributes()
		{
			// Settings to true when WindowStyle is None
			//override_redirect = true,
			colormap = XLib.XCreateColormap(display, parent, visual, /* AllocNone */ 0),
			border_pixel = 0,
		};
		var valueMask =
				0
				| SetWindowValuemask.BorderPixel
				| SetWindowValuemask.ColorMap
			//| SetWindowValuemask.OverrideRedirect
			;
		var window = XLib.XCreateWindow(display, parent, 0, 0, (int)size.Width,
			(int)size.Height, 0, (int)depth, /* InputOutput */ 1, visual,
			(UIntPtr)(valueMask), ref xSetWindowAttributes);
		_ = XLib.XSync(display, false);
		return new X11Window(display, window);
	}

	UIElement? IXamlRootHost.RootElement => _window.RootElement;

	SkiaAccessibilityBase? IAccessibilityOwner.Accessibility => _accessibility;

	internal void InitializeAccessibility()
	{
		if (_accessibility is not null)
		{
			return;
		}

		_accessibility = new X11Accessibility(this, _window);
		_accessibility.Initialize();
	}

	internal void DisposeAccessibility()
	{
		if (_accessibility is not { } accessibility)
		{
			return;
		}

		_accessibility = null;
		accessibility.Dispose();
		AccessibilityRouter.NotifyDisposed(this);
	}

	Windows.UI.Color? IXamlRootHost.BackgroundColor
	{
		get
		{
			switch (_window.Background)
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

	private void RaiseConfigureCallback()
	{
		if (Interlocked.Exchange(ref _configureScheduled, 1) == 0)
		{
			var now = _stopwatch.ElapsedMilliseconds;
			var frameIntervalMs = 1000.0 / X11ApplicationHost.RenderFrameRate;
			var (runImmediately, timerInterval) = X11ConfigureThrottle.GetScheduleDecision(
				frameIntervalMs,
				now,
				Interlocked.Read(ref _lastConfigureTime));
			if (runImmediately)
			{
				QueueAction(this, () =>
				{
					Interlocked.Exchange(ref _lastConfigureTime, _stopwatch.ElapsedMilliseconds);
					_configureScheduled = 0;
					_configureCallback();
				});
			}
			else
			{
				_configureTimer.Interval = timerInterval;
				_configureTimer.Start();
			}
		}
	}

	public unsafe void AttachSubWindow(IntPtr window)
	{
		using var lockDisposable = X11Helper.XLock(RootX11Window.Display);
		// Setting override-redirect is necessary or else the WM will keep detaching the subwindow.
		// Note that XSetWindowAttributes is a different struct from XWindowAttributes, and only
		// the former is valid here.
		var attributes = new XSetWindowAttributes { override_redirect = /* True */ 1 };
		_ = X11Helper.XChangeWindowAttributes(RootX11Window.Display, window, (IntPtr)SetWindowValuemask.OverrideRedirect, &attributes);

		_ = X11Helper.XReparentWindow(RootX11Window.Display, window, RootX11Window.Window, 0, 0);
		_ = XLib.XFlush(RootX11Window.Display);
		XLib.XSync(RootX11Window.Display, false); // XSync is necessary after XReparent for unknown reasons

		// Best-effort diagnostic only: a WM that already manages `window` as a toplevel can also
		// steal it back asynchronously after this check (observed with Weston's XWM on WSLg).
		if (XLib.XQueryTree(RootX11Window.Display, window, out _, out var parent, out var children, out _) != 0)
		{
			_ = XLib.XFree(children);
			if (parent != RootX11Window.Window && this.Log().IsEnabled(LogLevel.Warning))
			{
				this.Log().Warn($"Failed to reparent window 0x{window.ToString("X", CultureInfo.InvariantCulture)} into the application window; it is parented by 0x{parent.ToString("X", CultureInfo.InvariantCulture)} instead, likely a window manager managing it as a toplevel. The native element will likely not be visible.");
			}
		}
	}

	private void SynchronizedShutDown(X11Window x11Window)
	{
		// This is extremely extremely delicate. You want to prevent any

		if (x11Window == TopX11Window)
		{
			var waitForIdle = () =>
			{
				using var lockDiposable = X11Helper.XLock(TopX11Window.Display);
				_ = XLib.XFlush(TopX11Window.Display);
				_ = XLib.XSync(TopX11Window.Display, false);
				_synchronizedShutDownTopWindowIdleCounter++;
			};
			for (int i = 0; i < 10; i++)
			{
				QueueAction(this, waitForIdle);
			}
		}
		else // RootX11Window
		{
			Debug.Assert(x11Window == RootX11Window);

			SpinWait.SpinUntil(() => _synchronizedShutDownTopWindowIdleCounter == 10);
			if (x11Window == RootX11Window)
			{
				// Be very cautious about making any changes here.
				using var rootLockDiposable = X11Helper.XLock(RootX11Window.Display);
				using var topLockDiposable = X11Helper.XLock(TopX11Window.Display);
				_ = XLib.XFlush(TopX11Window.Display);
				_ = XLib.XFlush(RootX11Window.Display);
				_ = XLib.XDestroyWindow(TopX11Window.Display, TopX11Window.Window);
				_ = XLib.XDestroyWindow(RootX11Window.Display, RootX11Window.Window);
				_ = XLib.XFlush(RootX11Window.Display);
			}
		}
	}
}
