#nullable enable

using System;
using System.Collections.Generic;
using Microsoft.UI.Composition;
using Windows.Foundation;

namespace Microsoft.UI.Xaml.Documents;

// The layout a text block holds before its first measure: no text, one empty line.
internal sealed class EmptyParsedText : IParsedText
{
	private const float DefaultLineHeight = 20;

	public static EmptyParsedText Instance { get; } = new();

	private EmptyParsedText()
	{
	}

	public void Draw(UIElement owner, in Visual.PaintingSession session,
		(int index, CompositionBrush brush, float thickness)? caret,
		IEnumerable<TextHighlighter> highlighters,
		(int startIndex, int length)? compositionRange,
		int firstLine = 0,
		int lineCount = int.MaxValue)
	{
		if (caret is { } c)
		{
			var opacity = owner.UseHighContrastAdjustment() && session.Opacity > 0 ? 1f : session.Opacity;
			c.brush.TryPaint(session.Session, opacity, new Rect(0, 0, c.thickness, DefaultLineHeight));
		}
	}

	public Rect GetRectForIndex(int adjustedIndex) => default;

	public TextGeometryPositionInfo GetGeometryPosition(int adjustedIndex)
		=> new(default, default, TextGeometryPositionKind.Caret | TextGeometryPositionKind.FinalEndOfParagraph | TextGeometryPositionKind.TrailingEdge);

	public double GetBaselineForIndex(int adjustedIndex) => DefaultLineHeight;

	public int VisualLineCount => 1;

	public TextVisualLineInfo GetVisualLine(int lineIndex)
		=> lineIndex == 0
			? new TextVisualLineInfo(0, 0, 0, new Rect(0, 0, 0, DefaultLineHeight), DefaultLineHeight, true, true)
			: throw new ArgumentOutOfRangeException(nameof(lineIndex));

	public int GetIndexAt(Point p, bool ignoreEndingNewLine, bool extendedSelection) => -1;

	public Hyperlink GetHyperlinkAt(Point point) => null!;

	public (int start, int length) GetWordAt(int index, bool right) => (0, 0);

	public (int start, int length, bool firstLine, bool lastLine, int lineIndex) GetLineAt(int index) => (0, 0, true, true, 0);

	public bool IsBaseDirectionRightToLeft => false;

	public float FirstLineBaseline => DefaultLineHeight;

	public void AddSpellCheckSquiggles(List<SpellCheckSquiggle> squiggles, int firstLine, int lineCount)
	{
	}

	public bool HasSpellCheckSquiggles => false;
}
