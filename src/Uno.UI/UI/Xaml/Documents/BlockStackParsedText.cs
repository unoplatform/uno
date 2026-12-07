#nullable enable

using System;
using System.Collections;
using System.Collections.Generic;
using Microsoft.UI.Composition;
using Microsoft.UI.Xaml.Media;
using Windows.Foundation;

namespace Microsoft.UI.Xaml.Documents;

/// <summary>
/// A view of one published <see cref="BlockTable"/>: indices, lines and positions are the text's own, mapped to the block
/// that holds them and back. The table never changes, so a view answers with the geometry it was made from.
/// </summary>
internal sealed class BlockStackParsedText : IParsedText, ITextLayoutReader
{
	// Fills and glyphs in one walk of a block's clusters: the glyphs are only gathered until the flush after the decorations,
	// so every fill is still under every decoration and every glyph over them.
	private static readonly TextDrawLayers[] _passes = [TextDrawLayers.Fills | TextDrawLayers.Glyphs, TextDrawLayers.Decorations, TextDrawLayers.Top, TextDrawLayers.Caret];

	private readonly BlockTable _table;

	internal BlockStackParsedText(BlockTable table) => _table = table;

	internal BlockTable Table => _table;

	public int VisualLineCount => _table.LineCount;

	public bool IsBaseDirectionRightToLeft => _table.BaseRightToLeft;

	public float FirstLineBaseline => _table.Entries[0].Block!.Layout.FirstLineBaseline;

	TextAlignment ITextLayoutReader.TextAlignment => _table.Alignment ?? TextAlignment.Left;

	Size ITextLayoutReader.AvailableSize => new(_table.Width, double.PositiveInfinity);

	// Every block is laid out at an unbounded height, so only the width can matter, and only to a block that uses it.
	public bool IsLayoutValidFor(Size availableSize)
	{
		if (availableSize.Width == _table.Width)
		{
			return true;
		}

		var size = new Size(availableSize.Width, double.PositiveInfinity);
		for (var i = 0; i < _table.Count; i++)
		{
			if (!_table.Entries[i].Block!.Layout.IsLayoutValidFor(size))
			{
				return false;
			}
		}

		return true;
	}

	// Draws layer by layer over the blocks (fills, decorations, glyphs, the top items, the caret), as one layout draws its
	// lines, so a block's fill never covers the previous block's descenders and the caret is over everything. Each block
	// draws in the text's coordinates, with its first line as the origin of its glyph chunks, and the glyph layer gathers
	// every block's glyphs into one set of runs per page chunk and font.
	public void Draw(UIElement owner, in Visual.PaintingSession session, (int index, CompositionBrush brush, float thickness)? caret,
		IEnumerable<TextHighlighter> highlighters, (int startIndex, int length)? compositionRange, int firstLine = 0, int lineCount = int.MaxValue)
		=> Draw(owner, session, caret, highlighters, compositionRange, firstLine, lineCount, TextDrawLayers.All);

