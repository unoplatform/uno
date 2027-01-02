#nullable enable

using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.IO;
using System.Numerics;
using System.Text;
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
[PlatformSensitive]
public class Given_VariableFont
{
#if __SKIA__
	private const string Text = "Héllo Wörld";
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

	// The SkiaSharp-free provider reads the same variable file, so it must land on the same instance as Skia.
	[TestMethod]
	[PlatformCondition(ConditionMode.Include, RuntimeTestPlatforms.UnoPlatform)]
	[DataRow((ushort)300, FontStretch.Normal)]
	[DataRow((ushort)700, FontStretch.Normal)]
	[DataRow((ushort)800, FontStretch.Normal)]
	[DataRow((ushort)400, FontStretch.Condensed)]
	[DataRow((ushort)700, FontStretch.SemiCondensed)]
	public async Task When_Managed_Provider_Then_Shaped_Width_Matches_Skia(ushort weight, FontStretch stretch)
	{
		var data = await LoadVariableFontData();

		var skia = ShapedWidth(CreateSkiaFont(data, new FontWeight(weight), stretch));
		var managed = ShapedWidth(CreateManagedFont(data, new FontWeight(weight), stretch));

		Assert.AreEqual(skia, managed, 1f, $"Managed width {managed} doesn't match Skia width {skia} at wght={weight}, {stretch}.");
	}

	[TestMethod]
	[PlatformCondition(ConditionMode.Include, RuntimeTestPlatforms.UnoPlatform)]
	[DataRow((ushort)300, FontStretch.Normal)]
	[DataRow((ushort)800, FontStretch.Normal)]
	[DataRow((ushort)400, FontStretch.Condensed)]
	[DataRow((ushort)700, FontStretch.SemiCondensed)]
	public async Task When_Managed_Provider_Then_Outlines_Match_Skia(ushort weight, FontStretch stretch)
	{
		var data = await LoadVariableFontData();
		var managed = CreateManagedFont(data, new FontWeight(weight), stretch);

		var native = ((SkiaFont)CreateSkiaFont(data, new FontWeight(weight), stretch)).NativeFont;
		using SKFont unhinted = new(native.Typeface, native.Size) { Hinting = SKFontHinting.None };
		SkiaFont skia = new(unhinted, new SkiaFontFace(unhinted.Typeface));

		// 'é' is a composite glyph, so the component offsets are covered too.
		foreach (var character in "HoBg8é")
		{
			ushort[] glyph = [unhinted.GetGlyph(character)];
			Assert.AreNotEqual(0, glyph[0], $"'{character}' is missing from the font.");

			var expected = OutlineBounds(skia, glyph);
			var actual = OutlineBounds(managed, glyph);

			Assert.AreEqual(expected.Left, actual.Left, 0.5, $"Left of '{character}': skia={expected}, managed={actual}");
			Assert.AreEqual(expected.Top, actual.Top, 0.5, $"Top of '{character}': skia={expected}, managed={actual}");
			Assert.AreEqual(expected.Right, actual.Right, 0.5, $"Right of '{character}': skia={expected}, managed={actual}");
			Assert.AreEqual(expected.Bottom, actual.Bottom, 0.5, $"Bottom of '{character}': skia={expected}, managed={actual}");
		}
	}

	[TestMethod]
	[PlatformCondition(ConditionMode.Include, RuntimeTestPlatforms.UnoPlatform)]
	public async Task When_Managed_Provider_Then_Glyph_Advance_Follows_Weight()
	{
		var data = await LoadVariableFontData();
		var normal = CreateManagedFont(data, FontWeights.Normal, FontStretch.Normal);
		var bold = CreateManagedFont(data, FontWeights.Bold, FontStretch.Normal);
		var glyph = normal.GetGlyphIndex('H');

		Assert.IsTrue(bold.GetGlyphAdvance(glyph) > normal.GetGlyphAdvance(glyph) + 1f,
			$"Bold advance {bold.GetGlyphAdvance(glyph)} should exceed Normal advance {normal.GetGlyphAdvance(glyph)}.");
	}

	// OpenSans.ttf has neither axis, so one of its own is renamed: the providers must ask for the same position on it.
	[TestMethod]
	[PlatformCondition(ConditionMode.Include, RuntimeTestPlatforms.UnoPlatform)]
	[DataRow("wdth", "slnt", -40, 0, FontStyle.Italic)]
	[DataRow("wdth", "slnt", -40, 0, FontStyle.Oblique)]
	[DataRow("wght", "ital", 0, 1, FontStyle.Italic)]
	[DataRow("wght", "ital", 0, 1, FontStyle.Oblique)]
	public async Task When_Managed_Provider_Then_Slant_Matches_Skia(string axis, string newAxis, int min, int max, FontStyle style)
	{
		var data = WithAxis(await LoadVariableFontData(), axis, newAxis, min, 0, max);

		var skia = ShapedWidth(CreateSkiaFont(data, FontWeights.Normal, style: style));
		var managed = ShapedWidth(CreateManagedFont(data, FontWeights.Normal, FontStretch.Normal, style));

		Assert.AreEqual(skia, managed, 1f, $"Managed width {managed} doesn't match Skia width {skia} at {newAxis}, {style}.");
	}

	private static byte[] WithAxis(byte[] font, string tag, string newTag, int min, int defaultValue, int max)
	{
		var record = 12;
		while (Encoding.ASCII.GetString(font, record, 4) != "fvar")
		{
			record += 16;
		}

		var fvar = (int)BinaryPrimitives.ReadUInt32BigEndian(font.AsSpan(record + 8));
		var axis = fvar + BinaryPrimitives.ReadUInt16BigEndian(font.AsSpan(fvar + 4));
		while (Encoding.ASCII.GetString(font, axis, 4) != tag)
		{
			axis += BinaryPrimitives.ReadUInt16BigEndian(font.AsSpan(fvar + 10));
		}

		Encoding.ASCII.GetBytes(newTag, font.AsSpan(axis));
		BinaryPrimitives.WriteInt32BigEndian(font.AsSpan(axis + 4), min << 16);
		BinaryPrimitives.WriteInt32BigEndian(font.AsSpan(axis + 8), defaultValue << 16);
		BinaryPrimitives.WriteInt32BigEndian(font.AsSpan(axis + 12), max << 16);
		return font;
	}

	private static Windows.Foundation.Rect OutlineBounds(IFont font, ushort[] glyph)
	{
		List<GlyphRunElement> elements = new();
		font.BuildGlyphRun(new ManagedGeometryFactory(), glyph, [Vector2.Zero], 0f, elements);

		foreach (var element in elements)
		{
			if (element is GlyphOutlineRef reference)
			{
				return reference.Outline.Bounds;
			}

			if (element is GlyphOutline outline)
			{
				return outline.Outline.Bounds;
			}
		}

		Assert.Fail("The glyph has no outline.");
		return default;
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

	private static IFont CreateSkiaFont(byte[] data, FontWeight weight, FontStretch stretch = FontStretch.Normal, FontStyle style = FontStyle.Normal)
	{
		var font = new SkiaFontProvider().CreateFont(data, null, weight, stretch, style, FontSize);
		Assert.IsNotNull(font);
		return font;
	}

	private static IFont CreateManagedFont(byte[] data, FontWeight weight, FontStretch stretch, FontStyle style = FontStyle.Normal)
	{
		var font = new ManagedFontProvider().CreateFont(data, null, weight, stretch, style, FontSize);
		Assert.IsNotNull(font);
		return font;
	}
#endif
}
