#nullable enable

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Xml;
using System.Xml.Linq;

namespace Uno.UI.DevServer.Cli.Helpers;

/// <summary>Where the tools found the Uno.Sdk version.</summary>
internal enum UnoSdkSource
{
	None,

	/// <summary>A project's <c>&lt;Project Sdk="Uno.Sdk/x.y.z"&gt;</c>, or its <c>&lt;Sdk Name="Uno.Sdk" Version="x.y.z" /&gt;</c>.</summary>
	ProjectSdkAttribute,

	/// <summary>The <c>msbuild-sdks</c> section of the nearest global.json.</summary>
	GlobalJson,

	/// <summary><c>UNO_SDK_VERSION</c> (and <c>UNO_SDK_PACKAGE</c>).</summary>
	EnvironmentVariable,

	/// <summary><c>--sdk-version</c> (and <c>--sdk-package</c>).</summary>
	CommandLine,
}

/// <summary>Why <see cref="UnoSdkVersionResolver"/> found no usable version.</summary>
internal enum UnoSdkProblem
{
	None,

	/// <summary>No project, global.json, environment variable or flag gives a version.</summary>
	NotFound,

	/// <summary>The app projects use different versions, through their <c>Sdk</c> attribute or global.json.</summary>
	ProjectsDisagree,

	/// <summary>The <c>--sdk-*</c> / <c>UNO_SDK_*</c> values are invalid, or the package is set without a version.</summary>
	InvalidOverride,

	/// <summary>No version was found, but a file that may give one can't be read.</summary>
	Unreadable,
}

/// <summary>The <c>--sdk-package</c> / <c>--sdk-version</c> values given on the command line, if any.</summary>
internal sealed record UnoSdkOverride(string? Package, string? Version)
{
	public static UnoSdkOverride None { get; } = new(null, null);
}

/// <summary>An Uno.Sdk package and version, as a project or global.json pins it.</summary>
internal sealed record UnoSdkPin(string Package, string Version)
{
	// NuGet versions are case-insensitive.
	public bool Equals(UnoSdkPin? other)
		=> other is not null && Package == other.Package && string.Equals(Version, other.Version, StringComparison.OrdinalIgnoreCase);

	public override int GetHashCode() => StringComparer.OrdinalIgnoreCase.GetHashCode(Version);

	public override string ToString() => $"{Package} {Version}";
}

/// <summary>A project that uses the Uno.Sdk, with the version it pins, if any.</summary>
/// <param name="Version">Null when the project names no version, which leaves it to global.json.</param>
/// <param name="IsApp">Whether the project file sets <c>OutputType</c> to <c>Exe</c> or <c>WinExe</c>.</param>
internal sealed record UnoSdkProject(string Path, string Package, string? Version, bool IsApp)
{
	public UnoSdkPin? Pin => Version is null ? null : new(Package, Version);
}

internal sealed record UnoSdkResolution
{
	public string? Package { get; init; }

	public string? Version { get; init; }

	public UnoSdkSource Source { get; init; }

	/// <summary>The project or global.json the version came from, or the environment variable or flag that gave it.</summary>
	public string? SourcePath { get; init; }

	/// <summary>The nearest global.json, whether or not it declares the Uno.Sdk.</summary>
	public string? GlobalJsonPath { get; init; }

	/// <summary>The Uno.Sdk that <see cref="GlobalJsonPath"/> declares, even when a project's pin wins over it.</summary>
	public UnoSdkPin? GlobalJsonPin { get; init; }

	/// <summary>The files whose edits can change the result: the given projects, and the global.json. A new global.json may too.</summary>
	public IReadOnlyList<string> WatchedFiles { get; init; } = [];

	/// <summary>
	/// The files that can't be read, such as one being written, with the reason. The result may then miss a pin, so a tool
	/// that already has a version should keep it.
	/// </summary>
	public IReadOnlyList<string> ReadErrors { get; init; } = [];

