using System;
using System.IO;
using System.Threading.Tasks;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Documents;
using Microsoft.UI.Xaml.Media;
using Windows.Foundation;
using Windows.Storage;
using static Private.Infrastructure.TestServices;

#nullable enable

namespace Uno.UI.RuntimeTests.Tests.Windows_UI_Xaml_Controls
{
	// A line is as tall as the font asks, line gap included, and its baseline sits where WinUI puts it
	// (CCompositeFontFamily::DetermineDefaultLineMetrics, CTextBlock::GetLineHeight). The expected values are computed
	// from the font file's own metrics, so the tests hold for any font and on native WinUI.
	[TestClass]
	[RunsOnUIThread]
	public class Given_TextLineMetrics
	{
		// The same ascent (1900), descent (500) and line gap (400) of 2048 in hhea and in the OS/2 typo and win metrics,
		// with USE_TYPO_METRICS, so every font backend (DirectWrite, FreeType, CoreText) reads the same line.
		private const string LineGapFont = "ms-appx:///Uno.UI.RuntimeTests/Assets/Fonts/UnoLineGapTest.ttf";
		private const string LineGapFontFamily = LineGapFont + "#Uno Line Gap Test";

		// Layout keeps metrics in floats; DirectWrite scales design units the same way.
		private const double Tolerance = 0.05;

		[TestMethod]
		[DataRow(12.0)]
		[DataRow(14.0)]
		[DataRow(20.0)]
		[DataRow(24.0)]
		[DataRow(36.0)]
		[GitHubWorkItem("https://github.com/unoplatform/uno/issues/26807")]
		public async Task When_Natural_Line_Includes_Line_Gap(double fontSize)
		{
			var metrics = FontMetrics.Parse(await ReadAppFileAsync(LineGapFont));

			await AssertNaturalLines(LineGapFontFamily, fontSize, metrics);
		}

		// System fonts with and without a line gap, with DirectWrite's reading of their tables.
		[TestMethod]
		[PlatformCondition(ConditionMode.Include, RuntimeTestPlatforms.SkiaWin32 | RuntimeTestPlatforms.NativeWinUI)]
		[DataRow("Segoe UI", "segoeui.ttf", 14.0)]
		[DataRow("Segoe UI", "segoeui.ttf", 24.0)]
		[DataRow("Arial", "arial.ttf", 14.0)]
		[DataRow("Arial", "arial.ttf", 24.0)]
		[DataRow("Times New Roman", "times.ttf", 20.0)]
		[DataRow("Consolas", "consola.ttf", 14.0)]
		[DataRow("Bahnschrift", "bahnschrift.ttf", 14.0)]
		[DataRow("Bahnschrift", "bahnschrift.ttf", 36.0)]
		[DataRow("Yu Gothic", "YuGothR.ttc", 14.0)]
		[DataRow("Yu Gothic", "YuGothR.ttc", 24.0)]
		[GitHubWorkItem("https://github.com/unoplatform/uno/issues/26807")]
		public async Task When_Natural_Line_Matches_DirectWrite_Metrics(string family, string fileName, double fontSize)
		{
			var path = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Fonts), fileName);
			if (!File.Exists(path))
			{
				Assert.Inconclusive($"{path} is not installed");
			}

