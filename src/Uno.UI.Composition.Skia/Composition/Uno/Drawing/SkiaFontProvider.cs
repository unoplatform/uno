#nullable enable

using System;
using System.Buffers;
using System.Collections.Generic;
using System.IO;
using System.Threading.Tasks;
using SkiaSharp;
using Uno.Foundation.Logging;
using Windows.UI.Text;

namespace Uno.UI.Composition.Drawing;

/// <summary>
/// Default <see cref="IFontProvider"/>: resolves fonts through SkiaSharp (<c>SKTypeface</c>/<c>SKFontManager</c>)
/// and wraps the result in a <see cref="SkiaFont"/>, so the text layer above talks only to <see cref="IFont"/>.
/// </summary>
internal sealed class SkiaFontProvider : IFontProvider
{
	// Standard OpenType variation axes that map to the WinUI font properties.
	private static readonly SKFourByteTag WeightAxis = SKFourByteTag.Parse("wght");
	private static readonly SKFourByteTag WidthAxis = SKFourByteTag.Parse("wdth");
	private static readonly SKFourByteTag ItalicAxis = SKFourByteTag.Parse("ital");
	private static readonly SKFourByteTag SlantAxis = SKFourByteTag.Parse("slnt");

	// Upper bound on the number of faces probed in a font collection; guards against a malformed file
	// (or a backend that doesn't return null past the last face) causing an unbounded loop.
	private const int MaxFontCollectionFaces = 256;

	// Surfaces carry no pixel geometry, so subpixel edging never produced LCD text; on DirectWrite it only made the
	// grayscale masks lighter and softer than WinUI's. Other scalers keep their edging until measured.
	internal static readonly SKFontEdging TextEdging = OperatingSystem.IsWindows() ? SKFontEdging.Antialias : SKFontEdging.SubpixelAntialias;

	// Skia's font manager and scaler on Apple platforms (Mac Catalyst counts as iOS).
	internal static readonly bool UsesCoreText = OperatingSystem.IsMacOS() || OperatingSystem.IsIOS() || OperatingSystem.IsTvOS();

	// Caches codepoint fallback resolution: the SKFontManager.MatchCharacter lookup is comparatively expensive,
	// and a stable IFont instance lets the FontDetails cache dedupe. Keyed by codepoint + requested style + size.
	private readonly Dictionary<(int Codepoint, int Weight, FontStretch Stretch, FontStyle Style, float Size), IFont?> _matchCharacterCache = new();
	// Second level keyed by the resolved family: distinct codepoints matching the same physical font must share
	// one IFont instance, or segment grouping sees a font change between every glyph and breaks contextual
	// shaping (e.g. Arabic joining).
	private readonly Dictionary<(string Family, int Weight, FontStretch Stretch, FontStyle Style, float Size), IFont> _matchedFamilyCache = new();
	private readonly object _matchCharacterGate = new();
	// Codepoints whose installed match is a face without sfnt tables: later lookups go straight to the shared fallback.
	private readonly HashSet<int> _tableLessMatches = new();
	private readonly HashSet<string> _loggedTableLessFamilies = new();
	// Typefaces don't depend on the size, so a new FontSize only costs an SKFont. A miss is cached too: the
	// "still loading" path probes a family that isn't installed once per size.
	private readonly Dictionary<(string Family, int Weight, FontStretch Stretch, FontStyle Style), SkiaFontFace?> _familyFaces = new();
	private readonly Dictionary<(int Weight, FontStretch Stretch, FontStyle Style), SkiaFontFace> _defaultFaces = new();
	private readonly Dictionary<(string Family, string PostScriptName, int Weight, FontStretch Stretch, FontStyle Style), SkiaFontFace> _matchedFaces = new();
	private readonly object _facesGate = new();
	private readonly bool _enableFallback;

	public SkiaFontProvider(bool enableFallback = true) => _enableFallback = enableFallback;

	public IFont? CreateFont(byte[] data, string? familyNameHint, FontWeight weight, FontStretch stretch, FontStyle style, float fontSize)
	{
		using var skData = SKData.CreateCopy(data);
		return CreateFont(skData, familyNameHint, weight, stretch, style, fontSize);
	}

