#nullable enable

using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Windows.UI.Text;
using Uno.Foundation.Logging;

namespace Uno.UI.Composition.Drawing;

/// <summary>
/// The default providers' fallback: what to render when neither the requested family nor the backend's own
/// installed-font lookup covers a codepoint. Backend-agnostic — it drives the given <see cref="IFontProvider"/>'s own
/// <see cref="IFontProvider.CreateFont"/>/<see cref="IFont.ContainsGlyph"/>, so both the Skia and managed providers get
/// the same fallback. Platform-selected at runtime: the browser fetches Noto fonts on demand (no broadly-covering
/// installed fonts there); Android scans its bundled system fonts; other platforms rely on the backend lookup and add
/// nothing here. Public so a backend provider (which stands only on this assembly's public seam) can reuse it from its
/// <see cref="IFontProvider.MatchFamilyAsync"/>/<see cref="IFontProvider.MatchCharacterAsync"/>; a third-party provider
/// may call it or supply its own fallback.
/// </summary>
public static class FontFallback
{
	private static IFontFallbackService? _noto;

	/// <summary>Replaces the browser's fallback (null restores it), forgetting the fonts loaded so far. For tests.</summary>
	internal static void SetFallbackServiceForTests(IFontFallbackService? service)
	{
		lock (_fetchedGate)
		{
			_noto = service;
			_fetched.Clear();
			_files.Clear();
			_pendingFiles.Clear();
		}
	}
	// One IFont per resolved family+style: text segmentation breaks wherever the font instance changes, so
	// minting a new one per codepoint would split a fallback run into single-character segments and lose the
	// shaping across them (joining scripts render disconnected).
	private static readonly Dictionary<(IFontProvider, string, FontWeight, FontStretch, FontStyle, float), IFont?> _fetched = new();
	// One loaded file per family: each size and style is built from it, rather than loading the family's bytes again.
	private static readonly Dictionary<(IFontProvider, string), IFontFile?> _files = new();
	// The family's file while its bytes are requested and loaded, so callers for other sizes wait for it rather than ask again.
	private static readonly Dictionary<(IFontProvider, string), Task<(bool Loaded, IFontFile? File)>> _pendingFiles = new();
	private static readonly object _fetchedGate = new();
	// What the lookup in progress wants beyond the codepoint. It goes through the registered provider like every other lookup
	// (one that is created with fallback off, or that never calls this class, fetches nothing), whose public methods can't carry
	// it, so the provider's call back into this class reads it here.
	private static readonly AsyncLocal<FallbackRequest> _request = new();
	// The codepoint of an emoji sequence that MatchEmojiFontAsync looks the emoji font up for, carried the same way: the provider
	// is asked for one that finds that font.
	private static readonly AsyncLocal<int?> _emojiSequenceCodepoint = new();
	private static (string path, IFont probe)[]? _androidSystemFonts;
	private static readonly object _androidGate = new();

	/// <summary>
	/// The font for a family the platform itself does not have, when the fallback source knows it by name -- the
	/// browser has no installed fonts, so a FontFamily naming a Noto family is only resolvable this way. Null when
	/// nothing can supply it, and the caller falls back to the platform's own family lookup.
	/// </summary>
	public static async ValueTask<IFont?> MatchFamilyAsync(IFontProvider provider, string family, FontWeight weight, FontStretch stretch, FontStyle style, float fontSize)
	{
		if (!OperatingSystem.IsBrowser())
		{
			return null;
		}

		var noto = _noto ??= NotoFontFallbackService.Instance;
		if (_request.Value is FallbackRequest.Preload)
		{
			await noto.FetchFontFamily(family);
		}

		return await MatchFamily(provider, noto, family, weight, stretch, style, fontSize);
	}

	/// <summary>
	/// In the browser, downloads a fallback family by name ahead of the text that needs it (a preload), if
	/// <paramref name="provider"/> uses the fallback: <c>true</c> once the provider has the family, <c>false</c> if it doesn't.
	/// <c>null</c> where the family isn't one the fallback downloads: another platform, or a name the fallback doesn't know (it
	/// is matched exactly). Naming a family in a FontFamily doesn't download it.
	/// </summary>
	internal static async Task<bool?> PreloadFamilyAsync(IFontProvider provider, string family, FontWeight weight, FontStretch stretch, FontStyle style, float fontSize)
	{
		if (!OperatingSystem.IsBrowser() || !(_noto ??= NotoFontFallbackService.Instance).KnowsFontFamily(family))
		{
			return null;
		}

		// Set for this call only, as in MatchTextPresentationAsync.
		_request.Value = FallbackRequest.Preload;
		return await provider.MatchFamilyAsync(family, weight, stretch, style, fontSize) is not null;
	}

