#nullable enable

using System;
using System.Collections.Generic;
using System.Numerics;
using System.Runtime.InteropServices;
using Windows.Foundation;

namespace Uno.UI.Composition.Drawing;

/// <summary>
/// SkiaSharp-free <see cref="IPathBuilder"/>/<see cref="IPrimitiveGeometryBuilder"/> that accumulates
/// contours. Quadratics, arcs, ellipses and rounded rectangles are converted to
/// cubic béziers so the resulting <see cref="ManagedGeometry"/> only ever holds lines and cubics.
/// </summary>
internal sealed class ManagedPathBuilder : IPathBuilder, IPrimitiveGeometryBuilder
{
	private const float Kappa = 0.5522847498307936f;

	// The finished contours, in a pooled writer rented on first use and given back by Build.
	private PathWriter? _writer;
	private PathWriter Writer => _writer ??= PathWriter.Rent();
	private List<ManagedPathSegment>? _segments;
	private Vector2 _start;
	private Vector2 _current;
	private bool _closedPending;
	// Set when the accumulated content is exactly one AddRectangle/AddRoundedRectangle call, so the built
	// geometry can advertise its analytic shape (IGeometry.TryGetRoundRect); any other verb clears it.
	private RoundRectangle? _pureRoundRect;

	private bool IsEmpty => (_writer?.ContourCount ?? 0) == 0 && _segments is null;

	public GeometryFillRule FillRule { get; set; } = GeometryFillRule.NonZero;

	public void MoveTo(Vector2 point)
	{
		_pureRoundRect = null;
		FlushContour(closed: false);
		_start = point;
		_current = point;
		_segments = RentSegments();
		_closedPending = false;
	}

	public void LineTo(Vector2 point)
	{
		_pureRoundRect = null;
		EnsureContour();
		_segments!.Add(ManagedPathSegment.Line(point));
		_current = point;
	}

	public void CubicTo(Vector2 control1, Vector2 control2, Vector2 end)
	{
		_pureRoundRect = null;
		EnsureContour();
		_segments!.Add(ManagedPathSegment.Cubic(control1, control2, end));
		_current = end;
	}

	public void QuadraticTo(Vector2 control, Vector2 end)
	{
		_pureRoundRect = null;
		EnsureContour();
		// Elevate the quadratic to an equivalent cubic.
		var c1 = _current + (2f / 3f) * (control - _current);
		var c2 = end + (2f / 3f) * (control - end);
		_segments!.Add(ManagedPathSegment.Cubic(c1, c2, end));
		_current = end;
	}

	public void ArcTo(Vector2 radius, float rotationAngle, bool isLargeArc, bool clockwise, Vector2 end)
	{
		_pureRoundRect = null;
		EnsureContour();
		AppendSvgArc(_current, end, radius.X, radius.Y, rotationAngle * MathF.PI / 180f, isLargeArc, clockwise);
		_current = end;
	}

	public void Close()
	{
		if (_segments is { Count: > 0 })
		{
			_closedPending = true;
			FlushContour(closed: true);
		}

		_current = _start;
	}

	public void AddRectangle(Rect rect)
	{
		var wasEmpty = IsEmpty;
		FlushContour(closed: false);
		var l = (float)rect.Left;
		var t = (float)rect.Top;
		var r = (float)rect.Right;
		var b = (float)rect.Bottom;
		_start = new Vector2(l, t);
		_segments = RentSegments();
		_segments.Add(ManagedPathSegment.Line(new Vector2(r, t)));
		_segments.Add(ManagedPathSegment.Line(new Vector2(r, b)));
		_segments.Add(ManagedPathSegment.Line(new Vector2(l, b)));
		FlushContour(closed: true);
		_pureRoundRect = wasEmpty ? new RoundRectangle { Rect = rect } : null;
	}

	public void AddRoundedRectangle(Rect rect, float radiusX, float radiusY)
		=> AddRoundedRectangle(rect, new Vector2(radiusX, radiusY), new Vector2(radiusX, radiusY), new Vector2(radiusX, radiusY), new Vector2(radiusX, radiusY));

