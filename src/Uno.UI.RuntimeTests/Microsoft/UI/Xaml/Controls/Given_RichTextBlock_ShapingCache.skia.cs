using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.UI;
using Microsoft.UI.Text;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Documents;
using Microsoft.UI.Xaml.Documents.BlockLayout;
using Microsoft.UI.Xaml.Documents.RichTextServices;
using Microsoft.UI.Xaml.Documents.TextFormatting;
using Microsoft.UI.Xaml.Media;
using Uno.UI.RuntimeTests.Helpers;
using Windows.UI;
using Windows.UI.Text;
using static Private.Infrastructure.TestServices;
using static Uno.UI.RuntimeTests.Helpers.TextInkHelper;

#nullable enable

namespace Uno.UI.RuntimeTests.Tests.Windows_UI_Xaml_Controls;

/// <summary>
/// A RichTextBlock paragraph keeps the part of its layout that doesn't depend on the width (shaping, bidi, ICU boundaries):
/// a layout at another width, a trimmed twin or an overflow page that lays the paragraph out at its own width reuses it while
/// the content is unchanged, and shapes again when it changed. These read Uno internals.
/// </summary>
[TestClass]
[RunsOnUIThread]
public class Given_RichTextBlock_ShapingCache
{
	private const string Mixed = "Uno Platform שלום مرحبا 123 ";

	private static Run R(string text, Color? color = null)
		=> color is { } c ? new Run { Text = text, Foreground = new SolidColorBrush(c) } : new Run { Text = text };

	private static Paragraph P(params Inline[] inlines)
	{
		var paragraph = new Paragraph();
		foreach (var inline in inlines)
		{
			paragraph.Inlines.Add(inline);
		}
		return paragraph;
	}

	private static IReadOnlyList<RecordedTextDrawingContext.LineRecord> GetRecordedLines(PageNode page, int paragraph = 0)
	{
		page.Draw(forceDraw: true);
		var node = page.GetFirstChild();
		for (var i = 0; i < paragraph; i++)
		{
			node = node!.GetNext();
		}

		return ((ParagraphDrawingContext)((ParagraphNode)node!).GetDrawingContext()!).GetTextDrawingContext().Lines;
	}

	private static UnicodeParagraphLayout Layout(PageNode page) => GetRecordedLines(page)[0].Line.Layout;

	// A layout made while a fallback font loads keeps no shaping, and is made again once it loads: load them first.
	private static async Task WarmFonts(string text, params float[] sizes)
	{
		foreach (var size in sizes)
		{
			foreach (var weight in new[] { FontWeights.Normal, FontWeights.Bold })
			{
				foreach (var style in new[] { FontStyle.Normal, FontStyle.Italic })
				{
					await IgnoreFailure(FontDetailsCache.GetFont(null, size, weight, FontStretch.Normal, style).loadedTask);
					foreach (var rune in text.EnumerateRunes())
					{
						if (rune.Value >= 0x80)
						{
							await IgnoreFailure(FontDetailsCache.GetFontForCodepoint(rune.Value, size, weight, FontStretch.Normal, style));
						}
					}
				}
			}
		}

		static async Task IgnoreFailure(Task task)
		{
			try
			{
				await task;
			}
			catch (Exception)
			{
				// A font that fails to load leaves the text on its fallback, which the layout then keeps.
			}
		}
	}

	private const string AllText = Mixed + "The quick brown fox jumps over the lazy dog مرحبا بالعالم שלום עולם אבגדהוזחטיכלמנסעפצקרשת سشصضطظعغفقكلمنهوي and more";

