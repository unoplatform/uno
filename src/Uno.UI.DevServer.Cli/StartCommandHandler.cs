using System.Diagnostics;
using System.Globalization;
using System.Net;
using System.Net.Sockets;
using Microsoft.Extensions.Logging;
using Uno.UI.DevServer.Cli.Helpers;
using Uno.UI.RemoteControl.Host;
using Uno.UI.RemoteControl.Host.Helpers;

namespace Uno.UI.DevServer.Cli;

/// <summary>
/// Parsed arguments for the <c>start</c> command.
/// </summary>
internal sealed record StartCommandArgs(
	int HttpPort,
	int ParentPid,
	string? Solution,
	string? IdeChannel,
	string? SolutionDir,
	IReadOnlyList<string> PassthroughArgs);

/// <summary>
/// Handles the <c>start</c> command by managing the full lifecycle
/// (existing server detection, process spawning in direct mode, readiness waiting)
/// instead of delegating to the host's two-process launcher.
///
/// This ensures all arguments (including <c>--ideChannel</c>) reach the host
/// process regardless of the host binary version.
/// </summary>
internal sealed class StartCommandHandler
{
	/// <summary>
	/// <c>--addins</c> value that disables add-ins on every host version: it splits to
	/// zero add-in paths (semicolon separator, empty entries removed) while its presence
	/// suppresses the host's MSBuild-based add-in discovery.
	/// </summary>
	internal const string SafeModeAddInsValue = ";";

	private readonly ILogger _logger;
	private readonly IDevServerLookup _lookup;
	private readonly Func<int, string, Task<bool>> _rebindIdeChannel;
	private readonly Func<ProcessStartInfo, Task<DirectSpawnResult>> _spawnProcess;

	public StartCommandHandler(
		ILogger logger,
		IDevServerLookup lookup,
		Func<int, string, Task<bool>> rebindIdeChannel,
		Func<ProcessStartInfo, Task<DirectSpawnResult>> spawnProcess)
	{
		_logger = logger;
		_lookup = lookup;
		_rebindIdeChannel = rebindIdeChannel;
		_spawnProcess = spawnProcess;
	}

	/// <summary>
	/// Parses the raw <c>start</c> command arguments into a structured record.
	/// The first element ("start") is skipped. Known flags are extracted;
	/// everything else is collected as pass-through args for the host.
	/// </summary>
	public static StartCommandArgs ParseStartArgs(string[] originalArgs)
	{
		int httpPort = 0;
		int parentPid = 0;
		string? solution = null;
		string? ideChannel = null;
		string? solutionDir = null;
		var passthrough = new List<string>();

		// Skip "start" verb at index 0
		for (var i = 1; i < originalArgs.Length; i++)
		{
			var arg = originalArgs[i];
			if (string.Equals(arg, "--httpPort", StringComparison.OrdinalIgnoreCase) && i + 1 < originalArgs.Length)
			{
				if (int.TryParse(originalArgs[++i], out var parsedPort))
				{
					httpPort = parsedPort;
				}
			}
			else if (string.Equals(arg, "--ppid", StringComparison.OrdinalIgnoreCase) && i + 1 < originalArgs.Length)
			{
				if (int.TryParse(originalArgs[++i], out var parsedPid))
				{
					parentPid = parsedPid;
				}
			}
			else if (string.Equals(arg, "--solution", StringComparison.OrdinalIgnoreCase) && i + 1 < originalArgs.Length)
			{
				solution = originalArgs[++i];
			}
			else if (string.Equals(arg, "--ideChannel", StringComparison.OrdinalIgnoreCase) && i + 1 < originalArgs.Length)
			{
				ideChannel = originalArgs[++i];
			}
			else if (string.Equals(arg, "--solution-dir", StringComparison.OrdinalIgnoreCase) && i + 1 < originalArgs.Length)
			{
				solutionDir = originalArgs[++i];
			}
			else
			{
				passthrough.Add(arg);
			}
		}

		return new StartCommandArgs(httpPort, parentPid, solution, ideChannel, solutionDir, passthrough);
	}

