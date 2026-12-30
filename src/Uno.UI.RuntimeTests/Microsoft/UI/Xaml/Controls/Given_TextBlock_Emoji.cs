using System;
using System.Threading.Tasks;
using Microsoft.UI;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Uno.UI.RuntimeTests.Helpers;
#if __SKIA__
using Microsoft.UI.Text;
using Uno.Disposables;
using Uno.UI;
using Uno.UI.Xaml.Media;
using Windows.UI.Text;
#endif

namespace Uno.UI.RuntimeTests.Tests.Windows_UI_Xaml_Controls;

// Linux and the browser have no color emoji font to count on.
[TestClass]
[PlatformSensitive]
[RunsOnUIThread]
[PlatformCondition(ConditionMode.Exclude, RuntimeTestPlatforms.X11 | RuntimeTestPlatforms.FrameBuffer | RuntimeTestPlatforms.Wayland | RuntimeTestPlatforms.Wasm)]
public class Given_TextBlock_Emoji
{
	[TestMethod]
	[GitHubWorkItem("https://github.com/unoplatform/uno/issues/27878")]
	[DataRow("\u2639\uFE0F", DisplayName = "Frowning face")]
	[DataRow("\u2702\uFE0F", DisplayName = "Scissors")]
	public async Task When_Emoji_Presentation_Is_Requested_Then_It_Draws_In_Color(string text)
		=> Assert.IsTrue(await HasColorPixels(text), "The emoji should draw with a color font.");

	// Native WinUI draws these without color in its default font.
	[TestMethod]
	[GitHubWorkItem("https://github.com/unoplatform/uno/issues/27878")]
	[PlatformCondition(ConditionMode.Exclude, RuntimeTestPlatforms.WinAppSDK)]
	[DataRow("\u203C\uFE0F", DisplayName = "Double exclamation mark")]
	[DataRow("#\uFE0F\u20E3", DisplayName = "Keycap")]
	public Task When_Emoji_Presentation_Is_Requested_Unlike_WinUI_Then_It_Draws_In_Color(string text)
		=> When_Emoji_Presentation_Is_Requested_Then_It_Draws_In_Color(text);

	// Characters the default font has, so no font fallback is involved.
	[TestMethod]
	[GitHubWorkItem("https://github.com/unoplatform/uno/issues/27878")]
	[DataRow("\u00A9", DisplayName = "Copyright")]
	[DataRow("#", DisplayName = "Number sign")]
	[DataRow("1", DisplayName = "Digit")]
	public async Task When_Emoji_Presentation_Is_Not_Requested_Then_It_Draws_In_Text_Color(string text)
		=> Assert.IsFalse(await HasColorPixels(text), "Text presentation should draw in the foreground color.");

	[TestMethod]
	[GitHubWorkItem("https://github.com/unoplatform/uno/issues/27878")]
	[DataRow("\u2699\uFE0F", DisplayName = "Gear")]
	[DataRow("\U0001F441\uFE0F\u200D\U0001F5E8\uFE0F", DisplayName = "Eye in speech bubble")]
	[DataRow("\U0001F3F3\uFE0F\u200D\U0001F308", DisplayName = "Rainbow flag")]
	[DataRow("\U0001F3F4\u200D\u2620\uFE0F", DisplayName = "Pirate flag")]
	[DataRow("\U0001F468\u200D\U0001F469\u200D\U0001F467", DisplayName = "Family")]
	public async Task When_Emoji_Sequence_Then_It_Draws_As_One_Glyph(string text)
	{
		var face = CreateTextBlock("\U0001F600");
		var sequence = CreateTextBlock(text);
		using var resetContent = UITestHelper.ResetWindowContent();
		await UITestHelper.Load(new StackPanel { Children = { face, sequence } });

		Assert.AreEqual(face.ActualWidth, sequence.ActualWidth, face.ActualWidth * 0.2, "The sequence should be as wide as a single emoji.");
	}

	// Native WinUI doesn't draw these as one emoji in its default font.
	[TestMethod]
	[GitHubWorkItem("https://github.com/unoplatform/uno/issues/27878")]
	[PlatformCondition(ConditionMode.Exclude, RuntimeTestPlatforms.WinAppSDK)]
	[DataRow("\u00A9\uFE0F", DisplayName = "Copyright")]
	[DataRow("#\uFE0F\u20E3", DisplayName = "Keycap number sign")]
	[DataRow("1\uFE0F\u20E3", DisplayName = "Keycap digit")]
	public Task When_Emoji_Sequence_Unlike_WinUI_Then_It_Draws_As_One_Glyph(string text)
		=> When_Emoji_Sequence_Then_It_Draws_As_One_Glyph(text);

