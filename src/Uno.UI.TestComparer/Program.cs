using System.Diagnostics;
using Mono.Options;
using Uno.UI.TestComparer.Comparison;
using Uno.UI.TestComparer.Manifest;
using Uno.UI.TestComparer.Reporting;
using Uno.UI.TestComparer.Services;

namespace Uno.UI.TestComparer;

internal static class Program
{
	private const string Usage = """
		Usage:
		  manifest <screenshots-dir> [--output=<file>]
		      Hashes every PNG under the directory into <dir>/manifest.json.

		  compare --platform=<name> --current=<dir> --output=<dir> [baseline] [options]
		      Compares the current screenshots with a baseline and writes report.html, report.json and summary.md.
		    Baseline, local:  --baseline=<dir> [--previous-baseline=<dir>]...
		    Baseline, Azure DevOps (token in SYSTEM_ACCESSTOKEN):
		      --azdo-collection=<uri> --azdo-project=<name> --azdo-definition=<id> --azdo-branch=<ref>
		      --azdo-artifact=<name> --azdo-artifact-path=<path> [--azdo-commit=<sha>] [--azdo-build=<current id>]
		    Options:
		      --threshold=<0..1>             per-pixel color threshold (default 0.1)
		      --max-different-pixels=<n>     images with at most n differing pixels count as unchanged (default 20)
		      --max-embedded=<n>             entries with images embedded in report.html (default 60)
		      --report-url=<url>             where reviewers find report.html, linked from the summary

		  comment --report=<report.json> --github-repo=<owner/name> --github-pr=<n> [options]
		      Upserts the summary as a PR comment (token in GITHUB_TOKEN), run once the report artifact is published.
		    Options:
		      --artifacts-url=<url>          the build's artifacts page
		      --azdo-collection=<uri> --azdo-project=<name> --azdo-build=<id> --azdo-artifact=<name>
		                                     links report.html in that published artifact (token in SYSTEM_ACCESSTOKEN)
		""";

	public static async Task<int> Main(string[] args)
	{
		try
		{
			return args.FirstOrDefault() switch
			{
				"manifest" => RunManifest(args[1..]),
				"compare" => await RunCompareAsync(args[1..]),
				"comment" => await RunCommentAsync(args[1..]),
				_ => PrintUsage(),
			};
		}
		catch (OptionException e)
		{
			Console.Error.WriteLine(e.Message);
			return PrintUsage();
		}
	}

	private static int PrintUsage()
	{
		Console.Error.WriteLine(Usage);
		return 2;
	}

	private static int RunManifest(string[] args)
	{
		string? output = null;
		var rest = new OptionSet { { "output=", v => output = v } }.Parse(args);
		if (rest.Count != 1)
		{
			return PrintUsage();
		}

		var root = rest[0];
		var stopwatch = Stopwatch.StartNew();
		var manifest = ScreenshotManifest.Build(root);
		manifest.Save(output ?? Path.Combine(root, ScreenshotManifest.FileName));
		Console.WriteLine($"Hashed {manifest.Images.Count} screenshots in {stopwatch.Elapsed.TotalSeconds:F1}s.");
		return 0;
	}

