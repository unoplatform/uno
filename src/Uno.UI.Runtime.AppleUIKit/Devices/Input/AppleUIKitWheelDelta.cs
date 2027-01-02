#nullable enable

using System;

namespace Uno.UI.Runtime.AppleUIKit;

/// <summary>
/// Converts a UIKit scroll translation to a WinUI mouse wheel delta.
/// </summary>
internal static class AppleUIKitWheelDelta
{
	// Keeps a mostly vertical scroll vertical when the fingers drift sideways.
	private const double HorizontalDominance = 1.5;

	/// <remarks>
	/// UIKit already applies the user's scroll direction, so the translation is the one of the content: down is a
	/// scroll up (positive in WinUI), right is a scroll left (negative in WinUI).
	/// </remarks>
	public static (int Delta, bool IsHorizontal) FromTranslation(double x, double y, bool isReversed)
	{
		var isHorizontal = Math.Abs(x) > Math.Abs(y) * HorizontalDominance;
		var delta = (int)Math.Round(isHorizontal ? -x : y);

		return (isReversed ? -delta : delta, isHorizontal);
	}
}
