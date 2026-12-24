using System.Threading.Tasks;
using Microsoft.UI;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Uno.UI.RuntimeTests.Helpers;
using static Private.Infrastructure.TestServices;
using static Uno.UI.RuntimeTests.Helpers.TextInkHelper;

#nullable enable

namespace Uno.UI.RuntimeTests.Tests.Windows_UI_Xaml_Controls;

// TextBox.TextReadingOrder and PasswordBox.TextReadingOrder, read from the ink of text that ends in dots. Measured on
// WinUI: with DetectFromContent (the default) the text reads in the direction of its first strong character, otherwise
// in the control's FlowDirection, on every line.
public partial class Given_TextBox
{
	private const string HebrewWithDots = "שלום עולם......";
	private const string LatinWithDots = "Hello world......";

	[TestMethod]
	public void When_TextReadingOrder_Default()
	{
		// CTextBoxBase starts it at DetectFromContent, for both controls.
		Assert.AreEqual(TextReadingOrder.DetectFromContent, new TextBox().TextReadingOrder);
		Assert.AreEqual(TextReadingOrder.DetectFromContent, new PasswordBox().TextReadingOrder);
	}

	[TestMethod]
	[DataRow(typeof(TextBox))]
	[DataRow(typeof(PasswordBox))]
	public void When_TextReadingOrder_Getter_Is_Not_Virtual(System.Type type)
	{
		// Not virtual, as in WinUI: the internal ITextBoxHost the property also implements must not change that.
		var getter = type.GetProperty(nameof(TextBox.TextReadingOrder))?.GetMethod;
		Assert.IsNotNull(getter);
		Assert.IsFalse(getter.IsVirtual);
	}

	private static TextBox ReadingOrderBox(FlowDirection flowDirection, TextReadingOrder readingOrder, string text, bool acceptsReturn = false) => new()
	{
		Width = 300,
		FontSize = 20,
		FlowDirection = flowDirection,
		TextReadingOrder = readingOrder,
		AcceptsReturn = acceptsReturn,
		Text = text,
		Foreground = new SolidColorBrush(Colors.Red),
		BorderThickness = new Thickness(0),
	};

	private static bool DotsRightOfLetters(RawBitmap bitmap, int top = 0, int bottom = int.MaxValue)
	{
		var ink = Letters(bitmap, Colors.Red, top, bottom);
		Assert.IsFalse(ink.Ink.IsEmpty, "The text should be drawn.");
		return TextInkHelper.DotsOnTheRight(ink);
	}

	// Each row changes the value once the box is drawn: the dots move to the other side of the letters.
	[TestMethod]
	[DataRow(FlowDirection.RightToLeft, LatinWithDots, TextReadingOrder.DetectFromContent, TextReadingOrder.UseFlowDirection, false)]
	[DataRow(FlowDirection.RightToLeft, LatinWithDots, TextReadingOrder.UseFlowDirection, TextReadingOrder.DetectFromContent, true)]
	[DataRow(FlowDirection.LeftToRight, HebrewWithDots, TextReadingOrder.DetectFromContent, TextReadingOrder.UseFlowDirection, true)]
	[DataRow(FlowDirection.LeftToRight, HebrewWithDots, TextReadingOrder.UseFlowDirection, TextReadingOrder.DetectFromContent, false)]
	public async Task When_TextReadingOrder_Changed(FlowDirection flowDirection, string text, TextReadingOrder from, TextReadingOrder to, bool dotsOnTheRight)
	{
		var sut = ReadingOrderBox(flowDirection, from, text);

		try
		{
			var (host, before) = await Show(sut);
			Assert.AreEqual(!dotsOnTheRight, DotsRightOfLetters(before), $"Before the change, with {from}");

			sut.TextReadingOrder = to;

			Assert.AreEqual(dotsOnTheRight, DotsRightOfLetters(await Capture(host)), $"After the change to {to}");
		}
		finally
		{
			WindowHelper.WindowContent = null;
		}
	}

	[TestMethod]
	[DataRow(TextReadingOrder.DetectFromContent, TextReadingOrder.UseFlowDirection, false)]
	[DataRow(TextReadingOrder.UseFlowDirection, TextReadingOrder.DetectFromContent, true)]
	public async Task When_TextReadingOrder_Changed_AcceptsReturn(TextReadingOrder from, TextReadingOrder to, bool dotsOnTheRight)
	{
		// Every paragraph takes the reading order, the second as the first.
		var sut = ReadingOrderBox(FlowDirection.RightToLeft, from, LatinWithDots + "\r" + LatinWithDots, acceptsReturn: true);

		try
		{
			var (host, _) = await Show(sut);
			sut.TextReadingOrder = to;
			var bitmap = await Capture(host);

			var (top, bottom) = InkY(bitmap, Colors.Red);
			var gap = top;
			while (gap < bottom && !InkX(bitmap, Colors.Red, gap, gap).IsEmpty)
			{
				gap++;
			}
			Assert.IsTrue(gap < bottom, $"The text should be drawn on two lines: rows {top}..{bottom}.");
			Assert.AreEqual(dotsOnTheRight, DotsRightOfLetters(bitmap, top, gap), "First line");
			Assert.AreEqual(dotsOnTheRight, DotsRightOfLetters(bitmap, gap, bottom), "Second line");
		}
		finally
		{
			WindowHelper.WindowContent = null;
		}
	}

