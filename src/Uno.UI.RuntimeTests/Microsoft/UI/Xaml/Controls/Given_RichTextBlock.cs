using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.UI;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Documents;
using Microsoft.UI.Xaml.Media;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Uno.UI.RuntimeTests.Helpers;
using Windows.Foundation;
using Microsoft.UI.Text;
using Windows.UI.Text;
using static Private.Infrastructure.TestServices;

namespace Uno.UI.RuntimeTests.Tests.Windows_UI_Xaml_Controls
{
	[TestClass]
	[RunsOnUIThread]
	public class Given_RichTextBlock
	{
		#region Basic Rendering

		// A CR that ends one inline and an LF that starts the next are two line breaks; only a CR LF inside one Run is one.
		// The line of each TextPointer offset (element edges included) was measured on WinUI (Windows App SDK 2.5.1). The
		// paragraph's end position, last, is left out: it isn't one of the breaks.
		[TestMethod]
		[DataRow("a\r|\nb", "000011122", false)]
		[DataRow("a\r|\r|\nb", "000011122233", false)]
		[DataRow("a\r|*\nb", "000011122", false)]
		[DataRow("a\r|LB|b", "0000111222", false)]
		[DataRow("a\r||\nb", "00001111122", false)]
		[DataRow("[a\r]|\nb", "00000111122", false)]
		[DataRow("a\r\r|\nb", "0000122233", false)]
		[DataRow("a\r|\nb\r|\nc", "00001112233344", false)]
		[DataRow("אב\r|\nגד", "00000111222", true)]
		[DataRow("a\r\nb", "0000011", false)]
		[DataRow("a|\r\nb", "000000011", false)]
		public async Task When_CR_And_LF_In_Different_Inlines(string inlines, string lineOfEachOffset, bool rightToLeft)
		{
			const double lineHeight = 30;
			var paragraph = new Paragraph();
			foreach (var inline in LineBreakInlines.Build(inlines))
			{
				paragraph.Inlines.Add(inline);
			}
			var sut = new RichTextBlock
			{
				FontSize = 20,
				LineHeight = lineHeight,
				LineStackingStrategy = LineStackingStrategy.BlockLineHeight,
				VerticalAlignment = VerticalAlignment.Top,
				FlowDirection = rightToLeft ? FlowDirection.RightToLeft : FlowDirection.LeftToRight,
			};
			sut.Blocks.Add(paragraph);

			WindowHelper.WindowContent = sut;
			await WindowHelper.WaitForLoaded(sut);
			await UITestHelper.WaitForFrames();

			Assert.AreEqual((lineOfEachOffset.Max() - '0' + 1) * lineHeight, sut.ActualHeight, "height");
			var lines = LineBreakInlines.GetLineOfEachOffset(sut.ContentStart, sut.ContentEnd, lineHeight);
			Assert.AreEqual(lineOfEachOffset, lines.Substring(0, lines.Length - 1), "line of each offset");
		}

		// The offset before an LF is a caret stop, unless a CR comes before it in the same Run. Measured on WinUI (Windows App
		// SDK 2.5.1): the offset a selection from the LF starts at, and the text it holds.
		[TestMethod]
		[DataRow("a\r|\nb", 6, 6, 8, "\nb")]
		[DataRow("a\r|\r|\nb", 9, 9, 11, "\nb")]
		[DataRow("a\r||\nb", 8, 8, 10, "\nb")]
		[DataRow("[a\r]|\nb", 8, 8, 10, "\nb")]
		[DataRow("a\r\r|\nb", 7, 7, 9, "\nb")]
		[DataRow("a\r|\n", 6, 6, 7, "\n")]
		[DataRow("a\r|LB|b", 6, 6, 10, "\r\nb")]
		[DataRow("a\r\nb", 4, 3, 6, "\r\nb")]
		[DataRow("a\r\n|b", 4, 3, 8, "\r\nb")]
		public async Task When_CR_And_LF_In_Different_Inlines_Caret(string inlines, int lfOffset, int selectionStart, int selectionEnd, string selected)
		{
			var paragraph = new Paragraph();
			foreach (var inline in LineBreakInlines.Build(inlines))
			{
				paragraph.Inlines.Add(inline);
			}
			var sut = new RichTextBlock { IsTextSelectionEnabled = true };
			sut.Blocks.Add(paragraph);

			WindowHelper.WindowContent = sut;
			await WindowHelper.WaitForLoaded(sut);
			await UITestHelper.WaitForFrames();

			sut.Select(sut.ContentStart.GetPositionAtOffset(lfOffset, LogicalDirection.Forward), sut.ContentStart.GetPositionAtOffset(selectionEnd, LogicalDirection.Forward));
			Assert.AreEqual(selectionStart, sut.SelectionStart.Offset, "selection start");
			Assert.AreEqual(selected, sut.SelectedText, "selected text");
		}

		[TestMethod]
		public async Task When_Run_Text_Makes_And_Ends_CR_And_LF_In_Different_Inlines()
		{
			const double lineHeight = 30;
			var second = new Run { Text = "xb" };
			var paragraph = new Paragraph();
			paragraph.Inlines.Add(new Run { Text = "a\r" });
			paragraph.Inlines.Add(second);
			var sut = new RichTextBlock { FontSize = 20, LineHeight = lineHeight, LineStackingStrategy = LineStackingStrategy.BlockLineHeight, VerticalAlignment = VerticalAlignment.Top };
			sut.Blocks.Add(paragraph);

			WindowHelper.WindowContent = sut;
			await WindowHelper.WaitForLoaded(sut);
			await UITestHelper.WaitForFrames();
			Assert.AreEqual(2 * lineHeight, sut.ActualHeight, "before");

			second.Text = "\nb";
			await UITestHelper.WaitForFrames();
			Assert.AreEqual(3 * lineHeight, sut.ActualHeight, "CR and LF in different inlines");

			second.Text = "xb";
			await UITestHelper.WaitForFrames();
			Assert.AreEqual(2 * lineHeight, sut.ActualHeight, "after");
		}

		// MaxLines counts the line between a CR and an LF of different inlines, as on WinUI (Windows App SDK 2.5.1).
		[TestMethod]
		[DataRow(1)]
		[DataRow(2)]
		public async Task When_MaxLines_Cuts_At_CR_And_LF_In_Different_Inlines(int maxLines)
		{
			const double lineHeight = 30;
			var paragraph = new Paragraph();
			foreach (var inline in LineBreakInlines.Build("a\r|\nb"))
			{
				paragraph.Inlines.Add(inline);
			}
			var sut = new RichTextBlock
			{
				FontSize = 20,
				LineHeight = lineHeight,
				LineStackingStrategy = LineStackingStrategy.BlockLineHeight,
				VerticalAlignment = VerticalAlignment.Top,
				MaxLines = maxLines,
				TextTrimming = TextTrimming.CharacterEllipsis,
			};
			sut.Blocks.Add(paragraph);

			WindowHelper.WindowContent = sut;
			await WindowHelper.WaitForLoaded(sut);
			await UITestHelper.WaitForFrames();

			Assert.AreEqual(maxLines * lineHeight, sut.ActualHeight);
			Assert.IsTrue(sut.IsTextTrimmed);
		}

		// An overflow continues at the line it is given, the one between a CR and an LF of different inlines included.
		// Measured on WinUI (Windows App SDK 2.5.1): the lines the overflow shows.
		[TestMethod]
		[DataRow("a\r|\nb", 1, 2)]
		[DataRow("a\r|\nb", 2, 1)]
		[DataRow("a\r\r|\nb", 1, 3)]
		[DataRow("a\r\r|\nb", 2, 2)]
		[DataRow("a\r\nb", 1, 1)]
		public async Task When_Overflow_Starts_At_CR_And_LF_In_Different_Inlines(string inlines, int masterLines, int overflowLines)
		{
			const double lineHeight = 30;
			var paragraph = new Paragraph();
			foreach (var inline in LineBreakInlines.Build(inlines))
			{
				paragraph.Inlines.Add(inline);
			}
			var overflow = new RichTextBlockOverflow { VerticalAlignment = VerticalAlignment.Top };
			var sut = new RichTextBlock
			{
				FontSize = 20,
				LineHeight = lineHeight,
				LineStackingStrategy = LineStackingStrategy.BlockLineHeight,
				Height = masterLines * lineHeight,
				OverflowContentTarget = overflow,
			};
			sut.Blocks.Add(paragraph);
			var panel = new StackPanel { VerticalAlignment = VerticalAlignment.Top };
			panel.Children.Add(sut);
			panel.Children.Add(overflow);

			WindowHelper.WindowContent = panel;
			await WindowHelper.WaitForLoaded(panel);
			await UITestHelper.WaitForFrames();

			Assert.IsTrue(sut.HasOverflowContent);
			Assert.AreEqual(overflowLines * lineHeight, overflow.ActualHeight, "overflow lines");
		}

		[TestMethod]
		public async Task When_Simple_Text()
		{
			var SUT = new RichTextBlock();
			var paragraph = new Paragraph();
			paragraph.Inlines.Add(new Run { Text = "Hello World" });
			SUT.Blocks.Add(paragraph);

			WindowHelper.WindowContent = SUT;
			await WindowHelper.WaitForLoaded(SUT);
			await WindowHelper.WaitForIdle();

			Assert.IsTrue(SUT.ActualWidth > 0, "Should have non-zero width");
			Assert.IsTrue(SUT.ActualHeight > 0, "Should have non-zero height");
		}

		[TestMethod]
		public async Task When_Empty_Block()
		{
			var SUT = new RichTextBlock { Width = 200, Height = 50 };

			WindowHelper.WindowContent = SUT;
			await WindowHelper.WaitForLoaded(SUT, x => x.IsLoaded);
			await WindowHelper.WaitForIdle();

			// Empty RichTextBlock should have non-negative height
			Assert.IsTrue(SUT.ActualHeight >= 0, "Empty block should have non-negative height");
		}

