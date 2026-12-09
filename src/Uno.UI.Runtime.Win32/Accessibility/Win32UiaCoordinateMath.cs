#nullable enable

using System;
using Microsoft.UI.Xaml.Automation.Provider;

namespace Uno.UI.Runtime.Win32;

// The window's DPI scale and its client origin on the screen, read for each call.
internal readonly record struct Win32UiaClientArea(double Scale, int OriginX, int OriginY);

// Pure conversions between the logical client coordinates of the managed automation API and the physical screen
// pixels UI Automation speaks, kept apart from the HWND calls so Uno.UI.UnitTests can link and test them.
internal static class Win32UiaCoordinateMath
{
	// Every managed text provider answers in root DIPs, the window's logical client space; the bridge maps once.
	internal static double[] GetScreenRects(ITextRangeProvider range, Win32UiaClientArea? client)
	{
		range.GetBoundingRectangles(out var rects);
		return rects is { Length: > 0 } && client is { } area
			? ClientRectsToScreen(rects, area.Scale, area.OriginX, area.OriginY)
			: Array.Empty<double>();
	}

	internal static ITextRangeProvider? RangeFromScreenPoint(ITextProvider provider, double screenX, double screenY, Win32UiaClientArea? client)
	{
		if (client is not { } area)
		{
			return null;
		}

		var (x, y) = ScreenPointToClient(screenX, screenY, area.Scale, area.OriginX, area.OriginY);
		return provider.RangeFromPoint(new Windows.Foundation.Point(x, y));
	}

	internal static double GetScale(uint dpi) => dpi > 0 ? dpi / 96.0 : 1.0;

	// A UIA rect array is flat (left, top, width, height)*; a trailing partial rect is dropped.
	internal static double[] ClientRectsToScreen(double[] rects, double scale, int originX, int originY)
	{
		var result = new double[rects.Length / 4 * 4];
		for (var i = 0; i < result.Length; i += 4)
		{
			result[i] = originX + rects[i] * scale;
			result[i + 1] = originY + rects[i + 1] * scale;
			result[i + 2] = rects[i + 2] * scale;
			result[i + 3] = rects[i + 3] * scale;
		}

		return result;
	}

	internal static (double X, double Y) ScreenPointToClient(double screenX, double screenY, double scale, int originX, int originY)
		=> ((screenX - originX) / scale, (screenY - originY) / scale);
}
