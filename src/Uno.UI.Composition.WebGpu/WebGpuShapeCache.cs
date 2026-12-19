// A path's rasterisation inputs, resolved at draw time when the full transform is known: the outline flattened at
// device density as edges, its content hash, and the triangles that tile the fill with an AA ring when the shape
// admits one. Cached per geometry for each (recorded matrix, density) class, so a replay at the same density reuses
// it and a DPI or zoom change re-flattens at the right density instead of drawing stale triangles.
#nullable disable
using System;
using System.Collections.Generic;
using System.Numerics;
using System.Runtime.CompilerServices;
using Uno.UI.Composition.Drawing;

namespace Uno.UI.Composition.WebGpu;

internal sealed class WebGpuShapeCache
{
	internal sealed class Shape
	{
		// All in the recording's space with the recorded translation left out (the command adds its Offset), so one
		// glyph drawn at a hundred positions is one entry. In native memory, freed by Sweep once the shape went
		// unused: a geometry made every frame tessellates every frame.
		public NativeFloats Edges;      // x0,y0,x1,y1 per edge; null when the outline could not be captured
		public long Hash;          // the outline relative to its bbox corner: identical shapes share atlas entries
		public Vector2 BbMin, BbMax;
		public NativeFloats Tris;       // triangles tiling the fill (x,y per vertex); null when only a mask can draw it
		public NativeFloats Cov;        // per-vertex coverage of Tris' AA ring; null = hard edges
		public static readonly Shape Empty = new();

		// Where the cache holds it, and the frame it was last handed out in (see Sweep).
		internal Dictionary<Key, Shape> Owner;
		internal Key OwnerKey;
		internal long LastUsed;

		// The native bytes the cache counted for it when it was added, given back when it is freed.
		internal long Accounted;

		internal void FreeData()
		{
			Edges.Free(); Tris.Free(); Cov.Free();
			Edges = Tris = Cov = default;
			Hash = 0; BbMin = BbMax = default; Owner = null; OwnerKey = default; Accounted = 0;
		}
	}

	// Shapes holding native memory, for Sweep; and the ones it freed, for reuse.
	private readonly List<Shape> _live = new();
	private readonly Stack<Shape> _spare = new();
	private const long ShapeIdleFrames = 120;

	// Past this much native data, Sweep frees shapes idle for less than ShapeIdleFrames: geometry rebuilt every frame
	// leaves a shape per frame behind, which the idle rule alone would hold for two seconds and more.
	private const long ByteBudget = 8 << 20;
	private const long MinIdleFrames = 4;
	private long _liveBytes;

	/// <summary>The current frame, for the shapes handed out to remember (see <see cref="Sweep"/>).</summary>
	internal long Frame;

	private Shape NewShape() => _spare.Count > 0 ? _spare.Pop() : new Shape();

	/// <summary>Frees the shapes nothing asked for in a while. Called at the frame start, before any walk.</summary>
	internal void Sweep()
	{
		if ((Frame & 31) != 0 && _liveBytes <= ByteBudget) { return; }
		SweepIdle(_liveBytes > ByteBudget ? IdleWindowForBudget() : ShapeIdleFrames);
	}

	// The longest idle window, though never under MinIdleFrames, whose sweep leaves the data a quarter under the budget,
	// so the next over-budget sweep is a while off.
	private long IdleWindowForBudget()
	{
		Span<long> bytesByAge = stackalloc long[(int)ShapeIdleFrames + 1];
		foreach (var s in _live)
		{
			bytesByAge[(int)Math.Min(Frame - s.LastUsed, ShapeIdleFrames)] += s.Accounted;
		}
		var kept = 0L;
		for (var age = 0; age < ShapeIdleFrames; age++)
		{
			if (age >= MinIdleFrames && kept + bytesByAge[age] > ByteBudget * 3 / 4) { return age; }
			kept += bytesByAge[age];
		}
		return ShapeIdleFrames;
	}

	private void SweepIdle(long idleFrames)
	{
		var kept = 0;
		for (var i = 0; i < _live.Count; i++)
		{
			var s = _live[i];
			if (Frame - s.LastUsed < idleFrames) { _live[kept++] = s; continue; }
			if (s.Owner is { } owner)
			{
				lock (owner)
				{
					if (owner.TryGetValue(s.OwnerKey, out var held) && ReferenceEquals(held, s)) { owner.Remove(s.OwnerKey); }
				}
			}
			_liveBytes -= s.Accounted;
			s.FreeData();
			if (_spare.Count < 4096) { _spare.Push(s); }
		}
		_live.RemoveRange(kept, _live.Count - kept);
	}