	/// <summary>Pins that lose to another one, so the user knows they have no effect.</summary>
	public IReadOnlyList<string> Warnings { get; init; } = [];

	/// <summary>Why no version was found, or why the projects' pins can't be used.</summary>
	public string? Error { get; init; }

	public UnoSdkProblem Problem { get; init; }

	public bool IsResolved => Error is null && Package is not null && Version is not null;
}

/// <summary>
/// Finds the Uno.Sdk version the build uses, for the tools around it (DevServer, IDE extensions), without running
/// MSBuild. The app projects decide: each uses the version in its <c>Sdk</c> attribute, else global.json's, as NuGet's
/// SDK resolver does. Libraries pinning another version only get a warning, as from MSBuild (MSB4240), which then uses
/// the first version it resolves for both: the app's when building the app, but maybe the library's when building the
/// solution. <c>UNO_SDK_VERSION</c> or <c>--sdk-version</c> only apply when no app has a version.
/// </summary>
/// <remarks>Compiled into both the DevServer CLI and the Visual Studio extension (.NET Framework).</remarks>
internal static class UnoSdkVersionResolver
{
	public const string DefaultPackage = "Uno.Sdk";
	public const string PrivatePackage = "Uno.Sdk.Private";
	public const string VersionVariable = "UNO_SDK_VERSION";
	public const string PackageVariable = "UNO_SDK_PACKAGE";
	public const string VersionFlag = "--sdk-version";
	public const string PackageFlag = "--sdk-package";

	/// <summary>How discovery reports each <see cref="UnoSdkSource"/>, e.g. in <c>disco --json</c>.</summary>
	public static string? ToDisplayName(UnoSdkSource source)
		=> source switch
		{
			UnoSdkSource.ProjectSdkAttribute => "project",
			UnoSdkSource.GlobalJson => "global.json",
			UnoSdkSource.EnvironmentVariable => "environment",
			UnoSdkSource.CommandLine => "command-line",
			_ => null,
		};

	// NuGet's version syntax: 1 to 4 numbers, then an optional SemVer 2.0 pre-release and build metadata.
#pragma warning disable SYSLIB1045 // .NET Framework, which the VS extension targets, has no GeneratedRegex
	private static readonly Regex _nuGetVersion = new(
		@"^[0-9]+(\.[0-9]+){0,3}(-[0-9A-Za-z-]+(\.[0-9A-Za-z-]+)*)?(\+[0-9A-Za-z-]+(\.[0-9A-Za-z-]+)*)?\z",
		RegexOptions.CultureInvariant);
#pragma warning restore SYSLIB1045

	/// <summary>Whether <paramref name="version"/> is a NuGet version, so it can't make a package path leave the NuGet cache.</summary>
	public static bool IsNuGetVersion(string? version) => version is not null && _nuGetVersion.IsMatch(version);

	private static readonly JsonDocumentOptions _globalJsonOptions = new()
	{
		CommentHandling = JsonCommentHandling.Skip,
		AllowTrailingCommas = true,
	};

