using System.Linq;
using System.Threading.Tasks;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Documents;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Documents.TextFormatting;
using Uno.UI;
using Uno.UI.Extensions;
using Uno.UI.Helpers;
using Windows.Foundation;
using Windows.System;
using static Private.Infrastructure.TestServices;

#nullable enable

namespace Uno.UI.RuntimeTests.Tests.Windows_UI_Xaml_Controls;

public partial class Given_TextAlignment_DetectFromContent
{
	// Until the fonts of every TextBlock under the host have loaded (the bundled one, and the fallbacks of the characters it
	// lacks) and no layout follows: a font that arrives later lays the text out again, and moves its ink.
	internal static async Task WaitForFonts(FrameworkElement host)
	{
		var blocks = host.EnumerateDescendants().OfType<TextBlock>().ToArray();
		foreach (var block in blocks)
		{
			var size = (float)block.FontSize;
			var (weight, stretch, style) = (block.FontWeight, block.FontStretch, block.FontStyle);
			var primary = await FontDetailsCache.GetFont(block.FontFamily?.Source, size, weight, stretch, style).loadedTask;
			await IgnoreFailure(FontDetailsCache.GetFont(FeatureConfiguration.Font.SymbolsFont, size, weight, stretch, style).loadedTask);
			var text = string.Concat(block.Inlines.TraversedTree.leafTree.Select(inline => inline.GetText()));
			foreach (var rune in text.EnumerateRunes())
			{
				if (!primary.FontHandle.ContainsGlyph(rune.Value))
				{
					await IgnoreFailure(FontDetailsCache.GetFontForCodepoint(rune.Value, size, weight, stretch, style));
				}
			}
		}

		var stablePasses = 0;
		for (var i = 0; i < 100 && stablePasses < 3; i++)
		{
			var versions = blocks.Select(block => block.TextLayoutVersion).ToArray();
			await Task.Delay(50);
			await WindowHelper.WaitForIdle();
			stablePasses = versions.SequenceEqual(blocks.Select(block => block.TextLayoutVersion)) ? stablePasses + 1 : 0;
		}

		Assert.AreEqual(3, stablePasses, "The text kept being laid out again after its fonts loaded.");

		static async Task IgnoreFailure<T>(Task<T> task)
		{
			try
			{
				await task;
			}
			catch
			{
			}
		}
	}

	// Typed one character at a time through the TextBox's key handling, as a keyboard layout delivers it.
	private static async Task Type(TextBox box, string text)
	{
		foreach (var c in text)
		{
			box.SafeRaiseEvent(UIElement.KeyDownEvent, new KeyRoutedEventArgs(box, VirtualKey.None, VirtualKeyModifiers.None, unicodeKey: c));
			box.SafeRaiseEvent(UIElement.KeyUpEvent, new KeyRoutedEventArgs(box, VirtualKey.None, VirtualKeyModifiers.None, unicodeKey: c));
			await WindowHelper.WaitForIdle();
		}
	}

	[TestMethod]
	[DataRow("25", "left", " " + Arabic, "right", FlowDirection.LeftToRight)]
	[DataRow("25", "left", " " + Arabic, "right", FlowDirection.RightToLeft)]
	[DataRow("(", "left", Arabic + ")", "right", FlowDirection.LeftToRight)]
	[DataRow("123", "left", "", "left", FlowDirection.RightToLeft)]
	[DataRow("… ", "left", "abc", "left", FlowDirection.RightToLeft)]
	[GitHubWorkItem("https://github.com/unoplatform/uno/issues/26958")]
	public async Task When_Typed_Into_Empty_TextBox(string first, string firstSide, string rest, string finalSide, FlowDirection flowDirection)
	{
		// Measured on WinUI by setting the text one character longer each time, with a left-to-right keyboard: the text
		// moves to the right as soon as its first strong character is right to left.
		using var _ = TextBoxCore.SetKeyboardRightToLeftForTesting(false);
		var sut = Box(flowDirection, TextAlignment.DetectFromContent);

		try
		{
			var host = await Load(sut);
			sut.Focus(FocusState.Programmatic);
			await WindowHelper.WaitForIdle();

			await Type(sut, first);
			Assert.AreEqual(first, sut.Text);
			AssertSides(await InkLines(host), firstSide, $"After typing \"{first}\"", focused: true);

			await Type(sut, rest);
			Assert.AreEqual(first + rest, sut.Text);
			var lines = await InkLines(host);
			AssertSides(lines, finalSide, $"After typing \"{first + rest}\"", focused: true);

			// The selection follows the text.
			await AssertSelectionOnInk(sut, host);
		}
		finally
		{
			WindowHelper.WindowContent = null;
		}
	}

