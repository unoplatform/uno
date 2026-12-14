using System.Collections.Concurrent;
using Uno.UI.TestComparer.Imaging;
using Uno.UI.TestComparer.Manifest;

namespace Uno.UI.TestComparer.Comparison;

internal static class ScreenshotComparison
{
	public static async Task<ComparisonReport> RunAsync(
		string platform,
		string currentRoot,
		ScreenshotManifest current,
		Baseline? baseline,
		ComparisonOptions options,
		CancellationToken ct)
	{
		if (baseline is null)
		{
			return new() { Platform = platform, HasBaseline = false, Total = current.Images.Count };
		}

		ConcurrentBag<ComparisonEntry> entries = new();
		List<(ManifestEntry Before, ManifestEntry After)> candidates = new();
		var unchanged = 0;
		var withinTolerance = 0;

		foreach (var (name, entry) in current.Images)
		{
			if (!baseline.Manifest.Images.TryGetValue(name, out var baselineEntry))
			{
				var after = await File.ReadAllBytesAsync(SafePath.ResolveOrThrow(currentRoot, entry.Path), ct);
				entries.Add(new() { Name = name, Status = ComparisonStatus.Added, TotalPixels = entry.Width * entry.Height, After = after });
			}
			else if (baselineEntry.Hash == entry.Hash)
			{
				unchanged++;
			}
			else
			{
				candidates.Add((baselineEntry, entry));
			}
		}

		// A screenshot whose capture failed is missing from the current images, but it wasn't removed.
		var unreadable = current.Unreadable.ToHashSet(StringComparer.Ordinal);
		foreach (var (name, entry) in baseline.Manifest.Images.Where(p => unreadable.Contains(p.Key)))
		{
			entries.Add(new() { Name = name, Status = ComparisonStatus.Unstable, TotalPixels = entry.Width * entry.Height });
		}

		var removed = baseline.Manifest.Images.Where(p => !current.Images.ContainsKey(p.Key) && !unreadable.Contains(p.Key)).ToList();
		await Parallel.ForEachAsync(removed, new ParallelOptions { MaxDegreeOfParallelism = options.Parallelism, CancellationToken = ct }, async (pair, token) =>
		{
			var before = await baseline.Images.GetAsync(pair.Value, token);
			entries.Add(new() { Name = pair.Key, Status = ComparisonStatus.Removed, TotalPixels = pair.Value.Width * pair.Value.Height, Before = before });
		});

		PixelMatchOptions matchOptions = new() { Threshold = options.Threshold };
		await Parallel.ForEachAsync(candidates, new ParallelOptions { MaxDegreeOfParallelism = options.Parallelism, CancellationToken = ct }, async (pair, token) =>
		{
			var name = Path.GetFileName(pair.After.Path);
			var beforeBytes = await baseline.Images.GetAsync(pair.Before, token);
			var afterBytes = await File.ReadAllBytesAsync(SafePath.ResolveOrThrow(currentRoot, pair.After.Path), token);

			var result = PixelMatch.Compare(RgbaImage.Decode(beforeBytes), RgbaImage.Decode(afterBytes), matchOptions);
			if (!result.SizeMismatch && result.DifferentPixels <= options.MaxDifferentPixels)
			{
				Interlocked.Increment(ref withinTolerance);
				return;
			}

			entries.Add(new()
			{
				Name = name,
				Status = IsUnstable(baseline.History, name, pair.Before, pair.After) ? ComparisonStatus.Unstable : ComparisonStatus.Changed,
				DifferentPixels = result.DifferentPixels,
				TotalPixels = Math.Max(pair.Before.Width * pair.Before.Height, pair.After.Width * pair.After.Height),
				SizeMismatch = result.SizeMismatch,
				Before = beforeBytes,
				After = afterBytes,
				Diff = result.Diff?.EncodePng(),
			});
		});

		return new()
		{
			Platform = platform,
			HasBaseline = true,
			BaselineDescription = baseline.Description,
			BaselineUrl = baseline.Url,
			Total = current.Images.Count,
			Unchanged = unchanged,
			WithinTolerance = withinTolerance,
			Entries = entries
				.OrderBy(e => e.Status)
				.ThenByDescending(e => e.DifferentRatio)
				.ThenBy(e => e.Name, StringComparer.Ordinal)
				.ToList(),
		};
	}

	// Never settled while captured, changed across recent baselines, or flipped back to an older one:
	// the sample renders nondeterministically.
	private static bool IsUnstable(IReadOnlyList<ScreenshotManifest> history, string name, ManifestEntry baseline, ManifestEntry current)
		=> baseline.Unstable
			|| current.Unstable
			|| history.Any(older => older.Images.TryGetValue(name, out var entry) && (entry.Hash != baseline.Hash || entry.Hash == current.Hash));
}
