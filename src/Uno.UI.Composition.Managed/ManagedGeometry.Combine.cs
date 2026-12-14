#nullable enable

using System;
using System.Collections.Generic;
using System.Numerics;
using Windows.Foundation;

namespace Uno.UI.Composition.Drawing;

/// <summary>
/// Boolean combination for <see cref="ManagedGeometry"/> (union / intersect / difference / xor). Both
/// operands are flattened to closed polygons on a fine snap grid; the general case finds the result's boundary
/// edges (see ManagedGeometry.Overlay.cs), which are walked back into closed contours. Curves become polylines,
/// so the result matches the rendered combination within flattening tolerance.
/// </summary>
internal sealed partial class ManagedGeometry
{
	private const float SnapScale = 256f;

	public IGeometry Combine(IGeometry other, GeometryCombineMode mode) => Combine(other, mode, 1f);

	public IGeometry Combine(IGeometry other, GeometryCombineMode mode, float scale)
	{
		if (other is not ManagedGeometry b)
		{
			throw new NotSupportedException($"{nameof(ManagedGeometry)}.Combine requires a {nameof(ManagedGeometry)} operand.");
		}

		// Fast paths for axis-aligned rectangles — the overwhelmingly common clip case (layout/border clips
		// intersected down the visual tree). Avoids flattening + the general overlay, which otherwise
		// dominates rendering when the managed geometry engine is used.
		var aIsRect = TryGetAxisAlignedRectangle(out var al, out var at, out var ar, out var ab);
		var bIsRect = b.TryGetAxisAlignedRectangle(out var bl, out var bt, out var br, out var bb);

		if (aIsRect && bIsRect)
		{
			switch (mode)
			{
				case GeometryCombineMode.Intersect:
					{
						var l = MathF.Max(al, bl);
						var t = MathF.Max(at, bt);
						var r = MathF.Min(ar, br);
						var bo = MathF.Min(ab, bb);
						return r <= l || bo <= t
							? new ManagedGeometry(Array.Empty<ManagedContour>(), GeometryFillRule.NonZero)
							: RectGeometry(l, t, r, bo);
					}
				case GeometryCombineMode.Union:
					// A union of two rectangles is itself a rectangle only when one contains the other; otherwise
					// fall through to the general path.
					if (al <= bl && at <= bt && ar >= br && ab >= bb)
					{
						return RectGeometry(al, at, ar, ab);
					}
					if (bl <= al && bt <= at && br >= ar && bb >= ab)
					{
						return RectGeometry(bl, bt, br, bb);
					}
					break;
					// Difference / Xor of rectangles is generally not a rectangle — use the general path.
			}
		}

		// Answers the bounds settle without any edge work: shadow silhouettes clip content that mostly sits wholly
		// inside its clip or wholly apart from what it is combined with. Sharing an operand is safe, as in Transform.
		if (TryCombineByBounds(b, mode, aIsRect ? new Rect(al, at, ar - al, ab - at) : default(Rect?), bIsRect ? new Rect(bl, bt, br - bl, bb - bt) : default(Rect?)) is { } settled)
		{
			return settled;
		}

		if (mode == GeometryCombineMode.Intersect && (aIsRect || bIsRect))
		{
			// Intersecting an arbitrary geometry with a rectangle (e.g. a rounded-corner border clip, or content,
			// clipped by a layout rect) is O(n) Sutherland–Hodgman clipping — no all-pairs edge intersection.
			return aIsRect ? ClipToRect(b, al, at, ar, ab, scale) : ClipToRect(this, bl, bt, br, bb, scale);
		}

		var a = this;
		var polysA = a.FlattenClosedPolygons(scale);
		var polysB = b.FlattenClosedPolygons(scale);

		if (polysA.Length == 0)
		{
			// A is empty: Union/Xor with B is B; Intersect and Difference (A minus B, A empty) are both empty.
			return mode is GeometryCombineMode.Intersect or GeometryCombineMode.Difference
				? new ManagedGeometry(Array.Empty<ManagedContour>(), GeometryFillRule.NonZero)
				: b.AsSameRuleCopy(polysB);
		}

		if (polysB.Length == 0)
		{
			// B is empty: Intersect is empty; Union/Xor/Difference (A minus nothing) are all A.
			return mode is GeometryCombineMode.Intersect
				? new ManagedGeometry(Array.Empty<ManagedContour>(), GeometryFillRule.NonZero)
				: a.AsSameRuleCopy(polysA);
		}

		var scratch = OverlayScratch.Rent();
		try
		{
			var outlines = t_outlines ??= new List<Vector2[]>();
			outlines.Clear();
			var result = new ManagedGeometry(Reassemble(scratch, Overlay(scratch, polysA, a.FillRule, polysB, b.FillRule, mode), outlines), GeometryFillRule.NonZero);
			// The result is already a polygon on the snap grid, so it carries its own flattening: a silhouette
			// unioned shape by shape is then never flattened again as the next union's operand. Both caches are
			// read-only once set, so they share one array.
			var flattened = new FlattenedAt<Vector2[][]>(scale, outlines.ToArray());
			outlines.Clear();
			result._flattenedOutlines = flattened;
			result._flattenedSnapped = flattened;
			return result;
		}
		finally
		{
			scratch.Return();
		}
	}

