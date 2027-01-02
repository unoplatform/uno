#nullable enable

using System;
using System.Collections.Generic;
using System.IO;
using System.Threading.Tasks;
using Uno.Foundation.Logging;
using Windows.UI.Text;

namespace Uno.UI.Composition.Drawing;

/// <summary>
/// SkiaSharp-free <see cref="IFontProvider"/>: indexes the operating system's installed fonts by parsing each
/// face's <c>name</c>/<c>OS-2</c>/<c>head</c> tables, matches a family/style request against that index using a
/// CSS-style nearest-weight score, and produces <see cref="ManagedFont"/> handles. Codepoint fallback scans the
/// indexed faces' <c>cmap</c>s for coverage. Register as <see cref="FontProvider.Current"/> to use it.
/// </summary>
/// <remarks>
/// This is the option-A "managed system-font lookup": correct and fully portable, but it re-implements OS font
/// matching, so locale-specific family aliases and the platform's precise fallback ordering aren't reproduced.
/// The index is built lazily on first use (reads font-file headers once). On platforms with no enumerable system
/// fonts (iOS sandbox, the browser), the index is empty; pass a <c>bundledDefaultFont</c> so the provider still
/// has a guaranteed default face. Registered as any other <see cref="IFontProvider"/> via
/// <see cref="FontProvider.Current"/>.
/// </remarks>
internal sealed class ManagedFontProvider : IFontProvider
{
	private sealed record FaceEntry(string Path, int TtcIndex, string Family, int Weight, int WidthClass, bool Italic, VariationAxis[] Axes);

	private readonly object _gate = new();
	private Dictionary<string, List<FaceEntry>>? _byFamily; // family (lower-invariant) -> faces
	private List<FaceEntry>? _allFaces;

	// Optional app-bundled sfnt blob, used as the guaranteed default when no system font is available
	// (iOS/WASM); parsed once per size, and per position on its axes as well when it is a variable font.
	private readonly ManagedFontFace? _bundledDefaultFont;
	private readonly Dictionary<(float Size, VariationPosition Position), IFont?> _bundledDefaults = new();
	private readonly bool _enableFallback;
	private readonly IEnumerable<string>? _fontDirectories;

	/// <summary>Creates a system-font provider.</summary>
	/// <param name="bundledDefaultFont">
	/// Optional sfnt bytes used as the default face when the system-font index is empty (iOS/WASM). Pass the app's
	/// bundled font (e.g. Open Sans) on those platforms; leave <c>null</c> where system fonts are enumerable.
	/// </param>
	/// <param name="enableFallback">Whether codepoints the requested font lacks are resolved from other fonts.</param>
	/// <param name="fontDirectories">Where to look for installed fonts; the operating system's font directories when null.</param>
	public ManagedFontProvider(byte[]? bundledDefaultFont = null, bool enableFallback = true, IEnumerable<string>? fontDirectories = null)
	{
		_fontDirectories = fontDirectories;
		_bundledDefaultFont = bundledDefaultFont is null ? null : new ManagedFontFace(bundledDefaultFont, 0);
		_enableFallback = enableFallback;
	}

	// Loaded fonts, keyed by file + collection index + pixel size. ManagedFont bakes the pixel size into every
	// metric it reports, so the size must be part of the key exactly — rounding it aliases 14.9px onto 14px.
	// A variable face is one file for every style, so its position on the axes is part of the key too.
	private readonly Dictionary<(string Path, int TtcIndex, float Size, VariationPosition Position), ManagedFont> _loaded = new();

	// The files the loaded fonts come from, and the faces no font could be made from, which are not read again.
	private readonly Dictionary<string, ManagedFontFile> _files = new();
	private readonly HashSet<(string Path, int TtcIndex)> _unusableFaces = new();

	// Codepoint fallback results, keyed by codepoint + requested style + size.
	private readonly Dictionary<(int Codepoint, int Weight, FontStretch Stretch, FontStyle Style, float Size), IFont?> _matchCharacterCache = new();

	// Default-font family preference, first present wins.
	private static readonly string[] _defaultFamilies =
	{
		"Segoe UI", "Arial", "Helvetica", "Roboto", "Noto Sans", "DejaVu Sans",
		"Liberation Sans", "Ubuntu", "Cantarell", "FreeSans",
	};

	public IFont? CreateFont(byte[] data, string? familyNameHint, FontWeight weight, FontStretch stretch, FontStyle style, float fontSize)
		=> new ManagedFontFile(data).CreateFont(familyNameHint, weight, stretch, style, fontSize);

	public IFontFile LoadFontFile(Stream stream) => ManagedFontFile.Load(stream);