	[TestMethod]
	[DataRow(false)]
	[DataRow(true)]
	public async Task When_Width_Changes_Text_Is_Not_Shaped_Again(bool distinctRuns)
	{
		var sut = new RichTextBlock { Width = 320, FontSize = 18, TextWrapping = TextWrapping.Wrap };
		var paragraph = new Paragraph();
		for (var i = 0; i < 12; i++)
		{
			paragraph.Inlines.Add(R(distinctRuns ? $"Uno {i} שלום{(char)('א' + i)} مرحبا{(char)('س' + i)} " : Mixed));
		}
		sut.Blocks.Add(paragraph);

		try
		{
			await WarmFonts(AllText, 18);
			await Show(sut, 360, 600);
			var page = sut.GetPageNode()!;
			var shaped = Layout(page);
			Assert.IsTrue(shaped.Text.KeepsShaping, "The paragraph's layout should keep its shaping");
			var height = sut.ActualHeight;

			foreach (var width in new double[] { 280, 200, 120, 260, 320 })
			{
				sut.Width = width;
				await WindowHelper.WaitForIdle();
				var layout = Layout(page);
				Assert.AreEqual(width, layout.LayoutKey.WrappingWidth, $"Precondition: the paragraph is laid out at {width}");
				Assert.IsTrue(layout.Text.SharesShapingWith(shaped.Text), $"The paragraph was shaped again at width {width}");
			}

			sut.Width = 120;
			await WindowHelper.WaitForIdle();
			Assert.IsTrue(sut.ActualHeight > height, "The text should wrap onto more lines at a narrower width");
		}
		finally
		{
			WindowHelper.WindowContent = null;
		}
	}

	[TestMethod]
	[DataRow(TextTrimming.CharacterEllipsis)]
	[DataRow(TextTrimming.WordEllipsis)]
	public async Task When_Line_Is_Trimmed_Twin_Reuses_Shaping(TextTrimming trimming)
	{
		var sut = new RichTextBlock { Width = 140, FontSize = 18, TextWrapping = TextWrapping.NoWrap, TextTrimming = trimming };
		sut.Blocks.Add(P(R(Mixed + "The quick brown fox jumps over the lazy dog")));

		try
		{
			await WarmFonts(AllText, 18);
			await Show(sut);
			var line = GetRecordedLines(sut.GetPageNode()!)[0].Line;
			Assert.IsTrue(line.HasCollapsed && line.Info.HasEllipsis, "Precondition: the line is trimmed");
			Assert.AreNotSame(line.Layout, line.Layout.Base, "Precondition: the trimmed line is read from a twin");
			Assert.IsTrue(line.Layout.Text.SharesShapingWith(line.Layout.Base.Text), "The twin should reuse its base's shaping");
		}
		finally
		{
			WindowHelper.WindowContent = null;
		}
	}

	[TestMethod]
	public async Task When_Overflow_Resumes_At_Own_Width_Reuses_Shaping()
	{
		var master = new RichTextBlock { Width = 200, Height = 60, FontSize = 20 };
		master.Blocks.Add(P(R(string.Join(" ", Enumerable.Repeat(Mixed + "The quick brown fox.", 6)))));
		var overflow = new RichTextBlockOverflow { Width = 160, Height = 300 };
		master.OverflowContentTarget = overflow;
		var panel = new StackPanel();
		panel.Children.Add(master);
		panel.Children.Add(overflow);

		try
		{
			await WarmFonts(AllText, 20);
			await Show(panel, 240, 400);
			var masterLayout = Layout(master.GetPageNode()!);
			var overflowLayout = Layout(overflow.GetPageNode()!);
			Assert.AreNotSame(masterLayout, overflowLayout, "Precondition: the narrower overflow lays the paragraph out at its own width");
			Assert.IsTrue(overflowLayout.LayoutKey.ResumeIndex > 0, "Precondition: the overflow resumes where the master broke");
			Assert.IsTrue(overflowLayout.Text.SharesShapingWith(masterLayout.Text), "The overflow should reuse the master's shaping");
		}
		finally
		{
			WindowHelper.WindowContent = null;
		}
	}