	/// <summary>
	/// Draws the layers <paramref name="drawn"/> of the lines [<paramref name="firstLine"/>, <paramref name="firstLine"/> +
	/// <paramref name="lineCount"/>), as the draw of every layer draws them: a band of the text draws its layers this way.
	/// </summary>
	internal void Draw(UIElement owner, in Visual.PaintingSession session, (int index, CompositionBrush brush, float thickness)? caret,
		IEnumerable<TextHighlighter> highlighters, (int startIndex, int length)? compositionRange, int firstLine, int lineCount, TextDrawLayers drawn)
	{
		var endLine = (int)Math.Min((long)Math.Max(0, firstLine) + Math.Max(0, lineCount), _table.LineCount);
		var firstBlock = firstLine <= 0 ? 0 : _table.FindLine(firstLine);
		var caretBlock = caret is { } c0 ? _table.Find(Math.Clamp(c0.index, 0, _table.TextLength)) : -1;
		var highContrast = owner.UseHighContrastAdjustment();
		var lines = new BlockLines();
		var buffers = UnicodeText.RentDrawBuffers();
		try
		{
			// Read once: every block reads them in every layer, and a sequence (TextBlock appends its selection to its
			// highlighters) would be enumerated, and its enumerator allocated, each time.
			if (highlighters is not IReadOnlyList<TextHighlighter>)
			{
				buffers.Highlighters.AddRange(highlighters);
				highlighters = buffers.Highlighters;
			}

			foreach (var allOfPass in _passes)
			{
				var pass = allOfPass & drawn;
				for (var i = firstBlock; pass != 0 && i < _table.Count; i++)
				{
					ref readonly var entry = ref _table.Entries[i];
					if (entry.FirstLine >= endLine)
					{
						break;
					}

					var block = entry.Block!;
					var localFirst = Math.Max(0, firstLine - entry.FirstLine);
					var localEnd = Math.Min(block.LineCount, endLine - entry.FirstLine);
					if (localEnd <= localFirst)
					{
						continue;
					}

					var localComposition = LocalRange(compositionRange, entry.Start, entry.End);
					var layers = allOfPass switch
					{
						TextDrawLayers.Fills | TextDrawLayers.Glyphs => highContrast || (block.ContentLayers & TextDrawLayers.Fills) != 0 || Intersects(highlighters, entry.Start, entry.End)
							? pass
							: pass & TextDrawLayers.Glyphs,
						TextDrawLayers.Decorations => (block.ContentLayers & TextDrawLayers.Decorations) != 0 ? pass : 0,
						TextDrawLayers.Top => (block.ContentLayers & TextDrawLayers.Top) != 0 || localComposition is not null ? pass : 0,
						_ => i == caretBlock ? pass : 0,
					};
					if (layers == 0 || block.Layout is not UnicodeText layout)
					{
						continue;
					}

					(int index, CompositionBrush brush, float thickness)? localCaret = i == caretBlock && caret is { } c ? (c.index - entry.Start, c.brush, c.thickness) : null;
					// A block drawn whole in the fills, decorations or glyphs walks its clusters once, as one layout does; the top
					// layer and the caret, and a block cut by the range, go line by line.
					var whole = localFirst == 0 && localEnd == block.LineCount && (layers & (TextDrawLayers.Top | TextDrawLayers.Caret)) == 0 && block.LineCount == layout.LineCount;
					lines.Set(layout, (float)entry.Top, localFirst, localEnd - localFirst);
					layout.DrawLayers(owner, session, whole ? null : lines, (float)entry.Top, localCaret, highlighters, localComposition, layers, pageLine: entry.FirstLine, highlightOffset: entry.Start, buffers);
				}

				if (allOfPass == TextDrawLayers.Decorations && (drawn & TextDrawLayers.Glyphs) != 0)
				{
					UnicodeText.FlushGlyphs(session.Session, buffers);
				}
			}
		}
		finally
		{
			UnicodeText.ReturnDrawBuffers(buffers);
		}
	}

	/// <summary>
	/// What the lines [<paramref name="firstLine"/>, <paramref name="endLine"/>) paint, in the text's coordinates (see
	/// <see cref="UnicodeText.GetLinesContent"/>): read from the blocks' lines, which each block computes once per layout.
	/// </summary>
	internal (Rect bounds, TextDrawLayers layers) GetLinesContent(int firstLine, int endLine)
	{
		double top = double.MaxValue, bottom = double.MinValue, left = 0, right = 0;
		TextDrawLayers layers = 0;
		for (var i = firstLine <= 0 ? 0 : _table.FindLine(firstLine); i < _table.Count; i++)
		{
			ref readonly var entry = ref _table.Entries[i];
			if (entry.FirstLine >= endLine)
			{
				break;
			}

			var block = entry.Block!;
			var to = Math.Min(block.LineCount, endLine - entry.FirstLine);
			for (var line = Math.Max(0, firstLine - entry.FirstLine); line < to; line++)
			{
				var (bounds, lineLayers) = block.GetLineContent(line);
				(top, bottom) = (Math.Min(top, bounds.Top + entry.Top), Math.Max(bottom, bounds.Bottom + entry.Top));
				(left, right) = (Math.Min(left, bounds.Left), Math.Max(right, bounds.Right));
				layers |= lineLayers;
			}
		}

		return (top > bottom ? default : new Rect(new Point(left, top), new Point(right, bottom)), layers);
	}

	public bool HasSpellCheckSquiggles
	{
		get
		{
			for (var i = 0; i < _table.Count; i++)
			{
				if (_table.Entries[i].Block!.Layout.HasSpellCheckSquiggles)
				{
					return true;
				}
			}

			return false;
		}
	}

