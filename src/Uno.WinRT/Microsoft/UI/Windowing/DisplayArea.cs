#if __SKIA__
// The generated stub in Graphics/Generated/... is compiled out for __SKIA__; this partial is the Skia implementation.
#nullable enable
using System;
using System.Collections.Generic;
using Windows.Graphics;
using Windows.Graphics.Display;

namespace Microsoft.UI.Windowing;

/// <summary>
/// The area of a display, as far as a Skia desktop backend can describe it: one logical display per process, sized
/// from <see cref="DisplayInformation"/>'s raw pixel dimensions.
/// </summary>
/// <remarks>
/// WinUI enumerates monitors per window. Uno's Skia heads (X11, Win32, macOS, Wasm) expose a single primary display
/// through <see cref="DisplayInformation"/>, so every query resolves to that one area. The work area equals the
/// outer bounds because the platform-neutral layer has no taskbar/dock inset; callers that center windows on the
/// work area therefore center on the full screen. When a head grows real multi-monitor support, replace
/// <see cref="FindAll"/> and the point lookup — the object model above them does not change.
/// </remarks>
public partial class DisplayArea
{
	private static DisplayArea? _primary;

	private readonly RectInt32 _outerBounds;
	private readonly RectInt32 _workArea;
	private readonly DisplayId _displayId;
	private readonly bool _isPrimary;


	private DisplayArea(RectInt32 outerBounds, RectInt32 workArea, DisplayId displayId, bool isPrimary)
	{
		_outerBounds = outerBounds;
		_workArea = workArea;
		_displayId = displayId;
		_isPrimary = isPrimary;
	}


	public static DisplayArea Primary => _primary ??= CreatePrimary();


	public DisplayId DisplayId => _displayId;


	public bool IsPrimary => _isPrimary;


	public RectInt32 OuterBounds => _outerBounds;


	public RectInt32 WorkArea => _workArea;


	public static DisplayArea GetFromWindowId(WindowId windowId, DisplayAreaFallback displayAreaFallback)
	{
		if (AppWindow.TryGetFromWindowId(windowId, out var appWindow))
		{
			var position = appWindow.Position;
			var size = appWindow.Size;
			return GetFromPoint(new PointInt32(position.X + (size.Width / 2), position.Y + (size.Height / 2)), displayAreaFallback);
		}

		return ApplyFallback(displayAreaFallback);
	}


	public static DisplayArea GetFromPoint(PointInt32 point, DisplayAreaFallback displayAreaFallback)
	{
		// Single logical display: every point is on it.
		return _primary ??= CreatePrimary();
	}


	public static DisplayArea GetFromRect(RectInt32 rect, DisplayAreaFallback displayAreaFallback)
		=> GetFromPoint(new PointInt32(rect.X + (rect.Width / 2), rect.Y + (rect.Height / 2)), displayAreaFallback);


	public static DisplayArea GetFromDisplayId(DisplayId displayId)
		=> Primary;


	public static IReadOnlyList<DisplayArea> FindAll()
		=> new[] { Primary };


	public static DisplayAreaWatcher CreateWatcher()
		=> throw new NotImplementedException("Microsoft.UI.Windowing.DisplayArea.CreateWatcher is not implemented on this platform.");


	private static DisplayArea ApplyFallback(DisplayAreaFallback fallback) => fallback switch
	{
		DisplayAreaFallback.None => throw new ArgumentException("The window does not belong to any display and no fallback was requested.", nameof(fallback)),
		_ => Primary,
	};


	private static DisplayArea CreatePrimary()
	{
		// GetForCurrentView is banned internally (it needs a XamlRoot); the window-scoped factory is the supported path.
		var displayInformation = DisplayInformation.GetOrCreateForWindowId(AppWindow.MainWindowId);
		// DisplayArea bounds are in raw pixels, which is what DisplayInformation reports here.
		int width = (int)displayInformation.ScreenWidthInRawPixels;
		int height = (int)displayInformation.ScreenHeightInRawPixels;
		var bounds = new RectInt32(0, 0, width, height);
		return new DisplayArea(bounds, bounds, new DisplayId(1), isPrimary: true);
	}
}
#endif
