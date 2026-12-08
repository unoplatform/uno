#nullable enable

using System;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.UI;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Documents;
using Microsoft.UI.Xaml.Media;
using Uno.UI.RuntimeTests.Helpers;
using Windows.Foundation;
using static Private.Infrastructure.TestServices;

namespace Uno.UI.RuntimeTests.Tests.Windows_UI_Xaml_Controls;

// A wrapped TextBlock in a slot too short for its text. Without trimming the layout keeps the line the slot cuts through
// (a line is kept while its top is within the slot) and the element clips it; with trimming (an ellipsis or Clip) only
// the whole lines that fit are kept. MUX Reference ParagraphNode.cpp, ParagraphNode::MeasureCore.
[TestClass]
[RunsOnUIThread]
public class Given_TextBlock_ShortSlot
{
	private const string Latin = "The quick brown fox jumps over the lazy dog again and again";
	private const string Hebrew = "השועל החום הזריז קופץ מעל הכלב העצלן שוב ושוב ושוב ושוב";
	private const string Arabic = "الثعلب البني السريع يقفز فوق الكلب الكسول مرة بعد مرة بعد مرة";
	private const string Mixed = "The quick brown fox קופץ מעל הכלב העצלן again and again";

	private static string TextFor(string content) => content switch
	{
		"Hebrew" => Hebrew,
		"Arabic" => Arabic,
		"Mixed" => Mixed,
		_ => Latin,
	};

	private static TextBlock Create(string content, FlowDirection flowDirection, bool useRun, TextTrimming trimming = TextTrimming.None, string setup = "")
	{
		var block = new TextBlock
		{
			FontSize = 14,
			TextWrapping = TextWrapping.Wrap,
			TextTrimming = trimming,
			FlowDirection = flowDirection,
			UseLayoutRounding = false,
			HorizontalAlignment = HorizontalAlignment.Left,
			VerticalAlignment = VerticalAlignment.Top,
		};
		if (useRun)
		{
			block.Inlines.Add(new Run { Text = TextFor(content) });
		}
		else
		{
			block.Text = TextFor(content);
		}
		switch (setup)
		{
			case "Padding":
				block.Padding = new Thickness(4);
				break;
			case "Block30":
				(block.LineHeight, block.LineStackingStrategy) = (30, LineStackingStrategy.BlockLineHeight);
				break;
			case "Max30":
				(block.LineHeight, block.LineStackingStrategy) = (30, LineStackingStrategy.MaxHeight);
				break;
			case "B2B30":
				(block.LineHeight, block.LineStackingStrategy) = (30, LineStackingStrategy.BaselineToBaseline);
				break;
			case "Boundary":
				// Lines 20 px high: a 40 px slot ends exactly where the third line starts.
				(block.LineHeight, block.LineStackingStrategy) = (20, LineStackingStrategy.BlockLineHeight);
				break;
		}
		return block;
	}

	private static Grid Slot(TextBlock block, double height = double.NaN)
		=> new Grid { Width = 120, Height = height, UseLayoutRounding = false, HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top, Children = { block } };

	// The same block cut to its first 1, 2, … lines by MaxLines, in a slot with no height limit; the last is the whole text.
	private static TextBlock[] Prefixes(string content, FlowDirection flowDirection, bool useRun, string setup)
		=> Enumerable.Range(1, 8).Select(lines =>
		{
			var block = Create(content, flowDirection, useRun, setup: setup);
			block.MaxLines = lines;
			return block;
		}).ToArray();

	// The lines a slot keeps: every line whose top is within it, so up to the first one that ends below it.
	private static TextBlock KeptLines(TextBlock[] prefixes, double slotHeight, int maxLines = 0)
	{
		var kept = prefixes.FirstOrDefault(p => p.ActualHeight > slotHeight) ?? prefixes[^1];
		var keptLines = Array.IndexOf(prefixes, kept) + 1;
		return maxLines > 0 && maxLines < keptLines ? prefixes[maxLines - 1] : kept;
	}

