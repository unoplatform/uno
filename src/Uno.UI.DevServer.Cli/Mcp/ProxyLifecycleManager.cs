using System.Diagnostics;
using System.Text.Json;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using ModelContextProtocol.Protocol;
using ModelContextProtocol.Server;
using Uno.UI.DevServer.Cli.Helpers;

namespace Uno.UI.DevServer.Cli.Mcp;

/// <summary>
/// Top-level orchestrator for the MCP stdio-to-HTTP bridge lifecycle. Manages root initialization,
/// DevServer startup, cache priming, and event wiring between the other MCP components.
/// </summary>
/// <seealso cref="MonitorDecisions"/>
/// <seealso href="../../../specs/001-fast-devserver-startup/spec-appendix-d-mcp-improvements.md"/>
internal class ProxyLifecycleManager
{
	private readonly ILogger<ProxyLifecycleManager> _logger;
	private readonly DevServerMonitor _devServerMonitor;
	private readonly McpUpstreamClient _mcpUpstreamClient;
	private readonly HealthService _healthService;
	private readonly ToolListManager _toolListManager;
	private readonly McpStdioServer _mcpStdioServer;
	private readonly WorkspaceResolver _workspaceResolver;
	private readonly ISolutionFileFinder _solutionFileFinder;
	internal static readonly Tool SelectSolutionTool = new()
	{
		Name = "uno_app_select_solution",
		Description =
			"Selects the Uno solution the DevServer serves for this session and (re)starts the DevServer for it. "
			+ "Accepts the absolute local path of any existing .sln or .slnx whose nearest global.json declares the Uno SDK, "
			+ "inside or outside the current workspace; uno_health lists the discovered candidateSolutions as suggestions. "
			+ "The selection stays in place until another one is made. Use it when uno_health reports WorkspaceAmbiguous or to change solutions. "
			+ "Pass forceRestart=true to force a restart even when the same solution is already selected.",
		InputSchema = JsonSerializer.Deserialize<JsonElement>(
			"""{"type":"object","required":["solutionPath"],"properties":{"solutionPath":{"type":"string","description":"Absolute path to the .sln or .slnx file to use for this session."},"forceRestart":{"type":"boolean","description":"When true, forces a full DevServer restart even if the solution is already selected. Useful after external changes such as editing global.json or running dotnet restore."}}}"""),
		Annotations = new() { Title = "Select Solution", IdempotentHint = false, ReadOnlyHint = false, OpenWorldHint = false },
	};

	private bool _waitForTools;
	private bool _forceRootsFallback;
	private string? _solutionDirectory;
	private readonly MonitorDecisions.StartOnceGuard _devServerStartGuard = new();

	// ┌──────────────────────────────────────────────────────────────────┐
	// │              Observational Connection State Machine              │
	// │                                                                  │
	// │  Initializing                                                    │
	// │       │                                                          │
	// │       │ StartDevServerMonitor()                                  │
	// │       v                                                          │
	// │  Discovering ───[SDK/host resolved]───> Launching                │
	// │       │                                      │                   │
	// │       │ [resolution failed]                  │ [process ready]   │
	// │       v                                      v                   │
	// │  Degraded <──[max retries]──           Connecting                │
	// │       ^                        │             │                   │
	// │       │                        │             │ [toolListChanged] │
	// │       │                        │             v                   │
	// │       │                        └──────  Connected                │
	// │       │                                      │                   │
	// │       │                                      │ [ServerCrashed]   │
	// │       │                                      v                   │
	// │       └──[max reconnections]──         Reconnecting              │
	// │                                           │                      │
	// │                                           │ [retry]              │
	// │                                           v                      │
	// │                                       Discovering (cycle)        │
	// │                                                                  │
	// │  Any state ──[clean shutdown]──> Shutdown                        │
	// └──────────────────────────────────────────────────────────────────┘
	//
	// This state machine does NOT drive behavior — it observes the state
	// resulting from DevServerMonitor events and McpUpstreamClient callbacks.
	// Consumers: HealthService (diagnostics), McpStdioServer (error messages).
	//
	// Two separate counters:
	//   - DevServerMonitor: retry counter for initial startup failures
	//   - _reconnectionAttempts: crash→restart cycles (reset on Connected)

	private ConnectionState _connectionState = ConnectionState.Initializing;
	private int _reconnectionAttempts;
	private const int MaxReconnectionAttempts = 3;
	// Linux errno values .NET passes through as an IOException's HResult (Interop.ErrorInfo.RawErrno).
	private const int ENOSPC = 28;
	private const int EMFILE = 24;
	private string? _currentDirectory;
	private WorkspaceResolution? _workspaceResolution;
	private int _devServerPort;
	private List<string> _forwardedArgs = [];
	private string[] _roots = [];
	private FileSystemWatcher? _workspaceMutationWatcher;
	private string? _workspaceMutationWatcherRoot;
	// The root the watcher was turned off for: the user's home or a filesystem root, or a tree that ran out of
	// file watches. It stays off for that root for the rest of the session, since watching it again would hit the
	// same limit; another root is still watched. Guarded by _workspaceMutationWatcherGate.
	private string? _workspaceMutationWatcherDisabledRoot;
	private readonly string? _userProfile;
	private CancellationTokenSource? _workspaceMutationDebounceCts;
	// Tracks whether any relevant filesystem mutation happened since the
	// last resolved snapshot.
	private int _workspaceMutationGeneration;
	// Marks which mutation generation produced the currently cached
	// workspace resolution.
	private int _workspaceResolutionGeneration;
	private readonly SemaphoreSlim _workspaceTransitionGate = new(1, 1);
	private readonly object _workspaceMutationWatcherGate = new();
	private readonly Func<string, FileSystemWatcher> _workspaceMutationWatcherFactory;

	private void LogTimeline(string stage, long elapsedMilliseconds, string details)
	{
		_logger.LogDebug("TIMELINE|proxy-lifecycle|{Stage}|{ElapsedMs}|{Details}", stage, elapsedMilliseconds, details);
	}

	private void UpdateHealthSelectionSnapshot(WorkspaceResolution? workspaceResolution)
	{
		if (workspaceResolution is null)
		{
			_healthService.CurrentSelection = null;
			return;
		}

		_healthService.CurrentSelection = new WorkspaceSelectionSnapshot
		{
			EffectiveWorkspaceDirectory = workspaceResolution.EffectiveWorkspaceDirectory,
			SelectedSolutionPath = workspaceResolution.SelectedSolutionPath,
			ResolutionKind = workspaceResolution.ResolutionKind,
			SelectionSource = workspaceResolution.SelectionSource,
			IsExplicitSolutionSelection = workspaceResolution.IsExplicitSolutionSelection,
			CandidateSolutions = workspaceResolution.CandidateSolutions.Count > 0
				? workspaceResolution.CandidateSolutions
				: null,
		};
	}

	public ProxyLifecycleManager(
		ILogger<ProxyLifecycleManager> logger,
		DevServerMonitor devServerMonitor,
		McpUpstreamClient mcpUpstreamClient,
		HealthService healthService,
		ToolListManager toolListManager,
		McpStdioServer mcpStdioServer,
		WorkspaceResolver workspaceResolver,
		ISolutionFileFinder? solutionFileFinder = null,
		Func<string, FileSystemWatcher>? workspaceMutationWatcherFactory = null,
		string? userProfile = null)
	{
		_logger = logger;
		_devServerMonitor = devServerMonitor;
		_mcpUpstreamClient = mcpUpstreamClient;
		_healthService = healthService;
		_toolListManager = toolListManager;
		_mcpStdioServer = mcpStdioServer;
		_workspaceResolver = workspaceResolver;
		_solutionFileFinder = solutionFileFinder ?? new FileSystemSolutionFileFinder();
		_workspaceMutationWatcherFactory = workspaceMutationWatcherFactory ?? (root => new FileSystemWatcher(root));
		_userProfile = userProfile ?? Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
	}

