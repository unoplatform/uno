using System;
using System.Threading.Tasks;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Documents;
using Microsoft.UI.Xaml.Media;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Uno.UI.RuntimeTests.Helpers;
using static Private.Infrastructure.TestServices;
using Rectangle = System.Drawing.Rectangle;

#nullable enable

namespace Uno.UI.RuntimeTests.Tests.Windows_UI_Xaml_Controls
{
	[TestClass]
	[RunsOnUIThread]
	public class Given_RichTextBlock_Render
	{
		// A run of short words that wraps to many lines at a narrow width, so MaxLines / overflow slices
		// leave plenty of lines outside the page (a whole-paragraph repaint would be obvious overdraw).
		private const string WrappingText =
			"aa bb cc dd ee ff gg hh ii jj kk ll mm nn oo pp qq rr ss tt uu vv ww xx yy zz";

		[TestMethod]
		[PlatformSensitive]
		public async Task When_MaxLines_Master_Does_Not_Paint_Beyond_Slice()
		{
			// A MaxLines-limited master measures/arranges only its N lines, but the render path used to draw the
			// whole paragraph's ParsedText from y=0 - overdrawing every remaining line below the control's bounds.
			// The page-slice fix must draw only the measured lines.
			var rtb = new RichTextBlock
			{
				Width = 130,
				MaxLines = 2,
				FontSize = 24,
				TextWrapping = TextWrapping.Wrap,
				HorizontalAlignment = HorizontalAlignment.Left,
				VerticalAlignment = VerticalAlignment.Top,
				Foreground = new SolidColorBrush(Microsoft.UI.Colors.Red),
			};
			var paragraph = new Paragraph();
			paragraph.Inlines.Add(new Run { Text = WrappingText });
			rtb.Blocks.Add(paragraph);

			var host = new Border
			{
				Width = 220,
				Height = 320,
				Background = new SolidColorBrush(Microsoft.UI.Colors.White),
				Child = rtb,
			};

			try
			{
				WindowHelper.WindowContent = host;
				await WindowHelper.WaitForLoaded(host);
				await WindowHelper.WaitForIdle();

				var slice = (int)Math.Ceiling(rtb.ActualHeight);
				Assert.IsTrue(slice > 0 && slice < 200, $"MaxLines=2 should keep the master short (ActualHeight {rtb.ActualHeight})");

				var shot = await UITestHelper.ScreenShot(host);

				// The two measured lines render red text.
				ImageAssert.HasColorInRectangle(shot, new Rectangle(0, 0, (int)Math.Ceiling(rtb.ActualWidth), slice), Microsoft.UI.Colors.Red, tolerance: 16);

				// Lines 3+ must NOT overdraw below the arranged slice.
				ImageAssert.DoesNotHaveColorInRectangle(shot, new Rectangle(0, slice + 3, 220, 320 - slice - 3), Microsoft.UI.Colors.Red, tolerance: 16);
			}
			finally
			{
				WindowHelper.WindowContent = null;
			}
		}

