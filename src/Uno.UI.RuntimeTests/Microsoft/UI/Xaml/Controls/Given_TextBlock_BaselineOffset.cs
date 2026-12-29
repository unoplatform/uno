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

	private static (FrameworkElement Hosted, Action Change) CreateMovingBaseline(string hosted, string change, FlowDirection flowDirection)
	{
		var top = new Thickness(0, 20, 0, 0);
		var bottom = new Thickness(0, 0, 0, 20);
		var (from, to) = change == "PaddingUp" ? (bottom, top) : (top, bottom);
		var content = flowDirection == FlowDirection.RightToLeft ? "Hebrew" : "Latin";
		if (hosted == "Rich")
		{
			var rich = CreateRich(flowDirection, ParagraphOf(new Run { Text = TextFor(content) }), from);
			return (rich, () => rich.Padding = to);
		}

		var block = Create(content, flowDirection, useRun: hosted == "Run");
		switch (change)
		{
			case "MaxHeightToBlockLineHeight":
				block.LineHeight = 28;
				block.LineStackingStrategy = LineStackingStrategy.MaxHeight;
				return (block, () => block.LineStackingStrategy = LineStackingStrategy.BlockLineHeight);
			case "BlockLineHeightToMaxHeight":
				block.LineHeight = 28;
				block.LineStackingStrategy = LineStackingStrategy.BlockLineHeight;
				return (block, () => block.LineStackingStrategy = LineStackingStrategy.MaxHeight);
			default:
				block.Padding = from;
				return (block, () => block.Padding = to);
		}
	}

	// A RichTextBlock caches a hosted element's baseline when it formats the line. When the baseline moves and the
	// element's size doesn't, the host still formats the line again, so the hosted text stays on the line's baseline.
	// WinUI keeps the cached line (PageHostedObjectRun::Format caches the baseline; CUIElement::Measure calls
	// OnChildDesiredSizeChanged only on a size change): measured -20 (top to bottom) and +20 (bottom to top) for Run and
	// RichTextBlock content. Its fast path leaves the padding out of a Text block's BaselineOffset (microsoft/microsoft-ui-xaml#13033).
	[TestMethod]
	[PlatformCondition(ConditionMode.Exclude, RuntimeTestPlatforms.WinAppSDK)] // WinUI keeps the line on the hosted element's cached baseline.
	[DataRow("Text", "PaddingDown", FlowDirection.LeftToRight, false)]
	[DataRow("Run", "PaddingDown", FlowDirection.LeftToRight, false)]
	[DataRow("Text", "PaddingUp", FlowDirection.LeftToRight, false)]
	[DataRow("Run", "PaddingUp", FlowDirection.LeftToRight, false)]
	[DataRow("Text", "PaddingDown", FlowDirection.RightToLeft, false)]
	[DataRow("Run", "PaddingUp", FlowDirection.RightToLeft, false)]
	[DataRow("Text", "PaddingDown", FlowDirection.LeftToRight, true)]
	[DataRow("Text", "MaxHeightToBlockLineHeight", FlowDirection.LeftToRight, false)]
	[DataRow("Run", "BlockLineHeightToMaxHeight", FlowDirection.LeftToRight, false)]
	[DataRow("Rich", "PaddingDown", FlowDirection.LeftToRight, false)]
	[DataRow("Rich", "PaddingUp", FlowDirection.LeftToRight, false)]
	public async Task When_Hosted_Baseline_Moves_Without_Resize_Line_Follows(string hosted, string change, FlowDirection flowDirection, bool inOverflow)
	{
		var (element, move) = CreateMovingBaseline(hosted, change, flowDirection);
		var content = TextFor(flowDirection == FlowDirection.RightToLeft ? "Hebrew" : "Latin");
		var paragraph = ParagraphOf(new Run { Text = content + " " }, new InlineUIContainer { Child = element }, new Run { Text = " " + content });
		FrameworkElement host;
		Func<double> lineBaseline;
		FrameworkElement root;
		if (inOverflow)
		{
			// The first paragraph fills the master, so the hosted element's line is the overflow's first.
			var overflow = new RichTextBlockOverflow { FlowDirection = flowDirection, UseLayoutRounding = false, HorizontalAlignment = HorizontalAlignment.Left };
			var master = CreateRich(flowDirection, ParagraphOf(new Run { Text = content }));
			master.Blocks.Add(paragraph);
			master.Height = 20;
			master.OverflowContentTarget = overflow;
			(host, lineBaseline, root) = (overflow, () => overflow.BaselineOffset, new StackPanel { Children = { master, overflow } });
		}
		else
		{
			var rich = CreateRich(flowDirection, paragraph);
			(host, lineBaseline, root) = (rich, () => rich.BaselineOffset, rich);
		}
		await UITestHelper.Load(root);
		await WindowHelper.WaitForIdle();

		// Where the hosted text's baseline is drawn, against the line's.
		double Baseline() => element is RichTextBlock hostedRich ? hostedRich.BaselineOffset : ((TextBlock)element).BaselineOffset;
		double Offset() => element.TransformToVisual(host).TransformPoint(new Point(0, 0)).Y + Baseline() - lineBaseline();
		var sizeBefore = element.DesiredSize;
		var before = Offset();
		var baselineBefore = Baseline();

		move();
		await WindowHelper.WaitForIdle();

		var after = Offset();
		var message = $"{hosted} {change} {flowDirection} overflow={inOverflow}: offset {before} -> {after}, hosted baseline {baselineBefore} -> {Baseline()}, size {sizeBefore} -> {element.DesiredSize}, line baseline {lineBaseline()}";
		Assert.AreNotEqual(baselineBefore, Baseline(), 0.5, message);
		Assert.AreEqual(sizeBefore, element.DesiredSize, message);
		Assert.AreEqual(0, before, 0.5, message);
		Assert.AreEqual(0, after, 0.5, message);
	}

	// The rendered ink agrees: the hosted text's lowest row stays on the host text's lowest row when the padding moves.
	// On WinUI the moved Run is drawn 20 px above the line, and Text with top padding 20 px below it from the start.
	[TestMethod]
	[PlatformSensitive]
	[PlatformCondition(ConditionMode.Exclude, RuntimeTestPlatforms.WinAppSDK)] // WinUI keeps the line on the hosted element's cached baseline.
	[DataRow(false)]
	[DataRow(true)]
	public async Task When_Hosted_Padding_Moves_Text_Ink_Stays_On_The_Line(bool useRun)
	{
		var hosted = new TextBlock
		{
			FontSize = 14,
			Padding = new Thickness(0, 20, 0, 0),
			UseLayoutRounding = false,
			Foreground = new Microsoft.UI.Xaml.Media.SolidColorBrush(Microsoft.UI.Colors.Blue),
		};
		if (useRun)
		{
			hosted.Inlines.Add(new Run { Text = "HH" });
		}
		else
		{
			hosted.Text = "HH";
		}
		var host = CreateRich(FlowDirection.LeftToRight, ParagraphOf(new Run { Text = "HH " }, new InlineUIContainer { Child = hosted }, new Run { Text = " HH" }));
		host.Foreground = new Microsoft.UI.Xaml.Media.SolidColorBrush(Microsoft.UI.Colors.Red);
		var (grid, laidOut) = await TextInkHelper.Show(host);
		var redBefore = TextInkHelper.DrawnY(laidOut, Microsoft.UI.Colors.Red);
		var blueBefore = TextInkHelper.DrawnY(laidOut, Microsoft.UI.Colors.Blue);

		hosted.Padding = new Thickness(0, 0, 0, 20);
		var moved = await TextInkHelper.Capture(grid);
		var red = TextInkHelper.DrawnY(moved, Microsoft.UI.Colors.Red);
		var blue = TextInkHelper.DrawnY(moved, Microsoft.UI.Colors.Blue);

		var message = $"run={useRun}: lowest ink row, hosted (blue) vs host (red): laid out {blueBefore.Bottom} vs {redBefore.Bottom}, moved {blue.Bottom} vs {red.Bottom}";
		Assert.AreEqual(redBefore.Bottom, blueBefore.Bottom, 1, message);
		Assert.AreEqual(red.Bottom, blue.Bottom, 1, message);
	}

	// A collapsed element isn't measured and keeps the baseline of its last layout, but it adds nothing to its line's
	// height once the line is formatted again. The line grows back when the element is shown.
	// WinUI's main branch counts that baseline too, without a Text block's top padding, so the rows that differ there are
	// Uno-only. microsoft/microsoft-ui-xaml#13087 proposes this fix for WinUI.
	[TestMethod]
	[DataRow("Text", 14d, 20d, FlowDirection.LeftToRight, false, false)]
	[DataRow("Empty", 14d, 20d, FlowDirection.LeftToRight, false, false)]
	[DataRow("Rich", 40d, 0d, FlowDirection.LeftToRight, false, false)]
	[DataRow("Text", 14d, 20d, FlowDirection.LeftToRight, true, false)]
	[DataRow("Text", 40d, 0d, FlowDirection.LeftToRight, true, false)]
