using AwesomeAssertions;
using Uno.UI.TestComparer.Comparison;
using Uno.UI.TestComparer.Manifest;
using Uno.UI.TestComparer.Services;

namespace Uno.UI.TestComparer.Tests;

[TestClass]
public class Given_Services
{
	[TestMethod]
	public void When_Build_List_Has_Missing_Fields_Then_It_Still_Parses()
	{
		var json = """{"count":2,"value":[{"id":1,"buildNumber":"7.2-dev.1","sourceVersion":"abc"},{"id":2}]}"""u8;

		var list = AzureDevOpsJson.ParseBuildList(json);

		list.Should().Equal(new BuildDto(1, "7.2-dev.1", "abc"), new BuildDto(2, null, null));
	}

	[TestMethod]
	public void When_Artifact_Has_No_Resource_Then_No_Container()
	{
		AzureDevOpsJson.ParseContainer("""{"id":5,"name":"x"}"""u8).Should().BeNull();
		AzureDevOpsJson.ParseContainer("""{"resource":{"type":"PipelineArtifact","data":"abc"}}"""u8).Should().BeNull();
		AzureDevOpsJson.ParseContainer("""{"resource":{"type":"Container","data":"#/49947588/screenshot-tests-results"}}"""u8)
			.Should().Be((49947588L, "screenshot-tests-results"));
	}

	[TestMethod]
	public void When_Path_Escapes_Root_Then_It_Is_Rejected()
	{
		var root = Path.Join(Path.GetTempPath(), "baseline");

		SafePath.Resolve(root, "UITests-1/A.png").Should().Be(Path.Join(root, "UITests-1", "A.png"));
		SafePath.Resolve(root, "../evil.png").Should().BeNull();
		SafePath.Resolve(root, "UITests-1/../../evil.png").Should().BeNull();
		SafePath.Resolve(root, Path.Join(Path.GetTempPath(), "elsewhere.png")).Should().BeNull();
	}

	[TestMethod]
	public async Task When_Manifest_Entry_Is_Rooted_Then_Directory_Source_Refuses_It()
	{
		var root = TestImages.CreateTempDirectory();
		var outside = Path.Join(TestImages.CreateTempDirectory(), "secret.png");
		File.WriteAllBytes(outside, [1, 2, 3]);
		DirectoryImageSource source = new(root);

		var act = () => source.GetAsync(new ManifestEntry(outside, "hash", 1, 1), CancellationToken.None);

		await act.Should().ThrowAsync<InvalidDataException>();
	}

	[TestMethod]
	public void When_Artifact_Has_No_Screenshots_For_Platform_Then_Nothing_Is_Extracted()
	{
		var dir = TestImages.CreateTempDirectory();
		var zipPath = Path.Join(dir, "artifact.zip");
		using (var zip = System.IO.Compression.ZipFile.Open(zipPath, System.IO.Compression.ZipArchiveMode.Create))
		{
			using var entry = zip.CreateEntry("screenshot-tests-results/screenshots/skia-windows-screenshots/UITests-1/A.png").Open();
			entry.Write(TestImages.Solid(2, 2, 1, 1, 1).EncodePng());
		}

		var root = Path.Join(dir, "out");

		AzureDevOpsBaselineProvider.ExtractScreenshots(zipPath, "screenshot-tests-results/screenshots/webgpu-windows-screenshots/", root).Should().Be(0);
		AzureDevOpsBaselineProvider.ExtractScreenshots(zipPath, "screenshot-tests-results/screenshots/skia-windows-screenshots/", root).Should().Be(1);
		File.Exists(Path.Join(root, "UITests-1", "A.png")).Should().BeTrue();
	}

	[TestMethod]
	public void When_Comments_Parsed_Then_Ids_And_Bodies_Are_Read()
	{
		var comments = GitHubComments.Parse("""[{"id":12,"body":"hi","user":{"login":"x"}},{"id":13,"body":null}]"""u8);

		comments.Should().Equal(new GitHubCommentDto(12, "hi"), new GitHubCommentDto(13, null));
	}
	[TestMethod]
	public void When_Previous_Comments_Searched_Then_Only_Ours_Are_Found()
	{
		const string Marker = "<!-- uno-screenshot-compare:skia-windows -->";
		GitHubCommentDto[] comments =
		[
			new(1, Marker + "\n### old"),
			new(2, "> " + Marker + " quoted by a human"),
			new(3, null),
			new(4, "<!-- uno-screenshot-compare:webgpu-windows -->\n### other renderer"),
			new(5, Marker + "\n### older duplicate"),
		];

		GitHubComments.FindPrevious(comments, Marker).Should().Equal(1L, 5L);
	}
}
