using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using Microsoft.UI;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Documents;
using Microsoft.UI.Xaml.Media;
using Uno.UI.RuntimeTests.Helpers;
using Windows.UI;
using static Private.Infrastructure.TestServices;
using static Uno.UI.RuntimeTests.Helpers.TextInkHelper;

#nullable enable

namespace Uno.UI.RuntimeTests.Tests.Windows_UI_Xaml_Controls;

// A TextBlock with TextReadingOrder="DetectFromContent" reads all of its lines in one direction, taken from the first
// strong character of its whole text, across a LineBreak or a hard line break in Text. Read from the colour of the ink;
// the expected values are measured on WinUI.
[TestClass]
[RunsOnUIThread]
public class Given_TextBlock_LineBreak_ReadingOrder
{
	private const string Hebrew = "שלום עולם";
	private const double BlockWidth = 300;
	private const double HostWidth = 340;

	private static Run R(string text, Color color) => new() { Text = text, Foreground = new SolidColorBrush(color) };

	private static TextBlock Tb(FlowDirection flowDirection, params Inline[] inlines)
	{
		var textBlock = new TextBlock { Width = BlockWidth, FontSize = 32, FlowDirection = flowDirection };
		foreach (var inline in inlines)
		{
			textBlock.Inlines.Add(inline);
		}
		return textBlock;
	}

	private static TextBlock TextTb(FlowDirection flowDirection, string text)
		=> new() { Width = BlockWidth, FontSize = 32, FlowDirection = flowDirection, Text = text, Foreground = new SolidColorBrush(Colors.Red) };

	private static async Task<(Grid Host, RawBitmap Bitmap)> Render(FrameworkElement element)
	{
		var (host, bitmap) = await Show(element, HostWidth, 200);
#if !HAS_UNO
		await UITestHelper.WaitForFrames();
		bitmap = await UITestHelper.ScreenShot(host);
#endif
		return (host, bitmap);
	}

	// The screenshot's pixels per DIP: the host is HostWidth wide.
	private static double Scale(RawBitmap bitmap) => bitmap.Width / HostWidth;

	private static void AssertAtStart(RawBitmap bitmap, InkSpan line, bool right, string message, double width = BlockWidth)
	{
		var scale = Scale(bitmap);
		if (right)
		{
			var edge = width * scale;
			Assert.AreEqual(edge, line.Max + 1, 6 * scale, $"{message}: the line ({line}) should end at the right edge ({edge})");
		}
		else
		{
			Assert.IsTrue(line.Min < 6 * scale, $"{message}: the line ({line}) should start at the left edge");
		}
	}

	// The rows of the period's (blue) line: from a little above its ink to its bottom.
	private static (int Top, int Bottom) PeriodLine(RawBitmap bitmap)
	{
		var (top, bottom) = DrawnY(bitmap, Colors.Blue);
		return ((int)(top - 6 * Scale(bitmap)), bottom);
	}

	// Whether the period (blue) is drawn right of the words in the given colour on its line; with no colour, the words
	// are a link's, the ink that isn't the red or the blue runs' (see TextInkHelper.LinkInkX).
	private static bool PeriodOnTheRight(RawBitmap bitmap, Color? words)
	{
		var (top, bottom) = PeriodLine(bitmap);
		var wordsInk = WordsInk(bitmap, words, top, bottom);
		var period = DrawnX(bitmap, Colors.Blue, top, bottom);
		Assert.IsTrue(period.Max < wordsInk.Min || period.Min > wordsInk.Max, $"The period ({period}) should be beside the words ({wordsInk})");
		return period.Min > wordsInk.Max;
	}

	private static InkSpan PeriodLineInk(RawBitmap bitmap, Color? words)
	{
		var (top, bottom) = PeriodLine(bitmap);
		var wordsInk = WordsInk(bitmap, words, top, bottom);
		var period = DrawnX(bitmap, Colors.Blue, top, bottom);
		return new InkSpan(Math.Min(wordsInk.Min, period.Min), Math.Max(wordsInk.Max, period.Max));
	}

	private static InkSpan WordsInk(RawBitmap bitmap, Color? words, int top, int bottom)
		=> words is { } color ? DrawnX(bitmap, color, top, bottom) : DrawnLinkX(bitmap, top, bottom);