	/// <param name="projectPaths">
	/// The projects whose <c>Sdk</c> attribute may pin the version, e.g. a solution's. When some are given but none uses
	/// the Uno.Sdk, the environment variables and flags don't apply: they would make any solution look like an Uno one.
	/// </param>
	/// <param name="searchDirectory">Where to start looking for global.json.</param>
	/// <param name="searchParents">Whether global.json may be in a parent of <paramref name="searchDirectory"/>.</param>
	/// <param name="commandLine">The <c>--sdk-package</c> / <c>--sdk-version</c> values.</param>
	/// <param name="getEnvironmentVariable">Reads <c>UNO_SDK_VERSION</c> / <c>UNO_SDK_PACKAGE</c>; the process environment by default.</param>
	/// <param name="solutionReadError">Why the solution's projects can't be listed, when <paramref name="projectPaths"/> is empty for that reason.</param>
	public static UnoSdkResolution Resolve(
		IEnumerable<string> projectPaths,
		string searchDirectory,
		bool searchParents = true,
		UnoSdkOverride? commandLine = null,
		Func<string, string?>? getEnvironmentVariable = null,
		string? solutionReadError = null)
	{
		// The first of these that has a version wins:
		// 1. The app projects: each uses the version in its Sdk attribute, else global.json's. Different versions are an error.
		// 2. The nearest global.json, when no project uses the Uno.Sdk.
		// 3. --sdk-version, else UNO_SDK_VERSION, unless projects are given and none uses the Uno.Sdk.
		// 4. Otherwise, an error says what was checked.
		// A different version that loses, such as a library's, is only a warning.

		var warnings = new List<string>();
		var readErrors = new List<string>();
		if (solutionReadError is not null)
		{
			readErrors.Add(solutionReadError);
		}

		var watchedFiles = new List<string>();

		var globalJsonPath = searchParents ? FindGlobalJson(searchDirectory) : FindGlobalJsonIn(searchDirectory);
		UnoSdkPin? globalJsonPin = null;
		string? globalJsonReadError = null;
		if (globalJsonPath is not null)
		{
			watchedFiles.Add(globalJsonPath);
			globalJsonPin = ReadGlobalJson(globalJsonPath, out var globalJsonWarning, out globalJsonReadError);
			AddProblems(globalJsonWarning, globalJsonReadError);
		}

		var projects = new List<UnoSdkProject>();
		var listedProjects = 0;
		foreach (var projectPath in projectPaths)
		{
			listedProjects++;
			watchedFiles.Add(projectPath);
			var project = ReadProject(projectPath, out var projectWarning, out var projectReadError);
			if (project is not null)
			{
				projects.Add(project);
			}

			AddProblems(projectWarning, projectReadError);
		}

		// Every result starts from this one. Files that can't be read are added to its warnings, except when no version
		// is found: the error then names them, as they may be why.
		var unresolved = new UnoSdkResolution
		{
			GlobalJsonPath = globalJsonPath,
			GlobalJsonPin = globalJsonPin,
			WatchedFiles = watchedFiles,
			ReadErrors = readErrors,
			Warnings = warnings,
		};

		// Rule 3's version is read first, as the rules before it warn when they ignore it.
		var overridesApply = listedProjects == 0 || projects.Count > 0;
		string? overrideError = null;
		var overrideValue = overridesApply ? ReadOverride(commandLine, getEnvironmentVariable ?? Environment.GetEnvironmentVariable, out overrideError) : null;

		// 1. The app projects: each uses the version in its Sdk attribute, else global.json's.
		// When no project file says it's an app (e.g. OutputType set in Directory.Build.props), every project counts as one.
		var apps = projects.Where(project => project.IsApp).ToList() is { Count: > 0 } found ? found : projects;
		var appVersions = apps
			.Select(project => (Project: project, Pin: project.Pin ?? globalJsonPin))
			.Where(app => app.Pin is not null)
			.ToList();

		if (appVersions.Count > 0)
		{
			var (app, pin) = (appVersions[0].Project, appVersions[0].Pin!);
			// Different versions are an error.
			if (appVersions.FirstOrDefault(other => other.Pin != pin) is { Pin: { } otherPin } other)
			{
				warnings.AddRange(readErrors);
				return unresolved with
				{
					Problem = UnoSdkProblem.ProjectsDisagree,
					Error = $"The app projects use different Uno.Sdk versions: {Describe(app, pin)}, and {Describe(other.Project, otherPin)}. Use the same version in every app project.",
				};
			}

			// A different version that loses is only a warning: global.json's, then the libraries'.
			var pinningApp = apps.FirstOrDefault(project => project.Pin is not null);
			if (pinningApp is not null && globalJsonPin is not null && globalJsonPin != pin)
			{
				warnings.Add($"{globalJsonPath} pins {globalJsonPin} in msbuild-sdks, but {pinningApp.Path} pins {pin} in its Sdk attribute, which is the version it builds with.");
			}

			foreach (var library in projects.Except(apps).Where(library => library.Pin is not null && library.Pin != pin))
			{
				warnings.Add($"{library.Path} pins {library.Pin} in its Sdk attribute, but the app uses {pin}. MSBuild builds every project of the app with the first version it resolves (warning MSB4240), so pin {pin} there too.");
			}

			return pinningApp is not null
				? Resolved(pin, UnoSdkSource.ProjectSdkAttribute, pinningApp.Path)
				: Resolved(pin, UnoSdkSource.GlobalJson, globalJsonPath!);
		}

		// 2. The nearest global.json: no project uses the Uno.Sdk, or its version would have been an app's.
		if (globalJsonPin is not null)
		{
			return Resolved(globalJsonPin, UnoSdkSource.GlobalJson, globalJsonPath!);
		}

		// 3. --sdk-version, else UNO_SDK_VERSION. An invalid one is an error.
		if (overrideError is not null)
		{
			warnings.AddRange(readErrors);
			return unresolved with { Problem = UnoSdkProblem.InvalidOverride, Error = overrideError };
		}

		if (overrideValue is { } value)
		{
			warnings.AddRange(readErrors);
			return unresolved with
			{
				Package = value.Pin.Package,
				Version = value.Pin.Version,
				Source = value.Source,
				SourcePath = value.Name,
			};
		}

		// 4. Otherwise, an error says what was checked.
		return unresolved with
		{
			Problem = readErrors.Count > 0 ? UnoSdkProblem.Unreadable : UnoSdkProblem.NotFound,
			Error = "No Uno.Sdk version found. "
				+ (!overridesApply ? $"None of the projects uses the Uno.Sdk, so {VersionVariable} and {VersionFlag} don't apply, and "
					: projects.Any(project => project.Pin is not null) ? "No app project pins one in its Sdk attribute (Sdk=\"Uno.Sdk/x.y.z\"), "
					: "No project pins one in its Sdk attribute (Sdk=\"Uno.Sdk/x.y.z\"), ")
				+ (globalJsonPath is null
					? $"no global.json was found {(searchParents ? "in or above" : "in")} {searchDirectory}"
					: globalJsonReadError is not null
						? $"{globalJsonPath} can't be read"
						: $"{globalJsonPath} does not declare Uno.Sdk or Uno.Sdk.Private in msbuild-sdks")
				+ (overridesApply ? $", and neither {VersionVariable} nor {VersionFlag} is set." : ".")
				+ string.Concat(readErrors.Select(readError => $" {readError}")),
		};

		void AddProblems(string? warning, string? readError)
		{
			if (warning is not null)
			{
				warnings.Add(warning);
			}

			if (readError is not null)
			{
				readErrors.Add(readError);
			}
		}

		string Describe(UnoSdkProject project, UnoSdkPin pin)
			=> project.Pin is null ? $"{pin} in {project.Path} (from {globalJsonPath})" : $"{pin} in {project.Path}";

		UnoSdkResolution Resolved(UnoSdkPin pin, UnoSdkSource source, string sourcePath)
		{
			if (overrideValue is { } ignored && ignored.Pin != pin)
			{
				warnings.Add($"{ignored.Name} ({ignored.Pin}) is ignored: {sourcePath} pins {pin}, which wins.");
			}

			warnings.AddRange(readErrors);
			return unresolved with
			{
				Package = pin.Package,
				Version = pin.Version,
				Source = source,
				SourcePath = sourcePath,
			};
		}
	}

