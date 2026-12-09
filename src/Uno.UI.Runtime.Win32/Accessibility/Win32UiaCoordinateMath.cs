namespace Uno.UI.Runtime.Win32;

// Pure conversions between the logical client coordinates of the managed automation API and the physical screen
// pixels UI Automation speaks, kept apart from the HWND calls so Uno.UI.UnitTests can link and test them.
internal static class Win32UiaCoordinateMath
{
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
