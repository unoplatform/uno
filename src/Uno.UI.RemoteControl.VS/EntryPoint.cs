using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Reflection;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using EnvDTE;
using EnvDTE80;
using Microsoft;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Internal.VisualStudio.Shell;
using Microsoft.VisualStudio.Imaging;
using Microsoft.VisualStudio.Shell;
using Microsoft.VisualStudio.Shell.Interop;
using Uno.IDE;
using Uno.UI.Helpers;
using Uno.UI.RemoteControl.Messaging.IdeChannel;
using Uno.UI.RemoteControl.VS.DebuggerHelper;
using Uno.UI.RemoteControl.VS.Helpers;
using Uno.UI.RemoteControl.VS.IdeChannel;
using Uno.UI.RemoteControl.VS.Notifications;
using Uno.UI.RemoteControl.VS.AppLaunch;
using ILogger = Uno.UI.RemoteControl.VS.Helpers.ILogger;
using Task = System.Threading.Tasks.Task;
using VsThreading = Microsoft.VisualStudio.Threading;
using _udeiMsg = Uno.UI.RemoteControl.Messaging.IdeChannel.DevelopmentEnvironmentStatusIdeMessage;

#pragma warning disable VSTHRD010
#pragma warning disable VSTHRD109

namespace Uno.UI.RemoteControl.VS;

// System.IAsyncDisposable for modern callers, the VS-Threading flavor as the binding-redirect-free probe target
// for the VSIX, and IDisposable for VSIX versions that only know the synchronous contract.
public partial class EntryPoint : IDisposable, IAsyncDisposable, VsThreading.IAsyncDisposable
{
	private const string UnoPlatformOutputPane = "Uno Platform";
	private const string RemoteControlServerPortProperty = "UnoRemoteControlPort";
	private const string UnoVSExtensionLoadedProperty = "_UnoVSExtensionLoaded";
	private static readonly TimeSpan InitializationJoinTimeout = TimeSpan.FromSeconds(5);

	private readonly CancellationTokenSource _ct = new();
	private readonly VsThreading.JoinableTask _initialization;
	private readonly VsThreading.AsyncLazy<bool> _disposal;
	private readonly DTE _dte;
	private readonly DTE2 _dte2;
	private readonly string _toolsPath;
	private readonly AsyncPackage _asyncPackage;
	private Action<string>? _debugAction;
	private Action<string>? _infoAction;
	private Action<string>? _verboseAction;
	private Action<string>? _warningAction;
	private Action<string>? _errorAction;
	private int _msBuildLogLevel;
	private (System.Diagnostics.Process process, int port, CancellationTokenSource attachedServices)? _devServer;
	private SemaphoreSlim _devServerGate = new(1);
	private IServiceProvider? _visualStudioServiceProvider;
	private bool _closing;
	private VsixChannel? _vsixChannel;
	private IdeChannelClient? _ideChannelClient;
	private ProfilesObserver? _debuggerObserver;
	private InfoBarFactory? _infoBarFactory;
	private GlobalJsonObserver? _globalJsonObserver;
	private _dispSolutionEvents_BeforeClosingEventHandler? _closeHandler;
	private _dispBuildEvents_OnBuildBeginEventHandler? _onBuildBeginHandler;
	private _dispBuildEvents_OnBuildDoneEventHandler? _onBuildDoneHandler;
	private _dispBuildEvents_OnBuildProjConfigBeginEventHandler? _onBuildProjConfigBeginHandler;
	private UnoMenuCommand? _unoMenuCommand;
	private IUnoDevelopmentEnvironmentIndicator? _udei;
	private VsAppLaunchIdeBridge? _appLaunchIdeBridge;
	private VsAppLaunchStateConsumer? _appLaunchStateConsumer;
	private readonly CompositeCommandHandler _commands;
	private readonly VisualStudioFileUpdater _fileUpdater;

	// Legacy API v2
	public EntryPoint(
		DTE2 dte2
		, string toolsPath
		, AsyncPackage asyncPackage
		, Action<Func<Task<Dictionary<string, string>>>> globalPropertiesProvider
		, Func<Task> globalPropertiesChanged)
	{
		_dte = dte2 as DTE;
		_dte2 = dte2;
		_toolsPath = toolsPath;
		_asyncPackage = asyncPackage;
		_commands = new(new Logger(this), ("VS.RC", CommonCommandHandlers.OpenBrowser), ("Dev Server", new DevServerCommandHandler(this)));
		_fileUpdater = new VisualStudioFileUpdater(_dte, _dte2, asyncPackage, () => _ideChannelClient, msg => _debugAction?.Invoke(msg), _ct.Token);
		_disposal = new(DisposeCoreAsync, asyncPackage.JoinableTaskFactory);

		_initialization = asyncPackage.JoinableTaskFactory.RunAsync(() => RunInitializationAsync(ct =>
		{
			globalPropertiesProvider(OnProvideGlobalPropertiesAsync);

			return Task.FromResult<IServiceProvider>(new SimpleServiceProvider(new Logger(this)));
		}));
	}