	public IFontFile LoadFontFile(Stream stream) => new SkiaFontFile(ReadToNativeData(stream));

	private static SKData ReadToNativeData(Stream stream)
	{
		// Straight into native memory: a managed staging copy would be a large-object-heap array per font file,
		// charged against the gen2 budget on the startup preload path.
		if (stream.CanSeek)
		{
			var length = checked((int)(stream.Length - stream.Position));
			var data = SKData.Create(length);
			try
			{
				unsafe
				{
					stream.ReadExactly(new Span<byte>((void*)data.Data, length));
				}

				return data;
			}
			catch
			{
				data.Dispose();
				throw;
			}
		}

		using var native = new SKDynamicMemoryWStream();
		var buffer = ArrayPool<byte>.Shared.Rent(81920);
		try
		{
			int read;
			while ((read = stream.Read(buffer, 0, buffer.Length)) > 0)
			{
				native.Write(buffer, read);
			}
		}
		finally
		{
			ArrayPool<byte>.Shared.Return(buffer);
		}

		return native.DetachAsData();
	}

	private static IFont? CreateFont(SKData skData, string? familyNameHint, FontWeight weight, FontStretch stretch, FontStyle style, float fontSize)
	{
		var face = CreateFace(skData, familyNameHint, weight, stretch, style);
		return face is null ? null : MakeFont(face, fontSize);
	}

	private static SkiaFontFace? CreateFace(SKData skData, string? familyNameHint, FontWeight weight, FontStretch stretch, FontStyle style)
	{
		var typeface = string.IsNullOrEmpty(familyNameHint)
			? SKTypeface.FromData(skData, 0)
			: SelectFaceByFamily(skData, familyNameHint);

		return typeface is null || !SkiaFontFace.HasFontTables(typeface)
			? null
			: new SkiaFontFace(ApplyVariableFontAxes(typeface, weight, stretch, style));
	}

	public IFont? MatchFamily(string familyName, FontWeight weight, FontStretch stretch, FontStyle style, float fontSize)
	{
		var face = GetFamilyFace(familyName, weight, stretch, style);
		return face is null ? null : MakeFont(face, fontSize);
	}

	private SkiaFontFace? GetFamilyFace(string familyName, FontWeight weight, FontStretch stretch, FontStyle style)
	{
		var key = (familyName, weight.Weight, stretch, style);
		lock (_facesGate)
		{
			if (!_familyFaces.TryGetValue(key, out var face))
			{
				// FromFamilyName substitutes the font manager's default typeface for an unknown family rather than
				// failing (on WASM that is Skia's embedded monospace font), so ask the font manager first. It may also
				// return null (https://github.com/mono/SkiaSharp/issues/1058) or an empty typeface on some platforms when
				// the family isn't found; treat both as "not found".
				var typeface = FamilyExists(familyName)
					? SKTypeface.FromFamilyName(familyName, weight.ToSkiaWeight(), stretch.ToSkiaWidth(), style.ToSkiaSlant())
					: null;
				// A face without sfnt tables (a Type 1 file of the family, as fontconfig may pick) can't be shaped either.
				face = typeface is null || typeface.IsEmpty || !SkiaFontFace.HasFontTables(typeface)
					? null
					: new SkiaFontFace(ApplyVariableFontAxes(typeface, weight, stretch, style));
				_familyFaces[key] = face;
			}

			return face;
		}
	}

	private static bool FamilyExists(string familyName)
	{
		// CoreText's FromFamilyName maps these CSS generic names to Helvetica, Times and Courier, but its family
		// lookup doesn't (map_css_names in SkFontMgr_mac_ct.cpp), so they count as present there.
		if ((OperatingSystem.IsMacOS() || OperatingSystem.IsIOS() || OperatingSystem.IsTvOS() || OperatingSystem.IsMacCatalyst())
			&& familyName is "sans-serif" or "serif" or "monospace")
		{
			return true;
		}

		using var styles = SKFontManager.Default.GetFontStyles(familyName);
		return styles is { Count: > 0 };
	}

