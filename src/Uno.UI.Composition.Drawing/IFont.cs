#nullable enable

using System;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using System.Numerics;
using Windows.Foundation;
using Windows.UI;

namespace Uno.UI.Composition.Drawing;

/// <summary>
/// Backend font handle: the text layer talks only to this (never to a concrete Skia/native font type). It shapes a
/// text run into positioned glyphs, turns those glyphs into drawable output, exposes layout metrics, and answers
/// glyph-coverage queries. The shaper (HarfBuzz / CoreText / DirectWrite) is an implementation detail. Font
/// resolution (family/style → face) stays outside this handle (<see cref="IFontProvider"/>).
/// </summary>
public interface IFont
{
	/// <summary>
	/// Shapes a run of text (already itemized to a single font/script/direction by the layout engine) into positioned
	/// glyphs. Offsets and advances are in pixels at this font's size; clusters map each glyph back to its originating
	/// index in <paramref name="text"/>. <paramref name="enableLigatures"/> gates the OpenType <c>liga</c> feature.
	/// Glyphs are returned in the shaper's output order (not reversed for RTL).
	/// </summary>
	GlyphRun Shape(ReadOnlySpan<char> text, TextDirection direction, bool enableLigatures = true);

	/// <summary>
	/// Shapes a run with explicit OpenType <paramref name="options"/> (kerning, small caps, language and script).
	/// The default implementation only honors <see cref="ShapingOptions.DisableLigatures"/>; a backend with an
	/// OpenType shaper should override it.
	/// </summary>
	GlyphRun Shape(ReadOnlySpan<char> text, TextDirection direction, in ShapingOptions options)
		=> Shape(text, direction, !options.DisableLigatures);

	/// <summary>
	/// Returns a copy of the raw OpenType table <paramref name="tag"/> (e.g. <c>MATH</c>, <c>head</c>), or false
	/// when the font doesn't have it or the backend can't read tables. Each call copies the table, so callers cache.
	/// </summary>
	bool TryGetTable(uint tag, [NotNullWhen(true)] out byte[]? data)
	{
		data = null;
		return false;
	}

	/// <summary>
	/// Shapes a run, letting the shaper guess the run's direction from its script (for the legacy segment itemizer
	/// that doesn't resolve bidi itself) and reporting it back via <paramref name="resolvedDirection"/>. Otherwise
	/// identical to <see cref="Shape(ReadOnlySpan{char}, TextDirection, bool)"/>. A backend whose shaper can't
	/// guess keeps the default, which shapes left-to-right.
	/// </summary>
	GlyphRun Shape(ReadOnlySpan<char> text, out TextDirection resolvedDirection, bool enableLigatures = true)
	{
		resolvedDirection = TextDirection.LeftToRight;
		return Shape(text, TextDirection.LeftToRight, enableLigatures);
	}

	/// <summary>
	/// Turns a shaped run into a sequence of drawable elements, appended to <paramref name="elements"/> in draw order.
	/// Each is a per-glyph <see cref="GlyphOutlineRef"/> (or a merged monochrome <see cref="GlyphOutline"/>), a
	/// <see cref="GlyphColorLayers"/> vector colour glyph, or a rasterized <see cref="GlyphImage"/> colour glyph. Each glyph is shifted by <paramref name="baselineY"/>. The
	/// caller owns and disposes any <see cref="IGeometry"/> carried by the elements.
	/// </summary>
	/// <param name="geometry">Registered geometry factory the font builds its glyph outlines with, so it never names a concrete <see cref="IGeometry"/> type.</param>
	void BuildGlyphRun(IGeometryFactory geometry, ReadOnlySpan<ushort> glyphs, ReadOnlySpan<Vector2> positions, float baselineY, IList<GlyphRunElement> elements);

	// Metrics in pixels at this font's size, baseline-relative: Ascent <= 0 (above), Descent >= 0 (below),
	// so a line is Descent - Ascent + LineGap high.

	/// <summary>Distance from the baseline to the top of the text, negative (above the baseline).</summary>
	float Ascent { get; }

	/// <summary>Distance from the baseline to the bottom of the text, positive (below the baseline).</summary>
	float Descent { get; }

	/// <summary>
	/// The extra space the font asks for between lines (its line gap), zero or positive. WinUI adds it below the
	/// descent of every line, so it is part of the line height. A backend that doesn't implement it reports 0, and its
	/// lines are then ascent + descent high.
	/// </summary>
	float LineGap => 0;

	/// <summary>
	/// Distance from the baseline to the top of a flat capital, positive (above the baseline). Not derivable from
	/// <see cref="Ascent"/>, which also covers internal leading and accent space, so a font states it separately.
	/// </summary>
	float CapHeight { get; }

	/// <summary>Underline stroke offset from the baseline (positive below), or null if the font doesn't specify one.</summary>
	float? UnderlinePosition { get; }

	/// <summary>Underline stroke thickness in pixels, or null if the font doesn't specify one.</summary>
	float? UnderlineThickness { get; }

	/// <summary>Strikeout stroke offset from the baseline (negative above), or null if the font doesn't specify one.</summary>
	float? StrikeoutPosition { get; }

	/// <summary>Strikeout stroke thickness in pixels, or null if the font doesn't specify one.</summary>
	float? StrikeoutThickness { get; }

	// Glyph coverage of this font; which font to fall back to is a resolution concern (IFontProvider).

	/// <summary>Maps a Unicode codepoint to a glyph index (0 = .notdef / not covered).</summary>
	ushort GetGlyphIndex(int codepoint);

