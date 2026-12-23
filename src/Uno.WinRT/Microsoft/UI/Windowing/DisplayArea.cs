#nullable enable

using System.Collections.Generic;
using Uno.Foundation.Extensibility;
using Windows.Foundation.Metadata;
using Windows.Graphics;

namespace Microsoft.UI.Windowing;

/// <summary>
/// Represents an area on a display that is available for hosting windows.
/// </summary>
public partial class DisplayArea
{
	internal DisplayArea(DisplayId displayId, bool isPrimary, RectInt32 outerBounds, RectInt32 workArea)
	{
		DisplayId = displayId;
		IsPrimary = isPrimary;
		OuterBounds = outerBounds;
		WorkArea = workArea;
	}

	/// <summary>
	/// Gets the primary display area.
	/// </summary>
	public static DisplayArea? Primary => GetExtension(nameof(Primary)).GetPrimary();

	/// <summary>
	/// Gets the identifier of the display.
	/// </summary>
	public DisplayId DisplayId { get; }

	/// <summary>
	/// Gets a value that indicates whether this is the primary display area.
	/// </summary>
	public bool IsPrimary { get; }

	/// <summary>
	/// Gets the bounds of the whole display area in screen coordinates.
	/// </summary>
	public RectInt32 OuterBounds { get; }

	/// <summary>
	/// Gets the bounds left for windows, without the taskbar, in screen coordinates.
	/// </summary>
	public RectInt32 WorkArea { get; }

	/// <summary>
	/// Gets all display areas.
	/// </summary>
	public static IReadOnlyList<DisplayArea> FindAll() => GetExtension("FindAll()").FindAll();

	/// <summary>
	/// Gets the display area that shows most of a window.
	/// </summary>
	/// <param name="windowId">The identifier of the window.</param>
	/// <param name="displayAreaFallback">The display area to use when the window is on none.</param>
	public static DisplayArea? GetFromWindowId(WindowId windowId, DisplayAreaFallback displayAreaFallback)
		=> GetExtension("GetFromWindowId(WindowId windowId, DisplayAreaFallback displayAreaFallback)").GetFromWindow(AppWindow.GetFromWindowId(windowId), displayAreaFallback);

	/// <summary>
	/// Gets the display area that contains a point.
	/// </summary>
	/// <param name="point">The point in screen coordinates.</param>
	/// <param name="displayAreaFallback">The display area to use when the point is on none.</param>
	public static DisplayArea? GetFromPoint(PointInt32 point, DisplayAreaFallback displayAreaFallback)
		=> GetExtension("GetFromPoint(PointInt32 point, DisplayAreaFallback displayAreaFallback)").GetFromPoint(point, displayAreaFallback);

	/// <summary>
	/// Gets the display area that shows most of a rectangle.
	/// </summary>
	/// <param name="rect">The rectangle in screen coordinates.</param>
	/// <param name="displayAreaFallback">The display area to use when the rectangle is on none.</param>
	public static DisplayArea? GetFromRect(RectInt32 rect, DisplayAreaFallback displayAreaFallback)
		=> GetExtension("GetFromRect(RectInt32 rect, DisplayAreaFallback displayAreaFallback)").GetFromRect(rect, displayAreaFallback);

	/// <summary>
	/// Gets the display area of a display.
	/// </summary>
	/// <param name="displayId">The identifier of the display.</param>
	public static DisplayArea? GetFromDisplayId(DisplayId displayId)
		=> GetExtension("GetFromDisplayId(DisplayId displayId)").GetFromDisplayId(displayId);

	private static IDisplayAreaExtension GetExtension(string member)
		=> ApiExtensibility.CreateInstance<IDisplayAreaExtension>(typeof(DisplayArea), out var extension)
			? extension
			: throw ApiInformation.CreateNotImplementedException("Microsoft.UI.Windowing.DisplayArea", member);
}
