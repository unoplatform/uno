#nullable enable
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
using Windows.UI.Text;
using Uno.Foundation.Logging;
using Uno.UI.Dispatching;

namespace Uno.UI.Composition.Drawing;

/// <summary>
/// A half-open <c>[Start, End)</c> codepoint range together with the font families known to cover it.
/// Used as the input shape for <see cref="CoverageTableFontFallbackService"/>.
/// </summary>
internal sealed record FontFallbackCoverageRange(int Start, int End, IReadOnlyList<string> Families);

/// <summary>
/// A reusable <see cref="IFontFallbackService"/> implementation that resolves fallback fonts
/// from a precomputed codepoint coverage table and an arbitrary font-stream provider.
/// </summary>
/// <remarks>
/// Construct this with your own <see cref="FontFallbackCoverageRange"/> table and stream-loading
/// strategy (embedded resource, private CDN, OS lookup, etc.).
/// </remarks>
internal sealed class CoverageTableFontFallbackService : IFontFallbackService
{
	private readonly IReadOnlyList<FontFallbackCoverageRange> _coverageTable;
	private readonly Func<string, FontWeight, FontStretch, FontStyle, CancellationToken, Task<Stream?>> _fontStreamProvider;
	// In the order they were asked for, by a codepoint or a preload. A symbol takes the first of them that covers it, so its
	// font follows from the text and not from which download finishes first.
	private readonly List<string> _askedFamilies = new();
	// The ones still to fetch. A preload is tried even while the host seems unreachable: the app asked for it.
	private readonly Queue<(string Family, bool IsPreload)> _familiesToFetch = new();
	private HashSet<string>? _knownFamilies;
	private readonly FallbackReachability _reachability;
	// A family's bytes, or null when it failed to load. Empty once they were handed out: the caller keeps them in the file it
	// loads, so the service keeps them only weakly from then on (see GetFontStreamForFontFamily).
	private readonly Dictionary<string, byte[]?> _fetchedFonts = new();
	private readonly Dictionary<string, WeakReference<byte[]>> _handedOutFonts = new();
	private readonly Dictionary<string, Task<byte[]?>> _refetches = new();
	private readonly Dictionary<int, Task<string?>> _familyForCodepoint = new();
	private Task? _fetchTask;

	private const string MathFamily = "Noto Sans Math";

	// These carry some letters only as symbol bases (Noto Sans Math has the basic Arabic letters for its Arabic math
	// alphabet, without joining forms), so for a letter or mark a script font that covers it comes first.
	private static readonly HashSet<string> _symbolFamilies = new(StringComparer.Ordinal)
	{
		MathFamily,
		"Noto Sans Symbols",
		"Noto Music",
	};

	// Noto Sans Symbols 2 was added after the others: it only serves what no other family covers, or what one that failed to
	// load covered, so text that one of the others drew keeps its font.
	private const string LastResortFamily = "Noto Sans Symbols 2";

	// Noto Sans CJK is 16 MB: a codepoint outside CJK text (the CJK scripts and blocks, see CjkFallbackData) doesn't ask for it
	// if a general-purpose font covers it, so a symbol or an arrow doesn't download it, and takes it only if it was asked for
	// first. CJK text, its punctuation included, always takes it, rather than another script's font.
	private const string LargeFamily = "Noto Sans CJK";

	// The fonts that cover everyday symbols and punctuation (arrows, check marks, bullets, geometric shapes, stars) besides CJK.
	private static bool IsGeneralFamily(string family)
		=> family is "Noto Sans" or MathFamily or "Noto Sans Symbols" or "Noto Sans Symbols 2" or "Noto Music";

	// Enclosed Alphanumerics, Box Drawing and Block Elements: characters meant to be used together, box and block ones to join.
	// Noto Sans Math has a few of each, the other fonts that have any have all of them, so Math is left out here: a frame or a
	// row of numbers is drawn with one font.
	private static bool IsInBlockMathCoversInPart(int codepoint) => codepoint is >= 0x2460 and <= 0x259F;

