#nullable enable

using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Documents;
using Microsoft.UI.Xaml.Media;
using Uno.UI.RuntimeTests.Helpers;
using Windows.Foundation;

namespace Uno.UI.RuntimeTests.Tests.Windows_UI_Xaml_Controls;

// TextBlock reports IsTextTrimmed by one rule, however it was filled: an ellipsis on any line, Clip cutting the widest line,
// MaxLines dropping text, or trimming ending the layout before the text's end. A line the slot's height cuts without
// trimming is clipped, not trimmed. WinUI's two text layouts (the one Text content takes, and the block layout of inlines)
// each miss one of these (microsoft/microsoft-ui-xaml#12973); those cells are excluded on WinUI.
[TestClass]
[RunsOnUIThread]
public class Given_TextBlock_IsTextTrimmed
{
	private const double SlotWidth = 120;

	private const string Latin = "The quick brown fox jumps over the lazy dog again and again";
	private const string Hebrew = "השועל החום הזריז קופץ מעל הכלב העצלן שוב ושוב ושוב ושוב";
	private const string Arabic = "الثعلب البني السريع يقفز فوق الكلب الكسول مرة بعد مرة بعد مرة";
	private const string Mixed = "The quick brown fox קופץ מעל הכלב העצלן again and again";
	private const string LongWord = "Supercalifragilisticexpialidocious word";

	private static string LongText(string content) => content switch
	{
		"Hebrew" => Hebrew,
		"Arabic" => Arabic,
		"Mixed" => Mixed,
		_ => Latin,
	};

	private static string ShortText(string content) => content switch
	{
		"Hebrew" => "קצר",
		"Arabic" => "قصير",
		"Mixed" => "Short קצר",
		_ => "Short",
	};

	private static string EndText(string content) => content switch
	{
		"Hebrew" => "סוף",
		"Arabic" => "نهاية",
		_ => "End",
	};

	private static TextBlock Create(string text, bool useRun, FlowDirection flowDirection = FlowDirection.LeftToRight)
	{
		var block = new TextBlock
		{
			FontSize = 14,
			FlowDirection = flowDirection,
			UseLayoutRounding = false,
			HorizontalAlignment = HorizontalAlignment.Left,
			VerticalAlignment = VerticalAlignment.Top,
		};
		SetText(block, text, useRun);
		return block;
	}

	private static void SetText(TextBlock block, string text, bool useRun)
	{
		if (useRun)
		{
			block.Inlines.Clear();
			block.Inlines.Add(new Run { Text = text });
		}
		else
		{
			block.Text = text;
		}
	}

	private static Grid Slot(FrameworkElement child, double width = SlotWidth, double height = double.NaN, bool useLayoutRounding = false)
		=> new Grid
		{
			Width = width,
			Height = height,
			UseLayoutRounding = useLayoutRounding,
			HorizontalAlignment = HorizontalAlignment.Left,
			VerticalAlignment = VerticalAlignment.Top,
			Children = { child },
		};

	// Reads values only after WinUI's layout pass has run: on WinAppSDK an idle wait can return before it.
	private static async Task LoadAndSettle(FrameworkElement content)
	{
		await UITestHelper.Load(content, x => x.IsLoaded);
#if !HAS_UNO
		await UITestHelper.WaitForRender(timeoutMS: 300);
#endif
	}

	private static async Task Settle()
	{
		await UITestHelper.WaitForIdle();
#if !HAS_UNO
		await UITestHelper.WaitForRender(timeoutMS: 300);
#endif
	}