	/// <summary>The nearest global.json in or above <paramref name="startDirectory"/>, as the .NET SDK finds it.</summary>
	public static string? FindGlobalJson(string startDirectory)
	{
		for (var directory = Path.GetFullPath(startDirectory); directory is not null; directory = Path.GetDirectoryName(directory))
		{
			if (FindGlobalJsonIn(directory) is { } globalJson)
			{
				return globalJson;
			}
		}

		return null;
	}

	/// <summary>The Uno.Sdk the <c>msbuild-sdks</c> section of a global.json declares, if any.</summary>
	/// <param name="warning">Why a declared version is ignored, if it is.</param>
	/// <param name="readError">Why the file can't be read, if it can't.</param>
	private static UnoSdkPin? ReadGlobalJson(string globalJsonPath, out string? warning, out string? readError)
	{
		warning = null;
		readError = null;
		try
		{
			using var reader = new StreamReader(OpenShared(globalJsonPath));
			using var document = JsonDocument.Parse(reader.ReadToEnd(), _globalJsonOptions);
			if (document.RootElement.ValueKind == JsonValueKind.Object
				&& document.RootElement.TryGetProperty("msbuild-sdks", out var sdks)
				&& sdks.ValueKind == JsonValueKind.Object)
			{
				foreach (var package in (string[])[DefaultPackage, PrivatePackage])
				{
					if (sdks.TryGetProperty(package, out var version)
						&& version.ValueKind == JsonValueKind.String
						&& version.GetString() is { Length: > 0 } text)
					{
						if (!IsNuGetVersion(text.Trim()))
						{
							warning = $"{globalJsonPath} declares {package} '{text.Trim()}' in msbuild-sdks, which isn't a NuGet version, so it's ignored.";
							return null;
						}

						return new UnoSdkPin(package, text.Trim());
					}
				}
			}
		}
		catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException)
		{
			readError = $"Failed to read {globalJsonPath}: {e.Message}";
		}

