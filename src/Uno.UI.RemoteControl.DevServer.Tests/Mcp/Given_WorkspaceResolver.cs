using AwesomeAssertions;
using Microsoft.Extensions.Logging.Abstractions;
using Uno.UI.DevServer.Cli.Helpers;
using Uno.UI.DevServer.Cli.Mcp;

namespace Uno.UI.RemoteControl.DevServer.Tests.Mcp;

[TestClass]
public class Given_WorkspaceResolver
{
	private const string App = """<Project Sdk="Uno.Sdk/6.6.0-dev.1"><PropertyGroup><OutputType>Exe</OutputType></PropertyGroup></Project>""";

	[TestMethod]
	public async Task WhenResolvingExplicitSolution_CandidateScanRunsOnlyOnce()
	{
		var root = CreateTempDirectory();
		try
		{
			var workspace = Path.Combine(root, "src");
			var solutionPath = Path.Combine(workspace, "App.slnx");
			Directory.CreateDirectory(workspace);
			await File.WriteAllTextAsync(Path.Combine(workspace, "global.json"), """{"msbuild-sdks":{"Uno.Sdk":"6.6.0-dev.1"}}""");
			await File.WriteAllTextAsync(solutionPath, string.Empty);

			var finder = new CountingSolutionFileFinder([solutionPath]);
			var resolver = new WorkspaceResolver(NullLogger<WorkspaceResolver>.Instance, finder);

			var result = await resolver.ResolveSolutionAsync(root, solutionPath);

			result.IsResolved.Should().BeTrue();
			result.SelectedSolutionPath.Should().Be(solutionPath);
			result.CandidateSolutions.Should().ContainSingle().Which.Should().Be(solutionPath);
			finder.CallCount.Should().Be(1);
		}
		finally
		{
			Directory.Delete(root, recursive: true);
		}
	}

	[TestMethod]
	[Description("An explicitly chosen solution resolves wherever it is: the candidate scan only suggests (unoplatform/uno#25524)")]
	public async Task WhenResolvingSolutionOutsideTheCandidateScan_SolutionIsResolved()
	{
		var root = CreateTempDirectory();
		var externalRoot = CreateTempDirectory();
		try
		{
			var scannedSolution = Path.Join(root, "Scanned.slnx");
			await File.WriteAllTextAsync(scannedSolution, string.Empty);
			var deepDirectory = Path.Join(externalRoot, "a", "b", "c", "d");
			Directory.CreateDirectory(deepDirectory);
			await File.WriteAllTextAsync(Path.Join(externalRoot, "global.json"), """{"msbuild-sdks":{"Uno.Sdk":"6.6.0-dev.1"}}""");
			var selectedSolution = Path.Join(deepDirectory, "App.slnx");
			await File.WriteAllTextAsync(selectedSolution, string.Empty);

			var resolver = new WorkspaceResolver(NullLogger<WorkspaceResolver>.Instance, new CountingSolutionFileFinder([scannedSolution]));

			var result = await resolver.ResolveSolutionAsync(root, selectedSolution);

			result.IsResolved.Should().BeTrue();
			result.SelectedSolutionPath.Should().Be(selectedSolution);
			result.EffectiveWorkspaceDirectory.Should().Be(externalRoot);
			result.SelectionSource.Should().Be(WorkspaceSelectionSource.UserSelected);
			result.CandidateSolutions.Should().Equal([scannedSolution], "candidates stay the scanned suggestions; the selection is reported as SelectedSolutionPath");
		}
		finally
		{
			Directory.Delete(root, recursive: true);
			Directory.Delete(externalRoot, recursive: true);
		}
	}

	[TestMethod]
	[Description("An explicit solution that does not resolve keeps its path, so it stays selected until it does")]
	public async Task WhenExplicitSolutionDoesNotResolve_ItStaysSelected()
	{
		var root = CreateTempDirectory();
		try
		{
			await File.WriteAllTextAsync(Path.Join(root, "global.json"), """{"sdk":{"version":"10.0.100"}}""");
			var solutionPath = Path.Join(root, "App.slnx");
			await File.WriteAllTextAsync(solutionPath, string.Empty);
			var resolver = new WorkspaceResolver(NullLogger<WorkspaceResolver>.Instance, new CountingSolutionFileFinder([]));

			var result = await resolver.ResolveSolutionAsync(root, solutionPath);

			result.IsResolved.Should().BeFalse();
			result.SelectedSolutionPath.Should().Be(solutionPath, "an unresolved explicit selection keeps its path so it stays watched and selected");
			result.IsExplicitSolutionSelection.Should().BeTrue();
		}
		finally
		{
			Directory.Delete(root, recursive: true);
		}
	}

	[TestMethod]
	public async Task WhenSingleValidWorkspaceIsNested_AutoDescendsToWorkspace()
	{
		var root = CreateTempDirectory();
		try
		{
			var src = Path.Combine(root, "src");
			Directory.CreateDirectory(src);
			await File.WriteAllTextAsync(Path.Combine(src, "global.json"), """{"msbuild-sdks":{"Uno.Sdk":"6.6.0-dev.1"}}""");
			await File.WriteAllTextAsync(Path.Combine(src, "MyApp.slnx"), string.Empty);

			var resolver = new WorkspaceResolver(NullLogger<WorkspaceResolver>.Instance);

			var result = await resolver.ResolveAsync(root);

			result.IsResolved.Should().BeTrue();
			result.EffectiveWorkspaceDirectory.Should().Be(src);
			result.SelectedSolutionPath.Should().Be(Path.Combine(src, "MyApp.slnx"));
			result.SelectedGlobalJsonPath.Should().Be(Path.Combine(src, "global.json"));
			result.ResolutionKind.Should().Be(WorkspaceResolutionKind.AutoDiscovered);
		}
		finally
		{
			Directory.Delete(root, recursive: true);
		}
	}

	[TestMethod]
	public async Task WhenSingleValidWorkspaceUsesSln_AutoDescendsToWorkspace()
	{
		var root = CreateTempDirectory();
		try
		{
			var src = Path.Combine(root, "src");
			Directory.CreateDirectory(src);
			await File.WriteAllTextAsync(Path.Combine(src, "global.json"), """{"msbuild-sdks":{"Uno.Sdk":"6.6.0-dev.1"}}""");
			await File.WriteAllTextAsync(Path.Combine(src, "MyApp.sln"), string.Empty);

			var resolver = new WorkspaceResolver(NullLogger<WorkspaceResolver>.Instance);

			var result = await resolver.ResolveAsync(root);

			result.IsResolved.Should().BeTrue();
			result.SelectedSolutionPath.Should().Be(Path.Combine(src, "MyApp.sln"));
			result.SelectedGlobalJsonPath.Should().Be(Path.Combine(src, "global.json"));
		}
		finally
		{
			Directory.Delete(root, recursive: true);
		}
	}