	internal ConnectionState ConnectionState => _connectionState;

	private void SetConnectionState(ConnectionState newState)
	{
		var oldState = _connectionState;
		_connectionState = newState;
		_healthService.ConnectionState = newState;
		_logger.LogInformation("Connection state: {OldState} -> {NewState}", oldState, newState);
	}

	public async Task<int> RunAsync(
		string currentDirectory,
		WorkspaceResolution workspaceResolution,
		int port,
		List<string> forwardedArgs,
		bool waitForTools,
		bool forceRootsFallback,
		bool forceGenerateToolCache,
		string? solutionDirectory,
		CancellationToken ct)
	{
		_waitForTools = waitForTools;
		_forceRootsFallback = forceRootsFallback;
		_healthService.ForceRootsFallback = forceRootsFallback;
		_currentDirectory = currentDirectory;
		_workspaceResolution = workspaceResolution;
		UpdateHealthSelectionSnapshot(workspaceResolution);
		_workspaceResolutionGeneration = Volatile.Read(ref _workspaceMutationGeneration);
		_devServerPort = port;
		_forwardedArgs = forwardedArgs;
		_solutionDirectory = NormalizeSolutionDirectory(solutionDirectory);
		StartWorkspaceMutationWatcher();

		EnsureDevServerStartedFromSolutionDirectory();

		try
		{
			var exitCode = await StartMcpStdIoProxyAsync(ct);
			return exitCode;
		}
		catch (Exception ex)
		{
			_logger.LogError(ex, "Stdio server error: {Message}", ex.Message);
			return 1;
		}
	}

	[System.ComponentModel.Description("This tool MUST be called before other uno app tools to initialize properly")]
	private async Task SetRoots(
		[System.ComponentModel.Description("Fully qualified root folder path for the workspace")]
		string[] roots
	)
	{
		var normalizedRoots = roots ?? Array.Empty<string>();
		_logger.LogTrace("SetRoots invoked with {Count} roots: {Roots}", normalizedRoots.Length,
			string.Join(", ", normalizedRoots));
		_roots = normalizedRoots;
		_healthService.RootsProvided = normalizedRoots.Length > 0;

		await ProcessRoots();
	}

	/// <param name="suggestionsRoot">
	/// The folder candidate solutions are suggested from, and the selection's requested directory; by default the
	/// current workspace's. uno_app_initialize passes its workspaceDirectory: it selects before applying the roots,
	/// which the explicit selection then makes ignored.
	/// </param>
	internal async Task<SelectSolutionResult> SelectSolutionAsync(
		string solutionPath,
		bool forceRestart = false,
		string? suggestionsRoot = null,
		CancellationToken ct = default)
	{
		var selectionStopwatch = Stopwatch.StartNew();

		if (string.IsNullOrWhiteSpace(solutionPath) || !Path.IsPathRooted(solutionPath))
		{
			return RejectPath(
				solutionPath,
				"The solutionPath argument must be an absolute path to a .sln or .slnx file.",
				"The requested solution path is invalid.");
		}

		string normalizedSolutionPath;
		try
		{
			normalizedSolutionPath = Path.GetFullPath(solutionPath);
		}
		catch (Exception)
		{
			return RejectPath(
				solutionPath,
				"The solutionPath argument must be a valid absolute path to a .sln or .slnx file.",
				"The requested solution path could not be normalized.");
		}

		var pathProblem = SolutionPathRules.Check(normalizedSolutionPath);
		if (pathProblem == SolutionPathRules.Problem.NotFound)
		{
			return CreateRejectedSelectionResult(
				normalizedSolutionPath,
				"Solution file not found.",
				[DiscoveryIssueMapper.MapUnresolvedSelection(normalizedSolutionPath, selectionIsKept: false)]);
		}

		if (pathProblem != SolutionPathRules.Problem.None)
		{
			return pathProblem == SolutionPathRules.Problem.NotLocal
				? RejectPath(
					normalizedSolutionPath,
					"The solutionPath argument must be a local path; network (UNC) and device paths are refused.",
					"The requested solution is on a network share or device path, which the DevServer does not open.")
				: RejectPath(
					normalizedSolutionPath,
					"The solutionPath argument must point to a .sln or .slnx file.",
					"The requested path is not a solution file.");
		}

		var solutionDirectory = Path.GetDirectoryName(normalizedSolutionPath) ?? normalizedSolutionPath;
		var observationRoot =
			suggestionsRoot
				?? (_workspaceResolution is { } current && GetSelectedSolution(current) is not null
					? current.RequestedWorkingDirectory
					: GetWorkspaceObservationRoot())
				?? _solutionDirectory
				?? _currentDirectory
				?? solutionDirectory;

		var suggestedSolutions = GetCandidateSolutionsForSelection(observationRoot);
		LogTimeline(
			"select-solution.scan-candidates.complete",
			selectionStopwatch.ElapsedMilliseconds,
			$"root={observationRoot};count={suggestedSolutions.Count}");

		var nextResolution = await _workspaceResolver.ResolveSolutionAsync(
			observationRoot,
			normalizedSolutionPath,
			suggestedSolutions);
		LogTimeline(
			"select-solution.resolve-workspace.complete",
			selectionStopwatch.ElapsedMilliseconds,
			$"kind={nextResolution.ResolutionKind};workspace={nextResolution.EffectiveWorkspaceDirectory}");
		if (!nextResolution.IsResolved)
		{
			return CreateRejectedSelectionResult(
				normalizedSolutionPath,
				"The DevServer cannot start for this solution: no global.json declaring an Uno SDK applies to it.",
				[DiscoveryIssueMapper.MapUnresolvedSelection(normalizedSolutionPath, selectionIsKept: false)]);
		}

		var previousResolution = _workspaceResolution;
		var transitionAction =
			await ApplyWorkspaceResolutionAsync(nextResolution, WorkspaceTransitionTrigger.UserSelection, forceRestart, ct);
		var selectedResolution = _workspaceResolution ?? nextResolution;
		LogTimeline(
			"select-solution.apply-transition.complete",
			selectionStopwatch.ElapsedMilliseconds,
			$"action={transitionAction};workspace={selectedResolution.EffectiveWorkspaceDirectory}");

		return new SelectSolutionResult
		{
			Status = DetermineSelectionStatus(previousResolution, selectedResolution, transitionAction),
			SelectedSolutionPath = selectedResolution.SelectedSolutionPath ?? normalizedSolutionPath,
			EffectiveWorkspaceDirectory = selectedResolution.EffectiveWorkspaceDirectory,
			DevServerAction = transitionAction.ToSelectionAction(),
			Message = BuildSelectionMessage(selectedResolution, transitionAction),
		};
	}

	private static SelectSolutionResult RejectPath(string? solutionPath, string message, string issueMessage)
		=> CreateRejectedSelectionResult(
			solutionPath,
			message,
			[
				new ValidationIssue
				{
					Code = IssueCode.WorkspaceNotResolved,
					Severity = ValidationSeverity.Warning,
					Message = issueMessage,
					Remediation = "Provide the absolute path to the intended .sln or .slnx file; uno_health lists discovered candidateSolutions as suggestions.",
				},
			]);

	private async Task<CallToolResult> SelectSolution(string solutionPath, bool forceRestart, string? suggestionsRoot)
	{
		var result = await SelectSolutionAsync(solutionPath, forceRestart, suggestionsRoot);
		var json = JsonSerializer.Serialize(result, McpJsonUtilities.DefaultOptions);
		return new CallToolResult
		{
			Content = [new TextContentBlock() { Text = json }],
			IsError = string.Equals(result.Status, "rejected", StringComparison.Ordinal),
		};
	}