	[TestMethod]
	[DataRow("Latin", FlowDirection.LeftToRight, false, "", 40)]
	[DataRow("Latin", FlowDirection.LeftToRight, true, "", 40)]
	[DataRow("Latin", FlowDirection.RightToLeft, false, "", 40)]
	[DataRow("Hebrew", FlowDirection.RightToLeft, false, "", 40)]
	[DataRow("Hebrew", FlowDirection.RightToLeft, true, "", 40)]
	[DataRow("Arabic", FlowDirection.RightToLeft, false, "", 40)]
	[DataRow("Mixed", FlowDirection.LeftToRight, false, "", 40)]
	[DataRow("Mixed", FlowDirection.RightToLeft, false, "", 40)]
	[DataRow("Latin", FlowDirection.LeftToRight, false, "Padding", 40)]
	[DataRow("Hebrew", FlowDirection.RightToLeft, true, "Padding", 40)]
	[DataRow("Latin", FlowDirection.LeftToRight, false, "Block30", 40)]
	[DataRow("Latin", FlowDirection.LeftToRight, true, "Block30", 40)]
	[DataRow("Latin", FlowDirection.LeftToRight, true, "Max30", 40)]
	[DataRow("Hebrew", FlowDirection.RightToLeft, true, "B2B30", 40)]
	[DataRow("Latin", FlowDirection.LeftToRight, false, "Boundary", 40)]
	[DataRow("Latin", FlowDirection.LeftToRight, true, "Boundary", 40)]
	[DataRow("Latin", FlowDirection.LeftToRight, true, "", 10)]
	[DataRow("Latin", FlowDirection.LeftToRight, true, "", 0)]
	[GitHubWorkItem("https://github.com/unoplatform/uno/issues/26421")]
	public async Task When_Short_Slot_Keeps_The_Cut_Line(string content, FlowDirection flowDirection, bool useRun, string setup, double slotHeight)
	{
		var SUT = Create(content, flowDirection, useRun, setup: setup);
		var prefixes = Prefixes(content, flowDirection, useRun, setup);
		await UITestHelper.Load(Host(SUT, slotHeight, prefixes));
		AssertKeepsCutLine(SUT, prefixes, slotHeight, useRun, $"{content} {flowDirection} {setup} slot {slotHeight}");
	}

	[TestMethod]
	[DataRow(2, false)]
	[DataRow(2, true)]
	[DataRow(5, false)]
	[DataRow(5, true)]
	public async Task When_Short_Slot_With_MaxLines_Keeps_The_Cut_Line(int maxLines, bool useRun)
	{
		var SUT = Create("Latin", FlowDirection.LeftToRight, useRun);
		SUT.MaxLines = maxLines;
		var prefixes = Prefixes("Latin", FlowDirection.LeftToRight, useRun, "");
		await UITestHelper.Load(Host(SUT, 40, prefixes));
		AssertKeepsCutLine(SUT, prefixes, 40, useRun, $"MaxLines {maxLines}", maxLines);
	}

	private static StackPanel Host(TextBlock SUT, double slotHeight, TextBlock[] prefixes)
	{
		var panel = new StackPanel { Children = { Slot(SUT, slotHeight) } };
		foreach (var prefix in prefixes)
		{
			panel.Children.Add(Slot(prefix));
		}
		return panel;
	}

