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
using Microsoft.UI.Xaml.Documents.BlockLayout;
using Microsoft.UI.Xaml.Media;
using Uno.UI.DevTools.Input;
using Uno.UI.RuntimeTests.Helpers;
using Windows.Foundation;
using Windows.UI.Input.Preview.Injection;
using static Private.Infrastructure.TestServices;

namespace Uno.UI.RuntimeTests.Tests.Windows_UI_Xaml_Controls;

// The bands of a long RichTextBlock page: a page of 128 lines or more draws in bands of 32 page lines, which a change
// records again only where it touches them, and an overflow element's page has bands of its own.
[TestClass]
[RunsOnUIThread]
[PlatformCondition(ConditionMode.Exclude, RuntimeTestPlatforms.SkiaWasm)]
public class Given_RichTextBlock_Bands
{
	private static readonly string[] Latin = "lorem ipsum dolor sit amet consectetur adipiscing elit sed do eiusmod tempor incididunt ut labore et dolore magna aliqua enim ad minim veniam quis nostrud exercitation ullamco laboris nisi aliquip ex ea commodo consequat".Split(' ');

	// Paragraphs of 40 to 120 characters, so that a narrow page wraps most of them into one to three lines.
	private static string ParagraphText(int index)
	{
		var text = new StringBuilder();
		var target = 40 + (index * 37) % 81;
		var word = index * 5;
		while (text.Length < target)
		{
			if (text.Length > 0)
			{
				text.Append(' ');
			}
			text.Append(Latin[(word++ * 7) % Latin.Length]);
		}
		return text.ToString();
	}

	// Formatted paragraphs: larger and smaller runs, bold, a link, an inline UI container, and a tight line height so that
	// glyphs reach into the neighbouring paragraphs' lines (their fills meet those descenders).
	private static Paragraph CreateParagraph(int index, bool formatted)
	{
		var paragraph = new Paragraph();
		var text = ParagraphText(index);
		if (!formatted)
		{
			paragraph.Inlines.Add(new Run { Text = text });
			return paragraph;
		}

		var split = text.Length / 2;
		paragraph.Inlines.Add(new Run { Text = text[..split] });
		Inline second = (index % 4) switch
		{
			0 => new Run { Text = text[split..], FontSize = 7 },
			1 => new Bold { Inlines = { new Run { Text = text[split..] } } },
			2 when index % 3 == 0 => new Hyperlink { Inlines = { new Run { Text = text[split..] } } },
			_ => new Run { Text = text[split..], FontSize = 3 },
		};
		paragraph.Inlines.Add(second);
		if (index == 5)
		{
			paragraph.Inlines.Add(new InlineUIContainer { Child = new Border { Width = 12, Height = 6, Background = new SolidColorBrush(Colors.Green) } });
			paragraph.Inlines.Add(new Run { Text = " after the container" });
		}
		return paragraph;
	}

	private static RichTextBlock CreateText(int paragraphs, bool formatted, FlowDirection flow, double width = 160, bool oneLine = false)
	{
		var text = new RichTextBlock
		{
			Width = width,
			FontSize = 4,
			FlowDirection = flow,
			TextWrapping = TextWrapping.Wrap,
			VerticalAlignment = VerticalAlignment.Top,
			Foreground = new SolidColorBrush(Colors.Black),
			SelectionHighlightColor = new SolidColorBrush(global::Windows.UI.Color.FromArgb(255, 120, 170, 255)),
		};
		if (formatted)
		{
			// Glyphs past their line's box: the 7 pt runs' ascenders and descenders reach the lines around them.
			text.LineStackingStrategy = LineStackingStrategy.BlockLineHeight;
			text.LineHeight = 5;
		}
		for (var i = 0; i < paragraphs; i++)
		{
			text.Blocks.Add(oneLine ? new Paragraph { Inlines = { new Run { Text = ParagraphText(i)[..20] } } } : CreateParagraph(i, formatted));
		}
		return text;
	}

