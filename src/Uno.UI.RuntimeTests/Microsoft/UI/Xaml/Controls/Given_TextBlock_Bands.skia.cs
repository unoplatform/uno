#nullable enable

using System;
using System.Collections.Generic;
using System.Numerics;
using System.Text;
using System.Threading.Tasks;
using Microsoft.UI;
using Microsoft.UI.Composition;
using Microsoft.UI.Text;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Documents;
using Microsoft.UI.Xaml.Media;
using Uno.UI.RuntimeTests.Helpers;
using Windows.UI;
using static Private.Infrastructure.TestServices;

namespace Uno.UI.RuntimeTests.Tests.Windows_UI_Xaml_Controls;

[TestClass]
[RunsOnUIThread]
public class Given_TextBlock_Bands
{
	[TestMethod]
	[PlatformSensitive]
	[DataRow(false)]
	[DataRow(true)]
	public async Task When_Glyphs_Overlap_Across_Chunks_Later_Chunk_Is_On_Top(bool otherFont)
	{
		// Every line is a red "I" one pixel below the previous one, except line 32, the first of the second chunk, which is
		// blue (and in another font). Line 33's red "I" covers line 32's: glyphs are drawn chunk by chunk, each chunk's colors
		// and fonts in the order they appear in it, so the second chunk draws blue, then red, whether it is drawn alone (a
		// band) or with the whole text. Drawing color by color, then font by font, over the whole text would put every red
		// glyph first and leave the blue one on top. Only glyphs of different colors show the order.
		var red = new SolidColorBrush(Colors.Red);
		var textBlock = new TextBlock
		{
			FontSize = 48,
			FontWeight = FontWeights.Black,
			LineStackingStrategy = LineStackingStrategy.BlockLineHeight,
			LineHeight = 1,
			VerticalAlignment = VerticalAlignment.Top,
			HorizontalAlignment = HorizontalAlignment.Left,
		};
		for (var line = 0; line < 34; line++)
		{
			if (line > 0)
			{
				textBlock.Inlines.Add(new LineBreak());
			}
			textBlock.Inlines.Add(line == 32
				? new Run { Text = "I", Foreground = new SolidColorBrush(Colors.Blue), FontWeight = otherFont ? FontWeights.Normal : FontWeights.Black }
				: new Run { Text = "I", Foreground = red });
		}

		var host = new Border { Width = 100, Height = 120, Background = new SolidColorBrush(Colors.White), Child = textBlock };
		await UITestHelper.Load(host);

		var parsed = (UnicodeText)textBlock.ParsedText;
		Assert.AreEqual(34, parsed.VisualLineCount);
		var index = parsed.GetVisualLine(33).Start;
		var character = parsed.GetRectForIndex(index);
		var baseline = parsed.GetBaselineForIndex(index);
		// Inside the stem of both lines' "I" (one pixel apart).
		var point = new Windows.Foundation.Point(character.X + character.Width / 2, baseline - textBlock.FontSize * 0.3);

		var screenshot = await UITestHelper.ScreenShot(host);
		ImageAssert.HasColorAt(screenshot, point, Colors.Red, tolerance: 30);
	}

	[TestMethod]
	public async Task When_Glyph_Runs_Per_Chunk()
	{
		// 100 lines (chunks 0 to 3), and a highlight with its own foreground on lines 20 to 40 (chunks 0 and 1): one run per
		// color and font in each chunk it has glyphs in, whatever line it starts on.
		var text = new StringBuilder();
		for (var line = 0; line < 100; line++)
		{
			text.Append(line == 0 ? "" : "\n").Append("Line ").Append(line);
		}
		var textBlock = new TextBlock { Text = text.ToString(), FontSize = 12, VerticalAlignment = VerticalAlignment.Top };
		await UITestHelper.Load(new ScrollViewer { Width = 200, Height = 300, Content = textBlock });

		var parsed = (UnicodeText)textBlock.ParsedText;
		Assert.AreEqual(100, parsed.VisualLineCount);
		Assert.AreEqual(4, CountGlyphRuns(textBlock), "One color: a run per chunk.");

		var start = parsed.GetVisualLine(20).Start;
		var end = parsed.GetVisualLine(40).Start + 2;
		textBlock.TextHighlighters.Add(new TextHighlighter
		{
			Foreground = new SolidColorBrush(Colors.Green),
			Ranges = { new TextRange { StartIndex = start, Length = end - start } },
		});
		await WindowHelper.WaitForIdle();

		Assert.AreEqual(6, CountGlyphRuns(textBlock), "The highlighted color has glyphs in two chunks.");
	}

