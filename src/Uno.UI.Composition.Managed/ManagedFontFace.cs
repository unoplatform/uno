#nullable enable

using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using Uno.Foundation.Logging;
using Windows.UI.Text;
using HbBlob = HarfBuzzSharp.Blob;
using HbFace = HarfBuzzSharp.Face;
using HbVariation = HarfBuzzSharp.Variation;

namespace Uno.UI.Composition.Drawing;

/// <summary>A variation axis that a font property maps to.</summary>
internal readonly record struct VariationAxis(uint Tag, float Min, float Default, float Max)
{
	public float GetPosition(FontWeight weight, FontStretch stretch, FontStyle style)
		=> VariableFontAxes.GetPosition(Tag, Min, Default, Max, weight, stretch, style);
}

/// <summary>
/// The position of a font on its style axes, 0 for an axis it lacks. Styles that clamp to the same position are the
/// same instance, so this is what fonts are cached by.
/// </summary>
internal readonly record struct VariationPosition(float Weight, float Width, float Italic, float Slant)
{
	public static VariationPosition Create(VariationAxis[] axes, FontWeight weight, FontStretch stretch, FontStyle style)
	{
		var position = default(VariationPosition);
		foreach (var axis in axes)
		{
			position = position.With(axis.Tag, axis.GetPosition(weight, stretch, style));
		}

		return position;
	}

	public static VariationPosition CreateDefault(VariationAxis[] axes)
	{
		var position = default(VariationPosition);
		foreach (var axis in axes)
		{
			position = position.With(axis.Tag, axis.Default);
		}

		return position;
	}

	/// <summary>The axes that are away from their default, or null at the default instance.</summary>
	public HbVariation[]? ToVariations(VariationAxis[] axes)
	{
		List<HbVariation>? variations = null;
		foreach (var axis in axes)
		{
			var value = axis.Tag switch
			{
				VariableFontAxes.Weight => Weight,
				VariableFontAxes.Width => Width,
				VariableFontAxes.Italic => Italic,
				_ => Slant,
			};
			if (value != axis.Default)
			{
				(variations ??= new()).Add(new HbVariation { Tag = axis.Tag, Value = value });
			}
		}

		return variations?.ToArray();
	}

	private VariationPosition With(uint tag, float value) => tag switch
	{
		VariableFontAxes.Weight => this with { Weight = value },
		VariableFontAxes.Width => this with { Width = value },
		VariableFontAxes.Italic => this with { Italic = value },
		_ => this with { Slant = value },
	};
}

/// <summary>One face of a font file: what the fonts of every size and style built from it share.</summary>
internal sealed class ManagedFontFace
{
	private const uint FvarTable = 0x66766172;
	private const uint GvarTable = 0x67766172;
	private const uint NameTable = 0x6E616D65;

	private readonly object _gate = new();
	private readonly int _gvar;
	private readonly int _gvarLength;
	private HbFace? _harfBuzzFace;
	private bool _glyphVariationsFailed;

	public ManagedFontFace(byte[] data, int ttcIndex)
	{
		Data = data;
		SfntOffset = GetSfntOffset(data, ttcIndex);
		Axes = ReadAxes(data, SfntOffset);
		if (Axes.Length > 0)
		{
			TryFindTable(data, SfntOffset, GvarTable, out _gvar, out _gvarLength);
		}
	}

	public byte[] Data { get; }

	/// <summary>Offset of the sfnt table directory within <see cref="Data"/> (past the ttc header for a collection).</summary>
	public int SfntOffset { get; }

	public VariationAxis[] Axes { get; }

	/// <summary>The 'gvar' table, empty when the outlines don't vary or the table turned out to be malformed.</summary>
	public ReadOnlySpan<byte> GlyphVariations => _glyphVariationsFailed ? default : Data.AsSpan(_gvar, _gvarLength);

	/// <summary>Stops reading 'gvar', so a malformed table costs one exception and one log entry.</summary>
	public void DisableGlyphVariations(ushort glyph, Exception reason)
	{
		_glyphVariationsFailed = true;
		if (this.Log().IsEnabled(LogLevel.Warning))
		{
			this.Log().Warn($"The variations of glyph {glyph} in font '{ReadFamilyName(Data, SfntOffset)}' can't be read, so its glyphs are drawn in the default style, with the spacing of the requested one: {reason.Message}");
		}
	}

