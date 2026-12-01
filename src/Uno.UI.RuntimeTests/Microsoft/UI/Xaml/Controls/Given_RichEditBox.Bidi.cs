using System.Linq;
using System.Threading.Tasks;
using Microsoft.UI;
using Microsoft.UI.Text;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Uno.UI.RuntimeTests.Helpers;
using Windows.Foundation;
using Windows.UI;
using static Private.Infrastructure.TestServices;
using static Uno.UI.RuntimeTests.Helpers.TextInkHelper;

namespace Uno.UI.RuntimeTests.Tests.Windows_UI_Xaml_Controls;

// How a RichEditBox lays a paragraph out, read from the colour of the ink. As measured on WinUI: a paragraph's base
// direction is its right-to-left flag, whatever its content and the control's FlowDirection; setting the flag also moves
// the paragraph's alignment to the right; a paragraph's alignment is physical (Right is the right side in a right-to-left
// control too), and a paragraph without one is on the left; and in a right-to-left paragraph, neutrals next to
// left-to-right text go left to right.
public partial class Given_RichEditBox
{
	private const string HebrewWord1 = "\u05E9\u05DC\u05D5\u05DD";
	private const string HebrewWord2 = "\u05E2\u05D5\u05DC\u05DD";
	private static readonly Color FirstWordColor = Color.FromArgb(255, 0, 128, 0);

	private static async Task<(Grid Host, RichEditBox RichEditBox)> ShowRichEditBox(FlowDirection flowDirection)
	{
		// No spelling squiggles: they would add ink under the words.
		var richEditBox = new RichEditBox { Width = 300, FontSize = 20, FlowDirection = flowDirection, BorderThickness = new Thickness(0), Padding = new Thickness(0), IsSpellCheckEnabled = false };
		var (host, _) = await Show(richEditBox);
		return (host, richEditBox);
	}

	private static void SetRightToLeft(RichEditBox richEditBox, int start, int end)
		=> richEditBox.Document.GetRange(start, end).ParagraphFormat.RightToLeft = FormatEffect.On;

	[TestMethod]
	[GitHubWorkItem("https://github.com/unoplatform/uno/issues/25291")]
	[DataRow(FlowDirection.LeftToRight, false)]
	[DataRow(FlowDirection.LeftToRight, true)]
	[DataRow(FlowDirection.RightToLeft, false)]
	[DataRow(FlowDirection.RightToLeft, true)]
	[PlatformSensitive]
	public async Task When_RichEditBox_Latin_Keeps_Dots_At_End(FlowDirection flowDirection, bool rightToLeftParagraph)
	{
		try
		{
			var (host, sut) = await ShowRichEditBox(flowDirection);
			const string text = "Hello world......";
			sut.Document.SetText(TextSetOptions.None, text);
			sut.Document.GetRange(0, text.Length).CharacterFormat.ForegroundColor = Colors.Red;
			if (rightToLeftParagraph)
			{
				SetRightToLeft(sut, 0, text.Length);
			}

			var ink = Letters(await Capture(host), Colors.Red);

			// In a right-to-left paragraph, the dots go left to right with the letters before them.
			Assert.IsTrue(DotsOnTheRight(ink), $"The dots should be right of the letters: ink {ink.Ink}, letters {ink.Letters}.");
			if (rightToLeftParagraph)
			{
				Assert.IsTrue(ink.Ink.Max > 240, $"The text should be right-aligned: ink {ink.Ink}.");
			}
			else
			{
				Assert.IsTrue(ink.Ink.Min < 60, $"The text should be left-aligned: ink {ink.Ink}.");
			}
		}
		finally
		{
			WindowHelper.WindowContent = null;
		}
	}

	[TestMethod]
	[PlatformSensitive]
	[DataRow(FlowDirection.LeftToRight)]
	[DataRow(FlowDirection.RightToLeft)]
	public async Task When_Information_Separator_In_Text(FlowDirection flowDirection)
	{
		// U+001E is a paragraph separator to the bidi algorithm, but, as on WinUI, the text stays on one line.
		try
		{
			var (host, sut) = await ShowRichEditBox(flowDirection);
			const string text = "abc\u001Edéf";
			sut.Document.SetText(TextSetOptions.None, text);
			sut.Document.GetRange(0, text.Length).CharacterFormat.ForegroundColor = Colors.Red;

			var (top, bottom) = InkY(await Capture(host), Colors.Red);

			Assert.IsTrue(bottom >= 0 && bottom - top < 30, $"The text should be drawn on one line: rows {top}..{bottom}.");
		}
		finally
		{
			WindowHelper.WindowContent = null;
		}
	}

