#nullable enable

using System;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Documents;
using Microsoft.UI.Xaml.Documents.TextFormatting;
using Microsoft.UI.Xaml.Media;
using Uno.UI.Composition.Drawing;
using Uno.UI.RuntimeTests.Helpers;
using Windows.UI.Text;
using static Private.Infrastructure.TestServices;

namespace Uno.UI.RuntimeTests.Tests.Windows_UI_Xaml_Controls;

// Colour emoji in the browser come from a fallback font fetched on first use. The text is drawn in pure blue on white, so a
// monochrome glyph (or a missing-glyph box) only has pixels between the two, and any other pixel comes from a colour glyph
// (U+1F440 EYES is mostly black and white). Never exact colours or positions, which depend on the font's version.
[TestClass]
[RunsOnUIThread]
[PlatformCondition(ConditionMode.Include, RuntimeTestPlatforms.SkiaWasm)]
public class Given_EmojiRendering
{
	private const double FontSize = 32;
	private const int ColorPixelThreshold = 40;
	private const int RenderTimeoutMs = 3000;
	private static readonly Windows.UI.Color TextColor = Microsoft.UI.Colors.Blue;

	public enum Host
	{
		TextBlock,
		TextBlockRtl,
		Button,
		MenuFlyoutItem,
		TextBox,
	}

	/// <summary>
	/// Named rather than passed literally: a test name travels through the test-results XML, which can't carry an unpaired
	/// surrogate.
	/// </summary>
	public enum SurrogateSample
	{
		LoneHighAtEnd,
		LoneLowAtStart,
		PairSplitAcrossRuns,
	}

	[TestMethod]
	[DataRow("\U0001F44D", DisplayName = "thumbs up")]
	[DataRow("\U0001F440", DisplayName = "eyes")]
	[DataRow("\U0001F355", DisplayName = "pizza")]
	[DataRow("\U0001F600", DisplayName = "grinning face")]
	[DataRow("\u2764\uFE0F", DisplayName = "heart + FE0F")]
	[DataRow("\u270F\uFE0F", DisplayName = "pencil + FE0F")]
	[DataRow("\U0001F5D1\uFE0F", DisplayName = "wastebasket + FE0F")]
	[DataRow("\U0001F44D\U0001F3FD", DisplayName = "thumbs up, medium skin tone")]
	[DataRow("\U0001F468\u200D\U0001F469\u200D\U0001F467", DisplayName = "family ZWJ sequence")]
	[DataRow("\U0001F1E8\U0001F1E6", DisplayName = "flag of Canada")]
	[DataRow("1\uFE0F\u20E3", DisplayName = "keycap 1")]
	[DataRow("\U0001F600\uFE0E", DisplayName = "grinning face + FE0E, which no text font has")]
	[DataRow("\U0001F44D 3", DisplayName = "thumbs up 3")]
	[DataRow("\U0001F440 Eyes", DisplayName = "eyes label")]
	[DataRow("\u270F\uFE0F Edit", DisplayName = "pencil label")]
	[DataRow("\U0001F5D1\uFE0F Delete", DisplayName = "wastebasket label")]
	[DataRow("abc \U0001F600 def", DisplayName = "between Latin words")]
	[DataRow("\u05E9\u05DC\u05D5\u05DD \U0001F600 \u05E2\u05D5\u05DC\u05DD", DisplayName = "between Hebrew words")]
	[DataRow("\u0645\u0631\u062D\u0628\u0627 \U0001F600 \u0639\u0627\u0644\u0645", DisplayName = "between Arabic words")]
	public async Task When_Emoji_Then_Rendered_In_Color(string text)
	{
		await LoadEmojiFont();
		foreach (var host in Enum.GetValues<Host>())
		{
			var colorPixels = await WaitForColorPixels(host, text, expectColor: true);
			Assert.IsGreaterThan(ColorPixelThreshold, colorPixels, $"{host}: '{Describe(text)}' should render colour pixels.");
		}
	}

