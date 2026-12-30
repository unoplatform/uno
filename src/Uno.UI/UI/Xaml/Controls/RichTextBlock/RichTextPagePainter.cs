#nullable enable

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Numerics;
using System.Runtime.CompilerServices;
using Microsoft.UI.Composition;
using Microsoft.UI.Xaml.Controls.Text.Core;
using Microsoft.UI.Xaml.Documents;
using Microsoft.UI.Xaml.Documents.BlockLayout;
using Microsoft.UI.Xaml.Documents.RichTextServices;
using Microsoft.UI.Xaml.Documents.TextFormatting;
using Microsoft.UI.Xaml.Media;
using Uno.Foundation.Logging;
using Windows.Foundation;

namespace Microsoft.UI.Xaml.Controls;

/// <summary>
/// Paints the lines a RichTextBlock's or RichTextBlockOverflow's page node recorded when it was drawn.
/// </summary>
/// <remarks>
/// The page lays out in the element's flow space, which the element's composition flip mirrors for RightToLeft, as in
/// WinUI. The engine draws physically, so the painter cancels that mirror and puts each line where its flow box lands.
/// </remarks>
internal static class RichTextPagePainter
{
	// Painting runs on every invalidation: the line buffer is reused rather than allocated per paint (UI thread only).
	private static readonly List<UnicodeText.LineDraw> _lineDraws = new();
	private static readonly TextHighlighter[] _noHighlighters = [];
	private static bool _mirrorMismatchLogged;

#if !DEBUG
	// What each element's mirror was last checked against: in Release the ancestor walk runs only when that changes.
	private static readonly ConditionalWeakTable<FrameworkElement, StrongBox<(bool Mirrored, Size Size, Vector3 Offset)>> _mirrorChecks = new();
#endif

	/// <summary>
	/// A paragraph's ink: its decorations, glyphs and top items, drawn paragraph by paragraph over the fills of the whole page.
	/// </summary>
	internal const TextDrawLayers InkLayers = TextDrawLayers.Decorations | TextDrawLayers.Glyphs | TextDrawLayers.Top;

	// A run of lines of one layout: a paragraph's lines on the page, or the part of them a band draws (a collapsed line
	// comes from a trimmed twin of the paragraph's layout).
	private readonly record struct Segment(UnicodeParagraphLayout Layout, int FirstDraw, int EndDraw, int PageLine, IReadOnlyList<TextHighlighter> Highlighters);

	private static readonly List<Segment> _segments = new();
	private static readonly LineDrawSlice _slice = new();

	// The blocks GetParagraphStart walked, for tests.
	internal static int BlocksWalkedForTesting { get; set; }

	// The page's children the last paint visited, for tests.
	internal static int ChildrenVisitedForTesting { get; set; }

	/// <summary>Paints the whole page, every layer.</summary>
	public static void Paint(FrameworkElement owner, PageNode? page, RichTextBlock master, in Visual.PaintingSession session)
		=> Paint(owner, page, master, session, lines: null, 0, int.MaxValue, TextDrawLayers.All);

	/// <summary>
	/// Paints the layers <paramref name="drawn"/> of the page lines [<paramref name="firstLine"/>, <paramref name="firstLine"/>
	/// + <paramref name="lineCount"/>), as the paint of the whole page paints them there. With <paramref name="lines"/> (a
	/// banded page), the first paragraph is found by binary search rather than walked to.
	/// </summary>
	public static void Paint(FrameworkElement owner, PageNode? page, RichTextBlock master, in Visual.PaintingSession session, RichTextPageLines? lines, int firstLine, int lineCount, TextDrawLayers drawn)
	{
		if (page is null || page.IsMeasureDirty() || page.IsArrangeDirty())
		{
			return;
		}

		TextBrushes.Update(master);

		// The layout's direction: the master's, also for an overflow, which the layout engine shares.
		var mirror = TextFlowMirror.ForLayout(owner, BlockLayoutHelpers.GetFlowDirection(master));
		CheckCompositionMirrors(owner, mirror);

		var drawingSession = session.Session;
		mirror.PushCounterMirror(drawingSession);
		var buffers = UnicodeText.RentDrawBuffers();
		try
		{
			var endLine = (int)Math.Min((long)Math.Max(0, firstLine) + Math.Max(0, lineCount), int.MaxValue);
			CollectSegments(page, master, lines, Math.Max(0, firstLine), endLine, mirror, (drawn & (TextDrawLayers.Fills | TextDrawLayers.Glyphs | TextDrawLayers.Top)) != 0);

			// WinUI draws the highlights, the selection and the high-contrast backplate over the whole page first, then the page's
			// paragraphs one by one, each its lines' decorations, then its glyphs, then its images (CRichTextBlock::HWRenderContent,
			// ContainerDrawingContext::HWRenderContent, D2DTextDrawingContext::HWRender). So every fill is under every paragraph's
			// ink, and a paragraph's ink is over the paragraphs above it.
			var highContrast = owner.UseHighContrastAdjustment();
			for (var i = 0; (drawn & TextDrawLayers.Fills) != 0 && i < _segments.Count; i++)
			{
				var segment = _segments[i];
				if (highContrast || (segment.Layout.ContentLayers & TextDrawLayers.Fills) != 0 || segment.Highlighters.Count > 0)
				{
					Draw(owner, session, segment, TextDrawLayers.Fills, buffers);
				}
			}

			// Each paragraph's glyphs are drawn before the next paragraph's ink (in runs per font and color), so a paragraph's
			// decorations and glyphs are over the paragraph above's, whatever their colors.
			for (var i = 0; (drawn & InkLayers) != 0 && i < _segments.Count; i++)
			{
				var segment = _segments[i];
				var layers = drawn & (segment.Layout.ContentLayers | TextDrawLayers.Glyphs) & InkLayers;
				if ((layers & (TextDrawLayers.Decorations | TextDrawLayers.Glyphs)) != 0)
				{
					Draw(owner, session, segment, layers & (TextDrawLayers.Decorations | TextDrawLayers.Glyphs), buffers);
					if ((layers & TextDrawLayers.Glyphs) != 0)
					{
						UnicodeText.FlushGlyphs(drawingSession, buffers);
					}
				}
				if ((layers & TextDrawLayers.Top) != 0)
				{
					Draw(owner, session, segment, TextDrawLayers.Top, buffers);
				}
			}
		}
		finally
		{
			UnicodeText.ReturnDrawBuffers(buffers);
			_segments.Clear();
			_lineDraws.Clear();
			_slice.Set(_lineDraws, 0, 0);
			drawingSession.Restore();
		}
	}