	public async ValueTask<IFont?> MatchFamilyAsync(string familyName, FontWeight weight, FontStretch stretch, FontStyle style, float fontSize)
		=> (_enableFallback ? await FontFallback.MatchFamilyAsync(this, familyName, weight, stretch, style, fontSize) : null)
			?? MatchFamily(familyName, weight, stretch, style, fontSize);

	public ValueTask<IFont?> MatchCharacterAsync(int codepoint, FontWeight weight, FontStretch stretch, FontStyle style, float fontSize)
	{
		if (!_enableFallback)
		{
			return default;
		}

		var key = (codepoint, weight.Weight, stretch, style, fontSize);
		lock (_matchCharacterGate)
		{
			if (_matchCharacterCache.TryGetValue(key, out var cached))
			{
				return new ValueTask<IFont?>(cached);
			}
		}

		bool tableLess;
		lock (_matchCharacterGate)
		{
			tableLess = _tableLessMatches.Contains(codepoint);
		}

		var typeface = tableLess ? null : SKFontManager.Default.MatchCharacter(codepoint);
		if (typeface is not null && !SkiaFontFace.HasFontTables(typeface))
		{
			// A face without sfnt tables (a Type 1 or bitmap font, which fontconfig matches on Linux) can't be shaped:
			// HarfBuzz reads every table from it. Look further, as for a character no installed font covers.
			lock (_matchCharacterGate)
			{
				_tableLessMatches.Add(codepoint);
				if (_loggedTableLessFamilies.Add(typeface.FamilyName) && this.Log().IsEnabled(LogLevel.Debug))
				{
					this.Log().Debug($"Font fallback skips '{typeface.FamilyName}' (first for U+{codepoint:X4}): it has no sfnt tables to shape with.");
				}
			}

			typeface = null;
		}

		if (typeface is null)
		{
			// Not among the installed fonts — hand off to the shared platform fallback (browser Noto / Android system).
			return FontFallback.MatchCharacterAsync(this, codepoint, weight, stretch, style, fontSize);
		}

		IFont? familyFont;
		var familyKey = (typeface.FamilyName, weight.Weight, stretch, style, fontSize);
		lock (_matchCharacterGate)
		{
			_matchedFamilyCache.TryGetValue(familyKey, out familyFont);
		}

		// The family entry was verified against some other codepoint, so its styled face may not cover this one;
		// reusing it unchecked would render .notdef. MatchCharacter also ignores the requested style, so re-resolve
		// the family it found for the run's weight/stretch/style; the matched face stands when no styled face covers it.
		var font = familyFont is not null && familyFont.ContainsGlyph(codepoint)
			? familyFont
			: MatchStyledFamily(typeface.FamilyName, codepoint, weight, stretch, style, fontSize)
				?? MakeFont(GetMatchedFace(typeface, weight, stretch, style), fontSize);

		lock (_matchCharacterGate)
		{
			// A per-codepoint fallback must not displace the family entry — the codepoints it does serve have to keep
			// sharing that one instance, or segment grouping breaks contextual shaping.
			if (familyFont is null)
			{
				_matchedFamilyCache[familyKey] = font;
			}

			_matchCharacterCache[key] = font;
		}

		return new ValueTask<IFont?>(font);
	}

	public IFont GetDefaultFont(FontWeight weight, FontStretch stretch, FontStyle style, float fontSize)
	{
		var key = (weight.Weight, stretch, style);
		SkiaFontFace? face;
		lock (_facesGate)
		{
			if (!_defaultFaces.TryGetValue(key, out face))
			{
				var typeface = SKTypeface.FromFamilyName(null, weight.ToSkiaWeight(), stretch.ToSkiaWidth(), style.ToSkiaSlant())
					?? SKTypeface.FromFamilyName(null);
				_defaultFaces[key] = face = new SkiaFontFace(typeface);
			}
		}

		return MakeFont(face, fontSize);
	}

	private SkiaFontFace GetMatchedFace(SKTypeface typeface, FontWeight weight, FontStretch stretch, FontStyle style)
	{
		var key = (typeface.FamilyName, typeface.PostScriptName, weight.Weight, stretch, style);
		lock (_facesGate)
		{
			if (!_matchedFaces.TryGetValue(key, out var face))
			{
				_matchedFaces[key] = face = new SkiaFontFace(ApplyVariableFontAxes(typeface, weight, stretch, style));
			}

			return face;
		}
	}