	// A color font with one glyph, 80 px wide here, for each of these sequences, so that the result doesn't depend on
	// the emoji font of the system, which may not have them (Windows Server 2022's doesn't).
	[TestMethod]
	[GitHubWorkItem("https://github.com/unoplatform/uno/issues/27878")]
	[PlatformCondition(ConditionMode.Exclude, RuntimeTestPlatforms.WinAppSDK)]
	[DataRow("#\u20E3", DisplayName = "Keycap number sign, unqualified")]
	[DataRow("1\u20E3", DisplayName = "Keycap digit, unqualified")]
	[DataRow("\u2764\u200D\U0001F525", DisplayName = "Heart on fire, unqualified")]
	public async Task When_Unqualified_Sequence_Then_The_Font_Joins_It(string text)
	{
#if __SKIA__
		using var restoreSymbolsFont = await UseSymbolsFont("ms-appx:///Uno.UI.RuntimeTests/Assets/Fonts/emoji-ligatures.ttf");

		var sequence = CreateTextBlock(text);
		using var resetContent = UITestHelper.ResetWindowContent();
		await UITestHelper.Load(sequence);

		Assert.AreEqual(80, sequence.ActualWidth, 0.5, "The sequence should be drawn with its single glyph.");
#endif
	}

	// Some fonts draw this one narrower than other emoji, so the width it has to reach is lower.
	[TestMethod]
	[GitHubWorkItem("https://github.com/unoplatform/uno/issues/27878")]
	[PlatformCondition(ConditionMode.Exclude, RuntimeTestPlatforms.WinAppSDK)]
	public async Task When_Skin_Tone_Follows_A_Text_Presentation_Base_Then_It_Draws_As_One_Glyph()
	{
		var face = CreateTextBlock("\U0001F600");
		var sequence = CreateTextBlock("\u261D\U0001F3FD");
		using var resetContent = UITestHelper.ResetWindowContent();
		await UITestHelper.Load(new StackPanel { Children = { face, sequence } });

		Assert.IsTrue(
			sequence.ActualWidth > face.ActualWidth * 0.5 && sequence.ActualWidth < face.ActualWidth * 1.2,
			$"The sequence is {sequence.ActualWidth} wide, a single emoji {face.ActualWidth}.");
	}

	[TestMethod]
	[GitHubWorkItem("https://github.com/unoplatform/uno/issues/27878")]
	[PlatformCondition(ConditionMode.Exclude, RuntimeTestPlatforms.WinAppSDK)]
	public async Task When_Symbols_Font_Is_A_Color_Font_Then_It_Draws_The_Emoji_It_Covers()
	{
#if __SKIA__
		// A color font whose © glyph is not as wide as an emoji.
		const string uri = Windows_UI_Xaml_Media.Given_SkiaColrOutlineSource.ColrFontUri;
		using var restoreSymbolsFont = await UseSymbolsFont(uri);

		var expected = CreateTextBlock("\u00A9");
		expected.FontFamily = new FontFamily(uri);
		var actual = CreateTextBlock("\u00A9\uFE0F");
		using var resetContent = UITestHelper.ResetWindowContent();
		await UITestHelper.Load(new StackPanel { Children = { expected, actual } });

		Assert.AreEqual(expected.ActualWidth, actual.ActualWidth, 0.5, "The symbols font should draw the emoji.");
#endif
	}

#if __SKIA__
	private static async Task<IDisposable> UseSymbolsFont(string uri)
	{
		Assert.IsTrue(await FontFamilyHelper.PreloadAsync(new FontFamily(uri), FontWeights.Normal, FontStretch.Normal, FontStyle.Normal), $"{uri} failed to load.");

		var previous = FeatureConfiguration.Font.SymbolsFont;
		FeatureConfiguration.Font.SymbolsFont = uri;
		return Disposable.Create(() => FeatureConfiguration.Font.SymbolsFont = previous);
	}
#endif

	private static async Task<bool> HasColorPixels(string text)
	{
		var host = new Border
		{
			Background = new SolidColorBrush(Colors.White),
			Child = CreateTextBlock(text),
		};
		using var resetContent = UITestHelper.ResetWindowContent();
		await UITestHelper.Load(host);
		var screenshot = await UITestHelper.ScreenShot(host);

		for (var x = 0; x < screenshot.Width; x++)
		{
			for (var y = 0; y < screenshot.Height; y++)
			{
				var pixel = screenshot.GetPixel(x, y);
				if (Math.Max(pixel.R, Math.Max(pixel.G, pixel.B)) - Math.Min(pixel.R, Math.Min(pixel.G, pixel.B)) > 40)
				{
					return true;
				}
			}
		}

		return false;
	}

	private static TextBlock CreateTextBlock(string text) => new()
	{
		Text = text,
		FontSize = 40,
		Foreground = new SolidColorBrush(Colors.Black),
		HorizontalAlignment = HorizontalAlignment.Left,
		UseLayoutRounding = false,
	};
}
