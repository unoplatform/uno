using System;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using System.Linq;
using Foundation;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using UIKit;
using Uno.UI;
using Uno.UI.Hosting;
using Uno.UI.Runtime.AppleUIKit.Hosting;
using Uno.UI.Xaml.Controls;
using Uno.UI.Xaml.Controls.Extensions;
using Uno.UI.Runtime.AppleUIKit.Controls;

namespace Uno.UI.Runtime.AppleUIKit;

internal class InvisibleTextBoxViewExtension : IOverlayTextBoxViewExtension, INativeTextLoupeExtension
{
	private readonly TextBoxView _owner;
	private readonly InvisibleTextBoxLoupe _loupe = new();
	private readonly List<NativeTextEdit> _nativeEdits = new();
	private UIView? _latestNativeView;
	private IInvisibleTextBoxView? _textBoxView;
	private XamlRoot? _textBoxViewRoot;
	private UIView? _keyboardDismissAccessory;

	public InvisibleTextBoxViewExtension(TextBoxView view)
	{
		_owner = view;
	}

	internal TextBoxView Owner => _owner;

	/// <summary>The invisible native text view (the first responder while the TextBox has focus), if created.</summary>
	internal UIView? NativeView => _textBoxView as UIView;

	private IImeSessionHost? ImeHost => _owner.Host as IImeSessionHost;

	/// <summary>
	/// Whether MaxLength lets the native view replace <paramref name="range"/> of its text. A change that fits goes in, and so
	/// does a deletion, as on WinUI, and a change that results in the TextBox's own text, as when a PasswordBox's native field puts
	/// its text back on focus.
	/// </summary>
	internal static bool IsAllowedByMaxLength(IImeSessionHost host, string? nativeText, NSRange range, string replacementString)
	{
		var text = nativeText ?? string.Empty;
		if (host.MaxLength <= 0
			|| replacementString.Length == 0
			|| text.Length + replacementString.Length - range.Length <= host.MaxLength)
		{
			return true;
		}

		if (range.Location < 0 || range.Length < 0 || range.Location + range.Length > text.Length)
		{
			return false;
		}

		var start = (int)range.Location;
		return text.Remove(start, (int)range.Length).Insert(start, replacementString) == host.Text;
	}

	internal AppleUIKitImeTextBoxExtension? GetImeExtension(IInvisibleTextBoxView source)
	{
		if (ReferenceEquals(_textBoxView, source)
			&& ImeHost is { XamlRoot: { } xamlRoot } host
			&& ReferenceEquals(host.TextBoxView, _owner)
			&& ReferenceEquals(_textBoxViewRoot, xamlRoot))
		{
			return ImeSessionCoordinator.GetExtension(host) as AppleUIKitImeTextBoxExtension;
		}

		return null;
	}

	public bool IsOverlayLayerInitialized(XamlRoot xamlRoot) => true;

	public void StartEntry(bool suppressSoftwareKeyboard = false)
	{
		// StartEntry can be called twice without any EndEntry.
		// This happens when the managed TextBox receives Focus
		// with two different `FocusState`s (e.g, Programmatic and Keyboard/Pointer)
		if (_textBoxView is not null)
		{
			_textBoxView.SetSoftwareKeyboardSuppressed(suppressSoftwareKeyboard);
			if (!_textBoxView.IsFirstResponder)
			{
				_textBoxView.BecomeFirstResponder();
			}
			return;
		}

		var host = ImeHost;
		if (host?.XamlRoot is null)
		{
			return;
		}

		EnsureTextBoxView(host);
		SetSoftKeyboardTheme();

		AddViewToTextInputLayer(host.XamlRoot);

		// A suppressed keyboard still needs the first responder: it is what hardware keyboards type into.
		_textBoxView.SetSoftwareKeyboardSuppressed(suppressSoftwareKeyboard);

		// change FirstResponder's View before removing the previous view to avoid flickering
		_textBoxView.BecomeFirstResponder();

		RemovePreviousViewFromTextInputLayer();

		var start = host.SelectionStart;
		var length = host.SelectionLength;
		_textBoxView.Select(start, length);
	}

	public void EndEntry()
	{
		_loupe.End();

		if (_textBoxView is not null)
		{
			RemoveViewFromTextInputLayer();
			_textBoxView = null;
			_textBoxViewRoot = null;
		}
	}

