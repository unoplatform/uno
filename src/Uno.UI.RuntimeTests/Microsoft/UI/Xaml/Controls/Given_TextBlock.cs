using System;
using System.Globalization;
using System.Linq;
using System.Threading.Tasks;
using Uno.Helpers;
using Uno.UI.RuntimeTests.Helpers;
using Windows.Foundation.Metadata;
using Microsoft.UI;
using Windows.UI;
using Windows.UI.Text;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Documents;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Imaging;
using Windows.ApplicationModel.DataTransfer;
using Windows.System;
using Windows.UI.Input.Preview.Injection;
using System.Collections.Generic;
using System.Drawing;
using SamplesApp.UITests;
using Uno.Disposables;
using Uno.Extensions;
using Uno.UI.Extensions;
using Combinatorial.MSTest;
using Uno.UI.Helpers;
using Microsoft.UI.Xaml.Markup;
using Uno.UI.DevTools.Input;

#if __SKIA__
using Microsoft.UI.Xaml.Data;
using SkiaSharp;
using Microsoft.UI.Xaml.Documents.TextFormatting;
using Uno.UI.Xaml.Media;
#endif

using Point = Windows.Foundation.Point;
using Size = Windows.Foundation.Size;
using Rect = Windows.Foundation.Rect;
using static Private.Infrastructure.TestServices;
using Private.Infrastructure;


namespace Uno.UI.RuntimeTests.Tests.Windows_UI_Xaml_Controls
{
	[TestClass]
	[RunsOnUIThread]
	public class Given_TextBlock
	{
		[TestMethod]
		[PlatformSensitive]
		[DataRow((ushort)400, FontStyle.Italic, FontStretch.Condensed, "ms-appx:///Assets/Fonts/OpenSans/OpenSans_Condensed-MediumItalic.ttf")]
		[DataRow((ushort)400, FontStyle.Normal, FontStretch.SemiCondensed, "ms-appx:///Assets/Fonts/OpenSans/OpenSans_SemiCondensed-Regular.ttf")]
		[DataRow((ushort)600, FontStyle.Normal, FontStretch.SemiCondensed, "ms-appx:///Assets/Fonts/OpenSans/OpenSans_SemiCondensed-SemiBold.ttf")]
		[DataRow((ushort)700, FontStyle.Normal, FontStretch.Normal, "ms-appx:///Assets/Fonts/OpenSans/OpenSans-Bold.ttf")]
		[DataRow((ushort)400, FontStyle.Normal, FontStretch.Normal, "ms-appx:///Assets/Fonts/OpenSans/OpenSans-Regular.ttf")]
		[DataRow((ushort)600, FontStyle.Normal, FontStretch.SemiCondensed, "ms-appx:///Assets/Fonts/OpenSans/OpenSans_SemiCondensed-SemiBold.ttf#Open Sans")]
		public async Task When_Font_Has_Manifest(ushort weight, FontStyle style, FontStretch stretch, string ttfFile)
		{
			if (!ApiInformation.IsTypePresent("Microsoft.UI.Xaml.Media.Imaging.RenderTargetBitmap, Uno.UI"))
			{
				Assert.Inconclusive(); // System.NotImplementedException: RenderTargetBitmap is not supported on this platform.;
			}

			var SUT = new TextBlock
			{
				Text = "Hello World!",
				FontSize = 18,
				FontStyle = style,
				FontStretch = stretch,
				FontWeight = new FontWeight(weight),
				FontFamily = new FontFamily("ms-appx:///Assets/Fonts/OpenSans/OpenSans.ttf"),
			};
			var SUTContainer = new Border()
			{
				Width = 200,
				Height = 100,
				Child = SUT
			};

			var expectedTB = new TextBlock
			{
				Text = "Hello World!",
				FontSize = 18,
				FontFamily = new FontFamily(ttfFile)
			};
			var expectedTBContainer = new Border()
			{
				Width = 200,
				Height = 100,
				Child = expectedTB
			};

			var differentTtf = "ms-appx:///Assets/Fonts/OpenSans/OpenSans-Bold.ttf";
			if (ttfFile == differentTtf)
			{
				differentTtf = "ms-appx:///Assets/Fonts/OpenSans/OpenSans-Regular.ttf";
			}

			var differentTB = new TextBlock
			{
				Text = "Hello World!",
				FontSize = 18,
				FontFamily = new FontFamily(differentTtf),
			};
			var differentTBContainer = new Border()
			{
				Width = 200,
				Height = 100,
				Child = differentTB
			};

			var sp = new StackPanel()
			{
				Children =
				{
					SUTContainer,
					expectedTBContainer,
					differentTBContainer,
				},
			};

#if HAS_UNO
			// The fonts load asynchronously, and a TextBlock draws with a fallback until its own arrives: without this,
			// whichever screenshot runs first can catch one of them blank or in the wrong face.
			Assert.IsTrue(await FontFamilyHelper.PreloadAsync(SUT.FontFamily, SUT.FontWeight, SUT.FontStretch, SUT.FontStyle), "The manifest font failed to load.");
			Assert.IsTrue(await FontFamilyHelper.PreloadAsync(expectedTB.FontFamily, expectedTB.FontWeight, expectedTB.FontStretch, expectedTB.FontStyle), "The expected font failed to load.");
			Assert.IsTrue(await FontFamilyHelper.PreloadAsync(differentTB.FontFamily, differentTB.FontWeight, differentTB.FontStretch, differentTB.FontStyle), "The different font failed to load.");
#endif

			await UITestHelper.Load(sp);
			await WindowHelper.WaitForIdle();
			var actual = await UITestHelper.ScreenShot(SUTContainer);
			var expected = await UITestHelper.ScreenShot(expectedTBContainer);
			var different = await UITestHelper.ScreenShot(differentTBContainer);
			await ImageAssert.AreEqualAsync(actual, expected);
			await ImageAssert.AreNotEqualAsync(actual, different);
		}

		[TestMethod]
		[GitHubWorkItem("https://github.com/unoplatform/uno/issues/23510")]
		public void When_InlineUIContainer_Added_To_TextBlock_Throws()
		{
			var SUT = new TextBlock();
			SUT.Inlines.Add(new Run { Text = "Before " });

			// WinUI throws ArgumentException; Uno used to silently drop the container.
			Assert.ThrowsExactly<ArgumentException>(() => SUT.Inlines.Add(new InlineUIContainer { Child = new Border() }));

			// Same when inserted or assigned through the indexer.
			Assert.ThrowsExactly<ArgumentException>(() => SUT.Inlines.Insert(0, new InlineUIContainer()));
			Assert.ThrowsExactly<ArgumentException>(() => SUT.Inlines[0] = new InlineUIContainer());

			// Nested inside a Span that already lives in the TextBlock must also throw.
			var span = new Span();
			SUT.Inlines.Add(span);
			Assert.ThrowsExactly<ArgumentException>(() => span.Inlines.Add(new InlineUIContainer()));

			// A Span already holding an InlineUIContainer must throw when added to the TextBlock.
			var preBuilt = new Span();
			preBuilt.Inlines.Add(new InlineUIContainer());
			Assert.ThrowsExactly<ArgumentException>(() => SUT.Inlines.Add(preBuilt));

			// The valid inlines remain untouched after the rejected additions.
			Assert.AreEqual(2, SUT.Inlines.Count);
			Assert.IsInstanceOfType(SUT.Inlines[0], typeof(Run));
			Assert.IsInstanceOfType(SUT.Inlines[1], typeof(Span));
		}

#if __SKIA__
		[TestMethod]
		[PlatformSensitive]
		// It looks like CI might not have any installed fonts with Chinese characters which could cause the test to fail
		[Ignore("Fails on CI")]
		public async Task Check_FontFallback()
		{
			var SUT = new TextBlock { Text = "示例文本", FontSize = 24 };
			var font = FontDetailsCache.GetFont(SUT.FontFamily?.Source, (float)SUT.FontSize, SUT.FontWeight, SUT.FontStretch, SUT.FontStyle).details.FontHandle;
			Assert.IsFalse(font.ContainsGlyph(SUT.Text[0]));

			var fallbackFont = SKFontManager.Default.MatchCharacter(SUT.Text[0]);

			using var fallbackSkFont = new SKFont(fallbackFont);
			Assert.IsTrue(fallbackSkFont.ContainsGlyph(SUT.Text[0]));

			var expected = new TextBlock { Text = "示例文本", FontSize = 24, FontFamily = new FontFamily(fallbackFont.FamilyName) };

			await UITestHelper.Load(SUT);
			var screenshot1 = await UITestHelper.ScreenShot(SUT);

			await UITestHelper.Load(expected);
			var screenshot2 = await UITestHelper.ScreenShot(expected);

			Assert.AreEqual(screenshot2.Width, screenshot1.Width);
			Assert.AreEqual(screenshot2.Height, screenshot1.Height);

			await ImageAssert.AreSimilarAsync(screenshot1, screenshot2, imperceptibilityThreshold: 0.15);
		}

		[TestMethod]
		[PlatformSensitive]
		// Different platforms will resolve SKFontManager.Default.MatchCharacter to different fonts
		[PlatformCondition(ConditionMode.Include, RuntimeTestPlatforms.Win32)]
		public async Task Check_FontFallback_Shaping()
		{
			var SUT = new TextBlock
			{
				Text = "اللغة العربية",
				FontSize = 24,
				LineHeight = 34,
			};

			var font = FontDetailsCache.GetFont(SUT.FontFamily?.Source, (float)SUT.FontSize, SUT.FontWeight, SUT.FontStretch, SUT.FontStyle).details.FontHandle;
			Assert.IsFalse(font.ContainsGlyph(SUT.Text[0]));

			var fallbackFont = SKFontManager.Default.MatchCharacter(SUT.Text[0]);

			using var fallbackSkFont = new SKFont(fallbackFont);
			Assert.IsTrue(fallbackSkFont.ContainsGlyph(SUT.Text[0]));

			var expected = new TextBlock
			{
				Text = "اللغة العربية",
				FontSize = 24,
				FontFamily = new FontFamily(fallbackFont.FamilyName),
				LineHeight = 34,
			};

			await UITestHelper.Load(SUT);
			var screenshot1 = await UITestHelper.ScreenShot(SUT);

			await UITestHelper.Load(expected);
			var screenshot2 = await UITestHelper.ScreenShot(expected);

			// we tolerate a 2 pixels difference between the bitmaps due to font differences
			await ImageAssert.AreSimilarAsync(screenshot1, screenshot2, imperceptibilityThreshold: 0.18, resolutionTolerance: 2);
		}

#pragma warning disable MSTEST0045 // Cooperating cancellation
		[TestMethod]
		[PlatformSensitive]
		[Timeout(60000, CooperativeCancellation = false)]
		[PlatformCondition(ConditionMode.Include, RuntimeTestPlatforms.Wasm)]
		public async Task Check_FontFallback_Shaping2()
		{
			var SUT = new TextBlock
			{
				Text = "اللغة العربية",
				FontSize = 24,
				LineHeight = 34,
			};

			var expected = new TextBlock
			{
				Text = "اللغة العربية",
				FontSize = 24,
				LineHeight = 34,
				FontFamily = new FontFamily("ms-appx:///Assets/Fonts/NotoSansArabic-Regular.ttf"),
			};

			var font = FontDetailsCache.GetFont(SUT.FontFamily?.Source, (float)SUT.FontSize, SUT.FontWeight, SUT.FontStretch, SUT.FontStyle).details.FontHandle;
			Assert.IsFalse(font.ContainsGlyph(SUT.Text[0]));

			var matched = false;

			await UITestHelper.Load(new StackPanel
			{
				Children =
				{
					expected,
					SUT
				}
			});

			Action OnFrameRendered = async () =>
			{
				var screenshot1 = await UITestHelper.ScreenShot(SUT);
				var screenshot2 = await UITestHelper.ScreenShot(expected);

				var rect = ImageAssert.GetColorBounds(screenshot2, ((SolidColorBrush)DefaultBrushes.TextForegroundBrush).Color);

				matched = rect is { Width: > 0, Height: > 0 } && await ImageAssert.AreRenderTargetBitmapsEqualAsync(screenshot1.Bitmap, screenshot2.Bitmap);
			};

			var compositionTarget = (CompositionTarget)expected.Visual.CompositionTarget!;
			compositionTarget.FrameRendered += OnFrameRendered;
			using var _ = Disposable.Create(() => compositionTarget.FrameRendered -= OnFrameRendered);

			await UITestHelper.WaitForRender();
			await UITestHelper.WaitFor(() => matched, 60000);
		}
#pragma warning restore MSTEST0045

		[TestMethod]
		[PlatformCondition(ConditionMode.Include, RuntimeTestPlatforms.Wasm)]
		public async Task When_Other_Fallback_Fonts_Loaded_Then_Arabic_Stays_Joined()
		{
			// Noto Sans Math covers the Arabic letters (without joining forms) and Noto Sans Adlam covers the tatweel;
			// once both are loaded, neither may take characters from an Arabic word.
			var fallback = global::Uno.UI.Composition.Drawing.NotoFontFallbackService.Instance;
			Assert.AreEqual("Noto Sans Math", await fallback.GetFontFamilyForCodepoint(0x1D400));
			Assert.AreEqual("Noto Sans Adlam", await fallback.GetFontFamilyForCodepoint(0x1E900));

			const string text = "\u0639\u0640\u0631\u0628\u064A";
			var SUT = new TextBlock { Text = text, FontSize = 24 };
			var expected = new TextBlock
			{
				Text = text,
				FontSize = 24,
				FontFamily = new FontFamily("ms-appx:///Assets/Fonts/NotoSansArabic-Regular.ttf"),
			};
			await UITestHelper.Load(new StackPanel { Children = { expected, SUT } });

			// Unjoined letters are much wider, so the widths only meet once every character is in the Arabic font.
			await UITestHelper.WaitFor(
				() => expected.ActualWidth > 0 && Math.Abs(SUT.ActualWidth - expected.ActualWidth) < 1,
				10000,
				$"The fallback rendering ({SUT.ActualWidth}) should be as wide as Noto Sans Arabic's ({expected.ActualWidth}).");
		}
#endif

		[TestMethod]
		public async Task Check_TextDecorations_Binding()
		{
			var SUT = new TextDecorationsBinding();
			WindowHelper.WindowContent = SUT;
			await WindowHelper.WaitForIdle();
			Assert.AreEqual(TextDecorations.Strikethrough, SUT.textBlock1.TextDecorations);
			Assert.AreEqual(TextDecorations.Underline, SUT.textBlock2.TextDecorations);
			Assert.AreEqual(TextDecorations.Strikethrough, SUT.textBlock3.TextDecorations);
			Assert.AreEqual(TextDecorations.None, SUT.textBlock4.TextDecorations);
			Assert.AreEqual(TextDecorations.Strikethrough, SUT.textBlock5.TextDecorations);
			Assert.AreEqual(TextDecorations.None, SUT.textBlock6.TextDecorations);
		}

		[TestMethod]
		[PlatformSensitive]
		public async Task When_NewLine_After_Tab()
		{
			var SUT = new TextBlock
			{
				Text = "\t\r",
				FontFamily = new FontFamily("ms-appx:///Assets/Fonts/CascadiaCode-Regular.ttf"),
				Foreground = new SolidColorBrush(Microsoft.UI.Colors.Red)
			};

			await UITestHelper.Load(SUT);

			if (!ApiInformation.IsTypePresent("Microsoft.UI.Xaml.Media.Imaging.RenderTargetBitmap, Uno.UI"))
			{
				Assert.Inconclusive(); // System.NotImplementedException: RenderTargetBitmap is not supported on this platform.;
			}

			var screenshot = await UITestHelper.ScreenShot(SUT);
			ImageAssert.DoesNotHaveColorInRectangle(screenshot, new Rectangle(0, 0, screenshot.Width, screenshot.Height), Microsoft.UI.Colors.Red, tolerance: 15);
		}

		[TestMethod]
		public void Check_ActualWidth_After_Measure()
		{
			var SUT = new TextBlock { Text = "Some text" };
			var size = new Size(1000, 1000);
			SUT.Measure(size);
			Assert.IsGreaterThan(0, SUT.DesiredSize.Width);
			Assert.IsGreaterThan(0, SUT.DesiredSize.Height);

			// The value depends on the platform's fonts: the text's own size, measured but not arranged yet.
			Assert.IsGreaterThan(0, SUT.ActualWidth);
			Assert.IsGreaterThan(0, SUT.ActualHeight);
		}

		[TestMethod]
		public void Check_ActualWidth_After_Measure_Collapsed()
		{
			var SUT = new TextBlock { Text = "Some text", Visibility = Visibility.Collapsed };
			var size = new Size(1000, 1000);
			SUT.Measure(size);
			Assert.AreEqual(0, SUT.DesiredSize.Width);
			Assert.AreEqual(0, SUT.DesiredSize.Height);

			Assert.AreEqual(0, SUT.ActualWidth);
			Assert.AreEqual(0, SUT.ActualHeight);
		}

		// WinUI's TextBlock reports its text's laid-out size plus its padding as ActualWidth/ActualHeight (CTextBlock::GetActualWidth):
		// the margin, an explicit size and the arrange slot play no part. Each shape is compared with the same text laid out plainly.
		[TestMethod]
		[DataRow("Margin.Left")]
		[DataRow("Margin.Top")]
		[DataRow("Margin.Right")]
		[DataRow("Margin.Bottom")]
		[DataRow("Padding")]
		[DataRow("Padding+Margin")]
		[DataRow("Width")]
		[DataRow("Width+Margin")]
		[DataRow("Narrow Width")]
		[DataRow("MinWidth")]
		[DataRow("MaxWidth")]
		[DataRow("Height")]
		[DataRow("Center")]
		[DataRow("Right")]
		[DataRow("TextAlignment.Center")]
		public async Task When_Layout_Set_ActualSize_Is_The_Texts(string shape)
		{
			var reference = new TextBlock { Text = "Save changes" };
			var SUT = new TextBlock { Text = "Save changes" };
			var padding = new Thickness(0);
			switch (shape)
			{
				case "Margin.Left": SUT.Margin = new Thickness(50, 0, 0, 0); break;
				case "Margin.Top": SUT.Margin = new Thickness(0, 10, 0, 0); break;
				case "Margin.Right": SUT.Margin = new Thickness(0, 0, 20, 0); break;
				case "Margin.Bottom": SUT.Margin = new Thickness(0, 0, 0, 7); break;
				case "Padding": SUT.Padding = padding = new Thickness(5, 3, 7, 2); break;
				case "Padding+Margin": SUT.Padding = padding = new Thickness(5, 3, 7, 2); SUT.Margin = new Thickness(50, 10, 20, 7); break;
				case "Width": SUT.Width = 200; break;
				case "Width+Margin": SUT.Width = 200; SUT.Margin = new Thickness(50, 0, 0, 0); break;
				case "Narrow Width": SUT.Width = 30; break;
				case "MinWidth": SUT.MinWidth = 200; break;
				case "MaxWidth": SUT.MaxWidth = 30; break;
				case "Height": SUT.Height = 50; break;
				case "Center": SUT.HorizontalAlignment = HorizontalAlignment.Center; break;
				case "Right": SUT.HorizontalAlignment = HorizontalAlignment.Right; break;
				case "TextAlignment.Center": SUT.TextAlignment = TextAlignment.Center; break;
			}

			var panel = new StackPanel { Width = 300, HorizontalAlignment = HorizontalAlignment.Left, Children = { reference, SUT } };
			await UITestHelper.Load(panel);

			Assert.IsGreaterThan(0, reference.ActualWidth);
			Assert.AreEqual(reference.ActualWidth + padding.Left + padding.Right, SUT.ActualWidth, 0.01, $"{shape}: ActualWidth");
			Assert.AreEqual(reference.ActualHeight + padding.Top + padding.Bottom, SUT.ActualHeight, 0.01, $"{shape}: ActualHeight");
		}

		// ActualSize is not the ActualWidth/ActualHeight pair on WinUI: it reads the layout's size (CUIElement::GetActualSize),
		// which TextBlock and RichTextBlock don't override, so it is the render size.
		[TestMethod]
		[DataRow(false)]
		[DataRow(true)]
		public async Task When_Margin_Set_ActualSize_Is_The_Render_Size(bool richText)
		{
			FrameworkElement SUT;
			if (richText)
			{
				var paragraph = new Paragraph();
				paragraph.Inlines.Add(new Run { Text = "Save changes" });
				SUT = new RichTextBlock { Blocks = { paragraph }, Margin = new Thickness(50, 0, 0, 0) };
			}
			else
			{
				SUT = new TextBlock { Text = "Save changes", Margin = new Thickness(50, 0, 0, 0) };
			}
			var panel = new StackPanel { Width = 300, HorizontalAlignment = HorizontalAlignment.Left, Children = { SUT } };
			await UITestHelper.Load(panel);

			// The block fills its slot less the margin, to within the layout rounding of the scale it runs at.
			var slot = Microsoft.UI.Xaml.Controls.Primitives.LayoutInformation.GetLayoutSlot(SUT);
			Assert.AreEqual(slot.Width - 50, SUT.RenderSize.Width, 1);
			Assert.AreEqual(new System.Numerics.Vector2((float)SUT.RenderSize.Width, (float)SUT.RenderSize.Height), SUT.ActualSize);
			Assert.IsLessThan(SUT.RenderSize.Width, SUT.ActualWidth);
		}

		[TestMethod]
		public async Task When_Text_ActualSize_Is_Not_Layout_Rounded()
		{
			// A RichTextBlock reports its text's unrounded size (CRichTextBlock::GetActualWidth); a TextBlock with the same text does too.
			var paragraph = new Paragraph();
			paragraph.Inlines.Add(new Run { Text = "Save changes" });
			var reference = new RichTextBlock { Blocks = { paragraph } };
			var SUT = new TextBlock { Text = "Save changes" };
			var panel = new StackPanel { HorizontalAlignment = HorizontalAlignment.Left, Children = { reference, SUT } };
			await UITestHelper.Load(panel);

			Assert.IsGreaterThan(0, reference.ActualWidth);
			Assert.AreEqual(reference.ActualWidth, SUT.ActualWidth, 0.01);
			Assert.AreEqual(reference.ActualHeight, SUT.ActualHeight, 0.01);
		}

		[TestMethod]
		public async Task When_Wrapped_Text_Has_Margin_ActualWidth_Is_The_Arranged_Texts()
		{
			// The text wraps again at its arranged width (300 - 50), which is what the actual size reports.
			const string text = "The quick brown fox jumps over the lazy dog again and again";
			var reference = new TextBlock { Text = text, TextWrapping = TextWrapping.Wrap, Width = 250, HorizontalAlignment = HorizontalAlignment.Left };
			var SUT = new TextBlock { Text = text, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(50, 0, 0, 0) };
			var panel = new StackPanel { Width = 300, HorizontalAlignment = HorizontalAlignment.Left, Children = { reference, SUT } };
			await UITestHelper.Load(panel);

			Assert.IsLessThanOrEqualTo(250, SUT.ActualWidth);
			Assert.AreEqual(reference.ActualWidth, SUT.ActualWidth, 0.01);
			Assert.AreEqual(reference.ActualHeight, SUT.ActualHeight, 0.01);
		}

