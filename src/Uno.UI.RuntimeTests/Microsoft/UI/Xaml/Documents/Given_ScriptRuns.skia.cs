#if __SKIA__
#nullable enable

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using Microsoft.UI.Text;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Documents;
using Microsoft.UI.Xaml.Documents.TextFormatting;
using Microsoft.UI.Xaml.Media;
using Uno.UI.RuntimeTests.Helpers;
using Windows.UI.Text;
using static Private.Infrastructure.TestServices;

namespace Uno.UI.RuntimeTests.Tests.Windows_UI_Xaml_Documents;

public partial class Given_ScriptRuns
{
	[TestMethod]
	[GitHubWorkItem("https://github.com/unoplatform/uno/issues/26961")]
	[DataRow("aaaaaaaaaaaaaaaaaaaaaaaaaaaaaP.b|\u2713", DisplayName = "A 32-character token before a fallback symbol stays whole")]
	[DataRow("aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaP|.b|\u2713", DisplayName = "A 33-character token before a fallback symbol is cut")]
	[DataRow("aaaaaaaaaaaaaaaaaaaaaaaaaaaaaP.b|\u2713|P.baaaaaaaaaaaaaaaaaaaaaaaaaaaaa", DisplayName = "A fallback symbol in a long token: each side counts on its own")]
	[DataRow("\u2713|aaaaaaaaaaaaaaaaaaaaaaaaaaaaaP.b", DisplayName = "A font change back to the element font starts the count again")]
	public async Task When_Font_Changes_Then_The_Token_Count_Restarts(string pieces)
		=> await AssertMeasuresAsItsPieces(pieces);

	[TestMethod]
	[GitHubWorkItem("https://github.com/unoplatform/uno/issues/26961")]
	// Needs a system colour emoji font, as on Windows, macOS, iOS and Android.
	[PlatformCondition(ConditionMode.Exclude, RuntimeTestPlatforms.SkiaX11 | RuntimeTestPlatforms.SkiaFrameBuffer | RuntimeTestPlatforms.SkiaWasm)]
	public async Task When_Token_Is_Followed_By_An_Emoji_Then_It_Stays_Whole()
		// 31 characters and an emoji (a surrogate pair): the run ends at the font change, with 31 characters.
		=> await AssertMeasuresAsItsPieces("aaaaaaaaaaaaaaaaaaaaaaaaaaaaP.b|" + char.ConvertFromUtf32(0x1F600));

