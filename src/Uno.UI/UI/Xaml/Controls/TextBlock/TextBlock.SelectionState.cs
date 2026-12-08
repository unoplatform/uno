#nullable enable

using Microsoft.UI.Input;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Controls.Text.Core;
using Microsoft.UI.Xaml.Documents;
using Windows.Foundation;

namespace Microsoft.UI.Xaml.Controls;

partial class TextBlock
{
	// What only a TextBlock someone interacts with needs: pointer, selection flyout and gripper state. It's created on first
	// use, as WinUI's CTextBlock::EnsureTextSelectionManager creates the selection manager, so a label that is only laid out
	// and drawn doesn't carry it.
	private TextSelectionState? _selectionState;

	private TextSelectionState EnsureSelectionState() => _selectionState ??= new();

	internal bool HasSelectionStateForTesting => _selectionState is not null;

	private sealed class TextSelectionState
	{
		public bool IsPressed;
		public Range SelectionOnPointerPressed;
		public Hyperlink? HyperlinkOver;
		public bool ForceFocusedForContextFlyout;
		public TextSelectionGripperPresenter? GripperPresenter;
		public bool GrippersShown;
		public PointerPoint? LastPointerDownPoint;
		public PointerDeviceType LastInputDeviceType;
		public Point LastPointerPosition;
		public bool IsSelectionFlyoutUpdateQueued;
		public TextBlockView? View;
		public (uint Start, uint End, Range Selection)? SelectedPositions;
	}
}
