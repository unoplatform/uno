using System;
using System.Reflection;
using System.Runtime.ExceptionServices;
using System.Threading;
using System.Threading.Tasks;
using Uno.Web.WebView2.Core;
using Windows.ApplicationModel.DataTransfer.DragDrop.Core;
using Windows.Graphics.Display;
using Windows.Media.Playback;
using Windows.Networking.Connectivity;
using Windows.Storage.Pickers;
using Windows.System.Profile.Internal;
using Windows.UI.Core;
using Windows.UI.ViewManagement;
using Windows.Win32;
using Windows.Win32.Foundation;
using Windows.Win32.Graphics.GdiPlus;
using Windows.Win32.UI.HiDpi;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.Web.WebView2.Core;
using Uno.ApplicationModel.DataTransfer;
using Uno.Extensions.Storage.Pickers;
using Uno.Extensions.System;
using Uno.Foundation.Extensibility;
using Uno.Foundation.Logging;
using Uno.Helpers.Theming;
using Uno.Media.Playback;
using Uno.UI.Dispatching;
using Uno.UI.Hosting;
using Uno.UI.Runtime.Extensions.System;
using Uno.UI.Xaml.Controls;
using Uno.UI.Xaml.Controls.Extensions;
using Microsoft.UI.Xaml.Media;
using Uno.Graphics;
using Uno.UI.UI.Input.Internal;

namespace Uno.UI.Runtime.Win32;

public class Win32Host : UnoPlatformHost, IApplicationHost
{
	private UIntPtr _gdiPlusToken;
	private readonly Func<Application> _appBuilder;
	[ThreadStatic] private static bool _isDispatcherThread;
	private static volatile bool _allWindowsClosed;
	private static int _openWindows;

