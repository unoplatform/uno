#nullable enable

using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Controls.Text.Core;
using Microsoft.UI.Xaml.Documents;

namespace Microsoft.UI.Xaml.Controls;

partial class TextBlock
{
	// What only a TextBlock someone interacts with needs: the selection manager, the selection flyout and gripper state.
	// It's created on first use, as WinUI's CTextBlock::EnsureTextSelectionManager creates the selection manager, so a label
	// that is only laid out and drawn doesn't carry it.
	private TextSelectionState? _selectionState;

	private TextSelectionState EnsureSelectionState() => _selectionState ??= new();

	internal bool HasSelectionStateForTesting => _selectionState is not null;

	TextLinkPointerState? ITextLinkInputOwner.LinkPointerState => _selectionState?.Links;

	TextLinkPointerState ITextLinkInputOwner.EnsureLinkPointerState() => EnsureSelectionState().Links ??= new();

	void ITextLinkInputOwner.OnLinkUnderPointerChanged() => UpdateProtectedCursor();

	// Most text has no link: skip resolving the character under the pointer.
	Hyperlink? ITextLinkInputOwner.HitTestLink(global::Windows.Foundation.Point point)
		=> HasHyperlink ? LayoutView.GetHyperlinkAt(point) : null;

	// The underline is only drawn: the bands holding the link record their decorations again, nothing is laid out.
	void ILinkDecorationsHost.InvalidateLinkDecorations(Hyperlink link)
	{
		if (TextBandHost.Find(Visual) is { } bands)
		{
			if (ParsedText is UnicodeText text && text.GetHyperlinkRange(link) is var (start, end) && start < end)
			{
				bands.InvalidateRange(start, end, TextDrawLayers.Decorations);
			}
			else
			{
				bands.InvalidateLayers(TextDrawLayers.Decorations);
			}
		}
		else
		{
			Visual.Compositor.InvalidateRender(Visual);
		}
	}

	private sealed class TextSelectionState
	{
		public TextLinkPointerState? Links;
		public bool ForceFocusedForContextFlyout;
		public TextSelectionGripperPresenter? GripperPresenter;
		public bool GrippersShown;
		public TextBlockView? View;
		public TextSelectionManager? Manager;
		public TextSelectionFlyoutController? FlyoutController;
	}
}
