#nullable enable

using System;
using System.Buffers;
using System.Collections.Generic;
using System.Numerics;
using Uno.UI.Composition.Drawing;
using Windows.UI;

namespace Microsoft.UI.Xaml.Documents;

/// <summary>One misspelled word's wave on one line, in the text's own coordinates.</summary>
/// <param name="Width">The wave's width. A word's clusters are summed, so the same word has the same width wherever it
/// is placed, and its strokes can be reused.</param>
internal readonly record struct SpellCheckSquiggle(float Left, float Width, float MidY, float Scale)
{
	public float Right => Left + Width;

	/// <summary>Widens the wave to cover a cluster too.</summary>
	public SpellCheckSquiggle Extend(float left, float width, float midY)
	{
		const float Touching = 0.01f;
		if (MathF.Abs(left - Right) < Touching)
		{
			return new(Left, Width + width, midY, Scale);
		}

		if (MathF.Abs(left + width - Left) < Touching)
		{
			return new(left, Width + width, midY, Scale);
		}

		var unionLeft = MathF.Min(Left, left);
		return new(unionLeft, MathF.Max(Right, left + width) - unionLeft, midY, Scale);
	}
}

/// <summary>
/// Draws spell-check squiggles from strokes it keeps between recordings: a squiggle layer records again on every
/// parse, and most words come back with the same width and font size. Each stroke is built at the origin and drawn
/// translated, so a backend that caches a shape per geometry (WebGPU) reuses its work as well.
/// </summary>
/// <remarks>
/// <para>The key is the exact width: a word's width is the sum of its clusters, so the same word in the same font comes
/// back bit for bit, and a stroke is never drawn at another width than its squiggle's.</para>
/// <para>The strokes a recording didn't use are released after it, and all of them when there is nothing left to draw
/// (<see cref="Clear"/>). When a recording finds the cache full, it releases once the strokes it hasn't used so far, the
/// ones only earlier recordings used; past <see cref="MaxCount"/> strokes of its own, it builds the rest for itself alone.
/// A recording keeps its own reference to (or, on Skia, a copy of) what it drew, so a release never takes a stroke from
/// under one.</para>
/// <para>The release after a recording assumes one recording uses the cache: recordings sharing it would release each
/// other's strokes, and build them again on their next record.</para>
/// </remarks>
internal sealed class SpellCheckSquiggleStrokes : IDisposable
{
	// Wave metrics in units of fontSize / 12: half-period and half-height of the zigzag.
	internal const float StepScale = 3;
	internal const float AmplitudeScale = 1;

	// A long wave is drawn as repeats of one chunk this many periods wide: one small shape a backend can cache and
	// cull per chunk, rather than a path as long as the word (a 100K-character word made one of 18M edges).
	private const int ChunkPeriods = 40;

	// The cache keeps only what the last recording drew, which that recording references anyway (a WebGPU recording adds
	// a reference, a Skia picture shares the path), so the cap guards against a pathological text, not a common one.
	internal const int DefaultMaxCount = 16384;

	/// <summary>The most strokes kept; tests lower it to overflow the cache with fewer words.</summary>
	internal static int MaxCount { get; set; } = DefaultMaxCount;

	private readonly Dictionary<(float scale, bool fromMidline, float width), Entry> _strokes = new();
	private readonly List<(float scale, bool fromMidline, float width)> _unused = new();
	private IGeometryFactory? _factory;
	private int _generation;
	private bool _madeRoom;

	private sealed class Entry(IGeometry stroke, int generation)
	{
		public readonly IGeometry Stroke = stroke;
		public int Generation = generation;
	}

	/// <summary>The strokes built so far, kept or not.</summary>
	internal int BuildCount { get; private set; }

	/// <summary>The strokes reused from an earlier recording so far.</summary>
	internal int HitCount { get; private set; }

	/// <summary>The strokes kept for the next recording.</summary>
	internal int Count => _strokes.Count;

	/// <summary>The entries looked at to release strokes so far.</summary>
	internal long ScanSteps { get; private set; }

	internal IEnumerable<IGeometry> KeptStrokesForTesting
	{
		get
		{
			foreach (var entry in _strokes.Values)
			{
				yield return entry.Stroke;
			}
		}
	}

