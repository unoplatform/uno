#if __SKIA__
using System;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Documents;
using Microsoft.UI.Xaml.Documents.TextFormatting;
using Uno.UI.RuntimeTests.Helpers;
using Windows.Foundation;
using static Private.Infrastructure.TestServices;

namespace Uno.UI.RuntimeTests.Tests.Windows_UI_Xaml_Controls;

/// <summary>
/// A TextBlock keeps the part of its layout that doesn't depend on the available size (shaping, bidi, ICU boundaries) and
/// reuses it while its text and formatting are unchanged, so a layout at a new size only breaks the lines again.
/// </summary>
[TestClass]
[RunsOnUIThread]
public class Given_TextBlock_ShapingCache
{
	private const string Sentence = "The quick brown fox jumps over the lazy dog. Pack my box with five dozen liquor jugs.";

	[TestMethod]
	public async Task When_Width_Changes_Text_Is_Not_Shaped_Again()
	{
		var SUT = new TextBlock { Text = Sentence, TextWrapping = TextWrapping.Wrap, Width = 400 };
		WindowHelper.WindowContent = new Border { Child = SUT };
		await WindowHelper.WaitForLoaded(SUT);
		await WaitForFontsLoaded(SUT);

		var shaped = KeptShaping(SUT);
		var initialHeight = SUT.ActualHeight;

		foreach (var width in new double[] { 300, 120, 60, 250, 400 })
		{
			SUT.Width = width;
			SUT.UpdateLayout();
			Assert.IsTrue(Layout(SUT).SharesShapingWith(shaped), $"Text was shaped again after changing the width to {width}.");
		}

		SUT.Width = 60;
		SUT.UpdateLayout();
		Assert.IsTrue(SUT.ActualHeight > initialHeight, "The text should wrap onto more lines at a narrower width.");
	}

	[TestMethod]
	public async Task When_A_Run_Is_Added_Text_Is_Shaped_Again()
	{
		var SUT = new TextBlock { Text = "Hello" };
		WindowHelper.WindowContent = new Border { Child = SUT };
		await WindowHelper.WaitForLoaded(SUT);
		await WindowHelper.WaitForIdle();
		var shaped = KeptShaping(SUT);
		var width = SUT.ActualWidth;

		SUT.Inlines.Add(new Run { Text = ", world" });
		SUT.UpdateLayout();

		Assert.IsFalse(Layout(SUT).SharesShapingWith(shaped));
		Assert.IsTrue(SUT.ActualWidth > width);
	}

	[TestMethod]
	[DataRow(false, DisplayName = "Long text")]
	[DataRow(true, DisplayName = "Many runs")]
	public async Task When_Text_Is_Long_Its_Shaping_Is_Kept(bool manyRuns)
	{
		// Long read-only text is where shaping costs the most: a new width only breaks its lines again.
		var words = Enumerable.Range(0, 300).Select(i => $"word{i} ").ToArray();
		TextBlock Create(double width)
		{
			var textBlock = new TextBlock { TextWrapping = TextWrapping.Wrap, Width = width, HorizontalAlignment = HorizontalAlignment.Left };
			if (manyRuns)
			{
				foreach (var word in words)
				{
					textBlock.Inlines.Add(new Run { Text = word });
				}
			}
			else
			{
				textBlock.Text = string.Concat(words);
			}

			return textBlock;
		}

		var SUT = Create(400);
		var panel = new StackPanel { Children = { SUT } };
		try
		{
			WindowHelper.WindowContent = panel;
			await WindowHelper.WaitForLoaded(SUT);
			await WaitForFontsLoaded(SUT);
			var shaped = KeptShaping(SUT);

			SUT.Width = 250;
			var fresh = Create(250);
			panel.Children.Add(fresh);
			await WindowHelper.WaitForLoaded(fresh);
			await WindowHelper.WaitForIdle();

			Assert.IsTrue(Layout(SUT).SharesShapingWith(shaped), "The width change should reuse the shaping.");
			AssertSameCharacterRects(fresh, SUT, "after the width change");
		}
		finally
		{
			WindowHelper.WindowContent = null;
		}
	}

	[TestMethod]
	public async Task When_Parent_Width_Changes_Text_Is_Not_Shaped_Again()
	{
		// A Left-aligned TextBlock is measured with its parent's width: each new width lays it out again, from the same
		// shaping.
		var SUT = new TextBlock { Text = "Short", HorizontalAlignment = HorizontalAlignment.Left };
		var host = new Border { Width = 300, Child = SUT };
		WindowHelper.WindowContent = host;
		await WindowHelper.WaitForLoaded(SUT);
		await WaitForFontsLoaded(SUT);

		var shaped = KeptShaping(SUT);

		for (var width = 200; width <= 320; width += 20)
		{
			host.Width = width;
			host.UpdateLayout();
			Assert.IsTrue(Layout(SUT).SharesShapingWith(shaped));
		}
	}