	/// <summary>
	/// Creates a new fallback service backed by the given coverage table and font-stream provider.
	/// </summary>
	/// <param name="coverageTable">
	/// Codepoint ranges (half-open) and the family identifiers that cover them. The list is expected
	/// to be sorted by <see cref="FontFallbackCoverageRange.Start"/> and non-overlapping.
	/// </param>
	/// <param name="fontStreamProvider">
	/// Callback invoked once per family that the service decides to load. Returns a readable stream
	/// of font bytes which is fully read and cached, or <c>null</c> if no source is available
	/// for the family, in which case the family is recorded as unsupported.
	/// </param>
	/// <param name="reachability">
	/// Whether the fonts' host can be reached, shared with the other services that download from it; a new one by default.
	/// </param>
	/// <param name="needsHost">
	/// Whether a family's bytes come from that host (a packaged copy doesn't): only those are paused, and only their answers
	/// count. Every family by default.
	/// </param>
	/// <param name="setPackaged">
	/// Makes <paramref name="needsHost"/> and <paramref name="fontStreamProvider"/> treat a family as packaged or not: a packaged
	/// copy that lacks a character its family covers is downloaded in its place.
	/// </param>
	public CoverageTableFontFallbackService(
		IReadOnlyList<FontFallbackCoverageRange> coverageTable,
		Func<string, FontWeight, FontStretch, FontStyle, CancellationToken, Task<Stream?>> fontStreamProvider,
		FallbackReachability? reachability = null,
		Func<string, Task<bool>>? needsHost = null,
		Action<string, bool>? setPackaged = null)
	{
		_coverageTable = coverageTable ?? throw new ArgumentNullException(nameof(coverageTable));
		_fontStreamProvider = fontStreamProvider ?? throw new ArgumentNullException(nameof(fontStreamProvider));
		_reachability = reachability ?? new FallbackReachability();
		_needsHost = needsHost ?? (static _ => Task.FromResult(true));
		_setPackaged = setPackaged ?? (static (_, _) => { });
	}

	private readonly Func<string, Task<bool>> _needsHost;
	private readonly Action<string, bool> _setPackaged;

	// The families whose bytes don't come from the host (the app ships them), as far as asked: among a codepoint's candidates
	// they come first, online too, so a page looks the same with or without the network. A copy that lacks a character its
	// family covers (a subset) gives way to the download, once that has arrived (see ReplacePackagedCopy).
	private readonly HashSet<string> _packagedFamilies = new(StringComparer.Ordinal);

	// The families whose loaded bytes are the app's packaged copy.
	private readonly HashSet<string> _packagedCopies = new(StringComparer.Ordinal);

	// The download that replaces a packaged copy lacking a character: true once it has, false after an error status (the copy
	// stays for the session). One that didn't return the file is forgotten, so it is tried again once downloads resume.
	private readonly Dictionary<string, Task<bool>> _replacements = new(StringComparer.Ordinal);

	// The codepoint whose lookup just ended as "not available now", which isn't kept.
	private int _notAvailableNow = -1;

	private async Task<bool> NeedsHost(string family)
	{
		var needsHost = await _needsHost(family);
		if (needsHost)
		{
			// A family whose packaged copy the download replaces keeps the copy's place among the candidates.
			if (!_replacements.ContainsKey(family))
			{
				_packagedFamilies.Remove(family);
			}
		}
		else
		{
			_packagedFamilies.Add(family);
		}

		return needsHost;
	}

	public Task<string?> GetFontFamilyForCodepoint(int codepoint)
	{
		// Memoize the resolution task per codepoint so concurrent requests share one fetch. Accessed on the UI thread
		// (the internal resolution asserts thread access); the lock only guards the cache dictionary itself.
		lock (_familyForCodepoint)
		{
			if (!_familyForCodepoint.TryGetValue(codepoint, out var task))
			{
				task = GetFontFamilyForCodepointInternal(codepoint);
				// Nothing found because the host can't be reached, or because nothing could be fetched, isn't an answer to keep.
				if (!task.IsCompleted || task.Result is not null || (_reachability.CanRequest && _notAvailableNow != codepoint))
				{
					_familyForCodepoint[codepoint] = task;
				}

				_notAvailableNow = -1;
			}

			return task;
		}
	}