	[TestMethod]
	public async Task WhenDirectoryIsEmpty_ResultIsNoCandidates()
	{
		var root = CreateTempDirectory();
		try
		{
			var resolver = new WorkspaceResolver(NullLogger<WorkspaceResolver>.Instance);

			var result = await resolver.ResolveAsync(root);

			result.IsResolved.Should().BeFalse();
			result.ResolutionKind.Should().Be(WorkspaceResolutionKind.NoCandidates);
			result.CandidateSolutions.Should().BeEmpty();
		}
		finally
		{
			Directory.Delete(root, recursive: true);
		}
	}

	[TestMethod]
	public async Task WhenGitRepoHasNoSolutions_ResultIsNoCandidates()
	{
		var root = CreateTempDirectory();
		try
		{
			Directory.CreateDirectory(Path.Combine(root, ".git"));
			var resolver = new WorkspaceResolver(NullLogger<WorkspaceResolver>.Instance);

			var result = await resolver.ResolveAsync(root);

			result.IsResolved.Should().BeFalse();
			result.ResolutionKind.Should().Be(WorkspaceResolutionKind.NoCandidates);
		}
		finally
		{
			Directory.Delete(root, recursive: true);
		}
	}

	[TestMethod]
	public async Task WhenRequestedDirectoryIsValidUnoWorkspace_UsesCurrentDirectory()
	{
		var root = CreateTempDirectory();
		try
		{
			await File.WriteAllTextAsync(Path.Combine(root, "global.json"), """{"msbuild-sdks":{"Uno.Sdk":"6.6.0-dev.1"}}""");
			await File.WriteAllTextAsync(Path.Combine(root, "MyApp.slnx"), string.Empty);

			var resolver = new WorkspaceResolver(NullLogger<WorkspaceResolver>.Instance);

			var result = await resolver.ResolveAsync(root);

			result.IsResolved.Should().BeTrue();
			result.EffectiveWorkspaceDirectory.Should().Be(root);
			result.SelectedSolutionPath.Should().Be(Path.Combine(root, "MyApp.slnx"));
			result.ResolutionKind.Should().Be(WorkspaceResolutionKind.CurrentDirectory);
		}
		finally
		{
			Directory.Delete(root, recursive: true);
		}
	}

	[TestMethod]
	public async Task WhenExplicitWorkspaceHasUnoGlobalJsonButNoSolution_UsesCurrentDirectory()
	{
		var root = CreateTempDirectory();
		try
		{
			await File.WriteAllTextAsync(Path.Combine(root, "global.json"), """{"msbuild-sdks":{"Uno.Sdk":"6.6.0-dev.1"}}""");

			var resolver = new WorkspaceResolver(NullLogger<WorkspaceResolver>.Instance);

			var result = await resolver.ResolveExplicitWorkspaceAsync(root);

			result.IsResolved.Should().BeTrue();
			result.EffectiveWorkspaceDirectory.Should().Be(root);
			result.SelectedSolutionPath.Should().BeNull();
			result.SelectedGlobalJsonPath.Should().Be(Path.Combine(root, "global.json"));
			result.ResolutionKind.Should().Be(WorkspaceResolutionKind.CurrentDirectory);
			result.SelectionSource.Should().Be(WorkspaceSelectionSource.UserSelected);
		}
		finally
		{
			Directory.Delete(root, recursive: true);
		}
	}

	[TestMethod]
	public async Task WhenMultipleCandidatesOnlyOneHasValidUnoGlobalJson_SelectsThatWorkspace()
	{
		var root = CreateTempDirectory();
		try
		{
			var srcA = Path.Combine(root, "srcA");
			var srcB = Path.Combine(root, "srcB");
			Directory.CreateDirectory(srcA);
			Directory.CreateDirectory(srcB);

			await File.WriteAllTextAsync(Path.Combine(srcA, "global.json"), """{"msbuild-sdks":{"Uno.Sdk":"6.6.0-dev.1"}}""");
			await File.WriteAllTextAsync(Path.Combine(srcA, "AppA.slnx"), string.Empty);
			await File.WriteAllTextAsync(Path.Combine(srcB, "global.json"), """{"sdk":{"version":"10.0.100"}}""");
			await File.WriteAllTextAsync(Path.Combine(srcB, "AppB.slnx"), string.Empty);

			var resolver = new WorkspaceResolver(NullLogger<WorkspaceResolver>.Instance);

			var result = await resolver.ResolveAsync(root);

			result.IsResolved.Should().BeTrue();
			result.EffectiveWorkspaceDirectory.Should().Be(srcA);
			result.SelectedSolutionPath.Should().Be(Path.Combine(srcA, "AppA.slnx"));
			result.CandidateSolutions.Should().BeEquivalentTo(
			[
				Path.Combine(srcA, "AppA.slnx"),
				Path.Combine(srcB, "AppB.slnx"),
			]);
		}
		finally
		{
			Directory.Delete(root, recursive: true);
		}
	}

	[TestMethod]
	public async Task WhenRootSolutionIsNonUnoButNestedSolutionIsUno_SelectsNestedUnoWorkspace()
	{
		var root = CreateTempDirectory();
		try
		{
			await File.WriteAllTextAsync(Path.Join(root, "global.json"), """{"sdk":{"version":"10.0.100"}}""");
			await File.WriteAllTextAsync(Path.Combine(root, "RootApp.slnx"), string.Empty);

			var src = Path.Combine(root, "src");
			Directory.CreateDirectory(src);
			await File.WriteAllTextAsync(Path.Combine(src, "global.json"), """{"msbuild-sdks":{"Uno.Sdk":"6.6.0-dev.1"}}""");
			await File.WriteAllTextAsync(Path.Combine(src, "UnoApp.slnx"), string.Empty);

			var resolver = new WorkspaceResolver(NullLogger<WorkspaceResolver>.Instance);

			var result = await resolver.ResolveAsync(root);

			result.IsResolved.Should().BeTrue();
			result.EffectiveWorkspaceDirectory.Should().Be(src);
			result.SelectedSolutionPath.Should().Be(Path.Combine(src, "UnoApp.slnx"));
			result.ResolutionKind.Should().Be(WorkspaceResolutionKind.AutoDiscovered);
		}
		finally
		{
			Directory.Delete(root, recursive: true);
		}
	}