	/// <summary>
	/// Resolves <paramref name="familyName"/> for the requested style, or <c>null</c> when the family is unknown or
	/// its styled face no longer covers <paramref name="codepoint"/> (family lookup can land on a default face).
	/// </summary>
	private IFont? MatchStyledFamily(string familyName, int codepoint, FontWeight weight, FontStretch stretch, FontStyle style, float fontSize)
	{
		if (string.IsNullOrEmpty(familyName))
		{
			return null;
		}

		var face = GetFamilyFace(familyName, weight, stretch, style);
		if (face is null)
		{
			return null;
		}

		// Coverage is probed on the SKFont, before it is wrapped: the typeface-level lookups are obsolete in this
		// SkiaSharp, and a styled face can drop blocks the matched one had -- returning it then renders .notdef.
		var skFont = CreateSKFont(face, fontSize);
		if (!skFont.ContainsGlyph(codepoint))
		{
			skFont.Dispose();
			return null;
		}

		return new SkiaFont(skFont, face);
	}

	private static IFont MakeFont(SkiaFontFace face, float fontSize) => new SkiaFont(CreateSKFont(face, fontSize), face);

	private static SKFont CreateSKFont(SkiaFontFace face, float fontSize) => CreateSKFont(face.Typeface, fontSize);

	internal static SKFont CreateSKFont(SKTypeface typeface, float fontSize) => new(typeface, fontSize)
	{
		Edging = TextEdging,
		Subpixel = true,
	};

	/// <summary>
	/// Loads face 0 of <paramref name="data"/>. If the file is a TrueType/OpenType collection (.ttc/.otc),
	/// returns the face whose family or PostScript name matches <paramref name="familyNameHint"/>, falling back
	/// to face 0 when none match.
	/// </summary>
	private static SKTypeface? SelectFaceByFamily(SKData data, string familyNameHint)
	{
		var typeface = SKTypeface.FromData(data, 0);
		if (typeface is null || FaceMatches(typeface, familyNameHint))
		{
			return typeface;
		}

		for (var index = 1; index < MaxFontCollectionFaces; index++)
		{
			var candidate = SKTypeface.FromData(data, index);
			if (candidate is null)
			{
				break; // No more faces in the collection.
			}

			if (FaceMatches(candidate, familyNameHint))
			{
				typeface.Dispose();
				return candidate;
			}

			candidate.Dispose();
		}

		return typeface; // The hint didn't match any face; use the default face.
	}

	private static bool FaceMatches(SKTypeface typeface, string familyNameHint) =>
		string.Equals(typeface.FamilyName, familyNameHint, StringComparison.OrdinalIgnoreCase) ||
		string.Equals(typeface.PostScriptName, familyNameHint, StringComparison.OrdinalIgnoreCase);

