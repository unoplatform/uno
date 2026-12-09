using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.UI;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Documents;
using Microsoft.UI.Xaml.Media;
using Uno.UI.RuntimeTests.Helpers;
using Windows.Foundation;
using Windows.UI;
using static Private.Infrastructure.TestServices;
using static Uno.UI.RuntimeTests.Helpers.TextInkHelper;

#nullable enable

namespace Uno.UI.RuntimeTests.Tests.Windows_UI_Xaml_Controls;

// Where the ellipsis of a trimmed line is drawn, read from the ink: letters are the columns with ink in the upper half of
// the line, the ellipsis the widest run of short, low dots. As WinUI draws TextBlock.Text (default CharacterSpacing, a
// Language without digit substitution; measured at 100 % and 125 %), it takes the direction of the first character it
// replaces: cut inside a run, it follows the last visible character on that run's side (a Latin name cut in a
// right-to-left line reads "Hello wonder…"); cut at a word or direction boundary, it goes past the run before it, on the
// paragraph's side. WinUI draws it at the paragraph's end instead for Runs, a RichTextBlock, a non-zero CharacterSpacing
// or a Language such as ar-SA (microsoft/microsoft-ui-xaml#13083), so those rows run on Uno
// only.
[TestClass]
[RunsOnUIThread]
public partial class Given_TextTrimming_MixedDirection
{
	private const string He = "שלום עולם";
	private static readonly Color Latin = Colors.Red;
	private static readonly Color Hebrew = Colors.Blue;
	private static readonly Color Digits = Color.FromArgb(255, 0, 160, 0);
	private static readonly Color Text = Colors.Black;

	private static (string Text, Color Color)[] Content(string id) => id switch
	{
		"latin" => new[] { ("Hello wonderful world", Latin) },
		"hebrew" => new[] { (He + " ומלואו", Hebrew) },
		"he-latin" => new[] { (He + " ", Hebrew), ("Hello world", Latin) },
		"latin-he" => new[] { ("Hello ", Latin), (He + " ומלואו", Hebrew) },
		"he-digits" => new[] { (He + " ", Hebrew), ("1234567890", Digits) },
		"he-latin-long" => new[] { (He + " ומלואו ", Hebrew), ("Hello wonderful world", Latin) },
		"latin-he-long" => new[] { ("Hello wonderful ", Latin), (He + " ומלואו שלום", Hebrew) },
		"he-latin-he" => new[] { (He + " ", Hebrew), ("Hello world ", Latin), ("ומלואו", Hebrew) },
		"he-word-latin-he" => new[] { ("שלום ", Hebrew), ("Hello world ", Latin), ("עולם ומלואו", Hebrew) },
		"latin-he-latin" => new[] { ("Hello ", Latin), (He + " ", Hebrew), ("world again", Latin) },
		"break-he-latin" => new[] { ("Hello\n", Latin), (He + " ", Hebrew), ("Hello world", Latin) },
		_ => throw new ArgumentException(id),
	};

	private static Color ColorOf(char token) => token switch
	{
		'R' => Latin,
		'B' => Hebrew,
		'G' => Digits,
		_ => Text,
	};

	internal static TextBlock TextBlockOf(string content, bool useText, FlowDirection flowDirection, TextReadingOrder readingOrder, TextTrimming trimming, double width)
	{
		var textBlock = new TextBlock
		{
			Width = width,
			FontSize = 20,
			FlowDirection = flowDirection,
			TextReadingOrder = readingOrder,
			TextTrimming = trimming,
			Foreground = new SolidColorBrush(Text),
		};
		if (useText)
		{
			textBlock.Text = string.Concat(Content(content).Select(r => r.Text));
		}
		else
		{
			foreach (var (text, color) in Content(content))
			{
				textBlock.Inlines.Add(new Run { Text = text, Foreground = new SolidColorBrush(color) });
			}
		}
		return textBlock;
	}

