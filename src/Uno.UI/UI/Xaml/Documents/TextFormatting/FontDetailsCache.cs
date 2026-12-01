#nullable enable
using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Uno.Extensions;
using Uno.Foundation.Logging;
using Uno.UI;
using Microsoft.UI.Xaml.Media;
using Uno.UI.Composition.Drawing;
using Uno.UI.Xaml.Media;
using Windows.Storage;
using Windows.Storage.Helpers;
using Windows.UI.Text;
using Uno.Helpers;

namespace Microsoft.UI.Xaml.Documents.TextFormatting;

/// <remarks>
/// Font <em>resolution</em> (family/style/bytes → <see cref="IFont"/>) is delegated to the backend's
/// <see cref="IFontProvider"/> (Skia or managed system-font lookup); this cache owns the URI/manifest byte
/// loading, per-request caching, and building the <see cref="FontDetails"/> (font handle + HarfBuzz font).
/// </remarks>
internal static class FontDetailsCache
{
	private readonly record struct FontEntry(
		string Name,
		int Weight,
		FontStretch Stretch,
		FontStyle Style,
		float FontSize);

	// FontSize is continuous, so an animation requests an unbounded number of entries. Two generations keep the cache
	// O(1) and bounded: a full generation becomes the previous one, and whatever is still in use moves back on its next
	// lookup. Dropped fonts are only re-created; the typefaces behind them stay with the font provider.
	private const int MaxFontsPerGeneration = 512;

	// The font as asked for, beside what text draws with: a font that fails to load is replaced by a stand-in, and only
	// the request's own result tells a preload that it didn't load.
	private readonly record struct CachedFont(FontDetails Details, Task<FontDetails> LoadedTask, Task<IFont?> RequestedTask);

	private static Dictionary<FontEntry, CachedFont> _fonts = new();
	private static Dictionary<FontEntry, CachedFont> _previousFonts = new();
	private static readonly object _fontCacheGate = new();

	// The families of FontFamily lists, each resolved on its own: null when it doesn't resolve, so that the next family
	// is tried instead of the default font standing in. Same bounds as _fonts.
	private static Dictionary<FontEntry, Task<FontDetails?>> _listedFonts = new();
	private static Dictionary<FontEntry, Task<FontDetails?>> _previousListedFonts = new();

	// Loaded URI font files, keyed by the manifest-resolved uri (which is the source uri when there is no
	// manifest). An IFont bakes the size, so a new size of an already-loaded file must resolve synchronously —
	// otherwise it briefly renders the default font (flicker) and the memoized sync FontDetails stays wrong.
	private static readonly Dictionary<string, IFontFile> _fontFileByUri = new();
	// Manifest resolution per (source uri, weight, style, stretch): lets a warm font skip the async
	// .manifest probe so the whole resolution completes synchronously.
	private static readonly Dictionary<(string SourceUri, int Weight, FontStyle Style, FontStretch Stretch), Uri> _manifestUriCache = new();
	private static readonly object _fontDataGate = new();

	private static IFontProvider FontProvider => global::Uno.UI.Composition.Drawing.FontProvider.Current;

	/// <summary>
	/// Resolves a <c>.manifest</c> sidecar to the weight/style-specific font file when present, returning the
	/// source uri unchanged otherwise. Resolutions are cached so a warm font skips the async package probe.
	/// </summary>
	private static async Task<Uri> ResolveManifestUriAsync(Uri uri, FontWeight weight, FontStyle style, FontStretch stretch)
	{
		var key = (uri.OriginalString, weight.Weight, style, stretch);
		lock (_fontDataGate)
		{
			if (_manifestUriCache.TryGetValue(key, out var cached))
			{
				return cached;
			}
		}

		var resolved = uri;
		try
		{
			var manifestUri = new Uri(uri.OriginalString + ".manifest");
			var path = Uri.UnescapeDataString(manifestUri.PathAndQuery).TrimStart('/');
			if (await StorageFileHelper.ExistsInPackage(path))
			{
				var manifestFile = await StorageFile.GetFileFromApplicationUriAsync(manifestUri);
				using var manifestStream = await manifestFile.OpenStreamForReadAsync();
				resolved = new Uri(FontManifestHelpers.GetFamilyNameFromManifest(manifestStream, weight, style, stretch));
			}
		}
		catch (Exception e)
		{
			if (typeof(FontDetailsCache).Log().IsEnabled(LogLevel.Error))
			{
				typeof(FontDetailsCache).Log().LogError($"Failed to load font manifest for {uri}: {e}");
			}
		}

		lock (_fontDataGate)
		{
			_manifestUriCache[key] = resolved;
		}

		return resolved;
	}

