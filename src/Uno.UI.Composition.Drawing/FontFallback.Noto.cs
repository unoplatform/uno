// Copyright 2013 The Flutter Authors. All rights reserved.

// Redistribution and use in source and binary forms, with or without modification,
// 	are permitted provided that the following conditions are met:
//
// * Redistributions of source code must retain the above copyright
// 	notice, this list of conditions and the following disclaimer.
// * Redistributions in binary form must reproduce the above
// copyright notice, this list of conditions and the following
// disclaimer in the documentation and/or other materials provided
// 	with the distribution.
// * Neither the name of Google Inc. nor the names of its
// 	contributors may be used to endorse or promote products derived
// 	from this software without specific prior written permission.
//
// 	THIS SOFTWARE IS PROVIDED BY THE COPYRIGHT HOLDERS AND CONTRIBUTORS "AS IS" AND
// 	ANY EXPRESS OR IMPLIED WARRANTIES, INCLUDING, BUT NOT LIMITED TO, THE IMPLIED
// 	WARRANTIES OF MERCHANTABILITY AND FITNESS FOR A PARTICULAR PURPOSE ARE
// DISCLAIMED. IN NO EVENT SHALL THE COPYRIGHT OWNER OR CONTRIBUTORS BE LIABLE FOR
// ANY DIRECT, INDIRECT, INCIDENTAL, SPECIAL, EXEMPLARY, OR CONSEQUENTIAL DAMAGES
// 	(INCLUDING, BUT NOT LIMITED TO, PROCUREMENT OF SUBSTITUTE GOODS OR SERVICES;
// LOSS OF USE, DATA, OR PROFITS; OR BUSINESS INTERRUPTION) HOWEVER CAUSED AND ON
// ANY THEORY OF LIABILITY, WHETHER IN CONTRACT, STRICT LIABILITY, OR TORT
// 	(INCLUDING NEGLIGENCE OR OTHERWISE) ARISING IN ANY WAY OUT OF THE USE OF THIS
// 	SOFTWARE, EVEN IF ADVISED OF THE POSSIBILITY OF SUCH DAMAGE.

// Loosely based on Flutter's implementation:
// https://github.com/flutter/engine/blob/ae5c3603d013477d37ae301993fc0967d4ad7ed2/lib/web_ui/lib/src/engine/canvaskit/fonts.dart
// https://github.com/flutter/engine/blob/ae5c3603d013477d37ae301993fc0967d4ad7ed2/lib/web_ui/dev/roll_fallback_fonts.dart
// https://github.com/flutter/engine/blob/main/lib/web_ui/lib/src/engine/font_fallbacks.dart

#nullable enable
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
using Windows.Storage.Helpers;
using Windows.UI.Text;
using Uno.Foundation.Logging;
using Uno.Helpers;

namespace Uno.UI.Composition.Drawing;

internal static class NotoFontFallbackService
{
	public static IFontFallbackService Instance { get; } = Create(CreateFontStreamProvider(IsPackagedAsync, AppDataUriEvaluator.OpenReadAsync, MarkNotPackaged), isPackaged: IsPackagedAsync, setPackaged: SetPackaged);