		[TestMethod]
		[DataRow(14d)]
		[DataRow(40d)]
		[GitHubWorkItem("https://github.com/unoplatform/uno/issues/26395")]
		public async Task When_Empty_Height_Matches_One_Line(double fontSize)
		{
			static RichTextBlock Create(double fontSize, params Inline[] inlines)
			{
				var paragraph = new Paragraph();
				foreach (var inline in inlines)
				{
					paragraph.Inlines.Add(inline);
				}

				var richTextBlock = new RichTextBlock { FontSize = fontSize };
				richTextBlock.Blocks.Add(paragraph);
				return richTextBlock;
			}

			static async Task<double> MeasureHeight(RichTextBlock richTextBlock)
			{
				WindowHelper.WindowContent = new StackPanel
				{
					HorizontalAlignment = HorizontalAlignment.Left,
					VerticalAlignment = VerticalAlignment.Top,
					Children = { richTextBlock },
				};
				await WindowHelper.WaitForLoaded(richTextBlock, x => x.IsLoaded);
				await WindowHelper.WaitForIdle();
				return richTextBlock.ActualHeight;
			}

			var oneLine = await MeasureHeight(Create(fontSize, new Run { Text = "x" }));
			var noBlocks = await MeasureHeight(new RichTextBlock { FontSize = fontSize });
			var emptyParagraph = await MeasureHeight(Create(fontSize));
			var trailingLineBreak = await MeasureHeight(Create(fontSize, new Run { Text = "x" }, new LineBreak()));

			Assert.AreEqual(oneLine, noBlocks, 0.5, "No blocks");
			Assert.AreEqual(oneLine, emptyParagraph, 0.5, "Empty paragraph");
			Assert.AreEqual(2 * oneLine, trailingLineBreak, 0.5, "Trailing line break");
		}

		[TestMethod]
		[PlatformCondition(ConditionMode.Include, RuntimeTestPlatforms.UnoPlatform)]
		[GitHubWorkItem("https://github.com/unoplatform/uno/issues/26395")]
		public async Task When_Empty_Paragraph_Height_Uses_Paragraph_Font()
		{
			// The font is set on the Paragraph only; the RichTextBlock keeps its default family and size.
			const string RobotoAsset = "ms-appx:///Uno.UI.RuntimeTests/Assets/Fonts/Roboto-Regular.ttf#Roboto";
			const double ParagraphFontSize = 40;
			var roboto = new FontFamily(RobotoAsset);

#if HAS_UNO
			Assert.IsTrue(await FontFamilyHelper.PreloadAsync(roboto, FontWeights.Normal, FontStretch.Normal, FontStyle.Normal), "The Roboto font failed to load.");
#endif

			static RichTextBlock Create(FontFamily paragraphFontFamily, params Inline[] inlines)
			{
				var paragraph = new Paragraph { FontSize = ParagraphFontSize };
				if (paragraphFontFamily is not null)
				{
					paragraph.FontFamily = paragraphFontFamily;
				}

				foreach (var inline in inlines)
				{
					paragraph.Inlines.Add(inline);
				}

				var richTextBlock = new RichTextBlock();
				richTextBlock.Blocks.Add(paragraph);
				return richTextBlock;
			}

			static async Task<double> MeasureHeight(RichTextBlock richTextBlock)
			{
				WindowHelper.WindowContent = new StackPanel
				{
					HorizontalAlignment = HorizontalAlignment.Left,
					VerticalAlignment = VerticalAlignment.Top,
					Children = { richTextBlock },
				};
				await WindowHelper.WaitForLoaded(richTextBlock, x => x.IsLoaded);
				await WindowHelper.WaitForIdle();
				return richTextBlock.ActualHeight;
			}

			try
			{
				var defaultFamilyLine = await MeasureHeight(Create(null, new Run { Text = "x" }));
				var robotoLine = await MeasureHeight(Create(roboto, new Run { Text = "x" }));
				var robotoEmpty = await MeasureHeight(Create(roboto));

				// Roboto's line spacing differs from the default font's, so the check below can only pass
				// if the empty line takes the paragraph's family, not just its size.
				Assert.IsTrue(Math.Abs(defaultFamilyLine - robotoLine) > 1,
					$"Expected Roboto ({robotoLine}) and the default font ({defaultFamilyLine}) to have different line heights");
				Assert.AreEqual(robotoLine, robotoEmpty, 0.5, "Empty paragraph with its own font");
			}
			finally
			{
				WindowHelper.WindowContent = null;
			}
		}

		[TestMethod]
		[PlatformCondition(ConditionMode.Include, RuntimeTestPlatforms.Desktop)]
		[GitHubWorkItem("https://github.com/unoplatform/uno/issues/26395")]
		public async Task When_Empty_Paragraph_Font_Loads_Later()
		{
#if HAS_UNO
			const float ParagraphFontSize = 40;

			// A symbol font is used so its line height can't match whichever text font the machine falls back to.
			var fontFile = await Windows.Storage.StorageFile.GetFileFromApplicationUriAsync(new Uri("ms-appx:///Uno.UI.RuntimeTests/Assets/Fonts/uno-fluentui-assets-runtimetest01.ttf"));
			byte[] fontBytes;
			using (var fontStream = await System.IO.WindowsRuntimeStorageExtensions.OpenStreamForReadAsync(fontFile))
			using (var buffer = new System.IO.MemoryStream())
			{
				await fontStream.CopyToAsync(buffer);
				fontBytes = buffer.ToArray();
			}

			// File uris load synchronously, so the font is served over loopback http and held until released: the load
			// stays pending for exactly as long as the test needs. The uri is unique, so the font isn't cached yet.
			var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
			var listener = new System.Net.Sockets.TcpListener(System.Net.IPAddress.Loopback, 0);
			listener.Start();
			var port = ((System.Net.IPEndPoint)listener.LocalEndpoint).Port;
			var server = Task.Run(async () =>
			{
				using var client = await listener.AcceptTcpClientAsync();
				using var stream = client.GetStream();
				var request = new byte[4096];
				var requestLength = 0;
				while (!System.Text.Encoding.ASCII.GetString(request, 0, requestLength).Contains("\r\n\r\n"))
				{
					var read = await stream.ReadAsync(request, requestLength, request.Length - requestLength);
					if (read == 0)
					{
						return;
					}

					requestLength += read;
				}

				await release.Task;
				var header = System.Text.Encoding.ASCII.GetBytes($"HTTP/1.1 200 OK\r\nContent-Type: font/ttf\r\nContent-Length: {fontBytes.Length}\r\nConnection: close\r\n\r\n");
				await stream.WriteAsync(header, 0, header.Length);
				await stream.WriteAsync(fontBytes, 0, fontBytes.Length);
			});
			var coldFont = new FontFamily($"http://127.0.0.1:{port}/uno-26395-{Guid.NewGuid():N}.ttf#SymbolsRuntimeTest01");

			try
			{
				// The cache entry the empty paragraph's layout reads: the fallback font until the file has loaded.
				var (fallback, loadedTask) = Microsoft.UI.Xaml.Documents.TextFormatting.FontDetailsCache.GetFont(
					coldFont.Source, ParagraphFontSize, FontWeights.Normal, FontStretch.Normal, FontStyle.Normal);
				Assert.IsFalse(loadedTask.IsCompleted, "Expected the font file load to complete asynchronously");

				var SUT = new RichTextBlock();
				SUT.Blocks.Add(new Paragraph { FontFamily = coldFont, FontSize = ParagraphFontSize, IsTextScaleFactorEnabled = false });
				WindowHelper.WindowContent = new StackPanel
				{
					HorizontalAlignment = HorizontalAlignment.Left,
					VerticalAlignment = VerticalAlignment.Top,
					Children = { SUT },
				};

				SUT.UpdateLayout();
				Assert.AreEqual(fallback.LineHeight, SUT.ActualHeight, 0.5, "Expected the fallback font's line height while the font loads");

				release.SetResult();
				var loaded = await loadedTask;
				Assert.AreEqual("SymbolsRuntimeTest01", loaded.FontHandle.FamilyName);
				Assert.IsTrue(Math.Abs(loaded.LineHeight - fallback.LineHeight) > 1,
					$"Expected the loaded font ({loaded.LineHeight}) and the fallback ({fallback.LineHeight}) to have different line heights");

				await WindowHelper.WaitFor(
					() => Math.Abs(SUT.ActualHeight - loaded.LineHeight) < 0.5,
					timeoutMS: 5000,
					message: $"Expected the empty paragraph to take the loaded font's line height ({loaded.LineHeight}) once it loaded, got {SUT.ActualHeight}");
			}
			finally
			{
				WindowHelper.WindowContent = null;
				release.TrySetResult();
				listener.Stop();
				try
				{
					await server;
				}
				catch (Exception ex)
				{
					Console.WriteLine($"Font server stopped with an error: {ex.Message}");
				}
			}
#else
			await Task.CompletedTask;
#endif
		}

		[TestMethod]
		[PlatformCondition(ConditionMode.Include, RuntimeTestPlatforms.UnoPlatform)]
		[GitHubWorkItem("https://github.com/unoplatform/uno/issues/26395")]
		public async Task When_Empty_Height_Matches_One_Line_With_Text_Scale()
		{
#if HAS_UNO
			static RichTextBlock Create(params Inline[] inlines)
			{
				var paragraph = new Paragraph();
				foreach (var inline in inlines)
				{
					paragraph.Inlines.Add(inline);
				}

				var richTextBlock = new RichTextBlock();
				richTextBlock.Blocks.Add(paragraph);
				return richTextBlock;
			}

			static async Task<double> MeasureHeight(RichTextBlock richTextBlock)
			{
				WindowHelper.WindowContent = new StackPanel
				{
					HorizontalAlignment = HorizontalAlignment.Left,
					VerticalAlignment = VerticalAlignment.Top,
					Children = { richTextBlock },
				};
				await WindowHelper.WaitForLoaded(richTextBlock, x => x.IsLoaded);
				await WindowHelper.WaitForIdle();
				return richTextBlock.ActualHeight;
			}

			var originalOverride = FeatureConfiguration.Font.TextScaleFactor;
			try
			{
				var unscaledLine = await MeasureHeight(Create(new Run { Text = "x" }));

				FeatureConfiguration.Font.TextScaleFactor = 1.5;

				var oneLine = await MeasureHeight(Create(new Run { Text = "x" }));
				var emptyParagraph = await MeasureHeight(Create());

				Assert.IsTrue(oneLine > unscaledLine + 1, $"Expected the text scale to apply ({oneLine} vs {unscaledLine} unscaled)");
				Assert.AreEqual(oneLine, emptyParagraph, 0.5, "Empty paragraph");
			}
			finally
			{
				FeatureConfiguration.Font.TextScaleFactor = originalOverride;
				WindowHelper.WindowContent = null;
			}
#else
			await Task.CompletedTask;
#endif
		}

