#nullable enable

using System.ComponentModel;
using System;
using System.Numerics;
using Windows.Foundation;
using Windows.UI;

namespace Uno.UI.Composition.Drawing;

/// <summary>
/// Immediate-mode, stateful drawing surface — the canvas-verb half of the pluggable-backend abstraction.
/// Each verb takes exactly the paint inputs it honors, and geometry is passed as an <see cref="IGeometry"/> handle.
/// Retained-mode concerns (display-list recording/replay) are intentionally a backend implementation detail, not on this interface.
/// </summary>
/// <summary>One placed instance of a shared geometry: the outline plus where to draw it.</summary>
public readonly record struct PathInstance(IGeometry Geometry, Vector2 Offset);

/// <summary>One placed instance of a shared texture.</summary>
/// <param name="Source">The part of the texture to draw, in its pixels.</param>
/// <param name="Transform">Places these pixels in the current coordinate space.</param>
/// <param name="Tint">Multiplies the colors of the texture; white leaves them as they are.</param>
public readonly record struct ImageInstance(Rect Source, Matrix3x2 Transform, Color Tint);

public interface IDrawingSession
{
	/// <summary>
	/// The current total transform, from the drawing origin to the current coordinate space. It is the full 4x4:
	/// right after <see cref="SetMatrix"/> it returns that matrix unchanged, Z row and column included.
	/// </summary>
	Matrix4x4 TotalMatrix { get; }

	/// <summary>
	/// The backend's live, directly-drawable native surface (e.g. a SkiaSharp <c>SKCanvas</c>), or <c>null</c> when
	/// the backend records neutral commands and exposes none. Type-erased; a consumer type-checks it before drawing.
	/// </summary>
	[EditorBrowsable(EditorBrowsableState.Never)]
	object? NativeSurface { get; }

	/// <summary>
	/// The backend factory that owns this session. Mint textures/resources through it so they are native to THIS
	/// session's backend (a foreign texture is not accepted); prefer it over a process-global factory.
	/// </summary>
	IDrawingFactory Factory { get; }

	void SetMatrix(in Matrix4x4 matrix);

	void Concat(in Matrix4x4 matrix);

	void Translate(float dx, float dy);

	void Scale(float sx, float sy);

	/// <summary>Pushes the current state and returns the count to restore back to.</summary>
	int Save();

	int SaveCount { get; }

	void Restore();

	void RestoreToCount(int count);

	/// <summary>Begins a plain offscreen layer.</summary>
	void SaveLayer();

	/// <summary>Begins an offscreen layer whose content is transformed by <paramref name="colorFilter"/> on restore.</summary>
	void SaveLayer(IColorFilter colorFilter);

	/// <summary>Begins an offscreen layer composited back as a <c>DstIn</c> alpha mask on restore — the drawn
	/// content keeps only the pixels covered by a subsequently-drawn mask's alpha. (This is the only blend the
	/// layer path needs; general blend/composite modes belong to the effect and color-filter seams.)</summary>
	void SaveLayerMask();

	/// <summary>
	/// Begins an offscreen layer whose content is transformed by <paramref name="filter"/> when the matching
	/// <see cref="Restore"/> composites it back (e.g. a drop shadow derived from the drawn content).
	/// </summary>
	void SaveLayer(IEffectFilter filter);

	void ClipRect(in Rect rect, ClipOperation operation = ClipOperation.Intersect);

	void ClipRoundRect(in RoundRectangle roundRect, ClipOperation operation = ClipOperation.Intersect);

	void ClipPath(IGeometry geometry, ClipOperation operation = ClipOperation.Intersect);

	void Clear(Color color);

	/// <summary>Fills <paramref name="rect"/> with a solid <paramref name="color"/> (bake any opacity into its alpha).</summary>
	void DrawRect(in Rect rect, Color color);

	/// <summary>Fills <paramref name="rect"/> with <paramref name="shader"/> (which carries its own alpha).</summary>
	void DrawRect(in Rect rect, IShader shader);

	/// <summary>
	/// Fills a rounded rectangle with a solid <paramref name="color"/>. Corner radii are (x, y) pairs: a corner
	/// whose axes differ is elliptical, which CornerRadius clamping routinely produces.
	/// </summary>
	void DrawRoundedRect(in RoundRectangle roundRect, Color color);

	/// <summary>
	/// Fills the annulus between an outer and inner rounded rectangle with a solid <paramref name="color"/> — a
	/// rounded border in one shape.
	/// </summary>
	void DrawRoundedRectBorder(in RoundRectangle outer, in RoundRectangle inner, Color color);

	/// <summary>Fills <paramref name="geometry"/> with a solid <paramref name="color"/> (bake any opacity into its alpha).</summary>
	void DrawPath(IGeometry geometry, Color color);

	/// <summary>
	/// Fills <paramref name="geometry"/> translated by <paramref name="offset"/>, without disturbing the transform
	/// stack. Lets a caller place MANY instances of one geometry — a glyph reused across a run, a repeated icon —
	/// so the instances can share a single cached geometry, and so a backend is free to coalesce a consecutive run
	/// of them into one draw. The default routes through Save/Translate/Restore, which is correct but costs four
	/// session calls per instance; override it where that matters.
	/// <para>
	/// The geometry is shared across the instances rather than copied per instance — that is the point of the
	/// overload. A recording retains what it captures (<see cref="IDrawingResource"/>), so the caller is free to
	/// drop its own reference once the call returns.
	/// </para>
	/// </summary>
	void DrawPath(IGeometry geometry, Color color, Vector2 offset)
	{
		Save();
		Translate(offset.X, offset.Y);
		DrawPath(geometry, color);
		Restore();
	}