	/// <summary>
	/// The browser's fallback, with the given source for the fonts' bytes (tests record what is fetched). <paramref name="isPackaged"/>
	/// says which files the app ships, by file name: none by default; <paramref name="setPackaged"/> changes that for a file.
	/// </summary>
	internal static IFontFallbackService Create(Func<string, FontWeight, FontStretch, FontStyle, CancellationToken, Task<Stream?>> fontStreamProvider, FallbackReachability? reachability = null, Func<string, Task<bool>>? isPackaged = null, Action<string, bool>? setPackaged = null)
	{
		// The text and emoji fonts come from the same host: one can't be reached, neither can the other. A file the app ships
		// is read first, whatever the pause, and says nothing about the host.
		reachability ??= new FallbackReachability(fileName: FileNameOf, isFallbackHost: IsFallbackHost);
		isPackaged ??= static _ => Task.FromResult(false);
		Func<string, Task<bool>> needsHost = async family => !await isPackaged(FileNameOf(family));
		Action<string, bool>? setFamilyPackaged = setPackaged is null ? null : (family, packaged) => setPackaged(FileNameOf(family), packaged);
		var coverage = FallbackFontMaps.CodepointsToFontFamilies
			.Select(t => new FontFallbackCoverageRange(t.start, t.end, t.fonts))
			.ToList();

		var textService = new CoverageTableFontFallbackService(coverage, fontStreamProvider, reachability, needsHost, setFamilyPackaged);
		var emojiCoverage = new List<FontFallbackCoverageRange>(EmojiFallbackData.Coverage.Length / 2);
		for (var i = 0; i < EmojiFallbackData.Coverage.Length; i += 2)
		{
			emojiCoverage.Add(new FontFallbackCoverageRange(EmojiFallbackData.Coverage[i], EmojiFallbackData.Coverage[i + 1], [EmojiFallbackData.FontFamily]));
		}
		var emojiService = new CoverageTableFontFallbackService(emojiCoverage, fontStreamProvider, reachability, needsHost, setFamilyPackaged);
		return new EmojiAwareFallbackService(textService, emojiService);
	}

	private static string[]? _fallbackHosts;

	/// <summary>Whether <paramref name="host"/> serves fallback fonts (raw.githubusercontent.com today).</summary>
	internal static bool IsFallbackHost(string host)
		=> (_fallbackHosts ??= FallbackFontMaps.FontWeightsToRawUrls.Values
			.SelectMany(static variants => variants.Values)
			.Append(EmojiFallbackData.FontUrl)
			.Select(static url => new Uri(url).Host)
			.Distinct(StringComparer.OrdinalIgnoreCase)
			.ToArray()).Contains(host, StringComparer.OrdinalIgnoreCase);

	/// <summary>The file a family is downloaded from, for the log.</summary>
	internal static string FileNameOf(string family)
		=> UrlOf(family) is { } url ? Path.GetFileName(new Uri(url).AbsolutePath) : family;

	// Where a family is downloaded from; null for a family the fallback doesn't know.
	private static string? UrlOf(string family)
		=> family == EmojiFallbackData.FontFamily
			? EmojiFallbackData.FontUrl
			: FallbackFontMaps.FontWeightsToRawUrls.TryGetValue(family == "Noto Sans CJK" ? SelectCjkVariantForCurrentCulture() : family, out var variants)
				? variants["Regular"]
				: null;

	// An app can ship any fallback font file as Assets/Fonts/<the file name its URL ends with>: it is used instead of the
	// download, as it is. The package's asset list says whether a file is there, so an app that ships none requests none.
	internal const string PackagedFontFolder = "Assets/Fonts/";

	private static readonly Dictionary<string, Task<bool>> _packaged = new(StringComparer.Ordinal);

	/// <summary>Whether the app ships <paramref name="file"/> under <see cref="PackagedFontFolder"/>, by its asset list; looked up once per file.</summary>
	internal static Task<bool> IsPackagedAsync(string file)
	{
		lock (_packaged)
		{
			if (!_packaged.TryGetValue(file, out var packaged))
			{
				_packaged[file] = packaged = IsPackaged(StorageFileHelper.ExistsInPackage, file, PackagedLookupTimeout);
			}

			return packaged;
		}
	}

	// A packaged copy that couldn't be read isn't read again in the session.
	private static void MarkNotPackaged(string file) => SetPackaged(file, false);

	private static void SetPackaged(string file, bool packaged)
	{
		lock (_packaged)
		{
			_packaged[file] = Task.FromResult(packaged);
		}
	}

	private static readonly TimeSpan PackagedLookupTimeout = TimeSpan.FromSeconds(30);

	private static bool _assetListWarned;

