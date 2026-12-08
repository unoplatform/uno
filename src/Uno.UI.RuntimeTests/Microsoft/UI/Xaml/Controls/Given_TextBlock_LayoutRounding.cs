using System;
using System.Runtime.InteropServices.WindowsRuntime;
using System.Threading.Tasks;
using Microsoft.UI;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Documents;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Imaging;
using Uno.UI.RuntimeTests.Helpers;
using Windows.Foundation;
using static Private.Infrastructure.TestServices;
#if __SKIA__
using Uno.UI.DevTools.Input;
using Windows.UI.Input.Preview.Injection;
#endif

#nullable enable

namespace Uno.UI.RuntimeTests.Tests.Windows_UI_Xaml_Controls
{
	// With layout rounding, a TextBlock or RichTextBlock rounds its desired height up to a physical pixel and draws its
	// text at the bottom of that box (CTextBlock::GetContentRenderingOffset, PageNode::GetContentRenderingOffset). The
	// expectations come from the same element laid out without rounding: the baseline moves down by the difference. A
	// renderer that draws baselines on whole pixel rows (Skia, DirectWrite) moves the ink by the rows the baseline crosses;
	// one that doesn't (WebGPU) moves it by the exact difference. Either is accepted.
	[TestClass]
	[RunsOnUIThread]
	public class Given_TextBlock_LayoutRounding
	{
		private const string OpenSans = "ms-appx:///Assets/Fonts/OpenSans/OpenSans-Regular.ttf#Open Sans";

		[TestMethod]
		[RequiresScaling(1f)]
		[DataRow(OpenSans, 12.0)]
		[DataRow(OpenSans, 14.0)]
		[DataRow(OpenSans, 16.0)]
		[DataRow(OpenSans, 20.0)]
		[DataRow(OpenSans, 24.0)]
		public async Task When_TextBlock_Is_Rounded_Then_Text_Is_At_The_Bottom(string font, double fontSize)
			=> await AssertTextMoves(
				new TextBlock { Text = "Hxg", FontFamily = new FontFamily(font), FontSize = fontSize },
				new TextBlock { Text = "Hxg", FontFamily = new FontFamily(font), FontSize = fontSize, UseLayoutRounding = false });

		[TestMethod]
		[RequiresScaling(1f)]
		[PlatformCondition(ConditionMode.Include, RuntimeTestPlatforms.SkiaWin32 | RuntimeTestPlatforms.NativeWinUI)]
		[DataRow("Segoe UI", 14.0)]
		[DataRow("Segoe UI", 16.0)]
		[DataRow("Segoe UI", 20.0)]
		public async Task When_TextBlock_In_A_Windows_Font_Is_Rounded(string font, double fontSize)
		{
			await AssertTextMoves(
				new TextBlock { Text = "Hxg", FontFamily = new FontFamily(font), FontSize = fontSize },
				new TextBlock { Text = "Hxg", FontFamily = new FontFamily(font), FontSize = fontSize, UseLayoutRounding = false });
		}

		[TestMethod]
		[RequiresScaling(1f)]
		[DataRow(14.0)]
		[DataRow(20.0)]
		public async Task When_TextBlock_Has_Padding(double fontSize)
		{
			var padding = new Thickness(0, 3, 0, 2);
			await AssertTextMoves(
				new TextBlock { Text = "Hxg", FontFamily = new FontFamily(OpenSans), FontSize = fontSize, Padding = padding },
				new TextBlock { Text = "Hxg", FontFamily = new FontFamily(OpenSans), FontSize = fontSize, Padding = padding, UseLayoutRounding = false });
		}

		[TestMethod]
		[RequiresScaling(1f)]
		[DataRow(14.0)]
		[DataRow(16.0)]
		[DataRow(20.0)]
		public async Task When_RichTextBlock_Is_Rounded_Then_Text_Is_At_The_Bottom(double fontSize)
		{
			await AssertTextMoves(CreateRichTextBlock(fontSize, rounding: true), CreateRichTextBlock(fontSize, rounding: false));
		}

		// A RichTextBlockOverflow rounds its own height and moves its own text, as CRichTextBlockOverflow does. Its line is
		// compared with the same line in an unrounded RichTextBlock.
		[TestMethod]
		[RequiresScaling(1f)]
		[DataRow(14.0)]
		[DataRow(20.0)]
		public async Task When_RichTextBlockOverflow_Is_Rounded_Then_Text_Is_At_The_Bottom(double fontSize)
		{
			await AssertTextMoves(CreateOverflow(fontSize, rounding: true), CreateRichTextBlock(fontSize, rounding: false));
		}

