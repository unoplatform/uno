using System;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Runtime.InteropServices.Marshalling;
using System.Threading;
using System.Threading.Tasks;
using Windows.Media.Playback;
using Windows.UI.ViewManagement;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Uno.ApplicationModel.DataTransfer;
using Uno.Extensions.Storage.Pickers;
using Uno.Extensions.System;
using Uno.Foundation.Extensibility;
using Uno.Foundation.Logging;
using Uno.Helpers;
using Uno.Helpers.Theming;
using Uno.UI.Hosting;
using Uno.UI.Runtime;
using Uno.UI.Runtime.Extensions.System;
using Uno.UI.Runtime.Linux;
using Uno.UI.Xaml.Controls;
using Windows.Storage.Pickers;
using Windows.UI.Core;
using Uno.Media.Playback;

namespace Uno.UI.Runtime.X11;

public partial class X11ApplicationHost : UnoPlatformHost, IApplicationHost, IDisposable
{
	[ThreadStatic] private static bool _isDispatcherThread;
	private readonly EventLoop? _eventLoop;

	private static readonly X11CoreApplicationExtension _coreApplicationExtension = new();

	// Kick off D-Bus IME detection as early as possible (this initializer runs before
	// the static ctor body) so it can overlap with the rest of startup. InitializeAsync
	// blocks on the task's result.
	private static readonly Task<IX11InputMethod?> _imeDetectionTask = X11InputMethodDetector.DetectAsync();

	// Must be a static field to prevent GC collection while the native callback is active.
	private static readonly XErrorHandler s_x11ErrorHandler = OnX11Error;

	private static int s_x11ErrorCount;

	/// <summary>
	/// The number of X protocol errors reported so far. Compare it across an XSync to tell whether a request was rejected.
	/// </summary>
	internal static int X11ErrorCount => Volatile.Read(ref s_x11ErrorCount);

	private static int OnX11Error(IntPtr display, ref XErrorEvent error_event)
	{
		Interlocked.Increment(ref s_x11ErrorCount);

		if (typeof(X11ApplicationHost).Log().IsEnabled(LogLevel.Warning))
		{
			typeof(X11ApplicationHost).Log().LogWarning(
				$"X11 protocol error — " +
				$"ErrorCode: {error_event.error_code}, " +
				$"RequestCode: {error_event.request_code}, " +
				$"MinorCode: {error_event.minor_code}, " +
				$"ResourceId: 0x{error_event.resourceid:X}, " +
				$"Serial: {error_event.serial}");
		}

		return 0;
	}

	private readonly Func<Application> _appBuilder;