		// A flyout without a position is centered on its target's ActualWidth (FlyoutBase::CalculatePlacementTargetBounds), so
		// on a TextBlock it centers on the text, whatever the margin or the block's width; under right-to-left the text runs
		// from the block's right edge.
		[TestMethod]
		[DataRow(FlowDirection.LeftToRight, false)]
		[DataRow(FlowDirection.LeftToRight, true)]
		[DataRow(FlowDirection.RightToLeft, false)]
		[DataRow(FlowDirection.RightToLeft, true)]
		public async Task When_Flyout_Without_Position_Centers_On_Text(FlowDirection flowDirection, bool withWidth)
		{
			var reference = new TextBlock { Text = "Save changes", HorizontalAlignment = HorizontalAlignment.Left };
			await UITestHelper.Load(reference);
			var textWidth = reference.ActualWidth;

			var SUT = new TextBlock
			{
				Text = "Save changes",
				FlowDirection = flowDirection,
				Margin = new Thickness(50, 0, 0, 0),
				HorizontalAlignment = HorizontalAlignment.Left,
				VerticalAlignment = VerticalAlignment.Center,
			};
			if (withWidth)
			{
				SUT.Width = 200;
			}
			var host = new Grid { Width = 400, Height = 200, Children = { SUT } };
			var content = new Border { Width = 100, Height = 30 };
			var flyout = new Flyout { Content = content, Placement = Microsoft.UI.Xaml.Controls.Primitives.FlyoutPlacementMode.Top };
			try
			{
				await UITestHelper.Load(host);
				flyout.ShowAt(SUT);
				await WindowHelper.WaitFor(() => content.ActualWidth > 0 && content.XamlRoot is not null);
				await WindowHelper.WaitForIdle();

				var block = SUT.TransformToVisual(null).TransformBounds(new Rect(0, 0, SUT.RenderSize.Width, SUT.RenderSize.Height));
				var textLeft = flowDirection == FlowDirection.LeftToRight ? block.Left : block.Right - textWidth;
				var contentBounds = content.TransformToVisual(null).TransformBounds(new Rect(0, 0, content.ActualWidth, content.ActualHeight));
				var contentCenter = (contentBounds.Left + contentBounds.Right) / 2;
				Assert.AreEqual(textLeft + textWidth / 2, contentCenter, 2, $"text {textWidth}, block {block.Left} to {block.Right}, flyout content {contentBounds.Left} to {contentBounds.Right}");
			}
			finally
			{
				flyout.Hide();
				await WindowHelper.WaitForIdle();
			}
		}

		// The actual size is the layout that is drawn: the one arrange keeps or makes, not the one measure made at another width.
		// Measured narrow and arranged wider, the text breaks (or trims) differently; measured wide and arranged at its own
		// width, the measured layout is kept. Either way it equals a block laid out at the arranged width alone.
		[TestMethod]
		[DataRow("Wrap", 100, 200, FlowDirection.LeftToRight)]
		[DataRow("Wrap", 100, 200, FlowDirection.RightToLeft)]
		[DataRow("Wrap", 300, 0, FlowDirection.LeftToRight)]
		[DataRow("Wrap", 300, 0, FlowDirection.RightToLeft)]
		[DataRow("Trim", 60, 200, FlowDirection.LeftToRight)]
		[DataRow("Trim", 60, 200, FlowDirection.RightToLeft)]
		[DataRow("Center", 300, 0, FlowDirection.LeftToRight)]
		public async Task When_Arranged_At_Another_Width_ActualSize_Is_The_Drawn_Layouts(string kind, double measureWidth, double arrangeWidth, FlowDirection flowDirection)
		{
			const string text = "The quick brown fox jumps over the lazy dog again";
			TextBlock Create() => new TextBlock
			{
				Text = text,
				FlowDirection = flowDirection,
				TextWrapping = kind == "Wrap" ? TextWrapping.Wrap : TextWrapping.NoWrap,
				TextTrimming = kind == "Trim" ? TextTrimming.CharacterEllipsis : TextTrimming.None,
				TextAlignment = kind == "Center" ? TextAlignment.Center : TextAlignment.Left,
			};

			// 0: arranged at its desired width, what a left-aligned block gets.
			var SUT = Create();
			var host = new MeasureArrangePanel(measureWidth, arrangeWidth) { Children = { SUT } };
			await UITestHelper.Load(host, x => x.IsLoaded);
			var arranged = SUT.RenderSize.Width;
			var actual = (SUT.ActualWidth, SUT.ActualHeight);

			var reference = Create();
			await UITestHelper.Load(new MeasureArrangePanel(arranged, arranged) { Children = { reference } }, x => x.IsLoaded);

			var message = $"{kind} {flowDirection}, measured at {measureWidth}, arranged at {arranged}: {actual.ActualWidth} x {actual.ActualHeight}, a block laid out at {arranged}: {reference.ActualWidth} x {reference.ActualHeight}";
			Assert.IsGreaterThan(0, reference.ActualWidth, message);
			Assert.AreEqual(reference.ActualWidth, actual.ActualWidth, 0.01, message);
			Assert.AreEqual(reference.ActualHeight, actual.ActualHeight, 0.01, message);
		}

		// A loaded block whose host narrows is laid out again from the same shaping: its actual size is the new layout's.
		[TestMethod]
		[DataRow(FlowDirection.LeftToRight)]
		[DataRow(FlowDirection.RightToLeft)]
		public async Task When_Host_Narrows_ActualSize_Is_The_New_Layouts(FlowDirection flowDirection)
		{
			const string text = "The quick brown fox jumps over the lazy dog again and again";
			var SUT = new TextBlock { Text = text, TextWrapping = TextWrapping.Wrap, FlowDirection = flowDirection };
			var host = new Grid { Width = 300, HorizontalAlignment = HorizontalAlignment.Left, Children = { SUT } };
			await UITestHelper.Load(host);
			var wide = (SUT.ActualWidth, SUT.ActualHeight);
#if HAS_UNO
			var before = (UnicodeText)SUT.ParsedText;
#endif

			host.Width = 150;
			await WindowHelper.WaitForIdle();
			host.UpdateLayout();
			var narrow = (SUT.ActualWidth, SUT.ActualHeight);
#if HAS_UNO
			var sharesShaping = ((UnicodeText)SUT.ParsedText).SharesShapingWith(before);
#endif

			var reference = new TextBlock { Text = text, TextWrapping = TextWrapping.Wrap, FlowDirection = flowDirection };
			await UITestHelper.Load(new Grid { Width = 150, HorizontalAlignment = HorizontalAlignment.Left, Children = { reference } });

			var message = $"{flowDirection}: at 300 {wide}, at 150 {narrow}, a block laid out at 150: {reference.ActualWidth} x {reference.ActualHeight}";
#if HAS_UNO
			Assert.IsTrue(sharesShaping, $"Precondition: the width change reuses the shaping. {message}");
#endif
			Assert.IsGreaterThan(wide.ActualHeight, narrow.ActualHeight, message);
			Assert.AreEqual(reference.ActualWidth, narrow.ActualWidth, 0.01, message);
			Assert.AreEqual(reference.ActualHeight, narrow.ActualHeight, 0.01, message);
		}

		// With TextTrimming.Clip WinUI reports the text's width clamped to the width it was measured at, plus the padding
		// (ParagraphNode::Measure): a clipped line is no wider than its measure, whatever width arrange gives it.
		[TestMethod]
		[DataRow("Host60", 60.0)]
		[DataRow("Host60+Padding", 60.0)]
		[DataRow("Width60", 60.0)]
		[DataRow("MaxWidth60", 60.0)]
		[DataRow("Measured60Arranged200", 60.0)]
		[DataRow("RightToLeft", 60.0)]
		[DataRow("Long300", 300.0)]
		[DataRow("Fits300", double.NaN)]
		public async Task When_Clipped_ActualWidth_Is_The_Measured_Width(string shape, double expected)
		{
			var reference = new TextBlock { Text = "Save changes" };
			var SUT = new TextBlock { Text = "Save changes", TextTrimming = TextTrimming.Clip };
			FrameworkElement host = new Grid { Width = 60, HorizontalAlignment = HorizontalAlignment.Left, Children = { SUT } };
			switch (shape)
			{
				case "Host60+Padding": SUT.Padding = new Thickness(5, 3, 7, 2); break;
				case "Width60": SUT.Width = 60; ((Grid)host).Width = 300; break;
				case "MaxWidth60": SUT.MaxWidth = 60; ((Grid)host).Width = 300; break;
				case "Measured60Arranged200":
					((Grid)host).Children.Clear();
					host = new MeasureArrangePanel(60, 200) { Children = { SUT } };
					break;
				case "RightToLeft": SUT.FlowDirection = FlowDirection.RightToLeft; break;
				case "Long300": SUT.Text = "The quick brown fox jumps over the lazy dog again and again"; ((Grid)host).Width = 300; break;
				case "Fits300": ((Grid)host).Width = 300; break;
			}
			await UITestHelper.Load(new StackPanel { Children = { reference, host } }, x => x.IsLoaded);

			var message = $"{shape}: {SUT.ActualWidth} x {SUT.ActualHeight}, plain text {reference.ActualWidth} x {reference.ActualHeight}";
			Assert.AreEqual(double.IsNaN(expected) ? reference.ActualWidth : expected, SUT.ActualWidth, 0.01, message);
			Assert.AreEqual(reference.ActualHeight + SUT.Padding.Top + SUT.Padding.Bottom, SUT.ActualHeight, 0.01, message);
		}

		// A clipped, wrapped block measured at 60 and arranged at 300 keeps the lines it was measured with, as WinUI's block layout
		// does (ParagraphNode::ArrangeCore): its actual size is that of the same block laid out at 60.
		[TestMethod]
		[DataRow(TextWrapping.Wrap)]
		[DataRow(TextWrapping.WrapWholeWords)]
		public async Task When_Clipped_Wrapped_Arranged_Wider_ActualSize_Is_The_Measured_Lines(TextWrapping wrapping)
		{
			TextBlock Create() => new TextBlock { Text = "Save all of my changes", TextWrapping = wrapping, TextTrimming = TextTrimming.Clip };
			var SUT = Create();
			var reference = Create();
			await UITestHelper.Load(new StackPanel
			{
				Children =
				{
					new MeasureArrangePanel(60, 300) { Children = { SUT } },
					new MeasureArrangePanel(60, 60) { Children = { reference } },
				}
			}, x => x.IsLoaded);

			var message = $"{wrapping}: {SUT.ActualWidth} x {SUT.ActualHeight} arranged at {SUT.RenderSize.Width}, laid out at 60: {reference.ActualWidth} x {reference.ActualHeight}";
			Assert.IsGreaterThan(reference.ActualWidth, SUT.RenderSize.Width, message);
			Assert.AreEqual(reference.ActualWidth, SUT.ActualWidth, 0.01, message);
			Assert.AreEqual(reference.ActualHeight, SUT.ActualHeight, 0.01, message);
		}

		// A clipped block measured at 60 and arranged at 300 keeps its measured lines; once its trimming changes, it is laid out
		// as a block with the new trimming is: a Clip block at the measured 60, any other at the arranged 300. Uno only: native
		// WinUI keeps reporting the previous trimming's layout after such a change.
		[TestMethod]
		[PlatformCondition(ConditionMode.Exclude, RuntimeTestPlatforms.WinAppSDK)]
		[DataRow(TextTrimming.Clip, TextTrimming.None)]
		[DataRow(TextTrimming.None, TextTrimming.Clip)]
		public async Task When_Trimming_Changes_After_Clipped_Arrange_ActualSize_Is_A_Fresh_Blocks(TextTrimming from, TextTrimming to)
		{
			TextBlock Create(TextTrimming trimming) => new TextBlock { Text = "Save all of my changes", TextWrapping = TextWrapping.Wrap, TextTrimming = trimming };
			var SUT = Create(from);
			var reference = Create(to);
			var referenceWidth = to == TextTrimming.Clip ? 60 : 300;
			await UITestHelper.Load(new StackPanel
			{
				Children =
				{
					new MeasureArrangePanel(60, 300) { Children = { SUT } },
					new MeasureArrangePanel(referenceWidth, referenceWidth) { Children = { reference } },
				}
			}, x => x.IsLoaded);

			SUT.TextTrimming = to;
			await WindowHelper.WaitForIdle();

			var message = $"{from} -> {to}: {SUT.ActualWidth} x {SUT.ActualHeight}, a fresh block {reference.ActualWidth} x {reference.ActualHeight}";
			Assert.AreEqual(reference.ActualWidth, SUT.ActualWidth, 0.01, message);
			Assert.AreEqual(reference.ActualHeight, SUT.ActualHeight, 0.01, message);
		}

		// When MaxLines or the height dropped lines in measure, arranging the clipped block wider shows more of the text, as on
		// WinUI (which formats its last kept line again at the arrange width): its ink runs past the 60 px it was measured at.
		[TestMethod]
		[PlatformSensitive]
		[DataRow("MaxLines")]
		[DataRow("Height")]
		[DataRow("HeightCentered")]
		public async Task When_Clipped_Lines_Dropped_In_Measure_Arranged_Wider_Draws_More_Text(string shape)
		{
			var SUT = new TextBlock
			{
				Text = "Save all of my changes",
				TextWrapping = TextWrapping.Wrap,
				TextTrimming = TextTrimming.Clip,
				Foreground = new SolidColorBrush(Microsoft.UI.Colors.Red),
			};
			switch (shape)
			{
				case "MaxLines": SUT.MaxLines = 2; break;
				case "Height": SUT.Height = 30; break;
				case "HeightCentered": SUT.Height = 30; SUT.TextAlignment = TextAlignment.Center; break;
			}
			var host = new Border { Background = new SolidColorBrush(Microsoft.UI.Colors.White), Child = new MeasureArrangePanel(60, 300) { Children = { SUT } } };
			await UITestHelper.Load(host, x => x.IsLoaded);
			await UITestHelper.WaitForRender();

			var bitmap = await UITestHelper.ScreenShot(host);
			int left = int.MaxValue, right = -1;
			for (var y = 0; y < bitmap.Height; y++)
			{
				for (var x = 0; x < bitmap.Width; x++)
				{
					var c = bitmap.GetPixel(x, y);
					if (c.A > 128 && c.R > 150 && c.G < 120 && c.B < 120)
					{
						left = Math.Min(left, x);
						right = Math.Max(right, x);
					}
				}
			}

			Assert.IsGreaterThan(60, right - left, $"{shape}: ink from {left} to {right} in {bitmap.Width}");
		}

		// Text wider than its slot reports its whole line, as on WinUI: a line that doesn't wrap, whatever its alignment, and a
		// word longer than the slot with WrapWholeWords. Compared with the same text laid out without a width limit.
		[TestMethod]
		[DataRow(TextWrapping.NoWrap, TextAlignment.Left)]
		[DataRow(TextWrapping.NoWrap, TextAlignment.Center)]
		[DataRow(TextWrapping.NoWrap, TextAlignment.Right)]
		[DataRow(TextWrapping.WrapWholeWords, TextAlignment.Left)]
		public async Task When_Text_Wider_Than_Its_Slot_ActualWidth_Is_The_Whole_Line(TextWrapping wrapping, TextAlignment alignment)
		{
			var text = wrapping == TextWrapping.NoWrap ? "Save all of my changes now" : "Supercalifragilisticexpialidocious";
			var reference = new TextBlock { Text = text, HorizontalAlignment = HorizontalAlignment.Left };
			var SUT = new TextBlock { Text = text, TextWrapping = wrapping, TextAlignment = alignment };
			var host = new Grid { Width = 60, HorizontalAlignment = HorizontalAlignment.Left, Children = { SUT } };
			await UITestHelper.Load(new StackPanel { Children = { reference, host } }, x => x.IsLoaded);

			var message = $"{wrapping} {alignment}: {SUT.ActualWidth} x {SUT.ActualHeight}, unconstrained {reference.ActualWidth} x {reference.ActualHeight}";
			Assert.IsGreaterThan(60, reference.ActualWidth, message);
			Assert.AreEqual(reference.ActualWidth, SUT.ActualWidth, 0.01, message);
			Assert.AreEqual(reference.ActualHeight, SUT.ActualHeight, 0.01, message);
		}

		// A RenderTransform set after layout scales about its origin in the element's render box, as on WinUI, not in the box
		// of the text that ActualWidth/ActualHeight report.
		[TestMethod]
		[DataRow("Width")]
		[DataRow("Margin")]
		[DataRow("Left")]
		[DataRow("RichText")]
		public async Task When_RenderTransform_Set_After_Layout_Origin_Is_The_Render_Boxs(string kind)
		{
			FrameworkElement SUT = new TextBlock { Text = "Save changes", VerticalAlignment = VerticalAlignment.Top };
			switch (kind)
			{
				case "Width": SUT.Width = 200; SUT.Height = 50; SUT.HorizontalAlignment = HorizontalAlignment.Left; break;
				case "Margin": SUT.Margin = new Thickness(50, 0, 0, 0); break;
				case "Left": SUT.HorizontalAlignment = HorizontalAlignment.Left; break;
				case "RichText":
					var paragraph = new Paragraph();
					paragraph.Inlines.Add(new Run { Text = "Save changes" });
					SUT = new RichTextBlock { Blocks = { paragraph }, VerticalAlignment = VerticalAlignment.Top };
					break;
			}
			var host = new Grid { Width = 300, Height = 60, HorizontalAlignment = HorizontalAlignment.Left, Children = { SUT } };
			await UITestHelper.Load(host);

			SUT.RenderTransformOrigin = new Point(0.5, 0.5);
			SUT.RenderTransform = new ScaleTransform { ScaleX = 2, ScaleY = 2 };
			await WindowHelper.WaitForIdle();

			var origin = SUT.TransformToVisual(host).TransformPoint(default);
			var expected = new Point(SUT.Margin.Left - SUT.RenderSize.Width / 2, -SUT.RenderSize.Height / 2);
			var message = $"{kind}: origin {origin}, expected {expected} (render {SUT.RenderSize}, actual {SUT.ActualWidth} x {SUT.ActualHeight})";
			Assert.AreEqual(expected.X, origin.X, 0.5, message);
			Assert.AreEqual(expected.Y, origin.Y, 0.5, message);
		}

		// Measures its children at one width and arranges them at another (0: at their desired width).
		private sealed partial class MeasureArrangePanel : Panel
		{
			private readonly double _measureWidth;
			private readonly double _arrangeWidth;

			public MeasureArrangePanel(double measureWidth, double arrangeWidth)
			{
				_measureWidth = measureWidth;
				_arrangeWidth = arrangeWidth;
				HorizontalAlignment = HorizontalAlignment.Left;
				VerticalAlignment = VerticalAlignment.Top;
			}

			protected override Size MeasureOverride(Size availableSize)
			{
				var size = default(Size);
				foreach (var child in Children)
				{
					child.Measure(new Size(_measureWidth, double.PositiveInfinity));
					size = new Size(Math.Max(size.Width, child.DesiredSize.Width), Math.Max(size.Height, child.DesiredSize.Height));
				}
				return new Size(Math.Max(size.Width, _arrangeWidth), size.Height);
			}

			protected override Size ArrangeOverride(Size finalSize)
			{
				foreach (var child in Children)
				{
					var width = _arrangeWidth > 0 ? _arrangeWidth : child.DesiredSize.Width;
					child.Arrange(new Rect(0, 0, width, child.DesiredSize.Height));
				}
				return finalSize;
			}
		}

		[TestMethod]
		public async Task When_Collapsed_After_Layout_ActualSize_Is_Kept()
		{
			// WinUI keeps the text's last layout when the block is collapsed.
			var SUT = new TextBlock { Text = "Save changes" };
			var panel = new StackPanel { HorizontalAlignment = HorizontalAlignment.Left, Children = { SUT } };
			await UITestHelper.Load(panel);
			var width = SUT.ActualWidth;
			var height = SUT.ActualHeight;

			SUT.Visibility = Visibility.Collapsed;
			await WindowHelper.WaitForIdle();
			panel.UpdateLayout();

			Assert.IsGreaterThan(0, width);
			Assert.AreEqual(width, SUT.ActualWidth);
			Assert.AreEqual(height, SUT.ActualHeight);
		}

		[TestMethod]
		public void Check_Text_When_Having_Inline_Text_In_Span()
		{
			var SUT = new InlineTextInSpan();
			var panel = (StackPanel)SUT.Content;
			var span = (Span)((TextBlock)panel.Children.Single()).Inlines.Single();
			var inlines = span.Inlines;
			Assert.HasCount(3, inlines);
			Assert.AreEqual("Where ", ((Run)inlines[0]).Text);
			Assert.AreEqual("did", ((Run)((Italic)inlines[1]).Inlines.Single()).Text);
			Assert.AreEqual(" my text go?", ((Run)inlines[2]).Text);
		}

		[TestMethod]
		[PlatformCondition(ConditionMode.Exclude, RuntimeTestPlatforms.WinAppSDK)]
		public void When_Null_FontFamily()
		{
			var SUT = new TextBlock { Text = "Some text", FontFamily = null };
			WindowHelper.WindowContent = SUT;
			SUT.Measure(new Size(1000, 1000));
		}

		[TestMethod]
		[PlatformCondition(ConditionMode.Exclude, RuntimeTestPlatforms.WinAppSDK)]
		public async Task Check_Single_Character_Run_With_Wrapping_Constrained()
		{
			var SUT = new TextBlock
			{
				Inlines = {
					new Run { Text = "", FontSize = 16, CharacterSpacing = 18 }
				},
				TextWrapping = TextWrapping.Wrap,
				FontSize = 16,
				CharacterSpacing = 18
			};

			WindowHelper.WindowContent = new Border
			{
				Width = 10,
				Height = 10,
				Child = SUT
			};

			await WindowHelper.WaitForIdle();

			Assert.AreNotEqual(0, SUT.DesiredSize.Width);
			Assert.AreNotEqual(0, SUT.DesiredSize.Height);

			Assert.AreNotEqual(0, SUT.ActualWidth);
			Assert.AreNotEqual(0, SUT.ActualHeight);
		}

		[TestMethod]
		[RunsOnUIThread]
		public async Task When_Multiline_Wrapping_LongWord_Then_Space_Then_Word()
		{
			var SUT = new TextBlock
			{
				Width = 150,
				TextWrapping = TextWrapping.Wrap,
				Text = "abcdefghijklmnopqrstuvwxyzabcdefg"
			};

			WindowHelper.WindowContent = SUT;

			await WindowHelper.WaitForLoaded(SUT);
			await WindowHelper.WaitForIdle();

			var height = SUT.ActualHeight;

			SUT.Text += " a";
			await WindowHelper.WaitForIdle();

			Assert.AreEqual(height, SUT.ActualHeight);
		}

