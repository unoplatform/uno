#if __SKIA__
#nullable enable

using Microsoft.UI.Xaml.Documents;

namespace Uno.UI.RuntimeTests.Tests.Windows_UI_Xaml_Documents;

public partial class Given_ScriptRuns
{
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
	public void When_Script_Runs_Are_Itemized(string text, string expectedStarts)
	{
		// UAX #24: Common and Inherited characters don't start a run of their own, and a closing bracket returns to
		// its opening bracket's script. Words, and CJK clauses, still shape apart for the glyph run cache.
		Assert.AreEqual(expectedStarts, string.Join(",", UnicodeText.GetShapingRunStarts(text)));
	}
}
#endif
