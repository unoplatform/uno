using AwesomeAssertions;
using Microsoft.Extensions.Logging.Abstractions;
using Uno.UI.DevServer.Cli.Helpers;
using Uno.UI.DevServer.Cli.Mcp;

namespace Uno.UI.RemoteControl.DevServer.Tests.Mcp;

[TestClass]
public class Given_WorkspaceResolver
{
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
	}
}
