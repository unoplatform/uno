using System.Text.Json;
using Uno.UI.TestComparer.Comparison;

namespace Uno.UI.TestComparer.Reporting;

internal static class ReportLinks
{
	private static readonly JsonSerializerOptions _jsonOptions = new() { WriteIndented = true };

	public static void SaveReport(ComparisonReport report, string path)
		=> File.WriteAllBytes(path, JsonSerializer.SerializeToUtf8Bytes(report, _jsonOptions));

	public static ComparisonReport LoadReport(string path)
		=> JsonSerializer.Deserialize<ComparisonReport>(File.ReadAllBytes(path), _jsonOptions)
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

		using var doc = JsonDocument.Parse(await response.Content.ReadAsByteArrayAsync(ct));
		return doc.RootElement.TryGetProperty("resource", out var resource)
			&& resource.TryGetProperty("downloadUrl", out var downloadUrl)
			&& downloadUrl.GetString() is { Length: > 0 } value
				? ToFileUrl(value, fileName)
				: null;
	}
}