	// A master page of 140 lines beside its overflow (or above it), both tall enough to show four bands, in a scroll viewer.
	private static async Task<(ScrollViewer viewer, RichTextBlock master, RichTextBlockOverflow overflow)> LoadWithOverflow(int paragraphs, bool formatted, FlowDirection flow, Orientation orientation = Orientation.Horizontal, bool oneLine = false, int masterLines = 140)
	{
		var master = CreateText(paragraphs, formatted, flow, oneLine: oneLine);
		master.MaxLines = masterLines;
		var overflow = new RichTextBlockOverflow { Width = 160, FlowDirection = flow, VerticalAlignment = VerticalAlignment.Top };
		master.OverflowContentTarget = overflow;
		var viewer = new ScrollViewer
		{
			Width = 360,
			Height = 760,
			Background = new SolidColorBrush(Colors.White),
			Content = new StackPanel { Orientation = orientation, Spacing = 8, Children = { master, overflow } },
		};
		await UITestHelper.Load(viewer);
		await WindowHelper.WaitForIdle();
		Assert.IsNotNull(TextBandHost.Find(master.Visual), "The master's page is banded.");
		Assert.IsNotNull(TextBandHost.Find(overflow.Visual), "The overflow's page is banded.");
		return (viewer, master, overflow);
	}

	// One recording of the whole page: the painter's own paint of every layer, placed as the element's visual is (a
	// right-to-left element mirrors it).
	private static Visual OneRecording(FrameworkElement element, RichTextBlock master)
		=> new TextBandTestHelper.PaintVisual(element.Visual.Compositor, (in Visual.PaintingSession session) =>
			RichTextPagePainter.Paint(element, PageOf(element), master, session));

	private static PageNode PageOf(FrameworkElement element)
		=> element switch
		{
			RichTextBlock text => text.GetPageNode()!,
			RichTextBlockOverflow overflow => overflow.GetPageNode()!,
			_ => throw new ArgumentException(nameof(element)),
		};

	private static TextBandHost Bands(FrameworkElement element)
		=> TextBandHost.Find(element.Visual) ?? throw new AssertFailedException($"{element.GetType().Name} is banded.");

	// The banded element against one recording of its page, in windows around the given page lines, after the live frames
	// recorded what is in view: the pixels that differ (exactly under Skia, by more than one level per channel under WebGPU). The inline UI containers' own visuals draw only with the element,
	// so their boxes are left out.
	private static async Task<int> Compare(FrameworkElement element, RichTextBlock master, params int[] aroundLines)
	{
		await UITestHelper.WaitForRender(3);
		var lines = Bands(element).Page!;
		var one = OneRecording(element, master);
		var differences = 0;
		foreach (var line in aroundLines)
		{
			var y = lines.GetLineTop(Math.Min(line, lines.LineCount - 1));
			var window = new Rect(0, Math.Max(0, y - 60), element.ActualWidth, 120);
			one.Size = new Vector2((float)element.ActualWidth, (float)element.ActualHeight);
			one.TransformMatrix = element.Visual.TransformMatrix;
			var banded = await TextBandTestHelper.Render(element.Visual, element.Visual, window);
			var expected = await TextBandTestHelper.Render(element.Visual, one, window);
			Assert.IsGreaterThan(expected.Length / 4 / 50, TextBandTestHelper.CountDifferences(expected, new byte[expected.Length]), $"The text is drawn around line {line}.");
			foreach (var child in ContainerBoxes(element))
			{
				Erase(banded, window, child);
				Erase(expected, window, child);
			}
			differences += TextBandTestHelper.CountDifferences(banded, expected);
		}
		return differences;
	}

	private static IEnumerable<Rect> ContainerBoxes(FrameworkElement element)
	{
		if (element is RichTextBlock text)
		{
			foreach (var block in text.Blocks)
			{
				foreach (var inline in ((Paragraph)block).Inlines)
				{
					if (inline is InlineUIContainer { Child: FrameworkElement child } && child.IsLoaded)
					{
						var box = child.TransformToVisual(element).TransformBounds(new Rect(0, 0, child.ActualWidth, child.ActualHeight));
						yield return new Rect(box.X - 1, box.Y - 1, box.Width + 2, box.Height + 2);
					}
				}
			}
		}
	}

