#nullable enable

using System;
using System.Collections.Generic;
using System.Numerics;

namespace Uno.UI.Composition.Drawing;

/// <summary>
/// The general boolean of <see cref="Combine(IGeometry, GeometryCombineMode, float)"/>, on integer snap-grid
/// coordinates so every geometric decision is exact. The operands' edges are snap rounded (each operand against
/// itself too, since a stroke outline overlaps itself), which leaves edges that only meet at shared ends. An edge is
/// then on the result's boundary when the result fills one side of it and not the other.
/// </summary>
internal sealed partial class ManagedGeometry
{
	private readonly record struct GridPoint(long X, long Y)
	{
		public static GridPoint From(Vector2 p) => new((long)MathF.Round(p.X * SnapScale), (long)MathF.Round(p.Y * SnapScale));

		public Vector2 ToVector() => new(X / SnapScale, Y / SnapScale);
	}

	private readonly record struct GridEdge(GridPoint A, GridPoint B, bool InB);

	/// <summary>
	/// The boundary of `polysA` combined with `polysB`, as directed edges with the fill on their left. The list is the
	/// thread's scratch: read it before the next combine on this thread.
	/// </summary>
	private static List<(Vector2 A, Vector2 B)> Overlay(OverlayScratch s, Vector2[][] polysA, GeometryFillRule ruleA, Vector2[][] polysB, GeometryFillRule ruleB, GeometryCombineMode mode)
	{
		var edges = s.Edges;
		AddEdges(edges, polysA, inB: false);
		AddEdges(edges, polysB, inB: true);
		edges = SnapRound(s, edges);
		while (SplitAtVertices(s, ref edges))
		{
		}

		// Edges the operands share (or an operand repeats) are identical once rounded: classify each such group once.
		var groupByEnds = s.GroupByEnds;
		var groupOf = s.GroupOf(edges.Count);
		var groupCount = 0;
		for (var i = 0; i < edges.Count; i++)
		{
			var (a, b, _) = edges[i];
			var ends = Compare(a, b) <= 0 ? (a, b) : (b, a);
			if (!groupByEnds.TryGetValue(ends, out var group))
			{
				groupByEnds[ends] = group = groupCount++;
				s.Group(group).Clear();
			}

			groupOf[i] = group;
			s.Group(group).Add(i);
		}

		EdgeBands? rowsByY = null, rowsByX = null;
		var boundary = s.Boundary;
		for (var g = 0; g < groupCount; g++)
		{
			var members = s.Group(g);
			var (p0, p1, _) = edges[members[0]];
			// Cast across the edge, not along it: along +X for a steep edge, along +Y for a flat one.
			var alongX = Math.Abs(p1.Y - p0.Y) >= Math.Abs(p1.X - p0.X);
			var rows = alongX ? rowsByY ??= s.RowsByY.Reset(edges, byY: true, pad: 0) : rowsByX ??= s.RowsByX.Reset(edges, byY: false, pad: 0);
			if (FillsLeft(edges, rows, alongX, groupOf, g, members, p0, p1, mode, ruleA, ruleB) is { } left)
			{
				boundary.Add(left ? (p0.ToVector(), p1.ToVector()) : (p1.ToVector(), p0.ToVector()));
			}
		}

		return boundary;
	}

	private static void AddEdges(List<GridEdge> edges, Vector2[][] polys, bool inB)
	{
		foreach (var poly in polys)
		{
			for (var i = 1; i < poly.Length; i++)
			{
				var (a, b) = (GridPoint.From(poly[i - 1]), GridPoint.From(poly[i]));
				if (a != b)
				{
					edges.Add(new GridEdge(a, b, inB));
				}
			}
		}
	}

	/// <summary>
	/// Snap rounding: every vertex and every crossing makes its grid cell "hot", and each edge is routed through the
	/// centre of every hot cell it passes through. Rounding crossings one at a time instead nudges edges into new
	/// crossings near dense clusters (a stroke outline's stamps) and never settles; after this pass, edges only meet at
	/// shared ends or coincide.
	/// </summary>
	private static List<GridEdge> SnapRound(OverlayScratch s, List<GridEdge> edges)
	{
		var hot = s.Hot;
		foreach (var (a, b, _) in edges)
		{
			hot.Add(a);
			hot.Add(b);
		}

		var crossings = new CrossingVisitor(edges, hot);
		ForEachNearbyPair(s, edges, ref crossings);

		var columns = s.Columns.Reset(edges, byY: false, pad: 1);
		s.BeginPoints(edges.Count);
		foreach (var h in hot)
		{
			foreach (var i in columns.At(h.X))
			{
				var (a, b, _) = edges[i];
				if (h != a && h != b && PassesThrough(a, b, h))
				{
					s.Points(i).Add(h);
				}
			}
		}

		return SplitAt(s, edges);
	}

