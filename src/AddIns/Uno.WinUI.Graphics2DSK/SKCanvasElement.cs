using System;
using System.Numerics;
using System.Threading;
using Windows.Foundation;
using Microsoft.UI.Composition;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using SkiaSharp;

#if CROSSRUNTIME
using Uno.Foundation.Extensibility;
using Uno.Foundation.Logging;
using Uno.Graphics;
using Uno.UI.Composition.Drawing;
#endif

namespace Uno.WinUI.Graphics2DSK;

/// <summary>
/// A <see cref="FrameworkElement"/> that exposes the ability to draw directly using SkiaSharp.
/// </summary>
/// <remarks>
/// On a SkiaSharp backend the drawing goes zero-copy straight into the window's frame <see cref="SKCanvas"/>.
/// On any other backend (e.g. WebGPU) it falls back to a self-contained Skia-on-GL island (read back and
/// composited, at the cost of a copy). Skia-based targets only.
/// </remarks>
public abstract partial class SKCanvasElement : Grid
{
#if CROSSRUNTIME
	private SKCanvasVisual? _canvasVisual;
	// Provided by the optional Graphics3DGL add-in through ApiExtensibility, so this assembly never references it:
	// AOT and eager linkers fail on a reference the package doesn't carry.
	private IGLIsland? _island;
	private bool _islandRequested;
	// The last resort when the backend exposes no SKCanvas and the GL island is unavailable or failed: draw into a
	// raster SKSurface and hand its pixels to the active backend as a texture. Slower than either, never blank.
	private bool _software;
	private SKSurface? _softSurface;
	private int _softW, _softH;

	private protected override ContainerVisual CreateElementVisual()
		=> _canvasVisual = new SKCanvasVisual(this, ElementVisualCompositor);

	internal override bool IsViewHit() => true;
#endif

	protected SKCanvasElement()
	{
		if (!IsSupportedOnCurrentPlatform())
		{
			throw new PlatformNotSupportedException($"This platform does not support {nameof(SKCanvasElement)}. For more information: https://aka.platform.uno/skcanvaselement");
		}
	}

#if CROSSRUNTIME
	public static bool IsSupportedOnCurrentPlatform() => true;

	// Called from the paint when the active backend exposes no SKCanvas: bring up the GL island once, off the paint,
	// so it composites on the next frame. Only touched when the optional Graphics3DGL add-in is present.
	internal void EnsureIslandFallback()
	{
		if (_islandRequested)
		{
			return;
		}
		_islandRequested = true;

		if (!ApiExtensibility.IsRegistered<IGLIsland>())
		{
			// Graphics3DGL isn't referenced — no GL island. Draw through the software surface instead.
			if (this.Log().IsEnabled(LogLevel.Information))
			{
				this.Log().Info($"{nameof(SKCanvasElement)}: the active backend exposes no SKCanvas and Uno.WinUI.Graphics3DGL is not referenced; drawing through a software surface.");
			}

			_software = true;
			return;
		}

		DispatcherQueue.TryEnqueue(CreateIsland);
	}

	/// <summary>The GL island could not get a usable context: drop it and draw through the software surface.</summary>
	internal void OnIslandUnavailable()
	{
		if (this.Log().IsEnabled(LogLevel.Information))
		{
			this.Log().Info($"{nameof(SKCanvasElement)}: the GL island is unavailable; drawing through a software surface.");
		}

		_software = true;
		// Reached from the island's own Loaded handler, so detach it once that has run.
		DispatcherQueue.TryEnqueue(() =>
		{
			if (_island is not null)
			{
				Children.Remove(_island.Element);
				_island = null;
			}
			_canvasVisual?.Invalidate();
		});
	}

	internal bool UseSoftwareSurface => _software;

	// Renders through a raster SKSurface at device resolution and draws the pixels as a texture of the active
	// backend. The surface persists across frames and is recreated only when the device size changes.
	internal void PaintSoftware(IDrawingSession session, Vector2 size)
	{
		// A session without an SKCanvas records in the visual's logical space and applies the device scale on replay,
		// so its matrix never carries it: without this factor the surface is rasterized at 1x and stretched.
		var deviceScale = (float)(XamlRoot?.RasterizationScale ?? 1);
		var m = session.TotalMatrix;
		var sx = MathF.Max(1e-3f, new Vector2(m.M11, m.M12).Length() * deviceScale);
		var sy = MathF.Max(1e-3f, new Vector2(m.M21, m.M22).Length() * deviceScale);
		var w = Math.Max(1, (int)MathF.Ceiling(size.X * sx));
		var h = Math.Max(1, (int)MathF.Ceiling(size.Y * sy));
		if (_softSurface is null || _softW != w || _softH != h)
		{
			_softSurface?.Dispose();
			_softSurface = SKSurface.Create(new SKImageInfo(w, h, SKColorType.Bgra8888, SKAlphaType.Premul));
			_softW = w;
			_softH = h;
		}

		var canvas = _softSurface.Canvas;
		canvas.Clear(SKColors.Transparent);
		canvas.Save();
		canvas.Scale(sx, sy);
		canvas.ClipRect(new SKRect(0, 0, size.X, size.Y));
		RenderOverride(canvas, new Size(size.X, size.Y));
		canvas.Restore();
		canvas.Flush();

		using var pixmap = _softSurface.PeekPixels();
		// The recording takes its own reference to the texture on DrawImage; this one is the creator's.
		using var texture = session.Factory.CreateTexture(w, h, pixmap.GetPixelSpan());
		session.Save();
		session.Scale(1f / sx, 1f / sy);
		session.DrawImage(texture, 0f, 0f);
		session.Restore();
	}

