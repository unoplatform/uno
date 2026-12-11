#nullable enable

using System;
using System.Collections.Generic;
using Microsoft.UI.Composition;
using Microsoft.UI.Xaml.Controls.Text.Core;
using Microsoft.UI.Xaml.Documents;
using Microsoft.UI.Xaml.Documents.BlockLayout;
using Microsoft.UI.Xaml.Documents.RichTextServices;
using Microsoft.UI.Xaml.Documents.TextFormatting;
using Windows.Foundation;

namespace Microsoft.UI.Xaml.Controls;

/// <summary>
/// The lines of a banded <see cref="RichTextBlock"/>'s or <see cref="RichTextBlockOverflow"/>'s page, by paragraph: a band
/// finds the first paragraph of its lines by binary search, and a change of characters finds the lines that hold them.
/// </summary>
internal sealed class RichTextPageLines
{
	private readonly FrameworkElement _owner;
	private readonly PageNode _page;
	private readonly RichTextBlock _master;
	// Per child of the page, in order: the node, its top in the page (the heights of the children before it), and its first
	// page line, with the page's line count after the last.
	private readonly BlockNode[] _children;
	private readonly double[] _tops;
	private readonly int[] _firstLines;
	// Per child, its first character in the master's indices, with the end of the last child's after it: computed when a
	// change of characters or a paint of highlights first asks, as it reads every paragraph's text length.
	private int[]? _flatStarts;

	private RichTextPageLines(FrameworkElement owner, PageNode page, RichTextBlock master, int count)
	{
		(_owner, _page, _master) = (owner, page, master);
		_children = new BlockNode[count];
		_tops = new double[count];
		_firstLines = new int[count + 1];

		var (index, top, line) = (0, 0.0, 0);
		for (var child = page.GetFirstChild(); child is not null; child = child.GetNext(), index++)
		{
			(_children[index], _tops[index], _firstLines[index]) = (child, top, line);
			top += child.GetRenderSize().Height;
			line += RichTextPagePainter.GetRecords(child)?.Count ?? 0;
		}
		_firstLines[count] = line;
	}

	internal PageNode Page => _page;

	internal int LineCount => _firstLines[^1];

	internal int ChildCount => _children.Length;

	// The steps of the binary searches, for tests.
	internal static int SearchStepsForTesting { get; set; }

	/// <summary>The table of a page that is laid out and drawn.</summary>
	internal static RichTextPageLines Create(FrameworkElement owner, PageNode page, RichTextBlock master)
	{
		var count = 0;
		for (var child = page.GetFirstChild(); child is not null; child = child.GetNext())
		{
			count++;
		}
		return new RichTextPageLines(owner, page, master, count);
	}

	/// <summary>The lines the page recorded, counted without allocating, to decide whether it is banded.</summary>
	internal static int CountLines(PageNode page)
	{
		var lines = 0;
		for (var child = page.GetFirstChild(); child is not null; child = child.GetNext())
		{
			lines += RichTextPagePainter.GetRecords(child)?.Count ?? 0;
		}
		return lines;
	}

	/// <summary>
	/// Bands the page, unbands it, or keeps its bands, after it is arranged: <paramref name="drawn"/> says whether the arrange
	/// drew the page again, which records its lines anew, and <paramref name="width"/> is the width it was arranged at. Below
	/// the threshold nothing is allocated.
	/// </summary>
	internal static void UpdateBands(FrameworkElement owner, ContainerVisual visual, PageNode? page, RichTextBlock? master, bool drawn, double width)
	{
		var host = TextBandHost.Find(visual);
		if (page is null || master is null || page.IsMeasureDirty() || page.IsArrangeDirty())
		{
			if (host is not null)
			{
				host.Release();
				visual.Compositor.InvalidateRender(visual);
			}
			return;
		}

		if (host is not null && !drawn && host.IsPageGeometryCurrent(width))
		{
			return;
		}

		var lines = CountLines(page);
		if (host is null ? lines < TextBandHost.BandFromLines : lines < TextBandHost.UnbandBelowLines)
		{
			if (host is not null)
			{
				host.Release();
				visual.Compositor.InvalidateRender(visual);
			}
			return;
		}

		TextBandHost.UpdatePage(visual, Create(owner, page, master), width);
	}

	internal BlockNode GetChild(int index) => _children[index];

	internal double GetTop(int index) => _tops[index];

	internal int GetFirstLine(int index) => _firstLines[index];

