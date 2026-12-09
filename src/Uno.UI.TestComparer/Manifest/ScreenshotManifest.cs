using System.Collections.Concurrent;
using System.Security.Cryptography;
using System.Text.Json;
using Uno.UI.TestComparer.Imaging;

namespace Uno.UI.TestComparer.Manifest;

/// <param name="Path">Path relative to the screenshots root, with forward slashes.</param>
/// <param name="Hash">SHA-256 of the decoded pixels, so re-encoding the same image does not count as a change.</param>
internal sealed record ManifestEntry(string Path, string Hash, int Width, int Height);

/// <summary>
/// The pixel hashes of one platform's screenshots, keyed by file name.
/// Lets a comparison skip every image whose pixels are unchanged without downloading it.
/// </summary>
internal sealed class ScreenshotManifest
{
	public const string FileName = "manifest.json";

	private static readonly JsonSerializerOptions _jsonOptions = new() { WriteIndented = false };

	public int Version { get; init; } = 1;

	public Dictionary<string, ManifestEntry> Images { get; init; } = new(StringComparer.Ordinal);

	public static ScreenshotManifest Build(string root)
	{
		ConcurrentBag<ManifestEntry> entries = new();

		var files = Directory.EnumerateFiles(root, "*.png", SearchOption.AllDirectories);
		Parallel.ForEach(files, file =>
		{
			var image = RgbaImage.Load(file);
			var relativePath = System.IO.Path.GetRelativePath(root, file).Replace('\\', '/');
			entries.Add(new(relativePath, HashPixels(image), image.Width, image.Height));
		});

		ScreenshotManifest manifest = new();
		foreach (var entry in entries.OrderBy(e => e.Path, StringComparer.Ordinal))
		{
			var name = System.IO.Path.GetFileName(entry.Path);
			if (!manifest.Images.TryAdd(name, entry))
			{
				Console.Error.WriteLine($"Duplicate screenshot name '{name}': keeping '{manifest.Images[name].Path}', ignoring '{entry.Path}'.");
			}
		}

		return manifest;
	}

	public static ScreenshotManifest Load(string path) => Parse(File.ReadAllBytes(path));

	public static ScreenshotManifest Parse(ReadOnlySpan<byte> json)
	{
		var manifest = JsonSerializer.Deserialize<ScreenshotManifest>(json, _jsonOptions) ?? throw new InvalidDataException("Empty manifest.");
		return manifest.Images.Comparer == StringComparer.Ordinal
			? manifest
			: new() { Version = manifest.Version, Images = new(manifest.Images, StringComparer.Ordinal) };
	}

	public void Save(string path) => File.WriteAllBytes(path, JsonSerializer.SerializeToUtf8Bytes(this, _jsonOptions));

	private static string HashPixels(RgbaImage image)
	{
		using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
		Span<byte> size = stackalloc byte[8];
		BitConverter.TryWriteBytes(size, image.Width);
		BitConverter.TryWriteBytes(size[4..], image.Height);
		hash.AppendData(size);
		hash.AppendData(image.Pixels);
		return Convert.ToHexStringLower(hash.GetHashAndReset());
	}
}
