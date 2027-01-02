#if CROSSRUNTIME
using System;
using Microsoft.UI.Composition;
using SkiaSharp;
using Uno.UI.Composition.Drawing;
using Windows.Foundation;

namespace Uno.WinUI.Graphics2DSK;

/// <summary>
/// The composition visual backing <see cref="SKCanvasElement"/>. Must be a <see cref="BorderVisual"/> because the
/// element is a <c>Grid</c> (<c>IBorderInfoProvider</c>), which the framework asserts and uses for background/border.
/// On top it draws the user's SkiaSharp zero-copy into the frame's <see cref="SKCanvas"/> when the backend exposes
/// one via <see cref="IDrawingSession.NativeSurface"/>; otherwise it asks the owner to fall back to a GL island.
/// </summary>
internal sealed class SKCanvasVisual(SKCanvasElement owner, Compositor compositor) : BorderVisual(compositor)
{
	internal override bool CanPaint() => true;

	// Custom drawing occupies the canvas bounds independently of the background and border brushes.
	internal override bool HitTest(Point point) => new Rect(0, 0, Size.X, Size.Y).Contains(point);

	// The canvas paints over the whole visual, which the inherited background and ring don't describe.
	private protected override bool TryBuildPaintedGeometry(out IGeometry? geometry)
	{
		geometry = null;
		return false;
	}

	internal override void Paint(in PaintingSession session)
	{
		// Background, children (including the GL island fallback once created) and border first...
		base.Paint(in session);

		// ...then the element's own SkiaSharp drawing on top. Save/restore around the callback so the inheritor's
		// RenderOverride can't leak canvas state into the frame, and clip so drawing stays inside the element's area.
		if (session.Session.NativeSurface is SKCanvas canvas)
		{
			var saveCount = canvas.Save();
			var area = new SKRect(0, 0, Size.X, Size.Y);
			canvas.ClipRect(area, antialias: true);

			// Other visuals fold the accumulated opacity into their own paints; the user's SkiaSharp drawing can't, so it is composited as a layer.
			using var opacityPaint = session.Opacity < 1f ? new SKPaint { Color = SKColors.Black.WithAlpha((byte)Math.Round(Math.Clamp(session.Opacity, 0f, 1f) * 255)) } : null;
			if (opacityPaint is not null)
			{
				canvas.SaveLayer(area, opacityPaint);
			}

			owner.InvokeRenderOverride(canvas, new Size(Size.X, Size.Y));
			canvas.RestoreToCount(saveCount);
		}
		else
		{
			// The active backend exposes no SKCanvas (e.g. WebGPU) — bring up the GL island. It's added as a child
			// and painted by base.Paint on the next frame (EnsureIslandFallback re-invalidates once it's created).
			// Without an island, or once it has reported that GL is unusable, the software surface draws instead.
			owner.EnsureIslandFallback();
			if (owner.UseSoftwareSurface)
			{
				owner.PaintSoftware(session.Session, Size, session.Opacity);
			}
		}
	}

	public void Invalidate() => Compositor.InvalidateRender(this);
}
#endif