	/// <summary>
	/// There's only one running instance of the event loop, even in the 
	/// context of running inside an ALC.
	/// </summary>
	/// <remarks>This field does not need to be synchronized because it's only called from a single builder, and only once per process.</remarks>
	private static bool _isRunning;
	static Win32Host()
	{
		var hResult = PInvoke.OleInitialize();
		if (hResult.Failed)
		{
			typeof(Win32Host).LogError()?.Error($"{nameof(PInvoke.OleInitialize)} failed: {Win32Helper.GetErrorMessage(hResult)}");
		}

		ApiExtensibility.Register(typeof(Uno.ApplicationModel.Core.ICoreApplicationExtension), _ => new Win32CoreApplicationExtension());
		ApiExtensibility.Register(typeof(INativeWindowFactoryExtension), _ => new Win32NativeWindowFactoryExtension());
		ApiExtensibility.Register<IXamlRootHost>(typeof(IUnoKeyboardInputSource),
			host => host as Win32WindowWrapper ?? throw new ArgumentException($"{nameof(host)} must be a {nameof(Win32WindowWrapper)} instance"));
		ApiExtensibility.Register<IXamlRootHost>(typeof(IUnoCorePointerInputSource),
			host => host as Win32WindowWrapper ?? throw new ArgumentException($"{nameof(host)} must be a {nameof(Win32WindowWrapper)} instance"));
		ApiExtensibility.Register<AppWindow>(typeof(INativeInputNonClientPointerSource), appWindow => (Win32WindowWrapper)appWindow.NativeAppWindow);

		ApiExtensibility.Register<ApplicationView>(typeof(IApplicationViewExtension), o => new Win32ApplicationViewExtension(o));
		ApiExtensibility.Register(typeof(ISystemThemeHelperExtension), _ => Win32SystemThemeHelperExtension.Instance);
		ApiExtensibility.Register(typeof(ITextScaleFactorExtension), _ => Win32TextScaleFactorExtension.Instance);
		ApiExtensibility.Register(typeof(IAccentColorExtension), _ => Win32AccentColorExtension.Instance);

		ApiExtensibility.Register<DisplayInformation>(typeof(IDisplayInformationExtension), displayInformation =>
		{
			var appWindow = AppWindow.GetFromWindowId(displayInformation.WindowId);
			var window = Window.GetFromAppWindow(appWindow);
			var rootElement = window.RootElement ?? throw new NullReferenceException($"The window's {nameof(window.RootElement)} is not initialized.");
			var xamlRoot = rootElement.XamlRoot ?? throw new NullReferenceException($"The window's {nameof(window.RootElement)} doesn't have a {nameof(XamlRoot)}.");
			var wrapper = XamlRootMap.GetHostForRoot(xamlRoot) as Win32WindowWrapper ?? throw new NullReferenceException($"The {nameof(XamlRoot)} is not associated with a {nameof(Win32WindowWrapper)} instance.");
			wrapper.SetDisplayInformation(displayInformation);
			return wrapper;
		});

		ApiExtensibility.Register<ConnectionProfile>(typeof(IConnectionProfileExtension), _ => Win32ConnectionProfileExtension.Instance);
		ApiExtensibility.Register(typeof(IAnalyticsInfoExtension), _ => Win32AnalyticsInfoExtension.Instance);
		ApiExtensibility.Register(typeof(IClipboardExtension), _ => Win32ClipboardExtension.Instance);
		ApiExtensibility.Register<FileOpenPicker>(typeof(IFileOpenPickerExtension), o => new Win32FileFolderPickerExtension(o));
		ApiExtensibility.Register<FolderPicker>(typeof(IFolderPickerExtension), o => new Win32FileFolderPickerExtension(o));
		ApiExtensibility.Register<FileSavePicker>(typeof(IFileSavePickerExtension), o => new Win32FileSaverExtension(o));
		ApiExtensibility.Register(typeof(ILauncherExtension), o => new WindowsLauncherExtension(o));
		ApiExtensibility.Register<DragDropManager>(typeof(IDragDropExtension), manager => new Win32DragDropExtension(manager));
		ApiExtensibility.Register<ContentPresenter>(typeof(ContentPresenter.INativeElementHostingExtension), o => new Win32NativeElementHostingExtension(o));
		ApiExtensibility.Register<CoreWebView2>(typeof(INativeWebViewProvider), o => new Win32NativeWebViewProvider(o));
#if NET10_0_OR_GREATER
		// The statics are backed by WebView2Loader.dll through the WebView2Aot package, which is only referenced
		// from net10.0. On net9.0 the WebView runs on the Microsoft.Web.WebView2 backend instead, and these stay
		// NotImplemented.
		ApiExtensibility.Register(typeof(ICoreWebView2EnvironmentStaticsExtension), _ => Win32CoreWebView2EnvironmentStaticsExtension.Instance);
#endif
		// We used to do this ApiExtensibility with ApiExtensionAttribute and a condition that makes it only run
		// on Windows, but this causes problem on Wpf because we're registering Win32's MPE implementation even on WPF.
		// This way, the Win32 MPE implementation is only registered when we're using
		// Win32 host and we know for sure we're running the Win32 target.
		if (Type.GetType("Uno.UI.MediaPlayer.Win32.Win32MediaPlayerPresenterExtension, Uno.UI.MediaPlayer.Win32") is { } mediaPresenterExtensionType)
		{
			ApiExtensibility.Register<MediaPlayerPresenter>(typeof(IMediaPlayerPresenterExtension), presenter => Activator.CreateInstance(mediaPresenterExtensionType, presenter)!);
		}

		if (Type.GetType("Uno.UI.MediaPlayer.Win32.SharedMediaPlayerExtension, Uno.UI.MediaPlayer.Win32") is { } mediaExtensionType)
		{
			ApiExtensibility.Register<MediaPlayer>(typeof(IMediaPlayerExtension), player => Activator.CreateInstance(mediaExtensionType, player)!);
		}
		ApiExtensibility.Register(typeof(ITextBoxNotificationsProviderSingleton), _ => Win32TextBoxNotificationsProviderSingleton.Instance);
		ApiExtensibility.Register(typeof(IImeTextBoxExtension), _ => Win32ImeTextBoxExtension.Instance);
		ApiExtensibility.Register<XamlRoot>(typeof(INativeOpenGLWrapper), xamlRoot => new Win32NativeOpenGLWrapper(xamlRoot));

		AccessibilityRouter.EnsureInitialized();
		// A Win32 bridge is enabled as soon as its window exists.
		AccessibilityRouter.EnsureTreeNotifications();
	}