	private static void Erase(byte[] pixels, Rect window, Rect box)
	{
		var width = (int)Math.Ceiling(window.Width);
		var height = pixels.Length / 4 / width;
		for (var y = Math.Max(0, (int)(box.Top - window.Y)); y < Math.Min(height, (int)Math.Ceiling(box.Bottom - window.Y)); y++)
		{
			for (var x = Math.Max(0, (int)box.Left); x < Math.Min(width, (int)Math.Ceiling(box.Right)); x++)
			{
				Array.Clear(pixels, (y * width + x) * 4, 4);
			}
		}
	}

	// The flat index of the first character of page line `line` of the element's page.
	private static int IndexOfLine(FrameworkElement element, int line)
	{
		var lines = Bands(element).Page!;
		var child = lines.FindChild(line);
		var records = RichTextPagePainter.GetRecords(lines.GetChild(child))!;
		var record = records[line - lines.GetFirstLine(child)];
		// Lines of plain runs: node indices are the engine's, up to the paragraph's objects.
		return lines.GetFlatStart(child) + record.Line.Info.Start;
	}

	[TestMethod]
	[DataRow(FlowDirection.LeftToRight)]
	[DataRow(FlowDirection.RightToLeft)]
	public async Task When_RichTextBlock_Banded_Renders_As_One_Recording(FlowDirection flow)
	{
		try
		{
			var (viewer, master, overflow) = await LoadWithOverflow(2500, formatted: true, flow);
			var failures = new List<string>();
			async Task Step(string what)
			{
				await WindowHelper.WaitForIdle();
				var inMaster = await Compare(master, master, 32, 64, 96, 136);
				var inOverflow = await Compare(overflow, master, 0, 32, 64, 96);
				if (inMaster + inOverflow != 0)
				{
					failures.Add($"{what}: {inMaster} px in the master, {inOverflow} px in the overflow");
				}
			}

			await Step("fresh");

			// A selection across the page break, through the formatted paragraphs whose glyphs reach their neighbours.
			Assert.IsTrue(master.Focus(FocusState.Programmatic), "The text takes focus, so its selection is drawn.");
			await WindowHelper.WaitForIdle();
			master.Selection = new(IndexOfLine(master, 130) + 3, IndexOfLine(overflow, 3) + 5);
			await Step("a selection across the page break");

			// A highlighter across the band edge at line 32.
			var highlighter = new TextHighlighter { Background = new SolidColorBrush(global::Windows.UI.Color.FromArgb(160, 255, 220, 0)) };
			var start = IndexOfLine(master, 30);
			highlighter.Ranges.Add(new TextRange { StartIndex = start, Length = IndexOfLine(master, 35) - start });
			master.TextHighlighters.Add(highlighter);
			await Step("a highlighter across the band edge at line 32");
			highlighter.Ranges[0] = new TextRange { StartIndex = start + 40, Length = IndexOfLine(master, 66) - start };
			await Step("the highlighter moved across the band edge at line 64");

			master.Blocks.Insert(12, CreateParagraph(9999, formatted: true));
			await Step("a paragraph added near the top");
			master.Blocks.RemoveAt(30);
			await Step("a paragraph removed");
			((Run)((Paragraph)master.Blocks[40]).Inlines[0]).Text = "a run's text changed to a longer one, which wraps onto more lines than before";
			await Step("a run's text changed");

			master.Width = 150;
			overflow.Width = 150;
			await Step("resized");

			viewer.ChangeView(null, viewer.ScrollableHeight / 2, null, disableAnimation: true);
			await WindowHelper.WaitForIdle();
			await UITestHelper.WaitForRender(3);
			viewer.ChangeView(null, 0, null, disableAnimation: true);
			await Step("scrolled away and back");

			Assert.AreEqual(0, failures.Count, string.Join("; ", failures));
		}
		finally
		{
			WindowHelper.WindowContent = null;
		}
	}

