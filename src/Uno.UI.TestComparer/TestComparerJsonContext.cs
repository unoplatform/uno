using System.Text.Json.Serialization;
using Uno.UI.TestComparer.Comparison;
using Uno.UI.TestComparer.Manifest;
using Uno.UI.TestComparer.Services;

namespace Uno.UI.TestComparer;

[JsonSourceGenerationOptions(PropertyNameCaseInsensitive = true)]
[JsonSerializable(typeof(ScreenshotManifest))]
[JsonSerializable(typeof(ComparisonReport))]
[JsonSerializable(typeof(AzureDevOpsList<BuildDto>))]
[JsonSerializable(typeof(ArtifactDto))]
[JsonSerializable(typeof(List<GitHubCommentDto>))]
internal sealed partial class TestComparerJsonContext : JsonSerializerContext;