	// A whole block's squiggles are kept with its layout, so an edit collects only the blocks it laid out again.
	public void AddSpellCheckSquiggles(List<SpellCheckSquiggle> squiggles, int firstLine, int lineCount)
	{
		var endLine = (long)firstLine + lineCount;
		for (var i = firstLine <= 0 ? 0 : _table.FindLine(firstLine); i < _table.Count; i++)
		{
			ref readonly var entry = ref _table.Entries[i];
			var block = entry.Block!;
			if (entry.FirstLine >= endLine)
			{
				break;
			}

			if (entry.FirstLine + block.LineCount <= firstLine)
			{
				continue;
			}

			var first = squiggles.Count;
			var localFirst = Math.Max(0, firstLine - entry.FirstLine);
			var localCount = (int)Math.Min(block.LineCount, endLine - entry.FirstLine) - localFirst;
			if (localFirst == 0 && localCount == block.LineCount)
			{
				squiggles.AddRange(block.Squiggles);
			}
			else
			{
				block.Layout.AddSpellCheckSquiggles(squiggles, localFirst, localCount);
			}

			var top = (float)entry.Top;
			for (var k = first; k < squiggles.Count; k++)
			{
				squiggles[k] = squiggles[k] with { MidY = squiggles[k].MidY + top };
			}
		}
	}

	private ref readonly BlockEntry At(int index) => ref _table.Entries[_table.Find(Math.Clamp(index, 0, _table.TextLength))];

	public Rect GetRectForIndex(int adjustedIndex)
	{
		ref readonly var entry = ref At(adjustedIndex);
		var layout = entry.Block!.Layout;
		var local = Math.Clamp(adjustedIndex - entry.Start, 0, entry.Length);

		// A layout answers its own start with a caret rect; inside the whole text, a block's start is a character.
		if (local == 0 && entry.Start > 0 && entry.Length > 0)
		{
			return Offset(layout.GetGeometryPosition(0).CharacterRect, entry.Top);
		}

		return Offset(layout.GetRectForIndex(local), entry.Top);
	}

	public Rect GetCaretRect(int adjustedIndex, double thickness)
	{
		ref readonly var entry = ref At(adjustedIndex);
		return Offset(entry.Block!.Layout.GetCaretRect(Math.Clamp(adjustedIndex - entry.Start, 0, entry.Length), thickness), entry.Top);
	}

	public TextGeometryPositionInfo GetGeometryPosition(int adjustedIndex)
	{
		ref readonly var entry = ref At(adjustedIndex);
		var position = entry.Block!.Layout.GetGeometryPosition(Math.Clamp(adjustedIndex - entry.Start, 0, entry.Length));
		return position with { CharacterRect = Offset(position.CharacterRect, entry.Top), CaretRect = Offset(position.CaretRect, entry.Top) };
	}

	public double GetBaselineForIndex(int adjustedIndex)
	{
		ref readonly var entry = ref At(adjustedIndex);
		return entry.Top + entry.Block!.Layout.GetBaselineForIndex(Math.Clamp(adjustedIndex - entry.Start, 0, entry.Length));
	}

	public TextVisualLineInfo GetVisualLine(int lineIndex)
	{
		if ((uint)lineIndex >= (uint)VisualLineCount)
		{
			throw new ArgumentOutOfRangeException(nameof(lineIndex));
		}

		ref readonly var entry = ref _table.Entries[_table.FindLine(lineIndex)];
		var local = entry.Block!.Layout.GetVisualLine(lineIndex - entry.FirstLine);
		return local with
		{
			Start = entry.Start + local.Start,
			LineIndex = lineIndex,
			Bounds = Offset(local.Bounds, entry.Top),
			Baseline = entry.Top + local.Baseline,
			IsFirst = lineIndex == 0,
			IsLast = lineIndex == VisualLineCount - 1,
		};
	}

	public int GetIndexAt(Point p, bool ignoreEndingNewLine, bool extendedSelection)
	{
		var i = _table.FindY(p.Y);
		ref readonly var entry = ref _table.Entries[i];
		var localPoint = new Point(p.X, p.Y - entry.Top);
		var local = entry.Block!.Layout.GetIndexAt(localPoint, ignoreEndingNewLine, extendedSelection);

		// Below the text and before its last line's start edge, a layout answers its own start (as WinUI does), which is the
		// text's start only for the first block.
		if (local == 0 && i == _table.Count - 1 && entry.Block.Layout is UnicodeText last && last.IsBelowContentBeforeLastLineStart(localPoint))
		{
			return 0;
		}

		return local < 0 ? -1 : entry.Start + local;
	}

	public Hyperlink GetHyperlinkAt(Point point)
	{
		ref readonly var entry = ref _table.Entries[_table.FindY(point.Y)];
		return entry.Block!.Layout.GetHyperlinkAt(new Point(point.X, point.Y - entry.Top));
	}

