using System;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Runtime.ExceptionServices;
using System.Runtime.InteropServices.JavaScript;
using System.Runtime.Loader;
using System.Text;
using System.Web;
using Microsoft.UI.Xaml.Data;
using Uno;
using Uno.Diagnostics.Eventing;
using Uno.Extensions;
using Uno.Foundation.Extensibility;
using Uno.Foundation.Logging;
using Uno.Helpers.Theming;
using Uno.UI;
using Uno.UI.WinRT.Extensions.Interop;
using Uno.UI.WinRT.Extensions.UI.Popups;
using Uno.UI.Xaml.Core;
using Uno.UI.Xaml.Media;
using Windows.ApplicationModel;
using Windows.ApplicationModel.Activation;
using Windows.ApplicationModel.Core;
using Windows.Foundation.Metadata;
using Windows.Globalization;
using Windows.Storage;
using Windows.UI.Popups;
using Windows.UI.Popups.Internal;
using Windows.UI.ViewManagement;
using WinRT.Interop.Internal;
using DirectUI;
using WinUICoreServices = Uno.UI.Xaml.Core.CoreServices;

using LaunchActivatedEventArgs = Microsoft.UI.Xaml.LaunchActivatedEventArgs;

using View = Microsoft.UI.Xaml.UIElement;
using ViewGroup = Microsoft.UI.Xaml.UIElement;
using Microsoft.Windows.AppLifecycle;
using Uno.Foundation;
using Windows.UI.Core;
using System.Threading;
using System.Globalization;
using Microsoft.UI.Xaml.Media;
using Uno.UI.Dispatching;
using System.Threading.Tasks;
using Microsoft.UI.Text;
using Windows.UI.Text;
using System.Collections.Generic;
using Microsoft.UI.Composition;
using DispatcherQueue = Microsoft.UI.Dispatching.DispatcherQueue;

namespace Microsoft.UI.Xaml
{
	/// <summary>
	/// Encapsulates the app and its available services.
	/// </summary>
	public partial class Application : IApplicationEvents
	{
		private static readonly ConditionalWeakTable<AssemblyLoadContext, Application> _applicationsByAlc = new();
		private static readonly object _applicationsByAlcSync = new();
		private static Application _current;
		private static bool _hasSecondaryApps;

		/// <summary>
		/// Indicates whether the application has secondary Application instances running
		/// in separate AssemblyLoadContexts. When true, resource resolution will use
		/// ALC-aware lookup to ensure resources are resolved from the correct ALC.
		/// </summary>
		/// <remarks>
		/// This property must be set to true by the host application before loading any secondary ALCs
		/// to ensure ALC-aware resource registration works correctly. It is also automatically set
		/// when secondary ALC Application instances are registered via <see cref="RegisterApplication"/>.
		/// </remarks>
		internal static bool HasSecondaryApps
		{
			get => _hasSecondaryApps;
			set => _hasSecondaryApps = value;
		}

		private bool _initializationComplete;
		private readonly static IEventProvider _trace = Tracing.Get(TraceProvider.Id);
		private SpecializedResourceDictionary.ResourceKey _requestedThemeForResources;
		private bool _isInBackground;
		private ResourceDictionary _resources = new ResourceDictionary();
		private DispatcherShutdownMode _dispatcherShutdownMode = DispatcherShutdownMode.OnExplicitShutdown;
#if __SKIA__
		private volatile bool _isClosingWindowsForExit;
		private int _isExitQueued;
		private bool _isExitWaitingForClosingWindows;
		private List<Window> _windowsFailedToCloseForExit;
#endif

		static Application()
		{
			ApiInformation.RegisterAssembly(typeof(Application).Assembly);
			ApiInformation.RegisterAssembly(typeof(ApplicationData).Assembly);
			ApiInformation.RegisterAssembly(typeof(Microsoft.UI.Composition.Compositor).Assembly);

			Uno.Helpers.DispatcherTimerProxy.SetDispatcherTimerGetter(() => new DispatcherTimer());
			Uno.UI.Dispatching.NativeDispatcher.UnhandledExceptionHandler = static e => Current?.TryHandleUnhandledException(e) == true;
			Uno.Helpers.VisualTreeHelperProxy.SetCloseAllFlyoutsAction(() =>
			{
				var contentRoots = WinUICoreServices.Instance.ContentRootCoordinator.ContentRoots;
				foreach (var contentRoot in contentRoots)
				{
					Media.VisualTreeHelper.CloseAllFlyouts(contentRoot.XamlRoot);
				}
			});

			RegisterExtensions();

			InitializePartialStatic();
		}

		/// <summary>
		/// Initializes a new instance of the Application class.
		/// </summary>
		public Application()
		{
			var isDefaultALC = AssemblyLoadContext.GetLoadContext(GetType().Assembly) == AssemblyLoadContext.Default;
			_isSecondaryAlcApplication = !isDefaultALC;

			if (isDefaultALC)
			{
				CoreApplication.StaticInitialize();

#if __SKIA__
				Package.SetEntryAssembly(this.GetType().Assembly);
#endif
				Current = this;
				ApplicationLanguages.ApplyCulture();

				BackButtonIntegration.Initialize();

				InitializePartial();
			}
			else
			{
				// We only need setup the app instance for non-default ALCs.
				Current = this;
			}
		}

		internal bool InitializationComplete => _initializationComplete;

		// Per-instance, because several Application instances can coexist (one per ALC) and each
		// still needs its own OnLaunched.
		internal bool WasLaunched { get; private set; }

		partial void InitializePartial();

		private static void RegisterExtensions()
		{
			ApiExtensibility.Register<MessageDialog>(typeof(IMessageDialogExtension), dialog => new MessageDialogExtension(dialog));
			ApiExtensibility.Register(typeof(IWindowInteropExtension), _ => WindowInteropExtension.Instance);
			// The Skia SKCanvasElement visual factory is registered by the Skia backend (SkiaBackend.Register),
			// since SKCanvasVisual lives in the backend assembly beside SkiaDrawingSession.
		}