	/// <summary>
	/// Resolves a font that can render <paramref name="codepoint"/> via the platform fallback, or <c>null</c>. Callers
	/// try their own installed-font lookup first and only reach here on a miss. Completes synchronously except for the
	/// browser's on-demand Noto fetch.
	/// </summary>
	public static async ValueTask<IFont?> MatchCharacterAsync(IFontProvider provider, int codepoint, FontWeight weight, FontStretch stretch, FontStyle style, float fontSize)
	{
		if (OperatingSystem.IsBrowser())
		{
			var noto = _noto ??= NotoFontFallbackService.Instance;
			if (_emojiSequenceCodepoint.Value is { } emojiCodepoint && noto is NotoFontFallbackService.EmojiAwareFallbackService emojiFallback)
			{
				return await MatchResolvedFamily(provider, noto, emojiCodepoint, () => emojiFallback.GetEmojiFontFamilyForCodepoint(codepoint), weight, stretch, style, fontSize, ignorablesCount: true);
			}

			return await MatchResolvedFamily(
				provider,
				noto,
				codepoint,
				_request.Value is FallbackRequest.TextPresentation && noto is NotoFontFallbackService.EmojiAwareFallbackService emojiAware
					? () => emojiAware.GetTextFontFamilyForCodepoint(codepoint)
					: () => noto.GetFontFamilyForCodepoint(codepoint),
				weight,
				stretch,
				style,
				fontSize);
		}

		if (OperatingSystem.IsAndroid())
		{
			var fonts = GetAndroidSystemFonts(provider);
			for (var i = 0; i < fonts.Length; i++)
			{
				if (!fonts[i].probe.ContainsGlyph(codepoint))
				{
					continue;
				}

				// Keyed by index rather than family: these are bare font files, so the provider gets no name to
				// key on and every call would otherwise mint a distinct instance.
				var androidKey = (provider, i.ToString(CultureInfo.InvariantCulture), weight, stretch, style, fontSize);
				lock (_fetchedGate)
				{
					if (_fetched.TryGetValue(androidKey, out var cachedAndroid))
					{
						return cachedAndroid;
					}
				}

				// Re-read on the hit rather than holding every system font's bytes: /system/fonts carries the CJK
				// and emoji faces, tens of MB each, and a miss only reaches here once per style. Read outside the
				// lock so a multi-MB read does not block every other fallback lookup.
				IFont? created = null;
				try
				{
					using var stream = File.OpenRead(fonts[i].path);
					using var file = provider.LoadFontFile(stream);
					created = file.CreateFont(null, weight, stretch, style, fontSize);
				}
				catch
				{
					// unreadable since enumeration — try the next font that covers the codepoint
				}

				if (created is null)
				{
					continue;
				}

				lock (_fetchedGate)
				{
					if (_fetched.TryGetValue(androidKey, out var raced))
					{
						return raced;
					}

					_fetched[androidKey] = created;
					return created;
				}
			}
		}

		return null;
	}

	/// <summary>
	/// What <paramref name="provider"/> matches for a codepoint that U+FE0E asks to draw as text: from the browser's fallback, a
	/// text font that covers it, else the emoji font. <c>null</c> on other platforms, whose fallback doesn't tell them apart.
	/// </summary>
	internal static async ValueTask<IFont?> MatchTextPresentationAsync(IFontProvider provider, int codepoint, FontWeight weight, FontStretch stretch, FontStyle style, float fontSize)
	{
		if (!OperatingSystem.IsBrowser())
		{
			return null;
		}

		// Set for this call only: an async method's change to it ends with the method.
		_request.Value = FallbackRequest.TextPresentation;
		return await provider.MatchCharacterAsync(codepoint, weight, stretch, style, fontSize);
	}

	private enum FallbackRequest
	{
		None,
		TextPresentation,
		Preload,
	}

