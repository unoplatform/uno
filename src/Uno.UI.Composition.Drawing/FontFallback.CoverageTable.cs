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
	private readonly HashSet<int> _missingCodepoints = new();
	// Families a preload asked for, fetched with the codepoints' families.
	private readonly HashSet<string> _requestedFamilies = new();
	private HashSet<string>? _knownFamilies;
	private readonly FallbackReachability _reachability;
	// Families whose request didn't return the file (no response, a timeout, a body that stopped): not failed for the session,
	// only not available until a later request. A preload reads its outcome here.
	private readonly HashSet<string> _notReturned = new();
	// A family's bytes, or null when it failed to load. Empty once they were handed out: the caller keeps them in the file it
	// loads, so the service keeps them only weakly from then on (see GetFontStreamForFontFamily).
	private readonly Dictionary<string, byte[]?> _fetchedFonts = new();
	private readonly Dictionary<string, WeakReference<byte[]>> _handedOutFonts = new();
	private readonly Dictionary<string, Task<byte[]?>> _refetches = new();
	private readonly Dictionary<int, Task<string?>> _familyForCodepoint = new();
	private Task? _fetchTask;
	// The families the running fetch asks for.
	private readonly HashSet<string> _fetchingFamilies = new();

	// These carry some letters only as symbol bases (Noto Sans Math has the basic Arabic letters for its Arabic math
	// alphabet, without joining forms), so for a letter or mark a script font that covers it comes first.
	private static readonly HashSet<string> _symbolFamilies = new(StringComparer.Ordinal)
	{
		"Noto Sans Math",
		"Noto Sans Symbols",
		"Noto Music",
	};

	// Noto Sans Symbols 2 was added after the others: it only serves what no other family covers, or what one that failed to
	// load covered, so text that one of the others drew keeps its font.
	private const string LastResortFamily = "Noto Sans Symbols 2";

	// Noto Sans CJK is 16 MB. While it isn't loaded, it is passed over for a codepoint outside CJK text (the CJK scripts and
	// blocks, see CjkFallbackData) that a general-purpose font covers, so a symbol or an arrow doesn't download it; CJK text,
	// its punctuation included, keeps it rather than another script's font. Once loaded, it serves what it covers.
	private const string LargeFamily = "Noto Sans CJK";

	// The fonts that cover everyday symbols and punctuation (arrows, check marks, bullets, geometric shapes, stars) besides CJK.
	private static bool IsGeneralFamily(string family)
		=> family is "Noto Sans" or "Noto Sans Math" or "Noto Sans Symbols" or "Noto Sans Symbols 2" or "Noto Music";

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
	public CoverageTableFontFallbackService(
		IReadOnlyList<FontFallbackCoverageRange> coverageTable,
		Func<string, FontWeight, FontStretch, FontStyle, CancellationToken, Task<Stream?>> fontStreamProvider,
		FallbackReachability? reachability = null)
	{
		_coverageTable = coverageTable ?? throw new ArgumentNullException(nameof(coverageTable));
		_fontStreamProvider = fontStreamProvider ?? throw new ArgumentNullException(nameof(fontStreamProvider));
		_reachability = reachability ?? new FallbackReachability();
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
				// Nothing found because the host can't be reached isn't an answer to keep: the network may come back.
				if (!task.IsCompleted || task.Result is not null || _reachability.CanRequest)
				{
					_familyForCodepoint[codepoint] = task;
				}
			}

			return task;
		}
	}

	/// <summary>
	/// Fetches a family the table knows, for a preload: <c>true</c> once it is loaded, <c>false</c> if it failed to load, and
	/// <c>null</c>, with no request, for a family the table doesn't know. The fetch is the one the codepoints use, so a preload
	/// and the text that needs the family make one request, and a family that failed to load isn't asked for again.
	/// </summary>
	public bool IsToFetch(string fontFamily) => KnownFamilies.Contains(fontFamily) && !_fetchedFonts.ContainsKey(fontFamily);

	public Task? GetFetch(string fontFamily)
		=> _fetchTask is { } fetch && !_fetchedFonts.ContainsKey(fontFamily) && (_requestedFamilies.Contains(fontFamily) || _fetchingFamilies.Contains(fontFamily))
			? fetch
			: null;

	public bool? GetFetchResult(string fontFamily) => _fetchedFonts.TryGetValue(fontFamily, out var bytes) ? bytes is not null : null;

	public async Task<bool?> FetchFontFamily(string fontFamily)
	{
		// Any other name (a URI font, say) is preloaded as before, from whatever thread.
		if (!KnownFamilies.Contains(fontFamily))
		{
			return null;
		}

		NativeDispatcher.CheckThreadAccess();
		_notReturned.Remove(fontFamily);

		// Each fetch records an outcome for every family asked for before it started, so this ends. A preload is tried even
		// while the host seems unreachable: the app asked for it.
		while (!_fetchedFonts.ContainsKey(fontFamily) && !_notReturned.Contains(fontFamily))
		{
			_requestedFamilies.Add(fontFamily);
			if (_fetchTask is null)
			{
				var fetchTask = FetchFontsForMissingCodepoints();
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
			if (!_refetches.ContainsKey(fontFamily) && !_reachability.CanRequest)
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
			return FindFetchedFamilyForCodepoint(codepoint);
		}

		// Each fetch records an outcome for at least one untried candidate of this codepoint, so this ends.
		while (true)
		{
			var family = FindFetchedFamilyForCodepoint(codepoint);
			if (family is not null || !GetUntriedFamilies(codepoint).Any())
			{
				return family;
			}

			// Downloads are paused: not available now, as for a family that failed, but nothing is kept, so a later lookup asks again.
			if (!_reachability.CanRequest)
			{
				lock (_familyForCodepoint)
				{
					_familyForCodepoint.Remove(codepoint);
				}

				FallbackReachability.PausedLookups++;
				return null;
			}

			_missingCodepoints.Add(codepoint);
			if (_fetchTask is null)
			{
				var fetchTask = FetchFontsForMissingCodepoints();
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
	}

	private string? FindFetchedFamilyForCodepoint(int codepoint)
	{
		var isText = IsLetterOrMark(codepoint);
		foreach (var family in GetCandidateFamilies(codepoint, isText))
		{
			if (_fetchedFonts.ContainsKey(family))
			{
				return family;
			}

			if (isText && !_symbolFamilies.Contains(family))
			{
				// A script font has not been tried yet: fetch it rather than settle for a symbol font.
				return null;
			}
		}

		return null;
	}

	private bool IsLoaded(string family) => _fetchedFonts.TryGetValue(family, out var bytes) && bytes is not null;

	/// <summary>
	/// The families that cover <paramref name="codepoint"/>, leaving out the ones that failed to load, Noto Sans CJK while it
	/// isn't loaded and a general-purpose family covers a codepoint outside CJK text, and Noto Sans Symbols 2 while another
	/// family does. For a letter or mark, script fonts come first and symbol fonts last.
	/// </summary>
	private IEnumerable<string> GetCandidateFamilies(int codepoint, bool isText)
	{
		var families = GetFamiliesForCodepoint(codepoint, _coverageTable)
			.Where(family => !_fetchedFonts.TryGetValue(family, out var bytes) || bytes is not null)
			.ToList();
		if (!IsLoaded(LargeFamily) && !CodepointRanges.Contains(CjkFallbackData.Ranges, codepoint) && families.Any(IsGeneralFamily))
		{
			families.Remove(LargeFamily);
		}

		if (families.Any(family => family != LastResortFamily))
		{
			families.Remove(LastResortFamily);
		}

		return isText ? families.OrderBy(_symbolFamilies.Contains) : families;
	}

	/// <summary>
	/// The candidates worth fetching for <paramref name="codepoint"/>. For a letter or mark: its untried script fonts,
	/// or its untried symbol fonts once no script font is left.
	/// </summary>
	private IEnumerable<string> GetUntriedFamilies(int codepoint)
	{
		var isText = IsLetterOrMark(codepoint);
		var untried = GetCandidateFamilies(codepoint, isText).Where(family => !_fetchedFonts.ContainsKey(family)).ToList();
		if (!isText)
		{
			return untried;
		}

		var scripts = untried.Where(family => !_symbolFamilies.Contains(family)).ToList();
		return scripts.Count > 0 ? scripts : untried;
	}

	// Symbols and punctuation keep whichever covering font is already loaded (Noto Sans Math for an operator, rather
	// than fetching a larger CJK font that also covers it); only text needs a font made for its script.
	private static bool IsLetterOrMark(int codepoint)
		=> CharUnicodeInfo.GetUnicodeCategory(codepoint) is
			UnicodeCategory.UppercaseLetter or UnicodeCategory.LowercaseLetter or UnicodeCategory.TitlecaseLetter
			or UnicodeCategory.ModifierLetter or UnicodeCategory.OtherLetter
			or UnicodeCategory.NonSpacingMark or UnicodeCategory.SpacingCombiningMark or UnicodeCategory.EnclosingMark;

	private async Task FetchFontsForMissingCodepoints()
	{
		NativeDispatcher.CheckThreadAccess();

		// A codepoint asked for while the previous fetch ran may be covered by what it loaded: it needs nothing more.
		var missingCodepoints = _missingCodepoints.Where(codepoint => FindFetchedFamilyForCodepoint(codepoint) is null).ToList();
		_missingCodepoints.Clear();

		var requested = _requestedFamilies.Where(family => !_fetchedFonts.ContainsKey(family)).ToList();
		var families = requested.Concat(SelectMinimalCoveringFamilies(missingCodepoints).Where(family => !requested.Contains(family))).ToList();
		_requestedFamilies.Clear();
		_fetchingFamilies.UnionWith(families);
		foreach (var family in families)
		{
			// The other families are on the same host: while downloads are paused, only what a preload asked for is tried.
			if (!requested.Contains(family) && !_reachability.CanRequest)
			{
				continue;
			}

			var epoch = _reachability.Epoch;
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
				// The file didn't come back: the other families are on the same host, so the walk stops, and this one isn't
				// marked failed.
				if ((streamError ?? readError) is { } notReturned && FallbackReachability.DidNotReturnFile(notReturned))
				{
					_notReturned.Add(family);
					_reachability.ReportFailure(family, notReturned, epoch);
					return;
				}

				_notReturned.Remove(family);
				if ((streamError ?? readError) is { } error)
				{
					// An error status for this one file still says the host answered.
					if (error is HttpRequestException { StatusCode: not null })
					{
						_reachability.ReportAnswered();
					}

					_fetchedFonts[family] = null;
					FallbackReachability.LoggedForTests++;
					this.LogError()?.Error(streamError is not null ? $"Font stream provider failed for {family}" : $"Failed to read font bytes for {family}", error);
					return;
				}

				if (bytes is not null)
				{
					_reachability.ReportAnswered();
				}

				_fetchedFonts[family] = bytes;
			});
		}

		if (_missingCodepoints.Count > 0 || _requestedFamilies.Count > 0)
		{
			await FetchFontsForMissingCodepoints();
		}
		else
		{
			_fetchTask = null;
			_fetchingFamilies.Clear();
		}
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

	private List<string> SelectMinimalCoveringFamilies(IEnumerable<int> codepoints)
	{
		var requested = codepoints.Distinct().ToList();
		requested.Sort();
		if (requested.Count == 0)
		{
			return [];
		}

		var uncovered = new HashSet<int>(requested);
		var coverageByFamily = BuildCoverageMap(requested);
		var selected = new List<string>();

		while (uncovered.Count > 0)
		{
			var (bestFamily, coveredCount) = FindBestCoveringFamily(uncovered, coverageByFamily);
			if (bestFamily is null || coveredCount == 0)
			{
				break;
			}

			selected.Add(bestFamily);
			foreach (var cp in coverageByFamily[bestFamily])
			{
				uncovered.Remove(cp);
			}

			coverageByFamily.Remove(bestFamily);
		}

		return selected;
	}

	private Dictionary<string, HashSet<int>> BuildCoverageMap(IEnumerable<int> requested)
	{
		var map = new Dictionary<string, HashSet<int>>(StringComparer.Ordinal);
		foreach (var codepoint in requested)
		{
			var families = GetUntriedFamilies(codepoint);
			foreach (var family in families)
			{
				if (!map.TryGetValue(family, out var covered))
				{
					covered = new HashSet<int>();
					map[family] = covered;
				}

				covered.Add(codepoint);
			}
		}

		return map;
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

	private static (string? Family, int CoveredCount) FindBestCoveringFamily(HashSet<int> uncovered, Dictionary<string, HashSet<int>> coverageByFamily)
	{
		string? bestFamily = null;
		int bestCoverage = 0;

		foreach (var (family, covered) in coverageByFamily)
		{
			int current = 0;
			foreach (var cp in covered)
			{
				if (uncovered.Contains(cp))
				{
					current++;
				}
			}

			if (current > bestCoverage)
			{
				bestCoverage = current;
				bestFamily = family;
			}
		}

		return (bestFamily, bestCoverage);
	}
}