	public void AddRoundedRectangle(Rect rect, Vector2 topLeft, Vector2 topRight, Vector2 bottomRight, Vector2 bottomLeft)
	{
		var wasEmpty = IsEmpty;
		FlushContour(closed: false);

		var l = (float)rect.Left;
		var t = (float)rect.Top;
		var r = (float)rect.Right;
		var b = (float)rect.Bottom;

		// Clamp radii so opposing corners never overlap (matches the usual round-rect normalization).
		var w = r - l;
		var h = b - t;
		Clamp(ref topLeft, ref topRight, w, isHorizontalPair: true);
		Clamp(ref bottomLeft, ref bottomRight, w, isHorizontalPair: true);
		Clamp(ref topLeft, ref bottomLeft, h, isHorizontalPair: false);
		Clamp(ref topRight, ref bottomRight, h, isHorizontalPair: false);

		_start = new Vector2(l + topLeft.X, t);
		_segments = RentSegments();

		// Top edge → TR corner
		_segments.Add(ManagedPathSegment.Line(new Vector2(r - topRight.X, t)));
		AppendCornerArc(new Vector2(r - topRight.X, t), new Vector2(r, t + topRight.Y), corner: new Vector2(r, t));
		// Right edge → BR corner
		_segments.Add(ManagedPathSegment.Line(new Vector2(r, b - bottomRight.Y)));
		AppendCornerArc(new Vector2(r, b - bottomRight.Y), new Vector2(r - bottomRight.X, b), corner: new Vector2(r, b));
		// Bottom edge → BL corner
		_segments.Add(ManagedPathSegment.Line(new Vector2(l + bottomLeft.X, b)));
		AppendCornerArc(new Vector2(l + bottomLeft.X, b), new Vector2(l, b - bottomLeft.Y), corner: new Vector2(l, b));
		// Left edge → TL corner
		_segments.Add(ManagedPathSegment.Line(new Vector2(l, t + topLeft.Y)));
		AppendCornerArc(new Vector2(l, t + topLeft.Y), new Vector2(l + topLeft.X, t), corner: new Vector2(l, t));

		FlushContour(closed: true);
		// Tag with the CLAMPED radii so the analytic shape matches the tessellated contour exactly.
		_pureRoundRect = wasEmpty
			? new RoundRectangle { Rect = rect, TopLeft = topLeft, TopRight = topRight, BottomRight = bottomRight, BottomLeft = bottomLeft }
			: null;

		static void Clamp(ref Vector2 a, ref Vector2 b, float extent, bool isHorizontalPair)
		{
			var sum = isHorizontalPair ? a.X + b.X : a.Y + b.Y;
			if (sum > extent && sum > 0)
			{
				var scale = extent / sum;
				if (isHorizontalPair) { a.X *= scale; b.X *= scale; }
				else { a.Y *= scale; b.Y *= scale; }
			}
		}
	}

	public void AddEllipse(Vector2 center, float radiusX, float radiusY)
	{
		_pureRoundRect = null;
		FlushContour(closed: false);
		_start = new Vector2(center.X + radiusX, center.Y);
		_segments = RentSegments();

		// Four cubic quarter-arcs, clockwise, via the kappa approximation.
		var kx = radiusX * Kappa;
		var ky = radiusY * Kappa;
		var right = new Vector2(center.X + radiusX, center.Y);
		var bottom = new Vector2(center.X, center.Y + radiusY);
		var left = new Vector2(center.X - radiusX, center.Y);
		var top = new Vector2(center.X, center.Y - radiusY);

		_segments.Add(ManagedPathSegment.Cubic(new Vector2(right.X, center.Y + ky), new Vector2(center.X + kx, bottom.Y), bottom));
		_segments.Add(ManagedPathSegment.Cubic(new Vector2(center.X - kx, bottom.Y), new Vector2(left.X, center.Y + ky), left));
		_segments.Add(ManagedPathSegment.Cubic(new Vector2(left.X, center.Y - ky), new Vector2(center.X - kx, top.Y), top));
		_segments.Add(ManagedPathSegment.Cubic(new Vector2(center.X + kx, top.Y), new Vector2(right.X, center.Y - ky), right));

		FlushContour(closed: true);
	}

