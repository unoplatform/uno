using System;
using CoreGraphics;
using Foundation;
using ObjCRuntime;
using UIKit;
using Uno.Extensions;
using Uno.UI.Extensions;
using Uno.UI.Xaml.Controls.Extensions;
using Microsoft.UI.Xaml.Controls;


namespace Uno.UI.Runtime.AppleUIKit.Controls;

internal partial class MultilineInvisibleTextBoxView : UITextView, IInvisibleTextBoxView
{
	private readonly WeakReference<InvisibleTextBoxViewExtension> _textBoxViewExtension;
	private bool _settingTextFromManaged;
	private bool _settingSelectionFromManaged;

	public TextBoxView? Owner => TextBoxViewExtension?.Owner;

	public MultilineInvisibleTextBoxView(InvisibleTextBoxViewExtension textBoxView)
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
		Delegate = new MultilineInvisibleTextBoxDelegate(_textBoxViewExtension);
		BackgroundColor = UIColor.Clear;
		TextContainer.LineFragmentPadding = 0;

		// Reset the default margin of 8px at the top
		TextContainerInset = new UIEdgeInsets();
	}

	public bool IsCompatible(IImeSessionHost host) => host.AcceptsReturn;

	public void NotifyImePositionChanged()
	{
		InputDelegate?.SelectionWillChange(this);
		InputDelegate?.SelectionDidChange(this);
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
		get
		{
			return base.Text;
		}
		set
		{
			// The native control will ignore a value of null and retain an empty string. We coalesce the null to prevent a spurious empty string getting bounced back via two-way binding.
			value = value ?? string.Empty;
			if (base.Text != value)
			{
				base.Text = value;
				OnTextChanged();
			}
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

	internal void OnTextChanged(bool isTextEdit = true)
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

	/// <summary>
	/// Workaround for https://github.com/unoplatform/uno/issues/9430
	/// </summary>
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
	// gesture short of the text — dragging up through the earlier lines is the first casualty.
	// Reverted as soon as the drag ends. Note this also reads back as a negative ContentOffset for
	// the duration of the drag, which the off-screen proxy has no use for either way.
	public override CGRect Bounds
	{
		get => _floatingCursor.IsActive ? InvisibleTextBoxFloatingCursor.DragBounds : base.Bounds;
		set => base.Bounds = value;
	}

	// Pinned to the centre of the drag bounds so the reachable range stays symmetric no matter how
	// this view happens to lay its own copy of the text out.
	public override CGRect GetCaretRectForPosition(UITextPosition? position)
		=> _floatingCursor.IsActive
			? InvisibleTextBoxFloatingCursor.DragCaretRect
			: base.GetCaretRectForPosition(position);

	// No base call on purpose: UIKit would map the point against this view's system-font layout,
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

	public override CoreGraphics.CGRect GetFirstRectForRange(UITextRange range)
	{
		var caretRect = ImeExtension?.GetCaretRect() ?? Windows.Foundation.Rect.Empty;
		if (caretRect != Windows.Foundation.Rect.Empty && Superview is not null)
		{
			var windowRect = new CoreGraphics.CGRect(caretRect.X, caretRect.Y, caretRect.Width, caretRect.Height);
			return ConvertRectFromView(windowRect, Superview);
		}
		return base.GetFirstRectForRange(range);
	}

	#endregion
}
