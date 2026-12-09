using Uno.UI.TestComparer.Imaging;

namespace Uno.UI.TestComparer.Tests;

internal static class TestImages
{
	public static RgbaImage Solid(int width, int height, byte r, byte g, byte b)
	{
		RgbaImage image = new(width, height);
		image.Fill(0, 0, width, height, r, g, b);
		return image;
	}

	public static RgbaImage With(this RgbaImage source, int x, int y, int width, int height, byte r, byte g, byte b)
	{
		var copy = source.Clone();
		copy.Fill(x, y, width, height, r, g, b);
		return copy;
	}

	public static string CreateTempDirectory()
	{
		var path = Path.Combine(Path.GetTempPath(), "uno-testcomparer-" + Guid.NewGuid().ToString("N"));
		Directory.CreateDirectory(path);
		return path;
	}

	public static void Save(this RgbaImage image, string root, string relativePath)
	{
		var path = Path.Combine(root, relativePath);
		Directory.CreateDirectory(Path.GetDirectoryName(path)!);
		File.WriteAllBytes(path, image.EncodePng());
	}
}