	private static async Task<(Grid Host, RawBitmap Bitmap)> ShowRendered(FrameworkElement element)
	{
		var (host, bitmap) = await Show(element);
#if !HAS_UNO
		await UITestHelper.WaitForFrames();
		bitmap = await Capture(host);
#endif
		return (host, bitmap);
	}

	private static bool IsAnyInk(Color pixel)
		=> pixel.A > 128 && pixel.R + pixel.G + pixel.B < 560;

	private static bool IsInkOf(Color pixel, Color color)
		=> pixel.A > 128 && Math.Abs(pixel.R - color.R) + Math.Abs(pixel.G - color.G) + Math.Abs(pixel.B - color.B) < 90;

	// The rows of the last line of ink, allowing small gaps inside the line (the dots, diacritics).
	private static (int Top, int Bottom) LastLine(RawBitmap bitmap)
	{
		var rows = new bool[bitmap.Height];
		for (var y = 0; y < bitmap.Height; y++)
		{
			for (var x = 0; x < bitmap.Width; x++)
			{
				if (IsAnyInk(bitmap.GetPixel(x, y)))
				{
					rows[y] = true;
					break;
				}
			}
		}
		var bottom = Array.LastIndexOf(rows, true);
		Assert.IsTrue(bottom >= 0, "The text should be drawn");
		var top = bottom;
		while (top > 3 && (rows[top - 1] || rows[top - 2] || rows[top - 3]))
		{
			top--;
		}
		return (top, bottom);
	}

	// The line's ink, its middle row, and the ellipsis: the widest run of columns whose ink is short and below the middle,
	// in three dots, between columns of other ink.
	internal static (InkSpan Ellipsis, int Middle) FindEllipsis(RawBitmap bitmap, int top, int bottom)
	{
		int inkTop = int.MaxValue, inkBottom = -1;
		for (var y = top; y <= bottom; y++)
		{
			for (var x = 0; x < bitmap.Width; x++)
			{
				if (IsAnyInk(bitmap.GetPixel(x, y)))
				{
					inkTop = Math.Min(inkTop, y);
					inkBottom = Math.Max(inkBottom, y);
				}
			}
		}
		Assert.IsTrue(inkBottom >= 0, "The line should be drawn");
		var middle = inkTop + (inkBottom - inkTop) / 2;
		var scale = bitmap.Width / 340.0;
		var dotHeight = Math.Max(2, (int)Math.Round(4 * scale));

		var low = new bool[bitmap.Width];
		var other = new bool[bitmap.Width];
		for (var x = 0; x < bitmap.Width; x++)
		{
			int columnTop = int.MaxValue, columnBottom = -1;
			for (var y = inkTop; y <= inkBottom; y++)
			{
				if (IsAnyInk(bitmap.GetPixel(x, y)))
				{
					columnTop = Math.Min(columnTop, y);
					columnBottom = Math.Max(columnBottom, y);
				}
			}
			if (columnBottom >= 0)
			{
				if (columnTop >= middle && columnBottom - columnTop + 1 <= dotHeight)
				{
					low[x] = true;
				}
				else
				{
					other[x] = true;
				}
			}
		}

		var best = new InkSpan(int.MaxValue, -1);
		var bestDots = 0;
		int start = -1, end = -1, dots = 0;
		for (var x = 0; x <= bitmap.Width; x++)
		{
			if (x == bitmap.Width || other[x])
			{
				if (start >= 0 && dots >= 3 && (best.IsEmpty || end - start > best.Max - best.Min))
				{
					best = new InkSpan(start, end);
					bestDots = dots;
				}
				start = end = -1;
				dots = 0;
				continue;
			}
			if (low[x])
			{
				if (start < 0)
				{
					start = x;
				}
				if (end != x - 1)
				{
					dots++;
				}
				end = x;
			}
		}
		Assert.IsFalse(best.IsEmpty || best.Max - best.Min + 1 < 6 * scale, $"An ellipsis should be drawn between rows {top} and {bottom}");
		return (best, middle);
	}

