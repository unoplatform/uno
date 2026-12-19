#nullable enable

using System;
using System.Numerics;
using Windows.Foundation;
using Uno;
using Uno.Disposables;
using Uno.Extensions;
using Uno.UI.Composition.Drawing;

namespace Microsoft.UI.Composition
{
	public partial class CompositionSpriteShape : CompositionShape
	{
		private CompositionGeometry? _fillGeometry;

		private IGeometry? _geometryWithTransformations;
		private IGeometry? _fillGeometryWithTransformations;

		// A transform that gets baked into the geometry without affecting stroke thickness or
		// the canvas. Set by Microsoft.UI.Xaml.Shapes.Shape to apply Stretch sizing — WinUI's
		// Path/Rectangle keep stroke thickness at the declared value regardless of stretch, and
		// this channel lets Uno match that while keeping CompositionShape.Scale/RotationAngle/
		// TransformMatrix as proper Composition API transforms (which DO scale strokes via the
		// canvas, matching WinUI's CompositionSpriteShape).
		private Matrix3x2 _geometryTransform = Matrix3x2.Identity;

		// Set by BorderVisual for a rounded-rect background: lets the fill go through the backend's analytic
		// DrawRoundedRect (one SDF quad) instead of a tessellated path. Null → unchanged path behaviour.
		internal RoundRectangle? RoundedRectFillHint { get; set; }

		// Set by BorderVisual for a rounded border stroke: the fill goes through DrawRoundedRectBorder (one analytic
		// annulus SDF quad, outer minus inner) instead of a tessellated ring path. Null → unchanged path behaviour.
		internal (RoundRectangle Outer, RoundRectangle Inner)? RoundedRectBorderHint { get; set; }

		/// <summary>
		/// This is largely a hack that's needed for MUX.Shapes.Path with Data set to a PathGeometry that has some
		/// figures with IsFilled = False. CompositionSpriteShapes don't have the concept of a "selectively filled
		/// geometry". The entire Geometry is either filled (FillBrush is not null) or not. To work around this,
		/// we add this "fill geometry" which is only the subgeomtry to be filled.
		/// cf. https://github.com/unoplatform/uno/issues/18694
		/// Remove this if we port Shapes from WinUI, which don't use CompositionSpriteShapes to begin with, but
		/// a CompositionMaskBrush that (presumably) masks out certain areas. We compensate for this by using this
		/// geometry as the mask.
		/// </summary>
		internal CompositionGeometry? FillGeometry
		{
			private get => _fillGeometry;
			set => SetProperty(ref _fillGeometry, value);
		}

		internal void SetGeometryTransform(Matrix3x2 transform)
		{
			_geometryTransform = transform;
			RebuildGeometryWithTransformations();
		}

		private void RebuildGeometryWithTransformations()
		{
			if (Geometry?.BuildGeometry() is IGeometry geometry)
			{
				_geometryWithTransformations = _geometryTransform.IsIdentity
					? geometry
					: geometry.Transform(_geometryTransform);
				if (FillGeometry?.BuildGeometry() is IGeometry fillGeometry)
				{
					_fillGeometryWithTransformations = _geometryTransform.IsIdentity
						? fillGeometry
						: fillGeometry.Transform(_geometryTransform);
				}
				else
				{
					_fillGeometryWithTransformations = _geometryWithTransformations;
				}
			}
			else
			{
				_geometryWithTransformations = null;
				_fillGeometryWithTransformations = null;
			}
		}

		internal override bool CanPaint() => (FillBrush?.CanPaint() ?? false) || (StrokeBrush?.CanPaint() ?? false);

		private static global::Windows.UI.Color WithOpacity(global::Windows.UI.Color c, float opacity)
			=> opacity >= 1f ? c : global::Windows.UI.Color.FromArgb((byte)(c.A * opacity), c.R, c.G, c.B);