	// Sets the block up for a case; returns the slot height, and MaxLines relative to the text's own line count
	// (int.MinValue: none). Width 120, FontSize 14.
	private static (double slotHeight, int maxLinesFromLineCount) Configure(TextBlock block, string @case, string content, bool useRun)
	{
		var text = LongText(content);
		var slotHeight = double.NaN;
		var relativeMaxLines = int.MinValue;
		switch (@case)
		{
			case "EllipsisOneLine":
				block.TextTrimming = TextTrimming.CharacterEllipsis;
				break;
			case "WordEllipsisOneLine":
				block.TextTrimming = TextTrimming.WordEllipsis;
				break;
			case "EllipsisMiddleLine":
				text = ShortText(content) + "\n" + text + "\n" + EndText(content);
				block.TextTrimming = TextTrimming.CharacterEllipsis;
				break;
			case "EllipsisFirstLine":
				text = text + "\n" + EndText(content);
				block.TextTrimming = TextTrimming.CharacterEllipsis;
				break;
			case "EllipsisFits":
				text = ShortText(content);
				block.TextTrimming = TextTrimming.CharacterEllipsis;
				break;
			case "WrapEllipsisFits":
				block.TextWrapping = TextWrapping.Wrap;
				block.TextTrimming = TextTrimming.CharacterEllipsis;
				break;
			case "WrapMaxLines2":
				block.TextWrapping = TextWrapping.Wrap;
				block.MaxLines = 2;
				break;
			case "MaxLines1Newlines":
				text = "One\nTwo\nThree";
				block.MaxLines = 1;
				break;
			case "MaxLines2TrailingNewline":
				text = "One\nTwo\n";
				block.MaxLines = 2;
				break;
			case "NoWrapMaxLines1":
				block.MaxLines = 1;
				break;
			case "WrapMaxLinesFits":
				text = "Ag Ag";
				block.TextWrapping = TextWrapping.Wrap;
				block.MaxLines = 2;
				break;
			case "Height40Ellipsis":
				block.TextWrapping = TextWrapping.Wrap;
				block.TextTrimming = TextTrimming.CharacterEllipsis;
				slotHeight = 40;
				break;
			case "Height40None":
				block.TextWrapping = TextWrapping.Wrap;
				slotHeight = 40;
				break;
			case "Height40Clip":
				block.TextWrapping = TextWrapping.Wrap;
				block.TextTrimming = TextTrimming.Clip;
				slotHeight = 40;
				break;
			case "Height40MaxLinesMore":
				block.TextWrapping = TextWrapping.Wrap;
				slotHeight = 40;
				relativeMaxLines = 1;
				break;
			case "Height40MaxLinesEqual":
				block.TextWrapping = TextWrapping.Wrap;
				slotHeight = 40;
				relativeMaxLines = 0;
				break;
			case "Height40MaxLinesFewer":
				block.TextWrapping = TextWrapping.Wrap;
				slotHeight = 40;
				relativeMaxLines = -1;
				break;
			case "Height40MaxLines2":
				block.TextWrapping = TextWrapping.Wrap;
				block.MaxLines = 2;
				slotHeight = 40;
				break;
			case "Height40Padding":
				block.TextWrapping = TextWrapping.Wrap;
				block.Padding = new Thickness(4);
				slotHeight = 40;
				break;
			case "Height40Block30":
				block.TextWrapping = TextWrapping.Wrap;
				(block.LineHeight, block.LineStackingStrategy) = (30, LineStackingStrategy.BlockLineHeight);
				slotHeight = 40;
				break;
			case "Height10MaxLines1":
				block.TextWrapping = TextWrapping.Wrap;
				block.MaxLines = 1;
				slotHeight = 10;
				break;
			case "Height10MaxLines3":
				block.TextWrapping = TextWrapping.Wrap;
				block.MaxLines = 3;
				slotHeight = 10;
				break;
			case "NoWrapClip":
				block.TextTrimming = TextTrimming.Clip;
				break;
			case "ClipFits":
				text = ShortText(content);
				block.TextTrimming = TextTrimming.Clip;
				break;
			case "WrapClipFits":
				block.TextWrapping = TextWrapping.Wrap;
				block.TextTrimming = TextTrimming.Clip;
				break;
			case "WrapLongWordClip":
				text = LongWord;
				block.TextWrapping = TextWrapping.WrapWholeWords;
				block.TextTrimming = TextTrimming.Clip;
				break;
			case "NoWrapNone":
				break;
			default:
				throw new ArgumentException(@case);
		}
		SetText(block, text, useRun);
		return (slotHeight, relativeMaxLines);
	}

	// The cells where WinUI's answer depends on how the block was filled. Text content takes WinUI's other text layout
	// (CTextBlock::UpdateIsTextTrimmedFastPath), which reads only the last line, so an ellipsis on an earlier line isn't
	// reported (microsoft/microsoft-ui-xaml#12973). Inlines take the block layout (ParagraphNode::GetHasTrimmedLine), which
	// only counts a collapsed line, so lines MaxLines drops without trimming aren't reported (the comment on
	// microsoft/microsoft-ui-xaml#12973). The other layout counts the empty line after a final line break as a line that
	// MaxLines drops, where the block layout and this rule see no text dropped
	// (case 2 of microsoft/microsoft-ui-xaml#12973).
	private static bool DiffersOnWinUI(string @case, bool useRun) => useRun
		? @case is "WrapMaxLines2" or "MaxLines1Newlines" or "Height40MaxLinesFewer" or "Height40MaxLines2" or "Height10MaxLines1" or "Height10MaxLines3"
		: @case is "EllipsisMiddleLine" or "EllipsisFirstLine" or "MaxLines2TrailingNewline";