	/// <summary>
	/// Builds a <see cref="ProcessStartInfo"/> that launches the host in direct mode
	/// (no <c>--command</c>), passing all arguments through so that even older hosts
	/// receive <c>--ideChannel</c> and other flags via <c>IConfiguration</c>.
	/// </summary>
	public ProcessStartInfo BuildDirectLaunchArgs(
		string hostPath,
		StartCommandArgs parsed,
		string? addins,
		string workingDirectory,
		bool enableMajorRollForward = false)
	{
		var args = new List<string>();

		args.Add("--httpPort");
		args.Add(parsed.HttpPort.ToString(CultureInfo.InvariantCulture));

		if (parsed.ParentPid > 0)
		{
			args.Add("--ppid");
			args.Add(parsed.ParentPid.ToString(CultureInfo.InvariantCulture));
		}
		else if (!string.IsNullOrWhiteSpace(parsed.IdeChannel))
		{
			// No explicit ppid was provided, but we have an IDE channel. Pass our own
			// PID so the host's ParentProcessObserver can detect when this CLI process
			// dies (which happens when the IDE kills its child processes on exit).
			// The caller (RunAsync) must keep this process alive for this to work —
			// see DevServerProcessHelper.RunDirectProcessAsync's await-host-exit path.
			args.Add("--ppid");
			args.Add(Environment.ProcessId.ToString(CultureInfo.InvariantCulture));
			_logger.LogDebug(
				"No --ppid provided; passing CLI PID {Pid} as ppid so host can self-terminate when IDE exits.",
				Environment.ProcessId);
		}

		if (!string.IsNullOrWhiteSpace(parsed.Solution))
		{
			args.Add("--solution");
			args.Add(parsed.Solution);
		}

		if (!string.IsNullOrWhiteSpace(parsed.IdeChannel))
		{
			args.Add("--ideChannel");
			args.Add(parsed.IdeChannel);
		}

		if (addins is not null)
		{
			args.Add("--addins");
			args.Add(addins.Length == 0 ? SafeModeAddInsValue : addins);
		}

		// Forward all pass-through args (e.g., --metadata-updates true)
		args.AddRange(parsed.PassthroughArgs);

		var startInfo = DevServerProcessHelper.CreateDotnetProcessStartInfo(
			hostPath, args, workingDirectory, redirectOutput: true, enableMajorRollForward: enableMajorRollForward);
		PlatformToken.HandOn(startInfo);
		return startInfo;
	}

	/// <summary>
	/// Builds host args for non-start commands (stop, list, cleanup) using the
	/// existing <c>--command=&lt;verb&gt;</c> controller mode path.
	/// </summary>
	public ProcessStartInfo BuildControllerModeArgs(
		string hostPath,
		string[] originalArgs,
		string workingDirectory,
		string? addins,
		bool enableMajorRollForward = false)
	{
		var command = originalArgs.Length > 0 ? originalArgs[0] : "start";
		var args = new List<string> { $"--command={command}" };
		for (int i = 1; i < originalArgs.Length; i++)
		{
			args.Add(originalArgs[i]);
		}

		if (addins is not null)
		{
			args.Add("--addins");
			args.Add(addins.Length == 0 ? SafeModeAddInsValue : addins);
		}

		return DevServerProcessHelper.CreateDotnetProcessStartInfo(
			hostPath, args, workingDirectory, redirectOutput: true, enableMajorRollForward: enableMajorRollForward);
	}

