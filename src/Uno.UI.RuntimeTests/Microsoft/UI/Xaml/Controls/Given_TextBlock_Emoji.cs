using System;
using System.Threading.Tasks;
using Microsoft.UI;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Uno.UI.RuntimeTests.Helpers;

namespace Uno.UI.RuntimeTests.Tests.Windows_UI_Xaml_Controls;

// These draw with the color emoji font of the system, which Linux and the browser don't have for certain. See
// Given_TextBlock_EmojiFonts for the tests that bring their own fonts.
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