	[TestMethod]
	[DataRow("EllipsisOneLine", "Latin", FlowDirection.LeftToRight, false, true)]
	[DataRow("EllipsisOneLine", "Latin", FlowDirection.LeftToRight, true, true)]
	[DataRow("WordEllipsisOneLine", "Latin", FlowDirection.LeftToRight, false, true)]
	[DataRow("WordEllipsisOneLine", "Latin", FlowDirection.LeftToRight, true, true)]
	[DataRow("EllipsisMiddleLine", "Latin", FlowDirection.LeftToRight, false, true)]
	[DataRow("EllipsisMiddleLine", "Latin", FlowDirection.LeftToRight, true, true)]
	[DataRow("EllipsisFirstLine", "Latin", FlowDirection.LeftToRight, false, true)]
	[DataRow("EllipsisFirstLine", "Latin", FlowDirection.LeftToRight, true, true)]
	[DataRow("EllipsisFits", "Latin", FlowDirection.LeftToRight, false, false)]
	[DataRow("EllipsisFits", "Latin", FlowDirection.LeftToRight, true, false)]
	[DataRow("WrapEllipsisFits", "Latin", FlowDirection.LeftToRight, false, false)]
	[DataRow("WrapEllipsisFits", "Latin", FlowDirection.LeftToRight, true, false)]
	[DataRow("WrapMaxLines2", "Latin", FlowDirection.LeftToRight, false, true)]
	[DataRow("WrapMaxLines2", "Latin", FlowDirection.LeftToRight, true, true)]
	[DataRow("MaxLines1Newlines", "Latin", FlowDirection.LeftToRight, false, true)]
	[DataRow("MaxLines1Newlines", "Latin", FlowDirection.LeftToRight, true, true)]
	[DataRow("MaxLines2TrailingNewline", "Latin", FlowDirection.LeftToRight, false, false)]
	[DataRow("MaxLines2TrailingNewline", "Latin", FlowDirection.LeftToRight, true, false)]
	[DataRow("NoWrapMaxLines1", "Latin", FlowDirection.LeftToRight, false, false)]
	[DataRow("NoWrapMaxLines1", "Latin", FlowDirection.LeftToRight, true, false)]
	[DataRow("WrapMaxLinesFits", "Latin", FlowDirection.LeftToRight, false, false)]
	[DataRow("WrapMaxLinesFits", "Latin", FlowDirection.LeftToRight, true, false)]
	[DataRow("Height40Ellipsis", "Latin", FlowDirection.LeftToRight, false, true)]
	[DataRow("Height40Ellipsis", "Latin", FlowDirection.LeftToRight, true, true)]
	[DataRow("Height40None", "Latin", FlowDirection.LeftToRight, false, false)]
	[DataRow("Height40None", "Latin", FlowDirection.LeftToRight, true, false)]
	[DataRow("Height40Clip", "Latin", FlowDirection.LeftToRight, false, true)]
	[DataRow("Height40Clip", "Latin", FlowDirection.LeftToRight, true, true)]
	[DataRow("Height40MaxLinesMore", "Latin", FlowDirection.LeftToRight, false, false)]
	[DataRow("Height40MaxLinesMore", "Latin", FlowDirection.LeftToRight, true, false)]
	[DataRow("Height40MaxLinesEqual", "Latin", FlowDirection.LeftToRight, false, false)]
	[DataRow("Height40MaxLinesEqual", "Latin", FlowDirection.LeftToRight, true, false)]
	[DataRow("Height40MaxLinesFewer", "Latin", FlowDirection.LeftToRight, false, true)]
	[DataRow("Height40MaxLinesFewer", "Latin", FlowDirection.LeftToRight, true, true)]
	[DataRow("Height40MaxLines2", "Latin", FlowDirection.LeftToRight, false, true)]
	[DataRow("Height40MaxLines2", "Latin", FlowDirection.LeftToRight, true, true)]
	[DataRow("Height40Padding", "Latin", FlowDirection.LeftToRight, false, false)]
	[DataRow("Height40Padding", "Latin", FlowDirection.LeftToRight, true, false)]
	[DataRow("Height40Block30", "Latin", FlowDirection.LeftToRight, false, false)]
	[DataRow("Height40Block30", "Latin", FlowDirection.LeftToRight, true, false)]
	[DataRow("Height10MaxLines1", "Latin", FlowDirection.LeftToRight, false, true)]
	[DataRow("Height10MaxLines1", "Latin", FlowDirection.LeftToRight, true, true)]
	[DataRow("Height10MaxLines3", "Latin", FlowDirection.LeftToRight, false, true)]
	[DataRow("Height10MaxLines3", "Latin", FlowDirection.LeftToRight, true, true)]
	[DataRow("NoWrapClip", "Latin", FlowDirection.LeftToRight, false, true)]
	[DataRow("NoWrapClip", "Latin", FlowDirection.LeftToRight, true, true)]
	[DataRow("ClipFits", "Latin", FlowDirection.LeftToRight, false, false)]
	[DataRow("ClipFits", "Latin", FlowDirection.LeftToRight, true, false)]
	[DataRow("WrapClipFits", "Latin", FlowDirection.LeftToRight, false, false)]
	[DataRow("WrapClipFits", "Latin", FlowDirection.LeftToRight, true, false)]
	[DataRow("WrapLongWordClip", "Latin", FlowDirection.LeftToRight, false, true)]
	[DataRow("WrapLongWordClip", "Latin", FlowDirection.LeftToRight, true, true)]
	[DataRow("NoWrapNone", "Latin", FlowDirection.LeftToRight, false, false)]
	[DataRow("NoWrapNone", "Latin", FlowDirection.LeftToRight, true, false)]
	[DataRow("EllipsisOneLine", "Hebrew", FlowDirection.RightToLeft, false, true)]
	[DataRow("EllipsisOneLine", "Arabic", FlowDirection.RightToLeft, true, true)]
	[DataRow("EllipsisOneLine", "Mixed", FlowDirection.LeftToRight, false, true)]
	[DataRow("EllipsisMiddleLine", "Hebrew", FlowDirection.RightToLeft, false, true)]
	[DataRow("EllipsisMiddleLine", "Hebrew", FlowDirection.RightToLeft, true, true)]
	[DataRow("EllipsisFits", "Arabic", FlowDirection.RightToLeft, false, false)]
	[DataRow("WrapMaxLines2", "Mixed", FlowDirection.RightToLeft, false, true)]
	[DataRow("WrapMaxLines2", "Hebrew", FlowDirection.RightToLeft, true, true)]
	[DataRow("Height40None", "Hebrew", FlowDirection.RightToLeft, false, false)]
	[DataRow("Height40None", "Arabic", FlowDirection.RightToLeft, true, false)]
	[DataRow("NoWrapClip", "Arabic", FlowDirection.RightToLeft, false, true)]
	[DataRow("NoWrapClip", "Hebrew", FlowDirection.RightToLeft, true, true)]
	[DataRow("NoWrapClip", "Mixed", FlowDirection.RightToLeft, false, true)]
	[DataRow("ClipFits", "Hebrew", FlowDirection.RightToLeft, true, false)]
	[GitHubWorkItem("https://github.com/unoplatform/uno/issues/26137")]
	[GitHubWorkItem("https://github.com/unoplatform/uno/issues/26614")]
	public async Task When_IsTextTrimmed_Rule(string @case, string content, FlowDirection flowDirection, bool useRun, bool expected)
	{
#if !HAS_UNO
		if (DiffersOnWinUI(@case, useRun))
		{
			// One of the cells where WinUI's two text layouts disagree (see DiffersOnWinUI); TextBlock follows one rule.
			return;
		}
#endif
		var SUT = Create("", useRun, flowDirection);
		var (slotHeight, relativeMaxLines) = Configure(SUT, @case, content, useRun);

		// The text's own line count at this width, for the cases whose MaxLines is relative to it.
		var whole = Create("", useRun, flowDirection);
		var oneLine = Create("", useRun, flowDirection);
		foreach (var reference in new[] { whole, oneLine })
		{
			Configure(reference, @case, content, useRun);
			reference.MaxLines = 0;
		}
		oneLine.MaxLines = 1;

		await LoadAndSettle(new StackPanel { Children = { Slot(SUT, height: slotHeight), Slot(whole), Slot(oneLine) } });
		var lineCount = (int)Math.Round(whole.ActualHeight / oneLine.ActualHeight);
		if (relativeMaxLines != int.MinValue)
		{
			SUT.MaxLines = lineCount + relativeMaxLines;
			await Settle();
		}

		var message = $"{@case} {content} {flowDirection} {(useRun ? "Run" : "Text")}: MaxLines {SUT.MaxLines} of {lineCount} lines, "
			+ $"desired {SUT.DesiredSize}, actual {SUT.ActualWidth} x {SUT.ActualHeight}, render size {SUT.RenderSize}";
		Assert.AreEqual(expected, SUT.IsTextTrimmed, message);
	}

