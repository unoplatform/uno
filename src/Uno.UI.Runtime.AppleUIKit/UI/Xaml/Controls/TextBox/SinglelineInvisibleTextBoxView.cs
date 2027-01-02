using System;
using System.Runtime.InteropServices;
using CoreGraphics;
using Foundation;
using Microsoft.UI.Xaml.Controls;
using ObjCRuntime;
using UIKit;
using Uno.Extensions;
using Uno.UI.Extensions;
using Uno.UI.Xaml.Controls.Extensions;

namespace Uno.UI.Runtime.AppleUIKit.Controls;

internal partial class SinglelineInvisibleTextBoxView : UITextField, IInvisibleTextBoxView
{
	private readonly WeakReference<InvisibleTextBoxViewExtension> _textBoxViewExtension;
	private bool _settingTextFromManaged;
	private bool _settingSelectionFromManaged;

	public TextBoxView? Owner => TextBoxViewExtension?.Owner;

	public SinglelineInvisibleTextBoxView(InvisibleTextBoxViewExtension textBoxView)
	{
		if (textBoxView is null)
		{
			throw new ArgumentNullException(nameof(textBoxView));
		}

		_textBoxViewExtension = new WeakReference<InvisibleTextBoxViewExtension>(textBoxView);
		Alpha = 0;

		Initialize();
	}

	private void Initialize()
	{
		//Set native VerticalAlignment to top-aligned (default is center) to match Windows text placement
		base.VerticalAlignment = UIControlContentVerticalAlignment.Top;

		Delegate = new SinglelineInvisibleTextBoxDelegate(_textBoxViewExtension)
		{
			IsKeyboardHiddenOnEnter = true
		};
	}

	[DllImport(Constants.ObjectiveCLibrary, EntryPoint = "objc_msgSend")]
	private static extern void void_objc_msgSend_bool(IntPtr receiver, IntPtr selector, [MarshalAs(UnmanagedType.I1)] bool arg);

	private static readonly Selector s_setAllowsNumberPadPopoverSelector = new("setAllowsNumberPadPopover:");

	// iOS 26 introduced a floating number pad popover for UITextField on iPad when a numeric
	// keyboard is active. The opt-out (-[UITextField setAllowsNumberPadPopover:]) is not yet in
	// the dotnet/macios bindings (no PR/issue tracking it as of Xcode 26.2 Bindings Status), so
	// we invoke the selector directly via objc_msgSend. Setting via KVC (setValue:forKey:) is
	// unreliable for Swift-bridged BOOL properties and was observed to leave the field in a state
	// where no keyboard would appear at all on iOS 26.
	// Called from InvisibleTextBoxViewExtension.UpdateProperties after KeyboardType is set so the
	// IsFloatingNumericKeypad gate (iPad idiom + numeric keyboard) is evaluated against the final
	// value rather than the constructor default.
	internal void TryDisableNumberPadPopover()
	{
		if (!global::Uno.UI.FeatureConfiguration.TextBox.DisableNumberPadPopover)
		{
			return;
		}

		if (!OperatingSystem.IsIOSVersionAtLeast(26))
		{
			return;
		}

		if (!InvisibleTextBoxViewExtension.IsIPadNumericKeyboard(KeyboardType))
		{
			return;
		}

		if (!RespondsToSelector(s_setAllowsNumberPadPopoverSelector))
		{
			return;
		}

		void_objc_msgSend_bool(Handle, s_setAllowsNumberPadPopoverSelector.Handle, false);
	}

	public bool IsCompatible(IImeSessionHost host) => !host.AcceptsReturn;

	public void NotifyImePositionChanged()
	{
		InputDelegate?.SelectionWillChange(this);
		InputDelegate?.SelectionDidChange(this);
	}

	public override CGRect GetCaretRectForPosition(UITextPosition? position)
	{
		if (_floatingCursor.IsActive)
		{
			return InvisibleTextBoxFloatingCursor.DragCaretRect;
		}

		return InvisibleTextBoxViewExtension.IsFloatingNumericKeypad(KeyboardType) ? base.Bounds : base.GetCaretRectForPosition(position);
	}

	public override void Paste(NSObject? sender) => HandlePaste(() => base.Paste(sender));

	public override void PasteAndGo(NSObject? sender) => HandlePaste(() => base.PasteAndGo(sender));

	public override void PasteAndMatchStyle(NSObject? sender) => HandlePaste(() => base.PasteAndMatchStyle(sender));

