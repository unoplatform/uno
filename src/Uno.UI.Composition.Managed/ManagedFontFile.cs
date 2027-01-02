#nullable enable

using System;
using System.Collections.Generic;
using System.IO;
using Windows.UI.Text;

namespace Uno.UI.Composition.Drawing;

/// <summary>A font file held in one array, with its faces shared by every font built from it.</summary>
internal sealed class ManagedFontFile : IFontFile
{
	private readonly byte[] _data;
	private readonly Dictionary<int, ManagedFontFace> _faces = new();

	public ManagedFontFile(byte[] data) => _data = data;

	public static ManagedFontFile Load(Stream stream)
	{
		if (stream is MemoryStream { Position: 0 } memory && memory.TryGetBuffer(out var segment) && segment.Offset == 0 && segment.Count == segment.Array!.Length)
		{
			return new(segment.Array);
		}

		if (stream.CanSeek)
		{
			var data = new byte[checked((int)(stream.Length - stream.Position))];
			stream.ReadExactly(data);
			return new(data);
		}

		using MemoryStream copy = new();
		stream.CopyTo(copy);
		return new(copy.ToArray());
	}

	public ManagedFontFace GetFace(int ttcIndex)
	{
		lock (_faces)
		{
			if (!_faces.TryGetValue(ttcIndex, out var face))
			{
				_faces[ttcIndex] = face = new ManagedFontFace(_data, ttcIndex);
			}

			return face;
		}
	}

	public IFont? CreateFont(string? familyNameHint, FontWeight weight, FontStretch stretch, FontStyle style, float fontSize)
	{
		var face = GetFace(ManagedFontProvider.FindFace(_data, familyNameHint));
		return ManagedFont.TryCreate(face, fontSize, VariationPosition.Create(face.Axes, weight, stretch, style), out var font) ? font : null;
	}

	public void Dispose()
	{
	}
}