	// A clipped label arranged in its slot: it asks for no more than the slot's width, as WinUI's block layout does
	// (ParagraphNode::MeasureCore), so the arrange doesn't widen it to its whole line.
	[TestMethod]
	[DataRow("Latin", FlowDirection.LeftToRight, false)]
	[DataRow("Latin", FlowDirection.LeftToRight, true)]
	[DataRow("Hebrew", FlowDirection.RightToLeft, false)]
	[DataRow("Arabic", FlowDirection.RightToLeft, true)]
	public async Task When_Clip_Overflows_Arranged_At_The_Slot(string content, FlowDirection flowDirection, bool useRun)
	{
		var SUT = Create(LongText(content), useRun, flowDirection);
		SUT.TextTrimming = TextTrimming.Clip;
		await LoadAndSettle(Slot(SUT));

		var message = $"{content} {flowDirection} {(useRun ? "Run" : "Text")}: desired {SUT.DesiredSize}, render size {SUT.RenderSize}";
		Assert.AreEqual(SlotWidth, SUT.RenderSize.Width, 0.01, message);
		Assert.IsTrue(SUT.IsTextTrimmed, message);
	}

	// A cut line draws nothing past the end of its text area, the slot minus the end padding (measured on WinUI, which
	// collapses the line there: ParagraphNode::TrimLineIfNecessary), whatever the alignment. The part that shows is the line's
	// start: third by third, the same ink as the line drawn whole. Only the end is cut: ink above and below a short line box,
	// and a first glyph's overhang into the start padding, are drawn as for the whole line. The slot sits in the middle of a
	// wider host so that ink past it on either side shows.
	[TestMethod]
	[DataRow("Column", false)]
	[DataRow("Column", true)]
	[DataRow("Width", false)]
	[DataRow("AlignRight", false)]
	[DataRow("AlignCenter", false)]
	[DataRow("Padding", false)]
	[DataRow("Rtl", false)]
	[DataRow("Rtl", true)]
	[DataRow("RtlPadding", false)]
	[DataRow("RtlMixed", false)]
	[DataRow("Selected", false)]
	[DataRow("RtlSelected", false)]
	[DataRow("LineHeight", false)]
	[DataRow("ItalicPadding", false)]
	[DataRow("Bands", false)]
	public async Task When_Clip_Overflows_Ink_Stays_In_The_Slot(string @case, bool useRun)
	{
		const double Side = 200;
		const double WholeWidth = 800;
		var rtl = @case.StartsWith("Rtl", StringComparison.Ordinal);
		var text = @case switch
		{
			"ItalicPadding" => "j" + Latin,
			// Enough lines for the text to be drawn in bands.
			"Bands" => Latin + string.Concat(Enumerable.Repeat("\nx", 140)),
			_ => LongText(@case == "RtlMixed" ? "Mixed" : rtl ? "Hebrew" : "Latin"),
		};
		var padding = @case switch
		{
			"Padding" or "RtlPadding" => new Thickness(4, 0, 24, 0),
			"ItalicPadding" => new Thickness(12, 0, 0, 0),
			_ => default,
		};

		TextBlock Block(TextTrimming trimming)
		{
			var block = Create(text, useRun, rtl ? FlowDirection.RightToLeft : FlowDirection.LeftToRight);
			block.TextTrimming = trimming;
			block.Foreground = new SolidColorBrush(Microsoft.UI.Colors.Black);
			// The defaults of a label in a column: stretched, with layout rounding.
			block.HorizontalAlignment = HorizontalAlignment.Stretch;
			block.UseLayoutRounding = true;
			block.Padding = padding;
			if (@case == "LineHeight")
			{
				// A line box shorter than its glyphs, in a block that isn't stretched vertically.
				block.LineStackingStrategy = LineStackingStrategy.BlockLineHeight;
				block.LineHeight = 6;
				block.VerticalAlignment = VerticalAlignment.Center;
			}
			else if (@case == "ItalicPadding")
			{
				block.FontStyle = Windows.UI.Text.FontStyle.Italic;
			}
			else if (@case == "Bands")
			{
				// Clip ends the layout at the slot's height: short line boxes keep every line in it.
				block.LineStackingStrategy = LineStackingStrategy.BlockLineHeight;
				block.LineHeight = 2;
			}
			return block;
		}

		Grid Host(FrameworkElement child, double slotWidth, bool autoSlot = false)
		{
			var host = new Grid
			{
				Width = Side + slotWidth + Side,
				Height = @case == "Bands" ? 320 : 60,
				Background = new SolidColorBrush(Microsoft.UI.Colors.White),
				HorizontalAlignment = HorizontalAlignment.Left,
				VerticalAlignment = VerticalAlignment.Top,
				ColumnDefinitions =
				{
					new ColumnDefinition { Width = new GridLength(Side) },
					new ColumnDefinition { Width = autoSlot ? GridLength.Auto : new GridLength(slotWidth) },
					new ColumnDefinition { Width = new GridLength(Side) },
				},
			};
			Grid.SetColumn(child, 1);
			host.Children.Add(child);
			return host;
		}

		var SUT = Block(TextTrimming.Clip);
		switch (@case)
		{
			case "AlignRight":
				SUT.TextAlignment = TextAlignment.Right;
				break;
			case "AlignCenter":
				SUT.TextAlignment = TextAlignment.Center;
				break;
			case "Selected":
			case "RtlSelected":
				SUT.IsTextSelectionEnabled = true;
				break;
			case "Width":
				SUT.Width = SlotWidth;
				SUT.HorizontalAlignment = HorizontalAlignment.Left;
				break;
		}

		var host = Host(SUT, SlotWidth, autoSlot: @case == "Width");
		await LoadAndSettle(host);
		if (SUT.IsTextSelectionEnabled)
		{
			SUT.SelectAll();
			await Settle();
		}
#if HAS_UNO
		Assert.AreEqual(@case == "Bands", TextBandHost.Find(SUT.Visual) is not null, "Drawn in bands");
#endif
		var ink = await Ink(host);

		// The same line drawn whole, in a slot wide enough for it, its start where the cut line's is.
		var whole = Block(TextTrimming.None);
		var wholeHost = Host(whole, WholeWidth);
		await LoadAndSettle(wholeHost);
		var wholeInk = await Ink(wholeHost);

		// The text area, physically: a right-to-left block's Padding.Left is on its right.
		var (startPadding, endPadding) = (padding.Left, padding.Right);
		var (leftPadding, rightPadding) = rtl ? (endPadding, startPadding) : (startPadding, endPadding);
		var (areaLeft, areaRight) = (Side + leftPadding, Side + SlotWidth - rightPadding);
		var areaWidth = areaRight - areaLeft;
		// Where the whole line's ink is for the same part of the line: its start, then the text area's width.
		var wholeLeft = rtl ? Side + WholeWidth - rightPadding - areaWidth : Side + leftPadding;

		var message = $"{@case} {(useRun ? "Run" : "Text")}: ink {ink.Left:0.#}..{ink.Right:0.#} x {ink.Top:0.#}..{ink.Bottom:0.#}, text area {areaLeft:0.#}..{areaRight:0.#}, whole line from {wholeLeft:0.#}: ink {wholeInk.Left:0.#}..{wholeInk.Right:0.#} x {wholeInk.Top:0.#}..{wholeInk.Bottom:0.#}, trimmed {SUT.IsTextTrimmed}";
		Assert.IsTrue(SUT.IsTextTrimmed, message);
		if (rtl)
		{
			Assert.IsTrue(ink.Left >= areaLeft - 1, "Ink past the text area's end: " + message);
		}
		else
		{
			Assert.IsTrue(ink.Right <= areaRight + 1, "Ink past the text area's end: " + message);
		}

		if (@case == "ItalicPadding")
		{
			// The start isn't cut: the first glyph's overhang into the padding is drawn as in the whole line.
			Assert.IsTrue(wholeInk.Left < Side + leftPadding - 0.5, "The whole line's first glyph doesn't reach into the padding with this font: " + message);
			Assert.AreEqual(wholeInk.Left - Side, ink.Left - Side, 1, "The start's overhang: " + message);
		}
		else
		{
			Assert.IsTrue(rtl ? ink.Right <= areaRight + 1 : ink.Left >= areaLeft - 1, "Ink before the text area's start: " + message);
		}

		if (@case == "LineHeight")
		{
			// Ink outside the line box isn't cut either.
			var box = SUT.TransformToVisual(host).TransformBounds(new Rect(0, 0, SUT.ActualWidth, SUT.ActualHeight));
			Assert.IsTrue(wholeInk.Top < box.Top - 0.5 || wholeInk.Bottom > box.Bottom + 0.5, "The glyphs fit the line box with this font: " + message);
			Assert.AreEqual(wholeInk.Top, ink.Top, 1, "Ink above the line box: " + message);
			Assert.AreEqual(wholeInk.Bottom, ink.Bottom, 1, "Ink below the line box: " + message);
		}

		// A cut mixed-direction line isn't a window of the whole one, on WinUI either, so only its bounds are checked.
		if (!SUT.IsTextSelectionEnabled && @case != "RtlMixed")
		{
			// Which part of the line shows: its start, third by third the same ink as the whole line there, give or take a
			// pixel or two of placement and the glyph snapping of a scaled display.
			var thirds = string.Join(" / ", Enumerable.Range(0, 3).Select(third =>
				$"{ink.Count(areaLeft + third * areaWidth / 3, areaLeft + (third + 1) * areaWidth / 3)} vs {wholeInk.Count(wholeLeft + third * areaWidth / 3, wholeLeft + (third + 1) * areaWidth / 3)}"));
			var matches = Enumerable.Range(-3, 7).Any(shift => Enumerable.Range(0, 3).All(third =>
			{
				var cut = ink.Count(areaLeft + third * areaWidth / 3, areaLeft + (third + 1) * areaWidth / 3);
				var expected = wholeInk.Count(wholeLeft + shift + third * areaWidth / 3, wholeLeft + shift + (third + 1) * areaWidth / 3);
				return Math.Abs(cut - expected) <= Math.Max(4, 0.2 * expected);
			}));
			Assert.IsTrue(matches, $"Inked pixels per third, cut vs whole: {thirds}. " + message);
		}
	}