	// The lines of red text: bands of rows with red ink, apart by more than two rows.
	private static List<(int Top, int Bottom)> Lines(RawBitmap bitmap)
	{
		var lines = new List<(int, int)>();
		int start = -1, last = -10;
		for (var y = 0; y < bitmap.Height; y++)
		{
			if (!InkX(bitmap, Colors.Red, y, y).IsEmpty)
			{
				if (y - last > 2)
				{
					if (start >= 0)
					{
						lines.Add((start, last));
					}
					start = y;
				}
				last = y;
			}
		}
		if (start >= 0)
		{
			lines.Add((start, last));
		}
		return lines;
	}

	// On a line of red text ending with dots, whether the dots are drawn right of the letters.
	private static bool DotsOnTheRight(RawBitmap bitmap, (int Top, int Bottom) line)
	{
		var (ink, letters) = Letters(bitmap, Colors.Red, line.Top, line.Bottom);
		Assert.IsFalse(letters.IsEmpty, $"The line {line} should have letters");
		var right = ink.Max > letters.Max + 2;
		var left = ink.Min < letters.Min - 2;
		Assert.IsTrue(right != left, $"The dots should be on one side of the letters ({letters}) on the line {line} ({ink})");
		return right;
	}

	[TestMethod]
	[PlatformCondition(ConditionMode.Include, RuntimeTestPlatforms.SkiaWin32 | RuntimeTestPlatforms.NativeWinUI)] // Needs a Hebrew fallback font, which only Windows is known to have here.
	[DataRow(FlowDirection.LeftToRight, true)]
	[DataRow(FlowDirection.RightToLeft, true)]
	[DataRow(FlowDirection.LeftToRight, false)]
	[DataRow(FlowDirection.RightToLeft, false)]
	public async Task When_LineBreak_First_Line_Sets_Direction(FlowDirection flowDirection, bool latinFirst)
	{
		// "Hello", a LineBreak, then Hebrew and "." (or the other way round): the first line's direction is the whole
		// text's, so the period ends the second line on that direction's side, and the line starts at the control's start.
		var sut = latinFirst
			? Tb(flowDirection, R("Hello", Colors.Red), new LineBreak(), R(Hebrew, Colors.Green), R(".", Colors.Blue))
			: Tb(flowDirection, R(Hebrew, Colors.Red), new LineBreak(), R("Hello", Colors.Green), R(".", Colors.Blue));

		try
		{
			var (_, bitmap) = await Render(sut);
			Assert.IsTrue(DrawnY(bitmap, Colors.Green).Top > DrawnY(bitmap, Colors.Red).Bottom, "The second run should be on the second line");
			Assert.AreEqual(latinFirst, PeriodOnTheRight(bitmap, Colors.Green), "Whether the period is drawn right of the second line's words");
			AssertAtStart(bitmap, PeriodLineInk(bitmap, Colors.Green), right: flowDirection == FlowDirection.RightToLeft, "The second line");
		}
		finally
		{
			WindowHelper.WindowContent = null;
		}
	}

	[TestMethod]
	[PlatformCondition(ConditionMode.Include, RuntimeTestPlatforms.SkiaWin32 | RuntimeTestPlatforms.NativeWinUI)] // Needs a Hebrew fallback font, which only Windows is known to have here.
	[DataRow("Hello\n#", FlowDirection.LeftToRight, true)]
	[DataRow("Hello\r#", FlowDirection.RightToLeft, true)]
	[DataRow("Hello\r\n#", FlowDirection.LeftToRight, true)]
	[DataRow("Hello\u2029#", FlowDirection.RightToLeft, true)]
	[DataRow("Hello\u0085#", FlowDirection.LeftToRight, true)]
	[DataRow("#\rHello......", FlowDirection.LeftToRight, false)]
	public async Task When_Text_Line_Break_First_Line_Sets_Direction(string text, FlowDirection flowDirection, bool dotsOnTheRight)
	{
		// The same through Text, whatever the line break: the second line's dots end it on the first line's side.
		var sut = TextTb(flowDirection, text.Replace("#", Hebrew + "......"));

		try
		{
			var (_, bitmap) = await Render(sut);
			var lines = Lines(bitmap);
			Assert.AreEqual(2, lines.Count, "The text should be drawn on two lines");
			Assert.AreEqual(dotsOnTheRight, DotsOnTheRight(bitmap, lines[1]), "Whether the second line's dots are right of its letters");
		}
		finally
		{
			WindowHelper.WindowContent = null;
		}
	}

