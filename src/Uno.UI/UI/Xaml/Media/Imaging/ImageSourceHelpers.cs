#nullable enable

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Uno.UI.Xaml.Media;
using Windows.ApplicationModel;
using Windows.Storage;
using Microsoft.UI.Composition;
using Uno.Disposables;
using Uno.Foundation.Logging;

#if __SKIA__
using System.Runtime.InteropServices;
using System.Runtime.InteropServices.JavaScript;
#endif

namespace Uno.Helpers;

internal static partial class ImageSourceHelpers
{
	public static async Task<ImageData> ReadFromStreamAsBytesAsync(Stream stream, CancellationToken ct)
	{
		if (stream.CanSeek && stream.Position != 0)
		{
			stream.Position = 0;
		}

		var memoryStream = new MemoryStream();
		await stream.CopyToAsync(memoryStream, 81920, ct);
		var data = memoryStream.ToArray();
		return ImageData.FromBytes(data);
	}

#if __SKIA__
	// Set once the page turns out not to allow the decoding worker: from then on images skip the round trip to JS.
	internal static bool BrowserDecodeWorkersUnavailable;

	public static async Task<ImageData> ReadFromStreamAsCompositionSurface(Stream imageStream, CancellationToken ct, bool attemptLoadingWithBrowserCanvasApi = true, int? targetWidth = null, int? targetHeight = null)
		=> await DecodeAsCompositionSurface(await ReadAllAsync(imageStream, ct), attemptLoadingWithBrowserCanvasApi, targetWidth, targetHeight);

	private static async Task<byte[]> ReadAllAsync(Stream imageStream, CancellationToken ct)
	{
		var buffer = new byte[imageStream.Length - imageStream.Position];
		await imageStream.ReadExactlyAsync(buffer, 0, buffer.Length, ct);
		return buffer;
	}

	private static async Task<ImageData> DecodeAsCompositionSurface(byte[] buffer, bool attemptLoadingWithBrowserCanvasApi, int? targetWidth, int? targetHeight)
	{
		bool hasTargetSize = targetWidth is not null || targetHeight is not null;

		if (OperatingSystem.IsBrowser() && attemptLoadingWithBrowserCanvasApi && !hasTargetSize && !BrowserDecodeWorkersUnavailable)
		{
			// The JS object holds the decoded pixels until it is released, and its finalizer only runs when the GC
			// happens to collect: allocations outside the managed heap don't prompt one.
			using var decodedBufferObject = await LoadFromArray(buffer);

			if (decodedBufferObject.GetPropertyAsString("error") is { } errorMessage)
			{
				if (decodedBufferObject.HasProperty("workersUnavailable"))
				{
					// The page doesn't allow the decoding worker (e.g. its Content-Security-Policy blocks blob: workers):
					// every image is decoded on the .NET side from now on, so say it once rather than per image.
					if (!BrowserDecodeWorkersUnavailable)
					{
						BrowserDecodeWorkersUnavailable = true;
						typeof(ImageSourceHelpers).LogWarn()?.Warn(
							$"{errorMessage} Images are decoded by .NET instead of in a worker, which can make the app less responsive while they load. "
							+ "If the page has a Content-Security-Policy, add worker-src 'self' blob: to decode them in workers.");
					}
				}
				else
				{
					typeof(ImageSourceHelpers).LogError()?.Error($"Failed to load image with the browser Canvas API. Falling back to SKCodec-based loading/decoding: {errorMessage}");
				}
			}
			else
			{
				var width = decodedBufferObject.GetPropertyAsInt32("width");
				var height = decodedBufferObject.GetPropertyAsInt32("height");

				if (width == 0 || height == 0)
				{
					return ImageData.Empty;
				}

				var bytes = decodedBufferObject.GetPropertyAsByteArray("bytes");
				if (bytes is null)
				{
					return ImageData.Empty;
				}

				try
				{
					// The browser Canvas API returns RGBA; the neutral image surface takes BGRA — swap R/B in place,
					// as the bytes are already a managed copy of the JS buffer.
					for (var i = 0; i + 3 < bytes.Length; i += 4)
					{
						(bytes[i], bytes[i + 2]) = (bytes[i + 2], bytes[i]);
					}

					var browserSurface = new CompositionImageSurface();
					browserSurface.CopyPixels(width, height, bytes);
					return ImageData.FromCompositionSurface(browserSurface);
				}
				catch (Exception e)
				{
					return ImageData.FromError(e);
				}
			}
		}

		var surface = new CompositionImageSurface();
		var result = surface.LoadFromStream(targetWidth, targetHeight, new MemoryStream(buffer, writable: false));

		if (result.success)
		{
			return ImageData.FromCompositionSurface(surface);
		}
		else
		{
			var exception = new InvalidOperationException($"Image load failed ({result.nativeResult})");
			return ImageData.FromError(exception);
		}
	}

