using System;
using System.Threading;
using Uno.Extensions.ApplicationModel.Core;
using Uno.Foundation.Extensibility;
using Uno.Foundation.Logging;
using Uno.UI.Dispatching;
using Uno.UI.Hosting;
using Uno.UI.Xaml.Controls;
using Uno.UI.Runtime.Linux.FrameBuffer.UI;
using Microsoft.UI.Xaml;
using Uno.Helpers;
using WUX = Microsoft.UI.Xaml;
using System.Threading.Tasks;
using Windows.Graphics.Display;
using Windows.System.Profile.Internal;

namespace Uno.UI.Runtime.Linux.FrameBuffer
{
	public class FrameBufferHost : UnoPlatformHost, IApplicationHost, IXamlRootHost, IDisposable
	{
		[ThreadStatic]
		private static bool _isDispatcherThread = false;

		private readonly EventLoop _eventLoop;
		private readonly CoreApplicationExtension? _coreApplicationExtension;

		private Func<Application> _appBuilder;
		private FrameBufferRenderer? _renderer;

		// Read by the CompositionTarget the first time it needs a backend.
		private Uno.UI.Composition.Drawing.IDrawingFactory? _drawingFactory;
		Uno.UI.Composition.Drawing.IDrawingFactory? IXamlRootHost.Renderer => _drawingFactory;
		private Thread? _consoleInterceptionThread;
		private ManualResetEvent _terminationGate = new(false);
		private readonly FramebufferHostBuilder _hostBuilder;
		private int _ttyRestored;

		/// <summary>
		/// Creates a host for a Uno Skia FrameBuffer application.
		/// </summary>
		/// <param name="appBuilder">App builder.</param>
		/// <remarks>
		/// Environment.CommandLine is used to fill LaunchEventArgs.Arguments.
		/// </remarks>
		public FrameBufferHost(Func<WUX.Application> appBuilder) : this(appBuilder, new FramebufferHostBuilder())
		{
		}

		internal FrameBufferHost(Func<WUX.Application> appBuilder, FramebufferHostBuilder builder)
		{
			_appBuilder = appBuilder;
			_hostBuilder = builder;

			_eventLoop = new EventLoop();
			_coreApplicationExtension = new CoreApplicationExtension(_terminationGate);

			builder.AttachHost(this);
		}

		// Called by the setter FramebufferHostBuilder.Orientation hands out, with an already validated value.
		internal void SetOrientation(DisplayOrientations orientation)
		{
			if (_isDispatcherThread)
			{
				ApplyOrientation(orientation);
			}
			else
			{
				_eventLoop.Schedule(() => ApplyOrientation(orientation));
			}
		}

		// Runs on the event loop, so it is ordered against InnerInitialize: before it, the value is what the window
		// starts with; after, the window rotates.
		private void ApplyOrientation(DisplayOrientations orientation)
		{
			if (FrameBufferWindowWrapper.InstanceOrNull is { } window)
			{
				window.SetOrientation(orientation);
			}
			else
			{
				_hostBuilder.Orientation(orientation);
			}
		}

		/// <summary>
		/// Provides a display scale to override framebuffer default scale
		/// </summary>
		/// <remarks>This value can be overriden by the UNO_DISPLAY_SCALE_OVERRIDE environment variable</remarks>
		public float? DisplayScale { get; set; }

		protected override void Initialize()
		{
			StartConsoleInterception();
			RegisterExitHandlers();

			_eventLoop.Schedule(InnerInitialize);
		}

		protected override Task RunLoop()
		{
			_terminationGate.WaitOne();

			if (this.Log().IsEnabled(LogLevel.Debug))
			{
				this.Log().Debug($"Application is exiting");
			}

			RestoreTty();

			return Task.CompletedTask;
		}

		private void RegisterExitHandlers()
		{
			// Normal process exit (including after RunLoop returns).
			AppDomain.CurrentDomain.ProcessExit += (_, _) => RestoreTty();

			// Ctrl+C / SIGINT: let the default behavior terminate the process,
			// but restore the tty first so the CLI prompt reappears.
			Console.CancelKeyPress += (_, _) => RestoreTty();
		}

		private void RestoreTty()
		{
			// Guard against concurrent invocations (RunLoop + ProcessExit + CancelKeyPress).
			if (Interlocked.Exchange(ref _ttyRestored, 1) != 0)
			{
				return;
			}

			try
			{
				_renderer?.Dispose();
			}
			catch (Exception e)
			{
				this.LogDebug()?.Debug($"Failed to dispose renderer on exit: {e.Message}");
			}

			try
			{
				// Show the caret again (we hid it in StartConsoleInterception).
				Console.Write("\u001b[?25h");
			}
			catch
			{
			}
		}

		private void StartConsoleInterception()
		{
			// ANSI escape sequence to hide the blinking caret
			Console.WriteLine("\u001b[?25l");

			// Only use the keyboard interception if the input is not redirected, to support
			// starting the app without a pty.
			if (!Console.IsInputRedirected && Console.KeyAvailable)
			{
				_consoleInterceptionThread = new(() =>
				{
					// Loop until Application.Current.Exit() is invoked
					while (!_coreApplicationExtension!.ExitRequested)
					{
						// Read the console keys without showing them on screen.
						// The keyboard input is handled by libinput.
						Console.ReadKey(true);
					}

					// The process asked to exit
					_terminationGate.Set();
				});

				// The thread must not block the process from exiting
				_consoleInterceptionThread.IsBackground = true;

				_consoleInterceptionThread.Start();
			}
			else
			{
				if (this.Log().IsEnabled(LogLevel.Debug))
				{
					this.Log().Debug($"Console input is redirected, skipping input interception");
				}
			}
		}