	// A paragraph across the band edge at line 32, its lines so close that each line's underline crosses the descenders of
	// the line above: the bands draw it as one recording does (each band's part of the paragraph is its own run of ink).
	[TestMethod]
	public async Task When_Paragraph_Crosses_A_Band_Edge_Then_Its_Ink_Draws_As_One_Recording()
	{
		try
		{
			var text = new RichTextBlock
			{
				Width = 160,
				FontSize = 12,
				LineStackingStrategy = LineStackingStrategy.BlockLineHeight,
				LineHeight = 1,
				TextWrapping = TextWrapping.Wrap,
				VerticalAlignment = VerticalAlignment.Top,
			};
			for (var i = 0; i < 30; i++)
			{
				text.Blocks.Add(new Paragraph { Inlines = { new Run { Text = "lorem" } } });
			}
			var crossing = new Paragraph();
			for (var i = 0; i < 40; i++)
			{
				crossing.Inlines.Add(new Run
				{
					Text = "gjpqy ",
					Foreground = new SolidColorBrush(i % 2 == 0 ? Colors.Red : Colors.Blue),
					TextDecorations = global::Windows.UI.Text.TextDecorations.Underline,
				});
			}
			text.Blocks.Add(crossing);
			for (var i = 0; i < 200; i++)
			{
				text.Blocks.Add(new Paragraph { Inlines = { new Run { Text = "lorem" } } });
			}
			await UITestHelper.Load(new ScrollViewer { Width = 200, Height = 400, Background = new SolidColorBrush(Colors.White), Content = text });
			var lines = Bands(text).Page!;
			var child = lines.FindChild(UnicodeText.LinesPerChunk);
			Assert.IsLessThan(UnicodeText.LinesPerChunk, lines.GetFirstLine(child), "The paragraph starts before the band edge.");
			Assert.IsGreaterThan(UnicodeText.LinesPerChunk, lines.GetFirstLine(child + 1), "It ends after it.");

			Assert.AreEqual(0, await Compare(text, text, UnicodeText.LinesPerChunk), "The bands draw the paragraph as one recording does.");
		}
		finally
		{
			WindowHelper.WindowContent = null;
		}
	}

	// A paragraph crossing page line 32 draws its ink in two parts there, on every page of more than 32 lines, banded or
	// not, so that a band draws as the whole page does: the strikethrough of its line 32 is over the descenders of its
	// line 31. (WinUI draws all of a paragraph's decorations under its glyphs; this is the one place the order differs.)
	[TestMethod]
	[RequiresScaling(1f)]
	public async Task When_Paragraph_Crosses_Page_Line_32_Then_The_Line_Below_Draws_Its_Decorations_Over_It()
	{
		var text = new RichTextBlock
		{
			Width = 320,
			FontSize = 40,
			LineStackingStrategy = LineStackingStrategy.BlockLineHeight,
			LineHeight = 16,
			VerticalAlignment = VerticalAlignment.Top,
			Foreground = new SolidColorBrush(Colors.Red),
		};
		for (var i = 0; i < 31; i++)
		{
			text.Blocks.Add(new Paragraph { Inlines = { new Run { Text = "a" } } });
		}
		// Page lines 31 and 32: red descenders, then a struck-through black line, in one paragraph.
		text.Blocks.Add(new Paragraph
		{
			Inlines =
			{
				new Run { Text = "gjpqy gjpq" },
				new LineBreak(),
				new Run { Text = "xxxxxxxxxxxxxx", Foreground = new SolidColorBrush(Colors.Black), TextDecorations = global::Windows.UI.Text.TextDecorations.Strikethrough },
			},
		});
		for (var i = 0; i < 8; i++)
		{
			text.Blocks.Add(new Paragraph { Inlines = { new Run { Text = "a" } } });
		}
		var host = new Border { Width = 340, Height = 700, Background = new SolidColorBrush(Colors.White), Child = text };
		try
		{
			await UITestHelper.Load(host);
			Assert.IsNull(TextBandHost.Find(text.Visual), "A page of 40 lines isn't banded: the cut is the page's own.");
			var shot = await UITestHelper.ScreenShot(host);

			// The strikethrough's rows: its line, red included where the descenders are over it, from end to end.
			bool IsRed(global::Windows.UI.Color pixel) => pixel.R > 200 && pixel.G < 60 && pixel.B < 60;
			bool IsInk(global::Windows.UI.Color pixel) => pixel.R < 220 && pixel.G < 220 && pixel.B < 220 && !IsRed(pixel);
			var (rows, red, redNearby) = (0, 0, 0);
			for (var y = 1; y < shot.Height - 1; y++)
			{
				var (left, right, covered) = (-1, -1, 0);
				for (var x = 0; x < shot.Width; x++)
				{
					if (IsInk(shot.GetPixel(x, y)))
					{
						(left, right) = (left < 0 ? x : left, x);
					}
				}
				for (var x = Math.Max(0, left); x <= right; x++)
				{
					covered += IsInk(shot.GetPixel(x, y)) || IsRed(shot.GetPixel(x, y)) ? 1 : 0;
				}
				if (right - left < 100 || covered < (right - left + 1) * 9 / 10)
				{
					continue;
				}

				rows++;
				for (var x = left; x <= right; x++)
				{
					red += IsRed(shot.GetPixel(x, y)) ? 1 : 0;
					redNearby += IsRed(shot.GetPixel(x, y - 1)) || IsRed(shot.GetPixel(x, y + 1)) ? 1 : 0;
				}
			}

			Assert.IsGreaterThan(0, rows, "The strikethrough of page line 32 is drawn.");
			Assert.IsGreaterThan(0, redNearby, "The descenders of page line 31 reach it.");
			Assert.AreEqual(0, red, $"Page line 32's strikethrough is drawn over page line 31's descenders ({rows} rows).");
		}
		finally
		{
			WindowHelper.WindowContent = null;
		}
	}