		// A RichTextBlock's character rectangles move with its text.
		[TestMethod]
		[RequiresScaling(1f)]
		[DataRow(14.0)]
		[DataRow(24.0)]
		public async Task When_RichTextBlock_Is_Rounded_Then_Character_Rect_Moves(double fontSize)
		{
			var rounded = CreateRichTextBlock(fontSize, rounding: true);
			var unrounded = CreateRichTextBlock(fontSize, rounding: false);
			var panel = new StackPanel { HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top };
			panel.Children.Add(rounded);
			panel.Children.Add(unrounded);
			WindowHelper.WindowContent = panel;
			await WindowHelper.WaitForLoaded(panel);
			await WindowHelper.WaitForIdle();

			var textHeight = unrounded.DesiredSize.Height;
			var adjustment = RoundUp(textHeight) - textHeight;
			var roundedRect = ((Paragraph)rounded.Blocks[0]).ContentStart!.GetCharacterRect(LogicalDirection.Forward);
			var unroundedRect = ((Paragraph)unrounded.Blocks[0]).ContentStart!.GetCharacterRect(LogicalDirection.Forward);

			Assert.AreEqual(unroundedRect.Y + adjustment, roundedRect.Y, 0.01, "Character rect top");
			Assert.AreEqual(unroundedRect.Height, roundedRect.Height, 0.01, "Character rect height");
		}

		// A Button's text: its ink is as far from the Button's top as a rounded TextBlock's ink is from its own top, plus
		// the Button's chrome, so it sits where it does on WinUI.
		[TestMethod]
		[RequiresScaling(1f)]
		[DataRow(14.0)]
		[DataRow(20.0)]
		public async Task When_Button_Centers_Its_Text(double fontSize)
		{
			var button = new Button
			{
				Content = "Hxg",
				FontFamily = new FontFamily(OpenSans),
				FontSize = fontSize,
				Foreground = new SolidColorBrush(Colors.Black),
				Background = new SolidColorBrush(Colors.White),
				BorderThickness = new Thickness(0),
				Padding = new Thickness(10, 7, 10, 7),
			};
			var unrounded = new TextBlock { Text = "Hxg", FontFamily = new FontFamily(OpenSans), FontSize = fontSize, UseLayoutRounding = false };

			var unroundedInk = await InkCenter(unrounded);
			var (snapped, exact) = ExpectedShifts(unrounded);
			var buttonInk = await InkCenter(button);

			AssertMoved(button.Padding.Top + unroundedInk, buttonInk, snapped, exact, "Ink in the Button");
		}

#if __SKIA__ // Uno's injected pointer
		// A hyperlink is hit where it is drawn: at the text origin, below the padding and the rounding adjustment. The row
		// above the first drawn row is outside the text, even though it is inside the unadjusted line.
		[TestMethod]
		[RequiresScaling(1f)]
#if !HAS_INPUT_INJECTOR
		[Ignore("InputInjector is not supported on this platform.")]
#endif
		public async Task When_Hyperlink_In_Padded_TextBlock_Is_Clicked()
		{
			var clicks = 0;
			var hyperlink = new Hyperlink();
			hyperlink.Inlines.Add(new Run { Text = "Link text" });
			hyperlink.Click += (_, _) => clicks++;
			var SUT = new TextBlock { FontFamily = new FontFamily(OpenSans), FontSize = 14, Padding = new Thickness(0, 10, 0, 0) };
			SUT.Inlines.Add(hyperlink);
			var unrounded = new TextBlock { Text = "Link text", FontFamily = new FontFamily(OpenSans), FontSize = 14, UseLayoutRounding = false };
			var panel = new StackPanel { HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top };
			panel.Children.Add(SUT);
			panel.Children.Add(unrounded);
			WindowHelper.WindowContent = panel;
			await WindowHelper.WaitForLoaded(panel);
			await WindowHelper.WaitForIdle();

			var textHeight = unrounded.DesiredSize.Height;
			var adjustment = RoundUp(textHeight) - textHeight;
			Assert.IsTrue(adjustment > 0.5, $"The test needs a rounding adjustment over half a pixel, got {adjustment:0.###}");
			var origin = SUT.TransformToVisual(null).TransformPoint(new Point(0, 0));
			Assert.AreEqual(Math.Round(origin.Y), origin.Y, 0.001, "The TextBlock sits on a whole pixel row");
			var x = origin.X + SUT.ActualWidth / 2;
			var textTop = origin.Y + SUT.Padding.Top + adjustment;

			var injector = InputInjector.TryCreate() ?? throw new InvalidOperationException("Failed to init the InputInjector");
			using var mouse = injector.GetMouse();

			// The pixel row above the first drawn row: inside the line without the adjustment, outside it with.
			mouse.MoveTo(new Point(x, origin.Y + SUT.Padding.Top + 0.3));
			await WindowHelper.WaitForIdle();
			mouse.Press();
			mouse.Release();
			await WindowHelper.WaitForIdle();
			Assert.AreEqual(0, clicks, "Click on the row above the text");

			mouse.MoveTo(new Point(x, textTop + textHeight / 2));
			await WindowHelper.WaitForIdle();
			mouse.Press();
			mouse.Release();
			await WindowHelper.WaitForIdle();
			Assert.AreEqual(1, clicks, "Click on the text");
		}