	/// <summary>
	/// Processes MCP client roots to resolve the workspace directory.
	/// </summary>
	/// <remarks>
	/// <code>
	/// ProcessRoots()
	///   │
	///   ├─ roots empty AND forceRootsFallback?
	///   │   └─ YES → defer startup, wait for uno_app_initialize call
	///   │
	///   ├─ for each root: GetRootPath(rootUri) → rootPath
	///   │   └─ null (not local or unresolvable) → log warning, try the next root
	///   │
	///   ├─ ResolveAsync(rootPath)
	///   │   ├─ Found Uno solution → IsResolved=true → ApplyTransition (Start before a DevServer runs;
	///   │   │     Ignore once one runs or a solution was selected explicitly)
	///   │   └─ No Uno solution found → IsResolved=false
	///   │       └─ Directory.Exists(rootPath)?
	///   │           ├─ YES → accept as workspace root, start monitoring
	///   │           │         (watcher will detect solutions as they appear)
	///   │           └─ NO  → log warning, done
	///   │
	///   └─ Health reports effectiveWorkspaceDirectory + candidateSolutions
	/// </code>
	/// </remarks>
	private async Task ProcessRoots()
	{
		var processRootsStopwatch = Stopwatch.StartNew();
		_logger.LogTrace("Processing MCP Client Roots: {Roots}", string.Join(", ", _roots));

		// The StartOnceGuard inside StartDevServerMonitor() prevents concurrent starts. Whether the roots may change
		// anything is decided under the transition gate by WorkspaceTransitionDecisions (Ignore once a DevServer runs
		// or a solution was selected explicitly).

		// The first root that resolves to a local path wins; a refused or unresolvable one falls through to the next.
		foreach (var rootUri in _roots)
		{
			// GetRootPath logs why it returns null.
			if (GetRootPath(rootUri) is not { Length: > 0 } rootPath)
			{
				continue;
			}

			var rootWorkspaceResolution = (await _workspaceResolver.ResolveAsync(rootPath)) with
			{
				SelectionSource = WorkspaceSelectionSource.RootsConfirmed,
			};

			// Always accept a valid directory as the workspace root, even when no
			// Uno solution is found yet (empty project, new workspace, non-Uno project).
			// The file watcher will pick up solutions as they appear.
			if (!rootWorkspaceResolution.IsResolved && Directory.Exists(rootPath))
			{
				rootWorkspaceResolution = rootWorkspaceResolution with
				{
					RequestedWorkingDirectory = rootPath,
					EffectiveWorkspaceDirectory = rootPath,
				};
				_logger.LogInformation(
					"No Uno workspace found at '{RootPath}'; accepting as workspace root for monitoring", rootPath);
			}
			LogTimeline(
				"set-roots.resolve-workspace.complete",
				processRootsStopwatch.ElapsedMilliseconds,
				$"root={rootPath};kind={rootWorkspaceResolution.ResolutionKind};workspace={rootWorkspaceResolution.EffectiveWorkspaceDirectory}");
			_logger.LogTrace("Resolved MCP root '{RootUri}' into path '{RootPath}'", rootUri, rootPath);
			await ApplyWorkspaceResolutionAsync(rootWorkspaceResolution, WorkspaceTransitionTrigger.McpRoots);
			LogTimeline(
				"set-roots.apply-transition.complete",
				processRootsStopwatch.ElapsedMilliseconds,
				$"workspace={rootWorkspaceResolution.EffectiveWorkspaceDirectory}");
			return;
		}

		if (_roots.Length == 0 && _forceRootsFallback)
		{
			_logger.LogWarning(
				"No roots provided via uno_app_initialize; DevServer startup is deferred until roots are set");
		}
	}

	internal async Task ReevaluateWorkspaceAsync(WorkspaceTransitionTrigger trigger, CancellationToken ct = default)
	{
		var workspaceRoot = GetWorkspaceObservationRoot();

		if (string.IsNullOrWhiteSpace(workspaceRoot))
		{
			_logger.LogDebug("Skipping workspace reevaluation because no workspace root is available");
			return;
		}

		var nextResolution = GetSelectedSolution(_workspaceResolution) is { } selectedSolution
			? await ReevaluateSelectedSolutionAsync(selectedSolution)
			: await _workspaceResolver.ResolveAsync(workspaceRoot);
		await ApplyWorkspaceResolutionAsync(nextResolution, trigger, ct: ct);
	}

	/// <summary>
	/// The explicitly selected solution of <paramref name="resolution"/> (see
	/// <see cref="WorkspaceResolution.IsExplicitSolutionSelection"/>), or <see langword="null"/>.
	/// </summary>
	private static string? GetSelectedSolution(WorkspaceResolution? resolution)
		=> resolution is { IsExplicitSolutionSelection: true, SelectedSolutionPath: { Length: > 0 } selectedSolution }
			? selectedSolution
			: null;

	private async Task<WorkspaceResolution> ReevaluateSelectedSolutionAsync(string selectedSolution)
	{
		// The suggestions keep coming from where the session was when the solution was selected.
		var suggestionsRoot = _workspaceResolution?.RequestedWorkingDirectory ?? Path.GetDirectoryName(selectedSolution) ?? selectedSolution;
		var nextResolution = await _workspaceResolver.ResolveSolutionAsync(suggestionsRoot, selectedSolution);
		if (nextResolution.IsResolved)
		{
			return nextResolution;
		}

		// Unresolved but still selected (the resolver keeps the path): the session degrades, and starts again on this
		// solution once it is back.
		if (_workspaceResolution?.IsResolved == true)
		{
			_logger.LogWarning(
				"The selected solution {Solution} no longer resolves (deleted, or its global.json no longer declares an Uno SDK); its DevServer is stopped until it does.",
				selectedSolution);
		}

		return nextResolution;
	}

	/// <summary>
	/// Where to watch a selected solution: its workspace while it resolves; otherwise the folder of the nearest
	/// global.json above it (whose Uno SDK may come back), or the nearest folder that still exists (the solution's own
	/// folder may be gone, e.g. during a branch switch), so restoring it is seen and restarts the session.
	/// </summary>
	private static string GetSelectedSolutionObservationRoot(WorkspaceResolution? resolution, string selectedSolution)
	{
		if (resolution?.EffectiveWorkspaceDirectory is { Length: > 0 } workspaceDirectory)
		{
			return workspaceDirectory;
		}

		var solutionDirectory = Path.GetDirectoryName(selectedSolution) ?? selectedSolution;
		if (GlobalJsonLocator.FindGlobalJson(solutionDirectory) is { } globalJsonPath
			&& Path.GetDirectoryName(globalJsonPath) is { } globalJsonDirectory)
		{
			return globalJsonDirectory;
		}

		var directory = solutionDirectory;
		while (!Directory.Exists(directory) && Path.GetDirectoryName(directory) is { } parent)
		{
			directory = parent;
		}

		return directory;
	}

