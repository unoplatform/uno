using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using EnvDTE;
using Microsoft.VisualStudio;
using Microsoft.VisualStudio.Imaging;
using Microsoft.VisualStudio.Shell;
using Microsoft.VisualStudio.Shell.Interop;
using Microsoft.VisualStudio.Threading;
using Uno.UI.DevServer.Cli.Helpers;
using Uno.UI.RemoteControl.VS.Helpers;
using Uno.UI.RemoteControl.VS.Notifications;

namespace Uno.UI.RemoteControl.VS;

/// <summary>
/// Offers to restart Visual Studio when the Uno.Sdk version of the solution changes, wherever it is pinned: in a
/// project's Sdk attribute or in global.json (see <see cref="UnoSdkVersionResolver"/>).
/// </summary>
internal class UnoSdkVersionObserver
{
	// One save raises several events: Visual Studio first renames the file to "<name>~RF<hex>.TMP", then writes it again.
	private static readonly TimeSpan _debounceDelay = TimeSpan.FromMilliseconds(300);

	private readonly AsyncPackage _asyncPackage;
	private readonly DTE _dte;
	private readonly Action<string> _debugAction;
	private readonly Action<string> _infoAction;
	private readonly Action<string> _warningAction;
	private readonly Action<string> _errorAction;
	private readonly InfoBarFactory _infoBarFactory;
	private readonly object _gate = new();
	private readonly Timer _debounce;
	private readonly FileSetWatcher _watcher;
	// The unloaded projects already logged, so a refresh doesn't log them again. Main thread only.
	private HashSet<string> _reportedUnloaded = new(StringComparer.OrdinalIgnoreCase);
	private SolutionEvents? _solutionEvents;
	private UnoSdkPin? _current;
	private string _reportedProblem = "";
	private bool _hasResolved;
	private bool _isRefreshing;
	private bool _refreshAgain;
	private bool _isDisposed;

	public UnoSdkVersionObserver(
		AsyncPackage asyncPackage
		, DTE dte
		, InfoBarFactory infoBarFactory
		, Action<string> debugAction
		, Action<string> infoAction
		, Action<string> warningAction
		, Action<string> errorAction)
	{
		_asyncPackage = asyncPackage;
		_dte = dte;
		_debugAction = debugAction;
		_infoAction = infoAction;
		_warningAction = warningAction;
		_errorAction = errorAction;
		_infoBarFactory = infoBarFactory;
		_debounce = new Timer(_ => OnDebounceElapsed(), null, Timeout.Infinite, Timeout.Infinite);
		_watcher = new FileSetWatcher(OnFileChanged, (folder, e) => _debugAction($"UnoSdkVersionObserver: Not watching {folder}: {e.Message}"));

		_debugAction("UnoSdkVersionObserver: Starting");

		_ = _asyncPackage.JoinableTaskFactory.RunAsync(ObserveSolutionAsync);
		RequestRefresh(TimeSpan.Zero);
	}

	private async Task ObserveSolutionAsync()
	{
		await _asyncPackage.JoinableTaskFactory.SwitchToMainThreadAsync();

		SolutionEvents solutionEvents;
		lock (_gate)
		{
			if (_isDisposed)
			{
				return;
			}

			// Kept in a field: the events stop when the COM object behind them is collected.
			solutionEvents = _solutionEvents = _dte.Events.SolutionEvents;
		}

		solutionEvents.ProjectAdded += OnProjectAdded;
		solutionEvents.ProjectRemoved += OnProjectRemoved;
		solutionEvents.ProjectRenamed += OnProjectRenamed;
	}

	private void OnProjectAdded(Project project)
	{
		ThreadHelper.ThrowIfNotOnUIThread();
		OnSolutionChanged(project, "added");
	}

	private void OnProjectRemoved(Project project)
	{
		ThreadHelper.ThrowIfNotOnUIThread();
		OnSolutionChanged(project, "removed");
	}

	private void OnProjectRenamed(Project project, string oldName)
	{
		ThreadHelper.ThrowIfNotOnUIThread();
		OnSolutionChanged(project, $"renamed from {oldName}");
	}

	private void OnSolutionChanged(Project project, string change)
	{
		ThreadHelper.ThrowIfNotOnUIThread();

		// Neither can pin a version. Removing a solution folder also raises an event for each project in it.
		if (project.IsMiscellaneousFiles() || project.IsSolutionFolder())
		{
			return;
		}

		_debugAction($"UnoSdkVersionObserver: Project {change}: {project.GetNameOrDefault()}");
		RequestRefresh(_debounceDelay);
	}