	// The columns where a colour has ink above the line's middle: its letters.
	private static List<int> LetterColumns(RawBitmap bitmap, Color color, int top, int middle)
	{
		var columns = new List<int>();
		for (var x = 0; x < bitmap.Width; x++)
		{
			for (var y = top; y < middle; y++)
			{
				if (IsInkOf(bitmap.GetPixel(x, y), color))
				{
					columns.Add(x);
					break;
				}
			}
		}
		return columns;
	}

	// The expected order reads from left to right: a colour letter for letters of that colour (R Latin, B Hebrew, G digits,
	// K the block's Foreground) and "." for the ellipsis. "R.B": the Latin letters, then the ellipsis, then the Hebrew.
	// "K.K": letters on both sides of the ellipsis.
	private static string AssertOrder(RawBitmap bitmap, string expected, bool lastLine = false)
	{
		var (top, bottom) = lastLine ? LastLine(bitmap) : (0, bitmap.Height - 1);
		var (ellipsis, middle) = FindEllipsis(bitmap, top, bottom);
		var dot = expected.IndexOf('.');
		var found = new List<string> { $"ellipsis {ellipsis}" };
		var spans = new List<(int Position, InkSpan Span)>();
		foreach (var token in expected.Where(c => c != '.').Distinct())
		{
			var columns = LetterColumns(bitmap, ColorOf(token), top, middle);
			Assert.IsTrue(columns.Count > 0, $"Letters of {token} should be drawn on the line");
			var left = columns.Where(x => x < ellipsis.Min).ToList();
			var right = columns.Where(x => x > ellipsis.Max).ToList();
			found.Add($"{token}: left {(left.Count > 0 ? $"{left.Min()}..{left.Max()}" : "none")}, right {(right.Count > 0 ? $"{right.Min()}..{right.Max()}" : "none")}");
			var onLeft = expected.IndexOf(token) < dot;
			var onRight = expected.LastIndexOf(token) > dot;
			var message = $"Expected \"{expected}\": {string.Join("; ", found)}";
			Assert.AreEqual(onLeft, left.Count > 0, message);
			Assert.AreEqual(onRight, right.Count > 0, message);
			Assert.IsFalse(columns.Any(x => x >= ellipsis.Min && x <= ellipsis.Max), $"No letter should be drawn over the ellipsis. {message}");
			if (onLeft != onRight)
			{
				spans.Add((expected.IndexOf(token), new InkSpan(columns.Min(), columns.Max())));
			}
		}
		// Letters of different colours on the same side of the ellipsis keep the expected order.
		var ordered = spans.OrderBy(s => s.Position).ToList();
		for (var i = 1; i < ordered.Count; i++)
		{
			Assert.IsTrue(ordered[i - 1].Span.Max < ordered[i].Span.Min, $"Expected \"{expected}\": {string.Join("; ", found)}");
		}
		return string.Join("; ", found);
	}

	// TextBlock.Text: these rows run on native WinUI too and pass there.
	[TestMethod]
	[PlatformSensitive]
	[DataRow("latin", FlowDirection.RightToLeft, TextReadingOrder.UseFlowDirection, TextTrimming.CharacterEllipsis, 120, "K.")]
	[DataRow("latin", FlowDirection.RightToLeft, TextReadingOrder.UseFlowDirection, TextTrimming.WordEllipsis, 120, "K.")]
	[DataRow("latin", FlowDirection.LeftToRight, TextReadingOrder.DetectFromContent, TextTrimming.CharacterEllipsis, 120, "K.")]
	[DataRow("latin", FlowDirection.RightToLeft, TextReadingOrder.DetectFromContent, TextTrimming.CharacterEllipsis, 120, "K.")]
	public async Task When_Latin_Trimmed(string content, FlowDirection flowDirection, TextReadingOrder readingOrder, TextTrimming trimming, int width, string expected)
	{
		var sut = TextBlockOf(content, useText: true, flowDirection, readingOrder, trimming, width);
		try
		{
			var (_, bitmap) = await ShowRendered(sut);
			AssertOrder(bitmap, expected);
		}
		finally
		{
			WindowHelper.WindowContent = null;
		}
	}