	[TestMethod]
	[PlatformSensitive]
	[DataRow("\r", false)]
	[DataRow("\n", false)]
	[DataRow("\r\n", false)]
	[DataRow(null, true)]
	public async Task When_LineBreak_Neutral_Second_Line(string? separator, bool useRuns)
	{
		// In a right-to-left block, "Hello" then a line of "..." and "1": the text reads left to right from "Hello", so
		// the second line too, with the dots left of the digit. Read on its own, that line would take the block's
		// direction and put them right of it.
		TextBlock sut;
		if (useRuns)
		{
			sut = Tb(FlowDirection.RightToLeft, R("Hello", Colors.Red), new LineBreak(), R("...", Colors.Green), R("1", Colors.Blue));
		}
		else
		{
			sut = TextTb(FlowDirection.RightToLeft, "Hello" + separator + "...1");
		}

		try
		{
			var (_, bitmap) = await Render(sut);
			if (useRuns)
			{
				var dots = DrawnX(bitmap, Colors.Green);
				var digit = DrawnX(bitmap, Colors.Blue);
				Assert.IsTrue(digit.Min > dots.Max, $"The digit ({digit}) should be right of the dots ({dots})");
				// The digit's side bearing keeps its ink a few pixels short of the line's end.
				Assert.IsTrue(digit.Max + 1 > (BlockWidth - 12) * Scale(bitmap), $"The second line ({dots.Min}..{digit.Max}) should end at the right edge");
			}
			else
			{
				var lines = Lines(bitmap);
				Assert.AreEqual(2, lines.Count, "The text should be drawn on two lines");
				Assert.IsFalse(DotsOnTheRight(bitmap, lines[1]), "The second line's dots should be left of the digit");
			}
		}
		finally
		{
			WindowHelper.WindowContent = null;
		}
	}

	[TestMethod]
	[PlatformCondition(ConditionMode.Include, RuntimeTestPlatforms.SkiaWin32 | RuntimeTestPlatforms.NativeWinUI)] // Needs a Hebrew fallback font, which only Windows is known to have here.
	[DataRow("123", TextAlignment.DetectFromContent)]
	[DataRow("", TextAlignment.DetectFromContent)]
	[DataRow("123", TextAlignment.Left)]
	[DataRow("...", TextAlignment.Left)]
	public async Task When_First_Line_Has_No_Strong_Character(string firstLine, TextAlignment textAlignment)
	{
		// In a left-to-right block, a first line without a letter, then Hebrew and ".": the Hebrew is the first strong
		// character of the text, so every line reads right to left (the period left of the Hebrew). With
		// DetectFromContent alignment the lines go to the right edge, as the content reads; with Left they stay at the
		// control's start (measured on WinUI).
		var sut = string.IsNullOrEmpty(firstLine)
			? Tb(FlowDirection.LeftToRight, new LineBreak(), R(Hebrew, Colors.Green), R(".", Colors.Blue))
			: Tb(FlowDirection.LeftToRight, R(firstLine, Colors.Red), new LineBreak(), R(Hebrew, Colors.Green), R(".", Colors.Blue));
		sut.TextAlignment = textAlignment;
		var right = textAlignment == TextAlignment.DetectFromContent;

		try
		{
			var (_, bitmap) = await Render(sut);
			Assert.IsFalse(PeriodOnTheRight(bitmap, Colors.Green), "The period should be left of the Hebrew");
			AssertAtStart(bitmap, PeriodLineInk(bitmap, Colors.Green), right, "The second line");
			if (!string.IsNullOrEmpty(firstLine))
			{
				AssertAtStart(bitmap, DrawnX(bitmap, Colors.Red), right, "The first line");
			}
		}
		finally
		{
			WindowHelper.WindowContent = null;
		}
	}

