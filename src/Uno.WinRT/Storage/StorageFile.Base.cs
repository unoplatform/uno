#nullable enable

using System;
using System.IO;
using System.Runtime.CompilerServices;
using System.Threading;
using System.Threading.Tasks;
using Windows.Storage.FileProperties;
using Windows.Storage.Streams;
using Buffer = Windows.Storage.Streams.Buffer;

namespace Windows.Storage
{
	partial class StorageFile
	{
		internal abstract class ImplementationBase
		{
			protected ImplementationBase(string path) => Path = path;

			public void InitOwner(StorageFile owner)
				=> Owner = owner; // Lazy initialized to avoid delegate in StorageFile ctor

			protected StorageFile Owner { get; private set; } = null!; // Should probably be private

			public abstract StorageProvider Provider { get; }

			public virtual string Path { get; protected set; }

			public virtual string FileType => global::System.IO.Path.GetExtension(Name);

			public virtual string Name => global::System.IO.Path.GetFileName(Path);

			public virtual string DisplayName => global::System.IO.Path.GetFileNameWithoutExtension(Name);

			public virtual string ContentType => MimeTypeService.GetFromExtension(FileType);

			public abstract DateTimeOffset DateCreated { get; }

			public bool IsEqual(IStorageItem item)
				=> item is StorageFile sf && IsEqual(sf.Implementation);

			protected abstract bool IsEqual(ImplementationBase implementation);

			/// <summary>
			/// Gets whether <paramref name="other"/> is this very file, so that an operation doesn't replace a file with itself.
			/// </summary>
			protected virtual Task<bool> IsSameFileAsync(CancellationToken ct, StorageFile other)
				=> Task.FromResult(IsEqual(other.Implementation));

			/// <summary>
			/// Creates another implementation for this file, for a <see cref="StorageFile"/> that now refers to it after a move.
			/// Null when this type can't, in which case only <see cref="Path"/> follows the move.
			/// </summary>
			protected virtual ImplementationBase? CreateReference() => null;

			/// <summary>
			/// Renames this file, in its own folder, to another spelling of its name, such as another case. False when this type can't.
			/// </summary>
			protected virtual Task<bool> RenameSpellingAsync(CancellationToken ct, string desiredName) => Task.FromResult(false);

			public abstract Task<StorageFolder?> GetParentAsync(CancellationToken ct);

			public abstract Task<BasicProperties> GetBasicPropertiesAsync(CancellationToken ct);

			public abstract Task<IRandomAccessStreamWithContentType> OpenAsync(CancellationToken ct, FileAccessMode accessMode, StorageOpenOptions options);

			public virtual async Task<Stream> OpenStreamAsync(CancellationToken ct, FileAccessMode accessMode, StorageOpenOptions options)
				=> (await OpenAsync(ct, accessMode, options).AsTask(ct)).AsStream();

			public abstract Task<StorageStreamTransaction> OpenTransactedWriteAsync(CancellationToken ct, StorageOpenOptions option);

			public abstract Task DeleteAsync(CancellationToken ct, StorageDeleteOption options);

			public virtual async Task RenameAsync(CancellationToken ct, string desiredName, NameCollisionOption option)
			{
				ThrowIfInvalidName(desiredName);

				var parent = await GetParentAsync(ct);
				if (parent == null)
				{
					throw new InvalidOperationException("The file's parent is not accessible, so we cannot move the file to rename it.");
				}

				await MoveAsync(ct, parent, desiredName, option);
			}

			public async Task<StorageFile> CopyAsync(CancellationToken ct, IStorageFolder destinationFolder, string desiredNewName, NameCollisionOption option)
			{
				ThrowIfInvalidName(desiredNewName);

				// Only ReplaceExisting writes over an existing file.
				var existing = option == NameCollisionOption.ReplaceExisting ? await GetExistingFileAsync(ct, destinationFolder, desiredNewName) : null;
				if (existing is not null && await IsSameFileAsync(ct, existing))
				{
					throw CannotReplaceItself();
				}

				var dst = await GetDestinationAsync(ct, destinationFolder, desiredNewName, option, existing);
				try
				{
					await CopyAndReplaceAsync(ct, dst);
				}
				catch
				{
					await DeleteCreatedDestinationAsync(dst, existing);
					throw;
				}

				return dst;
			}

			public virtual async Task CopyAndReplaceAsync(CancellationToken ct, IStorageFile target)
			{
				if (target is StorageFile targetFile && await IsSameFileAsync(ct, targetFile))
				{
					throw CannotReplaceItself();
				}

				using (var src = await Owner.OpenStreamForReadAsync())
				using (var dst = await target.OpenStreamForWriteAsync())
				{
					await src.CopyToAsync(dst, Buffer.DefaultCapacity, ct);

					// Truncated after the copy rather than before, so that the target keeps its content when the source can't be read.
					dst.SetLength(dst.Position);

					// Some streams write back to the file only when flushed. Flushing here makes a failure surface, before a move deletes the source.
					await dst.FlushAsync(ct);
				}
			}

