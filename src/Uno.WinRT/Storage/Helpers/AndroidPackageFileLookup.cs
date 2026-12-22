#nullable enable

using System;
using System.Collections.Generic;
using Uno;

namespace Windows.Storage.Helpers;

/// <summary>
/// Finds a package file in an Android package under the encoded path the build stores it at,
/// the same path <see cref="StorageFile.GetFileFromApplicationUriAsync"/> opens.
/// </summary>
// Not an .Android.cs file: it uses no Android API, and the unit tests run it on desktop with the build's own encoder.
internal static class AndroidPackageFileLookup
{
	/// <param name="path">The file's path in the package, as in an ms-appx URI, without the leading slash.</param>
	/// <param name="assetPaths">The full paths of the package's assets.</param>
	/// <param name="drawableExists">Whether a drawable exists for an encoded path.</param>
	public static bool Exists(string path, HashSet<string> assetPaths, Func<string, bool> drawableExists)
	{
		var encodedPath = AndroidResourceNameEncoder.EncodeResourcePath(path);

		return assetPaths.Contains(encodedPath) || drawableExists(encodedPath);
	}
}