	public override void PasteAndSearch(NSObject? sender) => HandlePaste(() => base.PasteAndSearch(sender));

#if !__TVOS__
	public override void Paste(NSItemProvider[] itemProviders) => HandlePaste(() => base.Paste(itemProviders));
#endif

	private void HandlePaste(Action baseAction)
	{
		if (TextBoxViewExtension?.Owner.Host is not IImeSessionHost host || !host.RaisePaste())
		{
			baseAction.Invoke();
		}
	}

	// UIKit replaces a word like this for a spelling suggestion, without asking the delegate.
	public override void ReplaceText(UITextRange range, string text)
	{
		var start = (int)GetOffsetFromPosition(BeginningOfDocument, range.Start);
		var length = (int)GetOffsetFromPosition(range.Start, range.End);
		TextBoxViewExtension?.OnNativeEdit(Text, new NSRange(start, length), text);
		base.ReplaceText(range, text);
	}

	public bool IsComposing => ImeExtension?.IsComposing == true;

	private AppleUIKitImeTextBoxExtension? ImeExtension => TextBoxViewExtension?.GetImeExtension(this);

	internal InvisibleTextBoxViewExtension TextBoxViewExtension => _textBoxViewExtension.GetTarget();

	public override string? Text
	{
		get => base.Text;
		set
		{
			// The native control will ignore a value of null and retain an empty string. We coalesce the null to prevent a spurious empty string getting bounced back via two-way binding.
			value ??= string.Empty;
			if (base.Text != value)
			{
				base.Text = value;
				OnTextChanged();
			}
		}
	}

	private void OnEditingChanged(object? sender, EventArgs e)
	{
		OnTextChanged();
	}

	private void OnEditingDidEnd(object? sender, EventArgs e)
	{
		OnTextChanged(isTextEdit: false);
	}

	private void OnTextChanged(bool isTextEdit = true)
	{
		if (_settingTextFromManaged)
		{
			return;
		}

		if (_textBoxViewExtension?.GetTarget() is { } textBoxView)
		{
			textBoxView.ProcessNativeTextInput(this, Text, isTextEdit);
		}
	}

	public void SetTextNative(string text)
	{
		try
		{
			_settingTextFromManaged = true;
			Text = text;
		}
		finally
		{
			_settingTextFromManaged = false;
		}
	}

	private void StartEditing()
	{
		this.EditingChanged += OnEditingChanged;
		this.EditingDidEnd += OnEditingDidEnd;
	}

	private void EndEditing()
	{
		this.EditingChanged -= OnEditingChanged;
		this.EditingDidEnd -= OnEditingDidEnd;
	}

	//Forces the secure UITextField to maintain its current value upon regaining focus
	public override bool BecomeFirstResponder()
	{
		var result = base.BecomeFirstResponder();

		if (SecureTextEntry)
		{
			var text = Text;
			SetTextNative(string.Empty); // Does not trigger TextChanged
			InsertText(text ?? ""); // Does not trigger Text setter
			OnTextChanged();
		}

		StartEditing();

		return result;
	}

	public override bool ResignFirstResponder()
	{
		var result = base.ResignFirstResponder();

		EndEditing();

		return result;
	}

	public void SetKeyboardAccessoryView(UIView? accessoryView)
	{
		_keyboardAccessoryView = accessoryView;
		ApplyInputViews();
	}

	public void SetSoftwareKeyboardSuppressed(bool suppressed)
	{
		_isSoftwareKeyboardSuppressed = suppressed;
		ApplyInputViews();
	}

	private UIView? _keyboardAccessoryView;
	private bool _isSoftwareKeyboardSuppressed;
	private UIView? _emptyInputView;

	// Suppressed, an empty view stands in for the keyboard (without the accessory bar): the view can still be the first
	// responder, which is what hardware keyboards type into.
	private void ApplyInputViews()
	{
		var inputView = _isSoftwareKeyboardSuppressed ? _emptyInputView ??= new UIView(CGRect.Empty) : null;
		var accessoryView = _isSoftwareKeyboardSuppressed ? null : _keyboardAccessoryView;
		if (InputView == inputView && InputAccessoryView == accessoryView)
		{
			return;
		}

		InputView = inputView;
		InputAccessoryView = accessoryView;

		// Setting them before the view becomes first responder is enough for the keyboard to come up
		// with them; changing them during an editing session needs the input views reloaded.
		if (IsFirstResponder)
		{
			ReloadInputViews();
		}
	}