	[TestMethod]
	public async Task When_Text_Changes_Text_Is_Shaped_Again()
	{
		var SUT = new TextBlock { Text = "Hello" };
		WindowHelper.WindowContent = SUT;
		await WindowHelper.WaitForLoaded(SUT);
		await WindowHelper.WaitForIdle();

		var shaped = KeptShaping(SUT);
		var width = SUT.ActualWidth;

		SUT.Text = "Hello, world";
		SUT.UpdateLayout();

		Assert.IsFalse(Layout(SUT).SharesShapingWith(shaped));
		Assert.IsTrue(SUT.ActualWidth > width);
	}

	[TestMethod]
	public async Task When_Run_Text_Changes_Text_Is_Shaped_Again()
	{
		var run = new Run { Text = "Hello" };
		var SUT = new TextBlock();
		SUT.Inlines.Add(run);
		WindowHelper.WindowContent = SUT;
		await WindowHelper.WaitForLoaded(SUT);
		await WindowHelper.WaitForIdle();

		var shaped = KeptShaping(SUT);
		var width = SUT.ActualWidth;

		run.Text = "Hello, world";
		SUT.UpdateLayout();

		Assert.IsFalse(Layout(SUT).SharesShapingWith(shaped));
		Assert.IsTrue(SUT.ActualWidth > width);
	}

	[TestMethod]
	public async Task When_FontSize_Changes_Text_Is_Shaped_Again()
	{
		var SUT = new TextBlock { Text = "Hello", FontSize = 14 };
		WindowHelper.WindowContent = SUT;
		await WindowHelper.WaitForLoaded(SUT);
		await WindowHelper.WaitForIdle();

		var shaped = KeptShaping(SUT);
		var width = SUT.ActualWidth;

		SUT.FontSize = 28;
		SUT.UpdateLayout();

		Assert.IsFalse(Layout(SUT).SharesShapingWith(shaped));
		Assert.IsTrue(SUT.ActualWidth > width * 1.5);
	}

	[TestMethod]
	public async Task When_Foreground_Changes_The_Next_Layout_Uses_The_New_Brush()
	{
		// The shaping holds each run's brush: the next layout must draw with the new one.
		var SUT = new TextBlock { Text = Sentence, TextWrapping = TextWrapping.Wrap, Width = 300, FontSize = 24 };
		WindowHelper.WindowContent = new Border { Background = new Microsoft.UI.Xaml.Media.SolidColorBrush(Microsoft.UI.Colors.White), Child = SUT };
		await WindowHelper.WaitForLoaded(SUT);
		await WindowHelper.WaitForIdle();
		var shaped = KeptShaping(SUT);

		SUT.Foreground = new Microsoft.UI.Xaml.Media.SolidColorBrush(Microsoft.UI.Colors.Red);
		SUT.Width = 200;
		await WindowHelper.WaitForIdle();

		Assert.IsFalse(Layout(SUT).SharesShapingWith(shaped));
		var screenshot = await UITestHelper.ScreenShot(SUT);
		ImageAssert.HasColorInRectangle(screenshot, new System.Drawing.Rectangle(0, 0, screenshot.Width, screenshot.Height), Microsoft.UI.Colors.Red, tolerance: 60);
	}

