using AwesomeAssertions;
using Uno.UI.TestComparer.Comparison;
using Uno.UI.TestComparer.Reporting;

namespace Uno.UI.TestComparer.Tests;

[TestClass]
public class Given_Reports
{
	[TestMethod]
	public void When_Changes_Then_Markdown_Lists_Them_With_Marker()
	{
		var report = CreateReport(Entry("Buttons_Sample.png", ComparisonStatus.Changed), Entry("Flaky.png", ComparisonStatus.Unstable));

		var markdown = MarkdownSummary.Build(report, "https://example.com/build/1");

		markdown.Should().Contain(MarkdownSummary.GetMarker("skia-linux"));
		markdown.Should().Contain("Buttons_Sample.png");
		markdown.Should().Contain("Flaky.png");
		markdown.Should().Contain("https://example.com/build/1");
		markdown.Should().Contain("**1** changed");
	}

	[TestMethod]
	public void When_Links_Given_Then_Markdown_Links_Report_And_Artifacts()
	{
		var report = CreateReport(Entry("A.png", ComparisonStatus.Changed));

		var markdown = MarkdownSummary.Build(report, "https://example.com/report.html", "https://example.com/artifacts");

		markdown.Should().Contain("(https://example.com/report.html)");
		markdown.Should().Contain("(https://example.com/artifacts)");
	}

	[TestMethod]
	public void When_Artifact_Download_Url_Then_Points_At_Single_File()
	{
		var url = ReportLinks.ToFileUrl(
			"https://artprodcus3.artifacts.visualstudio.com/A1/P1/_apis/artifact/abc0/content?format=zip",
			"report.html");

		url.Should().Be("https://artprodcus3.artifacts.visualstudio.com/A1/P1/_apis/artifact/abc0/content?format=file&subPath=%2Freport.html");
	}

	[TestMethod]
	public void When_Report_Json_Round_Trips_Then_Entries_Are_Kept()
	{
		var report = CreateReport(Entry("A.png", ComparisonStatus.Changed), Entry("B.png", ComparisonStatus.Unstable));
		var path = Path.Combine(TestImages.CreateTempDirectory(), "report.json");

		ReportLinks.SaveReport(report, path);
		var loaded = ReportLinks.LoadReport(path);

		loaded.Platform.Should().Be("skia-linux");
		loaded.Entries.Select(e => (e.Name, e.Status, e.DifferentPixels)).Should().Equal(("A.png", ComparisonStatus.Changed, 4), ("B.png", ComparisonStatus.Unstable, 4));
	}

	[TestMethod]
	public void When_No_Changes_Then_Markdown_Says_So()
	{
		var markdown = MarkdownSummary.Build(CreateReport(), reportUrl: null);

		markdown.Should().Contain("No visual changes");
	}

	[TestMethod]
	public void When_Html_Written_Then_Images_Are_Embedded_And_Names_Escaped()
	{
		var report = CreateReport(Entry("<script>.png", ComparisonStatus.Changed));
		var path = Path.Combine(TestImages.CreateTempDirectory(), "report.html");

		HtmlReport.Write(report, path, maxEmbeddedEntries: 10);

		var html = File.ReadAllText(path);
		html.Should().Contain("data:image/");
		html.Should().Contain("&lt;script&gt;.png");
		html.Should().NotContain("<script>.png");
	}

	[TestMethod]
	public void When_Over_Embed_Limit_Then_Extra_Entries_Are_Listed_Without_Images()
	{
		var report = CreateReport(Entry("A.png", ComparisonStatus.Changed), Entry("B.png", ComparisonStatus.Changed));
		var path = Path.Combine(TestImages.CreateTempDirectory(), "report.html");

		HtmlReport.Write(report, path, maxEmbeddedEntries: 1);

		var html = File.ReadAllText(path);
		CountOccurrences(html, "data:image/").Should().Be(3);
		html.Should().Contain("B.png");
	}

	[TestMethod]
	public void When_Unstable_Then_Listed_Without_Images()
	{
		var report = CreateReport(Entry("Flaky.png", ComparisonStatus.Unstable));
		var path = Path.Combine(TestImages.CreateTempDirectory(), "report.html");

		HtmlReport.Write(report, path, maxEmbeddedEntries: 10);

		var html = File.ReadAllText(path);
		html.Should().NotContain("data:image/");
		html.Should().Contain("Flaky.png");
	}

	private static int CountOccurrences(string text, string value)
	{
		var count = 0;
		for (var i = text.IndexOf(value, StringComparison.Ordinal); i >= 0; i = text.IndexOf(value, i + 1, StringComparison.Ordinal))
		{
			count++;
		}

		return count;
	}

	private static ComparisonReport CreateReport(params ComparisonEntry[] entries) => new()
	{
		Platform = "skia-linux",
		HasBaseline = true,
		BaselineDescription = "build 1",
		Total = 10,
		Unchanged = 10 - entries.Length,
		Entries = entries.ToList(),
	};

	private static ComparisonEntry Entry(string name, ComparisonStatus status)
	{
		var png = TestImages.Solid(4, 4, 1, 2, 3).EncodePng();
		return new ComparisonEntry
		{
			Name = name,
			Status = status,
			DifferentPixels = 4,
			TotalPixels = 16,
			Before = png,
			After = png,
			Diff = png,
		};
	}
}
