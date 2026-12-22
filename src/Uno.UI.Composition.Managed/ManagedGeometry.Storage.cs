#nullable enable

using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Numerics;
using System.Runtime.InteropServices;

namespace Uno.UI.Composition.Drawing;

/// <summary>A contour's place in its geometry's native block.</summary>
internal struct ContourHeader
{
	public Vector2 Start;
	public int First;
	public int Count;
	public int Closed;
}

/// <summary>
/// A geometry's contours and segments in one native block. Geometry is built every frame a path, a clip or a shadow
/// silhouette changes and lives for a few frames; on the managed heap its segment arrays and contour objects outlived
/// a collection or two and then died in gen2, which kept fragmenting it.
/// </summary>
/// <remarks>
/// Freed through this owner's finalizer rather than through <see cref="DrawingResource.Release"/>: geometry instances
/// are shared without a reference (<see cref="ManagedGeometry.Transform"/> by an identity returns its own instance), so
/// only the collector knows when none is left. The free waits one more collection (<see cref="DeferredNativeFree"/>),
/// so code still walking a span of the block when its geometry became unreachable never reads freed memory.
/// </remarks>
internal sealed unsafe class NativePathBlock
{
	private readonly void* _block;

	private NativePathBlock(void* block, int contourCount)
	{
		_block = block;
		ContourCount = contourCount;
		Contours = (ContourHeader*)block;
		Segments = (ManagedPathSegment*)((byte*)block + SegmentsOffset(contourCount));
	}

	public int ContourCount { get; }

	public ContourHeader* Contours { get; }

	public ManagedPathSegment* Segments { get; }

	private static nuint SegmentsOffset(int contourCount) => (nuint)((contourCount * sizeof(ContourHeader) + 15) & ~15);

	public static NativePathBlock? Create(ReadOnlySpan<ContourHeader> contours, ReadOnlySpan<ManagedPathSegment> segments)
	{
		if (contours.Length == 0)
		{
			return null;
		}

		var block = NativeMemory.Alloc(SegmentsOffset(contours.Length) + (nuint)(segments.Length * sizeof(ManagedPathSegment)));
		var owner = new NativePathBlock(block, contours.Length);
		contours.CopyTo(new Span<ContourHeader>(owner.Contours, contours.Length));
		segments.CopyTo(new Span<ManagedPathSegment>(owner.Segments, segments.Length));
		return owner;
	}

	~NativePathBlock() => DeferredNativeFree.Free(_block);
}

/// <summary>
/// Frees native blocks one collection after their owner was finalized: a sentinel allocated per collection is
/// finalized by the next one, and frees what was queued before it.
/// </summary>
internal static unsafe class DeferredNativeFree
{
	private static readonly ConcurrentQueue<nint> _queued = new();
	private static readonly Queue<nint> _ready = new();
	private static readonly object _gate = new();
	private static int _sentinelAlive;

	public static void Free(void* block)
	{
		_queued.Enqueue((nint)block);
		if (System.Threading.Interlocked.Exchange(ref _sentinelAlive, 1) == 0)
		{
			_ = new Sentinel();
		}
	}

	private sealed class Sentinel
	{
		~Sentinel()
		{
			bool more;
			lock (_gate)
			{
				// Queued before the previous collection: a full collection has passed since their owners died.
				while (_ready.Count > 0)
				{
					NativeMemory.Free((void*)_ready.Dequeue());
				}
				while (_queued.TryDequeue(out var block))
				{
					_ready.Enqueue(block);
				}
				more = _ready.Count > 0;
			}

			if (more)
			{
				_ = new Sentinel();
			}
			else
			{
				System.Threading.Volatile.Write(ref _sentinelAlive, 0);
				// A block queued between the drain and the reset would otherwise wait for the next one.
				if (!_queued.IsEmpty && System.Threading.Interlocked.Exchange(ref _sentinelAlive, 1) == 0)
				{
					_ = new Sentinel();
				}
			}
		}
	}
}

/// <summary>A sub-path: a start point, its line/cubic segments, and whether it is closed. A view into its geometry's
/// native block, valid while the geometry is reachable; never stored past that.</summary>
internal readonly unsafe struct ManagedContour
{
	private readonly ManagedPathSegment* _segments;
	private readonly int _count;

	internal ManagedContour(in ContourHeader header, ManagedPathSegment* segments)
	{
		Start = header.Start;
		Closed = header.Closed != 0;
		_segments = segments + header.First;
		_count = header.Count;
	}

	public Vector2 Start { get; }

	public ReadOnlySpan<ManagedPathSegment> Segments => new(_segments, _count);

	public bool Closed { get; }
}

