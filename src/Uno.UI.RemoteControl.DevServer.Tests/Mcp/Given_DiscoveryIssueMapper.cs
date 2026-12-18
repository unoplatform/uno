using AwesomeAssertions;
using Uno.UI.DevServer.Cli.Helpers;
using Uno.UI.DevServer.Cli.Mcp;

namespace Uno.UI.RemoteControl.DevServer.Tests.Mcp;

[TestClass]
public class Given_DiscoveryIssueMapper
{
	[TestMethod]
	public void WhenNull_ReturnsEmpty()
	{
		var issues = DiscoveryIssueMapper.MapDiscoveryIssues(null);

		issues.Should().BeEmpty();
	}

	[TestMethod]
	public void WhenNoCandidates_ReportsNoSolutionFound()
	{
		var discovery = new DiscoveryInfo
		{
			ResolutionKind = WorkspaceResolutionKind.NoCandidates,
		};

		var issues = DiscoveryIssueMapper.MapDiscoveryIssues(discovery);

		issues.Should().HaveCount(1);
		issues[0].Code.Should().Be(IssueCode.NoSolutionFound);
		issues[0].Severity.Should().Be(ValidationSeverity.Warning);
	}

	[TestMethod]
	public void WhenAmbiguous_ReportsWorkspaceAmbiguous()
	{
		var discovery = new DiscoveryInfo
		{
			ResolutionKind = WorkspaceResolutionKind.Ambiguous,
			CandidateSolutions = ["/tmp/a.slnx", "/tmp/b.slnx"],
		};

		var issues = DiscoveryIssueMapper.MapDiscoveryIssues(discovery);

		issues.Should().HaveCount(1);
		issues[0].Code.Should().Be(IssueCode.WorkspaceAmbiguous);
		issues[0].Severity.Should().Be(ValidationSeverity.Warning);
		issues[0].Message.Should().Contain("Multiple Uno solutions matched the current directory");
		issues[0].Remediation.Should().Contain("uno_app_select_solution", "the agent can pick the solution itself instead of restarting the bridge");
	}

	[TestMethod]
	[Description("Several app projects without a solution are not something uno_app_select_solution can pick: point to --workspace (unoplatform/uno-private#2170)")]
	public void WhenAmbiguousBetweenProjects_PointsToWorkspace()
	{
		var discovery = new DiscoveryInfo
		{
			ResolutionKind = WorkspaceResolutionKind.Ambiguous,
			CandidateProjects = ["/tmp/A/A.csproj", "/tmp/B/B.csproj"],
		};

		var issues = DiscoveryIssueMapper.MapDiscoveryIssues(discovery);

		issues.Should().ContainSingle().Which.Code.Should().Be(IssueCode.WorkspaceAmbiguous);
		issues[0].Message.Should().Contain("Multiple Uno app projects");
		issues[0].Remediation.Should().Contain("--workspace").And.Contain("candidateProjects");
	}

	[TestMethod]
	public void WhenNoAppProjectResolves_TheMessageNamesProjects()
	{
		var discovery = new DiscoveryInfo
		{
			ResolutionKind = WorkspaceResolutionKind.NoValidWorkspace,
			CandidateProjects = ["/tmp/App/App.csproj"],
			UnoSdkProblem = UnoSdkProblem.NotFound,
			UnoSdkError = "No Uno.Sdk version found.",
		};

		var issues = DiscoveryIssueMapper.MapDiscoveryIssues(discovery);

		issues.Should().ContainSingle().Which.Message.Should().StartWith("Uno app projects were found, but none resolved");
	}

	[TestMethod]
	public void WhenNoValidWorkspace_ReportsRestartGuidanceForPostStartupChanges()
	{
		var discovery = new DiscoveryInfo
		{
			ResolutionKind = WorkspaceResolutionKind.NoValidWorkspace,
			CandidateSolutions = ["/tmp/app.slnx"],
		};

		var issues = DiscoveryIssueMapper.MapDiscoveryIssues(discovery);

		issues.Should().HaveCount(1);
		issues[0].Code.Should().Be(IssueCode.WorkspaceNotResolved);
		issues[0].Remediation.Should().Contain("restart the MCP bridge");
	}

