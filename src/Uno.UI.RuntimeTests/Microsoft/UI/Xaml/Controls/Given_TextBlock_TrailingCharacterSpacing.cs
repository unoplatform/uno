#nullable enable

using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using Microsoft.UI;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Documents;
using Microsoft.UI.Xaml.Media;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Uno.UI.RuntimeTests.Helpers;
using static Private.Infrastructure.TestServices;

namespace Uno.UI.RuntimeTests.Tests.Windows_UI_Xaml_Controls;

// CharacterSpacing at the end of a line, as native WinUI lays out a TextBlock and a RichTextBlock: the gap goes between
// characters, so the last character before a hard line break or the end of the text keeps its own advance, while a
// soft-wrapped line keeps the gap after its last character. A right-to-left character has its gap on its left. The
// editors space every character, the last one included (Given_Control_CharacterSpacing).
[TestClass]
[RunsOnUIThread]
public class Given_TextBlock_TrailingCharacterSpacing
{
	private const double FontSize = 20;
	// Both widths are layout-rounded, and native WinUI places text on its own pixel grid.
	private const double Tolerance = 1;
	private const string Hebrew = "אב";
	private const string Arabic = "\u0645\u0631\u062D\u0628\u0627";
	private const string Devanagari = "\u0928\u092E\u0938\u094D\u0924\u0947";

	private static double Gap(int characterSpacing) => characterSpacing / 1000.0 * FontSize;

	private static async Task<T> Load<T>(T element)
		where T : FrameworkElement
	{
		element.HorizontalAlignment = HorizontalAlignment.Left;
		WindowHelper.WindowContent = new StackPanel { HorizontalAlignment = HorizontalAlignment.Left, Children = { element } };
		await WindowHelper.WaitForLoaded(element);
		await WindowHelper.WaitForIdle();
#if !HAS_UNO
		// WinAppSDK's WaitForIdle can return before the layout pass.
		await UITestHelper.WaitForRender();
#endif
		element.UpdateLayout();
		return element;
	}

	private static async Task<double> Width(Func<int, FrameworkElement> make, int characterSpacing)
		=> (await Load(make(characterSpacing))).ActualWidth;

	private static TextBlock Block(string text, int characterSpacing)
		=> new() { Text = text, FontSize = FontSize, CharacterSpacing = characterSpacing };

	private static RichTextBlock RichBlock(int characterSpacing, params Block[] blocks)
	{
		var block = new RichTextBlock { FontSize = FontSize, CharacterSpacing = characterSpacing };
		foreach (var paragraph in blocks)
		{
			block.Blocks.Add(paragraph);
		}
		return block;
	}

	[TestMethod]
	[DataRow("a", 0, 1000)]
	[DataRow("ab", 1, 1000)]
	[DataRow("abcde", 4, 1000)]
	[DataRow("ab ", 2, 1000)]
	[DataRow("ab  ", 2, 1000)]
	[DataRow(" a", 1, 1000)]
	[DataRow("a b", 2, 1000)]
	[DataRow("a", 0, -100)]
	[DataRow("abcde", 4, -100)]
	[DataRow("a b", 2, -100)]
	[DataRow("a\U0001F600", 1, 1000)]
	public async Task When_Spaced_Then_The_Last_Character_Gets_No_Gap(string text, int gaps, int characterSpacing)
	{
		// A trailing space is spaced like any character but left out of the width, with its gap.
		var plain = await Width(s => Block(text, s), 0);
		var spaced = await Width(s => Block(text, s), characterSpacing);

		Assert.AreEqual(plain + gaps * Gap(characterSpacing), spaced, Tolerance);
	}