	public void Draw(IDrawingSession session, Color color, List<SpellCheckSquiggle> squiggles)
	{
		if (!ReferenceEquals(_factory, GeometryFactory.Current))
		{
			Clear();
			_factory = GeometryFactory.Current;
		}

		_generation++;
		_madeRoom = false;
		List<IGeometry>? ownStrokes = null;
		try
		{
			foreach (var squiggle in squiggles)
			{
				var chunkWidth = 2 * StepScale * squiggle.Scale * ChunkPeriods;
				if (squiggle.Width <= 2 * chunkWidth)
				{
					DrawPiece(session, color, squiggle, 0, squiggle.Width, fromMidline: true, ref ownStrokes);
					continue;
				}

				// Every chunk after the first starts and ends on the same crest, so they share one geometry and meet
				// where the single path would have passed; their round caps overlap into its round join.
				DrawPiece(session, color, squiggle, 0, chunkWidth, fromMidline: true, ref ownStrokes);
				var count = (int)((squiggle.Width - chunkWidth) / chunkWidth);
				var chunk = GetStroke(squiggle.Scale, fromMidline: false, chunkWidth, ref ownStrokes);
				var instances = ArrayPool<PathInstance>.Shared.Rent(count);
				for (var i = 0; i < count; i++)
				{
					instances[i] = new PathInstance(chunk, new Vector2(squiggle.Left + (i + 1) * chunkWidth, squiggle.MidY));
				}

				session.DrawPaths(instances.AsSpan(0, count), color);
				ArrayPool<PathInstance>.Shared.Return(instances, clearArray: true);

				var x = (count + 1) * chunkWidth;
				if (x < squiggle.Width)
				{
					DrawPiece(session, color, squiggle, x, squiggle.Width - x, fromMidline: false, ref ownStrokes);
				}
			}
		}
		finally
		{
			if (ownStrokes is not null)
			{
				foreach (var stroke in ownStrokes)
				{
					stroke.Dispose();
				}
			}

			ReleaseUnused();
		}
	}

	// Lets go of the strokes this recording hasn't used.
	private void ReleaseUnused()
	{
		ScanSteps += _strokes.Count;
		foreach (var (key, entry) in _strokes)
		{
			if (entry.Generation != _generation)
			{
				entry.Stroke.Dispose();
				_unused.Add(key);
			}
		}

		foreach (var key in _unused)
		{
			_strokes.Remove(key);
		}

		_unused.Clear();
	}

	private void DrawPiece(IDrawingSession session, Color color, SpellCheckSquiggle squiggle, float x, float width, bool fromMidline, ref List<IGeometry>? ownStrokes)
		=> session.DrawPath(GetStroke(squiggle.Scale, fromMidline, width, ref ownStrokes), color, new Vector2(squiggle.Left + x, squiggle.MidY));

	// The stroke of a piece of wave starting at the origin, on the midline or on the lower crest.
	private IGeometry GetStroke(float scale, bool fromMidline, float width, ref List<IGeometry>? ownStrokes)
	{
		var key = (scale, fromMidline, width);
		if (_strokes.TryGetValue(key, out var entry))
		{
			if (entry.Generation != _generation)
			{
				HitCount++;
				entry.Generation = _generation;
			}

			return entry.Stroke;
		}

		var stroke = BuildStroke(scale, fromMidline, width);
		BuildCount++;
		if (_strokes.Count >= MaxCount && !_madeRoom)
		{
			_madeRoom = true;
			ReleaseUnused();
		}

		if (_strokes.Count < MaxCount)
		{
			_strokes[key] = new Entry(stroke, _generation);
		}
		else
		{
			(ownStrokes ??= new()).Add(stroke);
		}

		return stroke;
	}

	private static IGeometry BuildStroke(float scale, bool fromMidline, float width)
	{
		using var path = BuildPath(width, scale, fromMidline);
		// Widened here rather than handed to StrokePath, which implies flat caps: the wave has round joins and caps.
		return path.GetStrokeFillGeometry(new StrokeStyle
		{
			Thickness = scale,
			StartCap = StrokeCap.Round,
			EndCap = StrokeCap.Round,
			LineJoin = StrokeJoin.Round,
		});
	}

	/// <summary>
	/// Builds a single continuous spell-check zigzag from 0 to <paramref name="right"/> about the midline y = 0.
	/// The wave phase is anchored at the left edge and the trailing partial half-wave is truncated by
	/// interpolation instead of snapping back to the midline, so the wave stays regular no matter where it ends.
	/// <paramref name="fromMidline"/> false starts on the lower crest instead, where the wave is after any whole
	/// number of periods.
	/// </summary>
	private static IGeometry BuildPath(float right, float scale, bool fromMidline)
	{
		var step = StepScale * scale;
		var amplitude = AmplitudeScale * scale;

		var path = GeometryFactory.Current.CreatePathBuilder();
		var x = 0f;
		var lastY = fromMidline ? 0 : amplitude;
		path.MoveTo(new Vector2(x, lastY));
		var up = true;
		while (x + step < right)
		{
			x += step;
			lastY = up ? -amplitude : amplitude;
			path.LineTo(new Vector2(x, lastY));
			up = !up;
		}

		if (x < right)
		{
			var targetY = up ? -amplitude : amplitude;
			path.LineTo(new Vector2(right, lastY + (targetY - lastY) * ((right - x) / step)));
		}

		return path.Build();
	}

	/// <summary>Releases every stroke, for when there is nothing to draw.</summary>
	public void Clear()
	{
		foreach (var entry in _strokes.Values)
		{
			entry.Stroke.Dispose();
		}

		_strokes.Clear();
	}

	public void Dispose() => Clear();
}