	[TestMethod]
	// WinUI reads Text from its first line only, and takes the flow direction when that has no strong character, where
	// the same text in Runs reads from the first strong character anywhere (above): two layouts for one label. Uno reads
	// every TextBlock as the Runs one
	// (microsoft/microsoft-ui-xaml#13074). Each row has WinUI's value, measured at 100 % and 125 %.
	[PlatformCondition(ConditionMode.Include, RuntimeTestPlatforms.SkiaWin32)] // Hebrew font; WinUI's Text differs, see above.
	[DataRow("123\r#", FlowDirection.LeftToRight, TextAlignment.Left, false)] // WinUI: dots right
	[DataRow("123\r#", FlowDirection.LeftToRight, TextAlignment.DetectFromContent, false)] // WinUI: dots right, lines at the left edge
	[DataRow("\r#", FlowDirection.LeftToRight, TextAlignment.Left, false)] // WinUI: dots right
	[DataRow("123\rHello......", FlowDirection.RightToLeft, TextAlignment.Left, true)] // WinUI: dots left
	public async Task When_First_Line_Has_No_Strong_Character_Text(string text, FlowDirection flowDirection, TextAlignment textAlignment, bool dotsOnTheRight)
	{
		var sut = TextTb(flowDirection, text.Replace("#", Hebrew + "......"));
		sut.TextAlignment = textAlignment;

		try
		{
			var (_, bitmap) = await Render(sut);
			var lines = Lines(bitmap);
			var last = lines[^1];
			Assert.AreEqual(dotsOnTheRight, DotsOnTheRight(bitmap, last), "Whether the last line's dots are right of its letters");
			if (textAlignment == TextAlignment.DetectFromContent)
			{
				// The content reads right to left, so its lines go to the right edge.
				foreach (var line in lines)
				{
					AssertAtStart(bitmap, InkX(bitmap, Colors.Red, line.Top, line.Bottom), right: true, $"The line {line}");
				}
			}
		}
		finally
		{
			WindowHelper.WindowContent = null;
		}
	}

	[TestMethod]
	[PlatformCondition(ConditionMode.Include, RuntimeTestPlatforms.SkiaWin32 | RuntimeTestPlatforms.NativeWinUI)] // Needs a Hebrew fallback font, which only Windows is known to have here.
	public async Task When_UseFlowDirection_Aligns_From_Whole_Text()
	{
		// UseFlowDirection reads every line left to right here, but DetectFromContent alignment still takes its side from
		// the content's first strong character, the Hebrew of the second line: the lines go to the right edge.
		var sut = Tb(FlowDirection.LeftToRight, R("123", Colors.Red), new LineBreak(), R(Hebrew, Colors.Green), R(".", Colors.Blue));
		sut.TextReadingOrder = TextReadingOrder.UseFlowDirection;
		sut.TextAlignment = TextAlignment.DetectFromContent;

		try
		{
			var (_, bitmap) = await Render(sut);
			Assert.IsTrue(PeriodOnTheRight(bitmap, Colors.Green), "The period should be right of the Hebrew");
			AssertAtStart(bitmap, DrawnX(bitmap, Colors.Red), right: true, "The first line");
			AssertAtStart(bitmap, PeriodLineInk(bitmap, Colors.Green), right: true, "The second line");
		}
		finally
		{
			WindowHelper.WindowContent = null;
		}
	}

	[TestMethod]
	// With UseFlowDirection too, WinUI aligns Text by its first paragraph, where the Runs above go by the Hebrew: the
	// same WinUI issue as When_First_Line_Has_No_Strong_Character_Text. Uno aligns both by the whole text.
	[PlatformCondition(ConditionMode.Include, RuntimeTestPlatforms.SkiaWin32)] // Hebrew font; WinUI's Text differs, see above.
	public async Task When_UseFlowDirection_Aligns_From_Whole_Text_Text()
	{
		// WinUI: both lines at the left edge. Every line reads left to right (the dots right of the Hebrew), and goes to the
		// right edge.
		var sut = TextTb(FlowDirection.LeftToRight, "123\r" + Hebrew + "......");
		sut.TextReadingOrder = TextReadingOrder.UseFlowDirection;
		sut.TextAlignment = TextAlignment.DetectFromContent;

		try
		{
			var (_, bitmap) = await Render(sut);
			var lines = Lines(bitmap);
			Assert.IsTrue(DotsOnTheRight(bitmap, lines[^1]), "The last line's dots should be right of its letters");
			foreach (var line in lines)
			{
				AssertAtStart(bitmap, InkX(bitmap, Colors.Red, line.Top, line.Bottom), right: true, $"The line {line}");
			}
		}
		finally
		{
			WindowHelper.WindowContent = null;
		}
	}