	private struct CrossingVisitor(List<GridEdge> edges, HashSet<GridPoint> hot) : IPairVisitor
	{
		public void Visit(int i, int j)
		{
			var (a, b, _) = edges[i];
			var (c, d, _) = edges[j];
			if (Math.Sign(Orient(a, b, c)) * Math.Sign(Orient(a, b, d)) < 0 && Math.Sign(Orient(c, d, a)) * Math.Sign(Orient(c, d, b)) < 0)
			{
				hot.Add(Crossing(a, b, c, d));
			}
		}
	}

	// Whether segment (a, b) meets the closed grid cell centred on `h`, exactly: in doubled coordinates the cell's
	// corners are integers, and the segment misses it only when all four lie strictly on one side of its line.
	private static bool PassesThrough(GridPoint a, GridPoint b, GridPoint h)
	{
		var (a2, b2) = (new GridPoint(2 * a.X, 2 * a.Y), new GridPoint(2 * b.X, 2 * b.Y));
		var (left, right, top, bottom) = (2 * h.X - 1, 2 * h.X + 1, 2 * h.Y - 1, 2 * h.Y + 1);
		if (Math.Max(a2.X, b2.X) < left || Math.Min(a2.X, b2.X) > right || Math.Max(a2.Y, b2.Y) < top || Math.Min(a2.Y, b2.Y) > bottom)
		{
			return false;
		}

		var s0 = Math.Sign(Orient(a2, b2, new GridPoint(left, top)));
		var s1 = Math.Sign(Orient(a2, b2, new GridPoint(right, top)));
		var s2 = Math.Sign(Orient(a2, b2, new GridPoint(right, bottom)));
		var s3 = Math.Sign(Orient(a2, b2, new GridPoint(left, bottom)));
		return !((s0 > 0 && s1 > 0 && s2 > 0 && s3 > 0) || (s0 < 0 && s1 < 0 && s2 < 0 && s3 < 0));
	}

	/// <summary>
	/// Splits edges where an end of another lies inside them, which includes coincident edges overlapping only in
	/// part. Adds no new points, so repeating it settles. False when nothing needed splitting.
	/// </summary>
	private static bool SplitAtVertices(OverlayScratch s, ref List<GridEdge> edges)
	{
		s.BeginPoints(edges.Count);
		var inside = new InsideVisitor(s, edges);
		ForEachNearbyPair(s, edges, ref inside);

		if (inside.Any)
		{
			edges = SplitAt(s, edges);
		}

		return inside.Any;
	}

	private struct InsideVisitor(OverlayScratch s, List<GridEdge> edges) : IPairVisitor
	{
		public bool Any;

		public void Visit(int i, int j)
		{
			var (a, b, _) = edges[i];
			var (c, d, _) = edges[j];
			Any |= AddInside(s, i, a, b, c) | AddInside(s, i, a, b, d) | AddInside(s, j, c, d, a) | AddInside(s, j, c, d, b);
		}
	}

	// Records `p` as a split point of edge (a, b) when it lies on the edge, strictly between its ends.
	private static bool AddInside(OverlayScratch s, int edge, GridPoint a, GridPoint b, GridPoint p)
	{
		if (p == a || p == b || Orient(a, b, p) != 0)
		{
			return false;
		}

		var (dx, dy) = (b.X - a.X, b.Y - a.Y);
		var along = (p.X - a.X) * dx + (p.Y - a.Y) * dy;
		if (along <= 0 || along >= dx * dx + dy * dy)
		{
			return false;
		}

		var list = s.Points(edge);
		if (list.Contains(p))
		{
			return false;
		}

		list.Add(p);
		return true;
	}

	// Each edge split at its points, in order along it, into the scratch list `edges` is not.
	private static List<GridEdge> SplitAt(OverlayScratch s, List<GridEdge> edges)
	{
		var result = s.OtherEdges(edges);
		result.Clear();
		var order = s.AlongOrder;
		for (var i = 0; i < edges.Count; i++)
		{
			var (a, b, inB) = edges[i];
			if (!s.HasPoints(i))
			{
				result.Add(edges[i]);
				continue;
			}

			var points = s.Points(i);
			order.Origin = a;
			order.Direction = (b.X - a.X, b.Y - a.Y);
			points.Sort(order);
			var prev = a;
			foreach (var p in points)
			{
				if (p != prev)
				{
					result.Add(new GridEdge(prev, p, inB));
					prev = p;
				}
			}

			if (prev != b)
			{
				result.Add(new GridEdge(prev, b, inB));
			}
		}

		return result;
	}