	[TestMethod]
	public async Task WhenMultipleUnoCandidatesHaveDifferentDistance_SelectsClosestWorkspace()
	{
		var root = CreateTempDirectory();
		try
		{
			var appA = Path.Combine(root, "groupA", "appA");
			var appB = Path.Combine(root, "appB");
			var appBNested = Path.Combine(appB, "nested");
			Directory.CreateDirectory(appA);
			Directory.CreateDirectory(appBNested);

			await File.WriteAllTextAsync(Path.Combine(root, "global.json"), """{"msbuild-sdks":{"Uno.Sdk":"6.6.0-dev.root"}}""");
			await File.WriteAllTextAsync(Path.Combine(appA, "AppA.slnx"), string.Empty);
			await File.WriteAllTextAsync(Path.Combine(appB, "global.json"), """{"msbuild-sdks":{"Uno.Sdk":"6.6.0-dev.appB"}}""");
			await File.WriteAllTextAsync(Path.Combine(appBNested, "AppB.slnx"), string.Empty);

			var resolver = new WorkspaceResolver(NullLogger<WorkspaceResolver>.Instance);

			var result = await resolver.ResolveAsync(root);

			result.IsResolved.Should().BeTrue();
			result.EffectiveWorkspaceDirectory.Should().Be(appB);
			result.SelectedSolutionPath.Should().Be(Path.Combine(appBNested, "AppB.slnx"));
		}
		finally
		{
			Directory.Delete(root, recursive: true);
		}
	}

	[TestMethod]
	[DataRow(true, DisplayName = "global.json")]
	[DataRow(false, DisplayName = "Sdk attribute")]
	[Description("The app's solution wins over the samples' in a subfolder, wherever the version is pinned")]
	public async Task WhenASolutionIsInTheFolderAndOthersBelow_SelectsTheOneInTheFolder(bool useGlobalJson)
	{
		var root = CreateTempDirectory();
		try
		{
			var project = useGlobalJson ? """<Project Sdk="Uno.Sdk" />""" : """<Project Sdk="Uno.Sdk/6.6.0-dev.1" />""";
			if (useGlobalJson)
			{
				await File.WriteAllTextAsync(Path.Join(root, "global.json"), """{"msbuild-sdks":{"Uno.Sdk":"6.6.0-dev.1"}}""");
			}

			var samples = await CreateSolutionAsync(Path.Join(root, "samples"), ("Sample", project));
			var tests = await CreateSolutionAsync(Path.Join(root, "tests"), ("Tests", project));
			var app = await CreateSolutionAsync(root, ("App", project));
			var resolver = new WorkspaceResolver(
				NullLogger<WorkspaceResolver>.Instance,
				new CountingSolutionFileFinder([samples, tests, app]),
				new WorkspaceUnoSdkResolver(getEnvironmentVariable: _ => null));

			var result = await resolver.ResolveAsync(root);

			result.SelectedSolutionPath.Should().Be(app);
		}
		finally
		{
			Directory.Delete(root, recursive: true);
		}
	}

	[TestMethod]
	public async Task WhenMultipleCandidatesHaveSamePriority_ResultIsAmbiguous()
	{
		var root = CreateTempDirectory();
		try
		{
			var srcA = Path.Combine(root, "srcA");
			var srcB = Path.Combine(root, "srcB");
			Directory.CreateDirectory(srcA);
			Directory.CreateDirectory(srcB);

			await File.WriteAllTextAsync(Path.Combine(srcA, "global.json"), """{"msbuild-sdks":{"Uno.Sdk":"6.6.0-dev.1"}}""");
			await File.WriteAllTextAsync(Path.Combine(srcA, "AppA.slnx"), string.Empty);
			await File.WriteAllTextAsync(Path.Combine(srcB, "global.json"), """{"msbuild-sdks":{"Uno.Sdk":"6.6.0-dev.1"}}""");
			await File.WriteAllTextAsync(Path.Combine(srcB, "AppB.slnx"), string.Empty);

			var resolver = new WorkspaceResolver(NullLogger<WorkspaceResolver>.Instance);

			var result = await resolver.ResolveAsync(root);

			result.IsResolved.Should().BeFalse();
			result.ResolutionKind.Should().Be(WorkspaceResolutionKind.Ambiguous);
			result.CandidateSolutions.Should().HaveCount(2);
			result.SelectedSolutionPath.Should().BeNull();
			result.EffectiveWorkspaceDirectory.Should().BeNull();
		}
		finally
		{
			Directory.Delete(root, recursive: true);
		}
	}

	[TestMethod]
	public async Task WhenSolutionHasNoGlobalJsonOnParentChain_ResultIsNoValidWorkspace()
	{
		var root = CreateTempDirectory();
		try
		{
			await File.WriteAllTextAsync(Path.Combine(root, "App.slnx"), string.Empty);
			var resolver = new WorkspaceResolver(NullLogger<WorkspaceResolver>.Instance);

			var result = await resolver.ResolveAsync(root);

			result.IsResolved.Should().BeFalse();
			result.ResolutionKind.Should().Be(WorkspaceResolutionKind.NoValidWorkspace);
			result.CandidateSolutions.Should().ContainSingle().Which.Should().Be(Path.Combine(root, "App.slnx"));
		}
		finally
		{
			Directory.Delete(root, recursive: true);
		}
	}

	[TestMethod]
	public async Task WhenSolutionsExistButNoUnoWorkspace_ResultIsNoValidWorkspace()
	{
		var root = CreateTempDirectory();
		try
		{
			var src = Path.Combine(root, "src");
			Directory.CreateDirectory(src);
			await File.WriteAllTextAsync(Path.Combine(src, "global.json"), """{"sdk":{"version":"10.0.100"}}""");
			await File.WriteAllTextAsync(Path.Combine(src, "App.slnx"), string.Empty);

			var resolver = new WorkspaceResolver(NullLogger<WorkspaceResolver>.Instance);

			var result = await resolver.ResolveAsync(root);

			result.IsResolved.Should().BeFalse();
			result.ResolutionKind.Should().Be(WorkspaceResolutionKind.NoValidWorkspace);
			result.CandidateSolutions.Should().Contain(Path.Combine(src, "App.slnx"));
		}
		finally
		{
			Directory.Delete(root, recursive: true);
		}
	}

	[TestMethod]
	public async Task WhenGlobalJsonIsMalformed_ResultIsNoValidWorkspace()
	{
		var root = CreateTempDirectory();
		try
		{
			await File.WriteAllTextAsync(Path.Combine(root, "global.json"), "{ not valid json");
			await File.WriteAllTextAsync(Path.Combine(root, "App.slnx"), string.Empty);
			var resolver = new WorkspaceResolver(NullLogger<WorkspaceResolver>.Instance);

			var result = await resolver.ResolveAsync(root);

			result.IsResolved.Should().BeFalse();
			result.ResolutionKind.Should().Be(WorkspaceResolutionKind.NoValidWorkspace);
		}
		finally
		{
			Directory.Delete(root, recursive: true);
		}
	}

