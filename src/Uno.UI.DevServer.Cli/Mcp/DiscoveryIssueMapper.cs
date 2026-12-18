using Uno.UI.DevServer.Cli.Helpers;

namespace Uno.UI.DevServer.Cli.Mcp;

/// <summary>
/// Maps structural fields from <see cref="DiscoveryInfo"/> to <see cref="ValidationIssue"/> instances
/// for inclusion in health reports. Uses nullability of discovery fields (not string matching on
/// warning/error text) to determine which issues to report. Also explains why an explicitly selected solution
/// is not served, which needs a look at the file system.
/// </summary>
/// <seealso href="../health-diagnostics.md"/>
internal static class DiscoveryIssueMapper
{
	/// <summary>
	/// Why an explicitly selected solution does not resolve to an Uno workspace: it is missing, or no Uno.Sdk version
	/// applies to it (<paramref name="unoSdkError"/> says why, as <see cref="UnoSdkVersionResolver"/> found). A kept
	/// selection (<paramref name="selectionIsKept"/>) starts by itself once fixed; a rejected one must be selected again.
	/// </summary>
	public static ValidationIssue MapUnresolvedSelection(
		string solutionPath,
		bool selectionIsKept,
		UnoSdkProblem unoSdkProblem = UnoSdkProblem.None,
		string? unoSdkError = null)
	{
		var then = selectionIsKept
			? "the selection then starts by itself; or select another solution with uno_app_select_solution."
			: "then call uno_app_select_solution again, or select another solution.";

		if (!File.Exists(solutionPath))
		{
			return Issue($"The selected solution {solutionPath} does not exist.", $"Restore it ({then})");
		}

		return Issue(
			unoSdkError is null ? $"No Uno.Sdk version applies to {solutionPath}." : $"No Uno.Sdk version applies to {solutionPath}: {unoSdkError}",
			$"{GetUnoSdkRemediation(unoSdkProblem)} ({then})",
			GetUnresolvedWorkspaceCode(unoSdkProblem));

		static ValidationIssue Issue(string message, string remediation, IssueCode code = IssueCode.WorkspaceNotResolved)
			=> new()
			{
				Code = code,
				Severity = ValidationSeverity.Fatal,
				Message = message,
				Remediation = remediation,
			};
	}

	private static IssueCode GetUnresolvedWorkspaceCode(UnoSdkProblem problem)
		=> problem == UnoSdkProblem.ProjectsDisagree ? IssueCode.UnoSdkPinsConflict : IssueCode.WorkspaceNotResolved;

	/// <summary>How to give a solution a usable Uno.Sdk version.</summary>
	// A kept selection without a global.json is watched from its own folder (ProxyLifecycleManager
	// .GetSelectedSolutionObservationRoot), so a global.json added higher up is not seen: hence "the solution's".
	internal static string GetUnoSdkRemediation(UnoSdkProblem problem)
		=> problem switch
		{
			UnoSdkProblem.ProjectsDisagree => "Use the same Uno.Sdk version in every app project",
			UnoSdkProblem.Unreadable => "Fix the files the message names, so they can be read",
			UnoSdkProblem.InvalidOverride => $"Fix {UnoSdkVersionResolver.PackageFlag} or {UnoSdkVersionResolver.PackageVariable}",
			_ => "Pin the Uno.Sdk version in the app project's Sdk attribute (Sdk=\"Uno.Sdk/x.y.z\"), or in the msbuild-sdks of the solution's global.json",
		};

	/// <summary>
	/// The uno_health issue for an explicit selection the DevServer does not serve: it does not resolve, or the monitor
	/// found no solution to launch because its file went away before the workspace watcher noticed. The monitor's flag
	/// counts only while the file is really missing, since it can lag behind a restored file. An ambiguous workspace,
	/// which starts no host and so has no discovery to report it, gets its issue here too.
	/// </summary>
	public static ValidationIssue? MapSelectionIssue(WorkspaceSelectionSnapshot? selection, bool monitorFoundNoSolution)
		=> selection switch
		{
			{ IsExplicitSolutionSelection: true, SelectedSolutionPath: { Length: > 0 } selectedSolution }
				when selection.EffectiveWorkspaceDirectory is null || (monitorFoundNoSolution && !File.Exists(selectedSolution))
				=> MapUnresolvedSelection(selectedSolution, selectionIsKept: true, selection.UnoSdkProblem, selection.UnoSdkError),
			{ ResolutionKind: WorkspaceResolutionKind.Ambiguous } => AmbiguousWorkspace(betweenProjects: selection.CandidateProjects is { Count: > 0 }),
			_ => null,
		};

	private static ValidationIssue AmbiguousWorkspace(bool betweenProjects)
		=> new()
		{
			Code = IssueCode.WorkspaceAmbiguous,
			Severity = ValidationSeverity.Warning,
			Message = betweenProjects
				? "Multiple Uno app projects, and no solution, matched the current directory. The DevServer host was not started automatically."
				: "Multiple Uno solutions matched the current directory. The DevServer host was not started automatically.",
			Remediation = betweenProjects
				? "Start the MCP bridge from the intended project's folder or with --workspace <its folder> (candidateProjects lists the ones found), or add a solution listing it and call uno_app_select_solution."
				: "Call uno_app_select_solution with the absolute path of the intended .sln or .slnx (candidateSolutions lists the ones found), or start the MCP bridge from a more specific directory or with --workspace.",
		};

	private static string RetryStartup(DiscoveryInfo discovery)
		=> discovery.SelectedProjectPath is null
			? "call 'uno_app_select_solution' again with the intended solution path to retry startup"
			: "restart the MCP bridge to retry startup (uno_app_select_solution takes only a solution)";

