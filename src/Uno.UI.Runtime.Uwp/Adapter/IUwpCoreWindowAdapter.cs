#nullable enable

using System;
using System.Threading.Tasks;

namespace Uno.UI.Runtime.Uwp;

/// <summary>
/// The only bridge between the Uno host and the real UWP <c>CoreApplication</c>/<c>CoreWindow</c>.
/// It uses BCL types only, so the host never compiles against the WinRT projections, whose type names
/// clash with Uno's own <c>Windows.*</c> types.
/// </summary>
/// <remarks>
/// Threading contract:
/// <list type="bullet">
/// <item>Properties are cached snapshots, safe to read from any thread (the render thread included).</item>
/// <item>Events are raised on the view (UI) thread, after the cached properties have been updated.</item>
/// <item>Methods must be called on the view thread unless their docs say otherwise.</item>
/// </list>
/// Coordinates and sizes are in UWP view pixels (DIPs as the system sees them, i.e. physical pixels
/// divided by <see cref="RawPixelsPerViewPixel"/>), unless their name says "raw" or "pixels".
/// </remarks>
public interface IUwpCoreWindowAdapter
{
	// Window and dispatcher

	/// <summary>
	/// The <c>CoreWindow</c> as a borrowed <c>IUnknown*</c>, for <c>IDXGIFactory2.CreateSwapChainForCoreWindow</c>.
	/// Valid until <see cref="Closed"/>. Call <c>AddRef</c> to keep it longer.
	/// </summary>
	nint CoreWindowUnknown { get; }

	/// <summary>
	/// An <c>ISwapChainPanelNative*</c> for renderers that present through a XAML <c>SwapChainPanel</c> (wgpu's DX12
	/// backend). The composition swap chain it receives is shown in the window through Windows.UI.Composition, on the
	/// view thread. Owned by the adapter; the same panel on every call. Any thread.
	/// </summary>
	nint CreateCompositionSwapChainPanel();

	/// <summary>Whether the calling thread is the view thread. Any thread.</summary>
	bool HasThreadAccess { get; }

	/// <summary>Queues <paramref name="action"/> on the view thread at normal priority. Any thread.</summary>
	void Post(Action action);

	/// <summary>Pumps the view's events until the window closes or <see cref="Exit"/> is called.</summary>
	void RunMessageLoop();

	/// <summary>Dispatches the events already queued, without waiting for new ones.</summary>
	void ProcessPendingEvents();

	/// <summary>Terminates the app (<c>CoreApplication.Exit</c>). Any thread.</summary>
	void Exit();

	/// <summary>The window bounds (<c>CoreWindow.Bounds</c>).</summary>
	UwpRect Bounds { get; }

	/// <summary>The visible bounds (<c>ApplicationView.VisibleBounds</c>). No TV safe area is applied here.</summary>
	UwpRect VisibleBounds { get; }

	bool IsVisible { get; }

	bool IsFullScreen { get; }

	bool TryEnterFullScreen();

	void ExitFullScreen();

	/// <summary><c>ApplicationView.TryResizeView</c>, in view pixels.</summary>
	bool TryResize(double width, double height);

	/// <summary><c>ApplicationView.Title</c>.</summary>
	void SetTitle(string title);

	/// <summary>Sets <c>CoreWindow.PointerCursor</c>. <paramref name="cursorType"/> is a <c>CoreCursorType</c> value; <see langword="null"/> hides the cursor.</summary>
	void SetPointerCursor(int? cursorType);

	void SetPointerCapture();

	void ReleasePointerCapture();

	bool TryShowInputPane();

	bool TryHideInputPane();

	// Display

	/// <summary><c>DisplayInformation.RawPixelsPerViewPixel</c> (1.0 on Xbox for a non-XAML view).</summary>
	double RawPixelsPerViewPixel { get; }

	float LogicalDpi { get; }

	/// <summary><c>DisplayInformation.ResolutionScale</c> as a percentage (100, 125, ...).</summary>
	int ResolutionScale { get; }

