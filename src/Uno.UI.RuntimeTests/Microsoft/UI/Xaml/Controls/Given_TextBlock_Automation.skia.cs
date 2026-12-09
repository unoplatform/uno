using System;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Automation.Peers;
using Microsoft.UI.Xaml.Automation.Provider;
using Microsoft.UI.Xaml.Automation.Text;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Documents;
using Uno.UI;

#nullable enable

namespace Uno.UI.RuntimeTests.Tests.Windows_UI_Xaml_Controls
{
	public partial class Given_TextBlock_Automation
	{
		private static TextBlock CreateBlockWithLineBreakAndLink()
		{
			var sut = CreateBlock("");
			sut.Inlines.Clear();
			sut.Inlines.Add(new Run { Text = "One " });
			sut.Inlines.Add(new Run { Text = "two", FontWeight = Microsoft.UI.Text.FontWeights.Bold });
			sut.Inlines.Add(new LineBreak());
			var link = new Hyperlink();
			link.Inlines.Add(new Run { Text = "three" });
			sut.Inlines.Add(link);
			sut.Inlines.Add(new Run { Text = " four" });
			return sut;
		}

		// The accessibility bridges index TextBlock.Text with these offsets, where a LineBreak is one character: the text
		// pattern spells it "\r\n", as WinUI's does.
		[TestMethod]
		public async Task When_TextBlock_Bridge_Offsets_Match_Text()
		{
			var sut = CreateBlockWithLineBreakAndLink();
			await LoadAsync(sut);

			var provider = GetTextProvider(sut);
			var text = sut.Text;
			Assert.AreEqual("One two\nthree four", text);
			Assert.AreEqual("One two\r\nthree four", provider.DocumentRange.GetText(-1), "The pattern's text");

			var peer = FrameworkElementAutomationPeer.CreatePeerForElement(sut);
			Assert.IsTrue(AccessibilityPeerHelper.TryGetText(peer, out var bridgeText, out _));
			Assert.AreEqual(text, bridgeText, "The bridges' text");
			Assert.IsTrue(AccessibilityPeerHelper.TryGetTextLength(peer, out var length));
			Assert.AreEqual(text.Length, length, "The bridges' text length");

			for (var start = 0; start <= text.Length; start++)
			{
				for (var end = start; end <= text.Length; end++)
				{
					var range = RangeOf(provider, start, end, text.Length);
					Assert.AreEqual(text[start..end].Replace("\n", "\r\n"), range.GetText(-1), $"The text of [{start}, {end})");
					Assert.IsTrue(AccessibilityPeerHelper.TryGetTextRangeOffsets(provider, range, out var rangeStart, out var rangeEnd));
					Assert.AreEqual((start, end), (rangeStart, rangeEnd), $"The offsets of [{start}, {end})");
				}
			}
		}

		// The offsets come from the text view: a query allocates nothing for the text, however long it is.
		[TestMethod]
		public async Task When_TextBlock_Bridge_Offsets_Skip_Text_Walk()
		{
			var sut = CreateBlock(string.Concat(Enumerable.Repeat("Lorem ipsum dolor sit amet. ", 400)));
			await LoadAsync(sut);

			var provider = GetTextProvider(sut);
			var range = provider.DocumentRange;
			Assert.IsTrue(AccessibilityPeerHelper.TryGetTextRangeOffsets(provider, range, out _, out _));

			var before = GC.GetAllocatedBytesForCurrentThread();
			Assert.IsTrue(AccessibilityPeerHelper.TryGetTextRangeOffsets(provider, range, out var start, out var end));
			var allocated = GC.GetAllocatedBytesForCurrentThread() - before;

			Assert.AreEqual((0, sut.Text.Length), (start, end));
			// Without the view's offsets the bridge would read the text back twice: over 40 KB here.
			Assert.IsTrue(allocated < 1024, $"Bytes allocated by one offset query: {allocated}");
		}

