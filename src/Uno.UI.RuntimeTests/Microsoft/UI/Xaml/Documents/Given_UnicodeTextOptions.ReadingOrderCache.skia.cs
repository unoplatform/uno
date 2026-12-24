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
	public async Task When_ParagraphDirection_Changes_The_Shaping_Is_Not_Reused()
	{
		// Hebrew text reads right to left, unless the layout is given its paragraph's direction (a RichTextBlock's
		// TextReadingOrder of UseFlowDirection, in a left-to-right element).
		var inlines = new Inline[] { R(Hebrew) };
		await WaitForFonts(inlines, 1000);
		var leftToRight = new UnicodeTextOptions { ParagraphDirection = FlowDirection.LeftToRight };

		var detected = LayoutAfter(EmptyParsedText.Instance, inlines, 1000);
		var next = LayoutAfter(detected, inlines, 1000, leftToRight);
		var fresh = Layout(inlines, 1000, options: leftToRight);

		Assert.IsFalse(next.SharesShapingWith(detected), "The paragraph direction is resolved with the shaping.");
		Assert.AreNotEqual(((IParsedText)detected).IsBaseDirectionRightToLeft, ((IParsedText)fresh).IsBaseDirectionRightToLeft, "Precondition: the option changes the paragraph's direction.");
		Assert.AreEqual(((IParsedText)fresh).IsBaseDirectionRightToLeft, ((IParsedText)next).IsBaseDirectionRightToLeft, "base direction");
		Assert.AreEqual(fresh.LineCount, next.LineCount, "line count");
		for (var i = 0; i < fresh.LineCount; i++)
		{
			AssertLinesEqual(fresh.GetLineForTests(i), next.GetLineForTests(i), $"line {i}");
		}
	}
}
#endif