	[TestMethod]
	// Needs a Hebrew fallback font, which only Windows is known to have here.
	[PlatformCondition(ConditionMode.Include, RuntimeTestPlatforms.SkiaWin32 | RuntimeTestPlatforms.NativeWinUI)]
	// Hebrew then Latin, a right-to-left paragraph cut inside the Latin: the ellipsis after the Latin, between the runs.
	[DataRow("he-latin", FlowDirection.RightToLeft, TextReadingOrder.DetectFromContent, TextTrimming.CharacterEllipsis, 160, TextAlignment.Left, "K.K")]
	[DataRow("he-latin", FlowDirection.LeftToRight, TextReadingOrder.DetectFromContent, TextTrimming.CharacterEllipsis, 160, TextAlignment.Left, "K.K")]
	[DataRow("he-latin", FlowDirection.RightToLeft, TextReadingOrder.DetectFromContent, TextTrimming.WordEllipsis, 180, TextAlignment.Left, "K.K")]
	[DataRow("he-latin", FlowDirection.RightToLeft, TextReadingOrder.DetectFromContent, TextTrimming.CharacterEllipsis, 160, TextAlignment.Center, "K.K")]
	[DataRow("he-latin", FlowDirection.RightToLeft, TextReadingOrder.DetectFromContent, TextTrimming.CharacterEllipsis, 160, TextAlignment.Right, "K.K")]
	// The same cut inside the Hebrew, the Latin run cut away whole: the ellipsis ends the Hebrew, on its left.
	[DataRow("he-latin", FlowDirection.RightToLeft, TextReadingOrder.DetectFromContent, TextTrimming.CharacterEllipsis, 100, TextAlignment.Left, ".K")]
	[DataRow("he-latin", FlowDirection.RightToLeft, TextReadingOrder.DetectFromContent, TextTrimming.CharacterEllipsis, 120, TextAlignment.Left, ".K")]
	// Latin then Hebrew, a left-to-right paragraph cut inside the Hebrew: the ellipsis on the Hebrew's left, between the runs.
	[DataRow("latin-he", FlowDirection.LeftToRight, TextReadingOrder.DetectFromContent, TextTrimming.CharacterEllipsis, 140, TextAlignment.Left, "K.K")]
	[DataRow("latin-he", FlowDirection.RightToLeft, TextReadingOrder.DetectFromContent, TextTrimming.CharacterEllipsis, 140, TextAlignment.Left, "K.K")]
	[DataRow("latin-he", FlowDirection.LeftToRight, TextReadingOrder.DetectFromContent, TextTrimming.WordEllipsis, 160, TextAlignment.Left, "K.K")]
	[DataRow("he-latin-he", FlowDirection.RightToLeft, TextReadingOrder.DetectFromContent, TextTrimming.WordEllipsis, 210, TextAlignment.Left, "K.K")]
	// Digits cut in a right-to-left paragraph: the ellipsis after the digits, on their right.
	[DataRow("he-digits", FlowDirection.RightToLeft, TextReadingOrder.DetectFromContent, TextTrimming.CharacterEllipsis, 160, TextAlignment.Left, "K.K")]
	// The paragraph in the control's direction: the run that is cut decides the side.
	[DataRow("hebrew", FlowDirection.LeftToRight, TextReadingOrder.UseFlowDirection, TextTrimming.CharacterEllipsis, 100, TextAlignment.Left, ".K")]
	[DataRow("latin-he", FlowDirection.RightToLeft, TextReadingOrder.UseFlowDirection, TextTrimming.CharacterEllipsis, 40, TextAlignment.Left, "K.")]
	[DataRow("latin-he", FlowDirection.RightToLeft, TextReadingOrder.UseFlowDirection, TextTrimming.CharacterEllipsis, 150, TextAlignment.Left, ".K")]
	[DataRow("he-latin", FlowDirection.LeftToRight, TextReadingOrder.UseFlowDirection, TextTrimming.CharacterEllipsis, 70, TextAlignment.Left, ".K")]
	[DataRow("he-latin", FlowDirection.LeftToRight, TextReadingOrder.UseFlowDirection, TextTrimming.CharacterEllipsis, 160, TextAlignment.Left, "K.")]
	// Cut at a word or direction boundary: the ellipsis takes the direction of the text it replaces, past the run before it.
	[DataRow("latin-he", FlowDirection.RightToLeft, TextReadingOrder.UseFlowDirection, TextTrimming.WordEllipsis, 90, TextAlignment.Left, ".K")]
	[DataRow("he-latin", FlowDirection.LeftToRight, TextReadingOrder.UseFlowDirection, TextTrimming.CharacterEllipsis, 110, TextAlignment.Left, "K.")]
	[DataRow("he-latin-he", FlowDirection.RightToLeft, TextReadingOrder.DetectFromContent, TextTrimming.WordEllipsis, 230, TextAlignment.Left, ".K")]
	// Text whose direction is its paragraph's: where it always was.
	[DataRow("hebrew", FlowDirection.RightToLeft, TextReadingOrder.DetectFromContent, TextTrimming.CharacterEllipsis, 100, TextAlignment.Left, ".K")]
	[DataRow("hebrew", FlowDirection.LeftToRight, TextReadingOrder.DetectFromContent, TextTrimming.WordEllipsis, 100, TextAlignment.Left, ".K")]
	public async Task When_Mixed_Line_Trimmed(string content, FlowDirection flowDirection, TextReadingOrder readingOrder, TextTrimming trimming, int width, TextAlignment alignment, string expected)
	{
		var sut = TextBlockOf(content, useText: true, flowDirection, readingOrder, trimming, width);
		sut.TextAlignment = alignment;
		try
		{
			var (_, bitmap) = await ShowRendered(sut);
			AssertOrder(bitmap, expected);
		}
		finally
		{
			WindowHelper.WindowContent = null;
		}
	}