	[TestMethod]
	public void WhenGlobalJsonMissing_ReportsUnoSdkVersionNotFound()
	{
		var discovery = new DiscoveryInfo { GlobalJsonPath = null };

		var issues = DiscoveryIssueMapper.MapDiscoveryIssues(discovery);

		issues.Should().HaveCount(1);
		issues[0].Code.Should().Be(IssueCode.UnoSdkVersionNotFound);
		issues[0].Severity.Should().Be(ValidationSeverity.Fatal);
	}

	[TestMethod]
	public void WhenGlobalJsonHasNoUnoSdk_ReportsUnoSdkVersionNotFound()
	{
		var discovery = new DiscoveryInfo
		{
			GlobalJsonPath = "/tmp/global.json",
			UnoSdkPackage = null,
			UnoSdkVersion = null,
		};

		var issues = DiscoveryIssueMapper.MapDiscoveryIssues(discovery);

		issues.Should().HaveCount(1);
		issues[0].Code.Should().Be(IssueCode.UnoSdkVersionNotFound);
		issues[0].Severity.Should().Be(ValidationSeverity.Fatal);
	}

	[TestMethod]
	[DataRow(nameof(UnoSdkProblem.ProjectsDisagree), nameof(IssueCode.UnoSdkPinsConflict), "same Uno.Sdk version")]
	[DataRow(nameof(UnoSdkProblem.InvalidOverride), nameof(IssueCode.WorkspaceNotResolved), "UNO_SDK_PACKAGE")]
	[DataRow(nameof(UnoSdkProblem.Unreadable), nameof(IssueCode.WorkspaceNotResolved), "can be read")]
	[Description("A version that is set but unusable isn't reported as a missing one, whether or not the workspace resolved")]
	public void WhenTheVersionIsUnusable_ReportsTheReason(string problem, string code, string remediation)
	{
		var discoveries = new[] { WorkspaceResolutionKind.CurrentDirectory, WorkspaceResolutionKind.NoValidWorkspace }
			.Select(resolutionKind => new DiscoveryInfo
			{
				ResolutionKind = resolutionKind,
				UnoSdkProblem = Enum.Parse<UnoSdkProblem>(problem),
				UnoSdkError = "the reason",
			});
		foreach (var discovery in discoveries)
		{
			var issues = DiscoveryIssueMapper.MapDiscoveryIssues(discovery);

			issues.Should().ContainSingle();
			issues[0].Code.ToString().Should().Be(code);
			issues[0].Severity.Should().Be(ValidationSeverity.Fatal);
			issues[0].Message.Should().Contain("the reason");
			issues[0].Remediation.Should().Contain(remediation);
		}
	}

	[TestMethod]
	public void WhenSdkNotInCache_ReportsSdkNotInCache()
	{
		var discovery = new DiscoveryInfo
		{
			GlobalJsonPath = "/tmp/global.json",
			UnoSdkPackage = "Uno.Sdk",
			UnoSdkVersion = "5.5.100",
			UnoSdkPath = null,
		};

		var issues = DiscoveryIssueMapper.MapDiscoveryIssues(discovery);

		issues.Should().HaveCount(1);
		issues[0].Code.Should().Be(IssueCode.SdkNotInCache);
		issues[0].Severity.Should().Be(ValidationSeverity.Fatal);
		issues[0].Remediation.Should().Contain("dotnet restore");
		issues[0].Remediation.Should().Contain("uno_app_select_solution");
	}

	[TestMethod]
	[Description("A workspace without a solution has none to select again: the retry is a bridge restart")]
	public void WhenSdkNotInCacheForAProjectWorkspace_TheRemediationDoesNotSelectASolution()
	{
		var discovery = new DiscoveryInfo
		{
			SelectedProjectPath = "/tmp/App/App.csproj",
			UnoSdkPackage = "Uno.Sdk",
			UnoSdkVersion = "5.5.100",
			UnoSdkPath = null,
		};

		var issues = DiscoveryIssueMapper.MapDiscoveryIssues(discovery);

		issues.Should().ContainSingle().Which.Remediation.Should().Contain("restart the MCP bridge");
	}