	/// <summary>
	/// Fetches a family the table knows, for a preload: <c>true</c> once it is loaded, <c>false</c> if it failed to load, and
	/// <c>null</c>, with no request, for a family the table doesn't know. The fetch is the one the codepoints use, so a preload
	/// and the text that needs the family make one request, and a family that failed to load isn't asked for again.
	/// </summary>
	public async Task<bool?> FetchFontFamily(string fontFamily)
	{
		// Any other name (a URI font, say) is preloaded as before, from whatever thread.
		if (!KnownFamilies.Contains(fontFamily))
		{
			return null;
		}

		NativeDispatcher.CheckThreadAccess();

		await FetchFamily(fontFamily, isPreload: true);
		return IsLoaded(fontFamily);
	}

	public void MarkFailedToLoad(string fontFamily)
	{
		NativeDispatcher.CheckThreadAccess();
		if (!_fetchedFonts.ContainsKey(fontFamily))
		{
			return;
		}

		_fetchedFonts[fontFamily] = null;
		_handedOutFonts.Remove(fontFamily);
		_packagedCopies.Remove(fontFamily);
		lock (_familyForCodepoint)
		{
			foreach (var (codepoint, task) in _familyForCodepoint.ToArray())
			{
				if (task.IsCompletedSuccessfully && task.Result == fontFamily)
				{
					_familyForCodepoint.Remove(codepoint);
				}
			}
		}
	}

	public bool KnowsFontFamily(string fontFamily) => KnownFamilies.Contains(fontFamily);

	public bool IsPackagedCopy(string fontFamily) => _packagedCopies.Contains(fontFamily);

	public Task<bool> ReplacePackagedCopy(string fontFamily, Func<byte[], bool> isUsable, Action<string> replaced)
	{
		NativeDispatcher.CheckThreadAccess();
		if (_replacements.TryGetValue(fontFamily, out var replacement))
		{
			return replacement;
		}

		if (!_packagedCopies.Contains(fontFamily))
		{
			return Task.FromResult(false);
		}

		// Downloads are paused: the copy stays, and the character isn't available now, as for a family that can't be fetched.
		if (!_reachability.CanRequest)
		{
			_reachability.NoteNotFetched(fontFamily);
			return Task.FromResult(false);
		}

		return _replacements[fontFamily] = DownloadInPlaceOfPackagedCopy(fontFamily, isUsable, replaced);
	}

	// The copy stays in use until a download that is usable is there: if it can't be had (offline, a content security policy),
	// or isn't a font (a proxy's page), the characters the copy has are still drawn.
	private async Task<bool> DownloadInPlaceOfPackagedCopy(string fontFamily, Func<byte[], bool> isUsable, Action<string> onReplaced)
	{
		_setPackaged(fontFamily, false);
		byte[]? bytes = null;
		Exception? error = null;
		try
		{
			using var stream = await _fontStreamProvider(fontFamily, new FontWeight(400), FontStretch.Normal, FontStyle.Normal, CancellationToken.None);
			bytes = stream is null ? null : await ReadAllBytesAsync(stream);
		}
		catch (Exception e)
		{
			error = e;
		}

		var usable = false;
		if (bytes is not null)
		{
			try
			{
				usable = isUsable(bytes);
			}
			catch (Exception e)
			{
				error = e;
			}
		}

		var replaced = false;
		await NativeDispatcher.Main.EnqueueAsync(() =>
		{
			if (usable)
			{
				_reachability.ReportAnswered();
				_fetchedFonts[fontFamily] = bytes;
				_handedOutFonts.Remove(fontFamily);
				_packagedCopies.Remove(fontFamily);

				// In the same turn as the swap, so no lookup in between gets the copy's fonts for a character they lack.
				onReplaced(fontFamily);
				replaced = true;
				return;
			}

			_setPackaged(fontFamily, true);
			if (bytes is not null)
			{
				FallbackReachability.LoggedForTests++;
				this.LogWarn()?.Warn($"The download of {fontFamily} isn't a font; the packaged copy is kept for the characters it has.", error);
				return;
			}

			if (error is not null && FallbackReachability.DidNotReturnFile(error))
			{
				_reachability.ReportFailure(fontFamily, error);
				_replacements.Remove(fontFamily);
				return;
			}

			if (error is HttpRequestException { StatusCode: not null })
			{
				_reachability.ReportAnswered();
			}

			FallbackReachability.LoggedForTests++;
			this.LogWarn()?.Warn($"The packaged copy of {fontFamily} lacks characters its family covers, and downloading the full file failed; the copy is kept for the characters it has.", error);
		});

		return replaced;
	}