		static partial void InitializePartialStatic();

		[Preserve]
		public static class TraceProvider
		{
			public readonly static Guid Id = new Guid(
				// {DEE07725-1CBF-4BF6-AC8A-960360CB3512}
				unchecked((int)0xdee07725), 0x1cbf, 0x4bf6, new byte[] { 0xac, 0x8a, 0x96, 0x3, 0x60, 0xcb, 0x35, 0x12 }
			);

			public const int LaunchedStart = 1;
			public const int LaunchedStop = 2;
		}

		public static Application Current
		{
			get => _current;
			private set => SetCurrentApplication(value);
		}

		public DebugSettings DebugSettings { get; } = new DebugSettings();

		// Not part of the public WinAppSDK Application surface; kept internal for the ported
		// SharedHelpers.IsMouseModeEnabled, which is its only reader.
		internal ApplicationRequiresPointerMode RequiresPointerMode { get; set; } = ApplicationRequiresPointerMode.Auto;

		/// <summary>
		/// Specifies the visual feedback used to indicate the UI element
		/// with focus when navigating with a keyboard or gamepad.
		/// </summary>
		public FocusVisualKind FocusVisualKind { get; set; } = FocusVisualKind.HighVisibility;

		/// <summary>
		/// Gets or sets a value that specifies whether the DispatcherQueue event loop exits
		/// when all XAML windows on a thread are closed.
		/// </summary>
		/// <remarks>
		/// When Application.Start is called, the XAML runtime sets this property to
		/// <see cref="DispatcherShutdownMode.OnLastWindowClose"/> for the current thread.
		/// If Application.Start is not called (as is typically the case for XAML Islands),
		/// this property defaults to <see cref="DispatcherShutdownMode.OnExplicitShutdown"/>.
		/// </remarks>
		public DispatcherShutdownMode DispatcherShutdownMode
		{
			get => _dispatcherShutdownMode;
			set => _dispatcherShutdownMode = value;
		}

		public ApplicationTheme RequestedTheme
		{
			// MUX Reference: FrameworkApplication::get_RequestedThemeImpl — FrameworkApplication_Partial.cpp:1048-1061:
			//   "RequestedTheme getter. Bypasses the core application object and get's it directly from
			//    the framework theming object."
			// Uno-specific: a secondary-ALC app's explicit theme is per-app state (pinned at its
			// content-host boundary, see _alcRequestedTheme) — the shared FrameworkTheming belongs
			// to the host app, which the secondary app follows when no explicit theme is set.
			get => _isSecondaryAlcApplication && _alcRequestedTheme is { } alcTheme
				? alcTheme
				: WinUICoreServices.Instance.Theming.GetBaseTheme() == Theme.Light
					? ApplicationTheme.Light
					: ApplicationTheme.Dark;
			set
			{
				// MUX Reference: FrameworkApplication::put_RequestedThemeImpl — FrameworkApplication_Partial.cpp:987-994:
				//   "RequestedTheme setter. Can be set only before app.xaml is loaded, because Default
				//    Themes currently cannot be changed on the fly."
				if (_initializationComplete)
				{
					throw new NotSupportedException("Operation not supported");
				}
				SetExplicitRequestedTheme(value);
			}
		}

		internal bool IsSuspended { get; set; }

		internal void InitializeSystemTheme()
		{
			// The explicit theming init point. FrameworkTheming's constructor already read the OS theme
			// (FrameworkTheming.cpp:13-29); run the initial OnThemeChanged so the high-contrast state and
			// accent color are read too, exactly like WinUI's startup OnThemeChanged. If app code set
			// RequestedTheme before this point, SetRequestedTheme already ran it and this is a no-op.
			WinUICoreServices.Instance.Theming.OnThemeChanged();

			// Force-sync ResourceDictionary's static Themes.Active with the application's
			// resolved theme before any resource lookup can happen at startup. On enhanced
			// targets resolution reads FrameworkTheming.GetBaseTheme() directly (Themes.Active
			// is a coherence mirror); on native targets — where GetActiveTheme() still reads
			// Themes.Active — ThemeDictionary lookups performed while loading
			// Application.Resources (and the first frames that reference ThemeResource keys)
			// would otherwise hit the static default "Default", resolving against the wrong
			// sub-dictionary (and potentially poisoning KeyNotFoundCache) whenever no theme
			// change notification ran beforehand.
			UpdateRequestedThemesForResources();
		}


		internal static void UpdateRequestedThemesForResources()
		{
			// The application theme is strictly Light/Dark; high contrast is a separate global dimension
			// composed at the resolution leaf (ResourceDictionary.GetActiveThemeDictionary). Matches WinUI,
			// which has no custom-theme-name axis (FrameworkTheming::GetTheme, FrameworkTheming.cpp:119-136).
			// A custom palette is supplied via merged ResourceDictionaries that override specific brush/color
			// keys on top of the Light/Dark theme dictionaries.
			// On enhanced-lifecycle targets RequestedTheme reads FrameworkTheming.GetBaseTheme() and
			// resolution reads it directly (ResourceDictionary.GetActiveTheme), so Themes.Active is a
			// coherence mirror of the FrameworkTheming state machine; on native it stays authoritative.
			Current.RequestedThemeForResources = Current.RequestedTheme switch
			{
				ApplicationTheme.Light => "Light",
				ApplicationTheme.Dark => "Dark",
				_ => throw new InvalidOperationException($"Theme {Application.Current.RequestedTheme} is not valid"),
			};

			// Sync with core application's theme (kept from the InternalRequestedTheme setter, which
			// the FrameworkTheming-driven flow no longer goes through).
			CoreApplication.RequestedTheme = Current.RequestedTheme == ApplicationTheme.Dark ? SystemTheme.Dark : SystemTheme.Light;
		}

		internal SpecializedResourceDictionary.ResourceKey RequestedThemeForResources
		{
			get => _requestedThemeForResources;
			private set
			{
				_requestedThemeForResources = value;
				ResourceDictionary.SetActiveTheme(value);
			}
		}