	[TestMethod]
	[PlatformCondition(ConditionMode.Include, RuntimeTestPlatforms.SkiaWin32 | RuntimeTestPlatforms.NativeWinUI)] // Needs a Hebrew fallback font, which only Windows is known to have here.
	[DataRow("he-latin-long", FlowDirection.RightToLeft, 120, "K.K")]
	[DataRow("he-latin-long", FlowDirection.LeftToRight, 120, "K.K")]
	[DataRow("latin-he-long", FlowDirection.LeftToRight, 160, ".K")]
	[DataRow("latin-he-long", FlowDirection.RightToLeft, 160, ".K")]
	public async Task When_MaxLines_Trims_Mixed_Line(string content, FlowDirection flowDirection, int width, string expected)
	{
		// Two lines of wrapped text, the second trimmed by MaxLines: the same rule on the trimmed line.
		var sut = TextBlockOf(content, useText: true, flowDirection, TextReadingOrder.DetectFromContent, TextTrimming.CharacterEllipsis, width);
		sut.TextWrapping = TextWrapping.Wrap;
		sut.MaxLines = 2;
		try
		{
			var (_, bitmap) = await ShowRendered(sut);
			var (top, _) = LastLine(bitmap);
			Assert.IsTrue(top > 20 * bitmap.Width / 340.0, $"The text should wrap: its last line starts at row {top}");
			AssertOrder(bitmap, expected, lastLine: true);
		}
		finally
		{
			WindowHelper.WindowContent = null;
		}
	}