	private IGeometry? TryCombineByBounds(ManagedGeometry b, GeometryCombineMode mode, Rect? aRect, Rect? bRect)
	{
		if (IsEmpty || b.IsEmpty)
		{
			return null;
		}

		var (aBounds, bBounds) = (Bounds, b.Bounds);
		if (aBounds.Right <= bBounds.Left || bBounds.Right <= aBounds.Left || aBounds.Bottom <= bBounds.Top || bBounds.Bottom <= aBounds.Top)
		{
			switch (mode)
			{
				case GeometryCombineMode.Intersect:
					return new ManagedGeometry(Array.Empty<ManagedContour>(), GeometryFillRule.NonZero);
				case GeometryCombineMode.Difference:
					return this;
				default:
					// A closed contour adds no winding outside its bounds, so apart they fill exactly what each did alone.
					// Operands that only touch stay with the general path, which merges the shared edge instead of
					// leaving two antialiased edges meeting there.
					var apart = aBounds.Right < bBounds.Left || bBounds.Right < aBounds.Left || aBounds.Bottom < bBounds.Top || bBounds.Bottom < aBounds.Top;
					if (!apart || FillRule != b.FillRule)
					{
						return null;
					}
					var contours = new ManagedContour[Contours.Count + b.Contours.Count];
					for (var i = 0; i < Contours.Count; i++)
					{
						contours[i] = Contours[i];
					}
					for (var i = 0; i < b.Contours.Count; i++)
					{
						contours[Contours.Count + i] = b.Contours[i];
					}
					return new ManagedGeometry(contours, FillRule);
			}
		}

		if (bRect is { } br && Contains(br, aBounds))
		{
			return mode switch
			{
				GeometryCombineMode.Intersect => this,
				GeometryCombineMode.Difference => new ManagedGeometry(Array.Empty<ManagedContour>(), GeometryFillRule.NonZero),
				GeometryCombineMode.Union => b,
				_ => null,
			};
		}

		if (aRect is { } ar && Contains(ar, bBounds))
		{
			return mode switch
			{
				GeometryCombineMode.Intersect => b,
				GeometryCombineMode.Union => this,
				_ => null,
			};
		}

		return null;

		static bool Contains(Rect outer, Rect inner)
			=> inner.Left >= outer.Left && inner.Top >= outer.Top && inner.Right <= outer.Right && inner.Bottom <= outer.Bottom;
	}

	/// <summary>
	/// True when the geometry is a single closed, axis-aligned rectangle (all edges horizontal/vertical), returning
	/// its extents. Used to short-circuit <see cref="Combine"/> for the common rectangular-clip case.
	/// </summary>
	private bool TryGetAxisAlignedRectangle(out float left, out float top, out float right, out float bottom)
	{
		left = top = right = bottom = 0;

		if (Contours.Count != 1)
		{
			return false;
		}

		var contour = Contours[0];
		Span<Vector2> pts = stackalloc Vector2[5];
		var count = 0;
		pts[count++] = contour.Start;
		foreach (var seg in contour.Segments)
		{
			if (seg.Kind != ManagedSegmentKind.Line || count >= 5)
			{
				return false;
			}
			pts[count++] = seg.End;
		}

		// Drop the explicit closing point if it repeats the start.
		if (count >= 2 && pts[count - 1] == pts[0])
		{
			count--;
		}

		if (count != 4)
		{
			return false;
		}

		float minX = pts[0].X, maxX = pts[0].X, minY = pts[0].Y, maxY = pts[0].Y;
		for (var i = 1; i < 4; i++)
		{
			minX = MathF.Min(minX, pts[i].X);
			maxX = MathF.Max(maxX, pts[i].X);
			minY = MathF.Min(minY, pts[i].Y);
			maxY = MathF.Max(maxY, pts[i].Y);
		}

		if (maxX <= minX || maxY <= minY)
		{
			return false; // degenerate
		}

		for (var i = 0; i < 4; i++)
		{
			var p = pts[i];
			var q = pts[(i + 1) % 4];
			// Each edge must be axis-aligned, and each corner must sit on the bounding box.
			if ((p.X != q.X && p.Y != q.Y) ||
				(p.X != minX && p.X != maxX) ||
				(p.Y != minY && p.Y != maxY))
			{
				return false;
			}
		}

		left = minX;
		top = minY;
		right = maxX;
		bottom = maxY;
		return true;
	}

