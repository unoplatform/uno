using System;
using System.Threading.Tasks;
using Microsoft.UI;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Uno.UI.RuntimeTests.Helpers;
using Windows.Foundation;

namespace Uno.UI.RuntimeTests.Tests.Windows_UI_Xaml
{
	[TestClass]
	[RunsOnUIThread]
	public class Given_FrameworkElement_LayoutRounding
	{
		private const double Epsilon = 0.001;

		private sealed partial class SizeRecorder : Panel
		{
			public bool Fill { get; set; }

			public Size Measured { get; private set; }

			public Size Arranged { get; private set; }

			protected override Size MeasureOverride(Size availableSize)
			{
				Measured = availableSize;
				return Fill ? availableSize : new Size(50.3, 20.1);
			}

			protected override Size ArrangeOverride(Size finalSize)
			{
				Arranged = finalSize;
				return finalSize;
			}
		}

		// Expected values measured on native WinUI (WinAppSDK) at 125%. Measure and arrange both subtract the
		// layout-rounded margin; measure then floor-rounds to the pixel grid, which can land one device pixel
		// below the arrange size (e.g. 100 wide, margin 1: measured 96.8, arranged 97.6).
		[TestMethod]
		[RequiresScaling(1.25f)]
		[DataRow(300, 1, true, false, 297.6, 148, 297.6, 148, 300, 150.4)]
		[DataRow(100, 1, true, false, 96.8, 48, 97.6, 48, 99.2, 50.4)]
		[DataRow(300, 0.5, true, false, 299.2, 148.8, 299.2, 149.6, 300, 149.6)]
		[DataRow(77.3, 2, true, false, 72.8, 34.4, 73.6, 34.4, 76.8, 38.4)]
		[DataRow(300, 7, true, false, 285.6, 136, 285.6, 136, 300, 150.4)]
		[DataRow(201.7, 0.3, true, false, 200.8, 100, 200.8, 100, 201.6, 100.8)]
		[DataRow(300, 2, false, false, 296, 145.6, 296, 146.4, 54.4, 24)]
		[DataRow(201.7, 1, false, false, 199.2, 98.4, 199.2, 98.4, 52.8, 22.4)]
		[DataRow(100, 7, false, true, 84.8, 36, 50.4, 36, 64.8, 34.4)]
		[DataRow(77.3, 0.5, false, true, 76, 37.6, 50.4, 37.6, 51.2, 20.8)]
		// The margin sum lands on a tie in device pixels: 2.8 * 1.25 is 3.49999994 in float and rounds to 3 px.
		[DataRow(100, 1.4, true, false, 96.8, 48, 97.6, 48, 99.2, 50.4)]
		[DataRow(100, 1.8, true, false, 96.8, 47.2, 96.8, 47.2, 100, 50.4)]
		[DataRow(100, 2.6, true, false, 94.4, 45.6, 95.2, 45.6, 99.2, 50.4)]
		// No margin: the floor alone measures the child one device pixel below the 81.6 it is arranged at.
		[DataRow(81.6, 0, true, false, 80.8, 40, 81.6, 40.8, 80.8, 40)]
		public async Task When_Fractional_Scale_Then_Measure_And_Arrange_Sizes_Match_WinUI(
			double width,
			double margin,
			bool fill,
			bool alignLeft,
			double measuredWidth,
			double measuredHeight,
			double arrangedWidth,
			double arrangedHeight,
			double desiredWidth,
			double desiredHeight)
		{
			var sut = new SizeRecorder
			{
				Fill = fill,
				Margin = new Thickness(margin),
				HorizontalAlignment = alignLeft ? HorizontalAlignment.Left : HorizontalAlignment.Stretch,
			};
			var parent = new Grid { Width = width, Height = width / 2, Children = { sut } };
			var host = new StackPanel { Children = { parent } };

			await UITestHelper.Load(host);

			if (host.XamlRoot.RasterizationScale != 1.25)
			{
				Assert.Inconclusive($"The expected values are WinUI's at a scale of 1.25 (this run: {host.XamlRoot.RasterizationScale}).");
			}

			AssertSize(new Size(measuredWidth, measuredHeight), sut.Measured, "measure");
			AssertSize(new Size(arrangedWidth, arrangedHeight), sut.Arranged, "arrange");
			AssertSize(new Size(desiredWidth, desiredHeight), sut.DesiredSize, "desired size");
		}

		private static readonly string[] Phrases =
		{
			"Save changes",
			"Open the file",
			"Layout rounding",
			"Cancel order",
			"Print preview",
			"Send message now",
			"Delete this item",
			"Check for updates",
			"Sign in again",
			"Add to favorites",
			"Export as PDF",
			"Rename folder",
			"Move to archive",
			"Share the link",
			"Show details",
			"Undo last edit",
			"\u05E9\u05DE\u05D5\u05E8 \u05D0\u05EA \u05D4\u05E9\u05D9\u05E0\u05D5\u05D9\u05D9\u05DD",
			"\u05E4\u05EA\u05D7 \u05D0\u05EA \u05D4\u05E7\u05D5\u05D1\u05E5",
			"\u062D\u0641\u0638 \u0627\u0644\u062A\u063A\u064A\u064A\u0631\u0627\u062A \u0627\u0644\u0622\u0646",
			"Trailing spaces   ",
		};