		internal override void Paint(in Visual.PaintingSession session)
		{
			if (_geometryWithTransformations is { } geometryWithTransformations)
			{
				if (FillBrush is { } fill && _fillGeometryWithTransformations is { } finalFillGeometryWithTransformations)
				{
					using var fillGeometry = GetTrimmedFilledGeometry(finalFillGeometryWithTransformations, Geometry, GeometryFlatteningScale.From(session.Session.TotalMatrix));

					// A solid colour (a theme/transition background, or a plain colour brush) can fill the geometry
					// directly. Clip-to-shape + fill-rect is equivalent but forces a per-shape clip — a coverage
					// offscreen on the WebGPU backend, ruinous for shape-heavy UI (list items, icons, charts). Only a
					// non-solid brush (gradient/image/surface) needs clip-to-shape + paint-bounds.
					// A rounded-rect background (the RoundedRectFillHint, set by BorderVisual) fills analytically as ONE
					// SDF quad on backends that support it — instead of a tessellated path (stencil + cover). Only for a
					// solid colour with an identity geometry transform; anything else keeps the path.
					var rrHint = _geometryTransform.IsIdentity ? RoundedRectFillHint : null;
					var brHint = _geometryTransform.IsIdentity ? RoundedRectBorderHint : null;
					// A solid colour fill draws analytically when the shape is a rounded-rect background (rrHint, one
					// SDF quad) or a rounded border ring (brHint, one annulus SDF quad); otherwise it fills the path.
					global::Windows.UI.Color? solidFill =
						Compositor.TryGetEffectiveBackgroundColor(this, out var colorFromTransition) ? colorFromTransition :
						fill is CompositionColorBrush fillColor && fill.CanPaint() ? fillColor.Color :
						null;
					if (solidFill is { } sc)
					{
						var oc = WithOpacity(sc, session.Opacity);
						if (brHint is { } b) { session.Session.DrawRoundedRectBorder(b.Outer, b.Inner, oc); }
						else if (rrHint is { } h) { session.Session.DrawRoundedRect(h, oc); }
						else { session.Session.DrawPath(fillGeometry, oc); }
					}
					// A brush that cannot paint (a fully transparent colour) must not reach the clip-and-fill path
					// below: it would build a tessellated stencil/depth mask per shape per frame only for TryPaint
					// to draw nothing. Transparent fills are common (any Shape given Fill="Transparent"), and on the
					// WebGPU backend that mask is expensive enough to have hung an Intel GPU.
					else if (fill.CanPaint())
					{
						// A non-solid brush (gradient/image/effect) paints by clipping to the shape then filling its
						// bounds. When the shape is a rounded rect (the hint), clip ANALYTICALLY (ClipRoundRect, 0
						// draws) instead of a tessellated path clip (stencil + depth draws per visual).
						session.Session.Save();
						if (rrHint is { } hc) { session.Session.ClipRoundRect(hc); }
						else if (brHint is { } bc)
						{
							// A rounded border ring also clips analytically: intersect the outer round rect, exclude the
							// inner one. Matters for gradient borders (Fluent's ControlElevationBorderBrush puts one on
							// every Button): a tessellated ring clip costs a stencil mask per visual and defeats coalescing.
							session.Session.ClipRoundRect(bc.Outer);
							if (bc.Inner.Rect.Width > 0 && bc.Inner.Rect.Height > 0)
							{
								session.Session.ClipRoundRect(bc.Inner, ClipOperation.Difference);
							}
						}
						else { session.Session.ClipPath(fillGeometry); }
						fill.TryPaint(session.Session, session.Opacity, finalFillGeometryWithTransformations.Bounds);
						session.Session.Restore();
					}
				}

				if (StrokeBrush is { } stroke && StrokeThickness > 0)
				{
					if (Uno.UI.Composition.Drawing.DrawingCapabilities.NativeStroking
						&& stroke is CompositionColorBrush nativeStrokeColor && stroke.CanPaint()
						&& _strokeDashArray is not { Count: > 0 }
						&& !TryResolveTrim(Geometry, out _, out _, out _)
						&& StrokeStartCap == CompositionStrokeCap.Flat && StrokeEndCap == CompositionStrokeCap.Flat)
					{
						session.Session.StrokePath(geometryWithTransformations, WithOpacity(nativeStrokeColor.Color, session.Opacity), StrokeThickness, ToDrawingJoin(StrokeLineJoin));
						return;
					}

					using var strokeGeometry = GetTrimmedStrokeGeometry(geometryWithTransformations, GeometryFlatteningScale.From(session.Session.TotalMatrix));

					if (stroke is CompositionColorBrush strokeColor && stroke.CanPaint())
					{
						// Solid stroke: fill the stroke geometry directly (same reasoning as the solid fill above).
						session.Session.DrawPath(strokeGeometry, WithOpacity(strokeColor.Color, session.Opacity));
					}
					else if (stroke.CanPaint())
					{
						session.Session.Save();
						session.Session.ClipPath(strokeGeometry);
						stroke.TryPaint(session.Session, session.Opacity, strokeGeometry.Bounds);
						session.Session.Restore();
					}
				}
			}
		}

