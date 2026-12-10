using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.VisualStudio.SolutionPersistence.Serializer;

namespace Uno.UI.DevServer.Cli.Helpers;

/// <summary>
/// The Uno.Sdk version of a solution or folder, as <see cref="UnoSdkVersionResolver"/> finds it from the solution's
/// projects, global.json, <c>UNO_SDK_VERSION</c> and the <c>--sdk-version</c> flag.
/// </summary>
internal sealed class WorkspaceUnoSdkResolver(
	ILogger<WorkspaceUnoSdkResolver>? logger = null,
	UnoSdkOverride? commandLine = null,
	Func<string, string?>? getEnvironmentVariable = null)
{
	private readonly ILogger _logger = logger ?? (ILogger)NullLogger.Instance;
	private readonly UnoSdkOverride _commandLine = commandLine ?? UnoSdkOverride.None;

	/// <summary>From the projects of <paramref name="solutionPath"/>, then the global.json above it.</summary>
	public async Task<UnoSdkResolution> ResolveForSolutionAsync(string solutionPath, CancellationToken ct = default)
	{
		var (projects, readError) = await ReadProjectPathsAsync(solutionPath, ct);
		return UnoSdkVersionResolver.Resolve(projects, Path.GetDirectoryName(solutionPath) ?? solutionPath, searchParents: true, _commandLine, getEnvironmentVariable, readError);
	}

	/// <summary>For a folder with no solution: global.json, in it or (<paramref name="searchParents"/>) above it.</summary>
	public UnoSdkResolution ResolveForDirectory(string directory, bool searchParents = true)
		=> UnoSdkVersionResolver.Resolve([], directory, searchParents, _commandLine, getEnvironmentVariable);

	public async Task<UnoSdkResolution> ResolveAsync(string directory, string? solutionPath, CancellationToken ct = default)
		=> string.IsNullOrWhiteSpace(solutionPath)
			? ResolveForDirectory(directory)
			: await ResolveForSolutionAsync(solutionPath, ct);

	/// <summary>The full paths of the projects the solution lists; empty, with the reason, when it can't be read.</summary>
	private async Task<(IReadOnlyList<string> Projects, string? ReadError)> ReadProjectPathsAsync(string solutionPath, CancellationToken ct)
	{
		try
		{
			var fullSolutionPath = Path.GetFullPath(solutionPath);
			var isXml = SolutionSerializers.SlnXml.IsSupported(fullSolutionPath);
			if (!File.Exists(fullSolutionPath) || (!isXml && !SolutionSerializers.SlnFileV12.IsSupported(fullSolutionPath)))
			{
				return ([], null);
			}

			// Given the path, the serializer would lock the file.
			await using var stream = UnoSdkVersionResolver.OpenShared(fullSolutionPath);
			var model = isXml
				? await SolutionSerializers.SlnXml.OpenAsync(stream, ct).ConfigureAwait(false)
				: await SolutionSerializers.SlnFileV12.OpenAsync(stream, ct).ConfigureAwait(false);
			var solutionDirectory = Path.GetDirectoryName(fullSolutionPath)!;
			return ([.. model.SolutionProjects
				.Select(project => project.FilePath)
				.Where(path => !string.IsNullOrWhiteSpace(path))
				.Select(path => Path.GetFullPath(path, solutionDirectory))], null);
		}
		catch (Exception ex) when (ex is not OperationCanceledException)
		{
			_logger.LogDebug(ex, "Could not read the projects of {Solution} for their Uno.Sdk version", solutionPath);
			return ([], $"Failed to read {solutionPath}: {ex.Message}");
		}
	}
}
