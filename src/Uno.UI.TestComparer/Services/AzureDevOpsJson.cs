using System.Text.Json;

namespace Uno.UI.TestComparer.Services;

internal sealed record AzureDevOpsList<T>(List<T>? Value);

internal sealed record BuildDto(int Id, string? BuildNumber, string? SourceVersion);

internal sealed record ArtifactDto(string? Name, ArtifactResourceDto? Resource);

internal sealed record ArtifactResourceDto(string? Type, string? Data, string? DownloadUrl);

internal static class AzureDevOpsJson
{
	public static List<BuildDto> ParseBuildList(ReadOnlySpan<byte> json)
		=> JsonSerializer.Deserialize(json, TestComparerJsonContext.Default.AzureDevOpsListBuildDto)?.Value ?? new();

	public static ArtifactDto? ParseArtifact(ReadOnlySpan<byte> json)
		=> JsonSerializer.Deserialize(json, TestComparerJsonContext.Default.ArtifactDto);

	/// <returns>The container of a build (container) artifact, whose data reads "#/{containerId}/{rootPath}".</returns>
	public static (long Id, string RootPath)? ParseContainer(ReadOnlySpan<byte> json)
	{
		var resource = ParseArtifact(json)?.Resource;
		if (resource is not { Type: "Container", Data: { } data })
		{
			return null;
		}

		var parts = data.Split('/', 3);
		return parts.Length == 3 && long.TryParse(parts[1], out var id) ? (id, parts[2]) : null;
	}
}