	private void RequestRefresh(TimeSpan delay)
	{
		lock (_gate)
		{
			if (!_isDisposed)
			{
				_debounce.Change(delay, Timeout.InfiniteTimeSpan);
			}
		}
	}

	private void OnDebounceElapsed()
	{
		lock (_gate)
		{
			if (_isDisposed)
			{
				return;
			}

			// One refresh at a time: a request during one runs another after it, so the last result is the current one.
			if (_isRefreshing)
			{
				_refreshAgain = true;
				return;
			}

			_isRefreshing = true;
		}

		_ = _asyncPackage.JoinableTaskFactory.RunAsync(RefreshUntilCurrentAsync);
	}

	private async Task RefreshUntilCurrentAsync()
	{
		while (true)
		{
			await RefreshAsync();

			lock (_gate)
			{
				if (_isDisposed || !_refreshAgain)
				{
					_isRefreshing = false;
					return;
				}

				_refreshAgain = false;
			}
		}
	}

	/// <summary>Resolves the Uno.Sdk version again, watches the files it may come from, and reports a change.</summary>
	private async Task RefreshAsync()
	{
		try
		{
			var (projects, searchDirectory) = await GetSolutionScopeAsync();

			await TaskScheduler.Default;

			if (searchDirectory is null)
			{
				_debugAction("UnoSdkVersionObserver: No solution or project to observe");
				_watcher.Watch([]);
				return;
			}

			var resolution = UnoSdkVersionResolver.Resolve(projects, searchDirectory);
			var pin = resolution.IsResolved ? new UnoSdkPin(resolution.Package!, resolution.Version!) : null;
			bool changed;
			UnoSdkPin? kept;
			lock (_gate)
			{
				if (_isDisposed)
				{
					return;
				}

				Report(resolution);

				// A file that can't be read (e.g. while it's written) may hold the pin: keep the version until it can.
				var isComplete = resolution.ReadErrors.Count == 0;
				kept = isComplete ? null : _current;

				// The first result is the baseline. After it, a new version needs a restart, also one found after none was.
				changed = isComplete && _hasResolved && pin is not null && pin != _current;
				if (isComplete)
				{
					_hasResolved = true;
					_current = pin ?? _current;
				}
			}

			_watcher.Watch(resolution.WatchedFiles.Concat(GetGlobalJsonPaths(searchDirectory, resolution.GlobalJsonPath)));

			_debugAction(kept is not null
				? $"UnoSdkVersionObserver: Keeping {kept}, some files can't be read"
				: $"UnoSdkVersionObserver: {pin?.ToString() ?? "Uno.Sdk not found"}, from {resolution.SourcePath ?? "nowhere"}");

			if (changed)
			{
				_debugAction($"UnoSdkVersionObserver: Version changed to {pin}");
				await NotifyRestartAsync(pin!.Version);
			}
		}
		catch (Exception e) when (!ErrorHandler.IsCriticalException(e))
		{
			_errorAction($"UnoSdkVersionObserver: Failed to read the Uno.Sdk version: {e.Message}");
		}
	}

	/// <summary>The solution's project files, and where to look for global.json: the solution's folder, else the first project's.</summary>
	private async Task<(IReadOnlyList<string> Projects, string? SearchDirectory)> GetSolutionScopeAsync()
	{
		await _asyncPackage.JoinableTaskFactory.SwitchToMainThreadAsync();

		var projects = new List<string>();
		var unloaded = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
		foreach (var project in await _dte.GetProjectsAsync())
		{
			try
			{
				// Visual Studio doesn't build an unloaded project, and its FullName throws.
				if (project.IsUnloaded())
				{
					var name = project.GetNameOrDefault();
					unloaded.Add(name);
					if (!_reportedUnloaded.Contains(name))
					{
						_debugAction($"UnoSdkVersionObserver: Not reading unloaded project {name}");
					}
				}
				// Kept even while the file is missing: Visual Studio's save briefly renames it away.
				else if (project.FullName is { Length: > 0 } path && Path.IsPathRooted(path))
				{
					projects.Add(path);
				}
			}
			catch (Exception e) when (!ErrorHandler.IsCriticalException(e))
			{
				_debugAction($"UnoSdkVersionObserver: Skipping project {project.GetNameOrDefault()}: {e.Message}");
			}
		}

		// A project reloaded and unloaded again is logged again.
		_reportedUnloaded = unloaded;

		var solutionPath = _dte.Solution?.FullName;
		var searchDirectory = !string.IsNullOrEmpty(solutionPath)
			? Path.GetDirectoryName(solutionPath)
			: projects.Select(Path.GetDirectoryName).FirstOrDefault();

		return (projects, searchDirectory);
	}