		// Text in a Grid exactly as wide as its one-line desired width, at 125%. Where the measure's floor-rounding takes
		// a device pixel off that width ("bitten"; which phrases depends on the font), the text is measured on two lines
		// or trimmed. The arrange then gives a stretched TextBlock the full width back, and it is drawn whole; any other
		// alignment is arranged at the narrower desired width, and is drawn on two lines or cut. IsTextTrimmed follows
		// what is drawn. All as native WinUI does.
		[TestMethod]
		[RequiresScaling(1.25f)]
		[DataRow("wrap", HorizontalAlignment.Stretch)]
		[DataRow("wrap", HorizontalAlignment.Left)]
		[DataRow("trim", HorizontalAlignment.Stretch)]
		[DataRow("trim", HorizontalAlignment.Left)]
		[DataRow("maxlines", HorizontalAlignment.Stretch)]
		[DataRow("maxlines", HorizontalAlignment.Left)]
		[PlatformSensitive]
		public async Task When_Text_Gets_Its_One_Line_Width_Then_It_Is_Drawn_As_On_WinUI(string kind, HorizontalAlignment alignment)
		{
			var bitten = 0;
			foreach (var text in Phrases)
			{
				var textBlock = new TextBlock
				{
					Text = text,
					FontSize = 14,
					HorizontalAlignment = alignment,
					Foreground = new SolidColorBrush(Colors.Black),
				};
				switch (kind)
				{
					case "wrap":
						textBlock.TextWrapping = TextWrapping.Wrap;
						break;
					case "trim":
						textBlock.TextTrimming = TextTrimming.CharacterEllipsis;
						break;
					case "maxlines":
						textBlock.TextWrapping = TextWrapping.Wrap;
						textBlock.MaxLines = 1;
						break;
				}
				var grid = new Grid
				{
					HorizontalAlignment = HorizontalAlignment.Left,
					VerticalAlignment = VerticalAlignment.Top,
					Background = new SolidColorBrush(Colors.White),
					Children = { textBlock },
				};

				await UITestHelper.Load(grid);

				if (grid.XamlRoot.RasterizationScale != 1.25)
				{
					Assert.Inconclusive($"The case needs a scale of 1.25 (this run: {grid.XamlRoot.RasterizationScale}).");
				}

				var oneLine = textBlock.DesiredSize;
				grid.Width = oneLine.Width;
				grid.UpdateLayout();
				await UITestHelper.WaitForIdle();

				var isBitten = textBlock.DesiredSize.Height > oneLine.Height * 1.5 || textBlock.DesiredSize.Width < oneLine.Width - 0.01;
				bitten += isBitten ? 1 : 0;
				var cut = isBitten && alignment != HorizontalAlignment.Stretch;

				if (kind == "wrap")
				{
					var screenshot = await UITestHelper.ScreenShot(grid);
					var inkBelow = 0;
					for (var y = (int)Math.Ceiling(oneLine.Height); y < screenshot.Height; y++)
					{
						for (var x = 0; x < screenshot.Width; x++)
						{
							inkBelow += screenshot.GetPixel(x, y).R < 128 ? 1 : 0;
						}
					}

					Assert.AreEqual(cut, inkBelow > 0, $"\"{text}\" (bitten: {isBitten}): drawn on a second line");
				}
				else
				{
					Assert.AreEqual(cut, textBlock.IsTextTrimmed, $"\"{text}\" (bitten: {isBitten}): IsTextTrimmed");
				}
			}

			Assert.IsTrue(bitten > 0, "no phrase's width was taken a device pixel off: the case wasn't exercised");
		}

		// IsTextTrimmed of a trimmable TextBlock with a margin whose sum rounds down (1.4 at 125%: 3.5 device pixels is
		// 3.49999 in float, so 3 px) or up (1 at 125%: 2.5 -> 3 px): judged against what arrange left of the slot, the
		// same rounded margin it subtracted. "Short" fits in its own width; in a 20-wide Grid it is cut.
		[TestMethod]
		[RequiresScaling(1.25f)]
		[DataRow(1.4, false, 0, double.PositiveInfinity, true, false)]
		[DataRow(1.4, true, 0, double.PositiveInfinity, true, true)]
		[DataRow(1.0, false, 0, double.PositiveInfinity, true, false)]
		[DataRow(1.0, true, 0, double.PositiveInfinity, true, true)]
		[DataRow(0.5, false, 0, double.PositiveInfinity, true, false)]
		[DataRow(1.4, false, 1.4, double.PositiveInfinity, true, false)]
		[DataRow(1.4, false, 0, 100, true, false)]
		[DataRow(1.4, false, 0, double.PositiveInfinity, false, false)]
		public Task When_Trimmable_Text_With_Margin_At_125_Then_IsTextTrimmed_Is_What_Is_Drawn(double margin, bool cut, double padding, double maxWidth, bool useLayoutRounding, bool expected)
			=> AssertIsTextTrimmed(1.25, margin, cut, padding, maxWidth, useLayoutRounding, expected);

