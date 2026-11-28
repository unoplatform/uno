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
using System.Security.Cryptography;
using System.Threading;
using System.Threading.Tasks;
using Windows.UI.Text;
using Uno.Helpers;

namespace Uno.UI.Composition.Drawing;

internal static class NotoFontFallbackService
{
	public static IFontFallbackService Instance { get; } = CreateInstance();

	private static IFontFallbackService CreateInstance()
	{
		var coverage = FallbackFontMaps.CodepointsToFontFamilies
			.Select(t => new FontFallbackCoverageRange(t.start, t.end, t.fonts))
			.ToList();

		var textService = new CoverageTableFontFallbackService(coverage, FetchNotoFontStream);
		var emojiCoverage = new List<FontFallbackCoverageRange>(EmojiFallbackData.Coverage.Length / 2);
		for (var i = 0; i < EmojiFallbackData.Coverage.Length; i += 2)
		{
			emojiCoverage.Add(new FontFallbackCoverageRange(EmojiFallbackData.Coverage[i], EmojiFallbackData.Coverage[i + 1], [EmojiFallbackData.FontFamily]));
		}
		var emojiService = new CoverageTableFontFallbackService(emojiCoverage, FetchNotoFontStream);
		return new EmojiAwareFallbackService(textService, emojiService);
	}

	/// <summary>Whether <paramref name="codepoint"/> starts emoji fallback (see <see cref="EmojiFallbackData.Coverage"/>).</summary>
	internal static bool IsEmojiCodepoint(int codepoint) => IsInRanges(EmojiFallbackData.Coverage, codepoint);

	/// <summary>Whether <paramref name="codepoint"/> is Emoji_Presentation=Yes: colour without U+FE0F.</summary>
	internal static bool IsDefaultEmojiPresentation(int codepoint) => IsInRanges(EmojiFallbackData.DefaultEmojiPresentation, codepoint);

	// ranges: sorted [start, end) pairs.
	private static bool IsInRanges(ReadOnlySpan<int> ranges, int codepoint)
	{
		var low = 0;
		var high = ranges.Length / 2 - 1;
		while (low <= high)
		{
			var middle = low + (high - low) / 2;
			if (codepoint < ranges[2 * middle])
			{
				high = middle - 1;
			}
			else if (codepoint >= ranges[2 * middle + 1])
			{
				low = middle + 1;
			}
			else
			{
				return true;
			}
		}

		return false;
	}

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
			using var source = await AppDataUriEvaluator.ToStream(new Uri(EmojiFallbackData.FontUrl), ct);
			// Read into one exactly-bounded buffer: a growing MemoryStream plus ToArray would peak at several
			// times the font size, which on WASM permanently grows the heap.
			var bytes = new byte[6 * 1024 * 1024];
			var length = 0;
			while (true)
			{
				if (length == bytes.Length)
				{
					if (await source.ReadAsync(new byte[1], ct) != 0)
					{
						throw new InvalidDataException("The emoji fallback font exceeds its maximum permitted size.");
					}
					break;
				}

				var read = await source.ReadAsync(bytes.AsMemory(length), ct);
				if (read == 0)
				{
					break;
				}
				length += read;
			}

			var hash = Convert.ToHexStringLower(SHA256.HashData(bytes.AsSpan(0, length)));
			if (!string.Equals(hash, EmojiFallbackData.FontSha256, StringComparison.Ordinal))
			{
				throw new InvalidDataException("The emoji fallback font failed integrity validation.");
			}

			return new MemoryStream(bytes, 0, length, writable: false);
		}

		if (!FallbackFontMaps.FontWeightsToRawUrls.TryGetValue(fontFamily, out var variants))
		{
			return null;
		}

		var uri = new Uri(variants["Regular"]);
		return await AppDataUriEvaluator.ToStream(uri, ct);
	}

	private sealed class EmojiAwareFallbackService : IFontFallbackService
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