	// Current API v3
	public EntryPoint(
		DTE2 dte2,
		string toolsPath,
		AsyncPackage asyncPackage,
		string vsixChannelHandle)
	{
		_dte = dte2 as DTE;
		_dte2 = dte2;
		_toolsPath = toolsPath;
		_asyncPackage = asyncPackage;
		_commands = new(new Logger(this), ("VS.RC", CommonCommandHandlers.OpenBrowser), ("Dev Server", new DevServerCommandHandler(this)));
		_fileUpdater = new VisualStudioFileUpdater(_dte, _dte2, asyncPackage, () => _ideChannelClient, msg => _debugAction?.Invoke(msg), _ct.Token);
		_disposal = new(DisposeCoreAsync, asyncPackage.JoinableTaskFactory);

		_initialization = asyncPackage.JoinableTaskFactory.RunAsync(() => RunInitializationAsync(async ct =>
		{
			_vsixChannel = await VsixChannel.ConnectAsync(
				vsixChannelHandle,
				remoteServices: [
					typeof(Uno.IDE.IUnoDevelopmentEnvironmentIndicator)
				],
				localServices: [
					(typeof(Uno.IDE.IGlobalPropertiesProvider), new GlobalPropertiesProvider(OnProvideGlobalPropertiesAsync)),
					(typeof(Uno.IDE.ICommandHandler), _commands)
				],
				new Logger(this),
				ct);

			return _vsixChannel.Services;
		}));
	}

	private async Task RunInitializationAsync(Func<CancellationToken, Task<IServiceProvider>> connectServices)
	{
		try
		{
			var services = await connectServices(_ct.Token);
			await InitializeAsync(_asyncPackage, services, _ct.Token);
		}
		catch (OperationCanceledException) when (_ct.IsCancellationRequested)
		{
			// Disposed before initialization completed.
		}
		catch (Exception e)
		{
			LogLifecycle($"Failed to initialize Remote Control entry point: {e}");
		}
	}

	private async Task InitializeAsync(AsyncPackage asyncPackage, IServiceProvider services, CancellationToken ct)
	{
		await asyncPackage.JoinableTaskFactory.SwitchToMainThreadAsync(ct);
		ct.ThrowIfCancellationRequested();

		SetupOutputWindow();
		_udei = services.GetService<IUnoDevelopmentEnvironmentIndicator>();

		_closeHandler = () => SolutionEvents_BeforeClosing();
		_dte.Events.SolutionEvents.BeforeClosing += _closeHandler;

		_onBuildBeginHandler = (s, a) => _ = EnsureServerAsync();
		_dte.Events.BuildEvents.OnBuildBegin += _onBuildBeginHandler;

		_onBuildDoneHandler = (s, a) => _ = EnsureServerAsync();
		_dte.Events.BuildEvents.OnBuildDone += _onBuildDoneHandler;

		_onBuildProjConfigBeginHandler = (string project, string projectConfig, string platform, string solutionConfig) => _ = UpdateProjectsAsync();
		_dte.Events.BuildEvents.OnBuildProjConfigBegin += _onBuildProjConfigBeginHandler;

		await InitializeAppLaunchTrackingAsync(asyncPackage);

		// Start the RC server early, as iOS and Android projects capture the globals early
		// and don't recreate it unless out-of-process msbuild.exe instances are terminated.
		//
		// This will can possibly be removed when all projects are migrated to the sdk project system.
		_ = UpdateProjectsAsync();

		_debuggerObserver = new ProfilesObserver(
			asyncPackage
			, _dte
			, (previous, newFramework) => OnDebugFrameworkChangedAsync(previous, newFramework)
			, OnDebugProfileChangedAsync
			, OnStartupProjectChangedAsync
			, _debugAction);

		if (await _asyncPackage.GetServiceAsync(typeof(SVsShell)) is IVsShell shell
			&& await _asyncPackage.GetServiceAsync(typeof(SVsInfoBarUIFactory)) is IVsInfoBarUIFactory infoBarFactory)
		{
			_infoBarFactory = new InfoBarFactory(asyncPackage, infoBarFactory, shell);

			// Its own factory, never disposed: the "restart Visual Studio" InfoBar stays relevant after the solution closes.
			var restartInfoBarFactory = new InfoBarFactory(asyncPackage, infoBarFactory, shell);
			_globalJsonObserver = new GlobalJsonObserver(asyncPackage, _dte, restartInfoBarFactory, _debugAction, _infoAction, _warningAction, _errorAction);
		}

		_ = _debuggerObserver.ObserveProfilesAsync();

		TelemetryHelper.DataModelTelemetrySession.AddSessionChannel(new TelemetryEventListener(this));
	}

