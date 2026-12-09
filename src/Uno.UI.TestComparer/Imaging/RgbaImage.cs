using System.Runtime.InteropServices;
using SkiaSharp;

namespace Uno.UI.TestComparer.Imaging;

/// <summary>
/// An image as unpremultiplied 8-bit RGBA, tightly packed rows.
/// </summary>
internal sealed class RgbaImage
{
	public RgbaImage(int width, int height)
		: this(width, height, new byte[width * height * 4])
	{
	}

	public RgbaImage(int width, int height, byte[] pixels)
	{
		if (pixels.Length != width * height * 4)
		{
			throw new ArgumentException($"Expected {width * height * 4} bytes for a {width}x{height} image, got {pixels.Length}.", nameof(pixels));
		}

		Width = width;
		Height = height;
		Pixels = pixels;
	}

	public int Width { get; }

	public int Height { get; }

	public byte[] Pixels { get; }

	public static RgbaImage Load(string path) => Decode(File.ReadAllBytes(path));

	public static RgbaImage Decode(byte[] encoded)
	{
		using SKMemoryStream stream = new(encoded);
		using var codec = SKCodec.Create(stream) ?? throw new InvalidDataException("Unsupported or corrupt image.");
		SKImageInfo info = new(codec.Info.Width, codec.Info.Height, SKColorType.Rgba8888, SKAlphaType.Unpremul);
		var result = codec.GetPixels(info, out var pixels);
		if (result is not (SKCodecResult.Success or SKCodecResult.IncompleteInput))
		{
			throw new InvalidDataException($"Failed to decode image: {result}.");
		}

		return new(info.Width, info.Height, pixels);
	}

	public RgbaImage Clone() => new(Width, Height, (byte[])Pixels.Clone());

	public (int R, int G, int B) GetPixel(int x, int y)
	{
		var i = (y * Width + x) * 4;
		return (Pixels[i], Pixels[i + 1], Pixels[i + 2]);
	}

	public void Fill(int x, int y, int width, int height, byte r, byte g, byte b)
	{
		for (var row = y; row < Math.Min(y + height, Height); row++)
		{
			for (var column = x; column < Math.Min(x + width, Width); column++)
			{
				var i = (row * Width + column) * 4;
				Pixels[i] = r;
				Pixels[i + 1] = g;
				Pixels[i + 2] = b;
				Pixels[i + 3] = 255;
			}
		}
	}

	public SKBitmap ToBitmap()
	{
		SKBitmap bitmap = new(new SKImageInfo(Width, Height, SKColorType.Rgba8888, SKAlphaType.Unpremul));
		Marshal.Copy(Pixels, 0, bitmap.GetPixels(), Pixels.Length);
		return bitmap;
	}

	public byte[] EncodePng()
	{
		using var bitmap = ToBitmap();
		using var data = bitmap.Encode(SKEncodedImageFormat.Png, 100);
		return data.ToArray();
	}
}
