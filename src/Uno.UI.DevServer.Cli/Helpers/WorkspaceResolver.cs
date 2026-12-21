using System.Text.Json.Serialization;
using Microsoft.Extensions.Logging;

namespace Uno.UI.DevServer.Cli.Helpers;

internal sealed class WorkspaceResolver(
	ILogger<WorkspaceResolver> logger,
	ISolutionFileFinder? solutionFileFinder = null,
	WorkspaceUnoSdkResolver? unoSdkResolver = null) : IWorkspaceResolver
{
	private readonly ILogger<WorkspaceResolver> _logger = logger;
	private readonly ISolutionFileFinder _solutionFileFinder = solutionFileFinder ?? new FileSystemSolutionFileFinder();
	private readonly WorkspaceUnoSdkResolver _unoSdkResolver = unoSdkResolver ?? new WorkspaceUnoSdkResolver();

	private const int MaxSolutionLevelsAbove = 4;

	public async Task<WorkspaceResolution> ResolveAsync(string requestedDirectory)
	{
		var normalizedRequestedDirectory = Path.GetFullPath(requestedDirectory);
		var solutionFiles = _solutionFileFinder.FindSolutionFiles(normalizedRequestedDirectory);
		if (solutionFiles.Length == 0)
		{
			return await ResolveProjectWorkspaceAsync(normalizedRequestedDirectory);
		}

		var candidates = new List<WorkspaceCandidate>();
		var unoSdkProblems = new List<(string SolutionPath, UnoSdkResolution UnoSdk)>();
		var unreadableSolutions = new List<UnreadableSolution>();
		var watchedFiles = new List<string>();

		foreach (var solutionPath in solutionFiles.OrderBy(PathComparison.Normalize, StringComparer.Ordinal))
		{
			var (candidate, unoSdk) = await ResolveCandidateAsync(solutionPath);
			unreadableSolutions.AddRange(UnreadableSolution.From(solutionPath, unoSdk));
			watchedFiles.AddRange(unoSdk?.WatchedFiles ?? []);
			if (candidate is not null)
			{
				candidates.Add(candidate);
			}
			else if (unoSdk is { Error: not null })
			{
				unoSdkProblems.Add((solutionPath, unoSdk));
			}
		}

		var resolution = Select(normalizedRequestedDirectory, solutionFiles, candidates, unoSdkProblems, unreadableSolutions, watchedFiles);
		if (resolution.ResolutionKind != WorkspaceResolutionKind.NoValidWorkspace)
		{
			return resolution;
		}

		// None of the solutions has an Uno.Sdk version (one unrelated to Uno, say): the app project may still have one.
		var projectResolution = await ResolveProjectWorkspaceAsync(normalizedRequestedDirectory);
		if (!projectResolution.IsResolved)
		{
			return resolution;
		}

		return projectResolution with
		{
			CandidateSolutions = projectResolution.SelectedSolutionPath is null ? resolution.CandidateSolutions : projectResolution.CandidateSolutions,
			UnreadableSolutions = [.. resolution.UnreadableSolutions, .. projectResolution.UnreadableSolutions],
			Warnings = [.. projectResolution.Warnings, $"No solution under {normalizedRequestedDirectory} has an Uno.Sdk version, so the workspace is {projectResolution.SelectedWorkspaceFile}'s."],
		};
	}

	/// <summary>
	/// A folder without a solution (or none with an Uno.Sdk version): the Uno app project under it, whose workspace is
	/// found as a solution's would be, unless a solution above the folder lists it. Libraries alone don't make a workspace.
	/// </summary>
	private async Task<WorkspaceResolution> ResolveProjectWorkspaceAsync(string requestedDirectory)
	{
		var unreadableProjects = new List<UnreadableSolution>();
		var unoProjects = new List<UnoSdkProject>();
		var projectFiles = _solutionFileFinder.FindProjectFiles(requestedDirectory);
		foreach (var projectFile in projectFiles)
		{
			if (UnoSdkVersionResolver.ReadUnoSdkProject(projectFile, out var readError) is { } project)
			{
				unoProjects.Add(project);
			}
			else if (readError is not null)
			{
				// Possibly an app project being saved: reported, so the workspace using it is kept until it can be read.
				_logger.LogDebug("{Project} can't be read: {Reason}", projectFile, readError);
				unreadableProjects.Add(new(Path.GetFullPath(projectFile), readError));
			}
		}

		var appProjects = unoProjects
			.Where(project => project.IsApp)
			.Select(project => Path.GetFullPath(project.Path))
			.OrderBy(PathComparison.Normalize, StringComparer.Ordinal)
			.ToArray();
		_logger.LogDebug(
			"No solution under {Directory}: {ProjectCount} projects found, {UnoProjectCount} using the Uno.Sdk, {AppCount} of them apps",
			requestedDirectory,
			projectFiles.Length,
			unoProjects.Count,
			appProjects.Length);

		if (appProjects.Length == 0)
		{
			return new WorkspaceResolution
			{
				RequestedWorkingDirectory = requestedDirectory,
				ResolutionKind = unreadableProjects.Count > 0 ? WorkspaceResolutionKind.NoValidWorkspace : WorkspaceResolutionKind.NoCandidates,
				CandidateSolutions = [],
				UnreadableSolutions = unreadableProjects,
			};
		}

		var candidates = new List<WorkspaceCandidate>();
		var unoSdkProblems = new List<(string SolutionPath, UnoSdkResolution UnoSdk)>();
		var watchedFiles = new List<string>();

		foreach (var projectPath in appProjects)
		{
			var unoSdk = _unoSdkResolver.ResolveForProject(projectPath);
			unreadableProjects.AddRange(UnreadableSolution.From(projectPath, unoSdk));
			watchedFiles.AddRange(unoSdk.WatchedFiles);
			if (ToCandidate(projectPath, isProject: true, unoSdk) is { } candidate)
			{
				candidates.Add(candidate);
			}
			else if (unoSdk.Error is not null)
			{
				unoSdkProblems.Add((projectPath, unoSdk));
			}
		}

		var resolution = Select(requestedDirectory, appProjects, candidates, unoSdkProblems, unreadableProjects, watchedFiles, areProjects: true);
		IReadOnlyList<string>? selectedProjects = resolution switch
		{
			{ SelectedProjectPath: { } selectedProject } => [selectedProject],
			{ ResolutionKind: WorkspaceResolutionKind.Ambiguous } => resolution.CandidateProjects,
			_ => null,
		};

		// Started from a project folder of a solution (the IDE's workspace), the solution is the workspace: not a second one.
		if (selectedProjects is not null
			&& await FindSolutionListingAsync(requestedDirectory, selectedProjects) is { } listingSolution
			&& await ResolveCandidateAsync(listingSolution) is ({ } solutionCandidate, var solutionUnoSdk))
		{
			_logger.LogDebug("{Solution} lists {Projects}: it is the workspace", listingSolution, string.Join(", ", selectedProjects));
			return solutionCandidate.ToResolution(requestedDirectory, GetResolutionKind(solutionCandidate, requestedDirectory), WorkspaceSelectionSource.Automatic, [listingSolution]) with
			{
				CandidateProjects = resolution.CandidateProjects,
				UnreadableSolutions = [.. unreadableProjects, .. UnreadableSolution.From(listingSolution, solutionUnoSdk)],
				WatchedFiles = [.. watchedFiles, .. solutionUnoSdk?.WatchedFiles ?? []],
			};
		}

		return resolution;
	}

	/// <summary>
	/// The solution in a folder above <paramref name="requestedDirectory"/>, up to the repository root and at most
	/// <see cref="MaxSolutionLevelsAbove"/> levels up, that lists all of <paramref name="projects"/>: the closest one,
	/// first by name when a folder has several.
	/// </summary>
	private async Task<string?> FindSolutionListingAsync(string requestedDirectory, IReadOnlyList<string> projects)
	{
		try
		{
			var directory = Directory.GetParent(requestedDirectory);
			for (var level = 1; directory is not null && level <= MaxSolutionLevelsAbove; directory = directory.Parent, level++)
			{
				var solutions = Directory.EnumerateFiles(directory.FullName)
					.Where(SolutionFileFinder.IsSolutionFile)
					.OrderBy(PathComparison.Normalize, StringComparer.Ordinal);
				foreach (var solution in solutions)
				{
					var (listedProjects, _) = await _unoSdkResolver.ReadSolutionProjectsAsync(solution);
					if (projects.All(project => listedProjects.Any(listed => PathComparison.PathsEqual(listed, project))))
					{
						return solution;
					}
				}

				if (Directory.Exists(Path.Join(directory.FullName, ".git")) || File.Exists(Path.Join(directory.FullName, ".git")))
				{
					break;
				}
			}
		}
		catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
		{
			_logger.LogDebug(ex, "Stopped looking for a solution above {Directory}", requestedDirectory);
		}

		return null;
	}

	/// <summary>
	/// The workspace closest to <paramref name="requestedDirectory"/> among the <paramref name="candidates"/> found
	/// for <paramref name="files"/>, the solutions or (<paramref name="areProjects"/>) the app projects under it.
	/// </summary>
	private static WorkspaceResolution Select(
		string normalizedRequestedDirectory,
		string[] files,
		List<WorkspaceCandidate> candidates,
		List<(string SolutionPath, UnoSdkResolution UnoSdk)> unoSdkProblems,
		List<UnreadableSolution> unreadableFiles,
		List<string> watchedFiles,
		bool areProjects = false)
	{
		IReadOnlyList<string> candidateSolutions = areProjects ? [] : [.. files];
		IReadOnlyList<string> candidateProjects = areProjects ? [.. files] : [];

		if (candidates.Count == 0)
		{
			var (problem, error) = SummarizeProblems(unoSdkProblems);
			return new WorkspaceResolution
			{
				RequestedWorkingDirectory = normalizedRequestedDirectory,
				ResolutionKind = WorkspaceResolutionKind.NoValidWorkspace,
				CandidateSolutions = candidateSolutions,
				CandidateProjects = candidateProjects,
				UnoSdkProblem = problem,
				UnoSdkError = error,
				UnreadableSolutions = unreadableFiles,
				WatchedFiles = watchedFiles,
			};
		}

		// Without a global.json, every workspace is its solution's (or project's) own folder: the requested folder then decides.
		var bestDistance = candidates.Min(GetDistances);
		var bestCandidates = candidates
			.Where(candidate => GetDistances(candidate) == bestDistance)
			.OrderBy(candidate => PathComparison.Normalize(candidate.FilePath), StringComparer.Ordinal)
			.ToList();

		if (bestCandidates.Count > 1)
		{
			return new WorkspaceResolution
			{
				RequestedWorkingDirectory = normalizedRequestedDirectory,
				ResolutionKind = WorkspaceResolutionKind.Ambiguous,
				CandidateSolutions = candidateSolutions,
				CandidateProjects = candidateProjects,
				UnreadableSolutions = unreadableFiles,
				WatchedFiles = watchedFiles,
			};
		}

		var selected = bestCandidates[0];
		return selected.ToResolution(normalizedRequestedDirectory, GetResolutionKind(selected, normalizedRequestedDirectory), WorkspaceSelectionSource.Automatic, candidateSolutions) with
		{
			CandidateProjects = candidateProjects,
			UnreadableSolutions = unreadableFiles,
			WatchedFiles = watchedFiles,
		};

		(int ToWorkspace, int ToRequestedDirectory) GetDistances(WorkspaceCandidate candidate)
			=> (candidate.WorkspaceDistance, GetDirectoryDistance(normalizedRequestedDirectory, Path.GetDirectoryName(candidate.FilePath)!));
	}

	private static WorkspaceResolutionKind GetResolutionKind(WorkspaceCandidate candidate, string normalizedRequestedDirectory)
		=> PathComparison.PathsEqual(candidate.WorkspaceDirectory, normalizedRequestedDirectory)
			? WorkspaceResolutionKind.CurrentDirectory
			: WorkspaceResolutionKind.AutoDiscovered;

	/// <summary>Why no solution has a version: what is wrong with those that have pins or can't be read, else with all of them.</summary>
	private static (UnoSdkProblem Problem, string? Error) SummarizeProblems(IReadOnlyList<(string SolutionPath, UnoSdkResolution UnoSdk)> problems)
	{
		const int MaxReported = 3;

		var faulty = problems.Where(problem => problem.UnoSdk.Problem != UnoSdkProblem.NotFound).ToList();
		var reported = faulty.Count > 0 ? faulty : problems;
		if (reported.Count == 0)
		{
			return (UnoSdkProblem.None, null);
		}

		if (problems.Count == 1)
		{
			return (reported[0].UnoSdk.Problem, reported[0].UnoSdk.Error);
		}

		var errors = string.Join(" ", reported.Take(MaxReported).Select(problem => $"{problem.SolutionPath}: {problem.UnoSdk.Error}"));
		return (
			reported.All(problem => problem.UnoSdk.Problem == reported[0].UnoSdk.Problem) ? reported[0].UnoSdk.Problem : UnoSdkProblem.None,
			reported.Count > MaxReported ? $"{errors} (and {reported.Count - MaxReported} more)" : errors);
	}

	public async Task<WorkspaceResolution> ResolveExplicitWorkspaceAsync(string requestedDirectory)
	{
		var normalizedRequestedDirectory = Path.GetFullPath(requestedDirectory);
		var resolved = await ResolveAsync(normalizedRequestedDirectory);
		if (resolved.IsResolved || resolved.ResolutionKind != WorkspaceResolutionKind.NoCandidates)
		{
			return resolved with { SelectionSource = WorkspaceSelectionSource.UserSelected };
		}

		// A folder without a solution is a workspace when its own global.json (not one above it), UNO_SDK_VERSION or
		// --sdk-version gives the Uno.Sdk version.
		var unoSdk = _unoSdkResolver.ResolveForDirectory(normalizedRequestedDirectory, searchParents: false);
		if (!unoSdk.IsResolved)
		{
			return unoSdk.GlobalJsonPath is null && unoSdk.Problem != UnoSdkProblem.InvalidOverride
				? resolved
				: new WorkspaceResolution
				{
					RequestedWorkingDirectory = normalizedRequestedDirectory,
					ResolutionKind = WorkspaceResolutionKind.NoValidWorkspace,
					SelectionSource = WorkspaceSelectionSource.UserSelected,
					CandidateSolutions = [],
					UnoSdkProblem = unoSdk.Problem,
					UnoSdkError = unoSdk.Error,
					Warnings = unoSdk.Warnings,
				};
		}

		return new WorkspaceResolution
		{
			RequestedWorkingDirectory = normalizedRequestedDirectory,
			EffectiveWorkspaceDirectory = normalizedRequestedDirectory,
			SelectedGlobalJsonPath = unoSdk.GlobalJsonPin is not null ? unoSdk.GlobalJsonPath : null,
			UnoSdkPackage = unoSdk.Package,
			UnoSdkVersion = unoSdk.Version,
			UnoSdkSource = unoSdk.Source,
			UnoSdkSourcePath = unoSdk.SourcePath,
			ResolutionKind = WorkspaceResolutionKind.CurrentDirectory,
			SelectionSource = WorkspaceSelectionSource.UserSelected,
			CandidateSolutions = [],
			Warnings = unoSdk.Warnings,
		};
	}

	public async Task<WorkspaceResolution> ResolveSolutionAsync(string requestedDirectory, string solutionPath, WorkspaceSelectionSource selectionSource = WorkspaceSelectionSource.UserSelected)
	{
		var normalizedRequestedDirectory = Path.GetFullPath(requestedDirectory);
		var candidateSolutions = _solutionFileFinder.FindSolutionFiles(normalizedRequestedDirectory);
		return await ResolveSolutionAsync(normalizedRequestedDirectory, solutionPath, candidateSolutions, selectionSource);
	}

	/// <summary>
	/// Resolves the workspace of an explicitly chosen solution, or app project (<c>--workspace &lt;project&gt;</c>),
	/// wherever it is: <paramref name="candidateSolutions"/> are suggestions reported alongside the result, never a
	/// filter. It needs an Uno.Sdk version (see <see cref="UnoSdkVersionResolver"/>); the workspace is the folder of
	/// the global.json declaring it, if any, else the file's own folder.
	/// </summary>
	internal async Task<WorkspaceResolution> ResolveSolutionAsync(
		string requestedDirectory,
		string solutionPath,
		IReadOnlyList<string> candidateSolutions,
		WorkspaceSelectionSource selectionSource = WorkspaceSelectionSource.UserSelected)
	{
		var normalizedRequestedDirectory = Path.GetFullPath(requestedDirectory);
		var normalizedSolutionPath = await GetDevKitAppProjectAsync(Path.GetFullPath(solutionPath)) ?? Path.GetFullPath(solutionPath);
		var isProject = !SolutionFileFinder.IsSolutionFile(normalizedSolutionPath);

		if (!File.Exists(normalizedSolutionPath))
		{
			return Unresolved(candidateSolutions.Count == 0
				? WorkspaceResolutionKind.NoCandidates
				: WorkspaceResolutionKind.NoValidWorkspace);
		}

		var (candidate, unoSdk) = await ResolveCandidateAsync(normalizedSolutionPath);
		if (candidate is null)
		{
			return Unresolved(WorkspaceResolutionKind.NoValidWorkspace, unoSdk);
		}

		return candidate.ToResolution(normalizedRequestedDirectory, GetResolutionKind(candidate, normalizedRequestedDirectory), selectionSource, candidateSolutions) with
		{
			CandidateProjects = isProject ? [normalizedSolutionPath] : [],
			IsExplicitSolutionSelection = true,
			UnreadableSolutions = [.. UnreadableSolution.From(normalizedSolutionPath, unoSdk)],
		};

		// An unresolved explicit selection keeps its path: it stays selected (and watched) until it resolves.
		WorkspaceResolution Unresolved(WorkspaceResolutionKind kind, UnoSdkResolution? unoSdk = null)
			=> new()
			{
				RequestedWorkingDirectory = normalizedRequestedDirectory,
				SelectedSolutionPath = isProject ? null : normalizedSolutionPath,
				SelectedProjectPath = isProject ? normalizedSolutionPath : null,
				CandidateProjects = isProject ? [normalizedSolutionPath] : [],
				ResolutionKind = kind,
				CandidateSolutions = candidateSolutions,
				SelectionSource = selectionSource,
				IsExplicitSolutionSelection = true,
				UnoSdkProblem = unoSdk?.Problem ?? UnoSdkProblem.None,
				UnoSdkError = unoSdk?.Error,
				Warnings = unoSdk?.Warnings ?? [],
				UnreadableSolutions = [.. UnreadableSolution.From(normalizedSolutionPath, unoSdk)],
				WatchedFiles = unoSdk?.WatchedFiles ?? [],
			};
	}

	/// <summary>
	/// The app project of a temporary solution C# Dev Kit made for a folder without one (in VS Code's workspace storage),
	/// which the Uno extension passes as --solution: the Dev Server then works with that project, as from its own folder,
	/// instead of with a file outside of the repository. Null for any other solution, or when it lists no single app project.
	/// </summary>
	private async Task<string?> GetDevKitAppProjectAsync(string solutionPath)
	{
		if (!string.Equals(Path.GetFileName(Path.GetDirectoryName(solutionPath)), DevKitStorageFolderName, StringComparison.OrdinalIgnoreCase)
			|| !SolutionFileFinder.IsSolutionFile(solutionPath)
			|| !File.Exists(solutionPath))
		{
			return null;
		}

		var (projects, _) = await _unoSdkResolver.ReadSolutionProjectsAsync(solutionPath);
		if (projects.Select(project => UnoSdkVersionResolver.ReadUnoSdkProject(project, out _)).Where(project => project is { IsApp: true }).ToList() is not [{ } app])
		{
			return null;
		}

		_logger.LogInformation("{Solution} is C# Dev Kit's temporary solution: using its app project {Project}", solutionPath, app.Path);
		return app.Path;
	}

	/// <summary>The folder of VS Code's workspace storage where C# Dev Kit writes a temporary solution.</summary>
	internal const string DevKitStorageFolderName = "ms-dotnettools.csdevkit";

	/// <summary>
	/// The workspace of one solution (or app project), when an Uno.Sdk version applies to it: the folder of the
	/// global.json declaring the Uno.Sdk, else the file's own folder.
	/// </summary>
	private async Task<(WorkspaceCandidate? Candidate, UnoSdkResolution? UnoSdk)> ResolveCandidateAsync(string solutionPath)
	{
		var solutionDirectory = Path.GetDirectoryName(solutionPath);
		if (string.IsNullOrWhiteSpace(solutionDirectory))
		{
			return (null, null);
		}

		if (!SolutionFileFinder.IsSolutionFile(solutionPath))
		{
			var projectUnoSdk = _unoSdkResolver.ResolveForProject(solutionPath);
			return (ToCandidate(solutionPath, isProject: true, projectUnoSdk), projectUnoSdk);
		}

		var unoSdk = await _unoSdkResolver.ResolveForSolutionAsync(solutionPath);
		return (ToCandidate(solutionPath, isProject: false, unoSdk), unoSdk);
	}

	/// <summary>
	/// The workspace of a solution, or of a project without one, when <paramref name="unoSdk"/> resolved: the folder of
	/// the global.json declaring the Uno.Sdk, else the file's own folder.
	/// </summary>
	private WorkspaceCandidate? ToCandidate(string filePath, bool isProject, UnoSdkResolution unoSdk)
	{
		if (!unoSdk.IsResolved)
		{
			_logger.LogDebug("{File} is not an Uno workspace: {Reason}", filePath, unoSdk.Error);
			return null;
		}

		var fileDirectory = Path.GetDirectoryName(Path.GetFullPath(filePath))!;
		var unoGlobalJson = unoSdk.GlobalJsonPin is not null ? unoSdk.GlobalJsonPath : null;
		var workspaceDirectory = Path.GetDirectoryName(unoGlobalJson) ?? fileDirectory;
		return new WorkspaceCandidate(
			filePath,
			isProject,
			workspaceDirectory,
			unoGlobalJson,
			GetDirectoryDistance(workspaceDirectory, fileDirectory),
			unoSdk);
	}

	private static int GetDirectoryDistance(string workspaceDirectory, string solutionDirectory)
	{
		var distance = 0;
		var current = Path.GetFullPath(solutionDirectory);
		var target = Path.GetFullPath(workspaceDirectory);

		while (!PathComparison.PathsEqual(current, target))
		{
			var parent = Directory.GetParent(current);
			if (parent is null)
			{
				return int.MaxValue;
			}

			distance++;
			current = parent.FullName;
		}

		return distance;
	}

	/// <param name="FilePath">The solution, or the project when <paramref name="IsProject"/> (a workspace without a solution).</param>
	private sealed record WorkspaceCandidate(
		string FilePath,
		bool IsProject,
		string WorkspaceDirectory,
		string? GlobalJsonPath,
		int WorkspaceDistance,
		UnoSdkResolution UnoSdk)
	{
		public WorkspaceResolution ToResolution(
			string requestedDirectory,
			WorkspaceResolutionKind kind,
			WorkspaceSelectionSource selectionSource,
			IReadOnlyList<string> candidateSolutions)
			=> new()
			{
				RequestedWorkingDirectory = requestedDirectory,
				EffectiveWorkspaceDirectory = WorkspaceDirectory,
				SelectedSolutionPath = IsProject ? null : FilePath,
				SelectedProjectPath = IsProject ? FilePath : null,
				SelectedGlobalJsonPath = GlobalJsonPath,
				UnoSdkPackage = UnoSdk.Package,
				UnoSdkVersion = UnoSdk.Version,
				UnoSdkSource = UnoSdk.Source,
				UnoSdkSourcePath = UnoSdk.SourcePath,
				ResolutionKind = kind,
				SelectionSource = selectionSource,
				CandidateSolutions = [.. candidateSolutions],
				Warnings = UnoSdk.Warnings,
				WatchedFiles = UnoSdk.WatchedFiles,
			};
	}
}