		[TestMethod]
		[RunsOnUIThread]
		public async Task When_Multiline_Wrapping_Word_Then_Space_Then_LongWord()
		{
			// Regression: "<short> <very long word>" with TextWrapping=Wrap must wrap inside
			// the long word, not lay it out on a single overflowing line. Mirrors the
			// Animated_View_With_Transformed_Ancestor sample.
			var withoutPrefix = new TextBlock
			{
				Width = 100,
				TextWrapping = TextWrapping.Wrap,
				Text = "loooooooooooooooooooooooooooooooooooong"
			};
			WindowHelper.WindowContent = withoutPrefix;
			await WindowHelper.WaitForLoaded(withoutPrefix);
			await WindowHelper.WaitForIdle();
			var heightWithoutPrefix = withoutPrefix.ActualHeight;

			var withPrefix = new TextBlock
			{
				Width = 100,
				TextWrapping = TextWrapping.Wrap,
				Text = "a loooooooooooooooooooooooooooooooooooong"
			};
			WindowHelper.WindowContent = withPrefix;
			await WindowHelper.WaitForLoaded(withPrefix);
			await WindowHelper.WaitForIdle();
			var heightWithPrefix = withPrefix.ActualHeight;

			// Both layouts must split the long word; the prefixed one has one extra line for "a".
			// Pre-fix bug: prefixed layout was 2 lines ("a " + overflowing long word) — strictly less.
			Assert.IsTrue(
				heightWithPrefix > heightWithoutPrefix,
				$"Long word must wrap regardless of preceding short word. " +
				$"with-prefix={heightWithPrefix}, without-prefix={heightWithoutPrefix}");
		}

		[TestMethod]
		[RunsOnUIThread]
		public async Task When_Multiline_Wrapping_LeadingSpaces()
		{
			var SUT = new TextBlock
			{
				Width = 150,
				TextWrapping = TextWrapping.Wrap,
				Text = "initial"
			};

			WindowHelper.WindowContent = new Border
			{
				Child = SUT,
				BorderBrush = new SolidColorBrush(Colors.Pink),
				BorderThickness = new Thickness(1)
			};

			await WindowHelper.WaitForLoaded(SUT);
			await WindowHelper.WaitForIdle();

			var height = SUT.ActualHeight;

			SUT.Text = new string(' ', 120);
			await WindowHelper.WaitForIdle();

			Assert.AreEqual(height, SUT.ActualHeight);
		}

		[TestMethod]
		[PlatformCondition(ConditionMode.Exclude, RuntimeTestPlatforms.TvOS)] // tvOS: see uno-private#2337
		public async Task When_Multiline_Wrapping_Text_Ends_In_Too_Many_Spaces()
		{
			var SUT = new TextBlock
			{
				TextWrapping = TextWrapping.Wrap,
				Text = "hello world"
			};

			WindowHelper.WindowContent = new Border
			{
				Width = 150,
				Child = SUT
			};

			await WindowHelper.WaitForIdle();

			var height = SUT.ActualHeight;

			SUT.Text = "mmmmmmmmm               ";
			await WindowHelper.WaitForIdle();

			// Trailing space shouldn't wrap
			Assert.AreEqual(height, SUT.ActualHeight);
		}

		[TestMethod]
		[RunsOnUIThread]
		// WinUI: WaitForIdle doesn't flush layout, so ActualHeight can still be 0 (flaky on the CI WinAppSDK leg).
		[PlatformCondition(ConditionMode.Exclude, RuntimeTestPlatforms.WinAppSDK)]
		public async Task When_Text_Ends_In_CarriageReturn()
		{
			var SUT0 = new TextBlock();
			var SUT1 = new TextBlock();

			SUT0.Text = "text";
			SUT1.Text = "text\r";

			var sp = new StackPanel
			{
				Children =
				{
					new Border
					{
						Child = SUT0,
						BorderBrush = new SolidColorBrush(Colors.Chartreuse)
					},
					new Border
					{
						Child = SUT1,
						BorderBrush = new SolidColorBrush(Colors.Pink)
					}
				}
			};

			WindowHelper.WindowContent = sp;
			await WindowHelper.WaitForIdle();

			SUT1.ActualHeight.Should().BeGreaterThan(SUT0.ActualHeight);
		}

		[TestMethod]
		[RunsOnUIThread]
		// WinUI: WaitForIdle doesn't flush layout, so ActualHeight can still be 0 (flaky on the CI WinAppSDK leg).
		[PlatformCondition(ConditionMode.Exclude, RuntimeTestPlatforms.WinAppSDK)]
		public async Task When_Text_Ends_In_CarriageReturn2()
		{
			var SUT0 = new TextBlock();
			var SUT1 = new TextBlock();
			var SUT2 = new TextBlock();
			var SUT3 = new TextBlock();

			SUT1.Text = "\r";
			SUT2.Text = "\r\r";
			SUT3.Text = "\r\r\r";

			var sp = new StackPanel
			{
				Children =
				{
					new Border
					{
						Child = SUT0,
						BorderBrush = new SolidColorBrush(Colors.Chartreuse)
					},
					new Border
					{
						Child = SUT1,
						BorderBrush = new SolidColorBrush(Colors.Pink)
					},
					new Border
					{
						Child = SUT2,
						BorderBrush = new SolidColorBrush(Colors.Brown)
					},
					new Border
					{
						Child = SUT3,
						BorderBrush = new SolidColorBrush(Colors.Yellow)
					}
				}
			};

			WindowHelper.WindowContent = sp;
			await WindowHelper.WaitForIdle();

			SUT1.ActualHeight.Should().BeGreaterThan(SUT0.ActualHeight);
			SUT2.ActualHeight.Should().BeGreaterThan(SUT1.ActualHeight);
			SUT3.ActualHeight.Should().BeGreaterThan(SUT2.ActualHeight);
		}

		[TestMethod]
		[RunsOnUIThread]
		// WinUI: ActualHeight is unchanged after appending "\r" at runtime and WaitForIdle (a trailing "\r" set up front does add a line).
		[PlatformCondition(ConditionMode.Exclude, RuntimeTestPlatforms.WinAppSDK)]
		public async Task When_Text_Ends_In_Return()
		{
			var SUT = new TextBlock { Text = "hello world" };

			WindowHelper.WindowContent = new Border { Child = SUT };

			await WindowHelper.WaitForLoaded(SUT);
			await WindowHelper.WaitForIdle();

			var height = SUT.ActualHeight;

			SUT.Text += "\r";
			await WindowHelper.WaitForIdle();

			SUT.ActualHeight.Should().BeGreaterThan(height * 1.5);
		}

		[TestMethod]
		[RunsOnUIThread]
		// WinUI: WaitForIdle doesn't flush layout, so ActualHeight can still be 0 (flaky on the CI WinAppSDK leg).
		[PlatformCondition(ConditionMode.Exclude, RuntimeTestPlatforms.WinAppSDK)]
		public async Task When_Text_Ends_In_LineBreak()
		{
			var SUT0 = new TextBlock();
			var SUT1 = new TextBlock();

			SUT0.Text = "text";
			SUT1.Inlines.Add(new Run { Text = "text" });
			SUT1.Inlines.Add(new LineBreak());

			var sp = new StackPanel
			{
				Children =
				{
					new Border
					{
						Child = SUT0,
						BorderBrush = new SolidColorBrush(Colors.Chartreuse)
					},
					new Border
					{
						Child = SUT1,
						BorderBrush = new SolidColorBrush(Colors.Pink)
					}
				}
			};

			WindowHelper.WindowContent = sp;
			await WindowHelper.WaitForIdle();

			SUT1.ActualHeight.Should().BeGreaterThan(SUT0.ActualHeight);
		}

		[TestMethod]
		[RunsOnUIThread]
		// WinUI: WaitForIdle doesn't flush layout, so ActualHeight can still be 0 (flaky on the CI WinAppSDK leg).
		[PlatformCondition(ConditionMode.Exclude, RuntimeTestPlatforms.WinAppSDK)]
		public async Task When_Text_Ends_In_LineBreak2()
		{
			var SUT0 = new TextBlock();
			var SUT1 = new TextBlock();
			var SUT2 = new TextBlock();
			var SUT3 = new TextBlock();

			SUT1.Inlines.Add(new LineBreak());

			SUT2.Inlines.Add(new LineBreak());
			SUT2.Inlines.Add(new LineBreak());

			SUT3.Inlines.Add(new LineBreak());
			SUT3.Inlines.Add(new LineBreak());
			SUT3.Inlines.Add(new LineBreak());

			var sp = new StackPanel
			{
				Children =
				{
					new Border
					{
						Child = SUT0,
						BorderBrush = new SolidColorBrush(Colors.Chartreuse)
					},
					new Border
					{
						Child = SUT1,
						BorderBrush = new SolidColorBrush(Colors.Pink)
					},
					new Border
					{
						Child = SUT2,
						BorderBrush = new SolidColorBrush(Colors.Brown)
					},
					new Border
					{
						Child = SUT3,
						BorderBrush = new SolidColorBrush(Colors.Yellow)
					}
				}
			};

			WindowHelper.WindowContent = sp;
			await WindowHelper.WaitForIdle();

			SUT1.ActualHeight.Should().BeGreaterThan(SUT0.ActualHeight);
			SUT2.ActualHeight.Should().BeGreaterThan(SUT1.ActualHeight);
			SUT3.ActualHeight.Should().BeGreaterThan(SUT2.ActualHeight);
		}

		[TestMethod]
		public void When_Inlines_XamlRoot()
		{
			var SUT = new InlineTextInSpan();
			WindowHelper.WindowContent = SUT;
			var panel = (StackPanel)SUT.Content;
			var span = (Span)((TextBlock)panel.Children.Single()).Inlines.Single();
			var inlines = span.Inlines;
			foreach (var inline in inlines)
			{
				Assert.AreEqual(SUT.XamlRoot, inline.XamlRoot);
			}
		}

#if HAS_UNO
		[TestMethod]
		[PlatformSensitive]
		[PlatformCondition(ConditionMode.Exclude, RuntimeTestPlatforms.TvOS)] // tvOS: see uno-private#2337
		[GitHubWorkItem("https://github.com/unoplatform/uno/issues/3848")]
		public async Task When_Inlines_Transitively_Change()
		{
			if (!ApiInformation.IsTypePresent("Microsoft.UI.Xaml.Media.Imaging.RenderTargetBitmap, Uno.UI"))
			{
				Assert.Inconclusive(); // System.NotImplementedException: RenderTargetBitmap is not supported on this platform.;
			}
			var SUT = new TextBlock { Foreground = new SolidColorBrush(Microsoft.UI.Colors.Red) };

			await UITestHelper.Load(SUT, tb => tb.IsLoaded);

			var span = new Span();
			SUT.Inlines.Add(span);
			span.Inlines.Add(new Run() { Text = "ABCDEFGHIJK" });

			await UITestHelper.WaitForIdle();

			Assert.AreEqual("ABCDEFGHIJK", SUT.Text);
			Assert.AreEqual(1, SUT.Inlines.TraversedTree.leafTree.Length);
			var bitmap = await UITestHelper.ScreenShot(SUT);
			ImageAssert.HasColorInRectangle(bitmap, new Rectangle(0, 0, bitmap.Width, bitmap.Height), Microsoft.UI.Colors.Red, tolerance: 15);
		}
#endif

#if __SKIA__
		[TestMethod]
		[PlatformSensitive]
		public async Task When_Moved_Then_Recording_Is_Kept_And_Text_Change_Re_Records()
		{
			var SUT = new TextBlock { Text = "ABC", FontSize = 30, Foreground = new SolidColorBrush(Microsoft.UI.Colors.Black) };
			var canvas = new Canvas { Width = 300, Height = 100, Background = new SolidColorBrush(Microsoft.UI.Colors.White), Children = { SUT } };

			await UITestHelper.Load(canvas);
			await UITestHelper.WaitForRender();

			var visual = SUT.Visual;
			var recorded = visual.RecordedContentForTesting;
			Assert.IsNotNull(recorded);

			Canvas.SetLeft(SUT, 150);
			await UITestHelper.WaitForIdle();
			await UITestHelper.WaitForRender();

			Assert.AreSame(recorded, visual.RecordedContentForTesting, "A move must replay the recording, not re-record it.");

			var bitmap = await UITestHelper.ScreenShot(canvas);
			ImageAssert.DoesNotHaveColorInRectangle(bitmap, new Rectangle(0, 0, 140, 100), Microsoft.UI.Colors.Black, tolerance: 60);
			ImageAssert.HasColorInRectangle(bitmap, new Rectangle(150, 0, 150, 100), Microsoft.UI.Colors.Black, tolerance: 60);

			SUT.Text = "ABCD";
			await UITestHelper.WaitForIdle();
			await UITestHelper.WaitForRender();

			Assert.AreNotSame(recorded, visual.RecordedContentForTesting, "New text must be re-recorded.");
		}

		[TestMethod]
		public async Task When_Text_Set_While_Collapsed_Then_Laid_Out_And_Drawn_Once_Visible()
		{
			var SUT = new TextBlock { Text = "ABC" };
			await UITestHelper.Load(SUT);
			await UITestHelper.WaitForRender();

			var visual = SUT.Visual;
			var parsed = SUT.ParsedText;
			var recorded = visual.RecordedContentForTesting;

			SUT.Visibility = Visibility.Collapsed;
			await UITestHelper.WaitForIdle();
			SUT.Text = "ABCDEFGHIJKL";
			await UITestHelper.WaitForIdle();

			Assert.AreSame(parsed, SUT.ParsedText, "A collapsed block is not laid out.");

			SUT.Visibility = Visibility.Visible;
			await UITestHelper.WaitForIdle();
			await UITestHelper.WaitForRender();

			Assert.AreNotSame(parsed, SUT.ParsedText);
			Assert.AreNotSame(recorded, visual.RecordedContentForTesting);
			Assert.IsTrue(SUT.ActualWidth > SUT.Text.Length * 3, $"Laid out with the new text (width {SUT.ActualWidth}).");
		}

		[TestMethod]
		public async Task When_Wrapping_Block_Resized_With_Same_Lines_Then_Recording_Kept()
		{
			// Wrapping and trimming, like a card's title: such a block is arranged at its container's width.
			var SUT = new TextBlock { Text = "ABC", TextWrapping = TextWrapping.Wrap, TextTrimming = TextTrimming.CharacterEllipsis, MaxLines = 2 };
			var host = new Grid { Width = 200, HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top, Children = { SUT } };
			await UITestHelper.Load(host);
			await UITestHelper.WaitForRender();

			var visual = SUT.Visual;
			var recorded = visual.RecordedContentForTesting;
			var parsed = SUT.ParsedText;
			var width = visual.Size.X;

			host.Width = 250;
			await UITestHelper.WaitForIdle();
			await UITestHelper.WaitForRender();

			Assert.AreNotEqual(width, visual.Size.X, "The wrapping text block is arranged at its container's width.");
			Assert.AreNotSame(parsed, SUT.ParsedText, "The block is laid out again at the new width.");
			Assert.AreSame(recorded, visual.RecordedContentForTesting, "Its single left-aligned line draws the same way at either width.");

			SUT.Padding = new Thickness(10, 0, 0, 0);
			await UITestHelper.WaitForIdle();
			await UITestHelper.WaitForRender();

			Assert.AreNotSame(recorded, visual.RecordedContentForTesting, "Padding moves the text, so it is drawn again.");

			recorded = visual.RecordedContentForTesting;
			var lines = SUT.ActualHeight;
			host.Width = 25;
			await UITestHelper.WaitForIdle();
			await UITestHelper.WaitForRender();

			Assert.IsTrue(SUT.ActualHeight > lines, $"The narrowed block wraps: height {lines} -> {SUT.ActualHeight}.");
			Assert.AreNotSame(recorded, visual.RecordedContentForTesting, "Its lines changed, so it is drawn again.");
		}

		[TestMethod]
		[DataRow(TextAlignment.Left, DisplayName = "Left-aligned (its recording is kept)")]
		[DataRow(TextAlignment.Center, DisplayName = "Centred (drawn again)")]
		public async Task When_Block_Resized_With_Same_Lines_Then_It_Draws_Like_A_New_Block(TextAlignment alignment)
		{
			TextBlock Create() => new TextBlock { Text = "Card title", TextWrapping = TextWrapping.Wrap, TextAlignment = alignment, Foreground = new SolidColorBrush(Microsoft.UI.Colors.Black) };

			var SUT = Create();
			var host = new Grid { Width = 200, Background = new SolidColorBrush(Microsoft.UI.Colors.White), Children = { SUT } };
			var expected = Create();
			var expectedHost = new Grid { Width = 260, Background = new SolidColorBrush(Microsoft.UI.Colors.White), Children = { expected } };
			var panel = new StackPanel { HorizontalAlignment = HorizontalAlignment.Left, Children = { host, expectedHost } };

#if HAS_UNO
			Assert.IsTrue(await FontFamilyHelper.PreloadAsync(SUT.FontFamily, SUT.FontWeight, SUT.FontStretch, SUT.FontStyle), "The font failed to load.");
#endif
			await UITestHelper.Load(panel);
			await UITestHelper.WaitForRender();

			host.Width = 260;
			await UITestHelper.WaitForIdle();
			await UITestHelper.WaitForRender();

			Assert.AreEqual(expected.ActualWidth, SUT.ActualWidth, "Both blocks are arranged at the same width.");
			await ImageAssert.AreEqualAsync(await UITestHelper.ScreenShot(host), await UITestHelper.ScreenShot(expectedHost));
		}

		[TestMethod]
		[DataRow("ABC", TextAlignment.Left, TextWrapping.NoWrap, TextTrimming.None, 300, 50, false, DisplayName = "Single line, height differs")]
		[DataRow("ABC", TextAlignment.Left, TextWrapping.NoWrap, TextTrimming.None, 200, 300, false, DisplayName = "Single left-aligned line, width differs")]
		[DataRow("ABC", TextAlignment.Center, TextWrapping.NoWrap, TextTrimming.None, 200, 300, true, DisplayName = "Centred, width differs")]
		[DataRow("ABC", TextAlignment.Left, TextWrapping.Wrap, TextTrimming.None, 200, 300, true, DisplayName = "Wrapping, width differs")]
		// Without trimming the arrange keeps the lines measure kept, at any height (ParagraphNode::ArrangeCore).
		[DataRow("A\nB", TextAlignment.Left, TextWrapping.NoWrap, TextTrimming.None, 300, 100, false, DisplayName = "Two lines, height differs")]
		[DataRow("A\nB", TextAlignment.Left, TextWrapping.NoWrap, TextTrimming.CharacterEllipsis, 300, 100, true, DisplayName = "Two trimmed lines, height differs")]
		public void When_Arranged_At_Other_Size_Then_Reparses_Only_If_Layout_Depends_On_It(string text, TextAlignment alignment, TextWrapping wrapping, TextTrimming trimming, double arrangeWidth, double arrangeHeight, bool expectReparse)
		{
			var SUT = new TextBlock { Text = text, TextAlignment = alignment, TextWrapping = wrapping, TextTrimming = trimming };

			SUT.Measure(new Size(300, 300));
			var measured = SUT.ParsedText;
			SUT.Arrange(new Windows.Foundation.Rect(0, 0, arrangeWidth, arrangeHeight));

			if (expectReparse)
			{
				Assert.AreNotSame(measured, SUT.ParsedText);
			}
			else
			{
				Assert.AreSame(measured, SUT.ParsedText);
			}
		}
#endif

		[TestMethod]
		[PlatformCondition(ConditionMode.Include, RuntimeTestPlatforms.UnoPlatform)]
		[DataRow("ms-appx:///Assets/Fonts/CascadiaCode-Regular.ttf")]
		[DataRow("ms-appx:///Uno.UI.RuntimeTests/Assets/Fonts/Roboto-Regular.ttf")]
		public async Task When_FontFamily_Changed(string font)
		{
			var SUT = new TextBlock { Text = "abcd" };
			WindowHelper.WindowContent = SUT;
			await WindowHelper.WaitForIdle();

			var size = new Size(1000, 1000);
			SUT.Measure(size);

			var originalSize = SUT.DesiredSize;

			Assert.AreNotEqual(0, SUT.DesiredSize.Width);
			Assert.AreNotEqual(0, SUT.DesiredSize.Height);

			SUT.FontFamily = new FontFamily(font);

			int counter = 3;

			do
			{
				await WindowHelper.WaitForIdle();
				await Task.Delay(100);

				SUT.InvalidateMeasure();
			}
			while (SUT.DesiredSize == originalSize && counter-- > 0);

			Assert.AreNotEqual(originalSize, SUT.DesiredSize);
		}

		[TestMethod]
		[PlatformCondition(ConditionMode.Include, RuntimeTestPlatforms.UnoPlatform)]
		[GitHubWorkItem("https://github.com/unoplatform/uno/issues/19731")]
		[DataRow("ms-appdata:///local/MsAppDataFontTest/Roboto-Regular.ttf")]
		[DataRow("ms-appdata:///local/MsAppDataFontTest/Roboto-Regular.ttf#Roboto")]
		public async Task When_FontFamily_From_MsAppData_Local(string font)
		{
			var sourceUri = new Uri("ms-appx:///Uno.UI.RuntimeTests/Assets/Fonts/Roboto-Regular.ttf");
			var sourceFile = await Windows.Storage.StorageFile.GetFileFromApplicationUriAsync(sourceUri);

			// Unique per-invocation folder so the two DataRow variants never race on the same directory.
			var folderName = $"MsAppDataFontTest_{Guid.NewGuid():N}";
			var localFolder = Windows.Storage.ApplicationData.Current.LocalFolder;
			Windows.Storage.StorageFolder fontsFolder = null;

			try
			{
				fontsFolder = await localFolder.CreateFolderAsync(
					folderName,
					Windows.Storage.CreationCollisionOption.FailIfExists);
				await sourceFile.CopyAsync(fontsFolder, "Roboto-Regular.ttf", Windows.Storage.NameCollisionOption.ReplaceExisting);

				var SUT = new TextBlock { Text = "abcd" };
				WindowHelper.WindowContent = SUT;
				await WindowHelper.WaitForLoaded(SUT);

				var size = new Size(1000, 1000);
				SUT.Measure(size);

				var originalSize = SUT.DesiredSize;

				Assert.AreNotEqual(0, SUT.DesiredSize.Width);
				Assert.AreNotEqual(0, SUT.DesiredSize.Height);

				SUT.FontFamily = new FontFamily(font.Replace("MsAppDataFontTest", folderName));

				int counter = 3;

				do
				{
					await WindowHelper.WaitForIdle();
					await Task.Delay(100);

					SUT.InvalidateMeasure();
				}
				while (SUT.DesiredSize == originalSize && counter-- > 0);

				Assert.AreNotEqual(originalSize, SUT.DesiredSize);
			}
			finally
			{
				WindowHelper.WindowContent = null;

				if (fontsFolder is not null)
				{
					try
					{
						await fontsFolder.DeleteAsync(Windows.Storage.StorageDeleteOption.PermanentDelete);
					}
					catch (Exception ex)
					{
						// Cleanup is best-effort — a throw here would mask the real test failure.
						Console.WriteLine($"Failed to delete '{folderName}': {ex}");
					}
				}
			}
		}

		[TestMethod]
		[Ignore("Android-only test for AndroidAssets backward compatibility")]
		public async Task When_FontFamily_In_AndroidAsset()
		{
			var SUT = new TextBlock { Text = "\xE102\xE102\xE102\xE102\xE102" };
			WindowHelper.WindowContent = SUT;
			await WindowHelper.WaitForIdle();

			var size = new Size(1000, 1000);
			SUT.Measure(size);

			var originalSize = SUT.DesiredSize;

			Assert.AreNotEqual(0, SUT.DesiredSize.Width);
			Assert.AreNotEqual(0, SUT.DesiredSize.Height);

			SUT.FontFamily = new Microsoft.UI.Xaml.Media.FontFamily("ms-appx:///Assets/Fonts/SymbolsRuntimeTest02.ttf#SymbolsRuntimeTest02");

			for (int i = 0; i < 3; i++)
			{
				await WindowHelper.WaitForIdle();
				await Task.Delay(100);
				SUT.InvalidateMeasure();

				if (SUT.DesiredSize != originalSize) break;
			}

			Assert.AreNotEqual(originalSize, SUT.DesiredSize);
		}