	[TestMethod]
	[DataRow(FlowDirection.LeftToRight, false, false)]
	[DataRow(FlowDirection.LeftToRight, false, true)]
	[DataRow(FlowDirection.LeftToRight, true, false)]
	[DataRow(FlowDirection.LeftToRight, true, true)]
	[DataRow(FlowDirection.RightToLeft, false, false)]
	[DataRow(FlowDirection.RightToLeft, false, true)]
	[DataRow(FlowDirection.RightToLeft, true, false)]
	[DataRow(FlowDirection.RightToLeft, true, true)]
	// Needs a font with Hebrew letters: Segoe UI has them, other platforms depend on their fallback fonts.
	[PlatformCondition(ConditionMode.Include, RuntimeTestPlatforms.Win32 | RuntimeTestPlatforms.WinAppSDK)]
	public async Task When_Hebrew_Paragraph_Base_Is_Its_Flag(FlowDirection flowDirection, bool rightToLeftParagraph, bool afterLatinParagraph)
	{
		try
		{
			var (host, sut) = await ShowRichEditBox(flowDirection);
			var hebrew = $"{HebrewWord1} 12 {HebrewWord2}......";
			var start = afterLatinParagraph ? "Hello\r".Length : 0;
			var text = (afterLatinParagraph ? "Hello\r" : "") + hebrew;
			sut.Document.SetText(TextSetOptions.None, text);
			sut.Document.GetRange(0, text.Length + 1).CharacterFormat.ForegroundColor = Colors.Blue;
			sut.Document.GetRange(start, start + hebrew.Length).CharacterFormat.ForegroundColor = Colors.Red;
			sut.Document.GetRange(start, start + HebrewWord1.Length).CharacterFormat.ForegroundColor = FirstWordColor;
			if (rightToLeftParagraph)
			{
				SetRightToLeft(sut, start, start + hebrew.Length);
			}

			var bitmap = await Capture(host);
			var red = Letters(bitmap, Colors.Red);
			var firstWord = DrawnX(bitmap, FirstWordColor);

			if (rightToLeftParagraph)
			{
				// A right-to-left base: the first word starts the line on the right, and the dots end it on the left.
				Assert.IsTrue(firstWord.Max > red.Ink.Max, $"The first word ({firstWord}) should be right of the rest ({red.Ink}).");
				Assert.IsFalse(DotsOnTheRight(red), $"The dots should be left of the letters: ink {red.Ink}, letters {red.Letters}.");
				Assert.IsTrue(firstWord.Max > 240, $"The paragraph should be right-aligned: first word {firstWord}.");
			}
			else
			{
				// A left-to-right base: the Hebrew words and the number read right to left, so the first word is drawn right
				// of "12" and the second word, and the dots follow on the right.
				Assert.IsTrue(firstWord.Min > red.Letters.Min, $"The first word ({firstWord}) should be right of the second word and 12 ({red.Letters}).");
				Assert.IsTrue(red.Ink.Max > firstWord.Max, $"The dots ({red.Ink}) should be right of the first word ({firstWord}).");
				Assert.IsTrue(red.Ink.Min < 60, $"The paragraph should be left-aligned: ink {red.Ink}.");
			}
		}
		finally
		{
			WindowHelper.WindowContent = null;
		}
	}