	internal async Task<WorkspaceTransitionAction> ApplyWorkspaceResolutionAsync(WorkspaceResolution nextResolution,
		WorkspaceTransitionTrigger trigger, bool forceRestart = false, CancellationToken ct = default)
	{
		var transitionStopwatch = Stopwatch.StartNew();
		await _workspaceTransitionGate.WaitAsync(ct);
		try
		{
			var transitionAction = WorkspaceTransitionDecisions.DetermineAction(
				_workspaceResolution,
				nextResolution,
				trigger,
				_healthService.DevServerStarted);

			// When forceRestart is requested and the normal transition was a no-op (Refresh),
			// escalate to a full Restart so the DevServer host is recycled.
			if (forceRestart && transitionAction == WorkspaceTransitionAction.Refresh && _healthService.DevServerStarted)
			{
				_logger.LogInformation("Force-restart requested for workspace {Workspace}; restarting DevServer",
					nextResolution.EffectiveWorkspaceDirectory);
				transitionAction = WorkspaceTransitionAction.Restart;
			}

			switch (transitionAction)
			{
				case WorkspaceTransitionAction.Refresh:
					_logger.LogTrace(
						"{Trigger} confirmed existing workspace {Workspace}",
						trigger,
						_workspaceResolution?.EffectiveWorkspaceDirectory);
					_workspaceResolution = nextResolution;
					UpdateHealthSelectionSnapshot(nextResolution);
					_workspaceResolutionGeneration = Volatile.Read(ref _workspaceMutationGeneration);
					await EnsureWorkspaceMutationWatcherMatchesCurrentRootAsync();
					LogTimeline("transition.complete", transitionStopwatch.ElapsedMilliseconds,
						$"trigger={trigger};action={transitionAction};workspace={nextResolution.EffectiveWorkspaceDirectory}");
					return transitionAction;

				case WorkspaceTransitionAction.Start:
					_workspaceResolution = nextResolution;
					UpdateHealthSelectionSnapshot(nextResolution);
					_workspaceResolutionGeneration = Volatile.Read(ref _workspaceMutationGeneration);
					await EnsureWorkspaceMutationWatcherMatchesCurrentRootAsync();
					StartDevServerMonitor(nextResolution.EffectiveWorkspaceDirectory);
					LogTimeline("transition.complete", transitionStopwatch.ElapsedMilliseconds,
						$"trigger={trigger};action={transitionAction};workspace={nextResolution.EffectiveWorkspaceDirectory}");
					return transitionAction;

				case WorkspaceTransitionAction.Stop:
					_logger.LogInformation(
						"{Trigger} invalidated the current workspace {Workspace}; stopping the active DevServer session",
						trigger,
						_workspaceResolution?.EffectiveWorkspaceDirectory);
					await StopCurrentWorkspaceAsync();
					_workspaceResolution = nextResolution;
					UpdateHealthSelectionSnapshot(nextResolution);
					_workspaceResolutionGeneration = Volatile.Read(ref _workspaceMutationGeneration);
					await EnsureWorkspaceMutationWatcherMatchesCurrentRootAsync();
					SetConnectionState(ConnectionState.Degraded);
					LogTimeline("transition.complete", transitionStopwatch.ElapsedMilliseconds,
						$"trigger={trigger};action={transitionAction};workspace={nextResolution.EffectiveWorkspaceDirectory}");
					return transitionAction;

				case WorkspaceTransitionAction.Restart:
					_logger.LogInformation(
						"{Trigger} selected a new workspace {Workspace}; restarting the DevServer session",
						trigger,
						nextResolution.EffectiveWorkspaceDirectory);
					await StopCurrentWorkspaceAsync();
					_workspaceResolution = nextResolution;
					UpdateHealthSelectionSnapshot(nextResolution);
					_workspaceResolutionGeneration = Volatile.Read(ref _workspaceMutationGeneration);
					await EnsureWorkspaceMutationWatcherMatchesCurrentRootAsync();
					StartDevServerMonitor(nextResolution.EffectiveWorkspaceDirectory);
					LogTimeline("transition.complete", transitionStopwatch.ElapsedMilliseconds,
						$"trigger={trigger};action={transitionAction};workspace={nextResolution.EffectiveWorkspaceDirectory}");
					return transitionAction;

				case WorkspaceTransitionAction.Ignore:
					// DetermineAction only ignores a trigger while a resolution is kept.
					var keptResolution = _workspaceResolution!;
					_logger.LogInformation(
						"Ignoring {Trigger} ({IncomingWorkspace}, {ResolutionKind}): roots never replace an explicitly selected solution or a workspace whose DevServer runs or failed; keeping {CurrentWorkspace}. Use uno_app_select_solution to change it.",
						trigger,
						nextResolution.EffectiveWorkspaceDirectory ?? nextResolution.RequestedWorkingDirectory,
						nextResolution.ResolutionKind,
						keptResolution.EffectiveWorkspaceDirectory ?? keptResolution.SelectedSolutionPath);
					LogTimeline("transition.complete", transitionStopwatch.ElapsedMilliseconds,
						$"trigger={trigger};action={transitionAction};workspace={keptResolution.EffectiveWorkspaceDirectory}");
					return transitionAction;

				case WorkspaceTransitionAction.Diagnose:
					_logger.LogWarning(
						"{Trigger} did not resolve to a valid Uno workspace ({ResolutionKind}); staying in diagnostic mode for this session",
						trigger,
						nextResolution.ResolutionKind);
					_workspaceResolution = nextResolution;
					UpdateHealthSelectionSnapshot(nextResolution);
					_workspaceResolutionGeneration = Volatile.Read(ref _workspaceMutationGeneration);
					await EnsureWorkspaceMutationWatcherMatchesCurrentRootAsync();

					SetConnectionState(ConnectionState.Degraded);
					LogTimeline("transition.complete", transitionStopwatch.ElapsedMilliseconds,
						$"trigger={trigger};action={transitionAction};workspace={nextResolution.EffectiveWorkspaceDirectory}");
					return transitionAction;

				default:
					_logger.LogWarning("Unexpected workspace transition action {Action} for trigger {Trigger}",
						transitionAction, trigger);
					SetConnectionState(ConnectionState.Degraded);
					LogTimeline("transition.complete", transitionStopwatch.ElapsedMilliseconds,
						$"trigger={trigger};action={transitionAction};workspace={nextResolution.EffectiveWorkspaceDirectory}");
					return transitionAction;
			}
		}
		finally
		{
			_workspaceTransitionGate.Release();
		}
	}

	private bool IsNewWorkspaceDirectory(FileSystemEventArgs args)
		=> args.ChangeType is WatcherChangeTypes.Created or WatcherChangeTypes.Renamed
			&& IsSearchableNewDirectory(args.FullPath, _workspaceMutationWatcherRoot);

	/// <summary>
	/// A new folder may already hold its solution or global.json: on Linux the watcher only covers it once the
	/// folder's creation was processed, so files written right away raise no event. It is rescanned instead.
	/// </summary>
	internal static bool IsSearchableNewDirectory(string? path, string? watcherRoot)
	{
		if (string.IsNullOrWhiteSpace(path)
			|| string.IsNullOrWhiteSpace(watcherRoot)
			|| !Directory.Exists(path))
		{
			return false;
		}

		var segments = Path.GetRelativePath(watcherRoot, path)
			.Split([Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar], StringSplitOptions.RemoveEmptyEntries);

		return segments.Length is > 0 and <= 4
			&& segments[0] != ".."
			&& !segments.Any(SolutionFileFinder.IsSkippedDirectoryName);
	}

	internal static bool IsWorkspaceMutationPath(string? path)
	{
		if (string.IsNullOrWhiteSpace(path))
		{
			return false;
		}

		var fileName = Path.GetFileName(path);
		return string.Equals(fileName, "global.json", StringComparison.OrdinalIgnoreCase)
			|| string.Equals(fileName, "project.assets.json", StringComparison.OrdinalIgnoreCase)
			|| SolutionFileFinder.IsSolutionFile(path);
	}