	[TestMethod]
	[DataRow(false, DisplayName = "Set on the TextBlock")]
	[DataRow(true, DisplayName = "Inherited from a parent")]
	public async Task When_Foreground_Changes_To_An_Equal_Brush_The_Old_Brush_Is_Not_Drawn(bool inherited)
	{
		// SolidColorBrush.Equals compares colors, but the text draws with the brush its layout keeps: once the TextBlock uses
		// another brush, even an equal one, a change to the old one must not show when the block repaints.
		var oldBrush = new Microsoft.UI.Xaml.Media.SolidColorBrush(Microsoft.UI.Colors.Black);
		var newBrush = new Microsoft.UI.Xaml.Media.SolidColorBrush(Microsoft.UI.Colors.Black);
		var SUT = new TextBlock { Text = Sentence, TextWrapping = TextWrapping.Wrap, Width = 300, FontSize = 24 };
		var parent = new ContentControl { Content = SUT };
		var host = new Border { Background = new Microsoft.UI.Xaml.Media.SolidColorBrush(Microsoft.UI.Colors.White), Child = parent };
		void SetForeground(Microsoft.UI.Xaml.Media.Brush brush)
		{
			if (inherited)
			{
				parent.Foreground = brush;
			}
			else
			{
				SUT.Foreground = brush;
			}
		}

		try
		{
			SetForeground(oldBrush);
			WindowHelper.WindowContent = host;
			await WindowHelper.WaitForLoaded(SUT);
			await WindowHelper.WaitForIdle();

			SetForeground(newBrush);
			SUT.Width = 250;
			await WindowHelper.WaitForIdle();
			// No layout follows: a change to the new brush would lay the text out again, but the old one is no longer watched.
			oldBrush.Color = Microsoft.UI.Colors.Red;
			SUT.Visual.Compositor.InvalidateRender(SUT.Visual);
			await WindowHelper.WaitForIdle();

			var screenshot = await UITestHelper.ScreenShot(SUT);
			ImageAssert.DoesNotHaveColorInRectangle(screenshot, new System.Drawing.Rectangle(0, 0, screenshot.Width, screenshot.Height), Microsoft.UI.Colors.Red, tolerance: 60);
			ImageAssert.HasColorInRectangle(screenshot, new System.Drawing.Rectangle(0, 0, screenshot.Width, screenshot.Height), Microsoft.UI.Colors.Black, tolerance: 60);
		}
		finally
		{
			WindowHelper.WindowContent = null;
		}
	}

	// The layout made from a reused shaping result, after a sequence of width changes, must equal a fresh layout at that width.
	[TestMethod]
	[DataRow(Sentence, TextWrapping.Wrap, TextTrimming.None, 0, FlowDirection.LeftToRight, DisplayName = "Wrap")]
	[DataRow(Sentence, TextWrapping.NoWrap, TextTrimming.CharacterEllipsis, 0, FlowDirection.LeftToRight, DisplayName = "CharacterEllipsis")]
	[DataRow(Sentence, TextWrapping.NoWrap, TextTrimming.WordEllipsis, 0, FlowDirection.LeftToRight, DisplayName = "WordEllipsis")]
	[DataRow(Sentence, TextWrapping.Wrap, TextTrimming.WordEllipsis, 2, FlowDirection.LeftToRight, DisplayName = "Wrap + MaxLines + WordEllipsis")]
	[DataRow("a\tbb\tccc\tdddd\teeeee words\tand more words\tend", TextWrapping.Wrap, TextTrimming.None, 0, FlowDirection.LeftToRight, DisplayName = "Tabs")]
	[DataRow("Hello שלום עולם world مرحبا بالعالم end", TextWrapping.Wrap, TextTrimming.None, 0, FlowDirection.LeftToRight, DisplayName = "Mixed RTL")]
	[DataRow("Hello שלום עולם world مرحبا بالعالم end", TextWrapping.NoWrap, TextTrimming.CharacterEllipsis, 0, FlowDirection.RightToLeft, DisplayName = "RTL paragraph + CharacterEllipsis")]
	[DataRow("Hi \U0001F600 there \U0001F389 friends ✓ done", TextWrapping.Wrap, TextTrimming.None, 0, FlowDirection.LeftToRight, DisplayName = "Fallback fonts")]
	public async Task When_Width_Changes_Layout_Matches_A_Fresh_Layout(string text, TextWrapping wrapping, TextTrimming trimming, int maxLines, FlowDirection flowDirection)
	{
		TextBlock Create(double width) => new()
		{
			Text = text,
			TextWrapping = wrapping,
			TextTrimming = trimming,
			MaxLines = maxLines,
			FlowDirection = flowDirection,
			TextAlignment = TextAlignment.Center,
			Width = width,
			HorizontalAlignment = HorizontalAlignment.Left,
		};

		var widths = new double[] { 600, 180, 70, 35, 260, 600 };
		var SUT = Create(widths[0]);
		var panel = new StackPanel { Children = { SUT } };
		WindowHelper.WindowContent = panel;
		await WindowHelper.WaitForLoaded(SUT);
		await WaitForFontsLoaded(SUT);
		var shaped = KeptShaping(SUT);

		foreach (var width in widths)
		{
			SUT.Width = width;
			var fresh = Create(width);
			panel.Children.Add(fresh);
			panel.UpdateLayout();

			Assert.IsTrue(Layout(SUT).SharesShapingWith(shaped), "The width change should reuse the shaping result.");
			Assert.IsFalse(Layout(SUT).SharesShapingWith(Layout(fresh)));
			Assert.AreEqual(fresh.DesiredSize, SUT.DesiredSize, $"DesiredSize at width {width}");
			Assert.AreEqual(fresh.IsTextTrimmed, SUT.IsTextTrimmed, $"IsTextTrimmed at width {width}");
			AssertSameCharacterRects(fresh, SUT, $"at width {width}");

			panel.Children.Remove(fresh);
		}
	}

