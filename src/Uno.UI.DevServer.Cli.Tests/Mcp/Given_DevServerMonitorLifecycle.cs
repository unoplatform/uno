using System.Collections.Concurrent;
using AwesomeAssertions;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Uno.UI.DevServer.Cli.Helpers;
using Uno.UI.DevServer.Cli.Mcp;

namespace Uno.UI.DevServer.Cli.Tests.Mcp;

[TestClass]
public class Given_DevServerMonitorLifecycle
{
	[TestMethod]
	[Description("When an explicit solution is selected, DevServerMonitor launches that exact solution instead of an arbitrary directory scan result")]
	public void WhenWorkspaceResolutionHasSelectedSolution_UsesSelectedSolutionForLaunch()
	{
		var currentDirectory = CreatePath("repo");
		var selectedSolution = CreatePath("repo", "srcB", "AppB.slnx");
		string[] solutionFiles =
		[
			CreatePath("repo", "srcA", "AppA.slnx"),
			selectedSolution,
		];
		var workspaceResolution = new WorkspaceResolution
		{
			RequestedWorkingDirectory = currentDirectory,
			EffectiveWorkspaceDirectory = CreatePath("repo", "srcB"),
			SelectedSolutionPath = selectedSolution,
			SelectedGlobalJsonPath = CreatePath("repo", "srcB", "global.json"),
			ResolutionKind = WorkspaceResolutionKind.AutoDiscovered,
			CandidateSolutions = solutionFiles,
		};

		var solution = DevServerMonitor.DetermineSolutionToLaunch(solutionFiles, workspaceResolution);

		solution.Should().Be(selectedSolution);
	}

	[TestMethod]
	[Description("When no explicit solution is selected, DevServerMonitor chooses a deterministic default solution")]
	public void WhenWorkspaceResolutionDoesNotSelectSolution_UsesSortedSolutionOrder()
	{
		var currentDirectory = CreatePath("repo");
		string[] solutionFiles =
		[
			CreatePath("repo", "srcB", "AppB.slnx"),
			CreatePath("repo", "srcA", "AppA.slnx"),
		];

		var solution = DevServerMonitor.DetermineSolutionToLaunch(solutionFiles, workspaceResolution: null);

		solution.Should().Be(CreatePath("repo", "srcA", "AppA.slnx"));
	}

	[TestMethod]
	[Description("Selected-solution matching follows platform path semantics so Linux keeps case-sensitive distinctions")]
	public void WhenSelectedSolutionDiffersOnlyByCase_SelectionMatchesCurrentPlatformSemantics()
	{
		var currentDirectory = CreatePath("repo");
		var firstSolution = CreatePath("repo", "srcA", "AppA.slnx");
		var selectedSolution = CreatePath("repo", "srcB", "AppB.slnx");
		var requestedSolution = selectedSolution.ToUpperInvariant();
		string[] solutionFiles =
		[
			firstSolution,
			selectedSolution,
		];
		var workspaceResolution = new WorkspaceResolution
		{
			RequestedWorkingDirectory = currentDirectory,
			EffectiveWorkspaceDirectory = CreatePath("repo", "srcB"),
			SelectedSolutionPath = requestedSolution,
			SelectedGlobalJsonPath = CreatePath("repo", "srcB", "global.json"),
			ResolutionKind = WorkspaceResolutionKind.AutoDiscovered,
			CandidateSolutions = solutionFiles,
		};

		var solution = DevServerMonitor.DetermineSolutionToLaunch(solutionFiles, workspaceResolution);

		if (OperatingSystem.IsLinux())
		{
			solution.Should().Be(firstSolution);
		}
		else
		{
			solution.Should().Be(selectedSolution);
		}
	}