		internal ElementTheme ActualElementTheme => RequestedTheme switch
		{
			ApplicationTheme.Light => ElementTheme.Light,
			ApplicationTheme.Dark => ElementTheme.Dark,
			_ => throw new InvalidOperationException("Application's RequestedTheme is invalid."),
		};

		// MUX: an explicit app theme IS FrameworkTheming's requested-theme override
		// (m_requestedTheme != None) — while set, OnThemeChanged keeps following GetTheme(), where the
		// override takes precedence over the system theme, so OS changes don't flip the app.
		// Uno-specific: a secondary-ALC app's explicit theme lives per-app (see _alcRequestedTheme).
		internal bool IsThemeSetExplicitly => _isSecondaryAlcApplication
			? _alcRequestedTheme.HasValue
			: WinUICoreServices.Instance.Theming.HasRequestedTheme();

		internal void SetExplicitRequestedTheme(ApplicationTheme? explicitTheme)
		{
			if (_isSecondaryAlcApplication)
			{
				// A secondary-ALC app must not mutate the shared FrameworkTheming (it belongs to the
				// host app); its explicit theme is pinned as an element-level RequestedTheme at its
				// content-host boundary instead — WinUI's per-island theming mechanism.
				SetAlcRequestedTheme(explicitTheme);
				return;
			}

			var previousTheme = RequestedTheme;

			if (explicitTheme is { } theme)
			{
				// MUX Reference: FrameworkApplication::put_RequestedThemeImpl — FrameworkApplication_Partial.cpp:1037-1043:
				//   "Note: This is special, we bypass the CApplication::SetValue so this property never actually
				//    get's set on the core object. Just an annoying nuance because our parser set's this by going
				//    through CApplication::SetValue."
				// SetRequestedTheme triggers FrameworkTheming::OnThemeChanged → CCoreServices::NotifyThemeChange.
				WinUICoreServices.Instance.Theming.SetRequestedTheme(theme);
			}
			else
			{
				// Uno-specific: drop the override so the app follows the OS theme again (no WinUI
				// equivalent — ApplicationTheme has no None value).
				WinUICoreServices.Instance.Theming.ClearRequestedTheme();
			}

			if (RequestedTheme != previousTheme)
			{
				RequestedThemeChanged?.Invoke(this, EventArgs.Empty);
			}
		}


		public ResourceDictionary Resources
		{
			get => _resources;
			set
			{
				_resources = value;
				_resources.InvalidateNotFoundCache(true);
			}
		}

		/// <summary>
		/// Occurs when an exception can be handled by app code, as forwarded from a native-level Windows Runtime error.
		/// Apps can mark the occurrence as handled in event data.
		/// </summary>
		public event UnhandledExceptionEventHandler UnhandledException;

#if !__SKIA__
		[NotImplemented("__APPLE_UIKIT__", "IS_UNIT_TESTS", "__WASM__", "__NETSTD_REFERENCE__")]
		public void Exit()
		{
			if (this.Log().IsEnabled(LogLevel.Warning))
			{
				this.Log().LogWarning("This platform does not support application exit.");
			}
		}
#else
		/// <summary>
		/// Shuts down the app.
		/// </summary>
		public void Exit()
		{
			var alc = AssemblyLoadContext.GetLoadContext(GetType().Assembly);
			if (alc is not null && alc != AssemblyLoadContext.Default)
			{
				ExitAlcApplication();
				return;
			}

			// As WinUI, which closes the windows itself only for desktop apps, whose last window ends the app.
			if (Uno.UI.Xaml.Controls.NativeWindowFactory.SupportsDispatcherShutdownMode)
			{
				ExitDesktop();
			}
			else
			{
				CoreApplication.Exit();
			}
		}

		/// <summary>
		/// As WinUI's <c>FrameworkApplication::ExitImpl</c> for desktop apps: every window closes, then the app quits
		/// unless a window stayed open with <see cref="DispatcherShutdownMode.OnLastWindowClose"/>.
		/// </summary>
		private void ExitDesktop()
		{
			if (_isClosingWindowsForExit)
			{
				// Called by a Closed handler, even through another thread: the running Exit() closes the other windows
				// and decides whether to quit.
				if (this.Log().IsEnabled(LogLevel.Debug))
				{
					this.Log().LogDebug("Application.Exit() was called while Exit() closes the windows; the running Exit() decides whether the app quits.");
				}

				return;
			}

			// Window.Close() runs on the UI thread, while Exit() may be called from any thread.
			if (!NativeDispatcher.Main.HasThreadAccess)
			{
				// Calls made before the UI thread runs the queued one are the same request.
				if (Interlocked.Exchange(ref _isExitQueued, 1) == 0)
				{
					if (this.Log().IsEnabled(LogLevel.Debug))
					{
						this.Log().LogDebug("Application.Exit() was called off the UI thread; its windows close once the UI thread runs it.");
					}

					NativeDispatcher.Main.Enqueue(RunQueuedExit);
				}
				else if (this.Log().IsEnabled(LogLevel.Debug))
				{
					this.Log().LogDebug("Application.Exit() was called off the UI thread while an earlier call waits for it; they run as one.");
				}

				return;
			}

			CloseWindowsForExit([.. (ExitWindowsForTesting ?? ApplicationHelper.WindowsInternal)]);
			if (ShouldQuitForExit())
			{
				QuitForExit();
			}
		}

		private void RunQueuedExit()
		{
			Interlocked.Exchange(ref _isExitQueued, 0);
			ExitDesktop();
		}

		/// <summary>
		/// Limits <see cref="Exit"/> to these windows, for runtime tests, which run inside the app.
		/// </summary>
		internal IList<Window> ExitWindowsForTesting { get; set; }

		/// <summary>
		/// Replaces the quit that <see cref="Exit"/> decides on, so that runtime tests see it instead of ending the test run.
		/// </summary>
		internal Action ExitQuitForTesting { get; set; }

