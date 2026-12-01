using System.Collections.Generic;
using System.Threading.Tasks;
using Microsoft.UI;
using Microsoft.UI.Text;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Windows.System;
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

	// Left and Right follow the caret's own paragraph: in a right-to-left one, Left moves forward in the text.
	[TestMethod]
	[DataRow(true, 0, 2, 3)]
	[DataRow(false, 0, 2, 1)]
	[DataRow(true, 1, 8, 9)]
	[DataRow(true, 1, 3, 2)]
	public async Task When_Arrow_Left_Follows_Caret_Paragraph(bool flagHebrew, int layout, int caret, int expected)
	{
		using var keyboard = RichEditBox.SetKeyboardRightToLeftForTesting(null);
		try
		{
			var sut = await ShowFocusedRichEditBox();
			var hebrew = HebrewWord1 + " " + HebrewWord2;
			var text = layout == 0 ? hebrew : "Hello\r" + hebrew;
			sut.Document.SetText(TextSetOptions.None, text);
			if (flagHebrew)
			{
				var start = layout == 0 ? 0 : 6;
				sut.Document.GetRange(start, start).ParagraphFormat.RightToLeft = FormatEffect.On;
			}
			sut.Document.Selection.SetRange(caret, caret);
			await WindowHelper.WaitForIdle();

			RaiseKey(sut, VirtualKey.Left);
			await WindowHelper.WaitForIdle();
			Assert.AreEqual(expected, sut.Document.Selection.StartPosition, "Left");

			sut.Document.Selection.SetRange(caret, caret);
			await WindowHelper.WaitForIdle();
			RaiseKey(sut, VirtualKey.Right);
			await WindowHelper.WaitForIdle();
			Assert.AreEqual(2 * caret - expected, sut.Document.Selection.StartPosition, "Right");
		}
		finally
		{
			WindowHelper.WindowContent = null;
		}
	}

	// Presses of one arrow key walk the whole document across the boundary between paragraphs of opposite directions,
	// whose ends sit on the same side, never coming back to a position: plain, with Shift (the selection's moving end)
	// and with Ctrl (by word).
	[TestMethod]
	[DataRow(true, VirtualKey.Left, false, VirtualKeyModifiers.None)]
	[DataRow(true, VirtualKey.Left, true, VirtualKeyModifiers.None)]
	[DataRow(false, VirtualKey.Right, false, VirtualKeyModifiers.None)]
	[DataRow(false, VirtualKey.Right, true, VirtualKeyModifiers.None)]
	[DataRow(true, VirtualKey.Left, false, VirtualKeyModifiers.Shift)]
	[DataRow(true, VirtualKey.Left, true, VirtualKeyModifiers.Shift)]
	[DataRow(false, VirtualKey.Right, false, VirtualKeyModifiers.Shift)]
	[DataRow(false, VirtualKey.Right, true, VirtualKeyModifiers.Shift)]
	[DataRow(true, VirtualKey.Left, false, VirtualKeyModifiers.Control)]
	[DataRow(true, VirtualKey.Left, true, VirtualKeyModifiers.Control)]
	[DataRow(false, VirtualKey.Right, false, VirtualKeyModifiers.Control)]
	[DataRow(false, VirtualKey.Right, true, VirtualKeyModifiers.Control)]
	public async Task When_Arrows_Walk_Across_Paragraphs_Of_Opposite_Directions(bool hebrewFirst, VirtualKey key, bool fromEnd, VirtualKeyModifiers modifiers)
	{
		using var keyboard = RichEditBox.SetKeyboardRightToLeftForTesting(null);
		try
		{
			var sut = await ShowFocusedRichEditBox();
			var hebrew = HebrewWord1 + " " + HebrewWord2;
			const string latin = "Hello world";
			var text = hebrewFirst ? hebrew + "\r" + latin : latin + "\r" + hebrew;
			sut.Document.SetText(TextSetOptions.None, text);
			var hebrewStart = hebrewFirst ? 0 : latin.Length + 1;
			sut.Document.GetRange(hebrewStart, hebrewStart).ParagraphFormat.RightToLeft = FormatEffect.On;
			var (start, target) = fromEnd ? (text.Length, 0) : (0, text.Length);
			sut.Document.Selection.SetRange(start, start);
			await WindowHelper.WaitForIdle();

			var shift = modifiers.HasFlag(VirtualKeyModifiers.Shift);
			var visited = new List<int> { start };
			for (var press = 0; press <= text.Length && visited[^1] != target; press++)
			{
				RaiseKey(sut, key, modifiers);
				await WindowHelper.WaitForIdle();
				var selection = sut.Document.Selection;
				var moving = shift && !fromEnd ? selection.EndPosition : selection.StartPosition;
				Assert.IsFalse(visited.Contains(moving), $"Press {press + 1} came back to {moving}: {string.Join(", ", visited)}.");
				visited.Add(moving);
			}

			Assert.AreEqual(target, visited[^1], $"The presses should reach {target}: {string.Join(", ", visited)}.");
		}
		finally
		{
			WindowHelper.WindowContent = null;
		}
	}
}