	public void UpdateSize() => InvalidateLayout();

	public void UpdatePosition() => InvalidateLayout();

	public void NotifyImePositionChanged() => _textBoxView?.NotifyImePositionChanged();

	public void InvalidateLayout()
	{
		if (_textBoxView is UIView nativeView)
		{
			UpdateNativeViewFrame(nativeView);
		}
	}

	public void SetText(string text)
	{
		if (_textBoxView is not null)
		{
			// In managed, we only use \r and convert all \n's to \r's to
			// match WinUI, so when copying from managed to native, we convert
			// \r to \n so that in the case of typing two newlines in a row,
			// we get \n\n from native and not \r\n (the first converted by
			// managed, the second was just typed
			// before conversion) which looks like a single newline.
			// cf. https://github.com/unoplatform/uno-private/issues/965
			text = text.Replace('\r', '\n');
			_nativeEdits.Clear();
			_textBoxView.SetTextNative(text);
		}
	}

	public void ReplaceText(int start, int length, string replacement)
	{
		if (GetNativeText() is not { } text)
		{
			return;
		}

		start = Math.Clamp(start, 0, text.Length);
		length = Math.Clamp(length, 0, text.Length - start);
		SetText(string.Concat(text.AsSpan(0, start), replacement, text.AsSpan(start + length)));
	}

	public int GetSelectionLength()
	{
		if (_textBoxView?.SelectedTextRange == null)
		{
			return 0;
		}

		return (int)_textBoxView.GetOffsetFromPosition(
			_textBoxView.SelectedTextRange.Start,
			_textBoxView.SelectedTextRange.End
		);
	}

	public int GetSelectionLengthBeforeKeyDown() => GetSelectionLength();

	public int GetSelectionStart()
	{
		if (_textBoxView?.SelectedTextRange == null || _textBoxView?.BeginningOfDocument == null)
		{
			return 0;
		}

		return (int)_textBoxView.GetOffsetFromPosition(
			_textBoxView.BeginningOfDocument,
			_textBoxView.SelectedTextRange.Start
		);
	}

	public int GetSelectionStartBeforeKeyDown() => GetSelectionStart();

	public void Select(int start, int length) => _textBoxView?.Select(start, length);

	public void SetPasswordRevealState(PasswordRevealState passwordRevealState) { }

	public void UpdateNativeView()
	{
		// Property changes before focus must not create an unattached native responder.
		if (_textBoxView is not null && ImeHost is { } host)
		{
			EnsureTextBoxView(host);
			UpdateProperties();
		}
	}

	public void UpdateProperties()
	{
		if (_textBoxView is null || ImeHost is not { } host)
		{
			return;
		}

		var previousCapitalization = _textBoxView.AutocapitalizationType;
		_textBoxView.AutocapitalizationType = InputScopeHelper.ConvertInputScopeToCapitalization(host.InputScope);
		_textBoxView.KeyboardType = InputScopeHelper.ConvertInputScopeToKeyboardType(host.InputScope);

		// Apply the iOS 26 number-pad-popover opt-out after KeyboardType is set so the iPad +
		// numeric-keyboard gate is evaluated against the final value. Single-line only; the
		// popover is a UITextField behavior and does not apply to UITextView (multiline).
		if (_textBoxView is SinglelineInvisibleTextBoxView singleline)
		{
			singleline.TryDisableNumberPadPopover();
		}

		_textBoxView.SpellCheckingType = host.IsSpellCheckEnabled ? UITextSpellCheckingType.Yes : UITextSpellCheckingType.No;
		_textBoxView.AutocorrectionType =
			host.IsSpellCheckEnabled && host.IsTextPredictionEnabled
				? UITextAutocorrectionType.Yes
				: UITextAutocorrectionType.No;

		var inputReturnType = host is TextBoxCore core
			? TextBoxExtensions.GetInputReturnType(core.Owner)
			: host.AcceptsReturn
				? InputReturnType.Enter
				: InputReturnType.Done;
		_textBoxView.ReturnKeyType = inputReturnType.ToUIReturnKeyType();

		UpdateKeyboardAccessoryView(host);

		if (host.IsSpellCheckEnabled)
		{
			_textBoxView.AutocapitalizationType = UITextAutocapitalizationType.Sentences;
		}

		// The TextBox cases what is entered anyway; the keyboard's shift state only shows what will be typed.
		if (host.CharacterCasing != CharacterCasing.Normal)
		{
			_textBoxView.AutocapitalizationType = host.CharacterCasing == CharacterCasing.Upper
				? UITextAutocapitalizationType.AllCharacters
				: UITextAutocapitalizationType.None;
		}

		if (_textBoxView.AutocapitalizationType != previousCapitalization
			&& _textBoxView.IsFirstResponder
			&& _textBoxView is UIResponder responder)
		{
			// An editing session reads the keyboard traits once; it needs a reload to show the new shift state.
			responder.ReloadInputViews();
		}

		_textBoxView.SecureTextEntry = host is TextBoxCore { IsPassword: true };

		// Lets iOS offer AutoFill (saved passwords, contact details) for the field. Only assigned when there is a
		// type: the proxy is created per entry, so its native default (none) stands otherwise.
		if (InputScopeHelper.ConvertInputScopeToTextContentType(host.InputScope, host is TextBoxCore { IsPassword: true }) is { } contentType)
		{
			_textBoxView.TextContentType = contentType;
		}

		SetSoftKeyboardTheme();

		// KeyboardType may have changed — re-evaluate the native view
		// position (anchored vs. off-screen).
		if (_textBoxView is UIView nativeView)
		{
			UpdateNativeViewFrame(nativeView);
		}
	}

