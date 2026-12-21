using System.Diagnostics;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Text.Json;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Uno.UI.DevServer.Cli.Helpers;
using Uno.UI.DevServer.Cli.Mcp;
using Uno.UI.DevServer.Cli.Mcp.Setup;
using Uno.UI.RemoteControl.Host;

namespace Uno.UI.DevServer.Cli;

internal class CliManager
{
	private readonly IServiceProvider _services;
	private readonly UnoToolsLocator _unoToolsLocator;
	private readonly IWorkspaceResolver _workspaceResolver;
	private readonly ILogger<CliManager> _logger;
	private static readonly JsonSerializerOptions _discoJsonOptions = new()
	{
		WriteIndented = true,
		PropertyNamingPolicy = JsonNamingPolicy.CamelCase
	};

	public CliManager(IServiceProvider services, UnoToolsLocator unoToolsLocator, IWorkspaceResolver workspaceResolver)
	{
		_services = services;
		_unoToolsLocator = unoToolsLocator;
		_workspaceResolver = workspaceResolver;
		_logger = _services.GetRequiredService<ILogger<CliManager>>();
	}

	/// <summary>The app project <c>--workspace</c> named, selected explicitly; null when it named a folder.</summary>
	private string? _workspaceProject;

	public async Task<int> RunAsync(string[] originalArgs)
	{
		try
		{
			var solutionDirParseResult = ExtractSolutionDirectory(originalArgs);
			// --workspace (--solution-dir) is applied uniformly so automation and CI environments can run any
			// command (start, stop, list, login, MCP) against a target solution even when the
			// current working directory differs from the solution root.
			if (!solutionDirParseResult.Success)
			{
				return 2;
			}

			originalArgs = solutionDirParseResult.FilteredArgs;
			_workspaceProject = solutionDirParseResult.WorkspaceProject;
			var requestedWorkingDirectory = solutionDirParseResult.SolutionDirectory ?? Environment.CurrentDirectory;
			var hasExplicitWorkspaceOverride = solutionDirParseResult.SolutionDirectory is not null;

			// Route "mcp" subcommand group
			if (originalArgs is { Length: > 0 } &&
				string.Equals(originalArgs[0], "mcp", StringComparison.OrdinalIgnoreCase))
			{
				var mcpArgs = originalArgs[1..];
				// "mcp serve" is the MCP STDIO proxy
				if (mcpArgs is { Length: > 0 } && string.Equals(mcpArgs[0], "serve", StringComparison.OrdinalIgnoreCase))
				{
					return await RunMcpBridgeAsync(mcpArgs[1..], requestedWorkingDirectory, hasExplicitWorkspaceOverride);
				}

				return RunMcpSubcommand(mcpArgs, requestedWorkingDirectory);
			}

			if (originalArgs.Contains("--mcp-app"))
			{
				return await RunMcpBridgeAsync(
					originalArgs.Where(a => a != "--mcp-app").ToArray(),
					requestedWorkingDirectory,
					hasExplicitWorkspaceOverride);
			}

			// Like Program.IsAppCommand: the global options (--log-level, --file-log) may come before the verb.
			if (AppCommandHandler.AppVerbIndex(originalArgs) is var appIndex and >= 0)
			{
				var appWorkspaceResolution = await ResolveWorkspaceAsync(requestedWorkingDirectory, hasExplicitWorkspaceOverride);
				LogWarnings(appWorkspaceResolution);
				return await new AppCommandHandler(_logger).RunAsync(
					originalArgs[(appIndex + 1)..],
					noStart => EnsureHostAsync(requestedWorkingDirectory, appWorkspaceResolution, noStart));
			}

			var isDisco = originalArgs is { Length: > 0 } &&
				string.Equals(originalArgs[0], "disco", StringComparison.OrdinalIgnoreCase);
			var discoJson = isDisco &&
				originalArgs.Any(a => string.Equals(a, "--json", StringComparison.OrdinalIgnoreCase));
			var discoAddInsOnly = isDisco &&
				originalArgs.Any(a => string.Equals(a, "--addins-only", StringComparison.OrdinalIgnoreCase));
			var isHealth = originalArgs is { Length: > 0 } &&
				string.Equals(originalArgs[0], "health", StringComparison.OrdinalIgnoreCase);
			var healthJson = isHealth &&
				originalArgs.Any(a => string.Equals(a, "--json", StringComparison.OrdinalIgnoreCase));
			var command = originalArgs.Length == 0 ? "start" : originalArgs[0];
			var requiresWorkspaceResolution = RequiresWorkspaceResolution(command);
			CommandWorkspace? commandWorkspace = null;
			WorkspaceResolution? workspaceResolution = null;
			string? workingDirectory = null;

			if ((!isDisco || (!discoJson && !discoAddInsOnly)) && !(isHealth && healthJson))
			{
				ShowBanner();
			}

			if (requiresWorkspaceResolution)
			{
				commandWorkspace = await ResolveCommandWorkspaceAsync(originalArgs, requestedWorkingDirectory, hasExplicitWorkspaceOverride);
				workspaceResolution = commandWorkspace.Resolution;
				workingDirectory = workspaceResolution.EffectiveWorkspaceDirectory ?? requestedWorkingDirectory;

				// disco and health report them in their output: below Error, logs go to stdout, where their JSON goes.
				LogWarnings(workspaceResolution, isDisco || isHealth ? LogLevel.Debug : LogLevel.Warning);
			}

			if (isDisco && discoAddInsOnly)
			{
				return await RunDiscoAddInsOnlyAsync(workingDirectory!, workspaceResolution, outputJson: discoJson);
			}

			if (isDisco && discoJson)
			{
				// Avoid banner/log noise when emitting JSON output
				return await RunDiscoAsync(workingDirectory!, workspaceResolution!, outputJson: true);
			}

			if (isDisco)
			{
				return await RunDiscoAsync(workingDirectory!, workspaceResolution!, outputJson: false);
			}

			if (isHealth)
			{
				return await RunHealthAsync(requestedWorkingDirectory, workspaceResolution!, commandWorkspace!.IgnoredSolutionWarning, healthJson);
			}

			if (originalArgs is { Length: > 0 } && string.Equals(originalArgs[0], "login", StringComparison.OrdinalIgnoreCase))
			{
				var loginResolution = await ResolveWorkspaceAsync(requestedWorkingDirectory, hasExplicitWorkspaceOverride);
				LogWarnings(loginResolution);
				return await OpenSettings(originalArgs, loginResolution.EffectiveWorkspaceDirectory ?? requestedWorkingDirectory, loginResolution);
			}

			var isStart = originalArgs.Length == 0 ||
				string.Equals(originalArgs[0], "start", StringComparison.OrdinalIgnoreCase);

			// The folder's global.json could still give a version here, and hide why the solution doesn't resolve.
			if (isStart && workspaceResolution is { IsResolved: false, UnoSdkProblem: UnoSdkProblem.ProjectsDisagree or UnoSdkProblem.Unreadable })
			{
				_logger.LogError("{Error}", workspaceResolution.UnoSdkError);
				return 1;
			}

			workingDirectory ??= requestedWorkingDirectory;
			var hostLaunchPlan = await _unoToolsLocator.ResolveHostExecutableAsync(workingDirectory, workspaceResolution);

			if (hostLaunchPlan is null)
			{
				return 1; // errors already logged
			}

			var hostPath = hostLaunchPlan.HostPath;

			// Resolve add-ins via convention-based discovery for the start command
			string? resolvedAddIns = null;
			if (isStart)
			{
				resolvedAddIns = ResolveAddInsForCommand(workingDirectory, workspaceResolution);

				// Launch in direct mode (no --command=start) so that ALL arguments
				// reach the host via IConfiguration, even on older host binaries
				// that don't forward --ideChannel in their two-process launcher.
				// The host gets the full path of --solution, not the value as typed, which it would read from its own
				// working directory: the workspace.
				var startHandler = CreateStartCommandHandler();
				return await startHandler.RunAsync(
					hostPath, commandWorkspace?.ArgsWithoutSolution ?? originalArgs, workingDirectory, resolvedAddIns,
					commandWorkspace?.SolutionPath ?? workspaceResolution?.SelectedWorkspaceFile,
					enableMajorRollForward: hostLaunchPlan.RequiresMajorRollForward);
			}

			// Non-start commands (stop, list, cleanup) still use controller mode
			var requiresHostOutputPassthrough = originalArgs.Length > 0 && (
				string.Equals(originalArgs[0], "list", StringComparison.OrdinalIgnoreCase) ||
				string.Equals(originalArgs[0], "cleanup", StringComparison.OrdinalIgnoreCase)
			);

			var startInfo = BuildHostArgs(hostPath, originalArgs, workingDirectory, redirectOutput: true, addins: null, enableMajorRollForward: hostLaunchPlan.RequiresMajorRollForward);

			// Passthrough commands (list/cleanup) print output the user asked for → surface it at
			// Information (verbatim); everything else relays host output at Debug for diagnostics.
			var stdLevel = requiresHostOutputPassthrough ? LogLevel.Information : LogLevel.Debug;
			return await DevServerProcessHelper.RunConsoleProcessAsync(startInfo, _logger, stdLevel);
		}
		catch (Exception ex)
		{
			_logger.LogError(ex, "Error running command: {ErrorMessage}", ex.Message);
			return 1;
		}
	}

