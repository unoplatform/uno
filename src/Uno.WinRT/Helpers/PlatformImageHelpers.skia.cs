using System;
using System.Collections.Generic;
using System.IO;
using System.Threading.Tasks;
using Windows.ApplicationModel;
using Windows.Graphics.Display;

namespace Uno.Helpers;

internal static partial class PlatformImageHelpers
{
	// TODO: Introduce LRU caching if needed
	private static readonly Dictionary<string, string> _scaledBitmapCache = new();

	internal static Task<string> GetScaledPath(Uri uri, ResolutionScale? scaleOverride)
	{
		// Unescaping is necessary for things like spaces that are valid in a file system path but not in a URI
		var path = Uri.UnescapeDataString(uri.AbsolutePath);
		if (uri.Host is { Length: > 0 } host)
		{
			path = host + "/" + path.TrimStart('/');
		}

		// Avoid querying filesystem if we already seen this file
		if (_scaledBitmapCache.TryGetValue(path, out var result))
		{
			return Task.FromResult(result);
		}

#pragma warning disable RS0030 // Do not use banned APIs // TODO MZ: Avoid this by using XamlRoot
		var resolutionScale = (int)(scaleOverride ?? DisplayInformation.GetForCurrentView().ResolutionScale);
#pragma warning restore RS0030 // Do not use banned APIs

		(result, var isCacheable) = ResolveScaledPath(path.TrimStart('/').Replace('/', Path.DirectorySeparatorChar), resolutionScale);
		if (isCacheable)
		{
			_scaledBitmapCache[path] = result;
		}

		return Task.FromResult(result);
	}
}