	// A band draws its paragraphs from the first one that holds its lines, found by binary search over the page's
	// paragraphs, not by a walk from the first paragraph.
	[TestMethod]
	public async Task When_Painter_Finds_Band_Paragraphs_In_Log_Time()
	{
		try
		{
			var text = CreateText(2500, formatted: false, FlowDirection.LeftToRight);
			await UITestHelper.Load(new ScrollViewer { Width = 200, Height = 300, Content = text });
			var bands = Bands(text);
			var lines = bands.Page!;
			var last = (lines.LineCount - 1) / UnicodeText.LinesPerChunk * UnicodeText.LinesPerChunk;
			// Counted inside the paint, so live frames painting other bands meanwhile don't count.
			var (steps, visited) = (-1, -1);
			var draw = new TextBandTestHelper.PaintVisual(text.Visual.Compositor, (in Visual.PaintingSession session) =>
			{
				RichTextPageLines.SearchStepsForTesting = 0;
				lines.Paint(session, last, UnicodeText.LinesPerChunk, TextDrawLayers.Glyphs);
				(steps, visited) = (RichTextPageLines.SearchStepsForTesting, RichTextPagePainter.ChildrenVisitedForTesting);
			})
			{
				Size = new Vector2((float)text.ActualWidth, (float)text.ActualHeight),
			};

			var top = lines.GetLineTop(last);
			await TextBandTestHelper.Render(text.Visual, draw, new Rect(0, top, text.ActualWidth, 40));

			var bound = (int)Math.Ceiling(Math.Log2(lines.ChildCount)) + 2;
			Assert.IsGreaterThan(0, visited, "The band was painted.");
			Assert.IsLessThanOrEqualTo(bound, steps, $"The band's first paragraph is found in at most {bound} steps among {lines.ChildCount}.");
			Assert.IsLessThanOrEqualTo(UnicodeText.LinesPerChunk + 1, visited, "The paint visits only the band's paragraphs.");
		}
		finally
		{
			WindowHelper.WindowContent = null;
		}
	}