	[TestMethod]
	[DataRow("abc\nd", 1000)]
	[DataRow("abc\r\nd", 1000)]
	[DataRow("abc\rd", 1000)]
	[DataRow("abc\u2028d", 1000)]
	[DataRow("abc\u2029d", 1000)]
	[DataRow("abc\vd", 1000)]
	[DataRow("abc\fd", 1000)]
	[DataRow("abc\u0085d", 1000)]
	[DataRow("d\nabc", 1000)]
	[DataRow("abc\n", 1000)]
	[DataRow("LineBreak", 1000)]
	[DataRow("abc\nd", -100)]
	[DataRow("LineBreak", -100)]
	public async Task When_A_Hard_Line_Ends_Then_Its_Last_Character_Gets_No_Gap(string text, int characterSpacing)
	{
		FrameworkElement Make(int s) => text == "LineBreak"
			? new TextBlock { FontSize = FontSize, CharacterSpacing = s, Inlines = { new Run { Text = "abc" }, new LineBreak(), new Run { Text = "d" } } }
			: Block(text, s);

		// "abc" is the widest line: a gap after a and after b.
		Assert.AreEqual(await Width(Make, 0) + 2 * Gap(characterSpacing), await Width(Make, characterSpacing), Tolerance);
	}

	[TestMethod]
	[DataRow("1000|0", 2.0)]
	[DataRow("0|1000", 1.0)]
	[DataRow("1000|500", 2.5)]
	[DataRow("1000|empty", 1.0)]
	[DataRow("Hyperlink 1000", 1.0)]
	[DataRow("Hyperlink 1000|0", 2.0)]
	public async Task When_Runs_Have_Their_Own_Spacing_Then_Each_Character_Gets_Its_Runs(string form, double gaps)
	{
		// Each character gets the spacing of its own run, after it, and the last one none.
		FrameworkElement Make(bool spaced)
		{
			Run R(string text, int characterSpacing) => new() { Text = text, CharacterSpacing = spaced ? characterSpacing : 0 };
			var block = new TextBlock { FontSize = FontSize };
			switch (form)
			{
				case "1000|0":
					block.Inlines.Add(R("ab", 1000));
					block.Inlines.Add(R("cd", 0));
					break;
				case "0|1000":
					block.Inlines.Add(R("ab", 0));
					block.Inlines.Add(R("cd", 1000));
					break;
				case "1000|500":
					block.Inlines.Add(R("ab", 1000));
					block.Inlines.Add(R("cd", 500));
					break;
				case "1000|empty":
					block.Inlines.Add(R("ab", 1000));
					block.Inlines.Add(R("", 0));
					break;
				case "Hyperlink 1000":
					block.Inlines.Add(new Hyperlink { CharacterSpacing = spaced ? 1000 : 0, Inlines = { new Run { Text = "ab" } } });
					break;
				case "Hyperlink 1000|0":
					block.Inlines.Add(new Hyperlink { CharacterSpacing = spaced ? 1000 : 0, Inlines = { new Run { Text = "ab" } } });
					block.Inlines.Add(R("cd", 0));
					break;
			}
			return block;
		}

		var plain = (await Load(Make(false))).ActualWidth;
		var spaced = (await Load(Make(true))).ActualWidth;

		Assert.AreEqual(plain + gaps * Gap(1000), spaced, Tolerance);
	}

	[TestMethod]
	[DataRow("ab cd", 1000)]
	[DataRow("paragraphs", 1000)]
	[DataRow("LineBreak", 1000)]
	[DataRow("ab cd", -100)]
	public async Task When_A_RichTextBlock_Paragraph_Ends_Then_Its_Last_Character_Gets_No_Gap(string form, int characterSpacing)
	{
		FrameworkElement Make(int s) => form switch
		{
			"ab cd" => RichBlock(s, new Paragraph { Inlines = { new Run { Text = "ab cd" } } }),
			"paragraphs" => RichBlock(s, new Paragraph { Inlines = { new Run { Text = "abc" } } }, new Paragraph { Inlines = { new Run { Text = "d" } } }),
			_ => RichBlock(s, new Paragraph { Inlines = { new Run { Text = "abc" }, new LineBreak(), new Run { Text = "d" } } }),
		};

		var gaps = form == "ab cd" ? 4 : 2;
		Assert.AreEqual(await Width(Make, 0) + gaps * Gap(characterSpacing), await Width(Make, characterSpacing), Tolerance);
	}

