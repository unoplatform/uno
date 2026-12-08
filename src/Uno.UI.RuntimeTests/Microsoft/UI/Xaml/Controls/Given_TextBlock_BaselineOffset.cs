#nullable enable

using System;
using System.Threading.Tasks;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Documents;
using Uno.UI.RuntimeTests.Helpers;
using Windows.Foundation;
using static Private.Infrastructure.TestServices;

namespace Uno.UI.RuntimeTests.Tests.Windows_UI_Xaml_Controls;

// TextBlock.BaselineOffset is measured from the top of the control, so it counts the top padding. WinUI's block layout
// (inline content, a non-default CharacterSpacing or Clip trimming) does so; its DirectWrite fast path (Text otherwise)
// reports the content box's baseline. Uno lays out every TextBlock the same way and takes the block layout's value.
[TestClass]
[RunsOnUIThread]
public class Given_TextBlock_BaselineOffset
{
	private static string TextFor(string content) => content switch
	{
		"Hebrew" => "אב",
		"Arabic" => "أب",
		"Mixed" => "Ag אב",
		"Empty" => "",
		_ => "Ag",
	};

	// What puts a block on WinUI's DirectWrite fast path (CTextBlock::ResolveTextMode): Text content with no opt-out set.
	private static bool IsWinUIFastPath(bool useRun, string setup) => !useRun && setup == "";

	private static TextBlock Create(string content, FlowDirection flowDirection, bool useRun, Thickness padding = default, string setup = "")
	{
		var block = new TextBlock
		{
			FontSize = 14,
			FlowDirection = flowDirection,
			Padding = padding,
			UseLayoutRounding = false,
			HorizontalAlignment = HorizontalAlignment.Left,
			VerticalAlignment = VerticalAlignment.Top,
		};
		switch (setup)
		{
			case "Spacing":
				block.CharacterSpacing = 50;
				break;
			case "Clip":
				block.TextTrimming = TextTrimming.Clip;
				break;
		}
		if (useRun)
		{
			block.Inlines.Add(new Run { Text = TextFor(content) });
		}
		else
		{
			block.Text = TextFor(content);
		}
		return block;
	}

	private static RichTextBlock CreateRich(FlowDirection flowDirection, Paragraph paragraph, Thickness padding = default)
		=> new()
		{
			FontSize = 14,
			FlowDirection = flowDirection,
			Padding = padding,
			UseLayoutRounding = false,
			HorizontalAlignment = HorizontalAlignment.Left,
			VerticalAlignment = VerticalAlignment.Top,
			Blocks = { paragraph },
		};

	private static Paragraph ParagraphOf(params Inline[] inlines)
	{
		var paragraph = new Paragraph();
		foreach (var inline in inlines)
		{
			paragraph.Inlines.Add(inline);
		}
		return paragraph;
	}

	[TestMethod]
	[DataRow("Latin", 20, FlowDirection.LeftToRight, false, "")]
	[DataRow("Latin", 20, FlowDirection.LeftToRight, true, "")]
	[DataRow("Latin", 20, FlowDirection.LeftToRight, false, "Spacing")]
	[DataRow("Latin", 20, FlowDirection.LeftToRight, false, "Clip")]
	[DataRow("Empty", 7, FlowDirection.LeftToRight, false, "")]
	[DataRow("Empty", 7, FlowDirection.LeftToRight, true, "")]
	[DataRow("Latin", 0, FlowDirection.LeftToRight, false, "")]
	[DataRow("Latin", 0, FlowDirection.LeftToRight, true, "")]
	[DataRow("Hebrew", 20, FlowDirection.RightToLeft, false, "")]
	[DataRow("Hebrew", 20, FlowDirection.RightToLeft, true, "")]
	[DataRow("Arabic", 20, FlowDirection.RightToLeft, false, "")]
	[DataRow("Mixed", 20, FlowDirection.RightToLeft, false, "")]
	public async Task When_BaselineOffset_Includes_Padding(string content, double top, FlowDirection flowDirection, bool useRun, string setup)
	{
		var SUT = Create(content, flowDirection, useRun, new Thickness(3, top, 0, 5), setup);
		var unpadded = Create(content, flowDirection, useRun, setup: setup);
		await UITestHelper.Load(new StackPanel { Children = { SUT, unpadded } });

		var expected = unpadded.BaselineOffset + top;
#if !HAS_UNO
		// WinUI's fast path reports the content box's baseline (CTextBlock::GetBaselineOffset, DWrite branch).
		if (IsWinUIFastPath(useRun, setup))
		{
			expected = unpadded.BaselineOffset;
		}
#endif
		var message = $"{content} {flowDirection} run={useRun} {setup}: baseline {SUT.BaselineOffset}, unpadded {unpadded.BaselineOffset}";
		Assert.IsGreaterThan(0, unpadded.BaselineOffset, message);
		Assert.AreEqual(expected, SUT.BaselineOffset, 0.01, message);
	}

