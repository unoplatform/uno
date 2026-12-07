#nullable enable

using Uno.UI;
using Uno.UI.Xaml.Controls.Extensions;
using Windows.Foundation;

namespace Microsoft.UI.Xaml.Controls;

// Native iOS shows a magnifier over the text while the caret (press-and-hold drag) or a selection handle is
// dragged. The platform draws it (see INativeTextLoupeExtension); this only feeds it the caret position. Where the
// platform has none (the browser, iOS before 17) Uno draws its own (see TextBoxTouchLoupe).
internal sealed partial class TextBoxCore
{
	private bool _isLoupeActive;
	// The platform loupe refused this drag: retried on a later move, it could start over the Uno-drawn one.
	private bool _isNativeLoupeUnavailable;
	private TextBoxTouchLoupe? _managedLoupe;
	private bool _isManagedLoupeActive;

	// Lets runtime tests observe the loupe on hosts that have none (Skia Desktop).
	internal static INativeTextLoupeExtension? LoupeOverrideForTesting { get; set; }

	private INativeTextLoupeExtension? NativeLoupe => LoupeOverrideForTesting ?? TextBoxView?.Extension as INativeTextLoupeExtension;

	// Test hook: whether the Uno-drawn loupe is painted.
	internal bool IsManagedLoupeShowing => _managedLoupe?.IsShowing is true;

	// Test hook: the Uno-drawn loupe's copy of the display block.
	internal TextBlock? ManagedLoupeTextForTesting => _managedLoupe?.TextForTesting;

	/// <summary>
	/// Shows the loupe at the caret for <paramref name="caretIndex"/>, or moves it there if already showing.
	/// </summary>
	private void UpdateCaretLoupe(int caretIndex)
	{
		if (TouchSelectionConvention != TouchTextSelectionConvention.iOS
			|| Owner.XamlRoot is not { } xamlRoot
			|| TextBoxView?.DisplayBlock is not { } displayBlock)
		{
			return;
		}

		var localCaret = displayBlock.LayoutView.GetCaretRect(caretIndex, TextBlock.CaretThickness);
		var toRoot = displayBlock.TransformToVisual(null);

		if (FeatureConfiguration.TextBox.UseNativeTextLoupe && !_isNativeLoupeUnavailable && NativeLoupe is { } loupe)
		{
			var caretRect = toRoot.TransformBounds(localCaret);
			var point = new Point(caretRect.X, caretRect.Y + (caretRect.Height / 2));

			if (_isLoupeActive)
			{
				loupe.MoveLoupe(point, caretRect);
			}
			else
			{
				_isLoupeActive = loupe.BeginLoupe(xamlRoot, point, caretRect);
				_isNativeLoupeUnavailable = !_isLoupeActive;
			}

			if (_isLoupeActive)
			{
				return;
			}
		}

		// No platform loupe, or it can't show one: draw our own.
		if (!FeatureConfiguration.TextBox.UseManagedTextLoupe)
		{
			return;
		}

		_managedLoupe ??= new TextBoxTouchLoupe();
		if (_isManagedLoupeActive)
		{
			_managedLoupe.Move(xamlRoot, localCaret, toRoot, displayBlock.ParsedText.GetCaretRect(caretIndex, TextBlock.CaretThickness).Left);
		}
		else
		{
			_managedLoupe.Show(xamlRoot, displayBlock, localCaret, toRoot, displayBlock.ParsedText.GetCaretRect(caretIndex, TextBlock.CaretThickness).Left);
			_isManagedLoupeActive = true;
		}
	}

	private void EndCaretLoupe()
	{
		_isNativeLoupeUnavailable = false;

		if (_isLoupeActive)
		{
			_isLoupeActive = false;
			NativeLoupe?.EndLoupe();

			// SelectPartial held the native selection back during the drag; bring the native input up to date now.
			TextBoxView?.Select(SelectionStart, SelectionLength);
		}

		if (_isManagedLoupeActive)
		{
			_isManagedLoupeActive = false;
			_managedLoupe?.Hide();
		}
	}
}
