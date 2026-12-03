#nullable enable

using System;
using Windows.Foundation;
using Windows.Graphics;
using Uno.UI.Hosting;

namespace Uno.UI.Runtime.Uwp.Hosting;

/// <summary>
/// The window geometry as Uno sees it: the adapter's view pixels converted to effective pixels with the host's
/// rasterization scale, and the visible bounds shrunk by the safe area.
/// </summary>
internal readonly record struct UwpViewMetrics(
	double RasterizationScale,
	double ViewToEffective,
	Rect Bounds,
	Rect VisibleBounds,
	SizeInt32 PhysicalSize)
{
	internal static UwpViewMetrics Compute(UwpHostBuilder builder)
	{
		var adapter = builder.Adapter;
		var scale = builder.ResolveRasterizationScale();
		var viewToEffective = adapter.RawPixelsPerViewPixel / scale;

		var view = adapter.Bounds;
		var width = view.Width * viewToEffective;
		var height = view.Height * viewToEffective;
		var bounds = new Rect(0, 0, width, height);

		// VisibleBounds is in screen coordinates, like Bounds; make it window-relative first.
		var visible = adapter.VisibleBounds;
		var left = Math.Max(0, (visible.X - view.X) * viewToEffective);
		var top = Math.Max(0, (visible.Y - view.Y) * viewToEffective);
		var right = Math.Min(width, left + visible.Width * viewToEffective);
		var bottom = Math.Min(height, top + visible.Height * viewToEffective);

		var insets = builder.ResolveSafeAreaInsets(width, height);
		left = Math.Max(left, insets.Left);
		top = Math.Max(top, insets.Top);
		right = Math.Min(right, width - insets.Right);
		bottom = Math.Min(bottom, height - insets.Bottom);

		var visibleBounds = new Rect(left, top, Math.Max(0, right - left), Math.Max(0, bottom - top));

		var physical = new SizeInt32(
			Math.Max(1, (int)Math.Round(view.Width * adapter.RawPixelsPerViewPixel)),
			Math.Max(1, (int)Math.Round(view.Height * adapter.RawPixelsPerViewPixel)));

		// A 4K console renders a 1080p frame that the swap chain stretches; layout keeps the full scale.
		// Desktop windows are never capped, as that would make them blurry.
		var renderScale = builder.IsXbox
			? scale * Uno.UI.Runtime.Uwp.Rendering.UwpBackBufferLimits.GetScaleCap(physical.Width, physical.Height)
			: scale;

		return new UwpViewMetrics(renderScale, viewToEffective, bounds, visibleBounds, physical);
	}

	/// <summary>Converts an adapter position (view pixels, window-relative) to effective pixels.</summary>
	internal Point ToEffective(double viewX, double viewY) => new(viewX * ViewToEffective, viewY * ViewToEffective);
}