	private static void AssertKeepsCutLine(TextBlock SUT, TextBlock[] prefixes, double slotHeight, bool useRun, string label, int maxLines = 0, bool allowWhole = false)
	{
		var kept = KeptLines(prefixes, slotHeight, maxLines);
		var keptLines = Array.IndexOf(prefixes, kept) + 1;
		var message = $"{label} {(useRun ? "Run" : "Text")}: desired {SUT.DesiredSize}, actual {SUT.ActualWidth} x {SUT.ActualHeight}, render size {SUT.RenderSize}; "
			+ $"expected {keptLines} lines, {kept.DesiredSize}; prefixes {string.Join(", ", prefixes.Select(p => p.ActualHeight.ToString("0.###")))}";
		if (!allowWhole)
		{
			Assert.IsLessThan(prefixes[^1].ActualHeight, kept.ActualHeight, "The slot cuts the text: " + message);
		}

		// The slot clamps the desired height; the block is arranged at the height of its lines and clipped to the slot
		// (FrameworkElement::ArrangeCore).
		Assert.AreEqual(Math.Min(slotHeight, kept.DesiredSize.Height), SUT.DesiredSize.Height, 0.01, message);
		Assert.AreEqual(SUT.ActualHeight, SUT.RenderSize.Height, 0.01, message);
#if !HAS_UNO
		if (!useRun)
		{
			// WinUI's other text path, which Text content takes unless something opts it out, lays out every line.
			return;
		}
#endif
		if (maxLines == 0 || prefixes[maxLines - 1].ActualHeight >= prefixes[^1].ActualHeight)
		{
			// Lines that MaxLines drops are left to the IsTextTrimmed rules; the ones the slot hides aren't trimmed.
			Assert.IsFalse(SUT.IsTextTrimmed, "Clipped, not trimmed: " + message);
		}
		Assert.AreEqual(kept.ActualHeight, SUT.ActualHeight, 0.01, message);
		Assert.AreEqual(kept.DesiredSize.Width, SUT.DesiredSize.Width, 0.01, message);
		Assert.AreEqual(kept.ActualWidth, SUT.ActualWidth, 0.01, message);
	}

	// The repro of the issue: the line the slot cuts through shows down to the slot's edge, and nothing below it.
	[TestMethod]
	[PlatformSensitive]
	[DataRow("Latin", FlowDirection.LeftToRight)]
	[DataRow("Latin", FlowDirection.RightToLeft)]
	[DataRow("Hebrew", FlowDirection.RightToLeft)]
	[DataRow("Mixed", FlowDirection.RightToLeft)]
	[RequiresScaling(1f)]
	[GitHubWorkItem("https://github.com/unoplatform/uno/issues/26421")]
	public async Task When_Short_Slot_Draws_The_Cut_Line(string content, FlowDirection flowDirection)
	{
		var twoLines = Create(content, flowDirection, useRun: false);
		twoLines.MaxLines = 2;
		await UITestHelper.Load(Slot(twoLines));
		var twoLinesHeight = twoLines.ActualHeight;

		// The third line starts at twoLinesHeight; its ascenders are in the 12 px below.
		var maxHeight = Math.Ceiling(twoLinesHeight) + 12;
		var SUT = Create(content, flowDirection, useRun: false);
		SUT.Foreground = new SolidColorBrush(Colors.Black);
		SUT.MaxHeight = maxHeight;
		var border = new Border { Width = 120, Height = 100, Background = new SolidColorBrush(Colors.White), HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top, Child = SUT };
		await UITestHelper.Load(border);

		var screenshot = await UITestHelper.ScreenShot(border);
		var message = $"{content} {flowDirection}: two lines {twoLinesHeight}, MaxHeight {maxHeight}, actual height {SUT.ActualHeight}";
		Assert.IsTrue(HasInk(screenshot, (int)Math.Ceiling(twoLinesHeight) + 1, (int)maxHeight - 1), "The cut line is drawn: " + message);
		Assert.IsFalse(HasInk(screenshot, (int)maxHeight + 1, screenshot.Height - 1), "Nothing is drawn past the slot: " + message);
	}

	private static bool HasInk(RawBitmap screenshot, int fromY, int toY)
	{
		for (var y = fromY; y <= toY; y++)
		{
			for (var x = 0; x < screenshot.Width; x++)
			{
				var pixel = screenshot.GetPixel(x, y);
				if (pixel.R + pixel.G + pixel.B < 3 * 160)
				{
					return true;
				}
			}
		}
		return false;
	}