#if HAS_UNO
	[DataRow("Run", 14d, 20d, FlowDirection.LeftToRight, false, false)]
	[DataRow("Text", 40d, 0d, FlowDirection.LeftToRight, false, false)]
	[DataRow("Text", 40d, 0d, FlowDirection.RightToLeft, false, false)]
	[DataRow("Rich", 14d, 20d, FlowDirection.LeftToRight, false, false)]
	[DataRow("Text", 40d, 0d, FlowDirection.LeftToRight, false, true)]
#endif
	public async Task When_Hosted_Element_Is_Collapsed_Line_Has_No_Extra_Height(string hosted, double fontSize, double top, FlowDirection flowDirection, bool startCollapsed, bool inOverflow)
	{
		var content = flowDirection == FlowDirection.RightToLeft ? "Hebrew" : "Latin";
		FrameworkElement CreateHosted()
		{
			var padding = new Thickness(0, top, 0, 0);
			if (hosted == "Rich")
			{
				var rich = CreateRich(flowDirection, ParagraphOf(new Run { Text = TextFor(content) }), padding);
				rich.FontSize = fontSize;
				return rich;
			}

			var block = Create(hosted == "Empty" ? "Empty" : content, flowDirection, useRun: hosted == "Run", padding);
			block.FontSize = fontSize;
			return block;
		}

		var element = CreateHosted();
		if (startCollapsed)
		{
			element.Visibility = Visibility.Collapsed;
		}
		var first = new Run { Text = TextFor(content) + " " };
		var rich = CreateRich(flowDirection, ParagraphOf(first, new InlineUIContainer { Child = element }, new Run { Text = " " + TextFor(content) }));
		FrameworkElement host = rich;
		var root = new StackPanel { Children = { rich } };
		if (inOverflow)
		{
			// The first paragraph fills the master, so the element's line is the overflow's first.
			var overflow = new RichTextBlockOverflow { FlowDirection = flowDirection, UseLayoutRounding = false, HorizontalAlignment = HorizontalAlignment.Left };
			rich.Blocks.Insert(0, ParagraphOf(new Run { Text = TextFor(content) }));
			rich.MaxLines = 1;
			rich.OverflowContentTarget = overflow;
			root.Children.Add(overflow);
			host = overflow;
		}
		var plain = CreateRich(flowDirection, ParagraphOf(new Run { Text = TextFor(content) }));
		var visible = CreateRich(flowDirection, ParagraphOf(new Run { Text = TextFor(content) + " " }, new InlineUIContainer { Child = CreateHosted() }, new Run { Text = " " + TextFor(content) }));
		root.Children.Add(plain);
		root.Children.Add(visible);
		await UITestHelper.Load(root);

		// Collapsing alone doesn't format the line again, so the text next to the element changes too.
		element.Visibility = Visibility.Collapsed;
		await WindowHelper.WaitForIdle();
		await UITestHelper.WaitForRender();
		first.Text += first.Text;
		await WindowHelper.WaitForIdle();
		await UITestHelper.WaitForRender();
		var collapsedHeight = host.ActualHeight;

		element.Visibility = Visibility.Visible;
		await WindowHelper.WaitForIdle();
		await UITestHelper.WaitForRender();

		var message = $"line height {collapsedHeight} collapsed, {host.ActualHeight} shown; without the element {plain.ActualHeight}, with it {visible.ActualHeight}";
		Assert.IsGreaterThan(plain.ActualHeight + 5, visible.ActualHeight, message);
		Assert.AreEqual(plain.ActualHeight, collapsedHeight, 0.05, message);
		Assert.AreEqual(visible.ActualHeight, host.ActualHeight, 0.05, message);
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
#if HAS_UNO
	[DataRow("Latin", 1, FlowDirection.LeftToRight, false)]
	[DataRow("Hebrew", 2, FlowDirection.RightToLeft, false)]
#endif
	[DataRow("Latin", 1, FlowDirection.LeftToRight, true)]
	[DataRow("Latin", 2, FlowDirection.LeftToRight, true)]
	[DataRow("Hebrew", 2, FlowDirection.RightToLeft, true)]
	public async Task When_BaselineToBaseline_ActualHeight_Is_Laid_Out_Height(string content, int lines, FlowDirection flowDirection, bool useRun)
	{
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
