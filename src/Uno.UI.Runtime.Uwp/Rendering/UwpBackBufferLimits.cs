#nullable enable

using System;

namespace Uno.UI.Runtime.Uwp.Rendering;

/// <summary>
/// Caps the software back buffer at 1920x1080 so CPU rasterization stays bounded on a 4K screen; DXGI stretches
/// the smaller buffer to the window. The cap is uniform, so the aspect ratio is kept.
/// </summary>
internal static class UwpBackBufferLimits
{
	internal const int MaxWidth = 1920;
	internal const int MaxHeight = 1080;

	/// <summary>
	/// The factor (at most 1) to apply to the rasterization scale so a window of
	/// <paramref name="physicalWidth"/> x <paramref name="physicalHeight"/> pixels renders within the cap.
	/// </summary>
	internal static double GetScaleCap(double physicalWidth, double physicalHeight)
	{
		if (!(physicalWidth > 0) || !(physicalHeight > 0))
		{
			return 1.0;
		}

		return Math.Min(1.0, Math.Min(MaxWidth / physicalWidth, MaxHeight / physicalHeight));
	}

	internal static bool Exceeds(int width, int height) => width > MaxWidth || height > MaxHeight;
}
