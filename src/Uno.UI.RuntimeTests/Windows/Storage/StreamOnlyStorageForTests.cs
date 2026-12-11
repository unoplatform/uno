#if __UNO__
#nullable enable

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Windows.Storage;
using Windows.Storage.FileProperties;
using Windows.Storage.Streams;

namespace Uno.UI.RuntimeTests.Tests.Windows_Storage;

/// <summary>
/// A file reached only through streams, as the files from the pickers on iOS, Android and WebAssembly are. It runs the code that every
/// kind of file shares, which local files skip, on every platform; it can also be made to fail part-way.
/// </summary>
internal sealed class StreamOnlyFile : StorageFile.ImplementationBase
{
	internal static readonly StorageProvider StreamOnlyProvider = new("streamonlyfortests", "StorageProviderLocalDisplayName");

	/// <summary>Reading one of these files fails after the given number of bytes.</summary>
	public static Dictionary<string, long> FailingReads { get; } = new();

	/// <summary>Deleting one of these files fails.</summary>
	public static HashSet<string> FailingDeletes { get; } = new();

	public StreamOnlyFile(string path) : base(path)
	{
	}

	public static StorageFile Get(string path) => StorageFile.CreateForTests(new StreamOnlyFile(path));

	public override StorageProvider Provider => StreamOnlyProvider;

	public override DateTimeOffset DateCreated => File.GetCreationTime(Path);

	protected override bool IsEqual(StorageFile.ImplementationBase implementation)
		=> implementation is StreamOnlyFile other && other.Path == Path;

	protected override StorageFile.ImplementationBase CreateReference() => new StreamOnlyFile(Path);

	public override Task<StorageFolder?> GetParentAsync(CancellationToken ct)
		=> Task.FromResult<StorageFolder?>(StreamOnlyFolder.Get(System.IO.Path.GetDirectoryName(Path)!));

	public override Task<BasicProperties> GetBasicPropertiesAsync(CancellationToken ct)
		=> Task.FromResult(new BasicProperties((ulong)new FileInfo(Path).Length, File.GetLastWriteTime(Path)));

	public override Task<IRandomAccessStreamWithContentType> OpenAsync(CancellationToken ct, FileAccessMode accessMode, StorageOpenOptions options)
		=> throw NotSupported();

	// Opened without truncation, as the streams of picked files are.
	public override Task<Stream> OpenStreamAsync(CancellationToken ct, FileAccessMode accessMode, StorageOpenOptions options)
	{
		var share = options switch
		{
			StorageOpenOptions.None => FileShare.None,
			StorageOpenOptions.AllowOnlyReaders => FileShare.Read,
			_ => FileShare.ReadWrite,
		};

		Stream stream = accessMode == FileAccessMode.Read
			? File.Open(Path, FileMode.Open, FileAccess.Read, share)
			: File.Open(Path, FileMode.OpenOrCreate, FileAccess.ReadWrite, share);

		return Task.FromResult(FailingReads.TryGetValue(Path, out var limit) ? new FailingReadStream(stream, limit) : stream);
	}

	public override Task<StorageStreamTransaction> OpenTransactedWriteAsync(CancellationToken ct, StorageOpenOptions option)
		=> throw NotSupported();

	public override Task DeleteAsync(CancellationToken ct, StorageDeleteOption options)
	{
		if (FailingDeletes.Contains(Path))
		{
			throw new InjectedFailureException("The delete failed, as the test asked.");
		}

		File.Delete(Path);
		return Task.CompletedTask;
	}

	private sealed class FailingReadStream(Stream inner, long limit) : Stream
	{
		public override bool CanRead => true;

		public override bool CanSeek => inner.CanSeek;

		public override bool CanWrite => false;

		public override long Length => inner.Length;

		public override long Position
		{
			get => inner.Position;
			set => inner.Position = value;
		}

		public override int Read(byte[] buffer, int offset, int count) => Read(buffer.AsSpan(offset, count));

		public override int Read(Span<byte> buffer)
		{
			if (inner.Position >= limit)
			{
				throw new InjectedFailureException("The read failed, as the test asked.");
			}

			return inner.Read(buffer[..(int)Math.Min(buffer.Length, limit - inner.Position)]);
		}

		public override Task<int> ReadAsync(byte[] buffer, int offset, int count, CancellationToken cancellationToken)
			=> Task.FromResult(Read(buffer, offset, count));

		public override ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
			=> new(Read(buffer.Span));

		public override long Seek(long offset, SeekOrigin origin) => inner.Seek(offset, origin);