	/// <summary>The child that holds the page line <paramref name="line"/>: the last one that starts at or before it.</summary>
	internal int FindChild(int line)
	{
		var (low, high) = (0, _children.Length - 1);
		while (low < high)
		{
			SearchStepsForTesting++;
			var middle = low + (high - low + 1) / 2;
			if (_firstLines[middle] <= line)
			{
				low = middle;
			}
			else
			{
				high = middle - 1;
			}
		}
		return low;
	}

	/// <summary>The first character of a child in the master's indices: its paragraph's start.</summary>
	internal int GetFlatStart(int index)
	{
		if (_flatStarts is null)
		{
			var starts = new int[_children.Length + 1];
			var start = RichTextPagePainter.GetParagraphStart(_master, (int)_page.GetFirstChildIndex());
			for (var i = 0; i < _children.Length; i++)
			{
				starts[i] = start;
				if (_children[i] is ParagraphNode { } node && node.GetParagraph() is { } paragraph)
				{
					start += RichTextBlock.GetParagraphTextLength(paragraph);
				}
				start += RichTextBlockView.InterParagraphSeparatorLength;
			}
			starts[^1] = start;
			_flatStarts = starts;
		}

		return _flatStarts[index];
	}

	/// <summary>
	/// The page lines that hold the characters [<paramref name="start"/>, <paramref name="end"/>) of the master: false when
	/// none of them is on this page.
	/// </summary>
	internal bool TryGetLines(int start, int end, out int firstLine, out int lastLine)
	{
		(firstLine, lastLine) = (0, -1);
		if (_children.Length == 0 || end <= GetFlatStart(0) || start >= GetFlatStart(_children.Length))
		{
			return false;
		}

		var first = FindChildOfIndex(start);
		var last = FindChildOfIndex(end - 1);
		firstLine = GetLineOfIndex(first, start, before: false);
		lastLine = GetLineOfIndex(last, end - 1, before: true);
		return firstLine <= lastLine;
	}

	// The last child that starts at or before the character.
	private int FindChildOfIndex(int index)
	{
		var (low, high) = (0, _children.Length - 1);
		while (low < high)
		{
			SearchStepsForTesting++;
			var middle = low + (high - low + 1) / 2;
			if (GetFlatStart(middle) <= index)
			{
				low = middle;
			}
			else
			{
				high = middle - 1;
			}
		}
		return low;
	}

	// The page line of the child's line that holds the character, clamped to the child's lines on this page: a paragraph
	// split across pages has some of its lines on the page before (or after) this one. For the first character of a range
	// a clamp moves past the lines before it, for the last one back before the lines after it, so a range off the page
	// gives no line.
	private int GetLineOfIndex(int child, int index, bool before)
	{
		var firstLine = _firstLines[child];
		if (RichTextPagePainter.GetRecords(_children[child]) is not { Count: > 0 } records)
		{
			// No line: the separator after a paragraph that isn't on this page, or an empty child.
			return before ? firstLine - 1 : firstLine;
		}

		var layout = records[0].Line.Layout.Base;
		var local = Math.Max(0, index - GetFlatStart(child));
		var engineIndex = layout.ToEngineStart(local);
		var (low, high) = (0, records.Count - 1);
		if (engineIndex < records[0].Line.Info.Start)
		{
			return before ? firstLine - 1 : firstLine;
		}
		if (engineIndex >= records[high].Line.Info.End && records[high].Line.EngineLine + 1 < layout.Text.VisualLineCount)
		{
			// Past the child's last line on this page: on the next page.
			return before ? firstLine + high : firstLine + high + 1;
		}

		while (low < high)
		{
			SearchStepsForTesting++;
			var middle = low + (high - low + 1) / 2;
			if (records[middle].Line.Info.Start <= engineIndex)
			{
				low = middle;
			}
			else
			{
				high = middle - 1;
			}
		}
		return firstLine + low;
	}

