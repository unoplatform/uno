using System;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
using Windows.ApplicationModel;
using Windows.Storage;
using Path = System.IO.Path;

namespace Uno.Helpers
{
	/// <summary>
	/// Logic is based on https://docs.microsoft.com/en-us/windows/uwp/app-resources/uri-schemes#ms-appdata.
	/// </summary>
	internal static class AppDataUriEvaluator
	{
		private const string AppdataSchema = "ms-appdata";
		private const string LocalFolderRoute = "local";
		private const string RoamingFolderRoute = "roaming";
		private const string TemporaryFolderRoute = "temp";
		private static HttpClient _httpClient;

		/// <summary>
		/// Converts given ms-appdata: URI to filesystem path.
		/// </summary>
		/// <param name="appdataUri">ms-appdata: URI.</param>
		/// <returns>Filesystem path.</returns>
		public static string ToPath(Uri appdataUri)
		{
			if (appdataUri == null)
			{
				throw new ArgumentNullException(nameof(appdataUri));
			}

			if (!appdataUri.IsAbsoluteUri)
			{
				throw new ArgumentOutOfRangeException(nameof(appdataUri), "URI must be absolute.");
			}

			if (!appdataUri.Scheme.Equals(AppdataSchema, StringComparison.InvariantCultureIgnoreCase))
			{
				throw new ArgumentOutOfRangeException(nameof(appdataUri), "URI must be ms-appdata.");
			}

			if (!string.IsNullOrEmpty(appdataUri.Host))
			{
				// is host is provided, it must be equal to package name
				if (!appdataUri.Host.Equals(Package.Current.Id.Name, StringComparison.InvariantCultureIgnoreCase))
				{
					throw new ArgumentOutOfRangeException(nameof(appdataUri), $"When provided, the URI host must match package name ('{Package.Current.Id.Name}').");
				}
			}

			var path = appdataUri.AbsolutePath;

			if (path == string.Empty)
			{
				throw new ArgumentOutOfRangeException(nameof(appdataUri), "URI path must not be empty.");
			}

			// normalize slash type
			path = Path.GetFullPath(path);

			var root = Path.GetPathRoot(path);
			var relativePath = path.Substring(root.Length);

			string appDataFolderPath = null;
			// locate the application data path
			if (relativePath.StartsWith(LocalFolderRoute, StringComparison.InvariantCultureIgnoreCase))
			{
				appDataFolderPath = ApplicationData.Current.LocalFolder.Path;
				relativePath = relativePath.Substring(LocalFolderRoute.Length);
			}
			else if (relativePath.StartsWith(RoamingFolderRoute, StringComparison.InvariantCultureIgnoreCase))
			{
				appDataFolderPath = ApplicationData.Current.RoamingFolder.Path;
				relativePath = relativePath.Substring(RoamingFolderRoute.Length);
			}
			else if (relativePath.StartsWith(TemporaryFolderRoute, StringComparison.InvariantCultureIgnoreCase))
			{
				appDataFolderPath = ApplicationData.Current.TemporaryFolder.Path;
				relativePath = relativePath.Substring(TemporaryFolderRoute.Length);
			}

			var directorySeparator = Path.DirectorySeparatorChar.ToString(CultureInfo.InvariantCulture);

			// relative path is now either empty (URI points to the folder itself) or must start with separator to be valid
			if (appDataFolderPath == null ||
				(relativePath != string.Empty && !relativePath.StartsWith(directorySeparator, StringComparison.Ordinal)))
			{
				throw new ArgumentOutOfRangeException(nameof(appdataUri), "URI must point to local, roaming or temp folder");
			}

			// Path.Combine recognizes leading / as root - it needs to be removed first
			if (relativePath.StartsWith(directorySeparator, StringComparison.Ordinal))
			{
				relativePath = relativePath.Substring(1);
			}

			var targetPath = Path.Combine(appDataFolderPath, relativePath);

			// perform URL decoding - to handle special cases like "ms-appdata://local/Hello%23World.html"
			return Uri.UnescapeDataString(targetPath);
		}

