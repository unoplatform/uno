using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Uno.UI.Composition.Drawing;
using Windows.UI.Text;

#nullable enable

namespace Uno.UI.RuntimeTests.Tests.Windows_UI_Xaml_Documents
{
	[TestClass]
	[PlatformSensitive]
	[RunsOnUIThread]
	public class Given_FontFallbackCoverage
	{
		private const int Alef = 0x0627;
		private const int NArySummation = 0x2211;
		private const int MathematicalBoldCapitalA = 0x1D400;

		// Noto Sans Math carries the basic Arabic letters as bases for its Arabic math alphabet, with no joining forms.
		private static readonly FontFallbackCoverageRange[] _table =
		[
			new(Alef, Alef + 1, ["Noto Sans Arabic", "Noto Sans Math"]),
			new(NArySummation, NArySummation + 1, ["Noto Sans CJK", "Noto Sans Math"]),
			new(MathematicalBoldCapitalA, MathematicalBoldCapitalA + 1, ["Noto Sans Math"]),
		];

		// The browser's text fallback, as layout asks it: the codepoints of one layout pass at once (";" separates passes).
		// The fetched families are recorded, not downloaded. Noto Sans CJK (16 MB) is fetched only for what no smaller font covers.
		[TestMethod]
		[DataRow("2713,2192,2191,2193", "Noto Sans Math", DisplayName = "check mark and arrows")]
		[DataRow("2713;2192,2191,2193", "Noto Sans Math", DisplayName = "check mark, then arrows")]
		[DataRow("2713,2192,2191,2193,2764,270F", "Noto Sans Math|Noto Sans Symbols 2", DisplayName = "then bare heart and pencil")]
		[DataRow("2764,270F,2713,2192,2191,2193", "Noto Sans Symbols 2|Noto Sans Math", DisplayName = "bare heart and pencil first")]
		[DataRow("200D;2713,2192,2191,2193,25BE", "Noto Sans Math", DisplayName = "a ZWJ first, which draws nothing and fetches nothing")]
		[DataRow("25B2", "Noto Sans Math", DisplayName = "up triangle")]
		[DataRow("26A0", "Noto Sans Symbols 2", DisplayName = "warning sign")]
		[DataRow("4E2D;2713", "Noto Sans CJK", DisplayName = "an ideograph first, then the check mark it also covers")]
		public async Task When_Symbols_Fall_Back_Then_The_Small_Fonts_Are_Fetched(string requests, string expected)
		{
			var fetched = new List<string>();
			var SUT = NotoFontFallbackService.Create(async (family, _, _, _, _) =>
			{
				fetched.Add(family);
				await Task.Yield();
				return new MemoryStream(new byte[] { 1 });
			});

			foreach (var pass in requests.Split(';'))
			{
				var lookups = pass.Split(',').Select(codepoint => SUT.GetFontFamilyForCodepoint(Convert.ToInt32(codepoint, 16))).ToList();
				await Task.WhenAll(lookups);
			}

			CollectionAssert.AreEqual(expected.Split('|'), fetched, string.Join(", ", fetched));
		}

		[TestMethod]
		[DataRow("1F600,2713,2192,2191,2193", DisplayName = "an emoji in the same text")]
		[DataRow("1F600;2713,2192,2191,2193", DisplayName = "an emoji laid out before")]
		[DataRow("2713,2192,2191,2193;1F44D,1F600", DisplayName = "emoji laid out after")]
		public async Task When_Emoji_Nearby_Then_The_Symbols_Fonts_Do_Not_Change(string requests)
		{
			var fetched = new List<string>();
			var SUT = NotoFontFallbackService.Create(async (family, _, _, _, _) =>
			{
				fetched.Add(family);
				await Task.Yield();
				return new MemoryStream(new byte[] { 1 });
			});

			foreach (var pass in requests.Split(';'))
			{
				await Task.WhenAll(pass.Split(',').Select(codepoint => SUT.GetFontFamilyForCodepoint(Convert.ToInt32(codepoint, 16))).ToList());
			}

			CollectionAssert.AreEquivalent(new[] { "Noto Sans Math", EmojiFallbackData.FontFamily }, fetched, string.Join(", ", fetched));
		}