internal sealed record WorkspaceResolution
{
	public required string RequestedWorkingDirectory { get; init; }
	public string? EffectiveWorkspaceDirectory { get; init; }
	public string? SelectedSolutionPath { get; init; }

	/// <summary>The Uno app project of a workspace without a solution, when that is how it was found.</summary>
	public string? SelectedProjectPath { get; init; }

	/// <summary>The file the workspace is built from: its solution, else its project. The host gets it as <c>--solution</c>.</summary>
	public string? SelectedWorkspaceFile => SelectedSolutionPath ?? SelectedProjectPath;

	public string? SelectedGlobalJsonPath { get; init; }
	public string? UnoSdkPackage { get; init; }
	public string? UnoSdkVersion { get; init; }

	/// <summary>Where <see cref="UnoSdkVersion"/> came from.</summary>
	public UnoSdkSource UnoSdkSource { get; init; }

	/// <summary>The project or global.json <see cref="UnoSdkVersion"/> came from, or the variable or flag that gave it.</summary>
	public string? UnoSdkSourcePath { get; init; }

	/// <summary>Why no Uno.Sdk version applies to the solution, or to each of the discovered ones, when that is why it does not resolve.</summary>
	public string? UnoSdkError { get; init; }

	public UnoSdkProblem UnoSdkProblem { get; init; }