	private static async Task<IFontFile?> LoadFontFileAsync(Uri uri)
	{
		if (typeof(FontDetailsCache).Log().IsEnabled(LogLevel.Debug))
		{
			typeof(FontDetailsCache).Log().LogDebug($"Fetching font from {uri}");
		}

		try
		{
			using var stream = await AppDataUriEvaluator.ToStream(uri, CancellationToken.None);
			// Loaded inline on purpose: a load that completes after the first layout makes every TextBlock using the
			// font re-measure (OnFontLoaded), which costs far more at startup than reading the file here.
			return FontProvider.LoadFontFile(stream);
		}
		catch (Exception e)
		{
			typeof(FontDetailsCache).LogError()?.Error($"Loading font from {uri} failed: {e}");
			return null;
		}
	}

	private static async Task<IFont?> GetFontInternal(
		string name,
		FontWeight weight,
		FontStretch stretch,
		FontStyle style,
		float fontSize)
	{
		var manager = FontProvider;

		// A font family can be specified as "<file-uri>#<family name>". The part after '#' selects a specific
		// family within the file, which matters for TrueType/OpenType collections (.ttc/.otc).
		var hashIndex = name.IndexOf('#');
		string? familyNameHint = null;
		if (hashIndex > 0)
		{
			familyNameHint = name.Substring(hashIndex + 1);
			name = name.Substring(0, hashIndex);
		}

		if (Uri.TryCreate(name, UriKind.Absolute, out var uri))
		{
			// Both steps complete synchronously when warm, so a new size of an already-loaded font builds
			// its IFont without ever falling back to the default font.
			var resolvedUri = await ResolveManifestUriAsync(uri, weight, style, stretch);

			IFontFile? fontFile;
			lock (_fontDataGate)
			{
				_fontFileByUri.TryGetValue(resolvedUri.OriginalString, out fontFile);
			}

			if (fontFile is null)
			{
				fontFile = await LoadFontFileAsync(resolvedUri);
				if (fontFile is null)
				{
					return null;
				}

				lock (_fontDataGate)
				{
					// Concurrent first loads of one file (e.g. several preloaded styles) must share one copy.
					if (_fontFileByUri.TryGetValue(resolvedUri.OriginalString, out var raced))
					{
						fontFile.Dispose();
						fontFile = raced;
					}
					else
					{
						_fontFileByUri[resolvedUri.OriginalString] = fontFile;
					}
				}
			}

			return fontFile.CreateFont(familyNameHint, weight, stretch, style, fontSize);
		}

		// The default family may be one the platform doesn't have (Segoe UI outside Windows): the provider's default font
		// then stands in for it, rather than the default text font being reported as failing to load.
		return await manager.MatchFamilyAsync(name, weight, stretch, style, fontSize)
			?? (string.Equals(name, FeatureConfiguration.Font.DefaultTextFontFamily, StringComparison.OrdinalIgnoreCase)
				? manager.GetDefaultFont(weight, stretch, style, fontSize)
				: null);
	}

	// A FontFamily list draws with its first family that resolves, as WinUI's composite font family takes its line metrics and
	// missing glyph from its first lookup (CCompositeFontFamily::DetermineDefaultLineMetrics, LookupNominalFontFace). A family
	// still loading holds the later ones back, as a single font that is loading does.
	private static Task<IFont?> GetFamilyFont(string name, FontWeight weight, FontStretch stretch, FontStyle style, float fontSize)
		=> FontFamily.ParseFamilyList(name) switch
		{
			null => GetFontInternal(name, weight, stretch, style, fontSize),
			[var single] => GetFontInternal(single, weight, stretch, style, fontSize),
			var families => GetFirstListedFont(families, weight, stretch, style, fontSize),
		};