			await AssertNaturalLines(family, fontSize, FontMetrics.Parse(File.ReadAllBytes(path)));
		}

		[TestMethod]
		[DataRow(TextLineBounds.Full)]
		[DataRow(TextLineBounds.TrimToCapHeight)]
		[DataRow(TextLineBounds.TrimToBaseline)]
		[DataRow(TextLineBounds.Tight)]
		[GitHubWorkItem("https://github.com/unoplatform/uno/issues/26807")]
		public async Task When_TextLineBounds(TextLineBounds textLineBounds)
		{
			const double fontSize = 20;
			var metrics = FontMetrics.Parse(await ReadAppFileAsync(LineGapFont));
			var (baseline, lineSpacing) = metrics.GetTextLineBoundsMetrics(textLineBounds, fontSize);

			var one = new TextBlock { FontFamily = new FontFamily(LineGapFontFamily), FontSize = fontSize, Text = "Ag", TextLineBounds = textLineBounds, UseLayoutRounding = false };
			var two = new TextBlock { FontFamily = new FontFamily(LineGapFontFamily), FontSize = fontSize, Text = "Ag\nAg", TextLineBounds = textLineBounds, UseLayoutRounding = false };
			await Load(one, two);

			Assert.AreEqual(lineSpacing, one.DesiredSize.Height, Tolerance, "One line");
			Assert.AreEqual(2 * lineSpacing, two.DesiredSize.Height, Tolerance, "Two lines");
			Assert.AreEqual(baseline, one.BaselineOffset, Tolerance, "Baseline");
		}

		// CTextBlock::GetLineHeight and GetLineStackingOffset, and ParagraphNode::ApplyLineStackingStrategy for the
		// paragraphs of a RichTextBlock.
		[TestMethod]
		[DataRow(false, LineStackingStrategy.MaxHeight, 2.0)]
		[DataRow(false, LineStackingStrategy.MaxHeight, 0.5)]
		[DataRow(false, LineStackingStrategy.BlockLineHeight, 2.0)]
		[DataRow(false, LineStackingStrategy.BlockLineHeight, 0.5)]
		[DataRow(false, LineStackingStrategy.BaselineToBaseline, 2.0)]
		[DataRow(false, LineStackingStrategy.BaselineToBaseline, 0.5)]
		[DataRow(true, LineStackingStrategy.MaxHeight, 2.0)]
		[DataRow(true, LineStackingStrategy.BlockLineHeight, 2.0)]
		[DataRow(true, LineStackingStrategy.BlockLineHeight, 0.5)]
		[DataRow(true, LineStackingStrategy.BaselineToBaseline, 2.0)]
		[DataRow(true, LineStackingStrategy.BaselineToBaseline, 0.5)]
		[GitHubWorkItem("https://github.com/unoplatform/uno/issues/26807")]
		public async Task When_LineHeight_And_LineStackingStrategy(bool richTextBlock, LineStackingStrategy strategy, double lineHeightFactor)
		{
			const double fontSize = 20;
			var metrics = FontMetrics.Parse(await ReadAppFileAsync(LineGapFont));
			var (fontBaseline, fontLineSpacing) = metrics.GetTextLineBoundsMetrics(TextLineBounds.Full, fontSize);
			var lineHeight = fontSize * lineHeightFactor;
			var ratio = fontBaseline / fontLineSpacing;

			double oneLine, twoLines, baseline;
			switch (strategy)
			{
				case LineStackingStrategy.MaxHeight:
					oneLine = Math.Max(lineHeight, fontLineSpacing);
					twoLines = 2 * oneLine;
					baseline = fontBaseline;
					break;
				case LineStackingStrategy.BlockLineHeight:
					oneLine = lineHeight;
					twoLines = 2 * lineHeight;
					baseline = lineHeight * ratio;
					break;
				default:
					// Lines are LineHeight apart; the first line loses what sits above the font's own baseline, the
					// last the rest of the difference. Each paragraph of a RichTextBlock is its own first and last line.
					oneLine = lineHeight - (lineHeight - fontLineSpacing) * ratio;
					twoLines = richTextBlock ? 2 * oneLine : 2 * lineHeight - (lineHeight - fontLineSpacing);
					baseline = fontBaseline;
					break;
			}

			FrameworkElement one, two;
			if (richTextBlock)
			{
				one = CreateRichTextBlock(LineGapFontFamily, fontSize, 1, rtb => { rtb.LineHeight = lineHeight; rtb.LineStackingStrategy = strategy; });
				two = CreateRichTextBlock(LineGapFontFamily, fontSize, 2, rtb => { rtb.LineHeight = lineHeight; rtb.LineStackingStrategy = strategy; });
			}
			else
			{
				one = new TextBlock { FontFamily = new FontFamily(LineGapFontFamily), FontSize = fontSize, Text = "Ag", LineHeight = lineHeight, LineStackingStrategy = strategy, UseLayoutRounding = false };
				two = new TextBlock { FontFamily = new FontFamily(LineGapFontFamily), FontSize = fontSize, Text = "Ag\nAg", LineHeight = lineHeight, LineStackingStrategy = strategy, UseLayoutRounding = false };
			}

			await Load(one, two);

			Assert.AreEqual(oneLine, one.DesiredSize.Height, Tolerance, "One line");
			Assert.AreEqual(twoLines, two.DesiredSize.Height, Tolerance, "Two lines");
			Assert.AreEqual(baseline, one is TextBlock tb ? tb.BaselineOffset : ((RichTextBlock)one).BaselineOffset, Tolerance, "Baseline");
		}

		// MaxLines cutting a TextBlock: CTextBlock::GetLineStackingOffset counts every line of the text, so the lines shown
		// lose LineHeight - spacing in all with BaselineToBaseline as soon as the text has more than one line.
		[TestMethod]
		[DataRow(LineStackingStrategy.BaselineToBaseline, 2.0, 2, 1)]
		[DataRow(LineStackingStrategy.BaselineToBaseline, 2.0, 3, 1)]
		[DataRow(LineStackingStrategy.BaselineToBaseline, 2.0, 3, 2)]
		[DataRow(LineStackingStrategy.BaselineToBaseline, 0.5, 2, 1)]
		[DataRow(LineStackingStrategy.BaselineToBaseline, 0.5, 3, 2)]
		[DataRow(LineStackingStrategy.BlockLineHeight, 2.0, 3, 2)]
		[DataRow(LineStackingStrategy.BlockLineHeight, 0.5, 3, 1)]
		[GitHubWorkItem("https://github.com/unoplatform/uno/issues/26807")]
		public async Task When_MaxLines_Cuts_The_Text(LineStackingStrategy strategy, double lineHeightFactor, int lines, int maxLines)
		{
			const double fontSize = 20;
			var metrics = FontMetrics.Parse(await ReadAppFileAsync(LineGapFont));
			var (fontBaseline, fontLineSpacing) = metrics.GetTextLineBoundsMetrics(TextLineBounds.Full, fontSize);
			var lineHeight = fontSize * lineHeightFactor;
			var shown = Math.Min(lines, maxLines);
			var expected = strategy is LineStackingStrategy.BlockLineHeight
				? shown * lineHeight
				: shown * lineHeight - (lineHeight - fontLineSpacing);

			var textBlock = new TextBlock
			{
				FontFamily = new FontFamily(LineGapFontFamily),
				FontSize = fontSize,
				Text = string.Join("\n", System.Linq.Enumerable.Repeat("Ag", lines)),
				LineHeight = lineHeight,
				LineStackingStrategy = strategy,
				MaxLines = maxLines,
				UseLayoutRounding = false,
			};
			await Load(textBlock);

			Assert.AreEqual(expected, textBlock.DesiredSize.Height, Tolerance, "Height");
			Assert.AreEqual(strategy is LineStackingStrategy.BlockLineHeight ? lineHeight * fontBaseline / fontLineSpacing : fontBaseline, textBlock.BaselineOffset, Tolerance, "Baseline");
		}

		// Runs of other fonts and sizes on one line: the line takes the tallest ascent and the tallest descent
		// (with its line gap) of its runs.
		[TestMethod]
		[GitHubWorkItem("https://github.com/unoplatform/uno/issues/26807")]
		public async Task When_Runs_Of_Different_Sizes_Share_A_Line()
		{
			var metrics = FontMetrics.Parse(await ReadAppFileAsync(LineGapFont));
			var (_, smallSpacing) = metrics.GetTextLineBoundsMetrics(TextLineBounds.Full, 20);
			var (largeBaseline, largeSpacing) = metrics.GetTextLineBoundsMetrics(TextLineBounds.Full, 30);

			var textBlock = new TextBlock { FontFamily = new FontFamily(LineGapFontFamily), FontSize = 20, UseLayoutRounding = false };
			textBlock.Inlines.Add(new Run { Text = "Ag" });
			textBlock.Inlines.Add(new Run { Text = "Ag", FontSize = 30 });
			textBlock.Inlines.Add(new LineBreak());
			textBlock.Inlines.Add(new Run { Text = "Ag" });
			await Load(textBlock);

			Assert.AreEqual(largeSpacing + smallSpacing, textBlock.DesiredSize.Height, Tolerance, "Height");
			Assert.AreEqual(largeBaseline, textBlock.BaselineOffset, Tolerance, "Baseline");
		}

		// A character the declared font lacks is drawn with a fallback font. Its ascent and descent still enter the line
		// (WinUI takes a line's metrics from the declared family only), but its line gap doesn't: here the fallback is
		// shorter than the declared font without its gap and taller with it, so the line stays the declared font's.
		[TestMethod]
		[PlatformCondition(ConditionMode.Exclude, RuntimeTestPlatforms.NativeWinUI)]
		[GitHubWorkItem("https://github.com/unoplatform/uno/issues/26807")]
		public async Task When_Fallback_Font_Has_A_Line_Gap()
		{
#if HAS_UNO
			const float fontSize = 20;
			const string declared = "ms-appx:///Assets/Fonts/OpenSans/OpenSans-Regular.ttf#Open Sans";
			var original = global::Uno.UI.Composition.Drawing.FontProvider.Current;
			global::Uno.UI.Composition.Drawing.FontProvider.Current = new LineGapFallbackProvider(original, await ReadAppFileAsync(LineGapFont));
			try
			{
				var reference = new TextBlock { FontFamily = new FontFamily(declared), FontSize = fontSize, Text = "Ag", UseLayoutRounding = false };
				var withFallback = new TextBlock { FontFamily = new FontFamily(declared), FontSize = fontSize, Text = "Ag" + (char)FallbackCodepoint, UseLayoutRounding = false };
				await Load(reference, withFallback);

				Assert.AreEqual(reference.DesiredSize.Height, withFallback.DesiredSize.Height, Tolerance, "Height");
				Assert.AreEqual(reference.BaselineOffset, withFallback.BaselineOffset, Tolerance, "Baseline");
			}
			finally
			{
				global::Uno.UI.Composition.Drawing.FontProvider.Current = original;
			}
#else
			await Task.CompletedTask;
#endif
		}

		[TestMethod]
		[GitHubWorkItem("https://github.com/unoplatform/uno/issues/26807")]
		public async Task When_Line_Is_Centered_In_Taller_Box()
		{
			const double fontSize = 24;
			const double boxHeight = 100;
			var metrics = FontMetrics.Parse(await ReadAppFileAsync(LineGapFont));
			var (baseline, lineSpacing) = metrics.GetTextLineBoundsMetrics(TextLineBounds.Full, fontSize);

			var textBlock = new TextBlock { FontFamily = new FontFamily(LineGapFontFamily), FontSize = fontSize, Text = "Ag", VerticalAlignment = VerticalAlignment.Center, UseLayoutRounding = false };
			var box = new Border { Height = boxHeight, Width = 200, Child = textBlock, UseLayoutRounding = false };
			await Load(box);

			var top = textBlock.TransformToVisual(box).TransformPoint(new Point(0, 0)).Y;
			Assert.AreEqual((boxHeight - lineSpacing) / 2, top, Tolerance, "Top of the line");
			Assert.AreEqual((boxHeight - lineSpacing) / 2 + baseline, top + textBlock.BaselineOffset, Tolerance, "Baseline");
		}

		// The controls that host a line: their height is their own chrome plus the line, rounded up to a physical pixel. A
		// TextBox line leaves the line gap out, as WinUI's RichEdit-based TextBox does. The sizes are ones where rounding up
		// and WinUI's TextBox rounding to the nearest pixel agree at scale 1, so only the line gap is tested here.
		[TestMethod]
		[DataRow(16.0)]
		[DataRow(32.0)]
		[GitHubWorkItem("https://github.com/unoplatform/uno/issues/26807")]
		public async Task When_Control_Hosts_A_Line(double fontSize)
		{
			var metrics = FontMetrics.Parse(await ReadAppFileAsync(LineGapFont));
			var scale = WindowHelper.XamlRoot.RasterizationScale;
			var line = Math.Ceiling(metrics.GetTextLineBoundsMetrics(TextLineBounds.Full, fontSize).lineSpacing * scale) / scale;
			var textBoxLine = Math.Ceiling(metrics.GetTextLineBoundsMetrics(TextLineBounds.Full, fontSize, includeLineGap: false).lineSpacing * scale) / scale;

			var button = new Button { FontFamily = new FontFamily(LineGapFontFamily), FontSize = fontSize, Content = "Ag" };
			var textBox = new TextBox { FontFamily = new FontFamily(LineGapFontFamily), FontSize = fontSize, Text = "Ag", MinHeight = 0 };
			// With the default layout rounding: WinUI passes UseLayoutRounding down the template.
			await Load(roundLayout: true, button, textBox);

			Assert.AreEqual(line + Vertical(button.Padding) + Vertical(button.BorderThickness), button.ActualHeight, Tolerance, "Button");
			Assert.AreEqual(textBoxLine + Vertical(textBox.Padding) + Vertical(textBox.BorderThickness), textBox.ActualHeight, Tolerance, "TextBox");

			static double Vertical(Thickness thickness) => thickness.Top + thickness.Bottom;
		}

		private static async Task AssertNaturalLines(string fontFamily, double fontSize, FontMetrics metrics)
		{
			var (baseline, lineSpacing) = metrics.GetTextLineBoundsMetrics(TextLineBounds.Full, fontSize);

			var textBlock = new TextBlock { FontFamily = new FontFamily(fontFamily), FontSize = fontSize, Text = "Ag", UseLayoutRounding = false };
			var twoLineTextBlock = new TextBlock { FontFamily = new FontFamily(fontFamily), FontSize = fontSize, Text = "Ag\nAg", UseLayoutRounding = false };
			var richTextBlock = CreateRichTextBlock(fontFamily, fontSize, 2, null);
			await Load(textBlock, twoLineTextBlock, richTextBlock);

			Assert.AreEqual(lineSpacing, textBlock.DesiredSize.Height, Tolerance, "TextBlock, one line");
			Assert.AreEqual(2 * lineSpacing, twoLineTextBlock.DesiredSize.Height, Tolerance, "TextBlock, two lines");
			Assert.AreEqual(baseline, textBlock.BaselineOffset, Tolerance, "TextBlock baseline");
			Assert.AreEqual(2 * lineSpacing, richTextBlock.DesiredSize.Height, Tolerance, "RichTextBlock, two paragraphs");
			Assert.AreEqual(baseline, richTextBlock.BaselineOffset, Tolerance, "RichTextBlock baseline");
		}

		private static RichTextBlock CreateRichTextBlock(string fontFamily, double fontSize, int paragraphs, Action<RichTextBlock>? configure)
		{
			var richTextBlock = new RichTextBlock { FontFamily = new FontFamily(fontFamily), FontSize = fontSize, UseLayoutRounding = false };
			configure?.Invoke(richTextBlock);
			for (var i = 0; i < paragraphs; i++)
			{
				var paragraph = new Paragraph();
				paragraph.Inlines.Add(new Run { Text = "Ag" });
				richTextBlock.Blocks.Add(paragraph);
			}

			return richTextBlock;
		}

		private static Task Load(params FrameworkElement[] elements) => Load(roundLayout: false, elements);

		private static async Task Load(bool roundLayout, params FrameworkElement[] elements)
		{
			var panel = new StackPanel { HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top, UseLayoutRounding = roundLayout };
			foreach (var element in elements)
			{
				element.HorizontalAlignment = HorizontalAlignment.Left;
				panel.Children.Add(element);
			}

			WindowHelper.WindowContent = panel;
			await WindowHelper.WaitForLoaded(panel);
			await WindowHelper.WaitForIdle();
		}

		private static async Task<byte[]> ReadAppFileAsync(string uri)
		{
			var file = await StorageFile.GetFileFromApplicationUriAsync(new Uri(uri));
			using var stream = await file.OpenStreamForReadAsync();
			using var copy = new MemoryStream();
			await stream.CopyToAsync(copy);
			return copy.ToArray();
		}