	private static async Task<int> RunCompareAsync(string[] args)
	{
		string? platform = null, current = null, output = null, baselineDir = null;
		List<string> previousBaselineDirs = new();
		string? azdoCollection = null, azdoProject = null, azdoBranch = null, azdoArtifact = null, azdoArtifactPath = null, azdoCommit = null;
		int? azdoDefinition = null, azdoBuild = null;
		string? reportUrl = null;
		ComparisonOptions options = new();
		var maxEmbedded = 60;

		new OptionSet
		{
			{ "platform=", v => platform = v },
			{ "current=", v => current = v },
			{ "output=", v => output = v },
			{ "baseline=", v => baselineDir = v },
			{ "previous-baseline=", v => previousBaselineDirs.Add(v) },
			{ "azdo-collection=", v => azdoCollection = v },
			{ "azdo-project=", v => azdoProject = v },
			{ "azdo-definition=", (int v) => azdoDefinition = v },
			{ "azdo-branch=", v => azdoBranch = v },
			{ "azdo-artifact=", v => azdoArtifact = v },
			{ "azdo-artifact-path=", v => azdoArtifactPath = v },
			{ "azdo-commit=", v => azdoCommit = NullIfEmpty(v) },
			{ "azdo-build=", (int v) => azdoBuild = v },
			{ "threshold=", (double v) => options = options with { Threshold = v } },
			{ "max-different-pixels=", (int v) => options = options with { MaxDifferentPixels = v } },
			{ "max-embedded=", (int v) => maxEmbedded = v },
			{ "report-url=", v => reportUrl = NullIfEmpty(v) },
		}.Parse(args);

		if (platform is null || current is null || output is null)
		{
			return PrintUsage();
		}

		var stopwatch = Stopwatch.StartNew();
		Directory.CreateDirectory(output);

		var manifestPath = Path.Combine(current, ScreenshotManifest.FileName);
		var currentManifest = File.Exists(manifestPath) ? ScreenshotManifest.Load(manifestPath) : ScreenshotManifest.Build(current);
		Console.WriteLine($"Current: {currentManifest.Images.Count} screenshots ({stopwatch.Elapsed.TotalSeconds:F1}s).");

		var useAzureDevOps = azdoCollection is not null && azdoProject is not null && azdoDefinition is not null
			&& azdoBranch is not null && azdoArtifact is not null && azdoArtifactPath is not null;
		using var http = useAzureDevOps
			? AzureDevOpsBaselineProvider.CreateClient(Environment.GetEnvironmentVariable("SYSTEM_ACCESSTOKEN") ?? throw new InvalidOperationException("SYSTEM_ACCESSTOKEN is not set."))
			: null;

		Baseline? baseline = null;
		if (baselineDir is not null)
		{
			baseline = new(
				ScreenshotManifest.Build(baselineDir),
				previousBaselineDirs.Select(ScreenshotManifest.Build).ToList(),
				new DirectoryImageSource(baselineDir),
				Path.GetFileName(Path.TrimEndingDirectorySeparator(baselineDir)),
				Url: null);
		}
		else if (http is not null)
		{
			AzureDevOpsBaselineProvider provider = new(http, new AzureDevOpsOptions
			{
				CollectionUri = new Uri(azdoCollection!.EndsWith('/') ? azdoCollection : azdoCollection + "/"),
				Project = azdoProject!,
				DefinitionId = azdoDefinition!.Value,
				Branch = azdoBranch!,
				ArtifactName = azdoArtifact!,
				ArtifactPath = azdoArtifactPath!.Trim('/'),
				PreferredCommit = azdoCommit,
				CurrentBuildId = azdoBuild,
			});

			baseline = await provider.GetAsync(CancellationToken.None);
		}

		return await CompareAndReportAsync(platform, current, output, currentManifest, baseline, options, maxEmbedded, reportUrl, stopwatch);
	}

	private static async Task<int> CompareAndReportAsync(
		string platform,
		string current,
		string output,
		ScreenshotManifest currentManifest,
		Baseline? baseline,
		ComparisonOptions options,
		int maxEmbedded,
		string? reportUrl,
		Stopwatch stopwatch)
	{
		Console.WriteLine(baseline is null
			? "No baseline found."
			: $"Baseline: {baseline.Description}, {baseline.Manifest.Images.Count} screenshots, {baseline.History.Count} older baselines for flake detection.");

		var report = await ScreenshotComparison.RunAsync(platform, current, currentManifest, baseline, options, CancellationToken.None);

		ReportLinks.SaveReport(report, Path.Combine(output, "report.json"));
		HtmlReport.Write(report, Path.Combine(output, "report.html"), maxEmbedded);
		var summary = MarkdownSummary.Build(report, reportUrl);
		var summaryPath = Path.GetFullPath(Path.Combine(output, "summary.md"));
		File.WriteAllText(summaryPath, summary);

		Console.WriteLine(
			$"Compared in {stopwatch.Elapsed.TotalSeconds:F1}s: {report.Unchanged} identical, {report.WithinTolerance} within tolerance, "
			+ $"{report.Count(ComparisonStatus.Changed)} changed, {report.Count(ComparisonStatus.Unstable)} unstable, "
			+ $"{report.Count(ComparisonStatus.Added)} added, {report.Count(ComparisonStatus.Removed)} removed.");

		if (Environment.GetEnvironmentVariable("TF_BUILD") is not null)
		{
			Console.WriteLine($"##vso[task.uploadsummary]{summaryPath}");
		}

		return 0;
	}