	// The asset list is the app's own: if it can't be read in time, the file counts as not packaged for the session and is
	// downloaded. One warning, however many files are looked up.
	internal static async Task<bool> IsPackaged(Func<string, Task<bool>> isInPackage, string file, TimeSpan timeout)
	{
		var lookup = isInPackage(PackagedFontFolder + file);
		try
		{
			return await lookup.WaitAsync(timeout);
		}
		catch (Exception e)
		{
			// A lookup given up on may still fail later, with no one waiting for it.
			_ = lookup.ContinueWith(static task => _ = task.Exception, TaskContinuationOptions.OnlyOnFaulted);
			if (!_assetListWarned)
			{
				_assetListWarned = true;
				typeof(NotoFontFallbackService).LogWarn()?.Warn($"Couldn't read the app's asset list to look for {PackagedFontFolder}{file} ({e.Message}); the fallback fonts are downloaded instead.", e);
			}

			return false;
		}
	}

	/// <summary>
	/// The fonts' bytes for the fallback: the app's own copy under <see cref="PackagedFontFolder"/> when it ships one, else the
	/// download. A packaged copy that can't be read is reported as <see cref="PackagedFontException"/> and not read again.
	/// </summary>
	internal static Func<string, FontWeight, FontStretch, FontStyle, CancellationToken, Task<Stream?>> CreateFontStreamProvider(
		Func<string, Task<bool>> isPackaged,
		Func<Uri, CancellationToken, Task<Stream>> open,
		Action<string> packagedFailed)
		=> async (family, _, _, _, ct) =>
		{
			if (UrlOf(family) is not { } url)
			{
				return null;
			}

			var file = Path.GetFileName(new Uri(url).AbsolutePath);
			if (await isPackaged(file))
			{
				try
				{
					return await FetchTextFontStream(new Uri("ms-appx:///" + PackagedFontFolder + file), open, FontStallTimeout, ct);
				}
				catch (Exception e) when (!ct.IsCancellationRequested)
				{
					packagedFailed(file);
					throw new PackagedFontException($"Not using the packaged {PackagedFontFolder}{file} ({e.Message}); the font is downloaded instead.", e);
				}
			}

			return family == EmojiFallbackData.FontFamily
				? await FetchEmojiFontStream(open, FontStallTimeout, ct)
				: await FetchTextFontStream(new Uri(url), open, FontStallTimeout, ct);
		};

	/// <summary>Whether <paramref name="codepoint"/> starts emoji fallback (see <see cref="EmojiFallbackData.Coverage"/>).</summary>
	internal static bool IsEmojiCodepoint(int codepoint) => CodepointRanges.Contains(EmojiFallbackData.Coverage, codepoint);

	/// <summary>Whether <paramref name="codepoint"/> is Emoji_Presentation=Yes: colour without U+FE0F.</summary>
	internal static bool IsDefaultEmojiPresentation(int codepoint) => CodepointRanges.Contains(EmojiFallbackData.DefaultEmojiPresentation, codepoint);

	// An error status throws with that status, so the fallback moves on to the next family. Any other failure (no response, a
	// stall, a body that stops) means the file didn't come back, which pauses fallback downloads. Like the emoji font, a text
	// font may take as long as it needs while bytes keep arriving: Noto Sans CJK is 16 MB.
	internal static async Task<Stream?> FetchTextFontStream(Uri uri, Func<Uri, CancellationToken, Task<Stream>> open, TimeSpan stallTimeout, CancellationToken ct)
	{
		using var stall = CancellationTokenSource.CreateLinkedTokenSource(ct);
		stall.CancelAfter(stallTimeout);
		using var source = await open(uri, stall.Token);
		using var progress = new ProgressStream(source, () => stall.CancelAfter(stallTimeout));
		try
		{
			return await ReadFontBytes(progress, stall.Token);
		}
		catch (HttpRequestException e)
		{
			throw new IOException($"The download of {uri} stopped ({e.Message}).", e);
		}
	}