	public void AddGeometry(IGeometry geometry)
	{
		if (geometry is not ManagedGeometry managed)
		{
			throw new NotSupportedException($"ManagedPathBuilder can only append a {nameof(ManagedGeometry)}.");
		}

		var wasEmpty = IsEmpty;
		FlushContour(closed: false);
		foreach (var contour in managed.Contours)
		{
			Writer.AddContour(contour.Start, contour.Segments, contour.Closed);
		}
		GC.KeepAlive(managed);
		_pureRoundRect = wasEmpty ? managed.SourceRoundRect : null;
	}

	public IGeometry Build()
	{
		FlushContour(closed: false);
		// A rounded rect drawn with explicit verbs (CompositionGeometry.BuildRoundedRectangleGeometry emits
		// MoveTo/LineTo/CubicTo, never AddRoundedRectangle) loses its analytic identity, so TryGetRoundRect
		// returns null and consumers fall back to a flattened path. In the WebGPU backend that means every
		// rounded shape's CLIP becomes a depth-mask path fan — one ApplyDepthClip setup per shape, and a state
		// change between every draw, which also prevents batching. Recover the shape from its geometry.
		_pureRoundRect ??= TryInferRoundRect();
		var geometry = _writer is { } writer ? writer.ToGeometry(FillRule, _pureRoundRect) : new ManagedGeometry(null, FillRule, _pureRoundRect);
		_writer = null;
		FillRule = GeometryFillRule.NonZero;
		_pureRoundRect = null;
		return geometry;
	}


	/// <summary>
	/// Recognises a closed contour of axis-aligned line segments tracing a rectangle -- what a plain Rectangle
	/// shape or a rect PathGeometry builds -- so it clips and fills analytically like a rounded rect with zero
	/// radii. Without this every gradient- or image-filled Rectangle went through the arbitrary-path route.
	/// Three lines with the closing edge implicit, or four with the last landing back on the start.
	/// </summary>
	private static RoundRectangle? TryInferRectangle(Vector2 start, ReadOnlySpan<ManagedPathSegment> seg)
	{
		Span<Vector2> pts = stackalloc Vector2[4];
		pts[0] = start;
		for (int i = 0; i < 3; i++)
		{
			if (seg[i].Kind != ManagedSegmentKind.Line) { return null; }
			pts[i + 1] = seg[i].End;
		}
		const float Tol = 0.01f;
		if (seg.Length == 4)
		{
			if (seg[3].Kind != ManagedSegmentKind.Line) { return null; }
			if (MathF.Abs(seg[3].End.X - pts[0].X) > Tol || MathF.Abs(seg[3].End.Y - pts[0].Y) > Tol) { return null; }
		}
		// Consecutive corners share exactly one coordinate, alternating: that is an axis-aligned quadrilateral.
		for (int i = 0; i < 4; i++)
		{
			var a = pts[i]; var b = pts[(i + 1) % 4];
			bool sameX = MathF.Abs(a.X - b.X) <= Tol, sameY = MathF.Abs(a.Y - b.Y) <= Tol;
			if (sameX == sameY) { return null; }
		}
		float l = MathF.Min(MathF.Min(pts[0].X, pts[1].X), MathF.Min(pts[2].X, pts[3].X));
		float r = MathF.Max(MathF.Max(pts[0].X, pts[1].X), MathF.Max(pts[2].X, pts[3].X));
		float tp = MathF.Min(MathF.Min(pts[0].Y, pts[1].Y), MathF.Min(pts[2].Y, pts[3].Y));
		float bt = MathF.Max(MathF.Max(pts[0].Y, pts[1].Y), MathF.Max(pts[2].Y, pts[3].Y));
		if (!(r > l + Tol && bt > tp + Tol)) { return null; }
		return new RoundRectangle { Rect = new Rect(l, tp, r - l, bt - tp) };
	}

