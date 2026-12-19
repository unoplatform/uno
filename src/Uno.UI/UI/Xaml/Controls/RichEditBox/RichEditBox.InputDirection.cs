#nullable enable

using System;
using Microsoft.UI.Xaml.Documents;
using Microsoft.UI.Xaml.Input;
using Uno;
using Uno.UI.Helpers;
using Windows.System;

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

		// The Shift of a Ctrl+Shift direction gesture under way: true for the right Shift, false for the left.
		private bool? _directionGestureRightToLeft;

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
				SetParagraphDirection(start, start, rightToLeft);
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

		// Sets the flag of the paragraphs touched by [start, end) through the live paragraph format, which moves the
		// alignment, as WinUI does; for input, before it lands, while the paragraph is still as the keyboard rule finds it.
		// A keystroke or a gesture never throws: paragraphs whose format can't change (protected text) keep their direction,
		// as WinUI ignores a direction it can't set (TextBoxBase.cpp, SetParagraphDirectionIfEmpty).
		private void SetParagraphDirection(int start, int end, bool? rightToLeft)
		{
			if (rightToLeft is not { } value || !Document.CanSetParagraphFormatOverRange(start, end))
			{
				return;
			}

			var range = Document.GetRange(start, end);
			if ((range.ParagraphFormat.RightToLeft == global::Microsoft.UI.Text.FormatEffect.On) != value)
			{
				range.ParagraphFormat.RightToLeft = value ? global::Microsoft.UI.Text.FormatEffect.On : global::Microsoft.UI.Text.FormatEffect.Off;
			}
		}

		// Ctrl+Right Shift makes the selection's paragraphs right to left, Ctrl+Left Shift left to right, on the Shift's key-up
		// with no other key pressed since (measured on WinUI 3; the gesture is RichEdit's). Hosts that don't report the side
		// of a Shift pressed with Ctrl (the browser, macOS, iOS) don't get it.
		private void TrackDirectionGestureKeyDown(KeyRoutedEventArgs args)
		{
			if (args.Key is VirtualKey.Shift or VirtualKey.LeftShift or VirtualKey.RightShift
				&& (args.KeyboardModifiers & (VirtualKeyModifiers.Control | VirtualKeyModifiers.Menu | VirtualKeyModifiers.Windows)) == VirtualKeyModifiers.Control)
			{
				_directionGestureRightToLeft = GetShiftSideRightToLeft(args);
			}
			else if (args.Key is not (VirtualKey.Control or VirtualKey.LeftControl or VirtualKey.RightControl))
			{
				_directionGestureRightToLeft = null;
			}
		}

		private void ApplyDirectionGestureKeyUp(KeyRoutedEventArgs args)
		{
			if (args.Key is not (VirtualKey.Shift or VirtualKey.LeftShift or VirtualKey.RightShift))
			{
				return;
			}

			var rightToLeft = _directionGestureRightToLeft;
			_directionGestureRightToLeft = null;
			if (rightToLeft is not { } value
				|| GetShiftSideRightToLeft(args) != value
				|| (args.KeyboardModifiers & (VirtualKeyModifiers.Control | VirtualKeyModifiers.Menu | VirtualKeyModifiers.Windows)) != VirtualKeyModifiers.Control
				|| IsReadOnly)
			{
				return;
			}

			var selection = Document.Selection;
			SetParagraphDirection(selection.StartPosition, selection.EndPosition, value);
		}

		// True for the right Shift, false for the left, null where the host doesn't say (Win32 reports Shift with the scan code).
		private static bool? GetShiftSideRightToLeft(KeyRoutedEventArgs args) => args.Key switch
		{
			VirtualKey.RightShift => true,
			VirtualKey.LeftShift => false,
			VirtualKey.Shift => args.KeyStatusIfReported?.ScanCode switch
			{
				0x36 => true,
				0x2A => false,
				_ => null,
			},
			_ => null,
		};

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