	private static void Draw(FrameworkElement owner, in Visual.PaintingSession session, in Segment segment, TextDrawLayers layers, UnicodeText.DrawBuffers buffers)
	{
		_slice.Set(_lineDraws, segment.FirstDraw, segment.EndDraw - segment.FirstDraw);
		segment.Layout.Text.DrawLayers(owner, session, _slice, 0, caret: null, segment.Highlighters, compositionRange: null, layers, segment.PageLine, highlightOffset: 0, buffers);
	}

	// The lines of the page lines [firstLine, endLine), paragraph by paragraph, with each paragraph's highlights read once
	// for both passes. A paragraph's lines are cut where a 32-line chunk of the page starts, so that the band holding each
	// part draws its ink as the whole page does.
	private static void CollectSegments(PageNode page, RichTextBlock master, RichTextPageLines? lines, int firstLine, int endLine, TextFlowMirror mirror, bool readsHighlights)
	{
		var paintHighlights = readsHighlights && master.HasParagraphHighlights;

		// The children's offsets in the page, as BlockNode.TransformOffsetToRoot gives them, summed as they come rather than
		// asked per line, which walks the children before each one.
		var pageOffset = page.GetContentRenderingOffset();
		BlockNode? child;
		double childTop;
		int childLine;
		int paragraphStart;
		if (lines is not null)
		{
			var index = lines.FindChild(firstLine);
			(child, childTop, childLine) = (lines.GetChild(index), lines.GetTop(index), lines.GetFirstLine(index));
			paragraphStart = paintHighlights ? lines.GetFlatStart(index) : 0;
		}
		else
		{
			(child, childTop, childLine) = (page.GetFirstChild(), 0, 0);
			paragraphStart = paintHighlights ? GetParagraphStart(master, (int)page.GetFirstChildIndex()) : 0;
		}

		var visited = 0;
		for (; child is not null && childLine < endLine; child = child.GetNext())
		{
			visited++;
			var paragraph = child is ParagraphNode paragraphNode ? paragraphNode.GetParagraph() : null;
			var paragraphLength = paintHighlights && paragraph is not null ? RichTextBlock.GetParagraphTextLength(paragraph) : 0;
			var contentOffset = child.GetContentRenderingOffset();
			var nodeOrigin = new Point(pageOffset.X + contentOffset.X, pageOffset.Y + childTop + contentOffset.Y);
			// The tolerance grows with the offset: TransformOffsetToRoot sums the heights in floats, which round at every child.
			Debug.Assert(Math.Abs(nodeOrigin.X - child.TransformOffsetToRoot(default).X) + Math.Abs(nodeOrigin.Y - child.TransformOffsetToRoot(default).Y) < 0.01 + Math.Abs(nodeOrigin.Y) * 1e-3, "A page's children are stacked in order.");
			childTop += child.GetRenderSize().Height;

			if (GetRecords(child) is { Count: > 0 } records)
			{
				// This paragraph's share of the lines.
				var first = Math.Max(0, firstLine - childLine);
				var end = (int)Math.Min(records.Count, (long)endLine - childLine);
				if (first < end)
				{
					var highlighters = paintHighlights
						? master.GetParagraphHighlighters(paragraphStart, paragraphLength, records[0].Line.Layout.Base)
						: _noHighlighters;

					while (first < end)
					{
						var layout = records[first].Line.Layout;
						if (!layout.UpdateForegrounds(master.ForegroundVersion))
						{
							// Its text changed before the layout pass that remakes it: lay it out again.
							master.InvalidateContent();
						}
						var firstDraw = _lineDraws.Count;
						var next = first;
						for (; next < end && ReferenceEquals(records[next].Line.Layout, layout) && (next == first || (childLine + next) % UnicodeText.LinesPerChunk != 0); next++)
						{
							_lineDraws.Add(GetLineDraw(nodeOrigin, records[next], mirror));
						}

						// The page line of the layout's line 0, so its glyphs join the page's chunks.
						_segments.Add(new Segment(layout, firstDraw, _lineDraws.Count, childLine + first - records[first].Line.EngineLine, highlighters));
						first = next;
					}
				}

				childLine += records.Count;
			}

			paragraphStart += paragraphLength + RichTextBlockView.InterParagraphSeparatorLength;
		}

		ChildrenVisitedForTesting = visited;
	}