	[TestMethod]
	// Needs a Hebrew fallback font, which only Windows is known to have here.
	[PlatformCondition(ConditionMode.Include, RuntimeTestPlatforms.SkiaWin32 | RuntimeTestPlatforms.NativeWinUI)]
	// Cut inside a run of the line MaxLines ends early: the ellipsis follows it.
	[DataRow("he-word-latin-he", FlowDirection.RightToLeft, 130, "K.K")]
	[DataRow("latin-he-latin", FlowDirection.LeftToRight, 120, "K.K")]
	// The line fits and the next one starts in the paragraph's direction: the ellipsis at the paragraph's end.
	[DataRow("he-word-latin-he", FlowDirection.RightToLeft, 180, ".K")]
	[DataRow("latin-he-latin", FlowDirection.LeftToRight, 170, "K.")]
	public async Task When_MaxLines_Ends_Mixed_Line(string content, FlowDirection flowDirection, int width, string expected)
	{
		var sut = TextBlockOf(content, useText: true, flowDirection, TextReadingOrder.DetectFromContent, TextTrimming.CharacterEllipsis, width);
		sut.TextWrapping = TextWrapping.Wrap;
		sut.MaxLines = 1;
		try
		{
			var (_, bitmap) = await ShowRendered(sut);
			AssertOrder(bitmap, expected);
		}
		finally
		{
			WindowHelper.WindowContent = null;
		}
	}

	[TestMethod]
	// Needs a Hebrew fallback font, which only Windows is known to have here.
	[PlatformCondition(ConditionMode.Include, RuntimeTestPlatforms.SkiaWin32 | RuntimeTestPlatforms.NativeWinUI)]
	// After a hard line break, the second line is Hebrew then Latin in a left-to-right text. Cut inside the Hebrew: the
	// ellipsis ends the Hebrew, on its left.
	[DataRow(90, ".K")]
	// Cut inside the Latin: the line reads left to right with the whole text, so the ellipsis ends it on its right.
	[DataRow(150, "K.")]
	public async Task When_Later_Paragraph_Trimmed(int width, string expected)
	{
		var sut = TextBlockOf("break-he-latin", useText: true, FlowDirection.LeftToRight, TextReadingOrder.DetectFromContent, TextTrimming.CharacterEllipsis, width);
		try
		{
			var (_, bitmap) = await ShowRendered(sut);
			AssertOrder(bitmap, expected, lastLine: true);
		}
		finally
		{
			WindowHelper.WindowContent = null;
		}
	}

	[TestMethod]
	// Not on WinUI: there a Language with digit substitution, such as ar-SA, puts the ellipsis at the paragraph's end
	// (measured: ellipsis 4..14, letters 19..147 at 100 %; 4..15, letters 20..148 at 125 %, ".K"),
	// microsoft/microsoft-ui-xaml#13083. Needs a Hebrew fallback font.
	[PlatformCondition(ConditionMode.Include, RuntimeTestPlatforms.SkiaWin32)]
	public async Task When_Language_Mixed_Line_Trimmed()
	{
		// The same placement as with any other Language: cut inside the Latin, the ellipsis follows it.
		var sut = TextBlockOf("he-latin", useText: true, FlowDirection.RightToLeft, TextReadingOrder.DetectFromContent, TextTrimming.CharacterEllipsis, 150);
		sut.Language = "ar-SA";
		try
		{
			var (_, bitmap) = await ShowRendered(sut);
			AssertOrder(bitmap, "K.K");
		}
		finally
		{
			WindowHelper.WindowContent = null;
		}
	}