	[TestMethod]
	public async Task When_FlowDirection_Changes_Text_Is_Shaped_Again()
	{
		// FlowDirection sets the paragraph's bidi level and doesn't go through InvalidateInlines.
		const string text = "Hello שלום world";
		var SUT = new TextBlock { Text = text };
		var reference = new TextBlock { Text = text, FlowDirection = FlowDirection.RightToLeft };
		WindowHelper.WindowContent = new StackPanel { Children = { SUT, reference } };
		await WindowHelper.WaitForLoaded(SUT);
		await WaitForFontsLoaded(SUT);
		var shaped = KeptShaping(SUT);

		SUT.FlowDirection = FlowDirection.RightToLeft;
		SUT.UpdateLayout();

		Assert.IsFalse(Layout(SUT).SharesShapingWith(shaped));
		AssertSameCharacterRects(reference, SUT, "after the flow direction change");
	}

	[TestMethod]
	public async Task When_SymbolsFont_Changes_Text_Is_Shaped_Again()
	{
		// A codepoint the run's font lacks takes the configured symbols font if that has it. A change of that setting doesn't
		// invalidate the TextBlock, so the next layout, for whatever reason, must notice it.
		var originalSymbolsFont = FeatureConfiguration.Font.SymbolsFont;
		try
		{
			var SUT = new TextBlock { Text = "Menu \uE700 end" };
			WindowHelper.WindowContent = SUT;
			await WindowHelper.WaitForLoaded(SUT);
			await WaitForFontsLoaded(SUT);
			var shaped = KeptShaping(SUT);

			FeatureConfiguration.Font.SymbolsFont = "ms-appx:///Uno.UI.RuntimeTests/Assets/Fonts/uno-fluentui-assets-runtimetest01.ttf";
			SUT.InvalidateMeasure();
			SUT.UpdateLayout();

			Assert.IsFalse(Layout(SUT).SharesShapingWith(shaped));
		}
		finally
		{
			FeatureConfiguration.Font.SymbolsFont = originalSymbolsFont;
			WindowHelper.WindowContent = null;
		}
	}

	[TestMethod]
	public async Task When_Text_Scale_Changes_Text_Is_Shaped_Again()
	{
		// A text-scale change gives each inline another font size (FontInfo).
		var originalOverride = FeatureConfiguration.Font.TextScaleFactor;
		try
		{
			var SUT = new TextBlock { Text = "Hello", IsTextScaleFactorEnabled = true };
			WindowHelper.WindowContent = SUT;
			await WindowHelper.WaitForLoaded(SUT);
			var shaped = KeptShaping(SUT);
			var width = SUT.ActualWidth;

			FeatureConfiguration.Font.TextScaleFactor = 1.5;
			global::Uno.UI.Xaml.Core.CoreServices.Instance.UpdateFontScale(1.5);
			SUT.UpdateLayout();

			Assert.IsFalse(Layout(SUT).SharesShapingWith(shaped));
			Assert.IsTrue(SUT.ActualWidth > width * 1.2, $"{SUT.ActualWidth} vs {width}");
		}
		finally
		{
			FeatureConfiguration.Font.TextScaleFactor = originalOverride;
			global::Uno.UI.Xaml.Core.CoreServices.Instance.UpdateFontScale(originalOverride ?? 1.0);
		}
	}

	[TestMethod]
	public async Task When_TextBox_Narrows_Layout_Matches_A_Fresh_TextBox()
	{
		// A TextBox's display block measures trailing spaces and adds the caret thickness to its size: check every caret
		// position, including after the trailing spaces, once narrowed, against a TextBox created at that width.
		const string text = "Hello world   ";
		TextBox Create(double width) => new() { Text = text, Width = width, TextAlignment = TextAlignment.Right };
		var SUT = Create(300);
		var panel = new StackPanel { Children = { SUT } };
		WindowHelper.WindowContent = panel;
		await WindowHelper.WaitForLoaded(SUT);
		await WaitForFontsLoaded(SUT.TextBoxView!.DisplayBlock);
		Assert.IsFalse(Layout(SUT.TextBoxView.DisplayBlock).KeepsShaping, "A TextBox's display block shapes its text for each layout.");

		SUT.Width = 200;
		var fresh = Create(200);
		panel.Children.Add(fresh);
		await WindowHelper.WaitForLoaded(fresh);
		await WindowHelper.WaitForIdle();

		AssertSameCharacterRects(fresh.TextBoxView!.DisplayBlock, SUT.TextBoxView.DisplayBlock, "after narrowing");
	}

