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

#nullable enable

namespace Uno.UI.RuntimeTests.Tests.Windows_UI_Xaml_Controls;

// TextAlignment.DetectFromContent aligns text to the start of its content's direction, set by its first strong
// character: digits and neutrals don't count. Measured on WinUI, read here from the colour of the ink:
// - a TextBlock reads its whole text, set through Text or inlines, and falls back to its FlowDirection's start (WinUI reads
//   only the first paragraph of a Text: see When_TextBlock_Whole_Text);
// - a TextBox reads its whole text, and falls back to the left (left to right).
// Every line of the text takes that one alignment. The right-to-left text is Arabic in a bundled font, so every target
// draws it.
[TestClass]
[RunsOnUIThread]
public partial class Given_TextAlignment_DetectFromContent
{
	internal const string Arabic = "\u0645\u0631\u062D\u0628\u0627";

	internal static FontFamily ArabicFont => new("ms-appx:///Assets/Fonts/NotoSansArabic-Regular.ttf");

	internal readonly record struct InkSpan(int Min, int Max)
	{
		public override string ToString() => $"{Min}..{Max}";
	}

	private static bool IsInk(Color pixel, Color color)
		=> pixel.A > 128 && Math.Abs(pixel.R - color.R) + Math.Abs(pixel.G - color.G) + Math.Abs(pixel.B - color.B) < 90;

	// The ink of each line in a colour (red by default), from top to bottom: rows with ink, split at gaps of three rows or
	// more. A span under seven rows tall (the dot of a '!', the dots of an Arabic letter) joins the nearer of its
	// neighbours, so lines set close together (Arabic letters reach far below the baseline) still count apart.
	internal static async Task<List<InkSpan>> InkLines(FrameworkElement host, Color? color = null)
	{
		var ink = color ?? Colors.Red;
		await WindowHelper.WaitForIdle();
		var bitmap = await UITestHelper.ScreenShot(host);
		var spans = new List<(int Top, int Bottom, int Min, int Max)>();
		for (var y = 0; y < bitmap.Height; y++)
		{
			int rowMin = int.MaxValue, rowMax = -1;
			for (var x = 0; x < bitmap.Width; x++)
			{
				if (IsInk(bitmap.GetPixel(x, y), ink))
				{
					rowMin = Math.Min(rowMin, x);
					rowMax = Math.Max(rowMax, x);
				}
			}
			if (rowMax < 0)
			{
				continue;
			}
			if (spans.Count > 0 && y - spans[^1].Bottom <= 3)
			{
				var last = spans[^1];
				spans[^1] = (last.Top, y, Math.Min(last.Min, rowMin), Math.Max(last.Max, rowMax));
			}
			else
			{
				spans.Add((y, y, rowMin, rowMax));
			}
		}

		for (var i = 0; i < spans.Count && spans.Count > 1;)
		{
			var span = spans[i];
			if (span.Bottom - span.Top >= 6)
			{
				i++;
				continue;
			}

			var gapBefore = i > 0 ? span.Top - spans[i - 1].Bottom : int.MaxValue;
			var gapAfter = i < spans.Count - 1 ? spans[i + 1].Top - span.Bottom : int.MaxValue;
			var into = gapBefore <= gapAfter ? i - 1 : i + 1;
			var other = spans[into];
			spans[into] = (Math.Min(other.Top, span.Top), Math.Max(other.Bottom, span.Bottom), Math.Min(other.Min, span.Min), Math.Max(other.Max, span.Max));
			spans.RemoveAt(i);
			i = Math.Max(0, Math.Min(i, into));
		}

		return spans.Select(span => new InkSpan(span.Min, span.Max)).ToList();
	}

	internal static async Task<Grid> Load(FrameworkElement element)
	{
		var host = new Grid { Width = 340, Height = 120, Background = new SolidColorBrush(Colors.White), FlowDirection = FlowDirection.LeftToRight };
		element.HorizontalAlignment = HorizontalAlignment.Left;
		element.VerticalAlignment = VerticalAlignment.Top;
		host.Children.Add(element);
		await UITestHelper.Load(host);
#if HAS_UNO
		await WaitForFonts(host);
#endif
		return host;
	}

