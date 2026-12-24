#if __SKIA__
#nullable enable

using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Documents;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using static Private.Infrastructure.TestServices;

namespace Uno.UI.RuntimeTests.Tests.Windows_UI_Xaml_Controls;

// The spell-check squiggles are computed from a layout when they are drawn, so a layout the arrange reuses at another
// width places them where a fresh layout at that width would.
[TestClass]
[RunsOnUIThread]
public class Given_TextBlock_SpellCheckSquiggles
{
	[TestMethod]
	[DataRow(TextAlignment.Center)]
	[DataRow(TextAlignment.Right)]
	public async Task When_Arrange_Reuses_The_Layout_Squiggles_Follow_Its_Placement(TextAlignment alignment)
	{
		const string text = "One typo here";
		UnicodeText.SpellCheckingServiceOverrideForTesting = new TypoSpellCheckingService();
		try
		{
			// Measured at the panel's width and arranged at its own, narrower one: the arrange keeps the measured lines and
			// places them in the narrower width.
			var SUT = new TextBlock { Text = text, TextAlignment = alignment, HorizontalAlignment = HorizontalAlignment.Left, IsSpellCheckEnabled = true };
			var panel = new StackPanel { Width = 400, Children = { SUT } };
			WindowHelper.WindowContent = panel;
			await WindowHelper.WaitForLoaded(SUT);
			await WindowHelper.WaitForIdle();

			var placed = (UnicodeText)SUT.ParsedText;
			Assert.AreEqual(SUT.RenderSize.Width, placed.AvailableSize.Width, 0.01, "Precondition: the layout is placed at the arranged width.");

			var fresh = new TextBlock { Text = text, TextAlignment = alignment, HorizontalAlignment = HorizontalAlignment.Left, IsSpellCheckEnabled = true, Width = SUT.RenderSize.Width };
			panel.Children.Add(fresh);
			await WindowHelper.WaitForLoaded(fresh);
			await WindowHelper.WaitForIdle();

			var expected = Squiggles((UnicodeText)fresh.ParsedText);
			Assert.AreEqual(1, expected.Count, "The typo has a squiggle.");
			CollectionAssert.AreEqual(expected, Squiggles((UnicodeText)SUT.ParsedText));
		}
		finally
		{
			UnicodeText.SpellCheckingServiceOverrideForTesting = null;
			WindowHelper.WindowContent = null;
		}

		static List<SpellCheckSquiggle> Squiggles(UnicodeText layout)
		{
			var squiggles = new List<SpellCheckSquiggle>();
			layout.AddSpellCheckSquiggles(squiggles, 0, layout.LineCount);
			return squiggles;
		}
	}

	private sealed class TypoSpellCheckingService : ISpellCheckingService
	{
		public List<(int correctionStart, int correctionEnd)?> SpellCheck(List<int> wordBoundaries, string text)
		{
			var corrections = new List<(int correctionStart, int correctionEnd)?>(wordBoundaries.Count);
			var wordStart = 0;
			foreach (var wordEnd in wordBoundaries)
			{
				var word = text.Substring(wordStart, wordEnd - wordStart);
				var trimmed = word.Trim();
				if (trimmed == "typo")
				{
					var offset = word.IndexOf(trimmed, StringComparison.Ordinal);
					corrections.Add((offset, offset + trimmed.Length));
				}
				else
				{
					corrections.Add(null);
				}

				wordStart = wordEnd;
			}

			return corrections;
		}

		public (int replaceIndexStart, int replaceIndexEnd, List<string> suggestions)? GetSpellCheckSuggestions(string text, List<int> wordBoundaries, int correctionStart, int correctionEnd)
			=> null;
	}
}
#endif
