using System.Threading.Tasks;
using Microsoft.UI.Text;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Windows.System;
using static Private.Infrastructure.TestServices;

namespace Uno.UI.RuntimeTests.Tests.Windows_UI_Xaml_Controls;

// The direction an empty paragraph takes from input. WinUI flags an empty caret paragraph from the keyboard's reading
// direction on focus (TextBoxBase.cpp, CTextBoxBase::UpdateKeyboardLCID → SetParagraphDirectionIfEmpty), only while
// TextAlignment is DetectFromContent; measured: focus with a left-to-right keyboard clears the flag of an empty
// paragraph, not with TextAlignment set, and not in a paragraph with text. Where the keyboard isn't known (null here),
// the first strong character input brings decides. Enter copies the paragraph's format, as on WinUI (measured with
// ITextSelection.TypeText).
public partial class Given_RichEditBox
{
	private static async Task<RichEditBox> ShowFocusedRichEditBox(TextAlignment textAlignment = TextAlignment.DetectFromContent)
	{
		var sut = new RichEditBox { Width = 300, FontSize = 20, IsSpellCheckEnabled = false, TextAlignment = textAlignment };
		WindowHelper.WindowContent = sut;
		await WindowHelper.WaitForLoaded(sut);
		sut.Focus(FocusState.Programmatic);
		await WindowHelper.WaitForIdle();
		return sut;
	}

	private static (FormatEffect Flag, ParagraphAlignment Alignment) ParagraphAt(RichEditBox sut, int position)
	{
		var format = sut.Document.GetRange(position, position).ParagraphFormat;
		return (format.RightToLeft, format.Alignment);
	}

	private static readonly (FormatEffect, ParagraphAlignment) RightToLeftParagraph = (FormatEffect.On, ParagraphAlignment.Right);
	private static readonly (FormatEffect, ParagraphAlignment) LeftToRightParagraph = (FormatEffect.Off, ParagraphAlignment.Left);

	[TestMethod]
	[DataRow(null, true, true)]
	[DataRow(null, false, false)]
	[DataRow(true, true, true)]
	[DataRow(true, false, true)]
	[DataRow(false, true, false)]
	[DataRow(false, false, false)]
	public async Task When_Typing_Into_Empty_Paragraph(bool? keyboardRightToLeft, bool hebrew, bool expectRightToLeft)
	{
		using var keyboard = RichEditBox.SetKeyboardRightToLeftForTesting(keyboardRightToLeft);
		try
		{
			var sut = await ShowFocusedRichEditBox();
			var text = hebrew ? HebrewWord1 + " " + HebrewWord2 : "Hello world";
			await TypeAsync(sut, text);

			GetTextWithoutFinalEop(sut.Document, out var typed);
			Assert.AreEqual(text, typed);
			Assert.AreEqual(expectRightToLeft ? RightToLeftParagraph : LeftToRightParagraph, ParagraphAt(sut, 0));

			// While typing, the caret follows the text: at its left end on a right-to-left base.
			var block = GetDisplayBlock(sut);
			var start = block.ParsedText.GetGeometryPosition(0).CaretRect.X;
			var caret = block.ParsedText.GetGeometryPosition(text.Length).CaretRect.X;
			if (expectRightToLeft && hebrew)
			{
				Assert.IsTrue(start > 280 && caret < start, $"The text should start on the right and the caret end left of it: start {start}, caret {caret}.");
			}
			else if (!expectRightToLeft && !hebrew)
			{
				Assert.IsTrue(start < 20 && caret > start, $"The text should start on the left and the caret end right of it: start {start}, caret {caret}.");
			}
		}
		finally
		{
			WindowHelper.WindowContent = null;
		}
	}

	[TestMethod]
	[DataRow(null)]
	[DataRow(true)]
	public async Task When_Typing_With_TextAlignment_Set_Flags_Nothing(bool? keyboardRightToLeft)
	{
		using var keyboard = RichEditBox.SetKeyboardRightToLeftForTesting(keyboardRightToLeft);
		try
		{
			var sut = await ShowFocusedRichEditBox(TextAlignment.Left);
			await TypeAsync(sut, HebrewWord1);

			Assert.AreEqual(FormatEffect.Off, ParagraphAt(sut, 0).Flag);
		}
		finally
		{
			WindowHelper.WindowContent = null;
		}
	}