	[TestMethod]
	[PlatformSensitive]
	[DataRow("TextBlock")]
	[DataRow("RichTextBlock")]
	[DataRow("CharacterEllipsis")]
	public async Task When_A_Line_Fits_Without_Its_Last_Gap_Then_It_Does_Not_Wrap(string control)
	{
		FrameworkElement Make(int characterSpacing) => control switch
		{
			"TextBlock" => new TextBlock { Text = "ab cd", FontSize = FontSize, CharacterSpacing = characterSpacing, TextWrapping = TextWrapping.Wrap },
			"CharacterEllipsis" => new TextBlock { Text = "ab cd", FontSize = FontSize, CharacterSpacing = characterSpacing, TextTrimming = TextTrimming.CharacterEllipsis },
			_ => RichBlock(characterSpacing, new Paragraph { Inlines = { new Run { Text = "ab cd" } } }),
		};

		var plain = await Load(Make(0));
		var (plainWidth, lineHeight) = (plain.ActualWidth, plain.ActualHeight);

		// Room for the four gaps between the characters, not for a fifth after d.
		var spaced = Make(1000);
		spaced.Width = Math.Ceiling(plainWidth + 4 * Gap(1000)) + 1;
		if (spaced is RichTextBlock rich)
		{
			rich.TextWrapping = TextWrapping.Wrap;
		}
		await Load(spaced);

		Assert.AreEqual(lineHeight, spaced.ActualHeight, Tolerance, "one line");
		if (spaced is TextBlock { TextTrimming: TextTrimming.CharacterEllipsis } trimmed)
		{
			Assert.IsFalse(trimmed.IsTextTrimmed, "trimmed");

			// Drawn whole, as without a width: d, not an ellipsis.
			var (whole, _) = await Ink(Make(1000));
			var fitted = Make(1000);
			fitted.Width = spaced.Width;
			var (drawn, _) = await Ink(fitted);
			Assert.AreEqual(whole.Max, drawn.Max, 1.5, $"ink without a width {whole}, at the fitting width {drawn}");
		}
	}

	[TestMethod]
	[PlatformSensitive]
	[DataRow("TextBlock")]
	[DataRow("RichTextBlock")]
	public async Task When_A_Word_Wraps_Inside_Then_The_First_Line_Keeps_Its_Last_Gap(string control)
	{
		// "oooooo" breaks after its fourth o. Right-aligned, the first line ends with that o's gap and the last line with
		// its last o, so the first line's ink ends one gap before the last line's.
		var letter = await Width(s => Block("o", s), 0);
		var width = Math.Ceiling(4 * (letter + Gap(1000)) + letter / 2);
		FrameworkElement Make(string text = "oooooo") => control == "TextBlock"
			? new TextBlock { Text = text, FontSize = FontSize, CharacterSpacing = 1000, TextWrapping = TextWrapping.Wrap, TextAlignment = TextAlignment.Right, Width = width, Foreground = new SolidColorBrush(Colors.Black) }
			: new RichTextBlock { FontSize = FontSize, CharacterSpacing = 1000, TextAlignment = TextAlignment.Right, Width = width, Foreground = new SolidColorBrush(Colors.Black), Blocks = { new Paragraph { Inlines = { new Run { Text = text } } } } };

		var lineHeight = (await Load(Make("o"))).ActualHeight;
		Assert.AreEqual(2 * lineHeight, (await Load(Make())).ActualHeight, Tolerance, "two lines");
		var (bitmap, scale, firstLineBottom) = await Capture(Make(), lines: 2);
		var firstLine = TextInkHelper.DrawnX(bitmap, Colors.Black, 0, firstLineBottom);
		var lastLine = TextInkHelper.DrawnX(bitmap, Colors.Black, firstLineBottom + 1, (int)(2 * lineHeight * scale) - 1);

		Assert.AreEqual(lastLine.Max - Gap(1000) * scale, firstLine.Max, 1.5, $"first line {firstLine}, last line {lastLine}, scale {scale}");
	}

