#nullable enable

using System;
using Uno;
using Uno.UI.Helpers;

namespace Microsoft.UI.Xaml.Controls;

// The direction an empty TextBox takes from input. WinUI sets an empty paragraph's direction from the keyboard's reading
// direction when the box gets focus, when the input language changes and when TextAlignment changes, only while
// TextAlignment is DetectFromContent (TextBoxBase.cpp, CTextBoxBase::UpdateKeyboardLCID, UpdateCaretParagraphDirection,
// SetParagraphDirectionIfEmpty). Uno's hosts don't report an input-language change. Where the platform doesn't tell the
// keyboard's direction, left to right stands in for it. Text set through the API doesn't reset it, as on WinUI.
internal sealed partial class TextBoxCore
{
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
			|| (IsTextAlignmentExplicitlySet && TextAlignment is not TextAlignment.DetectFromContent)
			|| !string.IsNullOrEmpty(Text))
		{
			return;
		}

		TextBoxView?.DisplayBlock.SetTextBoxContentRightToLeft(GetKeyboardRightToLeft() ?? false);
	}
}
