#nullable enable

using System;
using System.Collections.Generic;
using System.IO;
using System.Diagnostics;
using System.Threading;
using System.Threading.Tasks;
using Windows.ApplicationModel;
using Windows.ApplicationModel.Core;
using Windows.ApplicationModel.Activation;
using Windows.UI.Core;
using Windows.UI.Popups;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Navigation;
using Windows.Foundation.Metadata;
using Windows.Graphics.Display;
using System.Globalization;
using Windows.UI.ViewManagement;
using Microsoft.Extensions.Logging;
using System.Diagnostics.CodeAnalysis;
using Uno;
using Uno.UI;
using Uno.UI.RuntimeTests.Extensions;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using System.Linq;
using System.Reflection;
using System.Text.RegularExpressions;
using Microsoft.UI.Xaml.Documents;
using Private.Infrastructure;

#if !HAS_UNO
using Uno.Logging;
#endif

#if HAS_UNO
using Uno.UI.Helpers;
#endif

#if HAS_UNO_WINUI || WINAPPSDK
using DispatcherQueue = Microsoft.UI.Dispatching.DispatcherQueue;
using DispatcherQueuePriority = Microsoft.UI.Dispatching.DispatcherQueuePriority;
using LaunchActivatedEventArgs = Microsoft.UI.Xaml.LaunchActivatedEventArgs;
using SampleControl.Presentation;
using Microsoft.Windows.AppLifecycle;
// Windows.ApplicationModel has an unrelated AppInstance of its own.
using AppInstance = Microsoft.Windows.AppLifecycle.AppInstance;
#else
using DispatcherQueue = Windows.System.DispatcherQueue;
using DispatcherQueuePriority = Windows.System.DispatcherQueuePriority;
using LaunchActivatedEventArgs = Windows.ApplicationModel.Activation.LaunchActivatedEventArgs;
#endif

#if UNO_ISLANDS
using Microsoft.UI.Xaml.Markup;
using Uno.UI.XamlHost;
#endif