	// Where the spaced line's ink sits against the unspaced one's: the side the line is aligned to stays put, the
	// other moves by the gaps between the characters. Each gap is on the side its character advances to, so the line
	// starts and ends with a glyph.
	[TestMethod]
	[PlatformSensitive]
	[DataRow("ab", TextAlignment.Right, FlowDirection.LeftToRight, 1)]
	[DataRow("ab", TextAlignment.Center, FlowDirection.LeftToRight, 1)]
	[DataRow("ab", TextAlignment.Left, FlowDirection.RightToLeft, 1)]
	[DataRow("ab", TextAlignment.Right, FlowDirection.RightToLeft, 1)]
	[DataRow(Hebrew, TextAlignment.Left, FlowDirection.LeftToRight, 1)]
	[DataRow(Hebrew, TextAlignment.Right, FlowDirection.LeftToRight, 1)]
	[DataRow(Hebrew, TextAlignment.Left, FlowDirection.RightToLeft, 1)]
	[DataRow(Hebrew, TextAlignment.Center, FlowDirection.RightToLeft, 1)]
	[DataRow("ab " + Hebrew, TextAlignment.Left, FlowDirection.LeftToRight, 4)]
	[DataRow("ab " + Hebrew, TextAlignment.Right, FlowDirection.LeftToRight, 4)]
	[DataRow("ab " + Hebrew, TextAlignment.Left, FlowDirection.RightToLeft, 4)]
	[DataRow(Hebrew + " cd", TextAlignment.Left, FlowDirection.LeftToRight, 4)]
	[DataRow(Hebrew + " cd", TextAlignment.Right, FlowDirection.LeftToRight, 4)]
	public async Task When_Aligned_Then_The_Ink_Ends_Where_The_Unspaced_Ink_Does(string text, TextAlignment alignment, FlowDirection flowDirection, int gaps)
	{
		var (plain, scale) = await Ink(Aligned(0));
		var (spaced, _) = await Ink(Aligned(1000));
		var moved = gaps * Gap(1000) * scale;

		var physicalAlignment = (alignment, flowDirection) switch
		{
			(TextAlignment.Center, _) => TextAlignment.Center,
			(TextAlignment.Right, FlowDirection.LeftToRight) or (TextAlignment.Left, FlowDirection.RightToLeft) => TextAlignment.Right,
			_ => TextAlignment.Left,
		};
		var message = $"unspaced {plain}, spaced {spaced}, scale {scale}";
		Assert.AreEqual(plain.Max - plain.Min + moved, spaced.Max - spaced.Min, 1.5, "ink width; " + message);
		switch (physicalAlignment)
		{
			case TextAlignment.Left:
				Assert.AreEqual(plain.Min, spaced.Min, 1.5, "left edge; " + message);
				break;
			case TextAlignment.Right:
				Assert.AreEqual(plain.Max, spaced.Max, 1.5, "right edge; " + message);
				break;
			default:
				Assert.AreEqual(plain.Min + plain.Max, spaced.Min + spaced.Max, 3, "center; " + message);
				break;
		}

		TextBlock Aligned(int characterSpacing) => new()
		{
			Text = text,
			FontSize = FontSize,
			CharacterSpacing = characterSpacing,
			TextAlignment = alignment,
			FlowDirection = flowDirection,
			Width = 200,
		};
	}

	[TestMethod]
	[PlatformSensitive]
	[DataRow(FlowDirection.RightToLeft, TextAlignment.Left)]
	[DataRow(FlowDirection.LeftToRight, TextAlignment.Right)]
	public async Task When_A_RichTextBlock_Is_Aligned_Then_The_Ink_Ends_Where_The_Unspaced_Ink_Does(FlowDirection flowDirection, TextAlignment alignment)
	{
		RichTextBlock Make(int characterSpacing)
		{
			var block = RichBlock(characterSpacing, new Paragraph { Inlines = { new Run { Text = Hebrew } } });
			block.FlowDirection = flowDirection;
			block.TextAlignment = alignment;
			block.Width = 200;
			return block;
		}

		var (plain, scale) = await Ink(Make(0));
		var (spaced, _) = await Ink(Make(1000));

		var message = $"unspaced {plain}, spaced {spaced}, scale {scale}";
		Assert.AreEqual(plain.Max, spaced.Max, 1.5, "right edge; " + message);
		Assert.AreEqual(plain.Min - Gap(1000) * scale, spaced.Min, 1.5, "left edge; " + message);
	}

