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

		// Open Sans reaches higher above the baseline than the line-gap font, and less far below it.
		private const string OpenSansFont = "ms-appx:///Assets/Fonts/OpenSans/OpenSans-Regular.ttf";
		private const string OpenSansFontFamily = OpenSansFont + "#Open Sans";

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

		// A character the declared font lacks is drawn with a fallback font, whose line gap doesn't enter the line either:
		// here the fallback is shorter than the declared font without its gap and taller with it.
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

		// LineServicesGetRunTextMetrics takes a run's metrics from its declared family's regular face
		// (CCompositeFontFamily::DetermineDefaultLineMetrics), so neither a fallback font nor a bold or italic face moves
		// the line. On Windows, Arial falls back to taller fonts for these characters. WinUI's TextBox and RichEditBox lay
		// text out with RichEdit, whose lines follow the fallback font in a RichEditBox and a single-line TextBox, and not
		// in a TextBox that accepts returns or wraps. The italic Arial row passes without the fix too (Arial's italic face has
		// the regular metrics): it pins WinUI's behavior with a real font.
		[TestMethod]
		[PlatformCondition(ConditionMode.Include, RuntimeTestPlatforms.SkiaWin32 | RuntimeTestPlatforms.NativeWinUI)]
		[DataRow("Ag\u65E5\u672C", false, false)]
		[DataRow("Ag\U0001F600", false, false)]
		[DataRow("Ag\u0E01\u0E32", false, false)]
		[DataRow("Ag\u2605", false, false)]
		[DataRow("Ag\u65E5\u672C", true, false)]
		[DataRow("Ag", false, true)]
		[GitHubWorkItem("https://github.com/unoplatform/uno/issues/26830")]
		public async Task When_Line_Has_Fallback_Or_Styled_Text(string text, bool bold, bool italic)
		{
			const double fontSize = 14;
			var path = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Fonts), "arial.ttf");
			if (!File.Exists(path))
			{
				Assert.Inconclusive($"{path} is not installed");
			}

			var (baseline, lineSpacing) = FontMetrics.Parse(File.ReadAllBytes(path)).GetTextLineBoundsMetrics(TextLineBounds.Full, fontSize);
			var family = new FontFamily("Arial");
			var weight = bold ? Microsoft.UI.Text.FontWeights.Bold : Microsoft.UI.Text.FontWeights.Normal;
			var style = italic ? Windows.UI.Text.FontStyle.Italic : Windows.UI.Text.FontStyle.Normal;

			var textBlock = new TextBlock { FontFamily = family, FontSize = fontSize, Text = text, FontWeight = weight, FontStyle = style, UseLayoutRounding = false };
			var spanned = new TextBlock { FontFamily = family, FontSize = fontSize, UseLayoutRounding = false };
			spanned.Inlines.Add(new Run { Text = "Ag" });
			spanned.Inlines.Add(new Run { Text = text, FontWeight = weight, FontStyle = style });
			var richTextBlock = new RichTextBlock { FontFamily = family, FontSize = fontSize, UseLayoutRounding = false };
			var paragraph = new Paragraph();
			paragraph.Inlines.Add(new Run { Text = "Ag" });
			paragraph.Inlines.Add(new Run { Text = text, FontWeight = weight, FontStyle = style });
			richTextBlock.Blocks.Add(paragraph);
			var referenceTextBox = new TextBox { FontFamily = family, FontSize = fontSize, Text = "Ag", AcceptsReturn = true, MinHeight = 0 };
			var textBox = new TextBox { FontFamily = family, FontSize = fontSize, Text = text, FontWeight = weight, FontStyle = style, AcceptsReturn = true, MinHeight = 0 };
			// Only the first line holds the text: the second line starts where it would without it.
			var referenceTwoLines = new TextBox { FontFamily = family, FontSize = fontSize, AcceptsReturn = true, Text = "Ag\rAg", MinHeight = 0 };
			var twoLines = new TextBox { FontFamily = family, FontSize = fontSize, AcceptsReturn = true, Text = text + "\rAg", FontWeight = weight, FontStyle = style, MinHeight = 0 };
			var referenceSingleLine = new TextBox { FontFamily = family, FontSize = fontSize, Text = "Ag", MinHeight = 0 };
			var singleLine = new TextBox { FontFamily = family, FontSize = fontSize, Text = text, FontWeight = weight, FontStyle = style, MinHeight = 0 };
			// Two lines each: a RichEditBox's template keeps a one-line box at its minimum height.
			var referenceRichEditBox = new RichEditBox { FontFamily = family, FontSize = fontSize, MinHeight = 0, Width = 200 };
			var richEditBox = new RichEditBox { FontFamily = family, FontSize = fontSize, MinHeight = 0, Width = 200 };
			await Load(textBlock, spanned, richTextBlock, referenceTextBox, textBox, referenceTwoLines, twoLines, referenceSingleLine, singleLine, referenceRichEditBox, richEditBox);
			referenceRichEditBox.Document.SetText(Microsoft.UI.Text.TextSetOptions.None, "Ag\rAg");
			richEditBox.Document.SetText(Microsoft.UI.Text.TextSetOptions.None, "Ag\r" + text);
			await WindowHelper.WaitForIdle();

			Assert.AreEqual(lineSpacing, textBlock.DesiredSize.Height, Tolerance, "TextBlock height");
			Assert.AreEqual(baseline, textBlock.BaselineOffset, Tolerance, "TextBlock baseline");
			Assert.AreEqual(lineSpacing, spanned.DesiredSize.Height, Tolerance, "TextBlock with runs, height");
			Assert.AreEqual(baseline, spanned.BaselineOffset, Tolerance, "TextBlock with runs, baseline");
			Assert.AreEqual(lineSpacing, richTextBlock.DesiredSize.Height, Tolerance, "RichTextBlock height");
			Assert.AreEqual(baseline, richTextBlock.BaselineOffset, Tolerance, "RichTextBlock baseline");
			Assert.AreEqual(referenceTextBox.ActualHeight, textBox.ActualHeight, Tolerance, "TextBox height");
			Assert.AreEqual(referenceTwoLines.ActualHeight, twoLines.ActualHeight, Tolerance, "TextBox height, two lines");
			if (text != "Ag")
			{
				Assert.IsTrue(singleLine.ActualHeight > referenceSingleLine.ActualHeight + 1, $"Single-line TextBox height {singleLine.ActualHeight}, {referenceSingleLine.ActualHeight} without the fallback");
				Assert.IsTrue(richEditBox.ActualHeight > referenceRichEditBox.ActualHeight + 1, $"RichEditBox height {richEditBox.ActualHeight}, {referenceRichEditBox.ActualHeight} without the fallback");
			}
		}

		// A paragraph's line break, which Arial has no glyph for, doesn't bring a fallback font's height into a RichEditBox
		// line: both lines are as tall, give or take the rounding of their rectangles to whole pixels.
		[TestMethod]
		[PlatformCondition(ConditionMode.Include, RuntimeTestPlatforms.SkiaWin32 | RuntimeTestPlatforms.NativeWinUI)]
		[GitHubWorkItem("https://github.com/unoplatform/uno/issues/26830")]
		public async Task When_RichEditBox_Line_Ends_In_A_Line_Break()
		{
			var richEditBox = new RichEditBox { FontFamily = new FontFamily("Arial"), FontSize = 14, Width = 200 };
			await Load(richEditBox);
			richEditBox.Document.SetText(Microsoft.UI.Text.TextSetOptions.None, "Ag\rAg");
			await WindowHelper.WaitForIdle();

			richEditBox.Document.GetRange(0, 1).GetRect(Microsoft.UI.Text.PointOptions.None, out var first, out _);
			richEditBox.Document.GetRange(3, 4).GetRect(Microsoft.UI.Text.PointOptions.None, out var last, out _);
			Assert.AreEqual(last.Height, first.Height, 1, $"Line heights {first.Height} and {last.Height}");
		}

		// A PasswordBox is a single-line RichEdit box on WinUI: a revealed password grows with a fallback font, as a
		// single-line TextBox does. Masked, the bullets come from the declared font. At 40 px the line is taller than the
		// template's minimum height.
		[TestMethod]
		[PlatformCondition(ConditionMode.Include, RuntimeTestPlatforms.SkiaWin32 | RuntimeTestPlatforms.NativeWinUI)]
		[GitHubWorkItem("https://github.com/unoplatform/uno/issues/26830")]
		public async Task When_PasswordBox_Has_A_Fallback_Character()
		{
			PasswordBox Create(string password, PasswordRevealMode mode)
				=> new PasswordBox { FontFamily = new FontFamily("Arial"), FontSize = 40, Width = 300, PasswordRevealMode = mode, Password = password };

			var reference = Create("Ag", PasswordRevealMode.Visible);
			var revealed = Create("Ag\u65E5\u672C", PasswordRevealMode.Visible);
			var maskedReference = Create("Ag", PasswordRevealMode.Hidden);
			var masked = Create("Ag\u65E5\u672C", PasswordRevealMode.Hidden);
			await Load(roundLayout: true, reference, revealed, maskedReference, masked);

			Assert.IsTrue(revealed.ActualHeight > reference.ActualHeight + 1, $"Revealed height {revealed.ActualHeight}, {reference.ActualHeight} without the fallback");
			Assert.AreEqual(maskedReference.ActualHeight, masked.ActualHeight, Tolerance, "Masked height");
		}

		// The same everywhere, through a test font provider: the fallback font and the bold and italic faces of
		// ScaledFaceFamily are the line-gap font at 1.5 times the size, so each would make the line taller.
		[TestMethod]
		[PlatformCondition(ConditionMode.Exclude, RuntimeTestPlatforms.NativeWinUI)]
		[DataRow("fallback")]
		[DataRow("bold")]
		[DataRow("italic")]
		[DataRow("bold run")]
		[GitHubWorkItem("https://github.com/unoplatform/uno/issues/26830")]
		public async Task When_Fallback_Or_Styled_Face_Is_Taller(string kind)
		{
#if HAS_UNO
			const double fontSize = 20;
			var font = await ReadAppFileAsync(LineGapFont);
			var (baseline, lineSpacing) = FontMetrics.Parse(font).GetTextLineBoundsMetrics(TextLineBounds.Full, fontSize);

			var text = kind == "fallback" ? "Ag" + (char)FallbackCodepoint : "Ag";
			var weight = kind.StartsWith("bold", StringComparison.Ordinal) ? Microsoft.UI.Text.FontWeights.Bold : Microsoft.UI.Text.FontWeights.Normal;
			var style = kind == "italic" ? Windows.UI.Text.FontStyle.Italic : Windows.UI.Text.FontStyle.Normal;
			var family = new FontFamily(ScaledFaceFamily);

			var original = global::Uno.UI.Composition.Drawing.FontProvider.Current;
			global::Uno.UI.Composition.Drawing.FontProvider.Current = new ScaledFaceProvider(original, font);
			try
			{
				var textBlock = new TextBlock { FontFamily = family, FontSize = fontSize, UseLayoutRounding = false };
				var richTextBlock = new RichTextBlock { FontFamily = family, FontSize = fontSize, UseLayoutRounding = false };
				var paragraph = new Paragraph();
				richTextBlock.Blocks.Add(paragraph);
				foreach (var inlines in new[] { textBlock.Inlines, paragraph.Inlines })
				{
					inlines.Add(new Run { Text = "Ag" });
					inlines.Add(new Run { Text = text, FontWeight = weight, FontStyle = style });
					inlines.Add(new LineBreak());
					inlines.Add(new Run { Text = text, FontWeight = weight, FontStyle = style });
				}

				var referenceTextBox = new TextBox { FontFamily = family, FontSize = fontSize, Text = "Ag", AcceptsReturn = true, MinHeight = 0 };
				var textBox = new TextBox { FontFamily = family, FontSize = fontSize, Text = text, FontWeight = weight, FontStyle = style, AcceptsReturn = true, MinHeight = 0 };
				// The empty line after a line break takes the same regular face as a line with text.
				var endsInLineBreak = new TextBlock { FontFamily = family, FontSize = fontSize, Text = text + "\n", FontWeight = weight, FontStyle = style, UseLayoutRounding = false };
				await Load(textBlock, richTextBlock, referenceTextBox, textBox, endsInLineBreak);

				Assert.AreEqual(2 * lineSpacing, textBlock.DesiredSize.Height, Tolerance, "TextBlock height");
				Assert.AreEqual(baseline, textBlock.BaselineOffset, Tolerance, "TextBlock baseline");
				Assert.AreEqual(2 * lineSpacing, richTextBlock.DesiredSize.Height, Tolerance, "RichTextBlock height");
				Assert.AreEqual(baseline, richTextBlock.BaselineOffset, Tolerance, "RichTextBlock baseline");
				Assert.AreEqual(referenceTextBox.ActualHeight, textBox.ActualHeight, Tolerance, "TextBox height");
				Assert.AreEqual(2 * lineSpacing, endsInLineBreak.DesiredSize.Height, Tolerance, "TextBlock ending in a line break, height");
			}
			finally
			{
				global::Uno.UI.Composition.Drawing.FontProvider.Current = original;
			}
#else
			await Task.CompletedTask;
#endif
		}

		// AcceptsReturn and the loupe's override choose whether a line follows the drawn fonts. Changing either on a loaded
		// element must lay its text out again, whatever else keeps a measured layout.
		[TestMethod]
		[PlatformCondition(ConditionMode.Exclude, RuntimeTestPlatforms.NativeWinUI)]
		[GitHubWorkItem("https://github.com/unoplatform/uno/issues/26830")]
		public async Task When_AcceptsReturn_Changes_Then_The_Line_Follows_The_New_Rule()
		{
#if HAS_UNO
			var original = global::Uno.UI.Composition.Drawing.FontProvider.Current;
			global::Uno.UI.Composition.Drawing.FontProvider.Current = new ScaledFaceProvider(original, await ReadAppFileAsync(LineGapFont));
			try
			{
				TextBox Create(bool acceptsReturn) => new TextBox { FontFamily = new FontFamily(ScaledFaceFamily), FontSize = 20, Text = "Ag" + (char)FallbackCodepoint, AcceptsReturn = acceptsReturn, MinHeight = 0 };
				var sut = Create(acceptsReturn: false);
				var singleLine = Create(acceptsReturn: false);
				var multiLine = Create(acceptsReturn: true);
				await Load(sut, singleLine, multiLine);
				double LineHeight(TextBox textBox) => textBox.TextBoxView!.DisplayBlock.DesiredSize.Height;
				Assert.AreNotEqual(LineHeight(singleLine), LineHeight(multiLine), Tolerance, "The two rules give the same line: the test can't tell.");

				sut.AcceptsReturn = true;
				await WindowHelper.WaitForIdle();
				Assert.AreEqual(LineHeight(multiLine), LineHeight(sut), Tolerance, "After AcceptsReturn was set");

				sut.AcceptsReturn = false;
				await WindowHelper.WaitForIdle();
				Assert.AreEqual(LineHeight(singleLine), LineHeight(sut), Tolerance, "After AcceptsReturn was cleared");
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
		[PlatformCondition(ConditionMode.Exclude, RuntimeTestPlatforms.NativeWinUI)]
		[GitHubWorkItem("https://github.com/unoplatform/uno/issues/26830")]
		public async Task When_Loupe_Line_Rule_Changes_Then_The_Copy_Follows_It()
		{
#if HAS_UNO
			var original = global::Uno.UI.Composition.Drawing.FontProvider.Current;
			global::Uno.UI.Composition.Drawing.FontProvider.Current = new ScaledFaceProvider(original, await ReadAppFileAsync(LineGapFont));
			try
			{
				TextBlock Create(bool? followsDrawnFonts) => new TextBlock { FontFamily = new FontFamily(ScaledFaceFamily), FontSize = 20, Text = "Ag" + (char)FallbackCodepoint, UseLayoutRounding = false, LineFollowsDrawnFontsOverride = followsDrawnFonts };
				var sut = Create(null);
				var declared = Create(null);
				var drawn = Create(true);
				await Load(sut, declared, drawn);
				Assert.AreNotEqual(declared.DesiredSize.Height, drawn.DesiredSize.Height, Tolerance, "The two rules give the same line: the test can't tell.");

				sut.LineFollowsDrawnFontsOverride = true;
				await WindowHelper.WaitForIdle();
				Assert.AreEqual(drawn.DesiredSize.Height, sut.DesiredSize.Height, Tolerance, "After the override was set");

				sut.LineFollowsDrawnFontsOverride = null;
				await WindowHelper.WaitForIdle();
				Assert.AreEqual(declared.DesiredSize.Height, sut.DesiredSize.Height, Tolerance, "After the override was cleared");
			}
			finally
			{
				global::Uno.UI.Composition.Drawing.FontProvider.Current = original;
			}
#else
			await Task.CompletedTask;
#endif
		}

		// The touch loupe's copy of a single-line TextBox's text lays its lines out as the box does, so the magnified text
		// stays on the caret when a fallback font draws part of it.
		[TestMethod]
		[PlatformCondition(ConditionMode.Exclude, RuntimeTestPlatforms.NativeWinUI)]
		[GitHubWorkItem("https://github.com/unoplatform/uno/issues/26830")]
		public async Task When_Loupe_Copies_A_Single_Line_TextBox()
		{
#if HAS_UNO
			var original = global::Uno.UI.Composition.Drawing.FontProvider.Current;
			global::Uno.UI.Composition.Drawing.FontProvider.Current = new ScaledFaceProvider(original, await ReadAppFileAsync(LineGapFont));
			try
			{
				var textBox = new TextBox { FontFamily = new FontFamily(ScaledFaceFamily), FontSize = 20, Text = "Ag" + (char)FallbackCodepoint, MinHeight = 0 };
				await Load(roundLayout: true, textBox);
				var block = textBox.TextBoxView!.DisplayBlock;

				var loupe = new TextBoxTouchLoupe();
				try
				{
					loupe.Show(textBox.XamlRoot!, block, block.ParsedText.GetRectForIndex(0), block.TransformToVisual(null));
					await WindowHelper.WaitForIdle();

					Assert.AreEqual(block.BaselineOffset, loupe.TextForTesting.BaselineOffset, Tolerance, "Baseline of the magnified copy");
				}
				finally
				{
					loupe.Hide();
				}
			}
			finally
			{
				global::Uno.UI.Composition.Drawing.FontProvider.Current = original;
			}
#else
			await Task.CompletedTask;
#endif
		}

		// Runs of two families on a line: Line Services takes the largest ascent and the largest descent separately, so
		// the line is taller than either font's. Open Sans reaches higher, the line-gap font lower.
		[TestMethod]
		[GitHubWorkItem("https://github.com/unoplatform/uno/issues/26830")]
		public async Task When_Runs_Of_Different_Families_Share_A_Line()
		{
			const double fontSize = 20;
			var (lineGapBaseline, lineGapSpacing) = FontMetrics.Parse(await ReadAppFileAsync(LineGapFont)).GetTextLineBoundsMetrics(TextLineBounds.Full, fontSize);
			var (openSansBaseline, openSansSpacing) = FontMetrics.Parse(await ReadAppFileAsync(OpenSansFont)).GetTextLineBoundsMetrics(TextLineBounds.Full, fontSize);
			var ascent = Math.Max(lineGapBaseline, openSansBaseline);
			var height = ascent + Math.Max(lineGapSpacing - lineGapBaseline, openSansSpacing - openSansBaseline);

			var (textBlock, richTextBlock) = CreateMixedFamilies(fontSize, null);
			await Load(textBlock, richTextBlock);

			Assert.AreEqual(height + lineGapSpacing, textBlock.DesiredSize.Height, Tolerance, "TextBlock height");
			Assert.AreEqual(ascent, textBlock.BaselineOffset, Tolerance, "TextBlock baseline");
			Assert.AreEqual(height + lineGapSpacing, richTextBlock.DesiredSize.Height, Tolerance, "RichTextBlock height");
			Assert.AreEqual(ascent, richTextBlock.BaselineOffset, Tolerance, "RichTextBlock baseline");
		}

		// ParagraphNode::ApplyLineStackingStrategy: a LineHeight line keeps its own baseline, moved by the difference in
		// height shared out in the proportion of the owner's font, not of the line's tallest one.
		[TestMethod]
		[DataRow(LineStackingStrategy.MaxHeight)]
		[DataRow(LineStackingStrategy.BlockLineHeight)]
		[DataRow(LineStackingStrategy.BaselineToBaseline)]
		[GitHubWorkItem("https://github.com/unoplatform/uno/issues/26830")]
		public async Task When_Runs_Of_Different_Families_Share_A_Line_With_LineHeight(LineStackingStrategy strategy)
		{
			const double fontSize = 20;
			const double lineHeight = 40;
			var (lineGapBaseline, lineGapSpacing) = FontMetrics.Parse(await ReadAppFileAsync(LineGapFont)).GetTextLineBoundsMetrics(TextLineBounds.Full, fontSize);
			var (openSansBaseline, openSansSpacing) = FontMetrics.Parse(await ReadAppFileAsync(OpenSansFont)).GetTextLineBoundsMetrics(TextLineBounds.Full, fontSize);
			var ascent = Math.Max(lineGapBaseline, openSansBaseline);
			var height = ascent + Math.Max(lineGapSpacing - lineGapBaseline, openSansSpacing - openSansBaseline);
			var ratio = lineGapBaseline / lineGapSpacing;

			double total, baseline;
			switch (strategy)
			{
				case LineStackingStrategy.MaxHeight:
					total = 2 * lineHeight;
					baseline = ascent;
					break;
				case LineStackingStrategy.BlockLineHeight:
					total = 2 * lineHeight;
					baseline = ascent + (lineHeight - height) * ratio;
					break;
				default:
					total = lineHeight - (lineHeight - height) * ratio + lineHeight - (lineHeight - lineGapSpacing) * (1 - ratio);
					baseline = ascent;
					break;
			}

			var (textBlock, richTextBlock) = CreateMixedFamilies(fontSize, e =>
			{
				if (e is TextBlock tb)
				{
					(tb.LineHeight, tb.LineStackingStrategy) = (lineHeight, strategy);
				}
				else
				{
					(((RichTextBlock)e).LineHeight, ((RichTextBlock)e).LineStackingStrategy) = (lineHeight, strategy);
				}
			});
			await Load(textBlock, richTextBlock);

			Assert.AreEqual(total, textBlock.DesiredSize.Height, Tolerance, "TextBlock height");
			Assert.AreEqual(baseline, textBlock.BaselineOffset, Tolerance, "TextBlock baseline");
			Assert.AreEqual(total, richTextBlock.DesiredSize.Height, Tolerance, "RichTextBlock height");
			Assert.AreEqual(baseline, richTextBlock.BaselineOffset, Tolerance, "RichTextBlock baseline");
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

		// A line-gap font line with an Open Sans run, then a line-gap font line.
		private static (TextBlock, RichTextBlock) CreateMixedFamilies(double fontSize, Action<FrameworkElement>? configure)
		{
			var textBlock = new TextBlock { FontFamily = new FontFamily(LineGapFontFamily), FontSize = fontSize, UseLayoutRounding = false };
			var richTextBlock = new RichTextBlock { FontFamily = new FontFamily(LineGapFontFamily), FontSize = fontSize, UseLayoutRounding = false };
			var paragraph = new Paragraph();
			richTextBlock.Blocks.Add(paragraph);
			foreach (var inlines in new[] { textBlock.Inlines, paragraph.Inlines })
			{
				inlines.Add(new Run { Text = "Ag" });
				inlines.Add(new Run { Text = "Ag", FontFamily = new FontFamily(OpenSansFontFamily) });
				inlines.Add(new LineBreak());
				inlines.Add(new Run { Text = "Ag" });
			}

			configure?.Invoke(textBlock);
			configure?.Invoke(richTextBlock);
			return (textBlock, richTextBlock);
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

		private const string ScaledFaceFamily = "Uno Scaled Face Test";

		// Serves the line-gap test font as ScaledFaceFamily, at its size for the regular face and at 1.5 times the size for
		// any other, and as the fallback font of FallbackCodepoint at 1.5 times the size.
		private sealed class ScaledFaceProvider(global::Uno.UI.Composition.Drawing.IFontProvider inner, byte[] font) : global::Uno.UI.Composition.Drawing.IFontProvider
		{
			public global::Uno.UI.Composition.Drawing.IFont? CreateFont(byte[] data, string? familyNameHint, Windows.UI.Text.FontWeight weight, Windows.UI.Text.FontStretch stretch, Windows.UI.Text.FontStyle style, float fontSize)
				=> inner.CreateFont(data, familyNameHint, weight, stretch, style, fontSize);

			public global::Uno.UI.Composition.Drawing.IFont? MatchFamily(string familyName, Windows.UI.Text.FontWeight weight, Windows.UI.Text.FontStretch stretch, Windows.UI.Text.FontStyle style, float fontSize)
				=> familyName == ScaledFaceFamily
					? inner.CreateFont(font, null, weight, stretch, style, weight.Weight == 400 && style == Windows.UI.Text.FontStyle.Normal ? fontSize : fontSize * 1.5f)
					: inner.MatchFamily(familyName, weight, stretch, style, fontSize);

			public ValueTask<global::Uno.UI.Composition.Drawing.IFont?> MatchFamilyAsync(string familyName, Windows.UI.Text.FontWeight weight, Windows.UI.Text.FontStretch stretch, Windows.UI.Text.FontStyle style, float fontSize)
				=> familyName == ScaledFaceFamily
					? new(MatchFamily(familyName, weight, stretch, style, fontSize))
					: inner.MatchFamilyAsync(familyName, weight, stretch, style, fontSize);

			public ValueTask<global::Uno.UI.Composition.Drawing.IFont?> MatchCharacterAsync(int codepoint, Windows.UI.Text.FontWeight weight, Windows.UI.Text.FontStretch stretch, Windows.UI.Text.FontStyle style, float fontSize)
				=> codepoint == FallbackCodepoint
					? new(inner.CreateFont(font, null, weight, stretch, style, fontSize * 1.5f))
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
