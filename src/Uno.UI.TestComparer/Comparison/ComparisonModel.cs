using System.Text.Json.Serialization;
using Uno.UI.TestComparer.Manifest;

namespace Uno.UI.TestComparer.Comparison;

[JsonConverter(typeof(JsonStringEnumConverter<ComparisonStatus>))]
internal enum ComparisonStatus
{
	/// <summary>Differs from the baseline beyond tolerance.</summary>
	Changed,

	Added,

	Removed,

	/// <summary>Differs, but the capture never settled or also changed across recent baselines: likely nondeterministic.</summary>
	Unstable,
}

internal sealed record ComparisonOptions
{
	/// <summary>
	/// Per-pixel color threshold in the 0..1 range, see <see cref="Imaging.PixelMatchOptions.Threshold"/>.
	/// </summary>
	public double Threshold { get; init; } = 0.1;

	/// <summary>
	/// Images with at most this many differing (non anti-aliased) pixels count as unchanged:
	/// absorbs specks such as a focus dot or a progress bar tick, well below any real layout change.
	/// </summary>
	public int MaxDifferentPixels { get; init; } = 20;

	public int Parallelism { get; init; } = Environment.ProcessorCount;
}

internal interface IBaselineImageSource
{
	Task<byte[]> GetAsync(ManifestEntry entry, CancellationToken ct);
}

/// <param name="History">Older baselines, newest first, used to spot images that change on their own.</param>
internal sealed record Baseline(
	ScreenshotManifest Manifest,
	IReadOnlyList<ScreenshotManifest> History,
	IBaselineImageSource Images,
	string Description,
	string? Url);

internal sealed class DirectoryImageSource(string root) : IBaselineImageSource
{
	public Task<byte[]> GetAsync(ManifestEntry entry, CancellationToken ct)
		=> File.ReadAllBytesAsync(SafePath.ResolveOrThrow(root, entry.Path), ct);
}

internal sealed class ComparisonEntry
{
	public required string Name { get; init; }

	public required ComparisonStatus Status { get; init; }

	public int DifferentPixels { get; init; }

	public int TotalPixels { get; init; }

	public bool SizeMismatch { get; init; }

	public double DifferentRatio => TotalPixels == 0 ? 0 : (double)DifferentPixels / TotalPixels;

	[JsonIgnore]
	public byte[]? Before { get; init; }

	[JsonIgnore]
	public byte[]? After { get; init; }

	[JsonIgnore]
	public byte[]? Diff { get; init; }
}

internal sealed class ComparisonReport
{
	public required string Platform { get; init; }

	public bool HasBaseline { get; init; }

	public string? BaselineDescription { get; init; }

	public string? BaselineUrl { get; init; }

	/// <summary>Number of screenshots in the current run.</summary>
	public int Total { get; init; }

	/// <summary>Pixel-identical to the baseline.</summary>
	public int Unchanged { get; init; }

	/// <summary>Different pixels, but within <see cref="ComparisonOptions"/> tolerance.</summary>
	public int WithinTolerance { get; init; }

	public List<ComparisonEntry> Entries { get; init; } = new();

	public int Count(ComparisonStatus status) => Entries.Count(e => e.Status == status);
}