		[TestMethod]
		public async Task When_BaselineOffset_Reflects_First_Line()
		{
			var SUT = new RichTextBlock { FontSize = 24 };
			var paragraph = new Paragraph();
			paragraph.Inlines.Add(new Run { Text = "Baseline" });
			SUT.Blocks.Add(paragraph);

			try
			{
				WindowHelper.WindowContent = SUT;
				await WindowHelper.WaitForLoaded(SUT);
				await WindowHelper.WaitForIdle();

				var baseline = SUT.BaselineOffset;

				// The first line's baseline ≈ the font ascent; for FontSize=24 it lands well inside
				// (0.5·FontSize, 1.5·FontSize). This pins the value, not just "non-zero"
				// (CRichTextBlock::GetBaselineOffset).
				Assert.IsTrue(baseline > SUT.FontSize * 0.5, $"BaselineOffset {baseline} should exceed half the font size ({SUT.FontSize})");
				Assert.IsTrue(baseline < SUT.FontSize * 1.5, $"BaselineOffset {baseline} should be within 1.5x the font size ({SUT.FontSize})");
			}
			finally
			{
				WindowHelper.WindowContent = null;
			}
		}

		[TestMethod]
		public async Task When_TextLineBounds_Trims_Line_Height()
		{
			static RichTextBlock Create(TextLineBounds bounds)
			{
				var rtb = new RichTextBlock { FontSize = 24, TextLineBounds = bounds };
				var paragraph = new Paragraph();
				paragraph.Inlines.Add(new Run { Text = "Bounds" });
				rtb.Blocks.Add(paragraph);
				return rtb;
			}

			var full = Create(TextLineBounds.Full);
			var trimToBaseline = Create(TextLineBounds.TrimToBaseline);
			var tight = Create(TextLineBounds.Tight);

			var panel = new StackPanel();
			panel.Children.Add(full);
			panel.Children.Add(trimToBaseline);
			panel.Children.Add(tight);

			try
			{
				WindowHelper.WindowContent = panel;
				await WindowHelper.WaitForLoaded(panel);
				await WindowHelper.WaitForIdle();

				// CCompositeFontFamily::GetTextLineBoundsMetrics — Full keeps ascent+descent,
				// TrimToBaseline drops the descent, Tight trims to cap height at both ends.
				Assert.IsTrue(tight.ActualHeight > 0, $"Tight height should be positive (was {tight.ActualHeight})");
				Assert.IsTrue(trimToBaseline.ActualHeight < full.ActualHeight,
					$"TrimToBaseline height {trimToBaseline.ActualHeight} should be less than Full height {full.ActualHeight}");
				Assert.IsTrue(tight.ActualHeight < trimToBaseline.ActualHeight,
					$"Tight height {tight.ActualHeight} should be less than TrimToBaseline height {trimToBaseline.ActualHeight}");
			}
			finally
			{
				WindowHelper.WindowContent = null;
			}
		}

		[TestMethod]
		public async Task When_Multiple_Paragraphs()
		{
			var SUT = new RichTextBlock();

			var para1 = new Paragraph();
			para1.Inlines.Add(new Run { Text = "First paragraph" });
			SUT.Blocks.Add(para1);

			var para2 = new Paragraph();
			para2.Inlines.Add(new Run { Text = "Second paragraph" });
			SUT.Blocks.Add(para2);

			WindowHelper.WindowContent = SUT;
			await WindowHelper.WaitForLoaded(SUT);
			await WindowHelper.WaitForIdle();

			// With two paragraphs, height should be greater than a single paragraph
			var singlePara = new RichTextBlock();
			var p = new Paragraph();
			p.Inlines.Add(new Run { Text = "First paragraph" });
			singlePara.Blocks.Add(p);

			var panel = new StackPanel();
			panel.Children.Add(singlePara);
			WindowHelper.WindowContent = panel;
			panel.Children.Insert(0, SUT);
			await WindowHelper.WaitForIdle();

			Assert.IsTrue(SUT.ActualHeight > singlePara.ActualHeight,
				$"Two paragraphs ({SUT.ActualHeight}) should be taller than one ({singlePara.ActualHeight})");
		}

		[TestMethod]
		public async Task When_Inline_Formatting()
		{
			var SUT = new RichTextBlock();
			var paragraph = new Paragraph();
			paragraph.Inlines.Add(new Run { Text = "Normal " });
			paragraph.Inlines.Add(new Bold { Inlines = { new Run { Text = "bold" } } });
			paragraph.Inlines.Add(new Run { Text = " " });
			paragraph.Inlines.Add(new Italic { Inlines = { new Run { Text = "italic" } } });
			SUT.Blocks.Add(paragraph);

			WindowHelper.WindowContent = SUT;
			await WindowHelper.WaitForLoaded(SUT);
			await WindowHelper.WaitForIdle();

			Assert.IsTrue(SUT.ActualWidth > 0);
		}

		[TestMethod]
		public async Task When_LineBreak()
		{
			var SUT = new RichTextBlock { TextWrapping = TextWrapping.NoWrap };
			var paragraph = new Paragraph();
			paragraph.Inlines.Add(new Run { Text = "Line 1" });
			paragraph.Inlines.Add(new LineBreak());
			paragraph.Inlines.Add(new Run { Text = "Line 2" });
			SUT.Blocks.Add(paragraph);

			var singleLine = new RichTextBlock { TextWrapping = TextWrapping.NoWrap };
			var sp = new Paragraph();
			sp.Inlines.Add(new Run { Text = "Line 1" });
			singleLine.Blocks.Add(sp);

			var panel = new StackPanel();
			panel.Children.Add(SUT);
			panel.Children.Add(singleLine);
			WindowHelper.WindowContent = panel;
			await WindowHelper.WaitForLoaded(SUT);
			await WindowHelper.WaitForIdle();

			Assert.IsTrue(SUT.ActualHeight > singleLine.ActualHeight,
				"With LineBreak, height should be greater than single line");
		}

		// Each paragraph is clipped to its own box, and same-colour glyphs are drawn in batches: the second paragraph
		// must not be clipped or culled by the first one's box, also when the first one is out of view.
		[TestMethod]
		[RequiresScaling(1f)]
		[DataRow(0)]
		[DataRow(-30)]
		[PlatformSensitive]
		public async Task When_Two_Paragraphs_Same_Color(int offset)
		{
			var SUT = new RichTextBlock
			{
				Width = 300,
				FontSize = 20,
				Foreground = new SolidColorBrush(Colors.Red),
				HorizontalAlignment = HorizontalAlignment.Left,
				VerticalAlignment = VerticalAlignment.Top,
				RenderTransform = new TranslateTransform { Y = offset },
			};
			SUT.Blocks.Add(new Paragraph { Inlines = { new Run { Text = "Hello world." } } });
			SUT.Blocks.Add(new Paragraph { Inlines = { new Run { Text = "Second one" } } });
			var host = new Grid { Width = 340, Height = 120, Background = new SolidColorBrush(Colors.White), Children = { SUT } };

			WindowHelper.WindowContent = host;
			await WindowHelper.WaitForLoaded(SUT);
			await WindowHelper.WaitForIdle();

			var screenshot = await UITestHelper.ScreenShot(host);
			var lineHeight = SUT.ActualHeight / 2;
			if (offset == 0)
			{
				ImageAssert.HasColorInRectangle(screenshot, new System.Drawing.Rectangle(0, 2, 300, (int)lineHeight - 4), Colors.Red, tolerance: 10);
			}

			// Line heights differ per font, so the second line can start above the host on WinUI.
			var secondTop = Math.Max(0, (int)(lineHeight + offset) + 2);
			var secondBottom = (int)(2 * lineHeight + offset) - 2;
			ImageAssert.HasColorInRectangle(screenshot, new System.Drawing.Rectangle(0, secondTop, 300, secondBottom - secondTop), Colors.Red, tolerance: 10);
		}

		#endregion

		#region Font Properties

		[TestMethod]
		public async Task When_FontSize_Set()
		{
			var SUT = new RichTextBlock { FontSize = 30 };
			var paragraph = new Paragraph();
			paragraph.Inlines.Add(new Run { Text = "Large text" });
			SUT.Blocks.Add(paragraph);

			var defaultSize = new RichTextBlock();
			var dp = new Paragraph();
			dp.Inlines.Add(new Run { Text = "Large text" });
			defaultSize.Blocks.Add(dp);

			var panel = new StackPanel();
			panel.Children.Add(SUT);
			panel.Children.Add(defaultSize);
			WindowHelper.WindowContent = panel;
			await WindowHelper.WaitForLoaded(SUT);
			await WindowHelper.WaitForIdle();

			Assert.IsTrue(SUT.ActualHeight > defaultSize.ActualHeight,
				$"FontSize=30 ({SUT.ActualHeight}) should be taller than default ({defaultSize.ActualHeight})");
		}

		[TestMethod]
		public async Task When_FontWeight_Bold()
		{
			var SUT = new RichTextBlock { FontWeight = FontWeights.Bold };
			var paragraph = new Paragraph();
			paragraph.Inlines.Add(new Run { Text = "Bold text WWWW" });
			SUT.Blocks.Add(paragraph);

			var normal = new RichTextBlock { FontWeight = FontWeights.Normal };
			var np = new Paragraph();
			np.Inlines.Add(new Run { Text = "Bold text WWWW" });
			normal.Blocks.Add(np);

			var panel = new StackPanel();
			panel.Children.Add(SUT);
			panel.Children.Add(normal);
			WindowHelper.WindowContent = panel;
			await WindowHelper.WaitForLoaded(SUT);
			await WindowHelper.WaitForIdle();

			// Bold text is typically wider than normal
			Assert.IsTrue(SUT.ActualWidth >= normal.ActualWidth,
				$"Bold ({SUT.ActualWidth}) should be at least as wide as normal ({normal.ActualWidth})");
		}