	private void UpdateKeyboardAccessoryView(IImeSessionHost host)
	{
		if (_textBoxView is null)
		{
			return;
		}

		if (host is not TextBoxCore core
			|| !KeyboardDismissAccessory.IsSupported
			|| !TextBoxExtensions.GetShowKeyboardDismissButton(core.Owner))
		{
			_textBoxView.SetKeyboardAccessoryView(null);
			return;
		}

		// The toolbar is built on first opt-in and kept for the lifetime of the extension, so
		// re-focusing the same TextBox does not rebuild it.
		_keyboardDismissAccessory ??= KeyboardDismissAccessory.TryCreate(new WeakReference<InvisibleTextBoxViewExtension>(this));
		_textBoxView.SetKeyboardAccessoryView(_keyboardDismissAccessory);
	}

	/// <summary>
	/// Dismisses the soft keyboard, as the "Done" accessory button does. Resigning the native responder
	/// ends the native editing session, which unfocuses the managed control through the delegate's
	/// EditingEnded - the same path the Enter key takes on a single-line TextBox.
	/// </summary>
	internal void DismissKeyboard()
	{
		if (_textBoxView is { IsFirstResponder: true } view)
		{
			view.ResignFirstResponder();
		}
	}

	private void SetSoftKeyboardTheme()
	{
		if (_owner.Host?.Owner is not { } control || _textBoxView is null)
		{
			return;
		}

		if (control.ActualTheme == ElementTheme.Default)
		{
			_textBoxView.KeyboardAppearance = UIKeyboardAppearance.Default;
		}
		else if (control.ActualTheme == ElementTheme.Light)
		{
			_textBoxView.KeyboardAppearance = UIKeyboardAppearance.Light;
		}
		else if (control.ActualTheme == ElementTheme.Dark)
		{
			_textBoxView.KeyboardAppearance = UIKeyboardAppearance.Dark;
		}
	}

	[MemberNotNull(nameof(_textBoxView))]
	private void EnsureTextBoxView(IImeSessionHost host)
	{
		if (_textBoxView is null ||
			!_textBoxView.IsCompatible(host))
		{
			var previousView = _textBoxView;
			var wasFirstResponder = previousView?.IsFirstResponder == true;
			// RichEditBox can recreate the UIKit editor from a synchronous TextChanging handler,
			// before its native mirror has received the document mutation.
			var inputText = host is RichEditBox ? host.Text : GetNativeText() ?? host.Text;
			_textBoxView = CreateNativeView(host);
			_textBoxViewRoot = host.XamlRoot;
			if (_textBoxView is UIView nativeView)
			{
				nativeView.Alpha = 0.01f;
			}
			UpdateProperties();
			SetText(inputText ?? string.Empty);

			if (wasFirstResponder && host.XamlRoot is { } xamlRoot)
			{
				_latestNativeView = previousView as UIView;
				AddViewToTextInputLayer(xamlRoot);
				_textBoxView.BecomeFirstResponder();
				RemovePreviousViewFromTextInputLayer();
				_textBoxView.Select(host.SelectionStart, host.SelectionLength);
			}
		}
	}