	[TestMethod]
	[PlatformCondition(ConditionMode.Include, RuntimeTestPlatforms.SkiaWin32 | RuntimeTestPlatforms.NativeWinUI)] // Needs a Hebrew fallback font, which only Windows is known to have here.
	[DataRow(false, "\u001C", FlowDirection.LeftToRight, TextReadingOrder.DetectFromContent)]
	[DataRow(false, "\u001D", FlowDirection.LeftToRight, TextReadingOrder.DetectFromContent)]
	[DataRow(false, "\u001E", FlowDirection.RightToLeft, TextReadingOrder.DetectFromContent)]
	[DataRow(true, "\u001C", FlowDirection.LeftToRight, TextReadingOrder.DetectFromContent)]
	[DataRow(true, "\u001D", FlowDirection.RightToLeft, TextReadingOrder.DetectFromContent)]
	[DataRow(true, "\u001E", FlowDirection.LeftToRight, TextReadingOrder.DetectFromContent)]
	[DataRow(true, "\u001C", FlowDirection.LeftToRight, TextReadingOrder.UseFlowDirection)]
	public async Task When_Information_Separator_Ends_The_Search(bool text, string separator, FlowDirection flowDirection, TextReadingOrder readingOrder)
	{
		// U+001C-U+001E end a bidi paragraph without breaking the line: the first strong character is looked for before
		// them only, so "123", one of them, then Hebrew reads and aligns in the flow direction.
		var leftToRight = flowDirection == FlowDirection.LeftToRight;
		var sut = text
			? TextTb(flowDirection, "123" + separator + Hebrew + "......")
			: Tb(flowDirection, R("123" + separator, Colors.Red), R(Hebrew, Colors.Green), R(".", Colors.Blue));
		sut.TextReadingOrder = readingOrder;
		sut.TextAlignment = TextAlignment.DetectFromContent;

		try
		{
			var (_, bitmap) = await Render(sut);
			if (text)
			{
				var lines = Lines(bitmap);
				Assert.AreEqual(1, lines.Count, "The text should be one line");
				Assert.AreEqual(leftToRight, DotsOnTheRight(bitmap, lines[0]), "Whether the dots are right of the letters");
				AssertAtStart(bitmap, InkX(bitmap, Colors.Red, lines[0].Top, lines[0].Bottom), right: !leftToRight, "The line");
			}
			else
			{
				Assert.AreEqual(leftToRight, PeriodOnTheRight(bitmap, Colors.Green), "Whether the period is drawn right of the Hebrew");
				AssertAtStart(bitmap, DrawnX(bitmap, Colors.Red), right: !leftToRight, "The digits");
			}
		}
		finally
		{
			WindowHelper.WindowContent = null;
		}
	}

	[TestMethod]
	[PlatformCondition(ConditionMode.Include, RuntimeTestPlatforms.SkiaWin32 | RuntimeTestPlatforms.NativeWinUI)] // Needs a Hebrew fallback font, which only Windows is known to have here.
	[DataRow(FlowDirection.LeftToRight)]
	[DataRow(FlowDirection.RightToLeft)]
	public async Task When_Explicit_Run_FlowDirection_Marks_The_Direction(FlowDirection flowDirection)
	{
		// Digits whose Run.FlowDirection the app set to the block's own are marked with that direction, the text's first
		// strong character: the second line, of the other direction's words and a period, reads in the block's direction.
		var leftToRight = flowDirection == FlowDirection.LeftToRight;
		var digits = R("123", Colors.Red);
		digits.FlowDirection = flowDirection;
		var sut = Tb(flowDirection, digits, new LineBreak(), R(leftToRight ? Hebrew : "Hello", Colors.Green), R(".", Colors.Blue));
		sut.TextAlignment = TextAlignment.DetectFromContent;

		try
		{
			var (_, bitmap) = await Render(sut);
			Assert.AreEqual(leftToRight, PeriodOnTheRight(bitmap, Colors.Green), "Whether the period is drawn right of the second line's words");
			AssertAtStart(bitmap, DrawnX(bitmap, Colors.Red), right: !leftToRight, "The first line");
			AssertAtStart(bitmap, PeriodLineInk(bitmap, Colors.Green), right: !leftToRight, "The second line");
		}
		finally
		{
			WindowHelper.WindowContent = null;
		}
	}

