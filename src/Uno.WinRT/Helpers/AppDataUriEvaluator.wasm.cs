#nullable enable

using System;
using System.Runtime.InteropServices.JavaScript;
using Windows.Storage.Helpers;

namespace Uno.Helpers;

partial class AppDataUriEvaluator
{
	// Read over http, a packaged file arrives in one pass, rather than whole into memory and then into the local file system.
	static partial void ToPackageAssetHttpUri(ref Uri uri)
	{
		using var document = JSHost.GlobalThis.GetPropertyAsJSObject("document");
		if (document?.GetPropertyAsString("baseURI") is { } baseUri)
		{
			// With no app base, assets sit next to the page.
			var root = AssetsPathBuilder.BuildAssetUri("") is { Length: > 0 } packageRoot ? packageRoot : "./";
			uri = MapPackageAsset(uri, new Uri(new Uri(baseUri), root)) ?? uri;
		}
	}
}