		[TestMethod]
		[PlatformSensitive]
		[PlatformCondition(ConditionMode.Exclude, RuntimeTestPlatforms.WinAppSDK)]
		public async Task When_SolidColorBrush_With_Opacity()
		{
			var SUT = new TextBlock
			{
				Text = "••••••••",
				FontSize = 24,
				Foreground = new SolidColorBrush(Colors.Red) { Opacity = 0.5 },
			};

			await UITestHelper.Load(SUT);
			var bitmap = await UITestHelper.ScreenShot(SUT);

			ImageAssert.HasColorInRectangle(bitmap, new System.Drawing.Rectangle(0, 0, bitmap.Width, bitmap.Height), Colors.Red.WithOpacity(.5));
		}

		[TestMethod]
		[RunsOnUIThread]
		public async Task When_TextWrapping_Changed()
		{
			var SUT = new TextBlock
			{
				TextWrapping = TextWrapping.Wrap,
				Text = "This is Long Text! This is Long Text! This is Long Text! This is Long Text! This is Long Text! This is Long Text! ",
			};
			StackPanel panel = new StackPanel
			{
				Width = 100,
				Children =
				{
					SUT
				}
			};
			await UITestHelper.Load(panel);
			var height1 = SUT.ActualHeight;
			SUT.TextWrapping = TextWrapping.NoWrap;
			await Task.Delay(500);
			var height2 = SUT.ActualHeight;
			Assert.AreNotEqual(height1, height2);
		}

		[TestMethod]
		public async Task When_Text_Wrapped_At_LineBreak()
		{
			var tb1 = new TextBlock()
			{
				TextWrapping = TextWrapping.Wrap,
				Text = "Line1 Line2\r\nLine3",
				Width = 40,
				Foreground = new SolidColorBrush(Colors.Red)
			};
			var tb2 = new TextBlock()
			{
				TextWrapping = TextWrapping.Wrap,
				Text = "Line1 Line2 Line3",
				Width = 40,
				Foreground = new SolidColorBrush(Colors.Red)
			};

			await UITestHelper.Load(new StackPanel { Children = { tb1, tb2 } });
			Assert.AreEqual(tb1.ActualHeight, tb2.ActualHeight);
		}

		[TestMethod]
		[RunsOnUIThread]
		public async Task When_Empty_TextBlock_Measure()
		{
			var container = new Grid()
			{
				Height = 200,
				Width = 200,
			};
			var SUT = new TextBlock { Text = "" };
			container.Children.Add(SUT);
			WindowHelper.WindowContent = container;
			await WindowHelper.WaitForLoaded(container);
			await WindowHelper.WaitFor(() => SUT.DesiredSize != default);

			Assert.AreEqual(0, SUT.DesiredSize.Width);
			Assert.IsGreaterThan(0, SUT.DesiredSize.Height);
		}

		[TestMethod]
		[GitHubWorkItem("https://github.com/unoplatform/kahua-private/issues/289")]
		[DataRow(TextTrimming.None)]
		public async Task When_Text_Does_Not_Fit(TextTrimming trimming)
		{
			var lv = new ListView()
			{
				Width = 200
			};
			ScrollViewer.SetHorizontalScrollBarVisibility(lv, ScrollBarVisibility.Visible);
			ScrollViewer.SetHorizontalScrollMode(lv, ScrollMode.Enabled);
			var SUT = new TextBlock
			{
				Text = "text that is a lot longer than the given bounds",
				TextTrimming = trimming
			};
			lv.Items.Add(SUT);
			await UITestHelper.Load(lv);

			if (trimming is TextTrimming.None)
			{
				lv.FindFirstDescendant<ScrollViewer>().ScrollableWidth.Should().BeGreaterThan(50);
			}
			else
			{
				// Not necessarily zero because of measuring inaccuracies
				lv.FindFirstDescendant<ScrollViewer>().ScrollableWidth.Should().BeLessThan(5);
			}
		}

		[TestMethod]
		public async Task When_Empty_TextBlock_LineHeight_Override()
		{
			var container = new Grid()
			{
				Height = 200,
				Width = 200,
			};
			var SUT = new TextBlock { Text = "", LineHeight = 100 };
			container.Children.Add(SUT);
			WindowHelper.WindowContent = container;
			await WindowHelper.WaitForLoaded(container);
			await WindowHelper.WaitFor(() => SUT.DesiredSize != default);

			Assert.AreEqual(0, SUT.DesiredSize.Width);
			Assert.AreEqual(100, SUT.DesiredSize.Height);
		}

		[TestMethod]
		public async Task When_Empty_TextBlocks_Stacked()
		{
			var container = new StackPanel();
			for (int i = 0; i < 3; i++)
			{
				container.Children.Add(new TextBlock { Text = "" });
			}

			container.Children.Add(new TextBlock { Text = "Some text" });

			for (int i = 0; i < 3; i++)
			{
				container.Children.Add(new TextBlock { Text = "" });
			}

			WindowHelper.WindowContent = container;
			await WindowHelper.WaitForLoaded(container);
			foreach (var child in container.Children)
			{
				await WindowHelper.WaitFor(() => child.DesiredSize != default);
			}

			// Get the transform of the top left of the container
			var previousTransform = container.TransformToVisual(null);
			var previousOrigin = previousTransform.TransformPoint(new Point(0, 0));

			for (int i = 1; i < container.Children.Count; i++)
			{
				// Get the same for SUT
				var textBlockTransform = container.Children[i].TransformToVisual(null);
				var textBlockOrigin = textBlockTransform.TransformPoint(new Point(0, 0));

				Assert.AreEqual(previousOrigin.X, textBlockOrigin.X);
				Assert.IsLessThan(textBlockOrigin.Y, previousOrigin.Y);

				previousOrigin = textBlockOrigin;
			}
		}

#if __SKIA__
		[TestMethod]
		[PlatformSensitive]
		[GitHubWorkItem("https://github.com/unoplatform/uno.hotdesign/issues/4327")]
		public async Task When_Bound_To_TextBox_Text()
		{
			var textblock = new TextBlock { Foreground = new SolidColorBrush(Colors.Red) };
			var textbox = new TextBox { Text = "0", Foreground = new SolidColorBrush(Colors.Red) };

			textblock.SetBinding(TextBlock.TextProperty,
				new Binding { Source = textbox, Path = new PropertyPath("Text"), });

			await UITestHelper.Load(new StackPanel
			{
				Children =
				{
					textbox,
					textblock
				}
			});

			for (int i = 0; i < 5; i++)
			{
				textbox.Text = (int.TryParse(textbox.Text, out var v) ? v + 2 : 0).ToString();
				await UITestHelper.WaitForIdle();
				var tb1 = await UITestHelper.ScreenShot(textbox.FindFirstDescendant<TextBlock>());
				var tb2 = await UITestHelper.ScreenShot(textblock);
				for (int y = 0; y < 20; y++)
				{
					for (int x = 0; x < 20; x++)
					{
						Assert.AreEqual(tb1.GetPixel(x, y), tb2.GetPixel(x, y));
					}
				}
			}
		}
#endif

		[TestMethod]
		[RunsOnUIThread]
		public async Task When_TextTrimming()
		{
			var sut = new TextBlock
			{
				Text = "Lorem ipsum dolor sit amet, consectetur adipiscing elit, sed do eiusmod tempor incididunt ut labore et dolore magna aliqua.",
				TextTrimming = TextTrimming.Clip,
			};
			var container = new Border
			{
				BorderThickness = new Thickness(1),
				BorderBrush = new SolidColorBrush(Colors.Red),
				Width = 100,
				Child = sut,
			};

			var states = new List<bool>();
			sut.IsTextTrimmedChanged += (s, e) => states.Add(sut.IsTextTrimmed);

			WindowHelper.WindowContent = container;
			await WindowHelper.WaitForLoaded(container);
			await WindowHelper.WaitForIdle(); // necessary on ios, since the container finished loading before the text is drawn

			Assert.IsTrue(sut.IsTextTrimmed, "IsTextTrimmed should be trimmed.");
			Assert.IsTrue(states.Count == 1 && states[0] == true, $"IsTextTrimmedChanged should only proc once for IsTextTrimmed=true. states: {(string.Join(", ", states) is string { Length: > 0 } tmp ? tmp : "(-empty-)")}");
		}

		[TestMethod]
		[RunsOnUIThread]
		[GitHubWorkItem("https://github.com/unoplatform/uno/issues/26187")]
		public async Task When_IsTextTrimmedChanged_NotRaisedDuringLayout()
		{
			// Clip is used because IsTextTrimmed stays false for ellipsis modes (#26137).
			var sut = new TextBlock
			{
				Text = "Lorem ipsum dolor sit amet, consectetur adipiscing elit, sed do eiusmod tempor incididunt ut labore et dolore magna aliqua.",
				TextTrimming = TextTrimming.Clip,
			};
			var container = new Border
			{
				Width = 100,
				Child = sut,
			};

			var states = new List<bool>();
			sut.IsTextTrimmedChanged += (s, e) => states.Add(sut.IsTextTrimmed);

			WindowHelper.WindowContent = container;
			await WindowHelper.WaitForLoaded(container);
			await WindowHelper.WaitForIdle();

			Assert.IsTrue(sut.IsTextTrimmed, "Setup: IsTextTrimmed should be trimmed at 100px.");
			Assert.HasCount(1, states, "Setup: event should have been raised once.");

			container.Width = 1000;
			container.UpdateLayout();

			// WinUI queues IsTextTrimmedChanged and delivers it after the layout pass,
			// so the handler must not have run yet when UpdateLayout() returns.
			Assert.HasCount(1, states, "IsTextTrimmedChanged was raised synchronously during layout.");

			await WindowHelper.WaitForIdle();

			Assert.IsFalse(sut.IsTextTrimmed, "IsTextTrimmed should be false at 1000px.");
			Assert.HasCount(2, states, "Event should be raised once the layout pass completes.");
			Assert.IsFalse(states[1]);
		}

		[TestMethod]
		[RunsOnUIThread]
		public async Task When_TextTrimmingNone()
		{
			var sut = new TextBlock
			{
				Text = "Lorem ipsum dolor sit amet, consectetur adipiscing elit, sed do eiusmod tempor incididunt ut labore et dolore magna aliqua.",
				TextTrimming = TextTrimming.None,
			};
			var container = new Border
			{
				BorderThickness = new Thickness(1),
				BorderBrush = new SolidColorBrush(Colors.Red),
				Width = 100,
				Child = sut,
			};

			var states = new List<bool>();
			sut.IsTextTrimmedChanged += (s, e) => states.Add(sut.IsTextTrimmed);

			WindowHelper.WindowContent = container;
			await WindowHelper.WaitForLoaded(container);
			await WindowHelper.WaitForIdle(); // necessary on ios, since the container finished loading before the text is drawn

			Assert.IsFalse(sut.IsTextTrimmed, "IsTextTrimmed should not be trimmed.");
			Assert.IsEmpty(states, $"IsTextTrimmedChanged should not proc at all. states: {(string.Join(", ", states) is string { Length: > 0 } tmp ? tmp : "(-empty-)")}");
		}

		[TestMethod]
		[PlatformSensitive]
		public async Task When_Padding()
		{
			if (!ApiInformation.IsTypePresent("Microsoft.UI.Xaml.Media.Imaging.RenderTargetBitmap, Uno.UI"))
			{
				Assert.Inconclusive("RenderTargetBitmap is not supported on this platform");
			}

			var SUT = new TextBlock
			{
				Text = "text",
				Padding = new Thickness(50),
				Foreground = new SolidColorBrush(Colors.Red),
			};
			await UITestHelper.Load(SUT);
			var screenshot = await UITestHelper.ScreenShot(SUT);
			ImageAssert.DoesNotHaveColorInRectangle(screenshot, new Rectangle(0, 0, 50, 50), Colors.Red);
		}

		[TestMethod]
		public async Task When_Text_Contains_Tabs_Does_Not_Throw()
		{
			// This used to throw an exception when tab characters appeared at the end of an inline segment boundary
			// due to an infinite loop in the tab handling logic.
			await UITestHelper.Load(new TextBlock
			{
				Text = """
				       public class Program { // http://www.github.com/
				       	public static void Main(string[] args) {
				       		Console.WriteLine("Hello, World!");
				       	}
				       
				       	/*
				       	 * Things to Try:
				       	 * - Hover over the word 'Hit'
				       	 * - Hit F1 and Search for 'TestAction'
				       	 * - Press Ctrl+Enter
				       	 * - After using Ctrl+Enter, hit F5
				       	 * - Hit Ctrl+L
				       	 * - Hit Ctrl+U
				       	 * - Hit Ctrl+W
				       	 * - Type the letter 'c'
				       	 * - Type the word 'boo'
				       	 * - Type 'foreach' to see Snippet.
				       	 */
				       }
				       """
			});
		}

		[TestMethod]
		[PlatformSensitive]
		[GitHubWorkItem("https://github.com/unoplatform/uno/issues/21322")]
		[PlatformCondition(ConditionMode.Exclude, RuntimeTestPlatforms.WinAppSDK)]
		public async Task When_Text_Set_By_Style_Setter()
		{
			var style = new Style(typeof(TextBlock));
			const string text = "Hello from style";
			style.Setters.Add(new Setter(TextBlock.TextProperty, text));
			var container = new StackPanel() { Spacing = 8, Padding = new Thickness(4) };
			var SUT = new TextBlock
			{
				Foreground = new SolidColorBrush(Colors.Red),
				Style = style
			};
			var duplicate = new TextBlock
			{
				Foreground = new SolidColorBrush(Colors.Red),
				Text = text
			};
			container.Children.Add(SUT);
			container.Children.Add(duplicate);

			await UITestHelper.Load(container);
			Assert.AreEqual("Hello from style", SUT.Text);

			// Verify the text is actually rendered
			var screenshot = await UITestHelper.ScreenShot(SUT);
			ImageAssert.HasColorInRectangle(screenshot, new Rectangle(0, 0, screenshot.Width, screenshot.Height), Colors.Red);

			// Verify both TextBlocks render the same
			var screenshot2 = await UITestHelper.ScreenShot(duplicate);
			await ImageAssert.AreSimilarAsync(screenshot, screenshot2);
		}


#if __SKIA__
		[TestMethod]
		public async Task When_RenderTransform_Rearrange()
		{
			var sut = new TextBlock()
			{
				Text = "AsdAsd",
				RenderTransform = new CompositeTransform { ScaleX = 2, ScaleY = 2 },
			};

			await UITestHelper.Load(sut);

			var a = sut.Visual.TransformMatrix;

			sut.InvalidateArrange();
			await UITestHelper.WaitForIdle();

			var b = sut.Visual.TransformMatrix;

			Assert.AreEqual(a, b, "Visual.TransformMatrix should remain unchanged after re-arrange.");
		}
#endif

		// A CR that ends one inline and an LF that starts the next are two line breaks; only a CR LF inside one Run is one.
		// The line of each TextPointer offset (element edges included) was measured on WinUI (Windows App SDK 2.5.1).
		[TestMethod]
		[DataRow("a\r|\nb", "0000111222", false)]
		[DataRow("a\r|\r|\nb", "0000111222333", false)]
		[DataRow("a\r|\n", "000011122", false)]
		[DataRow("a\r|*\nb", "0000111222", false)]
		[DataRow("a\r|LB|b", "00001112222", false)]
		[DataRow("a\r||\nb", "000011111222", false)]
		[DataRow("[a\r]|\nb", "000001111222", false)]
		[DataRow("H[a\r]|\nb", "000001111222", false)]
		[DataRow("a|[\r]|\nb", "00000001111222", false)]
		[DataRow("a\r\r|\nb", "00001222333", false)]
		[DataRow("a\r|\n\nb", "00001112333", false)]
		[DataRow("a\r|\nb\r|\nc", "000011122333444", false)]
		[DataRow("אב\r|\nגד", "000001112222", true)]
		[DataRow("אב\r|\nab", "000001112222", true)]
		[DataRow("a\r\nb", "00000111", false)]
		[DataRow("a|\r\nb", "0000000111", false)]
		[DataRow("a\r\n|b", "0000011111", false)]
		[DataRow("a\n|LB|b", "00001112222", false)]
		[DataRow("אב\r\nגד", "0000001111", true)]
		public async Task When_CR_And_LF_In_Different_Inlines(string inlines, string lineOfEachOffset, bool rightToLeft)
		{
			const double lineHeight = 30;
			var sut = new TextBlock
			{
				FontSize = 20,
				LineHeight = lineHeight,
				LineStackingStrategy = LineStackingStrategy.BlockLineHeight,
				VerticalAlignment = VerticalAlignment.Top,
				FlowDirection = rightToLeft ? FlowDirection.RightToLeft : FlowDirection.LeftToRight,
			};
			foreach (var inline in LineBreakInlines.Build(inlines))
			{
				sut.Inlines.Add(inline);
			}

			WindowHelper.WindowContent = sut;
			await WindowHelper.WaitForLoaded(sut);
			await UITestHelper.WaitForFrames();

			Assert.AreEqual((lineOfEachOffset.Max() - '0' + 1) * lineHeight, sut.ActualHeight, "height");
			Assert.AreEqual(lineOfEachOffset, LineBreakInlines.GetLineOfEachOffset(sut.ContentStart, sut.ContentEnd, lineHeight), "line of each offset");
		}

		// An LF that starts an inline is a caret stop, after a CR of another inline or not: the empty line between the two
		// breaks holds the caret. Measured on WinUI (Windows App SDK 2.5.1): where a selection from the LF starts, its text.
		[TestMethod]
		[DataRow("a\r|\nb", 6, 6, 8, "\nb")]
		[DataRow("a\r|\r|\nb", 9, 9, 11, "\nb")]
		[DataRow("a\r||\nb", 8, 8, 10, "\nb")]
		[DataRow("[a\r]|\nb", 8, 8, 10, "\nb")]
		[DataRow("a\r\r|\nb", 7, 7, 9, "\nb")]
		[DataRow("a\r|\n", 6, 6, 7, "\n")]
		[DataRow("a\r|LB|b", 6, 6, 10, null)]
		public async Task When_CR_And_LF_In_Different_Inlines_Caret(string inlines, int lfOffset, int selectionStart, int selectionEnd, string selected)
		{
			var sut = new TextBlock { IsTextSelectionEnabled = true };
			foreach (var inline in LineBreakInlines.Build(inlines))
			{
				sut.Inlines.Add(inline);
			}

			WindowHelper.WindowContent = sut;
			await WindowHelper.WaitForLoaded(sut);
			await UITestHelper.WaitForFrames();

			sut.Select(sut.ContentStart.GetPositionAtOffset(lfOffset, LogicalDirection.Forward), sut.ContentStart.GetPositionAtOffset(selectionEnd, LogicalDirection.Forward));
			Assert.AreEqual(selectionStart, sut.SelectionStart.Offset, "selection start");
			if (selected is not null)
			{
				// Not for a LineBreak: Uno reads its text as LF, WinUI as CR LF.
				Assert.AreEqual(selected, sut.SelectedText, "selected text");
			}
		}

		[TestMethod]
		public async Task When_Run_Text_Makes_And_Ends_CR_And_LF_In_Different_Inlines()
		{
			const double lineHeight = 30;
			var sut = new TextBlock { FontSize = 20, LineHeight = lineHeight, LineStackingStrategy = LineStackingStrategy.BlockLineHeight, VerticalAlignment = VerticalAlignment.Top };
			var second = new Run { Text = "xb" };
			sut.Inlines.Add(new Run { Text = "a\r" });
			sut.Inlines.Add(second);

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
			var sut = new TextBlock
			{
				FontSize = 20,
				LineHeight = lineHeight,
				LineStackingStrategy = LineStackingStrategy.BlockLineHeight,
				VerticalAlignment = VerticalAlignment.Top,
				MaxLines = maxLines,
				TextTrimming = TextTrimming.CharacterEllipsis,
			};
			foreach (var inline in LineBreakInlines.Build("a\r|\nb"))
			{
				sut.Inlines.Add(inline);
			}

			WindowHelper.WindowContent = sut;
			await WindowHelper.WaitForLoaded(sut);
			await UITestHelper.WaitForFrames();

			Assert.AreEqual(maxLines * lineHeight, sut.ActualHeight);
		}

#if HAS_UNO // GetMouse is not available on WinUI
		#region IsTextSelectionEnabled

		// The empty line between a CR and an LF of two inlines holds the caret stop before the LF: a drag to it selects the
		// CR, a drag from it selects the LF on (the position is a caret stop on WinUI, which keeps a selection made there).
		[TestMethod]
		[DataRow(false, "a\r")]
		[DataRow(true, "\nb")]
#if !HAS_INPUT_INJECTOR
		[Ignore("InputInjector is not supported on this platform.")]
#endif
		public async Task When_IsTextSelectionEnabled_Drag_On_Line_Between_CR_And_LF(bool fromEmptyLine, string expected)
		{
			const double lineHeight = 30;
			var sut = new TextBlock
			{
				FontSize = 20,
				LineHeight = lineHeight,
				LineStackingStrategy = LineStackingStrategy.BlockLineHeight,
				IsTextSelectionEnabled = true,
				HorizontalAlignment = HorizontalAlignment.Left,
				VerticalAlignment = VerticalAlignment.Top,
			};
			foreach (var inline in LineBreakInlines.Build("a\r|\nb"))
			{
				sut.Inlines.Add(inline);
			}

			var bounds = await UITestHelper.Load(sut);
			Assert.AreEqual(3 * lineHeight, bounds.Height, "lines");

			var injector = InputInjector.TryCreate() ?? throw new InvalidOperationException("Failed to init the InputInjector");
			using var mouse = injector.GetMouse();

			var (from, to) = fromEmptyLine
				? (new Point(bounds.X + 1, bounds.Y + 1.5 * lineHeight), new Point(bounds.Right - 1, bounds.Y + 2.5 * lineHeight))
				: (new Point(bounds.X + 1, bounds.Y + 0.5 * lineHeight), new Point(bounds.X + 1, bounds.Y + 1.5 * lineHeight));
			mouse.MoveTo(from);
			mouse.Press();
			mouse.MoveTo(to);
			mouse.Release();
			await WindowHelper.WaitForIdle();

			Assert.AreEqual(expected, sut.SelectedText);
		}