	[TestMethod]
	[DataRow(FlowDirection.LeftToRight, false)]
	[DataRow(FlowDirection.LeftToRight, true)]
	[DataRow(FlowDirection.RightToLeft, false)]
	[DataRow(FlowDirection.RightToLeft, true)]
	[PlatformCondition(ConditionMode.Include, RuntimeTestPlatforms.Win32 | RuntimeTestPlatforms.WinAppSDK)]
	public async Task When_Hebrew_First_Paragraph_Base_Is_Its_Flag(FlowDirection flowDirection, bool rightToLeftParagraph)
	{
		// The base isn't detected from the first strong character: a paragraph that starts with Hebrew is left to right
		// unless it is flagged.
		try
		{
			var (host, sut) = await ShowRichEditBox(flowDirection);
			var text = $"{HebrewWord1} world......";
			sut.Document.SetText(TextSetOptions.None, text);
			sut.Document.GetRange(0, text.Length).CharacterFormat.ForegroundColor = Colors.Red;
			sut.Document.GetRange(0, HebrewWord1.Length).CharacterFormat.ForegroundColor = FirstWordColor;
			if (rightToLeftParagraph)
			{
				SetRightToLeft(sut, 0, text.Length);
			}

			var bitmap = await Capture(host);
			var red = Letters(bitmap, Colors.Red);
			var hebrew = DrawnX(bitmap, FirstWordColor);

			Assert.IsTrue(DotsOnTheRight(red), $"The dots should follow \"world\" on its right: ink {red.Ink}, letters {red.Letters}.");
			if (rightToLeftParagraph)
			{
				Assert.IsTrue(hebrew.Min > red.Ink.Max, $"The Hebrew word ({hebrew}) should start the line on the right ({red.Ink}).");
				Assert.IsTrue(hebrew.Max > 240, $"The paragraph should be right-aligned: {hebrew}.");
			}
			else
			{
				Assert.IsTrue(hebrew.Max < red.Ink.Min, $"The Hebrew word ({hebrew}) should start the line on the left ({red.Ink}).");
				Assert.IsTrue(hebrew.Min < 60, $"The paragraph should be left-aligned: {hebrew}.");
			}
		}
		finally
		{
			WindowHelper.WindowContent = null;
		}
	}

	// Segments of a right-to-left paragraph: L is Latin (red), N neutral dots (blue), R Hebrew (green). The expected order
	// is the order of the colours from left to right, as measured on WinUI.
	[TestMethod]
	[DataRow("N:......|L:Hello", "NL")]
	[DataRow("L:Hello|N:......", "LN")]
	[DataRow("L:Hello|N:......|R:1", "RLN")]
	[DataRow("R:1|N:......|L:Hello", "NLR")]
	[DataRow("R:1|N:......", "NR")]
	[DataRow("N:......|R:1", "RN")]
	[DataRow("L:Hello |R:1|N:......", "NRL")]
	[PlatformCondition(ConditionMode.Include, RuntimeTestPlatforms.Win32 | RuntimeTestPlatforms.WinAppSDK)]
	public async Task When_Rtl_Paragraph_Resolves_Neutrals(string segments, string expectedOrder)
	{
		try
		{
			var (host, sut) = await ShowRichEditBox(FlowDirection.LeftToRight);
			var parts = segments.Split('|').Select(part => (Kind: part[0], Text: part[2..] == "1" ? HebrewWord1 : part[2..])).ToArray();
			var text = string.Concat(parts.Select(part => part.Text));
			sut.Document.SetText(TextSetOptions.None, text);
			var position = 0;
			foreach (var (kind, partText) in parts)
			{
				sut.Document.GetRange(position, position + partText.Length).CharacterFormat.ForegroundColor = NeutralTestColor(kind);
				position += partText.Length;
			}
			SetRightToLeft(sut, 0, text.Length);

			var bitmap = await Capture(host);
			var order = new string(parts
				.Select(part => (part.Kind, Ink: DrawnX(bitmap, NeutralTestColor(part.Kind))))
				.OrderBy(part => part.Ink.Min)
				.Select(part => part.Kind)
				.ToArray());

			Assert.AreEqual(expectedOrder, order, $"Left-to-right order of the segments {segments}.");
		}
		finally
		{
			WindowHelper.WindowContent = null;
		}

		static Color NeutralTestColor(char kind) => kind switch
		{
			'L' => Colors.Red,
			'N' => Colors.Blue,
			_ => FirstWordColor,
		};
	}