	private string? GetRootPath(string rootUri)
	{
		_logger.LogTrace("Attempting to resolve root URI '{RootUri}' using current directory '{CurrentDirectory}'",
			rootUri, _currentDirectory);

		// Path.GetFullPath throws on NUL: such a root is unresolvable, not a failure of the whole roots update.
		if (rootUri.Contains('\0'))
		{
			_logger.LogWarning("Unable to resolve MCP root path from a URI containing a NUL character");
			return null;
		}

		if (ResolveFullPath() is not { } rootPath)
		{
			_logger.LogWarning("Unable to resolve MCP root path from '{RootUri}'", rootUri);
			return null;
		}

		if (!LocalPathGuard.IsLocalPath(rootPath))
		{
			_logger.LogWarning(
				"Ignoring MCP root '{RootUri}': the DevServer only opens a local path, not a network share or device path",
				rootUri);
			return null;
		}

		return rootPath;

		string? ResolveFullPath()
		{
			if (Uri.TryCreate(rootUri, UriKind.Absolute, out var absoluteUri) && absoluteUri.IsFile)
			{
				return Path.GetFullPath(NormalizeLocalFilePath(absoluteUri.LocalPath));
			}

			if (Path.IsPathRooted(rootUri))
			{
				return Path.GetFullPath(rootUri);
			}

			return string.IsNullOrWhiteSpace(_currentDirectory)
				? null
				: Path.GetFullPath(rootUri, _currentDirectory);
		}
	}

	private static string NormalizeLocalFilePath(string localPath)
	{
		if (!OperatingSystem.IsWindows())
		{
			return localPath;
		}

		// Windows file URIs (file:///c:/...) can include a leading slash in LocalPath ("/c:/...")
		// which later causes Path.GetFullPath to produce invalid "c:\c:\" style paths. Only strip
		// the leading slash when it matches the drive letter pattern `/X:/` to avoid altering other
		// path formats unnecessarily.
		if (localPath is ['/', _, _, ..]
			&& char.IsLetter(localPath[1])
			&& localPath[2] == ':')
		{
			return localPath[1..];
		}

		return localPath;
	}

	internal void EnsureDevServerStartedFromSolutionDirectory()
	{
		// An explicitly selected solution (e.g. --solution) does not wait for roots: they could not change it anyway.
		if (_forceRootsFallback && GetSelectedSolution(_workspaceResolution) is null)
		{
			_logger.LogTrace("Roots fallback is enabled; skipping initial DevServer start (waiting for roots)");
			return;
		}

		_logger.LogTrace(
			"EnsureDevServerStartedFromSolutionDirectory (solutionDir: {SolutionDir}, currentDir: {CurrentDir})",
			_solutionDirectory,
			_currentDirectory);

		if (_workspaceResolution?.IsResolved != true)
		{
			_logger.LogWarning(
				"Workspace resolution failed for {Directory}; DevServer startup is skipped and health remains immediately available for diagnostics",
				_currentDirectory);
			SetConnectionState(ConnectionState.Degraded);
			return;
		}

		if (!string.IsNullOrWhiteSpace(_solutionDirectory))
		{
			StartDevServerMonitor(_solutionDirectory);
			return;
		}

		_logger.LogTrace("No explicit solution directory; using resolved workspace {Directory}",
			_workspaceResolution.EffectiveWorkspaceDirectory);
		StartDevServerMonitor(_workspaceResolution.EffectiveWorkspaceDirectory);
	}

	private void StartDevServerMonitor(string? directory)
	{
		var startMonitorStopwatch = Stopwatch.StartNew();
		if (!_devServerStartGuard.TryStart())
		{
			_logger.LogTrace("StartDevServerMonitor called but monitor already running");
			LogTimeline("start-monitor.skipped-already-running", startMonitorStopwatch.ElapsedMilliseconds,
				directory ?? "<null>");
			return;
		}

		var normalized = NormalizeSolutionDirectory(directory);
		if (string.IsNullOrWhiteSpace(normalized))
		{
			_logger.LogWarning(
				"Unable to start DevServer monitor because the solution directory '{Directory}' is invalid", directory);
			_devServerStartGuard.Reset();
			LogTimeline("start-monitor.rejected-invalid-directory", startMonitorStopwatch.ElapsedMilliseconds,
				directory ?? "<null>");
			return;
		}

		_logger.LogTrace("Starting DevServer monitor using solution directory {Directory}", normalized);
		try
		{
			_devServerMonitor.StartMonitoring(normalized, _devServerPort, _forwardedArgs, _workspaceResolution);
			_healthService.DevServerStarted = true;
			SetConnectionState(ConnectionState.Discovering);
			_logger.LogTrace("DevServer monitor started for {Directory} (port: {Port}, forwardedArgs: {Args})",
				normalized, _devServerPort, string.Join(" ", _forwardedArgs));
			LogTimeline("start-monitor.dispatched", startMonitorStopwatch.ElapsedMilliseconds,
				$"directory={normalized};port={_devServerPort}");
		}
		catch (Exception ex)
		{
			_logger.LogWarning(ex, "Unable to start DevServer monitor for solution directory '{Directory}'",
				normalized);
			_devServerStartGuard.Reset();
			LogTimeline("start-monitor.failed", startMonitorStopwatch.ElapsedMilliseconds, normalized);
		}
	}

	private async Task StopCurrentWorkspaceAsync()
	{
		await _devServerMonitor.StopMonitoringAsync();
		// Reset the upstream connection before any asynchronous ServerCrashed events
		// can race with the new DevServer startup. This ensures the TCS is fresh when
		// the next ServerStarted event fires.
		await _mcpUpstreamClient.ResetConnectionAsync();
		_healthService.DevServerStarted = false;
		_devServerStartGuard.Reset();
	}

	internal void StartWorkspaceMutationWatcher()
	{
		lock (_workspaceMutationWatcherGate)
		{
			if (_workspaceMutationWatcher is not null)
			{
				return;
			}

			var workspaceRoot = GetWorkspaceObservationRoot();

			if (string.IsNullOrWhiteSpace(workspaceRoot) || !Directory.Exists(workspaceRoot))
			{
				_logger.LogTrace("Skipping workspace mutation watcher because {WorkspaceRoot} is not available",
					workspaceRoot);
				return;
			}

			if (PathComparison.PathsEqual(_workspaceMutationWatcherDisabledRoot, workspaceRoot))
			{
				return;
			}

			// A recursive watch of a home folder or a filesystem root covers every file the user has: on Linux that is
			// one inotify watch per folder, enough to exhaust the user's limit and keep a core busy.
			if (IsUnwatchableRoot(workspaceRoot, _userProfile))
			{
				_workspaceMutationWatcherDisabledRoot = workspaceRoot;
				_logger.LogWarning(
					"Not watching {WorkspaceRoot} for new solutions: it is the user's home folder or a filesystem root. Start the agent in the app's folder, or choose a solution with uno_app_select_solution.",
					workspaceRoot);
				return;
			}

			FileSystemWatcher? watcher = null;
			try
			{
				watcher = _workspaceMutationWatcherFactory(workspaceRoot);
				watcher.IncludeSubdirectories = true;
				// Increase from the 8 KB default to reduce InternalBufferOverflowException
				// frequency. The watcher monitors the entire workspace tree including
				// build outputs and NuGet restores which generate high event volumes.
				watcher.InternalBufferSize = 64 * 1024;
				watcher.NotifyFilter = NotifyFilters.FileName
					| NotifyFilters.DirectoryName
					| NotifyFilters.LastWrite
					| NotifyFilters.CreationTime;

				watcher.Created += OnWorkspaceMutation;
				watcher.Changed += OnWorkspaceMutation;
				watcher.Deleted += OnWorkspaceMutation;
				watcher.Renamed += OnWorkspaceMutation;
				watcher.Error += OnWorkspaceMutationWatcherError;

				// EnableRaisingEvents can block indefinitely on certain filesystem
				// types (e.g. NTFS mounted via drvfs/9p in WSL). Use a bounded
				// timeout so the MCP proxy startup is not blocked forever.
				var enableTask = Task.Run(() => watcher.EnableRaisingEvents = true);
				if (!enableTask.Wait(TimeSpan.FromSeconds(10)))
				{
					_logger.LogWarning(
						"FileSystemWatcher.EnableRaisingEvents timed out for {WorkspaceRoot}; workspace mutations will not be monitored",
						workspaceRoot);
					throw new TimeoutException($"FileSystemWatcher timed out for {workspaceRoot}");
				}

				_workspaceMutationWatcher = watcher;
				_workspaceMutationWatcherRoot = workspaceRoot;

				_logger.LogTrace("Started workspace mutation watcher for {WorkspaceRoot}", workspaceRoot);
			}
			catch (Exception ex)
			{
				if (watcher is not null)
				{
					try
					{
						watcher.Created -= OnWorkspaceMutation;
						watcher.Changed -= OnWorkspaceMutation;
						watcher.Deleted -= OnWorkspaceMutation;
						watcher.Renamed -= OnWorkspaceMutation;
						watcher.Error -= OnWorkspaceMutationWatcherError;
						watcher.Dispose();
					}
					catch
					{
						// Best-effort cleanup for partially initialized watcher instances.
					}
				}

				_workspaceMutationWatcher = null;
				_workspaceMutationWatcherRoot = null;
				if (IsWatchLimitError(ex))
				{
					// Out of watches while starting: retrying this root would walk into the same limit.
					_workspaceMutationWatcherDisabledRoot = workspaceRoot;
				}

				_logger.LogWarning(ex, "Unable to start workspace mutation watcher for {WorkspaceRoot}", workspaceRoot);
			}
		}
	}

