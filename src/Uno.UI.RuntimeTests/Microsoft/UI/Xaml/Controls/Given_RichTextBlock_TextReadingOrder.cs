using System;
using System.Threading.Tasks;
using Microsoft.UI;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Automation.Peers;
using Microsoft.UI.Xaml.Automation.Provider;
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

// RichTextBlock.TextReadingOrder, read from the colour of the ink. The expected values are measured on WinUI: with
// DetectFromContent (the default) a paragraph reads in the direction of its first strong character, otherwise in the
// control's FlowDirection; TextAlignment.DetectFromContent still aligns to the direction of the content.
[TestClass]
[RunsOnUIThread]
[PlatformSensitive]
public class Given_RichTextBlock_TextReadingOrder
{
	private const string Hebrew = "שלום עולם";

	private static Run R(string text, Color color) => new() { Text = text, Foreground = new SolidColorBrush(color) };

	private static Paragraph P(params Inline[] inlines)
	{
		var paragraph = new Paragraph();
		foreach (var inline in inlines)
		{
			paragraph.Inlines.Add(inline);
		}
		return paragraph;
	}

	private static RichTextBlock Rtb(FlowDirection flowDirection, TextReadingOrder readingOrder, params Inline[] inlines)
	{
		var rtb = new RichTextBlock { Width = 300, FontSize = 20, FlowDirection = flowDirection, TextReadingOrder = readingOrder };
		rtb.Blocks.Add(P(inlines));
		return rtb;
	}

	private static void AssertNear(double expected, double actual, double tolerance, string message)
		=> Assert.AreEqual(expected, actual, tolerance, $"{message} (expected {expected}, actual {actual})");

	private static void AssertAtStart(InkSpan line, bool right, string message)
	{
		if (right)
		{
			AssertNear(300, line.Max + 1, 4, $"{message}: the line ({line}) should end at the right edge");
		}
		else
		{
			Assert.IsTrue(line.Min < 6, $"{message}: the line ({line}) should start at the left edge");
		}
	}

	// "Hello world" (red) then "." (blue): whether the period is drawn right of the words.
	private static bool PeriodOnTheRight(RawBitmap bitmap, int top = 0)
	{
		var words = DrawnX(bitmap, Colors.Red, top);
		var period = DrawnX(bitmap, Colors.Blue, top);
		Assert.IsTrue(period.Max < words.Min || period.Min > words.Max, $"The period ({period}) should be beside the words ({words})");
		return period.Min > words.Max;
	}

	private static InkSpan Line(RawBitmap bitmap, int top = 0)
	{
		var words = DrawnX(bitmap, Colors.Red, top);
		var period = DrawnX(bitmap, Colors.Blue, top);
		return new InkSpan(Math.Min(words.Min, period.Min), Math.Max(words.Max, period.Max));
	}

	[TestMethod]
	public void When_TextReadingOrder_Default()
	{
		// CRichTextBlock::CRichTextBlock starts it at DetectFromContent (measured on WinUI: the getter reads
		// DetectFromContent).
		Assert.AreEqual(TextReadingOrder.DetectFromContent, new RichTextBlock().TextReadingOrder);
	}

	[TestMethod]
	[GitHubWorkItem("https://github.com/unoplatform/uno/issues/24339")]
	[DataRow(TextReadingOrder.UseFlowDirection, false)]
	[DataRow(TextReadingOrder.DetectFromContent, true)]
	public async Task When_TextReadingOrder_UseFlowDirection(TextReadingOrder readingOrder, bool periodOnTheRight)
	{
		// Measured on WinUI: in a right-to-left control, "Hello world." reads left to right from its content,
		// and as ".Hello world" in the control's direction. Either way the line starts at the control's start.
		var sut = Rtb(FlowDirection.RightToLeft, readingOrder, R("Hello world", Colors.Red), R(".", Colors.Blue));

		try
		{
			var (_, bitmap) = await Show(sut);
			Assert.AreEqual(periodOnTheRight, PeriodOnTheRight(bitmap), "Whether the period is drawn right of the words");
			AssertAtStart(Line(bitmap), right: true, "Right to left");
		}
		finally
		{
			WindowHelper.WindowContent = null;
		}
	}