		// The same in a RichTextBlockOverflow, with two links on adjacent lines. Presses land on whole pixel rows, so the test
		// presses the first row below where the line boundary would be without the overflow's adjustment: it is still in the
		// upper link as drawn. With LineHeight 19.6 and Padding.Top 10, the box is 49.2 rounded to 50 (adjustment 0.8): row 30
		// is 19.2 into the text with the adjustment (upper line) and 20 without (lower line). It stays inside the lines, where
		// CRichTextBlock::HitTestLink's snapping doesn't apply. The default MaxHeight stacking keeps the lines' hit-test bounds on
		// their boxes (BlockLineHeight offsets them).
		[TestMethod]
		[RequiresScaling(1f)]
#if !HAS_INPUT_INJECTOR
		[Ignore("InputInjector is not supported on this platform.")]
#endif
		public async Task When_Hyperlink_In_Padded_RichTextBlockOverflow_Is_Clicked()
		{
			const double LineHeight = 19.6;
			var upperClicks = 0;
			var lowerClicks = 0;
			var upper = new Hyperlink();
			upper.Inlines.Add(new Run { Text = "Upper link text" });
			upper.Click += (_, _) => upperClicks++;
			var lower = new Hyperlink();
			lower.Inlines.Add(new Run { Text = "Lower link text" });
			lower.Click += (_, _) => lowerClicks++;
			var links = new Span();
			links.Inlines.Add(upper);
			links.Inlines.Add(new LineBreak());
			links.Inlines.Add(lower);
			var SUT = CreateOverflow(14, rounding: true, padding: new Thickness(0, 10, 0, 0), secondParagraph: links);
			var master = (RichTextBlock)SUT.Tag;
			master.LineHeight = LineHeight;
			// The same two lines unrounded, for the line height and the links' width.
			var unrounded = CreateRichTextBlock(14, rounding: false);
			unrounded.LineHeight = LineHeight;
			unrounded.Blocks.Clear();
			var twin = new Paragraph();
			twin.Inlines.Add(new Run { Text = "Upper link text" });
			twin.Inlines.Add(new LineBreak());
			twin.Inlines.Add(new Run { Text = "Lower link text" });
			unrounded.Blocks.Add(twin);
			var panel = new StackPanel { HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top };
			panel.Children.Add(master);
			panel.Children.Add(SUT);
			panel.Children.Add(unrounded);
			WindowHelper.WindowContent = panel;
			await WindowHelper.WaitForLoaded(panel);
			await WindowHelper.WaitForIdle();

			var padding = SUT.Padding.Top;
			var line = unrounded.DesiredSize.Height / 2;
			var height = padding + 2 * line;
			var adjustment = RoundUp(height) - height;
			var row = Math.Ceiling(padding + line);
			var origin = SUT.TransformToVisual(null).TransformPoint(new Point(0, 0));
			Assert.AreEqual(RoundUp(height), SUT.DesiredSize.Height, 0.01, $"Test setup: the overflow holds the two {line:0.###} lines");
			Assert.AreEqual(Math.Round(origin.Y), origin.Y, 0.001, "Test setup: the overflow sits on a whole pixel row");
			Assert.IsTrue(
				row - (padding + line) >= 0.1 && (padding + adjustment + line) - row >= 0.1,
				$"Test setup: row {row} must be in the lower line without the adjustment and in the upper one with it (line {line:0.###}, adjustment {adjustment:0.###})");
			Assert.IsTrue(unrounded.DesiredSize.Width > 50, "Test setup: the links are wide enough for both presses");

			var injector = InputInjector.TryCreate() ?? throw new InvalidOperationException("Failed to init the InputInjector");
			using var mouse = injector.GetMouse();

			// The lower link first, in the middle of its line, then the row, apart so the two presses aren't a double tap.
			mouse.MoveTo(new Point(origin.X + 40, origin.Y + row + line / 2));
			await WindowHelper.WaitForIdle();
			mouse.Press();
			await WindowHelper.WaitForIdle();
			mouse.Release();
			await WindowHelper.WaitForIdle();
			Assert.AreEqual((0, 1), (upperClicks, lowerClicks), "Click in the lower link's line");

			mouse.MoveTo(new Point(origin.X + 8, origin.Y + row));
			await WindowHelper.WaitForIdle();
			mouse.Press();
			await WindowHelper.WaitForIdle();
			mouse.Release();
			await WindowHelper.WaitForIdle();
			Assert.AreEqual((1, 1), (upperClicks, lowerClicks), $"Click on row {row}, the upper link's last row");
		}