	/// <summary>
	/// A font's bytes in one array of their size, exposed so that the fallback service keeps that array rather than copying
	/// it: read into an array of the length the response gives, else grown as the bytes arrive (also when more arrive than it
	/// gave, as a compressed response's length is the encoded one), and trimmed once at the end. A body shorter than the length
	/// the response gives is a download that stopped.
	/// </summary>
	internal static async Task<Stream> ReadFontBytes(Stream source, CancellationToken ct)
	{
		// A length is allocated up front only up to this: the largest fallback font is about 16 MB, and a header can claim anything.
		const int MaxUpFrontBytes = 64 * 1024 * 1024;

		long? announced;
		try
		{
			announced = source.Length;
		}
		catch (NotSupportedException)
		{
			announced = null;
		}

		var bytes = new byte[announced is > 0 and <= MaxUpFrontBytes ? (int)announced : 64 * 1024];
		var length = 0;
		while (true)
		{
			if (length == bytes.Length)
			{
				// Full: only grow when there is more to come.
				var next = new byte[1];
				if (await source.ReadAsync(next, ct) == 0)
				{
					break;
				}

				Array.Resize(ref bytes, bytes.Length * 2);
				bytes[length++] = next[0];
			}

			var read = await source.ReadAsync(bytes.AsMemory(length), ct);
			if (read == 0)
			{
				break;
			}

			length += read;
		}

		if (announced is { } expected && length < expected)
		{
			throw new IOException($"The download stopped after {length} of {expected} bytes.");
		}

		if (length != bytes.Length)
		{
			Array.Resize(ref bytes, length);
		}

		return new MemoryStream(bytes, 0, bytes.Length, writable: false, publiclyVisible: true);
	}

	// Used as it arrives, like the text fonts: a complete response that isn't a font fails where the font is loaded, once.
	internal static Task<Stream?> FetchEmojiFontStream(CancellationToken ct)
		=> FetchEmojiFontStream(AppDataUriEvaluator.OpenReadAsync, FontStallTimeout, ct);

	// A download that stops sending fails rather than leaving the text waiting for it. It is the time without a byte that
	// counts, not the total: a slow connection that keeps sending still gets there, and no live connection goes 30 seconds
	// without one.
	private static readonly TimeSpan FontStallTimeout = TimeSpan.FromSeconds(30);

	internal static async Task<Stream?> FetchEmojiFontStream(Func<Uri, CancellationToken, Task<Stream>> open, TimeSpan stallTimeout, CancellationToken ct)
	{
		using var stall = CancellationTokenSource.CreateLinkedTokenSource(ct);
		stall.CancelAfter(stallTimeout);
		using var source = await open(new Uri(EmojiFallbackData.FontUrl), stall.Token);
		using var progress = new ProgressStream(source, () => stall.CancelAfter(stallTimeout));
		try
		{
			return await ReadFontBytes(progress, stall.Token);
		}
		catch (HttpRequestException e)
		{
			// The download stopped on the way.
			throw new IOException($"The download of {EmojiFallbackData.FontUrl} stopped ({e.Message}).", e);
		}
	}

