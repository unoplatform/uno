#nullable enable

using System;
using System.Collections.Generic;
using System.Numerics;
using Uno.Foundation.Logging;
using Windows.UI.Text;
using HbVariation = HarfBuzzSharp.Variation;

namespace Uno.UI.Composition.Drawing;

// Variable font support: the requested weight/stretch/style is mapped onto the font's axes ('fvar'), HarfBuzz
// supplies the normalized coordinates and the varied advances, and the outline deltas ('gvar') are applied here.
internal sealed partial class ManagedFont
{
	private const uint FvarTable = 0x66766172;
	private const uint GvarTable = 0x67766172;
	private const uint WeightAxis = 0x77676874; // 'wght'
	private const uint WidthAxis = 0x77647468;  // 'wdth'
	private const uint ItalicAxis = 0x6974616C; // 'ital'
	private const uint SlantAxis = 0x736C6E74;  // 'slnt'

	private HbVariation[]? _variations;

	// Normalized (F2Dot14) axis coordinates, or null at the font's default instance.
	private int[]? _coords;
	private int _gvar;

	/// <summary>
	/// Same as <see cref="TryCreate(byte[], int, float, out ManagedFont)"/>, with a variable font positioned on its
	/// axes to match the requested style. A static font is returned as is.
	/// </summary>
	public static bool TryCreate(byte[] data, int ttcIndex, float pixelSize, FontWeight weight, FontStretch stretch, FontStyle style, out ManagedFont font)
	{
		if (!TryCreate(data, ttcIndex, pixelSize, out font))
		{
			return false;
		}

		try
		{
			font.PositionOnAxes(weight, stretch, style);
		}
		catch (Exception e) when (e is IndexOutOfRangeException or ArgumentException or InvalidOperationException)
		{
			// Malformed variation tables: keep the default instance.
			if (typeof(ManagedFont).Log().IsEnabled(LogLevel.Debug))
			{
				typeof(ManagedFont).Log().Debug($"Could not position the font on its variation axes, using its default instance: {e}");
			}

			font._variations = null;
			font._coords = null;
			font._hbFont = null;
		}

		return true;
	}

	/// <summary>Whether the font file has variation axes.</summary>
	internal static bool HasVariationAxes(byte[] data, int sfntOffset) => FindTable(data, sfntOffset, FvarTable) != 0;

	private void PositionOnAxes(FontWeight weight, FontStretch stretch, FontStyle style)
	{
		var fvar = FindTable(_data, _sfntOffset, FvarTable);
		if (fvar == 0)
		{
			return;
		}

		var axes = fvar + U16(_data, fvar + 4);
		var axisCount = U16(_data, fvar + 8);
		var axisSize = U16(_data, fvar + 10);

		List<HbVariation>? variations = null;
		for (var i = 0; i < axisCount; i++)
		{
			var axis = axes + i * axisSize;
			var tag = U32(_data, axis);
			float target;
			switch (tag)
			{
				case WeightAxis:
					target = weight.Weight;
					break;
				case WidthAxis:
					target = ToVariableFontWidth(stretch);
					break;
				case ItalicAxis:
					target = style == FontStyle.Italic ? 1f : 0f;
					break;
				case SlantAxis:
					// Counter-clockwise degrees, so a typical oblique sits around -10.
					target = style is FontStyle.Italic or FontStyle.Oblique ? -10f : 0f;
					break;
				default:
					continue;
			}

			var min = Fixed(axis + 4);
			var defaultValue = Fixed(axis + 8);
			var max = Fixed(axis + 12);
			target = Math.Clamp(target, Math.Min(min, max), Math.Max(min, max));
			if (Math.Abs(target - defaultValue) >= 0.01f)
			{
				(variations ??= new()).Add(new HbVariation { Tag = tag, Value = target });
			}
		}

		if (variations is null)
		{
			return;
		}

		_variations = variations.ToArray();
		var coords = GetHarfBuzzFont().VariationCoordsNormalized;
		if (Array.Exists(coords, c => c != 0))
		{
			_coords = coords;
			_gvar = FindTable(_data, _sfntOffset, GvarTable);
		}
	}

	private float Fixed(int offset) => (int)U32(_data, offset) / 65536f;

	private static float ToVariableFontWidth(FontStretch stretch) => stretch switch
	{
		FontStretch.UltraCondensed => 50f,
		FontStretch.ExtraCondensed => 62.5f,
		FontStretch.Condensed => 75f,
		FontStretch.SemiCondensed => 87.5f,
		FontStretch.SemiExpanded => 112.5f,
		FontStretch.Expanded => 125f,
		FontStretch.ExtraExpanded => 150f,
		FontStretch.UltraExpanded => 200f,
		_ => 100f,
	};

	private static int FindTable(byte[] data, int sfntOffset, uint tag)
	{
		if (sfntOffset < 0 || sfntOffset + 12 > data.Length)
		{
			return 0;
		}

		var numTables = U16(data, sfntOffset + 4);
		var dir = sfntOffset + 12;
		for (var i = 0; i < numTables && dir + 16 <= data.Length; i++, dir += 16)
		{
			if (U32(data, dir) == tag)
			{
				return (int)U32(data, dir + 8);
			}
		}

		return 0;
	}