		// The same codepoints in the same order, asked for all at once, one after the other's font arrived, and with the first font
		// slower than the rest: M = Noto Sans Math, 2 = Noto Sans Symbols 2, C = Noto Sans CJK.
		[TestMethod]
		[DataRow("2713,4E2D", "MC", DisplayName = "a check mark, then an ideograph")]
		[DataRow("4E2D,2713", "CC", DisplayName = "an ideograph, then a check mark")]
		[DataRow("2713,4FA1,683C,2192,5186", "MCCMC", DisplayName = "a check mark, then a price with an arrow")]
		[DataRow("2764,2713,4E2D,2192", "2MCM", DisplayName = "a bare heart, a check mark, an ideograph and an arrow")]
		public async Task When_Fonts_Arrive_At_Another_Time_Then_Each_Codepoint_Keeps_Its_Font(string requests, string expected)
		{
			var codepoints = requests.Split(',').Select(codepoint => Convert.ToInt32(codepoint, 16)).ToList();

			var fetchedTogether = new List<string>();
			var firstFont = new TaskCompletionSource();
			var together = NotoFontFallbackService.Create(async (family, _, _, _, _) =>
			{
				fetchedTogether.Add(family);
				await firstFont.Task;
				return new MemoryStream(new byte[] { 1 });
			});
			var lookups = codepoints.Select(together.GetFontFamilyForCodepoint).ToList();
			firstFont.SetResult();
			var resolvedTogether = await Task.WhenAll(lookups);

			var fetchedOneByOne = new List<string>();
			var oneByOne = NotoFontFallbackService.Create((family, _, _, _, _) =>
			{
				fetchedOneByOne.Add(family);
				return Task.FromResult<Stream?>(new MemoryStream(new byte[] { 1 }));
			});
			var resolvedOneByOne = new List<string?>();
			foreach (var codepoint in codepoints)
			{
				resolvedOneByOne.Add(await oneByOne.GetFontFamilyForCodepoint(codepoint));
			}

			Assert.AreEqual(expected, string.Concat(resolvedTogether.Select(Code)), "asked for together");
			Assert.AreEqual(expected, string.Concat(resolvedOneByOne.Select(Code)), "asked for one by one");
			foreach (var fetched in new[] { fetchedTogether, fetchedOneByOne })
			{
				CollectionAssert.AreEqual(resolvedTogether.Distinct().ToList(), fetched, "Fetched, against used: " + string.Join(", ", fetched));
			}
		}

		// U+2713 is covered by Noto Sans CJK, Noto Sans Math and Noto Sans Symbols 2.
		[TestMethod]
		[DataRow("Noto Sans Math", "Noto Sans Math|Noto Sans Symbols 2", DisplayName = "the first small font fails")]
		[DataRow("Noto Sans Math|Noto Sans Symbols 2", "Noto Sans Math|Noto Sans Symbols 2|Noto Sans CJK", DisplayName = "both small fonts fail")]
		public async Task When_Smaller_Fonts_Fail_To_Load_Then_The_Next_One_Is_Fetched_And_CJK_Last(string failing, string expected)
		{
			var fetched = new List<string>();
			var SUT = NotoFontFallbackService.Create(Provider(fetched, failing.Split('|')));

			Assert.AreEqual(expected.Split('|').Last(), await SUT.GetFontFamilyForCodepoint(0x2713));
			CollectionAssert.AreEqual(expected.Split('|'), fetched, string.Join(", ", fetched));
		}