	// Calls back on every read that returns bytes.
	private sealed class ProgressStream(Stream inner, Action onProgress) : Stream
	{
		public override bool CanRead => true;
		public override bool CanSeek => false;
		public override bool CanWrite => false;
		public override long Length => inner.Length;
		public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); }

		public override int Read(byte[] buffer, int offset, int count) => Progress(inner.Read(buffer, offset, count));

		public override async ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default) => Progress(await inner.ReadAsync(buffer, cancellationToken));

		public override async Task<int> ReadAsync(byte[] buffer, int offset, int count, CancellationToken cancellationToken) => Progress(await inner.ReadAsync(buffer.AsMemory(offset, count), cancellationToken));

		public override void Flush()
		{
		}

		public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();

		public override void SetLength(long value) => throw new NotSupportedException();

		public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();

		private int Progress(int read)
		{
			if (read > 0)
			{
				onProgress();
			}

			return read;
		}
	}

	// Never blank: a codepoint takes the emoji font when no text font has it, and a text font when the emoji font can't load.
	internal sealed class EmojiAwareFallbackService : IFontFallbackService
	{
		private readonly IFontFallbackService _textService;
		private readonly IFontFallbackService _emojiService;

		internal EmojiAwareFallbackService(IFontFallbackService textService, IFontFallbackService emojiService)
		{
			_textService = textService;
			_emojiService = emojiService;
		}

		public async Task<string?> GetFontFamilyForCodepoint(int codepoint)
		{
			if (!IsEmojiCodepoint(codepoint))
			{
				return await _textService.GetFontFamilyForCodepoint(codepoint);
			}

			// Text-presentation symbols (e.g. U+26A0) prefer a monochrome text font, like DirectWrite.
			if (!IsDefaultEmojiPresentation(codepoint)
				&& await _textService.GetFontFamilyForCodepoint(codepoint) is { } textFamily)
			{
				return textFamily;
			}

			return await _emojiService.GetFontFamilyForCodepoint(codepoint)
				?? await _textService.GetFontFamilyForCodepoint(codepoint);
		}

		/// <summary>A text font for a codepoint that U+FE0E asks to draw as text, or <c>null</c> when none has it.</summary>
		public Task<string?> GetTextFontFamilyForCodepoint(int codepoint) => _textService.GetFontFamilyForCodepoint(codepoint);

		/// <summary>The emoji font for a codepoint of an emoji sequence, whatever its default presentation, or <c>null</c>.</summary>
		public Task<string?> GetEmojiFontFamilyForCodepoint(int codepoint) => _emojiService.GetFontFamilyForCodepoint(codepoint);

		public Task<bool?> FetchFontFamily(string fontFamily)
			=> fontFamily == EmojiFallbackData.FontFamily ? _emojiService.FetchFontFamily(fontFamily) : _textService.FetchFontFamily(fontFamily);

		public void MarkFailedToLoad(string fontFamily)
		{
			if (fontFamily == EmojiFallbackData.FontFamily)
			{
				_emojiService.MarkFailedToLoad(fontFamily);
			}
			else
			{
				_textService.MarkFailedToLoad(fontFamily);
			}
		}

		public bool IsPackagedCopy(string fontFamily)
			=> fontFamily == EmojiFallbackData.FontFamily ? _emojiService.IsPackagedCopy(fontFamily) : _textService.IsPackagedCopy(fontFamily);

		public Task<bool> ReplacePackagedCopy(string fontFamily, Func<byte[], bool> isUsable, Action<string> replaced)
			=> fontFamily == EmojiFallbackData.FontFamily
				? _emojiService.ReplacePackagedCopy(fontFamily, isUsable, replaced)
				: _textService.ReplacePackagedCopy(fontFamily, isUsable, replaced);

		public Task<Stream?> GetFontStreamForFontFamily(
			string fontFamily,
			FontWeight weight,
			FontStretch stretch,
			FontStyle style)
			=> fontFamily == EmojiFallbackData.FontFamily
				? _emojiService.GetFontStreamForFontFamily(fontFamily, weight, stretch, style)
				: _textService.GetFontStreamForFontFamily(fontFamily, weight, stretch, style);
	}

	private static string SelectCjkVariantForCurrentCulture()
	{
		var locale = CultureInfo.CurrentCulture.Name.ToLowerInvariant();
		var split = locale.Split('-');
		var languageSubtag = split[0];
		var scriptSubtag = split.Length < 2 ? "" : split[1];
		var regionSubtag = split.Length < 3 ? "" : split[2];

		return (languageSubtag, scriptSubtag, regionSubtag) switch
		{
			("zh", "hant", _) => "TraditionalChinese",
			("zh", "hans", _) => "SimplifiedChinese",
			("ja", _, _) => "Japanese",
			("ko", _, _) => "Korean",
			_ => "SimplifiedChinese"
		};
	}
}