	private static async Task<IFont?> GetFirstListedFont(string[] families, FontWeight weight, FontStretch stretch, FontStyle style, float fontSize)
	{
		foreach (var family in families)
		{
			// A fallback family not downloaded yet is passed over, and no miss is kept for it; a download already running for it
			// is waited for, as a font file that is loading is.
			if (FontFallback.IsFamilyToDownload(family))
			{
				if (FontFallback.GetFamilyDownload(family) is not { } download)
				{
					continue;
				}

				await download;
				if (FontFallback.GetFamilyDownloadResult(family) is not true)
				{
					continue;
				}
			}

			if (await GetListedFont(family, fontSize, weight, stretch, style) is { } font)
			{
				return font.FontHandle;
			}
		}

		return null;
	}

	private static CachedFont CreateFont(FontEntry key, FontWeight weight, FontStretch stretch, FontStyle style)
	{
		var fontTask = GetFamilyFont(key.Name, weight, stretch, style, key.FontSize);

		var canChange = !fontTask.IsCompleted; // don't read from task.IsCompleted again, it could've changed
		var font = !canChange ? fontTask.Result : null;

		if (font is not null)
		{
			var details = FontDetails.Create(font, key.FontSize);
			return new(details, AwaitDetails(fontTask, null, details, key, key.FontSize), fontTask);
		}

		if (typeof(Inline).Log().IsEnabled(LogLevel.Debug))
		{
			typeof(Inline).Log().LogDebug(canChange
				? $"{key} is still loading, using the default text font for now."
				: $"{key} could not be found, using the default text font");
		}

		// The default text font is often a URI-backed font that only the loader resolves: MatchFamily finds nothing
		// and this would end on the provider's built-in default (Skia's embedded monospace font on WASM).
		if (GetDefaultTextFont(key, weight, stretch, style) is { } defaultFont)
		{
			// The entry's details stay its placeholder once it has loaded, so take the loaded font when it is there.
			var details = defaultFont.LoadedTask.IsCompletedSuccessfully ? defaultFont.LoadedTask.Result : defaultFont.Details;
			return new(details, AwaitDetails(fontTask, defaultFont.LoadedTask, details, key, key.FontSize), fontTask);
		}

		var fallback = FontDetails.Create(
			FontProvider.MatchFamily(FeatureConfiguration.Font.DefaultTextFontFamily, weight, stretch, style, key.FontSize)
				?? FontProvider.GetDefaultFont(weight, stretch, style, key.FontSize),
			key.FontSize);
		return new(fallback, AwaitDetails(fontTask, null, fallback, key, key.FontSize), fontTask);
	}

	/// <summary>
	/// The default text font, for a family that could not be resolved, or null when the family is the default text
	/// font itself. Called with <see cref="_fontCacheGate"/> held, which is reentrant.
	/// </summary>
	private static CachedFont? GetDefaultTextFont(FontEntry key, FontWeight weight, FontStretch stretch, FontStyle style)
	{
		var defaultName = FeatureConfiguration.Font.DefaultTextFontFamily;
		if (string.IsNullOrEmpty(defaultName) || string.Equals(key.Name, defaultName, StringComparison.OrdinalIgnoreCase))
		{
			return null;
		}

		return GetCachedFont(defaultName, key.FontSize, weight, stretch, style);
	}

	private static async Task<FontDetails> AwaitDetails(Task<IFont?> task, Task<FontDetails>? defaultTask, FontDetails fallback, FontEntry key, float fontSize)
	{
		IFont? loadedFont = null;
		Exception? exception = null;

		try
		{
			loadedFont = await task;
		}
		catch (Exception e)
		{
			exception = e;
		}

		if (loadedFont is null)
		{
			// A family name the platform doesn't have quietly gets the default text font, but a provider that threw or a
			// font file that didn't load is still reported.
			if ((defaultTask is null || exception is not null || Uri.TryCreate(key.Name, UriKind.Absolute, out _))
				&& typeof(FontDetailsCache).Log().IsEnabled(LogLevel.Error))
			{
				typeof(FontDetailsCache).Log().LogError($"Failed to load {key}", exception);
			}

			return defaultTask is not null ? await defaultTask : fallback;
		}

		return FontDetails.Create(loadedFont, fontSize);
	}