	// A cut Clip block keeps its whole box hit-testable, padding included, as WinUI does (CTextBlock::HitTestLocalInternal
	// tests the block's bounds): only the drawing of the line is cut.
	[TestMethod]
	[DataRow(FlowDirection.LeftToRight, false)]
	[DataRow(FlowDirection.LeftToRight, true)]
	[DataRow(FlowDirection.RightToLeft, false)]
	[DataRow(FlowDirection.RightToLeft, true)]
	public async Task When_Clip_Cut_Padding_Is_Hit_Testable(FlowDirection flowDirection, bool useRun)
	{
		var SUT = Create(flowDirection == FlowDirection.RightToLeft ? Hebrew : Latin, useRun, flowDirection);
		SUT.TextTrimming = TextTrimming.Clip;
		SUT.Padding = new Thickness(12, 0, 12, 0);
		SUT.HorizontalAlignment = HorizontalAlignment.Stretch;
		SUT.UseLayoutRounding = true;
		var host = Slot(SUT, useLayoutRounding: true);
		await LoadAndSettle(host);

		// The slot's bounds, not the block's: where the block's padding should be, whatever its arrange.
		var bounds = host.TransformToVisual(null).TransformBounds(new Rect(0, 0, host.ActualWidth, host.ActualHeight));
		Assert.IsTrue(SUT.IsTextTrimmed, $"Not trimmed in {bounds}");
		foreach (var x in new[] { bounds.Left + 6, bounds.Right - 6 })
		{
			var point = new Point(x, bounds.Top + bounds.Height / 2);
#if HAS_UNO
			// Uno's FindElementsInHostCoordinates checks layout slots only; pointer hit-testing honours clips.
			var hit = VisualTreeHelper.HitTest(point, SUT.XamlRoot?.VisualTree.RootElement).element;
			var hits = hit is null ? new List<UIElement>() : new List<UIElement> { hit };
#else
			var hits = VisualTreeHelper.FindElementsInHostCoordinates(point, host).ToList();
#endif
			Assert.IsTrue(hits.Contains(SUT), $"{flowDirection} {(useRun ? "Run" : "Text")}: the block in the slot at {bounds} isn't hit at {point}; hit: {string.Join(", ", hits.Select(h => h.GetType().Name))}");
		}
	}

