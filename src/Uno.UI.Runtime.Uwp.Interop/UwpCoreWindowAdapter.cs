#nullable enable

using System;
using System.Threading.Tasks;
using Windows.ApplicationModel.Core;
using Windows.UI.Core;
using WinRT;

namespace Uno.UI.Runtime.Uwp.Interop;

/// <summary>
/// The real-WinRT side of <see cref="IUwpCoreWindowAdapter"/>. Caches what the host reads so properties are
/// safe from any thread, and raises events on the view thread.
/// </summary>
internal sealed partial class UwpCoreWindowAdapter : IUwpCoreWindowAdapter, IDisposable
{
	private readonly CoreWindow _window;
	private readonly CoreDispatcher _dispatcher;
	private readonly int _viewThreadId;

	public UwpCoreWindowAdapter(CoreWindow window)
	{
		_window = window;
		_dispatcher = window.Dispatcher;
		_viewThreadId = Environment.CurrentManagedThreadId;

		// The projected CoreWindow's native object is an IInspectable, which is the IUnknown DXGI wants.
		CoreWindowUnknown = ((IWinRTObject)window).NativeObject.ThisPtr;

		var bounds = window.Bounds;
		Bounds = new UwpRect(bounds.X, bounds.Y, bounds.Width, bounds.Height);
		VisibleBounds = Bounds;
	}

	/// <summary>Called on the view thread right before the host takes over.</summary>
	internal void Activate(string launchArguments)
	{
		LaunchArguments = launchArguments;
		_window.Activate();

		// TODO (P4): SetDesiredBoundsMode(UseCoreWindow), snapshot display/system/theme state, subscribe to all
		// window, display, lifecycle and input events and forward them.
	}

	public nint CoreWindowUnknown { get; }

	public bool HasThreadAccess => Environment.CurrentManagedThreadId == _viewThreadId;

	public void Post(Action action)
		=> _ = _dispatcher.RunAsync(CoreDispatcherPriority.Normal, () => action());

	public void RunMessageLoop() => _dispatcher.ProcessEvents(CoreProcessEventsOption.ProcessUntilQuit);

	public void ProcessPendingEvents() => _dispatcher.ProcessEvents(CoreProcessEventsOption.ProcessAllIfPresent);

	public void Exit() => CoreApplication.Exit();

	public UwpRect Bounds { get; private set; }

	public UwpRect VisibleBounds { get; private set; }

	public bool IsVisible { get; private set; } = true;

	public bool IsFullScreen => false;

	public bool TryEnterFullScreen() => false;

	public void ExitFullScreen()
	{
	}

	public bool TryResize(double width, double height) => false;

	public void SetTitle(string title)
	{
	}

	public void SetPointerCursor(int? cursorType)
	{
	}

	public void SetPointerCapture() => _window.SetPointerCapture();

	public void ReleasePointerCapture() => _window.ReleasePointerCapture();

	public bool TryShowInputPane() => false;

	public bool TryHideInputPane() => false;

	public double RawPixelsPerViewPixel { get; private set; } = 1.0;

	public float LogicalDpi { get; private set; } = 96f;

	public int ResolutionScale { get; private set; } = 100;

	public uint ScreenWidthInRawPixels { get; private set; }

	public uint ScreenHeightInRawPixels { get; private set; }

	public double? DiagonalSizeInInches { get; private set; }

	public int CurrentOrientation { get; private set; } = 1;

	public string DeviceFamily { get; private set; } = "Windows.Desktop";

	public string DeviceForm { get; private set; } = "";

	public string ApplicationDataRootPath { get; private set; } = "";

	public string LaunchArguments { get; private set; } = "";

	public bool IsDarkTheme { get; private set; }

	public bool IsHighContrast { get; private set; }

	public uint AccentColor { get; private set; } = 0xFF0078D7;

	public double TextScaleFactor { get; private set; } = 1.0;

	public ulong AppMemoryUsage => 0;

	public ulong AppMemoryUsageLimit => 0;

	public Task<bool> LaunchUriAsync(string uri) => Task.FromResult(false);

	public Task<bool> LaunchFileAsync(string path) => Task.FromResult(false);

	public Task<string?> GetClipboardTextAsync() => Task.FromResult<string?>(null);

	public bool TrySetClipboardText(string? text) => false;

#pragma warning disable CS0067 // TODO (P4): raised from the WinRT events
	public event EventHandler? SizeChanged;
	public event EventHandler<UwpActivationState>? Activated;
	public event EventHandler<bool>? VisibilityChanged;
	public event EventHandler? Closed;
	public event EventHandler? DpiChanged;
	public event EventHandler? ThemeChanged;
	public event EventHandler? ClipboardContentChanged;
	public event EventHandler<UwpDeferrableEventArgs>? Suspending;
	public event EventHandler? Resuming;
	public event EventHandler<UwpDeferrableEventArgs>? EnteredBackground;
	public event EventHandler<UwpDeferrableEventArgs>? LeavingBackground;
	public event EventHandler<UwpHandledEventArgs>? BackRequested;
	public event EventHandler<UwpKeyEventArgs>? KeyDown;
	public event EventHandler<UwpKeyEventArgs>? KeyUp;
	public event EventHandler<UwpCharacterReceivedEventArgs>? CharacterReceived;
	public event EventHandler<UwpPointerEventArgs>? PointerChanged;
#pragma warning restore CS0067

	public void Dispose()
	{
		// TODO (P4): unsubscribe from the WinRT events.
	}
}