		private void InnerInitialize()
		{
			_isDispatcherThread = true;
			FrameBufferWindowWrapper.Init(_hostBuilder.DisplayOrientation);
			var keyboardSource = new FrameBufferKeyboardInputSource(this, _hostBuilder.KeymapParams);

			ApiExtensibility.Register(typeof(INativeWindowFactoryExtension), o => new NativeWindowFactoryExtension(this));
			ApiExtensibility.Register(typeof(Uno.ApplicationModel.Core.ICoreApplicationExtension), o => _coreApplicationExtension!);
			ApiExtensibility.Register<IXamlRootHost>(typeof(Windows.UI.Core.IUnoCorePointerInputSource), o => { FrameBufferPointerInputSource.Instance.SetHost(o); return FrameBufferPointerInputSource.Instance; });
			ApiExtensibility.Register<IXamlRootHost>(typeof(Windows.UI.Core.IUnoKeyboardInputSource), o => keyboardSource);
			ApiExtensibility.Register(typeof(Windows.UI.ViewManagement.IApplicationViewExtension), o => new ApplicationViewExtension(o));
			ApiExtensibility.Register(typeof(Windows.Graphics.Display.IDisplayInformationExtension), o => new DisplayInformationExtension(o, DisplayScale));
			ApiExtensibility.Register(typeof(Uno.ApplicationModel.DataTransfer.IClipboardExtension), o => new LocalClipboardExtension());
			ApiExtensibility.Register(typeof(IAnalyticsInfoExtension), _ => LinuxAnalyticsInfoExtension.Instance);

			void Dispatch(System.Action d, NativeDispatcherPriority p)
				=> _eventLoop.Schedule(d);

			void CreateApp(ApplicationInitializationCallbackParams _)
			{
				var app = _appBuilder();
				app.Host = this;

				// Force the first render once the app has been setup
				Dispatch(() => _renderer.InvalidateRender(), NativeDispatcherPriority.High);
			}

			Windows.UI.Core.CoreDispatcher.DispatchOverride = Dispatch;
			Windows.UI.Core.CoreDispatcher.HasThreadAccessOverride = () => _isDispatcherThread;

			FrameBufferPointerInputSource.Instance.IsMouseWheelReversed = _hostBuilder.IsMouseWheelReversed;
			FrameBufferInputProvider.Instance.Initialize();

			var drmInitOptions = new DRMRenderer.DRMInitOptions(_hostBuilder.DRMCardPath, _hostBuilder.DRMConnectorChooser, _hostBuilder.GBMSurfaceColorFormat);
			var mouseIndicatorOptions = new FrameBufferRenderer.MouseIndicatorOptions(_hostBuilder.ShowMouseCursor, _hostBuilder.MouseCursorRadius, _hostBuilder.MouseCursorColor);
			if (_hostBuilder.UseDRM ?? false)
			{
				_renderer = new DRMRenderer(this, drmInitOptions, mouseIndicatorOptions);
			}
			else if (_hostBuilder.UseDRM is null)
			{
				try
				{
					_renderer = new DRMRenderer(this, drmInitOptions, mouseIndicatorOptions);
				}
				catch (Exception e)
				{
					this.LogError()?.Error("Failed to create an OpenGLES context, falling back to software rendering", e);
					_renderer = CreateSoftwareRenderer(mouseIndicatorOptions);
				}
			}
			else
			{
				_renderer = CreateSoftwareRenderer(mouseIndicatorOptions);
			}

			// The FrameBuffer host names no backend: the DRM-vs-fbdev choice is the GPU-init and FrameBufferRenderer owns the frame loop, so the negotiated context only names the kind.
			var kind = _renderer is SoftwareRenderer
				? global::Uno.UI.Composition.Drawing.GraphicsContextKind.Software
				: global::Uno.UI.Composition.Drawing.GraphicsContextKind.OpenGLES;
			global::Uno.UI.Composition.Drawing.GraphicsRegistry.ContextFactory =
				k => System.Threading.Tasks.Task.FromResult<global::Uno.UI.Composition.Drawing.ISwapChain?>(
					k == kind ? new FrameBufferGraphicsContext(kind) : null);
			var init = global::Uno.UI.Composition.Drawing.GraphicsRegistry.Initialize();
			_renderer.SetSwapChain(init.Context);
			_drawingFactory = init.Renderer;
			_renderer.SetRenderer(init.Renderer);
			Microsoft.UI.Composition.Compositor.GetSharedCompositor().IsSoftwareRenderer =
				init.Context.Kind == global::Uno.UI.Composition.Drawing.GraphicsContextKind.Software;

			WUX.Application.Start(CreateApp);
		}

		private SoftwareRenderer CreateSoftwareRenderer(FrameBufferRenderer.MouseIndicatorOptions mouseIndicatorOptions)
		{
			try
			{
				return new SoftwareRenderer(this, mouseIndicatorOptions);
			}
			catch (Exception e)
			{
				var fbPath = Environment.GetEnvironmentVariable("FRAMEBUFFER") ?? "/dev/fb0";
				var message =
					$"The Linux framebuffer host failed to initialize the software renderer. " +
					$"Ensure the framebuffer device '{fbPath}' exists and that the current user has read/write access to it " +
					$"(e.g. is a member of the 'video' group). " +
					$"Set the FRAMEBUFFER environment variable to point at a different device if needed.";
				this.LogError()?.Error(message, e);
				throw new InvalidOperationException(message, e);
			}
		}

		void IXamlRootHost.InvalidateRender() => _renderer?.InvalidateRender();

		WUX.UIElement? IXamlRootHost.RootElement => FrameBufferWindowWrapper.Instance.Window?.RootElement;

		public void Dispose()
		{
		}
	}
}