	private void LogWarnings(WorkspaceResolution workspaceResolution, LogLevel level = LogLevel.Warning)
	{
		foreach (var warning in workspaceResolution.Warnings)
		{
			_logger.Log(level, "{Warning}", warning);
		}
	}

	private void ShowBanner()
	{
		LogVersionBanner();
	}

	private static bool RequiresWorkspaceResolution(string command)
		=> string.Equals(command, "start", StringComparison.OrdinalIgnoreCase)
			|| string.Equals(command, "stop", StringComparison.OrdinalIgnoreCase)
			|| string.Equals(command, "disco", StringComparison.OrdinalIgnoreCase)
			|| string.Equals(command, "health", StringComparison.OrdinalIgnoreCase);

	/// <summary>
	/// Starts the MCP bridge. A <c>--solution &lt;path&gt;</c> argument selects that solution explicitly, as
	/// uno_app_select_solution does (MCP server configurations pass it instead of relying on roots); otherwise the
	/// workspace is discovered from the working directory or --solution-dir.
	/// </summary>
	private async Task<int> RunMcpBridgeAsync(string[] bridgeArgs, string requestedWorkingDirectory, bool hasExplicitWorkspaceOverride)
	{
		var solutionArgument = ParseSolutionArgument(bridgeArgs, Environment.CurrentDirectory);
		if (!solutionArgument.Success)
		{
			_logger.LogError("{Error}", solutionArgument.Error);
			return 2;
		}

		WorkspaceResolution workspaceResolution;
		if (solutionArgument.SolutionPath is { } solutionPath)
		{
			if (hasExplicitWorkspaceOverride)
			{
				_logger.LogInformation("--solution {Solution} takes precedence over --solution-dir for the solution to serve", solutionPath);
			}

			workspaceResolution = await _workspaceResolver.ResolveSolutionAsync(requestedWorkingDirectory, solutionPath);
			if (!workspaceResolution.IsResolved)
			{
				_logger.LogWarning(
					"--solution does not resolve: {Reason} It stays selected and starts once it resolves.",
					DiscoveryIssueMapper.MapUnresolvedSelection(solutionPath, selectionIsKept: true, workspaceResolution.UnoSdkProblem, workspaceResolution.UnoSdkError).Message);
			}
		}
		else
		{
			workspaceResolution = await ResolveWorkspaceAsync(requestedWorkingDirectory, hasExplicitWorkspaceOverride);
		}

		LogVersionBanner();
		return await RunMcpProxyAsync(solutionArgument.FilteredArgs, requestedWorkingDirectory, workspaceResolution);
	}

	/// <summary>
	/// Extracts <c>--solution &lt;path&gt;</c>, resolved against <paramref name="baseDirectory"/>, and checks that it is an
	/// existing local .sln or .slnx. Every spelling the host's command-line configuration would read as that key
	/// (<c>--solution=path</c>, <c>/solution path</c>, <c>solution=path</c>, any casing) is removed from the returned
	/// arguments, even when the check fails: callers give the host their own <c>--solution</c>, which a forwarded one would replace.
	/// </summary>
	internal static (bool Success, string[] FilteredArgs, string? SolutionPath, string? Error) ParseSolutionArgument(
		string[] args,
		string baseDirectory)
	{
		string? rawSolutionPath = null;
		var occurrences = 0;
		var filteredArgs = new List<string>(args.Length);

		for (var i = 0; i < args.Length; i++)
		{
			if (!TryMatchSolutionOption(args[i], out var inlineValue))
			{
				filteredArgs.Add(args[i]);
				continue;
			}

			occurrences++;
			var value = inlineValue ?? (i + 1 < args.Length ? args[++i] : null);
			rawSolutionPath ??= value;
		}

		if (occurrences == 0)
		{
			return (true, filteredArgs.ToArray(), null, null);
		}

		if (occurrences > 1)
		{
			return (false, filteredArgs.ToArray(), null, "--solution was given more than once.");
		}

		if (string.IsNullOrWhiteSpace(rawSolutionPath))
		{
			return (false, filteredArgs.ToArray(), null, "Missing value for --solution: expected the path of a .sln or .slnx file.");
		}

		string solutionPath;
		try
		{
			solutionPath = Path.GetFullPath(rawSolutionPath, baseDirectory);
		}
		catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException)
		{
			return (false, filteredArgs.ToArray(), null, $"Invalid --solution path '{rawSolutionPath}': {ex.Message}");
		}