	private async Task InitializeAppLaunchTrackingAsync(AsyncPackage asyncPackage)
	{
		// Initialize App Launch tracking (Play/Build events → state machine)
		var stateService = new VsAppLaunchStateService<AppLaunchDetails>();
		stateService.StateChanged += (s, e) =>
		{
			var key = e.StateDetails is var d ? d.StartupProjectPath : null;
			_debugAction?.Invoke($"[AppLaunch] {e.Previous} -> {e.Current} key={key}");
		};

		var packageVersion = GetAssemblyVersion();
		var ideVersion = GetIdeVersion();

		_appLaunchIdeBridge = await VsAppLaunchIdeBridge.CreateAsync(asyncPackage, _dte2, stateService);
		_appLaunchStateConsumer = await VsAppLaunchStateConsumer.CreateAsync(asyncPackage, stateService, () => _ideChannelClient, packageVersion, ideVersion);
	}

	private Task<Dictionary<string, string>> OnProvideGlobalPropertiesAsync()
	{
		Dictionary<string, string> properties = new()
		{
			[UnoVSExtensionLoadedProperty] = "true"
		};

		return Task.FromResult(properties);
	}

	[MemberNotNull(
		nameof(_debugAction)
		, nameof(_infoAction)
		, nameof(_verboseAction)
		, nameof(_warningAction)
		, nameof(_errorAction))]
	private void SetupOutputWindow()
	{
		var ow = _dte2.ToolWindows.OutputWindow;

		_msBuildLogLevel = _dte2.GetMSBuildOutputVerbosity();

		// Add a new pane to the Output window.
		var owPane = ow
			.OutputWindowPanes
			.OfType<OutputWindowPane>()
			.FirstOrDefault(p => p.Name == UnoPlatformOutputPane);

		if (owPane == null)
		{
			owPane = ow
				.OutputWindowPanes
				.Add(UnoPlatformOutputPane);
		}

		_debugAction = s =>
		{
			if (!_closing && _msBuildLogLevel >= 3 /* MSBuild Log Detailed */)
			{
				WriteToPane($"[DEBUG][{DateTime.Now:HH:mm:ss.ff}] " + s + "\r\n");
			}
		};
		_infoAction = s =>
		{
			if (!_closing && _msBuildLogLevel >= 2 /* MSBuild Log Normal */)
			{
				WriteToPane($"[INFO][{DateTime.Now:HH:mm:ss.ff}] " + s + "\r\n");
			}
		};
		_verboseAction = s =>
		{
			if (!_closing && _msBuildLogLevel >= 4 /* MSBuild Log Diagnostic */)
			{
				WriteToPane($"[VERBOSE][{DateTime.Now:HH:mm:ss.ff}] " + s + "\r\n");
			}
		};
		_warningAction = s =>
		{
			if (!_closing && _msBuildLogLevel >= 1 /* MSBuild Log Minimal */)
			{
				WriteToPane($"[WARNING][{DateTime.Now:HH:mm:ss.ff}] " + s + "\r\n");
			}
		};
		_errorAction = e =>
		{
			if (!_closing && _msBuildLogLevel >= 0 /* MSBuild Log Quiet */)
			{
				WriteToPane($"[ERROR][{DateTime.Now:HH:mm:ss.ff}] " + e + "\r\n");
			}
		};

		_infoAction($"Uno Remote Control initialized ({GetAssemblyVersion()})");

		void WriteToPane(string line)
		{
			try
			{
				owPane.OutputString(line);
			}
			catch
			{
				// The pane is UI-thread-affine COM but callers log from any thread: a lost line must not abort their work.
			}
		}
	}

	private string GetAssemblyVersion()
	{
		var assembly = GetType().GetTypeInfo().Assembly;

		if (assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>() is { } aiva)
		{
			return aiva.InformationalVersion;
		}
		else if (assembly.GetCustomAttribute<AssemblyVersionAttribute>() is { } ava)
		{
			return ava.Version;
		}
		else
		{
			return "Unknown";
		}
	}

	private string GetIdeVersion()
	{
		try
		{
			// DTE2.Version gives the Visual Studio version (e.g., "17.0" for VS 2022)
			var vsVersion = _dte2?.Version;
			if (!string.IsNullOrEmpty(vsVersion))
			{
				return $"vswin-{vsVersion}";
			}
		}
		catch
		{
			// Swallow any exceptions when retrieving VS version
		}

		return "vswin";
	}

	private async Task UpdateProjectsAsync()
	{
		try
		{
			await EnsureServerAsync();
		}
		catch (Exception e)
		{
			_debugAction?.Invoke($"UpdateProjectsAsync failed: {e}");
		}
	}

	private void SolutionEvents_BeforeClosing()
	{
		_closing = true;

		// Everything is bound to the closing solution, and legacy VSIX versions never dispose us explicitly.
		Dispose();
	}

	private int GetDotnetMajorVersion()
	{
		var result = ProcessHelpers.RunProcess("dotnet", "--version", Path.GetDirectoryName(_dte.Solution.FileName));

		if (result.exitCode != 0)
		{
			throw new InvalidOperationException($"Unable to detect current dotnet version (\"dotnet --version\" exited with code {result.exitCode})");
		}

		if (result.output.Contains("."))
		{
			if (int.TryParse(result.output.Substring(0, result.output.IndexOf('.')), out int majorVersion))
			{
				return majorVersion;
			}
		}

		throw new InvalidOperationException($"Unable to detect current dotnet version (\"dotnet --version\" returned \"{result.output}\")");
	}