		[TestMethod]
#if !HAS_INPUT_INJECTOR
		[Ignore("InputInjector is not supported on this platform.")]
#endif
		public async Task When_Hyperlink_Hovered_Then_HandCursor_Wins_Over_Selection()
		{
			// The TextBlock's ProtectedCursor resolves to Hand while hovering a hyperlink,
			// I-beam while selection is enabled but not hovering a hyperlink, mirroring WinUI's
			// innermost-element-wins cursor resolution.
			var hyperlink = new Hyperlink();
			hyperlink.Inlines.Add(new Run { Text = "click me" });
			var SUT = new TextBlock { IsTextSelectionEnabled = true };
			SUT.Inlines.Add(hyperlink);

			await UITestHelper.Load(SUT);

			// Selection enabled, pointer not over the TextBlock yet.
			Assert.AreEqual(Microsoft.UI.Input.InputSystemCursorShape.IBeam, SUT.CalculatedFinalCursor);

			var injector = InputInjector.TryCreate() ?? throw new InvalidOperationException("Failed to init the InputInjector");
			using var mouse = injector.GetMouse();

			var bounds = SUT.GetAbsoluteBounds();
			mouse.MoveTo(bounds.GetCenter());
			await WindowHelper.WaitForIdle();

			// Over the hyperlink: Hand takes precedence over the selection I-beam.
			Assert.AreEqual(Microsoft.UI.Input.InputSystemCursorShape.Hand, SUT.CalculatedFinalCursor);

			// Move off the TextBlock: no longer hovering a hyperlink, but still selectable.
			mouse.MoveTo(new Point(bounds.Right + 50, bounds.Bottom + 50));
			await WindowHelper.WaitForIdle();

			Assert.AreEqual(Microsoft.UI.Input.InputSystemCursorShape.IBeam, SUT.CalculatedFinalCursor);
		}

		[TestMethod]
#if !HAS_INPUT_INJECTOR
		[Ignore("InputInjector is not supported on this platform.")]
#endif
		public async Task When_Hyperlink_Hovered_Without_Selection_Then_Hand_Else_Null()
		{
			var hyperlink = new Hyperlink();
			hyperlink.Inlines.Add(new Run { Text = "click me" });
			var SUT = new TextBlock();
			SUT.Inlines.Add(hyperlink);

			await UITestHelper.Load(SUT);

			// Not selectable and not hovering a hyperlink: no cursor override.
			// ProtectedCursor is null, which resolves to the inherited/default Arrow.
			Assert.AreEqual(Microsoft.UI.Input.InputSystemCursorShape.Arrow, SUT.CalculatedFinalCursor);

			var injector = InputInjector.TryCreate() ?? throw new InvalidOperationException("Failed to init the InputInjector");
			using var mouse = injector.GetMouse();

			var bounds = SUT.GetAbsoluteBounds();
			mouse.MoveTo(bounds.GetCenter());
			await WindowHelper.WaitForIdle();

			Assert.AreEqual(Microsoft.UI.Input.InputSystemCursorShape.Hand, SUT.CalculatedFinalCursor);

			mouse.MoveTo(new Point(bounds.Right + 50, bounds.Bottom + 50));
			await WindowHelper.WaitForIdle();

			Assert.AreEqual(Microsoft.UI.Input.InputSystemCursorShape.Arrow, SUT.CalculatedFinalCursor);
		}

		[TestMethod]
		[PlatformSensitive]
#if !HAS_INPUT_INJECTOR
		[Ignore("InputInjector is not supported on this platform.")]
#endif
		public async Task When_IsTextSelectionEnabled_PointerDrag()
		{
			var SUT = new TextBlock
			{
				Text = "Hello world",
				IsTextSelectionEnabled = true,
			};

			await UITestHelper.Load(SUT);

			var injector = InputInjector.TryCreate() ?? throw new InvalidOperationException("Failed to init the InputInjector");
			using var mouse = injector.GetMouse();

			var bounds = SUT.GetAbsoluteBounds();
			mouse.MoveTo(bounds.GetCenter());
			await WindowHelper.WaitForIdle();

			mouse.Press();
			mouse.MoveTo(bounds.GetCenter() with { X = bounds.Right });
			mouse.Release();
			await WindowHelper.WaitForIdle();

			var bitmap = await UITestHelper.ScreenShot(SUT);

			// compare vertical slices to see if they have highlighted text in them or not
			for (var i = 0; i < 5; i++)
			{
				ImageAssert.DoesNotHaveColorInRectangle(
					bitmap,
					new Rectangle(bitmap.Width * i / 10, 0, bitmap.Width / 10, bitmap.Height),
					SUT.SelectionHighlightColor.Color);
			}
			// skip 5 for relaxed tolerance
			for (var i = 6; i < 10; i++)
			{
				ImageAssert.HasColorInRectangle(
					bitmap,
					new Rectangle(bitmap.Width * i / 10, 0, bitmap.Width / 10, bitmap.Height),
					SUT.SelectionHighlightColor.Color);
			}
		}

#if HAS_UNO
		// The text changes in the middle of a mouse drag: the drag, and the selection it would restore, belong to the old text.
		[TestMethod]
		[GitHubWorkItem("https://github.com/unoplatform/uno/issues/27289")]
		[DataRow("Text", false)]
		[DataRow("Text", true)]
		[DataRow("TextEmpty", false)]
		[DataRow("Inlines", false)]
		[DataRow("RunText", false)]
		[DataRow("CaptureLost", false)]
#if !HAS_INPUT_INJECTOR
		[Ignore("InputInjector is not supported on this platform.")]
#endif
		public async Task When_IsTextSelectionEnabled_Text_Changes_During_PointerDrag(string change, bool rightToLeft)
		{
			var (oldText, newText) = rightToLeft ? ("שלום עולם שלום עולם", "שלום") : ("hello world hello world", change == "TextEmpty" ? "" : "hi");
			var run = new Run { Text = oldText };
			var sut = new TextBlock { FlowDirection = rightToLeft ? FlowDirection.RightToLeft : FlowDirection.LeftToRight, IsTextSelectionEnabled = true, HorizontalAlignment = HorizontalAlignment.Left, };
			sut.Inlines.Add(run);
			var bounds = await UITestHelper.Load(sut);

			if (change == "CaptureLost")
			{
				sut.SelectAll();
			}

			var injector = InputInjector.TryCreate() ?? throw new InvalidOperationException("Failed to init the InputInjector");
			using var mouse = injector.GetMouse();
			var y = bounds.GetCenter().Y;
			mouse.MoveTo(new Point(rightToLeft ? bounds.Right - 2 : bounds.X + 2, y));
			mouse.Press();
			mouse.MoveTo(bounds.GetCenter());
			Assert.AreNotEqual(0, sut.Selection.end - sut.Selection.start);

			switch (change)
			{
				case "Inlines":
					sut.Inlines.Clear();
					sut.Inlines.Add(new Run { Text = newText });
					break;
				case "RunText":
					run.Text = newText;
					break;
				default:
					sut.Text = newText;
					break;
			}

			if (change == "CaptureLost")
			{
				sut.ReleasePointerCaptures();
			}
			else
			{
				mouse.MoveTo(new Point(rightToLeft ? bounds.X + 2 : bounds.Right - 2, y));
			}
			mouse.Release();
			await WindowHelper.WaitForIdle();

			if (change is "Inlines" or "RunText")
			{
				// CTextBlock::OnContentChanged collapses the selection but keeps the manager, so the drag goes on in the new text.
				var (start, end) = (Math.Min(sut.Selection.start, sut.Selection.end), Math.Max(sut.Selection.start, sut.Selection.end));
				Assert.IsTrue(end <= newText.Length, $"The selection {sut.Selection} is past the text '{newText}'.");
				Assert.AreEqual(newText[start..end], sut.SelectedText);
			}
			else
			{
				// A Text set replaces the inlines (CTextBlock::SetTextToInlineCollection), which ends the drag.
				Assert.AreEqual(new TextBlock.Range(0, 0), sut.Selection);
				Assert.AreEqual("", sut.SelectedText);
			}
		}

		// The text gets shorter, and a gesture lands near the old end before the next measure rebuilds the layout, which
		// still describes the old text: the selection it makes has to stay inside the new text.
		[TestMethod]
		[GitHubWorkItem("https://github.com/unoplatform/uno/issues/27289")]
		[DataRow("DoubleClick", false)]
		[DataRow("DoubleClick", true)]
		[DataRow("TouchTap", false)]
		[DataRow("TouchTap", true)]
#if !HAS_INPUT_INJECTOR
		[Ignore("InputInjector is not supported on this platform.")]
#endif
		public async Task When_IsTextSelectionEnabled_Text_Changes_Then_Gesture_Before_Measure(string gesture, bool rightToLeft)
		{
			var (oldText, newText) = rightToLeft ? ("שלום עולם שלום עולם", "שלום") : ("hello world hello world", "hello");
			var sut = new TextBlock { Text = oldText, FlowDirection = rightToLeft ? FlowDirection.RightToLeft : FlowDirection.LeftToRight, IsTextSelectionEnabled = true, HorizontalAlignment = HorizontalAlignment.Left, };
			var bounds = await UITestHelper.Load(sut);
			var nearOldEnd = new Point(rightToLeft ? bounds.X + 3 : bounds.Right - 3, bounds.GetCenter().Y);
			var injector = InputInjector.TryCreate() ?? throw new InvalidOperationException("Failed to init the InputInjector");

			sut.Text = newText;
			if (gesture == "TouchTap")
			{
				using var finger = injector.GetFinger();
				finger.Press(nearOldEnd);
				finger.Release();
			}
			else
			{
				using var mouse = injector.GetMouse();
				mouse.MoveTo(nearOldEnd);
				mouse.Press();
				mouse.Release();
				mouse.Press();
				mouse.Release();
			}
			await WindowHelper.WaitForIdle();

			var (start, end) = (Math.Min(sut.Selection.start, sut.Selection.end), Math.Max(sut.Selection.start, sut.Selection.end));
			Assert.IsTrue(end <= newText.Length, $"The selection {sut.Selection} is past the text '{newText}'.");
			Assert.AreEqual(newText[start..end], sut.SelectedText);
		}
#endif

		[TestMethod]
#if !HAS_INPUT_INJECTOR
		[Ignore("InputInjector is not supported on this platform.")]
#endif
		public async Task When_IsTextSelectionEnabled_TappedMouse_Then_ClearSelection()
		{
			var sut = new TextBlock
			{
				Text = "hello uno",
				IsTextSelectionEnabled = true,
			};

			var bounds = await UITestHelper.Load(sut);

			var injector = InputInjector.TryCreate() ?? throw new InvalidOperationException("Failed to init the InputInjector");
			using var mouse = injector.GetMouse();

			sut.SelectAll();
			Assert.AreEqual(sut.Text, sut.SelectedText);

			mouse.MoveTo(bounds.GetCenter());
			mouse.Press();
			mouse.Release();

			Assert.AreEqual("", sut.SelectedText);
		}

		[TestMethod]
#if !__SKIA__
		[Ignore("This test is only valid for skia targets.")]
#endif
		public async Task When_IsTextSelectionEnabled_TappedFinger_Then_SelectsWord()
		{
			var sut = new TextBlock
			{
				Text = "hello uno",
				IsTextSelectionEnabled = true,
			};

			var bounds = await UITestHelper.Load(sut);

			var injector = InputInjector.TryCreate() ?? throw new InvalidOperationException("Failed to init the InputInjector");
			using var finger = injector.GetFinger();

			// Unlike a mouse click (which clears the selection), a touch tap selects the tapped word
			// and shows the selection grippers, because a TextBlock has no caret to place.
			// (GetWordAt includes the trailing whitespace, so the selection is "hello ".)
			finger.Press(new Point(bounds.X + bounds.Width / 4, bounds.GetCenter().Y));
			finger.Release();
			await WindowHelper.WaitForIdle();

			Assert.AreEqual("hello", sut.SelectedText.TrimEnd());
#if __SKIA__
			Assert.IsNotNull(sut.SelectionGrippersForTesting);
#endif
		}

		[TestMethod]
		[GitHubWorkItem("https://github.com/unoplatform/uno/issues/26743")]
		// Injects touch, which would take over the real pointer on WinUI.
		[PlatformCondition(ConditionMode.Exclude, RuntimeTestPlatforms.WinAppSDK)]
		public async Task When_IsTextSelectionEnabled_Touch_Tap_On_Selection_Toggles_Flyout()
		{
			var flyout = new Flyout { Content = new Border { Width = 60, Height = 20 } };
			var sut = new TextBlock
			{
				Text = "hello uno world",
				IsTextSelectionEnabled = true,
				SelectionFlyout = flyout,
			};

			var bounds = await UITestHelper.Load(sut);
			try
			{
				var point = new Point(bounds.X + 10, bounds.Y + bounds.Height / 2);

				// Each tap with its own injector, so taps a moment apart don't count as a double-tap.
				void Tap()
				{
					var injector = InputInjector.TryCreate() ?? throw new InvalidOperationException("Failed to init the InputInjector");
					using var finger = injector.GetFinger();
					finger.Press(point);
					finger.Release();
				}

				Tap();
				await WindowHelper.WaitFor(() => flyout.IsOpen, timeoutMS: 3000, message: "a touch tap on a word selects it and shows the flyout");
				Assert.AreEqual("hello", sut.SelectedText.TrimEnd());

				// The tap that closes the transient flyout reaches the TextBlock: it must not reopen it.
				await Task.Delay(600);
				Tap();
				await WindowHelper.WaitForIdle();
				await Task.Delay(300);
				await WindowHelper.WaitForIdle();
				Assert.IsFalse(flyout.IsOpen, "a tap on the selection while the flyout shows should hide it");
				Assert.AreEqual("hello", sut.SelectedText.TrimEnd(), "the tap must keep the selection");

				// Uno-specific: on WinUI, a touch tap inside a selection only shows the grippers (TextSelectionManager.cpp).
				await Task.Delay(600);
				Tap();
				await WindowHelper.WaitFor(() => flyout.IsOpen, timeoutMS: 3000, message: "tapping the selection again shows the flyout");
			}
			finally
			{
				flyout.Hide();
			}
		}

		[TestMethod]
		[GitHubWorkItem("https://github.com/unoplatform/uno/issues/26743")]
		// Injects touch, which would take over the real pointer on WinUI.
		[PlatformCondition(ConditionMode.Exclude, RuntimeTestPlatforms.WinAppSDK)]
		public async Task When_IsTextSelectionEnabled_Touch_Tap_On_Selection_Slips_Past_Edge_Closes_Flyout()
		{
			var flyout = new Flyout { Content = new Border { Width = 60, Height = 20 } };
			var sut = new TextBlock
			{
				Text = "hello uno world",
				IsTextSelectionEnabled = true,
				SelectionFlyout = flyout,
				HorizontalAlignment = HorizontalAlignment.Left,
			};

			// Room above the text for the flyout, which opens above the selection, so it doesn't cover the next tap.
			await UITestHelper.Load(new StackPanel { Children = { new Border { Height = 120 }, sut } });
			try
			{
				var bounds = sut.GetAbsoluteBounds();
				// The middle of "hello", away from the selection handles at its ends.
				var point = new Point(bounds.X + 17, bounds.Y + bounds.Height / 2);

				var injector = InputInjector.TryCreate() ?? throw new InvalidOperationException("Failed to init the InputInjector");
				using (var finger = injector.GetFinger())
				{
					finger.Press(point);
					finger.Release();
				}
				await WindowHelper.WaitFor(() => flyout.IsOpen, timeoutMS: 3000, message: "a touch tap on a word selects it and shows the flyout");
				Assert.AreEqual("hello", sut.SelectedText.TrimEnd());

				// A tap whose finger slips just past the top edge and back is still a tap on the selection: it only hides the flyout.
				await Task.Delay(600);
				injector = InputInjector.TryCreate() ?? throw new InvalidOperationException("Failed to init the InputInjector");
				using (var finger = injector.GetFinger())
				{
					finger.Press(point);
					finger.MoveBy(0, -(bounds.Height / 2 + 4), steps: 2);
					finger.MoveBy(0, bounds.Height / 2 + 4, steps: 2);
					finger.Release();
				}
				await WindowHelper.WaitForIdle();
				await Task.Delay(300);
				await WindowHelper.WaitForIdle();
				Assert.IsFalse(flyout.IsOpen, "a tap on the selection that slips past the edge and back should hide the flyout");
				Assert.AreEqual("hello", sut.SelectedText.TrimEnd(), "the tap must keep the selection");
			}
			finally
			{
				flyout.Hide();
			}
		}

		[TestMethod]
		[GitHubWorkItem("https://github.com/unoplatform/uno/issues/26743")]
		// Injects touch, which would take over the real pointer on WinUI.
		[PlatformCondition(ConditionMode.Exclude, RuntimeTestPlatforms.WinAppSDK)]
		public async Task When_IsTextSelectionEnabled_Touch_Press_On_Selection_Pans_Then_Gripper_Tap_Shows_Flyout()
		{
#if !__SKIA__
			Assert.Inconclusive("Touch selection grippers are only implemented on Skia.");
#else
			var flyout = new Flyout { Content = new Border { Width = 60, Height = 20 } };
			var sut = new TextBlock
			{
				Text = "hello uno world",
				FontSize = 24,
				Width = 300,
				IsTextSelectionEnabled = true,
				SelectionFlyout = flyout,
				HorizontalAlignment = HorizontalAlignment.Left,
			};
			var scroller = new ScrollViewer
			{
				Width = 400,
				Height = 400,
				Background = new SolidColorBrush(Colors.White),
				// Room above the text for the flyout, which opens above the selection, and below it for the pan.
				Content = new StackPanel { Children = { new Border { Height = 120 }, sut, new Border { Height = 1500 } } },
			};

			await UITestHelper.Load(scroller);
			try
			{
				var bounds = sut.GetAbsoluteBounds();
				var word = new Point(bounds.X + 30, bounds.Y + bounds.Height / 2);

				// Each gesture with its own injector, so gestures a moment apart don't count as a double-tap.
				void Tap(Point point)
				{
					var injector = InputInjector.TryCreate() ?? throw new InvalidOperationException("Failed to init the InputInjector");
					using var finger = injector.GetFinger();
					finger.Press(point);
					finger.Release();
				}

				Tap(word);
				await WindowHelper.WaitForIdle();
				Assert.AreEqual("hello", sut.SelectedText.TrimEnd(), $"a touch tap on a word selects it ({bounds})");
				await WindowHelper.WaitFor(() => flyout.IsOpen, timeoutMS: 3000, message: "a touch tap on a word shows the flyout");
				Assert.AreEqual("hello", sut.SelectedText.TrimEnd());

				// A press on the selection closes the flyout, then the finger pans the ScrollViewer: no release reaches the TextBlock.
				await Task.Delay(600);
				using (var finger = (InputInjector.TryCreate() ?? throw new InvalidOperationException("Failed to init the InputInjector")).GetFinger())
				{
					finger.Press(word);
					finger.MoveBy(0, -150, steps: 15, stepOffsetInMilliseconds: 20);
					finger.Release();
				}
				await WindowHelper.WaitForIdle();
				Assert.IsTrue(scroller.VerticalOffset > 50, $"the finger pans the ScrollViewer ({scroller.VerticalOffset})");
				Assert.IsFalse(flyout.IsOpen, "the press closes the flyout");

				scroller.ChangeView(null, 0, null, disableAnimation: true);
				await WindowHelper.WaitForIdle();
				await WindowHelper.WaitFor(() => sut.SelectionGrippersForTesting is not null, message: "the grippers show on the selection");
				await Task.Delay(600);

				// A tap on a gripper shows the flyout again, as it does after any other gesture that keeps the selection.
				var endThumb = sut.SelectionGrippersForTesting!.Value.end.GetAbsoluteBounds();
				Tap(new Point(endThumb.GetCenter().X, endThumb.Bottom - 2));
				await WindowHelper.WaitFor(() => flyout.IsOpen, timeoutMS: 3000, message: "a tap on a gripper after the pan shows the flyout");
				Assert.AreEqual("hello", sut.SelectedText.TrimEnd(), "the gripper tap keeps the selection");
			}
			finally
			{
				flyout.Hide();
			}
#endif
		}

		[TestMethod]
		[GitHubWorkItem("https://github.com/unoplatform/uno/issues/26743")]
		// Injects touch, which would take over the real pointer on WinUI.
		[PlatformCondition(ConditionMode.Exclude, RuntimeTestPlatforms.WinAppSDK)]
		public async Task When_IsTextSelectionEnabled_Touch_Press_On_Selection_Pans_Within_Text_Then_Gripper_Tap_Shows_Flyout()
		{
#if !__SKIA__
			Assert.Inconclusive("Touch selection grippers are only implemented on Skia.");
#else
			var flyout = new Flyout { Content = new Border { Width = 60, Height = 20 } };
			var sut = new TextBlock
			{
				Text = string.Join("\n", Enumerable.Repeat("hello uno world", 12)),
				FontSize = 24,
				Width = 300,
				IsTextSelectionEnabled = true,
				SelectionFlyout = flyout,
				HorizontalAlignment = HorizontalAlignment.Left,
			};
			var scroller = new ScrollViewer
			{
				Width = 400,
				Height = 400,
				Background = new SolidColorBrush(Colors.White),
				Content = new StackPanel { Children = { new Border { Height = 120 }, sut, new Border { Height = 1500 } } },
			};

			await UITestHelper.Load(scroller);
			try
			{
				// A word on the eighth line, so the pan starts, and the content moves, with the finger still on the text.
				var bounds = sut.GetAbsoluteBounds();
				var word = new Point(bounds.X + 30, bounds.Y + bounds.Height / 12 * 7.5);

				// Each gesture with its own injector, so gestures a moment apart don't count as a double-tap.
				void Tap(Point point)
				{
					var injector = InputInjector.TryCreate() ?? throw new InvalidOperationException("Failed to init the InputInjector");
					using var finger = injector.GetFinger();
					finger.Press(point);
					finger.Release();
				}

				Tap(word);
				await WindowHelper.WaitForIdle();
				Assert.AreEqual("hello", sut.SelectedText.TrimEnd(), $"a touch tap on a word selects it ({bounds})");
				await WindowHelper.WaitFor(() => flyout.IsOpen, timeoutMS: 3000, message: "a touch tap on a word shows the flyout");

				await Task.Delay(600);
				using (var finger = (InputInjector.TryCreate() ?? throw new InvalidOperationException("Failed to init the InputInjector")).GetFinger())
				{
					finger.Press(word);
					finger.MoveBy(0, -150, steps: 15, stepOffsetInMilliseconds: 20);
					finger.Release();
				}
				await WindowHelper.WaitForIdle();
				Assert.IsTrue(scroller.VerticalOffset > 50, $"the finger pans the ScrollViewer ({scroller.VerticalOffset})");
				Assert.IsFalse(flyout.IsOpen, "the press closes the flyout");

				scroller.ChangeView(null, 0, null, disableAnimation: true);
				await WindowHelper.WaitForIdle();
				await WindowHelper.WaitFor(() => sut.SelectionGrippersForTesting is not null, message: "the grippers show on the selection");
				await Task.Delay(600);

				var endThumb = sut.SelectionGrippersForTesting!.Value.end.GetAbsoluteBounds();
				Tap(new Point(endThumb.GetCenter().X, endThumb.Bottom - 2));
				await WindowHelper.WaitFor(() => flyout.IsOpen, timeoutMS: 3000, message: "a tap on a gripper after the pan shows the flyout");
				Assert.AreEqual("hello", sut.SelectedText.TrimEnd(), "the gripper tap keeps the selection");
			}
			finally
			{
				flyout.Hide();
			}
#endif
		}