	/// <summary>
	/// Recognises the 4-cubic closed contour an ellipse flattens to. An ellipse IS a rounded rectangle whose
	/// radii are its half-extents, so reporting it as one lets clip coverage be computed analytically instead of
	/// through a depth mask. Returns null for anything that is not exactly axis-aligned, so a mis-detection
	/// cannot silently change a shape.
	/// </summary>
	private static RoundRectangle? TryInferEllipse(Vector2 start, ReadOnlySpan<ManagedPathSegment> seg)
	{
		for (int i = 0; i < 4; i++)
		{
			if (seg[i].Kind != ManagedSegmentKind.Cubic) { return null; }
		}

		// The four endpoints must be the axis extremes: each sits at the midpoint of one bounding-box edge.
		Span<Vector2> pts = stackalloc Vector2[4] { start, seg[0].End, seg[1].End, seg[2].End };
		if (MathF.Abs(seg[3].End.X - start.X) > 0.01f || MathF.Abs(seg[3].End.Y - start.Y) > 0.01f) { return null; }

		float minX = float.MaxValue, minY = float.MaxValue, maxX = float.MinValue, maxY = float.MinValue;
		for (int i = 0; i < 4; i++)
		{
			minX = MathF.Min(minX, pts[i].X); maxX = MathF.Max(maxX, pts[i].X);
			minY = MathF.Min(minY, pts[i].Y); maxY = MathF.Max(maxY, pts[i].Y);
		}
		var w = maxX - minX; var h = maxY - minY;
		if (w <= 0.02f || h <= 0.02f) { return null; }
		var cx = minX + w * 0.5f; var cy = minY + h * 0.5f;
		var tol = 0.01f * MathF.Max(w, h);

		// Each endpoint is either (cx, top/bottom) or (left/right, cy), and all four must be distinct extremes.
		int onVertical = 0, onHorizontal = 0;
		for (int i = 0; i < 4; i++)
		{
			var p = pts[i];
			if (MathF.Abs(p.X - cx) <= tol && (MathF.Abs(p.Y - minY) <= tol || MathF.Abs(p.Y - maxY) <= tol)) { onVertical++; }
			else if (MathF.Abs(p.Y - cy) <= tol && (MathF.Abs(p.X - minX) <= tol || MathF.Abs(p.X - maxX) <= tol)) { onHorizontal++; }
			else { return null; }
		}
		if (onVertical != 2 || onHorizontal != 2) { return null; }

		// Control points must stay inside the bounding box, or the curve bulges beyond the ellipse.
		for (int i = 0; i < 4; i++)
		{
			if (seg[i].C1.X < minX - tol || seg[i].C1.X > maxX + tol
				|| seg[i].C1.Y < minY - tol || seg[i].C1.Y > maxY + tol
				|| seg[i].C2.X < minX - tol || seg[i].C2.X > maxX + tol
				|| seg[i].C2.Y < minY - tol || seg[i].C2.Y > maxY + tol)
			{
				return null;
			}
		}

		var radii = new Vector2(w * 0.5f, h * 0.5f);
		var center = new Vector2(cx, cy);

		// Extremes plus in-box controls are also satisfied by a concave astroid; each quadrant must actually
		// trace the ellipse, or the reported shape clips with a silhouette the path never had.
		for (int i = 0; i < 4; i++)
		{
			if (!IsEllipticalQuadrant(seg[i], pts[i], center, radii))
			{
				return null;
			}
		}

		return new RoundRectangle
		{
			Rect = new Rect(minX, minY, w, h),
			TopLeft = radii,
			TopRight = radii,
			BottomRight = radii,
			BottomLeft = radii,
		};
	}

