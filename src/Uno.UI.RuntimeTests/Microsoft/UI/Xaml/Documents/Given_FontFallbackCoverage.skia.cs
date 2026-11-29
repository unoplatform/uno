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
		[DataRow("200D;2713,2192,2191,2193,25BE", "Noto Sans|Noto Sans Math", DisplayName = "a ZWJ first, as before emoji sequences")]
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
