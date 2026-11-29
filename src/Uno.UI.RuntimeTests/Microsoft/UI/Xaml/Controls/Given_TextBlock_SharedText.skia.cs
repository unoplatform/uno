#nullable enable

using System;
using System.Threading.Tasks;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Uno.UI.RuntimeTests.Helpers;
using static Private.Infrastructure.TestServices;

namespace Uno.UI.RuntimeTests.Tests.Windows_UI_Xaml_Controls;

[TestClass]
[RunsOnUIThread]
public class Given_TextBlock_SharedText
{
	[TestMethod]
	[PlatformSensitive]
	public async Task When_SelectionHighlightColor_Null_And_Selection_Rendered()
	{
		var textBlock = new TextBlock
		{
			Text = "Hello world",
			FontSize = 24,
			Foreground = new SolidColorBrush(Microsoft.UI.Colors.Red),
			IsTextSelectionEnabled = true,
			SelectionHighlightColor = null!,
		};

		try
		{
			var host = new Border { Width = 200, Height = 50, Background = new SolidColorBrush(Microsoft.UI.Colors.White), Child = textBlock };
			await UITestHelper.Load(host);
			Assert.IsTrue(textBlock.Focus(FocusState.Programmatic));
			textBlock.Selection = new TextBlock.Range(0, 1);
			await WindowHelper.WaitForIdle();

			// A throwing Draw aborts the render pass, leaving nothing on screen.
			var screenshot = await UITestHelper.ScreenShot(host);
			Assert.AreEqual(200, screenshot.Width, "The render pass must complete.");
			ImageAssert.HasColorInRectangle(
				screenshot,
				new System.Drawing.Rectangle(0, 0, 200, 50),
				Microsoft.UI.Colors.Red,
				tolerance: 40);

			// WinUI (CTextBlock::UpdateSelectionHighlightColor) falls back to the default selection color.
			ImageAssert.HasColorInRectangle(
				screenshot,
				new System.Drawing.Rectangle(0, 0, 8, 30),
				Uno.UI.Xaml.Media.DefaultBrushes.SelectionHighlightColor.Color,
				tolerance: 10);
		}
		finally
		{
			WindowHelper.WindowContent = null;
		}
	}

	[TestMethod]
	[PlatformSensitive]
	[DataRow("LeftToRight")]
	[DataRow("RightToLeft")]
	[DataRow("Bidi")]
	public async Task When_Translucent_Highlight_Has_No_Seams_Within_A_Line(string kind)
	{
		// The clusters' fill rectangles overlap by a pixel, so a translucent fill drawn cluster by cluster is darker where
		// they meet. Drawn per line, merged in visual order, it is one even rectangle.
		var (text, flow) = kind switch
		{
			"LeftToRight" => ("abcdefghijklmnop", FlowDirection.LeftToRight),
			"RightToLeft" => ("\u05D0\u05D1\u05D2\u05D3\u05D4\u05D5\u05D6\u05D7\u05D8\u05D9", FlowDirection.RightToLeft),
			_ => ("abcde \u05D0\u05D1\u05D2\u05D3\u05D4 fghij", FlowDirection.LeftToRight),
		};
		var transparent = new SolidColorBrush(Microsoft.UI.Colors.Transparent);
		var textBlock = new TextBlock
		{
			Text = text,
			FontSize = 24,
			Foreground = transparent,
			FlowDirection = flow,
			HorizontalAlignment = HorizontalAlignment.Left,
			VerticalAlignment = VerticalAlignment.Top,
		};
		textBlock.TextHighlighters.Add(new Microsoft.UI.Xaml.Documents.TextHighlighter
		{
			Background = new SolidColorBrush(Windows.UI.Color.FromArgb(0x80, 0xFF, 0, 0)),
			Foreground = transparent,
			Ranges = { new Microsoft.UI.Xaml.Documents.TextRange { StartIndex = 0, Length = text.Length } },
		});

		try
		{
			var host = new Border { Width = 400, Height = 60, Background = new SolidColorBrush(Microsoft.UI.Colors.White), Child = textBlock };
			await UITestHelper.Load(host);
			var box = textBlock.ParsedText.GetVisualLine(0).Bounds;
			var y = (int)(box.Top + box.Height / 2);

			var screenshot = await UITestHelper.ScreenShot(host);
			var white = Microsoft.UI.Colors.White;
			int first = -1, last = -1;
			for (var x = 0; x < screenshot.Width; x++)
			{
				if (screenshot.GetPixel(x, y) != white)
				{
					first = first < 0 ? x : first;
					last = x;
				}
			}
			Assert.IsGreaterThan(50, last - first, "The highlight is drawn.");

			var expected = screenshot.GetPixel((first + last) / 2, y);
			for (var x = first + 2; x <= last - 2; x++)
			{
				ImageAssert.HasColorAt(screenshot, x, y, expected, tolerance: 2);
			}
		}
		finally
		{
			WindowHelper.WindowContent = null;
		}
	}

	[TestMethod]
	public async Task When_CharacterSpacing_Combining_Mark_Gets_Spacing_Once()
	{
		// U+0301 on 'x' has no precomposed form, so the cluster keeps two glyphs.
		var withMark = await GetSpacingDelta("x\u0301y");
		var withoutMark = await GetSpacingDelta("xy");

		Assert.AreEqual(withoutMark, withMark, 0.5, "A combining mark must not add its own character spacing.");
	}

	private static async Task<double> GetSpacingDelta(string text)
	{
		var spaced = new TextBlock { Text = text, FontSize = 20, CharacterSpacing = 1000 };
		var plain = new TextBlock { Text = text, FontSize = 20 };
		try
		{
			await UITestHelper.Load(new StackPanel { HorizontalAlignment = HorizontalAlignment.Left, Children = { spaced, plain } });
			return spaced.DesiredSize.Width - plain.DesiredSize.Width;
		}
		finally
		{
			WindowHelper.WindowContent = null;
		}
	}
}