		// A mouse selection in a padded TextBlock maps the pointer through the text origin: a drag from just inside the first
		// character to just inside the end of the text selects all of it.
		[TestMethod]
		[RequiresScaling(1f)]
#if !HAS_INPUT_INJECTOR
		[Ignore("InputInjector is not supported on this platform.")]
#endif
		public async Task When_Padded_TextBlock_Is_Drag_Selected()
		{
			var SUT = new TextBlock
			{
				Text = "Hello world",
				FontFamily = new FontFamily(OpenSans),
				FontSize = 14,
				IsTextSelectionEnabled = true,
				Padding = new Thickness(60, 10, 0, 0),
				HorizontalAlignment = HorizontalAlignment.Left,
				VerticalAlignment = VerticalAlignment.Top,
			};
			WindowHelper.WindowContent = SUT;
			await WindowHelper.WaitForLoaded(SUT);
			await WindowHelper.WaitForIdle();

			var origin = SUT.TransformToVisual(null).TransformPoint(new Point(0, 0));
			var textLeft = origin.X + SUT.Padding.Left;
			var textRight = origin.X + SUT.ActualWidth - SUT.Padding.Right;
			var y = origin.Y + SUT.Padding.Top + (SUT.ActualHeight - SUT.Padding.Top) / 2;

			var injector = InputInjector.TryCreate() ?? throw new InvalidOperationException("Failed to init the InputInjector");
			using var mouse = injector.GetMouse();

			mouse.MoveTo(new Point(textLeft + 1, y));
			await WindowHelper.WaitForIdle();
			mouse.Press();
			mouse.MoveTo(new Point((textLeft + textRight) / 2, y));
			mouse.MoveTo(new Point(textRight - 1, y));
			mouse.Release();
			await WindowHelper.WaitForIdle();

			Assert.AreEqual("Hello world", SUT.SelectedText);
		}
#endif

		private static RichTextBlock CreateRichTextBlock(double fontSize, bool rounding)
		{
			var richTextBlock = new RichTextBlock { FontFamily = new FontFamily(OpenSans), FontSize = fontSize, UseLayoutRounding = rounding };
			var paragraph = new Paragraph();
			paragraph.Inlines.Add(new Run { Text = "Hxg" });
			richTextBlock.Blocks.Add(paragraph);
			return richTextBlock;
		}

		// A RichTextBlockOverflow showing the second paragraph of its master, which holds only the first and is a whole
		// number of pixels high.
		private static RichTextBlockOverflow CreateOverflow(double fontSize, bool rounding, Thickness padding = default, Inline? secondParagraph = null)
		{
			var overflow = new RichTextBlockOverflow { Width = 200, UseLayoutRounding = rounding, Padding = padding };
			var master = new RichTextBlock
			{
				FontFamily = new FontFamily(OpenSans),
				FontSize = fontSize,
				UseLayoutRounding = rounding,
				Width = 200,
				Height = Math.Ceiling(fontSize * 1.6),
				MaxLines = 1,
				OverflowContentTarget = overflow,
			};
			var first = new Paragraph();
			first.Inlines.Add(new Run { Text = "Abc" });
			var second = new Paragraph();
			second.Inlines.Add(secondParagraph ?? new Run { Text = "Hxg" });
			master.Blocks.Add(first);
			master.Blocks.Add(second);
			// ContentSource only finds the master once both are in the tree.
			overflow.Tag = master;
			return overflow;
		}