	public static (FontDetails details, Task<FontDetails> loadedTask) GetFont(
		string? name,
		float fontSize,
		FontWeight weight,
		FontStretch stretch,
		FontStyle style)
	{
		var font = GetCachedFont(name, fontSize, weight, stretch, style);
		return (font.Details, font.LoadedTask);
	}

	/// <summary>
	/// Loads a font as <see cref="GetFont"/> does, and tells whether the font that loaded is the one asked for: false when
	/// a stand-in takes its place (a file that didn't load or isn't a font, a family the platform doesn't have), which text
	/// then draws with. The default text family counts as loaded when the platform's default font stands in for it.
	/// </summary>
	public static async Task<bool> LoadRequestedFontAsync(
		string? name,
		float fontSize,
		FontWeight weight,
		FontStretch stretch,
		FontStyle style)
	{
		var font = GetCachedFont(name, fontSize, weight, stretch, style);

		// LoadedTask awaits the request and never faults, so the request has completed once it has.
		await font.LoadedTask;
		return font.RequestedTask is { IsCompletedSuccessfully: true, Result: not null };
	}

	private static CachedFont GetCachedFont(
		string? name,
		float fontSize,
		FontWeight weight,
		FontStretch stretch,
		FontStyle style)
	{
		if (name == null || string.Equals(name, "XamlAutoFontFamily", StringComparison.OrdinalIgnoreCase))
		{
			name = FeatureConfiguration.Font.DefaultTextFontFamily;
		}

		var key = new FontEntry(name, weight.Weight, stretch, style, fontSize);

		lock (_fontCacheGate)
		{
			if (_fonts.TryGetValue(key, out var font))
			{
				return font;
			}

			if (!_previousFonts.Remove(key, out font))
			{
				font = CreateFont(key, weight, stretch, style);
			}

			if (_fonts.Count >= MaxFontsPerGeneration)
			{
				_previousFonts = _fonts;
				_fonts = new();
			}

			_fonts[key] = font;
			return font;
		}
	}

	/// <summary>Forgets the fonts resolved so far, so a test's fallback service is asked again. For tests.</summary>
	internal static void ClearForTests()
	{
		lock (_fontCacheGate)
		{
			_fonts.Clear();
			_previousFonts.Clear();
			_listedFonts.Clear();
			_previousListedFonts.Clear();
		}
	}

	/// <summary>
	/// One family of a FontFamily list, resolved as it would be on its own, or null when it doesn't resolve (a family the
	/// platform doesn't have, a font file that didn't load).
	/// </summary>
	public static Task<FontDetails?> GetListedFont(string family, float fontSize, FontWeight weight, FontStretch stretch, FontStyle style)
	{
		var key = new FontEntry(family, weight.Weight, stretch, style, fontSize);

		lock (_fontCacheGate)
		{
			if (_listedFonts.TryGetValue(key, out var font))
			{
				return font;
			}

			if (!_previousListedFonts.Remove(key, out font))
			{
				font = ResolveListedFont(key, weight, stretch, style);
			}

			if (_listedFonts.Count >= MaxFontsPerGeneration)
			{
				_previousListedFonts = _listedFonts;
				_listedFonts = new();
			}

			_listedFonts[key] = font;
			return font;
		}
	}

	private static async Task<FontDetails?> ResolveListedFont(FontEntry key, FontWeight weight, FontStretch stretch, FontStyle style)
	{
		try
		{
			// Null for a family the platform doesn't have: WinUI skips a family it can't find.
			return await GetFontInternal(key.Name, weight, stretch, style, key.FontSize) is { } font
				? FontDetails.Create(font, key.FontSize)
				: null;
		}
		catch (Exception e)
		{
			typeof(FontDetailsCache).LogError()?.Error($"Failed to load {key}", e);
			return null;
		}
	}