	// With trimming the slot's height still ends the layout, as on WinUI: two lines, the second with its ellipsis.
	[TestMethod]
	[DataRow(TextTrimming.CharacterEllipsis, FlowDirection.LeftToRight, "Latin")]
	[DataRow(TextTrimming.CharacterEllipsis, FlowDirection.RightToLeft, "Hebrew")]
	[DataRow(TextTrimming.WordEllipsis, FlowDirection.LeftToRight, "Latin")]
	[DataRow(TextTrimming.Clip, FlowDirection.LeftToRight, "Latin")]
	[DataRow(TextTrimming.Clip, FlowDirection.RightToLeft, "Hebrew")]
	public async Task When_Short_Slot_Trimmed_Drops_Lines(TextTrimming trimming, FlowDirection flowDirection, string content)
	{
		var SUT = Create(content, flowDirection, useRun: false, trimming);
		var twoLines = Create(content, flowDirection, useRun: false);
		twoLines.MaxLines = 2;
		await UITestHelper.Load(new StackPanel { Children = { Slot(SUT, 40), Slot(twoLines) } });

		var message = $"{trimming} {flowDirection} {content}: desired {SUT.DesiredSize}, actual height {SUT.ActualHeight}, two lines {twoLines.ActualHeight}";
		Assert.AreEqual(twoLines.ActualHeight, SUT.ActualHeight, 0.01, message);
		Assert.AreEqual(SUT.ActualHeight, SUT.DesiredSize.Height, 0.01, message);
	}

	// The arrange keeps the lines measure kept, at any height, as WinUI's does (ParagraphNode::ArrangeCore): arranged taller
	// than its lines, the block neither lays its text out again nor takes in the lines below the cut one.
	[TestMethod]
	[DataRow(FlowDirection.LeftToRight, "Latin", false)]
	[DataRow(FlowDirection.LeftToRight, "Latin", true)]
	[DataRow(FlowDirection.RightToLeft, "Hebrew", false)]
	[DataRow(FlowDirection.RightToLeft, "Hebrew", true)]
	public async Task When_Short_Slot_Arranged_Taller_Keeps_Layout(FlowDirection flowDirection, string content, bool useRun)
	{
		var SUT = Create(content, flowDirection, useRun);
		// Stretched, so it is arranged at the panel's height rather than its own.
		SUT.VerticalAlignment = VerticalAlignment.Stretch;
		var prefixes = Prefixes(content, flowDirection, useRun, "");
		var host = new ArrangeHeightPanel { Children = { SUT } };
		var panel = Host(Create(content, flowDirection, useRun), 40, prefixes);
		panel.Children.Insert(0, host);
		await UITestHelper.Load(panel);
		var kept = KeptLines(prefixes, 40);
#if HAS_UNO
		var measured = SUT.ParsedText;
#endif

		foreach (var height in new[] { Math.Ceiling(kept.ActualHeight) + 3, 80d, 120d })
		{
			host.ArrangeHeight = height;
			host.InvalidateArrange();
			host.UpdateLayout();

			var message = $"{content} {flowDirection} {(useRun ? "Run" : "Text")} arranged at {height}: render height {SUT.RenderSize.Height}, actual height {SUT.ActualHeight}, the kept lines {kept.ActualHeight}";
#if !HAS_UNO
			if (!useRun)
			{
				// WinUI's Text path lays out every line, so its lines are taller than these heights.
				continue;
			}
#endif
			Assert.AreEqual(height, SUT.RenderSize.Height, 0.01, message);
			Assert.AreEqual(kept.ActualHeight, SUT.ActualHeight, 0.01, message);
#if HAS_UNO
			Assert.IsTrue(ReferenceEquals(measured, SUT.ParsedText), $"{message}; the arrange replaced the layout object");
#endif
		}
	}