	[TestMethod]
	public async Task WhenNearestGlobalJsonIsNonUno_ParentUnoGlobalJsonIsIgnored()
	{
		var root = CreateTempDirectory();
		try
		{
			var src = Path.Combine(root, "src");
			Directory.CreateDirectory(src);
			await File.WriteAllTextAsync(Path.Combine(root, "global.json"), """{"msbuild-sdks":{"Uno.Sdk":"6.6.0-dev.parent"}}""");
			await File.WriteAllTextAsync(Path.Combine(src, "global.json"), """{"sdk":{"version":"10.0.100"}}""");
			await File.WriteAllTextAsync(Path.Combine(src, "App.slnx"), string.Empty);
			var resolver = new WorkspaceResolver(NullLogger<WorkspaceResolver>.Instance);

			var result = await resolver.ResolveAsync(root);

			result.IsResolved.Should().BeFalse();
			result.ResolutionKind.Should().Be(WorkspaceResolutionKind.NoValidWorkspace);
		}
		finally
		{
			Directory.Delete(root, recursive: true);
		}
	}

	[TestMethod]
	public async Task WhenNearestGlobalJsonIsUno_UsesNearestWorkspace()
	{
		var root = CreateTempDirectory();
		try
		{
			var src = Path.Combine(root, "src");
			Directory.CreateDirectory(src);
			await File.WriteAllTextAsync(Path.Join(root, "global.json"), """{"sdk":{"version":"10.0.100"}}""");
			await File.WriteAllTextAsync(Path.Combine(src, "global.json"), """{"msbuild-sdks":{"Uno.Sdk":"6.6.0-dev.nearest"}}""");
			await File.WriteAllTextAsync(Path.Combine(src, "App.slnx"), string.Empty);
			var resolver = new WorkspaceResolver(NullLogger<WorkspaceResolver>.Instance);

			var result = await resolver.ResolveAsync(root);

			result.IsResolved.Should().BeTrue();
			result.EffectiveWorkspaceDirectory.Should().Be(src);
			result.SelectedGlobalJsonPath.Should().Be(Path.Combine(src, "global.json"));
		}
		finally
		{
			Directory.Delete(root, recursive: true);
		}
	}

	[TestMethod]
	public async Task WhenSolutionIsDeeperThanThreeLevels_ResultIsNoCandidates()
	{
		var root = CreateTempDirectory();
		try
		{
			var deepDirectory = Path.Combine(root, "a", "b", "c", "d");
			Directory.CreateDirectory(deepDirectory);
			await File.WriteAllTextAsync(Path.Combine(deepDirectory, "global.json"), """{"msbuild-sdks":{"Uno.Sdk":"6.6.0-dev.1"}}""");
			await File.WriteAllTextAsync(Path.Combine(deepDirectory, "DeepApp.slnx"), string.Empty);

			var resolver = new WorkspaceResolver(NullLogger<WorkspaceResolver>.Instance);

			var result = await resolver.ResolveAsync(root);

			result.IsResolved.Should().BeFalse();
			result.ResolutionKind.Should().Be(WorkspaceResolutionKind.NoCandidates);
		}
		finally
		{
			Directory.Delete(root, recursive: true);
		}
	}

	[TestMethod]
	[Description("A solution whose project pins the Uno.Sdk in its Sdk attribute is a workspace without global.json, rooted at the solution's folder (unoplatform/uno-private#2169)")]
	public async Task WhenProjectPinsUnoSdkWithoutGlobalJson_SolutionFolderIsTheWorkspace()
	{
		var root = CreateTempDirectory();
		try
		{
			var solution = await CreateSolutionAsync(root, ("App", """<Project Sdk="Uno.Sdk/6.6.0-dev.1" />"""));
			var resolver = new WorkspaceResolver(NullLogger<WorkspaceResolver>.Instance, new CountingSolutionFileFinder([solution]));

			var result = await resolver.ResolveAsync(root);

			result.IsResolved.Should().BeTrue();
			result.EffectiveWorkspaceDirectory.Should().Be(root);
			result.SelectedSolutionPath.Should().Be(solution);
			result.SelectedGlobalJsonPath.Should().BeNull();
			result.UnoSdkVersion.Should().Be("6.6.0-dev.1");
			result.UnoSdkSource.Should().Be(UnoSdkSource.ProjectSdkAttribute);
			result.UnoSdkSourcePath.Should().Be(Path.Join(root, "App", "App.csproj"));
		}
		finally
		{
			Directory.Delete(root, recursive: true);
		}
	}

	[TestMethod]
	[Description("A project's Sdk attribute wins over global.json, as in NuGet's SDK resolver; the workspace stays at the global.json, which is reported as ignored")]
	public async Task WhenProjectAndGlobalJsonPinDifferentVersions_ProjectWinsWithAWarning()
	{
		var root = CreateTempDirectory();
		try
		{
			await File.WriteAllTextAsync(Path.Join(root, "global.json"), """{"msbuild-sdks":{"Uno.Sdk":"6.5.0"}}""");
			var solution = await CreateSolutionAsync(Path.Join(root, "src"), ("App", """<Project Sdk="Uno.Sdk/6.6.0-dev.1" />"""));
			var resolver = new WorkspaceResolver(NullLogger<WorkspaceResolver>.Instance, new CountingSolutionFileFinder([solution]));

			var result = await resolver.ResolveSolutionAsync(root, solution);

			result.IsResolved.Should().BeTrue();
			result.EffectiveWorkspaceDirectory.Should().Be(root);
			result.UnoSdkVersion.Should().Be("6.6.0-dev.1");
			result.Warnings.Should().ContainSingle().Which.Should().Contain("6.5.0").And.Contain("6.6.0-dev.1");
		}
		finally
		{
			Directory.Delete(root, recursive: true);
		}
	}

	[TestMethod]
	[Description("Projects of one solution pinning different Uno.Sdk versions do not resolve, with an error naming both")]
	public async Task WhenProjectsPinDifferentVersions_SolutionDoesNotResolve()
	{
		var root = CreateTempDirectory();
		try
		{
			var solution = await CreateSolutionAsync(
				root,
				("App", """<Project Sdk="Uno.Sdk/6.6.0-dev.1" />"""),
				("Lib", """<Project Sdk="Uno.Sdk/6.5.0" />"""));
			var resolver = new WorkspaceResolver(NullLogger<WorkspaceResolver>.Instance, new CountingSolutionFileFinder([solution]));

			var discovered = await resolver.ResolveAsync(root);
			var selected = await resolver.ResolveSolutionAsync(root, solution);

			foreach (var result in (WorkspaceResolution[])[discovered, selected])
			{
				result.IsResolved.Should().BeFalse();
				result.ResolutionKind.Should().Be(WorkspaceResolutionKind.NoValidWorkspace);
				result.UnoSdkProblem.Should().Be(UnoSdkProblem.ProjectsDisagree);
				result.UnoSdkError.Should().Contain(Path.Join(root, "App", "App.csproj")).And.Contain(Path.Join(root, "Lib", "Lib.csproj"));
			}
		}
		finally
		{
			Directory.Delete(root, recursive: true);
		}
	}