	[TestMethod]
	[PlatformSensitive]
	public async Task When_A_Right_To_Left_Word_Wraps_Then_Its_Last_Gap_Stays_On_Its_Left()
	{
		// The first line, "אבג ", is soft-wrapped: its last character, drawn leftmost, keeps its gap on its left.
		var (word, scale) = await Ink(Block("אבג", 0));
		var plainWidth = await Width(s => Block("אבג", s), 0);

		var block = Block("אבג ד", 1000);
		block.TextWrapping = TextWrapping.Wrap;
		block.Width = Math.Ceiling(plainWidth + 3 * Gap(1000)) + 2;
		var (firstLine, _) = await Ink(block, lines: 2);

		Assert.AreEqual(word.Min + Gap(1000) * scale, firstLine.Min, 1.5, $"unspaced word {word}, first line {firstLine}, scale {scale}");
	}

	// WinUI moves the gap after the last character of a run against the paragraph's direction to the leading side of the
	// next run (TextSegment::BalanceBidiCharacterSpacing), so it stays between the two runs instead of ending up inside
	// the reversed run's far side. Each run has its own colour; the reversed one is blue.
	[TestMethod]
	[PlatformSensitive]
	[DataRow(FlowDirection.LeftToRight, 500)]
	[DataRow(FlowDirection.RightToLeft, 500)]
	[DataRow(FlowDirection.LeftToRight, -100)]
	[DataRow(FlowDirection.RightToLeft, -100)]
	public async Task When_A_Reversed_Run_Ends_Then_Its_Last_Gap_Goes_To_The_Next_Run(FlowDirection flowDirection, int characterSpacing)
	{
		var leftToRight = flowDirection == FlowDirection.LeftToRight;
		var (before, reversed, after) = leftToRight ? ("ab ", Hebrew, " cd") : (Hebrew + " ", "cd", " גד");
		TextBlock Make(int characterSpacing) => new()
		{
			FontSize = FontSize,
			CharacterSpacing = characterSpacing,
			FlowDirection = flowDirection,
			Width = 300,
			Inlines =
			{
				new Run { Text = before, Foreground = new SolidColorBrush(Colors.Red) },
				new Run { Text = reversed, Foreground = new SolidColorBrush(Colors.Blue) },
				new Run { Text = after, Foreground = new SolidColorBrush(Colors.Green) },
			},
		};

		var (plainBitmap, scale, plainBottom) = await Capture(Make(0));
		var (spacedBitmap, _, spacedBottom) = await Capture(Make(characterSpacing));
		var gap = Gap(characterSpacing) * scale;
		var (plainReversed, spacedReversed) = (TextInkHelper.DrawnX(plainBitmap, Colors.Blue, 0, plainBottom), TextInkHelper.DrawnX(spacedBitmap, Colors.Blue, 0, spacedBottom));
		var (plainAfter, spacedAfter) = (TextInkHelper.DrawnX(plainBitmap, Colors.Green, 0, plainBottom), TextInkHelper.DrawnX(spacedBitmap, Colors.Green, 0, spacedBottom));
		var message = $"reversed run {plainReversed} -> {spacedReversed}, next run {plainAfter} -> {spacedAfter}, scale {scale}";

		// Inside the reversed run, one gap between its two letters.
		Assert.AreEqual(plainReversed.Max - plainReversed.Min + gap, spacedReversed.Max - spacedReversed.Min, 1.5, "the reversed run's width; " + message);
		// a, b and the space before it.
		Assert.AreEqual(leftToRight ? plainReversed.Min + 3 * gap : plainReversed.Max - 3 * gap, leftToRight ? spacedReversed.Min : spacedReversed.Max, 1.5, "the reversed run's leading edge; " + message);
		// Then its own gap and the moved one before c, and the space's. A negative gap isn't moved but dropped.
		var gapsBeforeNextRun = characterSpacing > 0 ? 6 : 5;
		Assert.AreEqual(leftToRight ? plainAfter.Min + gapsBeforeNextRun * gap : plainAfter.Max - gapsBeforeNextRun * gap, leftToRight ? spacedAfter.Min : spacedAfter.Max, 1.5, "the next run's leading edge; " + message);
	}

