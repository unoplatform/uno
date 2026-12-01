#nullable enable

using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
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
			_pendingStreams.Clear();
		}
	}
	// One IFont per resolved family+style: text segmentation breaks wherever the font instance changes, so
	// minting a new one per codepoint would split a fallback run into single-character segments and lose the
	// shaping across them (joining scripts render disconnected).
	private static readonly Dictionary<(IFontProvider, string, FontWeight, FontStretch, FontStyle, float), IFont?> _fetched = new();
	// One loaded file per family: each size and style is built from it, rather than loading the family's bytes again.
	private static readonly Dictionary<(IFontProvider, string), IFontFile?> _files = new();
	// The request for a family's bytes while it runs, so callers for other sizes wait for it rather than ask again.
	private static readonly Dictionary<(IFontProvider, string), Task<Stream?>> _pendingStreams = new();
	private static readonly object _fetchedGate = new();
	private static (string path, IFont probe)[]? _androidSystemFonts;
	private static readonly object _androidGate = new();

	/// <summary>
	/// The font for a family the platform itself does not have, when the fallback source knows it by name -- the
	/// browser has no installed fonts, so a FontFamily naming a Noto family is only resolvable this way. Null when
	/// nothing can supply it, and the caller falls back to the platform's own family lookup.
	/// </summary>
	public static async ValueTask<IFont?> MatchFamilyAsync(IFontProvider provider, string family, FontWeight weight, FontStretch stretch, FontStyle style, float fontSize)
	{
		return OperatingSystem.IsBrowser()
			? await MatchFamily(provider, _noto ??= NotoFontFallbackService.Instance, family, weight, stretch, style, fontSize)
			: null;
	}

	/// <summary>
	/// In the browser, downloads a fallback family by name ahead of the text that needs it (a preload): <c>true</c> once it is
	/// loaded, <c>false</c> if it couldn't be. <c>null</c> where the family isn't one the fallback downloads: another platform,
	/// or a name the fallback doesn't know (it is matched exactly). Naming a family in a FontFamily doesn't download it.
	/// </summary>
	internal static async Task<bool?> PreloadFamilyAsync(string family)
		=> OperatingSystem.IsBrowser() ? await (_noto ??= NotoFontFallbackService.Instance).FetchFontFamily(family) : null;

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
			return await MatchResolvedFamily(provider, noto, () => noto.GetFontFamilyForCodepoint(codepoint), weight, stretch, style, fontSize);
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
	/// Like <see cref="MatchCharacterAsync"/>, for a codepoint that U+FE0E asks to draw as text: a text font that covers it,
	/// or <c>null</c> when none does (the caller then takes the emoji font). Only the browser's fallback tells them apart.
	/// </summary>
	internal static async ValueTask<IFont?> MatchTextPresentationAsync(IFontProvider provider, int codepoint, FontWeight weight, FontStretch stretch, FontStyle style, float fontSize)
	{
		if (!OperatingSystem.IsBrowser() || (_noto ??= NotoFontFallbackService.Instance) is not NotoFontFallbackService.EmojiAwareFallbackService noto)
		{
			return null;
		}

		return await MatchResolvedFamily(provider, noto, () => noto.GetTextFontFamilyForCodepoint(codepoint), weight, stretch, style, fontSize);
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

		Task<Stream?> pending;
		lock (_fetchedGate)
		{
			if (!_pendingStreams.TryGetValue((provider, family), out pending!))
			{
				_pendingStreams[(provider, family)] = pending = fallback.GetFontStreamForFontFamily(family, weight, stretch, style);
			}
		}

		Stream? stream;
		try
		{
			stream = await pending;
		}
		catch (Exception e)
		{
			typeof(FontFallback).LogError()?.Error($"Failed to get the fallback font {family}", e);
			return (false, null);
		}
		finally
		{
			lock (_fetchedGate)
			{
				if (_pendingStreams.TryGetValue((provider, family), out var current) && current == pending)
				{
					_pendingStreams.Remove((provider, family));
				}
			}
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
						typeof(FontFallback).LogError()?.Error($"Failed to load the fallback font {family}", e);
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