	public void Select(int start, int length)
	{
		try
		{
			_settingSelectionFromManaged = true;
			SelectedTextRange = this.GetTextRange(start: start, end: start + length).GetHandle();
		}
		finally
		{
			_settingSelectionFromManaged = false;
		}
	}

	[Export("selectedTextRange")]
	public new IntPtr SelectedTextRange
	{
		get => NativeTextSelection.GetSelectedTextRange(this);
		set
		{
			var textBoxView = TextBoxViewExtension;

			if (textBoxView != null && SelectedTextRange != value)
			{
				NativeTextSelection.SetSelectedTextRange(this, value);
				if (!_settingSelectionFromManaged && !textBoxView.IsCaretDragActive)
				{
					textBoxView.SyncSelectionToTextBox(this);
				}
			}
		}
	}

	#region Floating cursor (space-bar trackpad gesture)

	private readonly InvisibleTextBoxFloatingCursor _floatingCursor = new();

	// UIKit clamps the floating cursor point to these, so the control-sized bounds would stop the
	// gesture short of the text. Reverted as soon as the drag ends.
	public override CGRect Bounds
	{
		get => _floatingCursor.IsActive ? InvisibleTextBoxFloatingCursor.DragBounds : base.Bounds;
		set => base.Bounds = value;
	}

	// No base call on purpose: UIKit would map the point against this field's system-font layout,
	// which has no relation to the Skia-rendered text.
	public override void BeginFloatingCursor(CGPoint point)
		=> _floatingCursor.Begin(TextBoxViewExtension);

	public override void UpdateFloatingCursor(CGPoint point)
		=> _floatingCursor.Update(TextBoxViewExtension, point);

	public override void EndFloatingCursor()
		=> _floatingCursor.End(TextBoxViewExtension);

	#endregion

	#region IME Composition (UITextInput overrides)

	public override void SetMarkedText(string markedText, NSRange selectedRange)
	{
		markedText ??= string.Empty;
		var imeExtension = ImeExtension;
		imeExtension?.OnSettingMarkedText(markedText);
		base.SetMarkedText(markedText, selectedRange);
		if (ReferenceEquals(imeExtension, ImeExtension))
		{
			imeExtension?.OnSetMarkedText(
				markedText,
				Math.Clamp((int)selectedRange.Location, 0, markedText.Length));
		}
	}

	public new void InsertText(string text)
	{
		var imeExtension = ImeExtension;
		var wasComposing = imeExtension?.IsComposing == true;
		base.InsertText(text);

		// Only fire composition events when completing an active IME composition
		// (SetMarkedText was called first). Regular native keystrokes and
		// BecomeFirstResponder's silent text restore should not trigger composition.
		if (wasComposing && ReferenceEquals(imeExtension, ImeExtension))
		{
			imeExtension!.OnInsertText(text);
		}
	}

	public override void UnmarkText()
	{
		ImeExtension?.OnUnmarkText();
		base.UnmarkText();
	}

	// UIKit uses the first-responder's firstRect/caretRect (UITextInput) to
	// position the iPad floating numeric keypad. Returning the view's full
	// Bounds makes the keypad anchor adjacent to the whole NumberBox rather
	// than overlapping it when the field has non-default Padding or sits
	// near a screen edge. Gated by the same condition the extension uses
	// to anchor the native view (see InvisibleTextBoxViewExtension.
	// IsFloatingNumericKeypad) so other scenarios keep native behavior.
	public override CoreGraphics.CGRect GetFirstRectForRange(UITextRange range)
	{
		if (InvisibleTextBoxViewExtension.IsFloatingNumericKeypad(KeyboardType))
		{
			return base.Bounds;
		}

		var caretRect = ImeExtension?.GetCaretRect() ?? Windows.Foundation.Rect.Empty;
		if (caretRect != Windows.Foundation.Rect.Empty && Superview is not null)
		{
			// GetCaretRect returns Uno logical coordinates (relative to the XamlRoot).
			// iOS expects the result in the view's own coordinate system, then uses the
			// view hierarchy to convert to screen coordinates for the candidate window.
			// Since our view is off-screen, convert from the superview's (window) coordinate
			// space into our local coordinate space.
			var windowRect = new CoreGraphics.CGRect(caretRect.X, caretRect.Y, caretRect.Width, caretRect.Height);
			return ConvertRectFromView(windowRect, Superview);
		}

		return base.GetFirstRectForRange(range);
	}

	#endregion
}