		/// <summary>
		/// Closes each window as <see cref="Window.Close"/> does, raising <see cref="Window.Closed"/> but not <c>AppWindow.Closing</c>.
		/// </summary>
		private void CloseWindowsForExit(Window[] windows)
		{
			List<Window> failed = null;
			_isClosingWindowsForExit = true;
			try
			{
				foreach (var window in windows)
				{
					try
					{
						window.Close();
					}
					catch (Exception e)
					{
						// As WinUI, a failing Closed handler is reported and the other windows still close.
						(failed ??= new()).Add(window);
						if (!RaiseRecoverableUnhandledException(e) && this.Log().IsEnabled(LogLevel.Error))
						{
							this.Log().Error($"Closing window {window.AppWindow.Id.Value} for Application.Exit() failed; the other windows still close.", e);
						}
					}
				}
			}
			finally
			{
				_isClosingWindowsForExit = false;
			}

			_windowsFailedToCloseForExit = failed;
		}

		/// <summary>
		/// Whether the app quits after <see cref="Exit"/> closed its windows: no window is left, or the shutdown mode is
		/// <see cref="DispatcherShutdownMode.OnExplicitShutdown"/>. While a window that called it from its own
		/// <see cref="Window.Closed"/> handler is still closing, the decision waits for <see cref="OnWindowCloseEnded"/>.
		/// </summary>
		private bool ShouldQuitForExit()
		{
			_isExitWaitingForClosingWindows = false;
			List<Window> windowsLeft = null;
			var windowsClosing = 0;
			foreach (var window in ApplicationHelper.WindowsInternal)
			{
				// As WinUI, a window that failed to close doesn't keep the app running.
				if (ExitWindowsForTesting?.Contains(window) == false || _windowsFailedToCloseForExit?.Contains(window) == true)
				{
					continue;
				}

				if (window.WindowImplementation.IsClosing)
				{
					windowsClosing++;
				}
				else
				{
					(windowsLeft ??= new()).Add(window);
				}
			}

			var isExplicitShutdown = DispatcherShutdownMode == DispatcherShutdownMode.OnExplicitShutdown;
			if (windowsClosing > 0 && (isExplicitShutdown || windowsLeft is null))
			{
				// As WinUI, which posts its quit: the Closed handler that called Exit() returns first, and a handled Closed
				// can still keep its window open.
				_isExitWaitingForClosingWindows = true;
				if (this.Log().IsEnabled(LogLevel.Debug))
				{
					this.Log().LogDebug("Application.Exit() was called from a Window.Closed handler; whether the app quits is decided once that window is done closing.");
				}

				return false;
			}

			_windowsFailedToCloseForExit = null;
			if (windowsLeft is null)
			{
				return true;
			}

			if (this.Log().IsEnabled(LogLevel.Debug))
			{
				var ids = string.Join(", ", windowsLeft.ConvertAll(w => w.AppWindow.Id.Value));
				this.Log().LogDebug(isExplicitShutdown
					? $"Window(s) {ids} stayed open after Application.Exit(); with OnExplicitShutdown, the app exits anyway."
					: $"Window(s) {ids} stayed open after Application.Exit(); with OnLastWindowClose, the app runs until they close.");
			}

			return isExplicitShutdown;
		}

		/// <summary>
		/// Called once a window is done closing, whether it closed, stayed open or failed to close.
		/// </summary>
		internal void OnWindowCloseEnded(Window window, bool failed)
		{
			if (!_isExitWaitingForClosingWindows || _isClosingWindowsForExit)
			{
				return;
			}

			if (failed)
			{
				(_windowsFailedToCloseForExit ??= new()).Add(window);

				// Its exception still propagates: deciding once the UI thread is done with it reports it before the app quits.
				NativeDispatcher.Main.Enqueue(DecideDeferredExit);
				return;
			}

			DecideDeferredExit();
		}

		private void DecideDeferredExit()
		{
			if (_isExitWaitingForClosingWindows && !_isClosingWindowsForExit && ShouldQuitForExit())
			{
				QuitForExit();
			}
		}

		private void QuitForExit()
		{
			if (ExitQuitForTesting is { } quit)
			{
				quit();
			}
			else
			{
				CoreApplication.Exit();
			}
		}
#endif

		public static void Start(global::Microsoft.UI.Xaml.ApplicationInitializationCallback callback)
		{
			StartPartial(p =>
			{
				callback(p);
				return null;
			});
		}

		/// <summary>
		/// Boots an <see cref="Application"/> instance when hosting scenarios require returning the created app
		/// (e.g., secondary AssemblyLoadContext projections).
		/// This overload mirrors <see cref="Microsoft.UI.Xaml.Application.Start(ApplicationInitializationCallback)"/>
		/// but allows the callback to return the constructed <see cref="Application"/> so the caller can capture it.
		/// </summary>
		/// <param name="callback">Factory invoked with initialization parameters; must return the created application instance.</param>
		internal static void Start(Func<ApplicationInitializationCallbackParams, Application> callback)
		{
			StartPartial(callback);
		}

		private static partial Application StartPartial(Func<ApplicationInitializationCallbackParams, Application> callback);

		protected virtual void OnLaunched(LaunchActivatedEventArgs args) { }

		/// <summary>
		/// Drives the launch pipeline. Platform hosts report their activation to
		/// <see cref="Microsoft.Windows.AppLifecycle.AppInstance"/> before this runs.
		/// </summary>
		/// <remarks>
		/// <see cref="OnLaunched"/> always receives plain <see cref="ActivationKind.Launch"/> arguments,
		/// matching WinUI, which synthesizes them regardless of how the process was activated. The real
		/// payload is read from <see cref="Microsoft.Windows.AppLifecycle.AppInstance.GetActivatedEventArgs"/>.
		/// </remarks>
		internal void InvokeOnLaunched()
		{
			var appInstance = Microsoft.Windows.AppLifecycle.AppInstance.GetCurrent();

			// OnLaunched should execute only for full apps, not for individual islands.
			if (CoreApplication.IsFullFledgedApp && !WasLaunched)
			{
				try
				{
					OnLaunched(new LaunchActivatedEventArgs(ActivationKind.Launch, GetLaunchArguments(appInstance)));
				}
				catch (Exception e)
				{
					if (!RaiseRecoverableUnhandledException(e))
					{
						throw;
					}
				}
			}

			WasLaunched = true;
			appInstance.NotifyLaunched();
		}