	private async Task OnStartupProjectChangedAsync()
	{
		if (_dte.Solution.SolutionBuild.StartupProjects is null)
		{
			// The user unloaded all projects, we need to reset the state
			_isFirstProfileTfmChange = true;
		}

		if (!await HasUnoTargetFrameworkInStartupProjectAsync() && _debuggerObserver is not null)
		{
			_debugAction?.Invoke($"The user setting is not yet initialized, aligning framework and profile");

			// The user settings file is not available, we have created the
			// file, but we also need to align the profile.
			string currentActiveDebugFramework = "";

			var hasTargetFramework = _debuggerObserver
				.UnconfiguredProject
				?.Services
				.ActiveConfiguredProjectProvider
				?.ActiveConfiguredProject
				?.ProjectConfiguration
				.Dimensions
				.TryGetValue("TargetFramework", out currentActiveDebugFramework) ?? false;

			if (hasTargetFramework)
			{
				await OnDebugFrameworkChangedAsync(null, currentActiveDebugFramework, true);
			}
		}

		// We make sure to trigger the `EnsureServerAsync` as we write the port in the user file of the startup project.
		await EnsureServerAsync();
	}

	private async Task EnsureServerAsync()
	{
		var devServerCt = default(CancellationTokenSource);
		if (IsDisposed || _closing)
		{
			return;
		}

		_debugAction?.Invoke($"Starting server (tid:{Environment.CurrentManagedThreadId})");

		// As Android projects are "library", we cannot filter on "Application" projects.
		// Instead, we persist the port only in the current startup projects ... and we make sure to re-write it when the startup project changes (cf. OnStartupProjectChangedAsync).
		const ProjectAttribute persistenceFilter = ProjectAttribute.Startup;

		await _devServerGate.WaitAsync();
		try
		{
			var persistedPorts = (await _dte
				.GetProjectUserSettingsAsync(_asyncPackage, RemoteControlServerPortProperty, persistenceFilter))
				.Distinct(StringComparer.OrdinalIgnoreCase)
				.Select(str => int.TryParse(str, out var p) ? p : -1)
				.ToArray();
			var persistedPort = persistedPorts.FirstOrDefault(p => p > 0);

			var port = _devServer?.port ?? persistedPort;
			// Determine if the port configuration is incorrect:
			// - Either no ports or multiple ports are persisted (`persistedPorts is { Length: 0 or > 1 }`).
			// - Or the currently used port (`port`) does not match the persisted port (`persistedPort`).
			var portMisConfigured = persistedPorts is { Length: 0 or > 1 } || port != persistedPort;

			if (_devServer is { process.HasExited: false })
			{
				if (portMisConfigured)
				{
					_debugAction?.Invoke($"Server already running on port {_devServer?.port}, but port is not configured properly on all projects. Updating it ...");

					// The dev-server is already running, but at least one project is not configured properly
					// (This can happen when a project is being added to the solution while opened - Reminder: This EnsureServerAsync is invoked each time a project is built)
					// We make sure to set the current port for **all** projects.
					await _dte.SetProjectUserSettingsAsync(_asyncPackage, RemoteControlServerPortProperty, port.ToString(CultureInfo.InvariantCulture), persistenceFilter);
				}
				else
				{
					_debugAction?.Invoke($"Server already running on port {_devServer?.port}");
				}

				return;
			}

			// External-host detection: another launcher (the CLI-driven flow in the uno.studio
			// VS extension, or — once they ship — the VS Code / Rider plugins) may have already
			// spawned a DevServer host for this solution under the same devenv. Without this
			// probe, EnsureServerAsync would unconditionally spawn a second host, leaving the
			// user with two phantom processes serving the same solution on different ports.
			//
			// This is "Phase 1": detect-and-skip. Full adoption (connecting our IdeChannelClient
			// to the existing host's pipe) is gated on the disco payload exposing `ideChannelId`
			// reliably for active servers — currently it's null in the field. When that lands,
			// this branch can also wire `_ideChannelClient` and keep IDE-channel features
			// (UDEI status, command routing) working through the adopted host.
			var solutionPath = _dte.Solution?.FullName;
			if (!string.IsNullOrEmpty(solutionPath))
			{
				var discovery = new Helpers.DevServerHostDiscovery();
				var existing = await discovery.TryFindHostAsync(
					solutionPath!,
					System.Diagnostics.Process.GetCurrentProcess().Id,
					_ct.Token).ConfigureAwait(true);

				if (existing is not null)
				{
					_debugAction?.Invoke(
						$"Skipping in-process DevServer spawn: an external host (PID {existing.ProcessId}) " +
						$"is already serving '{solutionPath}' on port {existing.Port}. " +
						$"IDE-channel features wired by this EntryPoint will be inactive until disco surfaces ideChannelId (Phase 2).");

					// Adopt the external host's port so build events don't keep proposing the
					// previously-persisted (or freshly-picked) port. This avoids a port flip on
					// every project rebuild while an external host owns the slot.
					if (port != existing.Port)
					{
						await _dte.SetProjectUserSettingsAsync(
							_asyncPackage,
							RemoteControlServerPortProperty,
							existing.Port.ToString(CultureInfo.InvariantCulture),
							persistenceFilter).ConfigureAwait(true);
					}

					return;
				}
			}

			// Safety: Cancel previous services! (Should have already been cancelled by the exit handler);
			_devServer?.attachedServices.Cancel();

			devServerCt = CancellationTokenSource.CreateLinkedTokenSource(_ct.Token);
			if (_udei is not null)
			{
				await _udei.NotifyAsync(_udeiMsg.DevServer.Starting, devServerCt.Token);
			}

			if (EnsureTcpPort(ref port) || portMisConfigured)
			{
				// The port has changed, or all application projects does not have the same port number (or is not configured), we update port in *all* user files
				await _dte.SetProjectUserSettingsAsync(_asyncPackage, RemoteControlServerPortProperty, port.ToString(CultureInfo.InvariantCulture), persistenceFilter);
			}

			_debugAction?.Invoke($"Using available port {port}");

			// Teardown may have started while the awaits above were pending; do not spawn a host nobody will stop.
			if (_ct.IsCancellationRequested)
			{
				return;
			}

			var version = GetDotnetMajorVersion();
			if (version < 7)
			{
				throw new InvalidOperationException($"Unsupported dotnet version ({version}) detected");
			}

			var pipeGuid = Guid.NewGuid();

			var hostBinPath = Path.Combine(_toolsPath, "host", $"net{version}.0", "Uno.UI.RemoteControl.Host.dll");
			var arguments = $"\"{hostBinPath}\" --httpPort {port} --ppid {System.Diagnostics.Process.GetCurrentProcess().Id} --ideChannel \"{pipeGuid}\" --solution \"{_dte.Solution!.FullName}\"";
			var pi = new ProcessStartInfo("dotnet", arguments)
			{
				UseShellExecute = false,
				CreateNoWindow = true,
				WindowStyle = ProcessWindowStyle.Hidden,
				WorkingDirectory = Path.Combine(_toolsPath, "host"),

				// redirect the output
				RedirectStandardOutput = true,
				RedirectStandardError = true
			};

			var devServer = new System.Diagnostics.Process { EnableRaisingEvents = true };
			_devServer = (devServer, port, devServerCt);

			// hookup the event handlers to capture the data that is received
			devServer.OutputDataReceived += (sender, args) => _debugAction?.Invoke(args.Data);
			devServer.ErrorDataReceived += (sender, args) => _errorAction?.Invoke(args.Data);

			devServer.StartInfo = pi;
			devServer.Exited += (sender, args) => _ = OnExitAsync();

			if (devServer.Start())
			{
				// start our event pumps
				devServer.BeginOutputReadLine();
				devServer.BeginErrorReadLine();

				_ideChannelClient = new IdeChannelClient(pipeGuid, new Logger(this));
				_ = TrackConnectionTimeoutAsync(_ideChannelClient);
				_ideChannelClient.OnMessageReceived += OnMessageReceivedAsync;
				_ideChannelClient.Connected += OnIdeChannelConnected;
				_ideChannelClient.ConnectToHost();

				// The host exited, was replaced or stopped: nothing will serve this pipe, stop waiting for it. This registration is the only disposer of the client.
				// This runs inside devServerCt.Cancel() (OnExitAsync, StopDevServer): it must not throw, or the restart or the kill would be skipped.
				var ideChannelClient = _ideChannelClient;
				devServerCt.Token.Register(() =>
				{
					try
					{
						ideChannelClient.Dispose();
					}
					catch (Exception e)
					{
						_debugAction?.Invoke($"Failed to dispose the IDE channel client: {e.Message}");
					}
				});

				// Use scoped DI instead of this!
				var remoteCommands = new IdeChannelCommandHandler(_ideChannelClient);
				_commands.Register("Send to Dev Server", remoteCommands);
				devServerCt.Token.Register(() =>
				{
					_commands.Unregister(remoteCommands);
					remoteCommands.Dispose();
				});
			}
			else
			{
				_devServer = null;
				devServerCt.Cancel();
				throw new InvalidOperationException("Failed to start dev-server process");
			}
		}
		catch (Exception e)
		{
			_errorAction?.Invoke($"Failed to start server: {e}");
			if (_udei is not null)
			{
				await _udei.NotifyAsync(_udeiMsg.DevServer.Failed(e), _ct.Token);
			}
			devServerCt?.Cancel();
		}
		finally
		{
			_devServerGate.Release();
		}

		async Task TrackConnectionTimeoutAsync(IdeChannelClient ideChannel)
		{
			// The dev-server is expected to connect back to the IDE as soon as possible, 10sec should be more than enough.
			await Task.Delay(10_000, devServerCt.Token);
			if (ideChannel.MessagesReceivedCount is 0 && _udei is not null && !devServerCt.IsCancellationRequested)
			{
				await _udei.NotifyAsync(_udeiMsg.DevServer.Timeout, devServerCt.Token);
			}
		}

		async Task OnExitAsync()
		{
			// Abort attached services
			devServerCt.Cancel();

			if (_closing || _ct.IsCancellationRequested)
			{
				_debugAction?.Invoke($"Remote Control server exited ({_devServer?.process.ExitCode}) and won't be restarted as solution is closing.");
				return;
			}

			// If not closing, restart!
			if (_udei is not null)
			{
				await _udei.NotifyAsync(_udeiMsg.DevServer.Restarting, _ct.Token);
			}

			_debugAction?.Invoke($"Remote Control server exited ({_devServer?.process.ExitCode}). It will restart in 5sec.");

			await Task.Delay(5000, _ct.Token);

			if (_closing || _ct.IsCancellationRequested)
			{
				_debugAction?.Invoke($"Remote Control server will not be restarted as solution is closing.");
				return;
			}

			await EnsureServerAsync();
		}
	}

