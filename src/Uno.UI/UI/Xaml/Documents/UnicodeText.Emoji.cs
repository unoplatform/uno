#nullable enable

using System.Globalization;
using System.Runtime.CompilerServices;
using Microsoft.UI.Xaml.Documents.TextFormatting;
using Uno.UI.Composition.Drawing;

namespace Microsoft.UI.Xaml.Documents;

internal readonly partial struct UnicodeText
{
	private const int VariationSelector15 = 0xFE0E; // text presentation
	private const int VariationSelector16 = 0xFE0F; // emoji presentation
	private const int CombiningEnclosingKeycap = 0x20E3;

	// Any emoji-presentation codepoint resolves the emoji font: asking for the sequence's base instead would get a text
	// font for the bases that default to text (U+2764 HEAVY BLACK HEART), which U+FE0F asks to draw as emoji.
	private const int EmojiFontProbe = 0x1F600;

	// Only an emoji base starts an emoji sequence: an emoji codepoint, or a keycap base (# * 0-9) that U+FE0F or U+20E3
	// follows. Every emoji codepoint is at or above U+00A9, so ASCII text costs one comparison per character.
	[MethodImpl(MethodImplOptions.AggressiveInlining)]
	private static bool StartsEmojiSequence(string text, int index, int codepoint, int codepointLength)
		=> codepoint >= 0xA9
			? NotoFontFallbackService.IsEmojiCodepoint(codepoint)
			: codepoint is '#' or '*' or (>= '0' and <= '9')
				&& index + codepointLength < text.Length
				&& text[index + codepointLength] is (char)VariationSelector16 or (char)CombiningEnclosingKeycap;

	private static bool IsTextDefaultEmojiInEmojiFont(int codepoint, FontDetails font)
		=> NotoFontFallbackService.IsEmojiCodepoint(codepoint)
			&& string.Equals(font.FontHandle.FamilyName, EmojiFallbackData.FontFamily, global::System.StringComparison.Ordinal);

	// Variation selectors only choose a presentation: an emoji font needn't map them (Noto Color Emoji doesn't). It maps the
	// rest of a sequence, U+200D and the tag characters included.
	private static bool HasEveryCodepoint(IFont font, string text, int index, int length)
	{
		for (int i = index, codepointLength; i < index + length; i += codepointLength)
		{
			var current = ReadCodepoint(text, i, out codepointLength);
			if (current is not (>= 0xFE00 and <= 0xFE0F) && !font.ContainsGlyph(current))
			{
				return false;
			}
		}

		return true;
	}

	/// <summary>The number of clusters <see cref="GetEmojiClusterLength"/> has scanned, for tests.</summary>
	internal static int EmojiClusterScansForTests { get; private set; }

	/// <summary>
	/// The length of the extended grapheme cluster at <paramref name="index"/> when it is an emoji sequence the browser's
	/// fallback draws whole, with the font for it in <paramref name="clusterFont"/> (null until that font has loaded), or 0
	/// when the cluster takes the per-codepoint path, as it also does when the font it needs can't load. A cluster is drawn
	/// as a colour emoji when one of its codepoints defaults to emoji presentation (Emoji_Presentation=Yes) or U+FE0F asks for
	/// it, and with a text font that has its base when U+FE0E asks for text. A lone emoji-presentation codepoint the text's
	/// own font has stays in it, as with DirectWrite, and so does a whole sequence it has, unless U+FE0F asks for colour and it has none.
	/// <paramref name="fontPending"/> tells whether that font is still loading, or may come once its host answers.
	/// </summary>
	private static int GetEmojiClusterLength(Inline inline, string text, int index, int codepoint, IFontCacheUpdateListener fontListener, out FontDetails? clusterFont, out bool fontPending)
	{
		EmojiClusterScansForTests++;
		clusterFont = null;
		fontPending = false;
		var hasEmoji = false;
		var defaultsToEmoji = false;
		var asksForEmoji = false;
		var asksForText = false;
		var codepoints = 0;
		var length = StringInfo.GetNextTextElementLength(text, index);
		for (int i = index, codepointLength; i < index + length; i += codepointLength)
		{
			var current = ReadCodepoint(text, i, out codepointLength);
			codepoints++;
			asksForEmoji |= current == VariationSelector16;
			asksForText |= current == VariationSelector15;
			if (NotoFontFallbackService.IsEmojiCodepoint(current))
			{
				hasEmoji = true;
				defaultsToEmoji |= NotoFontFallbackService.IsDefaultEmojiPresentation(current);
			}
		}

		var ownFont = inline.FontInfo.FontHandle;
		if (!hasEmoji || ownFont.ContainsGlyph(codepoint) && (codepoints == 1 || asksForText))
		{
			return 0;
		}

		// The app's own emoji font (one that has every codepoint of the sequence) draws it whole, in colour or monochrome: nothing
		// is fetched. A font without colour, such as a text font with U+2764, still leaves U+FE0F to the emoji font.
		if (!asksForText && (ownFont.HasColorGlyphs || !asksForEmoji) && HasEveryCodepoint(ownFont, text, index, length))
		{
			return length;
		}

		var fontSize = (float)inline.FontSize;
		if (asksForText)
		{
			// A text font that has the base, else the emoji font. The per-codepoint path when the font provider gives neither.
			var textFont = FontDetailsCache.GetTextPresentationFontForCodepoint(codepoint, fontSize, inline.FontWeight, inline.FontStretch, inline.FontStyle);
			clusterFont = TryGetLoadedFont(textFont, ~codepoint, fontListener, out fontPending);
			return LengthInFont(length, clusterFont, fontListener, ref fontPending);
		}

		if (!(asksForEmoji || defaultsToEmoji))
		{
			return 0;
		}

		// Without the emoji font (it failed to load), the per-codepoint path still draws what a text font has.
		var emojiFont = FontDetailsCache.GetFontForCodepoint(EmojiFontProbe, fontSize, inline.FontWeight, inline.FontStretch, inline.FontStyle);
		clusterFont = TryGetLoadedFont(emojiFont, EmojiFontProbe, fontListener, out fontPending);
		return LengthInFont(length, clusterFont, fontListener, ref fontPending);
	}

	// Without the font, the per-codepoint path takes a stand-in, kept unless the font may still come.
	private static int LengthInFont(int length, FontDetails? clusterFont, IFontCacheUpdateListener fontListener, ref bool fontPending)
	{
		if (clusterFont is null && !fontPending)
		{
			fontPending = WaitForFallbackHost(fontListener);
			return 0;
		}

		return length;
	}
}