	/// <summary>
	/// True when a cubic quarter-arc really traces the ellipse of <paramref name="center"/>/<paramref name="radii"/>:
	/// both control points bulge away from the centre (not a scallop), and the curve's midpoint lands on the ellipse.
	/// </summary>
	private static bool IsEllipticalQuadrant(in ManagedPathSegment cubic, Vector2 from, Vector2 center, Vector2 radii)
	{
		if (radii.X <= 0f || radii.Y <= 0f)
		{
			return false;
		}

		var chord = cubic.End - from;
		var inward = Cross(chord, center - from);
		if (Cross(chord, cubic.C1 - from) * inward > 0f || Cross(chord, cubic.C2 - from) * inward > 0f)
		{
			return false;
		}

		var mid = ManagedGeometry.EvaluateCubic(from, cubic.C1, cubic.C2, cubic.End, 0.5f);
		var u = (mid.X - center.X) / radii.X;
		var v = (mid.Y - center.Y) / radii.Y;
		return MathF.Abs(MathF.Sqrt(u * u + v * v) - 1f) <= 0.02f;

		static float Cross(Vector2 a, Vector2 b) => a.X * b.Y - a.Y * b.X;
	}

	/// <summary>
	/// Recognises a single closed contour that is exactly an axis-aligned rounded rectangle: the canonical
	/// 8-segment Line/Cubic alternation (top edge, TR corner, right edge, BR corner, ...). Returns null for
	/// anything else, so a mis-detection cannot silently change a shape.
	/// </summary>
	private RoundRectangle? TryInferRoundRect()
	{
		if (_writer is not { ContourCount: 1 } writer) { return null; }
		writer.GetContour(0, out var start, out var contourSegments, out var closed);
		Span<ManagedPathSegment> rotated = stackalloc ManagedPathSegment[8];
		scoped ReadOnlySpan<ManagedPathSegment> seg = contourSegments;
		if (closed && seg.Length is 3 or 4 && seg[0].Kind == ManagedSegmentKind.Line) { return TryInferRectangle(start, seg); }
		if (closed && seg.Length == 4) { return TryInferEllipse(start, seg); }
		if (!closed || seg.Length != 8) { return null; }
		if (seg[0].Kind == ManagedSegmentKind.Cubic)
		{
			// Started at the top-left arc (WinUI's dash origin): read it as the arc-last form.
			start = seg[0].End;
			seg[1..].CopyTo(rotated);
			rotated[7] = seg[0];
			seg = rotated;
		}

		for (int i = 0; i < 8; i++)
		{
			var expected = (i % 2 == 0) ? ManagedSegmentKind.Line : ManagedSegmentKind.Cubic;
			if (seg[i].Kind != expected) { return null; }
		}

		const float Tol = 0.01f;
		float t = start.Y;
		float r = seg[1].End.X;
		float b = seg[3].End.Y;
		float l = seg[5].End.X;
		if (!(r > l + Tol && b > t + Tol)) { return null; }

		// Edges must be axis-aligned and sit on the rectangle's sides.
		if (MathF.Abs(seg[0].End.Y - t) > Tol) { return null; }          // top edge horizontal
		if (MathF.Abs(seg[2].End.X - r) > Tol) { return null; }          // right edge vertical
		if (MathF.Abs(seg[4].End.Y - b) > Tol) { return null; }          // bottom edge horizontal
		if (MathF.Abs(seg[6].End.X - l) > Tol) { return null; }          // left edge vertical
		if (MathF.Abs(seg[7].End.X - start.X) > Tol || MathF.Abs(seg[7].End.Y - start.Y) > Tol) { return null; }

		var topRight = new Vector2(r - seg[0].End.X, seg[1].End.Y - t);
		var bottomRight = new Vector2(r - seg[3].End.X, b - seg[2].End.Y);
		var bottomLeft = new Vector2(seg[4].End.X - l, b - seg[5].End.Y);
		var topLeft = new Vector2(start.X - l, seg[6].End.Y - t);
		if (topLeft.X < -Tol || topLeft.Y < -Tol || topRight.X < -Tol || topRight.Y < -Tol
			|| bottomRight.X < -Tol || bottomRight.Y < -Tol || bottomLeft.X < -Tol || bottomLeft.Y < -Tol)
		{
			return null;
		}

		// Every corner must be a real outward arc. A box test alone also accepts an inward scallop (a "ticket"
		// corner), which would then clip as if it were convex.
		if (!IsCornerArc(seg[1], seg[0].End, new Vector2(r, t), new Vector2(r - topRight.X, t + topRight.Y), topRight)
			|| !IsCornerArc(seg[3], seg[2].End, new Vector2(r, b), new Vector2(r - bottomRight.X, b - bottomRight.Y), bottomRight)
			|| !IsCornerArc(seg[5], seg[4].End, new Vector2(l, b), new Vector2(l + bottomLeft.X, b - bottomLeft.Y), bottomLeft)
			|| !IsCornerArc(seg[7], seg[6].End, new Vector2(l, t), new Vector2(l + topLeft.X, t + topLeft.Y), topLeft))
		{
			return null;
		}

		return new RoundRectangle
		{
			Rect = new Rect(l, t, r - l, b - t),
			TopLeft = topLeft,
			TopRight = topRight,
			BottomRight = bottomRight,
			BottomLeft = bottomLeft,
		};

		static bool IsCornerArc(in ManagedPathSegment cubic, Vector2 from, Vector2 corner, Vector2 center, Vector2 radii)
		{
			float minX = MathF.Min(MathF.Min(from.X, cubic.End.X), corner.X) - 0.01f;
			float maxX = MathF.Max(MathF.Max(from.X, cubic.End.X), corner.X) + 0.01f;
			float minY = MathF.Min(MathF.Min(from.Y, cubic.End.Y), corner.Y) - 0.01f;
			float maxY = MathF.Max(MathF.Max(from.Y, cubic.End.Y), corner.Y) + 0.01f;
			if (cubic.C1.X < minX || cubic.C1.X > maxX || cubic.C1.Y < minY || cubic.C1.Y > maxY
				|| cubic.C2.X < minX || cubic.C2.X > maxX || cubic.C2.Y < minY || cubic.C2.Y > maxY)
			{
				return false;
			}

			// A degenerate (zero-radius) corner has no arc to verify; the box test already pinned it to the corner.
			return radii.X <= 0.01f || radii.Y <= 0.01f || IsEllipticalQuadrant(cubic, from, center, radii);
		}
	}