	// At -300 a space's own gap already uses up its advance: a moved negative gap would give it a negative width, and the
	// positions after it would run backwards.
	[TestMethod]
	public async Task When_A_Reversed_Run_Ends_At_A_Large_Negative_Spacing_Then_The_Positions_Still_Advance()
	{
		var rich = RichBlock(-300, new Paragraph { Inlines = { new Run { Text = "ab " }, new Run { Text = Hebrew }, new Run { Text = " cd" } } });
		rich.Width = 300;
		await Load(rich);

		var lefts = new List<double>();
		for (var position = rich.ContentStart; position is not null && position.Offset < rich.ContentEnd!.Offset; position = position.GetPositionAtOffset(1, LogicalDirection.Forward))
		{
			if (position.Parent is Run run && position.Offset < run.ContentEnd!.Offset)
			{
				lefts.Add(position.GetCharacterRect(LogicalDirection.Forward).X);
			}
		}

		// "ab ", two Hebrew letters, then " cd": the space, c and d go left to right.
		Assert.AreEqual(8, lefts.Count, "characters");
		var message = string.Join(", ", lefts);
		Assert.IsTrue(lefts[6] >= lefts[5] - 0.5, "c is left of the space before it: " + message);
		Assert.IsTrue(lefts[7] >= lefts[6] - 0.5, "d is left of c: " + message);
	}

	// What follows a reversed run in a left-to-right paragraph: a tab takes the moved gap and its stop absorbs it, as on
	// WinUI. An Arabic run's last letter has the run's gap although Arabic letters are unspaced, so that gap moves too.
	[TestMethod]
	[PlatformSensitive]
	[DataRow("TextBlock", "tab")]
	[DataRow("RichTextBlock", "tab")]
	[DataRow("TextBlock", "Arabic")]
	public async Task When_A_Reversed_Run_Ends_Before_A_Tab_Or_In_Arabic_Then_It_Sits_Evenly(string control, string form)
	{
		var (reversed, after) = form == "tab" ? (Hebrew, "\tcd") : ("سلام", "xy");
		FrameworkElement Make(int characterSpacing)
		{
			Inline[] inlines =
			[
				new Run { Text = "ab ", Foreground = new SolidColorBrush(Colors.Red) },
				new Run { Text = reversed, Foreground = new SolidColorBrush(Colors.Blue) },
				new Run { Text = after, Foreground = new SolidColorBrush(Colors.Green) },
			];
			if (control == "TextBlock")
			{
				var block = new TextBlock { FontSize = FontSize, CharacterSpacing = characterSpacing, Width = 300 };
				foreach (var inline in inlines)
				{
					block.Inlines.Add(inline);
				}
				return block;
			}

			var paragraph = new Paragraph();
			foreach (var inline in inlines)
			{
				paragraph.Inlines.Add(inline);
			}
			var rich = RichBlock(characterSpacing, paragraph);
			rich.Width = 300;
			return rich;
		}

		var (plainBitmap, scale, plainBottom) = await Capture(Make(0));
		var (spacedBitmap, _, spacedBottom) = await Capture(Make(1000));
		var gap = Gap(1000) * scale;
		var (plainReversed, spacedReversed) = (TextInkHelper.DrawnX(plainBitmap, Colors.Blue, 0, plainBottom), TextInkHelper.DrawnX(spacedBitmap, Colors.Blue, 0, spacedBottom));
		var (plainAfter, spacedAfter) = (TextInkHelper.DrawnX(plainBitmap, Colors.Green, 0, plainBottom), TextInkHelper.DrawnX(spacedBitmap, Colors.Green, 0, spacedBottom));
		var message = $"reversed run {plainReversed} -> {spacedReversed}, next run {plainAfter} -> {spacedAfter}, scale {scale}";

		// a, b and the space before it.
		Assert.AreEqual(plainReversed.Min + 3 * gap, spacedReversed.Min, 1.5, "the reversed run's left edge; " + message);
		if (form == "Arabic")
		{
			// a, b, the space and the Arabic run's own gap, moved before x.
			Assert.AreEqual(plainAfter.Min + 4 * gap, spacedAfter.Min, 1.5, "x's left edge; " + message);
		}
	}