		[TestMethod]
		[PlatformSensitive]
		[RequiresScaling(1f)]
		public async Task When_Overflow_Slice_Has_Paragraph_Margins()
		{
			// The overflow used to position and clip its slice from the raw Margin dependency property and a
			// content size derived by subtracting that margin from the measured box. Block margins collapse, so
			// neither value is the geometry the lines were laid out against: the slice was offset by the wrong
			// amount and clipped to the wrong box, cutting off the continuation.
			var master = new RichTextBlock
			{
				Width = 160,
				MaxLines = 2,
				FontSize = 24,
				TextWrapping = TextWrapping.Wrap,
				HorizontalAlignment = HorizontalAlignment.Left,
				VerticalAlignment = VerticalAlignment.Top,
				Foreground = new SolidColorBrush(Microsoft.UI.Colors.Red),
			};

			var paragraph = new Paragraph { Margin = new Thickness(0, 24, 0, 40) };
			paragraph.Inlines.Add(new Run { Text = WrappingText });
			master.Blocks.Add(paragraph);

			var overflow = new RichTextBlockOverflow
			{
				Width = 160,
				HorizontalAlignment = HorizontalAlignment.Left,
				VerticalAlignment = VerticalAlignment.Top,
			};
			master.OverflowContentTarget = overflow;

			var masterHost = new Border { Width = 200, Height = 300, Background = new SolidColorBrush(Microsoft.UI.Colors.White), Child = master };
			var overflowHost = new Border { Width = 200, Height = 300, Background = new SolidColorBrush(Microsoft.UI.Colors.White), Child = overflow };

			var root = new StackPanel { Orientation = Orientation.Horizontal };
			root.Children.Add(masterHost);
			root.Children.Add(overflowHost);

			try
			{
				WindowHelper.WindowContent = root;
				await WindowHelper.WaitForLoaded(root);
				await WindowHelper.WaitForIdle();

				Assert.IsTrue(master.HasOverflowContent, "Master should overflow (MaxLines=2 with long text)");

				var overflowSlice = (int)Math.Ceiling(overflow.ActualHeight);
				Assert.IsTrue(overflowSlice > 0, $"Overflow should measure a content slice (height {overflow.ActualHeight})");

				var overflowShot = await UITestHelper.ScreenShot(overflowHost);

				var width = (int)Math.Ceiling(overflow.ActualWidth);

				// The continuation starts at the top of the overflow: a page break does not re-apply the
				// paragraph's top margin. Positioning from the raw Margin pushed the slice down by it.
				ImageAssert.HasColorInRectangle(
					overflowShot, new Rectangle(0, 0, width, 20), Microsoft.UI.Colors.Red, tolerance: 16);

				// ...and it reaches the bottom of the box the overflow measured. Clipping to a content size
				// derived from the raw Margin cut the last lines of the continuation off.
				ImageAssert.HasColorInRectangle(
					overflowShot, new Rectangle(0, overflowSlice - 20, width, 20), Microsoft.UI.Colors.Red, tolerance: 16);

				// Nothing paints past the measured slice.
				ImageAssert.DoesNotHaveColorInRectangle(
					overflowShot, new Rectangle(0, overflowSlice + 3, 200, 300 - overflowSlice - 3),
					Microsoft.UI.Colors.Red, tolerance: 16);
			}
			finally
			{
				WindowHelper.WindowContent = null;
			}
		}

		[TestMethod]
		[PlatformSensitive]
		public async Task When_Linked_Overflow_Paints_Only_Its_Slice()
		{
			// A master page-broken into an overflow paints only the lines it measured; the overflow paints the
			// continuation. Before the page-slice fix both drew the whole paragraph from line 0, so the master
			// overdrew past its 2-line box and the overflow repainted the master's lines at its own top.
			var master = new RichTextBlock
			{
				Width = 160,
				MaxLines = 2,
				FontSize = 24,
				TextWrapping = TextWrapping.Wrap,
				HorizontalAlignment = HorizontalAlignment.Left,
				VerticalAlignment = VerticalAlignment.Top,
				Foreground = new SolidColorBrush(Microsoft.UI.Colors.Red),
			};
			var paragraph = new Paragraph();
			paragraph.Inlines.Add(new Run { Text = WrappingText });
			master.Blocks.Add(paragraph);

			var overflow = new RichTextBlockOverflow
			{
				Width = 160,
				HorizontalAlignment = HorizontalAlignment.Left,
				VerticalAlignment = VerticalAlignment.Top,
			};
			master.OverflowContentTarget = overflow;

			var masterHost = new Border { Width = 200, Height = 300, Background = new SolidColorBrush(Microsoft.UI.Colors.White), Child = master };
			var overflowHost = new Border { Width = 200, Height = 300, Background = new SolidColorBrush(Microsoft.UI.Colors.White), Child = overflow };

			var root = new StackPanel { Orientation = Orientation.Horizontal };
			root.Children.Add(masterHost);
			root.Children.Add(overflowHost);

			try
			{
				WindowHelper.WindowContent = root;
				await WindowHelper.WaitForLoaded(root);
				await WindowHelper.WaitForIdle();

				Assert.IsTrue(master.HasOverflowContent, "Master should overflow (MaxLines=2 with long text)");
				Assert.IsTrue(overflow.ActualHeight > 0, $"Overflow should render its content slice (height {overflow.ActualHeight})");

				var masterSlice = (int)Math.Ceiling(master.ActualHeight);
				var overflowSlice = (int)Math.Ceiling(overflow.ActualHeight);

				var masterShot = await UITestHelper.ScreenShot(masterHost);
				var overflowShot = await UITestHelper.ScreenShot(overflowHost);

				// Master paints its two measured lines and nothing below them.
				ImageAssert.HasColorInRectangle(masterShot, new Rectangle(0, 0, (int)Math.Ceiling(master.ActualWidth), masterSlice), Microsoft.UI.Colors.Red, tolerance: 16);
				ImageAssert.DoesNotHaveColorInRectangle(masterShot, new Rectangle(0, masterSlice + 3, 200, 300 - masterSlice - 3), Microsoft.UI.Colors.Red, tolerance: 16);

				// Overflow paints its continuation slice: text is present and nothing overdraws below its measured
				// box. A whole-paragraph repaint from line 0 would paint more lines than the overflow measured and
				// spill below its box.
				ImageAssert.HasColorInRectangle(overflowShot, new Rectangle(0, 0, (int)Math.Ceiling(overflow.ActualWidth), overflowSlice), Microsoft.UI.Colors.Red, tolerance: 16);
				ImageAssert.DoesNotHaveColorInRectangle(overflowShot, new Rectangle(0, overflowSlice + 3, 200, 300 - overflowSlice - 3), Microsoft.UI.Colors.Red, tolerance: 16);
			}
			finally
			{
				WindowHelper.WindowContent = null;
			}
		}