	/// <summary>
	/// The 'gvar' deltas of <paramref name="glyph"/> at the current axis position, one per point (or per component of
	/// a composite glyph), or null when the glyph doesn't vary. <paramref name="xs"/>, <paramref name="ys"/> and
	/// <paramref name="endPts"/> describe a simple glyph, whose unlisted points are interpolated from their neighbours.
	/// </summary>
	private Vector2[]? GetGlyphDeltas(ushort glyph, int pointCount, float[]? xs, float[]? ys, int[]? endPts)
	{
		if (_coords is not { } coords || _gvar == 0 || pointCount == 0)
		{
			return null;
		}

		try
		{
			var d = _data;
			var axisCount = U16(d, _gvar + 4);
			if (axisCount != coords.Length || glyph >= U16(d, _gvar + 12))
			{
				return null;
			}

			var sharedTupleCount = U16(d, _gvar + 6);
			var sharedTuples = _gvar + (int)U32(d, _gvar + 8);
			var dataArray = _gvar + (int)U32(d, _gvar + 16);
			var offsets = _gvar + 20;
			int start, end;
			if ((U16(d, _gvar + 14) & 1) != 0)
			{
				start = (int)U32(d, offsets + glyph * 4);
				end = (int)U32(d, offsets + (glyph + 1) * 4);
			}
			else
			{
				start = U16(d, offsets + glyph * 2) * 2;
				end = U16(d, offsets + (glyph + 1) * 2) * 2;
			}

			if (end <= start)
			{
				return null;
			}

			var glyphData = dataArray + start;
			var tupleCountField = U16(d, glyphData);
			var tupleCount = tupleCountField & 0x0FFF;
			var serialized = glyphData + U16(d, glyphData + 2);
			var header = glyphData + 4;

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
				var size = U16(d, header);
				var index = U16(d, header + 2);
				header += 4;

				int peak;
				if ((index & 0x8000) != 0) // EMBEDDED_PEAK_TUPLE
				{
					peak = header;
					header += axisCount * 2;
				}
				else
				{
					var shared = index & 0x0FFF;
					if (shared >= sharedTupleCount)
					{
						return null;
					}

					peak = sharedTuples + shared * axisCount * 2;
				}

				var intermediate = -1;
				if ((index & 0x4000) != 0) // INTERMEDIATE_REGION
				{
					intermediate = header;
					header += axisCount * 4;
				}

				var p = serialized;
				serialized += size;

				var scalar = TupleScalar(peak, intermediate, coords);
				if (scalar == 0f)
				{
					continue;
				}

				var points = (index & 0x2000) != 0 ? ReadPackedPoints(ref p) : sharedPoints; // PRIVATE_POINT_NUMBERS
				var count = points?.Length ?? total;
				if (count > total)
				{
					return null;
				}

				ReadPackedDeltas(ref p, dx, count);
				ReadPackedDeltas(ref p, dy, count);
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
		catch (IndexOutOfRangeException)
		{
			// Truncated variation data: keep the default outline.
			return null;
		}
	}

	// How much of a tuple's deltas apply at the current position: 1 at its peak, fading linearly to 0 at the
	// edges of its region.
	private float TupleScalar(int peak, int intermediate, int[] coords)
	{
		var scalar = 1f;
		for (var axis = 0; axis < coords.Length; axis++)
		{
			var peakValue = S16(_data, peak + axis * 2);
			if (peakValue == 0)
			{
				continue; // The tuple doesn't depend on this axis.
			}

			var value = coords[axis];
			if (value == 0)
			{
				return 0f;
			}

			if (value == peakValue)
			{
				continue;
			}

			if (intermediate >= 0)
			{
				var regionStart = S16(_data, intermediate + axis * 2);
				var regionEnd = S16(_data, intermediate + (coords.Length + axis) * 2);
				if (value <= regionStart || value >= regionEnd)
				{
					return 0f;
				}

				scalar *= value < peakValue
					? (float)(value - regionStart) / (peakValue - regionStart)
					: (float)(regionEnd - value) / (regionEnd - peakValue);
			}
			else
			{
				if ((value < 0) != (peakValue < 0) || Math.Abs(value) > Math.Abs(peakValue))
				{
					return 0f;
				}

				scalar *= (float)value / peakValue;
			}
		}

		return scalar;
	}

	// Returns null when the deltas cover every point.
	private int[]? ReadPackedPoints(ref int p)
	{
		int count = _data[p++];
		if (count == 0)
		{
			return null;
		}

		if ((count & 0x80) != 0)
		{
			count = ((count & 0x7F) << 8) | _data[p++];
		}

		var points = new int[count];
		var point = 0;
		for (var i = 0; i < count;)
		{
			var control = _data[p++];
			var words = (control & 0x80) != 0;
			for (var run = (control & 0x7F) + 1; run > 0 && i < count; run--)
			{
				if (words)
				{
					point += U16(_data, p);
					p += 2;
				}
				else
				{
					point += _data[p++];
				}

				points[i++] = point;
			}
		}

		return points;
	}

	private void ReadPackedDeltas(ref int p, float[] deltas, int count)
	{
		for (var i = 0; i < count;)
		{
			var control = _data[p++];
			var run = (control & 0x3F) + 1;
			if ((control & 0x80) != 0) // DELTAS_ARE_ZERO
			{
				for (; run > 0 && i < count; run--)
				{
					deltas[i++] = 0f;
				}
			}
			else if ((control & 0x40) != 0) // DELTAS_ARE_WORDS
			{
				for (; run > 0 && i < count; run--, p += 2)
				{
					deltas[i++] = S16(_data, p);
				}
			}
			else
			{
				for (; run > 0 && i < count; run--)
				{
					deltas[i++] = (sbyte)_data[p++];
				}
			}
		}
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