	internal static TextBox Box(FlowDirection flowDirection, TextAlignment alignment, bool multiline = false)
	{
		var box = new TextBox
		{
			Width = 300,
			FontSize = 20,
			FontFamily = ArabicFont,
			FlowDirection = flowDirection,
			TextAlignment = alignment,
			Foreground = new SolidColorBrush(Colors.Red),
			BorderThickness = new Thickness(0),
			IsSpellCheckEnabled = false,
			AcceptsReturn = multiline,
			TextWrapping = multiline ? TextWrapping.Wrap : TextWrapping.NoWrap,
			SelectionHighlightColor = new SolidColorBrush(Colors.Yellow),
		};
		// Keep the text red while the box has focus or the pointer.
		box.Resources["TextControlForegroundFocused"] = new SolidColorBrush(Colors.Red);
		box.Resources["TextControlForegroundPointerOver"] = new SolidColorBrush(Colors.Red);
		return box;
	}

	// Whether a line sits at the left or the right edge of a 300 px control (the TextBox has some padding). A focused box
	// shows its buttons and narrows its text's room, so there only the half the line is in counts.
	internal static string Side(InkSpan line, bool focused = false)
		=> focused
			? (line.Min + line.Max < 300 ? "left" : "right")
			: line.Min < 30 ? "left" : line.Max > 270 ? "right" : $"neither ({line})";

	internal static void AssertSides(List<InkSpan> lines, string sides, string what, bool focused = false)
	{
		var expected = sides.Split(',');
		Assert.AreEqual(expected.Length, lines.Count, $"{what}: line count (ink {string.Join(", ", lines)})");
		for (var i = 0; i < expected.Length; i++)
		{
			Assert.AreEqual(expected[i], Side(lines[i], focused), $"{what}: line {i + 1} (ink {lines[i]})");
		}
	}

	[TestMethod]
	[DataRow("25 " + Arabic, FlowDirection.LeftToRight, "right")]
	[DataRow("25 " + Arabic, FlowDirection.RightToLeft, "right")]
	[DataRow("(" + Arabic + ")", FlowDirection.LeftToRight, "right")]
	[DataRow("!? " + Arabic, FlowDirection.LeftToRight, "right")]
	[DataRow("123", FlowDirection.LeftToRight, "left")]
	[DataRow("123", FlowDirection.RightToLeft, "right")]
	[DataRow("… abc", FlowDirection.RightToLeft, "left")]
	[DataRow(Arabic + "\n123", FlowDirection.LeftToRight, "right,right")]
	[DataRow("abc\n" + Arabic, FlowDirection.RightToLeft, "left,left")]
	[GitHubWorkItem("https://github.com/unoplatform/uno/issues/26958")]
	public async Task When_TextBlock(string text, FlowDirection flowDirection, string sides)
	{
		var sut = new TextBlock { Width = 300, FontSize = 20, FontFamily = ArabicFont, FlowDirection = flowDirection, TextAlignment = TextAlignment.DetectFromContent, Text = text, Foreground = new SolidColorBrush(Colors.Red) };

		try
		{
			var host = await Load(sut);
			AssertSides(await InkLines(host), sides, $"TextBlock \"{text}\", {flowDirection}");
		}
		finally
		{
			WindowHelper.WindowContent = null;
		}
	}

