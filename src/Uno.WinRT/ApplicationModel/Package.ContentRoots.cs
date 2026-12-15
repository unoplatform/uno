#nullable enable

using System.IO;
using Uno.Foundation.Logging;
using Uno.Helpers;

namespace Windows.ApplicationModel;

partial class Package
{
	/// <summary>
	/// The path of a file of the app's content: under <paramref name="installRoot"/> when the file is there,
	/// otherwise under the first of <c>WinRTFeatureConfiguration.Package.AdditionalContentRoots</c> that has it.
	/// With <paramref name="resolutionScale"/>, each root is searched for the image's scaled file before the file
	/// itself.
	/// </summary>
	/// <param name="installRoot">The folder the content is installed in.</param>
	/// <param name="relativePath">The file's path relative to a content root.</param>
	/// <param name="resolutionScale">The resolution scale of an image, as a percentage; null for any other file.</param>
	/// <returns>The path of the file, or its path under <paramref name="installRoot"/> when no root has it.</returns>
	internal static string ResolveContentPath(string installRoot, string relativePath, int? resolutionScale = null)
		=> ResolveContentPathAndCacheability(installRoot, relativePath, resolutionScale).Path;

	/// <summary>
	/// Resolves a file of the app's content as <c>ResolveContentPath</c> does, reading the additional roots once.
	/// </summary>
	/// <param name="installRoot">The folder the content is installed in.</param>
	/// <param name="relativePath">The file's path relative to a content root.</param>
	/// <param name="resolutionScale">The resolution scale of an image, as a percentage; null for any other file.</param>
	/// <returns>
	/// The path, and whether it can be kept for the life of the process: always when no additional root is
	/// declared, otherwise only when a root has the file.
	/// </returns>
	internal static (string Path, bool IsCacheable) ResolveContentPathAndCacheability(string installRoot, string relativePath, int? resolutionScale = null)
	{
		var installed = Path.Combine(installRoot, relativePath);
		if (FindScaled(installed, resolutionScale) is { } installedScaled)
		{
			return (installedScaled, true);
		}

		// No further file-system access unless a host declared additional roots.
		var additionalRoots = Uno.WinRTFeatureConfiguration.Package.AdditionalContentRoots;
		if (additionalRoots.Count == 0 || File.Exists(installed))
		{
			return (installed, true);
		}

		for (var i = 0; i < additionalRoots.Count; i++)
		{
			var candidate = Path.Combine(additionalRoots[i], relativePath);
			if (FindScaled(candidate, resolutionScale) is { } scaled)
			{
				return (scaled, true);
			}

			if (File.Exists(candidate))
			{
				return (candidate, true);
			}
		}

		if (typeof(Package).Log().IsEnabled(LogLevel.Debug))
		{
			typeof(Package).Log().Debug(
				$"'{relativePath}' is in neither the install folder '{installRoot}' nor the additional content roots ({string.Join("; ", additionalRoots)}).");
		}

		return (installed, false);
	}

	private static string? FindScaled(string localPath, int? resolutionScale)
		=> resolutionScale is { } scale ? PlatformImageHelpers.FindApplicableScale(localPath, scale) : null;
}
