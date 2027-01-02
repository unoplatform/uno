#nullable enable

using System.Collections.Generic;
using System.Numerics;
using System.Runtime.CompilerServices;
using Uno.UI.Composition.Drawing;

namespace Microsoft.UI.Xaml.Documents.TextFormatting;

/// <summary>
/// The box around a glyph's ink, relative to where the glyph is drawn. Without ink, Min is above any point and Max below,
/// so that joining it changes nothing.
/// </summary>
internal readonly record struct GlyphInk(Vector2 Min, Vector2 Max)
{
	// Per font rather than per FontDetails: every parse wraps a fallback font in new FontDetails.
	private static readonly ConditionalWeakTable<IFont, Cache> _caches = new();

	internal static Cache GetCache(IFont font) => _caches.GetValue(font, static font => new(font));

	/// <summary>The boxes measured so far for a font: the first look at a glyph is slow.</summary>
	internal sealed class Cache(IFont font)
	{
		private const uint OS2Table = 'O' << 24 | 'S' << 16 | '/' << 8 | '2';

		private readonly Dictionary<ushort, GlyphInk> _inks = new();
		private bool? _isItalicFace;

		/// <summary>Whether the face says it is italic or oblique, which one picked by its name can be whatever style was asked for.</summary>
		public bool IsItalicFace => _isItalicFace ??=
			font.TryGetTable(OS2Table, out var table) && table.Length >= 64 && ((table[63] & 1) != 0 || (table[62] & 2) != 0); // fsSelection

		public GlyphInk GetOrMeasure(ushort glyph)
			=> _inks.TryGetValue(glyph, out var ink) ? ink : _inks[glyph] = Measure(font, glyph);
	}

	private static GlyphInk Measure(IFont font, ushort glyph)
	{
		var ink = font.TryGetGlyphInkBounds(glyph, out var bounds) ? bounds : GlyphRunRenderer.MeasureInk(font, [glyph], [Vector2.Zero]);
		return ink.Width > 0 && ink.Height > 0
			? new(new Vector2((float)ink.Left, (float)ink.Top), new Vector2((float)ink.Right, (float)ink.Bottom))
			: new(new Vector2(float.PositiveInfinity), new Vector2(float.NegativeInfinity));
	}
}
