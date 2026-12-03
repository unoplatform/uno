#nullable enable

using System;
using System.Runtime.ExceptionServices;
using System.Threading.Tasks;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Windows.Graphics.Display;
using Windows.System.Profile.Internal;
using Windows.UI.Core;
using Windows.UI.ViewManagement;
using Uno.ApplicationModel.DataTransfer;
using Uno.Extensions.System;
using Uno.Foundation.Extensibility;
using Uno.Foundation.Logging;
using Uno.Helpers.Theming;
using Uno.UI.Dispatching;
using Uno.UI.Hosting;
using Uno.UI.Runtime.Uwp.Extensions;
using Uno.UI.Runtime.Uwp.UI;
using Uno.UI.Xaml.Controls;

namespace Uno.UI.Runtime.Uwp.Hosting;

public class UwpHost : UnoPlatformHost, IApplicationHost
{
	private readonly Func<Application> _appBuilder;
	private readonly UwpHostBuilder _builder;
	private readonly IUwpCoreWindowAdapter _adapter;
	private readonly UwpEventLoop _eventLoop;

	internal UwpHost(Func<Application> appBuilder, UwpHostBuilder builder)
	{
		_appBuilder = appBuilder;
		_builder = builder;
		_adapter = builder.Adapter;
		_eventLoop = new UwpEventLoop(_adapter);
	}

	protected override void Initialize()
	{
		// Environment.GetFolderPath points outside the package in an AppContainer; use the real app data root.
		var dataRoot = _adapter.ApplicationDataRootPath;
		WinRTFeatureConfiguration.ApplicationData.ApplicationDataPathOverride = dataRoot;
		WinRTFeatureConfiguration.ApplicationData.LocalCacheFolderPathOverride = dataRoot;
		WinRTFeatureConfiguration.ApplicationData.TemporaryFolderPathOverride = dataRoot;

		// InputManager reads this when it is created, before the window exists.
		DirectUI.XboxUtility.IsOnXboxOverride = _builder.IsXbox;

		CoreDispatcher.DispatchOverride = _eventLoop.Schedule;
		CoreDispatcher.HasThreadAccessOverride = () => _adapter.HasThreadAccess;

		var windowFactory = new UwpNativeWindowFactoryExtension(_builder);
		var coreApplication = new UwpCoreApplicationExtension(_adapter);
		var theme = new UwpSystemThemeHelperExtension(_adapter);
		var launcher = new UwpLauncherExtension(_adapter);
		var analytics = new UwpAnalyticsInfoExtension(_adapter);
		var textScale = new UwpTextScaleFactorExtension(_adapter);
		var clipboard = new UwpClipboardExtension(_adapter);

		ApiExtensibility.Register(typeof(INativeWindowFactoryExtension), _ => windowFactory);
		ApiExtensibility.Register(typeof(Uno.ApplicationModel.Core.ICoreApplicationExtension), _ => coreApplication);
		ApiExtensibility.Register<IXamlRootHost>(typeof(IUnoKeyboardInputSource), host => (UwpWindowWrapper)host);
		ApiExtensibility.Register<IXamlRootHost>(typeof(IUnoCorePointerInputSource), host => (UwpWindowWrapper)host);
		ApiExtensibility.Register<DisplayInformation>(typeof(IDisplayInformationExtension), ResolveDisplayInformation);
		ApiExtensibility.Register(typeof(ISystemThemeHelperExtension), _ => theme);
		ApiExtensibility.Register(typeof(ILauncherExtension), _ => launcher);
		ApiExtensibility.Register(typeof(IAnalyticsInfoExtension), _ => analytics);
		ApiExtensibility.Register(typeof(ITextScaleFactorExtension), _ => textScale);
		ApiExtensibility.Register(typeof(IClipboardExtension), _ => clipboard);

		HookLifecycle();
	}

	protected override Task RunLoop()
	{
		ExceptionDispatchInfo? startupFailure = null;

		// A packaged app's arguments come with its activation, not on the command line.
		Application.SetArguments(_adapter.LaunchArguments);

		_eventLoop.Schedule(() =>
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
			catch (Exception e)
			{
				// The event loop only logs what a dispatched action throws, and the splash screen would stay up forever.
				startupFailure = ExceptionDispatchInfo.Capture(e);
				_adapter.Exit();
			}
		}, NativeDispatcherPriority.Normal);

		// Blocks until the window closes or the app exits, which keeps UnoPlatformHost.Run() synchronous.
		_adapter.RunMessageLoop();

		// Rethrown from Run so the startup failure reaches Main and terminates the process.
		startupFailure?.Throw();

		if (this.Log().IsEnabled(LogLevel.Debug))
		{
			this.Log().Debug("Application is exiting");
		}

		return Task.CompletedTask;
	}

	private void HookLifecycle()
	{
		_adapter.Suspending += (_, e) =>
		{
			using var deferral = e.GetDeferral();
			Application.Current?.RaiseSuspending();
		};

		_adapter.Resuming += (_, _) => Application.Current?.RaiseResuming();

		_adapter.EnteredBackground += (_, e) => RaiseDeferred(e, static (app, done) => app.RaiseEnteredBackground(done));
		_adapter.LeavingBackground += (_, e) => RaiseDeferred(e, static (app, done) => app.RaiseLeavingBackground(done));

		// The gamepad B button and the system back gesture, when no key handler took them.
		_adapter.BackRequested += (_, e) =>
		{
			if (!e.Handled)
			{
				e.Handled = SystemNavigationManager.GetForCurrentView().RequestBack();
			}
		};

		static void RaiseDeferred(UwpDeferrableEventArgs e, Action<Application, Action> raise)
		{
			if (Application.Current is not { } app)
			{
				return;
			}

			var deferral = e.GetDeferral();
			raise(app, deferral.Dispose);
		}
	}

	private static IDisplayInformationExtension ResolveDisplayInformation(DisplayInformation displayInformation)
	{
		var appWindow = AppWindow.GetFromWindowId(displayInformation.WindowId);
		var window = Window.GetFromAppWindow(appWindow);
		var xamlRoot = window.RootElement?.XamlRoot
			?? throw new InvalidOperationException("The window doesn't have a XamlRoot yet.");
		var wrapper = XamlRootMap.GetHostForRoot(xamlRoot) as UwpWindowWrapper
			?? throw new InvalidOperationException($"The {nameof(XamlRoot)} is not associated with a {nameof(UwpWindowWrapper)}.");
		wrapper.SetDisplayInformation(displayInformation);
		return wrapper;
	}
}