	private void StopDevServer()
	{
		if (_devServer is { process: var devServer, attachedServices: var ct })
		{
			try
			{
				try
				{
					// First, so that no other failure can leave the host process running.
					if (!devServer.HasExited)
					{
						devServer.Kill();
					}
				}
				finally
				{
					ct.Cancel();
				}

				_debugAction?.Invoke($"Terminated Remote Control server (pid: {devServer.Id})");
			}
			catch (Exception e)
			{
				LogLifecycle($"Failed to terminate Remote Control server: {e}");
			}
			finally
			{
				_ideChannelClient?.Dispose();
				_ideChannelClient = null;
				_devServer = null;
			}
		}
	}

	public async Task RestartDevServerAsync(CancellationToken ct)
	{
		StopDevServer();

		await EnsureServerAsync();
	}

	private void OnIdeChannelConnected(object sender, EventArgs e) =>
		// As we're here, we know that the devserver has started properly
		_ = SetupMcpAsync(_ct.Token);


	private async Task OnMessageReceivedAsync(object? sender, IdeMessage devServerMessage)
	{
		try
		{
			switch (devServerMessage)
			{
				case AddMenuItemRequestIdeMessage amir:
					await OnAddMenuItemRequestedAsync(sender, amir);
					break;
				case ForceHotReloadIdeMessage fhr:
					await OnForceHotReloadRequestedAsync(fhr);
					break;
				case UpdateFileIdeMessage ufm:
					await OnUpdateFileRequestedAsync(ufm);
					break;
				case UpdateFileRequestIdeMessage ufsm:
					await _fileUpdater.ProcessAsync(ufsm);
					break;
				case NotificationRequestIdeMessage nr:
					await OnNotificationRequestedAsync(sender, nr);
					break;
				case DevelopmentEnvironmentStatusIdeMessage when _udei is null:
					_warningAction?.Invoke("Got an UDEI message, but there is no VSIX channel available. Please update Uno's extension in Visual Studio!");
					break;
				case DevelopmentEnvironmentStatusIdeMessage desm:
					await _udei.NotifyAsync(desm, CancellationToken.None);
					break;
				default:
					_debugAction?.Invoke($"Unknown message type {devServerMessage?.GetType()} from DevServer");
					break;
			}
		}
		catch (Exception e)
		{
			_debugAction?.Invoke($"Failed to handle IdeMessage with message {e.Message}");
		}
	}