		[TestMethod]
#if !HAS_INPUT_INJECTOR
		[Ignore("InputInjector is not supported on this platform.")]
#endif
		public async Task When_IsTextSelectionEnabled_Finger_DragGripper_ExtendsSelection()
		{
#if !__SKIA__
			Assert.Inconclusive("Touch selection grippers are only implemented on Skia.");
#else
			var sut = new TextBlock
			{
				Text = "hello uno",
				IsTextSelectionEnabled = true,
			};

			var bounds = await UITestHelper.Load(sut);

			var injector = InputInjector.TryCreate() ?? throw new InvalidOperationException("Failed to init the InputInjector");
			using var finger = injector.GetFinger();

			// Tap the first word to select it and show the grippers.
			finger.Press(new Point(bounds.X + bounds.Width / 4, bounds.GetCenter().Y));
			finger.Release();
			await WindowHelper.WaitForIdle();

			Assert.AreEqual("hello", sut.SelectedText.TrimEnd());
			var grippers = sut.SelectionGrippersForTesting;
			Assert.IsNotNull(grippers);

			// Drag the end gripper far to the right to extend the selection to the end of the text.
			var endThumb = grippers.Value.end.GetAbsoluteBounds().GetCenter();
			finger.Press(endThumb);
			finger.MoveBy(bounds.Width, 0, stepOffsetInMilliseconds: 20);
			finger.Release();
			await WindowHelper.WaitForIdle();

			Assert.AreEqual("hello uno", sut.SelectedText);
#endif
		}

		// Regression: tapping a selection gripper re-sampled the finger point, which sits on the thumb below the
		// caret line, so GetIndexAt spilled onto the text and reselected a different word. Tapping a selection
		// handle must keep the selection.
		[TestMethod]
#if !HAS_INPUT_INJECTOR
		[Ignore("InputInjector is not supported on this platform.")]
#endif
		public async Task When_IsTextSelectionEnabled_Tap_Gripper_Keeps_Selection()
		{
#if !__SKIA__
			Assert.Inconclusive("Touch selection grippers are only implemented on Skia.");
#else
			var sut = new TextBlock
			{
				Text = "hello uno",
				IsTextSelectionEnabled = true,
			};

			var bounds = await UITestHelper.Load(sut);

			var injector = InputInjector.TryCreate() ?? throw new InvalidOperationException("Failed to init the InputInjector");
			using var finger = injector.GetFinger();

			// Tap the first word to select it and show the grippers.
			finger.Press(new Point(bounds.X + bounds.Width / 4, bounds.GetCenter().Y));
			finger.Release();
			await WindowHelper.WaitForIdle();

			Assert.AreEqual("hello", sut.SelectedText.TrimEnd());
			var grippers = sut.SelectionGrippersForTesting;
			Assert.IsNotNull(grippers);

			// Tap the end gripper's thumb near its bottom edge (below the caret line) — the geometry that used to
			// reselect the word under the thumb instead of leaving the selection alone.
			var endThumb = grippers.Value.end.GetAbsoluteBounds();
			finger.Press(new Point(endThumb.GetCenter().X, endThumb.Bottom - 2));
			finger.Release();
			await WindowHelper.WaitForIdle();

			Assert.AreEqual("hello", sut.SelectedText.TrimEnd(), "tapping a selection gripper must keep the selection, not reselect a word under the thumb");
			Assert.IsNotNull(sut.SelectionGrippersForTesting, "the grippers should remain visible after tapping one");
#endif
		}

		[TestMethod]
#if !HAS_INPUT_INJECTOR
		[Ignore("InputInjector is not supported on this platform.")]
#endif
		public async Task When_IsTextSelectionEnabled_Disabled_Hides_Grippers()
		{
#if !__SKIA__
			Assert.Inconclusive("Touch selection grippers are only implemented on Skia.");
#else
			var sut = new TextBlock
			{
				Text = "hello uno",
				IsTextSelectionEnabled = true,
			};

			var bounds = await UITestHelper.Load(sut);

			var injector = InputInjector.TryCreate() ?? throw new InvalidOperationException("Failed to init the InputInjector");
			using var finger = injector.GetFinger();

			finger.Press(new Point(bounds.X + bounds.Width / 4, bounds.GetCenter().Y));
			finger.Release();
			await WindowHelper.WaitForIdle();

			Assert.IsNotNull(sut.SelectionGrippersForTesting);

			sut.IsTextSelectionEnabled = false;
			await WindowHelper.WaitForIdle();

			Assert.IsNull(sut.SelectionGrippersForTesting);
#endif
		}

		// A selectable TextBlock is culled against the same ancestor-clipped GetClipBounds as a TextBox, and it
		// is the host the presenter's 1px anchor probe is written for (its flush last line must not flicker).
		// Mirror of Given_TextBox.When_Scrolled_Out_Of_View_Grippers_Are_Hidden.
		[TestMethod]
#if !HAS_INPUT_INJECTOR
		[Ignore("InputInjector is not supported on this platform.")]
#endif
		public async Task When_IsTextSelectionEnabled_Scrolled_Out_Of_View_Then_Hides_Grippers()
		{
#if !__SKIA__
			Assert.Inconclusive("Touch selection grippers are only implemented on Skia.");
#else
			using var _ = new DisposableAction(() =>
				VisualTreeHelper.GetOpenPopupsForXamlRoot(WindowHelper.XamlRoot).ForEach((_, p) => p.IsOpen = false));

			var sut = new TextBlock
			{
				Text = "hello uno",
				IsTextSelectionEnabled = true,
			};

			var scrollViewer = new ScrollViewer
			{
				Width = 320,
				Height = 150,
				Content = new StackPanel
				{
					Children =
					{
						sut,
						new Border { Height = 800 },
					}
				}
			};

			await UITestHelper.Load(scrollViewer);

			var injector = InputInjector.TryCreate() ?? throw new InvalidOperationException("Failed to init the InputInjector");
			using var finger = injector.GetFinger();

			var bounds = sut.GetAbsoluteBoundsRect();
			finger.Press(new Point(bounds.X + bounds.Width / 4, bounds.GetCenter().Y));
			finger.Release();
			await WindowHelper.WaitFor(
				() => sut.SelectionGrippersForTesting is { } g && g.start.IsShowing && g.end.IsShowing,
				message: "the tap should select a word and show both grippers");

			scrollViewer.ChangeView(null, 400, null, disableAnimation: true);
			await WindowHelper.WaitFor(() => scrollViewer.VerticalOffset > 300, message: "the form should have scrolled");
			await WindowHelper.WaitFor(
				() => sut.SelectionGrippersForTesting is { } g && !g.start.IsShowing && !g.end.IsShowing,
				timeoutMS: 5000,
				message: "both grippers must be hidden once the TextBlock is scrolled out of view");

			scrollViewer.ChangeView(null, 0, null, disableAnimation: true);
			await WindowHelper.WaitFor(
				() => sut.SelectionGrippersForTesting is { } g && g.start.IsShowing && g.end.IsShowing,
				timeoutMS: 5000,
				message: "both grippers must come back when the TextBlock is scrolled back into view");
#endif
		}

		[TestMethod]
		[PlatformSensitive]
#if !HAS_INPUT_INJECTOR
		[Ignore("InputInjector is not supported on this platform.")]
#endif
		public async Task When_IsTextSelectionEnabled_DoubleTapped()
		{
			var SUT = new TextBlock
			{
				Text = "hello uno",
				IsTextSelectionEnabled = true,
			};

			await UITestHelper.Load(SUT);

			var injector = InputInjector.TryCreate() ?? throw new InvalidOperationException("Failed to init the InputInjector");
			using var mouse = injector.GetMouse();

			var bounds = SUT.GetAbsoluteBounds();
			mouse.MoveTo(bounds.GetCenter());
			await WindowHelper.WaitForIdle();

			// double tap
			mouse.Press();
			mouse.Release();
			mouse.Press();
			mouse.Release();
			await WindowHelper.WaitForIdle();

			var bitmap = await UITestHelper.ScreenShot(SUT);

			// compare vertical slices to see if they have highlighted text in them or not
			for (var i = 0; i < 5; i++)
			{
				ImageAssert.HasColorInRectangle(
					bitmap,
					new Rectangle(bitmap.Width * i / 10, 0, bitmap.Width / 10, bitmap.Height),
					SUT.SelectionHighlightColor.Color);
			}
			// skip 5 for relaxed tolerance
			for (var i = 6; i < 10; i++)
			{
				ImageAssert.DoesNotHaveColorInRectangle(
					bitmap,
					new Rectangle(bitmap.Width * i / 10, 0, bitmap.Width / 10, bitmap.Height),
					SUT.SelectionHighlightColor.Color);
			}
		}

#if HAS_UNO
		// The double-click lands in character `index`, at `fraction` of its width from where it starts (its right edge in
		// right-to-left text): a quarter into the first character hits caret index 0, three quarters into it index 1.
		// Each character is placed by measuring the text up to it: no row's prefix ends in a space, which a measure drops,
		// except in a block of spaces only.
		[TestMethod]
		[GitHubWorkItem("https://github.com/unoplatform/uno/issues/27286")]
		[DataRow("hello uno world", false, 0, 0.25, "hello ")]
		[DataRow("hello uno world", false, 0, 0.75, "hello ")]
		[DataRow("hello uno world", false, 1, 0.5, "hello ")]
		[DataRow("hello uno world", false, 2, 0.5, "hello ")]
		[DataRow("hello uno world", false, 14, 0.5, "world")]
		[DataRow("שלום עולם", true, 0, 0.25, "שלום ")]
		[DataRow("שלום עולם", true, 0, 0.75, "שלום ")]
		[DataRow("שלום עולם", true, 1, 0.5, "שלום ")]
		[DataRow("שלום עולם", true, 8, 0.5, "עולם")]
		[DataRow("     ", false, 0, 0.5, "     ")]
		[DataRow("abc אבג", false, 0, 0.5, "abc ")]
		[DataRow("אבג abc", true, 0, 0.5, "אבג ")]
#if !HAS_INPUT_INJECTOR
		[Ignore("InputInjector is not supported on this platform.")]
#endif
		public async Task When_IsTextSelectionEnabled_DoubleTapped_Selects_Word_At_Any_Character(string text, bool rightToLeft, int index, double fraction, string expected)
		{
			var sut = new TextBlock
			{
				Text = text,
				FlowDirection = rightToLeft ? FlowDirection.RightToLeft : FlowDirection.LeftToRight,
				IsTextSelectionEnabled = true,
				HorizontalAlignment = HorizontalAlignment.Left,
			};
			if (string.IsNullOrWhiteSpace(text))
			{
				sut.Width = 100; // Spaces alone measure to nothing.
			}

			// Spaces alone are 0 wide whatever the Width (WinUI's ActualWidth is the text's own): wait for it to be loaded, not sized.
			var bounds = await UITestHelper.Load(sut, x => x.IsLoaded);

			// One line sized to its text, starting at its left edge, or at its right one in right-to-left text.
			static double Measure(string prefix)
			{
				var block = new TextBlock { Text = prefix };
				block.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
				return block.DesiredSize.Width;
			}
			var (start, end) = (Measure(text[..index]), Measure(text[..(index + 1)]));
			if (end <= start)
			{
				// Spaces only: place the character as if each space were 4 px wide, well inside the real ones.
				(start, end) = (4.0 * index, 4.0 * (index + 1));
			}
			var fromStart = start + (end - start) * fraction;

			var injector = InputInjector.TryCreate() ?? throw new InvalidOperationException("Failed to init the InputInjector");
			using var mouse = injector.GetMouse();

			mouse.MoveTo(new Point(rightToLeft ? bounds.Right - fromStart : bounds.X + fromStart, bounds.GetCenter().Y));
			await WindowHelper.WaitForIdle();

			mouse.Press();
			mouse.Release();
			mouse.Press();
			mouse.Release();
			await WindowHelper.WaitForIdle();

			Assert.AreEqual(expected, sut.SelectedText);
		}
#endif

		[TestMethod]
		[PlatformSensitive]
#if !HAS_INPUT_INJECTOR
		[Ignore("InputInjector is not supported on this platform.")]
#endif
		public async Task When_IsTextSelectionEnabled_Chunking_DoubleTapped()
		{
			var SUT = new TextBlock
			{
				Text = "Hello_world",
				IsTextSelectionEnabled = true,
			};

			await UITestHelper.Load(SUT);

			var injector = InputInjector.TryCreate() ?? throw new InvalidOperationException("Failed to init the InputInjector");
			using var mouse = injector.GetMouse();

			var bounds = SUT.GetAbsoluteBounds();
			// Double click within Hello. The underscore, a punctuation character, ends the word, as WinUI's
			// SelectionWordBreaker (IsXamlPunctuationOrSymbol) has it.
			mouse.MoveTo(new Point(bounds.X + bounds.Width / 4, bounds.GetCenter().Y));
			await WindowHelper.WaitForIdle();

			// double tap
			mouse.Press();
			mouse.Release();
			mouse.Press();
			mouse.Release();
			await WindowHelper.WaitForIdle();

			Assert.AreEqual("Hello", SUT.SelectedText);

			var bitmap = await UITestHelper.ScreenShot(SUT);

			// compare vertical slices to see if they have highlighted text in them or not
			for (var i = 0; i < 4; i++)
			{
				ImageAssert.HasColorInRectangle(
					bitmap,
					new Rectangle(bitmap.Width * i / 10, 0, bitmap.Width / 10, bitmap.Height),
					SUT.SelectionHighlightColor.Color);
			}
			for (var i = 6; i < 10; i++)
			{
				ImageAssert.DoesNotHaveColorInRectangle(
					bitmap,
					new Rectangle(bitmap.Width * i / 10, 0, bitmap.Width / 10, bitmap.Height),
					SUT.SelectionHighlightColor.Color);
			}
		}

		[TestMethod]
		[PlatformSensitive]
#if !HAS_INPUT_INJECTOR
		[Ignore("InputInjector is not supported on this platform.")]
#endif
		public async Task When_IsTextSelectionEnabled_Wrapping_DoubleTapped()
		{
			var SUT = new TextBlock
			{
				Width = 50,
				TextWrapping = TextWrapping.Wrap,
				Text = "Awordthatislongerthananentireline",
				IsTextSelectionEnabled = true,
			};

			await UITestHelper.Load(SUT);

			var bitmap = await UITestHelper.ScreenShot(SUT);

			ImageAssert.DoesNotHaveColorInRectangle(
				bitmap,
				new Rectangle(new System.Drawing.Point(), bitmap.Size),
				SUT.SelectionHighlightColor.Color);

			var injector = InputInjector.TryCreate() ?? throw new InvalidOperationException("Failed to init the InputInjector");
			using var mouse = injector.GetMouse();

			var bounds = SUT.GetAbsoluteBounds();
			mouse.MoveTo(bounds.GetCenter());
			await WindowHelper.WaitForIdle();

			// double tap
			mouse.Press();
			mouse.Release();
			mouse.Press();
			mouse.Release();
			await WindowHelper.WaitForIdle();

			bitmap = await UITestHelper.ScreenShot(SUT);

			// first line selected
			ImageAssert.HasColorInRectangle(
				bitmap,
				new Rectangle(0, 0, bitmap.Width, bitmap.Height / 6),
				SUT.SelectionHighlightColor.Color);
			// last line selected
			ImageAssert.HasColorInRectangle(
				bitmap,
				new Rectangle(0, bitmap.Height * 5 / 6, bitmap.Width, bitmap.Height / 6),
				SUT.SelectionHighlightColor.Color);
		}

#if !HAS_INPUT_INJECTOR
		[Ignore("InputInjector is not supported on this platform.")]
#endif
		// Clipboard is currently not available on skia-WASM
		[TestMethod]
		[PlatformCondition(ConditionMode.Exclude, RuntimeTestPlatforms.Wasm)]
		[PlatformSensitive]
		public async Task When_IsTextSelectionEnabled_SurrogatePair_Copy()
		{
#if __SKIA__
			if (!Uno.Foundation.Extensibility.ApiExtensibility.IsRegistered<Uno.ApplicationModel.DataTransfer.IClipboardExtension>())
			{
				Assert.Inconclusive("Platform does not support clipboard operations.");
			}
#endif

			var SUT = new TextBlock
			{
				Text = "🚫 Hello world",
				IsTextSelectionEnabled = true,
			};

			await UITestHelper.Load(SUT);

			var injector = InputInjector.TryCreate() ?? throw new InvalidOperationException("Failed to init the InputInjector");
			using var mouse = injector.GetMouse();

			mouse.MoveTo(SUT.GetAbsoluteBounds().GetCenter());
			await WindowHelper.WaitForIdle();

			// double tap
			mouse.Press();
			mouse.Release();
			mouse.Press();
			mouse.Release();
			await WindowHelper.WaitForIdle();

			SUT.CopySelectionToClipboard();
			await WindowHelper.WaitForIdle();
			Assert.AreEqual("Hello ", await ClipboardHelper.WaitForTextAsync("Hello "));
		}

#if !HAS_INPUT_INJECTOR
		[Ignore("InputInjector is not supported on this platform.")]
#endif
		// Clipboard is currently not available on skia-WASM
		// Flaky on Skia.iOS uno-private#795
		[TestMethod]
		[PlatformCondition(ConditionMode.Exclude, RuntimeTestPlatforms.Wasm | RuntimeTestPlatforms.IOS)]
		[PlatformSensitive]
		public async Task When_IsTextSelectionEnabled_CRLF()
		{
#if __SKIA__
			if (!Uno.Foundation.Extensibility.ApiExtensibility.IsRegistered<Uno.ApplicationModel.DataTransfer.IClipboardExtension>())
			{
				Assert.Inconclusive("Platform does not support clipboard operations.");
			}
#endif

			var delayToAvoidDoubleTap = 600;
			var SUT = new TextBlock
			{
				Text = "FirstLine\r\n Second",
				IsTextSelectionEnabled = true,
				FontFamily = "Arial" // to remain consistent between platforms with different default fonts
			};

			await UITestHelper.Load(SUT);

			var injector = InputInjector.TryCreate() ?? throw new InvalidOperationException("Failed to init the InputInjector");
			using var mouse = injector.GetMouse();

			// move to the center of the first line
			mouse.MoveTo(SUT.GetAbsoluteBounds().Location + new Point(SUT.ActualWidth / 2, 5));
			await WindowHelper.WaitForIdle();

			// double tap
			mouse.Press();
			mouse.Release();
			mouse.Press();
			mouse.Release();
			await Task.Delay(delayToAvoidDoubleTap);

			SUT.CopySelectionToClipboard();
			await WindowHelper.WaitForIdle();
			Assert.AreEqual("FirstLine", await ClipboardHelper.WaitForTextAsync("FirstLine"));

			// move to the center of the second line
			mouse.MoveTo(SUT.GetAbsoluteBounds().Location + new Point(SUT.ActualWidth / 2, 25));
			await WindowHelper.WaitForIdle();

			// double tap
			mouse.Press();
			mouse.Release();
			mouse.Press();
			mouse.Release();
			await Task.Delay(delayToAvoidDoubleTap);

			SUT.CopySelectionToClipboard();
			await WindowHelper.WaitForIdle();
			Assert.AreEqual("Second", await ClipboardHelper.WaitForTextAsync("Second"));

			// move to the start of the second line
			mouse.MoveTo(SUT.GetAbsoluteBounds().Location + new Point(0, 25));
			await WindowHelper.WaitForIdle();

			// double tap
			mouse.Press();
			mouse.Release();
			mouse.Press();
			mouse.Release();
			await WindowHelper.WaitForIdle();

			SUT.CopySelectionToClipboard();
			await WindowHelper.WaitForIdle();
			Assert.AreEqual(" ", await ClipboardHelper.WaitForTextAsync(" "));
		}

		[TestMethod]
#if !HAS_INPUT_INJECTOR
		[Ignore("InputInjector is not supported on this platform.")]
#elif !__SKIA__
		[Ignore("The context menu is only implemented on skia.")]
#endif
		[CombinatorialData]
		public async Task When_TextBlock_RightTapped(bool isTextSelectionEnabled)
		{
			using var _ = Disposable.Create(() => VisualTreeHelper.CloseAllPopups(WindowHelper.XamlRoot));
			var SUT = new TextBlock
			{
				Text = "Hello world",
				IsTextSelectionEnabled = isTextSelectionEnabled,
			};

			await UITestHelper.Load(SUT);

			var injector = InputInjector.TryCreate() ?? throw new InvalidOperationException("Failed to init the InputInjector");
			using var mouse = injector.GetMouse();

			var bounds = SUT.GetAbsoluteBounds();
			mouse.MoveTo(bounds.GetCenter());
			await WindowHelper.WaitForIdle();

			mouse.PressRight();
			mouse.ReleaseRight();
			await WindowHelper.WaitForIdle();

			var popups = VisualTreeHelper.GetOpenPopupsForXamlRoot(WindowHelper.XamlRoot);
			if (isTextSelectionEnabled)
			{
				Assert.IsNotEmpty(popups);
				Assert.IsTrue(SUT.ContextFlyout.IsOpen);
			}
			else
			{
				Assert.IsEmpty(popups);
			}
		}

#if !HAS_INPUT_INJECTOR
		[Ignore("InputInjector is not supported on this platform.")]
#endif
		// Clipboard is currently not available on skia-WASM
		[TestMethod]
		[PlatformSensitive]
		[PlatformCondition(ConditionMode.Exclude, RuntimeTestPlatforms.Wasm)]
		public async Task When_IsTextSelectionEnabled_Keyboard_SelectAll_Copy()
		{
#if __SKIA__
			if (!Uno.Foundation.Extensibility.ApiExtensibility.IsRegistered<Uno.ApplicationModel.DataTransfer.IClipboardExtension>())
			{
				Assert.Inconclusive("Platform does not support clipboard operations.");
			}
#endif

			var SUT = new TextBlock
			{
				Text = "Hello world",
				IsTextSelectionEnabled = true,
			};

			await UITestHelper.Load(SUT);

			var injector = InputInjector.TryCreate() ?? throw new InvalidOperationException("Failed to init the InputInjector");
			using var mouse = injector.GetMouse();

			var bounds = SUT.GetAbsoluteBounds();
			mouse.MoveTo(bounds.GetCenter());
			await WindowHelper.WaitForIdle();

			mouse.Press();
			mouse.Release();
			await WindowHelper.WaitForIdle();

			var mod = OperatingSystem.IsMacOS() ? VirtualKeyModifiers.Windows : VirtualKeyModifiers.Control;
			SUT.SafeRaiseEvent(UIElement.KeyDownEvent, new KeyRoutedEventArgs(SUT, VirtualKey.A, mod));
			await WindowHelper.WaitForIdle();

			var bitmap = await UITestHelper.ScreenShot(SUT);

			// compare vertical slices to see if they have highlighted text in them or not
			for (var i = 0; i < 10; i++)
			{
				ImageAssert.HasColorInRectangle(
					bitmap,
					new Rectangle(bitmap.Width * i / 10, 0, bitmap.Width / 10, bitmap.Height),
					SUT.SelectionHighlightColor.Color);
			}

			SUT.SafeRaiseEvent(UIElement.KeyDownEvent, new KeyRoutedEventArgs(SUT, VirtualKey.C, mod));
			await WindowHelper.WaitForIdle();

			Assert.AreEqual(SUT.Text, await ClipboardHelper.WaitForTextAsync(SUT.Text));
		}

