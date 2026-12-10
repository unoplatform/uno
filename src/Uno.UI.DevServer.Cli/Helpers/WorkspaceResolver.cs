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

	public async Task<WorkspaceResolution> ResolveAsync(string requestedDirectory)
	{
		var normalizedRequestedDirectory = Path.GetFullPath(requestedDirectory);
		var solutionFiles = _solutionFileFinder.FindSolutionFiles(normalizedRequestedDirectory);
		if (solutionFiles.Length == 0)
		{
			return new WorkspaceResolution
			{
				RequestedWorkingDirectory = normalizedRequestedDirectory,
				ResolutionKind = WorkspaceResolutionKind.NoCandidates,
				CandidateSolutions = [],
			};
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

		if (candidates.Count == 0)
		{
			var (problem, error) = SummarizeProblems(unoSdkProblems);
			return new WorkspaceResolution
			{
				RequestedWorkingDirectory = normalizedRequestedDirectory,
				ResolutionKind = WorkspaceResolutionKind.NoValidWorkspace,
				CandidateSolutions = [.. solutionFiles],
				UnoSdkProblem = problem,
				UnoSdkError = error,
				UnreadableSolutions = unreadableSolutions,
				WatchedFiles = watchedFiles,
			};
		}

		// Without a global.json, every workspace is its solution's own folder: the requested folder then decides.
		var bestDistance = candidates.Min(GetDistances);
		var bestCandidates = candidates
			.Where(candidate => GetDistances(candidate) == bestDistance)
			.OrderBy(candidate => PathComparison.Normalize(candidate.SolutionPath), StringComparer.Ordinal)
			.ToList();

		if (bestCandidates.Count > 1)
		{
			return new WorkspaceResolution
			{
				RequestedWorkingDirectory = normalizedRequestedDirectory,
				ResolutionKind = WorkspaceResolutionKind.Ambiguous,
				CandidateSolutions = [.. solutionFiles],
				UnreadableSolutions = unreadableSolutions,
				WatchedFiles = watchedFiles,
			};
		}

		var selected = bestCandidates[0];
		var resolutionKind = PathComparison.PathsEqual(selected.WorkspaceDirectory, normalizedRequestedDirectory)
			? WorkspaceResolutionKind.CurrentDirectory
			: WorkspaceResolutionKind.AutoDiscovered;

		return selected.ToResolution(normalizedRequestedDirectory, resolutionKind, WorkspaceSelectionSource.Automatic, solutionFiles) with
		{
			UnreadableSolutions = unreadableSolutions,
			WatchedFiles = watchedFiles,
		};

		(int ToWorkspace, int ToRequestedDirectory) GetDistances(WorkspaceCandidate candidate)
			=> (candidate.WorkspaceDistance, GetDirectoryDistance(normalizedRequestedDirectory, Path.GetDirectoryName(candidate.SolutionPath)!));
	}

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
	/// Resolves the workspace of an explicitly chosen solution, wherever it is: <paramref name="candidateSolutions"/>
	/// are suggestions reported alongside the result, never a filter. It needs an Uno.Sdk version (see
	/// <see cref="UnoSdkVersionResolver"/>); the workspace is the folder of the global.json declaring it, if any, else
	/// the solution's own folder.
	/// </summary>
	internal async Task<WorkspaceResolution> ResolveSolutionAsync(
		string requestedDirectory,
		string solutionPath,
		IReadOnlyList<string> candidateSolutions,
		WorkspaceSelectionSource selectionSource = WorkspaceSelectionSource.UserSelected)
	{
		var normalizedRequestedDirectory = Path.GetFullPath(requestedDirectory);
		var normalizedSolutionPath = Path.GetFullPath(solutionPath);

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

		var resolutionKind = PathComparison.PathsEqual(candidate.WorkspaceDirectory, normalizedRequestedDirectory)
			? WorkspaceResolutionKind.CurrentDirectory
			: WorkspaceResolutionKind.AutoDiscovered;
		return candidate.ToResolution(normalizedRequestedDirectory, resolutionKind, selectionSource, candidateSolutions) with
		{
			IsExplicitSolutionSelection = true,
			UnreadableSolutions = [.. UnreadableSolution.From(normalizedSolutionPath, unoSdk)],
		};

		// An unresolved explicit selection keeps its path: it stays selected (and watched) until it resolves.
		WorkspaceResolution Unresolved(WorkspaceResolutionKind kind, UnoSdkResolution? unoSdk = null)
			=> new()
			{
				RequestedWorkingDirectory = normalizedRequestedDirectory,
				SelectedSolutionPath = normalizedSolutionPath,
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
	/// The workspace of one solution, when an Uno.Sdk version applies to it: the folder of the global.json declaring the
	/// Uno.Sdk, else the solution's own folder.
	/// </summary>
	private async Task<(WorkspaceCandidate? Candidate, UnoSdkResolution? UnoSdk)> ResolveCandidateAsync(string solutionPath)
	{
		var solutionDirectory = Path.GetDirectoryName(solutionPath);
		if (string.IsNullOrWhiteSpace(solutionDirectory))
		{
			return (null, null);
		}

		var unoSdk = await _unoSdkResolver.ResolveForSolutionAsync(solutionPath);
		if (!unoSdk.IsResolved)
		{
			_logger.LogDebug("{Solution} is not an Uno workspace: {Reason}", solutionPath, unoSdk.Error);
			return (null, unoSdk);
		}

		var unoGlobalJson = unoSdk.GlobalJsonPin is not null ? unoSdk.GlobalJsonPath : null;
		var workspaceDirectory = Path.GetDirectoryName(unoGlobalJson) ?? Path.GetFullPath(solutionDirectory);
		return (new WorkspaceCandidate(
			solutionPath,
			workspaceDirectory,
			unoGlobalJson,
			GetDirectoryDistance(workspaceDirectory, solutionDirectory),
			unoSdk), unoSdk);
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

	private sealed record WorkspaceCandidate(
		string SolutionPath,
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
				SelectedSolutionPath = SolutionPath,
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

	/// <summary>
	/// The solution was chosen explicitly (uno_app_select_solution or a solution path at startup), not discovered: file
	/// changes re-resolve this solution instead of auto-discovering the workspace again. A directory override such as
	/// --solution-dir does not set it.
	/// </summary>
	public bool IsExplicitSolutionSelection { get; init; }

	/// <summary>
	/// Why the workspace is not the one the caller asked for, such as a --solution that could not select it, or an
	/// Uno.Sdk pin that loses to another one. Discovery reports these with its own warnings.
	/// </summary>
	public IReadOnlyList<string> Warnings { get; init; } = [];

	/// <summary>The solutions of which a file couldn't be read, so this resolution says nothing reliable about them.</summary>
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