	// A slot that grows past the next line's top takes that line in; shrunk back, it cuts the text where it did.
	[TestMethod]
	[DataRow(FlowDirection.LeftToRight, "Latin", false)]
	[DataRow(FlowDirection.LeftToRight, "Latin", true)]
	[DataRow(FlowDirection.RightToLeft, "Hebrew", true)]
	public async Task When_Short_Slot_Grows_Then_Shrinks(FlowDirection flowDirection, string content, bool useRun)
	{
		var SUT = Create(content, flowDirection, useRun);
		var prefixes = Prefixes(content, flowDirection, useRun, "");
		var panel = Host(SUT, 40, prefixes);
		var slot = (Grid)panel.Children[0];
		await UITestHelper.Load(panel);

		foreach (var height in new[] { 40d, 60d, 200d, 40d })
		{
			slot.Height = height;
			slot.UpdateLayout();
			await WindowHelper.WaitForIdle();
			AssertKeepsCutLine(SUT, prefixes, height, useRun, $"{content} {flowDirection} slot {height}", allowWhole: true);
		}
	}

#if HAS_UNO
	// The layout made for a slot is the layout for every slot height that keeps the same lines, and for no other: down to
	// the cut line's top, and up to (not including) the next line's top.
	[TestMethod]
	[DataRow(FlowDirection.LeftToRight, "Latin")]
	[DataRow(FlowDirection.RightToLeft, "Hebrew")]
	public async Task When_Short_Slot_Reuse_Range_Is_Exact(FlowDirection flowDirection, string content)
	{
		var SUT = Create(content, flowDirection, useRun: false);
		var prefixes = Prefixes(content, flowDirection, useRun: false, "");
		await UITestHelper.Load(Host(SUT, 40, prefixes));

		var kept = KeptLines(prefixes, 40);
		var keptLines = Array.IndexOf(prefixes, kept) + 1;
		var cutLineTop = prefixes[keptLines - 2].ActualHeight;
		var nextLineTop = kept.ActualHeight;
		var layout = (Microsoft.UI.Xaml.Documents.UnicodeText)SUT.ParsedText;
		var message = $"{content} {flowDirection}: cut line from {cutLineTop} to {nextLineTop}";
		Assert.IsTrue(layout.TryReuseForSize(new Size(120, cutLineTop + 0.01), out _), "Just below the cut line's top: " + message);
		Assert.IsFalse(layout.TryReuseForSize(new Size(120, cutLineTop - 0.01), out _), "Above the cut line's top: " + message);
		Assert.IsTrue(layout.TryReuseForSize(new Size(120, nextLineTop - 0.01), out _), "Just above the next line's top: " + message);
		Assert.IsFalse(layout.TryReuseForSize(new Size(120, nextLineTop + 0.01), out _), "Past the next line's top: " + message);
	}
#endif

	// A text taller than its slot is clipped, not trimmed: with a MaxLines that drops nothing, IsTextTrimmed stays false, as
	// on WinUI's block layout (ParagraphNode::GetHasTrimmedLine). Lines that MaxLines drops are left to the IsTextTrimmed
	// rules.
	[TestMethod]
	[DataRow(5, false)]
	[DataRow(5, true)]
	public async Task When_Short_Slot_MaxLines_Untrimmed_Not_Trimmed(int maxLines, bool useRun)
	{
		var SUT = Create("Latin", FlowDirection.LeftToRight, useRun);
		SUT.MaxLines = maxLines;
		var raised = 0;
		SUT.IsTextTrimmedChanged += (s, e) => raised++;
		await UITestHelper.Load(Slot(SUT, 40));

		var message = $"MaxLines {maxLines} {(useRun ? "Run" : "Text")}: actual height {SUT.ActualHeight}, desired {SUT.DesiredSize}";
		Assert.IsFalse(SUT.IsTextTrimmed, message);
		Assert.AreEqual(0, raised, "IsTextTrimmedChanged raised: " + message);
	}