	private interface IPairVisitor
	{
		void Visit(int i, int j);
	}

	// Calls `visitor` for each pair of edges whose bounding boxes overlap, sweeping in x.
	private static void ForEachNearbyPair<TVisitor>(OverlayScratch s, List<GridEdge> edges, ref TVisitor visitor)
		where TVisitor : struct, IPairVisitor
	{
		var (order, startX) = s.Sweep(edges.Count);
		for (var i = 0; i < edges.Count; i++)
		{
			order[i] = i;
			startX[i] = Math.Min(edges[i].A.X, edges[i].B.X);
		}
		Array.Sort(startX, order, 0, edges.Count);

		for (var oi = 0; oi < edges.Count; oi++)
		{
			var i = order[oi];
			var (a, b, _) = edges[i];
			var maxX = Math.Max(a.X, b.X);
			var minY = Math.Min(a.Y, b.Y);
			var maxY = Math.Max(a.Y, b.Y);
			for (var oj = oi + 1; oj < edges.Count && startX[oj] <= maxX; oj++)
			{
				var j = order[oj];
				var (c, d, _) = edges[j];
				if ((c.Y >= minY || d.Y >= minY) && (c.Y <= maxY || d.Y <= maxY))
				{
					visitor.Visit(i, j);
				}
			}
		}
	}

	// The cross product of (b - a) and (c - a): positive when c is on one side of the line ab, negative on the other.
	private static long Orient(GridPoint a, GridPoint b, GridPoint c)
		=> (b.X - a.X) * (c.Y - a.Y) - (b.Y - a.Y) * (c.X - a.X);

	private static GridPoint Crossing(GridPoint a, GridPoint b, GridPoint c, GridPoint d)
	{
		double rx = b.X - a.X, ry = b.Y - a.Y, sx = d.X - c.X, sy = d.Y - c.Y;
		var t = ((c.X - a.X) * sy - (c.Y - a.Y) * sx) / (rx * sy - ry * sx);
		return new GridPoint((long)Math.Round(a.X + t * rx), (long)Math.Round(a.Y + t * ry));
	}

	private static int Compare(GridPoint p, GridPoint q) => p.X != q.X ? p.X.CompareTo(q.X) : p.Y.CompareTo(q.Y);

	/// <summary>
	/// Whether the result is filled on the left of the directed edge (p0, p1), or null when it is filled on both
	/// sides or neither (the edge isn't on the result's boundary). One ray cast from the edge's midpoint, skipping the
	/// edge's own group, gives each operand's winding on one side; the group's edges give the step to the other.
	/// </summary>
	private static bool? FillsLeft(List<GridEdge> edges, EdgeBands rows, bool alongX, int[] groupOf, int group, List<int> members, GridPoint p0, GridPoint p1, GeometryCombineMode mode, GeometryFillRule ruleA, GeometryFillRule ruleB)
	{
		// Doubled coordinates keep the midpoint on integers.
		var mid = new GridPoint(p0.X + p1.X, p0.Y + p1.Y);

		int windA = 0, windB = 0, crossA = 0, crossB = 0;
		foreach (var i in rows.At(alongX ? (p0.Y + p1.Y) / 2 : (p0.X + p1.X) / 2))
		{
			if (groupOf[i] == group)
			{
				continue;
			}

			var (a, b, inB) = edges[i];
			var step = RayStep(new GridPoint(2 * a.X, 2 * a.Y), new GridPoint(2 * b.X, 2 * b.Y), mid, alongX);
			if (step != 0)
			{
				if (inB)
				{
					windB += step;
					crossB++;
				}
				else
				{
					windA += step;
					crossA++;
				}
			}
		}

		// Those windings hold on the side the ray leaves through; on the other side, the group's own edges add theirs.
		int stepA = 0, stepB = 0, countA = 0, countB = 0;
		foreach (var i in members)
		{
			var (a, b, inB) = edges[i];
			var step = (alongX ? a.Y < b.Y : a.X < b.X) ? 1 : -1;
			if (inB)
			{
				stepB += step;
				countB++;
			}
			else
			{
				stepA += step;
				countA++;
			}
		}

		var raySide = InResult(mode, Fills(ruleA, windA, crossA), Fills(ruleB, windB, crossB));
		var otherSide = InResult(mode, Fills(ruleA, windA + stepA, crossA + countA), Fills(ruleB, windB + stepB, crossB + countB));
		if (raySide == otherSide)
		{
			return null;
		}

		// The ray side is +X (or +Y); it is the edge's left when the left normal (-dy, dx) points that way.
		var raySideIsLeft = alongX ? p1.Y < p0.Y : p1.X > p0.X;
		return raySide == raySideIsLeft;
	}