	// The dark pixels of a screenshot of an element on a white background, in its logical coordinates.
	private sealed class InkMap
	{
		private readonly int[] _columns;
		private readonly double _toPixels;

		public InkMap(int[] columns, double toPixels, double left, double right, double top, double bottom)
		{
			(_columns, _toPixels) = (columns, toPixels);
			(Left, Right, Top, Bottom) = (left, right, top, bottom);
		}

		public double Left { get; }
		public double Right { get; }
		public double Top { get; }
		public double Bottom { get; }

		// The dark pixels in the columns from x to x2.
		public int Count(double x, double x2)
		{
			var count = 0;
			for (var column = (int)Math.Round(x * _toPixels); column < (int)Math.Round(x2 * _toPixels) && column < _columns.Length; column++)
			{
				count += column >= 0 ? _columns[column] : 0;
			}
			return count;
		}
	}

	private static async Task<InkMap> Ink(FrameworkElement element, double fromY = double.NegativeInfinity, double toY = double.PositiveInfinity, double fromX = double.NegativeInfinity, double toX = double.PositiveInfinity)
	{
		var screenshot = await UITestHelper.ScreenShot(element);
		var toPixels = screenshot.Width / element.ActualWidth;
		var columns = new int[screenshot.Width];
		int left = int.MaxValue, right = -1, top = int.MaxValue, bottom = -1;
		for (var x = Math.Max(0, (int)Math.Ceiling(fromX * toPixels)); x < screenshot.Width && x < toX * toPixels; x++)
		{
			for (var y = Math.Max(0, (int)Math.Floor(fromY * toPixels)); y < screenshot.Height && y < toY * toPixels; y++)
			{
				var pixel = screenshot.GetPixel(x, y);
				if (pixel.R < 200 || pixel.G < 200 || pixel.B < 200)
				{
					columns[x]++;
					(left, right) = (Math.Min(left, x), Math.Max(right, x));
					(top, bottom) = (Math.Min(top, y), Math.Max(bottom, y));
				}
			}
		}

		return new InkMap(columns, toPixels, left / toPixels, (right + 1) / toPixels, top / toPixels, (bottom + 1) / toPixels);
	}

