#nullable enable

using System;
using System.Runtime.InteropServices;
using System.Threading;
using SkiaSharp;
using HbBlob = HarfBuzzSharp.Blob;
using HbFace = HarfBuzzSharp.Face;
using HbFont = HarfBuzzSharp.Font;

namespace Uno.UI.Composition.Drawing;

/// <summary>
/// The size-independent part of a font: one per typeface, shared by every <see cref="SkiaFont"/> of that typeface.
/// A new size only adds an <see cref="SKFont"/>, so animating FontSize doesn't re-read the sfnt tables per size.
/// </summary>
internal sealed class SkiaFontFace
{
	private static readonly uint _colrTag = Tag("COLR");
	private static readonly uint _cbdtTag = Tag("CBDT");
	private static readonly uint _sbixTag = Tag("sbix");
	private static readonly uint _svgTag = Tag("SVG ");

	// HarfBuzz shapes in font-design units at this fixed scale; SkiaFont converts the output to pixels for its size.
	internal const int ShapeScale = 512;

	private readonly object _hbGate = new();
	private HbFont? _hbFont;
	// Per block of 256 codepoints of the Basic Multilingual Plane, the ones the typeface has a glyph for; a block stays
	// null until one of its codepoints is asked for.
	private ulong[]?[]? _coverage;

	public SkiaFontFace(SKTypeface typeface)
	{
		Typeface = typeface;
		HasColorGlyphs = HasColorTables(typeface);
	}

	public SKTypeface Typeface { get; }

	public bool HasColorGlyphs { get; }

	public HbFont HarfBuzzFont
	{
		get
		{
			if (Volatile.Read(ref _hbFont) is { } existing)
			{
				return existing;
			}

			lock (_hbGate)
			{
				if (_hbFont is null)
				{
					var face = new HbFace((_, tag) => CreateTableBlob((uint)tag));
					face.UnitsPerEm = Typeface.UnitsPerEm;
					var font = new HbFont(face);
					font.SetScale(ShapeScale, ShapeScale);
					font.SetFunctionsOpenType();
					Volatile.Write(ref _hbFont, font);
				}

				return _hbFont;
			}
		}
	}

	// Text layout probes coverage per character (a SkiaSharp P/Invoke), which dominates short-label re-layout. A block of
	// the Basic Multilingual Plane is probed in one call, the first time one of its codepoints is asked for.
	public bool ContainsGlyph(int codepoint, SKFont font)
	{
		if ((uint)codepoint > 0xFFFF)
		{
			return font.ContainsGlyph(codepoint);
		}

		var blocks = Volatile.Read(ref _coverage);
		if (blocks is null)
		{
			Interlocked.CompareExchange(ref _coverage, new ulong[]?[256], null);
			blocks = _coverage!;
		}

		var block = Volatile.Read(ref blocks[codepoint >> 8]) ?? ProbeBlock(blocks, codepoint >> 8, font);
		var index = codepoint & 0xFF;
		return (block[index >> 6] & (1UL << (index & 63))) != 0;
	}

	private static ulong[] ProbeBlock(ulong[]?[] blocks, int blockIndex, SKFont font)
	{
		Span<int> codepoints = stackalloc int[256];
		Span<ushort> glyphs = stackalloc ushort[256];
		for (var index = 0; index < codepoints.Length; index++)
		{
			codepoints[index] = (blockIndex << 8) | index;
		}

		font.GetGlyphs(codepoints, glyphs);
		var block = new ulong[4];
		for (var index = 0; index < glyphs.Length; index++)
		{
			if (glyphs[index] != 0)
			{
				block[index >> 6] |= 1UL << (index & 63);
			}
		}

		Volatile.Write(ref blocks[blockIndex], block);
		return block;
	}

	public byte[]? ReadTable(uint tag)
	{
		// GetTableData throws when the table is absent (HarfBuzz probes optional tags), so size-check first.
		var fourByteTag = new SKFourByteTag(tag);
		var size = Typeface.GetTableSize(fourByteTag);
		if (size == 0)
		{
			return null;
		}

		var bytes = new byte[size];
		unsafe
		{
			fixed (byte* p = bytes)
			{
				if (!Typeface.TryGetTableData(fourByteTag, 0, size, (IntPtr)p))
				{
					return null;
				}
			}
		}

		return bytes;
	}

	private HbBlob? CreateTableBlob(uint tag)
	{
		if (ReadTable(tag) is not { } bytes)
		{
			return null;
		}

		var handle = GCHandle.Alloc(bytes, GCHandleType.Pinned);
		return new HbBlob(handle.AddrOfPinnedObject(), bytes.Length, HarfBuzzSharp.MemoryMode.ReadOnly, handle.Free);
	}

	// Whether the face has the sfnt tables HarfBuzz shapes with. A Type 1 or bitmap font opened through FreeType has none,
	// and GetTableTags throws for it.
	internal static bool HasFontTables(SKTypeface typeface)
		=> typeface.TryGetTableTags(out var tags) && tags is { Length: > 0 };

	private static bool HasColorTables(SKTypeface typeface)
	{
		if (!typeface.TryGetTableTags(out var tags) || tags is null)
		{
			return false;
		}

		foreach (var tag in tags)
		{
			if (tag == _colrTag || tag == _cbdtTag || tag == _sbixTag || tag == _svgTag)
			{
				return true;
			}
		}

		return false;
	}

	private static uint Tag(string tag) => (uint)((tag[0] << 24) | (tag[1] << 16) | (tag[2] << 8) | tag[3]);
}