	[TestMethod]
	[DataRow(true)]
	[DataRow(false)]
	[Description("With no pin in a project or global.json, --sdk-version (or UNO_SDK_VERSION) gives the Uno.Sdk version")]
	public async Task WhenNothingPinsTheSdk_TheOverrideApplies(bool fromCommandLine)
	{
		var root = CreateTempDirectory();
		try
		{
			var solution = await CreateSolutionAsync(root, ("App", """<Project Sdk="Uno.Sdk" />"""));
			var unoSdkResolver = fromCommandLine
				? new WorkspaceUnoSdkResolver(commandLine: new UnoSdkOverride(null, "6.6.0-dev.1"), getEnvironmentVariable: _ => null)
				: new WorkspaceUnoSdkResolver(getEnvironmentVariable: name => name == "UNO_SDK_VERSION" ? "6.6.0-dev.1" : null);
			var resolver = new WorkspaceResolver(NullLogger<WorkspaceResolver>.Instance, new CountingSolutionFileFinder([solution]), unoSdkResolver);

			var result = await resolver.ResolveAsync(root);

			result.IsResolved.Should().BeTrue();
			result.UnoSdkPackage.Should().Be("Uno.Sdk");
			result.UnoSdkVersion.Should().Be("6.6.0-dev.1");
			result.UnoSdkSource.Should().Be(fromCommandLine ? UnoSdkSource.CommandLine : UnoSdkSource.EnvironmentVariable);
		}
		finally
		{
			Directory.Delete(root, recursive: true);
		}
	}

	[TestMethod]
	[Description("UNO_SDK_VERSION only applies to solutions with a project using the Uno.Sdk, so a plain solution next to an Uno one doesn't make the workspace ambiguous")]
	public async Task WhenTheOverrideIsSet_ASolutionWithoutUnoSdkIsNotACandidate()
	{
		var root = CreateTempDirectory();
		try
		{
			var uno = await CreateSolutionAsync(Path.Join(root, "uno"), ("App", """<Project Sdk="Uno.Sdk" />"""));
			var plain = await CreateSolutionAsync(Path.Join(root, "plain"), ("Tool", """<Project Sdk="Microsoft.NET.Sdk" />"""));
			var unoSdkResolver = new WorkspaceUnoSdkResolver(getEnvironmentVariable: name => name == "UNO_SDK_VERSION" ? "6.6.0-dev.1" : null);
			var resolver = new WorkspaceResolver(NullLogger<WorkspaceResolver>.Instance, new CountingSolutionFileFinder([uno, plain]), unoSdkResolver);

			var result = await resolver.ResolveAsync(root);

			result.IsResolved.Should().BeTrue();
			result.ResolutionKind.Should().NotBe(WorkspaceResolutionKind.Ambiguous);
			result.SelectedSolutionPath.Should().Be(uno);
			result.UnoSdkVersion.Should().Be("6.6.0-dev.1");
		}
		finally
		{
			Directory.Delete(root, recursive: true);
		}
	}

	[TestMethod]
	[Description("When several solutions don't resolve, the reason covers each of them, or only those with something to fix")]
	public async Task WhenSeveralSolutionsDoNotResolve_TheReasonNamesThem()
	{
		var root = CreateTempDirectory();
		try
		{
			var first = await CreateSolutionAsync(Path.Join(root, "first"), ("Tool", """<Project Sdk="Microsoft.NET.Sdk" />"""));
			var second = await CreateSolutionAsync(Path.Join(root, "second"), ("App", """<Project Sdk="Uno.Sdk" />"""));
			var disagreeing = await CreateSolutionAsync(
				Path.Join(root, "third"),
				("App", """<Project Sdk="Uno.Sdk/6.6.0-dev.1" />"""),
				("Lib", """<Project Sdk="Uno.Sdk/6.5.0" />"""));

			var withoutVersion = await Resolve(first, second);
			var withDisagreement = await Resolve(first, second, disagreeing);

			withoutVersion.UnoSdkProblem.Should().Be(UnoSdkProblem.NotFound);
			withoutVersion.UnoSdkError.Should().Contain(first).And.Contain(second);
			withDisagreement.UnoSdkProblem.Should().Be(UnoSdkProblem.ProjectsDisagree);
			withDisagreement.UnoSdkError.Should().Contain(disagreeing).And.NotContain(first).And.NotContain(second);
		}
		finally
		{
			Directory.Delete(root, recursive: true);
		}

		Task<WorkspaceResolution> Resolve(params string[] solutions)
			=> new WorkspaceResolver(
				NullLogger<WorkspaceResolver>.Instance,
				new CountingSolutionFileFinder(solutions),
				new WorkspaceUnoSdkResolver(getEnvironmentVariable: _ => null)).ResolveAsync(root);
	}

	[TestMethod]
	[Description("A folder with only an app project pinning the Uno.Sdk is a workspace: the project takes the solution's place (unoplatform/uno-private#2170)")]
	public async Task WhenFolderHasOnlyAnAppProject_TheProjectIsTheWorkspace()
	{
		var root = CreateTempDirectory();
		try
		{
			var project = Path.Join(root, "App.csproj");
			await File.WriteAllTextAsync(project, App);

			var result = await CreateResolver().ResolveAsync(root);

			result.IsResolved.Should().BeTrue();
			result.ResolutionKind.Should().Be(WorkspaceResolutionKind.CurrentDirectory);
			result.EffectiveWorkspaceDirectory.Should().Be(root);
			result.SelectedSolutionPath.Should().BeNull();
			result.SelectedProjectPath.Should().Be(project);
			result.SelectedWorkspaceFile.Should().Be(project);
			result.CandidateProjects.Should().Equal(project);
			result.CandidateSolutions.Should().BeEmpty();
			result.UnoSdkVersion.Should().Be("6.6.0-dev.1");
			result.UnoSdkSource.Should().Be(UnoSdkSource.ProjectSdkAttribute);
			result.UnoSdkSourcePath.Should().Be(project);
		}
		finally
		{
			Directory.Delete(root, recursive: true);
		}
	}

