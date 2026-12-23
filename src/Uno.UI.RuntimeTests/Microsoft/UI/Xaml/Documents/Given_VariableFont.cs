#nullable enable

using System;
using System.IO;
using System.Threading.Tasks;
using Microsoft.VisualStudio.TestTools.UnitTesting;

#if __SKIA__
using Microsoft.UI.Text;
using SkiaSharp;
using Uno.UI.Composition.Drawing;
using Windows.UI.Text;
#endif

namespace Uno.UI.RuntimeTests.Tests.Windows_UI_Xaml_Documents;

[TestClass]
[RunsOnUIThread]
public class Given_VariableFont
{
#if __SKIA__
	private const string Text = "Hello World";
	private const float FontSize = 48f;

	// The shaped advances must come from the same weight instance as the drawn outlines, otherwise
	// a bold variable font is drawn with its regular instance's spacing.
	[TestMethod]
	[PlatformCondition(ConditionMode.Include, RuntimeTestPlatforms.UnoPlatform)]
	[DataRow((ushort)300)]
	[DataRow((ushort)400)]
	[DataRow((ushort)600)]
	[DataRow((ushort)800)]
	public async Task When_Weight_Set_Then_Shaped_Advances_Match_Instance(ushort weight)
	{
		var font = CreateSkiaFont(await LoadVariableFontData(), new FontWeight(weight));

		var run = font.Shape(Text, TextDirection.LeftToRight);

		// FreeType hints advances to whole pixels, which HarfBuzz rightly doesn't; compare against the unhinted instance.
		var native = ((SkiaFont)font).NativeFont;
		using SKFont unhinted = new(native.Typeface, native.Size)
		{
			Hinting = SKFontHinting.None,
			LinearMetrics = true,
			Subpixel = true,
		};

		var shapedWidth = 0f;
		var instanceWidth = 0f;
		for (var i = 0; i < run.Count; i++)
		{
			shapedWidth += run.Advances[i];
			Span<ushort> glyph = [run.Glyphs[i]];
			instanceWidth += unhinted.MeasureText(glyph, null);
		}

		Assert.AreEqual(instanceWidth, shapedWidth, 1f, $"Shaped width {shapedWidth} doesn't match the wght={weight} instance width {instanceWidth}.");
	}

	[TestMethod]
	[PlatformCondition(ConditionMode.Include, RuntimeTestPlatforms.UnoPlatform)]
	public async Task When_Bold_Then_Shaped_Wider_Than_Normal()
	{
		var data = await LoadVariableFontData();

		var normal = ShapedWidth(CreateSkiaFont(data, FontWeights.Normal));
		var bold = ShapedWidth(CreateSkiaFont(data, FontWeights.Bold));

		Assert.IsTrue(bold > normal + 1f, $"Bold ({bold}) should shape wider than Normal ({normal}).");
	}

	// UnoOpticalSizeTest.ttf holds an "A" that is 900 units wide at 6 points, 600 at 12 and 300 at 60.
	[TestMethod]
	[PlatformCondition(ConditionMode.Include, RuntimeTestPlatforms.UnoPlatform)]
	[DataRow(4f, 0.9f)]
	[DataRow(8f, 0.9f)]
	[DataRow(12f, 0.75f)]
	[DataRow(16f, 0.6f)]
	[DataRow(48f, 0.45f)]
	[DataRow(80f, 0.3f)]
	[DataRow(200f, 0.3f)]
	public async Task When_Optical_Size_Axis_Then_Follows_Font_Size(float fontSize, float expectedAdvance)
	{
		var file = await Windows.Storage.StorageFile.GetFileFromApplicationUriAsync(new Uri("ms-appx:///Uno.UI.RuntimeTests/Assets/Fonts/UnoOpticalSizeTest.ttf"));
		using var stream = await file.OpenStreamForReadAsync();
		using var fontFile = new SkiaFontProvider().LoadFontFile(stream);

		var font = fontFile.CreateFont(null, FontWeights.Normal, FontStretch.Normal, FontStyle.Normal, fontSize);

		Assert.IsNotNull(font);
		Assert.AreEqual(expectedAdvance, font.Shape("A", TextDirection.LeftToRight).Advances[0] / fontSize, 0.002f);
	}

	// Windows itself only lists "Segoe UI Variable Small", "... Text" and "... Display".
	[TestMethod]
	[PlatformCondition(ConditionMode.Include, RuntimeTestPlatforms.Win32)]
	public void When_Typographic_Family_Then_Matches_The_Family_Of_Its_Optical_Size()
	{
		var provider = new SkiaFontProvider();
		float Width(string family, float fontSize) => ShapedWidth(provider.MatchFamily(family, FontWeights.Normal, FontStretch.Normal, FontStyle.Normal, fontSize)!) / fontSize;

		if (provider.MatchFamily("Segoe UI Variable Text", FontWeights.Normal, FontStretch.Normal, FontStyle.Normal, 14) is null)
		{
			Assert.Inconclusive("Segoe UI Variable comes with Windows 11.");
		}

		Assert.AreEqual(Width("Segoe UI Variable Text", 14), Width("Segoe UI Variable", 14), 0.001f);
		Assert.AreEqual(Width("Segoe UI Variable Display", 48), Width("Segoe UI Variable", 48), 0.001f);
		Assert.AreNotEqual(Width("Segoe UI Variable", 14), Width("Segoe UI Variable", 48), 0.01f);

		// These names stand for one optical size, whatever the font size.
		Assert.AreEqual(Width("Segoe UI Variable Display", 14), Width("Segoe UI Variable Display", 48), 0.001f);
		Assert.AreEqual(Width("Segoe UI Variable Text", 14), Width("Segoe UI Variable Text", 48), 0.001f);
	}

	[TestMethod]
	[PlatformCondition(ConditionMode.Include, RuntimeTestPlatforms.Win32)]
	public void When_Default_Font_Is_Bold_Then_Wider_Than_Normal()
	{
		var provider = new SkiaFontProvider();

		var normal = ShapedWidth(provider.GetDefaultFont(FontWeights.Normal, FontStretch.Normal, FontStyle.Normal, FontSize));
		var bold = ShapedWidth(provider.GetDefaultFont(FontWeights.Bold, FontStretch.Normal, FontStyle.Normal, FontSize));

		Assert.IsTrue(bold > normal + 1f, $"Bold ({bold}) should shape wider than Normal ({normal}).");
	}

	private static float ShapedWidth(IFont font)
	{
		var run = font.Shape(Text, TextDirection.LeftToRight);
		var width = 0f;
		for (var i = 0; i < run.Count; i++)
		{
			width += run.Advances[i];
		}

		return width;
	}

	// OpenSans.ttf is the variable (wght/wdth) build; the provider is called directly so its .manifest is not consulted.
	private static async Task<byte[]> LoadVariableFontData()
	{
		var file = await Windows.Storage.StorageFile.GetFileFromApplicationUriAsync(new Uri("ms-appx:///Assets/Fonts/OpenSans/OpenSans.ttf"));
		using var stream = await file.OpenStreamForReadAsync();
		using MemoryStream buffer = new();
		await stream.CopyToAsync(buffer);
		return buffer.ToArray();
	}

	private static IFont CreateSkiaFont(byte[] data, FontWeight weight)
	{
		var font = new SkiaFontProvider().CreateFont(data, null, weight, FontStretch.Normal, FontStyle.Normal, FontSize);
		Assert.IsNotNull(font);
		return font;
	}
#endif
}