	/// <summary>
	/// In the browser, the emoji font for <paramref name="codepoint"/> of an emoji sequence, whatever its default presentation:
	/// an app's packaged emoji copy that lacks it is replaced by the download, as for <see cref="MatchCharacterAsync"/>. A keycap
	/// base or a flag's tag character, which the emoji font maps but its coverage table leaves out, finds the font through U+1F600.
	/// </summary>
	internal static async ValueTask<IFont?> MatchEmojiFontAsync(IFontProvider provider, int codepoint, FontWeight weight, FontStretch stretch, FontStyle style, float fontSize)
	{
		if (!OperatingSystem.IsBrowser())
		{
			return null;
		}

		// Set for this call only, as in MatchTextPresentationAsync.
		_emojiSequenceCodepoint.Value = codepoint;
		return await provider.MatchCharacterAsync(NotoFontFallbackService.IsEmojiCodepoint(codepoint) ? codepoint : 0x1F600, weight, stretch, style, fontSize);
	}

	/// <summary>Whether the browser's emoji font is the app's packaged copy, which may lack some emoji (a subset).</summary>
	internal static bool IsEmojiFontPackagedCopy => _noto?.IsPackagedCopy(EmojiFallbackData.FontFamily) == true;

	// A family whose bytes didn't load as a font counts as one that failed to download: the next family that covers the
	// codepoint is used, as after an error status, rather than drawing nothing. A packaged copy that lacks a codepoint that
	// draws something (a subset) is replaced by the download once it has arrived and loads as a font, even one without that
	// codepoint (the text fonts' files can change after the table was made); until then the codepoint isn't available now.
	// Only packaged copies are checked, so a downloaded font costs one set lookup here. The tag characters of a subdivision flag
	// are default-ignorable but drawn by the emoji font's ligature, so the emoji sequence path counts them.
	private static async ValueTask<IFont?> MatchResolvedFamily(IFontProvider provider, IFontFallbackService noto, int codepoint, Func<Task<string?>> resolve, FontWeight weight, FontStretch stretch, FontStyle style, float fontSize, bool ignorablesCount = false)
	{
		var family = await resolve();
		var font = await MatchFamily(provider, noto, family, weight, stretch, style, fontSize);
		if (font is null && family is not null && FailedToLoad(provider, family, weight, stretch, style, fontSize))
		{
			noto.MarkFailedToLoad(family);
			if (await resolve() is { } next && next != family)
			{
				font = await MatchFamily(provider, noto, next, weight, stretch, style, fontSize);
			}
		}
		else if (font is not null && family is not null && noto.IsPackagedCopy(family) && !font.ContainsGlyph(codepoint) && (ignorablesCount || !CodepointRanges.Contains(DefaultIgnorableData.Ranges, codepoint)))
		{
			if (!await noto.ReplacePackagedCopy(family, bytes => LoadsAsFont(provider, bytes), ForgetReplacedFamily))
			{
				return null;
			}

			font = await MatchFamily(provider, noto, family, weight, stretch, style, fontSize);
		}

		return font;
	}

	// Whether downloaded bytes are a font (not a proxy's page), before they replace a copy that works for what it has.
	private static bool LoadsAsFont(IFontProvider provider, byte[] bytes)
	{
		try
		{
			using var file = provider.LoadFontFile(new MemoryStream(bytes, writable: false));
			return file.CreateFont(null, new FontWeight(400), FontStretch.Normal, FontStyle.Normal, 16f) is not null;
		}
		catch
		{
			return false;
		}
	}

	// Drops the fonts built from a packaged copy that the download replaced, so the next lookup loads the download. Fonts in use
	// by text laid out earlier aren't disposed, and stay until it is laid out again.
	private static void ForgetReplacedFamily(string family)
	{
		lock (_fetchedGate)
		{
			foreach (var key in _fetched.Keys.Where(key => key.Item2 == family).ToList())
			{
				_fetched.Remove(key);
			}

			foreach (var key in _files.Keys.Where(key => key.Item2 == family).ToList())
			{
				_files.Remove(key);
			}
		}
	}

	// The family's bytes were there but gave no font (the file didn't load, or has no face): MatchFamily keeps null for it.
	private static bool FailedToLoad(IFontProvider provider, string family, FontWeight weight, FontStretch stretch, FontStyle style, float fontSize)
	{
		lock (_fetchedGate)
		{
			return _fetched.TryGetValue((provider, family, weight, stretch, style, fontSize), out var font) && font is null;
		}
	}