	[TestMethod]
	[DataRow("\u2764", DisplayName = "heart")]
	[DataRow("\u270F", DisplayName = "pencil")]
	[DataRow("\u26A0", DisplayName = "warning sign")]
	[DataRow("\u25B6", DisplayName = "play button")]
	[DataRow("\U0001F5D1", DisplayName = "wastebasket")]
	[DataRow("\u27A4", DisplayName = "arrowhead")]
	[DataRow("\u25B2", DisplayName = "up triangle")]
	[DataRow("\u25BC", DisplayName = "down triangle")]
	[DataRow("\u266B", DisplayName = "beamed eighth notes")]
	[DataRow("\u2764\uFE0E", DisplayName = "heart + FE0E")]
	[DataRow("\u2615\uFE0E", DisplayName = "hot beverage + FE0E")]
	[DataRow("\u2648\uFE0E", DisplayName = "Aries + FE0E")]
	public async Task When_Text_Presentation_Then_Not_Color(string text)
	{
		// Load the colour font first, so a monochrome result can't come from it not being there yet.
		await LoadEmojiFont();

		// A text font that has the symbol, rather than a missing-glyph box, which would pass the pixel check too.
		var codepoint = char.ConvertToUtf32(text, 0);
		var textFont = text.EndsWith('\uFE0E')
			? await FontDetailsCache.GetTextPresentationFontForCodepoint(codepoint, (float)FontSize, new FontWeight(400), FontStretch.Normal, FontStyle.Normal)
			: await FontDetailsCache.GetFontForCodepoint(codepoint, (float)FontSize, new FontWeight(400), FontStretch.Normal, FontStyle.Normal);
		Assert.IsNotNull(textFont, $"No font for U+{codepoint:X4}.");
		Assert.AreNotEqual(EmojiFallbackData.FontFamily, textFont.FontHandle.FamilyName, $"U+{codepoint:X4} should get a text font.");
		Assert.IsTrue(textFont.FontHandle.ContainsGlyph(codepoint));

		foreach (var host in new[] { Host.TextBlock, Host.Button })
		{
			var colorPixels = await WaitForColorPixels(host, text, expectColor: false);
			Assert.IsLessThan(ColorPixelThreshold / 4, colorPixels, $"{host}: '{Describe(text)}' should stay monochrome text.");
		}
	}

	[TestMethod]
	[DataRow("\U0001F468\u200D\U0001F469\u200D\U0001F467", DisplayName = "family ZWJ sequence")]
	[DataRow("\U0001F44D\U0001F3FD", DisplayName = "thumbs up, medium skin tone")]
	[DataRow("1\uFE0F\u20E3", DisplayName = "keycap 1")]
	public async Task When_Emoji_Sequence_Then_Laid_Out_As_One_Glyph(string sequence)
	{
		// Split into several shaping runs, a sequence would draw its parts side by side.
		await LoadEmojiFont();
		var single = new TextBlock { Text = "\U0001F600", FontSize = FontSize };
		var whole = new TextBlock { Text = sequence, FontSize = FontSize };
		try
		{
			await UITestHelper.Load(new StackPanel { Children = { single, whole } });
			await UITestHelper.WaitFor(
				() => single.ActualWidth > 0 && whole.ActualWidth < single.ActualWidth * 1.5,
				RenderTimeoutMs,
				$"'{Describe(sequence)}' is {whole.ActualWidth} wide, one emoji {single.ActualWidth}.");
		}
		finally
		{
			WindowHelper.WindowContent = null;
		}
	}

	[TestMethod]
	public async Task When_FontFamily_Names_The_Emoji_Font_Then_Emoji_Render_In_Color()
	{
		// Naming the family must not keep it from loading as the fallback later in the session.
		var named = new TextBlock { Text = "abc", FontFamily = new FontFamily(EmojiFallbackData.FontFamily), FontSize = FontSize };
		await UITestHelper.Load(named);
		WindowHelper.WindowContent = null;

		await LoadEmojiFont();
		Assert.IsGreaterThan(ColorPixelThreshold, await WaitForColorPixels(Host.TextBlock, "\U0001F600", expectColor: true));
	}

	[TestMethod]
	[DataRow(SurrogateSample.LoneHighAtEnd)]
	[DataRow(SurrogateSample.LoneLowAtStart)]
	[DataRow(SurrogateSample.PairSplitAcrossRuns)]
	public async Task When_Emoji_Next_To_Lone_Surrogate_Then_Laid_Out(SurrogateSample sample)
	{
		// Typing or an IME commit can leave half a surrogate pair in the text for a moment; an inline boundary can split one.
		await LoadEmojiFont();
		var textBlock = new TextBlock { FontSize = FontSize, Foreground = new SolidColorBrush(TextColor) };
		switch (sample)
		{
			case SurrogateSample.LoneHighAtEnd:
				textBlock.Text = "\U0001F600 \uD83D";
				break;
			case SurrogateSample.LoneLowAtStart:
				textBlock.Text = "\uDE00 \U0001F600";
				break;
			default:
				textBlock.Inlines.Add(new Run { Text = "\U0001F600 \uD83D" });
				textBlock.Inlines.Add(new Run { Text = "\uDE00 \U0001F44D" });
				break;
		}

		var root = new StackPanel { Background = new SolidColorBrush(Microsoft.UI.Colors.White), Padding = new Thickness(8), Children = { textBlock } };
		try
		{
			await UITestHelper.Load(root);
			var colorPixels = 0;
			for (var start = Environment.TickCount64; colorPixels <= ColorPixelThreshold && Environment.TickCount64 - start < RenderTimeoutMs;)
			{
				await WindowHelper.WaitForIdle();
				colorPixels = CountColorPixels(await UITestHelper.ScreenShot(textBlock));
			}

			Assert.IsGreaterThan(ColorPixelThreshold, colorPixels, "The whole emoji next to the lone surrogate should render in colour.");
		}
		finally
		{
			WindowHelper.WindowContent = null;
		}
	}