	private static async Task<int> RunCommentAsync(string[] args)
	{
		string? reportPath = null, githubRepo = null, artifactsUrl = null;
		string? azdoCollection = null, azdoProject = null, azdoArtifact = null;
		int? githubPr = null, azdoBuild = null;

		new OptionSet
		{
			{ "report=", v => reportPath = v },
			{ "github-repo=", v => githubRepo = NullIfEmpty(v) },
			{ "github-pr=", v => githubPr = int.TryParse(v, out var pr) ? pr : null },
			{ "artifacts-url=", v => artifactsUrl = NullIfEmpty(v) },
			{ "azdo-collection=", v => azdoCollection = NullIfEmpty(v) },
			{ "azdo-project=", v => azdoProject = NullIfEmpty(v) },
			{ "azdo-build=", (int v) => azdoBuild = v },
			{ "azdo-artifact=", v => azdoArtifact = NullIfEmpty(v) },
		}.Parse(args);

		if (reportPath is null || githubRepo is null || githubPr is null)
		{
			return PrintUsage();
		}

		// An undefined pipeline variable (fork builds) arrives as the literal "$(Name)".
		var token = Environment.GetEnvironmentVariable("GITHUB_TOKEN");
		if (string.IsNullOrEmpty(token) || token.StartsWith("$(", StringComparison.Ordinal))
		{
			Console.WriteLine("GITHUB_TOKEN is not set, skipping the PR comment.");
			return 0;
		}

		var report = ReportLinks.LoadReport(reportPath);
		string? reportUrl = null;
		if (azdoCollection is not null && azdoProject is not null && azdoBuild is not null && azdoArtifact is not null
			&& Environment.GetEnvironmentVariable("SYSTEM_ACCESSTOKEN") is { Length: > 0 } azdoToken)
		{
			using var http = AzureDevOpsBaselineProvider.CreateClient(azdoToken);
			var collection = new Uri(azdoCollection.EndsWith('/') ? azdoCollection : azdoCollection + "/");
			reportUrl = await ReportLinks.ResolveFileUrlAsync(http, collection, azdoProject, azdoBuild.Value, azdoArtifact, "report.html", CancellationToken.None);
			Console.WriteLine(reportUrl is null ? $"Artifact '{azdoArtifact}' not found, linking the artifacts page only." : $"Report: {reportUrl}");
		}

		try
		{
			// Quiet PRs get no comment, but a comment from an earlier build is always brought up to date.
			var hasChanges = report.Entries.Any(e => e.Status is not ComparisonStatus.Unstable);
			var summary = MarkdownSummary.Build(report, reportUrl ?? artifactsUrl, reportUrl is null ? null : artifactsUrl);
			var posted = await new GitHubComments(token, githubRepo).UpsertAsync(githubPr.Value, MarkdownSummary.GetMarker(report.Platform), summary, createIfMissing: hasChanges, CancellationToken.None);
			Console.WriteLine(posted ? $"Updated the PR #{githubPr} comment." : "No changes, no PR comment.");
		}
		catch (HttpRequestException e)
		{
			Console.WriteLine($"##vso[task.logissue type=warning]Could not update the PR comment: {e.Message}");
		}

		return 0;
	}

	private static string? NullIfEmpty(string? value) => string.IsNullOrWhiteSpace(value) ? null : value;
}