	private static async ValueTask<IFont?> MatchFamily(IFontProvider provider, IFontFallbackService noto, string? family, FontWeight weight, FontStretch stretch, FontStyle style, float fontSize)
	{
		if (family is null)
		{
			return null;
		}

		var key = (provider, family, weight, stretch, style, fontSize);
		lock (_fetchedGate)
		{
			if (_fetched.TryGetValue(key, out var cached))
			{
				return cached;
			}
		}

		var (loaded, file) = await GetFontFile(provider, noto, family, weight, stretch, style);
		if (!loaded)
		{
			// Not fetched yet (a FontFamily can name a fallback family before any text needed it): ask again next time.
			return null;
		}

		var font = file?.CreateFont(family, weight, stretch, style, fontSize);
		lock (_fetchedGate)
		{
			// A concurrent miss may have raced us here; keep whichever instance got stored first so every
			// caller segments against the same one.
			if (_fetched.TryGetValue(key, out var raced))
			{
				return raced;
			}

			_fetched[key] = font;
		}

		return font;
	}

	// The family's file, loaded once for every size and style. Loaded is false when the family's bytes aren't there (not
	// fetched yet, or asking for them failed): nothing is kept then, so a later call tries again. A file that fails to load
	// is kept as null, so that failure is logged once rather than on every layout pass.
	private static async ValueTask<(bool Loaded, IFontFile? File)> GetFontFile(IFontProvider provider, IFontFallbackService fallback, string family, FontWeight weight, FontStretch stretch, FontStyle style)
	{
		lock (_fetchedGate)
		{
			if (_files.TryGetValue((provider, family), out var loaded))
			{
				return (true, loaded);
			}
		}

		Task<(bool Loaded, IFontFile? File)> pending;
		lock (_fetchedGate)
		{
			if (!_pendingFiles.TryGetValue((provider, family), out pending!))
			{
				_pendingFiles[(provider, family)] = pending = LoadFontFile(provider, fallback, family, weight, stretch, style);
			}
		}

		try
		{
			return await pending;
		}
		finally
		{
			lock (_fetchedGate)
			{
				if (_pendingFiles.TryGetValue((provider, family), out var current) && current == pending)
				{
					_pendingFiles.Remove((provider, family));
				}
			}
		}
	}

	// Only this reads the stream: a caller resuming later must not find it disposed by the first one.
	private static async Task<(bool Loaded, IFontFile? File)> LoadFontFile(IFontProvider provider, IFontFallbackService fallback, string family, FontWeight weight, FontStretch stretch, FontStyle style)
	{
		Stream? stream;
		try
		{
			stream = await fallback.GetFontStreamForFontFamily(family, weight, stretch, style);
		}
		catch (Exception e)
		{
			typeof(FontFallback).LogError()?.Error($"Failed to get the fallback font {family}: {e.GetType().Name}: {e.Message}", e);
			return (false, null);
		}

		if (stream is null)
		{
			return (false, null);
		}

		using (stream)
		{
			lock (_fetchedGate)
			{
				if (!_files.TryGetValue((provider, family), out var file))
				{
					try
					{
						file = provider.LoadFontFile(stream);
					}
					catch (Exception e)
					{
						typeof(FontFallback).LogError()?.Error($"Failed to load the fallback font {family}: {e.GetType().Name}: {e.Message}", e);
					}

					_files[(provider, family)] = file;
				}

				return (true, file);
			}
		}
	}

	// Builds a coverage probe per bundled system font once, so subsequent codepoint misses resolve synchronously.
	// Only the path is kept alongside it: the bytes are re-read when a font is actually selected.
	private static (string path, IFont probe)[] GetAndroidSystemFonts(IFontProvider provider)
	{
		lock (_androidGate)
		{
			if (_androidSystemFonts is null)
			{
				var loaded = new List<(string, IFont)>();
				foreach (var path in SafeEnumerateSystemFonts())
				{
					try
					{
						using var stream = File.OpenRead(path);
						using var file = provider.LoadFontFile(stream);
						// The probe is only used for ContainsGlyph, so the style/size are immaterial.
						if (file.CreateFont(null, new FontWeight(400), FontStretch.Normal, FontStyle.Normal, 16f) is { } probe)
						{
							loaded.Add((path, probe));
						}
					}
					catch
					{
						// non-font file or unreadable — skip in coverage lookups
					}
				}
				_androidSystemFonts = loaded.ToArray();
			}

			return _androidSystemFonts;
		}
	}

	private static IEnumerable<string> SafeEnumerateSystemFonts()
	{
		try
		{
			return Directory.EnumerateFiles("/system/fonts").ToArray();
		}
		catch
		{
			return Array.Empty<string>();
		}
	}
}