	// https://learn.microsoft.com/en-us/dotnet/core/compatibility/aspnet-core/6.0/byte-array-interop#receive-byte-array-in-javascript-from-net-1
	[JSImport($"globalThis.Uno.UI.Runtime.ImageLoader.loadFromArray")]
	private static partial Task<JSObject> LoadFromArray(byte[] array);
#endif

	public static async Task<ImageData> GetImageDataFromUriAsBytes(Uri uri, CancellationToken ct)
	{
		try
		{
			using var stream = await AppDataUriEvaluator.ToStream(uri, ct);
			return await ReadFromStreamAsBytesAsync(stream, ct);
		}
		catch (Exception e)
		{
			return ImageData.FromError(e);
		}
	}

#if __SKIA__
	/// <param name="useEncodedCache">Whether the encoded bytes of a downloaded image are kept and reused (see <see cref="EncodedImageCache"/>).</param>
	/// <param name="encoded">The encoded bytes of <paramref name="uri"/> that its source kept, decoded instead of downloading it again.</param>
	/// <param name="keepEncoded">Whether the result of a download carries its encoded bytes (<see cref="ImageData.Encoded"/>), for its source to keep.</param>
	public static async Task<ImageData> GetImageDataFromUriAsCompositionSurface(
		Uri uri,
		CancellationToken ct,
		int? targetWidth = null,
		int? targetHeight = null,
		bool useEncodedCache = false,
		byte[]? encoded = null,
		bool keepEncoded = false)
	{
		try
		{
			var attemptLoadingWithBrowserCanvasApi = !IsAnimatableImageFormat(uri);
			var canCache = EncodedImageCache.CanCache(uri);
			useEncodedCache &= canCache;
			keepEncoded &= canCache;

			if (encoded is not null || (useEncodedCache && EncodedImageCache.TryGet(uri, out encoded)))
			{
				return Keep(await DecodeAsCompositionSurface(encoded, attemptLoadingWithBrowserCanvasApi, targetWidth, targetHeight), encoded);
			}

			byte[] buffer;
			TimeSpan? reusableFor = null;
			if (useEncodedCache)
			{
				// Only http and https get here. Bytes the server asks not to reuse without revalidation are not kept, and
				// those kept are used only while fresh.
				var download = await AppDataUriEvaluator.DownloadAsync(uri, ct);
				using (download.Content)
				{
					buffer = await ReadAllAsync(download.Content, ct);
				}

				reusableFor = download.ReusableFor;
			}
			else
			{
				using var stream = await AppDataUriEvaluator.ToStream(uri, ct);
				buffer = await ReadAllAsync(stream, ct);
			}

			var data = await DecodeAsCompositionSurface(buffer, attemptLoadingWithBrowserCanvasApi, targetWidth, targetHeight);

			// Only bytes that decode: a truncated or corrupt download is downloaded again.
			if (reusableFor is { } freshFor && data.HasData)
			{
				EncodedImageCache.Add(uri, buffer, freshFor);
			}

			return Keep(data, buffer);
		}
		catch (Exception e)
		{
			return ImageData.FromError(e);
		}

		ImageData Keep(ImageData data, byte[] bytes) => keepEncoded && data.HasData ? data.WithEncoded(bytes) : data;
	}

	/// <summary>
	/// Returns true for image formats that may contain animation and must bypass the
	/// browser Canvas API (which only returns the first frame) in favor of SKCodec.
	/// </summary>
	private static bool IsAnimatableImageFormat(Uri uri)
	{
		var path = uri.AbsolutePath;
		return path.EndsWith(".gif", StringComparison.OrdinalIgnoreCase)
			|| path.EndsWith(".webp", StringComparison.OrdinalIgnoreCase);
	}
#endif
}