		return null;
	}

	/// <summary>The Uno.Sdk <paramref name="projectPath"/> uses, if it can be read and uses one.</summary>
	/// <param name="readError">Why the file can't be read, if it can't.</param>
	public static UnoSdkProject? ReadUnoSdkProject(string projectPath, out string? readError) => ReadProject(projectPath, out _, out readError);

	/// <summary>
	/// The Uno.Sdk a project uses, in its <c>Sdk</c> attribute (<c>Uno.Sdk</c> or <c>Uno.Sdk/x.y.z</c>, one of a
	/// semicolon-separated list) or in an <c>&lt;Sdk Name="Uno.Sdk" /&gt;</c> element, with the version it pins, if any.
	/// Null when the project doesn't use the Uno.Sdk, doesn't exist, or can't be read.
	/// </summary>
	/// <param name="warning">Why a pinned version is ignored, if it is.</param>
	/// <param name="readError">Why the file can't be read, if it can't.</param>
	private static UnoSdkProject? ReadProject(string projectPath, out string? warning, out string? readError)
	{
		warning = null;
		readError = null;
		XElement root;
		try
		{
			using var stream = OpenShared(projectPath);
			// Project files have no DTD: one is refused rather than expanded.
			using var reader = XmlReader.Create(stream, new XmlReaderSettings { DtdProcessing = DtdProcessing.Prohibit, XmlResolver = null });
			root = XDocument.Load(reader).Root!;
		}
		catch (Exception e) when (e is FileNotFoundException or DirectoryNotFoundException)
		{
			return null;
		}
		catch (Exception e) when (e is IOException or UnauthorizedAccessException or XmlException)
		{
			// Other project types don't have to be XML files (.vdproj), or files at all (web sites).
			if (IsDotNetProject(projectPath))
			{
				readError = $"Failed to read {projectPath}: {e.Message}";
			}

			return null;
		}

		if (root.Name.LocalName != "Project")
		{
			return null;
		}

		var attributeSdks = (((string?)root.Attribute("Sdk")) ?? "")
			.Split(';')
			.Select(sdk => sdk.Split('/'))
			.Select(parts => (Name: parts[0].Trim(), Version: parts.Length == 2 ? parts[1].Trim() : ""));
		var elementSdks = root.Elements()
			.Where(element => element.Name.LocalName == "Sdk")
			.Select(element => (Name: ((string?)element.Attribute("Name") ?? "").Trim(), Version: ((string?)element.Attribute("Version") ?? "").Trim()));

		foreach (var (name, version) in attributeSdks.Concat(elementSdks))
		{
			if (ToPackage(name) is not { } package)
			{
				continue;
			}

			string? pinned = null;

			// "min=x.y.z" is a minimum, not the version NuGet resolves.
			if (version.Length > 0 && !version.StartsWith("min=", StringComparison.OrdinalIgnoreCase))
			{
				if (IsNuGetVersion(version))
				{
					pinned = version;
				}
				else
				{
					warning = $"{projectPath} pins {package} '{version}' in its Sdk attribute, which isn't a NuGet version, so it's ignored.";
				}
			}

			var isApp = root.Descendants()
				.Where(element => element.Name.LocalName == "OutputType")
				.Any(element => element.Value.Trim() is var type
					&& (type.Equals("Exe", StringComparison.OrdinalIgnoreCase) || type.Equals("WinExe", StringComparison.OrdinalIgnoreCase)));

			return new UnoSdkProject(projectPath, package, pinned, isApp);
		}

		return null;
	}

	/// <summary>Opens a file without locking it: the tools read while the user saves, renames or switches branches, which must not fail.</summary>
	public static FileStream OpenShared(string path)
		=> new(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);

	/// <summary>Whether the file is a project whose <c>Sdk</c> can pin the Uno.Sdk: C#, F# or Visual Basic.</summary>
	public static bool IsDotNetProject(string path)
		=> Path.GetExtension(path) is { } extension
			&& (extension.Equals(".csproj", StringComparison.OrdinalIgnoreCase)
				|| extension.Equals(".fsproj", StringComparison.OrdinalIgnoreCase)
				|| extension.Equals(".vbproj", StringComparison.OrdinalIgnoreCase));

	private static string? FindGlobalJsonIn(string directory)
	{
		var globalJson = Path.Combine(directory, "global.json");
		return File.Exists(globalJson) ? globalJson : null;
	}

	private static string? ToPackage(string name)
		=> string.Equals(name, DefaultPackage, StringComparison.OrdinalIgnoreCase) ? DefaultPackage
			: string.Equals(name, PrivatePackage, StringComparison.OrdinalIgnoreCase) ? PrivatePackage
			: null;

	/// <summary>The version from <c>--sdk-version</c>, else from <c>UNO_SDK_VERSION</c>, with its package.</summary>
	private static (UnoSdkPin Pin, UnoSdkSource Source, string Name)? ReadOverride(
		UnoSdkOverride? commandLine,
		Func<string, string?> getEnvironmentVariable,
		out string? error)
	{
		error = null;
		var fromCommandLine = Read(commandLine?.Version, commandLine?.Package, VersionFlag, PackageFlag, UnoSdkSource.CommandLine, ref error);
		var fromEnvironment = Read(getEnvironmentVariable(VersionVariable), getEnvironmentVariable(PackageVariable), VersionVariable, PackageVariable, UnoSdkSource.EnvironmentVariable, ref error);
		return error is null ? fromCommandLine ?? fromEnvironment : null;

		static (UnoSdkPin, UnoSdkSource, string)? Read(string? version, string? package, string versionName, string packageName, UnoSdkSource source, ref string? error)
		{
			version = string.IsNullOrWhiteSpace(version) ? null : version!.Trim();
			package = string.IsNullOrWhiteSpace(package) ? null : package!.Trim();
			if (version is null)
			{
				if (package is not null)
				{
					error ??= $"{packageName} is set without {versionName}.";
				}

				return null;
			}

			if (package is not null && ToPackage(package) is null)
			{
				error ??= $"{packageName} must be {DefaultPackage} or {PrivatePackage}, not '{package}'.";
				return null;
			}

			if (!IsNuGetVersion(version))
			{
				error ??= $"{versionName} must be a NuGet version, such as 7.1.0, not '{version}'.";
				return null;
			}

			return (new UnoSdkPin(package is null ? DefaultPackage : ToPackage(package)!, version), source, versionName);
		}
	}
}
