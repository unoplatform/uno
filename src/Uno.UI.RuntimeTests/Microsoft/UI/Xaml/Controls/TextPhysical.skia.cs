#nullable enable

using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Windows.Foundation;

namespace Uno.UI.RuntimeTests.Tests.Windows_UI_Xaml_Controls;

/// <summary>
/// Where a text engine coordinate of a <see cref="TextBlock"/> is in the window, found without its text view: the element's
/// physical box (its RenderSize, which its flip mirrors around; a display block's ActualWidth is only its text's), with the
/// content box starting at the start padding's physical side (Padding.Right from the left, when it is right to left).
/// Ancestors may move or scale it; no transform but flips and positive scales is assumed.
/// </summary>
internal static class TextPhysical
{
	public static Rect Box(TextBlock block)
		=> block.TransformToVisual(null).TransformBounds(new Rect(0, 0, block.RenderSize.Width, block.RenderSize.Height));

	public static Point Point(TextBlock block, Point engine)
	{
		var box = Box(block);
		var (scaleX, scaleY) = (box.Width / block.RenderSize.Width, box.Height / block.RenderSize.Height);
		var start = block.FlowDirection == FlowDirection.RightToLeft ? block.Padding.Right : block.Padding.Left;
		return new Point(box.X + (start + engine.X) * scaleX, box.Y + (block.Padding.Top + engine.Y) * scaleY);
	}

	public static double X(TextBlock block, double engineX) => Point(block, new Point(engineX, 0)).X;

	public static Rect Rect(TextBlock block, Rect engine)
	{
		var topLeft = Point(block, new Point(engine.Left, engine.Top));
		var bottomRight = Point(block, new Point(engine.Right, engine.Bottom));
		return new Rect(topLeft, bottomRight);
	}
}