	/// <summary>
	/// <see langword="true"/> when the watcher failed because the system ran out of file watches: on Linux the
	/// inotify watch or instance limit (ENOSPC, EMFILE). .NET raises one such error per folder it could not watch,
	/// and restarting walks the whole tree again into the same limit, so the watcher is turned off instead.
	/// The message is a fallback in case the runtime stops passing the errno through as the HResult.
	/// </summary>
	internal static bool IsWatchLimitError(Exception? exception)
		=> exception is IOException io
			&& (io.HResult is ENOSPC or EMFILE || io.Message.Contains("inotify", StringComparison.OrdinalIgnoreCase));

	/// <summary>
	/// <see langword="true"/> for a root whose recursive watch would cover everything the user has: their home folder
	/// or a filesystem root (<c>/</c>, <c>C:\</c>).
	/// </summary>
	internal static bool IsUnwatchableRoot(string root, string? userProfile)
	{
		var fullRoot = Path.TrimEndingDirectorySeparator(Path.GetFullPath(root));
		if (string.IsNullOrEmpty(Path.GetDirectoryName(fullRoot)))
		{
			return true;
		}

		return !string.IsNullOrWhiteSpace(userProfile)
			&& PathComparison.PathsEqual(fullRoot, Path.TrimEndingDirectorySeparator(Path.GetFullPath(userProfile)));
	}

	private void DisableWorkspaceMutationWatcher(FileSystemWatcher? failedWatcher, Exception exception)
	{
		string? root;
		lock (_workspaceMutationWatcherGate)
		{
			// Only the first error of the current watcher counts: the rest were queued before it was stopped.
			if (_workspaceMutationWatcher is null
				|| (failedWatcher is not null && !ReferenceEquals(failedWatcher, _workspaceMutationWatcher))
				|| PathComparison.PathsEqual(_workspaceMutationWatcherDisabledRoot, _workspaceMutationWatcherRoot))
			{
				return;
			}

			root = _workspaceMutationWatcherRoot;
			_workspaceMutationWatcherDisabledRoot = root;
		}

		_logger.LogWarning(
			"Stopped watching {WorkspaceRoot} for new solutions: the system ran out of file watches ({Reason}). Start the agent in the app's folder, choose a solution with uno_app_select_solution, or raise fs.inotify.max_user_watches.",
			root,
			exception.Message);

		// Disposing releases every watch the tree took, so other programs can add theirs again. Off the watcher's
		// own event thread, which raised this error.
		_ = Task.Run(async () =>
		{
			try
			{
				await StopWorkspaceMutationWatcherAsync();
			}
			catch (Exception ex)
			{
				_logger.LogWarning(ex, "Unable to stop the workspace mutation watcher for {WorkspaceRoot}", root);
			}
		});
	}

	internal ValueTask StopWorkspaceMutationWatcherAsync()
	{
		var debounceCts = Interlocked.Exchange(ref _workspaceMutationDebounceCts, null);
		TryCancelAndDispose(debounceCts);

		FileSystemWatcher? watcherToDispose = null;
		lock (_workspaceMutationWatcherGate)
		{
			if (_workspaceMutationWatcher is null)
			{
				return ValueTask.CompletedTask;
			}

			_workspaceMutationWatcher.EnableRaisingEvents = false;
			_workspaceMutationWatcher.Created -= OnWorkspaceMutation;
			_workspaceMutationWatcher.Changed -= OnWorkspaceMutation;
			_workspaceMutationWatcher.Deleted -= OnWorkspaceMutation;
			_workspaceMutationWatcher.Renamed -= OnWorkspaceMutation;
			_workspaceMutationWatcher.Error -= OnWorkspaceMutationWatcherError;
			watcherToDispose = _workspaceMutationWatcher;
			_workspaceMutationWatcher = null;
			_workspaceMutationWatcherRoot = null;
		}

		watcherToDispose?.Dispose();
		return ValueTask.CompletedTask;
	}

	private void OnWorkspaceMutation(object sender, FileSystemEventArgs args)
	{
		if (args is RenamedEventArgs renamedArgs)
		{
			var oldPathRelevant = IsWorkspaceMutationPath(renamedArgs.OldFullPath);
			var newPathRelevant = IsWorkspaceMutationPath(renamedArgs.FullPath);

			if (!oldPathRelevant && !newPathRelevant && !IsNewWorkspaceDirectory(args))
			{
				return;
			}

			_logger.LogTrace(
				"Workspace rename mutation detected from {OldPath} to {NewPath} ({ChangeType})",
				renamedArgs.OldFullPath,
				renamedArgs.FullPath,
				renamedArgs.ChangeType);
		}
		else if (!IsWorkspaceMutationPath(args.FullPath) && !IsNewWorkspaceDirectory(args))
		{
			return;
		}
		else
		{
			_logger.LogTrace("Workspace mutation detected for {Path} ({ChangeType})", args.FullPath, args.ChangeType);
		}

		Interlocked.Increment(ref _workspaceMutationGeneration);
		var debounceCts = ReplaceWorkspaceMutationDebounceSource(ref _workspaceMutationDebounceCts);

		_ = Task.Run(async () =>
		{
			try
			{
				await Task.Delay(TimeSpan.FromMilliseconds(250), debounceCts.Token);
				await ReevaluateWorkspaceAsync(WorkspaceTransitionTrigger.FileSystem, debounceCts.Token);
			}
			catch (OperationCanceledException)
			{
				// Expected when a newer filesystem mutation supersedes the current debounce window.
			}
			catch (Exception ex)
			{
				_logger.LogWarning(ex, "Workspace reevaluation failed after filesystem mutation");
			}
			finally
			{
				var clearedCurrent = ClearCompletedWorkspaceMutationDebounceSource(
					ref _workspaceMutationDebounceCts,
					debounceCts);
				if (clearedCurrent)
				{
					TryCancel(debounceCts);
				}

				TryDispose(debounceCts);
			}
		}, CancellationToken.None);
	}