	[TestMethod]
	[PlatformSensitive]
	[DataRow(FlowDirection.LeftToRight, ParagraphAlignment.Left, "left")]
	[DataRow(FlowDirection.LeftToRight, ParagraphAlignment.Center, "center")]
	[DataRow(FlowDirection.LeftToRight, ParagraphAlignment.Right, "right")]
	[DataRow(FlowDirection.RightToLeft, ParagraphAlignment.Left, "left")]
	[DataRow(FlowDirection.RightToLeft, ParagraphAlignment.Center, "center")]
	[DataRow(FlowDirection.RightToLeft, ParagraphAlignment.Right, "right")]
	[DataRow(FlowDirection.RightToLeft, ParagraphAlignment.Undefined, "left")]
	public async Task When_Paragraph_Alignment_Is_Physical(FlowDirection flowDirection, ParagraphAlignment alignment, string side)
	{
		try
		{
			var (host, sut) = await ShowRichEditBox(flowDirection);
			const string text = "Hello world";
			// A second paragraph keeps the alignments mixed when the first one has its own.
			sut.Document.SetText(TextSetOptions.None, text + "\rabc");
			sut.Document.GetRange(0, text.Length).CharacterFormat.ForegroundColor = Colors.Red;
			if (alignment is not ParagraphAlignment.Undefined)
			{
				sut.Document.GetRange(0, text.Length).ParagraphFormat.Alignment = alignment;
			}

			AssertSide(DrawnX(await Capture(host), Colors.Red), side);
		}
		finally
		{
			WindowHelper.WindowContent = null;
		}
	}

	[TestMethod]
	[DataRow(FlowDirection.LeftToRight, TextAlignment.Left, "left")]
	[DataRow(FlowDirection.LeftToRight, TextAlignment.Right, "right")]
	[DataRow(FlowDirection.RightToLeft, TextAlignment.Left, "right")]
	[DataRow(FlowDirection.RightToLeft, TextAlignment.Right, "left")]
	[DataRow(FlowDirection.RightToLeft, TextAlignment.DetectFromContent, "left")]
	[PlatformCondition(ConditionMode.Include, RuntimeTestPlatforms.Win32 | RuntimeTestPlatforms.WinAppSDK)]
	public async Task When_Hebrew_Paragraph_Follows_TextAlignment(FlowDirection flowDirection, TextAlignment textAlignment, string side)
	{
		// The control's TextAlignment is relative to its FlowDirection; the paragraph's content doesn't change it.
		try
		{
			var (host, sut) = await ShowRichEditBox(flowDirection);
			sut.TextAlignment = textAlignment;
			var text = $"{HebrewWord1} 12 {HebrewWord2}";
			sut.Document.SetText(TextSetOptions.None, text);
			sut.Document.GetRange(0, text.Length).CharacterFormat.ForegroundColor = Colors.Red;

			AssertSide(DrawnX(await Capture(host), Colors.Red), side);
		}
		finally
		{
			WindowHelper.WindowContent = null;
		}
	}

	[TestMethod]
	[PlatformSensitive]
	public async Task When_Rtl_Paragraph_In_Centered_Control()
	{
		// Setting the flag doesn't move a centered paragraph, the control's TextAlignment centering included.
		try
		{
			var (host, sut) = await ShowRichEditBox(FlowDirection.LeftToRight);
			sut.TextAlignment = TextAlignment.Center;
			const string text = "Hello world";
			sut.Document.SetText(TextSetOptions.None, text);
			sut.Document.GetRange(0, text.Length).CharacterFormat.ForegroundColor = Colors.Red;
			SetRightToLeft(sut, 0, text.Length);

			AssertSide(DrawnX(await Capture(host), Colors.Red), "center");
		}
		finally
		{
			WindowHelper.WindowContent = null;
		}
	}

	private static void AssertSide(InkSpan ink, string side)
	{
		var center = (ink.Min + ink.Max) / 2;
		switch (side)
		{
			case "left":
				Assert.IsTrue(ink.Min < 30, $"The text should be on the left: {ink}.");
				break;
			case "right":
				Assert.IsTrue(ink.Max > 270, $"The text should be on the right: {ink}.");
				break;
			default:
				Assert.IsTrue(center is > 130 and < 170, $"The text should be centered: {ink}.");
				break;
		}
	}