	[TestMethod]
	[DataRow("25 " + Arabic, FlowDirection.LeftToRight, "right")]
	[DataRow("25 " + Arabic, FlowDirection.RightToLeft, "right")]
	[DataRow("(" + Arabic + ")", FlowDirection.LeftToRight, "right")]
	[DataRow("!? " + Arabic, FlowDirection.RightToLeft, "right")]
	[DataRow("123", FlowDirection.LeftToRight, "left")]
	[DataRow("123", FlowDirection.RightToLeft, "left")]
	[DataRow("!?", FlowDirection.RightToLeft, "left")]
	[DataRow("… abc", FlowDirection.RightToLeft, "left")]
	[DataRow("123\r" + Arabic, FlowDirection.LeftToRight, "right,right")]
	[DataRow(Arabic + "\rabc", FlowDirection.LeftToRight, "right,right")]
	[DataRow("abc\r25 " + Arabic, FlowDirection.RightToLeft, "left,left")]
	[GitHubWorkItem("https://github.com/unoplatform/uno/issues/26958")]
	public async Task When_TextBox(string text, FlowDirection flowDirection, string sides)
	{
		var sut = Box(flowDirection, TextAlignment.DetectFromContent, multiline: text.Contains('\r'));
		sut.Text = text;

		try
		{
			var host = await Load(sut);
			var lines = await InkLines(host);
			AssertSides(lines, sides, $"TextBox \"{text}\", {flowDirection}");

			// The selection follows: selecting all of a line highlights where its text is drawn.
			if (!text.Contains('\r'))
			{
				await AssertSelectionOnInk(sut, host);
			}
		}
		finally
		{
			WindowHelper.WindowContent = null;
		}
	}

	// The box is focused first and read again: a focused box shows its delete button, which narrows the text's room.
	internal static async Task AssertSelectionOnInk(TextBox sut, FrameworkElement host)
	{
		sut.Focus(FocusState.Programmatic);
		var ink = (await InkLines(host))[0];
		sut.SelectAll();
		var highlight = await InkLines(host, Colors.Yellow);
		Assert.AreEqual(1, highlight.Count, "The selection should be highlighted");
		Assert.IsTrue(highlight[0].Min <= ink.Min + 3 && highlight[0].Max >= ink.Max - 3, $"The highlight ({highlight[0]}) should cover the text ({ink})");
		Assert.IsTrue(highlight[0].Max - highlight[0].Min < ink.Max - ink.Min + 30, $"The highlight ({highlight[0]}) should hug the text ({ink})");
	}

	[TestMethod]
	[DataRow(FlowDirection.LeftToRight, "left")]
	[DataRow(FlowDirection.RightToLeft, "right")]
	[GitHubWorkItem("https://github.com/unoplatform/uno/issues/26958")]
	public async Task When_TextAlignment_Set_Explicitly(FlowDirection flowDirection, string side)
	{
		// An explicit alignment is relative to the FlowDirection, whatever the content.
		var box = Box(flowDirection, TextAlignment.Left);
		box.Text = "25 " + Arabic;
		var block = new TextBlock { Width = 300, FontSize = 20, FontFamily = ArabicFont, FlowDirection = flowDirection, TextAlignment = TextAlignment.Left, Text = "25 " + Arabic, Foreground = new SolidColorBrush(Colors.Red) };

		try
		{
			AssertSides(await InkLines(await Load(box)), side, "TextBox, TextAlignment.Left");
			AssertSides(await InkLines(await Load(block)), side, "TextBlock, TextAlignment.Left");
		}
		finally
		{
			WindowHelper.WindowContent = null;
		}
	}

	[TestMethod]
	[GitHubWorkItem("https://github.com/unoplatform/uno/issues/26958")]
	public async Task When_TextBlock_Default()
	{
		// A TextBlock's default alignment is Left, not DetectFromContent, so its content doesn't move it.
		var sut = new TextBlock { Width = 300, FontSize = 20, FontFamily = ArabicFont, Text = "25 " + Arabic, Foreground = new SolidColorBrush(Colors.Red) };
		Assert.AreEqual(TextAlignment.Left, sut.TextAlignment);

		try
		{
			AssertSides(await InkLines(await Load(sut)), "left", "TextBlock by default");
		}
		finally
		{
			WindowHelper.WindowContent = null;
		}
	}