	[TestMethod]
	public async Task When_Band_Draw_Seeks_In_Log_Time()
	{
		// A 200,000-character text with a run break every few words and a highlighter range every few lines. Drawing its
		// last chunk alone finds where the chunk starts in the run and highlight lists by binary search, and marks only
		// the ranges on its lines.
		var textBlock = new TextBlock { FontSize = 12, VerticalAlignment = VerticalAlignment.Top };
		var bold = false;
		var length = 0;
		while (length < 200_000)
		{
			var text = "alpha beta gamma delta\n";
			textBlock.Inlines.Add(new Run { Text = text, FontWeight = (bold = !bold) ? FontWeights.Bold : FontWeights.Normal });
			length += text.Length;
		}
		var highlighter = new TextHighlighter { Background = new SolidColorBrush(Colors.Yellow) };
		for (var start = 0; start < length; start += 150)
		{
			highlighter.Ranges.Add(new TextRange { StartIndex = start, Length = 20 });
		}
		textBlock.TextHighlighters.Add(highlighter);
		try
		{
			await UITestHelper.Load(new ScrollViewer { Width = 300, Height = 300, Content = textBlock });

			var parsed = (UnicodeText)textBlock.ParsedText;
			var lines = parsed.VisualLineCount;
			Assert.IsGreaterThan(5000, lines);
			var firstLine = (lines - 1) / UnicodeText.LinesPerChunk * UnicodeText.LinesPerChunk;

			UnicodeText.LastDrawSeekForTesting = null;
			var visual = new PaintVisual(textBlock.Visual.Compositor, (in Visual.PaintingSession session) =>
				DrawLineRange(parsed, textBlock, session, textBlock.TextHighlighters, firstLine, UnicodeText.LinesPerChunk, TextDrawLayers.All));
			visual.Size = new Vector2(300, 300);
			var renderer = textBlock.Visual.CompositionTarget!.Renderer!;
			using (renderer.RenderOffscreen(300, 300, session => visual.RenderRootVisual(session, offsetOverride: Vector2.Zero)))
			{
			}

			var seek = UnicodeText.LastDrawSeekForTesting ?? throw new AssertFailedException("The range draw didn't seek.");
			static int Bound(int count) => (int)Math.Ceiling(Math.Log2(count)) + 2;
			Assert.IsGreaterThan(parsed.RunBreakCountForTesting / 2, seek.runBreak, "The seek landed at the chunk.");
			Assert.IsLessThanOrEqualTo(Bound(parsed.RunBreakCountForTesting), seek.runBreakVisits, "Run breaks read.");
			Assert.IsLessThanOrEqualTo(Bound(2 * highlighter.Ranges.Count + 2), seek.highlighterVisits, "Highlight slices read.");
			var chunkStart = parsed.GetVisualLine(firstLine).Start;
			var inChunk = 0;
			foreach (var range in highlighter.Ranges)
			{
				inChunk += range.StartIndex + range.Length > chunkStart ? 1 : 0;
			}
			Assert.AreEqual(inChunk, UnicodeText.LastRangeDrawMarkedRangesForTesting, "Ranges marked: only the chunk's.");
		}
		finally
		{
			WindowHelper.WindowContent = null;
		}
	}

	// Draws the lines [firstLine, firstLine + lineCount) of a text where it draws them, as a band of the text does.
	internal static void DrawLineRange(UnicodeText parsed, UIElement owner, in Visual.PaintingSession session, IEnumerable<TextHighlighter> highlighters, int firstLine, int lineCount, TextDrawLayers layers)
	{
		var lines = new List<UnicodeText.LineDraw>();
		for (var line = firstLine; line < Math.Min(parsed.VisualLineCount, firstLine + lineCount); line++)
		{
			lines.Add(parsed.GetLineDraw(line));
		}
		var buffers = UnicodeText.RentDrawBuffers();
		try
		{
			parsed.DrawLayers(owner, session, lines, 0, null, highlighters, null, layers, pageLine: 0, highlightOffset: 0, buffers);
			UnicodeText.FlushGlyphs(session.Session, buffers);
		}
		finally
		{
			UnicodeText.ReturnDrawBuffers(buffers);
		}
	}

	private delegate void PaintHandler(in Visual.PaintingSession session);

	private sealed class PaintVisual : ContainerVisual
	{
		private readonly PaintHandler _paint;

		public PaintVisual(Compositor compositor, PaintHandler paint) : base(compositor) => _paint = paint;

		internal override void Paint(in PaintingSession session) => _paint(session);

		internal override bool CanPaint() => true;

		internal override bool PaintsWithinOwnSize => true;
	}

	// Records the text's visual again and counts the glyph runs it drew.
	private static int CountGlyphRuns(TextBlock textBlock)
	{
		var visual = textBlock.Visual;
		visual.Compositor.InvalidateRender(visual);
		var renderer = visual.CompositionTarget!.Renderer!;
		using var texture = renderer.RenderOffscreen(
			(int)Math.Ceiling(textBlock.ActualWidth),
			(int)Math.Ceiling(textBlock.ActualHeight),
			session => visual.RenderRootVisual(session, offsetOverride: Vector2.Zero));
		return UnicodeText.LastDrawGlyphRunCountForTesting;
	}
}