	// The text made of the pieces measures as the pieces apart (Roboto, 40 px, unrounded). Each piece is a run of its own in
	// the whole text: the fallback symbol is in another font, and a cut falls between the other pieces, so a piece's kerning
	// is kept when it isn't cut, and the kerning across a cut is lost (Roboto kerns "P.").
	private static async Task AssertMeasuresAsItsPieces(string pieces)
	{
		var parts = pieces.Split('|');
		var family = new FontFamily(Roboto);
		Assert.IsTrue(await FontFamilyHelper.PreloadAsync(family, FontWeights.Normal, FontStretch.Normal, FontStyle.Normal), "Roboto failed to load.");
		var texts = new[] { string.Concat(parts) }.Concat(parts).ToArray();
		var canvas = new Canvas { Width = 100, Height = 400 };
		var blocks = new TextBlock[texts.Length];
		for (var i = 0; i < texts.Length; i++)
		{
			blocks[i] = new TextBlock { Text = texts[i], FontSize = 40, FontFamily = family, UseLayoutRounding = false };
			Canvas.SetTop(blocks[i], i * 60);
			canvas.Children.Add(blocks[i]);
		}

		// The fallback fonts are loaded first, so the first layout already uses them.
		var roboto = await FontDetailsCache.GetFont(family.Source, 40f, FontWeights.Normal, FontStretch.Normal, FontStyle.Normal).loadedTask;
		foreach (var rune in texts[0].EnumerateRunes().Where(r => !roboto.FontHandle.ContainsGlyph(r.Value)))
		{
			Assert.IsNotNull(await FontDetailsCache.GetFontForCodepoint(rune.Value, 40f, FontWeights.Normal, FontStretch.Normal, FontStyle.Normal), $"No fallback font for U+{rune.Value:X4}.");
		}

		await UITestHelper.Load(canvas);
		await WindowHelper.WaitForIdle();
		double Sum() => blocks.Skip(1).Sum(b => b.ActualWidth);

		Assert.AreEqual(Sum(), blocks[0].ActualWidth, 0.5, $"\"{pieces}\" should measure as its pieces: {blocks[0].ActualWidth:0.###} wide, against {string.Join(" + ", blocks.Skip(1).Select(b => b.ActualWidth.ToString("0.###")))}.");
	}

	[TestMethod]
	[GitHubWorkItem("https://github.com/unoplatform/uno/issues/26961")]
	public async Task When_Short_Line_After_Break_Then_Not_Cut()
	{
		// The bound counts each line on its own: a 12-character line after a 28-character one keeps its "P." kerning, as
		// alone.
		var family = new FontFamily(Roboto);
		Assert.IsTrue(await FontFamilyHelper.PreloadAsync(family, FontWeights.Normal, FontStretch.Normal, FontStyle.Normal), "Roboto failed to load.");
		var line1 = new string('i', 28);
		const string line2 = "WWP.WWWWWWWW";
		var texts = new[] { line1 + "\n" + line2, line2, line1 };
		var canvas = new Canvas { Width = 100, Height = 400 };
		var blocks = new TextBlock[texts.Length];
		for (var i = 0; i < texts.Length; i++)
		{
			blocks[i] = new TextBlock { Text = texts[i], FontSize = 40, FontFamily = family, UseLayoutRounding = false };
			Canvas.SetTop(blocks[i], i * 120);
			canvas.Children.Add(blocks[i]);
		}

		await UITestHelper.Load(canvas);
		var widths = blocks.Select(b => b.ActualWidth).ToArray();

		Assert.IsTrue(widths[1] > widths[2], $"The second line should be the wider: {widths[1]:0.###} against {widths[2]:0.###}.");
		Assert.AreEqual(widths[1], widths[0], 0.25, $"The two-line text should be as wide as its second line alone: {widths[0]:0.###} against {widths[1]:0.###}.");
	}

	private static readonly string[] TokenExtras =
		"0 1 9 . , - / : ? = & # * _ ~ ! \" ' + @ % ; ( ) [ ] { } < > | ^ ` $ \\".Split(' ')
		.Concat(new[]
		{
			"\u007F", "\u0301", "\u0308", "\u200D", "\u200C", "\uFE0F", "\uFE0E", "\U00010330", "\U0001F600", "\U0001F468\u200D\U0001F4BB",
			"1\uFE0F\u20E3", "#\u20E3", "*\uFE0F\u20E3", "\u20E3", "\u064E", "\u0651", "\u0661", "\u0662", "\u0640", "\u060C",
			"\u0600", "\u0601", "\u06DD", "\u070F", "\u05B4", "\u05BC", "\u200E", "\u200F", "\u202B", "\u202C", "\u2067", "\u2069",
			"\t", "\n", "\r\n", "\u3001", "\u093F", "\u094D", "\U0001F44D\U0001F3FD", "\U0001F1EB\U0001F1F7", "\u00A0", "\u2019", "\uE000",
		})
		.ToArray();

	private static readonly string[][] TokenLetters =
	[
		["a", "b", "P", "x", "Z", "e", "T", "f"],
		["\u0628", "\u0645", "\u0631", "\u0644", "\u0627"],
		["\u05D0", "\u05D1", "\u05E9"],
		["\u0915", "\u0937", "\u093E"],
		["\u0E2A", "\u0E31", "\u0E14"],
		["\u6771", "\u4EAC"],
		["\U00010330", "\U00010331"],
	];

	private static int CodepointAt(string text, int index)
		=> char.IsHighSurrogate(text[index]) && index + 1 < text.Length && char.IsLowSurrogate(text[index + 1]) ? char.ConvertToUtf32(text[index], text[index + 1]) : text[index];

	private static int CodepointBefore(string text, int index)
		=> index >= 2 && char.IsLowSurrogate(text[index - 1]) && char.IsHighSurrogate(text[index - 2]) ? char.ConvertToUtf32(text[index - 2], text[index - 1]) : text[index - 1];

	private static readonly char[] HardLineBreaks = ['\n', '\r', '\v', '\f', '\u0085', '\u2028', '\u2029'];

	private static HashSet<int> GraphemeBoundaries(string text)
	{
		var boundaries = new HashSet<int> { 0 };
		for (var i = 0; i < text.Length;)
		{
			i += StringInfo.GetNextTextElementLength(text, i);
			boundaries.Add(i);
		}
		return boundaries;
	}

	// Where runs start without the token cut: the script runs of UAX #24, words and CJK clauses.
	private static List<int> ScriptRunStarts(string text)
	{
		var starts = new List<int>();
		var tracker = new UnicodeText.ScriptRunTracker();
		for (var i = 0; i < text.Length;)
		{
			var codepoint = CodepointAt(text, i);
			if (tracker.StartsRun(codepoint, UnicodeText.GetScript(codepoint)))
			{
				starts.Add(i);
			}
			i += codepoint > 0xFFFF ? 2 : 1;
		}
		return starts;
	}

	[TestMethod]
	[GitHubWorkItem("https://github.com/unoplatform/uno/issues/26961")]
	public void When_Tokens_Are_Generated_Then_Cuts_Fall_Where_Master_Ended_Runs()
	{
		// 3,000 generated texts (fixed seed) of letters of one or several scripts, ASCII punctuation and digits, marks,
		// joiners, variation selectors, keycaps, emoji sequences, flags, prepended marks, bidi controls and line breaks,
		// of 1 to 2,000 characters. Every run start the token cut adds is at a grapheme cluster boundary (UAX #29, as .NET
		// finds it: the ICU data Uno bundles has no character break rules), before an
		// ASCII non-letter, not after a joiner, and where the raw script changes, so master started a run there too; such a
		// place is left uncut only in a line of a run of 32 characters or fewer; the script runs' own starts are all kept;
		// and the runs put together are the text.
		var random = new Random(26963);
		var failures = new List<string>();
		var cuts = 0;
		for (var n = 0; n < 3000 && failures.Count < 10; n++)
		{
			var length = (n % 6) switch { 0 => 31, 1 => 33, 2 => random.Next(28, 40), 3 => random.Next(1, 300), 4 => random.Next(30, 120), _ => random.Next(300, 2000) };
			var letters = TokenLetters[random.Next(TokenLetters.Length)];
			var mixed = random.Next(5) == 0;
			var letterShare = random.Next(40, 95);
			var builder = new StringBuilder();
			while (builder.Length < length)
			{
				var set = mixed ? TokenLetters[random.Next(TokenLetters.Length)] : letters;
				builder.Append(random.Next(100) < letterShare ? set[random.Next(set.Length)] : TokenExtras[random.Next(TokenExtras.Length)]);
			}

			var text = builder.ToString();
			var starts = UnicodeText.GetShapingRunStarts(text);
			var scriptRuns = ScriptRunStarts(text);
			var clusters = GraphemeBoundaries(text);
			void Fail(string what) => failures.Add($"{what} in \"{string.Concat(text.Select(c => c is >= ' ' and <= '~' ? c.ToString() : $"\\u{(int)c:X4}"))}\": [{string.Join(",", starts)}]");

			if (starts.Zip(starts.Skip(1)).Any(p => p.First >= p.Second) || starts.Any(s => s <= 0 || s >= text.Length))
			{
				Fail("run starts out of order or out of the text");
				continue;
			}
			if (scriptRuns.Except(starts).Any())
			{
				Fail("a script run start is lost");
			}
			var pieces = new List<string>();
			var bounds = new[] { 0 }.Concat(starts).Append(text.Length).ToArray();
			for (var k = 0; k + 1 < bounds.Length; k++)
			{
				pieces.Add(text[bounds[k]..bounds[k + 1]]);
			}
			if (string.Concat(pieces) != text)
			{
				Fail("the runs don't make up the text");
			}

			bool IsPlace(int q)
				=> q > 0 && text[q] is >= '!' and <= '~' && !char.IsAsciiLetter(text[q]) && clusters.Contains(q)
					&& CodepointBefore(text, q) is not (0x200C or 0x200D) && UnicodeText.GetScript(CodepointBefore(text, q)) != UnicodeText.GetScript(text[q]);
			for (var q = 1; q < text.Length; q++)
			{
				if (IsPlace(q) && !starts.Contains(q))
				{
					// The line of the script run the place is in: from the last hard line break or run start, to the next.
					var from = Math.Max(scriptRuns.Where(s => s <= q).DefaultIfEmpty(0).Max(), text.LastIndexOfAny(HardLineBreaks, q - 1) + 1);
					var nextBreak = text.IndexOfAny(HardLineBreaks, q);
					var to = Math.Min(scriptRuns.Where(s => s > q).DefaultIfEmpty(text.Length).Min(), nextBreak < 0 ? text.Length : nextBreak);
					if (to - from > 32)
					{
						Fail($"a place at {q} left uncut in a line of {to - from} characters");
					}
				}
			}

			foreach (var cut in starts.Except(scriptRuns))
			{
				cuts++;
				var c = text[cut];
				var previous = CodepointBefore(text, cut);
				if (c is < ' ' or > '~' || char.IsAsciiLetter(c))
				{
					Fail($"a cut at {cut} before a character other than an ASCII non-letter");
				}
				else if (!clusters.Contains(cut))
				{
					Fail($"a cut at {cut} inside a grapheme cluster");
				}
				else if (previous is 0x200C or 0x200D)
				{
					Fail($"a cut at {cut} after a joiner");
				}
				else if (UnicodeText.GetScript(previous) == UnicodeText.GetScript(c))
				{
					Fail($"a cut at {cut} where master started no run");
				}
			}
		}

		Assert.AreEqual(0, failures.Count, string.Join("\n", failures));
		Assert.IsTrue(cuts > 1000, $"Only {cuts} cuts were made: the generator should make long tokens.");
	}

	[TestMethod]
	[GitHubWorkItem("https://github.com/unoplatform/uno/issues/26961")]
	public void When_A_Character_Is_Typed_Into_A_Long_Token_Then_Only_Nearby_Cuts_Move()
	{
		// A token of 64 to 400 characters in one script (letters, digits, ASCII punctuation, a mark), without spaces, brackets
		// or line breaks, and a character of the same kinds typed at a random position. Whether a place is cut depends only
		// on the character at it and the one before, so after the edit at e the cuts are the same as before (shifted past
		// e) except at e and e + 1, wherever the edit is: the runs on either side keep hitting the glyph run cache.
		var random = new Random(26963);
		string[][] alphabets =
		[
			["a", "b", "P", "x", "Z", "e", "T", "f", "0", "7", ".", "/", "-", "_", ":", "=", "&", "?", ",", ";", "+", "*", "~", "!", "#", "%", "@", "|", "^", "$", "<", ">", "\"", "'", "\u0301"],
			["\u0628", "\u0645", "\u0631", "\u0644", "\u0627", "0", "7", ".", "/", "-", "_", ":", "=", "&", "?", ",", ";", "+", "*", "~", "!", "#", "%", "@", "\u064E"],
		];
		var failures = new List<string>();
		for (var n = 0; n < 2000 && failures.Count < 10; n++)
		{
			var alphabet = alphabets[n % 2];
			var builder = new StringBuilder(alphabet[random.Next(5)]);
			var length = random.Next(64, 400);
			while (builder.Length < length)
			{
				builder.Append(alphabet[random.Next(alphabet.Length)]);
			}

			var text = builder.ToString();
			var at = random.Next(1, text.Length + 1);
			var typed = alphabet[random.Next(alphabet.Length - 1)];
			var edited = text.Insert(at, typed);

			var before = UnicodeText.GetShapingRunStarts(text).Select(s => s < at ? s : s + typed.Length);
			var after = UnicodeText.GetShapingRunStarts(edited);
			var moved = before.Except(after).Concat(after.Except(before)).Where(s => s < at || s > at + typed.Length).ToList();
			if (moved.Count > 0)
			{
				failures.Add($"typing at {at} in a {text.Length}-character token moved the cuts at [{string.Join(",", moved)}]");
			}
		}

		Assert.AreEqual(0, failures.Count, string.Join("\n", failures));
	}

	[TestMethod]
	[GitHubWorkItem("https://github.com/unoplatform/uno/issues/26961")]
	public async Task When_Token_Passes_Cache_Length_Then_It_Is_Cut_At_Punctuation()
	{
		// A token without spaces longer than the glyph run cache keeps (32 characters) is cut wherever punctuation follows a
		// letter. Here that is once, between the 32nd character, a 'P', and a '.', a pair Roboto kerns: the token measures
		// its two pieces apart, as master shaped them (WinUI keeps the pair).
		const string first = "aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaP";
		const string second = ".bcdbcdbcd";
		var family = new FontFamily(Roboto);
		Assert.IsTrue(await FontFamilyHelper.PreloadAsync(family, FontWeights.Normal, FontStretch.Normal, FontStyle.Normal), "Roboto failed to load.");

		// In a Canvas, so the long token's width isn't capped by the window's.
		var texts = new[] { first + second, first, second };
		var canvas = new Canvas { Width = 100, Height = 200 };
		var blocks = new TextBlock[texts.Length];
		for (var i = 0; i < texts.Length; i++)
		{
			blocks[i] = new TextBlock { Text = texts[i], FontSize = 40, FontFamily = family, UseLayoutRounding = false };
			Canvas.SetTop(blocks[i], i * 60);
			canvas.Children.Add(blocks[i]);
		}

		await UITestHelper.Load(canvas);
		var widths = blocks.Select(b => b.ActualWidth).ToArray();

		Assert.AreEqual(widths[1] + widths[2], widths[0], 0.5, $"The token should measure its pieces apart: {widths[0]:0.###} wide, against {widths[1]:0.###} + {widths[2]:0.###}.");
	}

	[TestMethod]
	[DataRow("\u0628\u064E\u0628\u064E", "", DisplayName = "Arabic letters with fathas")]
	[DataRow("\u0628\u0651\u064E\u0628", "", DisplayName = "Arabic letter with shadda and fatha")]
	[DataRow("\u0628\u0640\u0628", "", DisplayName = "Tatweel")]
	[DataRow("\u0628\u200D\u0628\u200C\u0628", "", DisplayName = "ZWJ and ZWNJ")]
	[DataRow("\u0628\u0628 \u0628\u060C \u0663", "2,5", DisplayName = "Arabic words split at spaces, comma and digit")]
	[DataRow("\u05D1\u05B8\u0591\u05D1", "", DisplayName = "Hebrew niqqud and cantillation")]
	[DataRow("\u0712\u064E\u0712", "", DisplayName = "Syriac with an Arabic mark")]
	[DataRow("e\u0301", "", DisplayName = "Latin with a combining acute")]
	[DataRow("\u0915\u0951", "", DisplayName = "Devanagari with an inherited stress sign")]
	[DataRow("\U0001F468\u200D\U0001F469\u200D\U0001F467", "", DisplayName = "Emoji ZWJ sequence")]
	[DataRow("\u2764\uFE0F\U0001F44D\U0001F3FD", "", DisplayName = "Emoji with variation selector and skin tone")]
	[DataRow("\u064E\u0628", "", DisplayName = "Mark at the start")]
	[DataRow("1. ab", "", DisplayName = "Leading Common characters")]
	[DataRow("ab \u0391\u0392", "2,3", DisplayName = "Latin then Greek")]
	[DataRow("ab\u05D0", "2", DisplayName = "Latin then Hebrew")]
	[DataRow("\u041F (ab) \u041F", "1,3,5,6", DisplayName = "Closing bracket takes its opening bracket's script")]
	[DataRow("(ab \u03B1)", "3,4,5", DisplayName = "Leading bracket resolved by the following script")]
	[DataRow("\u0431[a(\u03B1)]", "2,4,5,6", DisplayName = "Nested brackets")]
	[DataRow("\u0431\u298Da\u2990", "2,3", DisplayName = "Brackets U+298D and U+2990 pair")]
	[DataRow("\u0431\u298Fa\u298E", "2,3", DisplayName = "Brackets U+298F and U+298E pair")]
	[DataRow("\u0431\u2329a\u3009", "2,3", DisplayName = "U+2329 pairs with U+3009")]
	[DataRow("a    b", "1", DisplayName = "Only the first space of several starts a run")]
	[DataRow("a\nb\u0628\u064E\r\n\u0628", "3", DisplayName = "Line breaks stay in the run")]
	[DataRow("\u6211\u4EEC\u4ECA\u5929\uFF0C\u5929\u6C14\u5F88\u597D\u3002\u8D70\u5427", "5,10", DisplayName = "Chinese clauses")]
	[DataRow("\u6771\u4EAC\u3078\u3001\u884C\u304F\u3002", "2,4,5", DisplayName = "Japanese kanji, kana and clause ends")]
	[DataRow("\u300C\u597D\u3002\u300D\u8D70", "4", DisplayName = "Closing quote stays with its clause")]
	[DataRow("\u0E2A\u0E27\u0E31\u0E2A\u0E14\u0E35 \u0E04\u0E23\u0E31\u0E1A", "6", DisplayName = "Thai phrases")]
	[DataRow("https://example.com/products/category/item?id=12345&ref=home&lang=en", "5,15,19,28,37,42,45,55,60,65", DisplayName = "A long URL is cut wherever punctuation follows a letter")]
	[DataRow("{\"id\":12345,\"name\":\"example\",\"tags\":[\"alpha\",\"beta\"],\"active\":true}", "4,17,27,34,43,50,60,66", DisplayName = "A long JSON line")]
	[DataRow("\u0645\u0631\u062D\u0628\u0627123\u0645\u0631\u062D\u0628\u0627123\u0645\u0631\u062D\u0628\u0627123\u0645\u0631\u062D\u0628\u0627123\u0645\u0631\u062D\u0628\u0627123\u0645\u0631\u062D\u0628\u0627123", "5,13,21,29,37,45", DisplayName = "A long Arabic and digits token")]
	[DataRow("aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa\u0301.bcd", "32", DisplayName = "The 32nd character is a combining mark")]
	[DataRow("aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa\u200D.bb.cc", "35", DisplayName = "The 32nd character is a joiner")]
	[DataRow("-\U00010330\U00010330\U00010330\U00010330\U00010330\U00010330\U00010330\U00010330\U00010330\U00010330\U00010330\U00010330\U00010330\U00010330\U00010330\U00010330.\U00010331\U00010332", "33", DisplayName = "A surrogate pair at the 32nd character")]
	[DataRow("x(aaaaaaaaaaaaaaaaaaaaaaaaaaaaa)bcd", "1,31", DisplayName = "The 32nd character is a closing bracket")]
	[DataRow("aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa", "", DisplayName = "A 40-letter word stays whole")]
	[DataRow("aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa.", "", DisplayName = "32 characters stay whole")]
	[DataRow("aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa.b", "31", DisplayName = "33 characters are cut")]
	[GitHubWorkItem("https://github.com/unoplatform/uno/issues/26961")]
	[DataRow("Apple,Red,12\nBanana,Yellow,7\nCherry,Dark,30\n", "", DisplayName = "Short lines of a long text without spaces stay whole")]
	[DataRow("Name:\nEmail:\nPhone:\nAddress:\nCity:\nCountry:\n", "", DisplayName = "Short labels on lines of their own stay whole")]
	[DataRow("path/to/some/where/over/thirty/two\nab.cd", "4,7,12,18,23,30", DisplayName = "Only the long line is cut")]
	[DataRow("\u0628\u0628\u0628\u0628\u0628\u0628\u0628\u0628\u0628\u0628\u0628\u0628\u0628\u0628\u0628\u0628\u0628\u0628\u0628\u0628\u0628\u0628\u0628\u0628\u0628\u0628\u0628\u0628\u0628\u0628\u0628\u0600123.x", "36", DisplayName = "No cut after an Arabic number sign")]
	public void When_Script_Runs_Are_Itemized(string text, string expectedStarts)
	{
		// UAX #24: Common and Inherited characters don't start a run of their own, and a closing bracket returns to
		// its opening bracket's script. Words, and CJK clauses, still shape apart for the glyph run cache, and a line of a
		// run longer than 32 characters is cut wherever an ASCII digit or punctuation follows a letter or mark.
		Assert.AreEqual(expectedStarts, string.Join(",", UnicodeText.GetShapingRunStarts(text)));
	}
}
#endif