	// A TextBlock hosted in an InlineUIContainer stacks on the line by its BaselineOffset. Its top stays at the line's
	// top, and its text sits on the line's baseline: with top padding, the line's ascent grows, so the line's baseline
	// (the host's BaselineOffset and the other text on the line) moves down by the padding.
	[TestMethod]
	[DataRow(FlowDirection.LeftToRight, "Latin", false, "")]
	[DataRow(FlowDirection.LeftToRight, "Latin", true, "")]
	[DataRow(FlowDirection.LeftToRight, "Latin", false, "Spacing")]
	[DataRow(FlowDirection.RightToLeft, "Hebrew", false, "")]
	[DataRow(FlowDirection.RightToLeft, "Hebrew", true, "")]
	public async Task When_TextBlock_In_InlineUIContainer_With_Padding_Aligns_Text_Baseline(FlowDirection flowDirection, string content, bool useRun, string setup)
	{
		const double top = 20;
		var hosted = Create(content, flowDirection, useRun, new Thickness(0, top, 0, 0), setup);
		var reference = Create(content, flowDirection, useRun, setup: setup);
		var rich = CreateRich(flowDirection, ParagraphOf(new Run { Text = TextFor(content) + " " }, new InlineUIContainer { Child = hosted }));
		var plain = CreateRich(flowDirection, ParagraphOf(new Run { Text = TextFor(content) + " " }));
		await UITestHelper.Load(new StackPanel { Children = { rich, plain, reference } });
		await WindowHelper.WaitForIdle();

		var hostedTop = hosted.TransformToVisual(rich).TransformPoint(new Point(0, 0)).Y;
		var textBaseline = hostedTop + top + reference.BaselineOffset;
		var lineBaseline = plain.BaselineOffset + top;
		var textOffset = 0d;
#if !HAS_UNO
		// WinUI's fast path aligns the block's content box: the line keeps its baseline and the text sits a padding lower.
		if (IsWinUIFastPath(useRun, setup))
		{
			lineBaseline = plain.BaselineOffset;
			textOffset = top;
		}
#endif
		var message = $"{content} {flowDirection} run={useRun} {setup}: hosted top {hostedTop}, text baseline {textBaseline}, line baseline {rich.BaselineOffset}, without the block {plain.BaselineOffset}";
		Assert.AreEqual(0, hostedTop, 0.5, message);
		Assert.AreEqual(lineBaseline, rich.BaselineOffset, 0.5, message);
		Assert.AreEqual(rich.BaselineOffset + textOffset, textBaseline, 0.5, message);
	}