	/// <summary>The index of the collection face whose family matches the hint (matters for .ttc/.otc), or 0.</summary>
	internal static int FindFace(byte[] data, string? familyNameHint)
	{
		if (!string.IsNullOrEmpty(familyNameHint))
		{
			foreach (var (_, family, _, _, _, index, _) in ParseFaces(data))
			{
				if (string.Equals(family, familyNameHint, StringComparison.OrdinalIgnoreCase))
				{
					return index;
				}
			}
		}

		return 0;
	}

	public IFont? MatchFamily(string familyName, FontWeight weight, FontStretch stretch, FontStyle style, float fontSize)
	{
		EnsureIndex();

		if (!_byFamily!.TryGetValue(familyName.ToLowerInvariant(), out var faces) || faces.Count == 0)
		{
			return null;
		}

		var best = PickBestFace(faces, weight, stretch, style);
		return best is null ? null : Load(best, fontSize, weight, stretch, style);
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
		lock (_gate)
		{
			if (_matchCharacterCache.TryGetValue(key, out var cached))
			{
				return new ValueTask<IFont?>(cached);
			}
		}

		EnsureIndex();

		IFont? result = null;
		foreach (var face in _allFaces!)
		{
			if (CoversCodepoint(face, codepoint, fontSize))
			{
				// Coverage is found in enumeration order, which says nothing about the requested style; re-resolve
				// the family it landed in so a bold run keeps its weight (the matched face stands if none does).
				result = MatchStyledFamily(face.Family, codepoint, weight, stretch, style, fontSize)
					?? Load(face, fontSize, weight, stretch, style);
				break;
			}
		}

		if (result is null)
		{
			// Not among the indexed OS fonts — hand off to the shared platform fallback (browser Noto / Android system).
			return FontFallback.MatchCharacterAsync(this, codepoint, weight, stretch, style, fontSize);
		}

		lock (_gate)
		{
			_matchCharacterCache[key] = result;
		}

		return new ValueTask<IFont?>(result);
	}

	public IFont GetDefaultFont(FontWeight weight, FontStretch stretch, FontStyle style, float fontSize)
	{
		EnsureIndex();

		foreach (var family in _defaultFamilies)
		{
			if (MatchFamily(family, weight, stretch, style, fontSize) is { } font)
			{
				return font;
			}
		}

		// Any usable face, in enumeration order.
		foreach (var face in _allFaces!)
		{
			if (Load(face, fontSize, weight, stretch, style) is { } font)
			{
				return font;
			}
		}

		// No system fonts (iOS/WASM): fall back to the app-bundled default face if one was supplied.
		if (GetBundledDefault(weight, stretch, style, fontSize) is { } bundled)
		{
			return bundled;
		}

		throw new InvalidOperationException("No usable system font was found and no bundled default font was provided to the managed font provider.");
	}

	private IFont? GetBundledDefault(FontWeight weight, FontStretch stretch, FontStyle style, float fontSize)
	{
		if (_bundledDefaultFont is not { } face)
		{
			return null;
		}

		var position = VariationPosition.Create(face.Axes, weight, stretch, style);
		var key = (fontSize, position);
		lock (_gate)
		{
			if (_bundledDefaults.TryGetValue(key, out var cached))
			{
				return cached;
			}

			var font = ManagedFont.TryCreate(face, fontSize, position, out var created) ? created : null;
			_bundledDefaults[key] = font;
			return font;
		}
	}

	private ManagedFont? Load(FaceEntry face, float fontSize, FontWeight weight, FontStretch stretch, FontStyle style)
		=> Load(face, fontSize, VariationPosition.Create(face.Axes, weight, stretch, style));

	// Coverage doesn't depend on the style, so a scan over many faces only needs the default instance of each.
	private bool CoversCodepoint(FaceEntry face, int codepoint, float fontSize)
		=> Load(face, fontSize, VariationPosition.CreateDefault(face.Axes))?.ContainsGlyph(codepoint) == true;

	private ManagedFont? Load(FaceEntry face, float fontSize, in VariationPosition position)
	{
		var key = (face.Path, face.TtcIndex, fontSize, position);
		ManagedFontFile? file;
		lock (_gate)
		{
			if (_loaded.TryGetValue(key, out var cached))
			{
				return cached;
			}

			if (_unusableFaces.Contains((face.Path, face.TtcIndex)))
			{
				return null;
			}

			_files.TryGetValue(face.Path, out file);
		}

		// Read outside the lock, so that a slow disk doesn't hold up the lookups of other threads.
		file ??= ReadFile(face.Path);

		lock (_gate)
		{
			// Another thread may have loaded the same font in the meantime.
			if (_loaded.TryGetValue(key, out var loaded))
			{
				return loaded;
			}

			if (_files.TryGetValue(face.Path, out var shared))
			{
				file = shared;
			}

			if (file is not null && ManagedFont.TryCreate(file.GetFace(face.TtcIndex), fontSize, position, out var font))
			{
				_files[face.Path] = file;
				_loaded[key] = font;
				return font;
			}

			_unusableFaces.Add((face.Path, face.TtcIndex));
			return null;
		}
	}