	[TestMethod]
	[Description("A resolved solution deeper than the monitor's rescan is launched, not the first shallower solution of the rescan (unoplatform/uno#25524)")]
	public void WhenSelectedSolutionIsBeyondTheRescan_UsesSelectedSolutionForLaunch()
	{
		var root = CreateTempDirectory();

		try
		{
			var shallowSolution = CreateFile(root, "a", "Lib", "Lib.slnx");
			var selectedSolution = CreateFile(root, "a", "b", "c", "d", "App.slnx");
			string[] solutionFiles = [shallowSolution];

			var solution = DevServerMonitor.DetermineSolutionToLaunch(solutionFiles, CreateResolution(root, selectedSolution, solutionFiles));

			solution.Should().Be(selectedSolution);
		}
		finally
		{
			Directory.Delete(root, recursive: true);
		}
	}

	[TestMethod]
	[Description("An explicitly selected solution that no longer exists is never replaced by a scanned one: nothing is launched until it is back or another is selected")]
	public void WhenExplicitSelectionNoLongerExists_NoSolutionIsLaunched()
	{
		var root = CreateTempDirectory();

		try
		{
			var shallowSolution = CreateFile(root, "a", "Lib", "Lib.slnx");
			var missingSolution = Path.Join(root, "a", "b", "c", "d", "App.slnx");
			string[] solutionFiles = [shallowSolution];
			var resolution = CreateResolution(root, missingSolution, solutionFiles) with { IsExplicitSolutionSelection = true };

			var solution = DevServerMonitor.DetermineSolutionToLaunch(solutionFiles, resolution);

			solution.Should().BeNull();
		}
		finally
		{
			Directory.Delete(root, recursive: true);
		}
	}

	[TestMethod]
	[Description("A resolved solution that no longer exists falls back to the deterministic default instead of launching a missing file")]
	public void WhenSelectedSolutionNoLongerExists_UsesSortedSolutionOrder()
	{
		var root = CreateTempDirectory();

		try
		{
			var shallowSolution = CreateFile(root, "a", "Lib", "Lib.slnx");
			var missingSolution = Path.Join(root, "a", "b", "c", "d", "App.slnx");
			string[] solutionFiles = [shallowSolution];

			var solution = DevServerMonitor.DetermineSolutionToLaunch(solutionFiles, CreateResolution(root, missingSolution, solutionFiles));

			solution.Should().Be(shallowSolution);
		}
		finally
		{
			Directory.Delete(root, recursive: true);
		}
	}

	[TestMethod]
	[Description("When the rescan finds nothing but the resolved solution exists, the monitor reports it instead of SolutionNotFound (unoplatform/uno#25524)")]
	public async Task WhenRescanIsEmptyButSelectedSolutionExists_SolutionIsNotReportedMissing()
	{
		var root = CreateTempDirectory();
		var (monitor, warnings) = CreateMonitorWithoutHost();

		try
		{
			var selectedSolution = CreateFile(root, "a", "b", "c", "d", "App.slnx");

			await StartAndWaitForScanAsync(monitor, root, CreateResolution(root, selectedSolution, [selectedSolution]));

			monitor.SolutionNotFound.Should().BeFalse();
			monitor.DiscoveredSolutions.Should().Equal(Path.GetRelativePath(root, selectedSolution));
			warnings.Should().BeEmpty();
		}
		finally
		{
			await monitor.StopMonitoringAsync();
			Directory.Delete(root, recursive: true);
		}
	}

	[TestMethod]
	[Description("A shallow library solution and a deeper resolved app solution are both reported, without a fallback warning (unoplatform/uno#25524)")]
	public async Task WhenSelectedSolutionIsDeeperThanAnotherSolution_BothAreDiscoveredWithoutWarning()
	{
		var root = CreateTempDirectory();
		var (monitor, warnings) = CreateMonitorWithoutHost();

		try
		{
			var shallowSolution = CreateFile(root, "a", "Lib", "Lib.slnx");
			var selectedSolution = CreateFile(root, "a", "b", "c", "d", "App.slnx");

			await StartAndWaitForScanAsync(monitor, root, CreateResolution(root, selectedSolution, [shallowSolution]));

			monitor.SolutionNotFound.Should().BeFalse();
			monitor.DiscoveredSolutions.Should().Equal(
				Path.GetRelativePath(root, shallowSolution),
				Path.GetRelativePath(root, selectedSolution));
			warnings.Should().BeEmpty();
		}
		finally
		{
			await monitor.StopMonitoringAsync();
			Directory.Delete(root, recursive: true);
		}
	}

