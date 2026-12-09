using System;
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

// TextBlock.TextReadingOrder, read from the colour of the ink. The expected values are measured on WinUI: with
// DetectFromContent (the default) the text reads in the direction of its first strong character, otherwise in the
// control's FlowDirection. Either way the lines start at the control's start.
[TestClass]
[RunsOnUIThread]
public class Given_TextBlock_TextReadingOrder
{
	private const string Hebrew = "שלום עולם";
	private const double BlockWidth = 300;
	private const double HostWidth = 340;

	private static Run R(string text, Color color) => new() { Text = text, Foreground = new SolidColorBrush(color) };

	private static TextBlock Tb(FlowDirection flowDirection, TextReadingOrder readingOrder, params Inline[] inlines)
	{
		var textBlock = new TextBlock { Width = BlockWidth, FontSize = 20, FlowDirection = flowDirection, TextReadingOrder = readingOrder };
		foreach (var inline in inlines)
		{
			textBlock.Inlines.Add(inline);
		}
		return textBlock;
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

	// The rows of the line that holds the period (blue): from a little above its ink to its bottom.
	private static (int Top, int Bottom) PeriodLine(RawBitmap bitmap)
	{
		var (top, bottom) = DrawnY(bitmap, Colors.Blue);
		return ((int)(top - 6 * Scale(bitmap)), bottom);
	}

	// "Hello world" (red) then "." (blue): whether the period is drawn right of the words on its line.
	private static bool PeriodOnTheRight(RawBitmap bitmap)
	{
		var (top, bottom) = PeriodLine(bitmap);
		var words = DrawnX(bitmap, Colors.Red, top, bottom);
		var period = DrawnX(bitmap, Colors.Blue, top, bottom);
		Assert.IsTrue(period.Max < words.Min || period.Min > words.Max, $"The period ({period}) should be beside the words ({words})");
		return period.Min > words.Max;
	}

	// The rows of the last line drawn in a colour: up from its bottom to the first row without that ink.
	private static (int Top, int Bottom) LastLine(RawBitmap bitmap, Color color)
	{
		var (_, bottom) = DrawnY(bitmap, color);
		var top = bottom;
		while (top > 0 && !InkX(bitmap, color, top - 1, top - 1).IsEmpty)
		{
			top--;
		}
		return (top, bottom);
	}

	private static InkSpan PeriodLineInk(RawBitmap bitmap)
	{
		var (top, bottom) = PeriodLine(bitmap);
		var words = DrawnX(bitmap, Colors.Red, top, bottom);
		var period = DrawnX(bitmap, Colors.Blue, top, bottom);
		return new InkSpan(Math.Min(words.Min, period.Min), Math.Max(words.Max, period.Max));
	}

	[TestMethod]
	public void When_TextReadingOrder_Default()
	{
		// CTextBlock::CTextBlock starts it at DetectFromContent (measured on WinUI: the getter reads DetectFromContent).
		Assert.AreEqual(TextReadingOrder.DetectFromContent, new TextBlock().TextReadingOrder);
	}

	[TestMethod]
	[PlatformSensitive]
	[DataRow(TextReadingOrder.UseFlowDirection, false, false)]
	[DataRow(TextReadingOrder.DetectFromContent, false, true)]
	[DataRow(TextReadingOrder.UseFlowDirection, true, false)]
	[DataRow(TextReadingOrder.DetectFromContent, true, true)]
	public async Task When_TextReadingOrder_UseFlowDirection(TextReadingOrder readingOrder, bool wrapped, bool periodOnTheRight)
	{
		// Measured on WinUI: in a right-to-left control, "Hello world." reads left to right from its content, and as
		// ".Hello world" in the control's direction, on the last line of wrapped text too. Either way the line starts at
		// the control's start.
		var width = wrapped ? 150 : BlockWidth;
		var sut = Tb(FlowDirection.RightToLeft, readingOrder, R(wrapped ? "Hello world hello world" : "Hello world", Colors.Red), R(".", Colors.Blue));
		sut.Width = width;
		sut.TextWrapping = wrapped ? TextWrapping.Wrap : TextWrapping.NoWrap;

		try
		{
			var (_, bitmap) = await Show(sut);
			if (wrapped)
			{
				var (top, _) = DrawnY(bitmap, Colors.Red);
				Assert.IsTrue(PeriodLine(bitmap).Top > top + 10 * Scale(bitmap), "The text should wrap, with the period on a later line");
			}
			Assert.AreEqual(periodOnTheRight, PeriodOnTheRight(bitmap), "Whether the period is drawn right of the words");
			AssertAtStart(bitmap, PeriodLineInk(bitmap), right: true, "Right to left", width);
		}
		finally
		{
			WindowHelper.WindowContent = null;
		}
	}

	[TestMethod]
	[PlatformSensitive]
	[DataRow(TextReadingOrder.UseFlowDirection, false, false)]
	[DataRow(TextReadingOrder.DetectFromContent, false, true)]
	[DataRow(TextReadingOrder.UseFlowDirection, true, false)]
	[DataRow(TextReadingOrder.DetectFromContent, true, true)]
	public async Task When_TextReadingOrder_UseFlowDirection_Text(TextReadingOrder readingOrder, bool wrapped, bool dotsOnTheRight)
	{
		// The same through Text, which WinUI lays out on another path than Inlines (measured on WinUI: the dots of
		// "Hello world......" go to the left with UseFlowDirection, and stay right with DetectFromContent, on the last
		// line of wrapped text too).
		var width = wrapped ? 150 : BlockWidth;
		var sut = new TextBlock
		{
			Width = width,
			FontSize = 20,
			FlowDirection = FlowDirection.RightToLeft,
			TextReadingOrder = readingOrder,
			TextWrapping = wrapped ? TextWrapping.Wrap : TextWrapping.NoWrap,
			Text = wrapped ? "Hello world hello world......" : "Hello world......",
			Foreground = new SolidColorBrush(Colors.Red),
		};

		try
		{
			var (_, bitmap) = await Show(sut);
			var (top, bottom) = LastLine(bitmap, Colors.Red);
			if (wrapped)
			{
				Assert.IsTrue(top > DrawnY(bitmap, Colors.Red).Top + 10 * Scale(bitmap), $"The text should wrap: its last line starts at row {top}");
			}
			var ink = Letters(bitmap, Colors.Red, top, bottom);
			Assert.AreEqual(dotsOnTheRight, DotsOnTheRight(ink), $"Whether the dots are right of the letters: ink {ink.Ink}, letters {ink.Letters}");
			AssertAtStart(bitmap, ink.Ink, right: true, "Right to left", width);
		}
		finally
		{
			WindowHelper.WindowContent = null;
		}
	}

	[TestMethod]
	[PlatformCondition(ConditionMode.Include, RuntimeTestPlatforms.SkiaWin32 | RuntimeTestPlatforms.NativeWinUI)] // Needs a Hebrew fallback font, which only Windows is known to have here.
	[DataRow(TextReadingOrder.UseFlowDirection, true)]
	[DataRow(TextReadingOrder.DetectFromContent, false)]
	public async Task When_TextReadingOrder_UseFlowDirection_Hebrew(TextReadingOrder readingOrder, bool periodOnTheRight)
	{
		// Measured on WinUI: in a left-to-right control, Hebrew followed by a period reads right to left from its
		// content, the period on its left, and left to right in the control's direction, the period on its right.
		var sut = Tb(FlowDirection.LeftToRight, readingOrder, R(Hebrew, Colors.Red), R(".", Colors.Blue));

		try
		{
			var (_, bitmap) = await Show(sut);
			Assert.AreEqual(periodOnTheRight, PeriodOnTheRight(bitmap), "Whether the period is drawn right of the words");
			AssertAtStart(bitmap, PeriodLineInk(bitmap), right: false, "Left to right");
		}
		finally
		{
			WindowHelper.WindowContent = null;
		}
	}

	[TestMethod]
	[PlatformCondition(ConditionMode.Include, RuntimeTestPlatforms.SkiaWin32 | RuntimeTestPlatforms.NativeWinUI)] // Needs a Hebrew fallback font, which only Windows is known to have here.
	[DataRow(TextReadingOrder.UseFlowDirection)]
	[DataRow(TextReadingOrder.DetectFromContent)]
	public async Task When_TextReadingOrder_Mixed_Line(TextReadingOrder readingOrder)
	{
		// "Hello " (red), Hebrew (green) and "." (blue) in a right-to-left control. Measured on WinUI: from the content the
		// line reads left to right (its first strong character is Latin), so the three are drawn in that order from the
		// left; in the control's direction they are drawn in that order from the right, the period at the far left.
		var sut = Tb(FlowDirection.RightToLeft, readingOrder, R("Hello ", Colors.Red), R(Hebrew, Colors.Green), R(".", Colors.Blue));

		try
		{
			var (_, bitmap) = await Show(sut);
			var latin = DrawnX(bitmap, Colors.Red);
			var hebrew = DrawnX(bitmap, Colors.Green);
			var period = DrawnX(bitmap, Colors.Blue);
			var order = $"Hello {latin}, Hebrew {hebrew}, period {period}";
			if (readingOrder == TextReadingOrder.DetectFromContent)
			{
				Assert.IsTrue(latin.Max < hebrew.Min && hebrew.Max < period.Min, $"Left to right: {order}");
			}
			else
			{
				Assert.IsTrue(period.Max < hebrew.Min && hebrew.Max < latin.Min, $"Right to left: {order}");
			}
			AssertAtStart(bitmap, new InkSpan(Math.Min(latin.Min, period.Min), Math.Max(latin.Max, period.Max)), right: true, "Right to left");
		}
		finally
		{
			WindowHelper.WindowContent = null;
		}
	}

	[TestMethod]
	[PlatformSensitive]
	[DataRow("Hello ", "(world)", TextReadingOrder.DetectFromContent, true)]
	[DataRow("1,472", " samples in 136 categories", TextReadingOrder.DetectFromContent, true)]
	[DataRow("1,472", " samples in 136 categories", TextReadingOrder.UseFlowDirection, false)]
	public async Task When_Latin_In_Rtl_TextBlock(string first, string second, TextReadingOrder readingOrder, bool firstOnTheLeft)
	{
		// Latin text in a right-to-left control keeps its order from its content (measured on WinUI); in the control's
		// direction the leading number is drawn right of the words, as the Unicode bidi rules place it.
		var sut = Tb(FlowDirection.RightToLeft, readingOrder, R(first, Colors.Red), R(second, Colors.Blue));

		try
		{
			var (_, bitmap) = await Show(sut);
			var a = DrawnX(bitmap, Colors.Red);
			var b = DrawnX(bitmap, Colors.Blue);
			Assert.IsTrue(firstOnTheLeft ? a.Max < b.Min : b.Max < a.Min, $"\"{first}\" ({a}) should be drawn {(firstOnTheLeft ? "left" : "right")} of \"{second}\" ({b})");
			AssertAtStart(bitmap, new InkSpan(Math.Min(a.Min, b.Min), Math.Max(a.Max, b.Max)), right: true, "Right to left");
		}
		finally
		{
			WindowHelper.WindowContent = null;
		}
	}

	[TestMethod]
	[PlatformSensitive]
	[DataRow(false)]
	[DataRow(true)]
	public async Task When_TextReadingOrder_UseFlowDirection_Mirrors_Bracket(bool changedAfterLoad)
	{
		// In a right-to-left control with UseFlowDirection, an unpaired "(" (blue) at the end of "Hello world" ends the
		// paragraph right to left: it is drawn at the far left and mirrored, as ")" (measured on WinUI). From its content it
		// stays a "(" at the right. Changed after load, the text is shaped again for the new direction.
		var sut = Tb(FlowDirection.RightToLeft, changedAfterLoad ? TextReadingOrder.DetectFromContent : TextReadingOrder.UseFlowDirection, R("Hello world", Colors.Red), R(" (", Colors.Blue));
		sut.FontSize = 40;

		// A ")" has its ink right of its middle, a "(" left of it.
		static bool IsDrawnAsClosing(RawBitmap bitmap)
		{
			var bracket = Profile(bitmap, Colors.Blue);
			Assert.IsFalse(bracket.Span.IsEmpty, "The bracket should be drawn");
			return bracket.Center > (bracket.Width - 1) / 2.0;
		}

		try
		{
			var (host, bitmap) = await Show(sut);
			if (changedAfterLoad)
			{
				Assert.IsTrue(DrawnX(bitmap, Colors.Blue).Min > DrawnX(bitmap, Colors.Red).Max, "DetectFromContent: the bracket ends the text at the right");
				Assert.IsFalse(IsDrawnAsClosing(bitmap), $"DetectFromContent: the bracket is drawn as \"(\" ({Profile(bitmap, Colors.Blue)})");

				sut.TextReadingOrder = TextReadingOrder.UseFlowDirection;
				bitmap = await Capture(host);
			}

			var words = DrawnX(bitmap, Colors.Red);
			var bracket = DrawnX(bitmap, Colors.Blue);
			Assert.IsTrue(bracket.Max < words.Min, $"The bracket ({bracket}) should be drawn left of the words ({words})");
			Assert.IsTrue(IsDrawnAsClosing(bitmap), $"The bracket should be mirrored, drawn as \")\" ({Profile(bitmap, Colors.Blue)})");
		}
		finally
		{
			WindowHelper.WindowContent = null;
		}
	}

	[TestMethod]
	[PlatformSensitive]
	[DataRow(FlowDirection.RightToLeft, TextReadingOrder.UseFlowDirection, "Hello world.", false)]
	[DataRow(FlowDirection.RightToLeft, TextReadingOrder.UseFlowDirection, "(Hello world)", false)]
	[DataRow(FlowDirection.RightToLeft, TextReadingOrder.DetectFromContent, "(Hello world)", false)]
	[DataRow(FlowDirection.LeftToRight, TextReadingOrder.UseFlowDirection, "(Hello world)", false)]
	[DataRow(FlowDirection.RightToLeft, TextReadingOrder.UseFlowDirection, "123", true)]
	public async Task When_TextAlignment_DetectFromContent(FlowDirection flowDirection, TextReadingOrder readingOrder, string text, bool right)
	{
		// TextAlignment.DetectFromContent aligns by the content's first strong character whatever the reading order
		// (CTextBlock::DetermineTextReadingOrderAndAlignment; measured on WinUI). A leading bracket takes the forced
		// direction, so it must not decide the side; text without a strong character stays at the control's start.
		var sut = new TextBlock
		{
			Width = BlockWidth,
			FontSize = 20,
			FlowDirection = flowDirection,
			TextReadingOrder = readingOrder,
			TextAlignment = TextAlignment.DetectFromContent,
			Text = text,
			Foreground = new SolidColorBrush(Colors.Red),
		};

		try
		{
			var (_, bitmap) = await Show(sut);
			AssertAtStart(bitmap, DrawnX(bitmap, Colors.Red), right, $"{flowDirection} {readingOrder} \"{text}\"");
		}
		finally
		{
			WindowHelper.WindowContent = null;
		}
	}

	[TestMethod]
	[PlatformCondition(ConditionMode.Include, RuntimeTestPlatforms.SkiaWin32 | RuntimeTestPlatforms.NativeWinUI)] // Needs a Hebrew fallback font, which only Windows is known to have here.
	public async Task When_TextAlignment_DetectFromContent_Hebrew()
	{
		// "3 " then Hebrew in a left-to-right control with UseFlowDirection: the content is right to left, so
		// DetectFromContent aligns it to the right edge (measured on WinUI), though the leading digit takes the forced
		// direction. With DetectFromContent as the reading order this is unoplatform/uno#26958, not this property.
		const TextReadingOrder readingOrder = TextReadingOrder.UseFlowDirection;
		var sut = Tb(FlowDirection.LeftToRight, readingOrder, R("3 ", Colors.Blue), R(Hebrew, Colors.Red));
		sut.TextAlignment = TextAlignment.DetectFromContent;

		try
		{
			var (_, bitmap) = await Show(sut);
			var digit = DrawnX(bitmap, Colors.Blue);
			var hebrew = DrawnX(bitmap, Colors.Red);
			AssertAtStart(bitmap, new InkSpan(Math.Min(digit.Min, hebrew.Min), Math.Max(digit.Max, hebrew.Max)), right: true, $"{readingOrder}: digit {digit}, Hebrew {hebrew}");
		}
		finally
		{
			WindowHelper.WindowContent = null;
		}
	}

	[TestMethod]
	[PlatformSensitive]
	public async Task When_TextTrimming_In_Rtl_TextBlock()
	{
		// Latin text cut in a right-to-left control reads from its content: the ellipsis after the cut text, on the right,
		// and the line at the control's start (measured on WinUI).
		const double width = 120;
		var sut = new TextBlock
		{
			Width = width,
			FontSize = 20,
			FlowDirection = FlowDirection.RightToLeft,
			TextTrimming = TextTrimming.CharacterEllipsis,
			Text = "Hello wonderful world",
			Foreground = new SolidColorBrush(Colors.Red),
		};

		try
		{
			var (_, bitmap) = await Show(sut);
			var ink = Letters(bitmap, Colors.Red);
			Assert.IsTrue(ink.Ink.Max < width * Scale(bitmap) + 1, $"The trimmed text ({ink.Ink}) should stay in the block");
			Assert.IsTrue(DotsOnTheRight(ink), $"The ellipsis should be right of the letters: ink {ink.Ink}, letters {ink.Letters}");
			AssertAtStart(bitmap, ink.Ink, right: true, "Right to left", width);
		}
		finally
		{
			WindowHelper.WindowContent = null;
		}
	}

	[TestMethod]
	[PlatformCondition(ConditionMode.Include, RuntimeTestPlatforms.SkiaWin32 | RuntimeTestPlatforms.NativeWinUI)] // Needs a Hebrew fallback font, which only Windows is known to have here.
	[DataRow(FlowDirection.RightToLeft, false)]
	[DataRow(FlowDirection.LeftToRight, true)]
	public async Task When_LineBreak_UseFlowDirection(FlowDirection flowDirection, bool periodOnTheRight)
	{
		// "Hello", a LineBreak, then Hebrew (green) and "." (blue): with UseFlowDirection every line reads in the control's
		// direction, so the period ends the second line at the control's end (measured on WinUI).
		var sut = Tb(flowDirection, TextReadingOrder.UseFlowDirection, R("Hello", Colors.Red), new LineBreak(), R(Hebrew, Colors.Green), R(".", Colors.Blue));
		sut.FontSize = 32; // At 20 px and 125 %, WinUI draws the period with no pixel close to its colour.

		try
		{
			var (_, bitmap) = await Show(sut);
			// Only the second line has green and blue ink.
			var hebrew = DrawnX(bitmap, Colors.Green);
			var period = DrawnX(bitmap, Colors.Blue);
			var helloBottom = DrawnY(bitmap, Colors.Red).Bottom;
			Assert.IsTrue(DrawnY(bitmap, Colors.Green).Top > helloBottom && DrawnY(bitmap, Colors.Blue).Top > helloBottom, "The Hebrew and the period should be on the second line");
			Assert.AreEqual(periodOnTheRight, period.Min > hebrew.Max, $"Whether the period ({period}) is right of the Hebrew ({hebrew})");
			AssertAtStart(bitmap, new InkSpan(Math.Min(hebrew.Min, period.Min), Math.Max(hebrew.Max, period.Max)), right: flowDirection == FlowDirection.RightToLeft, $"{flowDirection}, second line");
		}
		finally
		{
			WindowHelper.WindowContent = null;
		}
	}

	[TestMethod]
	[PlatformSensitive]
	[DataRow(TextReadingOrder.UseFlowDirection)]
	[DataRow(TextReadingOrder.DetectFromContent)]
	public async Task When_Selection_Follows_Reading_Order(TextReadingOrder readingOrder)
	{
		// The selection of the dots is highlighted where the dots are drawn, at either value.
		var words = R("Hello world", Colors.Red);
		var dots = R("...", Colors.Blue);
		var sut = Tb(FlowDirection.RightToLeft, readingOrder, words, dots);
		sut.IsTextSelectionEnabled = true;
		sut.SelectionHighlightColor = new SolidColorBrush(Colors.Yellow);

		try
		{
			var (host, bitmap) = await Show(sut);
			var dotsInk = DrawnX(bitmap, Colors.Blue);
			var wordsInk = DrawnX(bitmap, Colors.Red);
			Assert.AreEqual(readingOrder == TextReadingOrder.DetectFromContent, dotsInk.Min > wordsInk.Max, $"Whether the dots ({dotsInk}) are drawn right of the words ({wordsInk})");

			sut.Focus(FocusState.Programmatic);
#if HAS_UNO
			sut.Selection = new TextBlock.Range(11, 14);
#else
			sut.Select(dots.ContentStart, dots.ContentEnd);
#endif
			bitmap = await Capture(host);
			var highlight = DrawnX(bitmap, Colors.Yellow);

			Assert.IsTrue(highlight.Min <= dotsInk.Min + 1 && highlight.Max >= dotsInk.Max - 1, $"The highlight ({highlight}) should cover the dots ({dotsInk})");
			Assert.IsTrue(highlight.Max < wordsInk.Min + 2 || highlight.Min > wordsInk.Max - 2, $"The highlight ({highlight}) should leave the words ({wordsInk}) alone");
		}
		finally
		{
			WindowHelper.WindowContent = null;
		}
	}

	[TestMethod]
	[DataRow(false)]
	[DataRow(true)]
	public async Task When_TextReadingOrder_Empty(bool useText)
	{
		// An empty block keeps its size whatever the reading order: one empty line, as with DetectFromContent.
		TextBlock Create(TextReadingOrder readingOrder)
		{
			var textBlock = new TextBlock { FontSize = 20, FlowDirection = FlowDirection.RightToLeft, TextReadingOrder = readingOrder };
			if (useText)
			{
				textBlock.Text = "";
			}
			return textBlock;
		}

		var detect = Create(TextReadingOrder.DetectFromContent);
		var flow = Create(TextReadingOrder.UseFlowDirection);
		var panel = new StackPanel { Width = BlockWidth, Children = { detect, flow } };

		try
		{
			WindowHelper.WindowContent = panel;
			await WindowHelper.WaitForLoaded(panel);
			await WindowHelper.WaitForIdle();
#if !HAS_UNO
			await UITestHelper.WaitForRender();
#endif

			Assert.IsTrue(detect.ActualHeight > 0, $"An empty block is one line high ({detect.ActualHeight})");
			Assert.AreEqual(detect.ActualHeight, flow.ActualHeight, 0.01, "Height");
			Assert.AreEqual(detect.ActualWidth, flow.ActualWidth, 0.01, "Width");
			Assert.AreEqual(detect.DesiredSize, flow.DesiredSize, "DesiredSize");
		}
		finally
		{
			WindowHelper.WindowContent = null;
		}
	}

	[TestMethod]
	[PlatformSensitive]
	[DataRow(false)]
	[DataRow(true)]
	public async Task When_TextReadingOrder_Changes(bool useText)
	{
		// CTextBlock::OnPropertyChanged invalidates the content when the property changes.
		var sut = useText
			? new TextBlock { Width = BlockWidth, FontSize = 20, FlowDirection = FlowDirection.RightToLeft, Text = "Hello world......", Foreground = new SolidColorBrush(Colors.Red) }
			: Tb(FlowDirection.RightToLeft, TextReadingOrder.DetectFromContent, R("Hello world", Colors.Red), R(".", Colors.Blue));
		bool PeriodRight(RawBitmap bitmap) => useText ? DotsOnTheRight(Letters(bitmap, Colors.Red)) : PeriodOnTheRight(bitmap);

		try
		{
			var (host, bitmap) = await Show(sut);
			Assert.IsTrue(PeriodRight(bitmap), "DetectFromContent, at load");

			sut.TextReadingOrder = TextReadingOrder.UseFlowDirection;
			bitmap = await Capture(host);
			Assert.IsFalse(PeriodRight(bitmap), "Changed to UseFlowDirection");
			AssertAtStart(bitmap, useText ? Letters(bitmap, Colors.Red).Ink : PeriodLineInk(bitmap), right: true, "Changed to UseFlowDirection");

			sut.TextReadingOrder = TextReadingOrder.DetectFromContent;
			bitmap = await Capture(host);
			Assert.IsTrue(PeriodRight(bitmap), "Changed back to DetectFromContent");
		}
		finally
		{
			WindowHelper.WindowContent = null;
		}
	}

	[TestMethod]
	[PlatformSensitive]
	[DataRow(false)]
	[DataRow(true)]
	public async Task When_FlowDirection_Changes_With_UseFlowDirection(bool useText)
	{
		// With UseFlowDirection the text follows the control's direction when it changes after load.
		var sut = useText
			? new TextBlock { Width = BlockWidth, FontSize = 20, TextReadingOrder = TextReadingOrder.UseFlowDirection, Text = "Hello world......", Foreground = new SolidColorBrush(Colors.Red) }
			: Tb(FlowDirection.LeftToRight, TextReadingOrder.UseFlowDirection, R("Hello world", Colors.Red), R(".", Colors.Blue));
		bool PeriodRight(RawBitmap bitmap) => useText ? DotsOnTheRight(Letters(bitmap, Colors.Red)) : PeriodOnTheRight(bitmap);
		InkSpan Line(RawBitmap bitmap) => useText ? Letters(bitmap, Colors.Red).Ink : PeriodLineInk(bitmap);

		try
		{
			var (host, bitmap) = await Show(sut);
			Assert.IsTrue(PeriodRight(bitmap), "Left to right, at load");
			AssertAtStart(bitmap, Line(bitmap), right: false, "Left to right, at load");

			sut.FlowDirection = FlowDirection.RightToLeft;
			bitmap = await Capture(host);
			Assert.IsFalse(PeriodRight(bitmap), "Changed to right to left");
			AssertAtStart(bitmap, Line(bitmap), right: true, "Changed to right to left");

			sut.FlowDirection = FlowDirection.LeftToRight;
			bitmap = await Capture(host);
			Assert.IsTrue(PeriodRight(bitmap), "Changed back to left to right");
			AssertAtStart(bitmap, Line(bitmap), right: false, "Changed back to left to right");
		}
		finally
		{
			WindowHelper.WindowContent = null;
		}
	}
}