	internal void SyncSelectionToTextBox(IInvisibleTextBoxView source)
	{
		if (ReferenceEquals(_textBoxView, source) && ImeHost is { } host)
		{
			var start = GetSelectionStart();
			var length = GetSelectionLength();
			host.SelectFromNative(start, length);
		}
	}

	// While a caret drag is running, UIKit's own selection updates are computed against the proxy's
	// system-font layout, which bears no relation to the Skia-rendered text. The managed side owns
	// the caret for the duration of the gesture.
	internal bool IsCaretDragActive => _owner?.Core?.IsCaretDragActive ?? false;

	internal bool ProcessCaretDragGesture(TextBoxCore.CaretDragPhase phase, Windows.Foundation.Point cumulativeOffset)
	{
		// Re-resolved on every callback: EndEntry() clears _textBoxView without resigning first
		// responder, so a discarded proxy can still receive the gesture.
		if (_textBoxView?.Owner?.Core is not { } core || _textBoxView.IsComposing)
		{
			// The caller stops forwarding once declined, so its End would never reach an already-started drag.
			_owner.Core?.CancelCaretDrag();
			return false;
		}

		return core.ProcessCaretDragGesture(phase, cumulativeOffset);
	}

	/// <summary>
	/// Keeps an edit the native view is about to make, until it reports the text the edit leads to.
	/// </summary>
	internal void OnNativeEdit(string? nativeText, NSRange range, string replacementString)
	{
		var text = nativeText ?? string.Empty;
		if (range.Location >= 0 && range.Length >= 0 && range.Location + range.Length <= text.Length)
		{
			_nativeEdits.Add(new NativeTextEdit((int)range.Location, text.Substring((int)range.Location, (int)range.Length), replacementString));
		}
	}

	internal void ProcessNativeTextInput(IInvisibleTextBoxView source, string? text, bool isTextEdit)
	{
		if (!ReferenceEquals(_textBoxView, source))
		{
			return;
		}

		// Without a known edit, the host compares the texts.
		IReadOnlyList<NativeTextEdit>? edits = !isTextEdit ? [] : _nativeEdits.Count > 0 ? _nativeEdits.ToArray() : null;
		_nativeEdits.Clear();

		// During IME composition, text updates are managed by the shared
		// TextBox.skia.cs composition handlers via IImeTextBoxExtension events.
		// Suppress the normal text processing path to prevent double processing.
		if (_textBoxView?.IsComposing == true)
		{
			return;
		}

		if (ImeHost is { } host)
		{
			var newSelectionStart = GetSelectionStart();
			host.UpdateTextFromNative(text ?? string.Empty, newSelectionStart, 0, edits);
			if (text != host.Text)
			{
				SetText(host.Text);
			}
		}
	}

	private string? GetNativeText() => _textBoxView?.Text;

	private IInvisibleTextBoxView CreateNativeView(IImeSessionHost host) => !host.AcceptsReturn ?
		new SinglelineInvisibleTextBoxView(this) : new MultilineInvisibleTextBoxView(this);

	public void AddViewToTextInputLayer(XamlRoot xamlRoot)
	{
		if (_textBoxView is not UIView nativeView)
		{
			return;
		}

		if (GetOverlayLayer(xamlRoot) is { } layer && nativeView.Superview != layer)
		{
			var view = layer.Subviews.LastOrDefault();

			// prevents adding the same native view multiple times. This should not happen very often.
			if (!ReferenceEquals(view, nativeView))
			{
				_latestNativeView = view;
				layer.AddSubview(nativeView);

				UpdateNativeViewFrame(nativeView);
			}
		}
	}