		// At 150%: 0.4 + 0.4 is 1.2 px, rounded down to 1 px; 0.6 + 0.6 is 1.8 px, rounded up to 2 px.
		[TestMethod]
		[RequiresScaling(1.5f)]
		[DataRow(0.4, false, true, false)]
		[DataRow(0.4, true, true, true)]
		[DataRow(0.6, false, true, false)]
		[DataRow(0.6, true, true, true)]
		[DataRow(0.4, false, false, false)]
		public Task When_Trimmable_Text_With_Margin_At_150_Then_IsTextTrimmed_Is_What_Is_Drawn(double margin, bool cut, bool useLayoutRounding, bool expected)
			=> AssertIsTextTrimmed(1.5, margin, cut, 0, double.PositiveInfinity, useLayoutRounding, expected);

		private static async Task AssertIsTextTrimmed(double scale, double margin, bool cut, double padding, double maxWidth, bool useLayoutRounding, bool expected)
		{
			var textBlock = new TextBlock
			{
				Text = "Short",
				FontSize = 14,
				TextTrimming = TextTrimming.CharacterEllipsis,
				Margin = new Thickness(margin),
				Padding = new Thickness(padding),
				MaxWidth = maxWidth,
				UseLayoutRounding = useLayoutRounding,
			};
			var grid = new Grid
			{
				HorizontalAlignment = HorizontalAlignment.Left,
				VerticalAlignment = VerticalAlignment.Top,
				UseLayoutRounding = useLayoutRounding,
				Children = { textBlock },
			};
			if (cut)
			{
				grid.Width = 20;
			}

			// A MaxWidth below the slot: the TextBlock is arranged at it, not at the slot.
			if (!double.IsInfinity(maxWidth))
			{
				grid.Width = 200;
			}

			await UITestHelper.Load(grid, x => x.IsLoaded);

			if (grid.XamlRoot.RasterizationScale != scale)
			{
				Assert.Inconclusive($"The case needs a scale of {scale} (this run: {grid.XamlRoot.RasterizationScale}).");
			}

			Assert.AreEqual(expected, textBlock.IsTextTrimmed, "IsTextTrimmed");
		}

		// A TextBlock measured at one width and arranged at another, as a panel may do. TextBlock then keeps the measured
		// layout when it breaks and trims the same at the arrange width, and lays the text out again otherwise:
		// IsTextTrimmed must follow the layout at the arrange width either way, never the measure's.
		[TestMethod]
		[DataRow(300, 300, false)] // measured and arranged wide: whole
		[DataRow(30, 300, false)] // measured narrow (cut), arranged wide: laid out again, whole
		[DataRow(300, double.NaN, false)] // arranged at its desired width: the measured layout is kept, whole
		[DataRow(30, double.NaN, true)] // measured narrow, arranged at its desired width: the measured layout is kept, cut
		public async Task When_Measured_And_Arranged_At_Different_Widths_Then_IsTextTrimmed_Follows_The_Arrange(double measureWidth, double arrangeWidth, bool expected)
		{
			var textBlock = new TextBlock
			{
				Text = "Some text to trim",
				FontSize = 14,
				TextTrimming = TextTrimming.CharacterEllipsis,
			};
			var panel = new MeasureArrangePanel { MeasureWidth = measureWidth, ArrangeWidth = arrangeWidth, Children = { textBlock } };

			await UITestHelper.Load(panel, x => x.IsLoaded);

			Assert.AreEqual(expected, textBlock.IsTextTrimmed, "IsTextTrimmed");
		}

		private sealed partial class MeasureArrangePanel : Panel
		{
			public double MeasureWidth { get; set; }

			public double ArrangeWidth { get; set; }

			protected override Size MeasureOverride(Size availableSize)
			{
				foreach (var child in Children)
				{
					child.Measure(new Size(MeasureWidth, 100));
				}

				return new Size(300, 100);
			}

			protected override Size ArrangeOverride(Size finalSize)
			{
				foreach (var child in Children)
				{
					var width = double.IsNaN(ArrangeWidth) ? child.DesiredSize.Width : ArrangeWidth;
					child.Arrange(new Rect(0, 0, width, child.DesiredSize.Height));
				}

				return finalSize;
			}
		}

		private static void AssertSize(Size expected, Size actual, string what)
		{
			Assert.AreEqual(expected.Width, actual.Width, Epsilon, $"{what} width");
			Assert.AreEqual(expected.Height, actual.Height, Epsilon, $"{what} height");
		}
	}
}