	[TestMethod]
	[PlatformCondition(ConditionMode.Include, RuntimeTestPlatforms.SkiaWin32 | RuntimeTestPlatforms.NativeWinUI)] // Needs a Hebrew fallback font, which only Windows is known to have here.
	[DataRow(FlowDirection.LeftToRight)]
	[DataRow(FlowDirection.RightToLeft)]
	public async Task When_Explicit_Run_FlowDirection_Aligns_With_UseFlowDirection(FlowDirection flowDirection)
	{
		// One line: the mark of digits whose Run.FlowDirection the app set comes first, so DetectFromContent aligns the line
		// to the block's start, whatever the words after them.
		var leftToRight = flowDirection == FlowDirection.LeftToRight;
		var digits = R("123", Colors.Red);
		digits.FlowDirection = flowDirection;
		var sut = Tb(flowDirection, digits, R(leftToRight ? Hebrew : "Hello", Colors.Green), R(".", Colors.Blue));
		sut.TextReadingOrder = TextReadingOrder.UseFlowDirection;
		sut.TextAlignment = TextAlignment.DetectFromContent;

		try
		{
			var (_, bitmap) = await Render(sut);
			AssertAtStart(bitmap, DrawnX(bitmap, Colors.Red), right: !leftToRight, "The digits");
		}
		finally
		{
			WindowHelper.WindowContent = null;
		}
	}

	[TestMethod]
	[PlatformCondition(ConditionMode.Include, RuntimeTestPlatforms.SkiaWin32 | RuntimeTestPlatforms.NativeWinUI)] // Needs a Hebrew fallback font, which only Windows is known to have here.
	[DataRow(false)]
	[DataRow(true)]
	public async Task When_LineBreak_Nested_First_Line_Has_No_Strong_Character(bool hyperlink)
	{
		// As When_First_Line_Has_No_Strong_Character, with the digits and the LineBreak in a Span, or the Hebrew in a
		// Hyperlink (which can't hold a LineBreak on WinUI).
		TextBlock sut;
		if (hyperlink)
		{
			var link = new Hyperlink { Foreground = new SolidColorBrush(Colors.Green), UnderlineStyle = UnderlineStyle.None };
			link.Inlines.Add(new Run { Text = Hebrew });
			sut = Tb(FlowDirection.LeftToRight, R("123", Colors.Red), new LineBreak(), link, R(".", Colors.Blue));
		}
		else
		{
			var span = new Span();
			span.Inlines.Add(R("123", Colors.Red));
			span.Inlines.Add(new LineBreak());
			sut = Tb(FlowDirection.LeftToRight, span, R(Hebrew, Colors.Green), R(".", Colors.Blue));
		}
		sut.TextAlignment = TextAlignment.DetectFromContent;

		try
		{
			var (_, bitmap) = await Render(sut);
			// The link's Hebrew by elimination: its colour depends on where the pointer is.
			Color? hebrew = hyperlink ? null : Colors.Green;
			Assert.IsFalse(PeriodOnTheRight(bitmap, hebrew), "The period should be left of the Hebrew");
			AssertAtStart(bitmap, DrawnX(bitmap, Colors.Red), right: true, "The first line");
			AssertAtStart(bitmap, PeriodLineInk(bitmap, hebrew), right: true, "The second line");
		}
		finally
		{
			WindowHelper.WindowContent = null;
		}
	}

	[TestMethod]
	[PlatformCondition(ConditionMode.Include, RuntimeTestPlatforms.SkiaWin32 | RuntimeTestPlatforms.NativeWinUI)] // Needs a Hebrew fallback font, which only Windows is known to have here.
	public async Task When_Text_Changes_Then_Direction_Follows()
	{
		// The direction read for one text isn't kept for the next: Latin first, then Hebrew first, then a narrower block
		// with the same text, the second line's dots end it on the side the first line's letters read.
		var sut = TextTb(FlowDirection.LeftToRight, "Hello\n" + Hebrew + "......");

		try
		{
			var (host, bitmap) = await Render(sut);
			Assert.IsTrue(DotsOnTheRight(bitmap, Lines(bitmap)[1]), "Latin first: the second line's dots should be right of the Hebrew");

			sut.Text = Hebrew + "\nHello......";
			bitmap = await Rerender(host);
			Assert.IsFalse(DotsOnTheRight(bitmap, Lines(bitmap)[1]), "Hebrew first: the second line's dots should be left of the Latin");
#if HAS_UNO
			var before = (UnicodeText)sut.ParsedText;
#endif

			sut.Width = BlockWidth - 20;
			bitmap = await Rerender(host);
#if HAS_UNO
			Assert.IsTrue(((UnicodeText)sut.ParsedText).SharesShapingWith(before), "The width change should reuse the shaping");
#endif
			Assert.IsFalse(DotsOnTheRight(bitmap, Lines(bitmap)[1]), "After the width change, the second line's dots should still be left of the Latin");
		}
		finally
		{
			WindowHelper.WindowContent = null;
		}
	}

