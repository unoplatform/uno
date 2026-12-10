#if __SKIA__
#nullable enable

using System.Linq;
using System.Threading.Tasks;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Documents;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Windows.Foundation;

namespace Uno.UI.RuntimeTests.Tests.Windows_UI_Xaml_Documents;

// A layout given the layout it replaces reuses that one's shaping when the inputs match: the options a layout takes must
// leave what it shares with the next one as it found it.
public partial class Given_UnicodeTextOptions
{
	internal static UnicodeText LayoutAfter(IParsedText previousLayout, Inline[] inlines, double width, UnicodeTextOptions options = default)
		=> new UnicodeText(
			new Size(width, double.PositiveInfinity),
			inlines,
			inlines[0].FontInfo,
			0,
			0,
			LineStackingStrategy.MaxHeight,
			TextLineBounds.Full,
			FlowDirection.LeftToRight,
			null,
			TextWrapping.Wrap,
			TextTrimming.None,
			false,
			_listener,
			false,
			0,
			null,
			null,
			null,
			false,
			false,
			out _,
			options: options,
			previousLayout: previousLayout);

	[TestMethod]
	public async Task When_A_Resumed_Layout_Keeps_Its_Shaping_The_Next_Layout_Breaks_As_A_Fresh_One()
	{
		var inlines = new Inline[] { R("aaaa bbbb cccc") };
		await WaitForFonts(inlines, 1000);
		// Holds "aaaa bb" but not "aaaa bbbb": a break opportunity inside "bbbb" would split the word there.
		var width = Layout([R("aaaa bb")], double.PositiveInfinity).GetLineForTests(0).WidthWithoutTrailingSpaces + 1;

		// The resumed layout ends a line at its resume index, inside "bbbb", which isn't a break opportunity.
		var resumed = LayoutAfter(EmptyParsedText.Instance, inlines, width, new UnicodeTextOptions { ResumeIndex = 7 });
		Assert.IsTrue(resumed.KeepsShaping, "The layout should keep its shaping for the next one.");

		var next = LayoutAfter(resumed, inlines, width);
		Assert.IsTrue(next.SharesShapingWith(resumed), "The same inlines should reuse the shaping.");

		var fresh = Layout(inlines, width);
		Assert.AreEqual(fresh.LineCount, next.LineCount, "line count");
		for (var i = 0; i < fresh.LineCount; i++)
		{
			AssertLinesEqual(fresh.GetLineForTests(i), next.GetLineForTests(i), $"line {i}");
		}
	}
}
#endif