	public Win32Host(Func<Application> appBuilder) : this(appBuilder, false)
	{
	}

	public Win32Host(Func<Application> appBuilder, bool preloadVlc)
	{
		if (preloadVlc && Type.GetType("Uno.UI.MediaPlayer.Win32.SharedMediaPlayerExtension, Uno.UI.MediaPlayer.Win32") is { } mediaExtensionType)
		{
			mediaExtensionType.GetMethod("PreloadVlc", BindingFlags.Static | BindingFlags.Public)?.Invoke(null, null);
		}

		_appBuilder = appBuilder;
		Win32EventLoop.Schedule(() =>
		{
			_isDispatcherThread = true;
			var hResult = PInvoke.OleInitialize();
			if (hResult.Failed)
			{
				typeof(Win32Host).LogError()?.Error($"{nameof(PInvoke.OleInitialize)} failed: {Win32Helper.GetErrorMessage(hResult)}");
			}

			GdiplusStartupOutput o = default;
			var status = PInvoke.GdiplusStartup(ref _gdiPlusToken, new GdiplusStartupInput { GdiplusVersion = 1 }, ref o);
			if (status != Status.Ok)
			{
				typeof(Win32Host).LogError()?.Error($"{nameof(PInvoke.GdiplusStartup)} failed: {status}");
			}
		}, NativeDispatcherPriority.Normal);
	}

	/// <summary>
	/// Gets or sets the current Skia Render surface type.
	/// </summary>
	/// <remarks>
	/// This property has no effect. Use
	/// <c>UseWin32(builder =&gt; builder.ForceRenderingBackend(...))</c> to select the renderer.
	/// </remarks>
	[Obsolete("RenderSurfaceType has no effect. Use UseWin32 with ForceRenderingBackend to select the renderer.")]
	public RenderSurfaceType? RenderSurfaceType { get; set; }

	protected override void Initialize()
	{
		if (CoreDispatcher.DispatchOverride is null)
		{
			CoreDispatcher.DispatchOverride = Win32EventLoop.Schedule;
			CoreDispatcher.HasThreadAccessOverride = () => _isDispatcherThread;
		}
	}

	protected override Task RunLoop()
	{
		var ownsLoop = !_isRunning;
		ExceptionDispatchInfo? startupFailure = null;

		Win32EventLoop.Schedule(() =>
		{
			try
			{
				Application.Start(_ =>
				{
					var app = _appBuilder();
					app.Host = this;

					return app;
				});
			}
			catch (Exception e) when (ownsLoop)
			{
				// The event loop only logs what a dispatched action throws, and with no window it would never exit.
				startupFailure = ExceptionDispatchInfo.Capture(e);
			}
		}, NativeDispatcherPriority.Normal);

		if (ownsLoop)
		{
			_isRunning = true;

			// This will keep running until the event loop has no queued actions left and all the windows are closed
			while (true)
			{
				Win32EventLoop.RunOnce();

				// Rethrown from Run so the startup failure reaches Main and terminates the process.
				startupFailure?.Throw();

				if (_allWindowsClosed && !Win32EventLoop.HasMessages())
				{
					return Task.CompletedTask;
				}
			}
		}

		return Task.CompletedTask;
	}

	internal static void RegisterWindow(HWND hwnd)
	{
		Interlocked.Increment(ref _openWindows);
	}

	internal static void UnregisterWindow(HWND hwnd)
	{
		if (Interlocked.Decrement(ref _openWindows) is 0)
		{
			if (Application.Current?.DispatcherShutdownMode != DispatcherShutdownMode.OnExplicitShutdown)
			{
				_allWindowsClosed = true;
			}
		}
	}

	/// <summary>
	/// Forces the run loop to exit regardless of <see cref="DispatcherShutdownMode"/>.
	/// Called by <see cref="Win32CoreApplicationExtension.Exit"/> when the application
	/// is being shut down explicitly.
	/// </summary>
	internal static void ForceAllWindowsClosed() => _allWindowsClosed = true;
}