	[TestMethod]
	// Not on WinUI: there a non-zero CharacterSpacing puts the ellipsis at the paragraph's end (measured: ellipsis 6..16,
	// letters 21..157 at 100 % and 21..158 at 125 %, ".K"), microsoft/microsoft-ui-xaml#13083.
	// Needs a Hebrew fallback font.
	[PlatformCondition(ConditionMode.Include, RuntimeTestPlatforms.SkiaWin32)]
	public async Task When_CharacterSpacing_Mixed_Line_Trimmed()
	{
		// The same placement as with the default CharacterSpacing: cut inside the Latin, the ellipsis follows it.
		var sut = TextBlockOf("he-latin", useText: true, FlowDirection.RightToLeft, TextReadingOrder.DetectFromContent, TextTrimming.CharacterEllipsis, 160);
		sut.CharacterSpacing = 50;
		try
		{
			var (_, bitmap) = await ShowRendered(sut);
			AssertOrder(bitmap, "K.K");
		}
		finally
		{
			WindowHelper.WindowContent = null;
		}
	}

	// Runs and RichTextBlock: the same placement as for Text. Native WinUI puts the ellipsis at the paragraph's end there
	// (measured at 100 % and 125 %: "…Hello wonder" for the first row, the far left for "he-latin", the far right for
	// "latin-he"), microsoft/microsoft-ui-xaml#13083, so these rows are not run on WinUI.
	[TestMethod]
	[PlatformCondition(ConditionMode.Include, RuntimeTestPlatforms.SkiaWin32)] // Not on WinUI (above); needs a Hebrew fallback font.
	[DataRow("latin", FlowDirection.RightToLeft, TextReadingOrder.UseFlowDirection, 120, "R.")]
	[DataRow("he-latin", FlowDirection.RightToLeft, TextReadingOrder.DetectFromContent, 160, "R.B")]
	[DataRow("he-latin", FlowDirection.LeftToRight, TextReadingOrder.DetectFromContent, 160, "R.B")]
	[DataRow("latin-he", FlowDirection.LeftToRight, TextReadingOrder.DetectFromContent, 140, "R.B")]
	[DataRow("he-digits", FlowDirection.RightToLeft, TextReadingOrder.DetectFromContent, 160, "G.B")]
	[DataRow("hebrew", FlowDirection.LeftToRight, TextReadingOrder.UseFlowDirection, 100, ".B")]
	public async Task When_Mixed_Runs_Trimmed(string content, FlowDirection flowDirection, TextReadingOrder readingOrder, int width, string expected)
	{
		var sut = TextBlockOf(content, useText: false, flowDirection, readingOrder, TextTrimming.CharacterEllipsis, width);
		try
		{
			var (_, bitmap) = await ShowRendered(sut);
			AssertOrder(bitmap, expected);
		}
		finally
		{
			WindowHelper.WindowContent = null;
		}
	}

	private static RichTextBlock RichTextBlockOf(string content, FlowDirection flowDirection, TextTrimming trimming, double width)
	{
		var paragraph = new Paragraph();
		foreach (var (text, color) in Content(content))
		{
			paragraph.Inlines.Add(new Run { Text = text, Foreground = new SolidColorBrush(color) });
		}
		var richTextBlock = new RichTextBlock
		{
			Width = width,
			FontSize = 20,
			FlowDirection = flowDirection,
			TextTrimming = trimming,
			TextWrapping = TextWrapping.NoWrap,
			Foreground = new SolidColorBrush(Text),
		};
		richTextBlock.Blocks.Add(paragraph);
		return richTextBlock;
	}

	[TestMethod]
	[PlatformCondition(ConditionMode.Include, RuntimeTestPlatforms.SkiaWin32)] // Not on WinUI (see When_Mixed_Runs_Trimmed); needs a Hebrew fallback font.
	[DataRow("he-latin", FlowDirection.RightToLeft, TextTrimming.CharacterEllipsis, 160, "R.B")]
	[DataRow("he-latin", FlowDirection.RightToLeft, TextTrimming.WordEllipsis, 180, "R.B")]
	[DataRow("latin-he", FlowDirection.LeftToRight, TextTrimming.CharacterEllipsis, 140, "R.B")]
	[DataRow("latin-he", FlowDirection.RightToLeft, TextTrimming.CharacterEllipsis, 140, "R.B")]
	public async Task When_Mixed_RichTextBlock_Trimmed(string content, FlowDirection flowDirection, TextTrimming trimming, int width, string expected)
	{
		var sut = RichTextBlockOf(content, flowDirection, trimming, width);
		try
		{
			var (_, bitmap) = await ShowRendered(sut);
			AssertOrder(bitmap, expected);
		}
		finally
		{
			WindowHelper.WindowContent = null;
		}
	}

