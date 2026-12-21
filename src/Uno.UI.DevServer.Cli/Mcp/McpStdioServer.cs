using System.Diagnostics;
using System.Linq;
using System.Text.Json;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using ModelContextProtocol;
using ModelContextProtocol.Protocol;
using ModelContextProtocol.Server;
using Uno.UI.DevServer.Cli.Helpers;

namespace Uno.UI.DevServer.Cli.Mcp;

/// <summary>
/// Builds the MCP stdio server Host with all protocol handlers (call_tool, list_tools,
/// list_resources, read_resource). Lifecycle-specific behavior is injected via delegates.
/// </summary>
internal class McpStdioServer(
	ILogger<McpStdioServer> logger,
	ToolListManager toolListManager,
	HealthService healthService,
	McpUpstreamClient mcpUpstreamClient)
{
	/// <summary>Maximum time to wait for an upstream tool call before returning a timeout error.</summary>
	internal const int UpstreamCallToolTimeoutMs = 5 * 60 * 1000; // 5 minutes — tool calls can involve builds

	/// <summary>Maximum time to wait for the upstream to connect during uno_app_initialize.</summary>
	internal const int InitializeTimeoutMs = 120_000; // 2 minutes

	/// <summary>
	/// How the app tools are meant to be used, sent in the initialize result. Kept in step with the
	/// Uno.UI.App.Mcp add-in's own ServerInstructions (MCPServicesRegistration.cs), which direct HTTP
	/// clients of the host receive instead. Two differences: the discover/execute sentence, and the
	/// fallback for an add-in without uno_app_restart (1.4 and earlier), since the proxy serves any version.
	/// </summary>
	internal const string AppToolsInstructions =
		"""
		Tools for a running Uno Platform app, to validate its actual behavior instead of relying on implicit knowledge. When only uno_health, uno_discover_tools and uno_execute_tool are listed, call uno_discover_tools once, then run each app tool as uno_execute_tool(toolName, arguments).
		Start the app with uno_app_start(projectPath, targetFramework, connectionTimeoutSeconds: 120), never with dotnet run; its result ends with a 'Hot Reload:' line.
		After editing a .xaml or .cs file, do not build, restart or start again: call uno_app_hot_reload_status(file, waitForMs: 10000) to confirm the edit was applied (its result carries the compiler diagnostics when it was not), then assert with uno_app_find_elements.
		When that result reports RudeEdit, finish the related edits, then call uno_app_restart once (if the app tools have no uno_app_restart: uno_app_close, then uno_app_start); use it also to reload app data or after a Release build. uno_app_start does not stop a running app: to change launch arguments or platform, uno_app_close first (desktop), then uno_app_start.
		Locate and act on elements by automationId or name; take a visual tree snapshot only to discover a screen, and a screenshot only for a visual check. Close the app with uno_app_close.
		""";

	// ── Meta-tool definitions ──────────────────────────────────────────
	// These tools provide a stable compatibility layer while the direct upstream
	// tool set changes during DevServer startup, reconnects, or license-driven
	// tool list updates. They stay published for the full session so MCP clients
	// always retain a routable fallback path.

	internal static readonly Tool InitializeTool = new()
	{
		Name = "uno_app_initialize",
		Description =
			"Initializes the Uno DevServer for a workspace. Sets the root directory, resolves the Uno solution, and starts the DevServer. "
			+ "When solutionPath is given, the DevServer serves that solution wherever it is, and workspaceDirectory only sets where other solutions are suggested from; the result reports the workspace and solution served. "
			+ "Call this ONCE at the start of a session. After initialization succeeds, the Uno app tools become available. "
			+ "To switch solutions afterwards, call uno_app_select_solution rather than initializing again.",
		InputSchema = JsonSerializer.Deserialize<JsonElement>(
			"""{"type":"object","required":["workspaceDirectory"],"properties":{"workspaceDirectory":{"type":"string","description":"Absolute path to the workspace root directory."},"solutionPath":{"type":"string","description":"Optional absolute path to the .sln or .slnx file to use; it may be outside workspaceDirectory."}}}"""),
		Annotations = new() { Title = "Initialize Workspace", DestructiveHint = false, IdempotentHint = true, ReadOnlyHint = false, OpenWorldHint = false },
	};

	internal static readonly Tool DiscoverToolsTool = new()
	{
		Name = "uno_discover_tools",
		Description =
			"Returns available Uno app tools with descriptions and input schemas. "
			+ "Call this after uno_app_initialize succeeds. Waits for the DevServer to be ready if needed.",
		InputSchema = JsonSerializer.Deserialize<JsonElement>("""{"type":"object","properties":{}}"""),
		Annotations = new() { Title = "Discover Tools", DestructiveHint = false, IdempotentHint = true, ReadOnlyHint = true, OpenWorldHint = false },
	};

	internal static readonly Tool ExecuteToolTool = new()
	{
		Name = "uno_execute_tool",
		Description =
			"Executes an Uno app tool by name. Use uno_discover_tools first to see available tools and their schemas.",
		InputSchema = JsonSerializer.Deserialize<JsonElement>(
			"""{"type":"object","required":["toolName"],"properties":{"toolName":{"type":"string","description":"Name of the tool to execute."},"arguments":{"type":"object","description":"Arguments to pass to the tool."}}}"""),
		Annotations = new() { Title = "Execute Tool", OpenWorldHint = true },
	};

	// ── Meta-tool tracking state ───────────────────────────────────────
	// Meta-tools stay published for the full session. Some MCP clients can
	// transiently rebuild their routing table as the upstream tool set changes.
	// Removing the compatibility tools after a re-query makes them non-routable
	// exactly when the client still needs a stable fallback.
	private volatile bool _listChangedNotificationSent;
	private volatile bool _clientReQueriedAfterListChanged;

	/// <summary>
	/// Called by ProxyLifecycleManager after tools/list_changed notification is sent downstream.
	/// </summary>
	internal void OnListChangedNotificationSent()
	{
		_listChangedNotificationSent = true;
	}

	internal void OnListToolsQueried()
	{
		if (_listChangedNotificationSent)
		{
			_clientReQueriedAfterListChanged = true;
		}
	}

	internal bool ClientReQueriedAfterListChanged => _clientReQueriedAfterListChanged;

	internal bool ShouldIncludeMetaTools => true;

	private static void LogTimeline(ILogger logger, string stage, long elapsedMilliseconds, string details)
	{
		logger.LogDebug("TIMELINE|mcp-stdio|{Stage}|{ElapsedMs}|{Details}", stage, elapsedMilliseconds, details);
	}

	/// <summary>
	/// Builds the MCP stdio Host but does not start it.
	/// Lifecycle-specific behavior (roots, set_roots) is injected via delegates.
	/// </summary>
	public (IHost Host, TaskCompletionSource ToolsReadyTcs) BuildHost(
		Func<RequestContext<ListToolsRequestParams>, TaskCompletionSource, CancellationToken, Task>
			ensureRootsInitialized,
		Tool initializeTool,
		Tool selectSolutionTool,
		Func<bool> isForceRootsFallback,
		Func<string[]> getRoots,
		Func<string[], Task> setRootsHandler,
		Func<string, bool, string?, Task<CallToolResult>> selectSolutionHandler)
	{
		var tcs = new TaskCompletionSource();

		var builder = Host.CreateApplicationBuilder();
		builder.Services
			.AddMcpServer(options =>
			{
				options.ServerInfo = new Implementation
				{
					Name = "uno-devserver",
					Version = AssemblyVersionHelper.GetAssemblyVersion(typeof(McpStdioServer).Assembly),
				};

				// Sent once in the initialize result and kept by the client for the whole session: the
				// place to state how the app tools are meant to be used, which no tool description or
				// skill reaches as reliably (uno.app-mcp#191 measurements, FieldCheck runs of 2026-10-09/10).
				// Static because initialize answers before the upstream host is connected, so the add-in's
				// own ServerInstructions cannot be forwarded.
				options.ServerInstructions = AppToolsInstructions;
			})
			.WithStdioServerTransport()
			.WithCallToolHandler(async (ctx, ct) =>
			{
				var toolName = ctx.Params?.Name ?? "unknown";
				var toolStopwatch = Stopwatch.StartNew();
				logger.LogTrace("RECV call_tool {Tool}", toolName);

				// Handle uno_app_initialize (force-roots-fallback mode)
				if (isForceRootsFallback() && toolName == initializeTool.Name)
				{
					if (!TryGetInitializeArgs(ctx.Params?.Arguments, out var workspaceDir, out var initSolutionPath, out var initError))
					{
						return initError;
					}

					if (await ApplyInitializeAsync(workspaceDir!, initSolutionPath, setRootsHandler, selectSolutionHandler) is { } rejectedSelection)
					{
						return rejectedSelection;
					}

					// Wait for upstream to connect unless the workspace already entered
					// a terminal state (Degraded = no solution found, DevServer won't start).
					if (healthService.ConnectionState != ConnectionState.Degraded)
					{
						using var initTimeoutCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
						initTimeoutCts.CancelAfter(InitializeTimeoutMs);
						try
						{
							await tcs.Task.WaitAsync(initTimeoutCts.Token);
						}
						catch (OperationCanceledException) when (!ct.IsCancellationRequested)
						{
							logger.LogWarning("Timed out waiting for DevServer to connect during initialization");
						}
					}

					toolStopwatch.Stop();
					LogTimeline(logger, "tool.initialize.complete", toolStopwatch.ElapsedMilliseconds, workspaceDir!);
					logger.LogDebug("Handled MCP tool {Tool} in {ElapsedMs} ms", toolName,
						toolStopwatch.ElapsedMilliseconds);
					return BuildInitializeResponse(workspaceDir!);
				}

				if (toolName == selectSolutionTool.Name)
				{
					if (!TryGetSelectSolutionPath(ctx.Params?.Arguments, out var solutionPath, out var errorResult))
					{
						return errorResult;
					}

					var forceRestart = TryGetForceRestart(ctx.Params?.Arguments);
					var selectionResult = await selectSolutionHandler(solutionPath!, forceRestart, null);
					toolStopwatch.Stop();
					LogTimeline(logger, "tool.select-solution.complete", toolStopwatch.ElapsedMilliseconds, toolName);
					logger.LogDebug("Handled MCP tool {Tool} in {ElapsedMs} ms", toolName,
						toolStopwatch.ElapsedMilliseconds);
					return selectionResult;
				}

				// Handle the built-in uno_health tool before upstream is ready
				if (toolName == HealthService.HealthTool.Name)
				{
					var healthResult = healthService.BuildHealthToolResponse();
					toolStopwatch.Stop();
					LogTimeline(logger, "tool.health.complete", toolStopwatch.ElapsedMilliseconds,
						healthService.ConnectionState.ToString());
					logger.LogDebug("Handled MCP tool {Tool} in {ElapsedMs} ms", toolName,
						toolStopwatch.ElapsedMilliseconds);
					return healthResult;
				}

				// Handle uno_discover_tools (stable compatibility meta-tool)
				if (toolName == DiscoverToolsTool.Name)
				{
					try
					{
						var discoverResult = await toolListManager.ListToolsWithTimeoutAsync(ct);
						var discoveredTools = discoverResult.Tools;

						if (discoveredTools.Count == 0)
						{
							toolStopwatch.Stop();
							LogTimeline(logger, "tool.discover-tools.empty", toolStopwatch.ElapsedMilliseconds, "no-tools");
							return new CallToolResult
							{
								Content = [new TextContentBlock() { Text = "No tools available yet. The DevServer may still be starting. Call uno_health for diagnostics, then retry." }],
								IsError = true
							};
						}

						var discoveredJson = JsonSerializer.Serialize(discoveredTools, McpJsonUtilities.DefaultOptions);
						toolStopwatch.Stop();
						LogTimeline(logger, "tool.discover-tools.complete", toolStopwatch.ElapsedMilliseconds,
							$"count={discoveredTools.Count}");
						logger.LogDebug("Handled MCP tool {Tool} in {ElapsedMs} ms", toolName,
							toolStopwatch.ElapsedMilliseconds);
						return new CallToolResult { Content = [new TextContentBlock() { Text = discoveredJson }] };
					}
					catch (OperationCanceledException) when (!ct.IsCancellationRequested)
					{
						toolStopwatch.Stop();
						LogTimeline(logger, "tool.discover-tools.timeout", toolStopwatch.ElapsedMilliseconds, "timeout");
						return new CallToolResult
						{
							Content = [new TextContentBlock() { Text = "Timed out waiting for upstream tools. The DevServer may still be starting. Call uno_health for diagnostics, then retry." }],
							IsError = true
						};
					}
					catch (Exception ex)
					{
						toolStopwatch.Stop();
						logger.LogWarning(ex, "Failed to discover tools from upstream");
						LogTimeline(logger, "tool.discover-tools.error", toolStopwatch.ElapsedMilliseconds, ex.GetType().Name);
						return new CallToolResult
						{
							Content = [new TextContentBlock() { Text = $"Failed to discover tools: {ex.Message}. Call uno_health for diagnostics, then retry." }],
							IsError = true
						};
					}
				}

				// Handle uno_execute_tool (stable compatibility meta-tool)
				if (toolName == ExecuteToolTool.Name)
				{
					if (ctx.Params?.Arguments is not { } executeArgs
						|| !executeArgs.TryGetValue("toolName", out var targetToolNameElement)
						|| targetToolNameElement.ValueKind != JsonValueKind.String
						|| string.IsNullOrWhiteSpace(targetToolNameElement.GetString()))
					{
						return new CallToolResult
						{
							Content = [new TextContentBlock() { Text = "Missing required 'toolName' argument." }],
							IsError = true
						};
					}

					var targetToolName = targetToolNameElement.GetString()!;
					var targetArgs = new Dictionary<string, object?>();
					if (executeArgs.TryGetValue("arguments", out var targetArgsElement)
						&& targetArgsElement.ValueKind == JsonValueKind.Object)
					{
						foreach (var prop in targetArgsElement.EnumerateObject())
						{
							targetArgs[prop.Name] = prop.Value;
						}
					}

					var upstreamExecuteTask = mcpUpstreamClient.UpstreamClient;
					if (!upstreamExecuteTask.IsCompletedSuccessfully)
					{
						var initHint = isForceRootsFallback()
							? "Call uno_app_initialize"
							: "Call uno_health to check status";
						var executeMessage = healthService.ConnectionState == ConnectionState.Reconnecting
							? $"DevServer host crashed and is reconnecting. {initHint}, or wait and retry."
							: $"DevServer is not yet connected. {initHint}, or wait and retry.";
						toolStopwatch.Stop();
						LogTimeline(logger, "tool.execute-tool.rejected-upstream-not-ready",
							toolStopwatch.ElapsedMilliseconds, targetToolName);
						return new CallToolResult
						{
							Content = [new TextContentBlock() { Text = executeMessage }],
							IsError = true
						};
					}

					try
					{
						using var executeTimeoutCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
						executeTimeoutCts.CancelAfter(UpstreamCallToolTimeoutMs);
						var executeResult = await upstreamExecuteTask.Result.CallToolAsync(
							targetToolName,
							targetArgs,
							cancellationToken: executeTimeoutCts.Token);
						toolStopwatch.Stop();
						LogTimeline(logger, "tool.execute-tool.complete", toolStopwatch.ElapsedMilliseconds,
							targetToolName);
						logger.LogDebug("Forwarded MCP tool {Tool} via execute_tool in {ElapsedMs} ms",
							targetToolName, toolStopwatch.ElapsedMilliseconds);
						return executeResult;
					}
					catch (OperationCanceledException) when (!ct.IsCancellationRequested)
					{
						toolStopwatch.Stop();
						return new CallToolResult
						{
							Content =
							[
								new TextContentBlock()
								{
									Text =
										$"Tool '{targetToolName}' timed out after {UpstreamCallToolTimeoutMs / 1000}s. Call uno_health for diagnostics."
								}
							],
							IsError = true
						};
					}
					catch (Exception ex)
					{
						toolStopwatch.Stop();
						logger.LogWarning(ex, "Error executing tool {Tool} via execute_tool", targetToolName);
						LogTimeline(logger, "tool.execute-tool.error", toolStopwatch.ElapsedMilliseconds, targetToolName);
						return new CallToolResult
						{
							Content =
							[
								new TextContentBlock()
								{
									Text =
										$"Tool '{targetToolName}' failed: {ex.Message}. Call uno_health for diagnostics."
								}
							],
							IsError = true
						};
					}
				}

				var upstreamTask = mcpUpstreamClient.UpstreamClient;

				if (!upstreamTask.IsCompletedSuccessfully)
				{
					var message = healthService.ConnectionState == ConnectionState.Reconnecting
						? "DevServer host crashed and is reconnecting. Tools will be available again shortly. Call the uno_health tool for detailed diagnostics, or wait a few seconds and retry."
						: "DevServer is starting up. The host process is not yet ready. Call the uno_health tool for detailed diagnostics, or wait a few seconds and retry.";
					logger.LogDebug("Tool {Tool} called before upstream is ready (state: {State})", toolName,
						healthService.ConnectionState);
					toolStopwatch.Stop();
					LogTimeline(logger, "tool.rejected-upstream-not-ready", toolStopwatch.ElapsedMilliseconds,
						healthService.ConnectionState.ToString());
					logger.LogDebug("Rejected MCP tool {Tool} before upstream was ready in {ElapsedMs} ms", toolName,
						toolStopwatch.ElapsedMilliseconds);
					return new CallToolResult()
					{
						Content = [new TextContentBlock() { Text = message }],
						IsError = true,
					};
				}

				var upstreamClient = upstreamTask.Result;

				logger.LogDebug("Invoking MCP tool {Tool}", toolName);

				var name = ctx.Params!.Name;
				var args = ctx.Params.Arguments ?? new Dictionary<string, JsonElement>();
				var adjustedArguments = args.ToDictionary(v => v.Key, v => (object?)v.Value);

				try
				{
					using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
					timeoutCts.CancelAfter(UpstreamCallToolTimeoutMs);

					var result = await upstreamClient.CallToolAsync(
						name,
						adjustedArguments,
						cancellationToken: timeoutCts.Token
					);

					toolStopwatch.Stop();
					LogTimeline(logger, "tool.forwarded-upstream.complete", toolStopwatch.ElapsedMilliseconds, toolName);
					logger.LogDebug("Forwarded MCP tool {Tool} to upstream in {ElapsedMs} ms", toolName,
						toolStopwatch.ElapsedMilliseconds);
					return result;
				}
				catch (OperationCanceledException) when (!ct.IsCancellationRequested)
				{
					toolStopwatch.Stop();
					var message = $"Tool '{toolName}' timed out after {UpstreamCallToolTimeoutMs / 1000}s waiting for the DevServer host to respond. " +
						"The host may be busy (building, restoring packages) or unresponsive. " +
						"Call uno_health for diagnostics, then retry.";
					logger.LogWarning("Tool {Tool} timed out after {ElapsedMs} ms", toolName,
						toolStopwatch.ElapsedMilliseconds);
					LogTimeline(logger, "tool.forwarded-upstream.timeout", toolStopwatch.ElapsedMilliseconds, toolName);
					return new CallToolResult()
					{
						Content = [new TextContentBlock() { Text = message }],
						IsError = true,
					};
				}
			})
			.WithListToolsHandler(async (ctx, ct) =>
			{
				var listToolsStopwatch = Stopwatch.StartNew();
				logger.LogTrace("RECV list_tools");

				// Preserve the observation for diagnostics/tests, but keep the
				// compatibility meta-tools published regardless of re-query state.
				OnListToolsQueried();

				await ensureRootsInitialized(ctx, tcs, ct);

				if (isForceRootsFallback() && getRoots().Length == 0)
				{
					List<Tool> tools = [initializeTool];

					logger.LogTrace("Upstream client is not connected, returning {Count} tools", tools.Count);
					listToolsStopwatch.Stop();
					LogTimeline(logger, "list-tools.roots-fallback.complete", listToolsStopwatch.ElapsedMilliseconds,
						$"count={tools.Count}");
					logger.LogDebug("Handled tools/list with roots fallback in {ElapsedMs} ms",
						listToolsStopwatch.ElapsedMilliseconds);
					var fallbackTools = ToolListManager.AppendBuiltInTools(tools);
					return new() { Tools = ShouldIncludeMetaTools ? AppendMetaTools(fallbackTools) : fallbackTools };
				}

				if (!mcpUpstreamClient.UpstreamClient.IsCompletedSuccessfully)
				{
					logger.LogTrace(
						"Upstream client is not ready, returning built-in tools immediately");
					listToolsStopwatch.Stop();
					LogTimeline(logger, "list-tools.builtins-only.complete", listToolsStopwatch.ElapsedMilliseconds,
						"count=0");
					logger.LogDebug("Handled tools/list with built-ins only in {ElapsedMs} ms",
						listToolsStopwatch.ElapsedMilliseconds);
					var builtInOnly = ToolListManager.AppendBuiltInTools([]);
					return new() { Tools = ShouldIncludeMetaTools ? AppendMetaTools(builtInOnly) : builtInOnly };
				}

				var result = await toolListManager.ListToolsWithTimeoutAsync(ct);
				listToolsStopwatch.Stop();
				LogTimeline(logger, "list-tools.upstream.complete", listToolsStopwatch.ElapsedMilliseconds,
					$"count={result.Tools.Count}");
				logger.LogDebug("Handled tools/list with upstream tools in {ElapsedMs} ms",
					listToolsStopwatch.ElapsedMilliseconds);
				var upstreamTools = ToolListManager.AppendBuiltInTools(result.Tools);
				return new() { Tools = ShouldIncludeMetaTools ? AppendMetaTools(upstreamTools) : upstreamTools };
			})
			.WithListResourcesHandler((ctx, ct) =>
			{
				var resource = new Resource
				{
					Uri = HealthService.HealthResourceUri,
					Name = "Uno DevServer Health",
					Description =
						"Real-time health status of the Uno DevServer MCP bridge, including connection state, tool count, and diagnostics.",
					MimeType = "application/json",
				};

				return ValueTask.FromResult(new ListResourcesResult { Resources = [resource] });
			})
			.WithReadResourceHandler((ctx, ct) =>
			{
				var uri = ctx.Params?.Uri;
				if (!string.Equals(uri, HealthService.HealthResourceUri, StringComparison.OrdinalIgnoreCase))
				{
					throw new McpException($"Unknown resource URI: {uri}");
				}

				var report = healthService.BuildHealthReport();
				var json = JsonSerializer.Serialize(report, McpJsonUtilities.DefaultOptions);

				var contents = new TextResourceContents
				{
					Uri = HealthService.HealthResourceUri,
					Text = json,
					MimeType = "application/json",
				};

				return ValueTask.FromResult(new ReadResourceResult { Contents = [contents] });
			});

		builder.Logging.AddConsole(consoleLogOptions =>
		{
			// Configure all logs to go to stderr
			consoleLogOptions.LogToStandardErrorThreshold = LogLevel.Trace;
		});

		var host = builder.Build();

		return (host, tcs);
	}

	internal static bool TryGetSelectSolutionPath(
		IDictionary<string, JsonElement>? arguments,
		out string? solutionPath,
		out CallToolResult errorResult)
	{
		solutionPath = null;
		errorResult = new CallToolResult()
		{
			Content = [new TextContentBlock() { Text = "Missing required 'solutionPath' argument." }],
			IsError = true
		};

		if (arguments is null || !arguments.TryGetValue("solutionPath", out var solutionPathElement))
		{
			return false;
		}

		if (solutionPathElement.ValueKind != JsonValueKind.String)
		{
			errorResult = new CallToolResult()
			{
				Content =
				[
					new TextContentBlock()
					{
						Text =
							"The 'solutionPath' argument must be a JSON string containing a non-empty absolute path."
					}
				],
				IsError = true
			};
			return false;
		}

		solutionPath = solutionPathElement.GetString();
		if (string.IsNullOrWhiteSpace(solutionPath) || !Path.IsPathRooted(solutionPath))
		{
			errorResult = new CallToolResult()
			{
				Content =
				[
					new TextContentBlock()
					{
						Text = "The 'solutionPath' argument must be a non-empty absolute path."
					}
				],
				IsError = true
			};
			return false;
		}

		return true;
	}

	internal const string InitialSelectionRejectedNote =
		"solutionPath was not selected for the reason above. Call uno_app_select_solution with a valid solutionPath; "
		+ "meanwhile uno_health shows what the DevServer serves, if anything.";

	/// <summary>
	/// Applies <c>uno_app_initialize</c>: the optional <c>solutionPath</c> is selected first, with candidate solutions
	/// suggested from <c>workspaceDirectory</c>, so the roots cannot start another solution before it; then
	/// <c>workspaceDirectory</c> is applied as the roots, which an accepted selection makes ignored. Returns the selection's rejection followed by a note, so initialization answers with the
	/// reason instead of waiting for the DevServer; <see langword="null"/> when no solution was given or it was accepted.
	/// </summary>
	internal static async Task<CallToolResult?> ApplyInitializeAsync(
		string workspaceDirectory,
		string? solutionPath,
		Func<string[], Task> setRootsHandler,
		Func<string, bool, string?, Task<CallToolResult>> selectSolutionHandler)
	{
		var selectionResult = string.IsNullOrWhiteSpace(solutionPath)
			? null
			: await selectSolutionHandler(solutionPath, false, workspaceDirectory);

		// Applied even after an accepted selection: until roots are set, roots-fallback mode lists only this tool.
		await setRootsHandler([workspaceDirectory]);

		return selectionResult?.IsError == true
			? new CallToolResult
			{
				Content = [.. selectionResult.Content, new TextContentBlock { Text = InitialSelectionRejectedNote }],
				IsError = true,
			}
			: null;
	}

	internal static bool TryGetInitializeArgs(
		IDictionary<string, JsonElement>? arguments,
		out string? workspaceDirectory,
		out string? solutionPath,
		out CallToolResult errorResult)
	{
		workspaceDirectory = null;
		solutionPath = null;
		errorResult = new CallToolResult()
		{
			Content = [new TextContentBlock() { Text = "Missing required 'workspaceDirectory' argument." }],
			IsError = true
		};

		if (arguments is null || !arguments.TryGetValue("workspaceDirectory", out var workspaceDirElement))
		{
			return false;
		}

		if (workspaceDirElement.ValueKind != JsonValueKind.String)
		{
			errorResult = new CallToolResult()
			{
				Content =
				[
					new TextContentBlock()
					{
						Text = "The 'workspaceDirectory' argument must be a string containing an absolute path."
					}
				],
				IsError = true
			};
			return false;
		}

		var requestedDirectory = workspaceDirElement.GetString();
		if (string.IsNullOrWhiteSpace(requestedDirectory)
			|| !Path.IsPathRooted(requestedDirectory)
			|| requestedDirectory.Contains('\0'))
		{
			errorResult = new CallToolResult()
			{
				Content =
				[
					new TextContentBlock()
					{
						Text = "The 'workspaceDirectory' argument must be a non-empty absolute path."
					}
				],
				IsError = true
			};
			return false;
		}

		// Checked on the full path: "\repo" is the current drive, and only the full path shows where it leads.
		workspaceDirectory = Path.GetFullPath(requestedDirectory);
		if (!LocalPathGuard.IsLocalPath(workspaceDirectory))
		{
			errorResult = new CallToolResult()
			{
				Content =
				[
					new TextContentBlock()
					{
						Text = "The 'workspaceDirectory' argument must be a local path; network (UNC) and device paths are refused."
					}
				],
				IsError = true
			};
			return false;
		}

		if (arguments.TryGetValue("solutionPath", out var solutionPathElement)
			&& solutionPathElement.ValueKind == JsonValueKind.String)
		{
			solutionPath = solutionPathElement.GetString();
		}

		return true;
	}

	private CallToolResult BuildInitializeResponse(string workspaceDirectory)
		=> new()
		{
			Content =
			[
				new TextContentBlock()
				{
					Text = BuildInitializeResponseText(
						workspaceDirectory,
						healthService.CurrentSelection,
						connected: mcpUpstreamClient.UpstreamClient.IsCompletedSuccessfully,
						degraded: healthService.ConnectionState == ConnectionState.Degraded,
						toolCount: toolListManager.SnapshotToolCount),
				},
			],
		};

	/// <summary>
	/// The answer of <c>uno_app_initialize</c>. It reports the workspace and solution the DevServer serves, which an
	/// explicit selection (solutionPath, --solution) can place outside the requested <paramref name="workspaceDirectory"/>.
	/// The requested directory stands in only while nothing is selected: an unresolved selection reports no workspace.
	/// </summary>
	internal static string BuildInitializeResponseText(
		string workspaceDirectory,
		WorkspaceSelectionSnapshot? selection,
		bool connected,
		bool degraded,
		int toolCount)
	{
		var response = new
		{
			status = degraded ? "degraded" : connected ? "ready" : "starting",
			workspaceDirectory = selection?.EffectiveWorkspaceDirectory
				?? (selection?.SelectedSolutionPath is null ? workspaceDirectory : null),
			solutionPath = selection?.SelectedSolutionPath,
			projectPath = selection?.SelectedProjectPath,
			toolCount,
			message = degraded
				? "Workspace could not be resolved. Call uno_health for diagnostics. Check that the workspace contains a valid Uno solution."
				: connected
					? $"DevServer initialized with {toolCount} tools available. Use uno_discover_tools for full schemas or uno_execute_tool to call tools."
					: "DevServer is starting. Use uno_discover_tools and uno_execute_tool when ready.",
		};

		return JsonSerializer.Serialize(response, McpJsonUtilities.DefaultOptions);
	}

	internal static IList<Tool> AppendMetaTools(IList<Tool> tools)
	{
		var result = new List<Tool>(tools.Count + 2);
		result.AddRange(tools);

		if (!tools.Any(t => string.Equals(t.Name, DiscoverToolsTool.Name, StringComparison.Ordinal)))
		{
			result.Add(DiscoverToolsTool);
		}

		if (!tools.Any(t => string.Equals(t.Name, ExecuteToolTool.Name, StringComparison.Ordinal)))
		{
			result.Add(ExecuteToolTool);
		}

		return result;
	}

	internal static bool TryGetForceRestart(IDictionary<string, JsonElement>? arguments)
	{
		if (arguments is null || !arguments.TryGetValue("forceRestart", out var element))
		{
			return false;
		}

		return element.ValueKind == JsonValueKind.True;
	}
}