	/// <summary>
	/// The first of a FontFamily list's families that has a glyph for every codepoint of <paramref name="characters"/> (one
	/// codepoint, or a cluster), as WinUI's composite font family maps characters to its families, in order, before the
	/// system fallback (CCompositeFontFamily::CreateNew). Null when none has them, or when a family before the one that has
	/// them is still loading. <paramref name="pending"/> then names a family to lay the text out again for.
	/// </summary>
	public static FontDetails? GetListedFont(
		string[] families,
		ReadOnlySpan<char> characters,
		float fontSize,
		FontWeight weight,
		FontStretch stretch,
		FontStyle style,
		out (string family, Task font)? pending)
	{
		pending = null;
		foreach (var family in families)
		{
			var font = GetLoadedListedFont(family, fontSize, weight, stretch, style, ref pending, out var holdsBack);
			if (holdsBack)
			{
				return null;
			}

			if (font is not null && HasEveryCodepoint(font.FontHandle, characters))
			{
				return font;
			}
		}

		return null;
	}

	/// <summary>
	/// One family of a list, for the text being laid out: its font, or null while it is loading or when it can't be found. A
	/// family still loading holds the later ones back (<paramref name="holdsBack"/>), as a single font that is loading does,
	/// and is set as <paramref name="pending"/>. A fallback family not downloaded yet is passed over, with no miss kept for
	/// it; while a download for it runs, that download is set as <paramref name="pending"/> unless another family already is.
	/// </summary>
	public static FontDetails? GetLoadedListedFont(
		string family,
		float fontSize,
		FontWeight weight,
		FontStretch stretch,
		FontStyle style,
		ref (string family, Task font)? pending,
		out bool holdsBack)
	{
		holdsBack = false;
		if (FontFallback.IsFamilyToDownload(family))
		{
			if (pending is null && FontFallback.GetFamilyDownload(family) is { } download)
			{
				pending = (family, download);
			}

			return null;
		}

		var font = GetListedFont(family, fontSize, weight, stretch, style);
		if (!font.IsCompleted)
		{
			pending = (family, font);
			holdsBack = true;
			return null;
		}

		return font.Result;
	}

	internal static bool HasEveryCodepoint(IFont font, ReadOnlySpan<char> characters)
	{
		while (!characters.IsEmpty)
		{
			Rune.DecodeFromUtf16(characters, out var rune, out var length);
			if (!font.ContainsGlyph(rune.Value))
			{
				return false;
			}

			characters = characters[length..];
		}

		return true;
	}

	// The provider resolves the codepoint through the installed fonts first, then its platform fallback (e.g. the
	// browser's on-demand Noto fetch). An installed match completes synchronously, so the caller's IsCompleted
	// fast-path keeps working; only a fetch defers.
	public static Task<FontDetails?> GetFontForCodepoint(
		int codepoint,
		float fontSize,
		FontWeight weight,
		FontStretch stretch,
		FontStyle style)
		=> ToFontDetails(FontProvider.MatchCharacterAsync(codepoint, weight, stretch, style, fontSize), fontSize);

	/// <summary>A text font for a codepoint that U+FE0E asks to draw as text, or <c>null</c> when only the emoji font has it.</summary>
	public static Task<FontDetails?> GetTextPresentationFontForCodepoint(
		int codepoint,
		float fontSize,
		FontWeight weight,
		FontStretch stretch,
		FontStyle style)
		=> ToFontDetails(FontFallback.MatchTextPresentationAsync(FontProvider, codepoint, weight, stretch, style, fontSize), fontSize);

	private static Task<FontDetails?> ToFontDetails(ValueTask<IFont?> match, float fontSize)
	{
		if (match.IsCompletedSuccessfully)
		{
			var font = match.Result;
			return Task.FromResult(font is null ? null : FontDetails.CreateFallback(font, fontSize));
		}

		return Awaited(match, fontSize);

		static async Task<FontDetails?> Awaited(ValueTask<IFont?> match, float fontSize)
		{
			IFont? font;
			try
			{
				font = await match;
			}
			catch (Exception e)
			{
				typeof(UnicodeText).LogError()?.Error("Font provider failed to resolve a fallback for a codepoint", e);
				return null;
			}

			return font is null ? null : FontDetails.CreateFallback(font, fontSize);
		}
	}
}