	private async Task OnNotificationRequestedAsync(object? sender, NotificationRequestIdeMessage message)
	{
		await _asyncPackage.JoinableTaskFactory.SwitchToMainThreadAsync();

		if (await _asyncPackage.GetServiceAsync(typeof(SVsShell)) is IVsShell shell &&
			await _asyncPackage.GetServiceAsync(typeof(SVsInfoBarUIFactory)) is IVsInfoBarUIFactory infoBarFactory)
		{
			await CreateInfoBarAsync(message, shell, infoBarFactory);
		}
	}

	private async Task OnAddMenuItemRequestedAsync(object? sender, AddMenuItemRequestIdeMessage cr)
	{
		if (_ideChannelClient == null)
		{
			return;
		}

		if (_unoMenuCommand is not null)
		{
			//ignore when duplicated
			if (!_unoMenuCommand.CommandList.Contains(cr))
			{
				_unoMenuCommand.CommandList.Add(cr);
			}
		}
		else
		{
			_unoMenuCommand = await UnoMenuCommand.InitializeAsync(_asyncPackage, _ideChannelClient, cr);
		}
	}

	private async Task CreateInfoBarAsync(NotificationRequestIdeMessage e, IVsShell shell, IVsInfoBarUIFactory infoBarFactory)
	{
		if (_ideChannelClient is null || _infoBarFactory is null)
		{
			return;
		}

		var infoBar = await _infoBarFactory.CreateAsync(
			new InfoBarModel(
				new ActionBarTextSpan[] {
					new(e.Title, Bold: true),
					new(" " + e.Message)
				},
				e.Commands.Select(Commands => new ActionBarItem(Commands.Text, Commands.Name, ActionContext: Commands.Parameter, IsButton: true)).ToArray(),
				e.Kind == NotificationKind.Information ? KnownMonikers.StatusInformation : KnownMonikers.StatusError,
				isCloseButtonVisible: true));

		if (infoBar is not null)
		{
			infoBar.ActionItemClicked += (s, e) =>
			{
				_asyncPackage.JoinableTaskFactory.Run(async () =>
				{
					if (e.ActionItem is ActionBarItem action &&
						action.Name is { } command)
					{
						var cmd = new CommandRequestIdeMessage(
							System.Diagnostics.Process.GetCurrentProcess().Id,
							command,
							action.ActionContext?.ToString());

						await _ideChannelClient.SendToDevServerAsync(cmd, _ct.Token);

						infoBar.Close();
					}
				});
			};
			await infoBar.TryShowInfoBarUIAsync();
		}
	}