	public (int start, int length) GetWordAt(int index, bool right)
	{
		var i = _table.Find(Math.Clamp(index, 0, _table.TextLength));

		// Looking left from a block's start is looking at the end of the block before.
		if (!right && i > 0 && _table.Entries[i].Start == index)
		{
			i--;
		}

		ref readonly var entry = ref _table.Entries[i];
		var local = entry.Block!.Layout.GetWordAt(Math.Clamp(index - entry.Start, 0, entry.Length), right);
		return (entry.Start + local.start, local.length);
	}

	public (int start, int length, bool firstLine, bool lastLine, int lineIndex) GetLineAt(int index)
	{
		ref readonly var entry = ref At(index);
		var local = entry.Block!.Layout.GetLineAt(Math.Clamp(index - entry.Start, 0, entry.Length));
		var line = entry.FirstLine + local.lineIndex;
		return (entry.Start + local.start, local.length, line == 0, line == VisualLineCount - 1, line);
	}

	public (int correctionStart, int correctionEnd)? GetCorrectionAtIndex(int textIndex)
	{
		ref readonly var entry = ref At(textIndex);
		return entry.Block!.Layout is ITextLayoutReader reader && reader.GetCorrectionAtIndex(Math.Clamp(textIndex - entry.Start, 0, entry.Length)) is { } local
			? (entry.Start + local.correctionStart, entry.Start + local.correctionEnd)
			: null;
	}

	public (int replaceIndexStart, int replaceIndexEnd, List<string> suggestions)? GetSpellCheckSuggestions(int correctionStart, int correctionEnd)
	{
		ref readonly var entry = ref At(correctionStart);
		return entry.Block!.Layout is ITextLayoutReader reader
			&& reader.GetSpellCheckSuggestions(correctionStart - entry.Start, Math.Min(correctionEnd, entry.End) - entry.Start) is { } local
				? (entry.Start + local.replaceIndexStart, entry.Start + local.replaceIndexEnd, local.suggestions)
				: null;
	}

	public IReadOnlyList<RichEditSpellingAnnotationInfo> GetSpellingAnnotations()
	{
		List<RichEditSpellingAnnotationInfo>? all = null;
		for (var i = 0; i < _table.Count; i++)
		{
			ref readonly var entry = ref _table.Entries[i];
			if (entry.Block!.Layout is ITextLayoutReader reader)
			{
				foreach (var annotation in reader.GetSpellingAnnotations())
				{
					(all ??= new()).Add(annotation with { Start = annotation.Start + entry.Start, End = annotation.End + entry.Start });
				}
			}
		}

		return all ?? (IReadOnlyList<RichEditSpellingAnnotationInfo>)Array.Empty<RichEditSpellingAnnotationInfo>();
	}

	private static bool Intersects(IEnumerable<TextHighlighter> highlighters, int start, int end)
	{
		if (highlighters is not IReadOnlyList<TextHighlighter> list)
		{
			foreach (var highlighter in highlighters)
			{
				if (Intersects(highlighter, start, end))
				{
					return true;
				}
			}

			return false;
		}

		for (var i = 0; i < list.Count; i++)
		{
			if (Intersects(list[i], start, end))
			{
				return true;
			}
		}

		return false;
	}

	private static bool Intersects(TextHighlighter highlighter, int start, int end)
	{
		var ranges = highlighter.Ranges;
		for (var r = 0; r < ranges.Count; r++)
		{
			var range = ranges[r];
			if (range.Length > 0 && Math.Max(start, range.StartIndex) < Math.Min(end, range.StartIndex + range.Length))
			{
				return true;
			}
		}

		return false;
	}

	private static (int startIndex, int length)? LocalRange((int startIndex, int length)? range, int start, int end)
	{
		if (range is not { } value)
		{
			return null;
		}

		var s = Math.Max(start, value.startIndex);
		var e = Math.Min(end, value.startIndex + value.length);
		return e <= s ? null : (s - start, e - s);
	}

	private static Rect Offset(Rect rect, double y) => new(rect.X, rect.Y + y, rect.Width, rect.Height);

	// A block's lines, drawn at its top in the text's coordinates (one object per draw, reset for every block).
	private sealed class BlockLines : IReadOnlyList<UnicodeText.LineDraw>
	{
		private UnicodeText _layout;
		private float _top;
		private int _first;

		public int Count { get; private set; }

		public void Set(UnicodeText layout, float top, int first, int count) => (_layout, _top, _first, Count) = (layout, top, first, count);

		public UnicodeText.LineDraw this[int index] => _layout.GetLineDrawAt(_first + index, _top);

		public IEnumerator<UnicodeText.LineDraw> GetEnumerator()
		{
			for (var i = 0; i < Count; i++)
			{
				yield return this[i];
			}
		}

		IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();
	}
}