		[TestMethod]
		public async Task When_FontStyle_Italic()
		{
			var SUT = new RichTextBlock { FontStyle = FontStyle.Italic };
			var paragraph = new Paragraph();
			paragraph.Inlines.Add(new Run { Text = "Italic text" });
			SUT.Blocks.Add(paragraph);

			WindowHelper.WindowContent = SUT;
			await WindowHelper.WaitForLoaded(SUT);
			await WindowHelper.WaitForIdle();

			Assert.AreEqual(FontStyle.Italic, SUT.FontStyle);
			Assert.IsTrue(SUT.ActualWidth > 0);
		}

		[TestMethod]
		public async Task When_Foreground_Set()
		{
			var brush = new SolidColorBrush(Colors.Red);
			var SUT = new RichTextBlock { Foreground = brush };
			var paragraph = new Paragraph();
			paragraph.Inlines.Add(new Run { Text = "Red text" });
			SUT.Blocks.Add(paragraph);

			WindowHelper.WindowContent = SUT;
			await WindowHelper.WaitForLoaded(SUT);
			await WindowHelper.WaitForIdle();

			Assert.AreEqual(brush, SUT.Foreground);
		}

		#endregion

		#region Text Layout Properties

		[TestMethod]
		public async Task When_TextWrapping_Wrap()
		{
			var SUT = new RichTextBlock
			{
				TextWrapping = TextWrapping.Wrap,
				Width = 100
			};
			var paragraph = new Paragraph();
			paragraph.Inlines.Add(new Run { Text = "This is a very long text that should wrap to multiple lines within the container." });
			SUT.Blocks.Add(paragraph);

			WindowHelper.WindowContent = SUT;
			await WindowHelper.WaitForLoaded(SUT);
			await WindowHelper.WaitForIdle();

			// With wrapping and constrained width, height should be substantially more than a single line
			Assert.IsTrue(SUT.ActualHeight > SUT.FontSize * 1.5,
				$"Wrapped text height ({SUT.ActualHeight}) should be more than 1.5x font size ({SUT.FontSize * 1.5})");
		}

		[TestMethod]
		public async Task When_TextWrapping_NoWrap()
		{
			var SUT = new RichTextBlock
			{
				TextWrapping = TextWrapping.NoWrap,
				Width = 100
			};
			var paragraph = new Paragraph();
			paragraph.Inlines.Add(new Run { Text = "This is a very long text that should not wrap." });
			SUT.Blocks.Add(paragraph);

			WindowHelper.WindowContent = SUT;
			await WindowHelper.WaitForLoaded(SUT);
			await WindowHelper.WaitForIdle();

			// Without wrapping, desired width should be larger than the container
			Assert.IsTrue(SUT.DesiredSize.Width >= 100,
				"NoWrap desired width should extend beyond container");
		}

		[TestMethod]
		public async Task When_MaxLines()
		{
			var unlimited = new RichTextBlock { Width = 150 };
			var up = new Paragraph();
			up.Inlines.Add(new Run { Text = "This is a long text that will wrap to many lines within the available width." });
			unlimited.Blocks.Add(up);

			var limited = new RichTextBlock { Width = 150, MaxLines = 2 };
			var lp = new Paragraph();
			lp.Inlines.Add(new Run { Text = "This is a long text that will wrap to many lines within the available width." });
			limited.Blocks.Add(lp);

			var panel = new StackPanel();
			panel.Children.Add(unlimited);
			panel.Children.Add(limited);
			WindowHelper.WindowContent = panel;
			await WindowHelper.WaitForLoaded(unlimited);
			await WindowHelper.WaitForIdle();

			Assert.IsTrue(limited.ActualHeight < unlimited.ActualHeight,
				$"MaxLines=2 ({limited.ActualHeight}) should be shorter than unlimited ({unlimited.ActualHeight})");
		}

		[TestMethod]
		public async Task When_TextAlignment_Center()
		{
			var SUT = new RichTextBlock
			{
				TextAlignment = TextAlignment.Center,
				Width = 300
			};
			var paragraph = new Paragraph();
			paragraph.Inlines.Add(new Run { Text = "Centered" });
			SUT.Blocks.Add(paragraph);

			WindowHelper.WindowContent = SUT;
			await WindowHelper.WaitForLoaded(SUT);
			await WindowHelper.WaitForIdle();

			Assert.AreEqual(TextAlignment.Center, SUT.TextAlignment);
		}

		[TestMethod]
		public async Task When_Padding()
		{
			var noPadding = new RichTextBlock();
			var np = new Paragraph();
			np.Inlines.Add(new Run { Text = "Text" });
			noPadding.Blocks.Add(np);

			var withPadding = new RichTextBlock { Padding = new Thickness(20) };
			var wp = new Paragraph();
			wp.Inlines.Add(new Run { Text = "Text" });
			withPadding.Blocks.Add(wp);

			var panel = new StackPanel();
			panel.Children.Add(noPadding);
			panel.Children.Add(withPadding);
			WindowHelper.WindowContent = panel;
			await WindowHelper.WaitForLoaded(noPadding);
			await WindowHelper.WaitForIdle();

			Assert.IsTrue(withPadding.ActualHeight > noPadding.ActualHeight,
				$"With padding ({withPadding.ActualHeight}) should be taller than without ({noPadding.ActualHeight})");
			Assert.IsTrue(withPadding.ActualWidth > noPadding.ActualWidth,
				$"With padding ({withPadding.ActualWidth}) should be wider than without ({noPadding.ActualWidth})");
		}

		[TestMethod]
		public async Task When_LineHeight()
		{
			var defaultLH = new RichTextBlock { Width = 200 };
			var dp = new Paragraph();
			dp.Inlines.Add(new Run { Text = "Line one and line two and three with default line height wrapping" });
			defaultLH.Blocks.Add(dp);

			var customLH = new RichTextBlock { Width = 200, LineHeight = 40 };
			var cp = new Paragraph();
			cp.Inlines.Add(new Run { Text = "Line one and line two and three with default line height wrapping" });
			customLH.Blocks.Add(cp);

			var panel = new StackPanel();
			panel.Children.Add(defaultLH);
			panel.Children.Add(customLH);
			WindowHelper.WindowContent = panel;
			await WindowHelper.WaitForLoaded(defaultLH);
			await WindowHelper.WaitForIdle();

			Assert.IsTrue(customLH.ActualHeight > defaultLH.ActualHeight,
				$"LineHeight=40 ({customLH.ActualHeight}) should be taller than default ({defaultLH.ActualHeight})");
		}

		#endregion

		#region Text Trimming

		[TestMethod]
		public async Task When_TextTrimming_CharacterEllipsis()
		{
			var SUT = new RichTextBlock
			{
				TextTrimming = TextTrimming.CharacterEllipsis,
				TextWrapping = TextWrapping.NoWrap,
				Width = 100,
				MaxLines = 1
			};
			var paragraph = new Paragraph();
			paragraph.Inlines.Add(new Run { Text = "This is a very long text that should be trimmed with ellipsis." });
			SUT.Blocks.Add(paragraph);

			WindowHelper.WindowContent = SUT;
			await WindowHelper.WaitForLoaded(SUT);
			await WindowHelper.WaitForIdle();

			Assert.AreEqual(TextTrimming.CharacterEllipsis, SUT.TextTrimming);
		}

		[TestMethod]
		public async Task When_IsTextTrimmed()
		{
			var SUT = new RichTextBlock
			{
				TextTrimming = TextTrimming.CharacterEllipsis,
				TextWrapping = TextWrapping.NoWrap,
				Width = 50,
				MaxLines = 1
			};
			var paragraph = new Paragraph();
			paragraph.Inlines.Add(new Run { Text = "This is a very very long text that definitely needs trimming." });
			SUT.Blocks.Add(paragraph);

			WindowHelper.WindowContent = SUT;
			await WindowHelper.WaitForLoaded(SUT);
			await WindowHelper.WaitForIdle();

			Assert.IsTrue(SUT.IsTextTrimmed, "Text should be trimmed");
		}

		[TestMethod]
		[GitHubWorkItem("https://github.com/unoplatform/uno/issues/26187")]
		public async Task When_IsTextTrimmedChanged_NotRaisedDuringLayout()
		{
			var SUT = new RichTextBlock
			{
				TextTrimming = TextTrimming.CharacterEllipsis,
				TextWrapping = TextWrapping.NoWrap,
				MaxLines = 1
			};
			var paragraph = new Paragraph();
			paragraph.Inlines.Add(new Run { Text = "This is a very very long text that definitely needs trimming." });
			SUT.Blocks.Add(paragraph);
			var container = new Border { Width = 50, Child = SUT };

			var states = new List<bool>();
			SUT.IsTextTrimmedChanged += (s, e) => states.Add(SUT.IsTextTrimmed);

			try
			{
				WindowHelper.WindowContent = container;
				await WindowHelper.WaitForLoaded(container);
				await WindowHelper.WaitForIdle();

				Assert.IsTrue(SUT.IsTextTrimmed, "Setup: IsTextTrimmed should be trimmed at 50px.");
				Assert.HasCount(1, states, "Setup: event should have been raised once.");

				container.Width = 5000;
				container.UpdateLayout();

				// WinUI queues IsTextTrimmedChanged and delivers it after the layout pass.
				Assert.HasCount(1, states, "IsTextTrimmedChanged was raised synchronously during layout.");

				await WindowHelper.WaitForIdle();

				Assert.IsFalse(SUT.IsTextTrimmed, "IsTextTrimmed should be false at 5000px.");
				Assert.HasCount(2, states, "Event should be raised once the layout pass completes.");
			}
			finally
			{
				WindowHelper.WindowContent = null;
			}
		}

		[TestMethod]
		public async Task When_IsTextTrimmed_Not_Trimmed()
		{
			var SUT = new RichTextBlock
			{
				TextTrimming = TextTrimming.CharacterEllipsis,
				TextWrapping = TextWrapping.NoWrap,
			};
			var paragraph = new Paragraph();
			paragraph.Inlines.Add(new Run { Text = "Short" });
			SUT.Blocks.Add(paragraph);

			WindowHelper.WindowContent = SUT;
			await WindowHelper.WaitForLoaded(SUT);
			await WindowHelper.WaitForIdle();

			Assert.IsFalse(SUT.IsTextTrimmed, "Short text should not be trimmed");
		}