	// A shaping run ends at a change of script, direction or font, but not at a space or a tatweel. Its last character gets
	// the gap even in Arabic, unless it ends the line (DWriteTextAnalyzer::ApplyCharacterSpacing). Measured on native WinUI.
	[TestMethod]
	[DataRow("Runs", Arabic + "|x", FlowDirection.LeftToRight, 500, 1)]
	[DataRow("Text", Arabic + "|x", FlowDirection.LeftToRight, 500, 1)]
	[DataRow("RichTextBlock", Arabic + "|x", FlowDirection.LeftToRight, 500, 1)]
	[DataRow("Runs", Arabic + "|x", FlowDirection.LeftToRight, -100, 1)]
	[DataRow("Runs", Arabic, FlowDirection.LeftToRight, 500, 0)]
	[DataRow("Runs", "x|" + Arabic + "|x", FlowDirection.LeftToRight, 500, 2)]
	[DataRow("Text", "x|" + Arabic + "|x", FlowDirection.LeftToRight, 500, 2)]
	[DataRow("Runs", "x|" + Arabic + "|x", FlowDirection.LeftToRight, -100, 1)]
	[DataRow("Runs", Arabic + "| x", FlowDirection.LeftToRight, 500, 2)]
	[DataRow("RichTextBlock", Arabic + "| x", FlowDirection.LeftToRight, 500, 2)]
	[DataRow("Runs", Arabic + "| x", FlowDirection.LeftToRight, -100, 2)]
	[DataRow("Runs", Arabic + "|abc", FlowDirection.RightToLeft, 500, 3)]
	[DataRow("Runs", Arabic + "|abc", FlowDirection.RightToLeft, -100, 3)]
	[DataRow("Runs", Arabic + " x", FlowDirection.LeftToRight, 500, 1)]
	[DataRow("Runs", Arabic + " " + Arabic, FlowDirection.LeftToRight, 500, 1)]
	[DataRow("Runs", Devanagari + " " + Devanagari, FlowDirection.LeftToRight, 500, 1)]
	[DataRow("Runs", "\u0645\u0640\u062D\u0645\u062F|x", FlowDirection.LeftToRight, 500, 1)]
	[DataRow("Runs", "\u0645\u0640|\u062D\u0645\u062F|x", FlowDirection.LeftToRight, 500, 1)]
	[DataRow("Runs", Arabic + "\u061F|x", FlowDirection.LeftToRight, 500, 1)]
	public async Task When_A_Shaping_Run_Ends_In_Arabic_Then_Its_Last_Letter_Gets_The_Gap(string form, string runs, FlowDirection flowDirection, int characterSpacing, int gaps)
	{
		var texts = runs.Split('|');
		FrameworkElement Make(int s)
		{
			if (form == "RichTextBlock")
			{
				var paragraph = new Paragraph();
				foreach (var text in texts)
				{
					paragraph.Inlines.Add(new Run { Text = text });
				}
				var rich = RichBlock(s, paragraph);
				rich.FlowDirection = flowDirection;
				return rich;
			}

			var block = new TextBlock { FontSize = FontSize, CharacterSpacing = s, FlowDirection = flowDirection };
			if (form == "Text")
			{
				block.Text = string.Concat(texts);
			}
			else
			{
				foreach (var text in texts)
				{
					block.Inlines.Add(new Run { Text = text });
				}
			}
			return block;
		}

		Assert.AreEqual(await Width(Make, 0) + gaps * Gap(characterSpacing), await Width(Make, characterSpacing), Tolerance);
	}

	// A run that asks for another font starts a shaping run even when it starts with a space; one that changes only the
	// colour doesn't, because its leading space takes the font after it (CCompositeFontFamily::MapCharacters).
	[TestMethod]
	[DataRow("Runs", true, 2)]
	[DataRow("RichTextBlock", true, 2)]
	[DataRow("Runs", false, 1)]
	public async Task When_A_Run_Starts_With_A_Space_Then_Only_Another_Font_Ends_The_Arabic_Before_It(string form, bool bold, int gaps)
	{
		Run Second()
		{
			var run = new Run { Text = " " + Arabic };
			if (bold)
			{
				run.FontWeight = Microsoft.UI.Text.FontWeights.Bold;
			}
			else
			{
				run.Foreground = new SolidColorBrush(Colors.Blue);
			}
			return run;
		}

		FrameworkElement Make(int s)
		{
			if (form == "RichTextBlock")
			{
				return RichBlock(s, new Paragraph { Inlines = { new Run { Text = Arabic }, Second() } });
			}
			return new TextBlock { FontSize = FontSize, CharacterSpacing = s, Inlines = { new Run { Text = Arabic }, Second() } };
		}

		Assert.AreEqual(await Width(Make, 0) + gaps * Gap(500), await Width(Make, 500), Tolerance);
	}