	/// <summary>Whether this font has a glyph for <paramref name="codepoint"/>.</summary>
	bool ContainsGlyph(int codepoint);

	/// <summary>The glyph's horizontal advance in pixels at this font's size.</summary>
	float GetGlyphAdvance(ushort glyph);

	/// <summary>
	/// Gets a box that holds what this font draws for a glyph at this font's size: its outline, colour layers or bitmap.
	/// </summary>
	/// <param name="glyph">A glyph index of this font.</param>
	/// <param name="bounds">
	/// The box in pixels, from the glyph's origin on the baseline, y growing down (the top of a capital is negative).
	/// A box without width or height means the glyph draws nothing.
	/// </param>
	/// <returns>
	/// False when the font can't tell for this glyph; it may still tell for others. The caller then measures the outlines
	/// <see cref="BuildGlyphRun"/> returns for it, which is slower and only right for a font that is drawn from them.
	/// </returns>
	/// <remarks>
	/// Text is culled and repainted by this box. It may be larger than the ink and should not be smaller. The caller
	/// allows for antialiasing, and for about a pixel of difference when the text is drawn at another scale.
	/// The answer must stay the same for the life of the font: the text layer asks once per glyph, from the UI thread.
	/// </remarks>
	bool TryGetGlyphInkBounds(ushort glyph, out Rect bounds)
	{
		bounds = default;
		return false;
	}

	/// <summary>The font's family name (used to group fallback runs); empty if unknown.</summary>
	string FamilyName { get; }
}

/// <summary>
/// The output of <see cref="IFont.Shape"/>: parallel arrays describing the positioned glyphs of one shaped run.
/// <see cref="Offsets"/> and <see cref="Advances"/> are in pixels at the font's size.
/// </summary>
public readonly record struct GlyphRun
{
	public GlyphRun(ushort[] glyphs, Vector2[] offsets, float[] advances, int[] clusters)
	{
		Glyphs = glyphs;
		Offsets = offsets;
		Advances = advances;
		Clusters = clusters;
	}

	/// <summary>Glyph indices into the font.</summary>
	public ushort[] Glyphs { get; }

	/// <summary>Per-glyph pen offset (pixels, y-down) applied on top of the running advance when placing the glyph.</summary>
	public Vector2[] Offsets { get; }

	/// <summary>Per-glyph horizontal advance in pixels.</summary>
	public float[] Advances { get; }

	/// <summary>Per-glyph originating cluster (index into the shaped text).</summary>
	public int[] Clusters { get; }

	/// <summary>Number of glyphs in the run.</summary>
	public int Count => Glyphs.Length;
}

/// <summary>
/// OpenType shaping options. The default value shapes with the font's default features.
/// </summary>
public readonly record struct ShapingOptions
{
	public bool DisableLigatures { get; init; }

	public bool DisableKerning { get; init; }

	/// <summary>Enables the OpenType <c>smcp</c> feature; fonts without it render their ordinary glyphs.</summary>
	public bool SmallCaps { get; init; }

	/// <summary>BCP 47 language tag, or null to let the shaper guess.</summary>
	public string? Language { get; init; }

	/// <summary>ISO 15924 script tag (e.g. <c>Latn</c>), or null to let the shaper guess.</summary>
	public string? Script { get; init; }
}

/// <summary>Text run direction handed to <see cref="IFont.Shape"/> by the (bidi-resolved) layout engine.</summary>
public enum TextDirection
{
	LeftToRight,
	RightToLeft,
}

/// <summary>One drawable element of a shaped glyph run (see <see cref="IFont.BuildGlyphRun"/>): a monochrome outline,
/// a vector colour glyph, or a rasterized colour glyph.</summary>
public abstract record GlyphRunElement;

/// <summary>The run's monochrome outline glyphs merged into one positioned geometry; fill with the run's text colour.
/// The caller disposes <see cref="Outline"/>.</summary>
public sealed record GlyphOutline(IGeometry Outline) : GlyphRunElement;

/// <summary>
/// ONE monochrome glyph, its outline in GLYPH-LOCAL coordinates plus the offset to draw it at; fill with the run's
/// text colour. The geometry belongs to the font's per-glyph cache, so the caller must NOT dispose it.
/// <para>
/// Preferred over merging a run into a single <see cref="GlyphOutline"/>, because every occurrence of a character
/// hands back the SAME geometry instance. Caches keyed on geometry identity — the backend's flattening memo, the
/// WebGPU coverage atlas — then hold one entry per character instead of one per string, and a merged run is also
/// as wide as its text, which pushes it past footprint limits those caches impose.
/// </para>
/// </summary>
public sealed record GlyphOutlineRef(IGeometry Outline, Vector2 Offset) : GlyphRunElement;

/// <summary>A colour glyph as positioned vector layers (D2D COLR); fill each layer's geometry with its own colour, in
/// order. The caller disposes each layer's geometry.</summary>
public sealed record GlyphColorLayers(IReadOnlyList<GlyphColorLayer> Layers) : GlyphRunElement;

/// <summary>One layer of a <see cref="GlyphColorLayers"/> colour glyph.</summary>
public readonly record struct GlyphColorLayer(IGeometry Geometry, Color Color);

/// <summary>A colour glyph the font could only rasterize: <see cref="Pixels"/> holds BGRA8888-premultiplied pixels of
/// size <see cref="PixelWidth"/>×<see cref="PixelHeight"/>, to be drawn at (<see cref="X"/>, <see cref="Y"/>).</summary>
public sealed record GlyphImage(byte[] Pixels, int PixelWidth, int PixelHeight, float X, float Y) : GlyphRunElement;