	[TestMethod]
	public void WhenPackagesJsonMissing_ReportsPackagesJsonNotFound()
	{
		var discovery = new DiscoveryInfo
		{
			GlobalJsonPath = "/tmp/global.json",
			UnoSdkPackage = "Uno.Sdk",
			UnoSdkVersion = "5.5.100",
			UnoSdkPath = "/nuget/uno.sdk/5.5.100",
			PackagesJsonPath = null,
			DotNetVersion = "10.0.100",
			DotNetTfm = "net11.0",
		};

		var issues = DiscoveryIssueMapper.MapDiscoveryIssues(discovery);

		issues.Should().Contain(i => i.Code == IssueCode.PackagesJsonNotFound);
		issues.First(i => i.Code == IssueCode.PackagesJsonNotFound).Severity.Should().Be(ValidationSeverity.Warning);
	}

	[TestMethod]
	public void WhenDevServerNotCached_ReportsDevServerPackageNotCached()
	{
		var discovery = new DiscoveryInfo
		{
			GlobalJsonPath = "/tmp/global.json",
			UnoSdkPackage = "Uno.Sdk",
			UnoSdkVersion = "5.5.100",
			UnoSdkPath = "/nuget/uno.sdk/5.5.100",
			PackagesJsonPath = "/nuget/uno.sdk/5.5.100/targets/netstandard2.0/packages.json",
			DevServerPackageVersion = "5.5.100",
			DevServerPackagePath = null,
			DotNetVersion = "10.0.100",
			DotNetTfm = "net11.0",
		};

		var issues = DiscoveryIssueMapper.MapDiscoveryIssues(discovery);

		issues.Should().Contain(i => i.Code == IssueCode.DevServerPackageNotCached);
		issues.First(i => i.Code == IssueCode.DevServerPackageNotCached).Severity.Should().Be(ValidationSeverity.Fatal);
		issues.First(i => i.Code == IssueCode.DevServerPackageNotCached).Remediation.Should().Contain("uno_app_select_solution");
	}

	[TestMethod]
	public void WhenHostBinaryMissing_ReportsHostBinaryNotFound()
	{
		var discovery = new DiscoveryInfo
		{
			GlobalJsonPath = "/tmp/global.json",
			UnoSdkPackage = "Uno.Sdk",
			UnoSdkVersion = "5.5.100",
			UnoSdkPath = "/nuget/uno.sdk/5.5.100",
			PackagesJsonPath = "/nuget/uno.sdk/5.5.100/targets/netstandard2.0/packages.json",
			DevServerPackageVersion = "5.5.100",
			DevServerPackagePath = "/nuget/uno.winui.devserver/5.5.100",
			DotNetVersion = "10.0.100",
			DotNetTfm = "net11.0",
			HostPath = null,
		};

		var issues = DiscoveryIssueMapper.MapDiscoveryIssues(discovery);

		issues.Should().Contain(i => i.Code == IssueCode.HostBinaryNotFound);
		issues.First(i => i.Code == IssueCode.HostBinaryNotFound).Severity.Should().Be(ValidationSeverity.Fatal);
	}

	[TestMethod]
	public void WhenDotNetMissing_ReportsDotNetNotFound()
	{
		var discovery = new DiscoveryInfo
		{
			GlobalJsonPath = "/tmp/global.json",
			UnoSdkPackage = "Uno.Sdk",
			UnoSdkVersion = "5.5.100",
			UnoSdkPath = "/nuget/uno.sdk/5.5.100",
			PackagesJsonPath = "/nuget/uno.sdk/5.5.100/targets/netstandard2.0/packages.json",
			DotNetVersion = null,
		};

		var issues = DiscoveryIssueMapper.MapDiscoveryIssues(discovery);

		issues.Should().Contain(i => i.Code == IssueCode.DotNetNotFound);
		issues.First(i => i.Code == IssueCode.DotNetNotFound).Severity.Should().Be(ValidationSeverity.Fatal);
	}

	[TestMethod]
	public void WhenFullyHealthy_ReturnsEmpty()
	{
		var discovery = new DiscoveryInfo
		{
			GlobalJsonPath = "/tmp/global.json",
			UnoSdkPackage = "Uno.Sdk",
			UnoSdkVersion = "5.5.100",
			UnoSdkPath = "/nuget/uno.sdk/5.5.100",
			PackagesJsonPath = "/nuget/uno.sdk/5.5.100/targets/netstandard2.0/packages.json",
			DevServerPackageVersion = "5.5.100",
			DevServerPackagePath = "/nuget/uno.winui.devserver/5.5.100",
			DotNetVersion = "10.0.100",
			DotNetTfm = "net11.0",
			HostPath = "/nuget/uno.winui.devserver/5.5.100/tools/rc/host/net11.0/Uno.UI.RemoteControl.Host.dll",
		};

		var issues = DiscoveryIssueMapper.MapDiscoveryIssues(discovery);

		issues.Should().BeEmpty();
	}

