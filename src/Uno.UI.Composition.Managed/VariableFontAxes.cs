#nullable enable

using System;
using Windows.UI.Text;

namespace Uno.UI.Composition.Drawing;

/// <summary>
/// Where a font style sits on the OpenType variation axes, with the values WinUI passes to DirectWrite
/// (<c>CreateFontAxisValueArray</c> in DWriteFontAndScriptServices.h). Linked into both font backends, which must
/// land on the same instance of a font.
/// </summary>
internal static class VariableFontAxes
{
	public const uint Weight = 0x77676874; // 'wght'
	public const uint Width = 0x77647468;  // 'wdth'
	public const uint Italic = 0x6974616C; // 'ital'
	public const uint Slant = 0x736C6E74;  // 'slnt'

	/// <summary>
	/// The position for the requested style, clamped to the axis. An axis without a matching font property stays at its
	/// default, including 'opsz', which WinUI sets from the font size.
	/// </summary>
	public static float GetPosition(uint tag, float min, float defaultValue, float max, FontWeight weight, FontStretch stretch, FontStyle style)
	{
		float? position = tag switch
		{
			Weight => weight.Weight,
			Width => ToWidth(stretch),
			Italic => style == FontStyle.Italic ? 1f : 0f,
			// Counter-clockwise degrees, so a forward slant is negative.
			Slant => style switch
			{
				FontStyle.Italic => -12f,
				FontStyle.Oblique => -20f,
				_ => 0f,
			},
			_ => null,
		};
		if (position is not { } target)
		{
			return defaultValue;
		}

		target = Math.Clamp(target, Math.Min(min, max), Math.Max(min, max));
		return Math.Abs(target - defaultValue) < 0.01f ? defaultValue : target;
	}

	public static float ToWidth(FontStretch stretch) => stretch switch
	{
		FontStretch.UltraCondensed => 50f,
		FontStretch.ExtraCondensed => 62.5f,
		FontStretch.Condensed => 75f,
		FontStretch.SemiCondensed => 87.5f,
		FontStretch.SemiExpanded => 112.5f,
		FontStretch.Expanded => 125f,
		FontStretch.ExtraExpanded => 150f,
		FontStretch.UltraExpanded => 200f,
		_ => 100f, // Normal / Undefined
	};
}
