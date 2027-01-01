#nullable enable

using System;
using System.IO;
using System.Numerics;

namespace Uno.UI.Composition.Drawing;

// Variable font support: the requested weight/stretch/style is mapped onto the font's axes ('fvar'), HarfBuzz
// supplies the normalized coordinates and the varied advances, and the outline deltas ('gvar') are applied here.
internal sealed partial class ManagedFont
{
	// Normalized (F2Dot14) axis coordinates, or null at the font's default instance.
	private int[]? _coords;

	/// <summary>
	/// Same as <see cref="TryCreate(byte[], int, float, out ManagedFont)"/>, with the font at a position on its variation axes.
	/// </summary>
	public static bool TryCreate(ManagedFontFace face, float pixelSize, in VariationPosition position, out ManagedFont font)
	{
		if (!TryCreate(face, pixelSize, out font))
		{
			return false;
		}

		if (position.ToVariations(face.Axes) is { } variations)
		{
			var harfBuzzFont = font.GetHarfBuzzFont();
			harfBuzzFont.SetVariations(variations);
			var coords = harfBuzzFont.VariationCoordsNormalized;
			if (Array.Exists(coords, c => c != 0))
			{
				font._coords = coords;
			}
		}

		return true;
	}

	/// <summary>
	/// The 'gvar' deltas of <paramref name="glyph"/> at the current axis position, one per point (or per component of
	/// a composite glyph), or null when the glyph doesn't vary. <paramref name="xs"/>, <paramref name="ys"/> and
	/// <paramref name="endPts"/> describe a simple glyph, whose unlisted points are interpolated from their neighbours.
	/// </summary>
	private Vector2[]? GetGlyphDeltas(ushort glyph, int pointCount, float[]? xs, float[]? ys, int[]? endPts)
	{
		if (_coords is not { } coords || pointCount == 0 || _face.GlyphVariations is not { Length: > 0 } gvar)
		{
			return null;
		}

		try
		{
			return ReadGlyphDeltas(gvar, glyph, coords, pointCount, xs, ys, endPts);
		}
		catch (Exception e) when (e is ArgumentException or IndexOutOfRangeException or InvalidDataException)
		{
			_face.DisableGlyphVariations(glyph, e);
			return null;
		}
	}

