using System.IO.Compression;
using System.Net;
using System.Net.Http.Headers;
using System.Text.Json;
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
		HttpClient client = new(new HttpClientHandler { AutomaticDecompression = DecompressionMethods.All }) { Timeout = TimeSpan.FromMinutes(2) };
		client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);
		return client;
	}

	public async Task<Baseline?> GetAsync(CancellationToken ct)
	{
		List<(BuildInfo Build, ArtifactContainer Container, ScreenshotManifest Manifest)> found = new();
		BuildInfo? legacy = null;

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
				legacy ??= build;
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
	private async Task<Baseline> GetLegacyAsync(BuildInfo build, CancellationToken ct)
	{
		Console.WriteLine($"Build {build.BuildNumber} has no screenshot manifest, downloading its full artifact.");
		var root = Path.Combine(Path.GetTempPath(), "uno-screenshot-baseline-" + build.Id);
		var prefix = $"{options.ArtifactName}/{options.ArtifactPath}/";

		var url = new Uri(options.CollectionUri,
			$"{Uri.EscapeDataString(options.Project)}/_apis/build/builds/{build.Id}/artifacts?artifactName={Uri.EscapeDataString(options.ArtifactName)}&api-version=7.1&%24format=zip");
		using var response = await http.GetAsync(url, HttpCompletionOption.ResponseHeadersRead, ct);
		response.EnsureSuccessStatusCode();

		var zipPath = root + ".zip";
		await using (var file = File.Create(zipPath))
		{
			await response.Content.CopyToAsync(file, ct);
		}

		using (var zip = ZipFile.OpenRead(zipPath))
		{
			foreach (var entry in zip.Entries.Where(e => e.FullName.StartsWith(prefix, StringComparison.Ordinal) && e.FullName.EndsWith(".png", StringComparison.OrdinalIgnoreCase)))
			{
				var target = Path.Combine(root, entry.FullName[prefix.Length..]);
				Directory.CreateDirectory(Path.GetDirectoryName(target)!);
				entry.ExtractToFile(target, overwrite: true);
			}
		}

		File.Delete(zipPath);
		Directory.CreateDirectory(root);
		return new(ScreenshotManifest.Build(root), Array.Empty<ScreenshotManifest>(), new DirectoryImageSource(root), Describe(build), GetBuildUrl(build));
	}

	private string Describe(BuildInfo build)
	{
		var shortSha = build.SourceVersion.Length > 9 ? build.SourceVersion[..9] : build.SourceVersion;
		return $"{options.Branch.Replace("refs/heads/", "", StringComparison.Ordinal)} build {build.BuildNumber} ({shortSha})";
	}

	private string GetBuildUrl(BuildInfo build)
		=> new Uri(options.CollectionUri, $"{Uri.EscapeDataString(options.Project)}/_build/results?buildId={build.Id}").ToString();

	private async Task<IEnumerable<BuildInfo>> GetCandidateBuildsAsync(CancellationToken ct)
	{
		var url = new Uri(options.CollectionUri,
			$"{Uri.EscapeDataString(options.Project)}/_apis/build/builds?definitions={options.DefinitionId}"
			+ $"&branchName={Uri.EscapeDataString(options.Branch)}&statusFilter=completed&queryOrder=finishTimeDescending"
			+ $"&$top={options.MaxBuildsToScan}&api-version=7.1");

		using var doc = JsonDocument.Parse(await http.GetByteArrayAsync(url, ct));
		var builds = doc.RootElement.GetProperty("value").EnumerateArray()
			.Select(b => new BuildInfo(
				b.GetProperty("id").GetInt32(),
				b.GetProperty("buildNumber").GetString() ?? "",
				b.TryGetProperty("sourceVersion", out var v) ? v.GetString() ?? "" : ""))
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

		using var doc = JsonDocument.Parse(await response.Content.ReadAsByteArrayAsync(ct));
		var resource = doc.RootElement.GetProperty("resource");
		if (resource.GetProperty("type").GetString() != "Container")
		{
			return null;
		}

		// "#/{containerId}/{artifactName}"
		var data = resource.GetProperty("data").GetString() ?? "";
		var parts = data.Split('/', 3);
		return parts.Length == 3 && long.TryParse(parts[1], out var containerId)
			? new ArtifactContainer(http, options.CollectionUri, containerId, parts[2])
			: null;
	}

	private sealed record BuildInfo(int Id, string BuildNumber, string SourceVersion);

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
				catch (HttpRequestException) when (attempt < 3)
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