			public virtual async Task MoveAsync(CancellationToken ct, IStorageFolder destinationFolder, string desiredNewName, NameCollisionOption option)
			{
				ThrowIfInvalidName(desiredNewName);

				var existing = await GetExistingFileAsync(ct, destinationFolder, desiredNewName);
				if (existing is not null && await IsSameFileAsync(ct, existing))
				{
					// As on Windows: a file moved onto its own name is refused with FailIfExists. Under that very name, it is left as it is
					// with GenerateUniqueName and refused with ReplaceExisting; under another spelling of it, such as another case, it is renamed.
					if (option == NameCollisionOption.FailIfExists)
					{
						throw AlreadyExists();
					}

					if (string.Equals(Owner.Name, desiredNewName, StringComparison.Ordinal))
					{
						if (option == NameCollisionOption.GenerateUniqueName)
						{
							return;
						}

						throw CannotReplaceItself();
					}

					if (!await RenameSpellingAsync(ct, desiredNewName))
					{
						throw CannotReplaceItself();
					}

					return;
				}

				// A lookup can miss the file under another spelling of its name, as on the iOS simulator: case-sensitive lookups on a case-insensitive disk.
				if (existing is null && option != NameCollisionOption.FailIfExists && IsOtherSpellingOfOwnName(destinationFolder, desiredNewName)
					&& await RenameSpellingAsync(ct, desiredNewName))
				{
					return;
				}

				var dst = await GetDestinationAsync(ct, destinationFolder, desiredNewName, option, existing);
				try
				{
					await MoveAndReplaceAsync(ct, dst);
				}
				catch
				{
					// MoveAndReplaceAsync throws only while the source is still in place.
					await DeleteCreatedDestinationAsync(dst, existing);
					throw;
				}
			}

			/// <remarks>Throws only while this file is still in place: once the source is deleted, the move is complete.</remarks>
			public virtual async Task MoveAndReplaceAsync(CancellationToken ct, IStorageFile target)
			{
				await CopyAndReplaceAsync(ct, target);
				await DeleteAsync(ct, StorageDeleteOption.PermanentDelete);
				ReferTo(target);
			}

			/// <summary>
			/// Makes the owner refer to <paramref name="target"/>, where this file was moved.
			/// </summary>
			protected void ReferTo(IStorageFile target)
			{
				if (target is StorageFile { Implementation: var targetImplementation } && targetImplementation.CreateReference() is { } reference)
				{
					Owner.SetImplementation(reference);
				}
				else
				{
					Path = target.Path;
				}
			}

			private bool IsOtherSpellingOfOwnName(IStorageFolder folder, string name)
				=> !string.Equals(Owner.Name, name, StringComparison.Ordinal)
					&& string.Equals(Owner.Name.Normalize(), name.Normalize(), StringComparison.OrdinalIgnoreCase)
					&& string.Equals(global::System.IO.Path.GetDirectoryName(Owner.Path), folder.Path, StringComparison.Ordinal);

			private static async Task<StorageFile?> GetExistingFileAsync(CancellationToken ct, IStorageFolder folder, string name)
				=> folder switch
				{
					StorageFolder storageFolder => await storageFolder.TryGetItemAsync(name).AsTask(ct),
					IStorageFolder2 folder2 => await folder2.TryGetItemAsync(name).AsTask(ct),
					_ => null,
				} as StorageFile;

			// An existing file is replaced by copying over it, which keeps its content when the source can't be read, rather than by emptying it first.
			private static async Task<StorageFile> GetDestinationAsync(CancellationToken ct, IStorageFolder folder, string name, NameCollisionOption option, StorageFile? existing)
				=> option == NameCollisionOption.ReplaceExisting && existing is not null
					? existing
					: await CreateDestination(ct, folder, name, option);

			private static async Task DeleteCreatedDestinationAsync(StorageFile destination, StorageFile? existing)
			{
				if (destination == existing)
				{
					return;
				}

				try
				{
					await destination.DeleteAsync(StorageDeleteOption.PermanentDelete);
				}
				catch
				{
					// The original exception is the one that matters.
				}
			}

			/// <summary>
			/// As on Windows, a name is a single item's name: no folder separator, nor "." or "..", which would reach another folder.
			/// </summary>
			protected static void ThrowIfInvalidName(string desiredName)
			{
				if (desiredName is null)
				{
					throw new ArgumentNullException(nameof(desiredName));
				}

				if (desiredName is "" or "." or ".." || desiredName.IndexOfAny(global::System.IO.Path.GetInvalidFileNameChars()) >= 0)
				{
					throw new ArgumentException($"The name '{desiredName}' isn't a valid file name.", nameof(desiredName));
				}
			}

			protected static Exception AlreadyExists()
				=> new UnauthorizedAccessException("There is already an item with the same name.");

			protected static Exception CannotReplaceItself()
				=> new IOException("A file can't be replaced by itself.");

			protected Exception NotSupported([CallerMemberName] string? method = null)
				=> new NotSupportedException($"{method} is not supported yet for {GetType().Name}");
		}
	}
}
