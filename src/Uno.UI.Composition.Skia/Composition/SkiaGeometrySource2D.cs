#nullable enable

using System;
using System.Numerics;
using SkiaSharp;
using Uno.UI.Composition.Drawing;
using Windows.Foundation;
using Windows.Graphics;

namespace Microsoft.UI.Composition
{
	internal partial class SkiaGeometrySource2D : DrawingResource, IGeometrySource2D, IGeometry
	{
		private readonly SKPath _geometry;

		public SkiaGeometrySource2D(SKPath source)
		{
			_geometry = source ?? throw new ArgumentNullException(nameof(source));
		}

		#region SKPath read-only passthrough methods

		public SkiaGeometrySource2D Transform(SKMatrix matrix)
		{
			var path = new SKPath();
			_geometry.Transform(matrix, path);
			return new SkiaGeometrySource2D(path);
		}

		public void CanvasDrawPath(SKCanvas canvas, SKPaint paint) => canvas.DrawPath(_geometry, paint);

		public void CanvasClipPath(SKCanvas canvas, SKClipOperation operation = SKClipOperation.Intersect) => canvas.ClipPath(_geometry, operation);

		public bool GetFillPath(SKPaint paint, SKPathBuilder dst) => paint.GetFillPath(_geometry, dst);

		public bool Contains(float x, float y) => _geometry.Contains(x, y);

		public SkiaGeometrySource2D Op(SkiaGeometrySource2D other, SKPathOp op) => new(_geometry.Op(other._geometry, op));

		#endregion

		/// <remarks>
		/// DO NOT MODIFY THIS SKPath. CREATE A NEW SkiaGeometrySource2D INSTEAD.
		/// This can lead to nasty invalidation bugs where the SKPath changes without notifying anyone.
		/// </remarks>
		public SKPath Geometry => _geometry;

		#region IGeometry (backend-neutral handle)

		Rect IGeometry.Bounds => TightBounds();

		// The path never changes, and a shape asks for its bounds to measure, again to arrange, and again for damage.
		// Written before the flag is published, so a reader on another thread never sees a torn rect.
		private Rect _tightBounds;
		private volatile bool _hasTightBounds;

		private Rect TightBounds()
		{
			if (!_hasTightBounds)
			{
				_tightBounds = _geometry.TightBounds.ToRect();
				_hasTightBounds = true;
			}

			return _tightBounds;
		}

		GeometryFillRule IGeometry.FillRule => _geometry.FillType == SKPathFillType.EvenOdd ? GeometryFillRule.EvenOdd : GeometryFillRule.NonZero;

		bool IGeometry.IsEmpty => _geometry.IsEmpty;

		// Verbs, not points: a cubic is one segment but three points. This still counts the move/close verbs, which
		// an exact count would not, but those are per-contour and an exact count needs a full path walk.
		int IGeometry.SegmentCount => _geometry.VerbCount;

		bool IGeometry.FillContains(Vector2 point) => _geometry.Contains(point.X, point.Y);

		IGeometry IGeometry.Transform(Matrix3x2 matrix) => Transform(matrix.ToSKMatrix());

		IGeometry IGeometry.Combine(IGeometry other, GeometryCombineMode mode)
		{
			using var lease = SkiaGeometryInterop.Lease(other);
			var op = mode switch
			{
				GeometryCombineMode.Union => SKPathOp.Union,
				GeometryCombineMode.Intersect => SKPathOp.Intersect,
				GeometryCombineMode.Difference => SKPathOp.Difference,
				GeometryCombineMode.Xor => SKPathOp.Xor,
				_ => SKPathOp.Union,
			};

			if (_geometry.Op(lease.Path, op) is { } combined)
			{
				return new SkiaGeometrySource2D(combined);
			}

			// The boolean failed (a non-finite or pathological contour). IGeometry has no failure channel, so this
			// degrades the way master's Op-into-destination did: an intersection yields nothing, and anything else
			// yields this geometry unchanged, which is the answer that keeps a caller from acting on a false empty.
			return op == SKPathOp.Intersect
				? new SkiaGeometrySource2D(new SKPath())
				: new SkiaGeometrySource2D(new SKPath(_geometry));
		}

		#endregion

		void IGeometry.StreamFlattened(IFlattenedPathSink sink)
		{
			using var it = _geometry.CreateIterator(false);
			var pts = new SKPoint[4];
			var inContour = false;
			var closed = false;
			var current = default(SKPoint);
			SKPathVerb verb;
			while ((verb = it.Next(pts)) != SKPathVerb.Done)
			{
				switch (verb)
				{
					case SKPathVerb.Move:
						if (inContour) { sink.EndContour(closed); }
						sink.BeginContour(new Vector2(pts[0].X, pts[0].Y));
						current = pts[0];
						inContour = true;
						closed = false;
						break;
					case SKPathVerb.Line:
						sink.LineTo(new Vector2(pts[1].X, pts[1].Y));
						current = pts[1];
						break;
					case SKPathVerb.Quad:
						FlattenQuad(sink, current, pts[1], pts[2]);
						current = pts[2];
						break;
					case SKPathVerb.Conic:
						FlattenConic(sink, current, pts[1], pts[2], it.ConicWeight());
						current = pts[2];
						break;
					case SKPathVerb.Cubic:
						FlattenCubic(sink, current, pts[1], pts[2], pts[3]);
						current = pts[3];
						break;
					case SKPathVerb.Close:
						closed = true;
						break;
				}
			}

			if (inContour) { sink.EndContour(closed); }
		}

