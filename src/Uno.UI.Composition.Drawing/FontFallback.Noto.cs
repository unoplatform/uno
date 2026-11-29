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
using System.Security.Cryptography;
using System.Threading;
using System.Threading.Tasks;
using Windows.UI.Text;
using Uno.Helpers;

namespace Uno.UI.Composition.Drawing;

internal static class NotoFontFallbackService
{
	public static IFontFallbackService Instance { get; } = Create(FetchNotoFontStream);

	/// <summary>The browser's fallback, with the given source for the fonts' bytes (tests record what is fetched).</summary>
	internal static IFontFallbackService Create(Func<string, FontWeight, FontStretch, FontStyle, CancellationToken, Task<Stream?>> fontStreamProvider, FallbackReachability? reachability = null)
	{
		// The text and emoji fonts come from the same host: one can't be reached, neither can the other.
		reachability ??= new FallbackReachability(fileName: FileNameOf, isFallbackHost: IsFallbackHost);
		var coverage = FallbackFontMaps.CodepointsToFontFamilies
			.Select(t => new FontFallbackCoverageRange(t.start, t.end, t.fonts))
			.ToList();

		var textService = new CoverageTableFontFallbackService(coverage, fontStreamProvider, reachability);
		var emojiCoverage = new List<FontFallbackCoverageRange>(EmojiFallbackData.Coverage.Length / 2);
		for (var i = 0; i < EmojiFallbackData.Coverage.Length; i += 2)
		{
			emojiCoverage.Add(new FontFallbackCoverageRange(EmojiFallbackData.Coverage[i], EmojiFallbackData.Coverage[i + 1], [EmojiFallbackData.FontFamily]));
		}
		var emojiService = new CoverageTableFontFallbackService(emojiCoverage, fontStreamProvider, reachability);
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
	{
		var url = family == EmojiFallbackData.FontFamily
			? EmojiFallbackData.FontUrl
			: FallbackFontMaps.FontWeightsToRawUrls.TryGetValue(family == "Noto Sans CJK" ? SelectCjkVariantForCurrentCulture() : family, out var variants)
				? variants["Regular"]
				: null;
		return url is null ? family : Path.GetFileName(new Uri(url).AbsolutePath);
	}

	/// <summary>Whether <paramref name="codepoint"/> starts emoji fallback (see <see cref="EmojiFallbackData.Coverage"/>).</summary>
	internal static bool IsEmojiCodepoint(int codepoint) => CodepointRanges.Contains(EmojiFallbackData.Coverage, codepoint);

	/// <summary>Whether <paramref name="codepoint"/> is Emoji_Presentation=Yes: colour without U+FE0F.</summary>
	internal static bool IsDefaultEmojiPresentation(int codepoint) => CodepointRanges.Contains(EmojiFallbackData.DefaultEmojiPresentation, codepoint);

	private static async Task<Stream?> FetchNotoFontStream(
		string fontFamily,
		FontWeight weight,
		FontStretch stretch,
		FontStyle style,
		CancellationToken ct)
	{
		if (fontFamily == "Noto Sans CJK")
		{
			// All CJK fonts have the same codepoint coverage; pick a regional variant by current culture.
			fontFamily = SelectCjkVariantForCurrentCulture();
		}
		else if (fontFamily == EmojiFallbackData.FontFamily)
		{
			return await FetchEmojiFontStream(ct);
		}

		if (!FallbackFontMaps.FontWeightsToRawUrls.TryGetValue(fontFamily, out var variants))
		{
			return null;
		}

		return await FetchTextFontStream(new Uri(variants["Regular"]), AppDataUriEvaluator.OpenReadAsync, FontStallTimeout, ct);
	}

	// An error status throws with that status, so the fallback moves on to the next family. Any other failure (no response, a
	// stall, a body that stops) means the file didn't come back, which pauses fallback downloads. Like the emoji font, a text
	// font may take as long as it needs while bytes keep arriving: Noto Sans CJK is 16 MB.
	internal static async Task<Stream?> FetchTextFontStream(Uri uri, Func<Uri, CancellationToken, Task<Stream>> open, TimeSpan stallTimeout, CancellationToken ct)
	{
		using var stall = CancellationTokenSource.CreateLinkedTokenSource(ct);
		stall.CancelAfter(stallTimeout);
		using var source = await open(uri, stall.Token);
		using var progress = new ProgressStream(source, () => stall.CancelAfter(stallTimeout));
		var bytes = new MemoryStream();
		try
		{
			await progress.CopyToAsync(bytes, stall.Token);
		}
		catch (HttpRequestException e)
		{
			throw new IOException($"The download of {uri} stopped ({e.Message}).", e);
		}

		bytes.Position = 0;
		return bytes;
	}

	// The font is pinned by its hash, so its length is known too: its bytes go into one array of that size. A shorter body is a
	// download that stopped; a complete response of another length or hash is the wrong file, which the fallback logs once and
	// doesn't fetch again.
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
			return await ReadEmojiFont(progress, EmojiFallbackData.FontUrl, stall.Token);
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
		public override long Length => throw new NotSupportedException();
		public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); }

		public override int Read(byte[] buffer, int offset, int count) => Progress(inner.Read(buffer, offset, count));

		public override async ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken ct = default) => Progress(await inner.ReadAsync(buffer, ct));

		public override async Task<int> ReadAsync(byte[] buffer, int offset, int count, CancellationToken ct) => Progress(await inner.ReadAsync(buffer.AsMemory(offset, count), ct));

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

	internal static async Task<Stream> ReadEmojiFont(Stream source, string origin, CancellationToken ct)
	{
		var bytes = new byte[EmojiFallbackData.FontLength];
		var length = await source.ReadAtLeastAsync(bytes, bytes.Length, throwOnEndOfStream: false, ct);
		if (length != bytes.Length)
		{
			throw new IOException($"The download of the emoji font from {origin} stopped after {length} of {bytes.Length} bytes.");
		}

		if (await source.ReadAsync(new byte[1], ct) != 0
			|| !string.Equals(Convert.ToHexStringLower(SHA256.HashData(bytes)), EmojiFallbackData.FontSha256, StringComparison.Ordinal))
		{
			throw new InvalidDataException($"The emoji font from {origin} isn't the expected file (SHA-256 {EmojiFallbackData.FontSha256}).");
		}

		// Exposed, so that the fallback service keeps this array rather than copying it.
		return new MemoryStream(bytes, 0, bytes.Length, writable: false, publiclyVisible: true);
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

		public Task<bool?> FetchFontFamily(string fontFamily)
			=> fontFamily == EmojiFallbackData.FontFamily ? _emojiService.FetchFontFamily(fontFamily) : _textService.FetchFontFamily(fontFamily);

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