	[TestMethod]
	[DataRow(TextReadingOrder.DetectFromContent, TextReadingOrder.UseFlowDirection, false)]
	[DataRow(TextReadingOrder.UseFlowDirection, TextReadingOrder.DetectFromContent, true)]
	public async Task When_TextReadingOrder_Changed_Revealed_Password(TextReadingOrder from, TextReadingOrder to, bool dotsOnTheRight)
	{
		var sut = new PasswordBox
		{
			Width = 300,
			FontSize = 20,
			FlowDirection = FlowDirection.RightToLeft,
			PasswordRevealMode = PasswordRevealMode.Visible,
			TextReadingOrder = from,
			Password = LatinWithDots,
			Foreground = new SolidColorBrush(Colors.Red),
			BorderThickness = new Thickness(0),
		};

		try
		{
			var (host, before) = await Show(sut);
			Assert.AreEqual(!dotsOnTheRight, DotsRightOfLetters(before), $"Before the change, with {from}");

			sut.TextReadingOrder = to;

			Assert.AreEqual(dotsOnTheRight, DotsRightOfLetters(await Capture(host)), $"After the change to {to}");
		}
		finally
		{
			WindowHelper.WindowContent = null;
		}
	}

	[TestMethod]
	public async Task When_TextReadingOrder_NumberBox_Default()
	{
		// NumberBox.TextReadingOrder defaults to Default (UseFlowDirection) and its template binds it to its TextBox, as on
		// WinUI. With the TextBox aligned from its content, a number (no strong character) in a right-to-left box aligns
		// from the box's direction: on the right. NumberBox.TextAlignment isn't public on WinUI, so it is set on the TextBox.
		var sut = new NumberBox
		{
			Width = 300,
			FontSize = 20,
			FlowDirection = FlowDirection.RightToLeft,
			Value = 123,
			Foreground = new SolidColorBrush(Colors.Red),
			BorderThickness = new Thickness(0),
		};

		try
		{
			var (host, _) = await Show(sut);
			var inputBox = FindTextBox(sut);
			Assert.IsNotNull(inputBox, "The NumberBox should hold a TextBox.");
			inputBox.TextAlignment = TextAlignment.DetectFromContent;
			var bitmap = await Capture(host);
			var ink = InkX(bitmap, Colors.Red);
			var middle = 150d * bitmap.Width / 340;

			Assert.AreEqual(TextReadingOrder.UseFlowDirection, sut.TextReadingOrder);
			Assert.AreEqual(TextReadingOrder.UseFlowDirection, inputBox.TextReadingOrder);
			Assert.IsTrue(!ink.IsEmpty && ink.Min > middle, $"The number should be drawn on the right half of the box: ink {ink}.");
		}
		finally
		{
			WindowHelper.WindowContent = null;
		}
	}

	private static TextBox? FindTextBox(DependencyObject parent)
	{
		for (var i = 0; i < VisualTreeHelper.GetChildrenCount(parent); i++)
		{
			var child = VisualTreeHelper.GetChild(parent, i);
			var found = child as TextBox ?? FindTextBox(child);
			if (found is not null)
			{
				return found;
			}
		}
		return null;
	}

	[TestMethod]
	[DataRow(TextReadingOrder.DetectFromContent, true)]
	[DataRow(TextReadingOrder.UseFlowDirection, false)]
	public async Task When_TextReadingOrder_Selection(TextReadingOrder readingOrder, bool selectionOnTheRight)
	{
		// The dots are selected: their highlight sits where they are drawn.
		var sut = ReadingOrderBox(FlowDirection.RightToLeft, TextReadingOrder.DetectFromContent, LatinWithDots);
		sut.SelectionHighlightColor = new SolidColorBrush(Colors.Lime);
		// Read-only: no delete button appears with focus to move the text.
		sut.IsReadOnly = true;

		try
		{
			var (host, _) = await Show(sut);
			sut.TextReadingOrder = readingOrder;
			// The letters are read before the box takes focus, which changes its foreground on WinUI.
			var letters = Letters(await Capture(host), Colors.Red).Letters;
			Assert.IsFalse(letters.IsEmpty, "The text should be drawn.");
			sut.Focus(FocusState.Programmatic);
			sut.Select("Hello world".Length, "......".Length);
			var selection = InkX(await Capture(host), Colors.Lime);
			Assert.IsFalse(selection.IsEmpty, "The selection should be drawn.");
			Assert.IsTrue(selection.Min > letters.Max || selection.Max < letters.Min, $"The selection ({selection}) should be beside the letters ({letters}).");
			Assert.AreEqual(selectionOnTheRight, selection.Min > letters.Max, $"Whether the selection ({selection}) is right of the letters ({letters}).");
		}
		finally
		{
			WindowHelper.WindowContent = null;
		}
	}
}