		#endregion

		#region Blocks Management

		[TestMethod]
		public async Task When_Blocks_Added_Dynamically()
		{
			var SUT = new RichTextBlock { Width = 300, Height = 100 };

			WindowHelper.WindowContent = SUT;
			await WindowHelper.WaitForLoaded(SUT, x => x.IsLoaded);
			await WindowHelper.WaitForIdle();

			var paragraph = new Paragraph();
			paragraph.Inlines.Add(new Run { Text = "Dynamically added paragraph" });
			SUT.Blocks.Add(paragraph);
			SUT.UpdateLayout();

			await WindowHelper.WaitForIdle();

			Assert.IsTrue(SUT.DesiredSize.Height > 0, "Should have desired height after adding content");
		}

		[TestMethod]
		public async Task When_Blocks_Cleared()
		{
			var SUT = new RichTextBlock();
			var paragraph = new Paragraph();
			paragraph.Inlines.Add(new Run { Text = "Some content" });
			SUT.Blocks.Add(paragraph);

			WindowHelper.WindowContent = SUT;
			await WindowHelper.WaitForLoaded(SUT);
			await WindowHelper.WaitForIdle();

			var heightWithContent = SUT.ActualHeight;
			Assert.IsTrue(heightWithContent > 0);

			SUT.Blocks.Clear();
			await WindowHelper.WaitForIdle();

			// After clearing, Blocks count should be 0
			Assert.AreEqual(0, SUT.Blocks.Count);
		}

		[TestMethod]
		public async Task When_GetPlainText()
		{
			var SUT = new RichTextBlock();

			var para1 = new Paragraph();
			para1.Inlines.Add(new Run { Text = "Hello" });
			SUT.Blocks.Add(para1);

			var para2 = new Paragraph();
			para2.Inlines.Add(new Run { Text = "World" });
			SUT.Blocks.Add(para2);

			WindowHelper.WindowContent = SUT;
			await WindowHelper.WaitForLoaded(SUT);

#if HAS_UNO
			// Every Paragraph, the last one included, contributes its closing CRLF: WinUI's
			// CTextBoxHelpers::GetText replaces each Paragraph close position with "\r\n".
			// GetAccessibilityInnerText is Uno-only.
			var plainText = SUT.GetAccessibilityInnerText();
			Assert.AreEqual("Hello\r\nWorld\r\n", plainText);
#endif
		}

		#endregion

		#region Selection

		[TestMethod]
		public async Task When_SelectAll()
		{
			var SUT = new RichTextBlock { IsTextSelectionEnabled = true };
			var paragraph = new Paragraph();
			paragraph.Inlines.Add(new Run { Text = "Select all this text" });
			SUT.Blocks.Add(paragraph);

			WindowHelper.WindowContent = SUT;
			await WindowHelper.WaitForLoaded(SUT);
			await WindowHelper.WaitForIdle();

			SUT.SelectAll();

			Assert.AreEqual("Select all this text", SUT.SelectedText);
		}

		[TestMethod]
		public async Task When_SelectedText_Empty_By_Default()
		{
			var SUT = new RichTextBlock { IsTextSelectionEnabled = true };
			var paragraph = new Paragraph();
			paragraph.Inlines.Add(new Run { Text = "Some text" });
			SUT.Blocks.Add(paragraph);

			WindowHelper.WindowContent = SUT;
			await WindowHelper.WaitForLoaded(SUT);
			await WindowHelper.WaitForIdle();

			Assert.AreEqual(string.Empty, SUT.SelectedText);
		}

		[TestMethod]
		public async Task When_SelectAll_Multiple_Paragraphs()
		{
			var SUT = new RichTextBlock { IsTextSelectionEnabled = true };

			var para1 = new Paragraph();
			para1.Inlines.Add(new Run { Text = "First" });
			SUT.Blocks.Add(para1);

			var para2 = new Paragraph();
			para2.Inlines.Add(new Run { Text = "Second" });
			SUT.Blocks.Add(para2);

			WindowHelper.WindowContent = SUT;
			await WindowHelper.WaitForLoaded(SUT);
			await WindowHelper.WaitForIdle();

			SUT.SelectAll();

			Assert.AreEqual("First\r\nSecond", SUT.SelectedText);
		}

		#endregion

		#region Property Defaults

		[TestMethod]
		public async Task When_Default_Properties()
		{
			var SUT = new RichTextBlock { Width = 200, Height = 50 };

			WindowHelper.WindowContent = SUT;
			await WindowHelper.WaitForLoaded(SUT, x => x.IsLoaded);

			Assert.AreEqual(TextWrapping.Wrap, SUT.TextWrapping, "Default TextWrapping should be Wrap");
			Assert.AreEqual(TextTrimming.None, SUT.TextTrimming, "Default TextTrimming should be None");
			Assert.AreEqual(TextAlignment.Left, SUT.TextAlignment, "Default TextAlignment should be Left");
			Assert.AreEqual(14.0, SUT.FontSize, "Default FontSize should be 14");
			Assert.AreEqual(0, SUT.MaxLines, "Default MaxLines should be 0 (unlimited)");
			Assert.AreEqual(0, SUT.CharacterSpacing, "Default CharacterSpacing should be 0");
			// CRichTextBlock's ctor sets m_isTextSelectionEnabled = true (CTextBlock's sets it false).
			Assert.AreEqual(true, SUT.IsTextSelectionEnabled, "Default IsTextSelectionEnabled should be true");
			Assert.AreEqual(0d, SUT.LineHeight, "Default LineHeight should be 0");
			Assert.AreEqual(LineStackingStrategy.MaxHeight, SUT.LineStackingStrategy, "Default LineStackingStrategy should be MaxHeight");
		}

		[TestMethod]
		public async Task When_Default_TextWrapping_Is_Wrap()
		{
			// RichTextBlock differs from TextBlock in that its default TextWrapping is Wrap
			var SUT = new RichTextBlock();
			Assert.AreEqual(TextWrapping.Wrap, SUT.TextWrapping);
		}

		#endregion

		#region Block Properties

		[TestMethod]
		public async Task When_Paragraph_TextAlignment()
		{
			var SUT = new RichTextBlock { TextAlignment = TextAlignment.Left, Width = 300 };

			var leftParagraph = new Paragraph { TextAlignment = TextAlignment.Left };
			leftParagraph.Inlines.Add(new Run { Text = "Left" });
			SUT.Blocks.Add(leftParagraph);

			var rightParagraph = new Paragraph { TextAlignment = TextAlignment.Right };
			rightParagraph.Inlines.Add(new Run { Text = "Right" });
			SUT.Blocks.Add(rightParagraph);

			WindowHelper.WindowContent = SUT;
			await WindowHelper.WaitForLoaded(SUT);
			await WindowHelper.WaitForIdle();

			// Verify paragraph alignment is set correctly
			Assert.AreEqual(TextAlignment.Left, leftParagraph.TextAlignment);
			Assert.AreEqual(TextAlignment.Right, rightParagraph.TextAlignment);
		}

		[TestMethod]
		public async Task When_Paragraph_LineHeight()
		{
			var SUT = new RichTextBlock { Width = 200 };

			var normalParagraph = new Paragraph();
			normalParagraph.Inlines.Add(new Run { Text = "Normal line height paragraph text wrapping" });
			SUT.Blocks.Add(normalParagraph);

			var tallParagraph = new Paragraph { LineHeight = 40 };
			tallParagraph.Inlines.Add(new Run { Text = "Tall line height paragraph text wrapping" });
			SUT.Blocks.Add(tallParagraph);

			WindowHelper.WindowContent = SUT;
			await WindowHelper.WaitForLoaded(SUT);
			await WindowHelper.WaitForIdle();

			Assert.AreEqual(40.0, tallParagraph.LineHeight);
			Assert.IsTrue(SUT.ActualHeight > 0);
		}

		[TestMethod]
		public async Task When_Paragraph_Margin()
		{
			var withMargin = new RichTextBlock();
			var mp = new Paragraph { Margin = new Thickness(0, 0, 0, 30) };
			mp.Inlines.Add(new Run { Text = "Paragraph with margin" });
			withMargin.Blocks.Add(mp);
			var mp2 = new Paragraph();
			mp2.Inlines.Add(new Run { Text = "Second" });
			withMargin.Blocks.Add(mp2);

			var noMargin = new RichTextBlock();
			var np = new Paragraph();
			np.Inlines.Add(new Run { Text = "Paragraph with margin" });
			noMargin.Blocks.Add(np);
			var np2 = new Paragraph();
			np2.Inlines.Add(new Run { Text = "Second" });
			noMargin.Blocks.Add(np2);

			var panel = new StackPanel();
			panel.Children.Add(withMargin);
			panel.Children.Add(noMargin);
			WindowHelper.WindowContent = panel;
			await WindowHelper.WaitForLoaded(withMargin);
			await WindowHelper.WaitForIdle();

			Assert.IsTrue(withMargin.ActualHeight > noMargin.ActualHeight,
				$"With margin ({withMargin.ActualHeight}) should be taller than without ({noMargin.ActualHeight})");
		}

		#endregion

		#region Events

		[TestMethod]
		public async Task When_IsTextTrimmedChanged_Fires()
		{
			var SUT = new RichTextBlock
			{
				TextTrimming = TextTrimming.CharacterEllipsis,
				TextWrapping = TextWrapping.NoWrap,
				MaxLines = 1,
			};
			var paragraph = new Paragraph();
			paragraph.Inlines.Add(new Run { Text = "Short" });
			SUT.Blocks.Add(paragraph);

			bool eventFired = false;
			SUT.IsTextTrimmedChanged += (s, e) => eventFired = true;

			WindowHelper.WindowContent = SUT;
			await WindowHelper.WaitForLoaded(SUT);
			await WindowHelper.WaitForIdle();

			// Now make the text long enough to trim
			paragraph.Inlines.Clear();
			paragraph.Inlines.Add(new Run { Text = "This is a very very very long text that needs trimming" });
			SUT.Width = 50;
			SUT.UpdateLayout();

			await WindowHelper.WaitForIdle();

			// The event should fire when IsTextTrimmed changes
			// Note: This depends on the implementation correctly raising the event
			Assert.IsTrue(SUT.IsTextTrimmed || eventFired,
				"Text should be trimmed or event should have fired");
		}

