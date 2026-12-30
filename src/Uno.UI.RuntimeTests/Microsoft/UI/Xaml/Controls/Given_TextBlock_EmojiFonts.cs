using System;
using System.Threading.Tasks;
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

// Which font an emoji gets, and that it joins the sequence. The fonts that matter are bundled ones, so this runs on every
// target, with or without a color emoji font installed (see Given_TextBlock_Emoji for the ones that need it).
[TestClass]
[PlatformSensitive]
[RunsOnUIThread]
[PlatformCondition(ConditionMode.Exclude, RuntimeTestPlatforms.WinAppSDK)]
public class Given_TextBlock_EmojiFonts
{
	// At a font size of 40, in color: © is 96 px wide, and #⃣, 1⃣ and heart on fire have one glyph each, 80 px wide.
	private const string ColorFont = "ms-appx:///Uno.UI.RuntimeTests/Assets/Fonts/emoji-ligatures.ttf";
	private const double ColorCopyrightWidth = 96;
	private const double JoinedWidth = 80;

	// A color font too, but its © is a plain glyph, 48 px wide.
	private const string PlainCopyrightFont = "ms-appx:///Uno.UI.RuntimeTests/Assets/Fonts/emoji-plain-glyph.ttf";
	private const double PlainCopyrightWidth = 48;

	[TestMethod]
	[GitHubWorkItem("https://github.com/unoplatform/uno/issues/27878")]
	[DataRow("#\u20E3", DisplayName = "Keycap number sign, unqualified")]
	[DataRow("1\u20E3", DisplayName = "Keycap digit, unqualified")]
	[DataRow("\u2764\u200D\U0001F525", DisplayName = "Heart on fire, unqualified")]
	public async Task When_Unqualified_Sequence_Then_The_Font_Joins_It(string text)
		=> Assert.AreEqual(JoinedWidth, await MeasureWidth(text, elementFont: null, symbolsFont: ColorFont), 0.5, "The sequence should be drawn with its single glyph.");

	[TestMethod]
	[GitHubWorkItem("https://github.com/unoplatform/uno/issues/27878")]
	[DataRow(ColorFont, null, DisplayName = "Element font")]
	[DataRow(null, ColorFont, DisplayName = "Symbols font")]
	[DataRow(PlainCopyrightFont, ColorFont, DisplayName = "Symbols font, as the element font has a plain glyph")]
	public async Task When_Font_Has_The_Emoji_In_Color_Then_It_Draws_It(string elementFont, string symbolsFont)
		=> Assert.AreEqual(ColorCopyrightWidth, await MeasureWidth("\u00A9\uFE0F", elementFont, symbolsFont), 0.5, "The font with the emoji in color should draw it.");

	[TestMethod]
	[GitHubWorkItem("https://github.com/unoplatform/uno/issues/27878")]
	public async Task When_Symbols_Font_Has_The_Emoji_As_A_Plain_Glyph_Then_It_Does_Not_Draw_It()
		=> Assert.AreNotEqual(PlainCopyrightWidth, await MeasureWidth("\u00A9\uFE0F", elementFont: null, symbolsFont: PlainCopyrightFont), 0.5, "A plain glyph shouldn't stand for the color emoji.");

	[TestMethod]
	[GitHubWorkItem("https://github.com/unoplatform/uno/issues/27878")]
	public async Task When_Emoji_Presentation_Is_Not_Requested_Then_The_Element_Font_Draws_It()
		=> Assert.AreEqual(PlainCopyrightWidth, await MeasureWidth("\u00A9", elementFont: PlainCopyrightFont, symbolsFont: ColorFont), 0.5, "Without U+FE0F the element font should draw the character.");

	private static async Task<double> MeasureWidth(string text, string elementFont, string symbolsFont)
	{
#if __SKIA__
		var previous = FeatureConfiguration.Font.SymbolsFont;
		using var restoreSymbolsFont = Disposable.Create(() => FeatureConfiguration.Font.SymbolsFont = previous);
		if (symbolsFont is not null)
		{
			await Preload(symbolsFont);
			FeatureConfiguration.Font.SymbolsFont = symbolsFont;
		}

		var SUT = new TextBlock
		{
			Text = text,
			FontSize = 40,
			HorizontalAlignment = HorizontalAlignment.Left,
			UseLayoutRounding = false,
		};
		if (elementFont is not null)
		{
			await Preload(elementFont);
			SUT.FontFamily = new FontFamily(elementFont);
		}

		using var resetContent = UITestHelper.ResetWindowContent();
		await UITestHelper.Load(SUT);
		return SUT.ActualWidth;

		static async Task Preload(string uri)
			=> Assert.IsTrue(await FontFamilyHelper.PreloadAsync(new FontFamily(uri), FontWeights.Normal, FontStretch.Normal, FontStyle.Normal), $"{uri} failed to load.");
#else
		throw new NotSupportedException();
#endif
	}
}