	private static ManagedGeometry RectGeometry(float left, float top, float right, float bottom)
	{
		var topLeft = new Vector2(left, top);
		var segments = new[]
		{
			ManagedPathSegment.Line(new Vector2(right, top)),
			ManagedPathSegment.Line(new Vector2(right, bottom)),
			ManagedPathSegment.Line(new Vector2(left, bottom)),
			ManagedPathSegment.Line(topLeft),
		};
		return new ManagedGeometry(new[] { new ManagedContour(topLeft, segments, closed: true) }, GeometryFillRule.NonZero);
	}

	/// <summary>
	/// Intersects a geometry with an axis-aligned rectangle via Sutherland–Hodgman clipping (O(n) per contour),
	/// avoiding the general boolean's O(edgesA*edgesB) edge splitting. Each contour is clipped independently.
	/// </summary>
	private static ManagedGeometry ClipToRect(ManagedGeometry g, float left, float top, float right, float bottom, float scale)
	{
		var polys = g.FlattenClosedPolygons(scale);
		var contours = new List<ManagedContour>(polys.Length);
		foreach (var poly in polys)
		{
			// FlattenClosedPolygons may repeat the start as the last point; clip on the distinct ring.
			var length = poly.Length;
			if (length >= 2 && poly[length - 1] == poly[0])
			{
				length--;
			}

			var clipped = ClipRingToRect(poly, length, left, top, right, bottom);
			if (clipped.Count >= 3)
			{
				var segments = new ManagedPathSegment[clipped.Count];
				for (var i = 1; i < clipped.Count; i++)
				{
					segments[i - 1] = ManagedPathSegment.Line(clipped[i]);
				}
				segments[clipped.Count - 1] = ManagedPathSegment.Line(clipped[0]);
				contours.Add(new ManagedContour(clipped[0], segments, closed: true));
			}
		}

		return new ManagedGeometry(contours, g.FillRule);
	}

	private enum RectEdge
	{
		Left,
		Right,
		Top,
		Bottom,
	}

	private static bool Inside(Vector2 p, RectEdge edge, float v) => edge switch
	{
		RectEdge.Left => p.X >= v,
		RectEdge.Right => p.X <= v,
		RectEdge.Top => p.Y >= v,
		_ => p.Y <= v,
	};

	private static Vector2 IntersectRectEdge(Vector2 a, Vector2 b, RectEdge edge, float v)
	{
		// The caller only intersects a segment that straddles the edge, so the divisor is never zero.
		if (edge is RectEdge.Left or RectEdge.Right)
		{
			var t = (v - a.X) / (b.X - a.X);
			return new Vector2(v, a.Y + t * (b.Y - a.Y));
		}

		var ty = (v - a.Y) / (b.Y - a.Y);
		return new Vector2(a.X + ty * (b.X - a.X), v);
	}

	[ThreadStatic]
	private static List<Vector2>? t_clipA, t_clipB;

	// The clipped ring, in one of the thread's two scratch lists: read it before the next clip on this thread.
	private static List<Vector2> ClipRingToRect(Vector2[] ring, int length, float left, float top, float right, float bottom)
	{
		var a = t_clipA ??= new List<Vector2>();
		var b = t_clipB ??= new List<Vector2>();
		a.Clear();
		for (var i = 0; i < length; i++)
		{
			a.Add(ring[i]);
		}

		ClipHalfPlane(a, b, RectEdge.Left, left);
		ClipHalfPlane(b, a, RectEdge.Right, right);
		ClipHalfPlane(a, b, RectEdge.Top, top);
		ClipHalfPlane(b, a, RectEdge.Bottom, bottom);
		return a;
	}

	private static void ClipHalfPlane(List<Vector2> input, List<Vector2> output, RectEdge edge, float v)
	{
		output.Clear();
		if (input.Count == 0)
		{
			return;
		}

		var prev = input[input.Count - 1];
		var prevIn = Inside(prev, edge, v);
		foreach (var cur in input)
		{
			var curIn = Inside(cur, edge, v);
			if (curIn)
			{
				if (!prevIn)
				{
					output.Add(IntersectRectEdge(prev, cur, edge, v));
				}
				output.Add(cur);
			}
			else if (prevIn)
			{
				output.Add(IntersectRectEdge(prev, cur, edge, v));
			}

			prev = cur;
			prevIn = curIn;
		}
	}