	// The winding step of edge (a, b) for a ray from `p` along +X (or +Y), half-open at the edge's ends.
	private static int RayStep(GridPoint a, GridPoint b, GridPoint p, bool alongX)
	{
		var (aAcross, bAcross, pAcross) = alongX ? (a.Y, b.Y, p.Y) : (a.X, b.X, p.X);
		if (!((aAcross <= pAcross && bAcross > pAcross) || (bAcross <= pAcross && aAcross > pAcross)))
		{
			return 0;
		}

		// The edge meets the ray's line beyond p when (hit - p) has the sign of the edge's run across the ray.
		var (aAlong, bAlong, pAlong) = alongX ? (a.X, b.X, p.X) : (a.Y, b.Y, p.Y);
		var beyond = (aAlong - pAlong) * (bAcross - aAcross) - (aAcross - pAcross) * (bAlong - aAlong);
		return (bAcross > aAcross ? beyond > 0 : beyond < 0) ? (aAcross <= pAcross ? 1 : -1) : 0;
	}

	private static bool Fills(GeometryFillRule rule, int winding, int crossings)
		=> rule == GeometryFillRule.EvenOdd ? (crossings & 1) == 1 : winding != 0;

	private static bool InResult(GeometryCombineMode mode, bool inA, bool inB) => mode switch
	{
		GeometryCombineMode.Union => inA || inB,
		GeometryCombineMode.Intersect => inA && inB,
		GeometryCombineMode.Difference => inA && !inB,
		_ => inA != inB,
	};

	/// <summary>
	/// Edges bucketed by the range they span across one axis (widened by `pad`), so a query at one coordinate only
	/// visits the edges that can reach it. Reused across combines; <see cref="Reset"/> rebuilds it for a new edge set.
	/// </summary>
	private sealed class EdgeBands
	{
		private static readonly List<int> _none = new();

		private readonly List<int>?[] _bands = new List<int>?[1024];
		private int _bandCount;
		private long _min;
		private double _scale;

		/// <summary>How many edge entries the last <see cref="Reset"/> filed, across all bands.</summary>
		public int Entries { get; private set; }

		public EdgeBands Reset(List<GridEdge> edges, bool byY, long pad)
		{
			for (var i = 0; i < _bandCount; i++)
			{
				_bands[i]?.Clear();
			}

			var min = long.MaxValue;
			var max = long.MinValue;
			foreach (var (a, b, _) in edges)
			{
				min = Math.Min(min, Math.Min(Across(a, byY), Across(b, byY)) - pad);
				max = Math.Max(max, Math.Max(Across(a, byY), Across(b, byY)) + pad);
			}

			_bandCount = Math.Clamp((int)Math.Sqrt(edges.Count) * 2, 1, _bands.Length);
			_min = min;
			_scale = max > min ? _bandCount / (double)(max - min) : 0d;
			Entries = 0;
			for (var i = 0; i < edges.Count; i++)
			{
				var (a, b, _) = edges[i];
				var last = Band(Math.Max(Across(a, byY), Across(b, byY)) + pad);
				for (var band = Band(Math.Min(Across(a, byY), Across(b, byY)) - pad); band <= last; band++)
				{
					(_bands[band] ??= new List<int>()).Add(i);
					Entries++;
				}
			}

			return this;
		}

		public List<int> At(long across) => _bands[Band(across)] is { Count: > 0 } band ? band : _none;

		private int Band(long across) => Math.Clamp((int)((across - _min) * _scale), 0, _bandCount - 1);

		private static long Across(GridPoint p, bool byY) => byY ? p.Y : p.X;
	}

	// Orders points by how far along (Origin, Origin + Direction) they lie.
	private sealed class AlongComparer : IComparer<GridPoint>
	{
		public GridPoint Origin;
		public (long X, long Y) Direction;

		public int Compare(GridPoint p, GridPoint q)
			=> ((p.X - Origin.X) * Direction.X + (p.Y - Origin.Y) * Direction.Y).CompareTo((q.X - Origin.X) * Direction.X + (q.Y - Origin.Y) * Direction.Y);
	}

