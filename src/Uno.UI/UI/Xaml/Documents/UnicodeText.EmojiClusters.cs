#nullable enable

using System;
using System.Text;
using Microsoft.UI.Xaml.Documents.TextFormatting;
using Uno.UI.Composition.Drawing;
using Windows.UI.Text;

namespace Microsoft.UI.Xaml.Documents;

internal readonly partial struct UnicodeText
{
	// Any color emoji font has one of these. Some monochrome fonts also have the first one.
	private static ReadOnlySpan<int> ColorEmojiProbes => [0x1F600, 0x1F9D1];

	// The cheap test made for every code point: emoji sequences go on with a selector, a joiner, an enclosing keycap, a
	// skin tone, a regional indicator or a tag.
	internal static bool MayStartEmojiCluster(ReadOnlySpan<char> text, int nextIndex)
		=> nextIndex < text.Length && text[nextIndex] is '\uFE0F' or '\u200D' or '\u20E3' or '\uD83C' or '\uDB40';

	/// <summary>
	/// Whether a grapheme cluster is to be drawn as one emoji (UTS #51): an emoji presentation or keycap sequence, a
	/// skin tone, a ZWJ sequence, a flag or a tag sequence.
	/// </summary>
	internal static bool IsEmojiPresentationCluster(ReadOnlySpan<char> cluster)
	{
		Rune.DecodeFromUtf16(cluster, out var first, out var firstLength);

		bool hasEmojiSelector = false, hasKeycap = false, hasSkinTone = false, hasSequence = false;
		foreach (var rune in cluster[firstLength..].EnumerateRunes())
		{
			switch (rune.Value)
			{
				case 0xFE0E:
					return false;
				case 0xFE0F:
					hasEmojiSelector = true;
					break;
				case 0x20E3:
					hasKeycap = true;
					break;
				case >= 0x1F3FB and <= 0x1F3FF:
					hasSkinTone = true;
					break;
				case 0x200D or (>= 0x1F1E6 and <= 0x1F1FF) or (>= 0xE0020 and <= 0xE007F):
					hasSequence = true;
					break;
			}
		}

		return first.Value switch
		{
			// U+FE0F is left out of unqualified keycaps.
			'#' or '*' or (>= '0' and <= '9') => hasKeycap,
			// Joiners, selectors, the keycap, skin tones and tags are never the base of an emoji.
			0x200D or 0x20E3 or (>= 0xFE00 and <= 0xFE0F) or (>= 0x1F3FB and <= 0x1F3FF) or (>= 0xE0000 and <= 0xE007F) => false,
			// Apart from the keycap bases, emoji are ©, ® and code points from ‼ up. Chinese characters are too, and can be
			// followed by a joiner, so a joined sequence starts only with a symbol or a supplementary emoji.
			0xA9 or 0xAE or >= 0x203C => hasEmojiSelector || hasSkinTone
				|| (hasSequence && first.Value is (>= 0x2600 and <= 0x27BF) or (>= 0x1F000 and <= 0x1FAFF)),
			_ => false,
		};
	}

	/// <param name="probedFont">
	/// The color font the first probe found for an earlier cluster of the same inline, which spares looking it up again.
	/// </param>
	/// <returns>The font to draw the whole cluster with, or null to pick a font for each code point.</returns>
	private static FontDetails? GetEmojiClusterFont(
		ReadOnlySpan<char> cluster,
		FontDetails elementFont,
		float fontSize,
		FontWeight fontWeight,
		FontStretch fontStretch,
		FontStyle fontStyle,
		IFontCacheUpdateListener fontListener,
		ref FontDetails? probedFont,
		ref bool fontPending)
	{
		// The element font keeps what it can draw, but U+FE0F asks for color.
		if (CoversCluster(elementFont, cluster) && (!cluster.Contains('\uFE0F') || DrawsInColor(elementFont, cluster)))
		{
			return elementFont;
		}

		// As for other text, the symbols font comes before the installed fonts, if it can draw the emoji in color.
		var symbolsFont = GetSymbolsFont(fontSize, fontWeight, fontStretch, fontStyle, fontListener, out var symbolsPending);
		fontPending |= symbolsPending;
		if (symbolsFont is not null && CoversCluster(symbolsFont, cluster) && DrawsInColor(symbolsFont, cluster))
		{
			return symbolsFont;
		}

		if (probedFont is not null && CoversCluster(probedFont, cluster))
		{
			return probedFont;
		}

		foreach (var probe in ColorEmojiProbes)
		{
			var font = GetProviderFallbackFont(probe, fontSize, fontWeight, fontStretch, fontStyle, fontListener, out var pending);
			fontPending |= pending;
			// Not whether it has this cluster in color: no other font is left that would.
			if (font is not null && font.FontHandle.IsColorGlyph(font.FontHandle.GetGlyphIndex(probe)))
			{
				if (probe == ColorEmojiProbes[0])
				{
					probedFont = font;
				}

				if (CoversCluster(font, cluster))
				{
					return font;
				}
			}
		}

		return null;
	}

	// U+FE0F and U+200D draw nothing, so a font need not map them: Noto Color Emoji has no U+FE0F.
	private static bool CoversCluster(FontDetails font, ReadOnlySpan<char> cluster)
	{
		foreach (var rune in cluster.EnumerateRunes())
		{
			if (rune.Value is not (0xFE0F or 0x200D) && !font.FontHandle.ContainsGlyph(rune.Value))
			{
				return false;
			}
		}

		return true;
	}

	// A color font can have plain glyphs too, so what counts is the glyphs it draws this cluster with.
	private static bool DrawsInColor(FontDetails font, ReadOnlySpan<char> cluster)
	{
		var run = font.FontHandle.Shape(cluster, TextDirection.LeftToRight);
		var hasColor = false;
		for (var i = 0; i < run.Count; i++)
		{
			if (font.FontHandle.IsColorGlyph(run.Glyphs[i]))
			{
				hasColor = true;
			}
			else if (run.Advances[i] > 0)
			{
				// Without an advance it is what is left of a selector or a joiner.
				return false;
			}
		}

		return hasColor;
	}
}