	private ManagedFontFile? ReadFile(string path)
	{
		try
		{
			return new ManagedFontFile(File.ReadAllBytes(path));
		}
		catch (Exception e) when (e is IOException or UnauthorizedAccessException)
		{
			if (this.Log().IsEnabled(LogLevel.Warning))
			{
				this.Log().Warn($"The font file '{path}' can't be read, so it is skipped: {e.Message}");
			}

			return null;
		}
	}

	/// <summary>
	/// Resolves <paramref name="family"/> for the requested style, or <c>null</c> when no face of that family
	/// covers <paramref name="codepoint"/> (a family can be listed for a face that lacks the character).
	/// </summary>
	private IFont? MatchStyledFamily(string family, int codepoint, FontWeight weight, FontStretch stretch, FontStyle style, float fontSize)
	{
		if (family.Length == 0 || !_byFamily!.TryGetValue(family.ToLowerInvariant(), out var faces))
		{
			return null;
		}

		FaceEntry? best = null;
		var bestScore = int.MaxValue;
		foreach (var face in faces)
		{
			var score = StyleScore(face, weight, stretch, style);
			if (score < bestScore && CoversCodepoint(face, codepoint, fontSize))
			{
				bestScore = score;
				best = face;
			}
		}

		return best is null ? null : Load(best, fontSize, weight, stretch, style);
	}

	// Nearest match: an italic mismatch is the heaviest penalty, then weight distance, then width distance.
	private static FaceEntry? PickBestFace(List<FaceEntry> faces, FontWeight weight, FontStretch stretch, FontStyle style)
	{
		FaceEntry? best = null;
		var bestScore = int.MaxValue;
		foreach (var face in faces)
		{
			var score = StyleScore(face, weight, stretch, style);
			if (score < bestScore)
			{
				bestScore = score;
				best = face;
			}
		}

		return best;
	}

	private static int StyleScore(FaceEntry face, FontWeight weight, FontStretch stretch, FontStyle style)
	{
		var weightDistance = Math.Abs(face.Weight - weight.Weight);
		var widthDistance = Math.Abs(face.WidthClass - ToWidthClass(stretch));
		var slanted = style is FontStyle.Italic or FontStyle.Oblique;
		var matchesSlant = face.Italic == slanted;

		// A variable face is as far from the request as the nearest position on its axis.
		foreach (var axis in face.Axes)
		{
			var position = axis.GetPosition(weight, stretch, style);
			switch (axis.Tag)
			{
				case VariableFontAxes.Weight:
					weightDistance = (int)Math.Abs(position - weight.Weight);
					break;
				case VariableFontAxes.Width:
					// Most width classes are 12.5 apart on the axis.
					widthDistance = (int)MathF.Round(Math.Abs(position - VariableFontAxes.ToWidth(stretch)) / 12.5f);
					break;
				default:
					matchesSlant |= (position != 0f) == slanted;
					break;
			}
		}

		return weightDistance + widthDistance * 100 + (matchesSlant ? 0 : 100_000);
	}

	private void EnsureIndex()
	{
		lock (_gate)
		{
			if (_byFamily is not null)
			{
				return;
			}

			var byFamily = new Dictionary<string, List<FaceEntry>>();
			var allFaces = new List<FaceEntry>();

			foreach (var dir in _fontDirectories ?? GetFontDirectories())
			{
				IEnumerable<string> files;
				try
				{
					files = Directory.EnumerateFiles(dir, "*", SearchOption.AllDirectories);
				}
				catch
				{
					continue;
				}

				foreach (var file in files)
				{
					var ext = Path.GetExtension(file);
					if (!IsFontFile(ext))
					{
						continue;
					}

					byte[] data;
					try
					{
						data = File.ReadAllBytes(file);
					}
					catch
					{
						continue;
					}

					foreach (var (_, family, weight, widthClass, italic, ttcIndex, axes) in ParseFaces(data))
					{
						if (family.Length == 0)
						{
							continue;
						}

						var entry = new FaceEntry(file, ttcIndex, family, weight, widthClass, italic, axes);
						allFaces.Add(entry);

						var famKey = family.ToLowerInvariant();
						if (!byFamily.TryGetValue(famKey, out var list))
						{
							byFamily[famKey] = list = new List<FaceEntry>();
						}
						list.Add(entry);
					}
				}
			}

			_byFamily = byFamily;
			_allFaces = allFaces;
		}
	}