	static X11ApplicationHost()
	{
		// This seems to be necessary to run on WSL, but not necessary on the X.org implementation.
		// We therefore wrap every x11 call with XLockDisplay and XUnlockDisplay
		_ = X11Helper.XInitThreads();

		// Install a custom error handler so X11 protocol errors (e.g. BadWindow from a secondary
		// app loaded via ALC) are logged and ignored instead of calling exit().
		XLib.XSetErrorHandler(s_x11ErrorHandler);

		// keyboard input fails without this, not sure why this works but Avalonia and xev make similar calls, cf. https://stackoverflow.com/a/18288346
		// Use "" to enable the system's default input method (from XMODIFIERS env var)
		setlocale(/* LC_ALL */ 6, "");
		if (XLib.XSetLocaleModifiers("") == IntPtr.Zero)
		{
			setlocale(/* LC_ALL */ 6, "en_US.UTF-8");
			if (XLib.XSetLocaleModifiers("") == IntPtr.Zero)
			{
				setlocale(/* LC_ALL */ 6, "C.UTF-8");
				XLib.XSetLocaleModifiers("");
			}
		}

		// Register ALC window cleanup callback so CloseAlcWindows() can
		// remove entries from X11XamlRootHost._windowToHost.
		Window.AlcWindowCleanupCallback = X11XamlRootHost.RemoveSecondaryAlcWindowEntries;

		ApiExtensibility.Register(typeof(Uno.ApplicationModel.Core.ICoreApplicationExtension), _ => _coreApplicationExtension);
		ApiExtensibility.Register(typeof(Windows.UI.ViewManagement.IApplicationViewExtension), o => new X11ApplicationViewExtension(o));
		ApiExtensibility.Register(typeof(Windows.Graphics.Display.IDisplayInformationExtension), o => new X11DisplayInformationExtension(o));

		ApiExtensibility.Register<IXamlRootHost>(typeof(IUnoCorePointerInputSource), o => new X11PointerInputSource(o));
		ApiExtensibility.Register<IXamlRootHost>(typeof(IUnoKeyboardInputSource), o => new X11KeyboardInputSource(o));

		ApiExtensibility.Register(typeof(INativeWindowFactoryExtension), _ => new X11NativeWindowFactoryExtension());

		ApiExtensibility.Register(typeof(ILauncherExtension), o => new LinuxLauncherExtension(o));

		ApiExtensibility.Register(typeof(IClipboardExtension), _ => X11ClipboardExtension.Instance);

		ApiExtensibility.Register(typeof(Uno.UI.Xaml.Controls.Extensions.IImeTextBoxExtension), _ => X11ImeTextBoxExtension.Instance);
		ApiExtensibility.Register(typeof(Uno.UI.Xaml.Controls.Extensions.ITextBoxNotificationsProviderSingleton), _ => X11TextBoxNotificationsProviderSingleton.Instance);

		ApiExtensibility.Register<FileOpenPicker>(typeof(IFileOpenPickerExtension), o => new LinuxFilePickerExtension(o, X11PortalParentWindowProvider.Instance));
		ApiExtensibility.Register<FolderPicker>(typeof(IFolderPickerExtension), o => new LinuxFilePickerExtension(o, X11PortalParentWindowProvider.Instance));
		ApiExtensibility.Register<FileSavePicker>(typeof(IFileSavePickerExtension), o => new LinuxFileSaverExtension(o, X11PortalParentWindowProvider.Instance));

		ApiExtensibility.Register<ContentPresenter>(typeof(ContentPresenter.INativeElementHostingExtension), o => new X11NativeElementHostingExtension(o));

		ApiExtensibility.Register<DragDropManager>(typeof(Windows.ApplicationModel.DataTransfer.DragDrop.Core.IDragDropExtension), o => new X11DragDropExtension(o));

		ApiExtensibility.Register<XamlRoot>(typeof(Uno.Graphics.INativeOpenGLWrapper), xamlRoot => new X11NativeOpenGLWrapper(xamlRoot));

		ApiExtensibility.Register(typeof(ISystemThemeHelperExtension), _ => LinuxSystemThemeHelper.Instance);
		ApiExtensibility.Register(typeof(IAccentColorExtension), _ => LinuxAccentColorExtension.Instance);
		ApiExtensibility.Register(typeof(ITextScaleFactorExtension), _ => LinuxTextScaleFactorExtension.Instance);

		if (Type.GetType("Uno.UI.MediaPlayer.X11.X11MediaPlayerPresenterExtension, Uno.UI.MediaPlayer.X11") is { } mediaPresenterExtensionType
			&& Type.GetType("Uno.UI.MediaPlayer.X11.SharedMediaPlayerExtension, Uno.UI.MediaPlayer.X11") is { } mediaExtensionType)
		{
			var libvlcHandle = LibDl.dlopen("libvlc.so", lazy: true);
			if (libvlcHandle != IntPtr.Zero)
			{
				LibDl.dlclose(libvlcHandle);
				ApiExtensibility.Register<MediaPlayerPresenter>(typeof(IMediaPlayerPresenterExtension), presenter => Activator.CreateInstance(mediaPresenterExtensionType, presenter)!);
				ApiExtensibility.Register<MediaPlayer>(typeof(IMediaPlayerExtension), player => Activator.CreateInstance(mediaExtensionType, player)!);
			}
			else
			{
				if (mediaPresenterExtensionType.Log().IsEnabled(LogLevel.Error))
				{
					mediaPresenterExtensionType.Log().Error("libvlc.so was not found. Therefore, MediaPlayerElement will not be available. Visit https://platform.uno/docs/articles/controls/MediaPlayerElement.html to learn more about the needed dependencies.");
				}
			}
		}

		AccessibilityRouter.EnsureInitialized();

		CompositionTarget.FrameRenderingOptions = (true, true);
	}

	public X11ApplicationHost(Func<Application> appBuilder, int renderFrameRate = 60) : this(appBuilder, renderFrameRate, false)
	{
	}

	public X11ApplicationHost(Func<Application> appBuilder, int renderFrameRate = 60, bool preloadVlc = false)
		: this(appBuilder, renderFrameRate, preloadVlc, useSystemHarfBuzz: false)
	{
	}