	uint ScreenWidthInRawPixels { get; }

	uint ScreenHeightInRawPixels { get; }

	double? DiagonalSizeInInches { get; }

	/// <summary><c>DisplayInformation.CurrentOrientation</c> as its <c>DisplayOrientations</c> value.</summary>
	int CurrentOrientation { get; }

	// System

	/// <summary><c>AnalyticsInfo.VersionInfo.DeviceFamily</c>, e.g. <c>Windows.Desktop</c> or <c>Windows.Xbox</c>.</summary>
	string DeviceFamily { get; }

	/// <summary><c>AnalyticsInfo.DeviceForm</c>, e.g. <c>Desktop</c> or <c>Xbox One</c>.</summary>
	string DeviceForm { get; }

	/// <summary>
	/// The parent folder of <c>ApplicationData.Current.LocalFolder</c>, which also holds <c>TempState</c>,
	/// <c>LocalCache</c> and <c>RoamingState</c>.
	/// </summary>
	string ApplicationDataRootPath { get; }

	/// <summary>The arguments of the launch activation (<c>LaunchActivatedEventArgs.Arguments</c>), or empty.</summary>
	string LaunchArguments { get; }

	bool IsDarkTheme { get; }

	bool IsHighContrast { get; }

	/// <summary>The system accent color as <c>0xAARRGGBB</c>.</summary>
	uint AccentColor { get; }

	double TextScaleFactor { get; }

	/// <summary><c>MemoryManager.AppMemoryUsage</c>, in bytes.</summary>
	ulong AppMemoryUsage { get; }

	/// <summary><c>MemoryManager.AppMemoryUsageLimit</c>, in bytes.</summary>
	ulong AppMemoryUsageLimit { get; }

	/// <summary><c>Launcher.LaunchUriAsync</c>. Any thread.</summary>
	Task<bool> LaunchUriAsync(string uri);

	/// <summary><c>Launcher.LaunchFileAsync</c> for a file path the app can access. Any thread.</summary>
	Task<bool> LaunchFileAsync(string path);

	/// <summary>Reads text from the system clipboard, or <see langword="null"/> when it holds none.</summary>
	Task<string?> GetClipboardTextAsync();

	/// <summary>Puts text on the system clipboard (<see langword="null"/> clears it).</summary>
	bool TrySetClipboardText(string? text);

	// Window events

	/// <summary>The window was resized; read <see cref="Bounds"/> and <see cref="VisibleBounds"/>.</summary>
	event EventHandler? SizeChanged;

	event EventHandler<UwpActivationState>? Activated;

	event EventHandler<bool>? VisibilityChanged;

	event EventHandler? Closed;

	/// <summary>Any display property changed: DPI, scale, orientation or screen size.</summary>
	event EventHandler? DpiChanged;

	/// <summary>The theme, high contrast, accent color or text scale changed.</summary>
	event EventHandler? ThemeChanged;

	event EventHandler? ClipboardContentChanged;

	// App lifecycle events

	event EventHandler<UwpDeferrableEventArgs>? Suspending;

	event EventHandler? Resuming;

	event EventHandler<UwpDeferrableEventArgs>? EnteredBackground;

	event EventHandler<UwpDeferrableEventArgs>? LeavingBackground;

	/// <summary><c>SystemNavigationManager.BackRequested</c> (e.g. the gamepad B button when unhandled as a key).</summary>
	event EventHandler<UwpHandledEventArgs>? BackRequested;

	// Input events

	/// <summary>
	/// A key went down, gamepad buttons included (as <c>VirtualKey.Gamepad*</c>). For a key that types a
	/// character, <see cref="CharacterReceived"/> follows separately.
	/// </summary>
	event EventHandler<UwpKeyEventArgs>? KeyDown;

	event EventHandler<UwpKeyEventArgs>? KeyUp;

	event EventHandler<UwpCharacterReceivedEventArgs>? CharacterReceived;

	event EventHandler<UwpPointerEventArgs>? PointerChanged;
}