	private void EnsureContour()
	{
		if (_segments is null || _closedPending)
		{
			// A drawing verb after Close (or with no prior MoveTo) starts a fresh contour at the current point.
			_start = _current;
			_segments = RentSegments();
			_closedPending = false;
		}
	}

	private void FlushContour(bool closed)
	{
		if (_segments is { } segments)
		{
			if (segments.Count > 0)
			{
				Writer.AddContour(_start, CollectionsMarshal.AsSpan(segments), closed);
			}

			segments.Clear();
			t_spareSegments = segments;
		}

		_segments = null;
	}

	// A contour's segments are copied out when it ends, so its growing list is lent to the next contour built.
	[ThreadStatic]
	private static List<ManagedPathSegment>? t_spareSegments;

	private static List<ManagedPathSegment> RentSegments()
	{
		var segments = t_spareSegments ?? new List<ManagedPathSegment>();
		t_spareSegments = null;
		return segments;
	}

	/// <summary>Appends one quarter-ellipse corner (kappa cubic) from <paramref name="from"/> to
	/// <paramref name="to"/>, curving toward the rectangle's <paramref name="corner"/>.</summary>
	private void AppendCornerArc(Vector2 from, Vector2 to, Vector2 corner)
	{
		if ((to - from).LengthSquared() < 1e-6f)
		{
			// Zero-radius corner: sharp vertex at the rectangle corner.
			_segments!.Add(ManagedPathSegment.Line(corner));
			return;
		}

		// Pull each endpoint toward the corner by kappa (endpoint tangents are axis-aligned here).
		var c1 = from + (corner - from) * Kappa;
		var c2 = to + (corner - to) * Kappa;
		_segments!.Add(ManagedPathSegment.Cubic(c1, c2, to));
	}