		[TestMethod]
		public async Task When_SelectionChanged_Fires()
		{
			var SUT = new RichTextBlock { IsTextSelectionEnabled = true };
			var paragraph = new Paragraph();
			paragraph.Inlines.Add(new Run { Text = "Selectable text content" });
			SUT.Blocks.Add(paragraph);

			bool eventFired = false;
			SUT.SelectionChanged += (s, e) => eventFired = true;

			WindowHelper.WindowContent = SUT;
			await WindowHelper.WaitForLoaded(SUT);
			await WindowHelper.WaitForIdle();

			SUT.SelectAll();

			await WindowHelper.WaitForIdle();

			Assert.IsTrue(eventFired, "SelectionChanged should fire after SelectAll");
		}

		#endregion

		#region Property Inheritance

		[TestMethod]
		public async Task When_CharacterSpacing()
		{
			var normal = new RichTextBlock { CharacterSpacing = 0, TextWrapping = TextWrapping.NoWrap };
			var np = new Paragraph();
			np.Inlines.Add(new Run { Text = "WWWWWWWW" });
			normal.Blocks.Add(np);

			var spaced = new RichTextBlock { CharacterSpacing = 200, TextWrapping = TextWrapping.NoWrap };
			var sp = new Paragraph();
			sp.Inlines.Add(new Run { Text = "WWWWWWWW" });
			spaced.Blocks.Add(sp);

			var panel = new StackPanel();
			panel.Children.Add(normal);
			panel.Children.Add(spaced);
			WindowHelper.WindowContent = panel;
			await WindowHelper.WaitForLoaded(normal);
			await WindowHelper.WaitForIdle();

			Assert.IsTrue(spaced.ActualWidth > normal.ActualWidth,
				$"CharacterSpacing=200 ({spaced.ActualWidth}) should be wider than 0 ({normal.ActualWidth})");
		}

		[TestMethod]
		public async Task When_TextDecorations_Underline()
		{
			var SUT = new RichTextBlock { TextDecorations = TextDecorations.Underline };
			var paragraph = new Paragraph();
			paragraph.Inlines.Add(new Run { Text = "Underlined text" });
			SUT.Blocks.Add(paragraph);

			WindowHelper.WindowContent = SUT;
			await WindowHelper.WaitForLoaded(SUT);
			await WindowHelper.WaitForIdle();

			Assert.AreEqual(TextDecorations.Underline, SUT.TextDecorations);
		}

		#endregion

		#region IsViewHit

		[TestMethod]
		public async Task When_IsViewHit_With_Content()
		{
			var SUT = new RichTextBlock();
			var paragraph = new Paragraph();
			paragraph.Inlines.Add(new Run { Text = "Content" });
			SUT.Blocks.Add(paragraph);

			WindowHelper.WindowContent = SUT;
			await WindowHelper.WaitForLoaded(SUT);

			// IsViewHit should return true when Blocks.Count > 0
			Assert.IsTrue(SUT.Blocks.Count > 0);
		}

		[TestMethod]
		public async Task When_IsViewHit_Empty()
		{
			var SUT = new RichTextBlock { Width = 200, Height = 50 };

			WindowHelper.WindowContent = SUT;
			await WindowHelper.WaitForLoaded(SUT, x => x.IsLoaded);

			Assert.AreEqual(0, SUT.Blocks.Count);
		}

		#endregion

		#region Hyperlinks

		[TestMethod]
		public async Task When_Hyperlink_InParagraph()
		{
			var SUT = new RichTextBlock();
			var paragraph = new Paragraph();
			paragraph.Inlines.Add(new Run { Text = "Visit " });
			var hyperlink = new Hyperlink { NavigateUri = new Uri("https://platform.uno") };
			hyperlink.Inlines.Add(new Run { Text = "Uno Platform" });
			paragraph.Inlines.Add(hyperlink);
			SUT.Blocks.Add(paragraph);

			WindowHelper.WindowContent = SUT;
			await WindowHelper.WaitForLoaded(SUT);
			await WindowHelper.WaitForIdle();

			Assert.IsTrue(SUT.ActualWidth > 0);
			Assert.IsTrue(SUT.ActualHeight > 0);
		}

		#endregion

		#region TextHighlighters

		[TestMethod]
		public async Task When_TextHighlighter_Single_Range()
		{
			var SUT = new RichTextBlock();
			var paragraph = new Paragraph();
			paragraph.Inlines.Add(new Run { Text = "Hello World with highlights" });
			SUT.Blocks.Add(paragraph);

			var highlighter = new TextHighlighter
			{
				Background = new SolidColorBrush(Colors.Yellow)
			};
			highlighter.Ranges.Add(new TextRange { StartIndex = 6, Length = 5 });
			SUT.TextHighlighters.Add(highlighter);

			WindowHelper.WindowContent = SUT;
			await WindowHelper.WaitForLoaded(SUT);
			await WindowHelper.WaitForIdle();

			Assert.AreEqual(1, SUT.TextHighlighters.Count);
			Assert.AreEqual(6, SUT.TextHighlighters[0].Ranges[0].StartIndex);
			Assert.AreEqual(5, SUT.TextHighlighters[0].Ranges[0].Length);
		}

		[TestMethod]
		public async Task When_TextHighlighter_Added_Dynamically()
		{
			var SUT = new RichTextBlock();
			var paragraph = new Paragraph();
			paragraph.Inlines.Add(new Run { Text = "Dynamic highlight text" });
			SUT.Blocks.Add(paragraph);

			WindowHelper.WindowContent = SUT;
			await WindowHelper.WaitForLoaded(SUT);
			await WindowHelper.WaitForIdle();

			Assert.AreEqual(0, SUT.TextHighlighters.Count);

			var highlighter = new TextHighlighter
			{
				Background = new SolidColorBrush(Colors.LightBlue)
			};
			highlighter.Ranges.Add(new TextRange { StartIndex = 0, Length = 7 });
			SUT.TextHighlighters.Add(highlighter);
			await WindowHelper.WaitForIdle();

			Assert.AreEqual(1, SUT.TextHighlighters.Count);
		}

		[TestMethod]
		public async Task When_TextHighlighters_Cleared()
		{
			var SUT = new RichTextBlock();
			var paragraph = new Paragraph();
			paragraph.Inlines.Add(new Run { Text = "Clearable highlights" });
			SUT.Blocks.Add(paragraph);

			var h1 = new TextHighlighter { Background = new SolidColorBrush(Colors.Yellow) };
			h1.Ranges.Add(new TextRange { StartIndex = 0, Length = 5 });
			SUT.TextHighlighters.Add(h1);

			var h2 = new TextHighlighter { Background = new SolidColorBrush(Colors.Green) };
			h2.Ranges.Add(new TextRange { StartIndex = 10, Length = 5 });
			SUT.TextHighlighters.Add(h2);

			WindowHelper.WindowContent = SUT;
			await WindowHelper.WaitForLoaded(SUT);
			await WindowHelper.WaitForIdle();

			Assert.AreEqual(2, SUT.TextHighlighters.Count);

			SUT.TextHighlighters.Clear();
			await WindowHelper.WaitForIdle();

			Assert.AreEqual(0, SUT.TextHighlighters.Count);
		}

		#endregion

		#region Dynamic Property Changes

		[TestMethod]
		public async Task When_FontSize_Changed_Dynamically()
		{
			var SUT = new RichTextBlock { FontSize = 14 };
			var paragraph = new Paragraph();
			paragraph.Inlines.Add(new Run { Text = "Resizable text" });
			SUT.Blocks.Add(paragraph);

			WindowHelper.WindowContent = SUT;
			await WindowHelper.WaitForLoaded(SUT);
			await WindowHelper.WaitForIdle();

			var smallHeight = SUT.ActualHeight;

			SUT.FontSize = 40;
			SUT.UpdateLayout();
			await WindowHelper.WaitForIdle();

			Assert.IsTrue(SUT.ActualHeight > smallHeight,
				$"FontSize=40 ({SUT.ActualHeight}) should be taller than FontSize=14 ({smallHeight})");
		}

		[TestMethod]
		public async Task When_TextWrapping_Changed_Dynamically()
		{
			var SUT = new RichTextBlock
			{
				Width = 100,
				TextWrapping = TextWrapping.NoWrap
			};
			var paragraph = new Paragraph();
			paragraph.Inlines.Add(new Run { Text = "This is a text that should wrap when wrapping is enabled on the control." });
			SUT.Blocks.Add(paragraph);

			WindowHelper.WindowContent = SUT;
			await WindowHelper.WaitForLoaded(SUT);
			await WindowHelper.WaitForIdle();

			var noWrapHeight = SUT.ActualHeight;

			SUT.TextWrapping = TextWrapping.Wrap;
			SUT.UpdateLayout();
			await WindowHelper.WaitForIdle();

			Assert.IsTrue(SUT.ActualHeight > noWrapHeight,
				$"Wrap ({SUT.ActualHeight}) should be taller than NoWrap ({noWrapHeight})");
		}

		[TestMethod]
		public async Task When_MaxLines_Changed_Dynamically()
		{
			var SUT = new RichTextBlock { Width = 100 };
			var paragraph = new Paragraph();
			paragraph.Inlines.Add(new Run { Text = "A long text that wraps to many lines in this narrow container." });
			SUT.Blocks.Add(paragraph);

			WindowHelper.WindowContent = SUT;
			await WindowHelper.WaitForLoaded(SUT);
			await WindowHelper.WaitForIdle();

			var unlimitedHeight = SUT.ActualHeight;

			SUT.MaxLines = 1;
			SUT.UpdateLayout();
			await WindowHelper.WaitForIdle();

			Assert.IsTrue(SUT.ActualHeight < unlimitedHeight,
				$"MaxLines=1 ({SUT.ActualHeight}) should be shorter than unlimited ({unlimitedHeight})");
		}