	[TestMethod]
	public async Task When_Typing_Neutrals_Then_Hebrew()
	{
		using var keyboard = RichEditBox.SetKeyboardRightToLeftForTesting(null);
		try
		{
			var sut = await ShowFocusedRichEditBox();
			await TypeAsync(sut, "12 ");
			Assert.AreEqual(FormatEffect.Off, ParagraphAt(sut, 0).Flag);

			await TypeAsync(sut, HebrewWord1);
			Assert.AreEqual(RightToLeftParagraph, ParagraphAt(sut, 0));

			// A Latin word in the flagged paragraph leaves it flagged.
			await TypeAsync(sut, " abc");
			Assert.AreEqual(RightToLeftParagraph, ParagraphAt(sut, 0));
		}
		finally
		{
			WindowHelper.WindowContent = null;
		}
	}

	[TestMethod]
	[DataRow(null)]
	[DataRow(false)]
	public async Task When_Typing_Hebrew_Enter_Latin(bool? keyboardRightToLeft)
	{
		// The Latin text comes from the stand-in (null), or from a left-to-right keyboard (false), as the switch to type it
		// would on WinUI.
		using var keyboard = RichEditBox.SetKeyboardRightToLeftForTesting(null);
		try
		{
			var sut = await ShowFocusedRichEditBox();
			await TypeAsync(sut, HebrewWord1);
			RaiseKey(sut, VirtualKey.Enter, unicodeKey: '\r');
			await WindowHelper.WaitForIdle();
			var second = HebrewWord1.Length + 1;

			// Enter copies the paragraph's format.
			Assert.AreEqual(RightToLeftParagraph, ParagraphAt(sut, second));

			using var latinKeyboard = RichEditBox.SetKeyboardRightToLeftForTesting(keyboardRightToLeft);
			await TypeAsync(sut, "abc");

			Assert.AreEqual(RightToLeftParagraph, ParagraphAt(sut, 0));
			Assert.AreEqual(LeftToRightParagraph, ParagraphAt(sut, second));
		}
		finally
		{
			WindowHelper.WindowContent = null;
		}
	}

	[TestMethod]
	public async Task When_Typing_Latin_After_Select_All_Delete_Of_Hebrew()
	{
		using var keyboard = RichEditBox.SetKeyboardRightToLeftForTesting(null);
		try
		{
			var sut = await ShowFocusedRichEditBox();
			await TypeAsync(sut, HebrewWord1);
			Assert.AreEqual(RightToLeftParagraph, ParagraphAt(sut, 0));

			RaiseKey(sut, VirtualKey.A, VirtualKeyModifiers.Control);
			RaiseKey(sut, VirtualKey.Delete);
			await WindowHelper.WaitForIdle();
			await TypeAsync(sut, "abc");

			GetTextWithoutFinalEop(sut.Document, out var text);
			Assert.AreEqual("abc", text);
			Assert.AreEqual(LeftToRightParagraph, ParagraphAt(sut, 0));
		}
		finally
		{
			WindowHelper.WindowContent = null;
		}
	}

	[TestMethod]
	[DataRow(TextAlignment.DetectFromContent, true)]
	[DataRow(TextAlignment.Left, false)]
	public async Task When_Pasting_Hebrew_Into_Empty_Paragraph(TextAlignment textAlignment, bool expectRightToLeft)
	{
		using var keyboard = RichEditBox.SetKeyboardRightToLeftForTesting(null);
		try
		{
			var sut = await ShowFocusedRichEditBox(textAlignment);
			sut.PasteFromClipboard(HebrewWord1 + " " + HebrewWord2);
			await WindowHelper.WaitForIdle();

			Assert.AreEqual(expectRightToLeft ? FormatEffect.On : FormatEffect.Off, ParagraphAt(sut, 0).Flag);
		}
		finally
		{
			WindowHelper.WindowContent = null;
		}
	}

