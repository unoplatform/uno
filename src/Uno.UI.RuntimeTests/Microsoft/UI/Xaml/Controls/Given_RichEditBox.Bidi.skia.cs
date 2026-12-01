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

	// Where the caret sits in an empty paragraph, read from the layout (left-to-right coordinates whatever the control's
	// FlowDirection): on the right only in a right-to-left paragraph, as on WinUI, where the control's FlowDirection doesn't
	// move it. The ITextRange geometry can't show it in a right-to-left control: Uno mirrors its client coordinates there,
	// WinUI doesn't.
	[TestMethod]
	[DataRow(FlowDirection.LeftToRight, false, false)]
	[DataRow(FlowDirection.LeftToRight, false, true)]
	[DataRow(FlowDirection.LeftToRight, true, false)]
	[DataRow(FlowDirection.LeftToRight, true, true)]
	[DataRow(FlowDirection.RightToLeft, false, false)]
	[DataRow(FlowDirection.RightToLeft, false, true)]
	[DataRow(FlowDirection.RightToLeft, true, false)]
	[DataRow(FlowDirection.RightToLeft, true, true)]
	public async Task When_Empty_Paragraph_Caret_Follows_Its_Flag(FlowDirection flowDirection, bool middleParagraph, bool rightToLeftParagraph)
	{
		try
		{
			var (_, sut) = await ShowRichEditBox(flowDirection);
			sut.Document.SetText(TextSetOptions.None, middleParagraph ? "Hello\r\rworld" : "");
			var position = middleParagraph ? "Hello\r".Length : 0;
			if (rightToLeftParagraph)
			{
				SetRightToLeft(sut, position, position);
			}
			await WindowHelper.WaitForIdle();

			var caret = GetDisplayBlock(sut).ParsedText.GetRectForIndex(position);

			if (rightToLeftParagraph)
			{
				Assert.IsTrue(caret.X > 280, $"The caret should be on the right: {caret}.");
			}
			else
			{
				Assert.IsTrue(caret.X < 20, $"The caret should be on the left: {caret}.");
			}
		}
		finally
		{
			WindowHelper.WindowContent = null;
		}
	}
}