#if HAS_UNO
		private const int FallbackCodepoint = 0x65E5; // 日, which neither Open Sans nor the symbols font has

		// Resolves FallbackCodepoint to the line-gap test font, as a platform's font fallback would.
		private sealed class LineGapFallbackProvider(global::Uno.UI.Composition.Drawing.IFontProvider inner, byte[] fallbackFont) : global::Uno.UI.Composition.Drawing.IFontProvider
		{
			public global::Uno.UI.Composition.Drawing.IFont? CreateFont(byte[] data, string? familyNameHint, Windows.UI.Text.FontWeight weight, Windows.UI.Text.FontStretch stretch, Windows.UI.Text.FontStyle style, float fontSize)
				=> inner.CreateFont(data, familyNameHint, weight, stretch, style, fontSize);

			public global::Uno.UI.Composition.Drawing.IFont? MatchFamily(string familyName, Windows.UI.Text.FontWeight weight, Windows.UI.Text.FontStretch stretch, Windows.UI.Text.FontStyle style, float fontSize)
				=> inner.MatchFamily(familyName, weight, stretch, style, fontSize);

			public ValueTask<global::Uno.UI.Composition.Drawing.IFont?> MatchFamilyAsync(string familyName, Windows.UI.Text.FontWeight weight, Windows.UI.Text.FontStretch stretch, Windows.UI.Text.FontStyle style, float fontSize)
				=> inner.MatchFamilyAsync(familyName, weight, stretch, style, fontSize);

			public ValueTask<global::Uno.UI.Composition.Drawing.IFont?> MatchCharacterAsync(int codepoint, Windows.UI.Text.FontWeight weight, Windows.UI.Text.FontStretch stretch, Windows.UI.Text.FontStyle style, float fontSize)
				=> codepoint == FallbackCodepoint
					? new(inner.CreateFont(fallbackFont, null, weight, stretch, style, fontSize))
					: inner.MatchCharacterAsync(codepoint, weight, stretch, style, fontSize);

			public global::Uno.UI.Composition.Drawing.IFont GetDefaultFont(Windows.UI.Text.FontWeight weight, Windows.UI.Text.FontStretch stretch, Windows.UI.Text.FontStyle style, float fontSize)
				=> inner.GetDefaultFont(weight, stretch, style, fontSize);
		}