	private async Task OnForceHotReloadRequestedAsync(ForceHotReloadIdeMessage request)
	{
		try
		{
			// Programmatically trigger the "Apply Code Changes" command in Visual Studio.
			// Which will trigger the hot reload.
			_dte.ExecuteCommand("Debug.ApplyCodeChanges");

			// Send a message back to indicate that the request has been received and acted upon.
			if (_ideChannelClient is not null)
			{
				await _ideChannelClient.SendToDevServerAsync(new IdeResultMessage(request.CorrelationId, Result.Success()), _ct.Token);
			}
		}
		catch (Exception e) when (_ideChannelClient is not null)
		{
			await _ideChannelClient.SendToDevServerAsync(new IdeResultMessage(request.CorrelationId, Result.Fail(e)), _ct.Token);

			throw;
		}
	}

	private async Task OnUpdateFileRequestedAsync(UpdateFileIdeMessage request)
	{
		try
		{
			if (request.FileContent is { Length: > 0 } fileContent)
			{
				var filePath = Path.GetFullPath(request.FileFullName);

				// Single-file (non-batched) path: apply and persist immediately by running the
				// returned step inline (the batched path defers the same step to finalization instead).
				if (await _fileUpdater.ApplyFileContentAsync(filePath, fileContent, forceSaveOnDisk: request.ForceSaveOnDisk) is { } persist)
				{
					await persist();
				}

				// Send a message back to indicate that the request has been received and acted upon.
				if (_ideChannelClient is not null)
				{
					await _ideChannelClient.SendToDevServerAsync(new IdeResultMessage(request.CorrelationId, Result.Success()), _ct.Token);
				}
			}
		}
		catch (Exception e) when (_ideChannelClient is not null)
		{
			// Send a message back to indicate that the request has failed.
			await _ideChannelClient.SendToDevServerAsync(new IdeResultMessage(request.CorrelationId, Result.Fail(e)), _ct.Token);

			throw;
		}
	}

	private bool EnsureTcpPort(ref int port)
	{
		TcpListener tcp;

		if (port is not 0)
		{
			// If possible we try to re-use the same port, so running apps will be able to resume connection
			// (and we prevent a rebuild of the application).
			try
			{
				var p = port;
				if (IPGlobalProperties
					.GetIPGlobalProperties()
					.GetActiveTcpListeners()
					.All(ep => ep.Port != p))
				{
					// As a safety, we also try to open a socket just like how kestrell does.
					// Note : We do NOT use a TCPListener here, as it will not throw an exception if the port is already in use **by Kestrell**.
					var so = new Socket(IPAddress.Any.AddressFamily, SocketType.Stream, ProtocolType.Tcp);
					so.Bind(new IPEndPoint(IPAddress.Any, port));
					so.Close();

					return false;
				}
			}
			catch
			{
				_debugAction?.Invoke($"Failed to reused previous port {port}, choosing a new one.");
			}
		}

		tcp = new TcpListener(IPAddress.Any, 0) { ExclusiveAddressUse = true };
		tcp.Start();
		port = ((IPEndPoint)tcp.LocalEndpoint).Port;
		tcp.Stop();

		return true; // HasChanged
	}

	private bool IsDisposed => _disposal.IsValueCreated;

	// The teardown runs once as a JoinableTask: a caller blocked on the main thread still executes its UI hops.
	public void Dispose()
		=> _disposal.GetValue();

	Task VsThreading.IAsyncDisposable.DisposeAsync()
		=> _disposal.GetValueAsync();

	public ValueTask DisposeAsync()
		=> new(_disposal.GetValueAsync());

	private async Task<bool> DisposeCoreAsync()
	{
		try
		{
			_ct.Cancel(false);
		}
		catch (AggregateException e)
		{
			LogLifecycle($"Failed to cancel pending work: {e}");
		}

		var isInitializationCompleted = await JoinInitializationAsync();

		try
		{
			StopDevServer();
		}
		catch (Exception e)
		{
			LogLifecycle($"Failed to stop the dev server: {e}");
		}

		if (isInitializationCompleted)
		{
			await DisposeComponentsAsync();
		}
		else
		{
			// Initialization can still create components; they can only be released once it is done.
			_ = _asyncPackage.JoinableTaskFactory.RunAsync(async () =>
			{
				await _initialization.JoinAsync();
				await DisposeComponentsAsync();
			});
		}

		return true;
	}