	// The quantisation policy, the one place deciding which transforms share a shape: density in sixteenths (exact
	// for every common DPI, a zoom re-tessellates sixteen times per octave) and the recorded linear part in 1/64.
	public static float DensityClass(float scale) => MathF.Max(1f / 16f, MathF.Round(scale * 16f) / 16f);
	private static long Q(float v) => (long)MathF.Round(v * 64f);

	internal readonly record struct Key(long M11, long M12, long M21, long M22, float Density, bool EvenOdd, float Stroke, StrokeJoin Join);
	private readonly ConditionalWeakTable<IGeometry, Dictionary<Key, Shape>> _byGeometry = new();

	// Why fills took the mask route, and why tessellation refused (UNO_WEBGPU_STATS).
	internal static int StatFanRefused, StatTessPoints, StatTessTri, StatTessArea, StatTessFold;


	/// <summary>The fill of <paramref name="g"/> under the linear part of <paramref name="m"/>, at <paramref name="scale"/> device pixels per unit.</summary>
	public Shape Get(IGeometry g, in Matrix3x2 m, float scale, bool evenOdd) => Resolve(g, m, scale, evenOdd, 0f, StrokeJoin.Miter);

	/// <summary>The stroke of <paramref name="g"/>, <paramref name="width"/> wide in its own units, as a tiling strip.</summary>
	public Shape GetStroke(IGeometry g, in Matrix3x2 m, float width, float scale, StrokeJoin join) => Resolve(g, m, scale, false, width, join);

	private Shape Resolve(IGeometry g, in Matrix3x2 m, float scale, bool evenOdd, float stroke, StrokeJoin join)
	{
		var density = DensityClass(scale);
		var key = new Key(Q(m.M11), Q(m.M12), Q(m.M21), Q(m.M22), density, evenOdd, stroke, join);
		var shapes = _byGeometry.GetValue(g, static _ => new Dictionary<Key, Shape>());
		lock (shapes)
		{
			if (!shapes.TryGetValue(key, out var s))
			{
				if (shapes.Count >= 8) { shapes.Clear(); }   // a zoom's worth of classes; Sweep frees what this drops
				var linear = new Matrix3x2(m.M11, m.M12, m.M21, m.M22, 0f, 0f);
				s = stroke > 0f ? BuildStrip(g, linear, stroke, density, join) : BuildFill(g, linear, density, evenOdd);
				shapes[key] = s;
				if (!ReferenceEquals(s, Shape.Empty)) { s.Owner = shapes; s.OwnerKey = key; _live.Add(s); s.Accounted = ((long)s.Edges.Length + s.Tris.Length + s.Cov.Length) * sizeof(float); _liveBytes += s.Accounted; }
			}
			s.LastUsed = Frame;
			return s;
		}
	}

	// ------------------------------------------------------------------------------------------------ flattening

	// Streams the geometry's segments, mapped through the linear part, and flattens curves so they stay within a
	// fifth of a device pixel of the true curve at this density.
	private sealed class Flattener : IGeometrySink
	{
		private Matrix3x2 _m;
		private float _tolerance;
		private bool _fill;   // a fill closes every contour and needs three points; a stroke keeps a two-point line
		public readonly List<List<Vector2>> Contours = new();
		private List<Vector2> _cur;
		private Vector2 _last;
		// The point lists of earlier uses, refilled by the next (see Reuse).
		private readonly Stack<List<Vector2>> _spare = new();

		public Flattener(in Matrix3x2 m, float tolerance, bool fill = true) { _m = m; _tolerance = tolerance; _fill = fill; }

		/// <summary>Starts over with the lists of the previous use, which must be done with its contours.</summary>
		public Flattener Reuse(in Matrix3x2 m, float tolerance, bool fill)
		{
			foreach (var c in Contours) { c.Clear(); _spare.Push(c); }
			Contours.Clear();
			if (_cur is { } cur) { cur.Clear(); _spare.Push(cur); _cur = null; }
			_m = m; _tolerance = tolerance; _fill = fill;
			return this;
		}

