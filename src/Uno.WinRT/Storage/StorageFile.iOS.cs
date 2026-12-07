#nullable enable

using System;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using Foundation;
using UIKit;
using Windows.Storage.FileProperties;
using Windows.Storage.Streams;
using Uno.Storage.Internal;
using Uno.Storage.Streams.Internal;
using System.IO;
using System.Linq;
using MobileCoreServices;
using ObjCRuntime;
using Windows.Storage.Internal;
using SystemPath = System.IO.Path;

namespace Windows.Storage
{
	public partial class StorageFile
	{
		internal static StorageFile GetFromSecurityScopedUrl(NSUrl nsUrl, StorageFolder? parent) =>
			new StorageFile(new SecurityScopedFile(nsUrl, parent));

		internal class SecurityScopedFile : ImplementationBase
		{
			private readonly NSUrl _nsUrl;
			private readonly StorageFolder? _parent;
			private readonly UIDocument _document;
			private DateTimeOffset? _dateCreated;

			public SecurityScopedFile(NSUrl nsUrl, StorageFolder? parent) : base(string.Empty)
			{
				if (nsUrl is null)
				{
					throw new ArgumentNullException(nameof(nsUrl));
				}

				_nsUrl = nsUrl;
				_parent = parent;
				_document = new UIDocument(_nsUrl);
				Path = _document.FileUrl?.Path ?? string.Empty;
			}

			internal NSUrl NsUrl => _nsUrl;

			public override StorageProvider Provider => StorageProviders.IosSecurityScoped;

			public override DateTimeOffset DateCreated => _dateCreated ?? (_dateCreated = GetDateCreated()).Value;

			public override async Task DeleteAsync(CancellationToken ct, StorageDeleteOption options)
			{
				var intent = NSFileAccessIntent.CreateWritingIntent(_nsUrl, NSFileCoordinatorWritingOptions.ForDeleting);

				using var coordinator = new NSFileCoordinator();
				await coordinator.CoordinateAsync(new[] { intent }, new NSOperationQueue(), () =>
				{
					using var _ = _nsUrl.BeginSecurityScopedAccess();
					NSError deleteError;

					NSFileManager.DefaultManager.Remove(_nsUrl, out deleteError);

					if (deleteError != null)
					{
						throw new UnauthorizedAccessException($"Can't delete file. {deleteError}");
					}
				});
			}

			public override Task<BasicProperties> GetBasicPropertiesAsync(CancellationToken ct)
			{
				using var _ = _nsUrl.BeginSecurityScopedAccess();
				var fileInfo = new FileInfo(Path);
				return Task.FromResult(new BasicProperties((ulong)fileInfo.Length, fileInfo.LastWriteTimeUtc));
			}

			private DateTimeOffset GetDateCreated()
			{
				using var _ = _nsUrl.BeginSecurityScopedAccess();
				return new FileInfo(Path).CreationTimeUtc;
			}

			public override Task<StorageFolder?> GetParentAsync(CancellationToken ct) => Task.FromResult(_parent);

			public override Task<IRandomAccessStreamWithContentType> OpenAsync(CancellationToken ct, FileAccessMode accessMode, StorageOpenOptions options)
				=> Task.FromResult<IRandomAccessStreamWithContentType>(new RandomAccessStreamWithContentType(FileRandomAccessStream.CreateSecurityScoped(_nsUrl, ToFileAccess(accessMode), ToFileShare(options)), ContentType));

			public override Task<Stream> OpenStreamAsync(CancellationToken ct, FileAccessMode accessMode, StorageOpenOptions options)
			{
				Func<Stream> streamBuilder = () => File.Open(Path, ToFileMode(accessMode), ToFileAccess(accessMode), ToFileShare(options));
				var streamWrapper = new SecurityScopeStreamWrapper(_nsUrl, streamBuilder);
				return Task.FromResult<Stream>(streamWrapper);
			}

			public override Task<StorageStreamTransaction> OpenTransactedWriteAsync(CancellationToken ct, StorageOpenOptions option) => throw new NotImplementedException();

			protected override bool IsEqual(ImplementationBase implementation) =>
				implementation is SecurityScopedFile file &&
				file._nsUrl.FilePathUrl?.Path == _nsUrl.FilePathUrl?.Path;

			protected override Task<bool> IsSameFileAsync(CancellationToken ct, StorageFile other)
			{
				using var _ = _nsUrl.BeginSecurityScopedAccess();
				using var __ = (other.Implementation as SecurityScopedFile)?._nsUrl.BeginSecurityScopedAccess();

				return Task.FromResult(IsEqual(other.Implementation) || IsSameFile(_nsUrl.Path, other.Path));
			}

			protected override ImplementationBase CreateReference() => new SecurityScopedFile(_nsUrl, _parent);

			/// <remarks>
			/// Within the picked folder it came from, the file is renamed in place: the move is atomic, and the file keeps its identity and
			/// dates, and isn't downloaded and uploaded again by its provider. Elsewhere, it is copied, then deleted.
			/// </remarks>
			public override async Task MoveAsync(CancellationToken ct, IStorageFolder destinationFolder, string desiredNewName, NameCollisionOption option)
			{
				ThrowIfInvalidName(desiredNewName);

				if (destinationFolder is StorageFolder { Implementation: StorageFolder.SecurityScopedFolder folder } destination
					&& _parent?.Implementation is StorageFolder.SecurityScopedFolder parent
					&& string.Equals(parent.RootNsUrl.AbsoluteString, folder.RootNsUrl.AbsoluteString, StringComparison.Ordinal))
				{
					NSUrl? movedUrl;
					using (folder.RootNsUrl.BeginSecurityScopedAccess())
					using (_nsUrl.BeginSecurityScopedAccess())
					{
						movedUrl = await RenameIntoAsync(destination, folder.NsUrl, desiredNewName, option);
					}

					if (movedUrl == _nsUrl)
					{
						return;
					}

					if (movedUrl is not null)
					{
						Owner.SetImplementation(new SecurityScopedFile(movedUrl, destination));
						return;
					}
				}

				await base.MoveAsync(ct, destinationFolder, desiredNewName, option);
			}

