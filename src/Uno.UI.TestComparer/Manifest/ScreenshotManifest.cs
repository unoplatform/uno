using System.Collections.Concurrent;
using System.Security.Cryptography;
using System.Text.Json;
using Uno.UI.TestComparer.Imaging;

namespace Uno.UI.TestComparer.Manifest;

/// <param name="Path">Path relative to the screenshots root, with forward slashes.</param>
/// <param name="Hash">SHA-256 of the decoded pixels, so re-encoding the same image does not count as a change.</param>
/// <param name="Unstable">The capture never settled: the sample kept changing between consecutive frames.</param>
internal sealed record ManifestEntry(string Path, string Hash, int Width, int Height, bool Unstable = false);

/// <summary>
/// The pixel hashes of one platform's screenshots, keyed by file name.
/// Lets a comparison skip every image whose pixels are unchanged without downloading it.
/// </summary>
internal sealed class ScreenshotManifest
{
	public const string FileName = "manifest.json";

	/// <summary>Written by the SamplesApp next to its screenshots: one file name per line.</summary>
	public const string UnstableCapturesFileName = "unstable-captures.txt";

	public int Version { get; init; } = 1;

	public Dictionary<string, ManifestEntry> Images { get; init; } = new(StringComparer.Ordinal);

	/// <summary>File names of screenshots that could not be decoded, typically left behind by a failed capture.</summary>
	public List<string> Unreadable { get; init; } = new();

	public static ScreenshotManifest Build(string root)
	{
		ConcurrentBag<ManifestEntry> entries = new();
		ConcurrentBag<string> unreadable = new();
		// Each list names screenshots of its own folder, as the SamplesApp writes it.
		var unstable = Directory.EnumerateFiles(root, UnstableCapturesFileName, SearchOption.AllDirectories)
			.SelectMany(list => File.ReadAllLines(list)
				.Select(line => line.Trim())
				.Where(line => line.Length > 0)
				.Select(name => System.IO.Path.GetFullPath(System.IO.Path.Join(System.IO.Path.GetDirectoryName(list), name))))
			.ToHashSet(StringComparer.OrdinalIgnoreCase);

		var files = Directory.EnumerateFiles(root, "*.png", SearchOption.AllDirectories);
		Parallel.ForEach(files, file =>
		{
			RgbaImage image;
			try
			{
				image = RgbaImage.Load(file);
			}
			catch (InvalidDataException e)
			{
				// A capture that failed leaves an empty or partial file behind.
				Console.Error.WriteLine($"Skipping unreadable screenshot '{file}': {e.Message}");
				unreadable.Add(System.IO.Path.GetFileName(file));
				return;
			}

			var relativePath = System.IO.Path.GetRelativePath(root, file).Replace('\\', '/');
			entries.Add(new(relativePath, HashPixels(image), image.Width, image.Height, unstable.Contains(System.IO.Path.GetFullPath(file))));
		});

		ScreenshotManifest manifest = new() { Unreadable = unreadable.Order(StringComparer.Ordinal).ToList() };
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
		var manifest = JsonSerializer.Deserialize(json, TestComparerJsonContext.Default.ScreenshotManifest) ?? throw new InvalidDataException("Empty manifest.");
		return manifest.Images.Comparer == StringComparer.Ordinal
			? manifest
			: new() { Version = manifest.Version, Images = new(manifest.Images, StringComparer.Ordinal), Unreadable = manifest.Unreadable };
	}

	public void Save(string path) => File.WriteAllBytes(path, JsonSerializer.SerializeToUtf8Bytes(this, TestComparerJsonContext.Default.ScreenshotManifest));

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