	public required WorkspaceResolutionKind ResolutionKind { get; init; }
	public WorkspaceSelectionSource SelectionSource { get; init; } = WorkspaceSelectionSource.Automatic;
	public IReadOnlyList<string> CandidateSolutions { get; init; } = [];

	/// <summary>The Uno app projects found when the folder has no solution.</summary>
	public IReadOnlyList<string> CandidateProjects { get; init; } = [];

	/// <summary>
	/// The solution was chosen explicitly (uno_app_select_solution or a solution path at startup), or the app project
	/// (--workspace &lt;project&gt;), not discovered: file changes re-resolve it instead of auto-discovering the workspace
	/// again. A directory override such as --workspace &lt;folder&gt; does not set it.
	/// </summary>
	public bool IsExplicitSolutionSelection { get; init; }

	/// <summary>
	/// Why the workspace is not the one the caller asked for, such as a --solution that could not select it, or an
	/// Uno.Sdk pin that loses to another one. Discovery reports these with its own warnings.
	/// </summary>
	public IReadOnlyList<string> Warnings { get; init; } = [];

	/// <summary>The solutions (or app projects, without a solution) of which a file couldn't be read, so this resolution says nothing reliable about them.</summary>
	public IReadOnlyList<UnreadableSolution> UnreadableSolutions { get; init; } = [];

	/// <summary>The projects and global.json files the Uno.Sdk version was looked for in, for every solution considered.</summary>
	public IReadOnlyList<string> WatchedFiles { get; init; } = [];

	public bool IsResolved => !string.IsNullOrWhiteSpace(EffectiveWorkspaceDirectory);
}

/// <param name="Error">Which of its files (the solution, a project or global.json) can't be read, and why.</param>
internal sealed record UnreadableSolution(string SolutionPath, string Error)
{
	public static IEnumerable<UnreadableSolution> From(string solutionPath, UnoSdkResolution? unoSdk)
		=> unoSdk is { ReadErrors.Count: > 0 } ? [new(solutionPath, string.Join(" ", unoSdk.ReadErrors))] : [];
}

[JsonConverter(typeof(JsonStringEnumConverter))]
public enum WorkspaceResolutionKind
{
	CurrentDirectory,
	AutoDiscovered,
	Ambiguous,
	NoValidWorkspace,
	NoCandidates,
}

[JsonConverter(typeof(JsonStringEnumConverter))]
public enum WorkspaceSelectionSource
{
	Automatic,
	RootsConfirmed,
	UserSelected,
}