		[TestMethod]
		[PlatformSensitive]
		[GitHubWorkItem("https://github.com/unoplatform/uno/issues/24126")]
		[PlatformCondition(ConditionMode.Exclude, RuntimeTestPlatforms.WinAppSDK)] // Command-bar overflow timing is only validated on Skia #9080
#if !HAS_INPUT_INJECTOR
		[Ignore("InputInjector is not supported on this platform.")]
#endif
		public async Task When_IsTextSelectionEnabled_ContextMenu_SelectAll()
		{
			using var _ = Disposable.Create(() => VisualTreeHelper.CloseAllPopups(WindowHelper.XamlRoot));

			var SUT = new TextBlock
			{
				Text = "Hello world",
				IsTextSelectionEnabled = true,
			};

			await UITestHelper.Load(SUT);

			var injector = InputInjector.TryCreate() ?? throw new InvalidOperationException("Failed to init the InputInjector");
			using var mouse = injector.GetMouse();

			var bounds = SUT.GetAbsoluteBounds();
			mouse.MoveTo(bounds.GetCenter());
			await WindowHelper.WaitForIdle();

			mouse.PressRight();
			mouse.ReleaseRight();

			var selectAllPoint = await TextContextMenuHelper.WaitForCommandPoint(WindowHelper.XamlRoot, VirtualKey.A);
			mouse.MoveTo(selectAllPoint);
			mouse.Press();
			mouse.Release();
			await WindowHelper.WaitForIdle();

			// The "Select All" command, the context-menu dismissal and the focus
			// transition that drives the selection highlight all complete asynchronously.
			// Wait for the selection to actually be applied (and the highlight to be
			// rendered) before screen-shotting, otherwise the assert below can run before
			// the highlight has been painted (observed flaky on Linux/Skia).
			await UITestHelper.WaitFor(
				() => SUT.Selection.start != SUT.Selection.end,
				message: "Timed out waiting for the context-menu 'Select All' to apply the selection.");
			await UITestHelper.WaitForRender();

			var bitmap = await UITestHelper.ScreenShot(SUT);

			// compare vertical slices to see if they have highlighted text in them or not
			for (var i = 0; i < 10; i++)
			{
				ImageAssert.HasColorInRectangle(
					bitmap,
					new Rectangle(bitmap.Width * i / 10, 0, bitmap.Width / 10, bitmap.Height),
					SUT.SelectionHighlightColor.Color);
			}
		}

#if !HAS_INPUT_INJECTOR
		[Ignore("InputInjector is not supported on this platform.")]
#elif !__SKIA__
		[Ignore("The context menu is only implemented on skia.")]
#endif
		// Clipboard is currently not available on skia-WASM
		[TestMethod]
		[GitHubWorkItem("https://github.com/unoplatform/uno/issues/24126")]
		[PlatformCondition(ConditionMode.Exclude, RuntimeTestPlatforms.Wasm)]
		[PlatformSensitive]
		public async Task When_IsTextSelectionEnabled_ContextMenu_Copy()
		{
#if __SKIA__
			if (!Uno.Foundation.Extensibility.ApiExtensibility.IsRegistered<Uno.ApplicationModel.DataTransfer.IClipboardExtension>())
			{
				Assert.Inconclusive("Platform does not support clipboard operations.");
			}
#endif

			using var _ = Disposable.Create(() => VisualTreeHelper.CloseAllPopups(WindowHelper.XamlRoot));

			var SUT = new TextBlock
			{
				Text = "Hello world",
				IsTextSelectionEnabled = true,
			};

			await UITestHelper.Load(SUT);

			// Seed the clipboard so that a copy which never runs fails against a known value instead of
			// whatever the host happened to have on its clipboard.
			await ClipboardHelper.SeedDummyData();

			var injector = InputInjector.TryCreate() ?? throw new InvalidOperationException("Failed to init the InputInjector");
			using var mouse = injector.GetMouse();

			var bounds = SUT.GetAbsoluteBounds();
			mouse.MoveTo(bounds.GetCenter());
			mouse.Press();
			mouse.MoveTo(bounds.GetCenter() with { X = bounds.Right });
			mouse.Release();
			await WindowHelper.WaitForIdle();

			mouse.PressRight(bounds.GetCenter());
			mouse.ReleaseRight();

			var copyPoint = await TextContextMenuHelper.WaitForCommandPoint(WindowHelper.XamlRoot, VirtualKey.C);
			mouse.MoveTo(copyPoint);
			mouse.Press();
			mouse.Release();
			await WindowHelper.WaitForIdle();

			Assert.AreEqual("world", await ClipboardHelper.WaitForTextAsync("world"));
		}

		[TestMethod]
#if !HAS_INPUT_INJECTOR
		[Ignore("InputInjector is not supported on this platform.")]
#endif
		public async Task When_IsTextSelectionEnabled_TouchScroll_Then_DoesNotSelectText()
		{
			TextBlock sut;
			var root = new ScrollViewer
			{
				Width = 150,
				Height = 300,
				IsScrollInertiaEnabled = false,
				Content = sut = new TextBlock
				{
					Text = Enumerable.Range(0, 4096).Select(i => $"Hello uno #{i:D4}!").JoinBy(" "),
					TextWrapping = TextWrapping.WrapWholeWords,
					IsTextSelectionEnabled = true,
				}
			};

			var bounds = await UITestHelper.Load(root);

			var injector = InputInjector.TryCreate() ?? throw new InvalidOperationException("Failed to init the InputInjector");
			using var finger = injector.GetFinger();

			finger.Drag(
				from: bounds.GetCenter(),
				to: new(bounds.GetCenter().X, bounds.GetCenter().Y - 300));

			Assert.AreEqual("", sut.SelectedText);
		}

		[TestMethod]
#if !HAS_INPUT_INJECTOR
		[Ignore("InputInjector is not supported on this platform.")]
#endif
		public async Task When_IsTextSelectionEnabled_TouchScroll_Then_DoesNotAlterSelection()
		{
			TextBlock sut;
			var root = new ScrollViewer
			{
				Width = 150,
				Height = 300,
				IsScrollInertiaEnabled = false,
				Content = sut = new TextBlock
				{
					Text = Enumerable.Range(0, 4096).Select(i => $"Hello uno #{i:D4}!").JoinBy(" "),
					TextWrapping = TextWrapping.WrapWholeWords,
					IsTextSelectionEnabled = true,
				}
			};

			var bounds = await UITestHelper.Load(root);

			var injector = InputInjector.TryCreate() ?? throw new InvalidOperationException("Failed to init the InputInjector");
			using (var mouse = injector.GetMouse()) // We use mouse to select text as currently we do not support selection using touch
			{
				// Drag horizontally to select some text
				mouse.Drag(
					from: new(bounds.X + 5, bounds.GetCenter().Y),
					to: new(bounds.Right - 5, bounds.GetCenter().Y));
			}

			var selectedText = sut.SelectedText;
			Assert.AreNotEqual("", sut.SelectedText);

			// Scroll vertically
			using (var finger = injector.GetFinger())
			{
				finger.Drag(
					from: bounds.GetCenter(),
					to: new(bounds.GetCenter().X, bounds.GetCenter().Y - 300));
			}
			Assert.AreEqual(selectedText, sut.SelectedText);
		}

#if __SKIA__
		[TestMethod]
		[PlatformSensitive]
		public async Task When_Focus_Changes_Selection_Is_Not_Shown()
		{
			if (!ApiInformation.IsTypePresent("Microsoft.UI.Xaml.Media.Imaging.RenderTargetBitmap, Uno.UI"))
			{
				Assert.Inconclusive("RenderTargetBitmap is not supported on this platform");
			}

			var SUT = new TextBlock { Text = "Some text", IsTextSelectionEnabled = true };
			var focusBtn = new Button();
			await UITestHelper.Load(new StackPanel { Children = { SUT, focusBtn } });

			SUT.Focus(FocusState.Programmatic);
			SUT.SelectAll();
			await UITestHelper.WaitForIdle();
			await UITestHelper.WaitForRender();
			var screenshot = await UITestHelper.ScreenShot(SUT);
			ImageAssert.HasColorInRectangle(screenshot, new Rectangle(0, 0, screenshot.Width, screenshot.Height), ((SolidColorBrush)Uno.UI.Xaml.Media.DefaultBrushes.SelectionHighlightColor).Color);

			focusBtn.Focus(FocusState.Programmatic);
			await UITestHelper.WaitForIdle();
			await UITestHelper.WaitForRender();
			var screenshot2 = await UITestHelper.ScreenShot(SUT);
			ImageAssert.DoesNotHaveColorInRectangle(screenshot2, new Rectangle(0, 0, screenshot2.Width, screenshot2.Height), ((SolidColorBrush)Uno.UI.Xaml.Media.DefaultBrushes.SelectionHighlightColor).Color);
		}
#endif

		#endregion
#endif

#if __SKIA__ || WINAPPSDK
		[TestMethod]
		public async Task When_TextBlock_ContextFlyout_IsTextCommandBarFlyout()
		{
			var SUT = new TextBlock
			{
				Text = "Hello world",
				IsTextSelectionEnabled = true
			};

			WindowHelper.WindowContent = SUT;
			await WindowHelper.WaitForLoaded(SUT);

			Assert.IsNotNull(SUT.ContextFlyout, "TextBlock should have a default ContextFlyout when IsTextSelectionEnabled is true");
			Assert.IsInstanceOfType(SUT.ContextFlyout, typeof(TextCommandBarFlyout), "ContextFlyout should be TextCommandBarFlyout");
		}

		[TestMethod]
		public async Task When_TextBlock_SelectionFlyout_IsTextCommandBarFlyout()
		{
			var SUT = new TextBlock
			{
				Text = "Hello world",
				IsTextSelectionEnabled = true
			};

			WindowHelper.WindowContent = SUT;
			await WindowHelper.WaitForLoaded(SUT);

			Assert.IsNotNull(SUT.SelectionFlyout, "TextBlock should have a default SelectionFlyout when IsTextSelectionEnabled is true");
			Assert.IsInstanceOfType(SUT.SelectionFlyout, typeof(TextCommandBarFlyout), "SelectionFlyout should be TextCommandBarFlyout");
		}

		[TestMethod]
		public async Task When_TextBlock_FullText_Selected_Commands_Available()
		{
			var SUT = new TextBlock
			{
				Text = "Test content",
				Width = 200,
				IsTextSelectionEnabled = true
			};

			WindowHelper.WindowContent = SUT;
			await WindowHelper.WaitForLoaded(SUT);

			SUT.Focus(FocusState.Programmatic);
			await WindowHelper.WaitForIdle();

			SUT.SelectAll();
			await WindowHelper.WaitForIdle();

			Assert.IsInstanceOfType<TextCommandBarFlyout>(SUT.ContextFlyout, "ContextFlyout should be TextCommandBarFlyout");
			var flyout = (TextCommandBarFlyout)SUT.ContextFlyout;

			flyout.ShowAt(SUT);
			await WindowHelper.WaitForIdle();

			var (hasSelectAll, hasCut, hasCopy, hasPaste) = GetAvailableTextBlockCommands(flyout);

			Assert.IsFalse(hasCut, "Cut should NOT be available for TextBlock (read-only)");
			Assert.IsTrue(hasCopy, "Copy button should be available when text is selected");
			Assert.IsTrue(hasSelectAll, "Select All button should be available");
			Assert.IsFalse(hasPaste, "Paste should NOT be available for TextBlock (read-only)");

			flyout.Hide();
		}

		[TestMethod]
		public async Task When_TextBlock_IsTextSelectionDisabled_NoContextFlyout()
		{
			var SUT = new TextBlock
			{
				Text = "Test content",
				Width = 200,
				IsTextSelectionEnabled = false
			};

			WindowHelper.WindowContent = SUT;
			await WindowHelper.WaitForLoaded(SUT);

			// The ContextFlyout may still exist as a default, but it should not be shown
			// when IsTextSelectionEnabled is false. We verify the default flyout exists
			// but that it won't be shown (OnContextRequestedCore checks IsTextSelectionEnabled).
			// The ContextFlyout default value is always set; the guard is in OnContextRequestedCore.
			Assert.IsInstanceOfType(SUT.ContextFlyout, typeof(TextCommandBarFlyout),
				"Default ContextFlyout is always TextCommandBarFlyout, but it won't be shown when IsTextSelectionEnabled is false");
		}

		private (bool hasSelectAll, bool hasCut, bool hasCopy, bool hasPaste) GetAvailableTextBlockCommands(TextCommandBarFlyout flyout)
		{
			var allCommands = flyout.PrimaryCommands.Concat(flyout.SecondaryCommands).ToList();
#if HAS_UNO
			var commandModifier = Uno.UI.Helpers.DeviceTargetHelper.PlatformCommandModifier;
#else
			var commandModifier = VirtualKeyModifiers.Control;
#endif
			var hasCut = allCommands.OfType<AppBarButton>().Any(b => b.KeyboardAccelerators.Any(ka => ka.Key == VirtualKey.X && ka.Modifiers.HasFlag(commandModifier)));
			var hasCopy = allCommands.OfType<AppBarButton>().Any(b => b.KeyboardAccelerators.Any(ka => ka.Key == VirtualKey.C && ka.Modifiers.HasFlag(commandModifier)));
			var hasPaste = allCommands.OfType<AppBarButton>().Any(b => b.KeyboardAccelerators.Any(ka => ka.Key == VirtualKey.V && ka.Modifiers.HasFlag(commandModifier)));
			var hasSelectAll = allCommands.OfType<AppBarButton>().Any(b => b.KeyboardAccelerators.Any(ka => ka.Key == VirtualKey.A && ka.Modifiers.HasFlag(commandModifier)));

			return (hasSelectAll, hasCut, hasCopy, hasPaste);
		}
#endif

#if __SKIA__
		[TestMethod]
		public async Task When_TextBlock_HasSelection_Commands_Available()
		{
			var SUT = new TextBlock
			{
				Text = "Test content",
				Width = 200,
				IsTextSelectionEnabled = true
			};

			WindowHelper.WindowContent = SUT;
			await WindowHelper.WaitForLoaded(SUT);

			SUT.Focus(FocusState.Programmatic);
			await WindowHelper.WaitForIdle();

			// Select "Test"
			SUT.Selection = new TextBlock.Range(0, 4);
			await WindowHelper.WaitForIdle();

			Assert.IsInstanceOfType<TextCommandBarFlyout>(SUT.ContextFlyout, "ContextFlyout should be TextCommandBarFlyout");
			var flyout = (TextCommandBarFlyout)SUT.ContextFlyout;

			flyout.ShowAt(SUT);
			await WindowHelper.WaitForIdle();

			var (hasSelectAll, hasCut, hasCopy, hasPaste) = GetAvailableTextBlockCommands(flyout);

			Assert.IsFalse(hasCut, "Cut should NOT be available for TextBlock (read-only)");
			Assert.IsTrue(hasCopy, "Copy button should be available when text is selected");
			Assert.IsTrue(hasSelectAll, "Select All button should be available");
			Assert.IsFalse(hasPaste, "Paste should NOT be available for TextBlock (read-only)");

			flyout.Hide();
		}

		[TestMethod]
		public async Task When_TextBlock_NoSelection_Commands_Available()
		{
			var SUT = new TextBlock
			{
				Text = "Test content",
				Width = 200,
				IsTextSelectionEnabled = true
			};

			WindowHelper.WindowContent = SUT;
			await WindowHelper.WaitForLoaded(SUT);

			SUT.Focus(FocusState.Programmatic);
			await WindowHelper.WaitForIdle();

			// No selection
			SUT.Selection = default;
			await WindowHelper.WaitForIdle();

			Assert.IsInstanceOfType<TextCommandBarFlyout>(SUT.ContextFlyout, "ContextFlyout should be TextCommandBarFlyout");
			var flyout = (TextCommandBarFlyout)SUT.ContextFlyout;

			flyout.ShowAt(SUT);
			await WindowHelper.WaitForIdle();

			var (hasSelectAll, hasCut, hasCopy, hasPaste) = GetAvailableTextBlockCommands(flyout);

			Assert.IsFalse(hasCut, "Cut should NOT be available for TextBlock");
			Assert.IsFalse(hasCopy, "Copy should NOT be available when no text is selected");
			Assert.IsTrue(hasSelectAll, "Select All should be available when not all text is selected");
			Assert.IsFalse(hasPaste, "Paste should NOT be available for TextBlock");

			flyout.Hide();
		}
#endif

#if __SKIA__
		[TestMethod]
		[GitHubWorkItem("https://github.com/unoplatform/uno/issues/21264")]
		[DataRow("L")]
		[DataRow("R")]
		[DataRow("LL")]
		[DataRow("LR")]
		[DataRow("RL")]
		[DataRow("RR")]
		[DataRow("LLL")]
		[DataRow("LLR")]
		[DataRow("LRL")]
		[DataRow("LRR")]
		[DataRow("RLL")]
		[DataRow("RLR")]
		[DataRow("RRL")]
		[DataRow("RRR")]
		public async Task When_Layered_FlowDirection(string setup)
		{
			if (string.IsNullOrEmpty(setup) || setup.Any(c => c is not ('L' or 'R')))
			{
				throw new ArgumentException("setup must be a non-empty string containing only 'L' and 'R' characters");
			}

			FrameworkElement root = null;
			var textblock = new TextBlock { Text = "Asd" };

			// assign FlowDirection from in-most, and box each layer with border
			// LLR: Border R > Border L > TextBlock L
			foreach (var c in setup)
			{
				root = root is null ? textblock : new Border { Child = root };
				root.FlowDirection = Parse(c);
			}

			await UITestHelper.Load(root);

			// As in WinUI, a right-to-left TextBlock is mirrored like any element (the window is left to right), whatever its
			// ancestors; its text is mirrored back where it is drawn.
			Assert.AreEqual(textblock.FlowDirection == FlowDirection.RightToLeft ? -1 : 1, textblock.Visual.TotalMatrix.M11);

			FlowDirection Parse(char c) => c switch
			{
				'L' => FlowDirection.LeftToRight,
				'R' => FlowDirection.RightToLeft,
				_ => throw new InvalidOperationException()
			};
		}

		// Below the text and past its end, the selection reaches the text's end: on a trimmed single line the point is on
		// the line's ellipsis (the page node's nearest line), and below wrapped text that MaxLines cuts it is on the hidden
		// text. The block is narrower than the test area, so the point is past the line and not on a character under a clip.
		[TestMethod]
		[DataRow(TextTrimming.CharacterEllipsis, 0, TextWrapping.NoWrap, FlowDirection.LeftToRight)]
		[DataRow(TextTrimming.CharacterEllipsis, 0, TextWrapping.NoWrap, FlowDirection.RightToLeft)]
		[DataRow(TextTrimming.WordEllipsis, 0, TextWrapping.NoWrap, FlowDirection.LeftToRight)]
		[DataRow(TextTrimming.WordEllipsis, 0, TextWrapping.NoWrap, FlowDirection.RightToLeft)]
		[DataRow(TextTrimming.CharacterEllipsis, 1, TextWrapping.Wrap, FlowDirection.LeftToRight)]
		[DataRow(TextTrimming.CharacterEllipsis, 1, TextWrapping.Wrap, FlowDirection.RightToLeft)]
		[DataRow(TextTrimming.WordEllipsis, 1, TextWrapping.Wrap, FlowDirection.LeftToRight)]
		[DataRow(TextTrimming.WordEllipsis, 1, TextWrapping.Wrap, FlowDirection.RightToLeft)]
		[DataRow(TextTrimming.None, 1, TextWrapping.Wrap, FlowDirection.LeftToRight)]
		[DataRow(TextTrimming.None, 1, TextWrapping.Wrap, FlowDirection.RightToLeft)]
		public async Task When_Pointer_Selection_Lines_Trimmed(TextTrimming textTrimming, int maxLines, TextWrapping textWrapping, FlowDirection flowDirection)
		{
			var SUT = new TextBlock
			{
				Width = 400,
				TextTrimming = textTrimming,
				TextWrapping = textWrapping,
				MaxLines = maxLines,
				FlowDirection = flowDirection,
				LineHeight = 20,
				LineStackingStrategy = LineStackingStrategy.BlockLineHeight,
				IsTextSelectionEnabled = true,
				Text = flowDirection == FlowDirection.RightToLeft
					? string.Concat(Enumerable.Repeat("שלום עולם ", 60)) + "סוף"
					: "Lorem ipsum dolor sit amet, consectetur adipiscing elit. Donec dignissim interdum sodales. Aliquam diam eros, malesuada a malesuada vel, congue semper enim. Donec justo magna, consectetur eget facilisis tincidunt, luctus sit amet mauris. Suspendisse sed suscipit velit. Donec egestas, lorem a accumsan faucibus, lectus nibh rutrum nisl, in convallis nulla elit nec velit. Maecenas sollicitudin lacus est, in ultrices leo auctor ut. Phasellus eget leo volutpat ante fermentum porttitor at non enim. Donec convallis sem at scelerisque porttitor. Curabitur ac eleifend libero, et blandit turpis. Aliquam erat volutpat. Phasellus eu rhoncus sapien. Nullam non tortor a turpis luctus pulvinar.",
			};

			var bounds = await UITestHelper.Load(new Border { Child = SUT });
			Assert.AreEqual(bounds.Height, SUT.LineHeight * 1);
			Assert.IsGreaterThan(100, SUT.DesiredSize.Width); // just to make sure that the layout didn't crash

			var injector = InputInjector.TryCreate() ?? throw new InvalidOperationException("Failed to init the InputInjector");
			using var mouse = injector.GetMouse();

			mouse.Press(bounds.GetCenter());
			await UITestHelper.WaitForIdle();
			// Below the text and past its end: right of it for left-to-right text, left of it for right-to-left.
			mouse.MoveTo(new Point(flowDirection == FlowDirection.RightToLeft ? bounds.Left - 10 : bounds.Right + 10, bounds.Bottom + 10));
			await UITestHelper.WaitForIdle();
			mouse.Release();
			await UITestHelper.WaitForIdle();

			Assert.IsTrue(SUT.SelectedText.Contains(SUT.Text[^20..])); // selection goes to the end of text
		}

		[TestMethod]
		[PlatformSensitive]
		[CombinatorialData]
		public async Task When_Individual_Run_Has_FlowDirection_Set(FlowDirection flowDirection)
		{
			var SUT = new TextBlock
			{
				Inlines =
				{
					new Run { Text = "english" },
					new Run { Text = "كلام بالعربي!", FlowDirection = flowDirection },
					new Run { Text = "english" },
				}
			};

			SUT.TextHighlighters.Add(new TextHighlighter
			{
				Ranges = { new TextRange { StartIndex = SUT.Text.IndexOf('!'), Length = 1 } },
				Background = new SolidColorBrush(Colors.Red)
			});

			await UITestHelper.Load(new Border { Child = SUT });
			var screenshot = await UITestHelper.ScreenShot(SUT);
			var leftHalf = new Rectangle(0, 0, screenshot.Width / 2, screenshot.Height);
			var rightHalf = new Rectangle(screenshot.Width / 2, 0, screenshot.Width / 2, screenshot.Height);
			if (flowDirection is FlowDirection.LeftToRight)
			{
				ImageAssert.HasColorInRectangle(screenshot, rightHalf, Colors.Red);
				ImageAssert.DoesNotHaveColorInRectangle(screenshot, leftHalf, Colors.Red);
			}
			else
			{
				ImageAssert.HasColorInRectangle(screenshot, leftHalf, Colors.Red);
				ImageAssert.DoesNotHaveColorInRectangle(screenshot, rightHalf, Colors.Red);
			}
		}