	/// <summary>
	/// The working storage of one combine, kept per thread: a stroke outline or a shadow silhouette combines on every
	/// frame it changes, and allocating all of this anew each time was most of what the managed engine allocated.
	/// </summary>
	private sealed class OverlayScratch
	{
		// Storage grown past this many edges (or entries per store) is dropped after the combine rather than kept for
		// the thread's lifetime.
		private const int MaxKeptEdges = 1 << 15;

		[ThreadStatic]
		private static OverlayScratch? t_scratch;

		public readonly List<GridEdge> Edges = new();
		private readonly List<GridEdge> _edges2 = new();
		public readonly HashSet<GridPoint> Hot = new();
		public readonly Dictionary<(GridPoint, GridPoint), int> GroupByEnds = new();
		public readonly List<(Vector2 A, Vector2 B)> Boundary = new();
		public readonly EdgeBands Columns = new(), RowsByY = new(), RowsByX = new();
		public readonly AlongComparer AlongOrder = new();
		public readonly Dictionary<(int, int), List<int>> BySource = new();
		public readonly List<Vector2> Loop = new();

		private readonly List<List<int>> _groups = new();
		private readonly List<List<int>> _sourceLists = new();
		private int _sourceListsUsed;
		private List<GridPoint>[] _points = [];
		private int[] _pointsPass = [];
		private int _pass;
		private int[] _groupOf = [];
		private int[] _order = [];
		private long[] _startX = [];
		private bool[] _used = [];
		private bool _inUse;

		/// <summary>The thread's scratch, or a fresh one when a combine is already using it.</summary>
		public static OverlayScratch Rent()
		{
			var s = t_scratch ??= new OverlayScratch();
			if (s._inUse)
			{
				return new OverlayScratch { _inUse = true };
			}

			s._inUse = true;
			return s;
		}

		public void Return()
		{
			var oversized = Math.Max(Math.Max(Edges.Capacity, _edges2.Capacity), Math.Max(_points.Length, _order.Length)) > MaxKeptEdges
				|| Math.Max(Math.Max(_groupOf.Length, _used.Length), Math.Max(_groups.Count, _sourceLists.Count)) > MaxKeptEdges
				|| Math.Max(Math.Max(Boundary.Capacity, Loop.Capacity), Hot.Count) > MaxKeptEdges
				|| Math.Max(Columns.Entries, Math.Max(RowsByY.Entries, RowsByX.Entries)) > MaxKeptEdges * 4;
			Edges.Clear();
			_edges2.Clear();
			Hot.Clear();
			GroupByEnds.Clear();
			Boundary.Clear();
			BySource.Clear();
			Loop.Clear();
			_sourceListsUsed = 0;
			_inUse = false;
			if (oversized && ReferenceEquals(t_scratch, this))
			{
				t_scratch = null;
			}
		}

		public List<GridEdge> OtherEdges(List<GridEdge> edges) => ReferenceEquals(edges, Edges) ? _edges2 : Edges;

		public List<int> Group(int index)
		{
			while (_groups.Count <= index)
			{
				_groups.Add(new List<int>());
			}
			return _groups[index];
		}

		public int[] GroupOf(int count) => _groupOf.Length >= count ? _groupOf : _groupOf = new int[Math.Max(count, _groupOf.Length * 2)];

		public (int[] Order, long[] StartX) Sweep(int count)
		{
			if (_order.Length < count)
			{
				var size = Math.Max(count, _order.Length * 2);
				_order = new int[size];
				_startX = new long[size];
			}
			return (_order, _startX);
		}

		public bool[] Used(int count)
		{
			if (_used.Length < count)
			{
				_used = new bool[Math.Max(count, _used.Length * 2)];
			}
			Array.Clear(_used, 0, count);
			return _used;
		}

		/// <summary>Starts a pass of split points: every edge's list reads empty until written in this pass.</summary>
		public void BeginPoints(int count)
		{
			if (_points.Length < count)
			{
				var size = Math.Max(count, _points.Length * 2);
				Array.Resize(ref _points, size);
				Array.Resize(ref _pointsPass, size);
			}
			_pass++;
		}

		public List<GridPoint> Points(int edge)
		{
			var list = _points[edge] ??= new List<GridPoint>();
			if (_pointsPass[edge] != _pass)
			{
				list.Clear();
				_pointsPass[edge] = _pass;
			}
			return list;
		}

		public bool HasPoints(int edge) => _pointsPass[edge] == _pass && _points[edge].Count > 0;

		public List<int> SourceList()
		{
			if (_sourceListsUsed == _sourceLists.Count)
			{
				_sourceLists.Add(new List<int>());
			}
			var list = _sourceLists[_sourceListsUsed++];
			list.Clear();
			return list;
		}
	}
}