	// What reading a paragraph's alignment back gives after setting its right-to-left flag, as on WinUI: the live setter
	// moves a non-centered alignment to the start side of the new direction; a format applied whole doesn't.
	[TestMethod]
	[DataRow(ParagraphAlignment.Left, "on", ParagraphAlignment.Right)]
	[DataRow(ParagraphAlignment.Right, "on", ParagraphAlignment.Right)]
	[DataRow(ParagraphAlignment.Center, "on", ParagraphAlignment.Center)]
	[DataRow(ParagraphAlignment.Justify, "on", ParagraphAlignment.Right)]
	[DataRow(ParagraphAlignment.Right, "on off", ParagraphAlignment.Left)]
	[DataRow(ParagraphAlignment.Center, "on off", ParagraphAlignment.Center)]
	[DataRow(ParagraphAlignment.Justify, "on off", ParagraphAlignment.Left)]
	[DataRow(ParagraphAlignment.Right, "off", ParagraphAlignment.Left)]
	[DataRow(ParagraphAlignment.Left, "toggle", ParagraphAlignment.Right)]
	[DataRow(ParagraphAlignment.Left, "on left", ParagraphAlignment.Left)]
	[DataRow(ParagraphAlignment.Left, "clone on", ParagraphAlignment.Left)]
	[DataRow(ParagraphAlignment.Left, "selection on", ParagraphAlignment.Right)]
	public async Task When_RightToLeft_Moves_Alignment(ParagraphAlignment initial, string steps, ParagraphAlignment expected)
	{
		try
		{
			var (_, sut) = await ShowRichEditBox(FlowDirection.LeftToRight);
			sut.Document.SetText(TextSetOptions.None, "Hello world");
			sut.Document.GetRange(0, 1).ParagraphFormat.Alignment = initial;
			foreach (var step in steps.Split(' '))
			{
				var range = sut.Document.GetRange(0, 1);
				switch (step)
				{
					case "on":
						range.ParagraphFormat.RightToLeft = FormatEffect.On;
						break;
					case "off":
						range.ParagraphFormat.RightToLeft = FormatEffect.Off;
						break;
					case "toggle":
						range.ParagraphFormat.RightToLeft = FormatEffect.Toggle;
						break;
					case "left":
						range.ParagraphFormat.Alignment = ParagraphAlignment.Left;
						break;
					case "clone":
						var clone = range.ParagraphFormat.GetClone();
						clone.RightToLeft = FormatEffect.On;
						range.ParagraphFormat = clone;
						break;
					case "selection":
						sut.Document.Selection.SetRange(0, 3);
						sut.Document.Selection.ParagraphFormat.RightToLeft = FormatEffect.On;
						break;
				}
				if (step is "clone" or "selection")
				{
					break;
				}
			}

			Assert.AreEqual(expected, sut.Document.GetRange(0, 0).ParagraphFormat.Alignment);
		}
		finally
		{
			WindowHelper.WindowContent = null;
		}
	}

	[TestMethod]
	[DataRow("", ParagraphAlignment.Right)]
	[DataRow(@"\ql", ParagraphAlignment.Left)]
	[DataRow(@"\qr", ParagraphAlignment.Right)]
	[DataRow(@"\qc", ParagraphAlignment.Center)]
	public async Task When_Rtf_Rtlpar_Without_Alignment_Is_Right_Aligned(string alignment, ParagraphAlignment expected)
	{
		try
		{
			var (_, sut) = await ShowRichEditBox(FlowDirection.LeftToRight);
			sut.Document.SetText(TextSetOptions.FormatRtf, @"{\rtf1\ansi{\fonttbl{\f0 Segoe UI;}}\f0\rtlpar" + alignment + @" Hello world\par}");

			var format = sut.Document.GetRange(0, 0).ParagraphFormat;
			Assert.AreEqual(FormatEffect.On, format.RightToLeft);
			Assert.AreEqual(expected, format.Alignment);
		}
		finally
		{
			WindowHelper.WindowContent = null;
		}
	}