	/// <summary>
	/// What the page lines [<paramref name="firstLine"/>, <paramref name="endLine"/>) paint, in the element's own (flow)
	/// coordinates: their glyphs' ink and fills, and the layers they have something for (see <see cref="UnicodeText.GetLinesContent"/>).
	/// Visits every glyph of the lines: asked only when a band first draws.
	/// </summary>
	internal (Rect bounds, TextDrawLayers layers) GetLinesContent(int firstLine, int endLine)
	{
		var mirror = TextFlowMirror.ForLayout(_owner, BlockLayoutHelpers.GetFlowDirection(_master));
		double top = double.MaxValue, bottom = double.MinValue, left = 0, right = 0;
		var layers = TextDrawLayers.Fills | TextDrawLayers.Glyphs;
		ForEachLine(firstLine, endLine, (origin, record) =>
		{
			var draw = RichTextPagePainter.GetLineDraw(origin, record, mirror);
			var text = record.Line.Layout.Text;
			var (ink, lineLayers) = text.GetLinesContent(record.Line.EngineLine, record.Line.EngineLine + 1);
			layers |= lineLayers;
			// The ink where the line draws it, and its fills' band: physical, then into the element's flow space.
			var x0 = ink.Left + draw.Translation.X;
			var x1 = ink.Right + draw.Translation.X;
			(x0, x1) = mirror.IsMirrored ? (mirror.ViewportWidth - x1, mirror.ViewportWidth - x0) : (x0, x1);
			(left, right) = (Math.Min(left, x0), Math.Max(right, x1));
			top = Math.Min(top, Math.Min(ink.Top + draw.Translation.Y, draw.BandTop));
			bottom = Math.Max(bottom, Math.Max(ink.Bottom + draw.Translation.Y, draw.BandTop + draw.BandHeight + 1));
		});

		return (top > bottom ? default : new Rect(new Point(left, top), new Point(right, bottom)), BandLayers(layers));
	}

	/// <summary>
	/// A box for the page lines [<paramref name="firstLine"/>, <paramref name="endLine"/>) before they draw: their lines and
	/// half their height around them on every side, which holds any ink their glyphs reach. Two line lookups.
	/// </summary>
	internal Rect GetPendingBox(int firstLine, int endLine, double width)
	{
		var top = GetLineTop(firstLine);
		var (bottomOrigin, bottomRecord) = GetLine(endLine - 1);
		var bottom = bottomOrigin.Y + bottomRecord.BandTop + bottomRecord.BandHeight;
		var margin = Math.Max(1, (bottom - top) / 2);
		return new Rect(-margin, top - margin, width + 2 * margin, bottom - top + 2 * margin);
	}

	/// <summary>The top of a page line's band (the advance its fills fill), in the page's coordinates.</summary>
	internal double GetLineTop(int line)
	{
		var (origin, record) = GetLine(line);
		return origin.Y + record.BandTop;
	}

	/// <summary>
	/// The layers a band of a page has visuals for: its fills, and its ink (decorations, glyphs and top items, which a page
	/// draws paragraph by paragraph), drawn by its glyph layer's visual.
	/// </summary>
	internal static TextDrawLayers BandLayers(TextDrawLayers layers)
		=> (layers & TextDrawLayers.Fills) | ((layers & RichTextPagePainter.InkLayers) != 0 ? TextDrawLayers.Glyphs : 0);

	/// <summary>Paints the layer of the page lines of a band, as the paint of the whole page paints them there.</summary>
	internal void Paint(in Visual.PaintingSession session, int firstLine, int lineCount, TextDrawLayers layer)
		=> RichTextPagePainter.Paint(_owner, _page, _master, session, this, firstLine, lineCount, layer == TextDrawLayers.Glyphs ? RichTextPagePainter.InkLayers : layer);

	// The node's origin in the page and the record of a page line.
	private (Point origin, RecordedTextDrawingContext.LineRecord record) GetLine(int line)
	{
		var index = FindChild(line);
		var child = _children[index];
		var records = RichTextPagePainter.GetRecords(child)!;
		return (GetOrigin(index), records[Math.Clamp(line - _firstLines[index], 0, records.Count - 1)]);
	}

	private Point GetOrigin(int index)
	{
		var pageOffset = _page.GetContentRenderingOffset();
		var contentOffset = _children[index].GetContentRenderingOffset();
		return new Point(pageOffset.X + contentOffset.X, pageOffset.Y + _tops[index] + contentOffset.Y);
	}

	private void ForEachLine(int firstLine, int endLine, Action<Point, RecordedTextDrawingContext.LineRecord> action)
	{
		for (var index = FindChild(firstLine); index < _children.Length && _firstLines[index] < endLine; index++)
		{
			if (RichTextPagePainter.GetRecords(_children[index]) is { Count: > 0 } records)
			{
				var origin = GetOrigin(index);
				var to = Math.Min(records.Count, endLine - _firstLines[index]);
				for (var record = Math.Max(0, firstLine - _firstLines[index]); record < to; record++)
				{
					action(origin, records[record]);
				}
			}
		}
	}
}