		[TestMethod]
		[PlatformSensitive]
		public async Task When_Standalone_LineBreak_Highlight_Targets_Correct_Chars()
		{
			// Content "XXXX" + <LineBreak/> + "Y" => flat "XXXX\nY" (X=0..3, \n=4, Y=5). A standalone <LineBreak/>
			// counts one flat character (matching _text and the node/selection space), but the render index path
			// used to count it as zero, shifting the highlight one character. Highlighting exactly the single 'Y'
			// on line 2 (range [5,1)) must paint the highlight under 'Y'; with the skew the range collapsed to
			// zero width and nothing painted on line 2.
			var highlighter = new TextHighlighter
			{
				Background = new SolidColorBrush(Microsoft.UI.Colors.Yellow),
				Ranges =
				{
					new TextRange { StartIndex = 5, Length = 1 },
				},
			};

			var rtb = new RichTextBlock
			{
				Width = 240,
				FontSize = 40,
				HorizontalAlignment = HorizontalAlignment.Left,
				VerticalAlignment = VerticalAlignment.Top,
				Foreground = new SolidColorBrush(Microsoft.UI.Colors.Black),
			};
			var paragraph = new Paragraph();
			paragraph.Inlines.Add(new Run { Text = "XXXX" });
			paragraph.Inlines.Add(new LineBreak());
			paragraph.Inlines.Add(new Run { Text = "Y" });
			rtb.Blocks.Add(paragraph);
			rtb.TextHighlighters.Add(highlighter);

			var host = new Border
			{
				Width = 260,
				Height = 160,
				Background = new SolidColorBrush(Microsoft.UI.Colors.White),
				Child = rtb,
			};

			try
			{
				WindowHelper.WindowContent = host;
				await WindowHelper.WaitForLoaded(host);
				await WindowHelper.WaitForIdle();

				var full = (int)Math.Ceiling(rtb.ActualHeight);
				var lineBoundary = full / 2;
				Assert.IsTrue(full > 0 && lineBoundary > 0, $"Two-line paragraph should have measurable height (ActualHeight {rtb.ActualHeight})");

				var shot = await UITestHelper.ScreenShot(host);

				// Line 2 (the single 'Y') is highlighted yellow.
				ImageAssert.HasColorInRectangle(shot, new Rectangle(0, lineBoundary + 3, 60, full - lineBoundary - 3), Microsoft.UI.Colors.Yellow, tolerance: 24);

				// Line 1 ("XXXX") is never highlighted.
				ImageAssert.DoesNotHaveColorInRectangle(shot, new Rectangle(0, 0, (int)Math.Ceiling(rtb.ActualWidth), Math.Max(1, lineBoundary - 3)), Microsoft.UI.Colors.Yellow, tolerance: 24);
			}
			finally
			{
				WindowHelper.WindowContent = null;
			}
		}