			/// <returns>
			/// The file's new URL; this file's URL when it stays as it is; null when it is to be copied then deleted instead: the folder is
			/// on another volume, or the system refused the rename.
			/// </returns>
			private async Task<NSUrl?> RenameIntoAsync(StorageFolder destination, NSUrl folderUrl, string desiredNewName, NameCollisionOption option)
			{
				var targetUrl = folderUrl.Append(desiredNewName, false);
				var targetPath = targetUrl.Path ?? throw new ArgumentException("The name isn't valid.", nameof(desiredNewName));
				var replace = false;

				if (File.Exists(targetPath) || Directory.Exists(targetPath))
				{
					if (IsSameFile(_nsUrl.Path, targetPath))
					{
						// The file itself, under its own name or another spelling of it, such as another case. As on Windows: refused with
						// FailIfExists; its own name is left as it is with GenerateUniqueName and refused with ReplaceExisting; another spelling renames.
						if (option == NameCollisionOption.FailIfExists)
						{
							throw AlreadyExists();
						}

						if (string.Equals(Owner.Name, desiredNewName, StringComparison.Ordinal)
							|| string.Equals(SystemPath.GetFileName(_nsUrl.Path), SystemPath.GetFileName(targetPath), StringComparison.Ordinal))
						{
							return option == NameCollisionOption.GenerateUniqueName ? _nsUrl : throw CannotReplaceItself();
						}

						replace = true;
					}
					else
					{
						switch (option)
						{
							case NameCollisionOption.FailIfExists:
								throw AlreadyExists();

							case NameCollisionOption.GenerateUniqueName:
								var stem = SystemPath.GetFileNameWithoutExtension(desiredNewName);
								var extension = SystemPath.GetExtension(desiredNewName);
								var name = await StorageItemNameGenerator.FindAvailableNumberedNameAsync(desiredNewName, destination, number => $"{stem} ({number}){extension}");
								targetUrl = folderUrl.Append(name, false);
								break;

							case NameCollisionOption.ReplaceExisting:
								if (Directory.Exists(targetPath))
								{
									throw new UnauthorizedAccessException("There is already a folder with the same name.");
								}

								replace = true;
								break;

							default:
								throw new ArgumentOutOfRangeException(nameof(option));
						}
					}
				}

				var sourceUrl = _nsUrl;
				var copyInstead = false;
				using var coordinator = new NSFileCoordinator();
				var intents = new[]
				{
					NSFileAccessIntent.CreateWritingIntent(sourceUrl, NSFileCoordinatorWritingOptions.ForMoving),
					NSFileAccessIntent.CreateWritingIntent(targetUrl, NSFileCoordinatorWritingOptions.ForReplacing),
				};

				await coordinator.CoordinateAsync(intents, new NSOperationQueue(), () =>
				{
					coordinator.WillMove(sourceUrl, targetUrl);

					// Atomic: an existing target is replaced only with ReplaceExisting, and one that appeared since the check is never replaced otherwise.
					var result = replace
						? rename(sourceUrl.Path!, targetUrl.Path!)
						: renamex_np(sourceUrl.Path!, targetUrl.Path!, RENAME_EXCL);

					if (result != 0)
					{
						var errno = Marshal.GetLastPInvokeError();
						switch (errno)
						{
							case EXDEV or EPERM or EACCES:
								copyInstead = true;
								return;
							case EEXIST:
								throw AlreadyExists();
							default:
								throw new UnauthorizedAccessException($"Can't move the file: {Marshal.GetPInvokeErrorMessage(errno)}");
						}
					}

					coordinator.ItemMoved(sourceUrl, targetUrl);
				});

				return copyInstead ? null : targetUrl;
			}

			private static bool IsSameFile(string? path, string? otherPath)
			{
				if (path is null || otherPath is null)
				{
					return false;
				}

				var attributes = NSFileManager.DefaultManager.GetAttributes(path, out _);
				var otherAttributes = NSFileManager.DefaultManager.GetAttributes(otherPath, out _);

				return attributes?.SystemFileNumber is { } fileNumber
					&& fileNumber == otherAttributes?.SystemFileNumber
					&& attributes.SystemNumber == otherAttributes.SystemNumber;
			}

			private const int EPERM = 1;
			private const int EACCES = 13;
			private const int EEXIST = 17;
			private const int EXDEV = 18;
			private const uint RENAME_EXCL = 0x4;

			[DllImport(Constants.libSystemLibrary, SetLastError = true)]
			private static extern int rename([MarshalAs(UnmanagedType.LPUTF8Str)] string from, [MarshalAs(UnmanagedType.LPUTF8Str)] string to);

			[DllImport(Constants.libSystemLibrary, SetLastError = true)]
			private static extern int renamex_np([MarshalAs(UnmanagedType.LPUTF8Str)] string from, [MarshalAs(UnmanagedType.LPUTF8Str)] string to, uint flags);
		}
	}
}