	// A mouse drag that moves the selection by a few characters records the one or two bands of the characters it moved
	// over, a hover over a link the bands of the link's paragraph, and a scroll over recorded bands nothing.
	[TestMethod]
	public async Task When_Selected_Hovered_Or_Scrolled_Then_Only_Touched_Bands_Record()
	{
		try
		{
			var text = CreateText(2500, formatted: false, FlowDirection.LeftToRight);
			// A link in the paragraph at about line 50.
			var linked = (Paragraph)text.Blocks[30];
			var link = new Hyperlink { Inlines = { new Run { Text = "a link to hover" } } };
			linked.Inlines.Add(link);
			var viewer = new ScrollViewer { Width = 200, Height = 700, Background = new SolidColorBrush(Colors.White), Content = text };
			await UITestHelper.Load(viewer);
			await WindowHelper.WaitForIdle();
			var bands = Bands(text);
			var records = new List<(int band, TextDrawLayers layer)>();
			bands.RecordsForTesting = records;
			await UITestHelper.WaitForRender(3);

			async Task<(int band, TextDrawLayers layer)[]> Recorded(Func<Task> change)
			{
				records.Clear();
				await change();
				await WindowHelper.WaitForIdle();
				await UITestHelper.WaitForRender(3);
				return records.Distinct().ToArray();
			}

			var injector = InputInjector.TryCreate() ?? throw new InvalidOperationException("No input injector.");
			using var mouse = injector.GetMouse();
			var bounds = text.GetAbsoluteBounds();
			var lineTop = bands.Page!.GetLineTop(40);
			var y = bounds.Y + lineTop + 2;
			mouse.MoveTo(new Point(bounds.X + 10, y));
			await WindowHelper.WaitForIdle();
			mouse.Press();
			mouse.MoveTo(new Point(bounds.X + 40, y));
			await WindowHelper.WaitForIdle();
			await UITestHelper.WaitForRender(3);

			var step = await Recorded(async () =>
			{
				mouse.MoveTo(new Point(bounds.X + 48, y));
				await Task.CompletedTask;
			});
			var stepBands = step.Select(r => r.band).Distinct().ToArray();
			Assert.IsTrue(stepBands.Length is >= 1 and <= 2, $"A selection step records one or two bands: [{string.Join(", ", step)}].");
			Assert.IsTrue(step.All(r => r.layer is TextDrawLayers.Fills or TextDrawLayers.Glyphs), $"A selection step records fills and glyphs: [{string.Join(", ", step)}].");
			mouse.Release();
			await WindowHelper.WaitForIdle();

			var linkBox = link.ContentStart!.GetCharacterRect(LogicalDirection.Forward);
			var linkPoint = new Point(bounds.X + linkBox.X + 4, bounds.Y + linkBox.Y + linkBox.Height / 2);
			var linkLines = bands.Page!;
			var linkBand = linkLines.GetFirstLine(text.Blocks.IndexOf(linked) - (int)linkLines.Page.GetFirstChildIndex()) / UnicodeText.LinesPerChunk;
			mouse.MoveTo(new Point(linkPoint.X, linkPoint.Y + 30));
			await WindowHelper.WaitForIdle();
			await UITestHelper.WaitForRender(3);
			var hover = await Recorded(async () =>
			{
				mouse.MoveTo(linkPoint);
				await Task.CompletedTask;
			});
			var hoverBands = hover.Select(r => r.band).Distinct().ToArray();
			Assert.IsTrue(hoverBands.Length is >= 1 and <= 2 && hoverBands.Contains(linkBand), $"A hover over the link records its paragraph's bands (band {linkBand}): [{string.Join(", ", hover)}].");
			mouse.MoveTo(new Point(bounds.Right + 20, bounds.Y + 20));
			await WindowHelper.WaitForIdle();

			viewer.ChangeView(null, 40, null, disableAnimation: true);
			await WindowHelper.WaitForIdle();
			await UITestHelper.WaitForRender(3);
			viewer.ChangeView(null, 0, null, disableAnimation: true);
			await WindowHelper.WaitForIdle();
			await UITestHelper.WaitForRender(3);
			var scrolled = await Recorded(async () =>
			{
				viewer.ChangeView(null, 40, null, disableAnimation: true);
				await WindowHelper.WaitForIdle();
				await UITestHelper.WaitForRender(2);
				viewer.ChangeView(null, 0, null, disableAnimation: true);
			});
			Assert.AreEqual(0, scrolled.Length, $"A scroll over recorded bands records nothing: [{string.Join(", ", scrolled)}].");
		}
		finally
		{
			WindowHelper.WindowContent = null;
		}
	}