		/// <summary>
		/// The arguments <see cref="OnLaunched"/> reports: those the OS delivered with a Launch
		/// activation when there are any, otherwise the command line.
		/// </summary>
		/// <remarks>
		/// A jump-list or home-screen shortcut arrives as a Launch activation carrying the item's
		/// arguments, on every platform that has one. Reading them from the activation keeps
		/// <see cref="OnLaunched"/> consistent without each host having to plumb them separately.
		/// </remarks>
		private string GetLaunchArguments(Microsoft.Windows.AppLifecycle.AppInstance appInstance)
			=> !_isSecondaryAlcApplication
				&& appInstance.ReportedActivation is { Kind: ExtendedActivationKind.Launch } activation
				&& activation.Data is global::Windows.ApplicationModel.Activation.LaunchActivatedEventArgs launchArgs
				&& !string.IsNullOrEmpty(launchArgs.Arguments)
					? launchArgs.Arguments
					: GetCommandLineArgsWithoutExecutable();

		internal void InitializationCompleted()
		{
			if (_initializationComplete)
			{
				// InitializationCompleted is currently called from NativeApplication.OnActivityStarted
				// and will be called every time the app is put to background then back to foreground.
				// Nothing in this method should really execute twice.
				return;
			}

			SystemThemeHelper.SystemThemeChanged += OnSystemThemeChanged;
#if __SKIA__
			SystemThemeHelper.HighContrastChanged += OnHighContrastChanged;
#endif
			AccentColorHelper.AccentColorChanged += OnAccentColorChanged;

			InitializeTextScaling();

			_initializationComplete = true;


			// Initialize all windows that have been created before the application was initialized.
			// Snapshot: initializing a hosted ALC window removes it from ApplicationHelper.Windows.
			foreach (var window in ApplicationHelper.WindowsInternal.ToArray())
			{
				window.Initialize();
			}
		}

		/// <returns>Whether a handler set <see cref="UnhandledExceptionEventArgs.Handled"/>.</returns>
		internal bool RaiseRecoverableUnhandledException(Exception e)
		{
			var args = new UnhandledExceptionEventArgs(e, false);
			UnhandledException?.Invoke(this, args);
			return args.Handled;
		}

		// An object key, unlike a string, cannot be forged by the code that throws.
		private static readonly object UnhandledExceptionReportedKey = new();

		/// <summary>
		/// Raises <see cref="UnhandledException"/> for the given exception and returns whether a handler marked it
		/// as handled, like WinUI's ErrorHelper::ProcessUnhandledError, which fails fast otherwise.
		/// </summary>
		/// <remarks>
		/// An exception left unhandled is reported only once, so the outer catch sites it unwinds through
		/// do not raise the event again.
		/// </remarks>
		internal bool TryHandleUnhandledException(Exception e)
		{
			if (IsUnhandledExceptionReported(e))
			{
				return false;
			}

			var args = new UnhandledExceptionEventArgs(e, fatal: true);
			UnhandledException?.Invoke(this, args);
			if (!args.Handled)
			{
				MarkUnhandledExceptionReported(e);
			}

			return args.Handled;
		}

		/// <summary>
		/// Raises <see cref="UnhandledException"/> for the given exception. If no handler marks
		/// the event as handled, the exception is re-thrown preserving the original stack trace.
		/// </summary>
		internal void RaiseUnhandledException(Exception e)
		{
			if (!TryHandleUnhandledException(e))
			{
				ExceptionDispatchInfo.Capture(e).Throw();
			}
		}

		internal static bool IsUnhandledExceptionReported(Exception e) => e.Data.Contains(UnhandledExceptionReportedKey);

		internal static void MarkUnhandledExceptionReported(Exception e) => e.Data[UnhandledExceptionReportedKey] = true;

		private void InitializeTextScaling()
		{
			InitializeTextScalingPlatform();

			// Initialize platform subscriptions first, then read the initial value so
			// asynchronously discovered scales cannot be missed during startup.
			Uno.UI.Xaml.Core.CoreServices.Instance.UpdateFontScale(UISettings.GetTextScaleFactorValue());
		}

		partial void InitializeTextScalingPlatform();

		private void OnSystemThemeChanged(object sender, EventArgs e)
		{
			// The OS broadcast routes to FrameworkTheming::OnThemeChanged, which re-reads the system
			// theme/high contrast/accent from the interop and only notifies the core (NotifyThemeChange,
			// walking all roots) when the effective theme actually changed. When the app theme is
			// explicit (m_requestedTheme != None), GetTheme() is unchanged by an OS flip and the change
			// is suppressed — the FrameworkTheming-native form of the old IsThemeSetExplicitly guard.
			//
			// Some platforms piggyback accent color changes on theme change events. Refresh the cached accent
			// first so OnThemeChanged reads the new one; when it changed, OnAccentColorChanged does the update.
			if (!AccentColorHelper.RefreshAccentColor())
			{
				WinUICoreServices.Instance.Theming.OnThemeChanged();
				UISettings.OnColorValuesChanged();
			}
		}

		private void OnAccentColorChanged(object sender, EventArgs e)
		{
			// MUX: CJupiterWindow's UISettings.ColorValuesChanged handler runs CJupiterControl::OnThemeChanged,
			// which reaches FrameworkTheming::OnThemeChanged and rebuilds the accent color resources.
			// Forced like DefaultStyles::RefreshImmersiveColors, as Uno's accent override can change the
			// shades while the accent itself stays the same.
			WinUICoreServices.Instance.Theming.OnThemeChanged(forceUpdate: true);
			UISettings.OnColorValuesChanged();
		}

#if __SKIA__
		private void OnHighContrastChanged(object sender, EventArgs e)
		{
#if UNO_HAS_ENHANCED_LIFECYCLE
			WinUICoreServices.Instance.Theming.OnThemeChanged(forceUpdate: true);
#else
			OnResourcesChanged(ResourceUpdateReason.ThemeResource);
#endif
		}

