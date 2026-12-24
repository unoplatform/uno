using System;
using Microsoft.UI.Xaml.Controls.Primitives;
using Uno.UI.Helpers.Boxes;
using Uno.UI.Xaml;

namespace Microsoft.UI.Xaml.Controls;

public partial class PasswordBox
{
	partial void OnPasswordCharChangedPartial(DependencyPropertyChangedEventArgs e)
	{
		if (string.IsNullOrEmpty(PasswordChar) || PasswordChar.Length != 1)
		{
			throw new ArgumentException("PasswordChar must be a single character string.");
		}

		// Force display update to refresh the password character
		_core.TextBoxView?.UpdateDisplayBlockText(Password);
	}

	partial void SetPasswordRevealState(PasswordRevealState state) => _core.TextBoxView?.SetPasswordRevealState(state);

	/// <summary>
	/// Gets or sets a value that indicates how the reading order of the password is determined: from its content (the
	/// default), or from the <see cref="FrameworkElement.FlowDirection"/>.
	/// </summary>
	// CPasswordBox is a CTextBoxBase, which starts it at DetectFromContent; a change calls OnBidiOptionsChanged.
	[GeneratedDependencyProperty(DefaultValue = TextReadingOrder.DetectFromContent, LocalCache = false)]
	public partial TextReadingOrder TextReadingOrder { get; set; }

	private void OnTextReadingOrderChanged() => _core.OnTextReadingOrderChanged();

	#region SelectionFlyout DependencyProperty

	public FlyoutBase SelectionFlyout
	{
		get => (FlyoutBase)GetValue(SelectionFlyoutProperty);
		set => SetValue(SelectionFlyoutProperty, value);
	}

	public static DependencyProperty SelectionFlyoutProperty { get; } =
		DependencyProperty.Register(
			nameof(SelectionFlyout),
			typeof(FlyoutBase),
			typeof(PasswordBox),
			new FrameworkPropertyMetadata(defaultValue: null));

	#endregion

	#region PreventKeyboardDisplayOnProgrammaticFocus DependencyProperty

	public bool PreventKeyboardDisplayOnProgrammaticFocus
	{
		get => (bool)GetValue(PreventKeyboardDisplayOnProgrammaticFocusProperty);
		set => SetValue(PreventKeyboardDisplayOnProgrammaticFocusProperty, value);
	}

	public static DependencyProperty PreventKeyboardDisplayOnProgrammaticFocusProperty { get; } =
		DependencyProperty.Register(
			nameof(PreventKeyboardDisplayOnProgrammaticFocus),
			typeof(bool),
			typeof(PasswordBox),
			new FrameworkPropertyMetadata(defaultValue: BoolBoxes.False));

	#endregion

	#region CanPasteClipboardContent DependencyProperty

	public bool CanPasteClipboardContent => (bool)GetValue(CanPasteClipboardContentProperty);

	public static DependencyProperty CanPasteClipboardContentProperty { get; } =
		DependencyProperty.Register(
			nameof(CanPasteClipboardContent),
			typeof(bool),
			typeof(PasswordBox),
			new FrameworkPropertyMetadata(defaultValue: BoolBoxes.False));

	bool ITextBoxHost.CanPasteClipboardContent
	{
		get => CanPasteClipboardContent;
		set => SetValue(CanPasteClipboardContentProperty, value);
	}

	#endregion

	public event ContextMenuOpeningEventHandler ContextMenuOpening;

	internal TextBoxCore.TouchTextSelectionConvention TouchSelectionConvention
	{
		get => _core.TouchSelectionConvention;
		set => _core.TouchSelectionConvention = value;
	}
}