	// An overflow page lays the paragraph out from the master's layouts: after a content change, from the new content.
	[TestMethod]
	[DataRow("Text")]
	[DataRow("FontSize")]
	[DataRow("Foreground")]
	public async Task When_Content_Changes_Overflow_Lays_Out_New_Content(string change)
	{
		(StackPanel panel, RichTextBlock master, RichTextBlockOverflow overflow, Run run) Create()
		{
			var run = R(string.Join(" ", Enumerable.Repeat(Mixed + "The quick brown fox.", 6)), Colors.Blue);
			var master = new RichTextBlock { Width = 200, Height = 60, FontSize = 20 };
			master.Blocks.Add(P(run));
			var overflow = new RichTextBlockOverflow { Width = 160, Height = 300 };
			master.OverflowContentTarget = overflow;
			var panel = new StackPanel();
			panel.Children.Add(master);
			panel.Children.Add(overflow);
			return (panel, master, overflow, run);
		}

		void Apply(Run run)
		{
			switch (change)
			{
				case "Text": run.Text = string.Join(" ", Enumerable.Repeat("Pack my box שלום with five dozen jugs.", 7)); break;
				case "FontSize": run.FontSize = 24; break;
				case "Foreground": run.Foreground = new SolidColorBrush(Colors.Green); break;
				default: throw new ArgumentOutOfRangeException(nameof(change), change, null);
			}
		}

		var (panel, master, overflow, run) = Create();
		try
		{
			await WarmFonts(AllText + "Pack my box שלום with five dozen jugs.", 20, 24);
			var (host, _) = await Show(panel, 240, 400);
			var shaped = Layout(master.GetPageNode()!);
			Assert.IsTrue(Layout(overflow.GetPageNode()!).Text.SharesShapingWith(shaped.Text), "Precondition: the overflow reuses the master's shaping");

			Apply(run);
			await WindowHelper.WaitForIdle();
			var masterLayout = Layout(master.GetPageNode()!);
			var overflowLines = GetRecordedLines(overflow.GetPageNode()!);
			Assert.AreEqual(change == "Foreground", masterLayout.Text.SharesShapingWith(shaped.Text), "Only a brush change should keep the shaping");
			Assert.IsTrue(overflowLines[0].Line.Layout.Text.SharesShapingWith(masterLayout.Text), "The overflow should lay out the master's current content");
			var actualLines = Describe(overflowLines);
			var actualBitmap = await Capture(host);
			WindowHelper.WindowContent = null;

			var fresh = Create();
			Apply(fresh.run);
			var (_, freshBitmap) = await Show(fresh.panel, 240, 400);
			Assert.AreEqual(string.Join("\n", Describe(GetRecordedLines(fresh.overflow.GetPageNode()!))), string.Join("\n", actualLines), "The overflow's lines should be those of a new overflow with the same content");
			await ImageAssert.AreEqualAsync(actualBitmap, freshBitmap);
		}
		finally
		{
			WindowHelper.WindowContent = null;
		}
	}

	[TestMethod]
	public async Task When_Paragraph_Holds_Object_Width_Change_Lays_Out()
	{
		// An object is measured when shaping, so its paragraph shapes again at each width.
		var child = new Border { Width = 40, Height = 16, Background = new SolidColorBrush(Colors.Red) };
		var sut = new RichTextBlock { Width = 300, FontSize = 18 };
		sut.Blocks.Add(P(R(Mixed), new InlineUIContainer { Child = child }, R(Mixed + "The quick brown fox jumps over the lazy dog")));

		try
		{
			await WarmFonts(AllText, 18);
			await Show(sut, 340, 300);
			sut.Width = 180;
			await WindowHelper.WaitForIdle();
			await AssertMatchesFreshLayout(sut, () => new RichTextBlock { Width = 180, FontSize = 18 }, () => P(R(Mixed), new InlineUIContainer { Child = new Border { Width = 40, Height = 16, Background = new SolidColorBrush(Colors.Red) } }, R(Mixed + "The quick brown fox jumps over the lazy dog")));
		}
		finally
		{
			WindowHelper.WindowContent = null;
		}
	}