/// <summary>A geometry's contours, by index or enumerated.</summary>
internal readonly unsafe struct ManagedContours
{
	private readonly NativePathBlock? _block;

	public ManagedContours(NativePathBlock? block) => _block = block;

	public int Count => _block?.ContourCount ?? 0;

	public ManagedContour this[int index]
	{
		get
		{
			if (_block is null || (uint)index >= (uint)_block.ContourCount)
			{
				throw new ArgumentOutOfRangeException(nameof(index));
			}
			return new ManagedContour(_block.Contours[index], _block.Segments);
		}
	}

	public Enumerator GetEnumerator() => new(this);

	public struct Enumerator
	{
		private readonly ManagedContours _contours;
		private int _index;

		public Enumerator(ManagedContours contours)
		{
			_contours = contours;
			_index = -1;
		}

		public ManagedContour Current => _contours[_index];

		public bool MoveNext() => ++_index < _contours.Count;
	}
}

/// <summary>
/// Collects contours on the managed side and hands them to a geometry as one native block. Per thread and reused,
/// rented so a geometry built while another is being written gets its own.
/// </summary>
internal sealed class PathWriter
{
	[ThreadStatic]
	private static PathWriter? t_writer;

	private readonly List<ContourHeader> _contours = new();
	private readonly List<ManagedPathSegment> _segments = new();
	private int _first = -1;
	private Vector2 _start;
	private bool _inUse;

	public static PathWriter Rent()
	{
		var w = t_writer ??= new PathWriter();
		if (w._inUse)
		{
			return new PathWriter { _inUse = true };
		}
		w._inUse = true;
		return w;
	}

	/// <summary>Contours ended so far.</summary>
	public int ContourCount => _contours.Count;

	/// <summary>A contour ended so far; the span is valid until the writer is written to again.</summary>
	public void GetContour(int index, out Vector2 start, out ReadOnlySpan<ManagedPathSegment> segments, out bool closed)
	{
		var h = _contours[index];
		start = h.Start;
		segments = CollectionsMarshal.AsSpan(_segments).Slice(h.First, h.Count);
		closed = h.Closed != 0;
	}

	/// <summary>Segments added to the contour begun last.</summary>
	public int CurrentCount => _first < 0 ? 0 : _segments.Count - _first;

	public void BeginContour(Vector2 start)
	{
		_start = start;
		_first = _segments.Count;
	}

	public void Add(in ManagedPathSegment segment) => _segments.Add(segment);

	public void LineTo(Vector2 end) => _segments.Add(ManagedPathSegment.Line(end));

	/// <summary>Ends the contour begun last; one without segments is dropped.</summary>
	public void EndContour(bool closed)
	{
		var count = _segments.Count - _first;
		if (count > 0)
		{
			_contours.Add(new ContourHeader { Start = _start, First = _first, Count = count, Closed = closed ? 1 : 0 });
		}
		_first = -1;
	}

	public void AddContour(Vector2 start, ReadOnlySpan<ManagedPathSegment> segments, bool closed)
	{
		BeginContour(start);
		foreach (var s in segments)
		{
			_segments.Add(s);
		}
		EndContour(closed);
	}

	/// <summary>The geometry written so far, then starts over and gives the writer back.</summary>
	public ManagedGeometry ToGeometry(GeometryFillRule fillRule, RoundRectangle? sourceRoundRect = null)
	{
		var block = NativePathBlock.Create(
			CollectionsMarshal.AsSpan(_contours),
			CollectionsMarshal.AsSpan(_segments));
		Return();
		return new ManagedGeometry(block, fillRule, sourceRoundRect);
	}

	/// <summary>Discards what was written and gives the writer back.</summary>
	public void Return()
	{
		_contours.Clear();
		_segments.Clear();
		_first = -1;
		_inUse = false;
		// A huge path's storage is not kept for the thread's lifetime.
		if (_segments.Capacity > 1 << 16 && ReferenceEquals(t_writer, this))
		{
			t_writer = null;
		}
	}
}