	/// <summary>
	/// Orchestrates the full start lifecycle:
	/// 1. Check for existing servers (by solution, then by port)
	/// 2. Rebind IDE channel if reusing an existing server
	/// 3. Allocate port if needed
	/// 4. Spawn host in direct mode
	/// 5. Wait for readiness
	/// </summary>
	public async Task<int> RunAsync(
		string hostPath,
		string[] originalArgs,
		string workingDirectory,
		string? addins,
		string? resolvedSolutionPath = null,
		bool enableMajorRollForward = false)
	{
		var parsed = ParseStartArgs(originalArgs);

		// Fall back to auto-discovered solution when --solution not in CLI args
		if (string.IsNullOrWhiteSpace(parsed.Solution) && !string.IsNullOrWhiteSpace(resolvedSolutionPath))
		{
			parsed = parsed with { Solution = resolvedSolutionPath };
		}

		var leftovers = new HashSet<int>();

		// Check for existing server by solution
		if (!string.IsNullOrWhiteSpace(parsed.Solution))
		{
			var existing = _lookup.FindBySolution(parsed.Solution);
			if (existing is not null)
			{
				if (DevServerProcessHelper.IsOrphanedServer(existing.Value.ParentProcessId))
				{
					_logger.LogInformation(
						"Found existing DevServer (PID {Pid}, Port {Port}) but it is orphaned (ppid={Ppid}). Replacing it.",
						existing.Value.ProcessId, existing.Value.Port, existing.Value.ParentProcessId);
					EnsureSameSignInWhenUnparented(existing.Value);
					leftovers.Add(existing.Value.ProcessId);
				}
				else
				{
					EnsureSameSignIn(existing.Value);
					if (!string.IsNullOrWhiteSpace(parsed.IdeChannel))
					{
						_logger.LogInformation(
							"DevServer already running for solution (PID {Pid}, Port {Port}). Rebinding IDE channel.",
							existing.Value.ProcessId, existing.Value.Port);

						var rebound = await _rebindIdeChannel(existing.Value.Port, parsed.IdeChannel);
						if (rebound)
						{
							await TryUpdateCsprojUserAsync(parsed.Solution, existing.Value.Port);
						}

						return rebound ? 0 : 1;
					}

					_logger.LogInformation(
						"DevServer already running for solution (PID {Pid}, Port {Port}). Reusing.",
						existing.Value.ProcessId, existing.Value.Port);
					return 0;
				}
			}
		}

		// Check for existing server by port
		if (parsed.HttpPort > 0)
		{
			var existing = _lookup.FindByPort(parsed.HttpPort);
			if (existing is not null)
			{
				if (DevServerProcessHelper.IsOrphanedServer(existing.Value.ParentProcessId))
				{
					_logger.LogInformation(
						"Found existing DevServer on port {Port} (PID {Pid}) but it is orphaned (ppid={Ppid}). Replacing it.",
						parsed.HttpPort, existing.Value.ProcessId, existing.Value.ParentProcessId);
					EnsureSameSignInWhenUnparented(existing.Value);
					leftovers.Add(existing.Value.ProcessId);
				}
				else
				{
					EnsureSameSignIn(existing.Value);
					StopLeftovers(leftovers);
					if (!string.IsNullOrWhiteSpace(parsed.IdeChannel))
					{
						_logger.LogInformation(
							"DevServer already running on port {Port} (PID {Pid}). Rebinding IDE channel.",
							parsed.HttpPort, existing.Value.ProcessId);

						var rebound = await _rebindIdeChannel(parsed.HttpPort, parsed.IdeChannel);
						if (rebound && !string.IsNullOrWhiteSpace(existing.Value.SolutionPath))
						{
							await TryUpdateCsprojUserAsync(existing.Value.SolutionPath, parsed.HttpPort);
						}

						return rebound ? 0 : 1;
					}

					_logger.LogInformation(
						"DevServer already running on port {Port} (PID {Pid}). Reusing.",
						parsed.HttpPort, existing.Value.ProcessId);
					return 0;
				}
			}
		}

		// After the reuse paths, so a devserver signed in otherwise is refused with its own exit code (8) first,
		// and before a leftover devserver is stopped, so a refusal leaves it running.
		HostTokenSupport.EnsureAllows(hostPath, HostTokenSupport.SplitAddIns(HostTokenSupport.EffectiveAddIns(addins, parsed.PassthroughArgs)), _logger);
		StopLeftovers(leftovers);

		// Ensure Uno.UI.RemoteControl.Host.exe has a Private+Domain inbound Allow rule
		// on Windows.  CreateNoWindow=true on the host process suppresses the Windows
		// Firewall dialog, so the rule is never created automatically.  The check is
		// by rule display name (idempotent); the UAC prompt appears once per display-name
		// lifetime.  After a package upgrade the old rule is found and no new prompt
		// appears — the user must delete the old rule to re-trigger it.
		// See spec-appendix-k-windows-firewall.md.
		if (OperatingSystem.IsWindows() && hostPath.EndsWith(".exe", StringComparison.OrdinalIgnoreCase))
		{
			// Canonicalize before passing to the firewall helper so that path traversal
			// sequences (e.g. C:\legit\..\evil.exe) are resolved before validation.
			var canonicalHostPath = Path.GetFullPath(hostPath);
			await WindowsFirewallHelper.EnsureFirewallRuleAsync(canonicalHostPath, _logger, CancellationToken.None);
		}

		// Allocate port if needed
		var effectivePort = parsed.HttpPort;
		if (effectivePort == 0)
		{
			effectivePort = AllocateTcpPort();
			_logger.LogDebug("Allocated TCP port {Port}", effectivePort);
		}

		var effectiveParsed = parsed with { HttpPort = effectivePort };

		// Update .csproj.user so the running app can discover the DevServer port
		if (!string.IsNullOrWhiteSpace(effectiveParsed.Solution))
		{
			await TryUpdateCsprojUserAsync(effectiveParsed.Solution, effectivePort);
		}

		// Build direct-mode args and spawn
		var startInfo = BuildDirectLaunchArgs(hostPath, effectiveParsed, addins, workingDirectory, enableMajorRollForward: enableMajorRollForward);

		_logger.LogInformation("Starting DevServer in direct mode: {Command} {Args}",
			startInfo.FileName, startInfo.Arguments);

		var result = await _spawnProcess(startInfo);

		if (ShouldRetryInSafeMode(result, addins, effectiveParsed.Solution))
		{
			_logger.LogWarning(
				"The DevServer host crashed during startup (exit code {HostExitCode}) before becoming ready — most often a " +
				"broken add-in dependency. Retrying once in safe mode with add-ins disabled: Hot Reload stays available, " +
				"but IDE add-ins (Hot Design, Uno Settings) are unavailable for this session. See the host output above for details.",
				result.HostExitCode);

			var safeModeStartInfo = BuildDirectLaunchArgs(
				hostPath, effectiveParsed, SafeModeAddInsValue, workingDirectory, enableMajorRollForward: enableMajorRollForward);

			var safeModeResult = await _spawnProcess(safeModeStartInfo);

			if (safeModeResult.ExitCode == 0)
			{
				_logger.LogWarning(
					"DevServer started in safe mode (add-ins disabled). Fix the add-in failure above to restore full functionality.");
			}
			else
			{
				_logger.LogError(
					"DevServer failed to start even in safe mode, so the crash is not add-in related. See the host output above for details.");
			}

			return safeModeResult.ExitCode;
		}

		return result.ExitCode;
	}