	private async Task DisposeComponentsAsync()
	{
		// UI-thread-affine components hop on their own; the VSIX channel goes last so the UDEI stays reachable until the end.
		await DisposeServiceAsync(_appLaunchStateConsumer);
		await DisposeServiceAsync(_globalJsonObserver);
		await DisposeServiceAsync(_debuggerObserver);
		await DisposeServiceAsync(_infoBarFactory);
		await DisposeServiceAsync(_unoMenuCommand);
		await DisposeServiceAsync(_appLaunchIdeBridge);
		await UnhookDteEventsAsync();
		await DisposeServiceAsync(_vsixChannel);
	}

	private async Task<bool> JoinInitializationAsync()
	{
		// Joining with an already canceled token (VS shutdown) throws even when there is nothing left to wait for.
		if (_initialization.IsCompleted)
		{
			return true;
		}

		try
		{
			// Bounded: a VSIX hand-off that never completes must not stall solution close.
			using var timeout = CancellationTokenSource.CreateLinkedTokenSource(_asyncPackage.DisposalToken);
			timeout.CancelAfter(InitializationJoinTimeout);

			await _initialization.JoinAsync(timeout.Token);
		}
		catch (OperationCanceledException)
		{
			LogLifecycle("Initialization is still running; its components will be released once it completes.");
			return false;
		}
		catch (Exception e)
		{
			LogLifecycle($"Initialization did not complete cleanly: {e}");
		}

		return true;
	}

	private async Task UnhookDteEventsAsync()
	{
		try
		{
			// DTE sinks are UI-thread-affine; the package's DisposalToken bounds the hop at VS shutdown.
			await _asyncPackage.JoinableTaskFactory.SwitchToMainThreadAsync(_asyncPackage.DisposalToken);

			_dte.Events.SolutionEvents.BeforeClosing -= _closeHandler;
			_dte.Events.BuildEvents.OnBuildBegin -= _onBuildBeginHandler;
			_dte.Events.BuildEvents.OnBuildDone -= _onBuildDoneHandler;
			_dte.Events.BuildEvents.OnBuildProjConfigBegin -= _onBuildProjConfigBeginHandler;
		}
		catch (Exception e)
		{
			LogLifecycle($"Failed to unhook DTE events: {e}");
		}
	}

	private async ValueTask DisposeServiceAsync(IAsyncDisposable? service)
	{
		try
		{
			if (service is not null)
			{
				await service.DisposeAsync();
			}
		}
		catch (Exception e)
		{
			LogLifecycle($"Failed to dispose {service!.GetType().Name}: {e}");
		}
	}

	private ValueTask DisposeServiceAsync(IDisposable? service)
	{
		try
		{
			service?.Dispose();
		}
		catch (Exception e)
		{
			LogLifecycle($"Failed to dispose {service!.GetType().Name}: {e}");
		}

		return default;
	}

	// Always in the free-threaded activity log: the Output pane can be absent, closing or muted by the build verbosity.
	private void LogLifecycle(string message)
	{
		ActivityLog.TryLogWarning(nameof(EntryPoint), message);
		_warningAction?.Invoke(message);
	}

	protected IServiceProvider VisualStudioServiceProvider
	{
		get
		{
			ThreadHelper.ThrowIfNotOnUIThread();

			if (_visualStudioServiceProvider == null)
			{
				_visualStudioServiceProvider = _dte as IServiceProvider;
				if (_visualStudioServiceProvider == null)
				{
					var serviceProvider = (Microsoft.VisualStudio.OLE.Interop.IServiceProvider?)((_dte is Microsoft.VisualStudio.OLE.Interop.IServiceProvider) ? _dte : null);
					_visualStudioServiceProvider = (IServiceProvider)new Microsoft.VisualStudio.Shell.ServiceProvider(serviceProvider);
				}
			}
			return _visualStudioServiceProvider;
		}
	}

	private Version? GetVisualStudioReleaseVersion()
	{
		ThreadHelper.ThrowIfNotOnUIThread();

		if (VisualStudioServiceProvider?.GetService(typeof(SVsShell)) is IVsShell service)
		{
			if (service.GetProperty(-9068, out var releaseVersion) != 0)
			{
				return null;
			}
			if (releaseVersion is string releaseVersionAsText && Version.TryParse(releaseVersionAsText.Split(' ')[0], out var result))
			{
				return result;
			}
		}

		return null;
	}

	private class Logger(EntryPoint entryPoint) : ILogger
	{
		public void Debug(string message) => entryPoint._debugAction?.Invoke(message);
		public void Error(string message) => entryPoint._errorAction?.Invoke(message);
		public void Info(string message) => entryPoint._infoAction?.Invoke(message);
		public void Warn(string message) => entryPoint._warningAction?.Invoke(message);
		public void Verbose(string message) => entryPoint._verboseAction?.Invoke(message);
	}
}
