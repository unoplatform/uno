using System.IO.Compression;
using System.Net;
using System.Net.Http.Headers;
using Uno.UI.TestComparer.Comparison;
using Uno.UI.TestComparer.Manifest;

namespace Uno.UI.TestComparer.Services;

internal sealed record AzureDevOpsOptions
{
	/// <summary>e.g. https://dev.azure.com/uno-platform/</summary>
	public required Uri CollectionUri { get; init; }

	public required string Project { get; init; }

	public required int DefinitionId { get; init; }

	/// <summary>e.g. refs/heads/master</summary>
	public required string Branch { get; init; }

	public required string ArtifactName { get; init; }

	/// <summary>The platform folder inside the artifact, e.g. screenshots/skia-linux-screenshots.</summary>
	public required string ArtifactPath { get; init; }

	/// <summary>The target-branch commit the PR was merged onto; its build is the preferred baseline.</summary>
	public string? PreferredCommit { get; init; }

	public int? CurrentBuildId { get; init; }

	public int MaxBuildsToScan { get; init; } = 25;

	/// <summary>Older baselines read, besides the latest one, to detect nondeterministic screenshots.</summary>
	public int HistoryDepth { get; init; } = 4;
}

/// <summary>
/// Finds the latest target-branch builds that published a screenshot manifest, and fetches
/// individual baseline images from their artifact container instead of downloading the whole artifact.
/// </summary>
internal sealed class AzureDevOpsBaselineProvider(HttpClient http, AzureDevOpsOptions options)
{
	public static HttpClient CreateClient(string token)
	{
		HttpClient client = new(new HttpClientHandler { AutomaticDecompression = DecompressionMethods.All }) { Timeout = TimeSpan.FromMinutes(10) };
		client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);
		return client;
	}

	public async Task<Baseline?> GetAsync(CancellationToken ct)
	{
		List<(BuildDto Build, ArtifactContainer Container, ScreenshotManifest Manifest)> found = new();
		BuildDto? legacy = null;

		foreach (var build in await GetCandidateBuildsAsync(ct))
		{
			var container = await GetContainerAsync(build.Id, ct);
			if (container is null)
			{
				continue;
			}

			var manifestBytes = await container.TryGetAsync($"{options.ArtifactPath}/{ScreenshotManifest.FileName}", ct);
			if (manifestBytes is null)
			{
				// Only worth the full download when this build captured the platform at all.
				if (legacy is null && await container.TryGetAsync(options.ArtifactPath, ct) is not null)
				{
					legacy = build;
				}

				continue;
			}

			found.Add((build, container, ScreenshotManifest.Parse(manifestBytes)));
			if (found.Count > options.HistoryDepth)
			{
				break;
			}
		}

		if (found.Count == 0)
		{
			return legacy is null ? null : await GetLegacyAsync(legacy, ct);
		}

		var (latest, latestContainer, manifest) = found[0];
		return new(
			manifest,
			found.Skip(1).Select(f => f.Manifest).ToList(),
			new ContainerImageSource(latestContainer, options.ArtifactPath),
			Describe(latest),
			GetBuildUrl(latest));
	}

	// Builds from before manifests were published: download the whole artifact once and hash it locally.
	private async Task<Baseline?> GetLegacyAsync(BuildDto build, CancellationToken ct)
	{
		Console.WriteLine($"Build {build.BuildNumber} has no screenshot manifest, downloading its full artifact.");
		// A fresh folder per run: leftovers from another run or platform would leak into the baseline.
		var root = Path.Join(Path.GetTempPath(), $"uno-screenshot-baseline-{build.Id}-{Guid.NewGuid():N}");
		var prefix = $"{options.ArtifactName}/{options.ArtifactPath}/";

		var url = new Uri(options.CollectionUri,
			$"{Uri.EscapeDataString(options.Project)}/_apis/build/builds/{build.Id}/artifacts?artifactName={Uri.EscapeDataString(options.ArtifactName)}&api-version=7.1&%24format=zip");
		var zipPath = root + ".zip";
		try
		{
			await DownloadAsync(url, zipPath, ct);
			if (ExtractScreenshots(zipPath, prefix, root) == 0)
			{
				Console.WriteLine($"Build {build.BuildNumber} has no screenshots under '{options.ArtifactPath}'.");
				return null;
			}
		}
		catch
		{
			if (Directory.Exists(root))
			{
				Directory.Delete(root, recursive: true);
			}

			throw;
		}
		finally
		{
			File.Delete(zipPath);
		}

		Directory.CreateDirectory(root);
		return new(ScreenshotManifest.Build(root), Array.Empty<ScreenshotManifest>(), new DirectoryImageSource(root), Describe(build), GetBuildUrl(build));
	}

	// The artifact is over 100 MB, so a dropped connection is worth a retry.
	private async Task DownloadAsync(Uri url, string path, CancellationToken ct)
	{
		for (var attempt = 1; ; attempt++)
		{
			try
			{
				using var response = await http.GetAsync(url, HttpCompletionOption.ResponseHeadersRead, ct);
				response.EnsureSuccessStatusCode();
				await using var file = File.Create(path);
				await response.Content.CopyToAsync(file, ct);
				return;
			}
			catch (Exception e) when (attempt < 3 && !ct.IsCancellationRequested && e is HttpRequestException or IOException or TaskCanceledException)
			{
				Console.WriteLine($"Downloading the baseline artifact failed ({e.Message}), retrying.");
				await Task.Delay(TimeSpan.FromSeconds(attempt * 5), ct);
			}
		}
	}

	/// <returns>The number of screenshots extracted from the entries under <paramref name="prefix"/>.</returns>
	internal static int ExtractScreenshots(string zipPath, string prefix, string root)
	{
		var count = 0;
		using var zip = ZipFile.OpenRead(zipPath);
		foreach (var entry in zip.Entries.Where(e => e.FullName.StartsWith(prefix, StringComparison.Ordinal) && e.FullName.EndsWith(".png", StringComparison.OrdinalIgnoreCase)))
		{
			if (SafePath.Resolve(root, entry.FullName[prefix.Length..]) is not { } target)
			{
				Console.WriteLine($"Skipping '{entry.FullName}': it resolves outside the extraction folder.");
				continue;
			}

			Directory.CreateDirectory(Path.GetDirectoryName(target)!);
			entry.ExtractToFile(target, overwrite: true);
			count++;
		}

		return count;
	}

	private string Describe(BuildDto build)
	{
		var shortSha = build.SourceVersion is { Length: > 9 } sha ? sha[..9] : build.SourceVersion ?? "";
		return $"{options.Branch.Replace("refs/heads/", "", StringComparison.Ordinal)} build {build.BuildNumber} ({shortSha})";
	}

	private string GetBuildUrl(BuildDto build)
		=> new Uri(options.CollectionUri, $"{Uri.EscapeDataString(options.Project)}/_build/results?buildId={build.Id}").ToString();

	private async Task<IEnumerable<BuildDto>> GetCandidateBuildsAsync(CancellationToken ct)
	{
		var url = new Uri(options.CollectionUri,
			$"{Uri.EscapeDataString(options.Project)}/_apis/build/builds?definitions={options.DefinitionId}"
			+ $"&branchName={Uri.EscapeDataString(options.Branch)}&statusFilter=completed&queryOrder=finishTimeDescending"
			+ $"&$top={options.MaxBuildsToScan}&api-version=7.1");

		var builds = AzureDevOpsJson.ParseBuildList(await http.GetByteArrayAsync(url, ct))
			.Where(b => b.Id != options.CurrentBuildId)
			.ToList();

		// The build of the exact commit the PR was merged onto, then newest first.
		return builds.OrderByDescending(b => options.PreferredCommit is not null && string.Equals(b.SourceVersion, options.PreferredCommit, StringComparison.OrdinalIgnoreCase));
	}

	private async Task<ArtifactContainer?> GetContainerAsync(int buildId, CancellationToken ct)
	{
		var url = new Uri(options.CollectionUri,
			$"{Uri.EscapeDataString(options.Project)}/_apis/build/builds/{buildId}/artifacts?artifactName={Uri.EscapeDataString(options.ArtifactName)}&api-version=7.1");

		using var response = await http.GetAsync(url, ct);
		if (!response.IsSuccessStatusCode)
		{
			return null;
		}

		return AzureDevOpsJson.ParseContainer(await response.Content.ReadAsByteArrayAsync(ct)) is { } container
			? new ArtifactContainer(http, options.CollectionUri, container.Id, container.RootPath)
			: null;
	}

	private sealed class ArtifactContainer(HttpClient http, Uri collectionUri, long containerId, string rootPath)
	{
		public async Task<byte[]?> TryGetAsync(string relativePath, CancellationToken ct)
		{
			var url = new Uri(collectionUri,
				$"_apis/resources/Containers/{containerId}?itemPath={Uri.EscapeDataString($"{rootPath}/{relativePath}")}&api-version=7.1-preview");

			for (var attempt = 1; ; attempt++)
			{
				try
				{
					using var response = await http.GetAsync(url, ct);
					if (response.StatusCode == HttpStatusCode.NotFound)
					{
						return null;
					}

					response.EnsureSuccessStatusCode();
					return Gunzip(await response.Content.ReadAsByteArrayAsync(ct));
				}
				catch (Exception e) when (attempt < 3 && !ct.IsCancellationRequested && e is HttpRequestException or TaskCanceledException)
				{
					await Task.Delay(TimeSpan.FromSeconds(attempt * 2), ct);
				}
			}
		}

		// The container API serves files gzipped without always saying so.
		private static byte[] Gunzip(byte[] data)
		{
			if (data.Length < 2 || data[0] != 0x1F || data[1] != 0x8B)
			{
				return data;
			}

			using GZipStream gzip = new(new MemoryStream(data), CompressionMode.Decompress);
			using MemoryStream output = new();
			gzip.CopyTo(output);
			return output.ToArray();
		}
	}

	private sealed class ContainerImageSource(ArtifactContainer container, string artifactPath) : IBaselineImageSource
	{
		public async Task<byte[]> GetAsync(ManifestEntry entry, CancellationToken ct)
			=> await container.TryGetAsync($"{artifactPath}/{entry.Path}", ct)
				?? throw new FileNotFoundException($"Baseline image '{entry.Path}' is listed in the manifest but missing from the artifact.");
	}
}
