#nullable enable

using System;
using Microsoft.UI.Xaml.Documents;
using Uno;
using Uno.UI.Helpers;

namespace Microsoft.UI.Xaml.Controls
{
	// The direction an empty paragraph takes from input. WinUI sets an empty caret paragraph's right-to-left flag from the
	// keyboard's reading direction when the box gets focus, when the input language changes and when TextAlignment
	// changes, only while TextAlignment is DetectFromContent (TextBoxBase.cpp, CTextBoxBase::UpdateKeyboardLCID,
	// UpdateCaretParagraphDirection, SetParagraphDirectionIfEmpty). Where the platform tells the keyboard's language, the
	// same rule applies on focus and when input lands in an empty paragraph (in place of the input-language change, which
	// Uno's hosts don't report). Where it doesn't, the first strong character input brings into a paragraph that has none
	// decides. Text set through the API never sets the flag, as on WinUI.
	partial class RichEditBox
	{
		// Longer text beside an edit is taken to hold a strong character, rather than copied on every keystroke.
		private const int MaxNeutralParagraphLength = 256;

		private static bool _hasKeyboardRightToLeftForTesting;
		private static bool? _keyboardRightToLeftForTesting;

		/// <summary>Test hook: the keyboard's reading direction in place of the platform's; null as on a platform that doesn't tell it.</summary>
		internal static IDisposable SetKeyboardRightToLeftForTesting(bool? rightToLeft)
		{
			(_hasKeyboardRightToLeftForTesting, _keyboardRightToLeftForTesting) = (true, rightToLeft);
			return new DisposableAction(() => (_hasKeyboardRightToLeftForTesting, _keyboardRightToLeftForTesting) = (false, null));
		}

		// Whether the active keyboard writes right to left; null where the platform doesn't tell it. WinUI reads the numeric
		// input scopes as an en-US keyboard (TextBoxBase.cpp, before UpdateKeyboardLCID).
		private bool? GetKeyboardRightToLeft()
		{
			if (InputScope?.Names is { Count: > 0 } names
				&& names[0].NameValue is Input.InputScopeNameValue.Digits
					or Input.InputScopeNameValue.TelephoneNumber
					or Input.InputScopeNameValue.NumericPin
					or Input.InputScopeNameValue.NumericPassword)
			{
				return false;
			}

			if (_hasKeyboardRightToLeftForTesting)
			{
				return _keyboardRightToLeftForTesting;
			}

			return OperatingSystem.IsWindows() ? InputHelper.IsWindowsKeyboardLayoutRightToLeft() : null;
		}

		// CTextBoxBase::UpdateCaretParagraphDirection: on focus and on a TextAlignment change while focused.
		private void UpdateCaretParagraphDirection()
		{
			if (IsReadOnly
				|| TextAlignment is not TextAlignment.DetectFromContent
				|| GetKeyboardRightToLeft() is not { } rightToLeft)
			{
				return;
			}

			var selection = Document.Selection;
			if (selection.StartPosition != selection.EndPosition)
			{
				return;
			}

			var (start, contentEnd) = GetParagraphContent(selection.StartPosition);
			if (start == contentEnd)
			{
				SetParagraphDirection(start, rightToLeft);
			}
		}

		// Before input replaces [start, end) with insert: the flag the paragraph at start gets, or null to leave it.
		private bool? GetInputParagraphDirection(int start, int end, string insert)
		{
			if (TextAlignment is not TextAlignment.DetectFromContent || insert.AsSpan().TrimEnd("\r\n\u2029").IsEmpty)
			{
				return null;
			}

			var (paragraphStart, contentEnd) = GetParagraphContent(start);
			var afterStart = Math.Min(Math.Max(end, start), contentEnd);
			if (GetKeyboardRightToLeft() is { } keyboard)
			{
				return paragraphStart == start && afterStart == contentEnd ? keyboard : null;
			}

			if ((start - paragraphStart) + (contentEnd - afterStart) > MaxNeutralParagraphLength
				|| UnicodeText.GetFirstStrongRightToLeft(Document.GetTextInRange(paragraphStart, start)) is not null
				|| UnicodeText.GetFirstStrongRightToLeft(Document.GetTextInRange(afterStart, contentEnd)) is not null)
			{
				return null;
			}

			return UnicodeText.GetFirstStrongRightToLeft(insert);
		}

		// Sets the flag through the live paragraph format, which moves the alignment, as WinUI does: before the input lands,
		// while the paragraph is still as WinUI's keyboard rule finds it.
		private void SetParagraphDirection(int position, bool? rightToLeft)
		{
			if (rightToLeft is not { } value)
			{
				return;
			}

			var range = Document.GetRange(position, position);
			if ((range.ParagraphFormat.RightToLeft == global::Microsoft.UI.Text.FormatEffect.On) != value)
			{
				range.ParagraphFormat.RightToLeft = value ? global::Microsoft.UI.Text.FormatEffect.On : global::Microsoft.UI.Text.FormatEffect.Off;
			}
		}

		// The paragraph around position, without its break.
		private (int Start, int ContentEnd) GetParagraphContent(int position)
		{
			var document = Document;
			position = Math.Clamp(position, 0, document.TextLength);
			var start = document.GetParagraphStartForRender(position);
			var end = Math.Max(start, document.GetParagraphEndForRender(position));
			while (end > start && document.GetTextInRange(end - 1, end) is "\r" or "\n" or "\u2029")
			{
				end--;
			}

			return (start, end);
		}
	}
}