	private HashSet<string> KnownFamilies => _knownFamilies ??= _coverageTable.SelectMany(range => range.Families).ToHashSet(StringComparer.Ordinal);

	public async Task<Stream?> GetFontStreamForFontFamily(string fontFamily, FontWeight weight, FontStretch stretch, FontStyle style)
	{
		NativeDispatcher.CheckThreadAccess();
		if (!_fetchedFonts.ContainsKey(fontFamily))
		{
			if (_fetchTask is null)
			{
				return null;
			}

			await _fetchTask;
		}

		if (!_fetchedFonts.TryGetValue(fontFamily, out var bytes) || bytes is null)
		{
			return null;
		}

		if (bytes.Length > 0)
		{
			_fetchedFonts[fontFamily] = [];
			_handedOutFonts[fontFamily] = new WeakReference<byte[]>(bytes);
			return new MemoryStream(bytes, 0, bytes.Length, writable: false, publiclyVisible: true);
		}

		// Asked again after the first caller let go of them (another font provider): fetch them again, once for all who ask.
		if (!_handedOutFonts.TryGetValue(fontFamily, out var handedOut) || !handedOut.TryGetTarget(out bytes))
		{
			// A request like any other: none while downloads are paused (the caller asks again later).
			if (!_refetches.ContainsKey(fontFamily) && !_reachability.CanRequest && await NeedsHost(fontFamily))
			{
				return null;
			}

			if (!_refetches.TryGetValue(fontFamily, out var refetch))
			{
				_refetches[fontFamily] = refetch = Refetch(fontFamily, weight, stretch, style);
			}

			bytes = await refetch;
		}

		return bytes is null ? null : new MemoryStream(bytes, 0, bytes.Length, writable: false, publiclyVisible: true);
	}

	private async Task<byte[]?> Refetch(string fontFamily, FontWeight weight, FontStretch stretch, FontStyle style)
	{
		byte[]? bytes = null;
		try
		{
			using var stream = await _fontStreamProvider(fontFamily, weight, stretch, style, CancellationToken.None);
			bytes = stream is null ? null : await ReadAllBytesAsync(stream);
		}
		catch (Exception e)
		{
			this.LogError()?.Error($"Font stream provider failed for {fontFamily}", e);
		}

		await NativeDispatcher.Main.EnqueueAsync(() =>
		{
			_refetches.Remove(fontFamily);
			if (bytes is not null)
			{
				_handedOutFonts[fontFamily] = new WeakReference<byte[]>(bytes);
			}
		});
		return bytes;
	}

	private async Task<string?> GetFontFamilyForCodepointInternal(int codepoint)
	{
		NativeDispatcher.CheckThreadAccess();

		// A character that draws nothing (a joiner, a variation selector) needs no font of its own: one already loaded serves.
		if (CodepointRanges.Contains(DefaultIgnorableData.Ranges, codepoint))
		{
			var covering = GetFamiliesForCodepoint(codepoint, _coverageTable);
			return _askedFamilies.FirstOrDefault(family => IsLoaded(family) && covering.Contains(family));
		}

		// Each round loads the family, rules it out, or counts as a failure of its host, which pauses downloads. While they are
		// paused, a family that says it is packaged is tried once, so this ends whatever it says the next time.
		HashSet<string>? triedWhilePaused = null;
		while (true)
		{
			foreach (var covering in GetFamiliesForCodepoint(codepoint, _coverageTable))
			{
				// Which ones are packaged has to be known before the choice.
				await NeedsHost(covering);
			}

			if (ChooseFamily(codepoint) is not { } family)
			{
				return null;
			}

			// Downloads are paused: not available now, as for a family that failed, but nothing is kept, so a later lookup asks again.
			if (!IsLoaded(family) && !_reachability.CanRequest
				&& (!_packagedFamilies.Contains(family) || !(triedWhilePaused ??= new(StringComparer.Ordinal)).Add(family)))
			{
				_reachability.NoteNotFetched(family);
				_notAvailableNow = codepoint;
				lock (_familyForCodepoint)
				{
					_familyForCodepoint.Remove(codepoint);
				}

				return null;
			}

			await FetchFamily(family, isPreload: false);
			if (IsLoaded(family))
			{
				return family;
			}
		}
	}