	[TestMethod]
	[DataRow("inline LineBreak", FlowDirection.LeftToRight, "right,right")]
	[DataRow("line feed in an inline", FlowDirection.LeftToRight, "right,right")]
	[DataRow("Text with U+2028", FlowDirection.LeftToRight, "right,right")]
	[DataRow("Text with a line feed", FlowDirection.RightToLeft, "right,right")]
	[GitHubWorkItem("https://github.com/unoplatform/uno/issues/26958")]
	public async Task When_TextBlock_Line_Breaks(string content, FlowDirection flowDirection, string sides)
	{
		// "!? ", a break, then Arabic: the whole text counts, LineBreak included (the rows WinUI shares; a line feed in Text,
		// left to right, is in When_TextBlock_Whole_Text).
		var sut = new TextBlock { Width = 300, FontSize = 20, FontFamily = ArabicFont, FlowDirection = flowDirection, TextAlignment = TextAlignment.DetectFromContent, Foreground = new SolidColorBrush(Colors.Red) };
		switch (content)
		{
			case "inline LineBreak":
				sut.Inlines.Add(new Run { Text = "!? " });
				sut.Inlines.Add(new LineBreak());
				sut.Inlines.Add(new Run { Text = Arabic });
				break;
			case "line feed in an inline":
				sut.Inlines.Add(new Run { Text = "!? \n" + Arabic });
				break;
			default:
				var separator = content switch
				{
					"Text with a line feed" => "\n",
					"Text with CR LF" => "\r\n",
					"Text with U+2029" => "\u2029",
					"Text with U+0085" => "\u0085",
					_ => "\u2028",
				};
				sut.Text = "!? " + separator + Arabic;
				break;
		}

		try
		{
			AssertSides(await InkLines(await Load(sut)), sides, $"TextBlock, {content}, {flowDirection}");
		}
		finally
		{
			WindowHelper.WindowContent = null;
		}
	}