		public static async Task<Stream> ToStream(Uri uri, CancellationToken ct)
		{
			if (uri.Scheme.Equals("http", StringComparison.OrdinalIgnoreCase) || uri.Scheme.Equals("https", StringComparison.OrdinalIgnoreCase) || uri.IsFile)
			{
				return await OpenStreamFromUriAsync(uri, ct);
			}
			else if (uri.Scheme.Equals("ms-appx", StringComparison.OrdinalIgnoreCase))
			{
				var file = await StorageFile.GetFileFromApplicationUriAsync(uri);
				return await file.OpenStreamForReadAsync();
			}
			else if (uri.Scheme.Equals("ms-appdata", StringComparison.OrdinalIgnoreCase))
			{
				return File.OpenRead(ToPath(uri));
			}
			else
			{
				throw new InvalidOperationException($"Unsupposed URI format {uri}");
			}
		}

		private static async Task<Stream> OpenStreamFromUriAsync(Uri uri, CancellationToken ct)
		{
			if (uri.IsFile)
			{
				return File.OpenRead(uri.LocalPath);
			}

			return (await DownloadAsync(uri, ct)).Content;
		}

		/// <summary>
		/// Downloads an http or https uri, and tells for how long its content may be reused for it without asking the server
		/// again, or null when not at all: only a successful response that was not redirected, without Cache-Control no-store
		/// or no-cache, or Pragma: no-cache without Cache-Control, is reused, for its max-age, or else its Expires date less
		/// its Date, or else a tenth of the time since its Last-Modified date, less its Age. Other freshness rules are not
		/// checked.
		/// </summary>
		/// <remarks>
		/// A redirect is seen through RequestMessage.RequestUri, which the browser HttpClient on WebAssembly does not update.
		/// </remarks>
		public static async Task<(Stream Content, TimeSpan? ReusableFor)> DownloadAsync(Uri uri, CancellationToken ct)
		{
			_httpClient ??= new HttpClient();
			var response = await _httpClient.GetAsync(uri, HttpCompletionOption.ResponseContentRead, ct);

			var reusableFor = response.IsSuccessStatusCode && response.RequestMessage?.RequestUri == uri
				? GetFreshness(response)
				: null;

			return (await response.Content.ReadAsStreamAsync(), reusableFor);
		}

		private static TimeSpan? GetFreshness(HttpResponseMessage response)
		{
			var headers = response.Headers;

			// The time the response already spent in caches counts against its lifetime.
			var age = headers.Age ?? TimeSpan.Zero;
			if (headers.CacheControl is { } cacheControl)
			{
				if (cacheControl.NoStore || cacheControl.NoCache)
				{
					return null;
				}

				// A max-age overrides Expires.
				if (cacheControl.MaxAge is { } maxAge)
				{
					return Positive(maxAge - age);
				}
			}
			else if (headers.NonValidated.Contains("Cache-Control"))
			{
				// One that doesn't parse may say no-store.
				return null;
			}
			else if (headers.Pragma.Any(static pragma => string.Equals(pragma.Name, "no-cache", StringComparison.OrdinalIgnoreCase)))
			{
				return null;
			}

			var contentHeaders = response.Content.Headers;
			if (!contentHeaders.NonValidated.Contains("Expires"))
			{
				// No explicit lifetime: as browsers do, a tenth of the time since the content last changed, and none without
				// Last-Modified (RFC 9111, section 4.2.2), so that an image the server changes at will is downloaded again.
				return contentHeaders.LastModified is { } lastModified
					? Positive(((headers.Date ?? DateTimeOffset.UtcNow) - lastModified) / 10 - age)
					: null;
			}

			// An Expires that doesn't parse, such as the common "0", means already expired (RFC 9111, section 5.3).
			return contentHeaders.Expires is { } expires ? Positive(expires - (headers.Date ?? DateTimeOffset.UtcNow) - age) : null;

			static TimeSpan? Positive(TimeSpan lifetime) => lifetime > TimeSpan.Zero ? lifetime : null;
		}
	}
}