	// A change to the content between two layouts at different widths: the second must be the layout a new RichTextBlock
	// with the changed content makes, never one reusing a stale shaping. A brush change keeps the layouts, and the shaping.
	[TestMethod]
	[DataRow("None")]
	[DataRow("Text")]
	[DataRow("FontSize")]
	[DataRow("FontWeight")]
	[DataRow("FontStyle")]
	[DataRow("FontFamily")]
	[DataRow("CharacterSpacing")]
	[DataRow("RunFlowDirection")]
	[DataRow("BlockFlowDirection")]
	[DataRow("Underline")]
	[DataRow("Foreground")]
	[DataRow("AddRun")]
	[DataRow("RemoveRun")]
	[DataRow("BlockFontSize")]
	public Task When_Content_Changes_Between_Widths(string change)
		=> ChangeContentThenWidth(change, TextTrimming.None, paintInBetween: true);

	// The same with a trimmed last line, which is read from a twin of the paragraph's layout.
	[TestMethod]
	[DataRow("None")]
	[DataRow("Text")]
	[DataRow("FontSize")]
	[DataRow("Foreground")]
	public Task When_Content_Changes_Between_Widths_Of_Trimmed_Text(string change)
		=> ChangeContentThenWidth(change, TextTrimming.CharacterEllipsis, paintInBetween: true);

	// The width changes in the same layout pass as the content: the new layout is made before the page paints.
	[TestMethod]
	[DataRow("Text")]
	[DataRow("FontSize")]
	[DataRow("Foreground")]
	public Task When_Content_Changes_With_Width(string change)
		=> ChangeContentThenWidth(change, TextTrimming.None, paintInBetween: false);

	private async Task ChangeContentThenWidth(string change, TextTrimming trimming, bool paintInBetween)
	{
		RichTextBlock CreateBlock(double width) => new()
		{
			Width = width,
			FontSize = 18,
			TextWrapping = TextWrapping.Wrap,
			TextTrimming = trimming,
			MaxLines = trimming == TextTrimming.None ? 0 : 2,
		};
		Paragraph CreateParagraph(out Run changed)
		{
			changed = R("The quick brown fox jumps مرحبا بالعالم over", Colors.Blue);
			return P(R(Mixed, Colors.Black), changed, R(" the lazy dog. " + Mixed, Colors.Black));
		}

		void Apply(RichTextBlock block, Paragraph paragraph, Run run)
		{
			switch (change)
			{
				case "None": break;
				case "Text": run.Text = "Pack my box שלום עולם with liquor"; break;
				case "FontSize": run.FontSize = 26; break;
				case "FontWeight": run.FontWeight = FontWeights.Bold; break;
				case "FontStyle": run.FontStyle = FontStyle.Italic; break;
				case "FontFamily": run.FontFamily = new FontFamily("ms-appx:///Uno.UI.RuntimeTests/Assets/Fonts/Roboto-Regular.ttf#Roboto"); break;
				case "CharacterSpacing": run.CharacterSpacing = 300; break;
				case "RunFlowDirection": run.FlowDirection = FlowDirection.RightToLeft; break;
				case "BlockFlowDirection": block.FlowDirection = FlowDirection.RightToLeft; break;
				case "Underline": run.TextDecorations = TextDecorations.Underline; break;
				case "Foreground": run.Foreground = new SolidColorBrush(Colors.Green); break;
				case "AddRun": paragraph.Inlines.Add(R(" and more שלום", Colors.Red)); break;
				case "RemoveRun": paragraph.Inlines.Remove(run); break;
				case "BlockFontSize": block.FontSize = 22; break;
				default: throw new ArgumentOutOfRangeException(nameof(change), change, null);
			}
		}

		var sut = CreateBlock(320);
		var paragraph = CreateParagraph(out var run);
		sut.Blocks.Add(paragraph);

		try
		{
			await WarmFonts(AllText, 18, 22, 26);
			var (host, _) = await Show(sut, 360, 400);
			sut.Width = 280;
			await WindowHelper.WaitForIdle();
			var shaped = Layout(sut.GetPageNode()!);
			Assert.IsTrue(shaped.Text.KeepsShaping, "Precondition: the layout keeps its shaping");

			if (trimming != TextTrimming.None)
			{
				var trimmed = GetRecordedLines(sut.GetPageNode()!)[^1].Line;
				Assert.IsTrue(trimmed.HasCollapsed && !ReferenceEquals(trimmed.Layout, trimmed.Layout.Base), "Precondition: the last line is trimmed, from a twin");
			}

			Apply(sut, paragraph, run);
			if (paintInBetween)
			{
				// The page paints with the new brushes, which the layouts take as they draw.
				await WindowHelper.WaitForIdle();
				await Capture(host);
			}
			sut.Width = 220;
			await WindowHelper.WaitForIdle();
			var records = GetRecordedLines(sut.GetPageNode()!);
			Assert.AreEqual(change is "None" or "Foreground", records[0].Line.Layout.Text.SharesShapingWith(shaped.Text), "Only a layout of unchanged content (but for its brushes) should reuse the shaping");
			foreach (var record in records)
			{
				Assert.IsTrue(record.Line.Layout.Text.SharesShapingWith(records[0].Line.Layout.Text), "A trimmed line's twin should reuse its base's shaping");
			}

			await AssertMatchesFreshLayout(
				sut,
				() => CreateBlock(220),
				() => CreateParagraph(out _),
				(block, freshParagraph) => Apply(block, freshParagraph, (Run)freshParagraph.Inlines[1]));
		}
		finally
		{
			WindowHelper.WindowContent = null;
		}
	}

