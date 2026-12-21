namespace Uno.UI.DevServer.Cli.Helpers;

internal interface ISolutionFileFinder
{
	string[] FindSolutionFiles(string directory, int maxDepth = 3);

	/// <summary>The .csproj files under <paramref name="directory"/>, for a workspace without a solution.</summary>
	string[] FindProjectFiles(string directory, int maxDepth = 3);
}

internal sealed class FileSystemSolutionFileFinder : ISolutionFileFinder
{
	public string[] FindSolutionFiles(string directory, int maxDepth = 3)
		=> SolutionFileFinder.FindSolutionFiles(directory, maxDepth);

	public string[] FindProjectFiles(string directory, int maxDepth = 3)
		=> SolutionFileFinder.FindProjectFiles(directory, maxDepth);
}