	private static void TryCancel(CancellationTokenSource? cts)
	{
		if (cts is null)
		{
			return;
		}

		try
		{
			cts.Cancel();
		}
		catch (ObjectDisposedException)
		{
			// A late watcher callback raced with teardown; disposal already completed.
		}
	}

	private static void TryDispose(CancellationTokenSource? cts)
	{
		if (cts is null)
		{
			return;
		}

		try
		{
			cts.Dispose();
		}
		catch (ObjectDisposedException)
		{
			// Ignore duplicate disposal from concurrent watcher callbacks.
		}
	}

	private static void TryCancelAndDispose(CancellationTokenSource? cts)
	{
		if (cts is null)
		{
			return;
		}

		TryCancel(cts);
		TryDispose(cts);
	}

	internal static CancellationTokenSource ReplaceWorkspaceMutationDebounceSource(ref CancellationTokenSource? field)
	{
		var next = new CancellationTokenSource();
		var previous = Interlocked.Exchange(ref field, next);
		TryCancel(previous);
		return next;
	}

	internal static bool ClearCompletedWorkspaceMutationDebounceSource(
		ref CancellationTokenSource? field,
		CancellationTokenSource completed)
	{
		var current = Interlocked.CompareExchange(ref field, null, completed);
		return ReferenceEquals(current, completed);
	}

	private void OnWorkspaceMutationWatcherError(object sender, ErrorEventArgs args)
	{
		if (IsWatchLimitError(args.GetException()))
		{
			DisableWorkspaceMutationWatcher(sender as FileSystemWatcher, args.GetException());
			return;
		}

		Interlocked.Increment(ref _workspaceMutationGeneration);
		_logger.LogWarning(args.GetException(),
			"Workspace mutation watcher failed; restarting watcher");

		var debounceCts = ReplaceWorkspaceMutationDebounceSource(ref _workspaceMutationDebounceCts);

		_ = Task.Run(async () =>
		{
			try
			{
				await Task.Delay(TimeSpan.FromMilliseconds(250), debounceCts.Token);

				await StopWorkspaceMutationWatcherAsync();
				StartWorkspaceMutationWatcher();

				// Only reevaluate when the DevServer is not already running.
				// Watcher errors are transient (buffer overflow), not workspace changes.
				// Reevaluating a healthy session risks a destructive transition
				// (e.g. Ambiguous → Stop) that kills a working DevServer.
				if (!_healthService.DevServerStarted)
				{
					await ReevaluateWorkspaceAsync(WorkspaceTransitionTrigger.FileSystem);
				}
			}
			catch (OperationCanceledException)
			{
				// Superseded by a newer error event — expected.
			}
			catch (Exception ex)
			{
				_logger.LogWarning(ex, "Workspace reevaluation failed after watcher error");
			}
			finally
			{
				var clearedCurrent = ClearCompletedWorkspaceMutationDebounceSource(
					ref _workspaceMutationDebounceCts,
					debounceCts);
				if (clearedCurrent)
				{
					TryCancel(debounceCts);
				}

				TryDispose(debounceCts);
			}
		}, CancellationToken.None);
	}

	internal string? GetWorkspaceObservationRoot()
	{
		// An explicit selection is watched where it lives, wherever the session started.
		if (GetSelectedSolution(_workspaceResolution) is { } selectedSolution)
		{
			return GetSelectedSolutionObservationRoot(_workspaceResolution, selectedSolution);
		}

		if (!string.IsNullOrWhiteSpace(_currentDirectory))
		{
			var activeWorkspace = _workspaceResolution?.EffectiveWorkspaceDirectory;
			if (string.IsNullOrWhiteSpace(activeWorkspace)
				|| IsPathWithinRoot(activeWorkspace, _currentDirectory))
			{
				return _currentDirectory;
			}
		}

		return _workspaceResolution?.RequestedWorkingDirectory
			?? _workspaceResolution?.EffectiveWorkspaceDirectory
			?? _currentDirectory;
	}

	private IReadOnlyList<string> GetCandidateSolutionsForSelection(string observationRoot)
	{
		// Reuse the latest candidate snapshot only while it is still fresh
		// for the same observation root.
		if (_workspaceResolution is { CandidateSolutions.Count: > 0 } resolution
			&& _workspaceResolutionGeneration == Volatile.Read(ref _workspaceMutationGeneration)
			&& PathComparison.PathsEqual(resolution.RequestedWorkingDirectory, observationRoot))
		{
			return resolution.CandidateSolutions;
		}

		return _solutionFileFinder.FindSolutionFiles(observationRoot);
	}

	private async Task EnsureWorkspaceMutationWatcherMatchesCurrentRootAsync()
	{
		var expectedRoot = GetWorkspaceObservationRoot();
		lock (_workspaceMutationWatcherGate)
		{
			if (PathComparison.PathsEqual(_workspaceMutationWatcherRoot, expectedRoot)
				|| PathComparison.PathsEqual(_workspaceMutationWatcherDisabledRoot, expectedRoot))
			{
				return;
			}
		}

		try
		{
			await StopWorkspaceMutationWatcherAsync();
			StartWorkspaceMutationWatcher();
		}
		catch (Exception ex)
		{
			_logger.LogWarning(ex, "Unable to realign workspace mutation watcher to {WorkspaceRoot}", expectedRoot);
		}
	}

	private static bool IsPathWithinRoot(string path, string root)
	{
		var fullPath = PathComparison.Normalize(path).TrimEnd('/');
		var fullRoot = PathComparison.Normalize(root).TrimEnd('/');

		return string.Equals(fullPath, fullRoot, StringComparison.Ordinal)
			|| fullPath.StartsWith($"{fullRoot}/", StringComparison.Ordinal);
	}

	private string? NormalizeSolutionDirectory(string? directory)
	{
		if (string.IsNullOrWhiteSpace(directory))
		{
			return null;
		}

		try
		{
			var basePath = _currentDirectory ?? Environment.CurrentDirectory;
			var combined = Path.IsPathRooted(directory)
				? directory
				: Path.Combine(basePath, directory);
			return Path.GetFullPath(combined);
		}
		catch (Exception ex)
		{
			_logger.LogWarning(ex, "Unable to normalize solution directory '{Directory}'", directory);
			return null;
		}
	}