	// A selection step whose end crosses the page break records one band in the master (its last) and one in the overflow
	// (its first). The step is set from code: a mouse drag in the master stops at the end of its page.
	[TestMethod]
	public async Task When_Selection_Steps_Across_The_Page_Break_Then_One_Band_Per_Element_Records()
	{
		try
		{
			var (viewer, master, overflow) = await LoadWithOverflow(2500, formatted: false, FlowDirection.LeftToRight, Orientation.Vertical);
			var (masterBands, overflowBands) = (Bands(master), Bands(overflow));
			// The page break in the middle of the view.
			viewer.ChangeView(null, masterBands.Page!.GetLineTop(139) - 200, null, disableAnimation: true);
			var (masterRecords, overflowRecords) = (new List<(int band, TextDrawLayers layer)>(), new List<(int band, TextDrawLayers layer)>());
			(masterBands.RecordsForTesting, overflowBands.RecordsForTesting) = (masterRecords, overflowRecords);
			Assert.IsTrue(master.Focus(FocusState.Programmatic), "The text takes focus, so its selection is drawn.");
			var start = IndexOfLine(master, 137) + 2;
			master.Selection = new(start, IndexOfLine(master, 139) + 2);
			await WindowHelper.WaitForIdle();
			await UITestHelper.WaitForRender(3);

			masterRecords.Clear();
			overflowRecords.Clear();
			master.Selection = new(start, IndexOfLine(overflow, 1) + 2);
			await WindowHelper.WaitForIdle();
			await UITestHelper.WaitForRender(3);

			var lastMasterBand = (masterBands.Page!.LineCount - 1) / UnicodeText.LinesPerChunk;
			CollectionAssert.AreEquivalent(new[] { lastMasterBand }, masterRecords.Select(r => r.band).Distinct().ToArray(), $"The master records its last band: [{string.Join(", ", masterRecords)}].");
			CollectionAssert.AreEquivalent(new[] { 0 }, overflowRecords.Select(r => r.band).Distinct().ToArray(), $"The overflow records its first band: [{string.Join(", ", overflowRecords)}].");
		}
		finally
		{
			WindowHelper.WindowContent = null;
		}
	}

	// A page break on a paragraph boundary: a selection step on one page records nothing on the other. (A range off a page
	// would otherwise map to that page's first or last line.)
	[TestMethod]
	public async Task When_Page_Breaks_Between_Paragraphs_Then_A_Step_Records_Only_Its_Page()
	{
		try
		{
			var (_, master, overflow) = await LoadWithOverflow(2500, formatted: false, FlowDirection.LeftToRight, oneLine: true);
			var (masterBands, overflowBands) = (Bands(master), Bands(overflow));
			Assert.AreEqual(IndexOfLine(master, 139) + 20 + 2, IndexOfLine(overflow, 0), "The page breaks between two paragraphs.");
			var (masterRecords, overflowRecords) = (new List<(int band, TextDrawLayers layer)>(), new List<(int band, TextDrawLayers layer)>());
			(masterBands.RecordsForTesting, overflowBands.RecordsForTesting) = (masterRecords, overflowRecords);
			Assert.IsTrue(master.Focus(FocusState.Programmatic), "The text takes focus, so its selection is drawn.");
			await UITestHelper.WaitForRender(3);

			async Task Step(int start, int end)
			{
				masterRecords.Clear();
				overflowRecords.Clear();
				master.Selection = new(start, end);
				await WindowHelper.WaitForIdle();
				await UITestHelper.WaitForRender(3);
			}

			// In the master, deep in it; then in the overflow, from nothing.
			await Step(IndexOfLine(master, 40) + 2, IndexOfLine(master, 40) + 5);
			Assert.AreEqual(0, overflowRecords.Count, $"A step in the master records nothing in the overflow: [{string.Join(", ", overflowRecords)}].");
			Assert.IsGreaterThan(0, masterRecords.Count, "The master records the step.");
			await Step(IndexOfLine(overflow, 40) + 2, IndexOfLine(overflow, 40) + 5);
			Assert.IsTrue(masterRecords.All(r => r.band == 1), $"A step into the overflow records in the master only the band it left: [{string.Join(", ", masterRecords)}].");
			await Step(IndexOfLine(overflow, 40) + 2, IndexOfLine(overflow, 40) + 8);
			Assert.AreEqual(0, masterRecords.Count, $"A step in the overflow records nothing in the master: [{string.Join(", ", masterRecords)}].");
		}
		finally
		{
			WindowHelper.WindowContent = null;
		}
	}