	public HbFace GetHarfBuzzFace(int unitsPerEm)
	{
		lock (_gate)
		{
			if (_harfBuzzFace is null)
			{
				// HarfBuzz keeps the callback alive, so it must not capture this object: the face would never be finalized.
				var data = Data;
				var sfntOffset = SfntOffset;
				_harfBuzzFace = new HbFace((_, tag) => CreateTableBlob(data, sfntOffset, (uint)tag)) { UnitsPerEm = unitsPerEm };
			}

			return _harfBuzzFace;
		}
	}

	/// <summary>Returns the bytes of the sfnt table with the given tag, or null if absent.</summary>
	public static byte[]? ReadTable(byte[] data, int sfntOffset, uint tag)
		=> TryFindTable(data, sfntOffset, tag, out var offset, out var length, allowTruncated: false)
			? data.AsSpan(offset, length).ToArray()
			: null;

	/// <summary>The style axes of the face, empty for a static font.</summary>
	public static VariationAxis[] ReadAxes(byte[] data, int sfntOffset)
	{
		if (!TryFindTable(data, sfntOffset, FvarTable, out var offset, out var length))
		{
			return [];
		}

		try
		{
			ReadOnlySpan<byte> fvar = data.AsSpan(offset, length);
			var axesOffset = ManagedFont.U16(fvar, 4);
			var axisCount = ManagedFont.U16(fvar, 8);
			var axisSize = ManagedFont.U16(fvar, 10);

			List<VariationAxis> axes = new();
			for (var i = 0; i < axisCount; i++)
			{
				var axis = fvar[(axesOffset + i * axisSize)..];
				var tag = ManagedFont.U32(axis, 0);
				if (tag is VariableFontAxes.Weight or VariableFontAxes.Width or VariableFontAxes.Italic or VariableFontAxes.Slant)
				{
					var defaultValue = Fixed(axis, 8);
					axes.Add(new(tag, Math.Min(Fixed(axis, 4), defaultValue), defaultValue, Math.Max(Fixed(axis, 12), defaultValue)));
				}
			}

			return axes.ToArray();
		}
		catch (ArgumentOutOfRangeException)
		{
			if (typeof(ManagedFontFace).Log().IsEnabled(LogLevel.Warning))
			{
				typeof(ManagedFontFace).Log().Warn($"The variation axes of font '{ReadFamilyName(data, sfntOffset)}' can't be read, so it is always drawn in its default style.");
			}

			return [];
		}
	}

	private static float Fixed(ReadOnlySpan<byte> data, int offset) => (int)ManagedFont.U32(data, offset) / 65536f;

	private static string ReadFamilyName(byte[] data, int sfntOffset)
		=> TryFindTable(data, sfntOffset, NameTable, out var offset, out _) ? ManagedFont.ParseFamilyName(data, offset) : string.Empty;

	private static int GetSfntOffset(byte[] data, int ttcIndex)
	{
		if (data.Length < 16 || ManagedFont.U32(data, 0) != 0x74746366) // 'ttcf'
		{
			return 0;
		}

		var count = (int)ManagedFont.U32(data, 8);
		var entry = 12L + (ttcIndex >= 0 && ttcIndex < count ? ttcIndex : 0) * 4L;
		return entry + 4 <= data.Length ? (int)ManagedFont.U32(data, (int)entry) : data.Length;
	}

	/// <summary>Finds a table, with <paramref name="length"/> cut at the end of the file when a truncated one is allowed.</summary>
	private static bool TryFindTable(byte[] data, int sfntOffset, uint tag, out int offset, out int length, bool allowTruncated = true)
	{
		offset = length = 0;
		if (sfntOffset < 0 || sfntOffset > data.Length - 12)
		{
			return false;
		}

		var numTables = ManagedFont.U16(data, sfntOffset + 4);
		var record = sfntOffset + 12;
		for (var i = 0; i < numTables && record + 16 <= data.Length; i++, record += 16)
		{
			if (ManagedFont.U32(data, record) != tag)
			{
				continue;
			}

			long start = ManagedFont.U32(data, record + 8);
			long end = start + ManagedFont.U32(data, record + 12);
			if (start >= data.Length || (end > data.Length && !allowTruncated))
			{
				return false;
			}

			offset = (int)start;
			length = (int)(Math.Min(end, data.Length) - start);
			return true;
		}

		return false;
	}

	private static HbBlob? CreateTableBlob(byte[] data, int sfntOffset, uint tag)
	{
		var bytes = ReadTable(data, sfntOffset, tag);
		if (bytes is not { Length: > 0 })
		{
			return null;
		}

		var handle = GCHandle.Alloc(bytes, GCHandleType.Pinned);
		return new HbBlob(handle.AddrOfPinnedObject(), bytes.Length, HarfBuzzSharp.MemoryMode.ReadOnly, handle.Free);
	}
}