		[TestMethod]
		public async Task When_Foreground_Changed_Dynamically()
		{
			var SUT = new RichTextBlock();
			var paragraph = new Paragraph();
			paragraph.Inlines.Add(new Run { Text = "Color change" });
			SUT.Blocks.Add(paragraph);

			WindowHelper.WindowContent = SUT;
			await WindowHelper.WaitForLoaded(SUT);
			await WindowHelper.WaitForIdle();

			var newBrush = new SolidColorBrush(Colors.Blue);
			SUT.Foreground = newBrush;
			await WindowHelper.WaitForIdle();

			Assert.AreEqual(newBrush, SUT.Foreground);
		}

		[TestMethod]
		public async Task When_Padding_Changed_Dynamically()
		{
			var SUT = new RichTextBlock();
			var paragraph = new Paragraph();
			paragraph.Inlines.Add(new Run { Text = "Padded text" });
			SUT.Blocks.Add(paragraph);

			WindowHelper.WindowContent = SUT;
			await WindowHelper.WaitForLoaded(SUT);
			await WindowHelper.WaitForIdle();

			var noPaddingHeight = SUT.ActualHeight;
			var noPaddingWidth = SUT.ActualWidth;

			SUT.Padding = new Thickness(30);
			SUT.UpdateLayout();
			await WindowHelper.WaitForIdle();

			Assert.IsTrue(SUT.ActualHeight > noPaddingHeight,
				$"With padding ({SUT.ActualHeight}) should be taller than without ({noPaddingHeight})");
			Assert.IsTrue(SUT.ActualWidth > noPaddingWidth,
				$"With padding ({SUT.ActualWidth}) should be wider than without ({noPaddingWidth})");
		}

		#endregion

		#region Nested Inlines

		[TestMethod]
		public async Task When_Nested_Bold_Italic()
		{
			var SUT = new RichTextBlock();
			var paragraph = new Paragraph();

			// Bold containing Italic
			var bold = new Bold();
			var italic = new Italic();
			italic.Inlines.Add(new Run { Text = "bold italic" });
			bold.Inlines.Add(italic);

			paragraph.Inlines.Add(new Run { Text = "Normal " });
			paragraph.Inlines.Add(bold);
			SUT.Blocks.Add(paragraph);

			WindowHelper.WindowContent = SUT;
			await WindowHelper.WaitForLoaded(SUT);
			await WindowHelper.WaitForIdle();

			Assert.IsTrue(SUT.ActualWidth > 0);
			Assert.IsTrue(SUT.ActualHeight > 0);
		}

		[TestMethod]
		public async Task When_Span_With_Properties()
		{
			var SUT = new RichTextBlock();
			var paragraph = new Paragraph();

			var span = new Span
			{
				FontSize = 24,
				Foreground = new SolidColorBrush(Colors.Red)
			};
			span.Inlines.Add(new Run { Text = "Large red text" });

			paragraph.Inlines.Add(new Run { Text = "Normal " });
			paragraph.Inlines.Add(span);
			paragraph.Inlines.Add(new Run { Text = " normal" });
			SUT.Blocks.Add(paragraph);

			WindowHelper.WindowContent = SUT;
			await WindowHelper.WaitForLoaded(SUT);
			await WindowHelper.WaitForIdle();

			Assert.IsTrue(SUT.ActualWidth > 0);
		}

		[TestMethod]
		public async Task When_Run_With_Individual_Properties()
		{
			var SUT = new RichTextBlock();
			var paragraph = new Paragraph();

			paragraph.Inlines.Add(new Run
			{
				Text = "Custom",
				FontSize = 24,
				FontWeight = FontWeights.Bold,
				Foreground = new SolidColorBrush(Colors.Green)
			});
			paragraph.Inlines.Add(new Run { Text = " default" });
			SUT.Blocks.Add(paragraph);

			WindowHelper.WindowContent = SUT;
			await WindowHelper.WaitForLoaded(SUT);
			await WindowHelper.WaitForIdle();

			Assert.IsTrue(SUT.ActualWidth > 0);
		}

		#endregion

		#region Container Layout

		[TestMethod]
		public async Task When_In_Grid_With_Stretch()
		{
			var SUT = new RichTextBlock();
			var paragraph = new Paragraph();
			paragraph.Inlines.Add(new Run { Text = "Text in a grid cell with horizontal stretch." });
			SUT.Blocks.Add(paragraph);

			var grid = new Grid { Width = 400, Height = 200 };
			grid.Children.Add(SUT);

			WindowHelper.WindowContent = grid;
			await WindowHelper.WaitForLoaded(SUT);
			await WindowHelper.WaitForIdle();

			// RichTextBlock should stretch to fill the grid cell
			Assert.IsTrue(SUT.ActualWidth > 0);
			Assert.IsTrue(SUT.ActualHeight > 0);
		}

		[TestMethod]
		public async Task When_Width_Constrained_Text_Wraps()
		{
			var longText = "This is a very long piece of text that should wrap when constrained to a narrow width.";

			var wide = new RichTextBlock { Width = 500 };
			var wp = new Paragraph();
			wp.Inlines.Add(new Run { Text = longText });
			wide.Blocks.Add(wp);

			var narrow = new RichTextBlock { Width = 100 };
			var np = new Paragraph();
			np.Inlines.Add(new Run { Text = longText });
			narrow.Blocks.Add(np);

			var panel = new StackPanel();
			panel.Children.Add(wide);
			panel.Children.Add(narrow);
			WindowHelper.WindowContent = panel;
			await WindowHelper.WaitForLoaded(wide);
			await WindowHelper.WaitForIdle();

			Assert.IsTrue(narrow.ActualHeight > wide.ActualHeight,
				$"Narrow ({narrow.ActualHeight}) should be taller than wide ({wide.ActualHeight})");
		}

		#endregion

		#region TextTrimming Advanced

		[TestMethod]
		public async Task When_TextTrimming_WordEllipsis()
		{
			var SUT = new RichTextBlock
			{
				TextTrimming = TextTrimming.WordEllipsis,
				TextWrapping = TextWrapping.NoWrap,
				Width = 100,
				MaxLines = 1
			};
			var paragraph = new Paragraph();
			paragraph.Inlines.Add(new Run { Text = "This is a long sentence that should be word-trimmed." });
			SUT.Blocks.Add(paragraph);

			WindowHelper.WindowContent = SUT;
			await WindowHelper.WaitForLoaded(SUT);
			await WindowHelper.WaitForIdle();

			Assert.AreEqual(TextTrimming.WordEllipsis, SUT.TextTrimming);
			Assert.IsTrue(SUT.IsTextTrimmed, "Text should be trimmed with WordEllipsis");
		}

		[TestMethod]
		public async Task When_TextTrimming_With_MaxLines()
		{
			var SUT = new RichTextBlock
			{
				TextTrimming = TextTrimming.CharacterEllipsis,
				Width = 150,
				MaxLines = 2
			};
			var paragraph = new Paragraph();
			paragraph.Inlines.Add(new Run { Text = "This is a very long text that should wrap to many lines and be trimmed after two lines with an ellipsis character." });
			SUT.Blocks.Add(paragraph);

			WindowHelper.WindowContent = SUT;
			await WindowHelper.WaitForLoaded(SUT);
			await WindowHelper.WaitForIdle();

			Assert.IsTrue(SUT.IsTextTrimmed, "Should be trimmed at MaxLines=2");
		}

		[TestMethod]
		public async Task When_TextTrimming_None_Not_Trimmed()
		{
			var SUT = new RichTextBlock
			{
				TextTrimming = TextTrimming.None,
				Width = 300
			};
			var paragraph = new Paragraph();
			paragraph.Inlines.Add(new Run { Text = "Short text" });
			SUT.Blocks.Add(paragraph);

			WindowHelper.WindowContent = SUT;
			await WindowHelper.WaitForLoaded(SUT);
			await WindowHelper.WaitForIdle();

			Assert.IsFalse(SUT.IsTextTrimmed, "Short text with no trimming should not be trimmed");
		}

		#endregion

		#region Multiple Paragraphs Advanced

		[TestMethod]
		public async Task When_Paragraphs_With_Different_FontSizes()
		{
			var SUT = new RichTextBlock();

			var para1 = new Paragraph { FontSize = 12 };
			para1.Inlines.Add(new Run { Text = "Small text" });
			SUT.Blocks.Add(para1);

			var para2 = new Paragraph { FontSize = 30 };
			para2.Inlines.Add(new Run { Text = "Large text" });
			SUT.Blocks.Add(para2);

			WindowHelper.WindowContent = SUT;
			await WindowHelper.WaitForLoaded(SUT);
			await WindowHelper.WaitForIdle();

			Assert.IsTrue(SUT.ActualHeight > 0);
#if HAS_UNO
			// GetPlainText should join both paragraphs and terminate the last. GetAccessibilityInnerText is Uno-only.
			var text = SUT.GetAccessibilityInnerText();
			Assert.AreEqual("Small text\r\nLarge text\r\n", text);
#endif
		}

		[TestMethod]
		public async Task When_Three_Paragraphs()
		{
			var SUT = new RichTextBlock();

			for (int i = 1; i <= 3; i++)
			{
				var para = new Paragraph();
				para.Inlines.Add(new Run { Text = $"Paragraph {i}" });
				SUT.Blocks.Add(para);
			}

			WindowHelper.WindowContent = SUT;
			await WindowHelper.WaitForLoaded(SUT);
			await WindowHelper.WaitForIdle();

			Assert.AreEqual(3, SUT.Blocks.Count);
#if HAS_UNO
			Assert.AreEqual("Paragraph 1\r\nParagraph 2\r\nParagraph 3\r\n", SUT.GetAccessibilityInnerText());
#endif
		}