	[TestMethod]
	[Description("A resolved solution deleted from disk falls back to a scanned one, and the switch is logged as a warning")]
	public async Task WhenSelectedSolutionWasDeleted_FallbackIsLoggedAsWarning()
	{
		var root = CreateTempDirectory();
		var (monitor, warnings) = CreateMonitorWithoutHost();

		try
		{
			CreateFile(root, "a", "Lib", "Lib.slnx");
			var deletedSolution = Path.Join(root, "a", "b", "c", "d", "App.slnx");

			await StartAndWaitForScanAsync(monitor, root, CreateResolution(root, deletedSolution, []));

			warnings.Should().ContainSingle().Which.Should().Contain(deletedSolution);
		}
		finally
		{
			await monitor.StopMonitoringAsync();
			Directory.Delete(root, recursive: true);
		}
	}

	[TestMethod]
	[Description("An explicitly selected solution deleted from disk is reported missing, with a warning naming it, instead of launching a scanned one")]
	public async Task WhenExplicitSelectionWasDeleted_SolutionIsReportedMissing()
	{
		var root = CreateTempDirectory();
		var (monitor, warnings) = CreateMonitorWithoutHost();

		try
		{
			CreateFile(root, "a", "Lib", "Lib.slnx");
			var deletedSolution = Path.Join(root, "a", "b", "c", "d", "App.slnx");
			var resolution = CreateResolution(root, deletedSolution, []) with { IsExplicitSolutionSelection = true };

			await StartAndWaitForScanAsync(monitor, root, resolution);

			monitor.SolutionNotFound.Should().BeTrue();
			warnings.Should().ContainSingle().Which.Should().Contain(deletedSolution).And.Contain("no DevServer is launched");

			// Health reads the flag against the current selection: it must not outlive the run that set it.
			await monitor.StopMonitoringAsync();
			monitor.SolutionNotFound.Should().BeFalse();
		}
		finally
		{
			await monitor.StopMonitoringAsync();
			Directory.Delete(root, recursive: true);
		}
	}

	[TestMethod]
	[Description("A missing selection is warned about once while the loop keeps rescanning, and again only after it existed in between")]
	public async Task WhenSelectionStaysMissingAcrossCycles_WarningIsLoggedOnceUntilItReturns()
	{
		var root = CreateTempDirectory();
		var (monitor, warnings) = CreateMonitorWithoutHost();

		try
		{
			var scanned = CreateFile(root, "a", "Lib", "Lib.slnx");
			var selectedSolution = Path.Join(root, "a", "b", "c", "d", "App.slnx");
			var resolution = CreateResolution(root, selectedSolution, []) with { IsExplicitSolutionSelection = true };
			await StartAndWaitForScanAsync(monitor, root, resolution);
			// The loop's next cycle is 10 s away: drive further cycles' warning decision directly.
			await monitor.StopMonitoringAsync();

			monitor.WarnIfSolutionWasNotChosen([scanned], solution: null);
			monitor.WarnIfSolutionWasNotChosen([scanned], solution: null);
			warnings.Should().ContainSingle();

			monitor.WarnIfSolutionWasNotChosen([scanned], selectedSolution);
			monitor.WarnIfSolutionWasNotChosen([scanned], solution: null);
			warnings.Should().HaveCount(2);
		}
		finally
		{
			await monitor.StopMonitoringAsync();
			Directory.Delete(root, recursive: true);
		}
	}