	// The caret, the selection and hit-testing come from the same layout as the ink. Client coordinates are those of a
	// left-to-right control: WinUI keeps them physical in a right-to-left one too.
	[TestMethod]
	[DataRow(false)]
	[DataRow(true)]
	[PlatformCondition(ConditionMode.Include, RuntimeTestPlatforms.Win32 | RuntimeTestPlatforms.WinAppSDK)]
	public async Task When_Rtl_Paragraph_Geometry_Follows_Ink(bool hebrew)
	{
		try
		{
			var (host, sut) = await ShowRichEditBox(FlowDirection.LeftToRight);
			var word = hebrew ? HebrewWord1 : "Hello";
			var text = word + " world......";
			sut.Document.SetText(TextSetOptions.None, text);
			sut.Document.GetRange(0, text.Length).CharacterFormat.ForegroundColor = Colors.Blue;
			sut.Document.GetRange(0, word.Length).CharacterFormat.ForegroundColor = Colors.Red;
			SetRightToLeft(sut, 0, text.Length);

			var bitmap = await Capture(host);
			var wordInk = DrawnX(bitmap, Colors.Red);
			var (top, bottom) = DrawnY(bitmap, Colors.Red);

			sut.Document.GetRange(0, word.Length).GetRect(PointOptions.ClientCoordinates, out var wordRect, out _);
			Assert.IsTrue(
				wordRect.Left <= wordInk.Min + 2 && wordRect.Right >= wordInk.Max - 2 && wordRect.Width < (wordInk.Max - wordInk.Min) + 12,
				$"The selection rectangle of the first word ({wordRect}) should cover its ink ({wordInk}).");
			var restInk = DrawnX(bitmap, Colors.Blue);
			sut.Document.GetRange(word.Length, text.Length).GetRect(PointOptions.ClientCoordinates, out var restRect, out _);
			Assert.IsTrue(
				restRect.Left <= restInk.Min + 2 && restRect.Right >= restInk.Max - 2 && restRect.Width < (restInk.Max - restInk.Min) + 16,
				$"The selection rectangle of the rest ({restRect}) should cover its ink ({restInk}).");

			// The caret before the first character is at the word's start edge: its left for Latin, its right for Hebrew.
			sut.Document.GetRange(0, 0).GetRect(PointOptions.ClientCoordinates, out var caret, out _);
			var startEdge = hebrew ? wordInk.Max : wordInk.Min;
			Assert.AreEqual(startEdge, caret.X, 4, $"The caret before the first character ({caret}) should be at the word's start edge ({wordInk}).");

			// A point on the word's ink hits a character of the word.
			var y = (top + bottom) / 2.0;
			foreach (var x in new[] { wordInk.Min + 2, wordInk.Max - 2 })
			{
				var hit = sut.Document.GetRangeFromPoint(new Point(x, y), PointOptions.ClientCoordinates).StartPosition;
				Assert.IsTrue(hit >= 0 && hit <= word.Length, $"A point at x={x} on the first word ({wordInk}) should hit it, hit {hit}.");
			}
		}
		finally
		{
			WindowHelper.WindowContent = null;
		}
	}

	[TestMethod]
	[DataRow(false)]
	[DataRow(true)]
	public async Task When_Empty_Rtl_Paragraph_Caret_Is_On_The_Right(bool middleParagraph)
	{
		try
		{
			var (_, sut) = await ShowRichEditBox(FlowDirection.LeftToRight);
			sut.Document.SetText(TextSetOptions.None, middleParagraph ? "Hello\r\rworld" : "");
			var position = middleParagraph ? "Hello\r".Length : 0;
			SetRightToLeft(sut, position, position);
			await WindowHelper.WaitForIdle();

			sut.Document.GetRange(position, position).GetRect(PointOptions.ClientCoordinates, out var caret, out _);

			Assert.IsTrue(caret.X > 280, $"The caret in the empty right-to-left paragraph should be on the right: {caret}.");
		}
		finally
		{
			WindowHelper.WindowContent = null;
		}
	}

	// Where a click beside a line lands, as measured on WinUI: on the side a paragraph ends, its last line ends with the
	// paragraph mark; elsewhere next to the nearest character, on its side facing the click.
	[TestMethod]
	[DataRow("latin", true, ParagraphAlignment.Undefined, 5.0, 12.0, 17)]
	[DataRow("latin", true, ParagraphAlignment.Left, 250.0, 12.0, 17)]
	[DataRow("latin", true, ParagraphAlignment.Center, 20.0, 12.0, 17)]
	[DataRow("latin", true, ParagraphAlignment.Center, 290.0, 12.0, 17)]
	[DataRow("latin", false, ParagraphAlignment.Right, 20.0, 12.0, 0)]
	[DataRow("wrapped", true, ParagraphAlignment.Undefined, 5.0, 12.0, 0)]
	[DataRow("wrapped", true, ParagraphAlignment.Undefined, 10.0, 12.0, 0)]
	[DataRow("wrapped", true, ParagraphAlignment.Undefined, 20.0, 40.0, 57)]
	public Task When_Clicking_Beside_A_Line(string content, bool rightToLeftParagraph, ParagraphAlignment alignment, double x, double y, int expected)
		=> AssertClickBesideLine(content, rightToLeftParagraph, alignment, x, y, expected);