	// Keeps the source's fill rule: this is a copy of one operand, not a boolean result, so re-ruling it as
	// NonZero would fill the holes of an EvenOdd shape (every rounded border ring is one).
	private ManagedGeometry AsSameRuleCopy(Vector2[][] polygons)
	{
		var contours = new List<ManagedContour>(polygons.Length);
		foreach (var poly in polygons)
		{
			if (poly.Length < 2)
			{
				continue;
			}

			var segments = new ManagedPathSegment[poly.Length - 1];
			for (var i = 1; i < poly.Length; i++)
			{
				segments[i - 1] = ManagedPathSegment.Line(poly[i]);
			}

			contours.Add(new ManagedContour(poly[0], segments, closed: true));
		}

		return new ManagedGeometry(contours, FillRule);
	}

	// Snapped-polygon flattening, cached: the geometry is immutable and Combine flattens both operands on
	// every call (borders/clips combine repeatedly per render pass). Never written once cached.
	private FlattenedAt<Vector2[][]>? _flattenedSnapped;

	private Vector2[][] FlattenClosedPolygons(float scale)
	{
		if (_flattenedSnapped is { } cached && cached.Scale == scale)
		{
			return cached.Value;
		}

		var result = t_polygons ??= new List<Vector2[]>();
		result.Clear();
		var pts = t_snapped ??= new List<Vector2>();
		// Flattened straight into the scratch rather than through GetFlattenedClosedOutlines, whose cached arrays an
		// operand that only lives for one combine would never read again.
		var flat = t_flat ??= new List<Vector2>();
		for (var ci = 0; ci < Contours.Count; ci++)
		{
			var contour = Contours[ci];
			if (contour.Segments.Length == 0)
			{
				continue;
			}

			flat.Clear();
			flat.Add(contour.Start);
			FlattenInto(contour, includeImplicitClose: true, flat, scale);
			pts.Clear();
			foreach (var p in flat)
			{
				var s = Snap(p);
				if (pts.Count == 0 || pts[^1] != s)
				{
					pts.Add(s);
				}
			}

			if (pts.Count >= 3)
			{
				result.Add(pts.ToArray());
			}
		}

		var polygons = result.ToArray();
		result.Clear();
		_flattenedSnapped = new FlattenedAt<Vector2[][]>(scale, polygons);
		return polygons;
	}

	[ThreadStatic]
	private static List<Vector2>? t_snapped, t_flat;

	[ThreadStatic]
	private static List<Vector2[]>? t_polygons, t_outlines;

	private static Vector2 Snap(Vector2 p)
		=> new(MathF.Round(p.X * SnapScale) / SnapScale, MathF.Round(p.Y * SnapScale) / SnapScale);

	/// <summary>Walks kept directed edges back into closed contours, matching endpoints by snapped key.</summary>
	private static List<ManagedContour> Reassemble(OverlayScratch s, List<(Vector2 A, Vector2 B)> edges, List<Vector2[]> outlines)
	{
		var bySource = s.BySource;
		var used = s.Used(edges.Count);
		for (var i = 0; i < edges.Count; i++)
		{
			if (edges[i].A == edges[i].B)
			{
				used[i] = true;
				continue;
			}

			var key = Key(edges[i].A);
			if (!bySource.TryGetValue(key, out var list))
			{
				bySource[key] = list = s.SourceList();
			}

			list.Add(i);
		}

		var contours = new List<ManagedContour>();
		for (var start = 0; start < edges.Count; start++)
		{
			if (used[start])
			{
				continue;
			}

			var loop = s.Loop;
			loop.Clear();
			loop.Add(edges[start].A);
			var current = start;
			var guard = 0;
			while (current >= 0 && !used[current] && guard++ < edges.Count + 2)
			{
				used[current] = true;
				var end = edges[current].B;
				loop.Add(end);
				current = TakeNext(bySource, used, Key(end));
			}

			if (loop.Count >= 3)
			{
				var segments = new ManagedPathSegment[loop.Count - 1];
				for (var i = 1; i < loop.Count; i++)
				{
					segments[i - 1] = ManagedPathSegment.Line(loop[i]);
				}

				contours.Add(new ManagedContour(loop[0], segments, closed: true));
				var outline = new Vector2[loop[^1] == loop[0] ? loop.Count : loop.Count + 1];
				loop.CopyTo(outline);
				outline[^1] = loop[0];
				outlines.Add(outline);
			}
		}

		return contours;
	}

	private static int TakeNext(Dictionary<(int, int), List<int>> bySource, bool[] used, (int, int) key)
	{
		if (bySource.TryGetValue(key, out var list))
		{
			foreach (var idx in list)
			{
				if (!used[idx])
				{
					return idx;
				}
			}
		}

		return -1;
	}

	private static (int, int) Key(Vector2 p) => ((int)MathF.Round(p.X * SnapScale), (int)MathF.Round(p.Y * SnapScale));
}