	// With layout rounding, a line less than half a pixel wider than its slot rounds to the slot's width and isn't cut
	// (ParagraphNode::TrimLineIfNecessary). Without layout rounding it is.
	[TestMethod]
	[DataRow(false)]
	[DataRow(true)]
	[RequiresScaling(1f)]
	public async Task When_Clip_Within_Layout_Rounding_Not_Trimmed(bool useRun)
	{
		var candidates = new[] { "Save", "Saved", "Cancel", "Close", "Open file", "Settings", "Hello", "Print", "Delete", "Rename", "Refresh", "Search", "Export", "Import", "Undo" };
		var probes = candidates.Select(text => Create(text, useRun)).ToArray();
		var probePanel = new StackPanel { UseLayoutRounding = false, HorizontalAlignment = HorizontalAlignment.Left };
		foreach (var probe in probes)
		{
			probePanel.Children.Add(probe);
		}
		await LoadAndSettle(probePanel);

		var scale = probePanel.XamlRoot!.RasterizationScale;
#if !HAS_UNO
		if (scale != 1)
		{
			// RequiresScaling only sets Uno's scale. At 125 % WinUI arranges a label picked here ('Cancel', 40.89 wide) at 40
			// in a 40.8 slot (51 physical pixels) and reports it trimmed; Uno arranges it at 40.8 and doesn't.
			return;
		}
#endif
		static double Fraction(double value) => value - Math.Floor(value);
		var picked = probes.FirstOrDefault(p => Fraction(p.ActualWidth * scale) is > 0.1 and < 0.4);
		if (picked is null)
		{
			Assert.Inconclusive($"No label's width is within 0.1 to 0.4 px past a whole pixel: {string.Join(", ", probes.Select(p => p.ActualWidth))}");
		}

		var text = useRun ? ((Run)picked.Inlines[0]).Text : picked.Text;
		var slot = Math.Floor(picked.ActualWidth * scale) / scale;
		var rounded = Create(text, useRun);
		rounded.TextTrimming = TextTrimming.Clip;
		rounded.UseLayoutRounding = true;
		var unrounded = Create(text, useRun);
		unrounded.TextTrimming = TextTrimming.Clip;
		await LoadAndSettle(new StackPanel
		{
			Children =
			{
				Slot(rounded, width: slot, useLayoutRounding: true),
				Slot(unrounded, width: slot),
			},
		});

		var message = $"'{text}' {picked.ActualWidth} wide in a {slot} slot at scale {scale}: rounded render {rounded.RenderSize}, unrounded render {unrounded.RenderSize}";
		Assert.IsFalse(rounded.IsTextTrimmed, "With layout rounding: " + message);
		Assert.IsTrue(unrounded.IsTextTrimmed, "Without layout rounding: " + message);
	}

#if HAS_UNO
	// The rounding comparison at scales the display isn't at, on the rule itself: a line a fraction of a pixel wider than
	// a slot of whole physical pixels isn't cut with layout rounding, and is without it.
	[TestMethod]
	[DataRow(1.25)]
	[DataRow(1.5)]
	public async Task When_Clip_Within_Layout_Rounding_At_Scale(double scale)
	{
		var candidates = new[] { "Save", "Saved", "Cancel", "Close", "Open file", "Settings", "Hello", "Print", "Delete", "Rename", "Refresh", "Search", "Export", "Import", "Undo" };
		var probes = candidates.Select(text => Create(text, false)).ToArray();
		var probePanel = new StackPanel { UseLayoutRounding = false, HorizontalAlignment = HorizontalAlignment.Left };
		foreach (var probe in probes)
		{
			probePanel.Children.Add(probe);
		}
		await LoadAndSettle(probePanel);

		static double Fraction(double value) => value - Math.Floor(value);
		var picked = probes.FirstOrDefault(p => Fraction(p.ParsedText.WidestLineWidth * scale) is > 0.1 and < 0.4);
		if (picked is null)
		{
			Assert.Inconclusive($"No label's width is within 0.1 to 0.4 physical pixels past a whole one at {scale}: {string.Join(", ", probes.Select(p => p.ParsedText.WidestLineWidth))}");
		}

		var widest = picked.ParsedText.WidestLineWidth;
		var slot = Math.Floor(widest * scale) / scale;
		var message = $"'{picked.Text}' {widest} wide in a {slot} slot at scale {scale}";
		Assert.IsFalse(Microsoft.UI.Xaml.Documents.TextFormatting.TextRules.ClipCutsLine(picked.ParsedText, slot, scale), "With layout rounding: " + message);
		Assert.IsTrue(Microsoft.UI.Xaml.Documents.TextFormatting.TextRules.ClipCutsLine(picked.ParsedText, slot, roundingScale: null), "Without layout rounding: " + message);
		Assert.IsTrue(Microsoft.UI.Xaml.Documents.TextFormatting.TextRules.ClipCutsLine(picked.ParsedText, slot - 1 / scale, scale), "A physical pixel narrower: " + message);
	}
#endif

	// The value follows the slot's width, and IsTextTrimmedChanged reports each change.
	[TestMethod]
	[DataRow("CharacterEllipsis", false)]
	[DataRow("CharacterEllipsis", true)]
	[DataRow("Clip", false)]
	[DataRow("MaxLines", false)]
	[GitHubWorkItem("https://github.com/unoplatform/uno/issues/26614")]
	public async Task When_Width_Changes_IsTextTrimmed_Follows(string setup, bool useRun)
	{
		var SUT = Create(Latin, useRun);
		switch (setup)
		{
			case "CharacterEllipsis":
				SUT.TextTrimming = TextTrimming.CharacterEllipsis;
				break;
			case "Clip":
				SUT.TextTrimming = TextTrimming.Clip;
				break;
			case "MaxLines":
				SUT.TextWrapping = TextWrapping.Wrap;
				SUT.MaxLines = 2;
				break;
		}
		var states = new List<bool>();
		SUT.IsTextTrimmedChanged += (s, e) => states.Add(SUT.IsTextTrimmed);
		var host = Slot(SUT, width: 80);
		await LoadAndSettle(host);
		var first = SUT.IsTextTrimmed;

		host.Width = 2000;
		await Settle();
		var wide = SUT.IsTextTrimmed;

		host.Width = 80;
		await Settle();

		var message = $"{setup} {(useRun ? "Run" : "Text")}: states {string.Join(", ", states)}";
		Assert.IsTrue(first, "Narrow: " + message);
		Assert.IsFalse(wide, "Wide: " + message);
		Assert.IsTrue(SUT.IsTextTrimmed, "Narrow again: " + message);
		CollectionAssert.AreEqual(new[] { true, false, true }, states, message);
	}