		[TestMethod]
		[PlatformSensitive]
		[RequiresScaling(1f)]
		public async Task When_CharacterEllipsis_Trims_And_Reports()
		{
			// TextLine.Collapse was a no-op, so trimming never produced an ellipsis and IsTextTrimmed
			// stayed false however narrow the control got.
			var SUT = new RichTextBlock
			{
				Width = 120,
				FontSize = 24,
				TextWrapping = TextWrapping.NoWrap,
				TextTrimming = TextTrimming.CharacterEllipsis,
				HorizontalAlignment = HorizontalAlignment.Left,
				VerticalAlignment = VerticalAlignment.Top,
				Foreground = new SolidColorBrush(Microsoft.UI.Colors.Red),
			};
			var paragraph = new Paragraph();
			paragraph.Inlines.Add(new Run { Text = "aaaaaaaaaaaaaaaaaaaaaaaaaaaaaa" });
			SUT.Blocks.Add(paragraph);

			var host = new Border { Width = 300, Height = 120, Background = new SolidColorBrush(Microsoft.UI.Colors.White), Child = SUT };

			try
			{
				WindowHelper.WindowContent = host;
				await WindowHelper.WaitForLoaded(host);
				await WindowHelper.WaitForIdle();

				Assert.IsTrue(SUT.IsTextTrimmed, "A line too long for the control should report as trimmed");

				var shot = await UITestHelper.ScreenShot(host);

				// Text paints inside the control...
				ImageAssert.HasColorInRectangle(shot, new Rectangle(0, 0, 120, 60), Microsoft.UI.Colors.Red, tolerance: 16);

				// ...and stops there: the collapsed line drops the glyphs that did not fit.
				ImageAssert.DoesNotHaveColorInRectangle(shot, new Rectangle(130, 0, 170, 120), Microsoft.UI.Colors.Red, tolerance: 16);
			}
			finally
			{
				WindowHelper.WindowContent = null;
			}
		}

		[TestMethod]
		[PlatformSensitive]
		[RequiresScaling(1f)]
		[DataRow(false)]
		[DataRow(true)]
		public async Task When_CharacterEllipsis_First_Glyph_Does_Not_Fit(bool narrowerThanEllipsis)
		{
			// Line Services never formats an empty line: with no room left, the collapsed line keeps its first
			// character and the ellipsis, overflowing the control rather than painting the untrimmed line.
			var glyphWidth = await MeasureRunWidth("W", 40);
			var ellipsisWidth = await MeasureRunWidth("…", 40);

			var SUT = new RichTextBlock
			{
				Width = narrowerThanEllipsis ? ellipsisWidth / 2 : ellipsisWidth + glyphWidth / 2,
				FontSize = 40,
				TextWrapping = TextWrapping.NoWrap,
				TextTrimming = TextTrimming.CharacterEllipsis,
				HorizontalAlignment = HorizontalAlignment.Left,
				VerticalAlignment = VerticalAlignment.Top,
				Foreground = new SolidColorBrush(Microsoft.UI.Colors.Red),
			};
			var paragraph = new Paragraph();
			paragraph.Inlines.Add(new Run { Text = "WWWWWWWWWW" });
			SUT.Blocks.Add(paragraph);

			var host = new Border { Width = 400, Height = 80, Background = new SolidColorBrush(Microsoft.UI.Colors.White), Child = SUT };

			try
			{
				WindowHelper.WindowContent = host;
				await WindowHelper.WaitForLoaded(host);
				await WindowHelper.WaitForIdle();

				Assert.IsTrue(SUT.IsTextTrimmed, "A line too long for the control should report as trimmed");

				var shot = await UITestHelper.ScreenShot(host);
				var collapsedEnd = (int)Math.Ceiling(glyphWidth + ellipsisWidth);

				ImageAssert.HasColorInRectangle(shot, new Rectangle(0, 0, collapsedEnd, 80), Microsoft.UI.Colors.Red, tolerance: 16);
				ImageAssert.DoesNotHaveColorInRectangle(shot, new Rectangle(collapsedEnd + 4, 0, 400 - collapsedEnd - 4, 80), Microsoft.UI.Colors.Red, tolerance: 16);
			}
			finally
			{
				WindowHelper.WindowContent = null;
			}
		}

