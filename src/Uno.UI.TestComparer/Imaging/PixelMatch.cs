// Ported from pixelmatch (https://github.com/mapbox/pixelmatch), ISC License, Copyright (c) Mapbox.

namespace Uno.UI.TestComparer.Imaging;

internal sealed record PixelMatchOptions
{
	/// <summary>
	/// Matching threshold in the 0..1 range: smaller is more sensitive.
	/// </summary>
	public double Threshold { get; init; } = 0.1;

	/// <summary>
	/// Counts anti-aliased pixels as differences when set.
	/// </summary>
	public bool IncludeAntiAliasing { get; init; }

	/// <summary>
	/// Opacity of the unchanged pixels drawn in the diff image.
	/// </summary>
	public double DiffBackgroundAlpha { get; init; } = 0.1;
}

internal sealed record PixelMatchResult(int DifferentPixels, int AntiAliasedPixels, bool SizeMismatch, RgbaImage? Diff);

/// <summary>
/// Perceptual pixel comparison: YIQ color distance plus anti-aliasing detection,
/// so sub-pixel edge shifts and imperceptible color noise are not reported as changes.
/// </summary>
internal static class PixelMatch
{
	private const double MaxYiqDelta = 35215;

	// pixelmatch compares to exactly 0; the luma of two distinct 8-bit colors never differs by less than this.
	private const double ZeroLumaDelta = 1e-9;

	public static PixelMatchResult Compare(RgbaImage before, RgbaImage after, PixelMatchOptions options)
	{
		if (before.Width != after.Width || before.Height != after.Height)
		{
			return new(Math.Max(before.Width * before.Height, after.Width * after.Height), 0, SizeMismatch: true, Diff: null);
		}

		if (before.Pixels.AsSpan().SequenceEqual(after.Pixels))
		{
			return new(0, 0, SizeMismatch: false, Diff: null);
		}

		var width = before.Width;
		var height = before.Height;
		var img1 = before.Pixels;
		var img2 = after.Pixels;
		RgbaImage diff = new(width, height);
		var output = diff.Pixels;
		var maxDelta = MaxYiqDelta * options.Threshold * options.Threshold;
		var different = 0;
		var antiAliased = 0;

		for (var y = 0; y < height; y++)
		{
			for (var x = 0; x < width; x++)
			{
				var pos = (y * width + x) * 4;
				var delta = ColorDelta(img1, img2, pos, pos, yOnly: false);

				if (Math.Abs(delta) > maxDelta)
				{
					if (!options.IncludeAntiAliasing
						&& (IsAntiAliased(img1, x, y, width, height, img2) || IsAntiAliased(img2, x, y, width, height, img1)))
					{
						DrawPixel(output, pos, 255, 255, 0);
						antiAliased++;
					}
					else
					{
						DrawPixel(output, pos, 255, 0, 0);
						different++;
					}
				}
				else
				{
					DrawGrayPixel(img1, pos, options.DiffBackgroundAlpha, output);
				}
			}
		}

		return new(different, antiAliased, SizeMismatch: false, diff);
	}

	// A pixel is anti-aliased when it sits between a darker and a brighter neighbor
	// that both belong to flat areas in both images.
	private static bool IsAntiAliased(byte[] img, int x1, int y1, int width, int height, byte[] img2)
	{
		var x0 = Math.Max(x1 - 1, 0);
		var y0 = Math.Max(y1 - 1, 0);
		var x2 = Math.Min(x1 + 1, width - 1);
		var y2 = Math.Min(y1 + 1, height - 1);
		var pos = (y1 * width + x1) * 4;
		var zeroes = x1 == x0 || x1 == x2 || y1 == y0 || y1 == y2 ? 1 : 0;
		double min = 0, max = 0;
		int minX = 0, minY = 0, maxX = 0, maxY = 0;
		bool hasDarker = false, hasBrighter = false;

		for (var x = x0; x <= x2; x++)
		{
			for (var y = y0; y <= y2; y++)
			{
				if (x == x1 && y == y1)
				{
					continue;
				}

				var delta = ColorDelta(img, img, pos, (y * width + x) * 4, yOnly: true);

				if (Math.Abs(delta) < ZeroLumaDelta)
				{
					zeroes++;
					if (zeroes > 2)
					{
						return false;
					}
				}
				else if (delta < min)
				{
					min = delta;
					minX = x;
					minY = y;
					hasDarker = true;
				}
				else if (delta > max)
				{
					max = delta;
					maxX = x;
					maxY = y;
					hasBrighter = true;
				}
			}
		}

		if (!hasDarker || !hasBrighter)
		{
			return false;
		}

		return (HasManySiblings(img, minX, minY, width, height) && HasManySiblings(img2, minX, minY, width, height))
			|| (HasManySiblings(img, maxX, maxY, width, height) && HasManySiblings(img2, maxX, maxY, width, height));
	}