	// Compares the lines the shown block draws, and its pixels, with those of a new block made from the same content.
	private static async Task AssertMatchesFreshLayout(RichTextBlock sut, Func<RichTextBlock> createBlock, Func<Paragraph> createParagraph, Action<RichTextBlock, Paragraph>? change = null)
	{
		var sutHost = (Grid)sut.Parent;
		var actualBitmap = await Capture(sutHost);
		var actualLines = Describe(GetRecordedLines(sut.GetPageNode()!));
		WindowHelper.WindowContent = null;

		var fresh = createBlock();
		var paragraph = createParagraph();
		fresh.Blocks.Add(paragraph);
		change?.Invoke(fresh, paragraph);
		var (_, freshBitmap) = await Show(fresh, sutHost.Width, sutHost.Height);
		var expectedLines = Describe(GetRecordedLines(fresh.GetPageNode()!));

		Assert.AreEqual(string.Join("\n", expectedLines), string.Join("\n", actualLines), "The lines should be those of a new block with the same content");
		await ImageAssert.AreEqualAsync(actualBitmap, freshBitmap);
	}

	private static List<string> Describe(IReadOnlyList<RecordedTextDrawingContext.LineRecord> records)
	{
		var lines = new List<string>();
		foreach (var record in records)
		{
			var line = record.Line.Layout.Text.GetLineForTests(record.Line.EngineLine);
			var clusters = string.Join(" ", line.Clusters.Select(c => FormattableString.Invariant($"[{c.Start}-{c.End}{(c.RightToLeft ? "r" : "")} x{c.X:0.###} w{c.Width:0.###} g{string.Join(",", c.Glyphs)}]")));
			lines.Add(FormattableString.Invariant($"{record.Origin} {line.Start}-{line.End} w{line.Width:0.###} h{line.Height:0.###} b{line.Baseline:0.###} e{line.HasEllipsis}: {clusters}"));
		}
		return lines;
	}
}
