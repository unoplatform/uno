#nullable enable

using System;
using System.Collections.Generic;
using System.Linq;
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

	private const string Latin = "The quick brown fox jumps over the lazy dog";
	private const string Thai = "สวัสดีครับ นี่คือข้อความภาษาไทยที่ยาวพอ";
	private const string Devanagari = "नमस्ते दुनिया यह एक हिंदी वाक्य है जो लंबा है";
	private const string Arabic = "مرحبا بالعالم هذا نص عربي طويل بما يكفي";

	[TestMethod]
	[PlatformSensitive]
	[DataRow("Default")]
	[DataRow("Wrapped")]
	[DataRow("BlockLineHeight16")]
	[DataRow("BlockLineHeight11")]
	[DataRow("HighContrastBlockLineHeight14")]
	[DataRow("Thai")]
	[DataRow("DevanagariLineHeight22")]
	[DataRow("DevanagariBlockLineHeight18")]
	[DataRow("DecorationsOverDescenders")]
	[DataRow("Hyperlinks")]
	[DataRow("RightToLeft")]
	[DataRow("BidiLineAcrossBoundary")]
	[DataRow("CaretOnLastLineOfBand")]
	[DataRow("CaretOnFirstLineOfBand")]
	public async Task When_Banded_Text_Renders_As_One_Recording(string kind)
	{
		// Around the first band boundary (line 32), with a selection and two highlighters across it: the text's bands draw
		// exactly what one recording of the whole text draws, at 100%, 125% and 150%.
		var originalAdjustment = Application.Current.HighContrastAdjustment;
		var originalHighContrast = Uno.WinRTFeatureConfiguration.Accessibility.HighContrastOverride;
		try
		{
			if (kind.StartsWith("HighContrast", StringComparison.Ordinal))
			{
				Uno.WinRTFeatureConfiguration.Accessibility.HighContrastOverride = true;
				Application.Current.HighContrastAdjustment = ApplicationHighContrastAdjustment.Auto;
			}

			var textBlock = CreateCase(kind);
			await UITestHelper.Load(new ScrollViewer { Width = 420, Height = 400, Content = textBlock });
			await WaitForFonts(textBlock);
			textBlock.RenderSelection = true;
			var parsed = (UnicodeText)textBlock.ParsedText;
			Assert.IsGreaterThanOrEqualTo(TextBandHost.BandFromLines, parsed.VisualLineCount);
			Assert.IsGreaterThan(0, textBlock.BandCountForTesting, "The text is banded.");

			// A selection and two highlighters from line 30 to line 34.
			var start = parsed.GetVisualLine(30).Start + 2;
			var end = parsed.GetVisualLine(34).Start + 3;
			textBlock.Selection = new TextBlock.Range(start, end);
			textBlock.TextHighlighters.Add(new TextHighlighter
			{
				Background = new SolidColorBrush(Windows.UI.Color.FromArgb(0x80, 0, 0x80, 0xFF)),
				Ranges = { new TextRange { StartIndex = start - 1, Length = end - start - 3 } },
			});
			textBlock.TextHighlighters.Add(new TextHighlighter
			{
				Foreground = new SolidColorBrush(Colors.DarkGreen),
				Background = new SolidColorBrush(Colors.Yellow),
				Ranges = { new TextRange { StartIndex = parsed.GetVisualLine(31).Start + 4, Length = 12 } },
			});
			if (kind.StartsWith("Caret", StringComparison.Ordinal))
			{
				var line = parsed.GetVisualLine(kind == "CaretOnLastLineOfBand" ? 31 : 32);
				var index = kind == "CaretOnLastLineOfBand" ? line.Start + line.Length - 1 : line.Start;
				textBlock.RenderCaret = (index, textBlock.Visual.Compositor.CreateColorBrush(Colors.Red));
			}
			await WindowHelper.WaitForIdle();

			var boundary = parsed.GetVisualLine(32).Bounds.Top + textBlock.Padding.Top;
			var window = new Windows.Foundation.Rect(0, Math.Max(0, boundary - 50), textBlock.ActualWidth, 100);
			var oneRecording = CreateOneRecording(textBlock);
			oneRecording.Size = new Vector2((float)textBlock.ActualWidth, (float)textBlock.ActualHeight);

			foreach (var scale in new[] { 1f, 1.25f, 1.5f })
			{
				var (banded, expected) = await RenderPair(textBlock, oneRecording, window, scale);
				// Two empty renders would be equal too.
				Assert.IsGreaterThan(expected.Length / 4 / 20, CountDifferences(expected, new byte[expected.Length]), "The text is drawn.");
				Assert.AreEqual(0, CountDifferences(banded, expected), $"Pixels that differ at {scale:P0}.");
			}
		}
		finally
		{
			Uno.WinRTFeatureConfiguration.Accessibility.HighContrastOverride = originalHighContrast;
			Application.Current.HighContrastAdjustment = originalAdjustment;
			WindowHelper.WindowContent = null;
		}
	}

	[TestMethod]
	public async Task When_Arrange_Without_New_Layout_Records_Nothing()
	{
		// An arrange that brings no new layout moves the bands with the text visual: nothing records. A new layout does.
		// Each case first checks that the text really was arranged again, and all of them are checked before the test fails.
		var textBlock = new TextBlock { Text = LinesOfText(2000), FontSize = 6, Width = 260, VerticalAlignment = VerticalAlignment.Top };
		var spacer = new Border { Height = 10, Width = 10 };
		var scrollViewer = new ScrollViewer { Content = new StackPanel { Children = { spacer, textBlock } } };
		var outer = new Grid { Width = 300, Height = 260, Children = { scrollViewer } };
		await UITestHelper.Load(outer);
		var bands = TextBandHost.Find(textBlock.Visual) ?? throw new AssertFailedException("The text is banded.");
		// The bands a scroll of 20 px brings in record once, before the counting starts.
		scrollViewer.ChangeView(null, 20, null, disableAnimation: true);
		await UITestHelper.WaitForRender(2);
		scrollViewer.ChangeView(null, 0, null, disableAnimation: true);
		await UITestHelper.WaitForRender(2);
		await WindowHelper.WaitForIdle();
		var records = new List<(int band, TextDrawLayers layer)>();
		bands.RecordsForTesting = records;
		var failures = new List<string>();

		// A changed layout slot means the text's arrange ran (an arrange skips only when its rect and state are unchanged).
		async Task ExpectNothing(string what, Action change, bool movesTheSlot)
		{
			records.Clear();
			var slot = Microsoft.UI.Xaml.Controls.Primitives.LayoutInformation.GetLayoutSlot(textBlock);
			change();
			outer.UpdateLayout();
			await UITestHelper.WaitForRender(2);
			await WindowHelper.WaitForIdle();
			if (movesTheSlot && Microsoft.UI.Xaml.Controls.Primitives.LayoutInformation.GetLayoutSlot(textBlock) == slot)
			{
				failures.Add($"{what}: the text wasn't arranged again");
			}
			if (records.Count != 0)
			{
				failures.Add($"{what}: records {string.Join(", ", records)}");
			}
		}

		await ExpectNothing("an InvalidateArrange", textBlock.InvalidateArrange, movesTheSlot: false);
		await ExpectNothing("a sibling above growing", () => spacer.Height = 20, movesTheSlot: true);
		// No ancestor resize: one that reaches the text gives it a new available size, and a measure lays the text out again.
		Assert.AreEqual(0, failures.Count, string.Join("; ", failures));

		// A new width lays the text out again: the visible bands record again.
		records.Clear();
		textBlock.Width = 240;
		outer.UpdateLayout();
		await UITestHelper.WaitForRender(2);
		await WindowHelper.WaitForIdle();
		Assert.Contains((0, TextDrawLayers.Glyphs), records, $"Records after a new layout: {string.Join(", ", records)}.");
	}

	[TestMethod]
	[PlatformSensitive]
	[DataRow("SelectionAbove", false, false)]
	[DataRow("SelectionAbove", true, false)]
	// Controls: the translucent fills above are flushed at the line change, so the selection below comes after them
	// in both draws.
	[DataRow("HighlightAbove", false, false)]
	[DataRow("HighlightAbove", true, false)]
	// Regression guards: under high contrast the selection is drawn at once and the backplate is flushed before any
	// highlighted text, so nothing is left pending across the line break for these two to catch.
	[DataRow("SelectionAbove", false, true)]
	[DataRow("HighlightAbove", true, true)]
	public async Task When_Fills_Meet_At_A_Band_Boundary(string order, bool rightToLeft, bool highContrast)
	{
		// An opaque selection and a translucent highlighter on either side of the first band boundary: the fills of
		// neighbouring lines share a pixel row, and a band draws them in the order one recording does.
		var originalAdjustment = Application.Current.HighContrastAdjustment;
		var originalHighContrast = Uno.WinRTFeatureConfiguration.Accessibility.HighContrastOverride;
		try
		{
			if (highContrast)
			{
				Uno.WinRTFeatureConfiguration.Accessibility.HighContrastOverride = true;
				Application.Current.HighContrastAdjustment = ApplicationHighContrastAdjustment.Auto;
			}

			var textBlock = CreateCase(rightToLeft ? "RightToLeft" : "Default");
			await UITestHelper.Load(new ScrollViewer { Width = 420, Height = 400, Content = textBlock });
			await WaitForFonts(textBlock);
			textBlock.RenderSelection = true;
			var parsed = textBlock.ParsedText;
			var (line31, line32) = (parsed.GetVisualLine(31), parsed.GetVisualLine(32));
			// Whole lines, so the two fills meet in the shared row whichever side each line starts on.
			var above = (start: line31.Start, end: line32.Start);
			var below = (start: line32.Start, end: line32.Start + line32.Length);
			var (selection, highlight) = order == "SelectionAbove" ? (above, below) : (below, above);
			textBlock.Selection = new TextBlock.Range(selection.start, selection.end);
			textBlock.TextHighlighters.Add(new TextHighlighter
			{
				Background = new SolidColorBrush(Windows.UI.Color.FromArgb(0x80, 0xFF, 0, 0)),
				Ranges = { new TextRange { StartIndex = highlight.start, Length = highlight.end - highlight.start } },
			});
			await WindowHelper.WaitForIdle();

			var boundary = line32.Bounds.Top + textBlock.Padding.Top;
			var window = new Windows.Foundation.Rect(0, boundary - 30, textBlock.ActualWidth, 60);
			var oneRecording = CreateOneRecording(textBlock);
			foreach (var scale in new[] { 1f, 1.5f })
			{
				var (banded, expected) = await RenderPair(textBlock, oneRecording, window, scale);
				Assert.AreEqual(0, CountDifferences(banded, expected), $"Pixels that differ at {scale:P0}.");
			}
		}
		finally
		{
			Uno.WinRTFeatureConfiguration.Accessibility.HighContrastOverride = originalHighContrast;
			Application.Current.HighContrastAdjustment = originalAdjustment;
			WindowHelper.WindowContent = null;
		}
	}

	[TestMethod]
	[PlatformSensitive]
	[DataRow("MarksAbove")]
	[DataRow("MarksBelow")]
	[DataRow("EmojiAtTightLineHeight")]
	public async Task When_Ink_Past_Its_Line_Box_Is_Not_Culled(string kind)
	{
		// A band's box is what the walk culls and damages against. Ink that leaves its line box (a stack of marks moved by
		// the shaper, an emoji taller than a tight line) must not go missing where its band is culled and the ink is in
		// view. The marks are one-sided stacks on the lines on both sides of the boundary (31 in band 0, 32 in band 1), and
		// both bands' facing edges are checked, so the box must follow the ink whichever way the shaper's offsets move
		// it: a box that applied the offsets with the opposite sign to the draw's would miss it.
		var text = new StringBuilder();
		for (var line = 0; line < 140; line++)
		{
			text.Append(line == 0 ? "" : "\n").Append("x ");
			if (line is 31 or 32)
			{
				text.Append(kind switch
				{
					"MarksAbove" => "x" + new string('\u0301', 40),
					"MarksBelow" => "x" + new string('\u0316', 40),
					_ => "\U0001F600\U0001F680",
				});
			}
		}
		var textBlock = new TextBlock { Text = text.ToString(), FontSize = 20, VerticalAlignment = VerticalAlignment.Top };
		if (kind == "EmojiAtTightLineHeight")
		{
			(textBlock.LineStackingStrategy, textBlock.LineHeight) = (LineStackingStrategy.BlockLineHeight, 8);
		}
		var scrollViewer = new ScrollViewer { Width = 200, Height = 100, Content = textBlock, Background = new SolidColorBrush(Colors.White), VerticalAlignment = VerticalAlignment.Top };
		await UITestHelper.Load(new Grid { Width = 200, Height = 1000, VerticalAlignment = VerticalAlignment.Top, Children = { scrollViewer } });
		Assert.IsGreaterThan(0, textBlock.BandCountForTesting);
		var glyphs = textBlock.Visual.Children.OfType<TextBandVisual>().ToArray();
		var (band0, band1) = (glyphs[textBlock.BandCountForTesting], glyphs[textBlock.BandCountForTesting + 1]);
		var step = kind == "EmojiAtTightLineHeight" ? 20 : 30;

		async Task<RawBitmap> Shot(double viewportOffset, double viewportHeight)
		{
			scrollViewer.Height = viewportHeight;
			await UITestHelper.WaitForRender(2);
			scrollViewer.ChangeView(null, viewportOffset, null, disableAnimation: true);
			await UITestHelper.WaitForRender(2);
			await WindowHelper.WaitForIdle();
			return await UITestHelper.ScreenShot(scrollViewer);
		}

		// The viewport ends just above band 1's box (band 1 culled), or starts just below band 0's (band 0 culled); the
		// reference shows the same rows with that band in view.
		async Task<int> Missing(bool belowBand0)
		{
			var (offset, height) = belowBand0
				? (Math.Ceiling(band0.Offset.Y + band0.Size.Y) + 1, 60.0)
				: (0.0, Math.Floor(band1.Offset.Y) - 1);
			var culled = await Shot(offset, height);
			var shown = belowBand0 ? await Shot(offset - step, height + step) : await Shot(0, height + step);
			var shift = belowBand0 ? step : 0;
			var differing = 0;
			for (var y = 0; y < culled.Height - 1; y++)
			{
				for (var x = 0; x < culled.Width; x++)
				{
					differing += culled.GetPixel(x, y) != shown.GetPixel(x, y + shift) ? 1 : 0;
				}
			}
			return differing;
		}

		var (atBand1, atBand0) = (await Missing(belowBand0: false), await Missing(belowBand0: true));
		Assert.AreEqual((0, 0), (atBand1, atBand0), "Pixels of a culled band's ink missing from the viewport: (above band 1, below band 0).");
	}

	[TestMethod]
	public async Task When_Band_Draw_Marks_Only_Its_Highlights()
	{
		// A band's draw marks the highlight ranges that meet its lines, and what it allocates doesn't grow with the ranges
		// elsewhere in the text.
		async Task<(int marked, long bytes)> DrawBand1(int rangesElsewhere)
		{
			var textBlock = new TextBlock { Text = LinesOfText(400), VerticalAlignment = VerticalAlignment.Top };
			await UITestHelper.Load(new ScrollViewer { Width = 300, Height = 300, Content = textBlock });
			var parsed = textBlock.ParsedText;
			// A selection on band 1 too: its highlighter is kept, not made again for each draw.
			textBlock.RenderSelection = true;
			textBlock.Selection = new TextBlock.Range(parsed.GetVisualLine(41).Start, parsed.GetVisualLine(42).Start + 2);
			var highlighter = new TextHighlighter { Background = new SolidColorBrush(Colors.Yellow) };
			for (var line = 40; line < 45; line++)
			{
				highlighter.Ranges.Add(new TextRange { StartIndex = parsed.GetVisualLine(line).Start, Length = 3 });
			}
			for (var i = 0; i < rangesElsewhere; i++)
			{
				highlighter.Ranges.Add(new TextRange { StartIndex = parsed.GetVisualLine(100 + i % 280).Start + i % 4, Length = 1 });
			}
			textBlock.TextHighlighters.Add(highlighter);
			await WindowHelper.WaitForIdle();

			var highlighters = new List<TextHighlighter>();
			TextHighlighter? selection = null, firstSelection = null;
			var sameSelection = true;
			var band = new PaintVisual(textBlock.Visual.Compositor, (in Visual.PaintingSession session) =>
			{
				textBlock.CollectHighlighters(highlighters, ref selection);
				firstSelection ??= selection;
				sameSelection &= selection is not null && ReferenceEquals(firstSelection, selection);
				textBlock.DrawText(session, 32, 32, TextDrawLayers.Fills | TextDrawLayers.Glyphs, highlighters);
			});
			band.Size = new Vector2(300, 300);
			var renderer = textBlock.Visual.CompositionTarget!.Renderer!;
			long bytes = 0;
			for (var i = 0; i < 4; i++)
			{
				band.Compositor.InvalidateRender(band);
				var before = GC.GetAllocatedBytesForCurrentThread();
				using (renderer.RenderOffscreen(300, 300, session => band.RenderRootVisual(session, offsetOverride: Vector2.Zero)))
				{
				}
				bytes = GC.GetAllocatedBytesForCurrentThread() - before;
			}
			var marked = UnicodeText.LastRangeDrawMarkedRangesForTesting;
			WindowHelper.WindowContent = null;
			Assert.IsTrue(sameSelection, "A band's draws share one selection highlighter.");
			return (marked, bytes);
		}

		var few = await DrawBand1(10);
		var many = await DrawBand1(3000);
		// The 5 ranges on band 1's lines and the selection's.
		Assert.AreEqual(6, few.marked, "Ranges marked by band 1's draw.");
		Assert.AreEqual(6, many.marked, "Ranges marked by band 1's draw, with 3,000 more elsewhere.");
		Assert.IsLessThanOrEqualTo(few.bytes + 256, many.bytes, $"Bytes of band 1's draw: {few.bytes} with 10 ranges elsewhere, {many.bytes} with 3,000.");
	}

	[TestMethod]
	[DataRow("Wrapped")]
	[DataRow("NoWrapWiderThanTheControl")]
	[DataRow("RightToLeft")]
	public async Task When_Band_Box_Spans_The_Control_And_Its_Ink(string kind)
	{
		// A band's box (what culling and damage use) is never narrower than the control, since bands only split the text
		// vertically, and it reaches past the control where the lines do: nothing one recording would draw is culled or
		// left out of the damage by a band. Whole bands of one-letter lines among long ones, whose lines end well inside the control.
		var text = new StringBuilder();
		for (var line = 0; line < 200; line++)
		{
			text.Append(line == 0 ? "" : "\n").Append(line / 64 % 2 == 0 ? "x" : "The quick brown fox jumps over the lazy dog " + line);
		}
		var textBlock = new TextBlock
		{
			Text = text.ToString(),
			Width = 160,
			Padding = new Thickness(6, 3, 4, 2),
			HorizontalAlignment = HorizontalAlignment.Left,
			VerticalAlignment = VerticalAlignment.Top,
			TextWrapping = kind == "NoWrapWiderThanTheControl" ? TextWrapping.NoWrap : TextWrapping.Wrap,
			FlowDirection = kind == "RightToLeft" ? FlowDirection.RightToLeft : FlowDirection.LeftToRight,
		};
		await UITestHelper.Load(new ScrollViewer { Width = 300, Height = 300, Content = textBlock });
		var parsed = textBlock.ParsedText;
		var bands = textBlock.Visual.Children.OfType<TextBandVisual>().Take(textBlock.BandCountForTesting).ToArray();
		Assert.IsGreaterThan(1, bands.Length, "The text is banded.");
		var reachesPastTheControl = false;
		for (var band = 0; band < bands.Length; band++)
		{
			var (left, right) = (bands[band].Offset.X, bands[band].Offset.X + bands[band].Size.X);
			Assert.IsLessThanOrEqualTo(0f, left, $"Band {band}'s box starts at {left}.");
			Assert.IsGreaterThanOrEqualTo((float)textBlock.ActualWidth, right, $"Band {band}'s box ends at {right}, the control at {textBlock.ActualWidth}.");
			for (var line = band * 32; line < Math.Min(parsed.VisualLineCount, band * 32 + 32); line++)
			{
				// The line in the element's own coordinates, found without the text view: right to left, the element is
				// mirrored around its RenderSize and the engine's x starts after Padding.Right.
				var bounds = parsed.GetVisualLine(line).Bounds;
				var (inkLeft, inkRight) = textBlock.FlowDirection == FlowDirection.RightToLeft
					? ((float)(textBlock.RenderSize.Width - textBlock.Padding.Right - bounds.Right), (float)(textBlock.RenderSize.Width - textBlock.Padding.Right - bounds.Left))
					: ((float)(textBlock.Padding.Left + bounds.Left), (float)(textBlock.Padding.Left + bounds.Right));
				Assert.IsLessThanOrEqualTo(inkLeft, left, $"Band {band}'s box starts at {left}, line {line} at {inkLeft}.");
				Assert.IsGreaterThanOrEqualTo(inkRight, right, $"Band {band}'s box ends at {right}, line {line} at {inkRight}.");
				reachesPastTheControl |= inkRight > textBlock.Width;
			}
		}
		if (kind == "NoWrapWiderThanTheControl")
		{
			Assert.IsTrue(reachesPastTheControl, "Lines past the control's width.");
		}
		WindowHelper.WindowContent = null;
	}

	[TestMethod]
	[PlatformSensitive]
	public async Task When_NoWrap_Text_Scrolled_Sideways_Renders_As_One_Recording()
	{
		// A text wider than its viewport, scrolled sideways, with short and long lines on both sides of a band boundary:
		// the bands draw what one recording draws in the scrolled window.
		var text = new StringBuilder();
		for (var line = 0; line < 200; line++)
		{
			text.Append(line == 0 ? "" : "\n").Append(line % 3 == 0 ? "short " + line : "The quick brown fox jumps over the lazy dog, line " + line);
		}
		var textBlock = new TextBlock { Text = text.ToString(), TextWrapping = TextWrapping.NoWrap, VerticalAlignment = VerticalAlignment.Top };
		var scrollViewer = new ScrollViewer
		{
			Width = 200,
			Height = 300,
			HorizontalScrollBarVisibility = ScrollBarVisibility.Auto,
			HorizontalScrollMode = ScrollMode.Enabled,
			Content = textBlock,
		};
		await UITestHelper.Load(scrollViewer);
		await WaitForFonts(textBlock);
		textBlock.RenderSelection = true;
		var parsed = textBlock.ParsedText;
		textBlock.Selection = new TextBlock.Range(parsed.GetVisualLine(30).Start + 20, parsed.GetVisualLine(34).Start + 30);
		Assert.IsGreaterThan(0, textBlock.BandCountForTesting, "The text is banded.");
		scrollViewer.ChangeView(150, null, null, disableAnimation: true);
		await UITestHelper.WaitForRender(2);
		await WindowHelper.WaitForIdle();

		var boundary = parsed.GetVisualLine(32).Bounds.Top + textBlock.Padding.Top;
		var window = new Windows.Foundation.Rect(150, boundary - 60, 200, 120);
		var oneRecording = CreateOneRecording(textBlock);
		foreach (var scale in new[] { 1f, 1.5f })
		{
			var (banded, expected) = await RenderPair(textBlock, oneRecording, window, scale);
			Assert.IsGreaterThan(expected.Length / 4 / 50, CountDifferences(expected, new byte[expected.Length]), "The text is drawn.");
			Assert.AreEqual(0, CountDifferences(banded, expected), $"Pixels that differ at {scale:P0}.");
		}
		WindowHelper.WindowContent = null;
	}

	[TestMethod]
	public async Task When_Layers_Without_Content_Have_No_Visual()
	{
		// Plain text has fill and glyph visuals; a band with an underline gets a decoration visual, the caret's band a
		// top layer.
		var textBlock = new TextBlock { VerticalAlignment = VerticalAlignment.Top };
		for (var line = 0; line < 200; line++)
		{
			textBlock.Inlines.Add(new Run { Text = $"Line {line}", TextDecorations = line == 100 ? Windows.UI.Text.TextDecorations.Underline : Windows.UI.Text.TextDecorations.None });
			textBlock.Inlines.Add(new LineBreak());
		}
		await UITestHelper.Load(new ScrollViewer { Width = 300, Height = 300, Content = textBlock });
		var bands = textBlock.BandCountForTesting;
		Assert.AreEqual(2 * bands + 1, textBlock.BandVisualCountForTesting, "Fills and glyphs, and band 3's decorations.");

		textBlock.RenderCaret = (textBlock.ParsedText.GetVisualLine(170).Start, textBlock.Visual.Compositor.CreateColorBrush(Colors.Red));
		await WindowHelper.WaitForIdle();
		Assert.AreEqual(2 * bands + 2, textBlock.BandVisualCountForTesting, "And band 5's top layer, for the caret.");
		Assert.AreEqual(textBlock.Visual.Children.Count, textBlock.BandVisualCountForTesting);
	}

	// One recording of the whole text, drawn as TextBlock.Draw draws it (through the text view) and placed under the
	// element's own flow-direction flip, as the bands are.
	private static Visual CreateOneRecording(TextBlock textBlock)
	{
		var oneRecording = new PaintVisual(textBlock.Visual.Compositor, (in Visual.PaintingSession session) =>
		{
			textBlock.LayoutView.PushContentTransform(session.Session);
			textBlock.DrawText(session, 0, int.MaxValue, TextDrawLayers.All);
			session.Session.Restore();
		})
		{
			TransformMatrix = new Matrix4x4(textBlock.GetFlowDirectionTransform()),
		};
		oneRecording.Size = new Vector2((float)textBlock.ActualWidth, (float)textBlock.ActualHeight);
		return oneRecording;
	}

	private static TextBlock CreateCase(string kind)
	{
		var textBlock = new TextBlock
		{
			FontSize = 15,
			Padding = new Thickness(3, 5, 2, 4),
			IsTextSelectionEnabled = true,
			VerticalAlignment = VerticalAlignment.Top,
			TextWrapping = kind is "Wrapped" or "BidiLineAcrossBoundary" ? TextWrapping.Wrap : TextWrapping.NoWrap,
		};
		switch (kind)
		{
			case "BlockLineHeight16":
			case "BlockLineHeight11":
			case "HighContrastBlockLineHeight14":
			case "DevanagariBlockLineHeight18":
			case "DecorationsOverDescenders":
			case "Hyperlinks":
				textBlock.LineStackingStrategy = LineStackingStrategy.BlockLineHeight;
				textBlock.LineHeight = kind switch { "BlockLineHeight16" => 16, "HighContrastBlockLineHeight14" => 14, "DevanagariBlockLineHeight18" => 18, _ => 11 };
				break;
			case "DevanagariLineHeight22":
				textBlock.LineHeight = 22;
				break;
			case "RightToLeft":
				textBlock.FlowDirection = FlowDirection.RightToLeft;
				break;
		}

		var text = kind switch
		{
			"Thai" => Thai,
			"DevanagariLineHeight22" or "DevanagariBlockLineHeight18" => Devanagari,
			"RightToLeft" => Arabic,
			_ => Latin,
		};
		for (var line = 0; line < 160; line++)
		{
			if (kind is "Wrapped" or "BidiLineAcrossBoundary")
			{
				// Paragraphs that wrap over several lines; the bidi ones mix both directions on every line.
				var paragraph = kind == "Wrapped" ? $"{line} {Latin} {Latin} {Latin}" : $"{line} {Latin} {Arabic} {Latin} {Arabic}";
				textBlock.Inlines.Add(new Run { Text = paragraph });
				textBlock.Inlines.Add(new LineBreak());
				continue;
			}

			if (kind is "DecorationsOverDescenders" or "Hyperlinks")
			{
				var words = $"{line} gjpqy {text}".Split(' ');
				for (var word = 0; word < words.Length; word++)
				{
					var content = (word == 0 ? "" : " ") + words[word];
					if (word % 5 == 1)
					{
						if (kind == "Hyperlinks")
						{
							textBlock.Inlines.Add(new Hyperlink { Inlines = { new Run { Text = content } } });
						}
						else
						{
							textBlock.Inlines.Add(new Run { Text = content, TextDecorations = Windows.UI.Text.TextDecorations.Underline | Windows.UI.Text.TextDecorations.Strikethrough });
						}
					}
					else
					{
						textBlock.Inlines.Add(new Run { Text = content });
					}
				}
				textBlock.Inlines.Add(new LineBreak());
				continue;
			}

			textBlock.Inlines.Add(new Run { Text = $"{line} {text}" });
			textBlock.Inlines.Add(new LineBreak());
		}
		return textBlock;
	}

	// Renders the visual alone, offscreen, the window of its coordinates scaled to the target.
	// Renders the banded text and one recording of it. A layout that changes between the two (a fallback font arriving
	// late) would compare two layouts: the pair is rendered once more, and a second change fails as such.
	private static async Task<(byte[] banded, byte[] expected)> RenderPair(TextBlock textBlock, Visual oneRecording, Windows.Foundation.Rect window, float scale)
	{
		for (var attempt = 0; ; attempt++)
		{
			var (version, parsed) = (textBlock.TextLayoutVersion, textBlock.ParsedText);
			var banded = await Render(textBlock.Visual, textBlock.Visual, window, scale);
			var expected = await Render(textBlock.Visual, oneRecording, window, scale);
			if (version == textBlock.TextLayoutVersion && ReferenceEquals(parsed, textBlock.ParsedText))
			{
				return (banded, expected);
			}
			if (attempt > 0)
			{
				Assert.Fail("The text was laid out again between its two renders, twice (fonts still arriving): the pixels would compare two layouts.");
			}
			await WindowHelper.WaitForIdle();
		}
	}

	private static async Task<byte[]> Render(Visual inTree, Visual visual, Windows.Foundation.Rect window, float scale)
	{
		if (visual is PaintVisual)
		{
			visual.Compositor.InvalidateRender(visual);
		}
		var renderer = inTree.CompositionTarget!.Renderer!;
		var (width, height) = ((int)Math.Ceiling(window.Width * scale), (int)Math.Ceiling(window.Height * scale));
		using var texture = renderer.RenderOffscreen(width, height, session =>
		{
			session.Clear(Colors.Transparent);
			session.Scale(scale, scale);
			session.Translate(-(float)window.X, -(float)window.Y);
			visual.RenderRootVisual(session, offsetOverride: Vector2.Zero);
		});
		var image = await renderer.SnapshotAsync(texture);
		var pixels = new byte[width * height * 4];
		image.CopyPixels(pixels);
		(image as IDisposable)?.Dispose();
		return pixels;
	}

	private static int CountDifferences(byte[] actual, byte[] expected)
	{
		Assert.AreEqual(expected.Length, actual.Length);
		// WebGPU batches glyphs of one color across atlas pages in its own order, and where two glyphs' coverage overlaps an
		// 8-bit target can come out one level apart between two recordings that batch differently.
		var tolerance = RuntimeTestsBackendHelper.CurrentBackend == RuntimeTestBackends.WebGpu ? 1 : 0;
		var differences = 0;
		for (var i = 0; i < actual.Length; i += 4)
		{
			if (Math.Abs(actual[i] - expected[i]) > tolerance
				|| Math.Abs(actual[i + 1] - expected[i + 1]) > tolerance
				|| Math.Abs(actual[i + 2] - expected[i + 2]) > tolerance
				|| Math.Abs(actual[i + 3] - expected[i + 3]) > tolerance)
			{
				differences++;
			}
		}
		return differences;
	}

	// The fallback fonts the text needs have arrived and the text is laid out with them, so two renders compare one layout.
	private static async Task WaitForFonts(TextBlock textBlock)
	{
		var width = textBlock.ActualWidth - textBlock.Padding.Left - textBlock.Padding.Right;
		await Windows_UI_Xaml_Documents.Given_UnicodeTextOptions.WaitForFonts(new Inline[] { new Run { Text = textBlock.Text, FontSize = textBlock.FontSize } }, width, textBlock.FlowDirection);
		textBlock.InvalidateMeasure();
		await WindowHelper.WaitForIdle();
	}

	private static string LinesOfText(int count)
	{
		var text = new StringBuilder();
		for (var line = 0; line < count; line++)
		{
			text.Append(line == 0 ? "" : "\n").Append("Line ").Append(line);
		}
		return text.ToString();
	}

	[TestMethod]
	[PlatformSensitive]
	public async Task When_Threshold_Hysteresis()
	{
		// Banded from 128 visual lines; back to one recording only below 96.
		var textBlock = new TextBlock { VerticalAlignment = VerticalAlignment.Top };
		await UITestHelper.Load(new ScrollViewer { Width = 300, Height = 300, Content = textBlock });

		async Task Expect(int lines, bool banded)
		{
			textBlock.Text = LinesOfText(lines);
			await WindowHelper.WaitForIdle();
			Assert.AreEqual(lines, textBlock.ParsedText.VisualLineCount);
			Assert.AreEqual(banded ? (lines + 31) / 32 : 0, textBlock.BandCountForTesting, $"Bands at {lines} lines.");
			Assert.AreEqual(banded ? 2 * textBlock.BandCountForTesting : 0, textBlock.Visual.Children.Count, $"Band visuals (fills and glyphs) at {lines} lines.");
			Assert.AreEqual(banded, textBlock.Visual.SubtreeFollowsContentGeneration(), $"Ancestors kept from collapsing at {lines} lines.");
		}

		await Expect(127, false);
		await Expect(128, true);
		await Expect(2000, true);
		await Expect(96, true);
		await Expect(95, false);
		await Expect(127, false);
		await Expect(128, true);

		// Back to one recording, the text visual draws the text again.
		await Expect(95, false);
		var screenshot = await UITestHelper.ScreenShot(textBlock);
		ImageAssert.HasColorInRectangle(screenshot, new System.Drawing.Rectangle(0, 0, screenshot.Width, screenshot.Height), Colors.Black, tolerance: 60);
	}

	[TestMethod]
	public async Task When_Recycled_Between_Long_And_Short_Text_Nothing_Accumulates()
	{
		var textBlock = new TextBlock { VerticalAlignment = VerticalAlignment.Top };
		await UITestHelper.Load(new ScrollViewer { Width = 300, Height = 300, Content = textBlock });
		var (longText, shortText) = (LinesOfText(2000), LinesOfText(10));
		var released = new List<WeakReference>();
		for (var i = 0; i < 50; i++)
		{
			textBlock.Text = longText;
			await WindowHelper.WaitForIdle();
			Assert.AreEqual(63, textBlock.BandCountForTesting);
			foreach (var visual in textBlock.Visual.Children)
			{
				released.Add(new WeakReference(visual));
			}

			textBlock.Text = shortText;
			await WindowHelper.WaitForIdle();
			Assert.AreEqual(0, textBlock.Visual.Children.Count, "No band visual is left.");
		}

		// Nothing holds on to the band visuals of the 50 long texts.
		await UITestHelper.WaitForRender(2);
		for (var i = 0; i < 3; i++)
		{
			GC.Collect();
			GC.WaitForPendingFinalizers();
		}
		Assert.AreEqual(0, released.Count(r => r.IsAlive), $"Band visuals still alive, of {released.Count}.");
	}

	[TestMethod]
	public async Task When_Band_Count_Change_Is_Incremental()
	{
		var textBlock = new TextBlock { Text = LinesOfText(200), VerticalAlignment = VerticalAlignment.Top };
		await UITestHelper.Load(new ScrollViewer { Width = 300, Height = 300, Content = textBlock });
		Assert.AreEqual(7, textBlock.BandCountForTesting);
		var before = textBlock.Visual.Children.ToArray();

		// Plain text: the fills and the glyphs of every band.
		void AssertKept(int count)
		{
			var children = textBlock.Visual.Children.ToArray();
			Assert.AreEqual(2 * count, children.Length);
			for (var layer = 0; layer < 2; layer++)
			{
				for (var band = 0; band < Math.Min(7, count); band++)
				{
					Assert.AreSame(before[layer * 7 + band], children[layer * count + band], $"Band {band} of layer {layer} kept, in place.");
				}
			}
		}

		textBlock.Text = LinesOfText(300);
		await WindowHelper.WaitForIdle();
		Assert.AreEqual(10, textBlock.BandCountForTesting);
		AssertKept(10);

		textBlock.Text = LinesOfText(150);
		await WindowHelper.WaitForIdle();
		Assert.AreEqual(5, textBlock.BandCountForTesting);
		AssertKept(5);
	}

	[TestMethod]
	public async Task When_DrawingFinished_Once_Per_Frame()
	{
		var textBlock = new TextBlock { Text = LinesOfText(400), VerticalAlignment = VerticalAlignment.Top };
		await UITestHelper.Load(new ScrollViewer { Width = 300, Height = 900, Content = textBlock });
		Assert.AreEqual(13, textBlock.BandCountForTesting);
		var count = 0;
		textBlock.DrawingFinished += (_, _) => count++;

		// Every visible band records all four layers in one frame.
		textBlock.Foreground = new SolidColorBrush(Colors.DarkBlue);
		await UITestHelper.WaitForRender(2);
		await WindowHelper.WaitForIdle();
		Assert.AreEqual(1, count, "Once, after the frame.");

		await UITestHelper.WaitForRender(5);
		Assert.AreEqual(1, count, "Not when nothing recorded.");
	}

	[TestMethod]
	public async Task When_Ancestor_Never_Collapses_Banded_Subtree()
	{
		var textBlock = new TextBlock { Text = LinesOfText(2000), VerticalAlignment = VerticalAlignment.Top };
		var panel = new StackPanel();
		for (var i = 0; i < 75; i++)
		{
			panel.Children.Add(new Border { Width = 20, Height = 2, Background = new SolidColorBrush(Colors.Gray) });
		}
		panel.Children.Add(textBlock);
		await UITestHelper.Load(new ScrollViewer { Width = 300, Height = 300, Content = panel });
		Assert.AreEqual(63, textBlock.BandCountForTesting);

		// Past the frames after which an unchanged subtree of 100 visuals or more is recorded into one picture.
		await UITestHelper.WaitForRender(Visual.PictureCollapsingOptimizationFrameThreshold + 20, timeoutMS: 10000);

		for (Visual? visual = textBlock.Visual; visual is not null; visual = visual.Parent)
		{
			Assert.IsFalse(visual.HasCollapsedChildrenForTesting, $"{visual.Comment ?? visual.GetType().Name} replays its children as one picture.");
		}
	}

	[TestMethod]
	public async Task When_Selection_Change_Records_Only_Its_Bands()
	{
		var textBlock = new TextBlock { Text = LinesOfText(2000), IsTextSelectionEnabled = true, VerticalAlignment = VerticalAlignment.Top };
		var (bands, records, at) = await LoadWithRecords(textBlock);

		await ExpectRecords(textBlock, records, () => textBlock.Selection = new(at(40), at(45)), (1, Fills), (1, Glyphs));
		// Extended into band 2: the newly selected characters are in bands 1 and 2.
		await ExpectRecords(textBlock, records, () => textBlock.Selection = new(at(40), at(70)), (1, Fills), (1, Glyphs), (2, Fills), (2, Glyphs));
		// Shrunk at the start, within band 1.
		await ExpectRecords(textBlock, records, () => textBlock.Selection = new(at(50), at(70)), (1, Fills), (1, Glyphs));
		await ExpectRecords(textBlock, records, () => textBlock.Selection = new(at(50), at(50)), (1, Fills), (1, Glyphs), (2, Fills), (2, Glyphs));
		await ExpectRecords(textBlock, records, () => textBlock.Selection = new(at(10), at(10)));
	}

	[TestMethod]
	public async Task When_Caret_Moves_Records_Only_Its_Top_Bands()
	{
		var textBlock = new TextBlock { Text = LinesOfText(2000), VerticalAlignment = VerticalAlignment.Top };
		var (_, records, at) = await LoadWithRecords(textBlock);
		var brush = textBlock.Visual.Compositor.CreateColorBrush(Colors.Red);

		await ExpectRecords(textBlock, records, () => textBlock.RenderCaret = (at(10), brush), (0, Top));
		await ExpectRecords(textBlock, records, () => textBlock.RenderCaret = (at(70), brush), (0, Top), (2, Top));
		await ExpectRecords(textBlock, records, () => textBlock.RenderCaret = null, (2, Top));
	}

	[TestMethod]
	public async Task When_Highlighter_Changes_Record_Only_Its_Bands()
	{
		var textBlock = new TextBlock { Text = LinesOfText(2000), VerticalAlignment = VerticalAlignment.Top };
		var (bands, records, at) = await LoadWithRecords(textBlock);
		var highlighter = new TextHighlighter { Background = new SolidColorBrush(Colors.Yellow) };

		await ExpectRecords(textBlock, records, () => textBlock.TextHighlighters.Add(highlighter));
		await ExpectRecords(textBlock, records, () => highlighter.Ranges.Add(new TextRange { StartIndex = at(40), Length = 3 }), (1, Fills), (1, Glyphs));
		await ExpectRecords(textBlock, records, () => highlighter.Ranges.Add(new TextRange { StartIndex = at(70), Length = 3 }), (2, Fills), (2, Glyphs));
		await ExpectRecords(textBlock, records, () => highlighter.Ranges.RemoveAt(0), (1, Fills), (1, Glyphs));
		await ExpectRecords(textBlock, records, () => highlighter.Background = new SolidColorBrush(Colors.Orange), (2, Fills), (2, Glyphs));
		// Cleared, the old ranges aren't known: every band's fills and glyphs.
		await ExpectRecords(textBlock, records, () => highlighter.Ranges.Clear(), (0, Fills), (0, Glyphs), (1, Fills), (1, Glyphs), (2, Fills), (2, Glyphs));
		await ExpectRecords(textBlock, records, () => textBlock.TextHighlighters.Remove(highlighter));
	}

	[TestMethod]
	[PlatformSensitive]
	[DataRow(false)]
	[DataRow(true)]
	public async Task When_Scoped_Changes_Render_As_One_Recording(bool highContrast)
	{
		// After each change that records only some bands' layers, the bands still draw what one recording of the whole text
		// draws: nothing stale is left. Under high contrast a highlight background also changes its glyphs' color.
		var originalAdjustment = Application.Current.HighContrastAdjustment;
		var originalHighContrast = Uno.WinRTFeatureConfiguration.Accessibility.HighContrastOverride;
		try
		{
			if (highContrast)
			{
				Uno.WinRTFeatureConfiguration.Accessibility.HighContrastOverride = true;
				Application.Current.HighContrastAdjustment = ApplicationHighContrastAdjustment.Auto;
			}

			var textBlock = CreateCase("BlockLineHeight11");
			await UITestHelper.Load(new ScrollViewer { Width = 420, Height = 400, Content = textBlock });
			await WaitForFonts(textBlock);
			textBlock.RenderSelection = true;
			Assert.IsGreaterThan(0, textBlock.BandCountForTesting);
			var parsed = textBlock.ParsedText;
			int At(int line) => parsed.GetVisualLine(line).Start;
			var boundary = parsed.GetVisualLine(32).Bounds.Top + textBlock.Padding.Top;
			var window = new Windows.Foundation.Rect(0, boundary - 50, textBlock.ActualWidth, 100);
			var oneRecording = CreateOneRecording(textBlock);
			oneRecording.Size = new Vector2((float)textBlock.ActualWidth, (float)textBlock.ActualHeight);
			var highlighter = new TextHighlighter { Background = new SolidColorBrush(Colors.Yellow) };
			var brush = textBlock.Visual.Compositor.CreateColorBrush(Colors.Red);

			var changes = new (string name, Action change)[]
			{
				("selection across the boundary", () => textBlock.Selection = new(At(30) + 2, At(34))),
				("selection shrunk", () => textBlock.Selection = new(At(32) + 1, At(34))),
				("selection highlight color", () => textBlock.SelectionHighlightColor = new SolidColorBrush(Colors.Purple)),
				("highlighter added", () => textBlock.TextHighlighters.Add(highlighter)),
				("background-only range", () => highlighter.Ranges.Add(new TextRange { StartIndex = At(31), Length = At(33) - At(31) })),
				("range removed", () => highlighter.Ranges.RemoveAt(0)),
				("range again", () => highlighter.Ranges.Add(new TextRange { StartIndex = At(31) + 1, Length = 8 })),
				("highlighter background", () => highlighter.Background = new SolidColorBrush(Colors.LightBlue)),
				("highlighter foreground", () => highlighter.Foreground = new SolidColorBrush(Colors.DarkRed)),
				("caret", () => textBlock.RenderCaret = (At(32), brush)),
				("caret moved", () => textBlock.RenderCaret = (At(31) + 1, brush)),
				("ranges cleared", () => highlighter.Ranges.Clear()),
				("selection cleared", () => textBlock.Selection = new(0, 0)),
			};
			foreach (var (name, change) in changes)
			{
				change();
				await WindowHelper.WaitForIdle();
				var (banded, expected) = await RenderPair(textBlock, oneRecording, window, 1);
				Assert.AreEqual(0, CountDifferences(banded, expected), $"Pixels that differ after: {name}.");
			}
		}
		finally
		{
			Uno.WinRTFeatureConfiguration.Accessibility.HighContrastOverride = originalHighContrast;
			Application.Current.HighContrastAdjustment = originalAdjustment;
			WindowHelper.WindowContent = null;
		}
	}

	[TestMethod]
	public async Task When_Selection_Jumps_Far_Invalidates_In_Constant_Time()
	{
		// Select-all, and a selection that jumps from the top to the end, invalidate what they cover without a call per
		// band in between.
		var text = new StringBuilder();
		while (text.Length < 200_000)
		{
			text.Append("lorem ipsum dolor sit amet ").Append(text.Length).Append('\n');
		}
		var textBlock = new TextBlock { Text = text.ToString(), IsTextSelectionEnabled = true, VerticalAlignment = VerticalAlignment.Top };
		await UITestHelper.Load(new ScrollViewer { Width = 300, Height = 300, Content = textBlock });
		textBlock.RenderSelection = true;
		var bands = TextBandHost.Find(textBlock.Visual) ?? throw new AssertFailedException("The text is banded.");
		Assert.IsGreaterThan(100, bands.Count);
		var length = textBlock.Text.Length;

		int InvalidationsOf(Action change)
		{
			var before = bands.BandInvalidationsForTesting;
			change();
			return bands.BandInvalidationsForTesting - before;
		}

		Assert.AreEqual(0, InvalidationsOf(() => textBlock.Selection = new TextBlock.Range(0, length)), "Select-all: the layers' generations.");
		Assert.AreEqual(0, InvalidationsOf(() => textBlock.Selection = new TextBlock.Range(0, 0)), "Cleared.");
		Assert.IsLessThanOrEqualTo(4, InvalidationsOf(() => textBlock.Selection = new TextBlock.Range(10, 40)), "A selection at the top.");
		Assert.IsLessThanOrEqualTo(8, InvalidationsOf(() => textBlock.Selection = new TextBlock.Range(length - 40, length - 10)), "Jumped to the end: the old and the new selection's bands.");
		await WindowHelper.WaitForIdle();
	}

	private const TextDrawLayers Fills = TextDrawLayers.Fills;
	private const TextDrawLayers Glyphs = TextDrawLayers.Glyphs;
	private const TextDrawLayers Top = TextDrawLayers.Top;

	// Bands 0 to 2 are visible, band 3 isn't: the viewport ends halfway between their first lines.
	private static async Task<(TextBandHost bands, List<(int band, TextDrawLayers layer)> records, Func<int, int> at)> LoadWithRecords(TextBlock textBlock)
	{
		textBlock.FontSize = 6;
		var scrollViewer = new ScrollViewer { Width = 300, Height = 100, Content = textBlock };
		await UITestHelper.Load(scrollViewer);
		var parsed = textBlock.ParsedText;
		scrollViewer.Height = (parsed.GetVisualLine(64).Bounds.Top + parsed.GetVisualLine(96).Bounds.Top) / 2;
		textBlock.RenderSelection = true;
		await UITestHelper.WaitForRender(2);
		await WindowHelper.WaitForIdle();
		Assert.AreEqual(scrollViewer.Height, scrollViewer.ActualHeight, 0.5, "The viewport fits the window.");
		var bands = TextBandHost.Find(textBlock.Visual) ?? throw new AssertFailedException("The text is banded.");
		var records = new List<(int band, TextDrawLayers layer)>();
		bands.RecordsForTesting = records;
		return (bands, records, line => parsed.GetVisualLine(line).Start);
	}

	private static async Task ExpectRecords(TextBlock textBlock, List<(int band, TextDrawLayers layer)> records, Action change, params (int band, TextDrawLayers layer)[] expected)
	{
		records.Clear();
		change();
		await UITestHelper.WaitForRender(2);
		await WindowHelper.WaitForIdle();
		CollectionAssert.AreEquivalent(expected, records, $"Recorded: {string.Join(", ", records)}.");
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
			lines.Add(parsed.GetLineDrawAt(line, 0));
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

	[TestMethod]
	[PlatformSensitive]
	public async Task When_Placed_Within_The_Same_Pixel_The_Bands_Record_Again()
	{
		// Unwrapped text keeps its lines at any width, so an arrange at a new width keeps the layout and only places the
		// lines there (centered here). Inside the same whole pixel the band boxes keep their size, so only the new layout
		// records the bands again: they must draw the placement one recording of the text draws.
		var textBlock = new TextBlock
		{
			Text = LinesOfText(300),
			FontSize = 12,
			TextAlignment = TextAlignment.Center,
			HorizontalAlignment = HorizontalAlignment.Left,
			VerticalAlignment = VerticalAlignment.Top,
			UseLayoutRounding = false,
		};
		var host = new ScrollViewer { Width = 600, Height = 400, UseLayoutRounding = false, Content = textBlock };
		await UITestHelper.Load(host);
		try
		{
			await WaitForFonts(textBlock);
			var d = textBlock.DesiredSize.Width;
			var w = Math.Ceiling(d) - 0.02;
			Assert.IsGreaterThan(d + 0.1, w, $"desired {d}: needs room inside the pixel");
			host.Width = w;
			await WindowHelper.WaitForIdle();
			Assert.IsGreaterThan(0, textBlock.BandCountForTesting, "The text is banded.");
			var placed = (UnicodeText)textBlock.ParsedText;
			var bands = TextBandHost.Find(textBlock.Visual) ?? throw new AssertFailedException("The text is banded.");
			var records = new List<(int band, TextDrawLayers layer)>();
			bands.RecordsForTesting = records;

			textBlock.HorizontalAlignment = HorizontalAlignment.Stretch;
			textBlock.UpdateLayout();
			await UITestHelper.WaitForRender(2);
			await WindowHelper.WaitForIdle();
			var replaced = (UnicodeText)textBlock.ParsedText;
			Assert.IsTrue(replaced.SharesLinesWith(placed), "The arrange should keep the lines.");
			Assert.AreNotEqual(placed.AvailableSize.Width, replaced.AvailableSize.Width, "The arrange should place them at the new width.");
			Assert.Contains((0, TextDrawLayers.Glyphs), records, $"The first band should record the placed lines again: {string.Join(", ", records)}.");
			bands.RecordsForTesting = null;

			var width = Math.Max(textBlock.ActualWidth, replaced.AvailableSize.Width);
			var window = new Windows.Foundation.Rect(0, 0, width, 100);
			var oneRecording = CreateOneRecording(textBlock);
			oneRecording.Size = new Vector2((float)width, (float)textBlock.ActualHeight);
			var (banded, expected) = await RenderPair(textBlock, oneRecording, window, 1f);
			Assert.IsGreaterThan(0, CountDifferences(expected, new byte[expected.Length]), "The text is drawn.");
			Assert.AreEqual(0, CountDifferences(banded, expected), "Pixels that differ.");
		}
		finally
		{
			WindowHelper.WindowContent = null;
		}
	}
}
