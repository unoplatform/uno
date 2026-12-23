#nullable enable

using System.IO;

namespace Uno.Storage.Internal;

/// <summary>
/// Decides which files <see cref="LauncherFileProvider"/> opens: any file for reading,
/// but for writing only a camera capture target, a file directly in the capture folder.
/// </summary>
/// <remarks>
/// It is a rule rather than a list of files, so it still holds when Android restarts the app's process for the camera to save.
/// Another app reaches the provider only through a URI grant for one exact file, so this is a second line of defense.
/// </remarks>
internal static class LauncherFileAccess
{
	/// <summary>
	/// Returns the normalized path to open, or <see langword="null"/> when <paramref name="mode"/> writes
	/// and the file isn't directly in <paramref name="captureFolder"/>.
	/// </summary>
	/// <remarks>The normalized path is opened, so <c>..</c> segments can't reach a file other than the one checked.</remarks>
	internal static string? GetPathToOpen(string path, string mode, string captureFolder)
	{
		var fullPath = Path.GetFullPath(path);
		var isCaptureTarget = Path.GetFileName(fullPath).Length > 0
			&& Path.GetDirectoryName(fullPath) == Path.TrimEndingDirectorySeparator(Path.GetFullPath(captureFolder));

		return mode == "r" || isCaptureTarget ? fullPath : null;
	}
}