		private static async Task AssertTextMoves(FrameworkElement rounded, FrameworkElement unrounded)
		{
			var unroundedInk = await InkCenter(unrounded);
			var textHeight = unrounded.DesiredSize.Height;
			var (snapped, exact) = ExpectedShifts(unrounded);
			var roundedInk = await InkCenter(rounded);

			Assert.AreEqual(RoundUp(textHeight), rounded.DesiredSize.Height, 0.01, "Rounded height");
			AssertMoved(unroundedInk, roundedInk, snapped, exact, $"Ink (text height {textHeight:0.###})");
		}

		// The antialiasing noise of an ink centre measured on whole pixel rows.
		private const double InkTolerance = 0.2;

		// How far the ink of the rounded element moves from the unrounded one's, with the baseline drawn on whole pixel
		// rows and without: the rows the baseline crosses when it moves down by the rounding adjustment, or the adjustment.
		private static (double snapped, double exact) ExpectedShifts(FrameworkElement unrounded)
		{
			var textHeight = unrounded.DesiredSize.Height;
			var adjustment = RoundUp(textHeight) - textHeight;
			var baseline = unrounded is TextBlock textBlock ? textBlock.BaselineOffset + textBlock.Padding.Top : ((RichTextBlock)unrounded).BaselineOffset;
			var snapped = Math.Round(baseline + adjustment, MidpointRounding.AwayFromZero) - Math.Round(baseline, MidpointRounding.AwayFromZero);
			return (snapped, adjustment);
		}

		private static void AssertMoved(double from, double actual, double snapped, double exact, string message)
		{
			var moved = actual - from;
			Assert.IsTrue(
				Math.Abs(moved - snapped) <= InkTolerance || Math.Abs(moved - exact) <= InkTolerance,
				$"{message}: moved {moved:0.###}, expected {snapped:0.###} (baselines on whole rows) or {exact:0.###}");
		}

		private static double RoundUp(double value)
		{
			var scale = WindowHelper.XamlRoot.RasterizationScale;
			return Math.Ceiling(value * scale) / scale;
		}

		// The ink's centre row (darkness-weighted), relative to the element's top, in DIPs at scale 1. The element stays in
		// the window until the next one replaces it, so its layout can still be read.
		private static async Task<double> InkCenter(FrameworkElement element)
		{
			element.HorizontalAlignment = HorizontalAlignment.Left;
			element.VerticalAlignment = VerticalAlignment.Top;
			UIElement content = element;
			if (element is TextBlock textBlock)
			{
				textBlock.Foreground = new SolidColorBrush(Colors.Black);
			}
			else if (element is RichTextBlock richTextBlock)
			{
				richTextBlock.Foreground = new SolidColorBrush(Colors.Black);
			}
			else if (element is RichTextBlockOverflow { Tag: RichTextBlock master })
			{
				// The overflow shows its master's text, so the master goes above it; only the overflow's rows are counted.
				master.Foreground = new SolidColorBrush(Colors.Black);
				master.HorizontalAlignment = HorizontalAlignment.Left;
				content = new StackPanel { Children = { master, element } };
			}

			var host = new Border { Background = new SolidColorBrush(Colors.White), Child = content, HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top };

			WindowHelper.WindowContent = host;
			await WindowHelper.WaitForLoaded(element);
			await WindowHelper.WaitForIdle();

			var bitmap = new RenderTargetBitmap();
			await bitmap.RenderAsync(host);
			var pixels = (await bitmap.GetPixelsAsync()).ToArray();
			var elementTop = element.TransformToVisual(host).TransformPoint(new Point(0, 0)).Y;
			double sum = 0, weighted = 0;
			for (var y = (int)Math.Floor(elementTop); y < bitmap.PixelHeight; y++)
			{
				for (var x = 0; x < bitmap.PixelWidth; x++)
				{
					var i = (y * bitmap.PixelWidth + x) * 4;
					var ink = 255 - (pixels[i] + pixels[i + 1] + pixels[i + 2]) / 3.0;
					sum += ink;
					weighted += ink * (y + 0.5);
				}
			}

			return sum > 0 ? weighted / sum - elementTop : double.NaN;
		}
	}
}