	/// <summary>
	/// Fills a whole run of placed geometries in ONE call, all in <paramref name="color"/>. Handing the backend the
	/// entire run — rather than one call per instance — is what lets it merge them into a single draw; a lazy
	/// per-call batch would need an end-of-run signal this interface has no place to put (the session is not
	/// disposable). Same sharing as the single-instance overload: the geometries are retained, not copied.
	/// </summary>
	void DrawPaths(ReadOnlySpan<PathInstance> instances, Color color)
	{
		foreach (var i in instances)
		{
			DrawPath(i.Geometry, color, i.Offset);
		}
	}

	/// <summary>
	/// Draws a shaped glyph run. The default fills the run's outlines through <see cref="GlyphRunRenderer"/>, which
	/// works with any <see cref="IFont"/>; a backend overrides it to use its own text pipeline (glyph cache, scaler
	/// hinting) for its own fonts, and calls <see cref="GlyphRunRenderer.Draw"/> for the rest.
	/// </summary>
	void DrawGlyphRun(IFont font, ReadOnlySpan<ushort> glyphs, ReadOnlySpan<Vector2> positions, float baselineY, Color color)
		=> GlyphRunRenderer.Draw(this, font, glyphs, positions, baselineY, color);

	/// <summary>
	/// Draws a shaped glyph run with its outlines stroked at <paramref name="strokeWidth"/> rather than filled (outline
	/// text). Overridden the same way as <see cref="DrawGlyphRun"/>, calling <see cref="GlyphRunRenderer.Stroke"/> for
	/// the fonts the backend cannot draw natively.
	/// </summary>
	void StrokeGlyphRun(IFont font, ReadOnlySpan<ushort> glyphs, ReadOnlySpan<Vector2> positions, float baselineY, Color color, float strokeWidth)
		=> GlyphRunRenderer.Stroke(this, font, glyphs, positions, baselineY, color, strokeWidth);

	/// <summary>
	/// Draws <paramref name="silhouette"/> as a soft shadow: coverage blurred by (<paramref name="sigmaX"/>,
	/// <paramref name="sigmaY"/>) and filled with <paramref name="color"/>; <paramref name="additive"/>
	/// sums overlapping contributions. The sigmas are in the session's CURRENT coordinate space, not device
	/// pixels -- the session transform scales them, the way a mask filter does -- so the same value blurs twice
	/// as wide at a 2x rasterization scale.
	/// </summary>
	void DrawShadow(IGeometry silhouette, Color color, float sigmaX, float sigmaY, bool additive);

	/// <summary>
	/// Strokes the outline of <paramref name="geometry"/>. Only backends that advertise
	/// <see cref="DrawingCapabilities.NativeStroking"/> are handed strokes this way, and they are expected to honour
	/// every <see cref="StrokeJoin"/>; flat caps and no dashing are implied, the caller widens anything else itself.
	/// </summary>
	void StrokePath(IGeometry geometry, Color color, float strokeWidth, StrokeJoin join = StrokeJoin.Miter);

	void DrawLine(Vector2 p0, Vector2 p1, Color color, float strokeWidth);

	/// <summary>Draws <paramref name="texture"/> with its top-left at (<paramref name="x"/>, <paramref name="y"/>), modulated by <paramref name="opacity"/>.</summary>
	void DrawImage(ITexture texture, float x, float y, float opacity = 1f);

	/// <summary>Draws <paramref name="texture"/> with a <paramref name="colorFilter"/> applied (e.g. a monochrome tint).</summary>
	void DrawImage(ITexture texture, float x, float y, IColorFilter colorFilter);

	/// <summary>
	/// Draws many instances of <paramref name="texture"/> in ONE call, in order, so that a backend can hand them to the
	/// GPU together. Their edges may not be antialiased.
	/// </summary>
	void DrawImages(ITexture texture, ReadOnlySpan<ImageInstance> instances)
	{
		foreach (var i in instances)
		{
			var count = Save();
			Concat(new Matrix4x4(i.Transform));
			ClipRect(i.Source);
			if (i.Tint == Color.FromArgb(255, 255, 255, 255))
			{
				DrawImage(texture, 0, 0);
			}
			else
			{
				using var tint = Factory.CreateColorMatrixColorFilter(
				[
					i.Tint.R / 255f, 0, 0, 0, 0,
					0, i.Tint.G / 255f, 0, 0, 0,
					0, 0, i.Tint.B / 255f, 0, 0,
					0, 0, 0, i.Tint.A / 255f, 0,
				]);
				DrawImage(texture, 0, 0, tint);
			}

			RestoreToCount(count);
		}
	}

	/// <summary>
	/// Fills <paramref name="destination"/> with <paramref name="texture"/>, extending it past its own rectangle by
	/// the per-axis edge mode. The texture is anchored at the destination's top-left at 1:1 scale, so the repeat unit
	/// is its pixel size — drawing a tiled texture scaled would filter its detail away.
	/// </summary>
	void DrawImageTiled(ITexture texture, in Rect destination, EdgeExtend extendX, EdgeExtend extendY, float opacity = 1f);

	/// <summary>
	/// Draws <paramref name="texture"/> stretched into <paramref name="destination"/> as a nine-slice: the
	/// <paramref name="centerSlice"/> rectangle (in image pixels) defines the fixed corners / stretchable
	/// edges and center. When <paramref name="centerHollow"/> is true the center slice is not drawn.
	/// </summary>
	void DrawImageNineSlice(ITexture texture, in Rect centerSlice, in Rect destination, bool centerHollow);

	/// <summary>
	/// Applies <paramref name="filter"/> to the current surface content as an effect-brush backdrop, modulated
	/// by <paramref name="opacity"/>. Mirrors WinUI effect-brush paint semantics.
	/// </summary>
	void DrawEffectBackdrop(IEffectFilter filter, float opacity);
}
