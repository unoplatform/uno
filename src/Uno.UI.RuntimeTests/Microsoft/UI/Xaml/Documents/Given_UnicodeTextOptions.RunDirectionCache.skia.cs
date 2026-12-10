#if __SKIA__
#nullable enable

using System.Threading.Tasks;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Documents;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace Uno.UI.RuntimeTests.Tests.Windows_UI_Xaml_Documents;

public partial class Given_UnicodeTextOptions
{
	[TestMethod]
	public async Task When_ParagraphDirectionFromRuns_Changes_The_Shaping_Is_Not_Reused()
	{
		// A right-to-left run in a left-to-right element: embedded in a left-to-right paragraph, or, when the paragraph
		// takes its direction from its runs (a RichEditBox paragraph's flag), a right-to-left paragraph.
		var inlines = new Inline[] { R("Hello world......", FlowDirection.RightToLeft) };
		await WaitForFonts(inlines, 1000);
		var fromRuns = new UnicodeTextOptions { ParagraphDirectionFromRuns = true };

		var embedded = LayoutAfter(EmptyParsedText.Instance, inlines, 1000);
		var next = LayoutAfter(embedded, inlines, 1000, fromRuns);
		var fresh = Layout(inlines, 1000, options: fromRuns);

		Assert.IsFalse(next.SharesShapingWith(embedded), "The paragraph direction is resolved with the shaping.");
		Assert.AreNotEqual(((IParsedText)embedded).IsBaseDirectionRightToLeft, ((IParsedText)fresh).IsBaseDirectionRightToLeft, "Precondition: the option changes the paragraph's direction.");
		Assert.AreEqual(((IParsedText)fresh).IsBaseDirectionRightToLeft, ((IParsedText)next).IsBaseDirectionRightToLeft, "base direction");
		Assert.AreEqual(fresh.LineCount, next.LineCount, "line count");
		for (var i = 0; i < fresh.LineCount; i++)
		{
			AssertLinesEqual(fresh.GetLineForTests(i), next.GetLineForTests(i), $"line {i}");
		}
	}

	// A layout that reuses a run-directed shaping opens its paragraph bidi again, run-directed too.
	[TestMethod]
	[DataRow("Hello world, שלום עולם 123.", FlowDirection.RightToLeft)]
	[DataRow("שלום world עולם, abc (12) def", FlowDirection.RightToLeft)]
	[DataRow("abc שלום def\nשורה שנייה with English", FlowDirection.RightToLeft)]
	public async Task When_A_Run_Directed_Shaping_Is_Reused_The_Lines_Equal_A_Fresh_Layout(string text, FlowDirection runDirection)
	{
		var inlines = new Inline[] { R(text, runDirection) };
		await WaitForFonts(inlines, 120);
		var fromRuns = new UnicodeTextOptions { ParagraphDirectionFromRuns = true };
		var first = LayoutAfter(EmptyParsedText.Instance, inlines, 120, fromRuns);
		var reused = LayoutAfter(first, inlines, 120, fromRuns);
		var fresh = Layout(inlines, 120, options: fromRuns);
		Assert.IsTrue(reused.SharesShapingWith(first), "Precondition: the shaping is reused.");
		Assert.AreEqual(fresh.LineCount, reused.LineCount, "line count");
		for (var i = 0; i < fresh.LineCount; i++)
		{
			AssertLinesEqual(fresh.GetLineForTests(i), reused.GetLineForTests(i), $"line {i}");
		}
	}
}
#endif