	[TestMethod]
	public async Task When_Ime_Commits_Hebrew_Into_Empty_Paragraph()
	{
		using var keyboard = RichEditBox.SetKeyboardRightToLeftForTesting(null);
		var fake = new FakeImeTextBoxExtension();
		using var ime = RichEditBox.SetImeExtensionForTesting(fake);
		try
		{
			var sut = await ShowFocusedRichEditBox();
			var host = (IImeSessionHost)sut;
			host.OnImeCompositionStarted();
			host.OnImeCompositionUpdated(HebrewWord1, HebrewWord1.Length, 0, false);
			host.OnImeCompositionCompleted(HebrewWord1, false);
			await WindowHelper.WaitForIdle();

			GetTextWithoutFinalEop(sut.Document, out var text);
			Assert.AreEqual(HebrewWord1, text);
			Assert.AreEqual(RightToLeftParagraph, ParagraphAt(sut, 0));
		}
		finally
		{
			WindowHelper.WindowContent = null;
		}
	}

	[TestMethod]
	public async Task When_Text_Is_Set_Programmatically_Nothing_Is_Flagged()
	{
		using var keyboard = RichEditBox.SetKeyboardRightToLeftForTesting(null);
		try
		{
			var sut = await ShowFocusedRichEditBox();
			sut.Document.SetText(TextSetOptions.None, HebrewWord1);
			sut.Document.Selection.TypeText(HebrewWord2);
			await WindowHelper.WaitForIdle();

			Assert.AreEqual(FormatEffect.Off, ParagraphAt(sut, 0).Flag);
		}
		finally
		{
			WindowHelper.WindowContent = null;
		}
	}

	// Focus with a known keyboard, as WinUI does (measured: rows F1 to F4 of the probe).
	[TestMethod]
	[DataRow(false, true, TextAlignment.DetectFromContent, "", false)]
	[DataRow(true, false, TextAlignment.DetectFromContent, "", true)]
	[DataRow(false, true, TextAlignment.Left, "", true)]
	[DataRow(false, true, TextAlignment.DetectFromContent, "Hello", true)]
	[DataRow(null, true, TextAlignment.DetectFromContent, "", true)]
	public async Task When_Focused_With_Keyboard(bool? keyboardRightToLeft, bool flagged, TextAlignment textAlignment, string text, bool expectRightToLeft)
	{
		using var keyboard = RichEditBox.SetKeyboardRightToLeftForTesting(keyboardRightToLeft);
		try
		{
			var sut = new RichEditBox { Width = 300, FontSize = 20, IsSpellCheckEnabled = false, TextAlignment = textAlignment };
			WindowHelper.WindowContent = sut;
			await WindowHelper.WaitForLoaded(sut);
			sut.Document.SetText(TextSetOptions.None, text);
			if (flagged)
			{
				sut.Document.GetRange(0, 0).ParagraphFormat.RightToLeft = FormatEffect.On;
			}
			sut.Document.Selection.SetRange(text.Length, text.Length);

			sut.Focus(FocusState.Programmatic);
			await WindowHelper.WaitForIdle();

			Assert.AreEqual(expectRightToLeft ? FormatEffect.On : FormatEffect.Off, ParagraphAt(sut, 0).Flag);
		}
		finally
		{
			WindowHelper.WindowContent = null;
		}
	}

	// WinUI reads the numeric input scopes as an en-US keyboard (TextBoxBase.cpp, before UpdateKeyboardLCID): focus with a
	// right-to-left keyboard leaves an empty paragraph left to right.
	[TestMethod]
	public async Task When_Numeric_InputScope_Reads_As_Left_To_Right_Keyboard()
	{
		using var keyboard = RichEditBox.SetKeyboardRightToLeftForTesting(true);
		try
		{
			var scope = new Microsoft.UI.Xaml.Input.InputScope();
			scope.Names.Add(new Microsoft.UI.Xaml.Input.InputScopeName(Microsoft.UI.Xaml.Input.InputScopeNameValue.Digits));
			var sut = new RichEditBox { Width = 300, FontSize = 20, IsSpellCheckEnabled = false, InputScope = scope };
			WindowHelper.WindowContent = sut;
			await WindowHelper.WaitForLoaded(sut);
			sut.Focus(FocusState.Programmatic);
			await WindowHelper.WaitForIdle();
			await TypeAsync(sut, "12");

			Assert.AreEqual(LeftToRightParagraph, ParagraphAt(sut, 0));
		}
		finally
		{
			WindowHelper.WindowContent = null;
		}
	}

