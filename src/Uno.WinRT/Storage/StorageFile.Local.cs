#nullable enable

using System;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Uno.Storage.Internal;
using Windows.Storage.FileProperties;
using Windows.Storage.Streams;
using IOPath = System.IO.Path;

namespace Windows.Storage
{
	partial class StorageFile
	{
		private sealed class Local : ImplementationBase
		{
			public Local(string path)
				: base(path)
			{
			}

			public override StorageProvider Provider => StorageProviders.Local;

			public override DateTimeOffset DateCreated => File.GetCreationTime(Path);

			protected override bool IsEqual(ImplementationBase impl)
				=> impl is Local other && Path.Equals(other.Path);

			protected override ImplementationBase CreateReference() => new Local(Path);

			protected override Task<bool> IsSameFileAsync(CancellationToken ct, StorageFile other)
				=> Task.FromResult(other.Implementation is Local local && IsSameFile(Path, local.Path));

			protected override Task<bool> RenameSpellingAsync(CancellationToken ct, string desiredName)
			{
				var path = IOPath.Combine(IOPath.GetDirectoryName(Path)!, desiredName);
				File.Move(Path, path);
				Path = path;
				return Task.FromResult(true);
			}

			// Two spellings of a name, such as two cases, are one item on a file system that doesn't tell them apart: then the folder lists
			// only one. Checked at each level, as the folders may be spelled differently too.
			private static bool IsSameFile(string path, string otherPath)
			{
				if (path.Equals(otherPath, StringComparison.Ordinal))
				{
					return true;
				}

				if (!path.Normalize().Equals(otherPath.Normalize(), StringComparison.OrdinalIgnoreCase) || !Exists(path) || !Exists(otherPath))
				{
					return false;
				}

				var folder = IOPath.GetDirectoryName(path);
				var otherFolder = IOPath.GetDirectoryName(otherPath);
				if (folder is null || otherFolder is null)
				{
					return folder is null && otherFolder is null;
				}

				if (!IsSameFile(folder, otherFolder))
				{
					return false;
				}

				var name = IOPath.GetFileName(path);
				var otherName = IOPath.GetFileName(otherPath);
				if (name.Equals(otherName, StringComparison.Ordinal))
				{
					return true;
				}

				var listed = Directory.EnumerateFileSystemEntries(folder).Select(IOPath.GetFileName).ToArray();

				return !(listed.Contains(name, StringComparer.Ordinal) && listed.Contains(otherName, StringComparer.Ordinal));

				static bool Exists(string path) => File.Exists(path) || Directory.Exists(path);
			}

			public override Task<StorageFolder?> GetParentAsync(CancellationToken ct)
			{
				var directoryPath = IOPath.GetDirectoryName(Path);
				return Task.FromResult(directoryPath != null ? new StorageFolder(directoryPath) : null);
			}

			public override Task<BasicProperties> GetBasicPropertiesAsync(CancellationToken ct)
				=> Task.FromResult(BasicProperties.FromFilePath(Owner.Path));

			public override Task<IRandomAccessStreamWithContentType> OpenAsync(CancellationToken ct, FileAccessMode accessMode, StorageOpenOptions options)
				=> Task.FromResult<IRandomAccessStreamWithContentType>(new RandomAccessStreamWithContentType(FileRandomAccessStream.CreateLocal(Path, ToFileAccess(accessMode), ToFileShare(options)), ContentType));

			public override Task<Stream> OpenStreamAsync(CancellationToken ct, FileAccessMode accessMode, StorageOpenOptions options)
				=> Task.FromResult<Stream>(File.Open(Path, ToFileMode(accessMode), ToFileAccess(accessMode), ToFileShare(options)));

			public override Task<StorageStreamTransaction> OpenTransactedWriteAsync(CancellationToken ct, StorageOpenOptions option)
				=> Task.FromResult(new StorageStreamTransaction(Owner, ToFileShare(option)));

			public override Task DeleteAsync(CancellationToken ct, StorageDeleteOption options)
			{
				File.Delete(Path);
				return Task.CompletedTask;
			}

			public override async Task CopyAndReplaceAsync(CancellationToken ct, IStorageFile target)
			{
				switch (target)
				{
					case StorageFile file when file.Implementation is Local:
						// File.Copy onto the same file can lose it on some platforms instead of throwing.
						if (IsSameFile(Path, file.Path))
						{
							throw CannotReplaceItself();
						}

						File.Copy(Path, file.Path, overwrite: true);
						break;

					default:
						await base.CopyAndReplaceAsync(ct, target);
						break;
				}
			}

			public override async Task MoveAndReplaceAsync(CancellationToken ct, IStorageFile target)
			{
				switch (target)
				{
					case StorageFile file when file.Implementation is Local:
						if (IsSameFile(Path, file.Path))
						{
							throw CannotReplaceItself();
						}

						File.Move(Path, file.Path, overwrite: true);
						Path = target.Path;
						break;

					default:
						await base.MoveAndReplaceAsync(ct, target);
						break;
				}
			}
		}
	}
}