	public X11ApplicationHost(Func<Application> appBuilder, int renderFrameRate = 60, bool preloadVlc = false, bool useSystemHarfBuzz = false)
	{
		LinuxHarfBuzz.Isolate(useSystemHarfBuzz);

		if (preloadVlc && Type.GetType("Uno.UI.MediaPlayer.X11.SharedMediaPlayerExtension, Uno.UI.MediaPlayer.X11") is { } mediaExtensionType)
		{
			mediaExtensionType.GetMethod("PreloadVlc", BindingFlags.Static | BindingFlags.Public)?.Invoke(null, null);
		}

		_appBuilder = appBuilder;

		if (RenderFrameRate != default && renderFrameRate != RenderFrameRate)
		{
			throw new InvalidOperationException($"X11's render frame rate should only be set once.");
		}
		RenderFrameRate = renderFrameRate;

		if (CoreDispatcher.DispatchOverride is null)
		{
			// First host initialization — create the event loop and set up dispatch.
			_eventLoop = new EventLoop();
			_eventLoop.Schedule(() => { Thread.CurrentThread.Name = "Uno Event Loop"; });

			_eventLoop.Schedule(() =>
			{
				_isDispatcherThread = true;
			});
			CoreDispatcher.DispatchOverride = (a, p) => _eventLoop.Schedule(a);
			CoreDispatcher.HasThreadAccessOverride = () => _isDispatcherThread;
		}
		else
		{
			// A dispatcher is already running (secondary ALC app reusing the host's UI thread).
			// Schedule work on the existing dispatcher instead of creating a new event loop.
			CoreDispatcher.DispatchOverride(
				() => _isDispatcherThread = true,
				Uno.UI.Dispatching.NativeDispatcherPriority.Normal);
		}
	}

	internal static int RenderFrameRate { get; private set; }

	[LibraryImport("libc", StringMarshallingCustomType = typeof(AnsiStringMarshaller))]
	private static partial void setlocale(int type, string s);

	protected override Task RunLoop()
	{
		Thread.CurrentThread.Name = "Main Thread (keep-alive)";

		if (_eventLoop is not null)
		{
			_eventLoop.Schedule(StartApp);
		}
		else
		{
			// Secondary ALC app — schedule on the existing host dispatcher.
			CoreDispatcher.DispatchOverride(StartApp, Uno.UI.Dispatching.NativeDispatcherPriority.Normal);
		}

		while (!ShouldExit())
		{
			Thread.Sleep(100);
		}

		// The UI thread may still run what closed the last window, such as the CoreApplication.Exiting handlers
		// Application.Exit() raises afterwards; the process ends with this thread, so it waits as long as they run.
		if (_eventLoop is not null)
		{
			var uiThreadDone = new TaskCompletionSource();
			_eventLoop.Schedule(() => uiThreadDone.TrySetResult());
			if (!uiThreadDone.Task.Wait(TimeSpan.FromSeconds(5)))
			{
				if (this.Log().IsEnabled(LogLevel.Warning))
				{
					this.Log().Warn("The app exits once the UI thread finishes its current work, such as CoreApplication.Exiting handlers.");
				}

				uiThreadDone.Task.Wait();
			}
		}

		if (this.Log().IsEnabled(LogLevel.Debug))
		{
			this.Log().Debug($"{nameof(X11ApplicationHost)} is exiting");
		}

		return Task.CompletedTask;
	}

	private bool ShouldExit()
	{
		if (_coreApplicationExtension.ExitRequested)
		{
			return true;
		}

		return Application.Current?.DispatcherShutdownMode == DispatcherShutdownMode.OnLastWindowClose
			&& X11XamlRootHost.AllWindowsDone();
	}

	private void StartApp()
	{
		Application CreateApp(ApplicationInitializationCallbackParams _)
		{
			var app = _appBuilder();
			app.Host = this;

			return app;
		}

		Application.Start(CreateApp);
	}

	protected override void Initialize()
	{
		// Block until D-Bus IME detection completes, then publish the result. We return
		// Task.CompletedTask so UnoPlatformHost.Run can finish RunCore synchronously —
		// RunAsync triggers Win32 OleInitialize / STA breakage so we can't rely on real
		// awaits here.
		X11InputMethodDetector.DetectedInputMethod = _imeDetectionTask.Result;
	}

	public void Dispose()
	{
	}
}