	// Arabic then x is a right-to-left paragraph (the first strong character decides), so x is drawn on the left and the
	// Arabic run's gap, which isn't moved, sits between the two: on WinUI, x stays put and the Arabic moves right by it.
	[TestMethod]
	[PlatformSensitive]
	public async Task When_An_Arabic_Run_Keeps_Its_Gap_Then_It_Sits_On_The_Arabic_Side_Of_The_Boundary()
	{
		TextBlock Make(int characterSpacing) => new()
		{
			FontSize = FontSize,
			CharacterSpacing = characterSpacing,
			Inlines =
			{
				new Run { Text = Arabic, Foreground = new SolidColorBrush(Colors.Blue) },
				new Run { Text = "x", Foreground = new SolidColorBrush(Colors.Green) },
			},
		};

		var (plainBitmap, scale, plainBottom) = await Capture(Make(0));
		var (spacedBitmap, _, spacedBottom) = await Capture(Make(500));
		var gap = Gap(500) * scale;
		var (plainArabic, spacedArabic) = (TextInkHelper.DrawnX(plainBitmap, Colors.Blue, 0, plainBottom), TextInkHelper.DrawnX(spacedBitmap, Colors.Blue, 0, spacedBottom));
		var (plainX, spacedX) = (TextInkHelper.DrawnX(plainBitmap, Colors.Green, 0, plainBottom), TextInkHelper.DrawnX(spacedBitmap, Colors.Green, 0, spacedBottom));
		var message = $"Arabic {plainArabic} -> {spacedArabic}, x {plainX} -> {spacedX}, scale {scale}";

		Assert.IsTrue(spacedX.Max < spacedArabic.Min, "x is left of the Arabic; " + message);
		Assert.AreEqual(plainX.Min, spacedX.Min, 1.5, "x's left edge; " + message);
		Assert.AreEqual(plainArabic.Min + gap, spacedArabic.Min, 1.5, "the Arabic's left edge; " + message);
		Assert.AreEqual(plainArabic.Max - plainArabic.Min, spacedArabic.Max - spacedArabic.Min, 1.5, "the Arabic's own width; " + message);
	}

	// The ink of the element's first line, in the screenshot's pixels, and how many of those make a DIP.
	private static async Task<(TextInkHelper.InkSpan Ink, double Scale)> Ink(FrameworkElement element, int lines = 1)
	{
		switch (element)
		{
			case TextBlock block:
				block.Foreground = new SolidColorBrush(Colors.Black);
				break;
			case RichTextBlock rich:
				rich.Foreground = new SolidColorBrush(Colors.Black);
				break;
		}

		var (bitmap, scale, firstLineBottom) = await Capture(element, lines);
		return (TextInkHelper.DrawnX(bitmap, Colors.Black, 0, firstLineBottom), scale);
	}

	// A screenshot of the element, how many of its pixels make a DIP, and the last row of the element's first line.
	private static async Task<(RawBitmap Bitmap, double Scale, int FirstLineBottom)> Capture(FrameworkElement element, int lines = 1)
	{
		try
		{
			var (host, bitmap) = await TextInkHelper.Show(element);
#if !HAS_UNO
			// WinAppSDK's WaitForIdle can return before the frame is drawn.
			await UITestHelper.WaitForRender();
			bitmap = await TextInkHelper.Capture(host);
#endif
			// The screenshot's own pixels per DIP: WinUI's comes at DIP size whatever the scale.
			var scale = bitmap.Width / host.ActualWidth;
			return (bitmap, scale, (int)(element.ActualHeight / lines * scale) - 1);
		}
		finally
		{
			WindowHelper.WindowContent = null;
		}
	}
}
