using AwesomeAssertions;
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
	public void When_Zip_Entry_Escapes_Root_Then_It_Is_Rejected()
	{
		var root = Path.Combine(Path.GetTempPath(), "baseline");

		AzureDevOpsBaselineProvider.GetExtractionPath(root, "UITests-1/A.png").Should().Be(Path.Combine(root, "UITests-1", "A.png"));
		AzureDevOpsBaselineProvider.GetExtractionPath(root, "../evil.png").Should().BeNull();
		AzureDevOpsBaselineProvider.GetExtractionPath(root, "UITests-1/../../evil.png").Should().BeNull();
	}

	[TestMethod]
	public void When_Comments_Parsed_Then_Ids_And_Bodies_Are_Read()
	{
		var comments = GitHubComments.Parse("""[{"id":12,"body":"hi","user":{"login":"x"}},{"id":13,"body":null}]"""u8);

		comments.Should().Equal(new GitHubCommentDto(12, "hi"), new GitHubCommentDto(13, null));
	}
}