	// Where the caret is drawn, from the layout the box draws it from.
	private static double CaretX(TextBox box, FrameworkElement host)
	{
		var block = box.TextBoxView!.DisplayBlock;
		var rect = block.ParsedText!.GetRectForIndex(box.SelectionStart);
		return block.TransformToVisual(host).TransformPoint(new Point(rect.Left, rect.Top + rect.Height / 2)).X;
	}

	private static async Task Press(TextBox box, VirtualKey key)
	{
		box.SafeRaiseEvent(UIElement.KeyDownEvent, new KeyRoutedEventArgs(box, key, VirtualKeyModifiers.None));
		box.SafeRaiseEvent(UIElement.KeyUpEvent, new KeyRoutedEventArgs(box, key, VirtualKeyModifiers.None));
		await WindowHelper.WaitForIdle();
	}

	[TestMethod]
	[DataRow(FlowDirection.LeftToRight)]
	[DataRow(FlowDirection.RightToLeft)]
	[GitHubWorkItem("https://github.com/unoplatform/uno/issues/26958")]
	public async Task When_Typed_Then_Deleted(FlowDirection flowDirection)
	{
		// Typed through the box's key handling, focused, with a left-to-right keyboard. Measured on WinUI by setting the
		// text in code, focused, and reading the caret from the screen: an empty box has its caret at the left; "1" stays at
		// the left; "1\u0645" moves to the right and stays there when deleted back to "1" or to nothing, as a TextBox keeps its
		// last direction while it has no strong character; an empty box that gets focus again, or whose TextAlignment is
		// set again, takes the keyboard's direction: the left.
		using var _ = TextBoxCore.SetKeyboardRightToLeftForTesting(false);
		var sut = Box(flowDirection, TextAlignment.DetectFromContent);

		try
		{
			var host = await Load(sut);
			var other = new Button { Content = "x", HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Bottom };
			host.Children.Add(other);
			sut.Focus(FocusState.Programmatic);
			await WindowHelper.WaitForIdle();
			Assert.IsTrue(CaretX(sut, host) < 150, $"Empty: the caret ({CaretX(sut, host)}) should be at the left");

			await Type(sut, "1");
			AssertSides(await InkLines(host), "left", "After \"1\"", focused: true);

			await Type(sut, "\u0645");
			AssertSides(await InkLines(host), "right", "After a digit and an Arabic letter", focused: true);

			await Press(sut, VirtualKey.Back);
			AssertSides(await InkLines(host), "right", "Back to \"1\"", focused: true);
			await Press(sut, VirtualKey.Back);
			Assert.AreEqual("", sut.Text);
			Assert.IsTrue(CaretX(sut, host) > 150, $"Deleted back to empty: the caret ({CaretX(sut, host)}) should stay at the right");

			other.Focus(FocusState.Programmatic);
			await WindowHelper.WaitForIdle();
			sut.Focus(FocusState.Programmatic);
			await WindowHelper.WaitForIdle();
			Assert.IsTrue(CaretX(sut, host) < 150, $"Focused again while empty: the caret ({CaretX(sut, host)}) should take the keyboard's direction, the left");

			await Type(sut, "\u0645");
			await Press(sut, VirtualKey.Back);
			Assert.IsTrue(CaretX(sut, host) > 150, $"Emptied again: the caret ({CaretX(sut, host)}) should stay at the right");
			sut.TextAlignment = TextAlignment.Left;
			sut.TextAlignment = TextAlignment.DetectFromContent;
			await WindowHelper.WaitForIdle();
			Assert.IsTrue(CaretX(sut, host) < 150, $"TextAlignment set again while empty: the caret ({CaretX(sut, host)}) should be at the left");
		}
		finally
		{
			WindowHelper.WindowContent = null;
		}
	}