		private IDisposable WritePhaseEventTrace(int startEventId, int stopEventId)
		{
			if (_trace.IsEnabled)
			{
				return _trace.WriteEventActivity(
					startEventId,
					stopEventId,
					Array.Empty<object>()
				);
			}
			else
			{
				return null;
			}
		}
#endif

		internal void RaiseEnteredBackground(Action onComplete)
		{
			if (!_isInBackground)
			{
				_isInBackground = true;
				var enteredEventArgs = new EnteredBackgroundEventArgs(onComplete);
				CoreApplication.RaiseEnteredBackground(enteredEventArgs);
				var completedSynchronously = enteredEventArgs.DeferralManager.EventRaiseCompleted();

				// Asynchronous suspension is not supported
				if (!completedSynchronously && this.Log().IsEnabled(LogLevel.Warning))
				{
					this.Log().LogWarning(
						"Asynchronous entered background completion is not supported yet. " +
						"Long running operations may be terminated prematurely.");
				}
			}
			else
			{
				onComplete?.Invoke();
			}
		}

		internal void RaiseLeavingBackground(Action onComplete)
		{
			if (_isInBackground)
			{
				_isInBackground = false;
				var leavingEventArgs = new LeavingBackgroundEventArgs(onComplete);
				CoreApplication.RaiseLeavingBackground(leavingEventArgs);
				var completedSynchronously = leavingEventArgs.DeferralManager.EventRaiseCompleted();

				// Asynchronous suspension is not supported
				if (!completedSynchronously && this.Log().IsEnabled(LogLevel.Warning))
				{
					this.Log().LogWarning(
						"Asynchronous leaving background completion is not supported yet. " +
						"Application may resume before the operation completes.");
				}
			}
			else
			{
				onComplete?.Invoke();
			}
		}

		internal void RaiseResuming()
		{
			if (!IsSuspended)
			{
				return;
			}

			CoreApplication.RaiseResuming();
			IsSuspended = false;
		}

		internal void RaiseSuspending()
		{
			if (IsSuspended)
			{
				return;
			}

			var suspendingOperation = new SuspendingOperation(GetSuspendingOffset(), () => IsSuspended = true);
			var suspendingEventArgs = new SuspendingEventArgs(suspendingOperation);

			CoreApplication.RaiseSuspending(suspendingEventArgs);
			var completedSynchronously = suspendingOperation.DeferralManager.EventRaiseCompleted();

			// Asynchronous suspension is not supported on all targets, warn the user
			if (!completedSynchronously && this.Log().IsEnabled(LogLevel.Warning))
			{
				this.Log().LogWarning(
					"This platform does not support asynchronous Suspending deferral. " +
					"Code executed after the of the method called by Suspending may not get executed.");
			}
		}

		/// <summary>
		/// On platforms which don't support asynchronous suspension we indicate that with immediate
		/// deadline and warning in logs.
		/// </summary>
		private DateTimeOffset GetSuspendingOffset() => DateTimeOffset.Now;


		internal void UpdateResourceBindingsForHotReload() => OnResourcesChanged(ResourceUpdateReason.HotReload | ResourceUpdateReason.ThemeResource);

		// MUX Reference: FrameworkTheming::IsBaseThemeChanging (FrameworkTheming.h) — true while a base
		// (app/system) theme switch is being applied, i.e. while FrameworkTheming::OnThemeChanged runs
		// the notify callback with m_isAppThemeChanging/m_isSystemThemeChanging set.
		// CFrameworkElement::RaiseActiveThemeChangedEventIfChanging uses it so an element that has not
		// yet been theme-walked (m_theme == None) still raises ActualThemeChanged on the switch
		// (framework.cpp:3378-3384). Hot reload goes through OnResourcesChanged and never sets it.
		internal static bool IsBaseThemeChanging => WinUICoreServices.Instance.Theming.IsBaseThemeChanging();

		internal void OnRequestedThemeChanged()
		{
			RequestedThemeChanged?.Invoke(this, EventArgs.Empty);

			// Force a full re-notification of the current theme (ApplicationHelper.ReapplyApplicationTheme
			// contract): FrameworkTheming::OnThemeChanged(forceUpdate: true) invokes the notify callback —
			// CCoreServices::NotifyThemeChange — even when nothing changed on any axis.
			WinUICoreServices.Instance.Theming.OnThemeChanged(forceUpdate: true);
		}

		internal event EventHandler RequestedThemeChanged;