	[TestMethod]
	public void WhenMultipleIssues_ReportsAll()
	{
		var discovery = new DiscoveryInfo
		{
			GlobalJsonPath = "/tmp/global.json",
			UnoSdkPackage = "Uno.Sdk",
			UnoSdkVersion = "5.5.100",
			UnoSdkPath = "/nuget/uno.sdk/5.5.100",
			PackagesJsonPath = null, // Warning
			DotNetVersion = null, // Fatal
		};

		var issues = DiscoveryIssueMapper.MapDiscoveryIssues(discovery);

		issues.Should().HaveCount(2);
		issues.Should().Contain(i => i.Code == IssueCode.PackagesJsonNotFound);
		issues.Should().Contain(i => i.Code == IssueCode.DotNetNotFound);
	}

	// -------------------------------------------------------------------
	// Add-in degradation scenarios
	// -------------------------------------------------------------------

	[TestMethod]
	[Description("Settings package listed in packages.json but not in NuGet cache → AddInPackageNotCached")]
	public void WhenSettingsPackageNotCached_ReportsAddInPackageNotCached()
	{
		var discovery = new DiscoveryInfo
		{
			GlobalJsonPath = "/tmp/global.json",
			UnoSdkPackage = "Uno.Sdk",
			UnoSdkVersion = "5.5.100",
			UnoSdkPath = "/nuget/uno.sdk/5.5.100",
			PackagesJsonPath = "/nuget/uno.sdk/5.5.100/targets/netstandard2.0/packages.json",
			DevServerPackageVersion = "5.5.100",
			DevServerPackagePath = "/nuget/uno.winui.devserver/5.5.100",
			DotNetVersion = "10.0.100",
			DotNetTfm = "net11.0",
			HostPath = "/nuget/uno.winui.devserver/5.5.100/tools/rc/host/net11.0/Host.dll",
			SettingsPackageVersion = "1.2.3",
			SettingsPackagePath = null,
		};

		var issues = DiscoveryIssueMapper.MapDiscoveryIssues(discovery);

		issues.Should().Contain(i => i.Code == IssueCode.AddInPackageNotCached);
		issues.First(i => i.Code == IssueCode.AddInPackageNotCached).Severity.Should().Be(ValidationSeverity.Warning);
		issues.First(i => i.Code == IssueCode.AddInPackageNotCached).Remediation.Should().Contain("uno_app_select_solution");
	}

	[TestMethod]
	[Description("Convention-based add-in discovery threw an exception → AddInDiscoveryFallback")]
	public void WhenDiscoveryFailed_ReportsAddInDiscoveryFallback()
	{
		var discovery = new DiscoveryInfo
		{
			GlobalJsonPath = "/tmp/global.json",
			UnoSdkPackage = "Uno.Sdk",
			UnoSdkVersion = "5.5.100",
			UnoSdkPath = "/nuget/uno.sdk/5.5.100",
			PackagesJsonPath = "/nuget/uno.sdk/5.5.100/targets/netstandard2.0/packages.json",
			DevServerPackageVersion = "5.5.100",
			DevServerPackagePath = "/nuget/uno.winui.devserver/5.5.100",
			DotNetVersion = "10.0.100",
			DotNetTfm = "net11.0",
			HostPath = "/nuget/uno.winui.devserver/5.5.100/tools/rc/host/net11.0/Host.dll",
			AddInDiscoveryFailed = true,
		};

		var issues = DiscoveryIssueMapper.MapDiscoveryIssues(discovery);

		issues.Should().Contain(i => i.Code == IssueCode.AddInDiscoveryFallback);
		issues.First(i => i.Code == IssueCode.AddInDiscoveryFallback).Severity.Should().Be(ValidationSeverity.Warning);
	}

	[TestMethod]
	[Description("No global.json at all → exactly one UnoSdkVersionNotFound issue, no cascading errors")]
	public void FullDegradedScenario_NoGlobalJson_ReportsExactlyUnoSdkVersionNotFound()
	{
		var discovery = new DiscoveryInfo
		{
			GlobalJsonPath = null,
			AddInDiscoveryFailed = true, // should be ignored since global.json short-circuits
		};

		var issues = DiscoveryIssueMapper.MapDiscoveryIssues(discovery);

		issues.Should().HaveCount(1);
		issues[0].Code.Should().Be(IssueCode.UnoSdkVersionNotFound);
	}