	public void RemoveViewFromTextInputLayer()
	{
		var xamlRoot = ImeHost?.XamlRoot;
		if (xamlRoot is null)
		{
			return;
		}

		var focusingView = FocusManager.GetFocusingElement(xamlRoot) as FrameworkElement;
		if (CouldBecomeFirstResponder(focusingView))
		{
			return;
		}

		if (_textBoxView is not UIView nativeView)
		{
			return;
		}

		if (nativeView.Superview is not null)
		{
			nativeView.RemoveFromSuperview();
		}
	}

	private void RemovePreviousViewFromTextInputLayer()
	{
		if (_latestNativeView is not UIView nativeView)
		{
			return;
		}

		if (nativeView.Superview is not null)
		{
			nativeView.RemoveFromSuperview();
			_latestNativeView = null;
		}
	}

	private void UpdateNativeViewFrame(UIView nativeView)
	{
		var host = _textBoxView?.Owner?.Host?.Owner;
		var rect = host?.GetAbsoluteBoundsRect();
		// GetAbsoluteBoundsRect returns WinUI DIPs which map 1:1 to iOS
		// points.  Do NOT convert to physical pixels — UIView.Frame is in
		// points, not physical pixels.
		var x = rect?.X ?? 0;
		var y = rect?.Y ?? 0;
		var width = rect?.Width ?? 10;
		var height = rect?.Height ?? 10;

		// Only iPad shows a floating numeric keypad that needs an anchor
		// view. For all other cases we push the native view off-screen so
		// that the iOS autocorrect/suggestion bubble does not leak over
		// the Skia-rendered text.
		if (ShouldAnchorToTextBox())
		{
			nativeView.Frame = new CoreGraphics.CGRect(x, y, width, height);
		}
		else
		{
			nativeView.Frame = new CoreGraphics.CGRect(-1000 - width, -1000 - height, width, height);
		}
	}

	private bool ShouldAnchorToTextBox()
		=> _textBoxView is { } view && IsFloatingNumericKeypad(view.KeyboardType);

	// Returns true when the textfield is on iPad with a numeric keyboard type —
	// the configuration where iOS displays (or would display) the floating
	// number-pad popover. Used by TryDisableNumberPadPopover to decide whether
	// the setAllowsNumberPadPopover: opt-out is relevant for this field.
	internal static bool IsIPadNumericKeyboard(UIKeyboardType keyboardType)
	{
		if (UIDevice.CurrentDevice.UserInterfaceIdiom != UIUserInterfaceIdiom.Pad)
		{
			return false;
		}

		return keyboardType is
			UIKeyboardType.NumberPad or
			UIKeyboardType.DecimalPad or
			UIKeyboardType.NumbersAndPunctuation or
			UIKeyboardType.PhonePad;
	}

	// Single source of truth for "should we anchor/expand the caret rect so
	// iPad's floating numeric keypad positions adjacent to the full control?"
	// Also consumed by SinglelineInvisibleTextBoxView.GetFirstRectForRange /
	// GetCaretRectForPosition. Keep the two call sites in sync by routing
	// through this helper.
	// When FeatureConfiguration.TextBox.DisableNumberPadPopover is true the
	// popover is opted out via setAllowsNumberPadPopover:, so no anchoring or
	// frame adjustments are needed and we return false.
	internal static bool IsFloatingNumericKeypad(UIKeyboardType keyboardType)
	{
		if (global::Uno.UI.FeatureConfiguration.TextBox.DisableNumberPadPopover)
		{
			return false;
		}

		return IsIPadNumericKeyboard(keyboardType);
	}

	private static bool CouldBecomeFirstResponder(FrameworkElement? element)
	{
		return element is ITextBoxHost ||
			element is RichEditBox ||
			element is AutoSuggestBox ||
			element is NumberBox;
	}

	public bool BeginLoupe(XamlRoot xamlRoot, Windows.Foundation.Point point, Windows.Foundation.Rect caretRect)
		=> GetOverlayLayer(xamlRoot) is { } layer && _loupe.Begin(layer, point, caretRect);

	public void MoveLoupe(Windows.Foundation.Point point, Windows.Foundation.Rect caretRect) => _loupe.Move(point, caretRect);

	public void EndLoupe() => _loupe.End();

	internal static UIView? GetOverlayLayer(XamlRoot xamlRoot) =>
		(XamlRootMap.GetHostForRoot(xamlRoot) as IAppleUIKitXamlRootHost)?.TextInputLayer;
}
