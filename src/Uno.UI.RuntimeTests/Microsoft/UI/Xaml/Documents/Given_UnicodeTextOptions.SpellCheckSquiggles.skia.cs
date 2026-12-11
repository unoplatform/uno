#if __SKIA__
#nullable enable

using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using Microsoft.UI.Xaml.Documents;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace Uno.UI.RuntimeTests.Tests.Windows_UI_Xaml_Documents;

public partial class Given_UnicodeTextOptions
{
	// Marks every word holding "typo" as misspelled, the whole word.
	private sealed class TypoWordSpellCheckingService : ISpellCheckingService
	{
		public List<(int correctionStart, int correctionEnd)?> SpellCheck(List<int> wordBoundaries, string text)
		{
			var corrections = new List<(int correctionStart, int correctionEnd)?>(wordBoundaries.Count);
			var wordStart = 0;
			foreach (var wordEnd in wordBoundaries)
			{
				var word = text.AsSpan(wordStart, wordEnd - wordStart).TrimEnd();
				corrections.Add(word.IndexOf("typo", StringComparison.Ordinal) >= 0 ? (0, word.Length) : null);
				wordStart = wordEnd;
			}
			return corrections;
		}

		public (int replaceIndexStart, int replaceIndexEnd, List<string> suggestions)? GetSpellCheckSuggestions(string text, List<int> wordBoundaries, int correctionStart, int correctionEnd)
			=> null;
	}

	private static string TypoText(int length)
	{
		var words = new[] { "alpha", "typo", "beta", "gamma", "typo", "delta", "omega" };
		var text = new StringBuilder();
		for (var i = 0; text.Length < length; i++)
		{
			text.Append(words[i % words.Length]).Append(' ');
		}
		return text.ToString(0, length);
	}

	private static List<SpellCheckSquiggle> Squiggles(UnicodeText layout, int firstLine, int lineCount)
	{
		var squiggles = new List<SpellCheckSquiggle>();
		layout.AddSpellCheckSquiggles(squiggles, firstLine, lineCount);
		return squiggles;
	}

	[TestMethod]
	public async Task When_Squiggles_Of_A_Line_Range()
	{
		try
		{
			UnicodeText.SpellCheckingServiceOverrideForTesting = new TypoWordSpellCheckingService();
			// A flagged word too long for a line wraps, so its squiggle spans two lines and two ranges.
			var inlines = new Inline[] { R(TypoText(300) + " " + string.Concat(Enumerable.Repeat("typo", 12)) + " " + TypoText(200)) };
			await WaitForFonts(inlines, 200);
			var layout = Layout(inlines, 200, spellCheck: true);
			Assert.IsTrue(layout.LineCount > 12, $"{layout.LineCount} lines");

			var all = Squiggles(layout, 0, int.MaxValue);
			var perLine = Enumerable.Range(0, layout.LineCount).Select(i => Squiggles(layout, i, 1)).ToList();
			CollectionAssert.AreEqual(all, perLine.SelectMany(s => s).ToList(), "the lines' squiggles, one line at a time, are the text's");

			for (var i = 0; i < layout.LineCount; i++)
			{
				var line = layout.GetLineInfo(i);
				foreach (var squiggle in perLine[i])
				{
					Assert.IsTrue(squiggle.MidY > line.Top && squiggle.MidY < line.Top + line.Height + 10, $"line {i}: a squiggle at {squiggle.MidY} for a line at {line.Top}, {line.Height} high");
				}
			}

			var lineOfLongWord = perLine.FindIndex(s => s.Any(q => q.Width > 150));
			Assert.IsTrue(lineOfLongWord > 0 && perLine[lineOfLongWord + 1].Count > 0, "the long word wraps, with a squiggle on each line");
			for (var first = 1; first + 3 <= layout.LineCount; first += 2)
			{
				CollectionAssert.AreEqual(perLine.Skip(first).Take(3).SelectMany(s => s).ToList(), Squiggles(layout, first, 3), $"lines {first} to {first + 2}");
			}

			Assert.AreEqual(0, Squiggles(layout, layout.LineCount, 5).Count, "past the last line");
		}
		finally
		{
			UnicodeText.SpellCheckingServiceOverrideForTesting = null;
		}
	}

	[TestMethod]
	public async Task When_Long_Word_Has_One_Squiggle_Per_Line()
	{
		// A flagged token with no break, wrapped over more than a dozen lines: one wave per line, as long as the line.
		try
		{
			UnicodeText.SpellCheckingServiceOverrideForTesting = new TypoWordSpellCheckingService();
			var inlines = new Inline[] { R(string.Concat(Enumerable.Repeat("typo", 60))) };
			await WaitForFonts(inlines, 120);
			var layout = Layout(inlines, 120, spellCheck: true);
			Assert.IsTrue(layout.LineCount >= 12, $"{layout.LineCount} lines");

			var all = Squiggles(layout, 0, int.MaxValue);
			Assert.AreEqual(layout.LineCount, all.Count, "one squiggle per line");
			for (var i = 0; i < layout.LineCount; i++)
			{
				var line = layout.GetLineInfo(i);
				var squiggle = all[i];
				Assert.IsTrue(squiggle.MidY > line.Top && squiggle.MidY < line.Top + line.Height + 10, $"line {i}: the squiggle at {squiggle.MidY}, the line at {line.Top}");
				var span = layout.GetLineForTests(i);
				Assert.AreEqual(span.WidthWithoutTrailingSpaces, squiggle.Width, 0.5, $"line {i}: the squiggle spans the line");
			}
			CollectionAssert.AreEqual(all, Enumerable.Range(0, layout.LineCount).SelectMany(i => Squiggles(layout, i, 1)).ToList(), "the lines one at a time");
		}
		finally
		{
			UnicodeText.SpellCheckingServiceOverrideForTesting = null;
		}
	}

	[TestMethod]
	public async Task When_Squiggle_Range_Costs_Its_Lines()
	{
		// A band of 32 lines costs the same in a short text and in a long one.
		try
		{
			UnicodeText.SpellCheckingServiceOverrideForTesting = new TypoWordSpellCheckingService();
			var results = new List<(long steps, long bytes, int count)>();
			foreach (var length in new[] { 2_000, 200_000 })
			{
				var inlines = new Inline[] { R(TypoText(length)) };
				await WaitForFonts(new Inline[] { R(TypoText(200)) }, 300);
				var layout = Layout(inlines, 300, spellCheck: true);
				var firstLine = layout.LineCount / 2;
				var squiggles = new List<SpellCheckSquiggle>(1024);
				layout.AddSpellCheckSquiggles(squiggles, firstLine, 32);
				squiggles.Clear();

				var steps = UnicodeText.SpellCheckSquiggleSteps;
				var bytes = GC.GetAllocatedBytesForCurrentThread();
				layout.AddSpellCheckSquiggles(squiggles, firstLine, 32);
				results.Add((UnicodeText.SpellCheckSquiggleSteps - steps, GC.GetAllocatedBytesForCurrentThread() - bytes, squiggles.Count));
			}

			var report = string.Join("; ", results.Select(r => $"{r.steps} steps, {r.bytes} B, {r.count} squiggles"));
			Assert.IsTrue(results[0].count > 0 && results[0].count == results[1].count, report);
			Assert.AreEqual(0, results[0].bytes, report);
			Assert.AreEqual(0, results[1].bytes, report);
			// Only the two binary searches grow, by the log of the length.
			Assert.IsTrue(results[1].steps - results[0].steps <= 32, report);
		}
		finally
		{
			UnicodeText.SpellCheckingServiceOverrideForTesting = null;
		}
	}
}
#endif