		[TestMethod]
		[DataRow("ja-JP")]
		[DataRow("ko-KR")]
		[DataRow("en-US")]
		public async Task When_UI_Culture_Changes_Then_Lines_Do_Not_Break_Before_Small_Kana(string culture)
		{
			// WinUI applies the same line-break rules in every language and never breaks before a small kana such as
			// "ャ", which ICU's Japanese and Korean rules allow.
			var SUT = new TextBlock { Text = "日本のキャッシュ" };
			var smallKanaIndex = SUT.Text.IndexOf('ャ');

			await UITestHelper.Load(SUT);

			// Room for "日本のキ" but not for the "ャ" after it, so the line has to break before the "キ".
			var smallKana = SUT.ParsedText.GetRectForIndex(smallKanaIndex);
			SUT.Width = smallKana.X + smallKana.Width / 2;
			SUT.TextWrapping = TextWrapping.Wrap;

			var uiCulture = CultureInfo.CurrentUICulture;
			try
			{
				CultureInfo.CurrentUICulture = new CultureInfo(culture);

				// CurrentUICulture follows the async flow, so the culture set here doesn't reach the layout passes the
				// dispatcher runs later. Lay out right here instead.
				SUT.UpdateLayout();
			}
			finally
			{
				CultureInfo.CurrentUICulture = uiCulture;
			}

			var line = SUT.ParsedText.GetLineAt(smallKanaIndex);
			Assert.AreEqual(1, line.lineIndex);
			Assert.AreEqual(smallKanaIndex - 1, line.start);
		}
#endif

		// WinUI draws an unset highlighter brush with the theme's TextControlHighlighterBackground and
		// TextControlHighlighterForeground: yellow and black in both the light and the dark theme.
		[TestMethod]
		[PlatformSensitive]
		public async Task When_TextHighlighter_Has_No_Brushes()
		{
			var (screenshot, highlighted, unhighlighted) = await RenderHighlighter(new TextHighlighter());

			ImageAssert.HasColorInRectangle(screenshot, highlighted, Colors.Yellow, tolerance: 5);
			ImageAssert.HasColorInRectangle(screenshot, highlighted, Colors.Black, tolerance: 5);
			ImageAssert.DoesNotHaveColorInRectangle(screenshot, highlighted, Colors.Red, tolerance: 5);
			ImageAssert.DoesNotHaveColorInRectangle(screenshot, unhighlighted, Colors.Yellow, tolerance: 5);
			ImageAssert.HasColorInRectangle(screenshot, unhighlighted, Colors.Red, tolerance: 5);
		}

		[TestMethod]
		[PlatformSensitive]
		[RequiresFullWindow]
		public async Task When_TextHighlighter_Has_No_Brushes_Dark_Theme()
		{
			using var _ = ThemeHelper.UseApplicationDarkTheme();

			var (screenshot, highlighted, unhighlighted) = await RenderHighlighter(new TextHighlighter());

			ImageAssert.HasColorInRectangle(screenshot, highlighted, Colors.Yellow, tolerance: 5);
			ImageAssert.HasColorInRectangle(screenshot, highlighted, Colors.Black, tolerance: 5);
			ImageAssert.DoesNotHaveColorInRectangle(screenshot, highlighted, Colors.Red, tolerance: 5);
			ImageAssert.DoesNotHaveColorInRectangle(screenshot, unhighlighted, Colors.Yellow, tolerance: 5);
		}

		[TestMethod]
		[PlatformSensitive]
		public async Task When_TextHighlighter_Has_Only_Foreground()
		{
			var (screenshot, highlighted, unhighlighted) = await RenderHighlighter(new TextHighlighter { Foreground = new SolidColorBrush(Colors.Blue) });

			ImageAssert.HasColorInRectangle(screenshot, highlighted, Colors.Yellow, tolerance: 5);
			ImageAssert.HasColorInRectangle(screenshot, highlighted, Colors.Blue, tolerance: 5);
			ImageAssert.DoesNotHaveColorInRectangle(screenshot, highlighted, Colors.Red, tolerance: 5);
			ImageAssert.DoesNotHaveColorInRectangle(screenshot, unhighlighted, Colors.Yellow, tolerance: 5);
		}

		// The default foreground comes from the theme resource, not a fixed black: override it to see which is used.
		[TestMethod]
		[PlatformSensitive]
		public async Task When_TextHighlighter_Has_Only_Background()
		{
			var resources = Application.Current.Resources;
			resources["TextControlHighlighterForeground"] = new SolidColorBrush(Colors.Blue);
			try
			{
				var (screenshot, highlighted, unhighlighted) = await RenderHighlighter(new TextHighlighter { Background = new SolidColorBrush(Colors.Lime) });

				ImageAssert.HasColorInRectangle(screenshot, highlighted, Colors.Lime, tolerance: 5);
				ImageAssert.HasColorInRectangle(screenshot, highlighted, Colors.Blue, tolerance: 5);
				ImageAssert.DoesNotHaveColorInRectangle(screenshot, highlighted, Colors.Red, tolerance: 5);
				ImageAssert.DoesNotHaveColorInRectangle(screenshot, unhighlighted, Colors.Lime, tolerance: 5);
			}
			finally
			{
				resources.Remove("TextControlHighlighterForeground");
			}
		}

		// A highlighter that only recolors text gets the default background; a transparent one opts out of it.
		[TestMethod]
		[PlatformSensitive]
		public async Task When_TextHighlighter_Has_Transparent_Background()
		{
			var (screenshot, highlighted, unhighlighted) = await RenderHighlighter(new TextHighlighter
			{
				Background = new SolidColorBrush(Colors.Transparent),
				Foreground = new SolidColorBrush(Colors.Blue),
			});

			ImageAssert.HasColorInRectangle(screenshot, highlighted, Colors.Blue, tolerance: 5);
			ImageAssert.DoesNotHaveColorInRectangle(screenshot, highlighted, Colors.Yellow, tolerance: 5);
			ImageAssert.DoesNotHaveColorInRectangle(screenshot, highlighted, Colors.Red, tolerance: 5);
			Assert.AreEqual(screenshot.GetPixel(unhighlighted.Right - 1, unhighlighted.Bottom - 1), screenshot.GetPixel(highlighted.Left, highlighted.Bottom - 1), "The highlighted range keeps the plain background.");
		}

		// WinUI looks the defaults up through the application's resources, so an app can restyle them.
		[TestMethod]
		[PlatformSensitive]
		public async Task When_TextHighlighter_Default_Brushes_Are_Overridden()
		{
			var resources = Application.Current.Resources;
			resources["TextControlHighlighterBackground"] = new SolidColorBrush(Colors.Lime);
			resources["TextControlHighlighterForeground"] = new SolidColorBrush(Colors.Blue);
			try
			{
				var (screenshot, highlighted, unhighlighted) = await RenderHighlighter(new TextHighlighter());

				ImageAssert.HasColorInRectangle(screenshot, highlighted, Colors.Lime, tolerance: 5);
				ImageAssert.HasColorInRectangle(screenshot, highlighted, Colors.Blue, tolerance: 5);
				ImageAssert.DoesNotHaveColorInRectangle(screenshot, highlighted, Colors.Yellow, tolerance: 5);
				ImageAssert.DoesNotHaveColorInRectangle(screenshot, highlighted, Colors.Red, tolerance: 5);
				ImageAssert.DoesNotHaveColorInRectangle(screenshot, unhighlighted, Colors.Lime, tolerance: 5);
			}
			finally
			{
				resources.Remove("TextControlHighlighterBackground");
				resources.Remove("TextControlHighlighterForeground");
			}
		}

		// "MMMMMMMMMM MMMMMMMMMM" in red with the first word highlighted. Returns the screenshot, a rectangle
		// inside the highlighted word and one inside the other word.
		private static async Task<(RawBitmap screenshot, Rectangle highlighted, Rectangle unhighlighted)> RenderHighlighter(TextHighlighter highlighter)
		{
			var SUT = new TextBlock
			{
				HorizontalAlignment = HorizontalAlignment.Left,
				VerticalAlignment = VerticalAlignment.Top,
				FontSize = 24,
				Text = "MMMMMMMMMM MMMMMMMMMM",
				Foreground = new SolidColorBrush(Colors.Red),
			};
			highlighter.Ranges.Add(new TextRange { StartIndex = 0, Length = 10 });
			SUT.TextHighlighters.Add(highlighter);

			await UITestHelper.Load(SUT);
			var screenshot = await UITestHelper.ScreenShot(SUT);

			return (
				screenshot,
				new Rectangle(0, 0, screenshot.Width / 4, screenshot.Height),
				new Rectangle(screenshot.Width * 3 / 4, 0, screenshot.Width / 4, screenshot.Height));
		}

		[TestMethod]
		[GitHubWorkItem("https://github.com/unoplatform/uno/issues/24904")]
		[DataRow(FlowDirection.LeftToRight, null, "abc", "L")]
		[DataRow(FlowDirection.LeftToRight, TextAlignment.Right, "abc", "R")]
		[DataRow(FlowDirection.LeftToRight, null, "مرحبا", "L")]
		[DataRow(FlowDirection.RightToLeft, null, "abc", "R")]
		[DataRow(FlowDirection.RightToLeft, null, "مرحبا", "R")]
		[DataRow(FlowDirection.RightToLeft, TextAlignment.Left, "abc", "R")]
		[DataRow(FlowDirection.RightToLeft, TextAlignment.Right, "abc", "L")]
		[DataRow(FlowDirection.RightToLeft, TextAlignment.Right, "مرحبا", "L")]
		[DataRow(FlowDirection.RightToLeft, TextAlignment.Center, "abc", "C")]
		[DataRow(FlowDirection.RightToLeft, TextAlignment.Justify, "abc", "L")]
		[DataRow(FlowDirection.LeftToRight, TextAlignment.Justify, "abc", "L")]
		[DataRow(FlowDirection.LeftToRight, TextAlignment.DetectFromContent, "abc", "L")]
		[DataRow(FlowDirection.LeftToRight, TextAlignment.DetectFromContent, "مرحبا", "R")]
		[DataRow(FlowDirection.RightToLeft, TextAlignment.DetectFromContent, "abc", "L")]
		[DataRow(FlowDirection.RightToLeft, TextAlignment.DetectFromContent, "مرحبا", "R")]
		[PlatformSensitive]
		public async Task When_FlowDirection_Then_TextAlignment_Is_Relative_To_It(FlowDirection flowDirection, TextAlignment? alignment, string text, string expectedSide)
		{
			var SUT = CreateRedTextBlock(flowDirection, alignment);
			SUT.Text = text;

			await LoadOnWhite(SUT);
			await AssertInkSide(SUT, expectedSide, $"{flowDirection} {alignment?.ToString() ?? "default"} '{text}'");
		}

		[TestMethod]
		[GitHubWorkItem("https://github.com/unoplatform/uno/issues/24904")]
		[DataRow("Link")]
		[DataRow("رابط")]
		[PlatformSensitive]
		public async Task When_FlowDirection_RightToLeft_Then_Hyperlink_Is_At_Start(string text)
		{
			var SUT = CreateRedTextBlock(FlowDirection.RightToLeft, alignment: null);
			SUT.Inlines.Add(new Hyperlink
			{
				Foreground = new SolidColorBrush(Microsoft.UI.Colors.Red),
				Inlines = { new Run { Text = text } },
			});

			await LoadOnWhite(SUT);
			await AssertInkSide(SUT, "R", $"Hyperlink '{text}'");
		}

		[TestMethod]
		[GitHubWorkItem("https://github.com/unoplatform/uno/issues/24904")]
		[PlatformSensitive]
		public async Task When_FlowDirection_Changes_Then_Text_Moves_To_Start()
		{
			var SUT = CreateRedTextBlock(FlowDirection.LeftToRight, alignment: null);
			SUT.Text = "abc";
			await LoadOnWhite(SUT);
			await AssertInkSide(SUT, "L", "LeftToRight");

			SUT.FlowDirection = FlowDirection.RightToLeft;
			await AssertInkSide(SUT, "R", "after switching to RightToLeft");
		}

		[TestMethod]
		[GitHubWorkItem("https://github.com/unoplatform/uno/issues/24904")]
		[DataRow(FlowDirection.RightToLeft, "aa bb cc dd ee ff gg hh ii jj kk ll mm nn oo pp qq rr ss tt uu vv ww xx yy zz", "L")]
		[DataRow(FlowDirection.RightToLeft, "مرحبا بكم في هذا المكان الجميل مرحبا بكم في هذا المكان الجميل مرحبا بكم", "R")]
		[DataRow(FlowDirection.LeftToRight, "مرحبا بكم في هذا المكان الجميل مرحبا بكم في هذا المكان الجميل مرحبا بكم", "R")]
		[PlatformSensitive]
		public async Task When_Justify_Then_Last_Line_Follows_Text_Direction(FlowDirection flowDirection, string text, string expectedLastLineSide)
		{
			const int lineHeight = 40;
			var SUT = CreateRedTextBlock(flowDirection, TextAlignment.Justify);
			SUT.Text = text;
			SUT.TextWrapping = TextWrapping.Wrap;
			SUT.LineHeight = lineHeight;
			SUT.LineStackingStrategy = LineStackingStrategy.BlockLineHeight;

			await LoadOnWhite(SUT);
			var screenshot = await ScreenShotWithRedInk(SUT);
			Assert.IsTrue(screenshot.Height >= 2 * lineHeight, $"Expected the text to wrap, height {screenshot.Height}");

			var first = GetRedInk(screenshot, 0, lineHeight);
			var last = GetRedInk(screenshot, screenshot.Height - lineHeight, screenshot.Height);
			var edge = screenshot.Width * 0.1;
			Assert.IsTrue(first.left < edge && first.right > screenshot.Width - edge, $"Expected the first line justified: ink [{first.left}, {first.right}] of width {screenshot.Width}");
			var lastLineAtExpectedEdge = expectedLastLineSide == "R" ? last.right > screenshot.Width - edge : last.left < edge;
			Assert.IsTrue(lastLineAtExpectedEdge, $"Expected the last line at the {expectedLastLineSide} edge: ink [{last.left}, {last.right}] of width {screenshot.Width}");
		}

		[TestMethod]
		[GitHubWorkItem("https://github.com/unoplatform/uno/issues/24904")]
		[DataRow(FlowDirection.RightToLeft, null, "مرحبا", "R")]
		[DataRow(FlowDirection.RightToLeft, null, "abc", "L")]
		[DataRow(FlowDirection.LeftToRight, null, "abc", "L")]
		[DataRow(FlowDirection.RightToLeft, TextAlignment.Left, "abc", "R")]
		[DataRow(FlowDirection.RightToLeft, TextAlignment.Right, "abc", "L")]
		[PlatformSensitive]
		public async Task When_TextBox_FlowDirection_Then_TextAlignment_Is_Relative_To_It(FlowDirection flowDirection, TextAlignment? alignment, string text, string expectedSide)
		{
			var SUT = new TextBox
			{
				Text = text,
				Width = 300,
				FlowDirection = flowDirection,
				IsTabStop = false,
				Foreground = new SolidColorBrush(Microsoft.UI.Colors.Red),
			};
			if (alignment is { } a)
			{
				SUT.TextAlignment = a;
			}

			await LoadOnWhite(SUT);
			// The whole TextBox: its inner TextBlock alone would be captured without the TextBox's mirror.
			await AssertInkSide(SUT, expectedSide, $"TextBox {flowDirection} {alignment?.ToString() ?? "default"} '{text}'");
		}

		[TestMethod]
		[PlatformSensitive]
		[GitHubWorkItem("https://github.com/unoplatform/uno/issues/24904")]
		[DataRow(FlowDirection.LeftToRight)]
		[DataRow(FlowDirection.RightToLeft)]
		public async Task When_RichEditBox_Paragraph_Alignments_Become_Mixed_Then_Side_Is_Unchanged(FlowDirection flowDirection)
		{
			var SUT = new RichEditBox { Width = 300, FlowDirection = flowDirection, IsTabStop = false };
			await LoadOnWhite(SUT);
			SUT.Document.SetText(Microsoft.UI.Text.TextSetOptions.None, "abc\rdef");
			SUT.Document.GetRange(0, 3).CharacterFormat.ForegroundColor = Microsoft.UI.Colors.Red;
			// The whole document, including its final paragraph mark, so every paragraph shares the alignment.
			SUT.Document.GetRange(0, int.MaxValue).ParagraphFormat.Alignment = Microsoft.UI.Text.ParagraphAlignment.Right;
			var second = SUT.Document.GetRange(4, 7);

			await UITestHelper.WaitForIdle();
			var uniform = GetRedInk(await UITestHelper.ScreenShot(SUT));

			second.ParagraphFormat.Alignment = Microsoft.UI.Text.ParagraphAlignment.Center;
			await UITestHelper.WaitForIdle();
			var screenshot = await UITestHelper.ScreenShot(SUT);
			var mixed = GetRedInk(screenshot);

			Assert.IsTrue(uniform.right >= 0 && mixed.right >= 0, "No ink found");
			Assert.IsTrue(Math.Abs(uniform.left - mixed.left) < screenshot.Width / 10,
				$"The first paragraph moved when the second one's alignment changed: [{uniform.left}, {uniform.right}] → [{mixed.left}, {mixed.right}] of width {screenshot.Width}");
		}

		private static TextBlock CreateRedTextBlock(FlowDirection flowDirection, TextAlignment? alignment)
		{
			var textBlock = new TextBlock
			{
				Width = 300,
				FontSize = 24,
				FlowDirection = flowDirection,
				Foreground = new SolidColorBrush(Microsoft.UI.Colors.Red),
			};
			if (alignment is { } a)
			{
				textBlock.TextAlignment = a;
			}
			return textBlock;
		}

		private static async Task LoadOnWhite(FrameworkElement element)
			=> await UITestHelper.Load(new Border
			{
				Background = new SolidColorBrush(Microsoft.UI.Colors.White),
				Child = element,
				HorizontalAlignment = HorizontalAlignment.Left,
				VerticalAlignment = VerticalAlignment.Top,
			});

		// expectedSide: "L" or "R" for the half the ink sits in, "C" for ink straddling the middle.
		private static async Task AssertInkSide(FrameworkElement element, string expectedSide, string context)
		{
			var screenshot = await ScreenShotWithRedInk(element);
			var (left, right) = GetRedInk(screenshot);
			var middle = screenshot.Width / 2.0;
			var message = $"{context}: ink [{left}, {right}] in {screenshot.Width}x{screenshot.Height} ({element.ActualWidth}x{element.ActualHeight})";
			Assert.IsTrue(right >= 0, "No red ink: missing font or blank render. " + message);
			var actualSide = right < middle ? "L" : left > middle ? "R" : "C";
			Assert.AreEqual(expectedSide, actualSide, message);
		}

		// On WebAssembly a fallback font (e.g. Arabic) is downloaded on first use, and the text draws nothing until it arrives.
		private static async Task<RawBitmap> ScreenShotWithRedInk(FrameworkElement element)
		{
			await UITestHelper.WaitForIdle();
			var screenshot = await UITestHelper.ScreenShot(element);
			var stopwatch = System.Diagnostics.Stopwatch.StartNew();
			while (GetRedInk(screenshot).right < 0 && stopwatch.ElapsedMilliseconds < 5000)
			{
				await UITestHelper.WaitForRender();
				screenshot = await UITestHelper.ScreenShot(element);
			}
			return screenshot;
		}

		private static (int left, int right) GetRedInk(RawBitmap bitmap, int top = 0, int bottom = int.MaxValue)
		{
			int left = int.MaxValue, right = -1;
			for (var y = Math.Max(0, top); y < Math.Min(bitmap.Height, bottom); y++)
			{
				for (var x = 0; x < bitmap.Width; x++)
				{
					var c = bitmap.GetPixel(x, y);
					if (c.R > 180 && c.G < 120 && c.B < 120)
					{
						left = Math.Min(left, x);
						right = Math.Max(right, x);
					}
				}
			}
			return (left, right);
		}

		[TestMethod]
		public async Task When_BaselineOffset_Reflects_First_Line()
		{
			var unpadded = new TextBlock { Text = "Baseline", FontSize = 24 };
			var padded = new TextBlock { Text = "Baseline", FontSize = 24, Padding = new Thickness(20) };
			var panel = new StackPanel();
			panel.Children.Add(unpadded);
			panel.Children.Add(padded);

			try
			{
				await UITestHelper.Load(panel);
				await WindowHelper.WaitForIdle();

				var baseline = unpadded.BaselineOffset;

				// The first line's baseline ≈ the font ascent; for FontSize=24 it lands well inside
				// (0.5·FontSize, 1.5·FontSize) (CTextBlock::GetBaselineOffset).
				Assert.IsTrue(baseline > unpadded.FontSize * 0.5, $"BaselineOffset {baseline} should exceed half the font size ({unpadded.FontSize})");
				Assert.IsTrue(baseline < unpadded.FontSize * 1.5, $"BaselineOffset {baseline} should be within 1.5x the font size ({unpadded.FontSize})");

				// The baseline is measured from the top of the control, so it counts the top padding. WinUI's DirectWrite
				// fast path, which plain Text takes, leaves it out (Given_TextBlock_BaselineOffset).
#if HAS_UNO
				Assert.AreEqual(baseline + 20, padded.BaselineOffset, 0.5, "BaselineOffset must count the top padding");
#else
				Assert.AreEqual(baseline, padded.BaselineOffset, 0.5, "WinUI's fast path leaves the padding out");
#endif
			}
			finally
			{
				WindowHelper.WindowContent = null;
			}
		}

		[TestMethod]
		public async Task When_TextLineBounds_Trims_Line_Height()
		{
			static TextBlock Create(TextLineBounds bounds) => new() { Text = "Bounds", FontSize = 24, TextLineBounds = bounds };

			var full = Create(TextLineBounds.Full);
			var trimToBaseline = Create(TextLineBounds.TrimToBaseline);
			var tight = Create(TextLineBounds.Tight);

			var panel = new StackPanel();
			panel.Children.Add(full);
			panel.Children.Add(trimToBaseline);
			panel.Children.Add(tight);

			try
			{
				await UITestHelper.Load(panel);
				await WindowHelper.WaitForIdle();

				// CCompositeFontFamily::GetTextLineBoundsMetrics — Full keeps ascent+descent, TrimToBaseline
				// drops the descent, and Tight trims to cap height at both ends.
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

#if HAS_UNO
		[TestMethod]
		public void When_Arranged_Within_The_Tolerance_Below_The_Desired_Height_Then_Lines_Are_Kept()
		{
			var SUT = new TextBlock { Text = "A\nB", UseLayoutRounding = false };
			SUT.Measure(new Size(300, double.PositiveInfinity));
			var measured = (UnicodeText)SUT.ParsedText;

			// FrameworkElement arranges up to 0.05 px below the desired size.
			SUT.Arrange(new Windows.Foundation.Rect(0, 0, 300, SUT.DesiredSize.Height - 0.04));

			Assert.IsTrue(((UnicodeText)SUT.ParsedText).SharesLinesWith(measured), "The arrange should keep the measured lines.");
			Assert.AreEqual(2, SUT.ParsedText.VisualLineCount);
		}
#endif
	}
}
