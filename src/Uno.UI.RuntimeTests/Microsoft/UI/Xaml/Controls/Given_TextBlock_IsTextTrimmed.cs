#nullable enable

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Text;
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
	[PlatformSensitive]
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

	// A block arranged at another width while its measure stays the same keeps its recording (TextVisual), and a Clip
	// line laid out again there draws like the old one (UnicodeText.DrawsLike), so nothing repaints. A cut Clip line is
	// clipped at the text area's end, so a block that cuts at its old or new arranged width must draw as a fresh one at the
	// new width: widened, a cut line shows up to the new end; narrowed from fitting, it is cut. A block that cuts at
	// neither, a plain label or a Clip line that fits, keeps its recording.
	[TestMethod]
	[PlatformSensitive]
	[RequiresScaling(1f)]
	[DataRow("Clip", 170d, 270d, false, FlowDirection.LeftToRight)]
	[DataRow("Clip", 520d, 170d, false, FlowDirection.LeftToRight)]
	[DataRow("Clip", 170d, 270d, true, FlowDirection.LeftToRight)]
	[DataRow("Clip", 520d, 170d, true, FlowDirection.LeftToRight)]
	[DataRow("Clip", 170d, 270d, false, FlowDirection.RightToLeft)]
	[DataRow("Clip", 520d, 170d, false, FlowDirection.RightToLeft)]
	[DataRow("ClipFits", 170d, 270d, false, FlowDirection.LeftToRight)]
	[DataRow("Plain", 170d, 270d, false, FlowDirection.LeftToRight)]
	public async Task When_Clip_Arranged_At_Another_Width_It_Draws_As_A_Fresh_One(string @case, double from, double to, bool bands, FlowDirection flowDirection)
	{
		var rtl = flowDirection == FlowDirection.RightToLeft;
		var text = @case == "Clip" ? LongText(rtl ? "Hebrew" : "Latin") : ShortText("Latin");
		if (bands)
		{
			// Enough lines for the text to be drawn in bands.
			text += string.Concat(Enumerable.Repeat("\nx", 140));
		}

		(TextBlock block, ArrangeWidthPanel panel, Border host) Build(double width)
		{
			var block = Create(text, useRun: false, flowDirection);
			block.TextTrimming = @case == "Plain" ? TextTrimming.None : TextTrimming.Clip;
			block.Foreground = new SolidColorBrush(Microsoft.UI.Colors.Black);
			block.HorizontalAlignment = HorizontalAlignment.Stretch;
			if (bands)
			{
				// Clip ends the layout at the slot's height: short line boxes keep every line in it.
				block.LineStackingStrategy = LineStackingStrategy.BlockLineHeight;
				block.LineHeight = 2;
			}
			var panel = new ArrangeWidthPanel { ArrangeWidth = width, Children = { block } };
			var host = new Border
			{
				Width = 600,
				Height = bands ? 320 : 40,
				Background = new SolidColorBrush(Microsoft.UI.Colors.White),
				HorizontalAlignment = HorizontalAlignment.Left,
				VerticalAlignment = VerticalAlignment.Top,
				Child = panel,
			};
			return (block, panel, host);
		}

		var (SUT, panel, host) = Build(from);
		// A block arranged at the new width from the start, to compare with.
		var (_, _, freshHost) = Build(to);
		await LoadAndSettle(new StackPanel { Children = { host, freshHost } });
		await UITestHelper.WaitForRender();
#if HAS_UNO
		Assert.AreEqual(bands, TextBandHost.Find(SUT.Visual) is not null, "Drawn in bands");
		Assert.AreEqual(from, SUT.RenderSize.Width, 0.5, "Arranged at the panel's width");
		Assert.AreEqual(@case == "Clip" && from < 520, SUT.IsTextTrimmed, "Cut at the old width");
		var draws = 0;
		EventHandler onDrawingFinished = (_, _) => draws++;
		SUT.DrawingFinished += onDrawingFinished;
#endif
		panel.ArrangeWidth = to;
		panel.InvalidateArrange();
		await Settle();
		await UITestHelper.WaitForRender();
#if HAS_UNO
		SUT.DrawingFinished -= onDrawingFinished;
		Assert.AreEqual(to, SUT.RenderSize.Width, 0.5, "Arranged at the panel's new width");
		Assert.AreEqual(@case == "Clip", SUT.IsTextTrimmed, "Cut at the new width");
		if (@case != "Clip")
		{
			Assert.AreEqual(0, draws, "A block that cuts at neither width keeps its recording");
		}
#endif

		var ink = await Ink(host);
		var freshInk = await Ink(freshHost);
		var message = $"{@case} {flowDirection}{(bands ? " bands" : "")} {from} to {to}: ink {ink.Left:0.#}..{ink.Right:0.#}, a fresh block's {freshInk.Left:0.#}..{freshInk.Right:0.#}";
		Assert.AreEqual(freshInk.Left, ink.Left, 2, message);
		Assert.AreEqual(freshInk.Right, ink.Right, 2, message);
	}

	// A block measured again at another width gets a Clip layout that draws like the old one (UnicodeText.DrawsLike), so
	// nothing repaints, and the measure forgets the width the kept recording was cut at. Widened until the line fits, it
	// must still draw as a fresh one: the whole line, not the old cut. Narrowed, or cut at both widths, it is cut at the new
	// end. A block that cuts at neither width keeps its recording.
	[TestMethod]
	[PlatformSensitive]
	[RequiresScaling(1f)]
	[DataRow("Clip", 170d, 560d, HorizontalAlignment.Stretch, false, FlowDirection.LeftToRight)]
	[DataRow("Clip", 170d, 560d, HorizontalAlignment.Left, false, FlowDirection.LeftToRight)]
	[DataRow("Clip", 560d, 170d, HorizontalAlignment.Stretch, false, FlowDirection.LeftToRight)]
	[DataRow("Clip", 170d, 270d, HorizontalAlignment.Left, false, FlowDirection.LeftToRight)]
	[DataRow("Clip", 170d, 560d, HorizontalAlignment.Stretch, true, FlowDirection.LeftToRight)]
	[DataRow("Clip", 170d, 560d, HorizontalAlignment.Left, false, FlowDirection.RightToLeft)]
	[DataRow("ClipFits", 170d, 270d, HorizontalAlignment.Stretch, false, FlowDirection.LeftToRight)]
	[DataRow("Plain", 170d, 270d, HorizontalAlignment.Stretch, false, FlowDirection.LeftToRight)]
	public async Task When_Clip_Measured_At_Another_Width_It_Draws_As_A_Fresh_One(string @case, double from, double to, HorizontalAlignment alignment, bool bands, FlowDirection flowDirection)
	{
		var rtl = flowDirection == FlowDirection.RightToLeft;
		var text = @case == "Clip" ? LongText(rtl ? "Hebrew" : "Latin") : ShortText("Latin");
		if (bands)
		{
			// Enough lines for the text to be drawn in bands.
			text += string.Concat(Enumerable.Repeat("\nx", 140));
		}

		(TextBlock block, Border slot, Border host) Build(double width)
		{
			var block = Create(text, useRun: false, flowDirection);
			block.TextTrimming = @case == "Plain" ? TextTrimming.None : TextTrimming.Clip;
			block.Foreground = new SolidColorBrush(Microsoft.UI.Colors.Black);
			block.HorizontalAlignment = alignment;
			if (bands)
			{
				// Clip ends the layout at the slot's height: short line boxes keep every line in it.
				block.LineStackingStrategy = LineStackingStrategy.BlockLineHeight;
				block.LineHeight = 2;
			}
			var slot = new Border { Width = width, HorizontalAlignment = HorizontalAlignment.Left, Child = block };
			var host = new Border
			{
				Width = 600,
				Height = bands ? 320 : 40,
				Background = new SolidColorBrush(Microsoft.UI.Colors.White),
				HorizontalAlignment = HorizontalAlignment.Left,
				VerticalAlignment = VerticalAlignment.Top,
				Child = slot,
			};
			return (block, slot, host);
		}

		var (SUT, slot, host) = Build(from);
		// A block measured at the new width from the start, to compare with.
		var (_, _, freshHost) = Build(to);
		await LoadAndSettle(new StackPanel { Children = { host, freshHost } });
		await UITestHelper.WaitForRender();
#if HAS_UNO
		Assert.AreEqual(bands, TextBandHost.Find(SUT.Visual) is not null, "Drawn in bands");
		Assert.AreEqual(@case == "Clip" && from < 520, SUT.IsTextTrimmed, "Cut at the old width");
		var draws = 0;
		EventHandler onDrawingFinished = (_, _) => draws++;
		SUT.DrawingFinished += onDrawingFinished;
#endif
		slot.Width = to;
		await Settle();
		await UITestHelper.WaitForRender();
#if HAS_UNO
		SUT.DrawingFinished -= onDrawingFinished;
		Assert.AreEqual(@case == "Clip" && to < 520, SUT.IsTextTrimmed, "Cut at the new width");
		if (@case != "Clip")
		{
			Assert.AreEqual(0, draws, "A block that cuts at neither width keeps its recording");
		}
#endif

		var ink = await Ink(host);
		var freshInk = await Ink(freshHost);
		var message = $"{@case} {alignment} {flowDirection}{(bands ? " bands" : "")} {from} to {to}: ink {ink.Left:0.#}..{ink.Right:0.#}, a fresh block's {freshInk.Left:0.#}..{freshInk.Right:0.#}";
		Assert.AreEqual(freshInk.Left, ink.Left, 2, message);
		Assert.AreEqual(freshInk.Right, ink.Right, 2, message);
	}

	// Measures its child 120 wide and arranges it at ArrangeWidth: an arrange at another width without a new measure.
	private sealed partial class ArrangeWidthPanel : Panel
	{
		public double ArrangeWidth { get; set; }

		protected override Size MeasureOverride(Size availableSize)
		{
			var height = 0d;
			foreach (var child in Children)
			{
				child.Measure(new Size(SlotWidth, availableSize.Height));
				height = Math.Max(height, child.DesiredSize.Height);
			}
			return new Size(SlotWidth, height);
		}

		protected override Size ArrangeOverride(Size finalSize)
		{
			foreach (var child in Children)
			{
				child.Arrange(new Rect(0, 0, ArrangeWidth, finalSize.Height));
			}
			return finalSize;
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
		Assert.IsNotNull(picked, $"No label's width is within 0.1 to 0.4 px past a whole pixel: {string.Join(", ", probes.Select(p => p.ActualWidth))}");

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
		Assert.IsNotNull(picked, $"No label's width is within 0.1 to 0.4 physical pixels past a whole one at {scale}: {string.Join(", ", probes.Select(p => p.ParsedText.WidestLineWidth))}");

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

	// Text past the height that is costly to shape (letters with hundreds of combining marks each) leaves the visible lines as
	// they are with plain text there. MaxLines drops nothing from the three lines, so nothing is trimmed, as on WinUI.
	[TestMethod]
	public async Task When_Text_Below_The_Height_Is_Costly_To_Shape_The_Visible_Lines_Stay()
	{
		var marks = new StringBuilder();
		for (var cluster = 0; cluster < 20; cluster++)
		{
			marks.Append((char)('a' + cluster));
			for (var i = 0; i < 500; i++)
			{
				// Marks the default font has: a fallback font can give one a width, and the line then wraps.
				marks.Append((char)(0x0300 + i % 5));
			}
		}

		TextBlock MakeBlock(string lastLine)
		{
			var block = Create("", useRun: true);
			block.Inlines.Clear();
			block.MaxWidth = 200;
			block.TextWrapping = TextWrapping.Wrap;
			(block.LineHeight, block.LineStackingStrategy) = (20, LineStackingStrategy.BlockLineHeight);
			block.MaxLines = 3;
			block.Height = 20;
			block.Inlines.Add(new Run { Text = "first" });
			block.Inlines.Add(new LineBreak());
			block.Inlines.Add(new Run { Text = "second" });
			block.Inlines.Add(new LineBreak());
			block.Inlines.Add(new Run { Text = lastLine });
			return block;
		}

		var marksBelow = MakeBlock(marks.ToString());
		var textBelow = MakeBlock("third");
		var stopwatch = Stopwatch.StartNew();
		await LoadAndSettle(new StackPanel { Orientation = Orientation.Horizontal, Children = { marksBelow, textBelow } });
		var loadTime = stopwatch.Elapsed;

		// Offset 2 is before "f" of "first", 11 before "s" of "second".
		Rect RectOf(TextBlock block, int offset)
#if HAS_UNO
			=> block.ParsedText.GetRectForIndex(offset == 2 ? 0 : block.Text.IndexOf("second", StringComparison.Ordinal));
#else
			=> block.ContentStart.GetPositionAtOffset(offset, LogicalDirection.Forward).GetCharacterRect(LogicalDirection.Forward);
#endif
		var marksFirst = RectOf(marksBelow, 2);
		var textFirst = RectOf(textBelow, 2);
		var marksSecond = RectOf(marksBelow, 11);
		var textSecond = RectOf(textBelow, 11);

		var message = $"Loaded in {loadTime.TotalMilliseconds:0} ms. Marks below: desired {marksBelow.DesiredSize}, actual {marksBelow.ActualWidth} x {marksBelow.ActualHeight}, "
			+ $"IsTextTrimmed {marksBelow.IsTextTrimmed}, first {marksFirst}, second {marksSecond}. Text below: desired {textBelow.DesiredSize}, "
			+ $"actual {textBelow.ActualWidth} x {textBelow.ActualHeight}, IsTextTrimmed {textBelow.IsTextTrimmed}, first {textFirst}, second {textSecond}";
		Console.WriteLine(message);

		Assert.IsTrue(textBelow.DesiredSize.Width > 0, "The lines above the height are laid out. " + message);
		Assert.AreEqual(textBelow.DesiredSize.Width, marksBelow.DesiredSize.Width, 0.01, "The marks below the height leave the visible lines as they are. " + message);
		Assert.AreEqual(0, marksFirst.Y, 0.01, "The first line's y. " + message);
		Assert.AreEqual(20, marksSecond.Y, 0.01, "The second line's y. " + message);
		Assert.AreEqual(textFirst.Y, marksFirst.Y, 0.01, "The first line is where it is with plain text. " + message);
		Assert.AreEqual(textSecond.Y, marksSecond.Y, 0.01, "The second line is where it is with plain text. " + message);
		Assert.AreEqual(20, marksFirst.Height, 0.01, "The first line's height. " + message);
		Assert.AreEqual(textFirst.Height, marksFirst.Height, 0.01, "The first line has its height. " + message);
		Assert.AreEqual(textSecond.Height, marksSecond.Height, 0.01, "The second line has its height. " + message);
		Assert.IsFalse(textBelow.IsTextTrimmed, "MaxLines drops nothing from three lines. " + message);
		Assert.IsFalse(marksBelow.IsTextTrimmed, "MaxLines drops nothing from three lines, whatever they hold. " + message);
	}

	// Measures its child at MeasureWidth (or in the room it's given) and arranges it at ArrangeWidth, as a parent with less
	// or more room than the child was measured in does.
	private sealed partial class ArrangeAtPanel : Panel
	{
		public double MeasureWidth { get; set; } = double.PositiveInfinity;

		public double ArrangeWidth { get; set; }

		protected override Size MeasureOverride(Size availableSize)
		{
			Children[0].Measure(new Size(Math.Min(availableSize.Width, MeasureWidth), availableSize.Height));
			return new Size(ArrangeWidth, Children[0].DesiredSize.Height);
		}

		protected override Size ArrangeOverride(Size finalSize)
		{
			Children[0].Arrange(new Rect(0, 0, ArrangeWidth, Children[0].DesiredSize.Height));
			return finalSize;
		}
	}

	// MaxLines counts lines at the measure width, as WinUI's Text layout does (CTextBlock::MeasureOverride); a hidden line wider
	// than the visible ones isn't trimmed text. WinUI's block layout never reports MaxLines drops (microsoft/microsoft-ui-xaml#13098).
	[TestMethod]
	[DataRow("LettersBelowHeight", false, false)]
	[DataRow("LettersBelowHeight", true, false)]
	[DataRow("WordsBelowHeight", false, true)]
	[DataRow("WordsBelowHeight", true, true)]
	[DataRow("ArrangedNarrower", false, false)]
	[DataRow("ArrangedNarrower", true, false)]
	[DataRow("ArrangedWider", false, false)]
	[DataRow("ArrangedWider", true, false)]
	[DataRow("MeasuredNarrow", false, true)]
	[DataRow("MeasuredNarrow", true, true)]
	[DataRow("HeightOnly", false, false)]
	[DataRow("HeightOnly", true, false)]
	public async Task When_MaxLines_Counted_At_The_Measured_Width(string @case, bool useRun, bool expected)
	{
#if !HAS_UNO
		if (useRun && expected)
		{
			return;
		}
#endif
		var last = @case == "WordsBelowHeight" ? "third line with words enough to wrap twice at two hundred" : "abcdefghijklmnopqrst";
		var SUT = Create("", useRun);
		if (useRun)
		{
			SUT.Inlines.Clear();
			SUT.Inlines.Add(new Run { Text = "first" });
			SUT.Inlines.Add(new LineBreak());
			SUT.Inlines.Add(new Run { Text = "second" });
			SUT.Inlines.Add(new LineBreak());
			SUT.Inlines.Add(new Run { Text = last });
		}
		else
		{
			SUT.Text = "first\nsecond\n" + last;
		}
		SUT.MaxWidth = 200;
		SUT.TextWrapping = TextWrapping.Wrap;
		(SUT.LineHeight, SUT.LineStackingStrategy) = (20, LineStackingStrategy.BlockLineHeight);
		SUT.MaxLines = @case == "HeightOnly" ? 0 : 3;
		if (@case is "LettersBelowHeight" or "WordsBelowHeight" or "HeightOnly" or "ArrangedWider")
		{
			SUT.Height = 20;
		}

		FrameworkElement host = SUT;
		if (@case == "ArrangedNarrower")
		{
			host = new ArrangeAtPanel { ArrangeWidth = 40, HorizontalAlignment = HorizontalAlignment.Left, Children = { SUT } };
		}
		else if (@case == "ArrangedWider")
		{
			// Measured where the letters wrap, so MaxLines drops a line there; stretched to where they fit on one line.
			SUT.HorizontalAlignment = HorizontalAlignment.Stretch;
			host = new ArrangeAtPanel { MeasureWidth = 100, ArrangeWidth = 180, HorizontalAlignment = HorizontalAlignment.Left, Children = { SUT } };
		}
		else if (@case == "MeasuredNarrow")
		{
			host = new Grid { HorizontalAlignment = HorizontalAlignment.Left, ColumnDefinitions = { new ColumnDefinition { Width = new GridLength(40) } }, Children = { SUT } };
		}
		await LoadAndSettle(host);

		var message = $"{@case} {(useRun ? "Run" : "Text")}: desired {SUT.DesiredSize}, actual {SUT.ActualWidth} x {SUT.ActualHeight}, render size {SUT.RenderSize}";
		Assert.AreEqual(expected, SUT.IsTextTrimmed, message);
		if (@case == "ArrangedNarrower")
		{
			Assert.AreEqual(SUT.DesiredSize.Width, SUT.RenderSize.Width, 0.01, "Arranged at its desired width: " + message);
		}
		else if (@case == "ArrangedWider")
		{
			Assert.AreEqual(180, SUT.RenderSize.Width, 0.01, "Arranged wider than measured: " + message);
		}
	}

#if HAS_UNO
	// A block measured at one width and arranged at another may keep its measured layout only where a block laid out at the
	// arranged width shows the same lines; arranged narrower, IsTextTrimmed keeps the measure's MaxLines count, as on WinUI.
	[TestMethod]
	[DataRow(TextTrimming.None)]
	[DataRow(TextTrimming.CharacterEllipsis)]
	[DataRow(TextTrimming.WordEllipsis)]
	[DataRow(TextTrimming.Clip)]
	public async Task When_Arranged_At_Another_Width_It_Shows_What_A_Fresh_Layout_Shows(TextTrimming trimming)
	{
		var texts = new (string name, Func<Inline[]> inlines)[]
		{
			("tall hidden line", () => [new Run { Text = "first" }, new LineBreak(), new Run { Text = "x " }, new Run { Text = "BIG", FontSize = 40 }]),
			("wide hidden line", () => [new Run { Text = "first" }, new LineBreak(), new Run { Text = "second" }, new LineBreak(), new Run { Text = "abcdefghijklmnopqrst" }]),
			("hidden line wraps", () => [new Run { Text = "first" }, new LineBreak(), new Run { Text = "second" }, new LineBreak(), new Run { Text = "third line with words enough to wrap twice at two hundred" }]),
			("mixed sizes", () => [new Run { Text = "small " }, new Run { Text = "Large", FontSize = 30 }, new Run { Text = " small words again and again and again here" }]),
		};
		TextBlock Make(Func<Inline[]> inlines, double height, int maxLines, double maxWidth)
		{
			var block = new TextBlock
			{
				FontSize = 14,
				UseLayoutRounding = false,
				HorizontalAlignment = HorizontalAlignment.Stretch,
				VerticalAlignment = VerticalAlignment.Top,
				TextWrapping = TextWrapping.Wrap,
				TextTrimming = trimming,
				MaxWidth = maxWidth,
				MaxLines = maxLines,
				Height = height,
			};
			foreach (var inline in inlines())
			{
				block.Inlines.Add(inline);
			}
			return block;
		}

		var cases = new List<(string name, Func<Inline[]> inlines, double height, int maxLines, TextBlock block, ArrangeAtPanel host)>();
		var blocks = new StackPanel();
		foreach (var (name, inlines) in texts)
		{
			foreach (var height in new[] { double.NaN, 20, 45 })
			{
				foreach (var maxLines in new[] { 0, 3 })
				{
					var block = Make(inlines, height, maxLines, 200);
					var host = new ArrangeAtPanel { ArrangeWidth = 200, HorizontalAlignment = HorizontalAlignment.Left, Children = { block } };
					cases.Add(($"{name}, height {height}, MaxLines {maxLines}", inlines, height, maxLines, block, host));
					blocks.Children.Add(host);
				}
			}
		}
		var twins = new StackPanel();
		await LoadAndSettle(new StackPanel { Children = { blocks, twins } });

		static string Lines(TextBlock block)
			=> string.Join(" | ", Enumerable.Range(0, block.ParsedText.VisualLineCount).Select(i => block.ParsedText.GetVisualLine(i)).Select(l => $"{l.Start}+{l.Length}"));

		var desired = cases.Select(c => c.block.DesiredSize.Width).ToArray();
		var mismatches = new List<string>();
		var trimmedAtMeasureWidth = new bool?[cases.Count];
		// Arranged at 200 first, so that the IsTextTrimmed MaxLines keeps there is known before the narrower widths. Then measured
		// at 140 and arranged wider, where a fresh layout decides it. Clip keeps its measured lines wider (ParagraphNode::ArrangeCore).
		var steps = new List<(double measure, Func<int, double> arrange)>
		{
			(200, _ => 200), (200, i => desired[i]), (200, i => Math.Min(200, desired[i] + 1)), (200, i => (desired[i] + 200) / 2),
		};
		if (trimming != TextTrimming.Clip)
		{
			steps.Add((140, _ => 146));
			steps.Add((140, _ => 180));
		}
		foreach (var (measure, arrange) in steps)
		{
			for (var i = 0; i < cases.Count; i++)
			{
				if (cases[i].host.MeasureWidth != measure)
				{
					cases[i].host.MeasureWidth = measure;
					cases[i].host.InvalidateMeasure();
				}
				cases[i].host.ArrangeWidth = arrange(i);
				cases[i].host.InvalidateArrange();
			}
			await Settle();

			twins.Children.Clear();
			var fresh = new TextBlock[cases.Count];
			for (var i = 0; i < cases.Count; i++)
			{
				fresh[i] = Make(cases[i].inlines, cases[i].height, cases[i].maxLines, 200);
				twins.Children.Add(new Border { Width = cases[i].block.RenderSize.Width, UseLayoutRounding = false, HorizontalAlignment = HorizontalAlignment.Left, Child = fresh[i] });
			}
			await Settle();

			for (var i = 0; i < cases.Count; i++)
			{
				var (block, twin) = (cases[i].block, fresh[i]);
				trimmedAtMeasureWidth[i] ??= twin.IsTextTrimmed;
				var expectedTrimmed = trimming == TextTrimming.None && cases[i].maxLines > 0 && measure == 200 ? trimmedAtMeasureWidth[i]!.Value : twin.IsTextTrimmed;
				if (Lines(block) != Lines(twin) || block.IsTextTrimmed != expectedTrimmed)
				{
					mismatches.Add($"{cases[i].name} measured at {measure}, arranged at {block.RenderSize.Width:0.##} (desired {block.DesiredSize.Width:0.##}): lines {Lines(block)}, trimmed {block.IsTextTrimmed}; "
						+ $"laid out there: lines {Lines(twin)}, trimmed {twin.IsTextTrimmed} (expected {expectedTrimmed})");
				}
			}
		}

		Assert.IsEmpty(mismatches, $"{trimming}: " + string.Join(" ;; ", mismatches));
	}
#endif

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