	// Measures its child in a 120 x 40 slot and arranges it at another height, without measuring it again.
	private sealed partial class ArrangeHeightPanel : Panel
	{
		public double ArrangeHeight { get; set; } = 40;

		public ArrangeHeightPanel()
		{
			HorizontalAlignment = HorizontalAlignment.Left;
			VerticalAlignment = VerticalAlignment.Top;
			UseLayoutRounding = false;
		}

		protected override Size MeasureOverride(Size availableSize)
		{
			foreach (var child in Children)
			{
				child.Measure(new Size(120, 40));
			}
			return new Size(120, 40);
		}

		protected override Size ArrangeOverride(Size finalSize)
		{
			foreach (var child in Children)
			{
				child.Arrange(new Rect(0, 0, 120, ArrangeHeight));
			}
			return finalSize;
		}
	}


	// RichTextBlock keeps its own rule, WinUI's: the slot's height ends its page, so it shows the two lines that fit.
	[TestMethod]
	[DataRow(FlowDirection.LeftToRight, "Latin")]
	[DataRow(FlowDirection.RightToLeft, "Hebrew")]
	public async Task When_Short_Slot_RichTextBlock_Unchanged(FlowDirection flowDirection, string content)
	{
		RichTextBlock Rich()
		{
			var paragraph = new Paragraph();
			paragraph.Inlines.Add(new Run { Text = TextFor(content) });
			return new RichTextBlock
			{
				FontSize = 14,
				TextWrapping = TextWrapping.Wrap,
				FlowDirection = flowDirection,
				UseLayoutRounding = false,
				VerticalAlignment = VerticalAlignment.Top,
				Blocks = { paragraph },
			};
		}

		var SUT = Rich();
		var twoLines = Rich();
		twoLines.MaxLines = 2;
		var threeLines = Rich();
		threeLines.MaxLines = 3;
		Grid Host(RichTextBlock block, double height = double.NaN)
			=> new Grid { Width = 120, Height = height, UseLayoutRounding = false, HorizontalAlignment = HorizontalAlignment.Left, Children = { block } };
		await UITestHelper.Load(new StackPanel { Children = { Host(SUT, 40), Host(twoLines), Host(threeLines) } });

		var message = $"{content} {flowDirection}: actual height {SUT.ActualHeight}, two lines {twoLines.ActualHeight}, three lines {threeLines.ActualHeight}";
		Assert.IsGreaterThan(twoLines.ActualHeight + 1, threeLines.ActualHeight, message);
		Assert.AreEqual(twoLines.ActualHeight, SUT.ActualHeight, 0.01, message);
	}

	// A TextBox's display block is measured at an unbounded height: every line is kept, in any box.
	[TestMethod]
	[PlatformCondition(ConditionMode.Exclude, RuntimeTestPlatforms.NativeWinUI)]
	public async Task When_Short_TextBox_Keeps_Lines()
	{
#if HAS_UNO
		TextBox Box(double height) => new TextBox
		{
			Text = Latin,
			Width = 120,
			Height = height,
			AcceptsReturn = true,
			TextWrapping = TextWrapping.Wrap,
			HorizontalAlignment = HorizontalAlignment.Left,
			VerticalAlignment = VerticalAlignment.Top,
		};

		var SUT = Box(40);
		var tall = Box(400);
		await UITestHelper.Load(new StackPanel { Children = { SUT, tall } });

		var lines = SUT.TextBoxView!.DisplayBlock.ParsedText.VisualLineCount;
		Assert.IsGreaterThan(2, lines);
		Assert.AreEqual(tall.TextBoxView!.DisplayBlock.ParsedText.VisualLineCount, lines);
#else
		await Task.CompletedTask;
#endif
	}
}
