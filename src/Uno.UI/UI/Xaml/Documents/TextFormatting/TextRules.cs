#nullable enable

namespace Microsoft.UI.Xaml.Documents.TextFormatting;

/// <summary>
/// The rules that decide how a <see cref="Controls.TextBlock"/> lays out and reports its text, measured on WinUI, in one
/// place for the engine and the element to share.
/// </summary>
internal static class TextRules
{
	/// <summary>
	/// Whether the line the available height cuts through is kept: laid out, drawn and clipped by the element. Without
	/// trimming the layout ends after that line (a line is kept while its top is within the height); with trimming it
	/// ends after the last whole line. MUX Reference ParagraphNode.cpp, ParagraphNode::MeasureCore.
	/// </summary>
	internal static bool KeepsCutLine(TextTrimming trimming) => trimming == TextTrimming.None;

	/// <summary>
	/// Whether a TextBlock's text is trimmed: an ellipsis on any line, Clip cutting the widest line, MaxLines dropping text, or
	/// trimming ending the layout before the text's end. A line the available height cuts without trimming is clipped, not
	/// trimmed. The same rule holds however the block was filled; WinUI answers differently for <c>Text</c> and for inlines
	/// (microsoft/microsoft-ui-xaml#12973).
	/// </summary>
	/// <param name="arrangedWidth">The width the text is arranged in, padding excluded.</param>
	/// <param name="owner">The element, for its layout rounding of the Clip comparison.</param>
	internal static bool IsTrimmed(IParsedText text, TextTrimming trimming, double arrangedWidth, UIElement owner)
	{
		if (text.DroppedByMaxLines)
		{
			return true;
		}

		switch (trimming)
		{
			case TextTrimming.None:
				return false;
			case TextTrimming.Clip:
				if (ClipCutsLine(text, arrangedWidth, owner))
				{
					return true;
				}
				break;
			default:
				if (text.HasEllipsis)
				{
					return true;
				}
				break;
		}

		return !text.KeepsWholeText;
	}

	/// <summary>Whether <c>TextTrimming.Clip</c> cuts the widest line at the arranged width, padding excluded.</summary>
	internal static bool ClipCutsLine(IParsedText text, double arrangedWidth, UIElement owner)
		=> ClipCutsLine(text, arrangedWidth, owner.GetUseLayoutRounding() ? owner.GetScaleFactorForLayoutRounding() : null);

	/// <param name="roundingScale">The scale layout rounding rounds at, or null without layout rounding.</param>
	internal static bool ClipCutsLine(IParsedText text, double arrangedWidth, double? roundingScale)
	{
		// MUX Reference ParagraphNode.cpp, ParagraphNode::TrimLineIfNecessary: with layout rounding, a line only a fraction
		// of a pixel wider than the slot isn't cut.
		double widest = text.WidestLineWidth;
		return arrangedWidth < widest && (roundingScale is not { } scale || arrangedWidth < UIElement.LayoutRoundAtScale(widest, scale));
	}
}