	[TestMethod]
	[DataRow(true, ParagraphAlignment.Undefined, 5.0, 12.0, 18)]
	[DataRow(true, ParagraphAlignment.Left, 250.0, 12.0, 0)]
	[DataRow(false, ParagraphAlignment.Right, 20.0, 12.0, 12)]
	[DataRow(false, ParagraphAlignment.Undefined, 250.0, 12.0, 18)]
	// Needs a font with Hebrew letters, as When_Hebrew_Paragraph_Base_Is_Its_Flag does.
	[PlatformCondition(ConditionMode.Include, RuntimeTestPlatforms.SkiaWin32 | RuntimeTestPlatforms.NativeWinUI)]
	public Task When_Clicking_Beside_A_Hebrew_Line(bool rightToLeftParagraph, ParagraphAlignment alignment, double x, double y, int expected)
		=> AssertClickBesideLine("hebrew", rightToLeftParagraph, alignment, x, y, expected);

	private static async Task AssertClickBesideLine(string content, bool rightToLeftParagraph, ParagraphAlignment alignment, double x, double y, int expected)
	{
		try
		{
			var (_, sut) = await ShowRichEditBox(FlowDirection.LeftToRight);
			var text = content switch
			{
				"latin" => "Hello world......",
				"hebrew" => $"{HebrewWord1} 12 {HebrewWord2}......",
				_ => "Hello world one two three four five six seven eight......",
			};
			sut.Document.SetText(TextSetOptions.None, text);
			if (rightToLeftParagraph)
			{
				SetRightToLeft(sut, 0, text.Length);
			}
			if (alignment is not ParagraphAlignment.Undefined)
			{
				sut.Document.GetRange(0, text.Length).ParagraphFormat.Alignment = alignment;
			}
			await WindowHelper.WaitForIdle();

			var hit = sut.Document.GetRangeFromPoint(new Point(x, y), PointOptions.ClientCoordinates).StartPosition;

			Assert.AreEqual(expected, hit, $"A click at ({x}, {y}) in {content}.");
		}
		finally
		{
			WindowHelper.WindowContent = null;
		}
	}

	[TestMethod]
	[PlatformCondition(ConditionMode.Include, RuntimeTestPlatforms.SkiaWin32 | RuntimeTestPlatforms.NativeWinUI)]
	public async Task When_Other_Rtl_Paragraph_Holds_An_Isolate()
	{
		// A bidi isolate in one flagged paragraph leaves the other flagged paragraphs as RichEdit resolves them.
		try
		{
			var (host, sut) = await ShowRichEditBox(FlowDirection.LeftToRight);
			const string latin = "Hello world......";
			var text = latin + "\r" + HebrewWord1 + " " + (char)0x2067 + "abc" + (char)0x2069;
			sut.Document.SetText(TextSetOptions.None, text);
			sut.Document.GetRange(0, latin.Length).CharacterFormat.ForegroundColor = Colors.Red;
			var hebrewStart = latin.Length + 1;
			sut.Document.GetRange(hebrewStart, hebrewStart + HebrewWord1.Length).CharacterFormat.ForegroundColor = FirstWordColor;
			sut.Document.GetRange(hebrewStart + HebrewWord1.Length + 2, text.Length - 1).CharacterFormat.ForegroundColor = Colors.Blue;
			SetRightToLeft(sut, 0, text.Length);

			var bitmap = await Capture(host);
			var ink = Letters(bitmap, Colors.Red);

			Assert.IsTrue(DotsOnTheRight(ink), $"The dots should stay right of the letters: ink {ink.Ink}, letters {ink.Letters}.");

			// The isolate's own paragraph is right to left: its Hebrew word starts the line on the right, the isolated Latin
			// to its left.
			var hebrewInk = DrawnX(bitmap, FirstWordColor);
			var isolated = DrawnX(bitmap, Colors.Blue);
			Assert.IsTrue(hebrewInk.Max > 240 && isolated.Max < hebrewInk.Min, $"The Hebrew word ({hebrewInk}) should be on the right, the isolate ({isolated}) left of it.");
		}
		finally
		{
			WindowHelper.WindowContent = null;
		}
	}