		private List<Vector2> NewList() => _spare.Count > 0 ? _spare.Pop() : new List<Vector2>();

		private Vector2 Map(Vector2 p) => Vector2.Transform(p, _m);

		public void BeginFigure(Vector2 start)
		{
			if (_cur is { } dropped) { dropped.Clear(); _spare.Push(dropped); }
			_last = Map(start);
			_cur = NewList();
			_cur.Add(_last);
		}
		public void LineTo(Vector2 point) { _cur?.Add(_last = Map(point)); }
		public void QuadTo(Vector2 control, Vector2 point)
		{
			var p0 = _last; var c = Map(control); var p1 = Map(point);
			Cubic(p0 + (c - p0) * (2f / 3f), p1 + (c - p1) * (2f / 3f), p1);
		}
		public void CubicTo(Vector2 control1, Vector2 control2, Vector2 point) => Cubic(Map(control1), Map(control2), Map(point));
		private void Cubic(Vector2 c1, Vector2 c2, Vector2 p1)
		{
			if (_cur is null) { return; }
			var p0 = _last;
			var chord = p1 - p0;
			var deviation = MathF.Max(Deviation(p0, chord, c1), Deviation(p0, chord, c2));
			var steps = Math.Clamp((int)MathF.Ceiling(MathF.Sqrt(deviation / _tolerance)), 1, 256);
			for (var i = 1; i <= steps; i++)
			{
				float t = i / (float)steps, u = 1f - t;
				var q = u * u * u * p0 + 3f * u * u * t * c1 + 3f * u * t * t * c2 + t * t * t * p1;
				_cur.Add(q);
			}
			_last = p1;
		}
		public void EndFigure(bool closed)
		{
			if (_cur is { Count: >= 2 } pts)
			{
				// A fill closes every contour; a repeated closing point would make a zero-length edge.
				if (_fill && (pts[^1] - pts[0]).LengthSquared() < 1e-12f) { pts.RemoveAt(pts.Count - 1); }
				if (pts.Count >= (_fill ? 3 : 2)) { Contours.Add(pts); _cur = null; return; }
			}
			if (_cur is { } dropped) { dropped.Clear(); _spare.Push(dropped); }
			_cur = null;
		}

		private static float Deviation(Vector2 start, Vector2 chord, Vector2 p)
		{
			var len = chord.Length();
			var v = p - start;
			return len < 1e-6f ? v.Length() : MathF.Abs(v.X * chord.Y - v.Y * chord.X) / len;
		}
	}

	private const float FlattenTolerancePx = 0.2f;

	[System.ThreadStatic]
	private static Flattener t_fillFlattener;

	// ------------------------------------------------------------------------------------------------ fills

	private Shape BuildFill(IGeometry g, in Matrix3x2 linear, float density, bool evenOdd)
	{
		// A fill's contours are done with once its edges and triangles are built, so one flattener serves every fill.
		var flat = (t_fillFlattener ??= new Flattener(linear, 0)).Reuse(linear, FlattenTolerancePx / density, fill: true);
		g.StreamSegments(flat);
		var contours = flat.Contours;
		if (contours.Count == 0) { return Shape.Empty; }
		PathTessellator.Simplify(contours, 0.03f / density);

		var s = NewShape();
		var total = 0;
		var bbMin = new Vector2(float.MaxValue); var bbMax = new Vector2(float.MinValue);
		foreach (var c in contours) { total += c.Count; foreach (var p in c) { bbMin = Vector2.Min(bbMin, p); bbMax = Vector2.Max(bbMax, p); } }
		s.BbMin = bbMin; s.BbMax = bbMax;
		s.Edges = Edges(contours, total);
		s.Hash = EdgeHash(s.Edges, bbMin, evenOdd);

		// Non-overlapping triangles plus the ring: the single-pass fill. The tessellator finds holes by even-odd depth
		// and the area check rejects outlines on which the two fill rules disagree, so a success serves either rule.
		if (Tessellate(contours, total, density, out s.Tris, out s.Cov)) { return s; }
		// A single non-zero contour that is star-shaped about its centroid tiles as a plain fan: hard edges, one pass.
		if (!evenOdd && contours.Count == 1 && CentroidFan(contours[0]) is { IsNull: false } fan) { s.Tris = fan; return s; }
		StatFanRefused++;
		return s;
	}