	private bool IsLoaded(string family) => _fetchedFonts.TryGetValue(family, out var bytes) && bytes is not null;

	private bool HasFailed(string family) => _fetchedFonts.TryGetValue(family, out var bytes) && bytes is null;

	/// <summary>
	/// The family to draw <paramref name="codepoint"/> with, loaded or not, or <c>null</c> once every family that covers it
	/// failed to load. CJK text takes Noto Sans CJK, and a letter or mark the first script font that covers it. Anything else
	/// takes the covering family that was asked for first, and only when there is none the first one worth a download. Packaged
	/// families come before the others, except that a letter or mark takes a script font before a symbol font.
	/// </summary>
	private string? ChooseFamily(int codepoint)
	{
		var families = GetFamiliesForCodepoint(codepoint, _coverageTable).Where(family => !HasFailed(family)).ToList();
		var isText = IsLetterOrMark(codepoint);
		if (!isText && families.Any(_packagedFamilies.Contains))
		{
			families.RemoveAll(family => !_packagedFamilies.Contains(family));
		}

		if (families.Contains(LargeFamily) && CodepointRanges.Contains(CjkFallbackData.Ranges, codepoint))
		{
			return LargeFamily;
		}

		if (IsInBlockMathCoversInPart(codepoint) && families.Any(family => family != MathFamily))
		{
			families.Remove(MathFamily);
		}

		var worthAsking = families.Any(IsGeneralFamily)
			? families.Where(family => family != LargeFamily).ToList()
			: families;
		if (worthAsking.Any(family => family != LastResortFamily))
		{
			families.Remove(LastResortFamily);
			worthAsking.Remove(LastResortFamily);
		}

		var scripts = isText ? worthAsking.Where(family => !_symbolFamilies.Contains(family)).ToList() : [];
		if (scripts.Count > 0)
		{
			return scripts.FirstOrDefault(_packagedFamilies.Contains) ?? scripts[0];
		}

		return _askedFamilies.FirstOrDefault(families.Contains)
			?? worthAsking.FirstOrDefault(_packagedFamilies.Contains)
			?? worthAsking.FirstOrDefault();
	}

	// Symbols and punctuation take a covering font that is asked for anyway (Noto Sans Math for an operator, rather than
	// fetching another font that also covers it); only text needs a font made for its script.
	private static bool IsLetterOrMark(int codepoint)
		=> CharUnicodeInfo.GetUnicodeCategory(codepoint) is
			UnicodeCategory.UppercaseLetter or UnicodeCategory.LowercaseLetter or UnicodeCategory.TitlecaseLetter
			or UnicodeCategory.ModifierLetter or UnicodeCategory.OtherLetter
			or UnicodeCategory.NonSpacingMark or UnicodeCategory.SpacingCombiningMark or UnicodeCategory.EnclosingMark;

	/// <summary>
	/// Asks for <paramref name="family"/>, unless it was asked for before, and waits until it is loaded, failed to load, or
	/// wasn't returned by its host.
	/// </summary>
	private async Task FetchFamily(string family, bool isPreload)
	{
		RecordAsked(family);
		if (_fetchedFonts.ContainsKey(family))
		{
			return;
		}

		// A running fetch goes on until the queue is empty, so it takes this family too.
		if (!_familiesToFetch.Contains((family, isPreload)))
		{
			_familiesToFetch.Enqueue((family, isPreload));
		}

		if (_fetchTask is null)
		{
			var fetchTask = FetchQueuedFamilies();
			if (!fetchTask.IsCompleted)
			{
				_fetchTask = fetchTask;
				await fetchTask;
			}
		}
		else
		{
			await _fetchTask;
		}
	}

	private void RecordAsked(string family)
	{
		if (!_askedFamilies.Contains(family))
		{
			_askedFamilies.Add(family);
		}
	}