	[TestMethod]
	public async Task When_TextBox_Default_Alignment_Comes_From_The_Text()
	{
		// A TextBox with the default TextAlignment passes no alignment to the layout, which then takes it from the first
		// bidi run: Right for text that starts in Hebrew. Check it after narrowing.
		const string text = "שלום world";
		TextBox Create(double width) => new() { Text = text, Width = width };
		var SUT = Create(300);
		var panel = new StackPanel { Children = { SUT } };
		WindowHelper.WindowContent = panel;
		await WindowHelper.WaitForLoaded(SUT);
		await WaitForFontsLoaded(SUT.TextBoxView!.DisplayBlock);

		SUT.Width = 200;
		var fresh = Create(200);
		panel.Children.Add(fresh);
		await WindowHelper.WaitForLoaded(fresh);
		await WindowHelper.WaitForIdle();

		Assert.AreEqual(TextAlignment.Right, ((UnicodeText)SUT.TextBoxView.DisplayBlock.ParsedText).TextAlignment);
		AssertSameCharacterRects(fresh.TextBoxView!.DisplayBlock, SUT.TextBoxView.DisplayBlock, "after narrowing");
	}

	// At both edges of a layout's reuse range, the reused layout must equal a block laid out fresh at that width.
	private static UnicodeText Layout(TextBlock textBlock) => (UnicodeText)textBlock.ParsedText;

	// The block's layout, which must keep its shaping for the next one.
	private static UnicodeText KeptShaping(TextBlock textBlock)
	{
		var layout = Layout(textBlock);
		Assert.IsTrue(layout.KeepsShaping, "The layout keeps no shaping.");
		return layout;
	}

	private static void AssertSameCharacterRects(TextBlock expected, TextBlock actual, string context)
	{
		var length = actual.Inlines.TraversedTree.leafTree.Sum(inline => inline.GetText()?.Length ?? 0);
		for (var index = 0; index <= length; index++)
		{
			Assert.AreEqual(expected.ParsedText.GetRectForIndex(index), actual.ParsedText.GetRectForIndex(index), $"Rect of index {index} {context}");
		}
	}

	// A fallback font (emoji, Hebrew, Arabic) may be fetched asynchronously, and its arrival legitimately shapes the text
	// again. Wait for every font the text needs, then for the layouts that follow, so the shaping checks afterwards hold.
	private static async Task WaitForFontsLoaded(TextBlock textBlock)
	{
		var size = (float)textBlock.FontSize;
		var (weight, stretch, style) = (textBlock.FontWeight, textBlock.FontStretch, textBlock.FontStyle);
		var primary = await FontDetailsCache.GetFont(textBlock.FontFamily?.Source, size, weight, stretch, style).loadedTask;
		await IgnoreFailure(FontDetailsCache.GetFont(FeatureConfiguration.Font.SymbolsFont, size, weight, stretch, style).loadedTask);
		var text = string.Concat(textBlock.Inlines.TraversedTree.leafTree.Select(inline => inline.GetText()));
		foreach (var rune in text.EnumerateRunes())
		{
			if (!primary.SKFont.ContainsGlyph(rune.Value))
			{
				await IgnoreFailure(FontDetailsCache.GetFontForCodepoint(rune.Value, size, weight, stretch, style));
			}
		}

		// The loads re-invalidate the text through the dispatcher: wait until no layout comes for a few idle passes.
		var stablePasses = 0;
		for (var i = 0; i < 100 && stablePasses < 3; i++)
		{
			var layout = textBlock.ParsedText;
			await Task.Delay(50);
			await WindowHelper.WaitForIdle();
			stablePasses = ReferenceEquals(layout, textBlock.ParsedText) ? stablePasses + 1 : 0;
		}

		Assert.AreEqual(3, stablePasses, "The text kept being laid out again after its fonts loaded.");

		static async Task IgnoreFailure(Task task)
		{
			try
			{
				await task;
			}
			catch (Exception)
			{
				// A font that fails to load leaves the text on its fallback, which is what the layout then keeps.
			}
		}
	}
}
#endif