	[TestMethod]
	[Description("Missing NuGet cache entries produce multiple issues without crashing")]
	public void FullDegradedScenario_MissingNuGetCache_ReportsMultipleIssues()
	{
		var discovery = new DiscoveryInfo
		{
			GlobalJsonPath = "/tmp/global.json",
			UnoSdkPackage = "Uno.Sdk",
			UnoSdkVersion = "5.5.100",
			UnoSdkPath = "/nuget/uno.sdk/5.5.100",
			PackagesJsonPath = "/nuget/uno.sdk/5.5.100/targets/netstandard2.0/packages.json",
			DevServerPackageVersion = "5.5.100",
			DevServerPackagePath = null, // Fatal
			DotNetVersion = "10.0.100",
			DotNetTfm = "net11.0",
			SettingsPackageVersion = "1.2.3",
			SettingsPackagePath = null, // Warning
			AddInDiscoveryFailed = true, // Warning
		};

		var issues = DiscoveryIssueMapper.MapDiscoveryIssues(discovery);

		issues.Should().HaveCount(3);
		issues.Should().Contain(i => i.Code == IssueCode.DevServerPackageNotCached);
		issues.Should().Contain(i => i.Code == IssueCode.AddInPackageNotCached);
		issues.Should().Contain(i => i.Code == IssueCode.AddInDiscoveryFallback);
	}

	// -------------------------------------------------------------------
	// Explicitly selected solution that does not resolve
	// -------------------------------------------------------------------

	[TestMethod]
	[Description("A selected solution that no longer exists is named as missing")]
	public void MapUnresolvedSelection_WhenSolutionIsMissing_SaysItDoesNotExist()
	{
		var solution = MissingSolution();

		var issue = DiscoveryIssueMapper.MapUnresolvedSelection(solution, selectionIsKept: true);

		issue.Code.Should().Be(IssueCode.WorkspaceNotResolved);
		issue.Severity.Should().Be(ValidationSeverity.Fatal);
		issue.Message.Should().Contain(solution).And.Contain("does not exist");
		issue.Remediation.Should().Contain("uno_app_select_solution");
	}

	[TestMethod]
	[Description("A selected solution no Uno.Sdk version applies to carries the resolver's reason, and asks to pin the version in a project or the solution's global.json")]
	public void MapUnresolvedSelection_WhenNoUnoSdkVersion_CarriesTheReason()
	{
		var root = CreateTempDirectory();

		try
		{
			var solution = CreateFile(root, "src", "App.slnx");

			var issue = DiscoveryIssueMapper.MapUnresolvedSelection(solution, selectionIsKept: true, UnoSdkProblem.NotFound, "No Uno.Sdk version found.");

			issue.Code.Should().Be(IssueCode.WorkspaceNotResolved);
			issue.Message.Should().Contain(solution).And.Contain("No Uno.Sdk version found.");
			issue.Remediation.Should().Contain("Sdk attribute").And.Contain("the solution's global.json");
		}
		finally
		{
			Directory.Delete(root, recursive: true);
		}
	}

	[TestMethod]
	[Description("App projects using different Uno.Sdk versions are fixed by aligning them, not by adding a global.json, which their pins would win over")]
	public void MapUnresolvedSelection_WhenProjectsDisagree_AsksToAlignThem()
	{
		var root = CreateTempDirectory();

		try
		{
			var solution = CreateFile(root, "src", "App.slnx");

			var issue = DiscoveryIssueMapper.MapUnresolvedSelection(solution, selectionIsKept: false, UnoSdkProblem.ProjectsDisagree, "The app projects use different Uno.Sdk versions");

			issue.Message.Should().Contain("The app projects use different Uno.Sdk versions");
			issue.Remediation.Should().Contain("same Uno.Sdk version").And.NotContain("global.json");
		}
		finally
		{
			Directory.Delete(root, recursive: true);
		}
	}