		void IGeometry.StreamSegments(IGeometrySink sink)
		{
			using var it = _geometry.CreateIterator(false);
			var pts = new SKPoint[4];
			var inFigure = false;
			var closed = false;
			var current = default(SKPoint);
			SKPathVerb verb;
			while ((verb = it.Next(pts)) != SKPathVerb.Done)
			{
				switch (verb)
				{
					case SKPathVerb.Move:
						if (inFigure) { sink.EndFigure(closed); }
						sink.BeginFigure(new Vector2(pts[0].X, pts[0].Y));
						current = pts[0];
						inFigure = true;
						closed = false;
						break;
					case SKPathVerb.Line:
						sink.LineTo(new Vector2(pts[1].X, pts[1].Y));
						current = pts[1];
						break;
					case SKPathVerb.Quad:
						sink.QuadTo(new Vector2(pts[1].X, pts[1].Y), new Vector2(pts[2].X, pts[2].Y));
						current = pts[2];
						break;
					case SKPathVerb.Conic:
						StreamConic(
							sink,
							new Vector2(current.X, current.Y),
							new Vector2(pts[1].X, pts[1].Y),
							new Vector2(pts[2].X, pts[2].Y),
							it.ConicWeight());
						current = pts[2];
						break;
					case SKPathVerb.Cubic:
						sink.CubicTo(new Vector2(pts[1].X, pts[1].Y), new Vector2(pts[2].X, pts[2].Y), new Vector2(pts[3].X, pts[3].Y));
						current = pts[3];
						break;
					case SKPathVerb.Close:
						closed = true;
						break;
				}
			}

			if (inFigure) { sink.EndFigure(closed); }
		}

		// There is no neutral conic segment. A cubic per half is within 0.0005% of the radius of an arc.
		private static void StreamConic(IGeometrySink sink, Vector2 start, Vector2 control, Vector2 end, float weight)
		{
			var scale = 1 / (1 + weight);
			var middle = (start + (2 * weight * control) + end) * (0.5f * scale);
			var halfWeight = MathF.Sqrt((1 + weight) * 0.5f);
			StreamHalf(start, (start + (weight * control)) * scale, middle);
			StreamHalf(middle, ((weight * control) + end) * scale, end);

			void StreamHalf(Vector2 from, Vector2 corner, Vector2 to)
			{
				var reach = 4 * halfWeight / (3 * (1 + halfWeight));
				sink.CubicTo(Vector2.Lerp(from, corner, reach), Vector2.Lerp(to, corner, reach), to);
			}
		}

		// Curve-flattening tolerance (path units ≈ device px at typical scales). Matches SkiaSharp's default curve
		// flatness so the stencil-fan tessellation density equals the reference's.
		private const float FlattenTolerance = 0.1f;

		// Adaptive segment count: scales with the curve's control-point deviation from its chord (the flattening
		// error bound), so tiny glyph curves cost ~2-4 segments and large curves get more. Clamped to [1, 24].
		private static int Steps(float deviation, float denom)
			=> Math.Clamp((int)MathF.Ceiling(MathF.Sqrt(deviation / (denom * FlattenTolerance))), 1, 24);

		private static float Dist(float ax, float ay, float bx, float by)
		{
			var dx = ax - bx; var dy = ay - by; return MathF.Sqrt(dx * dx + dy * dy);
		}

		private static void FlattenQuad(IFlattenedPathSink sink, SKPoint p0, SKPoint c, SKPoint p1)
		{
			var steps = Steps(Dist(c.X, c.Y, 0.5f * (p0.X + p1.X), 0.5f * (p0.Y + p1.Y)), 2f);
			for (var i = 1; i <= steps; i++)
			{
				var t = i / (float)steps;
				var u = 1 - t;
				var x = u * u * p0.X + 2 * u * t * c.X + t * t * p1.X;
				var y = u * u * p0.Y + 2 * u * t * c.Y + t * t * p1.Y;
				sink.LineTo(new Vector2(x, y));
			}
		}

		private static void FlattenConic(IFlattenedPathSink sink, SKPoint p0, SKPoint c, SKPoint p1, float w)
		{
			var steps = Steps(Dist(c.X, c.Y, 0.5f * (p0.X + p1.X), 0.5f * (p0.Y + p1.Y)), 2f);
			for (var i = 1; i <= steps; i++)
			{
				var t = i / (float)steps;
				var u = 1 - t;
				var denom = u * u + 2 * u * t * w + t * t;
				var x = (u * u * p0.X + 2 * u * t * w * c.X + t * t * p1.X) / denom;
				var y = (u * u * p0.Y + 2 * u * t * w * c.Y + t * t * p1.Y) / denom;
				sink.LineTo(new Vector2(x, y));
			}
		}

		private static void FlattenCubic(IFlattenedPathSink sink, SKPoint p0, SKPoint c1, SKPoint c2, SKPoint p1)
		{
			var d1 = Dist(c1.X, c1.Y, p0.X + (p1.X - p0.X) / 3f, p0.Y + (p1.Y - p0.Y) / 3f);
			var d2 = Dist(c2.X, c2.Y, p0.X + 2f * (p1.X - p0.X) / 3f, p0.Y + 2f * (p1.Y - p0.Y) / 3f);
			var steps = Steps(MathF.Max(d1, d2), 0.75f);
			for (var i = 1; i <= steps; i++)
			{
				var t = i / (float)steps;
				var u = 1 - t;
				var x = u * u * u * p0.X + 3 * u * u * t * c1.X + 3 * u * t * t * c2.X + t * t * t * p1.X;
				var y = u * u * u * p0.Y + 3 * u * u * t * c1.Y + 3 * u * t * t * c2.Y + t * t * t * p1.Y;
				sink.LineTo(new Vector2(x, y));
			}
		}

		protected override void Free() => _geometry.Dispose();
	}
}