		[TestMethod]
		[RequiresScaling(1f)]
		[DataRow(TextTrimming.CharacterEllipsis)]
		[DataRow(TextTrimming.WordEllipsis)]
		[PlatformSensitive]
		public async Task When_RightToLeft_Control_Trims_Latin_Text(TextTrimming trimming)
		{
			// RichTextBlock detects its reading order from content, so Latin text still ends with the ellipsis on the right.
			await AssertRightToLeftTrimming(trimming, "HHHH HHHH HHHH HHHH HHHH", ellipsisOnLeft: false);
		}

		[TestMethod]
		[RequiresScaling(1f)]
		[DataRow(TextTrimming.CharacterEllipsis)]
		[DataRow(TextTrimming.WordEllipsis)]
		[PlatformCondition(ConditionMode.Include, RuntimeTestPlatforms.Win32 | RuntimeTestPlatforms.WinAppSDK)] // Needs a Hebrew fallback font.
		public async Task When_RightToLeft_Control_Trims_Hebrew_Text(TextTrimming trimming)
		{
			// A right-to-left paragraph keeps its logical start on the right and ends with the ellipsis on the left.
			const string Word = "םםםם"; // Final mem: full-height strokes, no descender.
			await AssertRightToLeftTrimming(trimming, $"{Word} {Word} {Word} {Word} {Word}", ellipsisOnLeft: true);
		}

		private static async Task AssertRightToLeftTrimming(TextTrimming trimming, string text, bool ellipsisOnLeft)
		{
			var SUT = new RichTextBlock
			{
				Width = 200,
				FontSize = 40,
				FlowDirection = FlowDirection.RightToLeft,
				TextWrapping = TextWrapping.NoWrap,
				TextTrimming = trimming,
				HorizontalAlignment = HorizontalAlignment.Left,
				VerticalAlignment = VerticalAlignment.Top,
				Foreground = new SolidColorBrush(Microsoft.UI.Colors.Red),
			};
			var paragraph = new Paragraph();
			paragraph.Inlines.Add(new Run { Text = text });
			SUT.Blocks.Add(paragraph);

			var host = new Border { Width = 400, Height = 80, Background = new SolidColorBrush(Microsoft.UI.Colors.White), Child = SUT };

			try
			{
				WindowHelper.WindowContent = host;
				await WindowHelper.WaitForLoaded(host);
				await WindowHelper.WaitForIdle();

				Assert.IsTrue(SUT.IsTextTrimmed, "A line too long for the control should report as trimmed");

				var shot = await UITestHelper.ScreenShot(host);
				ImageAssert.DoesNotHaveColorInRectangle(shot, new Rectangle(204, 0, 196, 80), Microsoft.UI.Colors.Red, tolerance: 16);

				var ink = ImageAssert.GetColorBounds(shot, Microsoft.UI.Colors.Red, tolerance: 16);
				Assert.IsTrue(ink.Right >= 188, $"The line should sit against the control's right edge, but ink ends at {ink.Right}");

				// The ellipsis is dots on the baseline, so the end of the line holding it has no ink in the upper half.
				var upperHalf = (int)(ink.Height / 2);
				var leftStrip = new Rectangle((int)ink.Left, (int)ink.Top, 4, upperHalf);
				var rightStrip = new Rectangle((int)ink.Right - 3, (int)ink.Top, 4, upperHalf);
				var (ellipsisStrip, letterStrip) = ellipsisOnLeft ? (leftStrip, rightStrip) : (rightStrip, leftStrip);

				ImageAssert.DoesNotHaveColorInRectangle(shot, ellipsisStrip, Microsoft.UI.Colors.Red, tolerance: 16);
				ImageAssert.HasColorInRectangle(shot, letterStrip, Microsoft.UI.Colors.Red, tolerance: 16);
			}
			finally
			{
				WindowHelper.WindowContent = null;
			}
		}