	// Band 0 of an overflow page deep in the text starts from the page's table, not from a walk over every block before it.
	[TestMethod]
	public async Task When_Deep_Overflow_Band_Paints_Then_It_Does_Not_Walk_The_Blocks_Before_It()
	{
		try
		{
			var (_, master, overflow) = await LoadWithOverflow(2500, formatted: false, FlowDirection.LeftToRight, oneLine: true, masterLines: 2000);
			var lines = Bands(overflow).Page!;
			Assert.IsGreaterThan(1900, (int)lines.Page.GetFirstChildIndex(), "The overflow's page starts deep in the text.");
			var walked = -1;
			var draw = new TextBandTestHelper.PaintVisual(overflow.Visual.Compositor, (in Visual.PaintingSession session) =>
			{
				RichTextPagePainter.BlocksWalkedForTesting = 0;
				lines.Paint(session, 0, UnicodeText.LinesPerChunk, TextDrawLayers.Fills);
				walked = RichTextPagePainter.BlocksWalkedForTesting;
			})
			{
				Size = new Vector2((float)overflow.ActualWidth, (float)overflow.ActualHeight),
			};
			// A highlight at the overflow's top, so that the paint reads its paragraphs' starts.
			master.TextHighlighters.Add(new TextHighlighter { Background = new SolidColorBrush(Colors.Yellow), Ranges = { new TextRange { StartIndex = IndexOfLine(overflow, 1), Length = 10 } } });
			// The table computes its paragraphs' starts once, walking the blocks before the page then: only a paint that
			// doesn't read them from the table walks the blocks again.
			lines.GetFlatStart(0);
			await TextBandTestHelper.Render(overflow.Visual, draw, new Rect(0, 0, overflow.ActualWidth, 40));

			Assert.AreEqual(0, walked, "Band 0's paint reads its paragraphs' start from the page's table.");
		}
		finally
		{
			WindowHelper.WindowContent = null;
		}
	}

	// An overflow taken out of the tree, then detached from its master, lets go of its bands and of the page they drew (no
	// arrange comes to do it).
	[TestMethod]
	public async Task When_Overflow_Is_Detached_Then_Its_Bands_And_Page_Are_Released()
	{
		var (master, overflow, page, band) = await Attach();
		try
		{
			((Panel)overflow.Parent).Children.Remove(overflow);
			await WindowHelper.WaitForIdle();
			master.OverflowContentTarget = null;
			await WindowHelper.WaitForIdle();
			Assert.IsNull(TextBandHost.Find(overflow.Visual), "The detached overflow has no bands.");

			for (var i = 0; i < 3; i++)
			{
				GC.Collect();
				GC.WaitForPendingFinalizers();
			}
			Assert.IsFalse(band.IsAlive, "The bands' visuals are collectible.");
			Assert.IsFalse(page.IsAlive, "The page they drew is collectible.");
			GC.KeepAlive(overflow);
		}
		finally
		{
			WindowHelper.WindowContent = null;
		}

		// Out of line, so that no local of the caller holds the page or a band.
		static async Task<(RichTextBlock master, RichTextBlockOverflow overflow, WeakReference page, WeakReference band)> Attach()
		{
			var (_, master, overflow) = await LoadWithOverflow(2500, formatted: false, FlowDirection.LeftToRight);
			var bands = Bands(overflow);
			await UITestHelper.WaitForRender(3);
			return (master, overflow, new WeakReference(bands.Page!.Page), new WeakReference(overflow.Visual.Children.InnerList[0]));
		}
	}

	// A RichTextBlock of a few paragraphs keeps one recording: no band host.
	[TestMethod]
	public async Task When_Short_Then_It_Keeps_One_Recording()
	{
		try
		{
			var text = CreateText(10, formatted: true, FlowDirection.LeftToRight);
			await UITestHelper.Load(text);
			Assert.IsNull(TextBandHost.Find(text.Visual), "A short page isn't banded.");
		}
		finally
		{
			WindowHelper.WindowContent = null;
		}
	}
}