	[TestMethod]
	[PlatformCondition(ConditionMode.Include, RuntimeTestPlatforms.SkiaWin32 | RuntimeTestPlatforms.NativeWinUI)] // Needs a Hebrew fallback font, which only Windows is known to have here.
	[DataRow("hebrew", FlowDirection.RightToLeft, 100, ".B")]
	[DataRow("latin", FlowDirection.LeftToRight, 120, "R.")]
	public async Task When_SingleDirection_RichTextBlock_Trimmed(string content, FlowDirection flowDirection, int width, string expected)
	{
		// One direction only: the same place on both WinUI paths and on Uno, before and after.
		var sut = RichTextBlockOf(content, flowDirection, TextTrimming.CharacterEllipsis, width);
		try
		{
			var (_, bitmap) = await ShowRendered(sut);
			AssertOrder(bitmap, expected);
		}
		finally
		{
			WindowHelper.WindowContent = null;
		}
	}

	[TestMethod]
	[PlatformCondition(ConditionMode.Include, RuntimeTestPlatforms.SkiaWin32 | RuntimeTestPlatforms.NativeWinUI)] // Needs a Hebrew fallback font, which only Windows is known to have here.
	public async Task When_RichTextBlock_Line_Fits_Before_Hidden_Text()
	{
		// MaxLines hides the text after a line that fits, so the line gets the paragraph's ellipsis without a cut. The hidden
		// text starts in the paragraph's direction: the ellipsis at the paragraph's end, as on WinUI.
		var sut = RichTextBlockOf("he-word-latin-he", FlowDirection.RightToLeft, TextTrimming.CharacterEllipsis, 180);
		sut.TextWrapping = TextWrapping.Wrap;
		sut.MaxLines = 1;
		try
		{
			var (_, bitmap) = await ShowRendered(sut);
			AssertOrder(bitmap, ".RB");
		}
		finally
		{
			WindowHelper.WindowContent = null;
		}
	}

	[TestMethod]
	[PlatformCondition(ConditionMode.Include, RuntimeTestPlatforms.SkiaWin32)] // Not on WinUI (see When_Mixed_Runs_Trimmed); needs a Hebrew fallback font.
	public async Task When_Mixed_RichTextBlockOverflow_Trimmed()
	{
		// The overflow's last line is trimmed with the master's TextTrimming: the same rule there. The master holds one
		// line ("Hello"), the overflow the next paragraph, cut inside its Latin.
		var overflow = new RichTextBlockOverflow { Width = 160, MaxLines = 1, FlowDirection = FlowDirection.RightToLeft };
		var sut = RichTextBlockOf("he-latin", FlowDirection.RightToLeft, TextTrimming.CharacterEllipsis, 160);
		sut.Blocks.Insert(0, new Paragraph { Inlines = { new Run { Text = "Hello", Foreground = new SolidColorBrush(Colors.Gray) } } });
		sut.MaxHeight = 30;
		sut.TextWrapping = TextWrapping.Wrap;
		sut.OverflowContentTarget = overflow;
		var panel = new StackPanel { Children = { sut, overflow } };
		try
		{
			var (_, bitmap) = await ShowRendered(panel);
			Assert.IsTrue(overflow.ActualHeight > 0, "The overflow should hold the second paragraph");
			AssertOrder(bitmap, "R.B", lastLine: true);
		}
		finally
		{
			WindowHelper.WindowContent = null;
		}
	}
}