	[TestMethod]
	[DataRow(true, "starts by itself")]
	[DataRow(false, "uno_app_select_solution again")]
	[Description("A kept selection starts by itself once fixed; a rejected one is not kept and must be selected again")]
	public void MapUnresolvedSelection_RemediationDependsOnWhetherTheSelectionIsKept(bool selectionIsKept, string expected)
	{
		var root = CreateTempDirectory();

		try
		{
			CreateNonUnoGlobalJson(root);
			var solution = CreateFile(root, "src", "App.slnx");

			var issue = DiscoveryIssueMapper.MapUnresolvedSelection(solution, selectionIsKept);

			issue.Remediation.Should().Contain(expected);
		}
		finally
		{
			Directory.Delete(root, recursive: true);
		}
	}

	[TestMethod]
	[Description("No selection, or one that is not explicit, has no selection issue")]
	public void MapSelectionIssue_WhenSelectionIsNotExplicit_ReturnsNull()
	{
		var selection = new WorkspaceSelectionSnapshot { SelectedSolutionPath = MissingSolution() };

		DiscoveryIssueMapper.MapSelectionIssue(null, monitorFoundNoSolution: true).Should().BeNull();
		DiscoveryIssueMapper.MapSelectionIssue(selection, monitorFoundNoSolution: true).Should().BeNull();
	}

	[TestMethod]
	[Description("An explicit selection that does not resolve is reported, as a kept selection")]
	public void MapSelectionIssue_WhenExplicitSelectionIsUnresolved_ReportsIt()
	{
		var missing = MissingSolution();
		var selection = new WorkspaceSelectionSnapshot { SelectedSolutionPath = missing, IsExplicitSolutionSelection = true };

		var issue = DiscoveryIssueMapper.MapSelectionIssue(selection, monitorFoundNoSolution: false);

		issue.Should().NotBeNull();
		issue!.Message.Should().Contain(missing);
		issue.Remediation.Should().Contain("starts by itself");
	}

	[TestMethod]
	[Description("A resolved explicit selection whose file the monitor could not find (deleted before the watcher reacted) is reported missing")]
	public void MapSelectionIssue_WhenResolvedSelectionIsMissingForTheMonitor_ReportsIt()
	{
		var missing = MissingSolution();
		var selection = new WorkspaceSelectionSnapshot
		{
			SelectedSolutionPath = missing,
			EffectiveWorkspaceDirectory = Path.GetDirectoryName(missing),
			IsExplicitSolutionSelection = true,
		};

		DiscoveryIssueMapper.MapSelectionIssue(selection, monitorFoundNoSolution: true)!.Message.Should().Contain("does not exist");
		DiscoveryIssueMapper.MapSelectionIssue(selection, monitorFoundNoSolution: false).Should().BeNull();
	}

	[TestMethod]
	[Description("The monitor's no-solution flag is ignored while the resolved selection exists: it is stale from an earlier cycle, and blaming the global.json would be false")]
	public void MapSelectionIssue_WhenMonitorFlagIsStaleAndFileExists_ReturnsNull()
	{
		var root = CreateTempDirectory();

		try
		{
			var solution = CreateFile(root, "src", "App.slnx");
			var selection = new WorkspaceSelectionSnapshot
			{
				SelectedSolutionPath = solution,
				EffectiveWorkspaceDirectory = root,
				IsExplicitSolutionSelection = true,
			};

			DiscoveryIssueMapper.MapSelectionIssue(selection, monitorFoundNoSolution: true).Should().BeNull();
		}
		finally
		{
			Directory.Delete(root, recursive: true);
		}
	}

	private static string MissingSolution()
		=> Path.Join(Path.GetTempPath(), $"uno-issue-tests-{Guid.NewGuid():N}", "App.slnx");

	private static string CreateNonUnoGlobalJson(string root)
	{
		var globalJson = Path.Join(root, "global.json");
		File.WriteAllText(globalJson, """{"sdk":{"version":"10.0.100"}}""");
		return globalJson;
	}

	private static string CreateTempDirectory()
	{
		var path = Path.Join(Path.GetTempPath(), $"uno-issue-tests-{Guid.NewGuid():N}");
		Directory.CreateDirectory(path);
		return path;
	}

	private static string CreateFile(string root, params string[] segments)
	{
		var path = Path.Join([root, .. segments]);
		Directory.CreateDirectory(Path.GetDirectoryName(path)!);
		File.WriteAllText(path, string.Empty);
		return path;
	}
}