		private void OnResourcesChanged(ResourceUpdateReason updateReason)
		{
			try
			{
				// When we change theme, we may update properties and set them with Local precedence
				// with the newly evaluated ThemeResource value.
				// In this case, if we previously had Animation value in effect, we don't want the new Local value to take effect.
				// So, we avoid setting LocalValueNewerThanAnimationsValue
				ModifiedValue.SuppressLocalCanDefeatAnimations();
				DefaultBrushes.ResetDefaultThemeBrushes();
				foreach (var contentRoot in WinUICoreServices.Instance.ContentRootCoordinator.ContentRoots)
				{
					if (GetTreeRoot(contentRoot) is { } root)
					{
						// Update theme bindings in application resources
						Resources?.UpdateThemeBindings(updateReason);

						// Update theme bindings in system resources
						ResourceResolver.UpdateSystemThemeBindings(updateReason);

						// Force-refresh stored per-object theme references through the real theme walk.
						// On enhanced lifecycle OnResourcesChanged only serves hot reload — app/system theme
						// changes flow through FrameworkTheming.OnThemeChanged → CCoreServices.NotifyThemeChange
						// (the single WinUI walk entry) instead.
						if ((updateReason & ResourceUpdateReason.ThemeResource) != 0)
						{
							// Walk each content root with the theme of the application that OWNS it (see
							// GetOwningApplication): the content-root list is process-global, so a secondary
							// ALC app's refresh (e.g. its hot-reload pass) must not bleed its theme onto the
							// host's roots, nor the host theme onto a secondary-owned root.
							var owningApp = (HasSecondaryApps ? GetOwningApplication(contentRoot) : null) ?? this;
							var theme = owningApp.GetEffectiveWalkTheme();
							var forceRefresh = (updateReason & ResourceUpdateReason.HotReload) != 0;
							var rootFe = root as FrameworkElement ?? contentRoot.XamlRoot.Content as FrameworkElement;
							rootFe?.NotifyThemeChanged(theme, forceRefresh);
						}

						PropagateResourcesChanged(root, updateReason);
					}

					// Start from the real root, which may not be a FrameworkElement on some platforms
					View GetTreeRoot(ContentRoot contentRoot)
					{
						View current = contentRoot.XamlRoot.Content;
						var parent = current?.GetVisualTreeParent();
						while (parent != null)
						{
							current = parent;
							parent = current?.GetVisualTreeParent();
						}
						return current;
					}
				}
			}
			finally
			{
				ModifiedValue.ContinueLocalCanDefeatAnimations();
			}
		}

		/// <summary>
		/// Propagate theme changed to <paramref name="instance"/> and its descendants, to have them update any theme bindings.
		/// </summary>
		internal static void PropagateResourcesChanged(object instance, ResourceUpdateReason updateReason)
		{
			// Update ThemeResource references that have changed
			if (instance is FrameworkElement fe)
			{
				// If element has explicit RequestedTheme and this is a theme change,
				// skip it - its subtree is managed by its own theme context and
				// will be updated via NotifyThemeChanged, not by propagation.
				if ((updateReason & ResourceUpdateReason.ThemeResource) != 0 &&
					fe.RequestedTheme != ElementTheme.Default)
				{
					return;
				}

				fe.UpdateThemeBindings(updateReason);
			}

			//Try Panel.Children before ViewGroup.GetChildren - this results in fewer allocations
			if (instance is Controls.Panel p)
			{
				foreach (object o in p.Children)
				{
					PropagateResourcesChanged(o, updateReason);
				}
			}
			else if (instance is ViewGroup g)
			{
				foreach (object o in g.GetChildren())
				{
					PropagateResourcesChanged(o, updateReason);
				}
			}
		}

#if __SKIA__
		private static string GetCommandLineArgsWithoutExecutable()
		{
			// Non-null, not non-empty: a host that reports empty arguments is stating the app was
			// launched with none, which must win over re-reading the command line or the page query.
			// Not consumed, because every Application in the process - including one in a secondary
			// AssemblyLoadContext - must see the same arguments the host reported, rather than falling
			// back to re-reading the raw page query with Uno's activation key still in it.
			if (_argumentsOverride is not null)
			{
				return _argumentsOverride;
			}

			if (OperatingSystem.IsBrowser()) // Skia-WASM
			{
				return Uri.UnescapeDataString(new Uri(WebAssemblyImports.GetLocationHref()).Query.TrimStart('?'));
			}
			else
			{
				var args = Environment.GetCommandLineArgs();
				if (args.Length <= 1)
				{
					return "";
				}

				// The first "argument" is actually application name, needs to be removed.
				// May be wrapped in quotes.

				var executable = args[0];
				var rawCmd = Environment.CommandLine;

				var index = rawCmd.IndexOf(executable, StringComparison.Ordinal);
				if (index == 0)
				{
					rawCmd = rawCmd.Substring(executable.Length);
				}
				else if (index == 1)
				{
					// The executable is wrapped in quotes
					rawCmd = rawCmd.Substring(executable.Length + 2);
				}

				// The whitespace on the start side of Arguments
				// in UWP is trimmed whereas the ending is not.
				return rawCmd.TrimStart();
			}
		}

#nullable enable
		private static bool _startInvoked;

		private static string? _argumentsOverride;

		/// <summary>
		/// Supplies the launch arguments for a host that has to derive them itself. WebAssembly is the
		/// only such host: it reports the page query with Uno's protocol-activation key removed.
		/// </summary>
		internal static void SetArguments(string arguments)
			=> _argumentsOverride = arguments;

		partial void InitializePartial()
		{
			SetCurrentApplication(this);
			SetCurrentLanguage();

			if (!_startInvoked)
			{
				throw new InvalidOperationException("The application must be started using Application.Start first, e.g. Microsoft.UI.Xaml.Application.Start(_ => new App());");
			}

			// WinUI sets DispatcherShutdownMode to OnLastWindowClose when Start is called (see
			// FrameworkApplication::StartDesktop, which sets it *before* invoking the init callback).
			// We mirror that here, in the base ctor that runs during `new App()`, so the default is
			// established before the derived App constructor body runs and can override it.
			// For XAML Islands (no Start call), the field default of OnExplicitShutdown remains.
			_dispatcherShutdownMode = DispatcherShutdownMode.OnLastWindowClose;
		}

		internal IApplicationHost? Host { get; set; }

		private void SetCurrentLanguage()
		{
			if (CultureInfo.CurrentUICulture.IetfLanguageTag == "" &&
				CultureInfo.CurrentUICulture.TwoLetterISOLanguageName == "iv")
			{
				if (!ApplicationLanguages.InvariantCulture)
				{

					try
					{
						// Fallback to English
						var cultureInfo = CultureInfo.CreateSpecificCulture("en");
						CultureInfo.CurrentUICulture = cultureInfo;
						CultureInfo.CurrentCulture = cultureInfo;
						Thread.CurrentThread.CurrentCulture = cultureInfo;
						Thread.CurrentThread.CurrentUICulture = cultureInfo;
					}
					catch (Exception ex)
					{
						this.Log().Error($"Failed to set default culture", ex);
					}
				}
				else
				{
					if (this.Log().IsEnabled(LogLevel.Debug))
					{
						this.Log().Debug("InvariantCulture mode is enabled");
					}
				}
			}
		}