	[TestMethod]
	[Description("Without a resolved solution, launching the first of several scanned solutions is logged as a warning")]
	public async Task WhenSeveralSolutionsAreScannedWithoutSelection_ChoiceIsLoggedAsWarning()
	{
		var root = CreateTempDirectory();
		var (monitor, warnings) = CreateMonitorWithoutHost();

		try
		{
			CreateFile(root, "srcA", "AppA.slnx");
			CreateFile(root, "srcB", "AppB.slnx");

			monitor.StartMonitoring(root, port: 0, forwardedArgs: [], workspaceResolution: null);
			await WaitForScanAsync(monitor);

			warnings.Should().ContainSingle().Which.Should().Contain("No solution was selected");
		}
		finally
		{
			await monitor.StopMonitoringAsync();
			Directory.Delete(root, recursive: true);
		}
	}

	[TestMethod]
	[Description("DevServerMonitor can be stopped and started again so workspace restart transitions remain possible")]
	public async Task WhenStopped_CanStartMonitoringAgain()
	{
		var services = new ServiceCollection().BuildServiceProvider();
		var monitor = new DevServerMonitor(services, NullLogger<DevServerMonitor>.Instance);
		var firstDirectory = CreateTempDirectory();
		var secondDirectory = CreateTempDirectory();

		try
		{
			monitor.StartMonitoring(firstDirectory, port: 0, forwardedArgs: []);
			await monitor.StopMonitoringAsync();

			Func<Task> act = async () =>
			{
				monitor.StartMonitoring(secondDirectory, port: 0, forwardedArgs: []);
				await monitor.StopMonitoringAsync();
			};

			await act.Should().NotThrowAsync();
		}
		finally
		{
			Directory.Delete(firstDirectory, recursive: true);
			Directory.Delete(secondDirectory, recursive: true);
		}
	}

	[TestMethod]
	[Description("Stopping the monitor disposes the internal cancellation token source so repeated stop/start cycles do not leak resources")]
	public async Task WhenStopped_CancellationTokenSourceIsDisposed()
	{
		var services = new ServiceCollection().BuildServiceProvider();
		var monitor = new DevServerMonitor(services, NullLogger<DevServerMonitor>.Instance);
		var directory = CreateTempDirectory();

		try
		{
			monitor.StartMonitoring(directory, port: 0, forwardedArgs: []);
			var ctsField = typeof(DevServerMonitor).GetField("_cts", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic);
			ctsField.Should().NotBeNull();
			var cts = ctsField!.GetValue(monitor) as CancellationTokenSource;
			cts.Should().NotBeNull();

			await monitor.StopMonitoringAsync();

			ctsField.GetValue(monitor).Should().BeNull();
			var accessWaitHandle = () => _ = cts!.Token.WaitHandle;
			accessWaitHandle.Should().Throw<ObjectDisposedException>();
		}
		finally
		{
			Directory.Delete(directory, recursive: true);
		}
	}

	[TestMethod]
	[Description("A devserver for the solution signed in with another token is neither reused nor duplicated: the monitor reports it and starts nothing.")]
	public async Task WhenDevServerForSolutionHasAnotherSignIn_ReportsTokenIssueAndStartsNothing()
	{
		var directory = CreateTempDirectory();
		var solution = Path.Combine(directory, "App.sln");
		File.WriteAllText(solution, string.Empty);
		var registry = new Uno.UI.RemoteControl.Host.AmbientRegistry(NullLogger.Instance);
		Uno.UI.RemoteControl.Host.PlatformToken.SetForTests("uno_pat_ZYXWVUTSRQPONMLKJIHGFEDCBA9876543210zyxwvu");
		registry.Register(solution, ppid: Environment.ProcessId, httpPort: 51792, ideChannelId: null);
		try
		{
			Uno.UI.RemoteControl.Host.PlatformToken.SetForTests("uno_pat_0123456789abcdefghijklmnopqrstuvwxyzABCD");
			var log = new ConcurrentQueue<string>();
			var monitor = new DevServerMonitor(new ServiceCollection().BuildServiceProvider(), new MessageCollector(log));

			var (success, port) = await monitor.StartProcess(TokenAwareHostPath, 51793, directory, solution, CancellationToken.None);

			success.Should().BeFalse();
			port.Should().Be(0);
			monitor.TokenIssue.Should().NotBeNull();
			monitor.TokenIssue!.Code.Should().Be(IssueCode.HostSignInMismatch);
			monitor.TokenIssue.Message.Should().Contain($"PID {Environment.ProcessId}").And.Contain("port 51792");
			log.Should().NotContain(m => m.StartsWith(StartingServerLog, StringComparison.Ordinal));
		}
		finally
		{
			registry.Unregister();
			Uno.UI.RemoteControl.Host.PlatformToken.SetForTests(null);
			Directory.Delete(directory, recursive: true);
		}
	}