	// Each level reads from its own slice (table, glyph, tuple), so malformed data throws instead of reading its neighbours.
	private static Vector2[]? ReadGlyphDeltas(ReadOnlySpan<byte> gvar, ushort glyph, int[] coords, int pointCount, float[]? xs, float[]? ys, int[]? endPts)
	{
		var axisCount = U16(gvar, 4);
		if (axisCount != coords.Length || glyph >= U16(gvar, 12))
		{
			throw new InvalidDataException("'gvar' doesn't match the axes or glyphs of the font.");
		}

		var sharedTupleCount = U16(gvar, 6);
		var sharedTuples = U32(gvar, 8);
		var dataArray = U32(gvar, 16);
		var offsets = gvar[20..];
		long start, end;
		if ((U16(gvar, 14) & 1) != 0)
		{
			start = U32(offsets, glyph * 4);
			end = U32(offsets, (glyph + 1) * 4);
		}
		else
		{
			start = U16(offsets, glyph * 2) * 2;
			end = U16(offsets, (glyph + 1) * 2) * 2;
		}

		if (end == start)
		{
			return null;
		}

		if (end < start || dataArray + end > gvar.Length)
		{
			throw new InvalidDataException("The glyph data is outside 'gvar'.");
		}

		var glyphData = gvar[(int)(dataArray + start)..(int)(dataArray + end)];
		var tupleCountField = U16(glyphData, 0);
		var tupleCount = tupleCountField & 0x0FFF;
		var serialized = glyphData[U16(glyphData, 2)..];
		var header = glyphData[4..];

		// The four phantom points (metrics) follow the outline points.
		var total = pointCount + 4;

		int[]? sharedPoints = null;
		if ((tupleCountField & 0x8000) != 0)
		{
			sharedPoints = ReadPackedPoints(ref serialized);
		}

		var result = new Vector2[pointCount];
		var dx = new float[total];
		var dy = new float[total];
		float[]? tupleX = null, tupleY = null;
		bool[]? touched = null;
		var varied = false;

		for (var t = 0; t < tupleCount; t++)
		{
			var size = U16(header, 0);
			var index = U16(header, 2);
			header = header[4..];

			ReadOnlySpan<byte> peak;
			if ((index & 0x8000) != 0) // EMBEDDED_PEAK_TUPLE
			{
				peak = header[..(axisCount * 2)];
				header = header[(axisCount * 2)..];
			}
			else
			{
				var shared = index & 0x0FFF;
				if (shared >= sharedTupleCount || sharedTuples > gvar.Length)
				{
					throw new InvalidDataException("A tuple refers to a missing shared one.");
				}

				peak = gvar[(int)sharedTuples..].Slice(shared * axisCount * 2, axisCount * 2);
			}

			ReadOnlySpan<byte> intermediate = default;
			if ((index & 0x4000) != 0) // INTERMEDIATE_REGION
			{
				intermediate = header[..(axisCount * 4)];
				header = header[(axisCount * 4)..];
			}

			var tuple = serialized[..size];
			serialized = serialized[size..];

			var scalar = TupleScalar(peak, intermediate, coords);
			if (scalar == 0f)
			{
				continue;
			}

			var points = (index & 0x2000) != 0 ? ReadPackedPoints(ref tuple) : sharedPoints; // PRIVATE_POINT_NUMBERS
			var count = points?.Length ?? total;
			if (count > total)
			{
				throw new InvalidDataException("A tuple lists more points than the glyph has.");
			}

			ReadPackedDeltas(ref tuple, dx, count);
			ReadPackedDeltas(ref tuple, dy, count);
			varied = true;

			if (points is null)
			{
				for (var i = 0; i < pointCount; i++)
				{
					result[i] += new Vector2(dx[i], dy[i]) * scalar;
				}

				continue;
			}

			tupleX ??= new float[pointCount];
			tupleY ??= new float[pointCount];
			touched ??= new bool[pointCount];
			Array.Clear(tupleX);
			Array.Clear(tupleY);
			Array.Clear(touched);
			for (var i = 0; i < points.Length; i++)
			{
				var point = points[i];
				if (point < pointCount)
				{
					tupleX[point] = dx[i];
					tupleY[point] = dy[i];
					touched[point] = true;
				}
			}

			if (xs is not null && ys is not null && endPts is not null)
			{
				InterpolateUntouched(tupleX, xs, touched, endPts);
				InterpolateUntouched(tupleY, ys, touched, endPts);
			}

			for (var i = 0; i < pointCount; i++)
			{
				result[i] += new Vector2(tupleX[i], tupleY[i]) * scalar;
			}
		}

		return varied ? result : null;
	}

	// How much of a tuple's deltas apply at the current position: 1 at its peak, fading linearly to 0 at the
	// edges of its region.
	private static float TupleScalar(ReadOnlySpan<byte> peak, ReadOnlySpan<byte> intermediate, int[] coords)
	{
		var scalar = 1f;
		for (var axis = 0; axis < coords.Length; axis++)
		{
			var peakValue = S16(peak, axis * 2);
			if (peakValue == 0)
			{
				continue; // The tuple doesn't depend on this axis.
			}

			var value = coords[axis];
			if (!intermediate.IsEmpty)
			{
				var regionStart = S16(intermediate, axis * 2);
				var regionEnd = S16(intermediate, (coords.Length + axis) * 2);
				if (regionStart > peakValue || peakValue > regionEnd || (regionStart < 0 && regionEnd > 0))
				{
					continue; // Invalid region: the axis is ignored.
				}

				if (value == peakValue)
				{
					continue;
				}

				if (value <= regionStart || value >= regionEnd)
				{
					return 0f;
				}

				scalar *= value < peakValue
					? (float)(value - regionStart) / (peakValue - regionStart)
					: (float)(regionEnd - value) / (regionEnd - peakValue);
			}
			else if (value != peakValue)
			{
				if (value == 0 || (value < 0) != (peakValue < 0) || Math.Abs(value) > Math.Abs(peakValue))
				{
					return 0f;
				}

				scalar *= (float)value / peakValue;
			}
		}

		return scalar;
	}