	[TestMethod]
	[GitHubWorkItem("https://github.com/unoplatform/uno/issues/24339")]
	[PlatformCondition(ConditionMode.Include, RuntimeTestPlatforms.SkiaWin32 | RuntimeTestPlatforms.NativeWinUI)] // Needs a Hebrew fallback font, which only Windows is known to have here.
	[DataRow(TextReadingOrder.UseFlowDirection, true)]
	[DataRow(TextReadingOrder.DetectFromContent, false)]
	public async Task When_TextReadingOrder_UseFlowDirection_Hebrew(TextReadingOrder readingOrder, bool periodOnTheRight)
	{
		// Measured on WinUI: in a left-to-right control, Hebrew followed by a period reads right to left
		// from its content, the period on its left, and left to right in the control's direction, the period on its right.
		var sut = Rtb(FlowDirection.LeftToRight, readingOrder, R(Hebrew, Colors.Red), R(".", Colors.Blue));

		try
		{
			var (_, bitmap) = await Show(sut);
			Assert.AreEqual(periodOnTheRight, PeriodOnTheRight(bitmap), "Whether the period is drawn right of the words");
			AssertAtStart(Line(bitmap), right: false, "Left to right");
		}
		finally
		{
			WindowHelper.WindowContent = null;
		}
	}