		private static async Task<double> MeasureRunWidth(string text, double fontSize)
		{
			var probe = new RichTextBlock { FontSize = fontSize, TextWrapping = TextWrapping.NoWrap, HorizontalAlignment = HorizontalAlignment.Left };
			var paragraph = new Paragraph();
			paragraph.Inlines.Add(new Run { Text = text });
			probe.Blocks.Add(paragraph);

			await UITestHelper.Load(probe);

			return probe.ActualWidth;
		}

		[TestMethod]
		[PlatformSensitive]
		[RequiresScaling(1f)]
		public async Task When_Overflow_Continues_Mid_Paragraph()
		{
			// A paragraph split across a page break: the overflow hosts the continuation, so its first
			// line must not be the master's first line repainted.
			var master = new RichTextBlock
			{
				Width = 90,
				MaxLines = 2,
				FontSize = 24,
				TextWrapping = TextWrapping.Wrap,
				HorizontalAlignment = HorizontalAlignment.Left,
				VerticalAlignment = VerticalAlignment.Top,
				Foreground = new SolidColorBrush(Microsoft.UI.Colors.Red),
			};
			var paragraph = new Paragraph();
			// Every line must look different, or identical pixels would prove nothing.
			paragraph.Inlines.Add(new Run { Text = "AA BB CC DD EE FF GG HH" });
			master.Blocks.Add(paragraph);

			var overflow = new RichTextBlockOverflow
			{
				Width = 90,
				HorizontalAlignment = HorizontalAlignment.Left,
				VerticalAlignment = VerticalAlignment.Top,
			};
			master.OverflowContentTarget = overflow;

			var masterHost = new Border { Width = 120, Height = 200, Background = new SolidColorBrush(Microsoft.UI.Colors.White), Child = master };
			var overflowHost = new Border { Width = 120, Height = 200, Background = new SolidColorBrush(Microsoft.UI.Colors.White), Child = overflow };

			var root = new StackPanel { Orientation = Orientation.Horizontal };
			root.Children.Add(masterHost);
			root.Children.Add(overflowHost);

			try
			{
				WindowHelper.WindowContent = root;
				await WindowHelper.WaitForLoaded(root);
				await WindowHelper.WaitForIdle();

				Assert.IsTrue(master.HasOverflowContent, "Master should overflow");

				var masterShot = await UITestHelper.ScreenShot(masterHost);
				var overflowShot = await UITestHelper.ScreenShot(overflowHost);
				await masterShot.Populate();
				await overflowShot.Populate();

				// Compare the first text line of each. Repainting from line 0 makes them identical.
				var identical = 0;
				var compared = 0;
				for (var y = 0; y < 30; y++)
				{
					for (var x = 0; x < 90; x++)
					{
						compared++;
						if (masterShot.GetPixel(x, y) == overflowShot.GetPixel(x, y))
						{
							identical++;
						}
					}
				}

				Assert.IsTrue(
					identical < compared,
					$"The overflow's first line should be the continuation, not the master's first line repainted ({identical}/{compared} pixels identical)");
			}
			finally
			{
				WindowHelper.WindowContent = null;
			}
		}