		return SolutionPathRules.Check(solutionPath) switch
		{
			SolutionPathRules.Problem.None => (true, filteredArgs.ToArray(), solutionPath, null),
			SolutionPathRules.Problem.NotLocal => (false, filteredArgs.ToArray(), null, $"--solution must be a local path; network (UNC) and device paths are refused: '{solutionPath}'."),
			SolutionPathRules.Problem.NotSolutionFile => (false, filteredArgs.ToArray(), null, $"--solution must point to a .sln or .slnx file: '{solutionPath}'."),
			_ => (false, filteredArgs.ToArray(), null, $"--solution file not found: '{solutionPath}'."),
		};
	}

	private static bool TryMatchSolutionOption(string arg, out string? inlineValue)
	{
		inlineValue = null;
		var prefixLength = arg.StartsWith("--", StringComparison.Ordinal) ? 2 : arg.StartsWith('/') ? 1 : 0;
		var name = arg.AsSpan(prefixLength);
		if (!name.StartsWith("solution", StringComparison.OrdinalIgnoreCase))
		{
			return false;
		}

		var rest = name["solution".Length..];
		if (rest.IsEmpty)
		{
			// The bare form is a key only with its value (solution=path): a bare "solution" is a positional argument.
			// A bare solution=path that is the value of the previous option is consumed too; no host option takes one.
			return prefixLength > 0;
		}

		if (rest[0] != '=')
		{
			return false;
		}

		inlineValue = rest[1..].ToString();
		return true;
	}

	private Task<WorkspaceResolution> ResolveWorkspaceAsync(string requestedWorkingDirectory, bool hasExplicitWorkspaceOverride)
		=> _workspaceProject is { } workspaceProject
			? _workspaceResolver.ResolveSolutionAsync(requestedWorkingDirectory, workspaceProject)
			: hasExplicitWorkspaceOverride
				? _workspaceResolver.ResolveExplicitWorkspaceAsync(requestedWorkingDirectory)
				: _workspaceResolver.ResolveAsync(requestedWorkingDirectory);

	/// <summary>
	/// Resolves the workspace of start, stop, disco and health from --solution, the solution an IDE opened, so a folder
	/// holding several solutions is not ambiguous (#26122). When --solution cannot select it, discovery decides, with a warning.
	/// </summary>
	private async Task<CommandWorkspace> ResolveCommandWorkspaceAsync(string[] args, string requestedWorkingDirectory, bool hasExplicitWorkspaceOverride)
	{
		var solutionArgument = ParseSolutionArgument(args, Environment.CurrentDirectory);
		var ignoredReason = solutionArgument.Error;
		if (solutionArgument.SolutionPath is { } solutionPath)
		{
			var resolution = await _workspaceResolver.ResolveSolutionAsync(requestedWorkingDirectory, solutionPath);
			if (resolution.IsResolved)
			{
				return new(resolution, solutionArgument.FilteredArgs, resolution.SelectedWorkspaceFile ?? solutionPath);
			}

			ignoredReason = DiscoveryIssueMapper.MapUnresolvedSelection(solutionPath, selectionIsKept: false, resolution.UnoSdkProblem, resolution.UnoSdkError).Message;
		}

		var discovered = await ResolveWorkspaceAsync(requestedWorkingDirectory, hasExplicitWorkspaceOverride);
		if (ignoredReason is null)
		{
			return new(discovered, solutionArgument.FilteredArgs, solutionArgument.SolutionPath);
		}

		var ignoredSolutionWarning = $"{ignoredReason} {IgnoredSolutionOutcome}";
		return new(
			discovered with { Warnings = [.. discovered.Warnings, ignoredSolutionWarning] },
			solutionArgument.FilteredArgs,
			solutionArgument.SolutionPath,
			ignoredSolutionWarning);
	}

	internal const string IgnoredSolutionOutcome = "The workspace is discovered from the folder instead of from --solution.";

	/// <param name="ArgsWithoutSolution">The arguments without --solution: start gives the host <paramref name="SolutionPath"/> instead.</param>
	/// <param name="SolutionPath">The full path of a usable --solution, even one that did not select the workspace.</param>
	/// <param name="IgnoredSolutionWarning">The one of the resolution's warnings that says why --solution is ignored, if it is.</param>
	private sealed record CommandWorkspace(WorkspaceResolution Resolution, string[] ArgsWithoutSolution, string? SolutionPath, string? IgnoredSolutionWarning = null);

	internal void LogVersionBanner()
	{
		_logger.LogInformation(GetVersionBannerText());
	}

	internal static string GetVersionBannerText()
	{
		var version = AssemblyVersionHelper.GetAssemblyVersion(typeof(CliManager).Assembly);
		return string.IsNullOrWhiteSpace(version)
			? "Uno Platform DevServer CLI - Dev Version"
			: $"Uno Platform DevServer CLI - Version {version}";
	}

	private async Task<int> RunDiscoAddInsOnlyAsync(string workingDirectory, WorkspaceResolution? workspaceResolution, bool outputJson)
	{
		var addInsValue = ResolveAddInsForCommand(workingDirectory, workspaceResolution);
		if (addInsValue is null)
		{
			if (outputJson)
			{
				Console.WriteLine("[]");
			}
			return 1;
		}

		var paths = addInsValue.Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
		if (outputJson)
		{
			var json = JsonSerializer.Serialize(paths, _discoJsonOptions);
			Console.WriteLine(json);
		}
		else
		{
			Console.WriteLine(addInsValue);
		}

		return 0;
	}

	/// <summary>
	/// Resolves add-in DLL paths via convention-based discovery.
	/// Returns:
	///   <c>null</c>  — discovery failed (caller should fall back to MSBuild evaluation),
	///   <c>""</c>    — discovery succeeded but found zero add-ins (skip MSBuild fallback),
	///   non-empty   — semicolon-separated DLL paths.
	/// </summary>
	/// <param name="workspaceResolution">The command's workspace: without it, only global.json gives the Uno.Sdk version.</param>
	private string? ResolveAddInsForCommand(string workingDirectory, WorkspaceResolution? workspaceResolution)
	{
		try
		{
			// An unresolved workspace would end the discovery, when the folder may still give a version.
			var discovery = _unoToolsLocator.DiscoverAsync(workingDirectory, workspaceResolution is { IsResolved: true } ? workspaceResolution : null).GetAwaiter().GetResult();
			if (discovery.PackagesJsonPath is null)
			{
				_logger.LogDebug("No packages.json found, skipping convention-based add-in discovery");
				return null; // discovery not possible — let MSBuild evaluate
			}

			if (discovery.AddInDiscoveryFailed)
			{
				_logger.LogDebug("Add-in discovery failed during DiscoverAsync, falling back to MSBuild");
				return null;
			}

			var addIns = discovery.AddIns;
			if (addIns.Count == 0)
			{
				_logger.LogDebug("No add-ins resolved via convention-based discovery");
				return ""; // discovery succeeded, zero add-ins — skip MSBuild fallback
			}

			var paths = string.Join(";", addIns.Select(a => a.EntryPointDll).Distinct(StringComparer.OrdinalIgnoreCase));
			_logger.LogDebug("Resolved {Count} add-in(s) via convention-based discovery", addIns.Count);
			return paths;
		}
		catch (Exception ex)
		{
			_logger.LogWarning(ex, "Convention-based add-in discovery failed, MSBuild fallback will be used");
			return null;
		}
	}

	private async Task<int> RunDiscoAsync(string workingDirectory, WorkspaceResolution workspaceResolution, bool outputJson)
	{
		var info = await _unoToolsLocator.DiscoverAsync(workingDirectory, workspaceResolution);

		if (outputJson)
		{
			var json = JsonSerializer.Serialize(info, _discoJsonOptions);
			Console.WriteLine(json);
		}
		else
		{
			DiscoveryOutputFormatter.WritePlainText(info);
		}

		return info.Errors.Count > 0 ? 1 : 0;
	}

	private async Task<int> RunHealthAsync(string requestedWorkingDirectory, WorkspaceResolution workspaceResolution, string? ignoredSolutionWarning, bool outputJson)
	{
		var workingDirectory = workspaceResolution.EffectiveWorkspaceDirectory ?? requestedWorkingDirectory;
		var info = await _unoToolsLocator.DiscoverAsync(workingDirectory, workspaceResolution);

		// In standalone CLI mode, check if any active workspace-matching server
		// exists in the AmbientRegistry — if so, the DevServer is effectively started.
		var activeWorkspaceServer = info.ActiveServers.FirstOrDefault(s => s.IsInWorkspace);
		var devServerStarted = activeWorkspaceServer is not null;

		// Verify the active server is actually reachable via its MCP endpoint.
		var upstreamConnected = false;
		if (activeWorkspaceServer?.McpEndpoint is { } endpoint)
		{
			upstreamConnected = await TryReachHostAsync(endpoint);
		}

		var report = HealthReportFactory.Create(
			info,
			devServerStarted: devServerStarted,
			upstreamConnected: upstreamConnected,
			toolCount: 0,
			connectionState: null,
			discoveredSolutions: null,
			hostProcessId: activeWorkspaceServer?.ProcessId,
			hostEndpoint: activeWorkspaceServer?.McpEndpoint,
			workspaceWarnings: [.. workspaceResolution.Warnings.Select(warning => new ValidationIssue
			{
				Code = IssueCode.WorkspaceNotResolved,
				Severity = ValidationSeverity.Warning,
				Message = warning,
				Remediation = warning == ignoredSolutionWarning
					? "Pass the path of an existing local .sln or .slnx an Uno.Sdk version applies to, or leave --solution out."
					: "Set the same Uno.Sdk version everywhere the message names one, and fix the files it says can't be read.",
			})]);

		if (outputJson)
		{
			Console.WriteLine(HealthReportFormatter.FormatJson(report));
		}
		else
		{
			Console.WriteLine(HealthReportFormatter.FormatPlainText(report));
		}

		return report.Status == HealthStatus.Healthy ? 0 : 1;
	}

	private static async Task<bool> TryReachHostAsync(string mcpEndpoint)
	{
		try
		{
			// Extract the base URL (strip /mcp path) and probe the root.
			var baseUrl = mcpEndpoint.Replace("/mcp", "");
			using var httpClient = new HttpClient { Timeout = TimeSpan.FromSeconds(3) };
			using var response = await httpClient.GetAsync(baseUrl);
			return true; // Any response means the host is reachable.
		}
		catch
		{
			return false;
		}
	}

	private async Task<int> OpenSettings(string[] originalArgs, string workingDirectory, WorkspaceResolution workspaceResolution)
	{
		var studioExecutable = await _unoToolsLocator.ResolveSettingsExecutableAsync(workingDirectory, workspaceResolution);

		if (studioExecutable is null)
		{
			return 1; // errors already logged
		}

		// `login --headless` runs the settings app as a CLI rather than opening its window. It prints the
		// loopback redirect URI the sign-in has to complete on, and exits with a meaningful code. Both are
		// lost on the windowed path below, which buffers the child's streams and treats "still running after
		// the grace period" as success — so let the child own the console and wait for it to finish,
		// forwarding its exit code without adding parent output that would interleave with the prompt.
		if (originalArgs.Any(a => string.Equals(a, "--headless", StringComparison.OrdinalIgnoreCase)))
		{
			var headlessStartInfo = DevServerProcessHelper.CreateDotnetProcessStartInfo(
				studioExecutable,
				originalArgs,
				workingDirectory,
				redirectOutput: false);

			return await DevServerProcessHelper.RunInteractiveProcessAsync(headlessStartInfo, _logger);
		}

		var startInfo = DevServerProcessHelper.CreateDotnetProcessStartInfo(studioExecutable, originalArgs, workingDirectory, redirectOutput: true);

		var (exitCode, stdOut, stdErr) = await DevServerProcessHelper.RunGuiProcessAsync(startInfo, _logger, TimeSpan.FromSeconds(3));

		if (exitCode is not null)
		{
			// The settings app writes its exit reason to its output; surface it so the cause is
			// visible instead of a bare exit code.
			var reason = FormatSettingsExitReason(stdOut, stdErr);

			if (!string.IsNullOrWhiteSpace(reason))
			{
				_logger.LogError("Settings application exited with code {ExitCode}: {Reason}", exitCode, reason);
			}
			else
			{
				_logger.LogError("Settings application exited with code {ExitCode} (no diagnostic output captured).", exitCode);
			}

			return 1;
		}
		else
		{
			_logger.LogInformation("Settings application started successfully");
			return 0;
		}
	}

	/// <summary>
	/// Labels stdout/stderr (stdout first — the app writes its exit reason there) and collapses
	/// internal whitespace so the reason stays a single log line.
	/// </summary>
	internal static string FormatSettingsExitReason(string? stdOut, string? stdErr)
	{
		var parts = new List<string>();
		if (!string.IsNullOrWhiteSpace(stdOut))
		{
			parts.Add($"stdout: {CollapseWhitespace(stdOut)}");
		}
		if (!string.IsNullOrWhiteSpace(stdErr))
		{
			parts.Add($"stderr: {CollapseWhitespace(stdErr)}");
		}

		return string.Join("; ", parts);

		static string CollapseWhitespace(string value)
			=> string.Join(" ", value.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
	}

	private async Task<int> RunMcpProxyAsync(string[] args, string requestedWorkingDirectory, WorkspaceResolution workspaceResolution)
	{
		try
		{
			_logger.LogInformation("Starting MCP Mode");

			var requestedPort = 0;
			var mcpWaitToolsList = false;
			var forceRootsFallback = false;
			var forceGenerateToolCache = false;
			var forwardedArgs = new List<string>();

			for (var i = 0; i < args.Length; i++)
			{
				var a = args[i];
				if (a == "--port" || a == "-p")
				{
					if (i + 1 >= args.Length)
					{
						_logger.LogError($"Missing value for {a}");
						return 1;
					}
					if (!int.TryParse(args[i + 1], System.Globalization.NumberStyles.Integer, System.Globalization.CultureInfo.InvariantCulture, out requestedPort) || requestedPort <= 0 || requestedPort > 65535)
					{
						_logger.LogError($"Invalid port value '{args[i + 1]}'");
						return 1;
					}
					i++; // skip value
					continue; // do not forward port arguments to controller
				}
				else if (a == "--mcp-wait-tools-list")
				{
					mcpWaitToolsList = true;
					continue; // do not forward mcp-specific arguments to controller
				}
				else if (a == "--force-roots-fallback")
				{
					forceRootsFallback = true;
					continue; // do not forward mcp-specific arguments to controller
				}
				else if (a == "--force-generate-tool-cache")
				{
					// Deprecated no-op, kept for backward compatibility
					forceGenerateToolCache = true;
					continue; // do not forward mcp-specific arguments to controller
				}
				forwardedArgs.Add(a);
			}

			var waitForTools = mcpWaitToolsList;
			var startupSolutionDirectory = workspaceResolution.IsResolved
				? workspaceResolution.EffectiveWorkspaceDirectory
				: null;
			return await _services.GetRequiredService<ProxyLifecycleManager>().RunAsync(
				requestedWorkingDirectory,
				workspaceResolution,
				requestedPort,
				forwardedArgs,
				waitForTools,
				forceRootsFallback,
				forceGenerateToolCache,
				startupSolutionDirectory,
				CancellationToken.None);
		}
		catch (Exception ex)
		{
			_logger.LogError(ex, "MCP stdio server error: {Message}", ex.Message);
			return 1;
		}
	}

	/// <summary>
	/// Takes out <c>--workspace</c> (or its older name <c>--solution-dir</c>): the folder whose workspace every command uses,
	/// with or without a solution, or an app project (<see cref="WorkspaceProject"/>), whose folder that is and which is
	/// selected explicitly. <c>mcp install/status/uninstall</c> parse their own <c>--workspace</c>, which defaults to it.
	/// </summary>
	internal (bool Success, string[] FilteredArgs, string? SolutionDirectory, string? WorkspaceProject) ExtractSolutionDirectory(string[] args)
	{
		string? rawSolutionDirectory = null;
		string? optionUsed = null;
		var filteredArgs = new List<string>(args.Length);
		var commandIndex = -1;
		for (var i = 0; i < args.Length && commandIndex < 0; i++)
		{
			if (AppCommandHandler.IsGlobalOptionWithValue(args[i]))
			{
				i++;
			}
			else if (!args[i].StartsWith('-'))
			{
				commandIndex = i;
			}
		}

		var isMcpSetup = commandIndex >= 0
			&& commandIndex + 1 < args.Length
			&& string.Equals(args[commandIndex], "mcp", StringComparison.OrdinalIgnoreCase)
			&& !string.Equals(args[commandIndex + 1], "serve", StringComparison.OrdinalIgnoreCase);

		for (var i = 0; i < args.Length; i++)
		{
			var (option, inlineValue) = args[i].Split('=', 2) is [var name, var value] && name.StartsWith("--", StringComparison.Ordinal)
				? (name, value)
				: (args[i], null);
			if (option == "--solution-dir" || (option == "--workspace" && !isMcpSetup))
			{
				if (inlineValue is null && i + 1 >= args.Length)
				{
					_logger.LogError("Missing value for {Option}", option);
					return (false, [], null, null);
				}

				if (optionUsed is not null && optionUsed != option)
				{
					_logger.LogError("--workspace and --solution-dir are the same option: pass only one of them");
					return (false, [], null, null);
				}

				optionUsed = option;
				rawSolutionDirectory = inlineValue ?? args[++i];
				continue;
			}

			var arg = args[i];

			filteredArgs.Add(arg);
		}

		string? normalizedSolutionDirectory = null;
		string? workspaceProject = null;
		if (!string.IsNullOrWhiteSpace(rawSolutionDirectory))
		{
			try
			{
				normalizedSolutionDirectory = Path.GetFullPath(rawSolutionDirectory);
			}
			catch (Exception ex)
			{
				_logger.LogError(ex, "Invalid solution directory '{Directory}'", rawSolutionDirectory);
				return (false, [], null, null);
			}

			if (File.Exists(normalizedSolutionDirectory))
			{
				if (!normalizedSolutionDirectory.EndsWith(".csproj", StringComparison.OrdinalIgnoreCase))
				{
					_logger.LogError("{Option} takes a folder or an app project (.csproj), not {File}: pass a solution with --solution", optionUsed, normalizedSolutionDirectory);
					return (false, [], null, null);
				}

				workspaceProject = normalizedSolutionDirectory;
				normalizedSolutionDirectory = Path.GetDirectoryName(normalizedSolutionDirectory);
			}
		}

		return (true, filteredArgs.ToArray(), normalizedSolutionDirectory, workspaceProject);
	}

	internal int RunMcpSubcommand(string[] args, string workingDirectory)
	{
		if (args.Length == 0)
		{
			_logger.LogError("Missing mcp subcommand. Use: mcp serve|status|install|uninstall");
			return 2;
		}

		var subcommand = args[0].ToLowerInvariant();

		if (subcommand == "serve")
		{
			_logger.LogError("The 'mcp serve' subcommand should be routed through RunAsync");
			return 2;
		}

		if (subcommand is not ("status" or "install" or "uninstall"))
		{
			_logger.LogError("Unknown mcp subcommand '{Subcommand}'. Use: serve|status|install|uninstall", subcommand);
			return 2;
		}

		// Parse common setup options
		var parsed = ParseMcpSetupArgs(args[1..], subcommand);
		if (parsed is null)
		{
			return 2; // error already logged
		}

		// When no client is specified, require --all-ides to confirm multi-client operation
		if (subcommand is "install" or "uninstall" && parsed.Value.Ide is null && !parsed.Value.AllIdes)
		{
			_logger.LogError("Missing client argument. Usage: mcp {Subcommand} <client>, or use --all-ides to target all detected clients", subcommand);
			return 2;
		}

		// Validate mutually exclusive variant flags
		if (parsed.Value.Channel is not null &&
			!string.Equals(parsed.Value.Channel, "stable", StringComparison.OrdinalIgnoreCase) &&
			!string.Equals(parsed.Value.Channel, "prerelease", StringComparison.OrdinalIgnoreCase))
		{
			_logger.LogError("Invalid value for --channel '{Channel}'. Valid values: stable, prerelease", parsed.Value.Channel);
			return 2;
		}

		if (parsed.Value.Channel is not null && parsed.Value.ToolVersion is not null)
		{
			_logger.LogError("--channel and --tool-version are mutually exclusive");
			return 2;
		}

		try
		{
			var defs = DefinitionsLoader.Load(
				_services.GetRequiredService<IFileSystem>(),
				parsed.Value.IdeDefinitionsPath,
				parsed.Value.ServerDefinitionsPath);

			// Validate client if specified
			if (parsed.Value.Ide is not null && !defs.Ides.ContainsKey(parsed.Value.Ide))
			{
				_logger.LogError("Unknown client '{Ide}'. Known clients: {KnownIdes}",
					parsed.Value.Ide, string.Join(", ", defs.Ides.Keys));
				return 1;
			}

			// Validate server filter
			if (parsed.Value.Servers is not null)
			{
				foreach (var s in parsed.Value.Servers)
				{
					if (!defs.Servers.ContainsKey(s))
					{
						_logger.LogError("Unknown server '{Server}'. Known servers: {KnownServers}",
							s, string.Join(", ", defs.Servers.Keys));
						return 2;
					}
				}
			}

			var workspace = parsed.Value.Workspace ?? workingDirectory;
			if (!TryValidateWorkspace(workspace, _services.GetRequiredService<IFileSystem>(), out var normalizedWorkspace))
			{
				return 2;
			}
			var toolVersion = ServerDefinitionResolver.GetToolVersion();
			var expectedVariant = ServerDefinitionResolver.ResolveExpectedVariant(
				toolVersion, parsed.Value.Channel, parsed.Value.ToolVersion);

			var orchestrator = _services.GetRequiredService<McpSetupOrchestrator>();

			return subcommand switch
			{
				"status" => RunMcpStatus(orchestrator, defs, normalizedWorkspace, parsed.Value, expectedVariant, toolVersion),
				"install" when parsed.Value.Ide is not null => RunMcpInstall(orchestrator, defs, normalizedWorkspace, parsed.Value, expectedVariant, toolVersion),
				"install" => RunMcpInstallAllDetected(orchestrator, defs, normalizedWorkspace, parsed.Value, expectedVariant, toolVersion),
				"uninstall" when parsed.Value.Ide is not null => RunMcpUninstall(orchestrator, defs, normalizedWorkspace, parsed.Value),
				"uninstall" => RunMcpUninstallAllDetected(orchestrator, defs, normalizedWorkspace, parsed.Value),
				_ => 2,
			};
		}
		catch (FileNotFoundException ex)
		{
			_logger.LogError(ex, "Definitions file not found: {Message}", ex.Message);
			return 1;
		}
		catch (Exception ex)
		{
			_logger.LogError(ex, "MCP setup error: {Message}", ex.Message);
			return 1;
		}
	}

	private static int RunMcpStatus(
		McpSetupOrchestrator orchestrator, Definitions defs, string workspace,
		McpSetupParsedArgs parsed, string expectedVariant, string toolVersion)
	{
		StatusResponse result;

		if (parsed.JsonOutput)
		{
			result = orchestrator.Status(defs, workspace, parsed.Ide, expectedVariant, toolVersion);
			Console.WriteLine(JsonSerializer.Serialize(result, McpSetupJson.OutputOptions));
		}
		else
		{
			var status = Spectre.Console.AnsiConsole.Status();
			status.Spinner = Spectre.Console.Spinner.Known.Dots;
			result = status.Start("Scanning MCP registrations...", ctx =>
				{
					Action<string> progress = msg => ctx.Status = msg;
					return orchestrator.Status(defs, workspace, parsed.Ide, expectedVariant, toolVersion, progress);
				});

			McpSetupOutputFormatter.WriteStatus(result, workspace);
		}

		return 0;
	}

	private static int RunMcpInstall(
		McpSetupOrchestrator orchestrator, Definitions defs, string workspace,
		McpSetupParsedArgs parsed, string expectedVariant, string toolVersion)
	{
		var result = orchestrator.Install(defs, workspace, parsed.Ide!, expectedVariant, toolVersion, parsed.Servers, parsed.DryRun);
		if (parsed.JsonOutput)
		{
			Console.WriteLine(JsonSerializer.Serialize(result, McpSetupJson.OutputOptions));
		}
		else
		{
			McpSetupOutputFormatter.WriteInstall(result, workspace, parsed.DryRun);
		}

		return DetermineMcpSetupExitCode(result);
	}

	private static int RunMcpUninstall(
		McpSetupOrchestrator orchestrator, Definitions defs, string workspace, McpSetupParsedArgs parsed)
	{
		var result = orchestrator.Uninstall(defs, workspace, parsed.Ide!, parsed.Servers, parsed.AllScopes, parsed.DryRun);
		if (parsed.JsonOutput)
		{
			Console.WriteLine(JsonSerializer.Serialize(result, McpSetupJson.OutputOptions));
		}
		else
		{
			McpSetupOutputFormatter.WriteUninstall(result, workspace, parsed.DryRun);
		}

		return DetermineMcpSetupExitCode(result);
	}

	private int RunMcpInstallAllDetected(
		McpSetupOrchestrator orchestrator, Definitions defs, string workspace,
		McpSetupParsedArgs parsed, string expectedVariant, string toolVersion)
	{
		var detectedIdes = GetDetectedIdes(orchestrator, defs, workspace, expectedVariant, toolVersion);
		if (detectedIdes.Count == 0)
		{
			_logger.LogError("No clients detected. Specify a client explicitly: mcp install <client>");
			return 1;
		}

		var allOperations = new List<OperationEntry>();
		foreach (var ide in detectedIdes)
		{
			var result = orchestrator.Install(defs, workspace, ide, expectedVariant, toolVersion, parsed.Servers, parsed.DryRun);
			allOperations.AddRange(result.Operations);
		}

		var combined = new OperationResponse(McpSetupProtocol.Version, allOperations);
		if (parsed.JsonOutput)
		{
			Console.WriteLine(JsonSerializer.Serialize(combined, McpSetupJson.OutputOptions));
		}
		else
		{
			McpSetupOutputFormatter.WriteInstall(combined, workspace, parsed.DryRun);
		}

		return DetermineMcpSetupExitCode(combined);
	}

	private int RunMcpUninstallAllDetected(
		McpSetupOrchestrator orchestrator, Definitions defs, string workspace, McpSetupParsedArgs parsed)
	{
		var detectedIdes = GetDetectedIdes(orchestrator, defs, workspace, "stable", "0.0.0");
		if (detectedIdes.Count == 0)
		{
			_logger.LogError("No clients detected. Specify a client explicitly: mcp uninstall <client>");
			return 1;
		}

		var allOperations = new List<OperationEntry>();
		foreach (var ide in detectedIdes)
		{
			var result = orchestrator.Uninstall(defs, workspace, ide, parsed.Servers, parsed.AllScopes, parsed.DryRun);
			allOperations.AddRange(result.Operations);
		}

		var combined = new OperationResponse(McpSetupProtocol.Version, allOperations);
		if (parsed.JsonOutput)
		{
			Console.WriteLine(JsonSerializer.Serialize(combined, McpSetupJson.OutputOptions));
		}
		else
		{
			McpSetupOutputFormatter.WriteUninstall(combined, workspace, parsed.DryRun);
		}

		return DetermineMcpSetupExitCode(combined);
	}

	private static IReadOnlyList<string> GetDetectedIdes(
		McpSetupOrchestrator orchestrator, Definitions defs, string workspace,
		string expectedVariant, string toolVersion)
	{
		var status = orchestrator.Status(defs, workspace, null, expectedVariant, toolVersion);
		return status.DetectedIdes;
	}

	private bool TryValidateWorkspace(string workspace, IFileSystem fs, out string normalizedWorkspace)
	{
		normalizedWorkspace = workspace;
		try
		{
			normalizedWorkspace = Path.GetFullPath(workspace);
		}
		catch (Exception ex)
		{
			_logger.LogError(ex, "Invalid workspace path '{Workspace}'", workspace);
			return false;
		}

		if (!fs.DirectoryExists(normalizedWorkspace))
		{
			_logger.LogError("Workspace directory does not exist: {Workspace}", normalizedWorkspace);
			return false;
		}

		if (IsFileSystemRoot(normalizedWorkspace))
		{
			_logger.LogError("Workspace cannot be a filesystem root: {Workspace}", normalizedWorkspace);
			return false;
		}

		return true;
	}

	private static bool IsFileSystemRoot(string path)
	{
		var root = Path.GetPathRoot(path);
		if (string.IsNullOrEmpty(root))
		{
			return false;
		}

		var trimChars = new[] { Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar };
		return string.Equals(
			path.TrimEnd(trimChars),
			root.TrimEnd(trimChars),
			OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal);
	}

	internal static int DetermineMcpSetupExitCode(OperationResponse result) =>
		result.Operations.Count > 0
		&& result.Operations.All(static op => op.Action is "error" or "not_found")
			? 1
			: 0;

	internal record struct McpSetupParsedArgs(
		string? Ide,
		string? Workspace,
		string? Channel,
		string? ToolVersion,
		List<string>? Servers,
		bool JsonOutput,
		bool AllScopes,
		bool AllIdes,
		bool DryRun,
		string? IdeDefinitionsPath,
		string? ServerDefinitionsPath);

	internal McpSetupParsedArgs? ParseMcpSetupArgs(string[] args, string subcommand)
	{
		string? ide = null;
		string? workspace = null;
		string? channel = null;
		string? toolVersion = null;
		List<string>? servers = null;
		var jsonOutput = false;
		var allScopes = false;
		var dryRun = false;
		var allIdes = false;
		string? ideDefinitionsPath = null;
		string? serverDefinitionsPath = null;

		for (var i = 0; i < args.Length; i++)
		{
			var a = args[i];
			switch (a)
			{
				case "--workspace":
					if (i + 1 >= args.Length) { _logger.LogError("Missing value for --workspace"); return null; }
					workspace = args[++i];
					break;
				case "--channel":
					if (i + 1 >= args.Length) { _logger.LogError("Missing value for --channel"); return null; }
					channel = args[++i];
					break;
				case "--tool-version":
					if (i + 1 >= args.Length) { _logger.LogError("Missing value for --tool-version"); return null; }
					toolVersion = args[++i].Trim();
					if (string.IsNullOrEmpty(toolVersion)) { _logger.LogError("Empty value for --tool-version"); return null; }
					break;
				case "--servers":
					if (i + 1 >= args.Length) { _logger.LogError("Missing value for --servers"); return null; }
					var parsedServers = args[++i].Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
					if (parsedServers.Length == 0)
					{
						_logger.LogError("Empty value for --servers");
						return null;
					}

					servers = [.. parsedServers];
					break;
				case "--json":
					jsonOutput = true;
					break;
				case "--all-scopes":
					allScopes = true;
					break;
				case "--dry-run":
					dryRun = true;
					break;
				case "--all-ides":
					allIdes = true;
					break;
				case "--ide-definitions":
					if (i + 1 >= args.Length) { _logger.LogError("Missing value for --ide-definitions"); return null; }
					ideDefinitionsPath = args[++i];
					break;
				case "--server-definitions":
					if (i + 1 >= args.Length) { _logger.LogError("Missing value for --server-definitions"); return null; }
					serverDefinitionsPath = args[++i];
					break;
				default:
					// Skip global flags already consumed by Program.cs
					if (a is "--log-level" or "--file-log")
					{
						if (i + 1 < args.Length) { i++; }
						break;
					}

					if (a.StartsWith('-'))
					{
						_logger.LogError("Unknown option '{Option}' for mcp {Subcommand}", a, subcommand);
						return null;
					}
					// Positional: MCP client identifier
					if (ide is null)
					{
						ide = a;
					}
					else
					{
						_logger.LogError("Unexpected argument '{Arg}' for mcp {Subcommand}", a, subcommand);
						return null;
					}
					break;
			}
		}

		return new McpSetupParsedArgs(ide, workspace, channel, toolVersion,
			servers, jsonOutput, allScopes, allIdes, dryRun, ideDefinitionsPath, serverDefinitionsPath);
	}

	private ProcessStartInfo BuildHostArgs(string hostPath, string[] originalArgs, string workingDirectory, bool redirectOutput = true, string? addins = null, bool enableMajorRollForward = false)
	{
		// Use --command=<verb> (single token) instead of --command <verb> (two tokens)
		// to work around argument splitting observed on some CI environments where
		// the verb string was being split into individual characters.
		var command = originalArgs.Length > 0 ? originalArgs[0] : "start";
		var args = new List<string> { $"--command={command}" };
		for (int i = 1; i < originalArgs.Length; i++)
		{
			args.Add(originalArgs[i]);
		}

		if (addins is not null)
		{
			args.Add("--addins");
			args.Add(addins);
		}

		return DevServerProcessHelper.CreateDotnetProcessStartInfo(hostPath, args, workingDirectory, redirectOutput, enableMajorRollForward: enableMajorRollForward);
	}

	/// <summary>
	/// Returns the HTTP port of a ready DevServer for the solution, starting one the same way
	/// <c>start</c> does when none is registered, unless <paramref name="noStart"/>. Null when no solution was
	/// resolved, no host may be started, or the start failed.
	/// </summary>
	private async Task<int?> EnsureHostAsync(string requestedWorkingDirectory, WorkspaceResolution workspaceResolution, bool noStart)
	{
		var workingDirectory = workspaceResolution.EffectiveWorkspaceDirectory ?? requestedWorkingDirectory;
		if (workspaceResolution.SelectedWorkspaceFile is not { Length: > 0 } solutionPath)
		{
			if (workspaceResolution.UnoSdkError is { } unoSdkError)
			{
				_logger.LogError("No solution or app project under {Directory} can be used: {Reason}", workingDirectory, unoSdkError);
			}
			else
			{
				_logger.LogError("No workspace resolved under {Directory}; pass --workspace <path>.", workingDirectory);
			}

			return null;
		}

		var lookup = new AmbientRegistryLookup();
		if (lookup.FindBySolution(solutionPath) is { } existing)
		{
			_logger.LogDebug("Using DevServer on port {Port} (PID {Pid}) for {Solution}", existing.Port, existing.ProcessId, solutionPath);
			return existing.Port;
		}

		if (noStart)
		{
			_logger.LogError("No DevServer is running for {Solution} (--no-start); run `uno-devserver start` first.", solutionPath);
			return null;
		}

		var hostLaunchPlan = await _unoToolsLocator.ResolveHostExecutableAsync(workingDirectory, workspaceResolution);
		if (hostLaunchPlan is null)
		{
			return null; // errors already logged
		}

		var exitCode = await CreateStartCommandHandler().RunAsync(
			hostLaunchPlan.HostPath, ["start"], workingDirectory, ResolveAddInsForCommand(workingDirectory, workspaceResolution),
			solutionPath, enableMajorRollForward: hostLaunchPlan.RequiresMajorRollForward);

		if (exitCode != 0)
		{
			return null;
		}

		if (lookup.FindBySolution(solutionPath) is { } started)
		{
			return started.Port;
		}

		_logger.LogError("The DevServer started but did not register for {Solution}; run `uno-devserver health`.", solutionPath);
		return null;
	}

	private StartCommandHandler CreateStartCommandHandler()
	{
		return new StartCommandHandler(
			_logger,
			new AmbientRegistryLookup(),
			TryRebindIdeChannelAsync,
			psi => DevServerProcessHelper.RunDirectProcessAsync(psi, _logger));
	}

	private static async Task<bool> TryRebindIdeChannelAsync(int port, string ideChannel)
	{
		var url = $"http://127.0.0.1:{port.ToString(System.Globalization.CultureInfo.InvariantCulture)}/devserver/idechannel/{Uri.EscapeDataString(ideChannel)}";

		using var httpClient = new HttpClient
		{
			Timeout = TimeSpan.FromSeconds(10),
		};

		try
		{
			using var response = await httpClient.PostAsync(url, content: null);
			return response.IsSuccessStatusCode;
		}
		catch
		{
			return false;
		}
	}

	/// <summary>
	/// Adapts <see cref="AmbientRegistry"/> to <see cref="IDevServerLookup"/>.
	/// </summary>
	private sealed class AmbientRegistryLookup : IDevServerLookup
	{
		private readonly AmbientRegistry _registry = new(Microsoft.Extensions.Logging.Abstractions.NullLogger.Instance);

		public (int ProcessId, int Port, string? SolutionPath, int ParentProcessId)? FindBySolution(string solution)
		{
			var existing = _registry.GetActiveDevServerForPath(solution);
			return existing is not null
				? (existing.ProcessId, existing.Port, existing.SolutionPath, existing.ParentProcessId)
				: null;
		}

		public (int ProcessId, int Port, string? SolutionPath, int ParentProcessId)? FindByPort(int port)
		{
			var existing = _registry.GetActiveDevServerForPort(port);
			return existing is not null
				? (existing.ProcessId, existing.Port, existing.SolutionPath, existing.ParentProcessId)
				: null;
		}
	}
}