	[TestMethod]
	[Description("A devserver of another solution already on the requested port, signed in with another token, is reported; nothing is started.")]
	public async Task WhenDevServerOnRequestedPortHasAnotherSignIn_ReportsTokenIssueAndStartsNothing()
	{
		var directory = CreateTempDirectory();
		var otherSolution = Path.Combine(directory, "Other.sln");
		var solution = Path.Combine(directory, "App.sln");
		File.WriteAllText(otherSolution, string.Empty);
		File.WriteAllText(solution, string.Empty);
		var registry = new Uno.UI.RemoteControl.Host.AmbientRegistry(NullLogger.Instance);
		Uno.UI.RemoteControl.Host.PlatformToken.SetForTests("uno_pat_ZYXWVUTSRQPONMLKJIHGFEDCBA9876543210zyxwvu");
		registry.Register(otherSolution, ppid: Environment.ProcessId, httpPort: 51797, ideChannelId: null);
		try
		{
			Uno.UI.RemoteControl.Host.PlatformToken.SetForTests("uno_pat_0123456789abcdefghijklmnopqrstuvwxyzABCD");
			var log = new ConcurrentQueue<string>();
			var monitor = new DevServerMonitor(new ServiceCollection().BuildServiceProvider(), new MessageCollector(log));

			var (success, _) = await monitor.StartProcess(TokenAwareHostPath, 51797, directory, solution, CancellationToken.None);

			success.Should().BeFalse();
			monitor.TokenIssue!.Code.Should().Be(IssueCode.HostSignInMismatch);
			log.Should().NotContain(m => m.StartsWith(StartingServerLog, StringComparison.Ordinal));
		}
		finally
		{
			registry.Unregister();
			Uno.UI.RemoteControl.Host.PlatformToken.SetForTests(null);
			Directory.Delete(directory, recursive: true);
		}
	}

	[TestMethod]
	[Description("With a token, add-ins discovery couldn't resolve leave the licensing add-in unchecked: the monitor reports it and starts nothing.")]
	public async Task WhenAddInsAreUnknownWithAToken_ReportsTokenIssueAndStartsNothing()
	{
		var directory = CreateTempDirectory();
		Uno.UI.RemoteControl.Host.PlatformToken.SetForTests("uno_pat_0123456789abcdefghijklmnopqrstuvwxyzABCD");
		try
		{
			var log = new ConcurrentQueue<string>();
			var monitor = new DevServerMonitor(new ServiceCollection().BuildServiceProvider(), new MessageCollector(log));

			var (success, _) = await monitor.StartProcess(TokenAwareHostPath, 51795, directory, solution: null, CancellationToken.None);

			success.Should().BeFalse();
			monitor.TokenIssue.Should().NotBeNull();
			monitor.TokenIssue!.Code.Should().Be(IssueCode.HostTooOldForTokens);
			monitor.TokenIssue.Message.Should().Be(HostTokenSupport.AddInsUnknownMessage);
			log.Should().NotContain(m => m.StartsWith(StartingServerLog, StringComparison.Ordinal));
		}
		finally
		{
			Uno.UI.RemoteControl.Host.PlatformToken.SetForTests(null);
			Directory.Delete(directory, recursive: true);
		}
	}