	/// <summary>The global.json paths that could apply, whether or not they exist: from the search folder up to the one in use, where a new one would win.</summary>
	private static IEnumerable<string> GetGlobalJsonPaths(string searchDirectory, string? globalJsonPath)
	{
		for (var folder = Path.GetFullPath(searchDirectory); folder is not null; folder = Path.GetDirectoryName(folder))
		{
			var candidate = Path.Combine(folder, "global.json");
			yield return candidate;
			if (string.Equals(candidate, globalJsonPath, StringComparison.OrdinalIgnoreCase))
			{
				yield break;
			}
		}
	}

	private void Report(UnoSdkResolution resolution)
	{
		// Each problem once, not on every save.
		var problem = string.Join(Environment.NewLine, resolution.Warnings.Concat(resolution.Error is { } error ? [error] : []));
		if (problem == _reportedProblem)
		{
			return;
		}

		foreach (var warning in resolution.Warnings)
		{
			_warningAction($"UnoSdkVersionObserver: {warning}");
		}

		if (resolution.Error is not null)
		{
			_errorAction($"UnoSdkVersionObserver: {resolution.Error}");
		}

		if (problem.Length == 0)
		{
			_infoAction("UnoSdkVersionObserver: The Uno.Sdk version problem reported earlier is fixed");
		}

		_reportedProblem = problem;
	}

	private void OnFileChanged(string path)
	{
		_debugAction($"UnoSdkVersionObserver: File changed: {path}");
		RequestRefresh(_debounceDelay);
	}

	private async Task NotifyRestartAsync(string? unoSdkVersion)
	{
		await _asyncPackage.JoinableTaskFactory.SwitchToMainThreadAsync();

		if (
			await _asyncPackage.GetServiceAsync(typeof(SVsShell)) is IVsShell shell
			&& await _asyncPackage.GetServiceAsync(typeof(SVsInfoBarUIFactory)) is IVsInfoBarUIFactory infoBarFactory)
		{
			var factory = new InfoBarFactory(infoBarFactory, shell);
			var restartVSItem = new ActionBarItem("Restart Visual Studio");
			var moreInformationVSItem = new ActionBarItem("More information");

			var infoBar = await factory.CreateAsync(
				new InfoBarModel(
					$"The Uno.Sdk version has changed to {unoSdkVersion}, and a restart of Visual Studio is required.",
					new[]
					{
						restartVSItem,
						moreInformationVSItem
					},
					KnownMonikers.StatusError,
					true));

			if (infoBar is not null)
			{
				infoBar.ActionItemClicked += (s, e) =>
				{
					_asyncPackage.JoinableTaskFactory.Run(async () =>
					{
						try
						{
							if (ReferenceEquals(e.ActionItem, restartVSItem))
							{
								await _asyncPackage.JoinableTaskFactory.SwitchToMainThreadAsync();

								if (shell is IVsShell4 shell4)
								{
									((IVsShell3)shell).IsRunningElevated(out var elevated);
									var type = elevated ? __VSRESTARTTYPE.RESTART_Elevated : __VSRESTARTTYPE.RESTART_Normal;
									var hr = shell4.Restart((uint)type);
								}
							}
							else if (ReferenceEquals(e.ActionItem, moreInformationVSItem))
							{
								System.Diagnostics.Process.Start("https://aka.platform.uno/upgrade-uno-packages");
							}
						}
						catch (Exception exception) when (!ErrorHandler.IsCriticalException(exception))
						{
							// Nothing above this handler would catch it.
							_errorAction($"UnoSdkVersionObserver: Failed to run the notification's action: {exception.Message}");
						}
					});
				};

				await infoBar.TryShowInfoBarUIAsync();
			}
		}
	}

	internal void Dispose()
	{
		ThreadHelper.ThrowIfNotOnUIThread();

		SolutionEvents? solutionEvents;
		lock (_gate)
		{
			_isDisposed = true;
			_debounce.Dispose();
			_watcher.Dispose();
			solutionEvents = _solutionEvents;
			_solutionEvents = null;
		}

		if (solutionEvents is not null)
		{
			solutionEvents.ProjectAdded -= OnProjectAdded;
			solutionEvents.ProjectRemoved -= OnProjectRemoved;
			solutionEvents.ProjectRenamed -= OnProjectRenamed;
		}
	}
}