		private static partial Application? StartPartial(Func<ApplicationInitializationCallbackParams, Application?> callback)
		{
			_startInvoked = true;

			// The framework is backend-agnostic and packaged once: it does NOT install a drawing backend. The app
			// entry registers one before Application.Start reaches the first layout/font resolution through
			// DrawingFactory.Current — Uno.UI.Composition.Skia.SkiaBackend.Register() for a Skia build, or
			// Uno.UI.Composition.Drawing.ManagedBackend.Register() for a SkiaSharp-free build. Missing registration
			// surfaces as a clear DrawingFactory.Current "no backend registered" exception.

			SynchronizationContext.SetSynchronizationContext(NativeDispatcher.Main.SynchronizationContext);

			var currentApp = callback(new ApplicationInitializationCallbackParams()) ?? _current;

			if (currentApp is null)
			{
				throw new InvalidOperationException("Application.Start callback must return a non-null Application instance. Ensure your callback returns a valid Application.");
			}

			if (OperatingSystem.IsBrowser())
			{
				if (AssemblyLoadContext.GetLoadContext(currentApp.GetType().Assembly) == AssemblyLoadContext.Default)
				{
					// Ensure the assembly containing Application is not unloaded while running in WASM
					_ = ApplicationData.Current.EnablePersistenceAsync();
				}
				else
				{
					// Secondary ALC uses the primary ALC's ApplicationData, so no need to initialize it again

					if (typeof(Application).Log().IsEnabled(LogLevel.Debug))
					{
						typeof(Application).Log().Debug("Skipping secondary ALC persistence initialization");
					}
				}

				currentApp.PrepareOnLaunched();
			}
			else
			{
				// Other platforms can be synchronous, except iOS that requires
				// the creation of the window to be synchronous to avoid a black screen.
				currentApp.PrepareOnLaunched();
			}

			return currentApp;
		}

		internal Task FontPreloadTask { get; private set; }

		private void PrepareOnLaunched()
		{
			using var _ = WritePhaseEventTrace(TraceProvider.LaunchedStart, TraceProvider.LaunchedStop);
			InitializeSystemTheme();

			InitializationCompleted();
			FontPreloadTask = PreloadFonts();

			// Any activation the process started with has already been pushed to AppInstance by the
			// platform host, which runs before the app exists.
			InvokeOnLaunched();
		}

		private static async Task PreloadFonts()
		{
			try
			{
				var symbolsFontTask = FontFamilyHelper.PreloadAsync(new FontFamily(FeatureConfiguration.Font.SymbolsFont), FontWeights.Normal, FontStretch.Normal, FontStyle.Normal);

				var textFontManifestSuccess = false;
				if (Uri.TryCreate(FeatureConfiguration.Font.DefaultTextFontFamily, UriKind.RelativeOrAbsolute, out var uri))
				{
					try
					{
						textFontManifestSuccess = await FontFamilyHelper.PreloadAllFontsInManifest(uri);
						if (!textFontManifestSuccess)
						{
							typeof(Application).LogDebug()?.Debug($"Failed to load {nameof(FeatureConfiguration.Font.DefaultTextFontFamily)}=[{FeatureConfiguration.Font.DefaultTextFontFamily}] as a font manifest");
						}
					}
					catch (Exception e)
					{
						typeof(Application).LogError()?.Error($"Failed to load {nameof(FeatureConfiguration.Font.DefaultTextFontFamily)}=[{FeatureConfiguration.Font.DefaultTextFontFamily}] as a font manifest", e);
					}
				}
				if (!textFontManifestSuccess)
				{
					try
					{
						textFontManifestSuccess = await FontFamilyHelper.PreloadAsync(new FontFamily(FeatureConfiguration.Font.DefaultTextFontFamily), FontWeights.Normal, FontStretch.Normal, FontStyle.Normal);
						if (!textFontManifestSuccess)
						{
							typeof(Application).LogDebug()?.Debug($"Failed to load {nameof(FeatureConfiguration.Font.DefaultTextFontFamily)}=[{FeatureConfiguration.Font.DefaultTextFontFamily}] as a non-manifest font");
						}
					}
					catch (Exception e)
					{
						typeof(Application).LogError()?.Error($"Failed to load {nameof(FeatureConfiguration.Font.DefaultTextFontFamily)}=[{FeatureConfiguration.Font.DefaultTextFontFamily}] as a non-manifest font", e);
					}
				}

				try
				{
					var symbolsFontSuccess = await symbolsFontTask;
					if (symbolsFontSuccess)
					{
						typeof(Application).LogInfo()?.Info($"Loaded ${nameof(FeatureConfiguration.Font.SymbolsFont)}=[{FeatureConfiguration.Font.SymbolsFont}] successfully");
					}
					else
					{
						typeof(Application).LogError()?.Error($"Failed to load {nameof(FeatureConfiguration.Font.SymbolsFont)}=[{FeatureConfiguration.Font.SymbolsFont}]");
					}
				}
				catch (Exception e)
				{
					typeof(Application).LogError()?.Error($"Failed to load {nameof(FeatureConfiguration.Font.SymbolsFont)}=[{FeatureConfiguration.Font.SymbolsFont}]", e);
				}
			}
			catch (Exception e)
			{
				typeof(Application).LogError()?.Error($"Unexpected error during font preloading", e);
			}
		}
		partial void InitializeTextScalingPlatform()
		{
			global::Windows.UI.ViewManagement.UISettings.ObserveTextScaleFactorChanges();
			global::Windows.UI.ViewManagement.UISettings.TextScaleFactorChangedInternal += (_, _) =>
			{
				CoreServices.Instance.UpdateFontScale(global::Windows.UI.ViewManagement.UISettings.GetTextScaleFactorValue());
			};
		}
#nullable disable
#endif
	}


	internal interface IApplicationEvents
	{
	}
}