	[TestMethod]
	[DataRow(TextReadingOrder.UseFlowDirection, false)]
	[DataRow(TextReadingOrder.DetectFromContent, true)]
	public async Task When_TextAlignment_DetectFromContent(TextReadingOrder readingOrder, bool periodOnTheRight)
	{
		// TextAlignment.DetectFromContent aligns to the start of the content's direction whatever the reading order, as
		// TextStore::Initialize detects it separately (measured on WinUI: ".Hello world" at the left edge of a
		// right-to-left control with UseFlowDirection).
		var sut = Rtb(FlowDirection.RightToLeft, readingOrder, R("Hello world", Colors.Red), R(".", Colors.Blue));
		sut.TextAlignment = TextAlignment.DetectFromContent;

		try
		{
			var (_, bitmap) = await Show(sut);
			Assert.AreEqual(periodOnTheRight, PeriodOnTheRight(bitmap), "Whether the period is drawn right of the words");
			AssertAtStart(Line(bitmap), right: false, "Left-to-right content");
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
	public async Task When_TextReadingOrder_Per_Paragraph(TextReadingOrder readingOrder, bool hebrewPeriodOnTheRight)
	{
		// Measured on WinUI: each paragraph reads by its own content with DetectFromContent, and all of them in the
		// control's direction otherwise. The first paragraph is Latin, the second Hebrew.
		var sut = Rtb(FlowDirection.LeftToRight, readingOrder, R("Hello world", Colors.Red), R(".", Colors.Blue));
		sut.Blocks.Add(P(R(Hebrew, Colors.Green), R(".", Colors.Magenta)));

		try
		{
			var (_, bitmap) = await Show(sut);
			Assert.IsTrue(PeriodOnTheRight(bitmap), "The Latin paragraph reads left to right");
			var hebrew = DrawnX(bitmap, Colors.Green);
			var period = DrawnX(bitmap, Colors.Magenta);
			Assert.AreEqual(hebrewPeriodOnTheRight, period.Min > hebrew.Max, $"Whether the Hebrew paragraph's period ({period}) is right of its words ({hebrew})");
			Assert.IsTrue(Math.Min(hebrew.Min, period.Min) < 6, "The Hebrew paragraph starts at the left edge");
		}
		finally
		{
			WindowHelper.WindowContent = null;
		}
	}

	[TestMethod]
	[PlatformCondition(ConditionMode.Include, RuntimeTestPlatforms.SkiaWin32 | RuntimeTestPlatforms.NativeWinUI)] // Needs a Hebrew fallback font, which only Windows is known to have here.
	[DataRow("Hello", "שלום", FlowDirection.RightToLeft, true)]
	[DataRow("123", "שלום", FlowDirection.LeftToRight, false)]
	[DataRow("שלום", "Hello", FlowDirection.LeftToRight, false)]
	public async Task When_LineBreak_Keeps_Paragraph_Direction(string firstLine, string secondLine, FlowDirection flowDirection, bool periodOnTheRight)
	{
		// A LineBreak doesn't start a new paragraph: its first strong character sets the direction of all its lines
		// (measured on WinUI: after "Hello", Hebrew and a period read left to right in a right-to-left control; after
		// "123", which has none, they read right to left in a left-to-right control; after Hebrew, "Hello." reads right
		// to left in a left-to-right control, the period on its left).
		var sut = Rtb(flowDirection, TextReadingOrder.DetectFromContent, R(firstLine, Colors.Red), new LineBreak(), R(secondLine, Colors.Green), R(".", Colors.Blue));

		try
		{
			var (_, bitmap) = await Show(sut);
			var (top, _) = DrawnY(bitmap, Colors.Green);
			var word = DrawnX(bitmap, Colors.Green, top - 2);
			var period = DrawnX(bitmap, Colors.Blue, top - 2);
			Assert.AreEqual(periodOnTheRight, period.Min > word.Max, $"Whether the second line's period ({period}) is right of its word ({word})");
		}
		finally
		{
			WindowHelper.WindowContent = null;
		}
	}

	[TestMethod]
	public async Task When_TextReadingOrder_Changes()
	{
		// CRichTextBlock::OnPropertyChanged invalidates the content when the property changes.
		var sut = Rtb(FlowDirection.RightToLeft, TextReadingOrder.DetectFromContent, R("Hello world", Colors.Red), R(".", Colors.Blue));

		try
		{
			var (host, bitmap) = await Show(sut);
			Assert.IsTrue(PeriodOnTheRight(bitmap), "DetectFromContent, at load");

			sut.TextReadingOrder = TextReadingOrder.UseFlowDirection;
			bitmap = await Capture(host);
			Assert.IsFalse(PeriodOnTheRight(bitmap), "Changed to UseFlowDirection");
			AssertAtStart(Line(bitmap), right: true, "Changed to UseFlowDirection");

			sut.TextReadingOrder = TextReadingOrder.DetectFromContent;
			bitmap = await Capture(host);
			Assert.IsTrue(PeriodOnTheRight(bitmap), "Changed back to DetectFromContent");
		}
		finally
		{
			WindowHelper.WindowContent = null;
		}
	}

	[TestMethod]
	[DataRow(FlowDirection.RightToLeft, TextReadingOrder.UseFlowDirection)]
	[DataRow(FlowDirection.LeftToRight, TextReadingOrder.UseFlowDirection)]
	[DataRow(FlowDirection.LeftToRight, TextReadingOrder.DetectFromContent)]
	public async Task When_Overflow_Follows_Master_TextReadingOrder(FlowDirection overflowDirection, TextReadingOrder readingOrder)
	{
		// The overflow lays out with its master's reading order, as with its FlowDirection (measured on WinUI with a
		// right-to-left master: ".Hello world" at the right edge with UseFlowDirection, whatever the overflow's own
		// direction).
		var master = Rtb(FlowDirection.RightToLeft, readingOrder, R("First", Colors.Gray));
		master.Height = 30;
		master.Blocks.Add(P(R("Hello world", Colors.Red), R(".", Colors.Blue)));
		var overflow = new RichTextBlockOverflow { Width = 300, Height = 40, FlowDirection = overflowDirection };
		master.OverflowContentTarget = overflow;
		var panel = new StackPanel();
		panel.Children.Add(master);
		panel.Children.Add(overflow);

		try
		{
			var (host, bitmap) = await Show(panel);
			var top = (int)overflow.TransformToVisual(host).TransformPoint(new Point(0, 0)).Y;
			Assert.AreEqual(readingOrder == TextReadingOrder.DetectFromContent, PeriodOnTheRight(bitmap, top), "Whether the overflow's period is drawn right of its words");
			AssertAtStart(Line(bitmap, top), right: true, "The master's start");
		}
		finally
		{
			WindowHelper.WindowContent = null;
		}
	}

	[TestMethod]
	public async Task When_Master_TextReadingOrder_Changes_Updates_Overflow()
	{
		// A change on the master lays its overflow out again too (CRichTextBlock::OnPropertyChanged invalidates the
		// content, which reaches the overflow chain).
		var master = Rtb(FlowDirection.RightToLeft, TextReadingOrder.DetectFromContent, R("First", Colors.Gray));
		master.Height = 30;
		master.Blocks.Add(P(R("Hello world", Colors.Red), R(".", Colors.Blue)));
		var overflow = new RichTextBlockOverflow { Width = 300, Height = 40 };
		master.OverflowContentTarget = overflow;
		var panel = new StackPanel();
		panel.Children.Add(master);
		panel.Children.Add(overflow);

		try
		{
			var (host, bitmap) = await Show(panel);
			var top = (int)overflow.TransformToVisual(host).TransformPoint(new Point(0, 0)).Y;
			Assert.IsTrue(PeriodOnTheRight(bitmap, top), "DetectFromContent, at load");

			master.TextReadingOrder = TextReadingOrder.UseFlowDirection;
			bitmap = await Capture(host);
			Assert.IsFalse(PeriodOnTheRight(bitmap, top), "The master changed to UseFlowDirection");
		}
		finally
		{
			WindowHelper.WindowContent = null;
		}
	}

	[TestMethod]
	[DataRow(TextReadingOrder.UseFlowDirection)]
	[DataRow(TextReadingOrder.DetectFromContent)]
	public async Task When_Geometry_Follows_Reading_Order(TextReadingOrder readingOrder)
	{
		// Character rects (the caret's geometry) and hit-tests are where the characters are drawn, at either value.
		var words = R("Hello world", Colors.Red);
		var period = R(".", Colors.Blue);
		var sut = Rtb(FlowDirection.RightToLeft, readingOrder, words, period);

		try
		{
			var (host, bitmap) = await Show(sut);
			var wordsInk = DrawnX(bitmap, Colors.Red);
			var periodInk = DrawnX(bitmap, Colors.Blue);
			var toHost = sut.TransformToVisual(host);

			Assert.AreEqual(readingOrder == TextReadingOrder.DetectFromContent, periodInk.Min > wordsInk.Max, $"Whether the period ({periodInk}) is drawn right of the words ({wordsInk})");

			var periodRect = toHost.TransformBounds(period.ContentStart!.GetCharacterRect(LogicalDirection.Forward));
			var hRect = toHost.TransformBounds(words.ContentStart!.GetCharacterRect(LogicalDirection.Forward));
			AssertNear((periodInk.Min + periodInk.Max + 1) / 2.0, (periodRect.Left + periodRect.Right) / 2, 4, $"The period's rect {periodRect} should be on its ink ({periodInk})");
			AssertNear(wordsInk.Min, hRect.X, 4, $"The rect of 'H' {hRect} should be at the left edge of the words' ink ({wordsInk})");

			var fromHost = host.TransformToVisual(sut);
			var periodHit = sut.GetPositionFromPoint(fromHost.TransformPoint(new Point((periodInk.Min + periodInk.Max) / 2.0, 12)));
			var wordsHit = sut.GetPositionFromPoint(fromHost.TransformPoint(new Point((wordsInk.Min + wordsInk.Max) / 2.0, 12)));
			Assert.IsTrue(
				periodHit is not null && periodHit.Offset >= period.ContentStart.Offset && periodHit.Offset <= period.ContentEnd!.Offset,
				$"A point on the period should resolve to one of its edges (got offset {periodHit?.Offset}, period {period.ContentStart.Offset}..{period.ContentEnd?.Offset})");
			Assert.AreSame(words, wordsHit?.Parent, "A point on the words should resolve into them");
		}
		finally
		{
			WindowHelper.WindowContent = null;
		}
	}

	[TestMethod]
	[DataRow(TextReadingOrder.UseFlowDirection)]
	[DataRow(TextReadingOrder.DetectFromContent)]
	public async Task When_Selection_Follows_Reading_Order(TextReadingOrder readingOrder)
	{
		// The selection of the period is highlighted where the period is drawn, at either value.
		var words = R("Hello world", Colors.Red);
		var period = R("...", Colors.Blue);
		var sut = Rtb(FlowDirection.RightToLeft, readingOrder, words, period);
		sut.SelectionHighlightColor = new SolidColorBrush(Colors.Yellow);

		try
		{
			var (host, bitmap) = await Show(sut);
			var periodInk = DrawnX(bitmap, Colors.Blue);
			var wordsInk = DrawnX(bitmap, Colors.Red);
			Assert.AreEqual(readingOrder == TextReadingOrder.DetectFromContent, periodInk.Min > wordsInk.Max, $"Whether the dots ({periodInk}) are drawn right of the words ({wordsInk})");

			sut.Focus(FocusState.Programmatic);
			sut.Select(period.ContentStart!, period.ContentEnd!);
			bitmap = await Capture(host);
			var highlight = DrawnX(bitmap, Colors.Yellow);

			Assert.IsTrue(highlight.Min <= periodInk.Min + 1 && highlight.Max >= periodInk.Max - 1, $"The highlight ({highlight}) should cover the dots ({periodInk})");
			Assert.IsTrue(highlight.Max < wordsInk.Min + 2 || highlight.Min > wordsInk.Max - 2, $"The highlight ({highlight}) should leave the words ({wordsInk}) alone");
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
	public async Task When_Hyperlink_Hit_Test_Follows_Reading_Order(TextReadingOrder readingOrder)
	{
		// "Link שלום" in a right-to-left control: the link is drawn left of the Hebrew word from its content and right of
		// it in the control's direction, and a point on its ink resolves into it, which is how a click reaches it.
		var linkRun = new Run { Text = "Link" };
		var link = new Hyperlink { Foreground = new SolidColorBrush(Colors.Red), UnderlineStyle = UnderlineStyle.None };
		link.Inlines.Add(linkRun);
		var sut = Rtb(FlowDirection.RightToLeft, readingOrder, link, R(" שלום", Colors.Green));

		try
		{
			var (host, bitmap) = await Show(sut);
			var linkInk = DrawnX(bitmap, Colors.Red);
			var hebrewInk = DrawnX(bitmap, Colors.Green);
			Assert.AreEqual(readingOrder == TextReadingOrder.DetectFromContent, linkInk.Max < hebrewInk.Min, $"Whether the link ({linkInk}) is drawn left of the Hebrew word ({hebrewInk})");

			var position = sut.GetPositionFromPoint(host.TransformToVisual(sut).TransformPoint(new Point((linkInk.Min + linkInk.Max) / 2.0, 12)));
			Assert.AreSame(linkRun, position?.Parent, "A point on the drawn link should resolve into it");
		}
		finally
		{
			WindowHelper.WindowContent = null;
		}
	}

	[TestMethod]
	[DataRow(TextReadingOrder.UseFlowDirection)]
	[DataRow(TextReadingOrder.DetectFromContent)]
	public async Task When_Text_Pattern_Follows_Reading_Order(TextReadingOrder readingOrder)
	{
		// The Text pattern a screen reader uses: the selection surfaces as a range with its text, and the range's
		// rectangles are where it is drawn, the period left of the words with UseFlowDirection and right of them otherwise.
		// A trailing space keeps the period's range off the paragraph's end.
		var words = R("Hello world", Colors.Red);
		var period = R(".", Colors.Blue);
		var sut = Rtb(FlowDirection.RightToLeft, readingOrder, words, period, R(" ", Colors.Gray));

		try
		{
			var (_, bitmap) = await Show(sut);
			var periodInk = DrawnX(bitmap, Colors.Blue);
			var wordsInk = DrawnX(bitmap, Colors.Red);
			Assert.AreEqual(readingOrder == TextReadingOrder.DetectFromContent, periodInk.Min > wordsInk.Max, $"Whether the period ({periodInk}) is drawn right of the words ({wordsInk})");

			var peer = FrameworkElementAutomationPeer.CreatePeerForElement(sut);
			var provider = peer.GetPattern(PatternInterface.Text) as ITextProvider;
			Assert.IsNotNull(provider, "The RichTextBlock should expose the Text pattern");
			Assert.AreEqual("Hello world. \r\n", provider!.DocumentRange.GetText(-1), "The text stays in logical order");

			(string Text, double Center) Selected(TextPointer start, TextPointer end)
			{
				sut.Select(start, end);
				var ranges = provider.GetSelection();
				Assert.AreEqual(1, ranges.Length, "One selection range");
				ranges[0].GetBoundingRectangles(out var rectangles);
				Assert.AreEqual(4, rectangles.Length, "One rectangle for a run on one line");
				return (ranges[0].GetText(-1), rectangles[0] + rectangles[2] / 2);
			}

			var (periodText, periodCenter) = Selected(period.ContentStart!, period.ContentStart!.GetPositionAtOffset(1, LogicalDirection.Forward)!);
			var (wordsText, wordsCenter) = Selected(words.ContentStart!, words.ContentStart!.GetPositionAtOffset(11, LogicalDirection.Forward)!);
			Assert.AreEqual(".", periodText);
			Assert.AreEqual("Hello world", wordsText);
			Assert.AreEqual(readingOrder == TextReadingOrder.DetectFromContent, periodCenter > wordsCenter, $"Whether the period's rectangle (center {periodCenter}) is right of the words' (center {wordsCenter})");
		}
		finally
		{
			WindowHelper.WindowContent = null;
		}
	}
}