	private static bool IsFontFile(string ext) =>
		ext.Equals(".ttf", StringComparison.OrdinalIgnoreCase) ||
		ext.Equals(".otf", StringComparison.OrdinalIgnoreCase) ||
		ext.Equals(".ttc", StringComparison.OrdinalIgnoreCase) ||
		ext.Equals(".otc", StringComparison.OrdinalIgnoreCase);

	// Yields (sfntOffset, family, weight, widthClass, italic, ttcIndex, axes) for each face in the file.
	private static IEnumerable<(int Offset, string Family, int Weight, int WidthClass, bool Italic, int TtcIndex, VariationAxis[] Axes)> ParseFaces(byte[] data)
	{
		var offsets = new List<int>();
		if (data.Length >= 16 && ManagedFont.U32(data, 0) == 0x74746366) // 'ttcf'
		{
			var count = (int)ManagedFont.U32(data, 8);
			for (var i = 0; i < count && 12 + i * 4 + 4 <= data.Length; i++)
			{
				offsets.Add((int)ManagedFont.U32(data, 12 + i * 4));
			}
		}
		else
		{
			offsets.Add(0);
		}

		for (var faceIndex = 0; faceIndex < offsets.Count; faceIndex++)
		{
			var baseOffset = offsets[faceIndex];
			if (baseOffset < 0 || baseOffset + 12 > data.Length)
			{
				continue;
			}

			int name = 0, os2 = 0, head = 0;
			var numTables = ManagedFont.U16(data, baseOffset + 4);
			var dir = baseOffset + 12;
			for (var i = 0; i < numTables && dir + 16 <= data.Length; i++, dir += 16)
			{
				var offset = (int)ManagedFont.U32(data, dir + 8);
				switch (ManagedFont.U32(data, dir))
				{
					case 0x6E616D65: name = offset; break; // 'name'
					case 0x4F532F32: os2 = offset; break;  // 'OS/2'
					case 0x68656164: head = offset; break; // 'head'
				}
			}

			var family = name != 0 ? ManagedFont.ParseFamilyName(data, name) : string.Empty;

			int weight = 400, widthClass = 5;
			var italic = false;
			if (os2 != 0 && os2 + 64 <= data.Length)
			{
				weight = ManagedFont.U16(data, os2 + 4);
				widthClass = ManagedFont.U16(data, os2 + 6);
				italic = (ManagedFont.U16(data, os2 + 62) & 0x01) != 0; // fsSelection ITALIC
			}
			else if (head != 0 && head + 46 <= data.Length)
			{
				italic = (ManagedFont.U16(data, head + 44) & 0x02) != 0; // macStyle italic
			}

			yield return (baseOffset, family, weight, widthClass, italic, faceIndex, ManagedFontFace.ReadAxes(data, baseOffset));
		}
	}

	private static int ToWidthClass(FontStretch stretch) => stretch switch
	{
		FontStretch.UltraCondensed => 1,
		FontStretch.ExtraCondensed => 2,
		FontStretch.Condensed => 3,
		FontStretch.SemiCondensed => 4,
		FontStretch.SemiExpanded => 6,
		FontStretch.Expanded => 7,
		FontStretch.ExtraExpanded => 8,
		FontStretch.UltraExpanded => 9,
		_ => 5, // Normal / Undefined
	};

	private static IEnumerable<string> GetFontDirectories()
	{
		if (OperatingSystem.IsBrowser())
		{
			// The browser sandbox exposes no OS font directory. This filesystem resolver finds nothing here;
			// WebAssembly needs a bundled-font resolver instead (see the drawing-backend doc). Fail soft: an
			// empty index means MatchFamily/MatchCharacter return null and the caller falls back.
			yield break;
		}

		if (OperatingSystem.IsWindows())
		{
			yield return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "Fonts");
			var localAppData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
			if (localAppData.Length > 0)
			{
				yield return Path.Combine(localAppData, "Microsoft", "Windows", "Fonts");
			}
		}
		else if (OperatingSystem.IsMacOS() || OperatingSystem.IsMacCatalyst() || OperatingSystem.IsIOS())
		{
			yield return "/System/Library/Fonts";
			yield return "/Library/Fonts";
			yield return Path.Combine(Home(), "Library", "Fonts");
		}
		else if (OperatingSystem.IsAndroid())
		{
			yield return "/system/fonts";
			yield return "/system/font";
			yield return "/data/fonts";
		}
		else // Linux and other Unix
		{
			yield return "/usr/share/fonts";
			yield return "/usr/local/share/fonts";
			yield return Path.Combine(Home(), ".fonts");
			yield return Path.Combine(Home(), ".local", "share", "fonts");
		}
	}

	private static string Home() => Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
}