	// A label that shows a button beside it while it's trimmed: showing the button narrows the label, which stays trimmed, so
	// the layout settles at every width. Between the text's width and that width plus the button's, either state is stable
	// and the one the label comes from stays. The report is about Uno only.
	[TestMethod]
	[GitHubWorkItem("https://github.com/unoplatform/uno/issues/21426")]
	[PlatformCondition(ConditionMode.Exclude, RuntimeTestPlatforms.NativeWinUI)]
	public async Task When_Trimmed_Shows_A_Button_It_Settles()
	{
		const string Text = "A large text to force the text was trimmed and check if the behaviour is correct.";
		var padding = new Thickness(16, 0, 16, 0);
		var natural = new TextBlock { Text = Text, FontSize = 14, Padding = padding, HorizontalAlignment = HorizontalAlignment.Left };
		var SUT = new TextBlock
		{
			Text = Text,
			FontSize = 14,
			Padding = padding,
			MaxLines = 1,
			TextTrimming = TextTrimming.Clip,
			VerticalAlignment = VerticalAlignment.Center,
		};
		var button = new Button { Width = 40, Height = 40, Padding = new Thickness(0), Content = "i", Visibility = Visibility.Collapsed };
		Grid.SetColumn(button, 1);
		var grid = new Grid
		{
			HorizontalAlignment = HorizontalAlignment.Left,
			ColumnDefinitions =
			{
				new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) },
				new ColumnDefinition { Width = GridLength.Auto },
			},
			Children = { SUT, button },
		};
		var raised = 0;
		SUT.IsTextTrimmedChanged += (s, e) =>
		{
			raised++;
			button.Visibility = SUT.IsTextTrimmed ? Visibility.Visible : Visibility.Collapsed;
		};
		await LoadAndSettle(new StackPanel { Children = { natural, grid } });
		var width = natural.ActualWidth;

		var widths = Enumerable.Range(-20, 41).Select(i => Math.Round(width) + i * 3)
			.Concat(Enumerable.Range(-20, 41).Reverse().Select(i => Math.Round(width) + i * 3 + 1));
		foreach (var gridWidth in widths)
		{
			grid.Width = gridWidth;
			await Settle();
			var settled = raised;
			await Settle();
			await Settle();

			var message = $"Grid {gridWidth}, text {width}: trimmed {SUT.IsTextTrimmed}, button {button.Visibility}, events {raised}";
			Assert.AreEqual(settled, raised, "Still changing: " + message);
			Assert.AreEqual(SUT.IsTextTrimmed, button.Visibility == Visibility.Visible, message);
			if (gridWidth >= width + button.Width + 1)
			{
				Assert.IsFalse(SUT.IsTextTrimmed, "Room for the text beside the button: " + message);
			}
			else if (gridWidth <= width - 1)
			{
				Assert.IsTrue(SUT.IsTextTrimmed, "No room for the text: " + message);
			}
		}
	}

	// RichTextBlock keeps its port of WinUI's rule (CRichTextBlock::UpdateIsTextTrimmed): these rows pin it.
	[TestMethod]
	[DataRow("EllipsisOneLine", true)]
	[DataRow("EllipsisMiddleLine", true)]
	[DataRow("EllipsisFits", false)]
	[DataRow("WrapMaxLines2", true)]
	[DataRow("MaxLines1Newlines", true)]
	[DataRow("Height40Ellipsis", true)]
	[DataRow("Height40None", true)]
	[DataRow("NoWrapClip", true)]
	[DataRow("NoWrapNone", false)]
	public async Task When_RichTextBlock_Keeps_Its_Rule(string @case, bool expected)
	{
		var block = Create("", useRun: true);
		var (slotHeight, _) = Configure(block, @case, "Latin", useRun: true);
		var SUT = new RichTextBlock
		{
			FontSize = 14,
			UseLayoutRounding = false,
			TextTrimming = block.TextTrimming,
			TextWrapping = block.TextWrapping,
			MaxLines = block.MaxLines,
			HorizontalAlignment = HorizontalAlignment.Left,
			VerticalAlignment = VerticalAlignment.Top,
		};
		SUT.Blocks.Add(new Paragraph { Inlines = { new Run { Text = ((Run)block.Inlines[0]).Text } } });
		await LoadAndSettle(Slot(SUT, height: slotHeight));

		Assert.AreEqual(expected, SUT.IsTextTrimmed, $"{@case}: desired {SUT.DesiredSize}, render size {SUT.RenderSize}");
	}

	// RichTextBlockOverflow keeps its port too (RichTextBlockOverflow::UpdateIsTextTrimmed).
	[TestMethod]
	[DataRow(true)]
	[DataRow(false)]
	public async Task When_RichTextBlockOverflow_Keeps_Its_Rule(bool overflowCut)
	{
		var master = new RichTextBlock
		{
			FontSize = 14,
			Width = SlotWidth,
			MaxLines = 1,
			TextWrapping = TextWrapping.Wrap,
			TextTrimming = TextTrimming.CharacterEllipsis,
			UseLayoutRounding = false,
		};
		master.Blocks.Add(new Paragraph { Inlines = { new Run { Text = Latin } } });
		var overflow = new RichTextBlockOverflow { Width = SlotWidth, MaxLines = overflowCut ? 1 : 0, UseLayoutRounding = false };
		master.OverflowContentTarget = overflow;
		await LoadAndSettle(new StackPanel { Children = { master, overflow } });

		Assert.AreEqual(overflowCut, overflow.IsTextTrimmed, $"Overflow MaxLines {overflow.MaxLines}: render size {overflow.RenderSize}");
	}
}