		public override void Flush()
		{
		}

		public override void SetLength(long value) => throw new NotSupportedException();

		public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();

		protected override void Dispose(bool disposing)
		{
			if (disposing)
			{
				inner.Dispose();
			}

			base.Dispose(disposing);
		}
	}
}

/// <summary>A folder of <see cref="StreamOnlyFile"/>s.</summary>
internal sealed class StreamOnlyFolder : StorageFolder.ImplementationBase
{
	public StreamOnlyFolder(string path) : base(path)
	{
	}

	public static StorageFolder Get(string path) => StorageFolder.CreateForTests(new StreamOnlyFolder(path));

	public override StorageProvider Provider => StreamOnlyFile.StreamOnlyProvider;

	public override string Name => System.IO.Path.GetFileName(Path);

	protected override bool IsEqual(StorageFolder.ImplementationBase implementation)
		=> implementation is StreamOnlyFolder other && other.Path == Path;

	public override async Task<StorageFile> CreateFileAsync(string desiredName, CreationCollisionOption options, CancellationToken cancellationToken)
	{
		var name = desiredName;
		var path = System.IO.Path.Combine(Path, name);

		switch (options)
		{
			case CreationCollisionOption.FailIfExists when File.Exists(path) || Directory.Exists(path):
				throw new UnauthorizedAccessException("There is already an item with the same name.");

			case CreationCollisionOption.GenerateUniqueName:
				name = await FindAvailableNumberedFileNameAsync(desiredName);
				break;

			case CreationCollisionOption.ReplaceExisting when File.Exists(path):
				File.Delete(path);
				break;
		}

		path = System.IO.Path.Combine(Path, name);
		if (!File.Exists(path))
		{
			File.Create(path).Dispose();
		}

		return StreamOnlyFile.Get(path);
	}

	public override Task<IStorageItem?> TryGetItemAsync(string name, CancellationToken token)
	{
		// As a provider does, the item found comes under its own name, which may be another spelling of the one asked for.
		var path = System.IO.Path.Combine(Path, name);
		if (File.Exists(path) || Directory.Exists(path))
		{
			path = Directory.EnumerateFileSystemEntries(Path).FirstOrDefault(entry => entry == path)
				?? Directory.EnumerateFileSystemEntries(Path).FirstOrDefault(entry => string.Equals(entry, path, StringComparison.OrdinalIgnoreCase))
				?? path;
		}

		IStorageItem? item = File.Exists(path) ? StreamOnlyFile.Get(path) : Directory.Exists(path) ? Get(path) : null;
		return Task.FromResult(item);
	}

	public override async Task<StorageFile> GetFileAsync(string name, CancellationToken token)
		=> await TryGetItemAsync(name, token) as StorageFile ?? throw new FileNotFoundException(name);

	public override async Task<IStorageItem> GetItemAsync(string name, CancellationToken token)
		=> await TryGetItemAsync(name, token) ?? throw new FileNotFoundException(name);

	public override Task<IReadOnlyList<StorageFile>> GetFilesAsync(CancellationToken ct)
		=> Task.FromResult<IReadOnlyList<StorageFile>>(Directory.EnumerateFiles(Path).Select(StreamOnlyFile.Get).ToList());

	public override Task<IReadOnlyList<StorageFolder>> GetFoldersAsync(CancellationToken ct)
		=> Task.FromResult<IReadOnlyList<StorageFolder>>(Directory.EnumerateDirectories(Path).Select(Get).ToList());

	public override async Task<IReadOnlyList<IStorageItem>> GetItemsAsync(CancellationToken ct)
		=> (await GetFoldersAsync(ct)).Cast<IStorageItem>().Concat(await GetFilesAsync(ct)).ToList();

	public override Task<StorageFolder> CreateFolderAsync(string folderName, CreationCollisionOption option, CancellationToken token)
		=> throw NotSupported();

	public override Task<StorageFolder> GetFolderAsync(string name, CancellationToken token) => throw NotSupported();

	public override Task<StorageFolder?> GetParentAsync(CancellationToken token) => Task.FromResult<StorageFolder?>(null);

	public override Task DeleteAsync(StorageDeleteOption options, CancellationToken ct)
	{
		Directory.Delete(Path, recursive: true);
		return Task.CompletedTask;
	}
}

/// <summary>The failure a test asked for, so that a test can tell it from any other.</summary>
internal sealed class InjectedFailureException(string message) : IOException(message)
{
}
#endif