	/// <summary>
	/// A safe-mode retry is worthwhile only when the host process died before becoming
	/// ready (a startup crash, not a readiness timeout) AND the launch would actually
	/// have loaded add-ins — either pre-resolved paths or MSBuild discovery via the
	/// solution. <see cref="SafeModeAddInsValue"/> itself yields zero paths, so a
	/// safe-mode launch can never trigger a second retry.
	/// </summary>
	internal static bool ShouldRetryInSafeMode(DirectSpawnResult result, string? addins, string? solution)
		=> result.Failure == DirectSpawnFailure.DiedBeforeReady
			&& WouldLoadAddIns(addins, solution);

	private static bool WouldLoadAddIns(string? addins, string? solution)
		=> addins is not null
			? addins.Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).Length > 0
			: solution is not null;

	private async Task TryUpdateCsprojUserAsync(string? solution, int port)
	{
		if (string.IsNullOrWhiteSpace(solution))
		{
			return;
		}

		try
		{
			await CsprojUserGenerator.SetCsprojUserPort(solution, port);
		}
		catch (Exception ex)
		{
			_logger.LogWarning(ex, "Failed to update .csproj.user for solution {Solution}: {Message}", solution, ex.Message);
		}
	}

	private static int AllocateTcpPort()
	{
		var tcp = new TcpListener(IPAddress.Any, 0) { ExclusiveAddressUse = true };
		tcp.Start();
		var port = ((IPEndPoint)tcp.LocalEndpoint).Port;
		tcp.Stop();
		return port;
	}

	/// <summary>A running devserver is reused only with this process's sign-in; one whose parent exited is replaced instead.</summary>
	/// <exception cref="CommandExitException">The devserver runs with another sign-in.</exception>
	private static void EnsureSameSignIn((int ProcessId, int Port, string? SolutionPath, int ParentProcessId, string? CredentialFingerprint) existing)
	{
		if (!PlatformToken.IsSameSignIn(existing.CredentialFingerprint))
		{
			throw new CommandExitException(
				PlatformToken.SignInMismatchExitCode, PlatformToken.SignInMismatchMessage(existing.ProcessId, existing.Port));
		}
	}

	/// <summary>A devserver started without a parent, such as by a plain <c>start</c>, is only replaced with this process's sign-in.</summary>
	/// <exception cref="CommandExitException">The devserver runs with another sign-in.</exception>
	private static void EnsureSameSignInWhenUnparented((int ProcessId, int Port, string? SolutionPath, int ParentProcessId, string? CredentialFingerprint) existing)
	{
		if (existing.ParentProcessId <= 0)
		{
			EnsureSameSignIn(existing);
		}
	}

	private void StopLeftovers(IEnumerable<int> leftovers)
	{
		foreach (var leftover in leftovers)
		{
			TryKillProcess(leftover);
		}
	}

	private void TryKillProcess(int processId)
	{
		try
		{
			var process = Process.GetProcessById(processId);
			if (!process.HasExited)
			{
				process.Kill();
				_logger.LogDebug("Killed orphaned DevServer process {Pid}.", processId);
			}
		}
		catch (Exception ex)
		{
			_logger.LogWarning(ex, "Failed to kill orphaned DevServer process {Pid}: {Message}", processId, ex.Message);
		}
	}
}