	[TestMethod]
	[Description("A nested app project whose version comes from global.json is rooted at that global.json, as a solution would be")]
	public async Task WhenAppProjectIsNestedAndGlobalJsonPinsTheSdk_TheGlobalJsonFolderIsTheWorkspace()
	{
		var root = CreateTempDirectory();
		try
		{
			await File.WriteAllTextAsync(Path.Join(root, "global.json"), """{"msbuild-sdks":{"Uno.Sdk":"6.6.0-dev.2"}}""");
			Directory.CreateDirectory(Path.Join(root, "src", "App"));
			var project = Path.Join(root, "src", "App", "App.csproj");
			await File.WriteAllTextAsync(project, """<Project Sdk="Uno.Sdk"><PropertyGroup><OutputType>WinExe</OutputType></PropertyGroup></Project>""");

			var result = await CreateResolver().ResolveAsync(root);

			result.IsResolved.Should().BeTrue();
			result.ResolutionKind.Should().Be(WorkspaceResolutionKind.CurrentDirectory);
			result.EffectiveWorkspaceDirectory.Should().Be(root);
			result.SelectedProjectPath.Should().Be(project);
			result.SelectedGlobalJsonPath.Should().Be(Path.Join(root, "global.json"));
			result.UnoSdkVersion.Should().Be("6.6.0-dev.2");
			result.UnoSdkSource.Should().Be(UnoSdkSource.GlobalJson);
		}
		finally
		{
			Directory.Delete(root, recursive: true);
		}
	}

	[TestMethod]
	[Description("Without global.json, a nested app project is its own workspace, as a nested solution is")]
	public async Task WhenAppProjectIsNestedWithoutGlobalJson_AutoDescendsToItsFolder()
	{
		var root = CreateTempDirectory();
		try
		{
			var appDirectory = Path.Join(root, "App");
			Directory.CreateDirectory(appDirectory);
			var project = Path.Join(appDirectory, "App.csproj");
			await File.WriteAllTextAsync(project, App);

			var result = await CreateResolver().ResolveAsync(root);

			result.IsResolved.Should().BeTrue();
			result.ResolutionKind.Should().Be(WorkspaceResolutionKind.AutoDiscovered);
			result.EffectiveWorkspaceDirectory.Should().Be(appDirectory);
			result.SelectedProjectPath.Should().Be(project);
		}
		finally
		{
			Directory.Delete(root, recursive: true);
		}
	}

	[TestMethod]
	[Description("Libraries next to the app project are not candidates: the app is the workspace")]
	public async Task WhenAppProjectHasLibrariesNextToIt_TheAppIsSelected()
	{
		var root = CreateTempDirectory();
		try
		{
			Directory.CreateDirectory(Path.Join(root, "App"));
			Directory.CreateDirectory(Path.Join(root, "Lib"));
			var project = Path.Join(root, "App", "App.csproj");
			await File.WriteAllTextAsync(project, App);
			await File.WriteAllTextAsync(Path.Join(root, "Lib", "Lib.csproj"), """<Project Sdk="Uno.Sdk/6.6.0-dev.1" />""");
			await File.WriteAllTextAsync(Path.Join(root, "Lib", "Other.csproj"), """<Project Sdk="Microsoft.NET.Sdk"><PropertyGroup><OutputType>Exe</OutputType></PropertyGroup></Project>""");

			var result = await CreateResolver().ResolveAsync(root);

			result.IsResolved.Should().BeTrue();
			result.SelectedProjectPath.Should().Be(project);
			result.CandidateProjects.Should().Equal(project);
		}
		finally
		{
			Directory.Delete(root, recursive: true);
		}
	}

	[TestMethod]
	public async Task WhenFolderHasTwoAppProjects_ResultIsAmbiguous()
	{
		var root = CreateTempDirectory();
		try
		{
			Directory.CreateDirectory(Path.Join(root, "A"));
			Directory.CreateDirectory(Path.Join(root, "B"));
			await File.WriteAllTextAsync(Path.Join(root, "A", "A.csproj"), App);
			await File.WriteAllTextAsync(Path.Join(root, "B", "B.csproj"), App);

			var result = await CreateResolver().ResolveAsync(root);

			result.IsResolved.Should().BeFalse();
			result.ResolutionKind.Should().Be(WorkspaceResolutionKind.Ambiguous);
			result.CandidateProjects.Should().Equal(Path.Join(root, "A", "A.csproj"), Path.Join(root, "B", "B.csproj"));
		}
		finally
		{
			Directory.Delete(root, recursive: true);
		}
	}

	[TestMethod]
	public async Task WhenFolderHasOnlyNonUnoProjects_ResultIsNoCandidates()
	{
		var root = CreateTempDirectory();
		try
		{
			await File.WriteAllTextAsync(Path.Join(root, "Tool.csproj"), """<Project Sdk="Microsoft.NET.Sdk"><PropertyGroup><OutputType>Exe</OutputType></PropertyGroup></Project>""");

			var result = await CreateResolver().ResolveAsync(root);

			result.IsResolved.Should().BeFalse();
			result.ResolutionKind.Should().Be(WorkspaceResolutionKind.NoCandidates);
			result.CandidateProjects.Should().BeEmpty();
		}
		finally
		{
			Directory.Delete(root, recursive: true);
		}
	}

	[TestMethod]
	[Description("An app project that gets no Uno.Sdk version is reported, with the reason, instead of looking like an empty folder")]
	public async Task WhenAppProjectHasNoVersion_ResultIsNoValidWorkspace()
	{
		var root = CreateTempDirectory();
		try
		{
			var project = Path.Join(root, "App.csproj");
			await File.WriteAllTextAsync(project, """<Project Sdk="Uno.Sdk"><PropertyGroup><OutputType>Exe</OutputType></PropertyGroup></Project>""");

			var result = await CreateResolver().ResolveAsync(root);

			result.IsResolved.Should().BeFalse();
			result.ResolutionKind.Should().Be(WorkspaceResolutionKind.NoValidWorkspace);
			result.CandidateProjects.Should().Equal(project);
			result.UnoSdkProblem.Should().Be(UnoSdkProblem.NotFound);
			result.UnoSdkError.Should().Contain("No Uno.Sdk version found");
		}
		finally
		{
			Directory.Delete(root, recursive: true);
		}
	}

	[TestMethod]
	public async Task WhenNothingPinsTheProjectsSdk_TheOverrideApplies()
	{
		var root = CreateTempDirectory();
		try
		{
			var project = Path.Join(root, "App.csproj");
			await File.WriteAllTextAsync(project, """<Project Sdk="Uno.Sdk"><PropertyGroup><OutputType>Exe</OutputType></PropertyGroup></Project>""");

			var result = await new WorkspaceResolver(
				NullLogger<WorkspaceResolver>.Instance,
				unoSdkResolver: new WorkspaceUnoSdkResolver(commandLine: new UnoSdkOverride(null, "6.6.0-dev.3"), getEnvironmentVariable: _ => null))
				.ResolveAsync(root);

			result.IsResolved.Should().BeTrue();
			result.SelectedProjectPath.Should().Be(project);
			result.UnoSdkVersion.Should().Be("6.6.0-dev.3");
			result.UnoSdkSource.Should().Be(UnoSdkSource.CommandLine);
		}
		finally
		{
			Directory.Delete(root, recursive: true);
		}
	}

