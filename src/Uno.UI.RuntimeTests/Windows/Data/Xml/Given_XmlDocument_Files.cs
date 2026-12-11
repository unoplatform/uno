#nullable enable

using System;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using Windows.Data.Xml.Dom;
using Windows.Storage;
#if HAS_UNO
using System.Reflection;
using Windows.Storage.FileProperties;
using Windows.Storage.Streams;
#endif

namespace Uno.UI.RuntimeTests.Tests.Windows_Data.Xml;

[TestClass]
public class Given_XmlDocument_Files
{
	[TestMethod]
	public async Task When_Saved_Over_A_Longer_File_Then_It_Holds_Only_The_Document()
	{
		var folder = await ApplicationData.Current.TemporaryFolder.CreateFolderAsync(Guid.NewGuid().ToString("N"));
		try
		{
			var file = await folder.CreateFileAsync("doc.xml");
			await AssertSavedOverALongerFileAsync(file, xml => FileIO.WriteTextAsync(file, xml).AsTask());
		}
		finally
		{
			await folder.DeleteAsync();
		}
	}

#if HAS_UNO
	// The streams of a picked file in the browser only read and write asynchronously, as these do.
	[TestMethod]
	public async Task When_A_File_Has_Async_Only_Streams_Then_It_Is_Loaded_And_Saved()
	{
		var path = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N") + ".xml");
		try
		{
			await AssertSavedOverALongerFileAsync(AsyncOnlyFile.Get(path), xml => File.WriteAllTextAsync(path, xml));
		}
		finally
		{
			File.Delete(path);
		}
	}
#endif

	private static async Task AssertSavedOverALongerFileAsync(IStorageFile file, Func<string, Task> writeAsync)
	{
		await writeAsync("<root><a /><b /><c /><d /></root>");

		var document = await XmlDocument.LoadFromFileAsync(file);
		Assert.AreEqual(4, document.DocumentElement.ChildNodes.Count);

		document.LoadXml("<root><a /></root>");
		await document.SaveToFileAsync(file);

		// Anything left of the longer file after the document would make it unreadable.
		var saved = await XmlDocument.LoadFromFileAsync(file);
		Assert.AreEqual("root", saved.DocumentElement.NodeName);
		Assert.AreEqual(1, saved.DocumentElement.ChildNodes.Count);
		Assert.AreEqual("a", saved.DocumentElement.FirstChild.NodeName);
		Assert.AreEqual(0, saved.DocumentElement.FirstChild.ChildNodes.Count);
	}

#if HAS_UNO
	// A file that isn't a local one, so that XmlDocument goes through its streams.
	private sealed class AsyncOnlyFile : StorageFile.ImplementationBase
	{
		private static readonly StorageProvider AsyncOnlyProvider = new("asynconlyfortests", "StorageProviderLocalDisplayName");

		private AsyncOnlyFile(string path) : base(path)
		{
		}

		public static StorageFile Get(string path)
			=> (StorageFile)Activator.CreateInstance(typeof(StorageFile), BindingFlags.Instance | BindingFlags.NonPublic, null, new object[] { new AsyncOnlyFile(path) }, null)!;

		public override StorageProvider Provider => AsyncOnlyProvider;

		public override DateTimeOffset DateCreated => File.GetCreationTime(Path);

		protected override bool IsEqual(StorageFile.ImplementationBase implementation)
			=> implementation is AsyncOnlyFile other && other.Path == Path;

		public override Task<StorageFolder?> GetParentAsync(CancellationToken ct) => throw new NotSupportedException();

		public override Task<BasicProperties> GetBasicPropertiesAsync(CancellationToken ct) => throw new NotSupportedException();

		public override Task<IRandomAccessStreamWithContentType> OpenAsync(CancellationToken ct, FileAccessMode accessMode, StorageOpenOptions options)
			=> throw new NotSupportedException();

		// Opened without truncation, as the streams of picked files are.
		public override Task<Stream> OpenStreamAsync(CancellationToken ct, FileAccessMode accessMode, StorageOpenOptions options)
			=> Task.FromResult<Stream>(new AsyncOnlyStream(accessMode == FileAccessMode.Read
				? File.Open(Path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite)
				: File.Open(Path, FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.ReadWrite)));

		public override Task<StorageStreamTransaction> OpenTransactedWriteAsync(CancellationToken ct, StorageOpenOptions option)
			=> throw new NotSupportedException();

		public override Task DeleteAsync(CancellationToken ct, StorageDeleteOption options)
		{
			File.Delete(Path);
			return Task.CompletedTask;
		}
	}

	private sealed class AsyncOnlyStream(FileStream inner) : Stream
	{
		public override bool CanRead => inner.CanRead;
		public override bool CanSeek => inner.CanSeek;
		public override bool CanWrite => inner.CanWrite;
		public override long Length => inner.Length;

		public override long Position
		{
			get => inner.Position;
			set => inner.Position = value;
		}

		public override int Read(byte[] buffer, int offset, int count) => throw new NotSupportedException("This stream is asynchronous-only.");

		public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException("This stream is asynchronous-only.");

		public override Task<int> ReadAsync(byte[] buffer, int offset, int count, CancellationToken cancellationToken)
			=> inner.ReadAsync(buffer, offset, count, cancellationToken);

		public override ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
			=> inner.ReadAsync(buffer, cancellationToken);

		public override Task WriteAsync(byte[] buffer, int offset, int count, CancellationToken cancellationToken)
			=> inner.WriteAsync(buffer, offset, count, cancellationToken);

		public override ValueTask WriteAsync(ReadOnlyMemory<byte> buffer, CancellationToken cancellationToken = default)
			=> inner.WriteAsync(buffer, cancellationToken);

		public override void Flush() => throw new NotSupportedException("This stream is asynchronous-only.");

		public override Task FlushAsync(CancellationToken cancellationToken) => inner.FlushAsync(cancellationToken);

		public override long Seek(long offset, SeekOrigin origin) => inner.Seek(offset, origin);

		public override void SetLength(long value) => inner.SetLength(value);

		protected override void Dispose(bool disposing)
		{
			if (disposing)
			{
				inner.Dispose();
			}

			base.Dispose(disposing);
		}

		public override async ValueTask DisposeAsync()
		{
			await inner.DisposeAsync();
			await base.DisposeAsync();
		}
	}
#endif
}