		/// <summary>
		/// The geometry this shape actually covers when painted (filled area ∪ stroke band), in the owning visual's
		/// local space, or null when it paints nothing. Used to build a precise per-visual damage region. The caller
		/// owns and disposes the returned geometry.
		/// </summary>
		internal IGeometry? BuildRenderGeometry()
		{
			if (_geometryWithTransformations is not { } geometryWithTransformations)
			{
				return null;
			}

			IGeometry? result = null;

			if ((FillBrush?.CanPaint() ?? false) && _fillGeometryWithTransformations is { } fillGeometryWithTransformations)
			{
				result = GetTrimmedFilledGeometry(fillGeometryWithTransformations, Geometry);
			}

			if ((StrokeBrush?.CanPaint() ?? false) && StrokeThickness > 0)
			{
				var strokeGeometry = GetTrimmedStrokeGeometry(geometryWithTransformations);
				if (result is null)
				{
					result = strokeGeometry;
				}
				else
				{
					var previous = result;
					result = result.Combine(strokeGeometry, GeometryCombineMode.Union);
					previous.Dispose();
					strokeGeometry.Dispose();
				}
			}

			return result;
		}

		/// <summary>
		/// A bound of what <see cref="BuildRenderGeometry"/> covers, in the same space, without building the stroke
		/// outline: the trimmed path's bounds widened by the farthest a stroke can reach past it. Null when the shape
		/// paints nothing.
		/// </summary>
		internal Rect? GetRenderBounds()
		{
			if (_geometryWithTransformations is not { } geometryWithTransformations)
			{
				return null;
			}

			Rect? result = null;
			if ((FillBrush?.CanPaint() ?? false) && _fillGeometryWithTransformations is { } fillGeometryWithTransformations)
			{
				result = GetTrimmedPathBounds(fillGeometryWithTransformations);
			}

			if ((StrokeBrush?.CanPaint() ?? false) && StrokeThickness > 0 && GetTrimmedPathBounds(geometryWithTransformations) is { } path)
			{
				// Joins reach as far as the miter limit allows, square caps to the corner of a half-width square.
				var factor = StrokeLineJoin is CompositionStrokeLineJoin.Miter or CompositionStrokeLineJoin.MiterOrBevel ? MathF.Max(1f, StrokeMiterLimit) : 1f;
				if (StrokeStartCap == CompositionStrokeCap.Square || StrokeEndCap == CompositionStrokeCap.Square || StrokeDashCap == CompositionStrokeCap.Square)
				{
					factor = MathF.Max(factor, MathF.Sqrt(2f));
				}
				var reach = StrokeThickness / 2f * factor;

				var stroke = new Rect(path.X - reach, path.Y - reach, path.Width + 2 * reach, path.Height + 2 * reach);
				if (result is { } fill)
				{
					stroke.Union(fill);
				}
				result = stroke;
			}

			return result;
		}

		// The bounds of the part of `geometry` the trim window keeps; a dash pattern only ever keeps less.
		private Rect? GetTrimmedPathBounds(IGeometry geometry)
		{
			if (!TryResolveTrim(Geometry, out var start, out var end, out var wrapEnd))
			{
				return geometry.IsEmpty ? default(Rect?) : geometry.Bounds;
			}

			if (IsEmptyTrim(start, end, wrapEnd))
			{
				return null;
			}

			Rect? bounds = null;
			if (end > start)
			{
				using var trimmed = geometry.GetFilledGeometry(start, end);
				bounds = trimmed.IsEmpty ? default(Rect?) : trimmed.Bounds;
			}

			if (wrapEnd is { } wrapped && wrapped > 0f)
			{
				using var head = geometry.GetFilledGeometry(0f, wrapped);
				if (!head.IsEmpty)
				{
					var headBounds = head.Bounds;
					if (bounds is { } tail)
					{
						headBounds.Union(tail);
					}
					bounds = headBounds;
				}
			}

			return bounds;
		}

		private protected override void OnPropertyChangedCore(string? propertyName, bool isSubPropertyChange)
		{
			base.OnPropertyChangedCore(propertyName, isSubPropertyChange);

			switch (propertyName)
			{
				case nameof(Geometry) or nameof(FillGeometry):
					RebuildGeometryWithTransformations();
					break;
			}
		}