	private static NativeFloats Edges(List<List<Vector2>> contours, int total)
	{
		var native = NativeFloats.Alloc(total * 4, out var edges);
		var w = 0;
		foreach (var pts in contours)
		{
			for (var k = 0; k < pts.Count; k++)
			{
				var a = pts[k]; var b = pts[(k + 1) % pts.Count];
				edges[w++] = a.X; edges[w++] = a.Y; edges[w++] = b.X; edges[w++] = b.Y;
			}
		}
		return native;
	}

	// The outline's identity for the atlas: its edges relative to its own bbox corner, bit for bit, so two geometry
	// objects with the same outline share one entry and nothing that differs by even a rounding step does (a shared
	// mask must render exactly as a fresh bake would). Never zero, so zero can mean "no outline".
	private static long EdgeHash(ReadOnlySpan<float> edges, Vector2 origin, bool evenOdd)
	{
		ulong h = 14695981039346656037UL;
		for (var i = 0; i < edges.Length; i++)
		{
			var v = (ulong)(uint)BitConverter.SingleToInt32Bits(edges[i] - (i % 2 == 0 ? origin.X : origin.Y));
			h = (h ^ v) * 1099511628211UL;
		}
		h = (h ^ (ulong)edges.Length) * 1099511628211UL;
		// The rule is part of the identity, not just the outline: nested contours of the same winding fill solid
		// under non-zero and leave a hole under even-odd, so a mask baked for one must never serve the other.
		h = (h ^ (evenOdd ? 1UL : 2UL)) * 1099511628211UL;
		return h == 0 ? 1 : (long)h;
	}

	// Scratch for tessellation: only the finished vertices are kept, copied out of these.
	private Vector2[] _tessPoints = [];
	private readonly List<float> _tessVerts = new();
	private readonly List<float> _tessCoverage = new();

	private bool Tessellate(List<List<Vector2>> contours, int total, float density, out NativeFloats tris, out NativeFloats cov)
	{
		tris = cov = default;
		if (total > PathTessellator.MaxPoints) { StatTessPoints++; return false; }
		var idx = PathTessellator.TryTriangulate(contours);
		if (idx is null) { StatTessTri++; return false; }

		// The triangulation must cover the area the winding rule fills; if not, the rules disagree on this outline
		// (self-intersection, same-wound overlap) and only a mask draws it right. Both are twice the true area.
		var flat = _tessPoints.Length >= total ? _tessPoints : _tessPoints = new Vector2[Math.Max(total, _tessPoints.Length * 2)];
		var w = 0;
		foreach (var c in contours) { foreach (var p in c) { flat[w++] = p; } }
		double triArea = 0;
		for (var t = 0; t + 2 < idx.Count; t += 3)
		{
			var a = flat[idx[t]]; var b = flat[idx[t + 1]]; var c = flat[idx[t + 2]];
			triArea += Math.Abs((double)(b.X - a.X) * (c.Y - a.Y) - (double)(c.X - a.X) * (b.Y - a.Y));
		}
		double windArea = 0;
		foreach (var c in contours) { windArea += PathTessellator.SignedArea2(c); }
		if (Math.Abs(triArea - Math.Abs(windArea)) > 1e-2 * Math.Max(triArea, 1)) { StatTessArea++; return false; }

		// Half the antialiasing ring, in the recording's units: half a device pixel at this density.
		var verts = _tessVerts; var coverage = _tessCoverage;
		if (!PathTessellator.BuildGeometry(contours, idx, 0.5f / density, verts, coverage)) { StatTessFold++; return false; }
		tris = NativeFloats.Copy(System.Runtime.InteropServices.CollectionsMarshal.AsSpan(verts));
		cov = NativeFloats.Copy(System.Runtime.InteropServices.CollectionsMarshal.AsSpan(coverage));
		return true;
	}

	// A fan from the centroid tiles the contour iff every triangle winds the same way: sum|area| == |sum area|.
	[ThreadStatic] private static float[] t_fanScratch;