	[TestMethod]
	[DataRow(FlowDirection.LeftToRight, "left")]
	[DataRow(FlowDirection.RightToLeft, "right")]
	[GitHubWorkItem("https://github.com/unoplatform/uno/issues/26958")]
	public async Task When_Keyboard_Direction_Unknown(FlowDirection flowDirection, string side)
	{
		// Where the platform doesn't tell the keyboard's direction (all but Windows), an empty box that gets focus takes its
		// FlowDirection's: the caret sits at the right of a right-to-left box, and a digit typed first stays there.
		using var _ = TextBoxCore.SetKeyboardRightToLeftForTesting(null);
		var sut = Box(flowDirection, TextAlignment.DetectFromContent);

		try
		{
			var host = await Load(sut);
			sut.Focus(FocusState.Programmatic);
			await WindowHelper.WaitForIdle();
			Assert.AreEqual(side, CaretX(sut, host) < 150 ? "left" : "right", $"Empty: the caret ({CaretX(sut, host)})");
			Assert.AreEqual(flowDirection is FlowDirection.RightToLeft, ((UnicodeText)sut.TextBoxView!.DisplayBlock.ParsedText!).ContentRightToLeft, "Empty: the content's direction");

			await Type(sut, "1");
			AssertSides(await InkLines(host), side, "After \"1\"", focused: true);
		}
		finally
		{
			WindowHelper.WindowContent = null;
		}
	}

	[TestMethod]
	[DataRow("\u001C")]
	[DataRow("\u001D")]
	[DataRow("\u001E")]
	[GitHubWorkItem("https://github.com/unoplatform/uno/issues/26958")]
	public void When_Information_Separator_Ends_The_Search(string separator)
	{
		// The TextBlock rule stops at U+001C to U+001E, as WinUI's does (When_TextBlock_Information_Separator).
		var text = "123" + separator + Arabic;
		Assert.IsFalse(UnicodeText.IsContentRightToLeft(text, FlowDirection.LeftToRight, ContentAlignmentRule.WholeText));
		Assert.IsTrue(UnicodeText.IsContentRightToLeft(text, FlowDirection.RightToLeft, ContentAlignmentRule.WholeText));
		Assert.IsTrue(UnicodeText.IsContentRightToLeft("123 " + Arabic, FlowDirection.LeftToRight, ContentAlignmentRule.WholeText));
	}

	[TestMethod]
	[DataRow(false)]
	[DataRow(true)]
	[GitHubWorkItem("https://github.com/unoplatform/uno/issues/26958")]
	public async Task When_Trimming_Changes_With_The_Shaping_Kept(bool inRun)
	{
		// A digits line, then Hebrew, left to right: the whole text's first strong character is right to left, set through
		// Text or in a Run. Changing the trimming neither shapes the text again nor moves the detected side.
		const string text = "123\n\u05E9\u05DC\u05D5\u05DD";
		var sut = new TextBlock { TextAlignment = TextAlignment.DetectFromContent, FlowDirection = FlowDirection.LeftToRight };
		if (inRun)
		{
			sut.Inlines.Add(new Run { Text = text });
		}
		else
		{
			sut.Text = text;
		}

		try
		{
			WindowHelper.WindowContent = new Border { Width = 300, Child = sut };
			await WindowHelper.WaitForLoaded(sut);
			await WindowHelper.WaitForIdle();
			var shaped = (UnicodeText)sut.ParsedText;
			Assert.IsTrue(shaped.KeepsShaping, "The layout keeps no shaping.");
			Assert.AreEqual(TextAlignment.Right, shaped.TextAlignment, "Before any trimming change");

			foreach (var trimming in new[] { TextTrimming.Clip, TextTrimming.None, TextTrimming.Clip })
			{
				sut.TextTrimming = trimming;
				sut.UpdateLayout();
				var layout = (UnicodeText)sut.ParsedText;
				Assert.IsTrue(layout.SharesShapingWith(shaped), $"TextTrimming.{trimming} shaped the text again.");
				Assert.AreEqual(TextAlignment.Right, layout.TextAlignment, $"TextTrimming.{trimming}");
			}
		}
		finally
		{
			WindowHelper.WindowContent = null;
		}
	}
}
