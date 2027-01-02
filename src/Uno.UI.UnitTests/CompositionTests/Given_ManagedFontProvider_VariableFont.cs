#nullable enable

using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.IO;
using System.Numerics;
using System.Text;
using System.Threading.Tasks;
using Microsoft.UI.Text;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Uno.UI.Composition.Drawing;
using Windows.Foundation;
using Windows.UI.Text;

namespace Uno.UI.Tests.CompositionTests;

/// <summary>
/// Variable fonts in the SkiaSharp-free provider. OpenSans.ttf has a 'wght' (300-400-800) and a 'wdth' (75-100-100)
/// axis; the other fonts are made by patching its tables.
/// </summary>
[UITestClass]
public class Given_ManagedFontProvider_VariableFont
{
	private const string Text = "Héllo Wörld";
	private const string Family = "Open Sans";
	private const float FontSize = 48f;
	private const int DeltaX = 500;

	private static readonly byte[] _openSans = File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory, "Assets", "OpenSans.ttf"));

	private string _directory = null!;

	[TestInitialize]
	public void Initialize() => _directory = Directory.CreateTempSubdirectory("uno-variable-font-").FullName;

	[TestCleanup]
	public void Cleanup() => Directory.Delete(_directory, recursive: true);

	// WinUI asks for -12 (Italic) and -20 (Oblique) degrees. Halfway to the end of the patched axis is where
	// SemiCondensed sits on the 'wdth' axis it replaces.
	[TestMethod]
	[DataRow(FontStyle.Italic, -24)]
	[DataRow(FontStyle.Oblique, -40)]
	public void When_Slant_Axis_Then_Uses_WinUI_Angle(FontStyle style, int min)
	{
		var slanted = WithAxis(_openSans, "wdth", "slnt", min, 0, 0);

		Assert.AreEqual(Width(Create(_openSans, stretch: FontStretch.SemiCondensed)), Width(Create(slanted, style: style)), 0.01f);
		Assert.AreEqual(Width(Create(_openSans)), Width(Create(slanted)), 0.01f);
	}

	[TestMethod]
	public void When_Italic_Axis_Then_Only_Italic_Uses_It()
	{
		var italic = WithAxis(_openSans, "wght", "ital", 0, 0, 1);

		Assert.AreEqual(Width(Create(_openSans, 800)), Width(Create(italic, style: FontStyle.Italic)), 0.01f);
		Assert.AreEqual(Width(Create(_openSans)), Width(Create(italic, style: FontStyle.Oblique)), 0.01f);
	}

	[TestMethod]
	public void When_Static_Font_Then_Style_Is_Ignored()
	{
		var font = Static(_openSans, 400, 5);

		Assert.AreEqual(Width(Create(font)), Width(Create(font, 700, FontStretch.Condensed, FontStyle.Italic)));
		Assert.AreEqual(Bounds(Create(font), 'H'), Bounds(Create(font, 700, FontStretch.Condensed, FontStyle.Italic), 'H'));
	}

	[TestMethod]
	public void When_Font_Starts_Inside_The_Stream_Then_It_Is_Read_From_There()
	{
		const int start = 16;
		byte[] data = [.. new byte[start], .. _openSans];
		using MemoryStream stream = new(data, 0, data.Length, writable: false, publiclyVisible: true) { Position = start };

		using var file = new ManagedFontProvider(fontDirectories: []).LoadFontFile(stream);
		var font = file.CreateFont(null, FontWeights.Normal, FontStretch.Normal, FontStyle.Normal, FontSize);

		Assert.IsNotNull(font);
		Assert.AreEqual(Width(Create(_openSans)), Width(font));
	}

	[TestMethod]
	public void When_Glyph_Has_Deltas_Then_Outline_Moves()
		=> Assert.AreEqual(ShiftedLeft(), Bounds(Create(WithDeltas(), 800), 'H').Left, 0.01);

	[TestMethod]
	public void When_Deltas_Overrun_Their_Tuple_Then_Default_Outline()
		=> Assert.AreEqual(DefaultLeft(), Bounds(Create(WithDeltas(tupleSize: 0), 800), 'H').Left, 0.01);

	[TestMethod]
	public void When_Glyph_Data_Runs_Past_The_Table_Then_Default_Outline()
		=> Assert.AreEqual(DefaultLeft(), Bounds(Create(WithDeltas(missingBytes: 1), 800), 'H').Left, 0.01);

	[TestMethod]
	public void When_Variation_Table_Is_Truncated_Then_Default_Outline()
	{
		var font = (byte[])_openSans.Clone();
		SetTable(font, "gvar", font.Length - 30, 30);

		Assert.AreEqual(Bounds(Create(_openSans), 'H'), Bounds(Create(font, 800), 'H'));
	}

	// The 'gvar' rule: an axis whose region spans zero (start < 0 < end) doesn't limit the tuple.
	[TestMethod]
	public void When_Intermediate_Region_Is_Invalid_Then_Axis_Is_Ignored()
		=> Assert.AreEqual(ShiftedLeft(), Bounds(Create(WithDeltas(region: (-0.5f, 0.5f, 1f)), 300), 'H').Left, 0.01);

	[TestMethod]
	public void When_Variable_Face_Covers_The_Weight_Then_It_Beats_A_Static_Face()
	{
		Install("Regular.ttf", Static(_openSans, 400, 5));
		Install("Bold.ttf", Static(_openSans, 700, 5));
		Install("Variable.ttf", _openSans);

		Assert.AreEqual(Width(Create(_openSans, 600)), Width(Match(CreateProvider(), 600)), 0.01f);
	}

	[TestMethod]
	public void When_Variable_Face_Covers_The_Width_Then_It_Beats_A_Static_Face()
	{
		Install("SemiCondensed.ttf", Static(_openSans, 400, 4));
		Install("Variable.ttf", _openSans);

		Assert.AreEqual(Width(Create(_openSans, stretch: FontStretch.Condensed)), Width(Match(CreateProvider(), stretch: FontStretch.Condensed)), 0.01f);
	}

	[TestMethod]
	public void When_Variable_Face_Has_A_Slant_Axis_Then_It_Beats_An_Upright_Static_Face()
	{
		var slanted = WithAxis(_openSans, "wdth", "slnt", -20, 0, 0);
		Install("Regular.ttf", Static(_openSans, 400, 5));
		Install("Variable.ttf", slanted);

		Assert.AreEqual(Width(Create(slanted, style: FontStyle.Italic)), Width(Match(CreateProvider(), style: FontStyle.Italic)), 0.01f);
	}

	[TestMethod]
	public void When_Installed_Variable_Font_Then_Each_Weight_Has_Its_Own_Instance()
	{
		Install("Variable.ttf", _openSans);
		var provider = CreateProvider();

		Assert.IsTrue(Width(Match(provider, 700)) > Width(Match(provider, 400)) + 1f);
		Assert.AreSame(Match(provider, 700), Match(provider, 700));
	}

	[TestMethod]
	public void When_Weights_Clamp_To_The_Same_Position_Then_The_Instance_Is_Shared()
	{
		Install("Variable.ttf", _openSans);
		var provider = CreateProvider();

		Assert.AreSame(Match(provider, 300), Match(provider, 100));
		Assert.AreSame(Match(provider, 400, FontStretch.Normal), Match(provider, 400, FontStretch.Expanded));
	}

	[TestMethod]
	public void When_Bundled_Default_Is_Variable_Then_It_Follows_The_Weight()
	{
		var provider = CreateProvider(_openSans);

		var normal = provider.GetDefaultFont(FontWeights.Normal, FontStretch.Normal, FontStyle.Normal, FontSize);
		var bold = provider.GetDefaultFont(FontWeights.Bold, FontStretch.Normal, FontStyle.Normal, FontSize);

		Assert.IsTrue(Width(bold) > Width(normal) + 1f);
	}

	[TestMethod]
	public void When_Bundled_Default_Is_Static_Then_The_Instance_Is_Shared()
	{
		var provider = CreateProvider(Static(_openSans, 400, 5));

		Assert.AreSame(
			provider.GetDefaultFont(FontWeights.Normal, FontStretch.Normal, FontStyle.Normal, FontSize),
			provider.GetDefaultFont(FontWeights.Bold, FontStretch.Normal, FontStyle.Normal, FontSize));
	}

	[TestMethod]
	public async Task When_Character_Fallback_Finds_A_Variable_Font_Then_It_Follows_The_Weight()
	{
		Install("Variable.ttf", _openSans);

		var font = await CreateProvider(enableFallback: true).MatchCharacterAsync('é', FontWeights.Bold, FontStretch.Normal, FontStyle.Normal, FontSize);

		Assert.IsNotNull(font);
		Assert.AreEqual(Width(Create(_openSans, 700)), Width(font), 0.01f);
	}

	private void Install(string fileName, byte[] data) => File.WriteAllBytes(Path.Combine(_directory, fileName), data);

	private ManagedFontProvider CreateProvider(byte[]? bundledDefaultFont = null, bool enableFallback = false)
		=> new(bundledDefaultFont, enableFallback, [_directory]);

	private static IFont Match(ManagedFontProvider provider, int weight = 400, FontStretch stretch = FontStretch.Normal, FontStyle style = FontStyle.Normal)
	{
		var font = provider.MatchFamily(Family, new FontWeight((ushort)weight), stretch, style, FontSize);
		Assert.IsNotNull(font);
		return font;
	}

	private static IFont Create(byte[] data, int weight = 400, FontStretch stretch = FontStretch.Normal, FontStyle style = FontStyle.Normal)
	{
		var font = new ManagedFontProvider(fontDirectories: []).CreateFont(data, null, new FontWeight((ushort)weight), stretch, style, FontSize);
		Assert.IsNotNull(font);
		return font;
	}

	private static float Width(IFont font)
	{
		var run = font.Shape(Text, TextDirection.LeftToRight);
		var width = 0f;
		for (var i = 0; i < run.Count; i++)
		{
			width += run.Advances[i];
		}

		return width;
	}

	private static Rect Bounds(IFont font, char character)
	{
		List<GlyphRunElement> elements = new();
		font.BuildGlyphRun(new ManagedGeometryFactory(), [Glyph(font, character)], [Vector2.Zero], 0f, elements);
		return ((GlyphOutlineRef)elements[0]).Outline.Bounds;
	}

	private static ushort Glyph(IFont font, char character) => font.Shape(character.ToString(), TextDirection.LeftToRight).Glyphs[0];

	private static double DefaultLeft() => Bounds(Create(_openSans), 'H').Left;

	private static double ShiftedLeft() => DefaultLeft() + DeltaX * FontSize / BinaryPrimitives.ReadUInt16BigEndian(_openSans.AsSpan(Table(_openSans, "head") + 18));

	// Replaces 'gvar' with one tuple that moves every point of 'H' by DeltaX at the end of the weight axis.
	private static byte[] WithDeltas(int? tupleSize = null, int missingBytes = 0, (float Start, float Peak, float End)? region = null)
	{
		var glyph = Glyph(Create(_openSans), 'H');
		var glyphCount = BinaryPrimitives.ReadUInt16BigEndian(_openSans.AsSpan(Table(_openSans, "maxp") + 4));

		MemoryStream deltas = new();
		deltas.WriteByte(0); // Every point, including the four phantom ones.
		var points = PointCount(glyph) + 4;
		for (var i = 0; i < points; i++)
		{
			deltas.Write([0x40, DeltaX >> 8, DeltaX & 0xFF]); // A run of one word.
		}

		for (var i = 0; i < points; i += 64)
		{
			deltas.WriteByte((byte)(0x80 | (Math.Min(64, points - i) - 1))); // A run of zeros.
		}

		MemoryStream data = new();
		WriteU16(data, 1); // One tuple, no shared points.
		WriteU16(data, 4 + 4 + 4 + (region is null ? 0 : 8));
		WriteU16(data, tupleSize ?? (int)deltas.Length);
		WriteU16(data, 0x8000 | 0x2000 | (region is null ? 0 : 0x4000)); // Embedded peak, private points, intermediate region.
		WriteF2Dot14(data, region?.Peak ?? 1f);
		WriteF2Dot14(data, 0f);
		if (region is { } r)
		{
			WriteF2Dot14(data, r.Start);
			WriteF2Dot14(data, 0f);
			WriteF2Dot14(data, r.End);
			WriteF2Dot14(data, 0f);
		}

		data.Write(deltas.ToArray());

		MemoryStream gvar = new();
		gvar.Write([0, 1, 0, 0]);
		WriteU16(gvar, 2); // Axes
		WriteU16(gvar, 0); // Shared tuples
		WriteU32(gvar, 0);
		WriteU16(gvar, glyphCount);
		WriteU16(gvar, 1); // Long offsets
		WriteU32(gvar, 20 + (glyphCount + 1) * 4);
		for (var i = 0; i <= glyphCount; i++)
		{
			WriteU32(gvar, i <= glyph ? 0 : (int)data.Length);
		}

		gvar.Write(data.ToArray());

		byte[] font = [.. _openSans, .. gvar.ToArray()];
		SetTable(font, "gvar", _openSans.Length, (int)gvar.Length - missingBytes);
		return font;
	}

	private static int PointCount(ushort glyph)
	{
		var longOffsets = BinaryPrimitives.ReadUInt16BigEndian(_openSans.AsSpan(Table(_openSans, "head") + 50)) == 1;
		var loca = Table(_openSans, "loca");
		var start = longOffsets
			? (int)BinaryPrimitives.ReadUInt32BigEndian(_openSans.AsSpan(loca + glyph * 4))
			: BinaryPrimitives.ReadUInt16BigEndian(_openSans.AsSpan(loca + glyph * 2)) * 2;
		var outline = _openSans.AsSpan(Table(_openSans, "glyf") + start);
		var contours = BinaryPrimitives.ReadInt16BigEndian(outline);
		return BinaryPrimitives.ReadUInt16BigEndian(outline[(10 + (contours - 1) * 2)..]) + 1;
	}

	private static byte[] WithAxis(byte[] data, string tag, string newTag, int min, int defaultValue, int max)
	{
		var font = (byte[])data.Clone();
		var fvar = Table(font, "fvar");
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

	// The default instance as a static font: 'fvar' is renamed, so nothing finds it.
	private static byte[] Static(byte[] data, int weight, int widthClass)
	{
		var font = (byte[])data.Clone();
		var os2 = Table(font, "OS/2");
		BinaryPrimitives.WriteUInt16BigEndian(font.AsSpan(os2 + 4), (ushort)weight);
		BinaryPrimitives.WriteUInt16BigEndian(font.AsSpan(os2 + 6), (ushort)widthClass);
		Encoding.ASCII.GetBytes("none", font.AsSpan(TableRecord(font, "fvar")));
		return font;
	}

	private static int Table(byte[] data, string tag) => (int)BinaryPrimitives.ReadUInt32BigEndian(data.AsSpan(TableRecord(data, tag) + 8));

	private static void SetTable(byte[] data, string tag, int offset, int length)
	{
		var record = TableRecord(data, tag);
		WriteU32(data.AsSpan(record + 8), offset);
		WriteU32(data.AsSpan(record + 12), length);
	}

	private static int TableRecord(byte[] data, string tag)
	{
		for (var record = 12; ; record += 16)
		{
			if (Encoding.ASCII.GetString(data, record, 4) == tag)
			{
				return record;
			}
		}
	}

	private static void WriteU16(Stream stream, int value) => stream.Write([(byte)(value >> 8), (byte)value]);

	private static void WriteF2Dot14(Stream stream, float value) => WriteU16(stream, (ushort)(short)(value * 16384));

	private static void WriteU32(Stream stream, int value)
	{
		Span<byte> bytes = stackalloc byte[4];
		WriteU32(bytes, value);
		stream.Write(bytes);
	}

	private static void WriteU32(Span<byte> destination, int value) => BinaryPrimitives.WriteInt32BigEndian(destination, value);
}
