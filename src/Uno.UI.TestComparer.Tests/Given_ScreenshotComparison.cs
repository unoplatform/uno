using AwesomeAssertions;
using Uno.UI.TestComparer.Comparison;
using Uno.UI.TestComparer.Manifest;

namespace Uno.UI.TestComparer.Tests;

[TestClass]
public class Given_ScreenshotComparison
{
	private string _baselineRoot = null!;
	private string _currentRoot = null!;

	[TestInitialize]
	public void Setup()
	{
		_baselineRoot = TestImages.CreateTempDirectory();
		_currentRoot = TestImages.CreateTempDirectory();

		var white = TestImages.Solid(40, 40, 255, 255, 255);
		white.Save(_baselineRoot, "UITests-1/Same.png");
		white.Save(_baselineRoot, "UITests-1/Changed.png");
		white.Save(_baselineRoot, "UITests-1/Noise.png");
		white.Save(_baselineRoot, "UITests-1/Removed.png");

		white.Save(_currentRoot, "UITests-2/Same.png");
		white.With(5, 5, 10, 10, 0, 0, 255).Save(_currentRoot, "UITests-2/Changed.png");
		white.With(0, 0, 1, 1, 0, 0, 0).Save(_currentRoot, "UITests-2/Noise.png");
		white.Save(_currentRoot, "UITests-2/Added.png");
	}

	[TestMethod]
	public async Task When_Compared_Then_Images_Are_Classified()
	{
		var report = await RunAsync(new ComparisonOptions { MaxDifferentPixels = 2 });

		report.HasBaseline.Should().BeTrue();
		report.Total.Should().Be(4);
		report.Unchanged.Should().Be(1);
		report.WithinTolerance.Should().Be(1);
		report.Entries.Select(e => (e.Name, e.Status)).Should().Equal(
			("Changed.png", ComparisonStatus.Changed),
			("Added.png", ComparisonStatus.Added),
			("Removed.png", ComparisonStatus.Removed));
	}

	[TestMethod]
	public async Task When_Changed_Then_Before_After_And_Diff_Are_Kept()
	{
		var report = await RunAsync(new ComparisonOptions());

		var changed = report.Entries.Single(e => e.Name == "Changed.png");
		changed.DifferentPixels.Should().Be(100);
		changed.TotalPixels.Should().Be(1600);
		changed.Before.Should().NotBeNull();
		changed.After.Should().NotBeNull();
		changed.Diff.Should().NotBeNull();
	}

	[TestMethod]
	public async Task When_Image_Also_Changed_Between_Baselines_Then_It_Is_Unstable()
	{
		var previousRoot = TestImages.CreateTempDirectory();
		TestImages.Solid(40, 40, 255, 255, 255).With(0, 0, 3, 3, 9, 9, 9).Save(previousRoot, "UITests-0/Changed.png");
		var previous = ScreenshotManifest.Build(previousRoot);

		var report = await RunAsync(new ComparisonOptions(), previous);

		report.Entries.Single(e => e.Name == "Changed.png").Status.Should().Be(ComparisonStatus.Unstable);
	}

	[TestMethod]
	public async Task When_Image_Matches_An_Older_Baseline_Then_It_Is_Unstable()
	{
		var stableRoot = TestImages.CreateTempDirectory();
		TestImages.Solid(40, 40, 255, 255, 255).Save(stableRoot, "UITests-0/Changed.png");
		var olderRoot = TestImages.CreateTempDirectory();
		TestImages.Solid(40, 40, 255, 255, 255).With(5, 5, 10, 10, 0, 0, 255).Save(olderRoot, "UITests-0/Changed.png");

		var report = await RunAsync(new ComparisonOptions(), ScreenshotManifest.Build(stableRoot), ScreenshotManifest.Build(olderRoot));

		report.Entries.Single(e => e.Name == "Changed.png").Status.Should().Be(ComparisonStatus.Unstable);
	}

	[TestMethod]
	public async Task When_History_Agrees_With_Baseline_Then_Change_Is_Reported()
	{
		var report = await RunAsync(new ComparisonOptions(), ScreenshotManifest.Build(_baselineRoot), ScreenshotManifest.Build(_baselineRoot));

		report.Entries.Single(e => e.Name == "Changed.png").Status.Should().Be(ComparisonStatus.Changed);
	}

	[TestMethod]
	public async Task When_Current_Capture_Never_Settled_Then_It_Is_Unstable()
	{
		File.WriteAllLines(Path.Join(_currentRoot, "UITests-2", ScreenshotManifest.UnstableCapturesFileName), ["Changed.png"]);

		var report = await RunAsync(new ComparisonOptions());

		report.Entries.Single(e => e.Name == "Changed.png").Status.Should().Be(ComparisonStatus.Unstable);
	}

	[TestMethod]
	public async Task When_Baseline_Capture_Never_Settled_Then_It_Is_Unstable()
	{
		File.WriteAllLines(Path.Join(_baselineRoot, "UITests-1", ScreenshotManifest.UnstableCapturesFileName), ["Changed.png"]);

		var report = await RunAsync(new ComparisonOptions());

		report.Entries.Single(e => e.Name == "Changed.png").Status.Should().Be(ComparisonStatus.Unstable);
	}

	[TestMethod]
	public async Task When_Current_Screenshot_Is_Unreadable_Then_It_Is_Unstable_Not_Removed()
	{
		File.WriteAllBytes(Path.Join(_currentRoot, "UITests-2", "Removed.png"), []);

		var report = await RunAsync(new ComparisonOptions());

		report.Entries.Single(e => e.Name == "Removed.png").Status.Should().Be(ComparisonStatus.Unstable);
	}

	[TestMethod]
	public async Task When_No_Baseline_Then_Nothing_Is_Reported_As_Changed()
	{
		var report = await ScreenshotComparison.RunAsync(
			"skia-linux",
			_currentRoot,
			ScreenshotManifest.Build(_currentRoot),
			baseline: null,
			new ComparisonOptions(),
			CancellationToken.None);

		report.HasBaseline.Should().BeFalse();
		report.Total.Should().Be(4);
		report.Entries.Should().BeEmpty();
	}

	private Task<ComparisonReport> RunAsync(ComparisonOptions options, params ScreenshotManifest[] history)
	{
		Baseline baseline = new(
			ScreenshotManifest.Build(_baselineRoot),
			history,
			new DirectoryImageSource(_baselineRoot),
			"local baseline",
			Url: null);

		return ScreenshotComparison.RunAsync(
			"skia-linux",
			_currentRoot,
			ScreenshotManifest.Build(_currentRoot),
			baseline,
			options,
			CancellationToken.None);
	}
}
