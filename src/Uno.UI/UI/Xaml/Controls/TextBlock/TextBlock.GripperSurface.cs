#nullable enable

using System;
using Microsoft.UI.Xaml.Controls.Primitives;
using Windows.Foundation;

namespace Microsoft.UI.Xaml.Controls;

// The text a TextBlock draws, as the touch selection grippers see it: one element, indices are character indices. The
// editors' display blocks serve their TextBox, PasswordBox or RichEditBox the same way.
partial class TextBlock : IGripperTextSurface
{
	// Explicit, so that UIElement.XamlRoot doesn't become virtual to implement it.
	XamlRoot IGripperTextSurface.XamlRoot => XamlRoot!;

	bool IGripperTextSurface.TryGetCaretRect(int index, bool isEnd, out Rect rect, out UIElement element)
	{
		rect = LayoutView.GetCaretRect(index, CaretThickness);
		element = this;
		return true;
	}

	int IGripperTextSurface.GetIndexAt(Point rootPoint)
	{
		if (TransformToVisual(null).Inverse is not { } toLocal)
		{
			return -1;
		}

		var point = toLocal.TransformPoint(rootPoint);
		var view = LayoutView;
		return view.GetIndexAt(new Point(point.X, view.ClampYToLines(point.Y)), false, true);
	}

	event EventHandler IGripperTextSurface.Redrawn
	{
		add => DrawingFinished += value;
		remove => DrawingFinished -= value;
	}
}