	public static List<ValidationIssue> MapDiscoveryIssues(DiscoveryInfo? discovery)
	{
		var issues = new List<ValidationIssue>();

		if (discovery is null)
		{
			return issues;
		}

		if (discovery.ResolutionKind == WorkspaceResolutionKind.Ambiguous)
		{
			issues.Add(AmbiguousWorkspace(betweenProjects: discovery.CandidateProjects.Count > 0));
			return issues;
		}

		if (discovery.ResolutionKind == WorkspaceResolutionKind.NoValidWorkspace)
		{
			issues.Add(new ValidationIssue
			{
				Code = GetUnresolvedWorkspaceCode(discovery.UnoSdkProblem),
				Severity = ValidationSeverity.Fatal,
				Message = (discovery.CandidateProjects.Count > 0 ? "Uno app projects" : "Solution files", discovery.UnoSdkError) switch
				{
					(var found, { } unoSdkError) => $"{found} were found, but none resolved to a valid Uno workspace: {unoSdkError}",
					(var found, null) => $"{found} were found, but no Uno.Sdk version applies to any of them.",
				},
				Remediation = $"{GetUnoSdkRemediation(discovery.UnoSdkProblem)}. If the repo changed after startup, restart the MCP bridge after fixing the workspace.",
			});
			return issues;
		}

		if (discovery.ResolutionKind == WorkspaceResolutionKind.NoCandidates)
		{
			issues.Add(new ValidationIssue
			{
				Code = IssueCode.NoSolutionFound,
				Severity = ValidationSeverity.Warning,
				Message = "No .sln or .slnx file, nor Uno app project, found in the working directory or its subdirectories.",
				Remediation = "Create an Uno Platform project first (e.g. 'dotnet new unoapp'), then tools will become available automatically.",
			});
			return issues;
		}

		if (discovery.UnoSdkPackage is null || discovery.UnoSdkVersion is null)
		{
			issues.Add(new ValidationIssue
			{
				Code = discovery.UnoSdkProblem is UnoSdkProblem.None or UnoSdkProblem.NotFound
					? IssueCode.UnoSdkVersionNotFound
					: GetUnresolvedWorkspaceCode(discovery.UnoSdkProblem),
				Severity = ValidationSeverity.Fatal,
				Message = discovery.UnoSdkError ?? "No Uno.Sdk version found in the projects' Sdk attribute or in global.json.",
				Remediation = $"{GetUnoSdkRemediation(discovery.UnoSdkProblem)}.",
			});
			return issues; // Nothing else can be checked without the Uno SDK
		}

		if (discovery.UnoSdkPath is null)
		{
			issues.Add(new ValidationIssue
			{
				Code = IssueCode.SdkNotInCache,
				Severity = ValidationSeverity.Fatal,
				Message = $"Uno SDK package {discovery.UnoSdkPackage} {discovery.UnoSdkVersion} not found in NuGet cache.",
				Remediation = $"Run 'dotnet restore' to download the Uno SDK package, then {RetryStartup(discovery)}.",
			});
			return issues;
		}

		if (discovery.PackagesJsonPath is null)
		{
			issues.Add(new ValidationIssue
			{
				Code = IssueCode.PackagesJsonNotFound,
				Severity = ValidationSeverity.Warning,
				Message = "packages.json not found in the Uno SDK package.",
				Remediation = "This may indicate a corrupted SDK package. Try clearing the NuGet cache and restoring.",
			});
		}

		if (discovery.DotNetVersion is null)
		{
			issues.Add(new ValidationIssue
			{
				Code = IssueCode.DotNetNotFound,
				Severity = ValidationSeverity.Fatal,
				Message = "Unable to determine the installed .NET version.",
				Remediation = "Ensure 'dotnet' is available on the PATH.",
			});
		}

		if (discovery.DevServerPackageVersion is not null && discovery.DevServerPackagePath is null)
		{
			issues.Add(new ValidationIssue
			{
				Code = IssueCode.DevServerPackageNotCached,
				Severity = ValidationSeverity.Fatal,
				Message = $"Uno.WinUI.DevServer {discovery.DevServerPackageVersion} not found in NuGet cache.",
				Remediation = $"Run 'dotnet restore' to download the DevServer package, then {RetryStartup(discovery)}.",
			});
		}

		if (discovery.DevServerPackagePath is not null && discovery.DotNetTfm is not null && discovery.HostPath is null)
		{
			issues.Add(new ValidationIssue
			{
				Code = IssueCode.HostBinaryNotFound,
				Severity = ValidationSeverity.Fatal,
				Message = "DevServer host binary not found in the expected package location.",
				Remediation = "The DevServer package may be corrupted. Try clearing the NuGet cache and restoring.",
			});
		}

		// Add-in specific issues
		if (discovery.SettingsPackageVersion is not null && discovery.SettingsPackagePath is null)
		{
			issues.Add(new ValidationIssue
			{
				Code = IssueCode.AddInPackageNotCached,
				Severity = ValidationSeverity.Warning,
				Message = $"Add-in package uno.settings.devserver {discovery.SettingsPackageVersion} not found in NuGet cache.",
				Remediation = $"Run 'dotnet restore' to download the package, then {RetryStartup(discovery)}.",
			});
		}

		if (discovery.AddInDiscoveryFailed)
		{
			issues.Add(new ValidationIssue
			{
				Code = IssueCode.AddInDiscoveryFallback,
				Severity = ValidationSeverity.Warning,
				Message = "Convention-based add-in discovery failed. The server will use MSBuild fallback.",
				Remediation = "Check that NuGet packages are properly restored.",
			});
		}

		return issues;
	}
}