	private static NativeFloats CentroidFan(List<Vector2> pts)
	{
		var n = pts.Count;
		var c = Vector2.Zero;
		foreach (var p in pts) { c += p; }
		c /= n;
		var fan = t_fanScratch is { } scratch && scratch.Length >= n * 6 ? scratch : t_fanScratch = new float[Math.Max(n * 6, 64)];
		double abs = 0, signed = 0;
		for (var i = 0; i < n; i++)
		{
			var a = pts[i]; var b = pts[(i + 1) % n];
			fan[i * 6] = c.X; fan[i * 6 + 1] = c.Y; fan[i * 6 + 2] = a.X; fan[i * 6 + 3] = a.Y; fan[i * 6 + 4] = b.X; fan[i * 6 + 5] = b.Y;
			double ar = ((double)a.X - c.X) * ((double)b.Y - c.Y) - ((double)b.X - c.X) * ((double)a.Y - c.Y);
			abs += Math.Abs(ar); signed += ar;
		}
		return abs > 0 && Math.Abs(abs - Math.Abs(signed)) <= 1e-4 * abs ? NativeFloats.Copy(fan.AsSpan(0, n * 6)) : default;
	}

	// ------------------------------------------------------------------------------------------------ strokes

	// A stroke as a joined triangle strip, which tiles, so it fills in one pass instead of baking the stroke's
	// OUTLINE into a bbox-sized mask whose cost is the bbox rather than the ink. Offsets are computed in the
	// geometry's own space before the linear map, so a non-uniform scale strokes correctly. Consecutive quads share
	// their join edge exactly, so a translucent stroke does not double-blend, except where the polyline crosses itself.
	[ThreadStatic] private static List<float> t_stripScratch;

	private Shape BuildStrip(IGeometry g, in Matrix3x2 linear, float width, float density, StrokeJoin join)
	{
		// Flattened in local space at the density the linear map will produce.
		var scale = MathF.Max(new Vector2(linear.M11, linear.M12).Length(), new Vector2(linear.M21, linear.M22).Length());
		var flat = (t_openFlattener ??= new OpenFlattener(0)).Reuse(FlattenTolerancePx / MathF.Max(density * scale, 1e-3f));
		g.StreamSegments(flat);
		// Only the finished strip is kept, copied out of this scratch.
		var tris = t_stripScratch ??= new List<float>();
		tris.Clear();
		var bbMin = new Vector2(float.MaxValue); var bbMax = new Vector2(float.MinValue);
		var h = width * 0.5f;
		foreach (var (pts, closed) in flat.Contours)
		{
			Strip(pts, closed, h, join, density * scale, linear, tris, ref bbMin, ref bbMax);
		}
		if (tris.Count == 0) { return Shape.Empty; }
		var s = NewShape();
		s.Tris = NativeFloats.Copy(System.Runtime.InteropServices.CollectionsMarshal.AsSpan(tris));
		s.BbMin = bbMin; s.BbMax = bbMax;
		return s;
	}

	// Flattens in the geometry's own space and keeps open contours open.
	[ThreadStatic] private static OpenFlattener t_openFlattener;

	private sealed class OpenFlattener : IGeometrySink
	{
		private readonly Flattener _inner;
		public readonly List<(List<Vector2> Pts, bool Closed)> Contours = new();
		public OpenFlattener(float tolerance) { _inner = new Flattener(Matrix3x2.Identity, tolerance, fill: false); }

		/// <summary>Starts over, reusing the point lists of the previous use, which must be done with its contours.</summary>
		public OpenFlattener Reuse(float tolerance)
		{
			Contours.Clear();
			_inner.Reuse(Matrix3x2.Identity, tolerance, fill: false);
			return this;
		}
		public void BeginFigure(Vector2 start) => _inner.BeginFigure(start);
		public void LineTo(Vector2 point) => _inner.LineTo(point);
		public void QuadTo(Vector2 control, Vector2 point) => _inner.QuadTo(control, point);
		public void CubicTo(Vector2 control1, Vector2 control2, Vector2 point) => _inner.CubicTo(control1, control2, point);
		public void EndFigure(bool closed)
		{
			var before = _inner.Contours.Count;
			_inner.EndFigure(closed);
			if (_inner.Contours.Count > before) { Contours.Add((_inner.Contours[^1], closed)); }
		}
	}

	[ThreadStatic] private static Joint[] t_joints;