	private async Task<int> StartMcpStdIoProxyAsync(CancellationToken ct)
	{
		var (host, tcs) = _mcpStdioServer.BuildHost(
			EnsureRootsInitialized,
			McpStdioServer.InitializeTool,
			SelectSolutionTool,
			() => _forceRootsFallback,
			() => _roots,
			async roots => await SetRoots(roots),
			async (solutionPath, forceRestart, suggestionsRoot) => await SelectSolution(solutionPath, forceRestart, suggestionsRoot));

		_devServerMonitor.ServerLaunching += () =>
		{
			SetConnectionState(ConnectionState.Launching);
		};

		_devServerMonitor.ServerStarted += _ =>
		{
			SetConnectionState(ConnectionState.Connecting);
		};

		_mcpUpstreamClient.RegisterToolListChangedCallback(async () =>
		{
			_logger.LogTrace("Upstream tool list changed");

			SetConnectionState(ConnectionState.Connected);
			_reconnectionAttempts = 0;

			// Prime the tool count snapshot so uno_health and uno_app_initialize
			// report an accurate toolCount as soon as upstream is connected.
			_ = _toolListManager.ListToolsWithTimeoutAsync(CancellationToken.None);

			tcs.TrySetResult();

			try
			{
				_logger.LogTrace("Sending tools/list_changed notification to client...");
				await host.Services.GetRequiredService<McpServer>().SendNotificationAsync(
					NotificationMethods.ToolListChangedNotification,
					new ToolListChangedNotificationParams()
				);
				_mcpStdioServer.OnListChangedNotificationSent();
				_logger.LogTrace("tools/list_changed notification sent successfully");
			}
			catch (Exception ex)
			{
				_logger.LogWarning(ex, "Failed to send tools/list_changed notification to client");
			}
		});

		_devServerMonitor.ServerCrashed += () =>
		{
			_reconnectionAttempts++;
			if (_reconnectionAttempts > MaxReconnectionAttempts)
			{
				_logger.LogError("DevServer crashed {Attempts} times, entering degraded mode", _reconnectionAttempts);
				SetConnectionState(ConnectionState.Degraded);
			}
			else
			{
				_logger.LogWarning(
					"DevServer crashed (attempt {Attempt}/{Max}), resetting connection for reconnection",
					_reconnectionAttempts, MaxReconnectionAttempts);
				SetConnectionState(ConnectionState.Reconnecting);
				_ = _mcpUpstreamClient.ResetConnectionAsync();
			}
		};

		_devServerMonitor.ServerFailed += () =>
		{
			var discovery = _devServerMonitor.LastDiscoveryInfo;
			_logger.LogError(
				"DevServer host failed to start after retries; bridge stays alive for diagnostics via uno_health. " +
				"Host={HostPath}, SDK={SdkVersion}, Solution={Solution}, AddIns={AddInCount}",
				discovery?.HostPath ?? "<not resolved>",
				discovery?.UnoSdkVersion ?? "<unknown>",
				_workspaceResolution?.SelectedSolutionPath ?? "<none>",
				discovery?.AddIns?.Count ?? 0);
			SetConnectionState(ConnectionState.Degraded);
		};

		try
		{
			await host.RunAsync();
		}
		finally
		{
			await StopWorkspaceMutationWatcherAsync();
			SetConnectionState(ConnectionState.Shutdown);
			await _mcpUpstreamClient.DisposeAsync();
			await _devServerMonitor.StopMonitoringAsync();
		}

		return 0;
	}

	private async Task EnsureRootsInitialized(RequestContext<ListToolsRequestParams> ctx, TaskCompletionSource tcs,
		CancellationToken ct)
	{
		if (_roots.Length != 0)
		{
			// Already initialized
			return;
		}

		var clientSupportsRoots = ctx.Server.ClientCapabilities?.Roots is not null;

		if (!_forceRootsFallback)
		{
			if (clientSupportsRoots)
			{
				var roots = await ctx.Server.RequestRootsAsync(new(), ct);

				_logger.LogTrace("MCP Client supports roots: {Roots}",
					string.Join(", ", roots.Roots.Select(r => r.Uri)));

				var fallbackRoot = BuildFallbackRoot();
				_roots = roots.Roots.Count != 0
					? [.. roots.Roots.Select(r => r.Uri)]
					: [fallbackRoot];

				await ProcessRoots();
			}
			else if (_healthService.DevServerStarted)
			{
				// Workspace already resolved, DevServer running — use fallback root
				_logger.LogTrace("MCP Client does not support roots; using fallback root for running DevServer");
				_roots = [BuildFallbackRoot()];
				await ProcessRoots();
			}
			else
			{
				// Auto-detect: client has no roots support and workspace is not resolved.
				// Enable force-roots-fallback so the agent uses uno_app_initialize.
				_forceRootsFallback = true;
				_healthService.ForceRootsFallback = true;
				_logger.LogInformation(
					"Client does not support MCP roots and workspace is not resolved; enabling roots fallback automatically");
				return;
			}
		}

		if (_workspaceResolution?.IsResolved != true && !_healthService.DevServerStarted)
		{
			_logger.LogTrace(
				"Workspace is unresolved; skipping upstream wait so health can report the failure immediately");
			tcs.TrySetResult();
			return;
		}

		if (ShouldWaitForUpstreamTools(_forceRootsFallback, clientSupportsRoots, _waitForTools))
		{
			_logger.LogTrace("No cached tools available, waiting for upstream server to start");

			using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
			timeoutCts.CancelAfter(ToolListManager.ListToolsTimeoutMs);

			try
			{
				await tcs.Task.WaitAsync(timeoutCts.Token);
			}
			catch (OperationCanceledException) when (!ct.IsCancellationRequested)
			{
				_logger.LogWarning("Timed out waiting for upstream tools after {Timeout}ms",
					ToolListManager.ListToolsTimeoutMs);
			}
		}
	}

	internal static bool ShouldWaitForUpstreamTools(bool forceRootsFallback, bool clientSupportsRoots,
		bool waitForTools)
		=> (!forceRootsFallback || !clientSupportsRoots) && waitForTools;

	private string BuildFallbackRoot()
	{
		var directory = _workspaceResolution?.EffectiveWorkspaceDirectory
			?? _solutionDirectory
			?? _currentDirectory
			?? Environment.CurrentDirectory;

		try
		{
			var fullPath = Path.GetFullPath(directory);
			if (Uri.TryCreate(fullPath, UriKind.Absolute, out var uri) && uri.IsAbsoluteUri)
			{
				return uri.ToString();
			}

			return fullPath;
		}
		catch (Exception ex)
		{
			_logger.LogDebug(ex, "Unable to normalize fallback root '{Directory}'", directory);
			return directory;
		}
	}

	private static string DetermineSelectionStatus(
		WorkspaceResolution? previousResolution,
		WorkspaceResolution selectedResolution,
		WorkspaceTransitionAction transitionAction)
	{
		return transitionAction switch
		{
			WorkspaceTransitionAction.Start => "started",
			WorkspaceTransitionAction.Restart => "restarted",
			WorkspaceTransitionAction.Refresh when previousResolution?.IsResolved == true
				&& WorkspaceTransitionDecisions.IsSameWorkspace(previousResolution, selectedResolution) => "already_selected",
			_ => "selected",
		};
	}

	private static string BuildSelectionMessage(WorkspaceResolution resolution, WorkspaceTransitionAction action)
	{
		return action switch
		{
			WorkspaceTransitionAction.Start =>
				$"Selected solution '{resolution.SelectedSolutionPath}' and started DevServer for '{resolution.EffectiveWorkspaceDirectory}'.",
			WorkspaceTransitionAction.Restart =>
				$"Selected solution '{resolution.SelectedSolutionPath}' and restarted DevServer for '{resolution.EffectiveWorkspaceDirectory}'.",
			WorkspaceTransitionAction.Refresh =>
				$"Solution '{resolution.SelectedSolutionPath}' is already selected for this session.",
			_ => $"Selected solution '{resolution.SelectedSolutionPath}'.",
		};
	}

	private static SelectSolutionResult CreateRejectedSelectionResult(
		string? solutionPath,
		string message,
		IReadOnlyList<ValidationIssue> issues)
	{
		return new SelectSolutionResult
		{
			Status = "rejected",
			SelectedSolutionPath = solutionPath,
			DevServerAction = "None",
			Message = message,
			Issues = issues,
		};
	}
}

internal sealed record SelectSolutionResult
{
	public required string Status { get; init; }
	public string? SelectedSolutionPath { get; init; }
	public string? EffectiveWorkspaceDirectory { get; init; }
	public required string DevServerAction { get; init; }
	public required string Message { get; init; }
	public IReadOnlyList<ValidationIssue>? Issues { get; init; }
}

internal static class WorkspaceTransitionActionExtensions
{
	public static string ToSelectionAction(this WorkspaceTransitionAction action)
		=> action switch
		{
			WorkspaceTransitionAction.Start => "Start",
			WorkspaceTransitionAction.Restart => "Restart",
			_ => "None",
		};
}