	// The first emoji fetches the font; once it is there, text that uses it renders within a few frames.
	private static async Task LoadEmojiFont()
	{
		var font = await FontDetailsCache.GetFontForCodepoint(0x1F600, (float)FontSize, new FontWeight(400), FontStretch.Normal, FontStyle.Normal);
		Assert.IsNotNull(font, "The colour emoji font should load.");
	}

	private static string Describe(string text)
		=> string.Join(" ", text.EnumerateRunes().Select(r => $"U+{r.Value:X4}"));

	// Colour pixels in the element beyond those of the same element showing plain text (a focus or accent border).
	private static async Task<int> WaitForColorPixels(Host host, string text, bool expectColor)
	{
		var baseline = await Render(host, "A", static _ => Task.CompletedTask);
		var result = 0;
		await Render(host, text, async element =>
		{
			var start = Environment.TickCount64;
			var timeout = expectColor ? RenderTimeoutMs : 1000;
			while (true)
			{
				result = CountColorPixels(await UITestHelper.ScreenShot(element)) - baseline;
				if ((expectColor && result > ColorPixelThreshold) || Environment.TickCount64 - start > timeout)
				{
					return;
				}

				await Task.Delay(200);
				await WindowHelper.WaitForIdle();
			}
		});
		return result;
	}

	private static async Task<int> Render(Host host, string text, Func<FrameworkElement, Task> measure)
	{
		var root = new StackPanel { Background = new SolidColorBrush(Microsoft.UI.Colors.White), Padding = new Thickness(8) };
		FrameworkElement element;
		MenuFlyout? flyout = null;
		switch (host)
		{
			case Host.Button:
				element = new Button { Content = text, FontSize = FontSize, Foreground = new SolidColorBrush(TextColor) };
				root.Children.Add(element);
				break;
			case Host.TextBox:
				element = new TextBox { Text = text, FontSize = FontSize, MinWidth = 200, Foreground = new SolidColorBrush(TextColor) };
				root.Children.Add(element);
				break;
			case Host.MenuFlyoutItem:
				element = new MenuFlyoutItem { Text = text, FontSize = FontSize, Foreground = new SolidColorBrush(TextColor) };
				flyout = new MenuFlyout { Items = { (MenuFlyoutItem)element } };
				root.Children.Add(new Button { Content = "Open", Flyout = flyout });
				break;
			default:
				element = new TextBlock
				{
					Text = text,
					FontSize = FontSize,
					Foreground = new SolidColorBrush(TextColor),
					FlowDirection = host is Host.TextBlockRtl ? FlowDirection.RightToLeft : FlowDirection.LeftToRight,
				};
				root.Children.Add(element);
				break;
		}

		try
		{
			await UITestHelper.Load(root);
			if (flyout is not null)
			{
				flyout.ShowAt(root.Children[0] as FrameworkElement);
				await WindowHelper.WaitFor(() => element.IsLoaded && element.ActualWidth > 0);
				await WindowHelper.WaitForIdle();
			}

			await measure(element);
			return CountColorPixels(await UITestHelper.ScreenShot(element));
		}
		finally
		{
			flyout?.Hide();
			WindowHelper.WindowContent = null;
			await WindowHelper.WaitForIdle();
		}
	}

	private static int CountColorPixels(RawBitmap bitmap)
	{
		var count = 0;
		for (var y = 0; y < bitmap.Height; y++)
		{
			for (var x = 0; x < bitmap.Width; x++)
			{
				// Blue over white keeps B at 255 and R equal to G.
				var pixel = bitmap.GetPixel(x, y);
				if (pixel.A > 200 && (pixel.B < 230 || Math.Abs(pixel.R - pixel.G) > 40))
				{
					count++;
				}
			}
		}

		return count;
	}
}
