#nullable enable

using System;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Threading;
using System.Threading.Tasks;
using Android.Content.Res;
using Uno;
using Uno.Extensions;
using Uno.Foundation.Logging;
using Uno.UI;
using Windows.Foundation;
using Windows.Storage.FileProperties;
using Windows.Storage.Streams;
using Windows.Storage.Helpers;
using Uno.Helpers;
using Windows.ApplicationModel.Background;
using System.Diagnostics.CodeAnalysis;

namespace Windows.Storage
{
	partial class StorageFile
	{
		private static ConcurrentEntryManager _assetGate = new ConcurrentEntryManager();
		private static string? _currentAppID;

		private static async Task<StorageFile> GetFileFromApplicationUri(CancellationToken ct, Uri uri)
		{
			if (uri.Scheme != "ms-appx")
			{
				// ms-appdata is handled by the caller.
				throw new InvalidOperationException("Uri is not using the ms-appx or ms-appdata scheme");
			}

			var originalPath = Uri.UnescapeDataString(uri.PathAndQuery).TrimStart('/');

			var path = AndroidResourceNameEncoder.EncodeResourcePath(originalPath);

			EnsureAppID();

			// The copy keeps the original file name, which Name and DisplayName derive from. Only its folders
			// are encoded, as in the APK: an encoded folder is never '..', so the copy stays in the cache.
			var outputCachePath = global::System.IO.Path.Combine(
				Android.App.Application.Context.CacheDir!.AbsolutePath,
				_currentAppID,
				AndroidResourceNameEncoder.EncodeResourceFolders(originalPath));

			if (typeof(StorageFile).Log().IsEnabled(Uno.Foundation.Logging.LogLevel.Debug))
			{
				typeof(StorageFile).Log().Debug($"GetFileFromApplicationUriAsyncTask path:{path} outputCachePath:{outputCachePath}");
			}

			// Ensure only one generation of the cached file can occur at a time.
			// The copy of tha android asset should not be necessary, but requires a significant
			// refactoring of the StorageFile class to make non-local provides opaque.
			// This will need to be revisited once we add support for other providers.
			using var gate = await _assetGate.LockForAsset(ct, path);

			if (!File.Exists(outputCachePath))
			{
				Directory.CreateDirectory(global::System.IO.Path.GetDirectoryName(outputCachePath)!);

				Stream GetAsset()
				{
					if (DrawableHelper.FindResourceIdFromPath(path, logFailure: false) is { } resourceId)
					{
						return ContextHelper.ApplicationContext.Resources!.OpenRawResource(resourceId);
					}
					else
					{
						var assets = global::Android.App.Application.Context.Assets;
						return assets!.Open(path);
					}
				}

				using var input = GetAsset();
				using var output = File.OpenWrite(outputCachePath);

				await input.CopyToAsync(output);
			}

			return await StorageFile.GetFileFromPathAsync(outputCachePath);
		}

		[MemberNotNull(nameof(_currentAppID))]
		private static void EnsureAppID()
		{
			if (_currentAppID is null)
			{
				var packageVersion = ApplicationModel.Package.Current.Id.Version;

				// The activity's type identifies the app assembly; the application context type can live in Mono.Android.
				var activity = ContextHelper.Current
					?? throw new InvalidOperationException("Resolving the app ID requires an activity deriving from Uno.UI.Runtime.Android.ApplicationActivity.");

				_currentAppID =
					activity.GetType().Assembly.GetModules().First().ModuleVersionId.ToString()
					+ $"_{packageVersion.Major}.{packageVersion.Minor}.{packageVersion.Build}.{packageVersion.Revision}";
			}
		}
	}
}
