#nullable enable

using System.Collections.Generic;
using Windows.Graphics;

namespace Microsoft.UI.Windowing;

internal interface IDisplayAreaExtension
{
	DisplayArea? GetPrimary();

	IReadOnlyList<DisplayArea> FindAll();

	DisplayArea? GetFromWindow(AppWindow? window, DisplayAreaFallback fallback);

	DisplayArea? GetFromPoint(PointInt32 point, DisplayAreaFallback fallback);

	DisplayArea? GetFromRect(RectInt32 rect, DisplayAreaFallback fallback);

	DisplayArea? GetFromDisplayId(DisplayId displayId);
}