	private async Task FetchQueuedFamilies()
	{
		NativeDispatcher.CheckThreadAccess();

		while (_familiesToFetch.TryDequeue(out var next))
		{
			var (family, isPreload) = next;
			if (_fetchedFonts.ContainsKey(family))
			{
				// Queued again while it was on its way.
				continue;
			}

			// The other families are on the same host: while downloads are paused, only what a preload asked for is tried.
			var usesHost = await NeedsHost(family);
			if (usesHost && !isPreload && !_reachability.CanRequest)
			{
				_reachability.NoteNotFetched(family);
				_askedFamilies.Remove(family);
				continue;
			}

			Stream? stream = null;
			Exception? streamError = null;
			try
			{
				// TODO: use weight/stretch/style to pick the best match. Eager fetch currently
				// happens at codepoint-resolution time, before any specific style is known.
				stream = await _fontStreamProvider(family, new FontWeight(400), FontStretch.Normal, FontStyle.Normal, CancellationToken.None);
			}
			catch (Exception e)
			{
				streamError = e;
			}

			byte[]? bytes = null;
			Exception? readError = null;
			if (streamError is null && stream is not null)
			{
				try
				{
					bytes = await ReadAllBytesAsync(stream);
				}
				catch (Exception e)
				{
					readError = e;
				}
				finally
				{
					stream.Dispose();
				}
			}

			// The customer-supplied provider may resume on any context. Re-dispatch state
			// mutations to the UI thread so _fetchedFonts (and other UI-thread state) stays coherent.
			await NativeDispatcher.Main.EnqueueAsync(() =>
			{
				// A packaged copy that failed to load: not used again, and the family goes the remote way next. Nothing about the host.
				if (streamError is PackagedFontException packagedError)
				{
					FallbackReachability.LoggedForTests++;
					this.LogWarn()?.Warn(packagedError.Message, packagedError.InnerException);
					_familiesToFetch.Enqueue(next);
					return;
				}

				// The file didn't come back: the family isn't marked failed, only as if it had not been asked for, so a symbol
				// takes another font that is there.
				if ((streamError ?? readError) is { } notReturned && FallbackReachability.DidNotReturnFile(notReturned))
				{
					_askedFamilies.Remove(family);
					_reachability.ReportFailure(family, notReturned);
					return;
				}

				RecordAsked(family);
				if ((streamError ?? readError) is { } error)
				{
					// An error status for this one file still says the host answered.
					if (usesHost && error is HttpRequestException { StatusCode: not null })
					{
						_reachability.ReportAnswered();
					}

					_fetchedFonts[family] = null;
					FallbackReachability.LoggedForTests++;
					this.LogError()?.Error(streamError is not null ? $"Font stream provider failed for {family}" : $"Failed to read font bytes for {family}", error);
					return;
				}

				// A packaged copy says nothing about the host.
				if (bytes is not null && usesHost)
				{
					_reachability.ReportAnswered();
				}

				_fetchedFonts[family] = bytes;
				if (bytes is not null && !usesHost)
				{
					_packagedCopies.Add(family);
				}
			});
		}

		_fetchTask = null;
	}

	private static async Task<byte[]> ReadAllBytesAsync(Stream stream)
	{
		if (stream is MemoryStream ms && ms.TryGetBuffer(out var seg) && seg.Offset == 0 && seg.Count == seg.Array!.Length)
		{
			return seg.Array;
		}

		using var copy = new MemoryStream();
		await stream.CopyToAsync(copy);
		return copy.ToArray();
	}

	private static IReadOnlyList<string> GetFamiliesForCodepoint(int codepoint, IReadOnlyList<FontFallbackCoverageRange> coverageTable)
	{
		for (int i = 0; i < coverageTable.Count; i++)
		{
			var range = coverageTable[i];
			if (codepoint < range.Start)
			{
				break;
			}

			if (codepoint >= range.Start && codepoint < range.End)
			{
				return range.Families;
			}
		}

		return Array.Empty<string>();
	}
}

/// <summary>A packaged copy of a font failed to load: the font is downloaded instead, and the copy isn't read again.</summary>
internal sealed class PackagedFontException(string message, Exception inner) : Exception(message, inner);