	[TestMethod]
	[DataRow("Text", "\u001C", FlowDirection.LeftToRight, "left")]
	[DataRow("Text", "\u001E", FlowDirection.LeftToRight, "left")]
	[DataRow("a Run", "\u001D", FlowDirection.LeftToRight, "left")]
	[DataRow("a Run", "\u001C", FlowDirection.LeftToRight, "left")]
	[DataRow("Text", "\u001C", FlowDirection.RightToLeft, "right")]
	[PlatformCondition(ConditionMode.Include, RuntimeTestPlatforms.NativeWinUI)]
	[GitHubWorkItem("https://github.com/unoplatform/uno/issues/26958")]
	public async Task When_TextBlock_Information_Separator(string content, string separator, FlowDirection flowDirection, string sides)
	{
		// U+001C to U+001E don't break the line, but the search for a strong character stops there: "123", a separator,
		// then Arabic aligns as a text without a strong character. WinUI only for now: on Uno, a line that holds one of them
		// and mixes directions throws in layout until #26735 (When_Information_Separator_Ends_The_Search checks the rule
		// on Skia).
		var sut = new TextBlock { Width = 300, FontSize = 20, FontFamily = ArabicFont, FlowDirection = flowDirection, TextAlignment = TextAlignment.DetectFromContent, Foreground = new SolidColorBrush(Colors.Red) };
		if (content == "a Run")
		{
			sut.Inlines.Add(new Run { Text = "123" + separator + Arabic });
		}
		else
		{
			sut.Text = "123" + separator + Arabic;
		}

		try
		{
			AssertSides(await InkLines(await Load(sut)), sides, $"TextBlock, {content}, U+{(int)separator[0]:X4}, {flowDirection}");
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
	public async Task When_PasswordBox_Keeps_Its_Place(FlowDirection flowDirection, string side)
	{
		// A PasswordBox has no TextAlignment on WinUI: its dots sit at the start of its FlowDirection (measured).
		var sut = new PasswordBox { Width = 300, FontSize = 20, FlowDirection = flowDirection, Password = "abc", Foreground = new SolidColorBrush(Colors.Red), BorderThickness = new Thickness(0) };

		try
		{
			AssertSides(await InkLines(await Load(sut)), side, $"PasswordBox, {flowDirection}");
		}
		finally
		{
			WindowHelper.WindowContent = null;
		}
	}

	[TestMethod]
	[DataRow(FlowDirection.LeftToRight)]
	[DataRow(FlowDirection.RightToLeft)]
	[GitHubWorkItem("https://github.com/unoplatform/uno/issues/26958")]
	public async Task When_RichEditBox_Keeps_Its_Rule(FlowDirection flowDirection)
	{
		// WinUI's RichEditBox puts DetectFromContent text at the left whatever it holds (measured). Its own alignment rule
		// is unchanged here, and gives the same for a digit-led Arabic text.
		var sut = new RichEditBox { Width = 300, FontSize = 20, FontFamily = ArabicFont, FlowDirection = flowDirection, TextAlignment = TextAlignment.DetectFromContent, BorderThickness = new Thickness(0), IsSpellCheckEnabled = false };

		try
		{
			var host = await Load(sut);
			sut.Document.SetText(Microsoft.UI.Text.TextSetOptions.None, "25 " + Arabic);
			sut.Document.GetRange(0, 8).CharacterFormat.ForegroundColor = Colors.Red;
#if HAS_UNO
			await WaitForFonts(host);
#endif
			AssertSides(await InkLines(host), "left", $"RichEditBox, {flowDirection}");
		}
		finally
		{
			WindowHelper.WindowContent = null;
		}
	}

	// "!? ", a line feed, then Arabic.
	private const string NeutralFirstLine = "!? \n" + Arabic;

	// A date, then a line of English: a right-to-left app's label.
	private const string DateFirstLine = "09/12/2026\nMeeting moved.";

	[TestMethod]
	[DataRow("Text", NeutralFirstLine, FlowDirection.LeftToRight, "right,right")]
	[DataRow("Text", "!? \r\n" + Arabic, FlowDirection.LeftToRight, "right,right")]
	[DataRow("Text", "!? \u2029" + Arabic, FlowDirection.LeftToRight, "right,right")]
	[DataRow("Text", "!? \u0085" + Arabic, FlowDirection.LeftToRight, "right,right")]
	[DataRow("Text", "123\n" + Arabic, FlowDirection.LeftToRight, "right,right")]
	[DataRow("Text, Clip trimming", NeutralFirstLine, FlowDirection.LeftToRight, "right,right")]
	[DataRow("Text, a CharacterSpacing of its own", NeutralFirstLine, FlowDirection.LeftToRight, "right,right")]
	[DataRow("Text, a CharacterSpacing of 0 of its own", NeutralFirstLine, FlowDirection.LeftToRight, "right,right")]
	[DataRow("an app's Run, then Text", NeutralFirstLine, FlowDirection.LeftToRight, "right,right")]
	[DataRow("Text, then its Run edited", NeutralFirstLine, FlowDirection.LeftToRight, "right,right")]
	[DataRow("a Run, then the same Text", NeutralFirstLine, FlowDirection.LeftToRight, "right,right")]
	[DataRow("Text", DateFirstLine, FlowDirection.RightToLeft, "left,left")]
	[DataRow("a Run", DateFirstLine, FlowDirection.RightToLeft, "left,left")]
	[PlatformCondition(ConditionMode.Exclude, RuntimeTestPlatforms.NativeWinUI)] // microsoft/microsoft-ui-xaml#13074
	[GitHubWorkItem("https://github.com/unoplatform/uno/issues/26958")]
	public async Task When_TextBlock_Whole_Text(string content, string text, FlowDirection flowDirection, string sides)
	{
		// The first strong character of the whole text decides, however the TextBlock was filled: a label doesn't move with
		// the way it was set. WinUI reads only the first paragraph while the TextBlock is on its plain-text path, and gives
		// these rows (measured, When_TextBlock_Text_Mode_On_WinUI): "left,left" for every left-to-right row but Clip
		// trimming, a CharacterSpacing of its own and an edited Run; "right,right" for the date line in Text.
		await AssertTextBlockSides(content, text, flowDirection, sides);
	}

	[TestMethod]
	[DataRow("Text", NeutralFirstLine, FlowDirection.LeftToRight, "left,left")]
	[DataRow("Text", "!? \r\n" + Arabic, FlowDirection.LeftToRight, "left,left")]
	[DataRow("Text", "!? \u2029" + Arabic, FlowDirection.LeftToRight, "left,left")]
	[DataRow("Text", "!? \u0085" + Arabic, FlowDirection.LeftToRight, "left,left")]
	[DataRow("Text", "123\n" + Arabic, FlowDirection.LeftToRight, "left,left")]
	[DataRow("Text, Clip trimming", NeutralFirstLine, FlowDirection.LeftToRight, "right,right")]
	[DataRow("Text, a CharacterSpacing of its own", NeutralFirstLine, FlowDirection.LeftToRight, "right,right")]
	[DataRow("Text, a CharacterSpacing of 0 of its own", NeutralFirstLine, FlowDirection.LeftToRight, "left,left")]
	[DataRow("an app's Run, then Text", NeutralFirstLine, FlowDirection.LeftToRight, "left,left")]
	[DataRow("Text, then its Run edited", NeutralFirstLine, FlowDirection.LeftToRight, "right,right")]
	[DataRow("a Run, then the same Text", NeutralFirstLine, FlowDirection.LeftToRight, "left,left")]
	[DataRow("Text", DateFirstLine, FlowDirection.RightToLeft, "right,right")]
	[DataRow("a Run", DateFirstLine, FlowDirection.RightToLeft, "left,left")]
	[PlatformCondition(ConditionMode.Include, RuntimeTestPlatforms.NativeWinUI)] // microsoft/microsoft-ui-xaml#13074
	[GitHubWorkItem("https://github.com/unoplatform/uno/issues/26958")]
	public async Task When_TextBlock_Text_Mode_On_WinUI(string content, string text, FlowDirection flowDirection, string sides)
	{
		// WinUI's own split, kept as a record of it: WinUI reads only the first paragraph, which a line feed, a carriage
		// return, U+2029 or U+0085 ends, while the TextBlock is on its plain-text path (CTextBlock::ResolveTextMode). Every
		// Text set puts it there; inlines of the app's own, a CharacterSpacing of its own other than 0 and Clip trimming take
		// it off. Uno reads the whole text in every case (When_TextBlock_Whole_Text).
		await AssertTextBlockSides(content, text, flowDirection, sides);
	}

	private static async Task AssertTextBlockSides(string content, string text, FlowDirection flowDirection, string sides)
	{
		var sut = new TextBlock { Width = 300, FontSize = 20, FontFamily = ArabicFont, FlowDirection = flowDirection, TextAlignment = TextAlignment.DetectFromContent, Foreground = new SolidColorBrush(Colors.Red) };
		switch (content)
		{
			case "Text":
				sut.Text = text;
				break;
			case "a Run":
				sut.Inlines.Add(new Run { Text = text });
				break;
			case "Text, Clip trimming":
				sut.TextTrimming = TextTrimming.Clip;
				sut.Text = text;
				break;
			case "Text, a CharacterSpacing of its own":
				sut.CharacterSpacing = 100;
				sut.Text = text;
				break;
			case "Text, a CharacterSpacing of 0 of its own":
				sut.CharacterSpacing = 0;
				sut.Text = text;
				break;
			case "an app's Run, then Text":
				sut.Inlines.Add(new Run { Text = "x" });
				sut.Text = text;
				break;
			case "Text, then its Run edited":
				sut.Text = "y";
				((Run)sut.Inlines[0]).Text = text;
				break;
			default:
				sut.Inlines.Add(new Run { Text = text });
				sut.Text = text;
				break;
		}

		try
		{
			AssertSides(await InkLines(await Load(sut)), sides, $"TextBlock, {content}, \"{text}\", {flowDirection}");
		}
		finally
		{
			WindowHelper.WindowContent = null;
		}
	}
}