#endif

		// The vertical metrics DirectWrite reads from an OpenType file: the OS/2 typo metrics when USE_TYPO_METRICS is
		// set, otherwise the OS/2 win metrics with the hhea line spacing's excess as the line gap.
		private sealed record FontMetrics(int UnitsPerEm, int Ascent, int Descent, int LineGap, int CapHeight)
		{
			public (double baseline, double lineSpacing) GetTextLineBoundsMetrics(TextLineBounds textLineBounds, double fontSize, bool includeLineGap = true)
			{
				var scale = fontSize / UnitsPerEm;
				var baseline = Ascent * scale;
				var lineSpacing = (Ascent + Descent + (includeLineGap ? LineGap : 0)) * scale;
				var capHeight = CapHeight * scale;

				// CCompositeFontFamily::GetTextLineBoundsMetrics
				return textLineBounds switch
				{
					TextLineBounds.TrimToCapHeight => (capHeight, lineSpacing - baseline + capHeight),
					TextLineBounds.TrimToBaseline => (baseline, baseline),
					TextLineBounds.Tight => (capHeight, capHeight),
					_ => (baseline, lineSpacing),
				};
			}

			public static FontMetrics Parse(byte[] data)
			{
				// A collection's first font.
				var font = ReadTag(data, 0) == "ttcf" ? (int)U32(data, 12) : 0;
				int head = 0, hhea = 0, os2 = 0;
				var tableCount = U16(data, font + 4);
				for (var i = 0; i < tableCount; i++)
				{
					var record = font + 12 + i * 16;
					var offset = (int)U32(data, record + 8);
					switch (ReadTag(data, record))
					{
						case "head": head = offset; break;
						case "hhea": hhea = offset; break;
						case "OS/2": os2 = offset; break;
					}
				}

				var unitsPerEm = U16(data, head + 18);
				var hheaSpacing = S16(data, hhea + 4) - S16(data, hhea + 6) + S16(data, hhea + 8);
				var capHeight = U16(data, os2) >= 2 ? S16(data, os2 + 88) : 0;
				if ((U16(data, os2 + 62) & 0x80) != 0)
				{
					return new(unitsPerEm, S16(data, os2 + 68), -S16(data, os2 + 70), Math.Max(0, (int)S16(data, os2 + 72)), capHeight);
				}

				var winAscent = U16(data, os2 + 74);
				var winDescent = U16(data, os2 + 76);
				return new(unitsPerEm, winAscent, winDescent, Math.Max(0, hheaSpacing - winAscent - winDescent), capHeight);
			}

			private static string ReadTag(byte[] data, int offset) => System.Text.Encoding.ASCII.GetString(data, offset, 4);

			private static int U16(byte[] data, int offset) => (data[offset] << 8) | data[offset + 1];

			private static short S16(byte[] data, int offset) => (short)U16(data, offset);

			private static uint U32(byte[] data, int offset) => (uint)((data[offset] << 24) | (data[offset + 1] << 16) | (data[offset + 2] << 8) | data[offset + 3]);
		}
	}
}