namespace SamplesApp
{
	/// <summary>
	/// Provides application-specific behavior to supplement the default Application class.
	/// </summary>
	sealed public partial class App : Application
#if UNO_ISLANDS
	, IXamlMetadataProvider, IXamlMetadataContainer, IDisposable
#endif
	{
#if HAS_UNO
		private static Uno.Foundation.Logging.Logger? _log;
#else
		private static ILogger? _log;
#endif

		private static Microsoft.UI.Xaml.Window? _mainWindow;
		private bool _wasActivated;
		private bool _isSuspended;
#if __SKIA__ && !UNO_ISLANDS
		private bool _gotOnLaunched;
#endif

		static App()
		{
			ConfigureLogging();
#if __SKIA__
			InitializeIcuData();
#endif
		}

		/// <summary>
		/// Initializes the singleton application object.  This is the first line of authored code
		/// executed, and as such is the logical equivalent of main() or WinMain().
		/// </summary>
		public App()
		{
#if !HAS_UNO
			UnhandledException += App_UnhandledException;
#endif

#if HAS_UNO
			AppInstance.GetCurrent().Activated += OnAppInstanceActivated;
#endif

			// Fix language for UI tests
			Thread.CurrentThread.CurrentCulture = new CultureInfo("en-US");
			Thread.CurrentThread.CurrentUICulture = new CultureInfo("en-US");

#if __SKIA__
			ApplicationView.PreferredLaunchViewSize = new Windows.Foundation.Size(1024, 768);
#endif

			ConfigureFeatureFlags();
			ParseCommandLineFeatureFlags();

			AssertIssue1790ApplicationSettingsUsable();
			AssertApplicationData();
			AssertRuntimePlatformIsKnown();

			this.InitializeComponent();

#if !WINAPPSDK
			CoreApplication.Suspending += OnSuspending;
			CoreApplication.Resuming += OnResuming;
#endif
#if __SKIA__ && !UNO_ISLANDS
			DispatcherQueue.GetForCurrentThread().TryEnqueue(DispatcherQueuePriority.Low, () =>
			{
				Assert.IsTrue(_gotOnLaunched);
			});
#endif
		}

#if !HAS_UNO
		private void App_UnhandledException(object sender, Microsoft.UI.Xaml.UnhandledExceptionEventArgs e)
		{
			_log?.Error("UnhandledException", e.Exception);
			global::System.Console.WriteLine($"UnhandledException: {e.Exception}");

			if (Debugger.IsAttached)
			{
				e.Handled = true;
			}
		}
#endif

		internal static Microsoft.UI.Xaml.Window? MainWindow => _mainWindow;

		/// <summary>
		/// Invoked when the application is launched normally by the end user.  Other entry points
		/// will be used such as when the application is launched to open a specific file.
		/// </summary>
		/// <param name="e">Details about the launch request and process.</param>
		protected override void OnLaunched(LaunchActivatedEventArgs e)
		{
#if __SKIA__ && !UNO_ISLANDS
			_gotOnLaunched = true;
#endif
			EnsureMainWindow();

			SetupAndroidEnvironment();

#if __IOS__ && !TESTFLIGHT
			LaunchiOSWatchDog();
#endif
			var activationKind =
#if HAS_UNO_WINUI || WINAPPSDK
				e.UWPLaunchActivatedEventArgs.Kind
#else
				e.Kind
#endif
				;

			if (activationKind == ActivationKind.Launch)
			{
				AssertIssue12936();

				AssertIssue12937();

				AssertIssue15521();
			}

			var sw = Stopwatch.StartNew();
#if WINAPPSDK && DEBUG
			// this.DebugSettings.EnableFrameRateCounter = true;
#endif
			// UNO_SHOW_FPS=1 turns on the on-surface frame counter (benchmarking; on WASM logs live in the browser console).
			if (Environment.GetEnvironmentVariable("UNO_SHOW_FPS") is "1" or "true")
			{
				DebugSettings.EnableFrameRateCounter = true;
			}
			AssertInitialWindowSize();

			DetectAutomationLaunch(GetLaunchArguments(e));

			InitializeFrame(e.Arguments);

			AssertIssue8641NativeOverlayInitialized();

			ActivateMainWindow();

			SetWindowTitle();
#if HAS_UNO
			ReportLaunchActivation();
#endif
			HandleLaunchArguments(e);

			Console.WriteLine("Done loading " + sw.Elapsed);
		}

		private static void SetWindowTitle()
		{
			var appTitle = SampleChooserViewModel.DefaultAppTitle;

#if !WINAPPSDK
			ApplicationView.GetForCurrentView().Title = appTitle;
			if (RenderingInfo.Current is null)
			{
				UpdateWindowTitleOnceRendererIsKnown(appTitle);
			}
#else
			MainWindow!.Title = appTitle;
#endif
		}

#if HAS_UNO
		// Android negotiates its renderer once its surface exists, however long that takes. Nothing renders before then,
		// so the first frame means the renderer is known.
		private static void UpdateWindowTitleOnceRendererIsKnown(string initialTitle)
		{
			if (MainWindow?.RootElement?.XamlRoot?.VisualTree.ContentRoot.CompositionTarget is not { } compositionTarget)
			{
				return;
			}

			var dispatcherQueue = MainWindow.DispatcherQueue;
			compositionTarget.FrameRendered += OnFrameRendered;

			void OnFrameRendered()
			{
				compositionTarget.FrameRendered -= OnFrameRendered;
				dispatcherQueue.TryEnqueue(() =>
				{
					SampleChooserViewModel.Instance?.OnRendererKnown();

					// The test runner writes its progress to the title; leave that alone.
					var view = ApplicationView.GetForCurrentView();
					if (view.Title == initialTitle)
					{
						view.Title = SampleChooserViewModel.DefaultAppTitle;
					}
				});
			}
		}
#endif

		[MemberNotNull(nameof(_mainWindow))]
		private void EnsureMainWindow()
		{
			_mainWindow ??=
#if HAS_UNO_WINUI || WINAPPSDK
				new Microsoft.UI.Xaml.Window();
#else
				Microsoft.UI.Xaml.Window.Current!;
#endif
			Private.Infrastructure.TestServices.WindowHelper.CurrentTestWindow =
				_mainWindow;
		}

#if __SKIA__
		private static void InitializeIcuData()
		{
			// This is done by the IcuDataInitializerGenerator for external projects
			var icuType = Type.GetType("Microsoft.UI.Xaml.Documents.UnicodeText+ICU, Uno.UI");
			var setMethod = icuType?.GetMethod("SetDataAssembly", BindingFlags.Public | BindingFlags.Static);
			var assembly = typeof(App).Assembly;
			setMethod?.Invoke(null, [assembly]);
		}
#endif

		private void SetupAndroidEnvironment()
		{
			if (!OperatingSystem.IsAndroid())
			{
				return;
			}

			try
			{
				// Read a file from /sdcard/environment.txt and set the environment variables	
				var environmentFilePath = "/sdcard/samplesapp-environment.txt";
				if (File.Exists(environmentFilePath))
				{
					var lines = File.ReadAllLines(environmentFilePath);
					foreach (var line in lines)
					{
						var parts = line.Split('=');
						if (parts.Length == 2)
						{
							var key = parts[0];
							var value = parts[1];
							Console.WriteLine($"Setting environment variable {key} to {value}");
							System.Environment.SetEnvironmentVariable(key, value);
						}
					}
				}
			}
			catch (Exception e)
			{
				Console.WriteLine($"Failed to set up Android environment: {e}");
			}
		}

#if __IOS__
		/// <summary>
		/// Launches a watchdog that will terminate the app if the dispatcher does not process
		/// messages within a specific time.
		///
		/// Restarting the app is required in some cases where either the test engine, or Xamarin.UITest stall
		/// while processing the events of the app.
		///
		/// See https://github.com/unoplatform/uno/issues/3363 for details
		/// </summary>
		private void LaunchiOSWatchDog()
		{
			if (!Debugger.IsAttached)
			{
				Console.WriteLine("Starting dispatcher WatchDog...");

				var dispatcher = UnitTestDispatcherCompat.From(_mainWindow!);
				var timeout = TimeSpan.FromSeconds(240);

				Task.Run(async () =>
				{

					while (true)
					{
						var delayTask = Task.Delay(timeout);
						var messageTask = dispatcher.RunAsync(UnitTestDispatcherCompat.Priority.High, () => { }).AsTask();

						if (await Task.WhenAny(delayTask, messageTask) == delayTask)
						{
							ThreadPool.QueueUserWorkItem(
								_ =>
								{
									Console.WriteLine($"WatchDog detecting a stall in the dispatcher after {timeout}, terminating the app");
									System.Environment.Exit(1);
								});
						}

						await Task.Delay(TimeSpan.FromSeconds(5));
					}
				});
			}
		}
#endif

#if HAS_UNO
		private void OnAppInstanceActivated(object? sender, AppActivationArguments args)
		{
			// An activation delivered into the running app: the window already exists, so only the
			// payload needs handling. No dialog for the URLs the runtime tests open (Given_Window), as
			// on iOS it is a native alert that would outlive the test.
			var isRuntimeTestUrl = args.Data is ProtocolActivatedEventArgs { Uri.Host: "runtime-tests" };
			ReportActivation(args, "Application activated", showDialog: !isRuntimeTestUrl);
		}

		/// <summary>
		/// Reports the activation the app was started with, if any. Called from OnLaunched, which is
		/// where a WinAppSDK-shaped app discovers how it was activated.
		/// </summary>
		private void ReportLaunchActivation()
			=> ReportActivation(AppInstance.GetCurrent().GetActivatedEventArgs(), "Application launched", showDialog: false);

		private async void ReportActivation(AppActivationArguments arguments, string title, bool showDialog)
		{
			try
			{
				var detail = DescribeActivation(arguments);
				Console.WriteLine($"{title}: Kind - {arguments.Kind}, {detail}");

				// Only for an activation delivered into the running app. Reporting at launch would pop a
				// dialog on every run, including the CI runs driven by launch arguments.
				if (showDialog &&
					ApiInformation.IsMethodPresent("Windows.UI.Popups.MessageDialog, Uno.WinRT", nameof(MessageDialog.ShowAsync)))
				{
					await new MessageDialog($"Kind - {arguments.Kind}, {detail}", title).ShowAsync();
				}
			}
			catch (Exception ex)
			{
				// async void from an activation callback: a second dialog while one is open throws,
				// and an unobserved throw here would take the process with it.
				Console.WriteLine($"Reporting an activation failed: {ex}");
			}
		}

		internal static string DescribeActivation(AppActivationArguments arguments) => arguments.Kind switch
		{
			ExtendedActivationKind.Protocol when arguments.Data is ProtocolActivatedEventArgs protocolArgs =>
				$"Uri - {protocolArgs.Uri}, PreviousState - {protocolArgs.PreviousExecutionState}",
			ExtendedActivationKind.Launch when arguments.Data is global::Windows.ApplicationModel.Activation.LaunchActivatedEventArgs launchArgs =>
				$"Arguments - {launchArgs.Arguments}",
			_ => arguments.Data?.GetType().Name ?? "(no data)",
		};
#endif

		private void ActivateMainWindow()
		{
#if DEBUG && (__SKIA__ || __WASM__)
			_mainWindow!.EnableHotReload();
#endif
			// await Task.Delay(15000); // Artificial delay to simulate asynchronous activation
			_mainWindow!.Activate();
			_wasActivated = true;
			MainWindowActivated?.Invoke(this, EventArgs.Empty);
		}

		public event EventHandler? MainWindowActivated;

#if HAS_UNO && !HAS_UNO_WINUI
		protected override void OnWindowCreated(global::Microsoft.UI.Xaml.WindowCreatedEventArgs args)
		{
			if (Current is null)
			{
				throw new InvalidOperationException("The Window should be created later in the application lifecycle.");
			}
		}
#endif

		private void InitializeFrame(string? arguments = null)
		{
			if (_mainWindow is null)
			{
				throw new InvalidOperationException("Main window must be initialized before Frame");
			}

			var rootFrame = _mainWindow.Content as Frame;

			// Do not repeat app initialization when the Window already has content,
			// just ensure that the window is active
			if (rootFrame is null)
			{
				// Create a Frame to act as the navigation context and navigate to the first page
				rootFrame = new Frame();

				rootFrame.NavigationFailed += OnNavigationFailed;

				// Place the frame in the current Window
				_mainWindow.Content = rootFrame;
			}

			if (rootFrame.Content is null)
			{
				// When the navigation stack isn't restored navigate to the first page,
				// configuring the new page by passing required information as a navigation
				// parameter
				var startingPageType = typeof(MainPage);
				if (arguments != null)
				{
					rootFrame.Navigate(startingPageType, arguments);
				}
				else
				{
					rootFrame.Navigate(startingPageType);
				}

				var mainPage = (MainPage)rootFrame!.Content!;
				mainPage.ViewModel.SetWindow(_mainWindow);
			}
		}

		private static string GetLaunchArguments(LaunchActivatedEventArgs launchActivatedEventArgs)
#if !HAS_UNO
			=> string.Join("&", Environment.GetCommandLineArgs().Skip(1));
#else
			=> launchActivatedEventArgs.Arguments ?? "";
#endif

		private async void HandleLaunchArguments(LaunchActivatedEventArgs launchActivatedEventArgs)
		{
			var args = GetLaunchArguments(launchActivatedEventArgs);

			Console.WriteLine($"HandleLaunchArguments: {args}");

			args = ApplyLaunchTheme(args);

			// Check the "sample=" deep link before the System.CommandLine-based handlers: on
			// platforms where Console.ResetColor throws (Android, WebAssembly), System.CommandLine's
			// parse-error path throws PlatformNotSupportedException and would abort argument handling
			// before the deep link is ever evaluated.
			if (TryNavigateToLaunchSample(args))
			{
				return;
			}

			if (HandleAutoScreenshots(args))
			{
				return;
			}

			if (await HandleRuntimeTests(args))
			{
				return;
			}

			if (SampleControl.Presentation.SampleChooserViewModel.Instance is { } vm && vm.CurrentSelectedSample is null)
			{
				try
				{
					await vm.ApplyStartupPageAsync(CancellationToken.None);
				}
				catch (Exception ex)
				{
					_log?.Error($"Could not open the startup page - {ex}");
				}
			}
		}

		/// <summary>
		/// Invoked when Navigation to a certain page fails
		/// </summary>
		/// <param name="sender">The Frame which failed navigation</param>
		/// <param name="e">Details about the navigation failure</param>
		void OnNavigationFailed(object sender, NavigationFailedEventArgs e)
		{
			throw new Exception($"Failed to load Page {e.SourcePageType}: {e.Exception}");
		}

		/// <summary>
		/// Invoked when application execution is being suspended.  Application state is saved
		/// without knowing whether the application will be terminated or resumed with the contents
		/// of memory still intact.
		/// </summary>
		/// <param name="sender">The source of the suspend request.</param>
		/// <param name="e">Details about the suspend request.</param>
		private void OnSuspending(object? sender, SuspendingEventArgs e)
		{
			_isSuspended = true;

			var deferral = e.SuspendingOperation.GetDeferral();

			Console.WriteLine($"OnSuspending (Deadline:{e.SuspendingOperation.Deadline})");

			deferral.Complete();
		}

		private void OnResuming(object? sender, object e)
		{
			Console.WriteLine("OnResuming");

			// Disable for failing on Android 31 https://github.com/unoplatform/uno-private/issues/1068
			AssertIssue10313ResumingAfterActivate();

			_isSuspended = false;
		}

		public static void ConfigureLogging()
		{
#if HAS_UNO
			System.Threading.Tasks.TaskScheduler.UnobservedTaskException += (s, e) => _log?.Error("UnobservedTaskException", e.Exception);
			AppDomain.CurrentDomain.UnhandledException += (s, e) => _log?.Error("UnhandledException", (e.ExceptionObject as Exception) ?? new Exception("Unknown exception " + e.ExceptionObject));
#endif
			var factory = Microsoft.Extensions.Logging.LoggerFactory.Create(builder =>
			{
#if __SKIA__ || __WASM__
				if (OperatingSystem.IsBrowser())
				{
					builder.AddProvider(new Uno.Extensions.Logging.WebAssembly.WebAssemblyConsoleLoggerProvider());
				}
				else
#endif
				{
					builder.AddConsole();
				}

#if __APPLE_UIKIT__ && !__TVOS__
				// Uno.Extensions.Logging.OSLog ships no tvOS asset, so tvOS keeps the console provider above.
				builder.AddProvider(new Uno.Extensions.Logging.OSLogLoggerProvider());
#endif

#if !DEBUG
				// Exclude logs below this level
				builder.SetMinimumLevel(LogLevel.Information);
#else
				// Exclude logs below this level
				builder.SetMinimumLevel(LogLevel.Debug);
#endif
				// UNO_SAMPLES_TRACE=Category;Other.Category enables trace logs without a rebuild, in any configuration.
				foreach (var category in (Environment.GetEnvironmentVariable("UNO_SAMPLES_TRACE") ?? "").Split(';', StringSplitOptions.RemoveEmptyEntries))
				{
					builder.AddFilter(category, LogLevel.Trace);
				}

				// Runtime Tests control logging
				builder.AddFilter("Uno.UI.Samples.Tests", LogLevel.Information);

				builder.AddFilter("Uno.UI.Media", LogLevel.Information);

				builder.AddFilter("Uno", LogLevel.Warning);
				builder.AddFilter("Windows", LogLevel.Warning);
				builder.AddFilter("Microsoft", LogLevel.Warning);

				// RemoteControl and HotReload related
				builder.AddFilter("Uno.UI.RemoteControl", LogLevel.Information);

				// Adjust logging when debugging the Given_HotReloadWorkspace tests
				builder.AddFilter("Uno.UI.RuntimeTests.Tests.HotReload.Given_HotReloadWorkspace", LogLevel.Debug);

				// Display Skia related information
				builder.AddFilter("Uno.UI.Runtime.", LogLevel.Debug);

				// Surface the graphics-backend negotiation result (which renderer/context kind won)
				builder.AddFilter("Uno.UI.Composition.Drawing", LogLevel.Information);
				builder.AddFilter("Uno.UI.Skia", LogLevel.Debug);

				// builder.AddFilter("Uno.UI.Runtime.", LogLevel.Trace);

				// builder.AddFilter("Uno.Foundation.WebAssemblyRuntime", LogLevel.Debug );
				// builder.AddFilter("Microsoft.UI.Xaml.Controls.PopupPanel", LogLevel.Debug );

				// Generic Xaml events
				// builder.AddFilter("Microsoft.UI.Xaml", LogLevel.Debug );
				// builder.AddFilter("Microsoft.UI.Xaml.Media", LogLevel.Debug );
				// builder.AddFilter("Microsoft.UI.Xaml.Shapes", LogLevel.Debug );
				// builder.AddFilter("Microsoft.UI.Xaml.VisualStateGroup", LogLevel.Debug );
				// builder.AddFilter("Microsoft.UI.Xaml.StateTriggerBase", LogLevel.Debug );
				// builder.AddFilter("Microsoft.UI.Xaml.UIElement", LogLevel.Debug );
				// builder.AddFilter("Microsoft.UI.Xaml.FrameworkElement", LogLevel.Trace );
				// builder.AddFilter("Microsoft.UI.Xaml.Controls.TextBlock", LogLevel.Debug );

				// Layouter specific messages
				// builder.AddFilter("Microsoft.UI.Xaml.Controls", LogLevel.Debug );
				// builder.AddFilter("Microsoft.UI.Xaml.Controls.Layouter", LogLevel.Debug );
				// builder.AddFilter("Microsoft.UI.Xaml.Controls.Panel", LogLevel.Debug );
				// builder.AddFilter("Windows.Storage", LogLevel.Debug );

				// Binding related messages
				// builder.AddFilter("Microsoft.UI.Xaml.Data", LogLevel.Debug );
				// builder.AddFilter("Microsoft.UI.Xaml.Data", LogLevel.Debug );

				// Binder memory references tracking
				// builder.AddFilter("Uno.UI.DataBinding.BinderReferenceHolder", LogLevel.Debug );

				// builder.AddFilter(ListView-related messages
				// builder.AddFilter("Microsoft.UI.Xaml.Controls.ListViewBase", LogLevel.Debug );
				// builder.AddFilter("Microsoft.UI.Xaml.Controls.ListView", LogLevel.Debug );
				// builder.AddFilter("Microsoft.UI.Xaml.Controls.GridView", LogLevel.Debug );
				// builder.AddFilter("Microsoft.UI.Xaml.Controls.VirtualizingPanelLayout", LogLevel.Debug );
				// builder.AddFilter("Microsoft.UI.Xaml.Controls.NativeListViewBase", LogLevel.Debug );
				// builder.AddFilter("Microsoft.UI.Xaml.Controls.ListViewBaseSource", LogLevel.Debug ); //iOS
				// builder.AddFilter("Microsoft.UI.Xaml.Controls.ListViewBaseInternalContainer", LogLevel.Debug ); //iOS
				// builder.AddFilter("Microsoft.UI.Xaml.Controls.NativeListViewBaseAdapter", LogLevel.Debug ); //Android
				// builder.AddFilter("Microsoft.UI.Xaml.Controls.BufferViewCache", LogLevel.Debug ); //Android
				// builder.AddFilter("Microsoft.UI.Xaml.Controls.VirtualizingPanelGenerator", LogLevel.Debug ); //WASM
			});

			Uno.Extensions.LogExtensionPoint.AmbientLoggerFactory = factory;
#if HAS_UNO
			global::Uno.UI.Adapter.Microsoft.Extensions.Logging.LoggingAdapter.Initialize();
			_log = Uno.Foundation.Logging.LogExtensionPoint.Factory.CreateLogger(typeof(App));
#else
			_log = Uno.Extensions.LogExtensionPoint.Log(typeof(App));
#endif
		}

		static void ConfigureFeatureFlags()
		{
#if HAS_UNO
			Uno.UI.FeatureConfiguration.ToolTip.UseToolTips = true;
			Uno.UI.FeatureConfiguration.DependencyProperty.ValidatePropertyOwnerOnReadWrite = true;

			// Surface latent crashes that would otherwise be silently swallowed during Uno
			// Platform development. Apps are still free to flip these off, but for SamplesApp
			// (and the runtime-tests host) we want all errors to be visible.
			Uno.UI.FeatureConfiguration.UnhandledExceptionHandling.PropagateInputExceptions = true;
			Uno.UI.FeatureConfiguration.UnhandledExceptionHandling.PropagateDispatcherExceptions = true;
			Uno.UI.FeatureConfiguration.ResourceResolution.ThrowOnUnresolvedResource = true;

			Uno.UI.FeatureConfiguration.Font.DefaultTextFontFamily = "ms-appx:///Uno.Fonts.OpenSans/Fonts/OpenSans.ttf";
#endif
#if __ANDROID__
			Uno.WinRTFeatureConfiguration.StoreContext.TestMode = true;
#endif

#if HAS_UNO
			Uno.WinRTFeatureConfiguration.DebugOptions.ForceEnableBackButtonIntegration = true;
#endif
		}

		/// <summary>
		/// a simple best-effort parsing of CLI args as feature flags
		/// </summary>
		static void ParseCommandLineFeatureFlags()
		{
#if HAS_UNO
#if __APPLE_UIKIT__
			// Environment.GetCommandLineArgs() is empty on iOS/tvOS.
			var commandLineArgs = Foundation.NSProcessInfo.ProcessInfo.Arguments;
#else
			var commandLineArgs = Environment.GetCommandLineArgs();
#endif
			if (commandLineArgs.Length <= 1)
			{
				return;
			}

			var availableFlags = new Dictionary<string, PropertyInfo>();

#pragma warning disable IL2075
			// This works as intended in local testing
			foreach (var featureClass in typeof(FeatureConfiguration).GetNestedTypes(BindingFlags.Public | BindingFlags.Static))
			{
				foreach (var featureProperty in GetPublicStaticProperties(featureClass))
				{
					availableFlags[$"{featureClass.Name}.{featureProperty.Name}"] = featureProperty;
				}
			}
#pragma warning restore IL2075

#pragma warning disable SYSLIB1045
			var regex = new Regex(@"^--FeatureConfiguration\.(\w+\.\w+)=(.+)$");
#pragma warning restore SYSLIB1045

			foreach (var arg in commandLineArgs.Skip(1))
			{
				var match = regex.Match(arg);
				if (match.Success)
				{
					var flag = match.Groups[1].Value;
					var value = match.Groups[2].Value;

					if (availableFlags.TryGetValue(flag, out var property))
					{
						try
						{
							// ChangeType doesn't handle Nullable types
							var type = Nullable.GetUnderlyingType(property.PropertyType) ?? property.PropertyType;
							property.SetValue(null, value == "null" ? null : Convert.ChangeType(value, type));
						}
						catch (Exception)
						{
							Console.WriteLine($"Couldn't convert the value {value} of the flag {flag} to {property.PropertyType.Name}");
						}
					}
					else
					{
						Console.WriteLine($"Couldn't find the flag {flag}");
					}
				}
				else if (arg.StartsWith("--FeatureConfiguration"))
				{
					Console.WriteLine($"Failed to parse the CLI argument {arg}");
				}
				else
				{
					Console.WriteLine($"Ignored the CLI argument {arg} for the purposes of FeatureConfiguration.");
				}
			}

			[UnconditionalSuppressMessage("Trimming", "IL2065", Justification = "This works as intended in local testing.")]
			[UnconditionalSuppressMessage("Trimming", "IL2070", Justification = "This works as intended in local testing.")]
			static PropertyInfo[] GetPublicStaticProperties(Type type) =>
				type.GetProperties(BindingFlags.Public | BindingFlags.Static);
#endif
		}

#if __WASM__
		[System.Runtime.InteropServices.JavaScript.JSExport]
#endif
		public static string GetDisplayScreenScaling(string displayId)
			=> (DisplayInformation.GetForCurrentView().LogicalDpi * 100f / 96f).ToString(CultureInfo.InvariantCulture);
	}
}
