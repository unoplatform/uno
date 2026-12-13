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

	internal override void Paint(in PaintingSession session)
	{
		// Background, children (including the GL island fallback once created) and border first...
		base.Paint(in session);

		// ...then the element's own SkiaSharp drawing on top. Save/restore around the callback so the inheritor's
		// RenderOverride can't leak canvas state into the frame, and clip so drawing stays inside the element's area.
		if (session.Session.NativeSurface is SKCanvas canvas)
		{
			canvas.Save();
			canvas.ClipRect(new SKRect(0, 0, Size.X, Size.Y), antialias: true);
			// The factory is the backend's; hand its context over so RenderOverride can borrow textures from it.
			// Paint runs after the host released the GL context, so anything the callback does with GL needs it
			// bound again — including creating a render API context, which fails outright otherwise.
			IGraphicsContextProvider? provider = session.Session.Factory as IGraphicsContextProvider;
			IDisposable? currentScope = provider?.MakeGraphicsContextCurrent();
			try
			{
				owner.InvokeRenderOverride(canvas, new Size(Size.X, Size.Y), provider?.GraphicsContext as GRContext);
			}
			finally
			{
				currentScope?.Dispose();
			}
			canvas.Restore();
		}
		else
		{
			// The active backend exposes no SKCanvas (e.g. WebGPU) — bring up the GL island. It's added as a child
			// and painted by base.Paint on the next frame (EnsureIslandFallback re-invalidates once it's created).
			// Without an island, or once it has reported that GL is unusable, the software surface draws instead.
			owner.EnsureIslandFallback();
			if (owner.UseSoftwareSurface)
			{
				owner.PaintSoftware(session.Session, Size);
			}
		}
	}

	public void Invalidate() => Compositor.InvalidateRender(this);
}
#endif