		// What each codepoint resolves to, and what is fetched, for CJK text and symbols in either order. C = Noto Sans CJK,
		// M = Noto Sans Math. CJK text, its punctuation and full-width and half-width forms included, takes Noto Sans CJK in every
		// order, and never another script's font; a symbol outside the CJK blocks laid out before any CJK text keeps Noto Sans Math.
		// S = Noto Sans Symbols. A frame, a bar or a row of numbers is drawn with one font: Noto Sans Math has only some of them.
		[TestMethod]
		[DataRow("3000;4E2D,3001,3002", "C", "C;CCC", DisplayName = "ideographic space first, then a Chinese sentence")]
		[DataRow("300C,3053,300D", "C", "CCC", DisplayName = "an opening corner bracket first")]
		[DataRow("30FB;30A2", "C", "C;C", DisplayName = "katakana middle dot first")]
		[DataRow("3012;6771", "C", "C;C", DisplayName = "postal mark first")]
		[DataRow("4F60,597D,FF0C,4E16,754C,FF01", "C", "CCCCCC", DisplayName = "a Chinese sentence with full-width punctuation")]
		[DataRow("4FA1,683C,2192,5186", "C", "CCCC", DisplayName = "an ideograph first, then an arrow")]
		[DataRow("C548,B155,D558,C138,C694,2713", "C", "CCCCCC", DisplayName = "hangul, then a check mark")]
		[DataRow("2713;4FA1,683C,2192,5186", "M|C", "M;CCMC", DisplayName = "a check mark first, then an ideograph and an arrow")]
		[DataRow("2713;4E2D,3001", "M|C", "M;CC", DisplayName = "a check mark first, then an ideograph and its comma")]
		[DataRow("FF21,FF22,FF23,FF11,FF12,FF13", "C", "CCCCCC", DisplayName = "full-width Latin and digits")]
		[DataRow("FF76,FF80,FF76,FF85", "C", "CCCC", DisplayName = "half-width katakana")]
		[DataRow("1801;3001", "[Noto Sans Mongolian]|C", "[Noto Sans Mongolian];C", DisplayName = "Mongolian first, then an ideographic comma it also covers")]
		[DataRow("250C,2500,2510,2502", "C", "CCCC", DisplayName = "a frame")]
		[DataRow("2192;250C,2500,2510,2502", "M|C", "M;CCCC", DisplayName = "an arrow first, then a frame")]
		[DataRow("2192;2588,2584,2581", "M|C", "M;CCC", DisplayName = "an arrow first, then block elements")]
		[DataRow("2192;2474,2475,2476,2460", "M|S", "M;SSSS", DisplayName = "an arrow first, then parenthesized and circled numbers")]
		[DataRow("4E2D;2474,2475,2476,2460", "C", "C;CCCC", DisplayName = "an ideograph first, then parenthesized and circled numbers")]
		public async Task When_CJK_Text_Falls_Back_Then_It_Takes_The_CJK_Font_In_Any_Order(string requests, string fetchedFamilies, string resolvedFamilies)
		{
			var fetched = new List<string>();
			var SUT = NotoFontFallbackService.Create(async (family, _, _, _, _) =>
			{
				fetched.Add(family);
				await Task.Yield();
				return new MemoryStream(new byte[] { 1 });
			});

			var resolved = new List<string>();
			foreach (var pass in requests.Split(';'))
			{
				var lookups = pass.Split(',').Select(codepoint => SUT.GetFontFamilyForCodepoint(Convert.ToInt32(codepoint, 16))).ToList();
				resolved.Add(string.Concat((await Task.WhenAll(lookups)).Select(Code)));
			}

			Assert.AreEqual(fetchedFamilies, string.Join("|", fetched.Select(Code)));
			Assert.AreEqual(resolvedFamilies, string.Join(";", resolved));
		}

		// Every codepoint of the text fallback's table, as the first one to miss: the family the fallback fetched for it before Noto Sans Symbols 2
		// and the rule for Noto Sans CJK, against the one it fetches now. Each kind of change is listed, so a change to the rules
		// shows up here: Symbols 2 for what had no font, symbols outside the CJK blocks that a smaller font has, and Noto Sans CJK
		// for two Bopomofo tone marks (U+02EA and U+02EB) that Noto Sans has too.
		[TestMethod]
		public async Task When_Each_Codepoint_Misses_First_Then_Only_These_Font_Changes_From_Before()
		{
			var symbolFamilies = new HashSet<string> { "Noto Sans Math", "Noto Sans Symbols", "Noto Music" };
			var changes = new SortedDictionary<string, int>(StringComparer.Ordinal);
			var resolvedByKey = new Dictionary<string, string>();
			var coverage = FallbackFontMaps.CodepointsToFontFamilies.Select(row => new FontFallbackCoverageRange(row.start, row.end, row.fonts)).ToList();
			foreach (var (start, end, families) in FallbackFontMaps.CodepointsToFontFamilies)
			{
				var before = families.Where(family => family != "Noto Sans Symbols 2").ToList();
				for (var codepoint = start; codepoint < end; codepoint++)
				{
					// These draw nothing and never start a fetch (Given_EmojiRendering covers them).
					if (CodepointRanges.Contains(DefaultIgnorableData.Ranges, codepoint))
					{
						continue;
					}

					var isText = System.Globalization.CharUnicodeInfo.GetUnicodeCategory(codepoint) is System.Globalization.UnicodeCategory.UppercaseLetter
						or System.Globalization.UnicodeCategory.LowercaseLetter or System.Globalization.UnicodeCategory.TitlecaseLetter
						or System.Globalization.UnicodeCategory.ModifierLetter or System.Globalization.UnicodeCategory.OtherLetter
						or System.Globalization.UnicodeCategory.NonSpacingMark or System.Globalization.UnicodeCategory.SpacingCombiningMark
						or System.Globalization.UnicodeCategory.EnclosingMark;

					// Before: the first family of the row, script fonts first for a letter or mark.
					var expectedBefore = before.Count == 0
						? "none"
						: isText ? before.FirstOrDefault(family => !symbolFamilies.Contains(family)) ?? before[0] : before[0];

					var isEnclosedBoxOrBlock = codepoint is >= 0x2460 and <= 0x259F;
					var key = $"{string.Join("|", families)}#{isText}#{CodepointRanges.Contains(CjkFallbackData.Ranges, codepoint)}#{isEnclosedBoxOrBlock}";
					if (!resolvedByKey.TryGetValue(key, out var now))
					{
						var SUT = new CoverageTableFontFallbackService(coverage, async (_, _, _, _, _) =>
						{
							await Task.Yield();
							return new MemoryStream(new byte[] { 1 });
						});
						resolvedByKey[key] = now = await SUT.GetFontFamilyForCodepoint(codepoint) ?? "none";
					}

					if (now != expectedBefore)
					{
						var change = $"{expectedBefore} -> {now}";
						changes[change] = changes.TryGetValue(change, out var count) ? count + 1 : 1;
					}
				}
			}

			CollectionAssert.AreEquivalent(
				new[]
				{
					"none -> Noto Sans Symbols 2",
					"Noto Sans -> Noto Sans CJK",
					"Noto Sans CJK -> Noto Sans Math",
					"Noto Sans CJK -> Noto Sans Symbols",
					"Noto Sans CJK -> Noto Sans Symbols 2",
				},
				changes.Keys.ToList(),
				string.Join(", ", changes.Select(change => $"{change.Key}: {change.Value}")));
		}