		internal override bool HitTest(Point point)
		{
			if (_geometryWithTransformations is { } geometryWithTransformations)
			{
				point = CombinedTransformMatrix.Inverse().Transform(point);

				if (FillBrush is { } && geometryWithTransformations.FillContains(new Vector2((float)point.X, (float)point.Y)))
				{
					return true;
				}

				if (StrokeBrush is { } && StrokeThickness > 0)
				{
					using var strokeGeometry = geometryWithTransformations.GetStrokeFillGeometry(GetStrokeStyle(0f, 0f));
					if (strokeGeometry.FillContains(new Vector2((float)point.X, (float)point.Y)))
					{
						return true;
					}
				}
			}
			return false;
		}

		// What CompositionShape.Render applies to the session before painting: the shape's CombinedTransformMatrix
		// (Scale/Rotation/TransformMatrix around CenterPoint) and then its Offset, matching the Translate + Concat
		// order there. BuildRenderGeometry callers must apply it too so the painted area matches the painted pixels.
		internal Matrix3x2 GetRenderTransform()
		{
			var transform = CombinedTransformMatrix;
			var offset = Offset;
			return offset == Vector2.Zero ? transform : transform * Matrix3x2.CreateTranslation(offset);
		}

		private StrokeStyle GetStrokeStyle(float trimStart, float trimEnd) => new()
		{
			Thickness = StrokeThickness,
			StartCap = ToStrokeCap(StrokeStartCap),
			EndCap = ToStrokeCap(StrokeEndCap),
			DashCap = ToStrokeCap(StrokeDashCap),
			LineJoin = ToStrokeJoin(StrokeLineJoin),
			MiterLimit = StrokeMiterLimit,
			DashArray = _strokeDashArray is { Count: > 0 } dashArray ? dashArray.ToEvenArray() : null,
			DashOffset = StrokeDashOffset,
			TrimStart = trimStart,
			TrimEnd = trimEnd,
		};

		private static Uno.UI.Composition.Drawing.StrokeJoin ToDrawingJoin(CompositionStrokeLineJoin join) => join switch
		{
			CompositionStrokeLineJoin.Round => Uno.UI.Composition.Drawing.StrokeJoin.Round,
			CompositionStrokeLineJoin.Bevel => Uno.UI.Composition.Drawing.StrokeJoin.Bevel,
			CompositionStrokeLineJoin.MiterOrBevel => Uno.UI.Composition.Drawing.StrokeJoin.MiterOrBevel,
			_ => Uno.UI.Composition.Drawing.StrokeJoin.Miter,
		};

		/// <summary>Strokes <paramref name="geometry"/> through the resolved trim window (see <see cref="TryResolveTrim"/>).</summary>
		private IGeometry GetTrimmedStrokeGeometry(IGeometry geometry, float scale = 1f)
		{
			var dashed = _strokeDashArray is { Count: > 0 };
			if (!TryResolveTrim(Geometry, out var start, out var end, out var wrapEnd))
			{
				if (dashed && Geometry?.BuildDashGeometry() is { } dashSource)
				{
					using var dashGeometry = dashSource.Transform(_geometryTransform);
					return dashGeometry.GetStrokeFillGeometry(GetStrokeStyle(0f, 0f), scale);
				}

				return geometry.GetStrokeFillGeometry(GetStrokeStyle(0f, 0f), scale);
			}

			if (IsEmptyTrim(start, end, wrapEnd))
			{
				return EmptyGeometry();
			}

			if (dashed)
			{
				return GetTrimmedDashedStrokeGeometry(geometry, start, end, wrapEnd, scale);
			}

			var trimmed = geometry.GetStrokeFillGeometry(GetStrokeStyle(start, end), scale);
			if (wrapEnd is not { } wrapped || wrapped <= 0f)
			{
				return trimmed;
			}

			using (trimmed)
			using (var head = geometry.GetStrokeFillGeometry(GetStrokeStyle(0f, wrapped), scale))
			{
				return trimmed.Combine(head, GeometryCombineMode.Union, scale);
			}
		}

		// WinUI trims first and then dashes the trimmed path, so the pattern starts at the trim start and runs on
		// across a window that wraps through the path origin.
		private IGeometry GetTrimmedDashedStrokeGeometry(IGeometry geometry, float start, float end, float? wrapEnd, float scale)
		{
			using var path = geometry.GetFilledGeometry(start, end, scale);
			var trimmed = path.GetStrokeFillGeometry(GetStrokeStyle(0f, 0f), scale);
			if (wrapEnd is not { } wrapped || wrapped <= 0f)
			{
				return trimmed;
			}

			var headStyle = GetStrokeStyle(0f, 0f) with { DashOffset = StrokeDashOffset + PathLength.Of(path, scale) };
			using (trimmed)
			using (var headPath = geometry.GetFilledGeometry(0f, wrapped, scale))
			using (var head = headPath.GetStrokeFillGeometry(headStyle, scale))
			{
				return trimmed.Combine(head, GeometryCombineMode.Union, scale);
			}
		}

