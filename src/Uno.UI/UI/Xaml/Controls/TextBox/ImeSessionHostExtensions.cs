#nullable enable

using System;
using Windows.Foundation;

namespace Microsoft.UI.Xaml.Controls;

internal static class ImeSessionHostExtensions
{
	internal static bool TryGetCandidateWindowRect(this IImeSessionHost host, out Rect rect)
	{
		if (host.TextBoxView?.DisplayBlock is not { ParsedText: not null } displayBlock
			|| host.XamlRoot is null)
		{
			rect = Rect.Empty;
			return false;
		}

		var caret = host.IsBackwardSelection
			? host.SelectionStart
			: host.SelectionStart + host.SelectionLength;
		var caretRect = displayBlock.LayoutView.GetCaretRect(caret, TextBlock.CaretThickness);
		var candidateTop = host.DesiredCandidateWindowAlignment == CandidateWindowAlignment.BottomEdge
			? displayBlock.ActualHeight
			: caretRect.Top;
		var candidateHeight = host.DesiredCandidateWindowAlignment == CandidateWindowAlignment.BottomEdge
			? 1
			: caretRect.Height;
		// The caret's rect, not its left point: under a mirror its left point is its physical right edge.
		var bounds = displayBlock.TransformToVisual(null).TransformBounds(new Rect(caretRect.Left, candidateTop, caretRect.Width, candidateHeight));
		rect = new Rect(bounds.X, bounds.Y, 1, Math.Max(1, bounds.Height));
		return true;
	}
}
