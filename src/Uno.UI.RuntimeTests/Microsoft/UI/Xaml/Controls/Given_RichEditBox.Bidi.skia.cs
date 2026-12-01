using System.Threading.Tasks;
using Microsoft.UI;
using Microsoft.UI.Text;
using Microsoft.UI.Xaml;
using static Private.Infrastructure.TestServices;
using static Uno.UI.RuntimeTests.Helpers.TextInkHelper;

namespace Uno.UI.RuntimeTests.Tests.Windows_UI_Xaml_Controls;

public partial class Given_RichEditBox
{
	// The visually leftmost character of a right-to-left line, here its last one, is drawn on the left: its rectangle is
	// there too, not at the line's right edge.
	[TestMethod]
	// Needs a font with Hebrew letters: Segoe UI has them, other platforms depend on their fallback fonts.
	[PlatformCondition(ConditionMode.Include, RuntimeTestPlatforms.SkiaWin32)]
	public async Task When_Rtl_Line_Leftmost_Character_Rect_Is_On_Its_Ink()
	{
		try
		{
			var (host, sut) = await ShowRichEditBox(FlowDirection.LeftToRight);
			var text = HebrewWord1 + " " + HebrewWord2;
			sut.Document.SetText(TextSetOptions.None, text);
			sut.Document.GetRange(0, text.Length).CharacterFormat.ForegroundColor = Colors.Red;
			sut.Document.GetRange(text.Length - 1, text.Length).CharacterFormat.ForegroundColor = Colors.Blue;
			sut.Document.GetRange(0, text.Length).ParagraphFormat.RightToLeft = FormatEffect.On;

			var last = DrawnX(await Capture(host), Colors.Blue);
			var rect = GetDisplayBlock(sut).ParsedText.GetRectForIndex(text.Length - 1);

			Assert.IsTrue(rect.Left <= last.Min + 3 && rect.Right >= last.Max - 3, $"The last character's rectangle ({rect}) should cover its ink ({last}).");
		}
		finally
		{
			WindowHelper.WindowContent = null;
		}
	}
}