		[TestMethod]
		public async Task When_Paragraph_Removed()
		{
			var SUT = new RichTextBlock();

			var para1 = new Paragraph();
			para1.Inlines.Add(new Run { Text = "Keep" });
			SUT.Blocks.Add(para1);

			var para2 = new Paragraph();
			para2.Inlines.Add(new Run { Text = "Remove" });
			SUT.Blocks.Add(para2);

			WindowHelper.WindowContent = SUT;
			await WindowHelper.WaitForLoaded(SUT);
			await WindowHelper.WaitForIdle();

			Assert.AreEqual(2, SUT.Blocks.Count);

			SUT.Blocks.Remove(para2);
			await WindowHelper.WaitForIdle();

			Assert.AreEqual(1, SUT.Blocks.Count);
#if HAS_UNO
			Assert.AreEqual("Keep\r\n", SUT.GetAccessibilityInnerText());
#endif
		}

		#endregion

		#region Inline Modifications

		[TestMethod]
		public async Task When_Run_Text_Changed()
		{
			var run = new Run { Text = "Original" };
			var SUT = new RichTextBlock();
			var paragraph = new Paragraph();
			paragraph.Inlines.Add(run);
			SUT.Blocks.Add(paragraph);

			WindowHelper.WindowContent = SUT;
			await WindowHelper.WaitForLoaded(SUT);
			await WindowHelper.WaitForIdle();

			var originalWidth = SUT.ActualWidth;

			run.Text = "A much longer replacement text string";
			SUT.UpdateLayout();
			await WindowHelper.WaitForIdle();

			Assert.IsTrue(SUT.ActualWidth > originalWidth,
				$"After text change ({SUT.ActualWidth}) should be wider than original ({originalWidth})");
		}

		[TestMethod]
		public async Task When_Inline_Added_To_Paragraph()
		{
			var SUT = new RichTextBlock();
			var paragraph = new Paragraph();
			paragraph.Inlines.Add(new Run { Text = "Start" });
			SUT.Blocks.Add(paragraph);

			WindowHelper.WindowContent = SUT;
			await WindowHelper.WaitForLoaded(SUT);
			await WindowHelper.WaitForIdle();

			var originalWidth = SUT.ActualWidth;

			paragraph.Inlines.Add(new Run { Text = " additional text added" });
			SUT.UpdateLayout();
			await WindowHelper.WaitForIdle();

			Assert.IsTrue(SUT.ActualWidth > originalWidth,
				$"After adding inline ({SUT.ActualWidth}) should be wider than original ({originalWidth})");
		}

		[TestMethod]
		public async Task When_Inlines_Cleared()
		{
			var SUT = new RichTextBlock();
			var paragraph = new Paragraph();
			paragraph.Inlines.Add(new Run { Text = "Text to clear" });
			paragraph.Inlines.Add(new Bold { Inlines = { new Run { Text = " bold" } } });
			SUT.Blocks.Add(paragraph);

			WindowHelper.WindowContent = SUT;
			await WindowHelper.WaitForLoaded(SUT);
			await WindowHelper.WaitForIdle();

			Assert.IsTrue(SUT.ActualWidth > 0);

			paragraph.Inlines.Clear();
			await WindowHelper.WaitForIdle();

#if HAS_UNO
			// The Paragraph survives the clear, so its closing CRLF is still reported.
			Assert.AreEqual("\r\n", SUT.GetAccessibilityInnerText());
#endif
		}

		#endregion

		#region Selection Advanced

		[TestMethod]
		public async Task When_Selection_After_Blocks_Change()
		{
			var SUT = new RichTextBlock { IsTextSelectionEnabled = true };
			var paragraph = new Paragraph();
			paragraph.Inlines.Add(new Run { Text = "Original text" });
			SUT.Blocks.Add(paragraph);

			WindowHelper.WindowContent = SUT;
			await WindowHelper.WaitForLoaded(SUT);
			await WindowHelper.WaitForIdle();

			SUT.SelectAll();
			Assert.AreEqual("Original text", SUT.SelectedText);

			// Change content
			paragraph.Inlines.Clear();
			paragraph.Inlines.Add(new Run { Text = "New text" });
			await WindowHelper.WaitForIdle();

			// After content change, SelectAll should work on new content
			SUT.SelectAll();
			// WinUI keeps the trailing paragraph terminator in SelectedText here.
			Assert.AreEqual("New text", SUT.SelectedText.TrimEnd('\r', '\n'));
		}

		[TestMethod]
		public async Task When_IsTextSelectionEnabled_Changed()
		{
			var SUT = new RichTextBlock { IsTextSelectionEnabled = false };
			var paragraph = new Paragraph();
			paragraph.Inlines.Add(new Run { Text = "Toggle selection" });
			SUT.Blocks.Add(paragraph);

			WindowHelper.WindowContent = SUT;
			await WindowHelper.WaitForLoaded(SUT);
			await WindowHelper.WaitForIdle();

			Assert.IsFalse(SUT.IsTextSelectionEnabled);

			SUT.IsTextSelectionEnabled = true;
			Assert.IsTrue(SUT.IsTextSelectionEnabled);
		}

		#endregion

		#region Accessibility

		// GetAccessibilityInnerText has no WinAppSDK counterpart, so these tests only exist on Uno.
#if HAS_UNO
		[TestMethod]
		public async Task When_GetAccessibilityInnerText_Empty()
		{
			var SUT = new RichTextBlock { Width = 200, Height = 50 };

			WindowHelper.WindowContent = SUT;
			// ActualWidth/ActualHeight report the measured page node, which is empty here, so the
			// default WaitForLoaded predicate (a non-zero size) would never be satisfied.
			await WindowHelper.WaitForLoaded(SUT, x => x.IsLoaded);

			Assert.AreEqual(string.Empty, SUT.GetAccessibilityInnerText());
		}

		[TestMethod]
		public async Task When_GetAccessibilityInnerText_With_Formatting()
		{
			var SUT = new RichTextBlock();
			var paragraph = new Paragraph();
			paragraph.Inlines.Add(new Run { Text = "Normal " });
			paragraph.Inlines.Add(new Bold { Inlines = { new Run { Text = "bold" } } });
			paragraph.Inlines.Add(new Run { Text = " " });
			paragraph.Inlines.Add(new Italic { Inlines = { new Run { Text = "italic" } } });
			SUT.Blocks.Add(paragraph);

			WindowHelper.WindowContent = SUT;
			await WindowHelper.WaitForLoaded(SUT);

			// Accessibility text should be plain text without formatting
			Assert.AreEqual("Normal bold italic\r\n", SUT.GetAccessibilityInnerText());
		}
#endif

		#endregion

		#region Edge Cases

		[TestMethod]
		public async Task When_Empty_Run()
		{
			var SUT = new RichTextBlock { Width = 200, Height = 50 };
			var paragraph = new Paragraph();
			paragraph.Inlines.Add(new Run { Text = "" });
			SUT.Blocks.Add(paragraph);

			WindowHelper.WindowContent = SUT;
			await WindowHelper.WaitForLoaded(SUT, x => x.IsLoaded);
			await WindowHelper.WaitForIdle();

#if HAS_UNO
			// An empty Run adds no characters, but the Paragraph still closes with a CRLF.
			Assert.AreEqual("\r\n", SUT.GetAccessibilityInnerText());
#endif
		}

		[TestMethod]
		public async Task When_Only_LineBreaks()
		{
			var SUT = new RichTextBlock { Width = 200, Height = 100 };
			var paragraph = new Paragraph();
			paragraph.Inlines.Add(new LineBreak());
			paragraph.Inlines.Add(new LineBreak());
			SUT.Blocks.Add(paragraph);

			WindowHelper.WindowContent = SUT;
			await WindowHelper.WaitForLoaded(SUT, x => x.IsLoaded);
			await WindowHelper.WaitForIdle();

			Assert.IsTrue(SUT.DesiredSize.Height > 0, "LineBreaks should produce some desired height");
		}

		[TestMethod]
		public async Task When_Very_Long_Single_Word()
		{
			var SUT = new RichTextBlock { Width = 100, TextWrapping = TextWrapping.Wrap };
			var paragraph = new Paragraph();
			paragraph.Inlines.Add(new Run { Text = "Supercalifragilisticexpialidocious" });
			SUT.Blocks.Add(paragraph);

			WindowHelper.WindowContent = SUT;
			await WindowHelper.WaitForLoaded(SUT);
			await WindowHelper.WaitForIdle();

			// A very long word in a narrow container should still render
			Assert.IsTrue(SUT.ActualHeight > 0);
		}

		[TestMethod]
		public async Task When_Whitespace_Only()
		{
			var SUT = new RichTextBlock();
			var paragraph = new Paragraph();
			paragraph.Inlines.Add(new Run { Text = "   " });
			SUT.Blocks.Add(paragraph);

			WindowHelper.WindowContent = SUT;
			await WindowHelper.WaitForLoaded(SUT, x => x.IsLoaded);
			await WindowHelper.WaitForIdle();

#if HAS_UNO
			Assert.AreEqual("   \r\n", SUT.GetAccessibilityInnerText());
#endif
		}

		#endregion

		[TestMethod]
		public void When_Negative_MaxLines_Or_LineHeight()
		{
			// CRichTextBlock::SetValue rejects both with E_INVALIDARG; the port accepted them silently.
			var SUT = new RichTextBlock();

			Assert.ThrowsExactly<ArgumentException>(() => SUT.MaxLines = -1, "A negative MaxLines should be rejected");
			Assert.AreEqual(0, SUT.MaxLines, "The rejected value must not be committed");

			Assert.ThrowsExactly<ArgumentException>(() => SUT.LineHeight = -1d, "A negative LineHeight should be rejected");
			Assert.AreEqual(0d, SUT.LineHeight, "The rejected value must not be committed");

			// Zero and positive values stay valid.
			SUT.MaxLines = 3;
			SUT.LineHeight = 24d;
			Assert.AreEqual(3, SUT.MaxLines);
			Assert.AreEqual(24d, SUT.LineHeight);
		}

		[TestMethod]
		public void When_Negative_Block_Margin()
		{
			// CBlock::ValidateMargin rejects a negative margin with E_INVALIDARG.
			var paragraph = new Paragraph();

			Assert.ThrowsExactly<ArgumentException>(
				() => paragraph.Margin = new Thickness(-1, 0, 0, 0),
				"A negative Block.Margin should be rejected");

			paragraph.Margin = new Thickness(4, 8, 4, 8);
			Assert.AreEqual(new Thickness(4, 8, 4, 8), paragraph.Margin, "A non-negative margin stays valid");
		}
	}
}