	private static async Task<RawBitmap> Rerender(Grid host)
	{
		await WindowHelper.WaitForIdle();
#if HAS_UNO
		return await Capture(host);
#else
		await UITestHelper.WaitForFrames();
		return await UITestHelper.ScreenShot(host);
#endif
	}

	[TestMethod]
	[PlatformCondition(ConditionMode.Include, RuntimeTestPlatforms.SkiaWin32 | RuntimeTestPlatforms.NativeWinUI)] // Needs a Hebrew fallback font, which only Windows is known to have here.
	[DataRow(FlowDirection.LeftToRight)]
	[DataRow(FlowDirection.RightToLeft)]
	public async Task When_LineBreak_Then_Wrapped_Line(FlowDirection flowDirection)
	{
		// "Hello", a LineBreak, then Hebrew that wraps and ".": the period ends the last line on its right, in the
		// direction read from "Hello".
		var sut = Tb(flowDirection, R("Hello", Colors.Red), new LineBreak(), R(Hebrew + " " + Hebrew, Colors.Green), R(".", Colors.Blue));
		sut.Width = 200;
		sut.TextWrapping = TextWrapping.Wrap;

		try
		{
			var (_, bitmap) = await Render(sut);
			Assert.IsTrue(PeriodLine(bitmap).Top > DrawnY(bitmap, Colors.Green).Top + 20 * Scale(bitmap), "The Hebrew should wrap, with the period on a later line");
			Assert.IsTrue(PeriodOnTheRight(bitmap, Colors.Green), "The period should be right of the Hebrew on its line");
			AssertAtStart(bitmap, PeriodLineInk(bitmap, Colors.Green), right: flowDirection == FlowDirection.RightToLeft, "The last line", width: 200);
		}
		finally
		{
			WindowHelper.WindowContent = null;
		}
	}

	[TestMethod]
	[PlatformCondition(ConditionMode.Include, RuntimeTestPlatforms.SkiaWin32 | RuntimeTestPlatforms.NativeWinUI)] // Needs a Hebrew fallback font, which only Windows is known to have here.
	[DataRow(FlowDirection.LeftToRight)]
	[DataRow(FlowDirection.RightToLeft)]
	public async Task When_LineBreak_Selection_Follows_Direction(FlowDirection flowDirection)
	{
		// The second line's period, selected, is highlighted where it is drawn: right of the Hebrew.
		var period = R(".", Colors.Blue);
		var sut = Tb(flowDirection, R("Hello", Colors.Red), new LineBreak(), R(Hebrew, Colors.Green), period);
		sut.IsTextSelectionEnabled = true;
		sut.SelectionHighlightColor = new SolidColorBrush(Colors.Yellow);

		try
		{
			var (host, bitmap) = await Render(sut);
			var periodInk = DrawnX(bitmap, Colors.Blue);
			var hebrewInk = DrawnX(bitmap, Colors.Green);
			Assert.IsTrue(periodInk.Min > hebrewInk.Max, $"The period ({periodInk}) should be right of the Hebrew ({hebrewInk})");

			sut.Focus(FocusState.Programmatic);
#if HAS_UNO
			sut.Selection = new TextBlock.Range(15, 16); // "Hello", the line break, the Hebrew, then the period
#else
			sut.Select(period.ContentStart, period.ContentEnd);
#endif
			bitmap = await Capture(host);
#if !HAS_UNO
			await UITestHelper.WaitForFrames();
			bitmap = await UITestHelper.ScreenShot(host);
#endif
			var highlight = DrawnX(bitmap, Colors.Yellow);

			Assert.IsTrue(highlight.Min <= periodInk.Min + 1 && highlight.Max >= periodInk.Max - 1, $"The highlight ({highlight}) should cover the period ({periodInk})");
			Assert.IsTrue(highlight.Min > hebrewInk.Max - 2, $"The highlight ({highlight}) should leave the Hebrew ({hebrewInk}) alone");
		}
		finally
		{
			WindowHelper.WindowContent = null;
		}
	}
}