		// WinUI's text range doesn't search (TextRangeAdapter::FindTextImpl returns E_NOT_SUPPORTED); a TextBlock's range on
		// Uno searches, as it did before, over the text GetText reads. A match can't split a LineBreak's "\r\n".
		[TestMethod]
		public async Task When_TextBlock_TextPattern_FindText()
		{
			var sut = CreateBlock("");
			sut.Inlines.Clear();
			sut.Inlines.Add(new Run { Text = "One a\nb" });
			sut.Inlines.Add(new LineBreak());
			sut.Inlines.Add(new Run { Text = "Two one" });
			await LoadAsync(sut);

			var provider = GetTextProvider(sut);
			var document = provider.DocumentRange;
			Assert.AreEqual("One a\nb\r\nTwo one", document.GetText(-1));

			var first = document.FindText("one", false, true);
			var last = document.FindText("one", true, true);
			Assert.AreEqual("One", first?.GetText(-1));
			Assert.AreEqual("one", last?.GetText(-1));
			Assert.IsTrue(first!.Compare(RangeOf(provider, 0, 3, 15)), "The first match is the first word");
			Assert.IsTrue(last!.Compare(RangeOf(provider, 12, 15, 15)), "The last match is the last word");
			Assert.IsNull(document.FindText("ONE", false, false), "A case-sensitive search");

			// Across the LineBreak, and inside it.
			var across = document.FindText("b\r\nT", false, false);
			Assert.AreEqual("b\r\nT", across?.GetText(-1));
			Assert.IsTrue(across!.Compare(RangeOf(provider, 6, 9, 15)), "The LineBreak is one character of the range");
			Assert.IsNull(document.FindText("\nT", false, false), "A match can't start inside a LineBreak's \"\\r\\n\"");
			Assert.IsNull(document.FindText("b\r", false, false), "A match can't end inside a LineBreak's \"\\r\\n\"");
			Assert.AreEqual("\n", document.FindText("\n", true, false)?.GetText(-1), "The text's own line end still matches");
			Assert.IsTrue(document.FindText("\n", true, false)!.Compare(RangeOf(provider, 5, 6, 15)), "Not the LineBreak's");

			// A search stays inside its range.
			var tail = RangeOf(provider, 9, 15, 15);
			Assert.AreEqual("one", tail.FindText("One", false, true)?.GetText(-1));
			Assert.IsTrue(tail.FindText("One", false, true)!.Compare(last), "Inside the range only");

			Assert.IsNull(FrameworkElementAutomationPeer.CreatePeerForElement(sut).GetPattern(PatternInterface.Text2), "WinUI's TextBlock peer serves the Text pattern only");
		}

		// A match reaching into a link is the range a character move gives there, and holds the link, as on WinUI.
		[TestMethod]
		public async Task When_TextBlock_TextPattern_FindText_Across_Link()
		{
			var sut = CreateBlock("");
			sut.Inlines.Clear();
			sut.Inlines.Add(new Run { Text = "Go to " });
			var link = new Hyperlink();
			link.Inlines.Add(new Run { Text = "site" });
			sut.Inlines.Add(link);
			sut.Inlines.Add(new Run { Text = " now" });
			await LoadAsync(sut);

			var provider = GetTextProvider(sut);
			var match = provider.DocumentRange.FindText("o si", false, false);
			Assert.AreEqual("o si", match?.GetText(-1));
			Assert.IsTrue(match!.Compare(RangeOf(provider, 4, 8, 14)), "The match is the characters it reads");

			var linkPeer = FrameworkElementAutomationPeer.CreatePeerForElement(sut).GetChildren()!.Single();
			var children = match.GetChildren();
			Assert.AreEqual(1, children?.Length ?? 0, "The match's children");
			Assert.AreSame(linkPeer, children![0].AutomationPeer, "The child is the link's peer");
		}
	}
}