	private static void Strip(List<Vector2> pts, bool closed, float h, StrokeJoin join, float deviceScale, in Matrix3x2 m, List<float> tris, ref Vector2 bbMin, ref Vector2 bbMax)
	{
		for (int i = pts.Count - 1; i > 0; i--)
		{
			if ((pts[i] - pts[i - 1]).LengthSquared() < 1e-12f) { pts.RemoveAt(i); }
		}
		// A closed contour arrives with its closing point still on it (only the fill flattener drops that), and the
		// wrap segment from it to the start is then zero-length with no direction. Both ends of the contour would
		// take the no-miter fallback below and spike ten half-widths out of the first vertex.
		if (closed && pts.Count > 2 && (pts[^1] - pts[0]).LengthSquared() < 1e-12f) { pts.RemoveAt(pts.Count - 1); }
		var n = pts.Count;
		if (n < 2) { return; }

		var wedged = join is StrokeJoin.Round or StrokeJoin.Bevel;

		// One Joint per vertex, in one array: a miter join is the common case and must cost what it always did.
		var joints = t_joints is { } spare && spare.Length >= n ? spare : t_joints = new Joint[Math.Max(n, 64)];
		for (int i = 0; i < n; i++)
		{
			var hasPrev = i > 0 || closed;
			var hasNext = i < n - 1 || closed;
			var n1 = hasPrev ? Norm(pts[i] - pts[(i - 1 + n) % n]) : Vector2.Zero;
			var n2 = hasNext ? Norm(pts[(i + 1) % n] - pts[i]) : Vector2.Zero;
			if (!hasPrev || n1 == Vector2.Zero) { joints[i] = Joint.Shared(Perp(n2) * h); continue; }
			if (!hasNext || n2 == Vector2.Zero) { joints[i] = Joint.Shared(Perp(n1) * h); continue; }

			var mid = Perp(n1) + Perp(n2);
			var ml = mid.Length();
			if (ml < 1e-5f) { joints[i] = Joint.Shared(Perp(n1) * h); continue; }   // 180 degree reversal: no finite miter
			mid /= ml;
			// miterLength = h / cos(theta/2), bevelled rather than extended once the corner is sharp enough that the
			// miter would run away (a spike is never the right answer; it is what a degenerate corner used to draw).
			var cos = Vector2.Dot(mid, Perp(n1));
			var miter = MathF.Abs(cos) < 0.25f ? Perp(n1) * h : mid * (h / cos);

			var turn = n1.X * n2.Y - n1.Y * n2.X;
			if (!wedged || turn == 0f) { joints[i] = Joint.Shared(miter); continue; }

			// The shared inner point sits |miter| back along the bisector; past the shorter neighbouring segment it
			// would reach beyond that segment's far end and fold its quad inside out. Fall back to the two
			// perpendiculars there: a sliver of overlap inside the ink, rather than a fold that shows as missing ink.
			var lim = MathF.Min((pts[i] - pts[(i - 1 + n) % n]).Length(), (pts[(i + 1) % n] - pts[i]).Length());
			var split = miter.LengthSquared() > lim * lim;

			// +Perp is the inner side of a left turn, so the OUTER corners are the -Perp ones there, and vice versa.
			var p1 = Perp(n1) * h; var p2 = Perp(n2) * h;
			var inner = turn > 0f ? miter : -miter;
			joints[i] = new Joint
			{
				ArrivePlus = turn > 0f ? (split ? p1 : inner) : p1,
				LeavePlus = turn > 0f ? (split ? p2 : inner) : p2,
				ArriveMinus = turn > 0f ? -p1 : (split ? -p1 : inner),
				LeaveMinus = turn > 0f ? -p2 : (split ? -p2 : inner),
				Apex = split ? Vector2.Zero : inner,
				Outer = (sbyte)(turn > 0f ? -1 : 1),
			};
		}

		var segs = closed ? n : n - 1;
		for (int i = 0; i < segs; i++)
		{
			var j = (i + 1) % n;
			var a0 = Vector2.Transform(pts[i] + joints[i].LeavePlus, m); var a1 = Vector2.Transform(pts[i] + joints[i].LeaveMinus, m);
			var b0 = Vector2.Transform(pts[j] + joints[j].ArrivePlus, m); var b1 = Vector2.Transform(pts[j] + joints[j].ArriveMinus, m);
			Emit(a0, tris, ref bbMin, ref bbMax); Emit(b0, tris, ref bbMin, ref bbMax); Emit(b1, tris, ref bbMin, ref bbMax);
			Emit(a0, tris, ref bbMin, ref bbMax); Emit(b1, tris, ref bbMin, ref bbMax); Emit(a1, tris, ref bbMin, ref bbMax);
		}

		if (wedged)
		{
			var first = closed ? 0 : 1;
			var last = closed ? n : n - 1;
			for (int i = first; i < last; i++)
			{
				ref var jt = ref joints[i];
				if (jt.Outer == 0) { continue; }
				var from = jt.Outer > 0 ? jt.ArrivePlus : jt.ArriveMinus;
				var to = jt.Outer > 0 ? jt.LeavePlus : jt.LeaveMinus;
				if (from != to)
				{
					Wedge(pts[i], jt.Apex, from, to, h, join == StrokeJoin.Round, deviceScale, m, tris, ref bbMin, ref bbMax);
				}
			}
		}

		static Vector2 Norm(Vector2 v) { var l = v.Length(); return l < 1e-6f ? Vector2.Zero : v / l; }
		static Vector2 Perp(Vector2 v) => new(-v.Y, v.X);
	}

