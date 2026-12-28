#nullable enable

using System;
using Windows.Foundation;

namespace Microsoft.UI.Xaml.Controls;

internal static class ImeSessionHostExtensions
{
	/// <summary>
	/// Whether the text still waits for its layout. The session is updated again after it, so a position pushed to the platform
	/// before that is not final, and reading it would parse the whole text once more.
	/// </summary>
	internal static bool IsTextLayoutPending(this IImeSessionHost host)
		=> host.TextBoxView?.DisplayBlock.IsTextLayoutPending == true;

	internal static bool TryGetCandidateWindowRect(this IImeSessionHost host, out Rect rect)
	{
		if (host.TextBoxView?.DisplayBlock is not { ParsedText: { } parsedText } displayBlock
			|| host.XamlRoot is null)
		{
			rect = Rect.Empty;
			return false;
		}

		var caret = host.IsBackwardSelection
			? host.SelectionStart
			: host.SelectionStart + host.SelectionLength;
		var caretRect = parsedText.GetRectForIndex(caret);
		var candidateTop = host.DesiredCandidateWindowAlignment == CandidateWindowAlignment.BottomEdge
			? displayBlock.ActualHeight
			: caretRect.Top;
		var candidateHeight = host.DesiredCandidateWindowAlignment == CandidateWindowAlignment.BottomEdge
			? 1
			: caretRect.Height;
		var transform = displayBlock.TransformToVisual(null);
		var top = transform.TransformPoint(new Point(caretRect.Left, candidateTop));
		var bottom = transform.TransformPoint(new Point(caretRect.Left, candidateTop + candidateHeight));
		rect = new Rect(top.X, top.Y, 1, Math.Max(1, bottom.Y - top.Y));
		return true;
	}
}