	[TestMethod]
	[Description("A solution, when there is one, still decides: its projects are not candidates on their own")]
	public async Task WhenASolutionListsTheAppProject_TheSolutionIsSelected()
	{
		var root = CreateTempDirectory();
		try
		{
			var solution = await CreateSolutionAsync(root, ("App", App));

			var result = await CreateResolver().ResolveAsync(root);

			result.IsResolved.Should().BeTrue();
			result.SelectedSolutionPath.Should().Be(solution);
			result.SelectedProjectPath.Should().BeNull();
			result.CandidateProjects.Should().BeEmpty();
		}
		finally
		{
			Directory.Delete(root, recursive: true);
		}
	}

	[TestMethod]
	[Description("--workspace/--solution-dir on a folder with only an app project selects that project")]
	public async Task WhenExplicitWorkspaceHasOnlyAnAppProject_TheProjectIsUserSelected()
	{
		var root = CreateTempDirectory();
		try
		{
			var project = Path.Join(root, "App.csproj");
			await File.WriteAllTextAsync(project, App);

			var result = await CreateResolver().ResolveExplicitWorkspaceAsync(root);

			result.IsResolved.Should().BeTrue();
			result.SelectedProjectPath.Should().Be(project);
			result.SelectionSource.Should().Be(WorkspaceSelectionSource.UserSelected);
		}
		finally
		{
			Directory.Delete(root, recursive: true);
		}
	}

	[TestMethod]
	[DataRow(true)]
	[DataRow(false)]
	[Description("Started from a project folder of a solution, the workspace is the solution's (the IDE's), not a second one on the project")]
	public async Task WhenStartedFromAProjectFolderOfASolution_TheSolutionIsSelected(bool useGlobalJson)
	{
		var root = CreateTempDirectory();
		try
		{
			var solution = await CreateSolutionAsync(root, ("App", useGlobalJson ? """<Project Sdk="Uno.Sdk"><PropertyGroup><OutputType>Exe</OutputType></PropertyGroup></Project>""" : App));
			if (useGlobalJson)
			{
				await File.WriteAllTextAsync(Path.Join(root, "global.json"), """{"msbuild-sdks":{"Uno.Sdk":"6.6.0-dev.2"}}""");
			}

			var result = await CreateResolver().ResolveAsync(Path.Join(root, "App"));

			result.IsResolved.Should().BeTrue();
			result.ResolutionKind.Should().Be(WorkspaceResolutionKind.AutoDiscovered);
			result.SelectedSolutionPath.Should().Be(solution);
			result.SelectedProjectPath.Should().BeNull();
			result.SelectedWorkspaceFile.Should().Be(solution);
			result.EffectiveWorkspaceDirectory.Should().Be(root);
			result.CandidateProjects.Should().Equal(Path.Join(root, "App", "App.csproj"));
		}
		finally
		{
			Directory.Delete(root, recursive: true);
		}
	}

	[TestMethod]
	[Description("App projects that are ambiguous on their own are not when one solution above lists them all")]
	public async Task WhenAppProjectsAreAllListedByASolutionAbove_TheSolutionIsSelected()
	{
		var root = CreateTempDirectory();
		try
		{
			Directory.CreateDirectory(Path.Join(root, "src", "A"));
			Directory.CreateDirectory(Path.Join(root, "src", "B"));
			await File.WriteAllTextAsync(Path.Join(root, "src", "A", "A.csproj"), App);
			await File.WriteAllTextAsync(Path.Join(root, "src", "B", "B.csproj"), App);
			var solution = Path.Join(root, "Apps.slnx");
			await File.WriteAllTextAsync(solution, """<Solution><Project Path="src/A/A.csproj" /><Project Path="src/B/B.csproj" /></Solution>""");

			var result = await CreateResolver().ResolveAsync(Path.Join(root, "src"));

			result.IsResolved.Should().BeTrue();
			result.SelectedSolutionPath.Should().Be(solution);
		}
		finally
		{
			Directory.Delete(root, recursive: true);
		}
	}

	[TestMethod]
	[Description("A solution above that doesn't list the app project is someone else's: the project stays the workspace")]
	public async Task WhenASolutionAboveDoesNotListTheProject_TheProjectIsSelected()
	{
		var root = CreateTempDirectory();
		try
		{
			await File.WriteAllTextAsync(Path.Join(root, "Other.slnx"), """<Solution><Project Path="Other/Other.csproj" /></Solution>""");
			Directory.CreateDirectory(Path.Join(root, "App"));
			var project = Path.Join(root, "App", "App.csproj");
			await File.WriteAllTextAsync(project, App);

			var result = await CreateResolver().ResolveAsync(Path.Join(root, "App"));

			result.IsResolved.Should().BeTrue();
			result.SelectedProjectPath.Should().Be(project);
			result.SelectedSolutionPath.Should().BeNull();
		}
		finally
		{
			Directory.Delete(root, recursive: true);
		}
	}

	[TestMethod]
	[Description("A solution without an Uno.Sdk version (a tools solution, say) doesn't hide the app project next to it")]
	public async Task WhenTheOnlySolutionHasNoUnoSdk_TheAppProjectIsSelected()
	{
		var root = CreateTempDirectory();
		try
		{
			var toolsSolution = await CreateSolutionAsync(Path.Join(root, "tools"), ("Tool", """<Project Sdk="Microsoft.NET.Sdk"><PropertyGroup><OutputType>Exe</OutputType></PropertyGroup></Project>"""));
			Directory.CreateDirectory(Path.Join(root, "App"));
			var project = Path.Join(root, "App", "App.csproj");
			await File.WriteAllTextAsync(project, App);

			var result = await CreateResolver().ResolveAsync(root);

			result.IsResolved.Should().BeTrue();
			result.SelectedProjectPath.Should().Be(project);
			result.CandidateSolutions.Should().Equal(toolsSolution);
			result.Warnings.Should().ContainSingle(warning => warning.Contains("No solution under"));
		}
		finally
		{
			Directory.Delete(root, recursive: true);
		}
	}

	[TestMethod]
	[Description("Uno libraries alone don't make a workspace: there is no app to connect to the Dev Server")]
	public async Task WhenFolderHasOnlyUnoLibraries_ResultIsNoCandidates()
	{
		var root = CreateTempDirectory();
		try
		{
			await File.WriteAllTextAsync(Path.Join(root, "Lib.csproj"), """<Project Sdk="Uno.Sdk/6.6.0-dev.1" />""");

			var result = await CreateResolver().ResolveAsync(root);

			result.IsResolved.Should().BeFalse();
			result.ResolutionKind.Should().Be(WorkspaceResolutionKind.NoCandidates);
			result.CandidateProjects.Should().BeEmpty();
		}
		finally
		{
			Directory.Delete(root, recursive: true);
		}
	}