	/// <summary>
	/// If <paramref name="typeface"/> is a variable font, returns an instance positioned on its weight/width/
	/// slant/italic axes to match the requested style. Static fonts (and fonts already at the requested
	/// position) are returned unchanged.
	/// </summary>
	private static SKTypeface ApplyVariableFontAxes(SKTypeface typeface, FontWeight weight, FontStretch stretch, FontStyle style)
	{
		try
		{
			var axes = typeface.VariationDesignParameters;
			if (axes is not { Length: > 0 })
			{
				return typeface; // Not a variable font.
			}

			List<SKFontVariationPositionCoordinate>? coordinates = null;
			foreach (var axis in axes)
			{
				float target;
				if (axis.Tag == WeightAxis)
				{
					target = weight.Weight;
				}
				else if (axis.Tag == WidthAxis)
				{
					target = stretch.ToVariableFontWidth();
				}
				else if (axis.Tag == ItalicAxis)
				{
					target = style == FontStyle.Italic ? 1f : 0f;
				}
				else if (axis.Tag == SlantAxis)
				{
					// The slnt axis is the slant in counter-clockwise degrees; italic/oblique fonts slant the
					// other way, so a typical oblique sits around -10° (clamped to what the font allows).
					target = style is FontStyle.Italic or FontStyle.Oblique ? -10f : 0f;
				}
				else
				{
					continue; // Leave any other axis (e.g. opsz) at its default.
				}

				target = Math.Clamp(target, Math.Min(axis.Min, axis.Max), Math.Max(axis.Min, axis.Max));
				if (Math.Abs(target - axis.Default) < 0.01f)
				{
					continue; // Already at the default for this axis.
				}

				(coordinates ??= new()).Add(new SKFontVariationPositionCoordinate { Axis = axis.Tag, Value = target });
			}

			if (coordinates is null)
			{
				return typeface; // Nothing to adjust.
			}

			var arguments = new SKFontArguments();
			arguments.VariationDesignPosition = coordinates.ToArray();

			// For a face inside a collection (.ttc/.otc), Clone() silently ignores the requested variation
			// unless the source face's collection index is carried in the arguments (it defaults to 0).
			using (typeface.OpenStream(out var ttcIndex))
			{
				arguments.CollectionIndex = ttcIndex;
			}

			return typeface.Clone(arguments) ?? typeface;
		}
		catch
		{
			return typeface;
		}
	}

	/// <summary>A font file held in one native buffer; every typeface built from it references that buffer rather than copying it.</summary>
	private sealed class SkiaFontFile : IFontFile
	{
		private readonly SKData _data;
		private readonly Dictionary<(string? FamilyNameHint, int Weight, FontStretch Stretch, FontStyle Style), SkiaFontFace?> _faces = new();

		public SkiaFontFile(SKData data) => _data = data;

		public IFont? CreateFont(string? familyNameHint, FontWeight weight, FontStretch stretch, FontStyle style, float fontSize)
		{
			var key = (familyNameHint, weight.Weight, stretch, style);
			SkiaFontFace? face;
			lock (_faces)
			{
				if (!_faces.TryGetValue(key, out face))
				{
					_faces[key] = face = CreateFace(_data, familyNameHint, weight, stretch, style);
				}
			}

			return face is null ? null : MakeFont(face, fontSize);
		}

		public void Dispose() => _data.Dispose();
	}
}

internal static class SkiaFontStyleExtensions
{
	public static SKFontStyleWeight ToSkiaWeight(this FontWeight weight) => (SKFontStyleWeight)weight.Weight;

	public static SKFontStyleSlant ToSkiaSlant(this FontStyle style) => style switch
	{
		FontStyle.Italic => SKFontStyleSlant.Italic,
		FontStyle.Oblique => SKFontStyleSlant.Oblique,
		_ => SKFontStyleSlant.Upright,
	};

	public static SKFontStyleWidth ToSkiaWidth(this FontStretch stretch) => stretch switch
	{
		FontStretch.UltraCondensed => SKFontStyleWidth.UltraCondensed,
		FontStretch.ExtraCondensed => SKFontStyleWidth.ExtraCondensed,
		FontStretch.Condensed => SKFontStyleWidth.Condensed,
		FontStretch.SemiCondensed => SKFontStyleWidth.SemiCondensed,
		FontStretch.SemiExpanded => SKFontStyleWidth.SemiExpanded,
		FontStretch.Expanded => SKFontStyleWidth.Expanded,
		FontStretch.ExtraExpanded => SKFontStyleWidth.ExtraExpanded,
		FontStretch.UltraExpanded => SKFontStyleWidth.UltraExpanded,
		_ => SKFontStyleWidth.Normal,
	};

	public static float ToVariableFontWidth(this FontStretch stretch) => stretch switch
	{
		FontStretch.UltraCondensed => 50f,
		FontStretch.ExtraCondensed => 62.5f,
		FontStretch.Condensed => 75f,
		FontStretch.SemiCondensed => 87.5f,
		FontStretch.SemiExpanded => 112.5f,
		FontStretch.Expanded => 125f,
		FontStretch.ExtraExpanded => 150f,
		FontStretch.UltraExpanded => 200f,
		_ => 100f, // Normal / Undefined
	};
}
