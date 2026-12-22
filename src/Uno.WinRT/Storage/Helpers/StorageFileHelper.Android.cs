#nullable enable
using System;
using System.Collections.Generic;
using System.IO;
using System.Threading.Tasks;
using Android.Content.Res;
using Uno.Helpers;

namespace Windows.Storage.Helpers;

partial class StorageFileHelper
{
	private static HashSet<string>? _packageAssetPaths;

	private static Task<bool> FileExistsInPackage(string fileName)
	{
		// Published only once complete, so a concurrent caller never sees a partial scan.
		var assetPaths = _packageAssetPaths ??= ScanPackageAssets();

		return Task.FromResult(AndroidPackageFileLookup.Exists(fileName, assetPaths, DrawableExists));
	}

	private static bool DrawableExists(string encodedPath)
		=> DrawableHelper.IsInitialized && DrawableHelper.FindResourceIdFromPath(encodedPath, logFailure: false) is not null;

	/// <summary>
	/// Lists the full paths of all the assets of the package.
	/// </summary>
	private static HashSet<string> ScanPackageAssets()
	{
		var assetPaths = new HashSet<string>(StringComparer.Ordinal);

		if (global::Android.App.Application.Context.Assets is { } assets)
		{
			ScanPackageAssets(assets, "", assetPaths);
		}

		return assetPaths;
	}

	private static void ScanPackageAssets(AssetManager assets, string path, HashSet<string> assetPaths)
	{
		string[]? children;
		try
		{
			children = assets.List(path);
		}
		catch (IOException)
		{
			return;
		}

		if (children is not { Length: > 0 })
		{
			// AssetManager.List lists nothing for a file, and a package holds no empty folders.
			if (path.Length > 0)
			{
				assetPaths.Add(path);
			}

			return;
		}

		foreach (var child in children)
		{
			ScanPackageAssets(assets, path.Length == 0 ? child : path + "/" + child, assetPaths);
		}
	}
}
