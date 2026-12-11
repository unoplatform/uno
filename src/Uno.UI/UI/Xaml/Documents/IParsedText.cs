using System.Collections.Generic;
using Windows.Foundation;
using Microsoft.UI.Composition;
using Microsoft.UI.Xaml.Media;

namespace Microsoft.UI.Xaml.Documents;

internal interface IParsedText
{
	void Draw(UIElement owner, in Visual.PaintingSession session,
		(int index, CompositionBrush brush, float thickness)? caret, // null to skip drawing a caret
		IEnumerable<TextHighlighter> highlighters,
		(int startIndex, int length)? compositionRange,
		int firstLine = 0, // a paragraph broken across a page starts partway in
		int lineCount = int.MaxValue
	);

	Rect GetRectForIndex(int adjustedIndex);

	// Where the caret at an index is drawn. Text that draws no caret of its own places it at the index's rect.
	Rect GetCaretRect(int adjustedIndex, double thickness) => GetRectForIndex(adjustedIndex) with { Width = thickness };

	TextGeometryPositionInfo GetGeometryPosition(int adjustedIndex);

	double GetBaselineForIndex(int adjustedIndex);

	int VisualLineCount { get; }

	TextVisualLineInfo GetVisualLine(int lineIndex);

	int GetIndexAt(Point p, bool ignoreEndingNewLine, bool extendedSelection);

	Hyperlink GetHyperlinkAt(Point point);

	/// <param name="right">when on a word boundary, decides whether to return the left or the right word</param>
	(int start, int length) GetWordAt(int index, bool right);

	internal (int start, int length, bool firstLine, bool lastLine, int lineIndex) GetLineAt(int index);

	// Whether laying the same text out at another available size would give this exact layout. A layout that can't
	// tell is laid out again whenever the size differs.
	bool IsLayoutValidFor(Size availableSize) => false;

	bool IsBaseDirectionRightToLeft { get; }

	// Distance from the top of the first line to its baseline. Used to surface RichTextBlock/
	// TextBlock BaselineOffset for embedded-element alignment (CTextBlock::GetBaselineOffset).
	float FirstLineBaseline { get; }

	/// <summary>Whether text trimming put an ellipsis on any line.</summary>
	bool HasEllipsis => false;

	/// <summary>
	/// Whether the lines hold every character: neither MaxLines nor the available height dropped any. True after a cut that
	/// ended in an ellipsis too (the ellipsis stands for the rest of the text), so read it together with <see cref="HasEllipsis"/>.
	/// </summary>
	bool KeepsWholeText => true;

	/// <summary>
	/// Whether MaxLines drops text: the text breaks into more lines than MaxLines allows. It doesn't depend on the available
	/// height, which may have ended the layout sooner.
	/// </summary>
	bool DroppedByMaxLines => false;

	/// <summary>The widest line, trailing spaces excluded, in the layout's coordinates: what Clip compares with the arranged width.</summary>
	float WidestLineWidth => 0;

	/// <summary>
	/// Adds the spell-check squiggles of the visual lines from <paramref name="firstLine"/> on, at most
	/// <paramref name="lineCount"/> of them, in the text's own coordinates. <see cref="Draw"/> leaves them out: they sit
	/// below the line box, where the text's own clip would cut them, so the owning TextBox draws them in a layer of its own.
	/// </summary>
	void AddSpellCheckSquiggles(List<SpellCheckSquiggle> squiggles, int firstLine, int lineCount);

	/// <summary>Whether this layout has any misspelled word, so any squiggle.</summary>
	bool HasSpellCheckSquiggles { get; }
}