		private sealed class PathLength : IFlattenedPathSink
		{
			private Vector2 _start;
			private Vector2 _last;
			private float _length;

			public static float Of(IGeometry geometry, float scale)
			{
				var sink = new PathLength();
				geometry.StreamFlattened(sink, scale);
				return sink._length;
			}

			public void BeginContour(Vector2 start) => _start = _last = start;

			public void LineTo(Vector2 point)
			{
				_length += Vector2.Distance(_last, point);
				_last = point;
			}

			public void EndContour(bool closed)
			{
				if (closed)
				{
					LineTo(_start);
				}
			}
		}

		/// <summary>
		/// Resolves the trim window to [TrimStart + TrimOffset, TrimEnd + TrimOffset] taken modulo 1, returning
		/// false when no trimming is active (the whole path is drawn). A window that the offset pushes past 1.0
		/// wraps: WinUI draws the union of [start, 1] and [0, <paramref name="wrapEnd"/>], not the complement a
		/// single reversed window would give.
		/// </summary>
		private static bool TryResolveTrim(CompositionGeometry? geometry, out float start, out float end, out float? wrapEnd)
		{
			start = 0f;
			end = 0f;
			wrapEnd = null;

			// A window covering the whole path draws it untrimmed, whatever the offset — wrapping its endpoints
			// into [0,1) would otherwise collapse it to nothing.
			if (geometry is not { } g || g.TrimEnd - g.TrimStart >= 1f)
			{
				return false;
			}

			// Like WinUI, a start past the end wraps through the path origin even without an offset.
			start = Wrap01(g.TrimStart + g.TrimOffset);
			end = Wrap01(g.TrimEnd + g.TrimOffset);

			if (start > end)
			{
				wrapEnd = end;
				end = 1f;
			}

			return true;
		}

		private static float Wrap01(float value)
		{
			value %= 1f;
			return value < 0f ? value + 1f : value;
		}

		// A resolved window of zero length draws NOTHING, but the backends read "is there a trim?" back off the
		// values, so asking for [0,0] there would mean "no trim" and draw the whole path. The empty case is
		// therefore answered here instead of being handed down.
		private static bool IsEmptyTrim(float start, float end, float? wrapEnd)
			=> wrapEnd is { } wrapped ? wrapped <= 0f && start >= 1f : end <= start;

		private static IGeometry EmptyGeometry() => GeometryFactory.Current.CreateRectangleGeometry(default);

		private static IGeometry GetTrimmedFilledGeometry(IGeometry geometry, CompositionGeometry? source, float scale = 1f)
		{
			if (!TryResolveTrim(source, out var start, out var end, out var wrapEnd))
			{
				return geometry.GetFilledGeometry(0f, 0f, scale);
			}

			if (IsEmptyTrim(start, end, wrapEnd))
			{
				return EmptyGeometry();
			}

			var trimmed = geometry.GetFilledGeometry(start, end, scale);
			if (wrapEnd is not { } wrapped || wrapped <= 0f)
			{
				return trimmed;
			}

			using (trimmed)
			using (var head = geometry.GetFilledGeometry(0f, wrapped, scale))
			{
				return trimmed.Combine(head, GeometryCombineMode.Union, scale);
			}
		}

		private static StrokeCap ToStrokeCap(CompositionStrokeCap cap) => cap switch
		{
			CompositionStrokeCap.Square => StrokeCap.Square,
			CompositionStrokeCap.Round => StrokeCap.Round,
			CompositionStrokeCap.Triangle => StrokeCap.Triangle,
			_ => StrokeCap.Butt, // Flat
		};

		private static StrokeJoin ToStrokeJoin(CompositionStrokeLineJoin join) => join switch
		{
			CompositionStrokeLineJoin.Bevel => StrokeJoin.Bevel,
			CompositionStrokeLineJoin.Round => StrokeJoin.Round,
			CompositionStrokeLineJoin.MiterOrBevel => StrokeJoin.MiterOrBevel,
			_ => StrokeJoin.Miter,
		};

	}
}
