#nullable enable

#if __SKIA__
using System;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using System.Linq;
using System.Numerics;
using System.Text;
using System.Threading.Tasks;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Uno.UI.Composition.Drawing;
using Uno.UI.RuntimeTests.Helpers;
using Windows.Foundation;
using Windows.UI.Text;

namespace Uno.UI.RuntimeTests.Tests.Windows_UI_Xaml_Controls;

/// <summary>What a TextBlock asks a font for the ink of its glyphs, and what it makes of the answer.</summary>
[TestClass]
[RunsOnUIThread]
public class Given_TextBlock_GlyphInk
{
	private const float FontSize = 20;

	[TestMethod]
	[GitHubWorkItem("https://github.com/unoplatform/uno/issues/26418")]
	[DataRow(true, DisplayName = "The font tells")]
	[DataRow(false, DisplayName = "The font can't tell")]
	public async Task When_Ink_Is_Past_Lines_Then_Painted_Bounds_Cover_It(bool fontTellsBounds)
	{
		var font = new StubFont(fontTellsBounds);
		var sut = await LoadBlockAsync(font, "jaj", FontStyle.Normal);

		Assert.IsTrue(sut.Visual.TryGetLocalContentBounds(out var bounds));

		Assert.AreEqual(fontTellsBounds, font.Told.Count > 0);
		Assert.AreEqual(StubFont.Ink.Left, bounds.Left, 0.01);
		Assert.AreEqual(sut.BaselineOffset + StubFont.Ink.Top, bounds.Top, 0.01);
		Assert.AreEqual(2 * StubFont.Advance + StubFont.Ink.Right, bounds.Right, 0.01);
		Assert.AreEqual(sut.BaselineOffset + StubFont.Ink.Bottom, bounds.Bottom, 0.01);
	}

	// A page can have hundreds of different ideographs, whose ink takes long to measure and stays close to their cell. That isn't
	// so for leaning ones, whether the style asks for it or the face is made so, for marks that reach out of their cell, or for
	// emoji.
	[TestMethod]
	[GitHubWorkItem("https://github.com/unoplatform/uno/issues/26418")]
	[DataRow("\u6F22", FontStyle.Normal, false)]
	[DataRow("\u304B", FontStyle.Normal, false)]
	[DataRow("\uAC00", FontStyle.Normal, false)]
	[DataRow("\U00020000", FontStyle.Normal, false)]
	[DataRow("\u6F22", FontStyle.Italic, true)]
	[DataRow("\u6F22", FontStyle.Normal, true, true)]
	[DataRow("\u302A", FontStyle.Normal, true)]
	[DataRow("\u3032", FontStyle.Normal, true)]
	[DataRow("\u3099", FontStyle.Normal, true)]
	[DataRow("\U0001F600", FontStyle.Normal, true)]
	[DataRow("a", FontStyle.Normal, true)]
	public async Task When_Character_Fills_Its_Cell_Then_Font_Is_Not_Asked(string text, FontStyle style, bool asked, bool italicFace = false)
	{
		var font = new StubFont(tellsBounds: true, italicFace);
		var sut = await LoadBlockAsync(font, text, style);

		Assert.IsTrue(sut.Visual.TryGetLocalContentBounds(out var bounds));

		Assert.AreEqual(asked, font.Told.Count > 0);
		if (!asked)
		{
			// The cell stays in the line, so that text flush with a shadowed border's edge doesn't count as out of it.
			Assert.AreEqual(0, bounds.Top, 0.01);
			Assert.AreEqual(sut.ActualHeight, bounds.Bottom, 0.01);
		}
		// Repaints allow for an em up, 4 px more than the stub's ascent, where the ink is a guess.
		Assert.AreEqual(asked ? 1 : 5, sut.Visual.DamageRegionSamplingMargin, 0.01);
	}

	// A kana kerned towards the next one keeps its ink when a line breaks between the two.
	[TestMethod]
	[GitHubWorkItem("https://github.com/unoplatform/uno/issues/26418")]
	public async Task When_Kerned_Character_Ends_Line_Then_Painted_Bounds_Cover_Its_Cell()
	{
		var font = new StubFont(tellsBounds: true) { UnkernedAdvance = 20 };
		var sut = await LoadBlockAsync(font, "\u304B", FontStyle.Normal);

		Assert.IsTrue(sut.Visual.TryGetLocalContentBounds(out var bounds));

		Assert.AreEqual(20, bounds.Right, 0.01);
	}

	private static async Task<TextBlock> LoadBlockAsync(StubFont font, string text, FontStyle style)
	{
		var family = $"Uno Stub {Guid.NewGuid():N}";
		var original = FontProvider.Current;
		FontProvider.Current = new StubFontProvider(original, family, font);
		try
		{
			var block = new TextBlock
			{
				Text = text,
				FontFamily = new FontFamily(family),
				FontSize = FontSize,
				FontStyle = style,
				HorizontalAlignment = HorizontalAlignment.Left,
				VerticalAlignment = VerticalAlignment.Top,
			};
			await UITestHelper.Load(block, static b => b.IsLoaded);
			return block;
		}
		finally
		{
			FontProvider.Current = original;
		}
	}