	private void CreateIsland()
	{
		if (_island is null && ApiExtensibility.CreateInstance<IGLIsland>(new SkiaGLIslandRenderer(this), out var island))
		{
			_island = island;
			Children.Add(island.Element);
			// The fallback was reached from a paint that already returned; re-invalidate so the visual repaints now
			// that the island is a child (otherwise the island — and thus the drawing — never composites).
			_canvasVisual?.Invalidate();
		}
	}
#else
	public static bool IsSupportedOnCurrentPlatform() => false;
#endif

	/// <summary>
	/// Invalidates the element and triggers a redraw.
	/// </summary>
#if CROSSRUNTIME
	/// <remarks>
	/// Safe to call from any thread. Drawing is commonly driven by work that finishes off the UI
	/// thread - a decode, a download, a background render - and invalidating there directly would
	/// race the frame: it marks the visual dirty and drops the cached recording of every ancestor,
	/// which the UI thread may be rebuilding and the render thread may be replaying. Off the UI
	/// thread the invalidation is posted; on it, it is applied inline so that calling
	/// <see cref="Invalidate"/> from inside <see cref="RenderOverride"/> still schedules the next
	/// frame without a dispatcher hop.
	/// </remarks>
	public void Invalidate()
	{
		if (DispatcherQueue is not { } dispatcher || dispatcher.HasThreadAccess)
		{
			InvalidateCore();
			return;
		}

		// Coalesce: invalidation is idempotent, and a background loop that invalidates per unit of
		// work would otherwise post a callback per call and starve the UI thread of the frame it is
		// asking for. One pending post is enough to get the next frame.
		if (Interlocked.Exchange(ref _invalidatePending, 1) == 0)
		{
			dispatcher.TryEnqueue(() =>
			{
				Volatile.Write(ref _invalidatePending, 0);
				InvalidateCore();
			});
		}
	}

	private int _invalidatePending;

	private void InvalidateCore()
	{
		_canvasVisual?.Invalidate();
		_island?.Invalidate();
	}

	internal void InvokeRenderOverride(SKCanvas canvas, Size area) => InvokeRenderOverride(canvas, area, null);

	// The backend's GL context, present only when the session paints into a GL-backed surface. Set around the
	// callback (never across frames) so RenderOverride can wrap images that live in that same context — an
	// SKImage borrowed from another GRContext cannot be drawn on this canvas.
	internal void InvokeRenderOverride(SKCanvas canvas, Size area, GRContext? context)
	{
		RenderContext = context;
		try
		{
			RenderOverride(canvas, area);
		}
		finally
		{
			RenderContext = null;
		}
	}

	/// <summary>
	/// The graphics context of the surface <see cref="RenderOverride"/> is drawing into, or <c>null</c> on a
	/// software surface and outside a paint.
	/// </summary>
	/// <remarks>
	/// Use it to borrow a texture that already lives on the GPU — for example
	/// <c>SKImage.FromAdoptedTexture(RenderContext, backendTexture, GRSurfaceOrigin.TopLeft, SKColorType.Bgra8888)</c>
	/// over a texture your own decoder filled in that same context — and draw it onto the canvas with no CPU copy.
	/// An image created from any other context draws wrong or asserts; check for null and skip the frame instead.
	/// </remarks>
	protected GRContext? RenderContext { get; private set; }
#else
#pragma warning disable CS0109 // Member does not hide an inherited member; new keyword is not required
	public new void Invalidate() { }
#pragma warning restore CS0109 // Member does not hide an inherited member; new keyword is not required
#endif

	/// <summary>
	/// The SkiaSharp drawing logic goes here.
	/// </summary>
	/// <param name="canvas">The SKCanvas that should be drawn on.</param>
	/// <param name="area">The dimensions of the clipping area.</param>
	/// <remarks>
	/// When called, the <paramref name="canvas"/> is already set up such that the origin (0,0) is at the top-left of the clipping area.
	/// Drawing outside this area (i.e. outside the (0, 0, area.Width, area.Height) rectangle) will be clipped out.
	/// </remarks>
	protected abstract void RenderOverride(SKCanvas canvas, Size area);
}