		[TestMethod]
		public async Task When_Symbol_Font_Fetched_Then_Letter_Still_Gets_Its_Script_Font()
		{
			var fetched = new List<string>();
			var SUT = new CoverageTableFontFallbackService(_table, Provider(fetched));

			Assert.AreEqual("Noto Sans Math", await SUT.GetFontFamilyForCodepoint(MathematicalBoldCapitalA));
			Assert.AreEqual("Noto Sans Arabic", await SUT.GetFontFamilyForCodepoint(Alef));
			CollectionAssert.AreEqual(new[] { "Noto Sans Math", "Noto Sans Arabic" }, fetched);
		}

		[TestMethod]
		public async Task When_Script_Font_Fails_To_Load_Then_Symbol_Font_Is_Used()
		{
			var fetched = new List<string>();
			var SUT = new CoverageTableFontFallbackService(_table, Provider(fetched, failing: "Noto Sans Arabic"));

			Assert.AreEqual("Noto Sans Math", await SUT.GetFontFamilyForCodepoint(MathematicalBoldCapitalA));
			Assert.AreEqual("Noto Sans Math", await SUT.GetFontFamilyForCodepoint(Alef));
			CollectionAssert.AreEqual(new[] { "Noto Sans Math", "Noto Sans Arabic" }, fetched);
		}

		[TestMethod]
		public async Task When_Symbol_Covered_By_Loaded_Symbol_Font_Then_Nothing_Else_Is_Fetched()
		{
			var fetched = new List<string>();
			var SUT = new CoverageTableFontFallbackService(_table, Provider(fetched));

			Assert.AreEqual("Noto Sans Math", await SUT.GetFontFamilyForCodepoint(MathematicalBoldCapitalA));
			Assert.AreEqual("Noto Sans Math", await SUT.GetFontFamilyForCodepoint(NArySummation));
			CollectionAssert.AreEqual(new[] { "Noto Sans Math" }, fetched);
		}

		private static string Code(string? family) => family switch
		{
			"Noto Sans CJK" => "C",
			"Noto Sans Math" => "M",
			"Noto Sans Symbols" => "S",
			"Noto Sans Symbols 2" => "2",
			_ => $"[{family}]",
		};

		private static Func<string, FontWeight, FontStretch, FontStyle, CancellationToken, Task<Stream?>> Provider(List<string> fetched, params string[] failing)
			=> (family, _, _, _, _) =>
			{
				fetched.Add(family);
				return Task.FromResult<Stream?>(failing.Contains(family) ? null : new MemoryStream(new byte[] { 1 }));
			};
	}
}