	/// <summary>Converts an SVG endpoint-parameterized arc into cubic segments and appends them.</summary>
	private void AppendSvgArc(Vector2 p0, Vector2 p1, float rx, float ry, float phi, bool largeArc, bool sweep)
	{
		rx = MathF.Abs(rx);
		ry = MathF.Abs(ry);
		if (rx < 1e-6f || ry < 1e-6f || p0 == p1)
		{
			_segments!.Add(ManagedPathSegment.Line(p1));
			return;
		}

		var cosPhi = MathF.Cos(phi);
		var sinPhi = MathF.Sin(phi);

		// Step 1: transform to the ellipse's coordinate frame.
		var dx = (p0.X - p1.X) / 2f;
		var dy = (p0.Y - p1.Y) / 2f;
		var x1p = cosPhi * dx + sinPhi * dy;
		var y1p = -sinPhi * dx + cosPhi * dy;

		// Step 2: correct out-of-range radii.
		var lambda = (x1p * x1p) / (rx * rx) + (y1p * y1p) / (ry * ry);
		if (lambda > 1)
		{
			var s = MathF.Sqrt(lambda);
			rx *= s;
			ry *= s;
		}

		// Step 3: compute the transformed centre.
		var num = rx * rx * ry * ry - rx * rx * y1p * y1p - ry * ry * x1p * x1p;
		num = MathF.Max(0, num);
		var denom = rx * rx * y1p * y1p + ry * ry * x1p * x1p;
		var coef = (largeArc != sweep ? 1f : -1f) * MathF.Sqrt(denom <= 0 ? 0 : num / denom);
		var cxp = coef * (rx * y1p / ry);
		var cyp = coef * -(ry * x1p / rx);

		// Step 4: back to user space and compute start/sweep angles.
		var cx = cosPhi * cxp - sinPhi * cyp + (p0.X + p1.X) / 2f;
		var cy = sinPhi * cxp + cosPhi * cyp + (p0.Y + p1.Y) / 2f;

		var theta1 = Angle(1, 0, (x1p - cxp) / rx, (y1p - cyp) / ry);
		var dTheta = Angle((x1p - cxp) / rx, (y1p - cyp) / ry, (-x1p - cxp) / rx, (-y1p - cyp) / ry);
		if (!sweep && dTheta > 0)
		{
			dTheta -= 2 * MathF.PI;
		}
		else if (sweep && dTheta < 0)
		{
			dTheta += 2 * MathF.PI;
		}

		var segments = Math.Max(1, (int)MathF.Ceiling(MathF.Abs(dTheta) / (MathF.PI / 2f)));
		var delta = dTheta / segments;
		var alpha = (4f / 3f) * MathF.Tan(delta / 4f);
		var theta = theta1;

		for (var i = 0; i < segments; i++)
		{
			var thetaNext = theta + delta;
			var e1 = EllipsePoint(cx, cy, rx, ry, cosPhi, sinPhi, theta);
			var e2 = EllipsePoint(cx, cy, rx, ry, cosPhi, sinPhi, thetaNext);
			var d1 = EllipseDerivative(rx, ry, cosPhi, sinPhi, theta);
			var d2 = EllipseDerivative(rx, ry, cosPhi, sinPhi, thetaNext);
			_segments!.Add(ManagedPathSegment.Cubic(e1 + alpha * d1, e2 - alpha * d2, e2));
			theta = thetaNext;
		}
	}

	private static Vector2 EllipsePoint(float cx, float cy, float rx, float ry, float cosPhi, float sinPhi, float t)
	{
		var x = rx * MathF.Cos(t);
		var y = ry * MathF.Sin(t);
		return new Vector2(cx + cosPhi * x - sinPhi * y, cy + sinPhi * x + cosPhi * y);
	}

	private static Vector2 EllipseDerivative(float rx, float ry, float cosPhi, float sinPhi, float t)
	{
		var dx = -rx * MathF.Sin(t);
		var dy = ry * MathF.Cos(t);
		return new Vector2(cosPhi * dx - sinPhi * dy, sinPhi * dx + cosPhi * dy);
	}

	private static float Angle(float ux, float uy, float vx, float vy)
	{
		var dot = ux * vx + uy * vy;
		var len = MathF.Sqrt((ux * ux + uy * uy) * (vx * vx + vy * vy));
		var ang = MathF.Acos(Math.Clamp(len <= 0 ? 1 : dot / len, -1f, 1f));
		return (ux * vy - uy * vx) < 0 ? -ang : ang;
	}
}
