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
	internal static partial class AppDataUriEvaluator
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

		/// <summary>
		/// Opens a uri like <see cref="ToStream"/>, except that an http or https response is read as it arrives rather than
		/// buffered whole first, and an unsuccessful one throws. In the browser, an ms-appx uri is read over http from the app's
		/// package folder; it isn't checked against the package's asset list, so a caller checks that first.
		/// </summary>
		public static async Task<Stream> OpenReadAsync(Uri uri, CancellationToken ct)
		{
			if (uri.Scheme.Equals("ms-appx", StringComparison.OrdinalIgnoreCase))
			{
				ToPackageAssetHttpUri(ref uri);
			}

			if (!uri.Scheme.Equals("http", StringComparison.OrdinalIgnoreCase) && !uri.Scheme.Equals("https", StringComparison.OrdinalIgnoreCase))
			{
				return await ToStream(uri, ct);
			}

			_httpClient ??= new HttpClient();
			var request = new HttpRequestMessage(HttpMethod.Get, uri);
			// In the browser, the body is otherwise copied whole into one managed array before the first read.
			request.Options.Set(new HttpRequestOptionsKey<bool>("WebAssemblyEnableStreamingResponse"), true);
			var response = await _httpClient.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, ct);
			if (!response.IsSuccessStatusCode)
			{
				response.Dispose();
				throw new HttpRequestException($"{uri} answered {(int)response.StatusCode} {response.ReasonPhrase}.", null, response.StatusCode);
			}

			try
			{
				return new ResponseStream(response, await response.Content.ReadAsStreamAsync(ct));
			}
			catch
			{
				response.Dispose();
				throw;
			}
		}

		// Where the platform serves its package's files over http (the browser), the uri of that file.
		static partial void ToPackageAssetHttpUri(ref Uri uri);

#nullable enable
		/// <summary>
		/// The http uri of the packaged file an ms-appx uri names: its path, still escaped, under <paramref name="packageRoot"/>.
		/// Null, so the caller keeps the ms-appx uri, for an empty path, a "." or ".." segment (escaped or not), an escaped
		/// separator, or a result outside the package folder or on another origin.
		/// </summary>
		internal static Uri? MapPackageAsset(Uri uri, Uri packageRoot)
		{
			// Uri resolves dot segments as it parses, so they are looked for in the uri as written.
			var written = uri.OriginalString.Split('?', '#')[0];
			var path = uri.AbsolutePath.TrimStart('/');
			if (path.Length == 0
				|| written.Split('/', '\\').Select(Uri.UnescapeDataString).Any(segment => segment is "." or "..")
				|| path.Split('/').Select(Uri.UnescapeDataString).Any(segment => segment is "" or "." or ".." || segment.IndexOfAny(['/', '\\']) >= 0))
			{
				return null;
			}

			var mapped = new Uri(packageRoot, path);
			return mapped.Scheme == packageRoot.Scheme
				&& mapped.Authority == packageRoot.Authority
				&& mapped.AbsolutePath.StartsWith(packageRoot.AbsolutePath, StringComparison.Ordinal)
				? mapped
				: null;
		}
#nullable restore

		// Disposes the response with its content stream. Its length is the response's, when the response gives one.
		private sealed class ResponseStream(HttpResponseMessage response, Stream content) : Stream
		{
			public override bool CanRead => true;
			public override bool CanSeek => false;
			public override bool CanWrite => false;
			public override long Length => response.Content.Headers.ContentLength ?? throw new NotSupportedException();
			public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); }

			public override int Read(byte[] buffer, int offset, int count) => content.Read(buffer, offset, count);

			public override int Read(Span<byte> buffer) => content.Read(buffer);

			public override Task<int> ReadAsync(byte[] buffer, int offset, int count, CancellationToken cancellationToken) => content.ReadAsync(buffer, offset, count, cancellationToken);

			public override ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default) => content.ReadAsync(buffer, cancellationToken);

			public override void Flush()
			{
			}

			public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();

			public override void SetLength(long value) => throw new NotSupportedException();

			public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();

			protected override void Dispose(bool disposing)
			{
				if (disposing)
				{
					content.Dispose();
					response.Dispose();
				}

				base.Dispose(disposing);
			}
		}

		private static async Task<Stream> OpenStreamFromUriAsync(Uri uri, CancellationToken ct)
		{
			if (uri.IsFile)
			{
				return File.OpenRead(uri.LocalPath);
			}

			_httpClient ??= new HttpClient();
			var response = await _httpClient.GetAsync(uri, HttpCompletionOption.ResponseContentRead, ct);
			return await response.Content.ReadAsStreamAsync();
		}
	}
}
