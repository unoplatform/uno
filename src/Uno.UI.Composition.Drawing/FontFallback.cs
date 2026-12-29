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
	/// In the browser, whether the fallback downloads this family by name and hasn't fetched it: a FontFamily naming it finds
	/// nothing until then, since naming a family doesn't download it. A family whose download failed isn't to download.
	/// </summary>
	internal static bool IsFamilyToDownload(string family)
		=> OperatingSystem.IsBrowser() && (_noto ??= NotoFontFallbackService.Instance).IsToFetch(family);

	/// <summary>The download running for the family (a preload, or text that needs it), or null when none is.</summary>
	internal static Task? GetFamilyDownload(string family)
		=> OperatingSystem.IsBrowser() ? (_noto ??= NotoFontFallbackService.Instance).GetFetch(family) : null;

	/// <summary>
	/// <c>true</c> once the fallback has downloaded the family, <c>false</c> if its download failed, <c>null</c> otherwise (not
	/// downloaded yet, or not a family the fallback downloads).
	/// </summary>
	internal static bool? GetFamilyDownloadResult(string family)
		=> OperatingSystem.IsBrowser() ? (_noto ??= NotoFontFallbackService.Instance).GetFetchResult(family) : null;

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
			return await MatchResolvedFamily(
				provider,
				noto,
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

	// A family whose bytes didn't load as a font counts as one that failed to download: the next family that covers the
	// codepoint is used, as after an error status, rather than drawing nothing.
	private static async ValueTask<IFont?> MatchResolvedFamily(IFontProvider provider, IFontFallbackService noto, Func<Task<string?>> resolve, FontWeight weight, FontStretch stretch, FontStyle style, float fontSize)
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

		return font;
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