	private static bool HasManySiblings(byte[] img, int x1, int y1, int width, int height)
	{
		var x0 = Math.Max(x1 - 1, 0);
		var y0 = Math.Max(y1 - 1, 0);
		var x2 = Math.Min(x1 + 1, width - 1);
		var y2 = Math.Min(y1 + 1, height - 1);
		var pos = (y1 * width + x1) * 4;
		var zeroes = x1 == x0 || x1 == x2 || y1 == y0 || y1 == y2 ? 1 : 0;

		for (var x = x0; x <= x2; x++)
		{
			for (var y = y0; y <= y2; y++)
			{
				if (x == x1 && y == y1)
				{
					continue;
				}

				var pos2 = (y * width + x) * 4;
				if (img[pos] == img[pos2] && img[pos + 1] == img[pos2 + 1] && img[pos + 2] == img[pos2 + 2] && img[pos + 3] == img[pos2 + 3])
				{
					zeroes++;
				}

				if (zeroes > 2)
				{
					return true;
				}
			}
		}

		return false;
	}

	// Squared YIQ distance, signed by which side is brighter.
	private static double ColorDelta(byte[] img1, byte[] img2, int k, int m, bool yOnly)
	{
		if (img1[k] == img2[m] && img1[k + 1] == img2[m + 1] && img1[k + 2] == img2[m + 2] && img1[k + 3] == img2[m + 3])
		{
			return 0;
		}

		double r1 = img1[k], g1 = img1[k + 1], b1 = img1[k + 2], a1 = img1[k + 3];
		double r2 = img2[m], g2 = img2[m + 1], b2 = img2[m + 2], a2 = img2[m + 3];

		if (a1 < 255)
		{
			a1 /= 255;
			r1 = Blend(r1, a1);
			g1 = Blend(g1, a1);
			b1 = Blend(b1, a1);
		}

		if (a2 < 255)
		{
			a2 /= 255;
			r2 = Blend(r2, a2);
			g2 = Blend(g2, a2);
			b2 = Blend(b2, a2);
		}

		var y1 = RgbToY(r1, g1, b1);
		var y2 = RgbToY(r2, g2, b2);
		var y = y1 - y2;

		if (yOnly)
		{
			return y;
		}

		var i = RgbToI(r1, g1, b1) - RgbToI(r2, g2, b2);
		var q = RgbToQ(r1, g1, b1) - RgbToQ(r2, g2, b2);
		var delta = 0.5053 * y * y + 0.299 * i * i + 0.1957 * q * q;

		return y1 > y2 ? -delta : delta;
	}

	private static double RgbToY(double r, double g, double b) => r * 0.29889531 + g * 0.58662247 + b * 0.11448223;

	private static double RgbToI(double r, double g, double b) => r * 0.59597799 - g * 0.27417610 - b * 0.32180189;

	private static double RgbToQ(double r, double g, double b) => r * 0.21147017 - g * 0.52261711 + b * 0.31114694;

	private static double Blend(double c, double a) => 255 + (c - 255) * a;

	private static void DrawPixel(byte[] output, int pos, byte r, byte g, byte b)
	{
		output[pos] = r;
		output[pos + 1] = g;
		output[pos + 2] = b;
		output[pos + 3] = 255;
	}

	private static void DrawGrayPixel(byte[] img, int pos, double alpha, byte[] output)
	{
		var value = (byte)Math.Clamp(255 + (RgbToY(img[pos], img[pos + 1], img[pos + 2]) - 255) * alpha * img[pos + 3] / 255, 0, 255);
		DrawPixel(output, pos, value, value, value);
	}
}