	[TestMethod]
	[Description("A project that can't be read (being saved, say) is reported as such, so the workspace using it is kept instead of stopped")]
	public async Task WhenTheOnlyProjectCannotBeRead_ItIsReportedUnreadable()
	{
		var root = CreateTempDirectory();
		try
		{
			var project = Path.Join(root, "App.csproj");
			await File.WriteAllTextAsync(project, """<Project Sdk="Uno.Sdk/6.6.0-dev.1"><PropertyGroup>""");

			var result = await CreateResolver().ResolveAsync(root);

			result.IsResolved.Should().BeFalse();
			result.ResolutionKind.Should().Be(WorkspaceResolutionKind.NoValidWorkspace);
			result.UnreadableSolutions.Should().ContainSingle().Which.SolutionPath.Should().Be(project);
		}
		finally
		{
			Directory.Delete(root, recursive: true);
		}
	}

	[TestMethod]
	[Description("--workspace <project> selects that app project explicitly, even next to another one (unoplatform/uno-private#2170)")]
	public async Task WhenAnAppProjectIsSelectedExplicitly_ItIsTheWorkspaceNextToAnother()
	{
		var root = CreateTempDirectory();
		try
		{
			var project = Path.Join(root, "A.csproj");
			await File.WriteAllTextAsync(project, App);
			await File.WriteAllTextAsync(Path.Join(root, "B.csproj"), App);

			var result = await CreateResolver().ResolveSolutionAsync(root, project);

			result.IsResolved.Should().BeTrue();
			result.ResolutionKind.Should().Be(WorkspaceResolutionKind.CurrentDirectory);
			result.SelectedProjectPath.Should().Be(project);
			result.SelectedSolutionPath.Should().BeNull();
			result.IsExplicitSolutionSelection.Should().BeTrue();
			result.SelectionSource.Should().Be(WorkspaceSelectionSource.UserSelected);
			result.UnoSdkSource.Should().Be(UnoSdkSource.ProjectSdkAttribute);
		}
		finally
		{
			Directory.Delete(root, recursive: true);
		}
	}

	[TestMethod]
	[Description("The temporary solution C# Dev Kit makes for a folder without one, which the Uno VS Code extension passes as --solution, selects its app project, as from the project's folder (unoplatform/uno-private#2170)")]
	[DataRow(WorkspaceResolver.DevKitStorageFolderName, true)]
	[DataRow("Solutions", false)]
	public async Task WhenTheSolutionIsDevKitsTemporaryOne_ItsAppProjectIsSelected(string solutionFolderName, bool isDevKit)
	{
		var root = CreateTempDirectory();
		try
		{
			var projectDirectory = Path.Join(root, "repo", "App");
			Directory.CreateDirectory(projectDirectory);
			var project = Path.Join(projectDirectory, "App.csproj");
			await File.WriteAllTextAsync(project, App);
			var library = Path.Join(root, "repo", "Lib", "Lib.csproj");
			Directory.CreateDirectory(Path.GetDirectoryName(library)!);
			await File.WriteAllTextAsync(library, """<Project Sdk="Uno.Sdk/6.6.0-dev.1"><PropertyGroup><OutputType>Library</OutputType></PropertyGroup></Project>""");
			var storage = Path.Join(root, "workspaceStorage", "5a5565479f1f", solutionFolderName);
			Directory.CreateDirectory(storage);
			var solution = Path.Join(storage, "App.sln");
			await File.WriteAllTextAsync(solution, $$"""

				Microsoft Visual Studio Solution File, Format Version 12.00
				Project("{FAE04EC0-301F-11D3-BF4B-00C04F79EFBC}") = "App", "{{project}}", "{ED88987C-E202-3EEE-8EB9-AC4F0D95AEEB}"
				EndProject
				Project("{FAE04EC0-301F-11D3-BF4B-00C04F79EFBC}") = "Lib", "{{library}}", "{0D88987C-E202-3EEE-8EB9-AC4F0D95AEEB}"
				EndProject
				""");

			var result = await CreateResolver().ResolveSolutionAsync(storage, solution);

			result.IsResolved.Should().BeTrue();
			result.IsExplicitSolutionSelection.Should().BeTrue();
			result.SelectedWorkspaceFile.Should().Be(isDevKit ? project : solution);
			result.SelectedProjectPath.Should().Be(isDevKit ? project : null);
		}
		finally
		{
			Directory.Delete(root, recursive: true);
		}
	}

	[TestMethod]
	[Description("An explicitly selected project that doesn't resolve stays selected, so it starts once it does")]
	public async Task WhenAnExplicitProjectHasNoVersion_ItStaysSelected()
	{
		var root = CreateTempDirectory();
		try
		{
			var project = Path.Join(root, "App.csproj");
			await File.WriteAllTextAsync(project, """<Project Sdk="Uno.Sdk"><PropertyGroup><OutputType>Exe</OutputType></PropertyGroup></Project>""");

			var result = await CreateResolver().ResolveSolutionAsync(root, project);

			result.IsResolved.Should().BeFalse();
			result.ResolutionKind.Should().Be(WorkspaceResolutionKind.NoValidWorkspace);
			result.SelectedProjectPath.Should().Be(project);
			result.SelectedWorkspaceFile.Should().Be(project);
			result.IsExplicitSolutionSelection.Should().BeTrue();
		}
		finally
		{
			Directory.Delete(root, recursive: true);
		}
	}

	private static WorkspaceResolver CreateResolver()
		=> new(NullLogger<WorkspaceResolver>.Instance, unoSdkResolver: new WorkspaceUnoSdkResolver(getEnvironmentVariable: _ => null));

	private static async Task<string> CreateSolutionAsync(string directory, params (string Name, string Content)[] projects)
	{
		Directory.CreateDirectory(directory);
		foreach (var (name, content) in projects)
		{
			Directory.CreateDirectory(Path.Join(directory, name));
			await File.WriteAllTextAsync(Path.Join(directory, name, $"{name}.csproj"), content);
		}

		var solution = Path.Join(directory, "App.slnx");
		await File.WriteAllTextAsync(
			solution,
			$"<Solution>{string.Concat(projects.Select(project => $"<Project Path=\"{project.Name}/{project.Name}.csproj\" />"))}</Solution>");
		return solution;
	}

	private static string CreateTempDirectory()
	{
		var path = Path.Combine(Path.GetTempPath(), $"uno-workspace-{Guid.NewGuid():N}");
		Directory.CreateDirectory(path);
		return path;
	}

	private sealed class CountingSolutionFileFinder(string[] solutions) : ISolutionFileFinder
	{
		private readonly string[] _solutions = solutions;

		public int CallCount { get; private set; }

		public string[] FindSolutionFiles(string directory, int maxDepth = 3)
		{
			CallCount++;
			return [.. _solutions];
		}

		// Solutions are what these tests count: no project fallback.
		public string[] FindProjectFiles(string directory, int maxDepth = 3) => [];
	}
}