	// The value follows a padding change after layout, and so does the host line (the hosted block's new desired size
	// reformats it).
	[TestMethod]
	[DataRow(false)]
	[DataRow(true)]
	public async Task When_Padding_Changes_After_Layout_BaselineOffset_Follows(bool useRun)
	{
		const double top = 20;
		var hosted = Create("Latin", FlowDirection.LeftToRight, useRun);
		var rich = CreateRich(FlowDirection.LeftToRight, ParagraphOf(new Run { Text = "Ag " }, new InlineUIContainer { Child = hosted }));
		var plain = CreateRich(FlowDirection.LeftToRight, ParagraphOf(new Run { Text = "Ag " }));
		await UITestHelper.Load(new StackPanel { Children = { rich, plain } });
		var before = hosted.BaselineOffset;

		hosted.Padding = new Thickness(0, top, 0, 0);
		await WindowHelper.WaitForIdle();

		var added = top;
#if !HAS_UNO
		// On WinAppSDK, WaitForIdle can return before the next layout pass, and until then the block-layout getter reads 0.
		await UITestHelper.WaitForRender();
		if (IsWinUIFastPath(useRun, ""))
		{
			added = 0;
		}
#endif
		var message = $"run={useRun}: before {before}, after {hosted.BaselineOffset}, line baseline {rich.BaselineOffset}, without the block {plain.BaselineOffset}";
		Assert.AreEqual(before + added, hosted.BaselineOffset, 0.01, message);
		Assert.AreEqual(plain.BaselineOffset + added, rich.BaselineOffset, 0.5, message);
	}

	// RichTextBlock keeps its own getter, a port of WinUI's: it counts the top padding.
	[TestMethod]
	[DataRow(FlowDirection.LeftToRight, "Latin")]
	[DataRow(FlowDirection.RightToLeft, "Hebrew")]
	public async Task When_RichTextBlock_BaselineOffset_Unchanged(FlowDirection flowDirection, string content)
	{
		var SUT = CreateRich(flowDirection, ParagraphOf(new Run { Text = TextFor(content) }), new Thickness(3, 20, 0, 5));
		var unpadded = CreateRich(flowDirection, ParagraphOf(new Run { Text = TextFor(content) }));
		var block = Create(content, flowDirection, useRun: true);
		await UITestHelper.Load(new StackPanel { Children = { SUT, unpadded, block } });

		var message = $"{content} {flowDirection}: baseline {SUT.BaselineOffset}, unpadded {unpadded.BaselineOffset}, TextBlock {block.BaselineOffset}";
		Assert.AreEqual(unpadded.BaselineOffset + 20, SUT.BaselineOffset, 0.01, message);
		Assert.AreEqual(block.BaselineOffset, unpadded.BaselineOffset, 0.5, message);
	}

	// A regression guard: under BaselineToBaseline the actual height is the laid-out height, the desired and rendered
	// one. WinUI's fast path reports LineHeight × lines instead (microsoft/microsoft-ui-xaml#13034), so those rows are
	// Uno-only.
	[TestMethod]
	[DataRow("Latin", 1, FlowDirection.LeftToRight, false)]
	[DataRow("Latin", 1, FlowDirection.LeftToRight, true)]
	[DataRow("Latin", 2, FlowDirection.LeftToRight, true)]
	[DataRow("Hebrew", 2, FlowDirection.RightToLeft, false)]
	[DataRow("Hebrew", 2, FlowDirection.RightToLeft, true)]
	public async Task When_BaselineToBaseline_ActualHeight_Is_Laid_Out_Height(string content, int lines, FlowDirection flowDirection, bool useRun)
	{
#if !HAS_UNO
		if (IsWinUIFastPath(useRun, ""))
		{
			Assert.Inconclusive("WinUI's fast path reports LineHeight × lines (microsoft/microsoft-ui-xaml#13034).");
		}
#endif
		var SUT = Create(content, flowDirection, useRun);
		SUT.LineHeight = 28;
		SUT.LineStackingStrategy = LineStackingStrategy.BaselineToBaseline;
		if (lines > 1)
		{
			if (useRun)
			{
				SUT.Inlines.Add(new LineBreak());
				SUT.Inlines.Add(new Run { Text = TextFor(content) });
			}
			else
			{
				SUT.Text += "\n" + TextFor(content);
			}
		}
		await UITestHelper.Load(SUT);

		var message = $"{content} {lines} {flowDirection} run={useRun}: actual {SUT.ActualHeight}, desired {SUT.DesiredSize.Height}, render {SUT.RenderSize.Height}";
		Assert.AreEqual(SUT.DesiredSize.Height, SUT.ActualHeight, 0.01, message);
		Assert.AreEqual(SUT.RenderSize.Height, SUT.ActualHeight, 0.01, message);
	}
}