	[TestMethod]
	[Description("Add-ins are unknown when discovery found no packages.json or failed; the host then finds them itself.")]
	public void ResolvedAddIns_WhenDiscoveryCouldNotResolveThem_IsNull()
	{
		DevServerMonitor.ResolvedAddIns(null).Should().BeNull();
		DevServerMonitor.ResolvedAddIns(new DiscoveryInfo { PackagesJsonPath = null }).Should().BeNull();
		DevServerMonitor.ResolvedAddIns(new DiscoveryInfo { PackagesJsonPath = "packages.json", AddInDiscoveryFailed = true }).Should().BeNull();
		DevServerMonitor.ResolvedAddIns(new DiscoveryInfo { PackagesJsonPath = "packages.json" }).Should().BeEmpty();
	}

	// The CLI assembly compiles PlatformToken in, so it passes the host's token-support check.
	private static string TokenAwareHostPath => typeof(Uno.UI.RemoteControl.Host.PlatformToken).Assembly.Location;

	private const string StartingServerLog = "Starting server process";

	private sealed class MessageCollector(ConcurrentQueue<string> messages) : ILogger<DevServerMonitor>
	{
		public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;

		public bool IsEnabled(LogLevel logLevel) => true;

		public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
			=> messages.Enqueue(formatter(state, exception));
	}

	private static string CreateTempDirectory()
	{
		var path = Path.Combine(Path.GetTempPath(), $"uno-monitor-tests-{Guid.NewGuid():N}");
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

	private static WorkspaceResolution CreateResolution(string root, string selectedSolution, IReadOnlyList<string> candidates)
		=> new()
		{
			RequestedWorkingDirectory = Path.GetDirectoryName(selectedSolution)!,
			EffectiveWorkspaceDirectory = root,
			SelectedSolutionPath = selectedSolution,
			SelectedGlobalJsonPath = Path.Join(root, "global.json"),
			ResolutionKind = WorkspaceResolutionKind.AutoDiscovered,
			CandidateSolutions = candidates,
		};

	// A real locator over a temp folder without global.json resolves no host, so the monitor runs its scan and
	// solution choice, then stops short of launching anything. This assumes no ancestor of the temp folder holds an
	// Uno global.json (the locator walks up), as on developer machines and CI agents.
	private static (DevServerMonitor Monitor, ConcurrentQueue<string> Warnings) CreateMonitorWithoutHost()
	{
		var services = new ServiceCollection()
			.AddSingleton(new UnoToolsLocator(NullLogger<UnoToolsLocator>.Instance))
			.BuildServiceProvider();
		var warnings = new ConcurrentQueue<string>();
		return (new DevServerMonitor(services, new WarningCollector(warnings)), warnings);
	}

	private static async Task StartAndWaitForScanAsync(DevServerMonitor monitor, string root, WorkspaceResolution resolution)
	{
		monitor.StartMonitoring(root, port: 0, forwardedArgs: [], resolution);
		await WaitForScanAsync(monitor);
	}

	private static async Task WaitForScanAsync(DevServerMonitor monitor)
	{
		// The first cycle publishes the scan before resolving the host; a regression leaves the list empty.
		var deadline = DateTime.UtcNow.AddSeconds(5);
		while (monitor.DiscoveredSolutions.Count == 0 && DateTime.UtcNow < deadline)
		{
			await Task.Delay(50);
		}

		monitor.DiscoveredSolutions.Should().NotBeEmpty("the monitor's first cycle reports the solution it will launch");
	}

	private sealed class WarningCollector(ConcurrentQueue<string> warnings) : ILogger<DevServerMonitor>
	{
		public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;

		public bool IsEnabled(LogLevel logLevel) => true;

		public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
		{
			if (logLevel == LogLevel.Warning)
			{
				warnings.Enqueue(formatter(state, exception));
			}
		}
	}

	private static string CreatePath(params string[] segments)
	{
		var path = Path.GetTempPath();
		foreach (var segment in segments)
		{
			path = Path.Combine(path, segment);
		}

		return path;
	}
}
