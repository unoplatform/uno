using System.Text.Json;
using Uno.UI.TestComparer.Comparison;
using Uno.UI.TestComparer.Services;

namespace Uno.UI.TestComparer.Reporting;

internal static class ReportLinks
{
	public static void SaveReport(ComparisonReport report, string path)
		=> File.WriteAllBytes(path, JsonSerializer.SerializeToUtf8Bytes(report, TestComparerJsonContext.Default.ComparisonReport));

	public static ComparisonReport LoadReport(string path)
		=> JsonSerializer.Deserialize(File.ReadAllBytes(path), TestComparerJsonContext.Default.ComparisonReport)
			?? throw new InvalidDataException($"'{path}' is empty.");

	/// <summary>
	/// Turns a pipeline artifact's zip download URL into a link to one of its files.
	/// On a public project both work without signing in.
	/// </summary>
	public static string ToFileUrl(string artifactDownloadUrl, string fileName)
	{
		var file = $"format=file&subPath={Uri.EscapeDataString("/" + fileName)}";
		return artifactDownloadUrl.Contains("format=zip", StringComparison.Ordinal)
			? artifactDownloadUrl.Replace("format=zip", file, StringComparison.Ordinal)
			: $"{artifactDownloadUrl}{(artifactDownloadUrl.Contains('?') ? '&' : '?')}{file}";
	}

	/// <returns>The direct link to <paramref name="fileName"/>, or <see langword="null"/> when the artifact is not published.</returns>
	public static async Task<string?> ResolveFileUrlAsync(HttpClient http, Uri collectionUri, string project, int buildId, string artifactName, string fileName, CancellationToken ct)
	{
		var url = new Uri(collectionUri,
			$"{Uri.EscapeDataString(project)}/_apis/build/builds/{buildId}/artifacts?artifactName={Uri.EscapeDataString(artifactName)}&api-version=7.1");

		using var response = await http.GetAsync(url, ct);
		if (!response.IsSuccessStatusCode)
		{
			return null;
		}

		return AzureDevOpsJson.ParseArtifact(await response.Content.ReadAsByteArrayAsync(ct))?.Resource?.DownloadUrl is { Length: > 0 } downloadUrl
			? ToFileUrl(downloadUrl, fileName)
			: null;
	}
}
