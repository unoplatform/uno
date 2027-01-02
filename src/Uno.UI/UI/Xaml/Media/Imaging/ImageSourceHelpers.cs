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

	public static async Task<ImageData> ReadFromStreamAsCompositionSurface(Stream imageStream, CancellationToken ct, int? targetWidth = null, int? targetHeight = null)
	{
		var buffer = new byte[imageStream.Length - imageStream.Position];
		await imageStream.ReadExactlyAsync(buffer, 0, buffer.Length, ct);

		bool hasTargetSize = targetWidth is not null || targetHeight is not null;

		// Only the codec decodes every frame of an animation. The content check is only a hint, so the browser still
		// gets a buffer the codec declines, and shows its first frame.
		var codecData = OperatingSystem.IsBrowser() && !hasTargetSize && MayBeAnimated(buffer) ? LoadWithCodec(buffer, targetWidth, targetHeight) : default(ImageData?);
		if (codecData is { Kind: not ImageDataKind.Error })
		{
			return codecData.Value;
		}

		if (OperatingSystem.IsBrowser() && !hasTargetSize && !BrowserDecodeWorkersUnavailable)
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
					typeof(ImageSourceHelpers).LogError()?.Error($"Failed to load image with the browser Canvas API: {errorMessage}");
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

		return codecData ?? LoadWithCodec(buffer, targetWidth, targetHeight);
	}

	private static ImageData LoadWithCodec(byte[] buffer, int? targetWidth, int? targetHeight)
	{
		var surface = new CompositionImageSurface();
		var result = surface.LoadFromStream(targetWidth, targetHeight, new MemoryStream(buffer));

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
	public static async Task<ImageData> GetImageDataFromUriAsCompositionSurface(Uri uri, CancellationToken ct, int? targetWidth = null, int? targetHeight = null)
	{
		try
		{
			using var stream = await AppDataUriEvaluator.ToStream(uri, ct);
			return await ReadFromStreamAsCompositionSurface(stream, ct, targetWidth, targetHeight);
		}
		catch (Exception e)
		{
			return ImageData.FromError(e);
		}
	}

	/// <summary>
	/// Returns true for encoded images that may contain animation and must bypass the
	/// browser Canvas API (which only returns the first frame) in favor of the image codec.
	/// Reads the content, as a stream has no name and a URL need not end in an extension.
	/// </summary>
	/// <remarks>
	/// Any GIF counts, as telling a still one apart means walking all its blocks. APNG does not:
	/// Skia's PNG codec only decodes its default image.
	/// </remarks>
	internal static bool MayBeAnimated(ReadOnlySpan<byte> encoded)
		=> encoded.StartsWith("GIF87a"u8)
			|| encoded.StartsWith("GIF89a"u8)
			// An animated WebP has the animation flag set in its VP8X chunk, which comes first.
			|| (encoded.Length > 20 && encoded.StartsWith("RIFF"u8) && encoded.Slice(8, 8).SequenceEqual("WEBPVP8X"u8) && (encoded[20] & 0x02) != 0);
#endif
}
