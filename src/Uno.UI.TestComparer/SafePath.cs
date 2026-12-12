namespace Uno.UI.TestComparer;

internal static class SafePath
{
	/// <summary>
	/// Resolves a path read from a manifest or an artifact against <paramref name="root"/>.
	/// </summary>
	/// <returns><see langword="null"/> when the path is rooted or climbs out of <paramref name="root"/>.</returns>
	public static string? Resolve(string root, string relativePath)
	{
		if (Path.IsPathRooted(relativePath))
		{
			return null;
		}

		var fullRoot = Path.TrimEndingDirectorySeparator(Path.GetFullPath(root));
		var target = Path.GetFullPath(Path.Join(fullRoot, relativePath));
		return target.StartsWith(fullRoot + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase) ? target : null;
	}

	public static string ResolveOrThrow(string root, string relativePath)
		=> Resolve(root, relativePath) ?? throw new InvalidDataException($"'{relativePath}' is not a path under '{root}'.");
}