	/// <summary>One glyph per character, drawn as a box that reaches out of its line, except for "a", which has no ink.</summary>
	private sealed class StubFont(bool tellsBounds, bool italicFace = false) : IFont
	{
		public const float Advance = 2;
		public static readonly Rect Ink = new(-3, -40, 8, 52);
		private const ushort Blank = 1;
		private const ushort Box = 2;

		public List<ushort> Told { get; } = new();

		public bool TryGetGlyphInkBounds(ushort glyph, out Rect bounds)
		{
			bounds = tellsBounds && glyph == Box ? Ink : default;
			if (tellsBounds)
			{
				Told.Add(glyph);
			}
			return tellsBounds;
		}

		public bool TryGetTable(uint tag, [NotNullWhen(true)] out byte[]? data)
		{
			const uint OS2 = 0x4F532F32;
			data = tag == OS2 ? new byte[78] : null;
			if (data is not null && italicFace)
			{
				data[63] = 1; // fsSelection, ITALIC
			}
			return data is not null;
		}

		public GlyphRun Shape(ReadOnlySpan<char> text, TextDirection direction, bool enableLigatures = true)
		{
			var clusters = new List<int>();
			var glyphs = new List<ushort>();
			var index = 0;
			foreach (var rune in text.EnumerateRunes())
			{
				clusters.Add(index);
				glyphs.Add(GetGlyphIndex(rune.Value));
				index += rune.Utf16SequenceLength;
			}
			return new GlyphRun(glyphs.ToArray(), new Vector2[glyphs.Count], Enumerable.Repeat(Advance, glyphs.Count).ToArray(), clusters.ToArray());
		}

		public void BuildGlyphRun(IGeometryFactory geometry, ReadOnlySpan<ushort> glyphs, ReadOnlySpan<Vector2> positions, float baselineY, IList<GlyphRunElement> elements)
		{
			for (var i = 0; i < glyphs.Length; i++)
			{
				if (glyphs[i] == Box)
				{
					var origin = positions[i] + new Vector2(0, baselineY);
					var path = geometry.CreatePathBuilder();
					path.MoveTo(origin + new Vector2((float)Ink.Left, (float)Ink.Top));
					path.LineTo(origin + new Vector2((float)Ink.Right, (float)Ink.Top));
					path.LineTo(origin + new Vector2((float)Ink.Right, (float)Ink.Bottom));
					path.LineTo(origin + new Vector2((float)Ink.Left, (float)Ink.Bottom));
					path.Close();
					elements.Add(new GlyphOutline(path.Build()));
				}
			}
		}

		public float Ascent => -16;

		public float Descent => 4;

		public float CapHeight => 14;

		public float? UnderlinePosition => null;

		public float? UnderlineThickness => null;

		public float? StrikeoutPosition => null;

		public float? StrikeoutThickness => null;

		public ushort GetGlyphIndex(int codepoint) => codepoint == 'a' ? Blank : Box;

		public bool ContainsGlyph(int codepoint) => true;

		public float UnkernedAdvance { get; init; } = Advance;

		public float GetGlyphAdvance(ushort glyph) => UnkernedAdvance;

		public string FamilyName => "Stub";
	}

	private sealed class StubFontProvider(IFontProvider inner, string family, IFont font) : IFontProvider
	{
		public IFont? CreateFont(byte[] data, string? familyNameHint, FontWeight weight, FontStretch stretch, FontStyle style, float fontSize)
			=> inner.CreateFont(data, familyNameHint, weight, stretch, style, fontSize);

		public IFont? MatchFamily(string familyName, FontWeight weight, FontStretch stretch, FontStyle style, float fontSize)
			=> familyName == family ? font : inner.MatchFamily(familyName, weight, stretch, style, fontSize);

		public ValueTask<IFont?> MatchFamilyAsync(string familyName, FontWeight weight, FontStretch stretch, FontStyle style, float fontSize)
			=> familyName == family ? new(font) : inner.MatchFamilyAsync(familyName, weight, stretch, style, fontSize);

		public ValueTask<IFont?> MatchCharacterAsync(int codepoint, FontWeight weight, FontStretch stretch, FontStyle style, float fontSize)
			=> inner.MatchCharacterAsync(codepoint, weight, stretch, style, fontSize);

		public IFont GetDefaultFont(FontWeight weight, FontStretch stretch, FontStyle style, float fontSize)
			=> inner.GetDefaultFont(weight, stretch, style, fontSize);
	}
}
#endif
