#nullable enable

using SkiaSharp;
using Uno.UI.Composition.Drawing;

namespace Uno.UI.RuntimeTests.Tests.Windows_UI_Xaml_Media;

[TestClass]
public class Given_SkiaFontFace
{
	[TestMethod]
	public void When_Coverage_Asked_Then_Matches_Typeface()
	{
		// The default typeface, and the fallbacks for Hebrew and Arabic, which it usually lacks.
		var typefaces = new[] { SKTypeface.Default, SKFontManager.Default.MatchCharacter('ש'), SKFontManager.Default.MatchCharacter('م') };
		foreach (var typeface in typefaces)
		{
			if (typeface is null)
			{
				continue;
			}

			using var font = new SKFont(typeface, 14);
			var skiaFont = new SkiaFont(font, new SkiaFontFace(typeface));
			for (var codepoint = 0; codepoint <= 0x10FFFF; codepoint += codepoint < 0x10000 ? 1 : 0x101)
			{
				var expected = font.ContainsGlyph(codepoint);
				// The second answer comes from the coverage the first one probed.
				if (skiaFont.ContainsGlyph(codepoint) != expected || skiaFont.ContainsGlyph(codepoint) != expected)
				{
					Assert.Fail($"U+{codepoint:X4} in {typeface.FamilyName}: the typeface {(expected ? "has" : "lacks")} it.");
				}
			}
		}
	}
}