	/// <summary>The lines a child of a page recorded when the page was drawn: one per line of the child on the page.</summary>
	internal static IReadOnlyList<RecordedTextDrawingContext.LineRecord>? GetRecords(BlockNode child)
		=> child is ParagraphNode node && node.GetDrawingContext() is ParagraphDrawingContext context ? context.GetTextDrawingContext().Lines : null;

	// The line's flow box [x, x + width] in the page lands at its mirror; the engine draws the line's ink from x0.
	internal static UnicodeText.LineDraw GetLineDraw(Point nodeOrigin, in RecordedTextDrawingContext.LineRecord record, TextFlowMirror mirror)
	{
		var info = record.Line.Info;
		var origin = new Point(nodeOrigin.X + record.Origin.X, nodeOrigin.Y + record.Origin.Y);
		var bandTop = nodeOrigin.Y + record.BandTop;
		var (left, _) = mirror.MapSpan(origin.X, info.Width);

		return new UnicodeText.LineDraw(
			record.Line.EngineLine,
			new Vector2((float)(left - info.X0), (float)(origin.Y - info.Top)),
			(float)bandTop,
			(float)record.BandHeight);
	}

	// The flat index of a block's first character: each paragraph before it, then its "\r\n".
	internal static int GetParagraphStart(RichTextBlock master, int blockIndex)
	{
		var start = 0;
		var blocks = master.Blocks;
		for (var i = 0; i < blockIndex && i < blocks.Count; i++)
		{
			BlocksWalkedForTesting++;
			if (blocks[i] is Paragraph paragraph)
			{
				start += RichTextBlock.GetParagraphTextLength(paragraph);
			}

			start += RichTextBlockView.InterParagraphSeparatorLength;
		}

		return start;
	}

	// The element's local space must be mirrored exactly when its layout's direction is RightToLeft: that is what the
	// counter-mirror cancels, and what hit-tests and hosted children rely on. Otherwise the glyphs draw mirrored.
	// TextBlock checks its own in debug builds.
	internal static void CheckCompositionMirrors(FrameworkElement owner, TextFlowMirror mirror)
	{
#if SUPPORTS_RTL
		if (!owner.IsInLiveTree)
		{
			return;
		}
#if !DEBUG
		// The direction or the arrangement changes the flip; a paint that changes neither can't break it.
		var state = (mirror.IsMirrored, owner.RenderSize, owner.ActualOffset);
		if (_mirrorMismatchLogged)
		{
			return;
		}

		var last = _mirrorChecks.GetOrCreateValue(owner);
		if (last.Value == state)
		{
			return;
		}

		last.Value = state;
#endif

		var mirrored = false;
		for (var element = (UIElement?)owner; element is not null; element = VisualTreeHelper.GetParent(element) as UIElement)
		{
			mirrored ^= element.GetFlowDirectionTransform().M11 < 0;
		}

		if (mirrored != mirror.IsMirrored)
		{
			Debug.Assert(false, $"{owner.GetType().Name}'s local space should be mirrored exactly when its layout is RightToLeft.");
			if (!_mirrorMismatchLogged && typeof(RichTextPagePainter).Log().IsEnabled(LogLevel.Warning))
			{
				typeof(RichTextPagePainter).Log().Warn(
					$"{owner.GetType().Name}'s local space is {(mirrored ? "" : "not ")}mirrored while its layout is {(mirror.IsMirrored ? "RightToLeft" : "LeftToRight")}: its text is drawn mirrored.");
			}

			_mirrorMismatchLogged = true;
		}
#endif
	}

	// A run of a list of line draws, without copying it.
	private sealed class LineDrawSlice : IReadOnlyList<UnicodeText.LineDraw>
	{
		private List<UnicodeText.LineDraw> _draws = new();
		private int _first;

		public int Count { get; private set; }

		public void Set(List<UnicodeText.LineDraw> draws, int first, int count) => (_draws, _first, Count) = (draws, first, count);

		public UnicodeText.LineDraw this[int index] => _draws[_first + index];

		public IEnumerator<UnicodeText.LineDraw> GetEnumerator()
		{
			for (var i = 0; i < Count; i++)
			{
				yield return this[i];
			}
		}

		global::System.Collections.IEnumerator global::System.Collections.IEnumerable.GetEnumerator() => GetEnumerator();
	}
}