	// Returns null when the deltas cover every point.
	private static int[]? ReadPackedPoints(ref ReadOnlySpan<byte> data)
	{
		int count = ReadByte(ref data);
		if (count == 0)
		{
			return null;
		}

		if ((count & 0x80) != 0)
		{
			count = ((count & 0x7F) << 8) | ReadByte(ref data);
		}

		if (count > data.Length)
		{
			throw new InvalidDataException("The point numbers run past their tuple."); // Each takes a byte or more.
		}

		var points = new int[count];
		var point = 0;
		for (var i = 0; i < count;)
		{
			var control = ReadByte(ref data);
			var words = (control & 0x80) != 0;
			for (var run = (control & 0x7F) + 1; run > 0 && i < count; run--)
			{
				point += words ? (ushort)ReadInt16(ref data) : ReadByte(ref data);
				points[i++] = point;
			}
		}

		return points;
	}

	private static void ReadPackedDeltas(ref ReadOnlySpan<byte> data, float[] deltas, int count)
	{
		for (var i = 0; i < count;)
		{
			var control = ReadByte(ref data);
			for (var run = (control & 0x3F) + 1; run > 0 && i < count; run--)
			{
				deltas[i++] = (control & 0x80) != 0 ? 0f // DELTAS_ARE_ZERO
					: (control & 0x40) != 0 ? ReadInt16(ref data) // DELTAS_ARE_WORDS
					: (sbyte)ReadByte(ref data);
			}
		}
	}

	private static byte ReadByte(ref ReadOnlySpan<byte> data)
	{
		var value = data[0];
		data = data[1..];
		return value;
	}

	private static short ReadInt16(ref ReadOnlySpan<byte> data)
	{
		var value = S16(data, 0);
		data = data[2..];
		return value;
	}

	// A point the tuple doesn't list moves with its nearest listed neighbours on the same contour.
	private static void InterpolateUntouched(float[] deltas, float[] coordinates, bool[] touched, int[] endPts)
	{
		var start = 0;
		foreach (var end in endPts)
		{
			var first = -1;
			for (var i = start; i <= end; i++)
			{
				if (touched[i])
				{
					first = i;
					break;
				}
			}

			if (first >= 0)
			{
				var previous = first;
				var index = first;
				do
				{
					index = index == end ? start : index + 1;
					if (!touched[index])
					{
						continue;
					}

					for (var j = previous == end ? start : previous + 1; j != index; j = j == end ? start : j + 1)
					{
						deltas[j] = Interpolate(coordinates[j], coordinates[previous], coordinates[index], deltas[previous], deltas[index]);
					}

					previous = index;
				}
				while (index != first);
			}

			start = end + 1;
		}
	}

	private static float Interpolate(float coordinate, float a, float b, float deltaA, float deltaB)
	{
		// Exact comparisons, as the 'gvar' rule states them: the coordinates are whole font units.
		if (a == b)
		{
			return deltaA == deltaB ? deltaA : 0f;
		}

		if (a > b)
		{
			(a, b) = (b, a);
			(deltaA, deltaB) = (deltaB, deltaA);
		}

		if (coordinate <= a)
		{
			return deltaA;
		}

		if (coordinate >= b)
		{
			return deltaB;
		}

		return deltaA + (deltaB - deltaA) * (coordinate - a) / (b - a);
	}
}