	// The caret at the start of a left-to-right paragraph that begins with a Hebrew word is on the line's left end, not on
	// the word's leading edge at its right (measured on WinUI).
	[TestMethod]
	[DataRow(ParagraphAlignment.Left)]
	[DataRow(ParagraphAlignment.Right)]
	[PlatformCondition(ConditionMode.Include, RuntimeTestPlatforms.SkiaWin32 | RuntimeTestPlatforms.NativeWinUI)]
	public async Task When_Ltr_Paragraph_Starts_With_Hebrew_Caret_At_Line_Start(ParagraphAlignment alignment)
	{
		try
		{
			var (host, sut) = await ShowRichEditBox(FlowDirection.LeftToRight);
			var text = $"{HebrewWord1} 12 {HebrewWord2}";
			sut.Document.SetText(TextSetOptions.None, text);
			sut.Document.GetRange(0, text.Length).ParagraphFormat.Alignment = alignment;
			sut.Document.GetRange(0, text.Length).CharacterFormat.ForegroundColor = Colors.Red;

			var ink = DrawnX(await Capture(host), Colors.Red);
			sut.Document.GetRange(0, 0).GetRect(PointOptions.ClientCoordinates, out var caret, out _);

			Assert.AreEqual(ink.Min, caret.X, 4, $"The caret ({caret}) should be at the line's left end ({ink}).");
		}
		finally
		{
			WindowHelper.WindowContent = null;
		}
	}

	// In a flagged paragraph that wraps, a line that ends in Latin text keeps its trailing space beside that text, as
	// RichEdit does: the caret before the space is right of the line's last word, not at its left end (measured on WinUI).
	[TestMethod]
	public async Task When_Flagged_Wrapped_Line_Keeps_Its_Trailing_Space_Beside_Latin_Text()
	{
		try
		{
			var (_, sut) = await ShowRichEditBox(FlowDirection.LeftToRight);
			const string text = "Hello world one two three four five six seven eight......";
			sut.Document.SetText(TextSetOptions.None, text);
			SetRightToLeft(sut, 0, text.Length);
			await WindowHelper.WaitForIdle();

			// The first position drawn on the second line.
			var secondLine = 1;
			Rect caret;
			do
			{
				sut.Document.GetRange(secondLine, secondLine).GetRect(PointOptions.ClientCoordinates, out caret, out _);
			}
			while (caret.Y < 10 && ++secondLine < text.Length);
			Assert.IsTrue(secondLine < text.Length && text[secondLine - 1] == ' ', $"The paragraph should wrap after a space, at {secondLine}.");

			sut.Document.GetRange(secondLine - 1, secondLine - 1).GetRect(PointOptions.ClientCoordinates, out var beforeSpace, out _);

			Assert.IsTrue(beforeSpace.X > 250, $"The caret before the first line's trailing space should be right of its last word: {beforeSpace}.");
		}
		finally
		{
			WindowHelper.WindowContent = null;
		}
	}

	// Undo restores a paragraph's flag and alignment, as a word processor's undo does. WinUI's Document.Undo leaves the
	// flag on (measured), so this is Uno's own behavior.
	[TestMethod]
	[PlatformCondition(ConditionMode.Exclude, RuntimeTestPlatforms.NativeWinUI)]
	public async Task When_Undo_After_RightToLeft_Restores_Alignment()
	{
		try
		{
			var (_, sut) = await ShowRichEditBox(FlowDirection.LeftToRight);
			sut.Document.SetText(TextSetOptions.None, "Hello");
			sut.Document.GetRange(0, 0).ParagraphFormat.RightToLeft = FormatEffect.On;
			Assert.AreEqual(ParagraphAlignment.Right, sut.Document.GetRange(0, 0).ParagraphFormat.Alignment);

			sut.Document.Undo();

			var format = sut.Document.GetRange(0, 0).ParagraphFormat;
			Assert.AreEqual(FormatEffect.Off, format.RightToLeft);
			Assert.AreEqual(ParagraphAlignment.Left, format.Alignment);
		}
		finally
		{
			WindowHelper.WindowContent = null;
		}
	}
}
