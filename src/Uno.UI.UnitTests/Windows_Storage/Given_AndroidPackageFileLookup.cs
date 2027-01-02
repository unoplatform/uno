#nullable enable

using System;
using System.Collections.Generic;
using System.IO;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Windows.ApplicationModel.Resources.Core;
using Windows.Storage.Helpers;

namespace Uno.UI.Tests.Windows_Storage;

[UITestClass]
public class Given_AndroidPackageFileLookup
{
	// The package's files, as the app project names them.
	private static readonly string[] _packageFiles =
	[
		"Asset_GetFileFromApplicationUriAsync.xml",
		"Assets/my-font.ttf",
		"Assets/logo.dark.svg",
		"Assets/Asset With Spaces.svg",
		"Assets/1-intro.mp3",
		"Assets/Fonts/OpenSans/OpenSans.ttf.manifest",
		"Assets/Fonts/RoteFlora.ttf",
		"Uno.UI.RuntimeTests/Assets/Fonts/uno-fluentui-assets-runtimetest01.ttf",
		"1-media/clip.mp4",
		"Assets/0_leading_number_asset.png",
		"Assets/Icons/menu.png",
		"Assets/My Icons/a-b.png",
		"Assets/Logo.scale-200.png",
	];

	private static readonly (HashSet<string> Assets, HashSet<string> Drawables) _package = Package(_packageFiles);

	[TestMethod]
	[DataRow("Asset_GetFileFromApplicationUriAsync.xml", true)]
	[DataRow("Assets/my-font.ttf", true)]
	[DataRow("Assets/logo.dark.svg", true)]
	[DataRow("Assets/Asset With Spaces.svg", true)]
	[DataRow("Assets/1-intro.mp3", true)]
	[DataRow("Assets/Fonts/OpenSans/OpenSans.ttf.manifest", true)]
	[DataRow("Uno.UI.RuntimeTests/Assets/Fonts/uno-fluentui-assets-runtimetest01.ttf", true)]
	[DataRow("1-media/clip.mp4", true)]
	[DataRow("/Assets/my-font.ttf", true)]
	[DataRow("Assets/0_leading_number_asset.png", true)]
	[DataRow("Assets/Icons/menu.png", true)]
	[DataRow("Assets/My Icons/a-b.png", true)]
	[DataRow("Assets/Logo.png", true)]
	[DataRow("Assets/RoteFlora.ttf", false)]
	[DataRow("Assets/Other/RoteFlora.ttf", false)]
	[DataRow("my-font.ttf", false)]
	[DataRow("Assets/Other/0_leading_number_asset.png", false)]
	[DataRow("Icons/menu.png", false)]
	[DataRow("assets/icons/menu.png", false)]
	[DataRow("Assets/not-packaged.txt", false)]
	public void When_Exists(string path, bool expected)
	{
		var actual = AndroidPackageFileLookup.Exists(path, _package.Assets, DrawableExists);

		Assert.AreEqual(expected, actual);
	}

	// Packages the files the way the Android build does: images become drawables, other files become assets.
	private static (HashSet<string> Assets, HashSet<string> Drawables) Package(string[] files)
	{
		var assets = new HashSet<string>(StringComparer.Ordinal);
		var drawables = new HashSet<string>(StringComparer.Ordinal);

		foreach (var file in files)
		{
			var nativePath = file.Replace('/', Path.DirectorySeparatorChar);

			if (Path.GetExtension(file).ToLowerInvariant() is ".png" or ".jpg" or ".jpeg" or ".gif")
			{
				var candidate = ResourceCandidate.Parse(nativePath, nativePath);
				var drawableFile = Path.GetFileName(AndroidResourceConverter.Convert(candidate, "en"))!;

				// A drawable's resource name is its file name up to the first dot (Assets_logo_png.9.png is Assets_logo_png).
				drawables.Add(drawableFile[..drawableFile.IndexOf('.')]);
			}
			else
			{
				// The Android project's Assets folder is the root of the package's assets.
				var assetPath = AndroidResourceNameEncoder.EncodeFileSystemPath(nativePath, prefix: "");
				assets.Add(assetPath.Replace(Path.DirectorySeparatorChar, '/'));
			}
		}

		return (assets, drawables);
	}

	// The resource name DrawableHelper.FindResourceIdFromPath looks up for a path (Android-only, so copied here).
	private static bool DrawableExists(string encodedPath)
	{
		var key = AndroidResourceNameEncoder.EncodeDrawableResourceName(encodedPath);
		return _package.Drawables.Contains(AndroidResourceNameEncoder.EncodeDrawableResourceName(Path.GetFileName(key)));
	}
}
