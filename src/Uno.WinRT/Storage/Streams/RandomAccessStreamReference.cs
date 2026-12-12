#nullable enable

using System;
using System.IO;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
using Windows.ApplicationModel;
using Windows.Foundation;
using Uno;
using Uno.Extensions;
using Uno.Helpers;

namespace Windows.Storage.Streams
{
	public partial class RandomAccessStreamReference : IRandomAccessStreamReference
	{
		public static RandomAccessStreamReference CreateFromFile(IStorageFile file)
			=> new RandomAccessStreamReference(file.OpenReadAsync);

		public static RandomAccessStreamReference CreateFromUri(Uri uri)
			=> new RandomAccessStreamReference(async ct
				=>
			{
				if (uri.IsAppData())
				{
					var storageFile = StorageFile.GetFileFromPath(AppDataUriEvaluator.ToPath(uri));
					return await storageFile.OpenReadAsync();
				}

				if (uri.IsMsAppx())
				{
					var relativePath = uri.PathAndQuery.TrimStart('/').Replace('/', Path.DirectorySeparatorChar);
#if __SKIA__
					var convertedPath = Package.ResolveContentPath(Package.Current.InstalledPath, relativePath);
#else
					var convertedPath = Path.Combine(Package.Current.InstalledPath, relativePath);
#endif
					return await StorageFile.GetFileFromPath(convertedPath).OpenReadAsync();
				}

				var downloader = await StreamedUriDataLoader.Create(ct, uri);
				return new StreamedRandomAccessStream(downloader);
			});

		public static RandomAccessStreamReference CreateFromStream(IRandomAccessStream stream)
			=> new RandomAccessStreamReference(ct =>
			{
				// Each open gets its own position, and disposing it leaves the caller's stream open.
				var clone = stream.CloneStream();
				clone.Seek(0);
				return Task.FromResult(clone.TrySetContentType());
			});

		private readonly Func<IAsyncOperation<IRandomAccessStreamWithContentType>> _open;

		internal RandomAccessStreamReference(Func<IAsyncOperation<IRandomAccessStreamWithContentType>> open)
		{
			_open = open;
		}

		internal RandomAccessStreamReference(Func<CancellationToken, Task<IRandomAccessStreamWithContentType>> open)
			: this(() => AsyncOperation.FromTask(open))
		{
		}

		public IAsyncOperation<IRandomAccessStreamWithContentType> OpenReadAsync()
			=> _open();
	}
}
