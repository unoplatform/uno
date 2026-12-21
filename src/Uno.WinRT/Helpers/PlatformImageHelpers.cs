using System.IO;
using Windows.ApplicationModel;
using Windows.Graphics.Display;

namespace Uno.Helpers;

internal static partial class PlatformImageHelpers
{
	private static readonly int[] KnownScales =
	{
		(int)ResolutionScale.Scale100Percent,
		(int)ResolutionScale.Scale120Percent,
		(int)ResolutionScale.Scale125Percent,
		(int)ResolutionScale.Scale140Percent,
		(int)ResolutionScale.Scale150Percent,
		(int)ResolutionScale.Scale160Percent,
		(int)ResolutionScale.Scale175Percent,
		(int)ResolutionScale.Scale180Percent,
		(int)ResolutionScale.Scale200Percent,
		(int)ResolutionScale.Scale225Percent,
		(int)ResolutionScale.Scale250Percent,
		(int)ResolutionScale.Scale300Percent,
		(int)ResolutionScale.Scale350Percent,
		(int)ResolutionScale.Scale400Percent,
		(int)ResolutionScale.Scale450Percent,
		(int)ResolutionScale.Scale500Percent
	};

	/// <summary>
	/// The file to load for an image of the app's content at a resolution scale: its scaled file when there is
	/// one, in the install folder first, then in each of
	/// <c>WinRTFeatureConfiguration.Package.AdditionalContentRoots</c>.
	/// </summary>
	/// <param name="relativePath">The image's path relative to a content root.</param>
	/// <param name="resolutionScale">The resolution scale, as a percentage.</param>
	/// <returns>
	/// The path of the file, or the image's path in the install folder when no root has it; and whether the path can
	/// be kept for the life of the process: not when a host declared additional content roots and no root has the
	/// file yet, as the host adds files while it runs.
	/// </returns>
	internal static (string Path, bool IsCacheable) ResolveScaledPath(string relativePath, int resolutionScale)
		=> Package.ResolveContentPathAndCacheability(Package.Current.InstalledPath, relativePath, resolutionScale);

	/// <summary>
	/// The scaled file of an image that best matches a resolution scale, when there is one.
	/// </summary>
	/// <param name="localPath">The image's path.</param>
	/// <param name="resolutionScale">The resolution scale, as a percentage.</param>
	/// <returns>The scaled file's path, or null when the image has none.</returns>
	internal static string FindApplicableScale(string localPath, int resolutionScale)
		=> FindApplicableScale(localPath, resolutionScale, onlyMatching: true)
			?? FindApplicableScale(localPath, resolutionScale, onlyMatching: false);

	private static string FindApplicableScale(string localPath, int resolutionScale, bool onlyMatching)
	{
		var baseDirectory = Path.GetDirectoryName(localPath);
		var baseFileName = Path.GetFileNameWithoutExtension(localPath);
		var baseExtension = Path.GetExtension(localPath);

		for (var i = KnownScales.Length - 1; i >= 0; i--)
		{
			var probeScale = KnownScales[i];
			if ((onlyMatching && resolutionScale >= probeScale) ||
				(!onlyMatching && resolutionScale < probeScale))
			{
				var filePath = Path.Combine(baseDirectory, $"{baseFileName}.scale-{probeScale}{baseExtension}");
				if (File.Exists(filePath))
				{
					return filePath;
				}
			}
		}

		return null;
	}
}