		[TestMethod]
		[PlatformSensitive]
		[RequiresScaling(1f)]
		[DataRow("fill")]
		[DataRow("strikethrough")]
		[DataRow("underline")]
		public async Task When_Paragraphs_Overlap_Then_Each_Layer_Draws_In_WinUI_Order(string layer)
		{
			// A tight line height makes the red descenders of the paragraph above reach into the lines of the black paragraph
			// below. WinUI draws the selection and the highlights over the whole page first, then each paragraph's lines
			// (underline, strikethrough), glyphs and images, paragraph by paragraph. So the fill of the paragraph below is under
			// the descenders above, and its decorations are over them.
			var (aboveSize, belowSize) = layer == "underline" ? (100, 10) : (40, 40);
			var text = new RichTextBlock
			{
				Width = 320,
				FontSize = belowSize,
				LineStackingStrategy = LineStackingStrategy.BlockLineHeight,
				LineHeight = 16,
				VerticalAlignment = VerticalAlignment.Top,
				Foreground = new SolidColorBrush(Microsoft.UI.Colors.Red),
				SelectionHighlightColor = new SolidColorBrush(Microsoft.UI.Colors.Blue),
			};
			var above = new Paragraph();
			above.Inlines.Add(new Run { Text = layer == "underline" ? "gjpq" : "gjpqy gjpq", FontSize = aboveSize });
			var below = new Paragraph();
			below.Inlines.Add(new Run
			{
				Text = layer == "underline" ? new string('x', 40) : "xxxxxxxxxxxxxx",
				FontSize = belowSize,
				Foreground = new SolidColorBrush(Microsoft.UI.Colors.Black),
				TextDecorations = layer switch
				{
					"strikethrough" => Windows.UI.Text.TextDecorations.Strikethrough,
					"underline" => Windows.UI.Text.TextDecorations.Underline,
					_ => Windows.UI.Text.TextDecorations.None,
				},
			});
			text.Blocks.Add(above);
			text.Blocks.Add(below);
			var host = new Border { Width = 340, Height = 120, Background = new SolidColorBrush(Microsoft.UI.Colors.White), Child = text };

			try
			{
				WindowHelper.WindowContent = host;
				await WindowHelper.WaitForLoaded(host);
				if (layer == "fill")
				{
					text.Focus(FocusState.Programmatic);
					text.Select(below.ContentStart!, below.ContentEnd!);
				}
				await WindowHelper.WaitForIdle();

				var shot = await UITestHelper.ScreenShot(host);
				bool IsRed(Windows.UI.Color pixel) => pixel.R > 200 && pixel.G < 60 && pixel.B < 60;
				bool IsBlue(Windows.UI.Color pixel) => pixel.B > 200 && pixel.R < 60 && pixel.G < 60;
				// A decoration's line is thin: any pixel that isn't white or red is its ink.
				bool IsDecoration(Windows.UI.Color pixel) => pixel.R < 220 && pixel.G < 220 && pixel.B < 220 && !IsRed(pixel);

				// The rows the layer covers from end to end (the selection's fill, or the decoration's line, red included where
				// the descenders are over it), and the red inside them.
				var (rows, red, redNearby) = (0, 0, 0);
				for (var y = 1; y < shot.Height - 1; y++)
				{
					var (left, right, covered) = (-1, -1, 0);
					for (var x = 0; x < shot.Width; x++)
					{
						var pixel = shot.GetPixel(x, y);
						var isLayer = layer == "fill" ? IsBlue(pixel) : IsDecoration(pixel);
						if (isLayer)
						{
							(left, right) = (left < 0 ? x : left, x);
						}
					}
					for (var x = Math.Max(0, left); x <= right; x++)
					{
						var pixel = shot.GetPixel(x, y);
						covered += (layer == "fill" ? IsBlue(pixel) : IsDecoration(pixel)) || IsRed(pixel) ? 1 : 0;
					}
					// A decoration's row is all its color (or red over it); a fill's row also has the selected glyphs.
					if (right - left < 100 || (layer != "fill" && covered < (right - left + 1) * 9 / 10))
					{
						continue;
					}

					rows++;
					for (var x = left; x <= right; x++)
					{
						red += IsRed(shot.GetPixel(x, y)) ? 1 : 0;
						redNearby += IsRed(shot.GetPixel(x, y - 1)) || IsRed(shot.GetPixel(x, y + 1)) ? 1 : 0;
					}
				}

				Assert.IsGreaterThan(0, rows, $"The {layer} of the paragraph below is drawn across its text.");
				if (layer == "fill")
				{
					Assert.IsGreaterThan(0, red, $"The descenders of the paragraph above draw over the fill ({rows} rows).");
				}
				else
				{
					Assert.IsGreaterThan(0, redNearby, $"The descenders of the paragraph above reach the {layer} ({rows} rows).");
					Assert.AreEqual(0, red, $"The {layer} of the paragraph below draws over the descenders above ({rows} rows).");
				}
			}
			finally
			{
				WindowHelper.WindowContent = null;
			}
		}
	}
}