	// Ctrl+Right Shift makes the caret's paragraph right to left and Ctrl+Left Shift left to right, on the Shift's key-up
	// (measured on WinUI 3 by hand). The side comes from the key (X11, Android) or the scan code (Win32); a key pressed in
	// between cancels the gesture, and a Shift whose side isn't reported does nothing.
	[TestMethod]
	[DataRow(VirtualKey.RightShift, 0u, VirtualKey.LeftShift, 0u, false, true)]
	[DataRow(VirtualKey.Shift, 0x36u, VirtualKey.Shift, 0x2Au, false, true)]
	[DataRow(VirtualKey.RightShift, 0u, VirtualKey.LeftShift, 0u, true, false)]
	[DataRow(VirtualKey.Shift, 0u, VirtualKey.Shift, 0u, false, false)]
	public async Task When_Ctrl_Shift_Sets_Paragraph_Direction(VirtualKey rightShift, uint rightScanCode, VirtualKey leftShift, uint leftScanCode, bool otherKeyBetween, bool flips)
	{
		using var keyboard = RichEditBox.SetKeyboardRightToLeftForTesting(null);
		try
		{
			var sut = await ShowFocusedRichEditBox();
			sut.Document.SetText(TextSetOptions.None, "Hello world");
			sut.Document.Selection.SetRange(3, 3);

			RaiseDirectionGesture(sut, rightShift, rightScanCode, otherKeyBetween);
			await WindowHelper.WaitForIdle();
			Assert.AreEqual(flips ? RightToLeftParagraph : LeftToRightParagraph, ParagraphAt(sut, 0), "after Ctrl+Right Shift");

			RaiseDirectionGesture(sut, leftShift, leftScanCode, otherKeyBetween);
			await WindowHelper.WaitForIdle();
			Assert.AreEqual(LeftToRightParagraph, ParagraphAt(sut, 0), "after Ctrl+Left Shift");
		}
		finally
		{
			WindowHelper.WindowContent = null;
		}
	}

	private static void RaiseDirectionGesture(RichEditBox sut, VirtualKey shift, uint scanCode, bool otherKeyBetween)
	{
		Windows.UI.Core.CorePhysicalKeyStatus? status = scanCode == 0 ? null : new Windows.UI.Core.CorePhysicalKeyStatus { ScanCode = scanCode };
		sut.SafeRaiseEvent(UIElement.KeyDownEvent, new Microsoft.UI.Xaml.Input.KeyRoutedEventArgs(sut, VirtualKey.Control, VirtualKeyModifiers.Control));
		sut.SafeRaiseEvent(UIElement.KeyDownEvent, new Microsoft.UI.Xaml.Input.KeyRoutedEventArgs(sut, shift, VirtualKeyModifiers.Control | VirtualKeyModifiers.Shift, status));
		if (otherKeyBetween)
		{
			sut.SafeRaiseEvent(UIElement.KeyDownEvent, new Microsoft.UI.Xaml.Input.KeyRoutedEventArgs(sut, VirtualKey.F2, VirtualKeyModifiers.Control | VirtualKeyModifiers.Shift));
		}

		sut.SafeRaiseEvent(UIElement.KeyUpEvent, new Microsoft.UI.Xaml.Input.KeyRoutedEventArgs(sut, shift, VirtualKeyModifiers.Control, status));
		sut.SafeRaiseEvent(UIElement.KeyUpEvent, new Microsoft.UI.Xaml.Input.KeyRoutedEventArgs(sut, VirtualKey.Control, VirtualKeyModifiers.None));
	}
}