	/// <summary>
	/// What one vertex contributes to the strip: the corner each adjoining segment uses on each side. A miter join
	/// shares one point per side, so arrive == leave and <see cref="Outer"/> is 0; a round or bevel join holds each
	/// segment's OUTER corner on its own perpendicular and <see cref="Wedge"/> bridges them from <see cref="Apex"/>.
	/// The inner side stays shared either way -- it lies inside the ink, and meeting there is what keeps
	/// consecutive quads from double-blending a translucent stroke.
	/// </summary>
	private struct Joint
	{
		public Vector2 ArrivePlus, ArriveMinus, LeavePlus, LeaveMinus;
		public Vector2 Apex;
		public sbyte Outer;   // 0 = no join fan; +1 = the +Perp side is the outer one; -1 = the -Perp side is

		public static Joint Shared(Vector2 off) => new() { ArrivePlus = off, LeavePlus = off, ArriveMinus = -off, LeaveMinus = -off };
	}

	// The outer corner of a join: the region bounded by the two segments' outer corners, the arc between them (one
	// step for a bevel), and the inner corner both quads already share. Fanned from that inner corner rather than
	// from the vertex, because each quad's end edge runs to it -- a fan centred on the vertex would leave a thin
	// uncovered triangle on each side, which shows as a hole at every join.
	private static void Wedge(Vector2 v, Vector2 apex, Vector2 from, Vector2 to, float h, bool round, float deviceScale, in Matrix3x2 m, List<float> tris, ref Vector2 bbMin, ref Vector2 bbMax)
	{
		var total = MathF.Acos(Math.Clamp(Vector2.Dot(from, to) / MathF.Max(h * h, 1e-12f), -1f, 1f));
		var steps = 1;
		if (round)
		{
			// Chord sagitta r(1 - cos(step/2)) held under the same fifth of a device pixel the outline is flattened
			// to; a 2px stroke then needs two or three steps even for a full reversal.
			var radius = MathF.Max(h * deviceScale, 1e-3f);
			var maxStep = 2f * MathF.Acos(Math.Clamp(1f - FlattenTolerancePx / radius, -1f, 1f));
			steps = Math.Clamp((int)MathF.Ceiling(total / MathF.Max(maxStep, 1e-3f)), 1, 24);
		}

		// Sweep the short way, which is the side the ink is on.
		var side = from.X * to.Y - from.Y * to.X < 0f ? -1f : 1f;
		var vm = Vector2.Transform(v + apex, m);
		var prev = Vector2.Transform(v + from, m);
		for (var k = 1; k <= steps; k++)
		{
			var a = side * total * k / steps;
			var c = MathF.Cos(a); var sn = MathF.Sin(a);
			var p = k == steps ? to : new Vector2(from.X * c - from.Y * sn, from.X * sn + from.Y * c);
			var cur = Vector2.Transform(v + p, m);
			Emit(vm, tris, ref bbMin, ref bbMax); Emit(prev, tris, ref bbMin, ref bbMax); Emit(cur, tris, ref bbMin, ref bbMax);
			prev = cur;
		}
	}

	private static void Emit(Vector2 p, List<float> tris, ref Vector2 bbMin, ref Vector2 bbMax)
	{
		tris.Add(p.X); tris.Add(p.Y);
		bbMin = Vector2.Min(bbMin, p); bbMax = Vector2.Max(bbMax, p);
	}
}
