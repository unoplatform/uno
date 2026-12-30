#nullable enable

using System.Collections.Generic;
using Microsoft.UI.Text;
using Microsoft.UI.Xaml.Documents;
using Microsoft.UI.Xaml.Documents.TextFormatting;
using Microsoft.UI.Xaml.Media;

namespace Microsoft.UI.Xaml.Controls;

partial class RichEditBox
{
	// A paragraph of the rendered document: its range, its fragment specs (what the layout projects through ConfigureRun),
	// and the list state before it (what a rebuild of the paragraphs from here starts from).
	private sealed class RichParagraphLayoutCacheEntry
	{
		internal RichParagraphLayoutCacheEntry(
			int start,
			int length,
			RenderFragmentSpec[] specs,
			ParagraphListMarkerState listStateBefore)
		{
			Start = start;
			Length = length;
			Specs = specs;
			ListStateBefore = listStateBefore;
		}

		internal int Start;
		internal int Length;
		internal int End => Start + Length;
		internal RenderFragmentSpec[] Specs { get; }
		// Read only through Clone(): paragraphs outside a list share one state.
		internal ParagraphListMarkerState ListStateBefore { get; }
	}

	private readonly record struct RichParagraphLayoutKey(
		double AvailableWidth,
		string DefaultFontFamily,
		double DefaultFontSize,
		global::Windows.UI.Text.FontWeight DefaultFontWeight,
		global::Windows.UI.Text.FontStyle DefaultFontStyle,
		global::Windows.UI.Text.FontStretch DefaultFontStretch,
		int DefaultCharacterSpacing,
		bool IsTextScaleFactorEnabled,
		float DefaultSkFontSize,
		float DefaultSkFontScaleX,
		double LineHeight,
		LineStackingStrategy LineStackingStrategy,
		TextLineBounds TextLineBounds,
		FlowDirection FlowDirection,
		TextAlignment? TextAlignment,
		TextWrapping TextWrapping,
		TextTrimming TextTrimming,
		bool IsSpellCheckEnabled,
		float DefaultTabStop,
		ParagraphLayoutInfo? EndingParagraphLayout,
		TextAlignment? EndingParagraphAlignment,
		Brush? DefaultForeground,
		bool AlignmentIncludesTrailingWhitespace,
		bool IgnoreTrailingCharacterSpacing);
}
