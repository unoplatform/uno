using System;
using System.IO;
using System.Runtime.InteropServices.WindowsRuntime;
using System.Text;
using System.Threading.Tasks;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Windows.Storage;
using Windows.Storage.Streams;
using Buffer = Windows.Storage.Streams.Buffer;

namespace Uno.UI.RuntimeTests.Tests.Windows_Storage.Streams
{
	[TestClass]
	public class Given_RandomAccessStreamClone
	{
		[TestMethod]
		[PlatformCondition(ConditionMode.Exclude, RuntimeTestPlatforms.NativeWinUI)]
		public void When_File_Deleted_Then_Clone_Does_Not_Recreate_It()
		{
			var path = NewPath();
			File.WriteAllText(path, "content");

			// Delete sharing lets the test remove the file while the stream is open, on Windows too.
			using var sut = OpenLocal(path, FileShare.Read | FileShare.Delete);
			File.Delete(path);

			Assert.ThrowsExactly<FileNotFoundException>(() => sut.CloneStream());
			Assert.IsFalse(File.Exists(path), "Cloning recreated the deleted file.");
		}

		[TestMethod]
		[PlatformCondition(ConditionMode.Exclude, RuntimeTestPlatforms.NativeWinUI)]
		public void When_File_Deleted_Then_Input_Stream_Does_Not_Recreate_It()
		{
			var path = NewPath();
			File.WriteAllText(path, "content");

			using var sut = OpenLocal(path, FileShare.Read | FileShare.Delete);
			File.Delete(path);

			Assert.ThrowsExactly<FileNotFoundException>(() => sut.GetInputStreamAt(0));
			Assert.IsFalse(File.Exists(path), "Opening an input stream recreated the deleted file.");
		}

		[TestMethod]
		[PlatformCondition(ConditionMode.Exclude, RuntimeTestPlatforms.NativeWinUI)]
		public async Task When_File_Cloned_Then_Clone_Reads_Independently()
		{
			var path = NewPath();
			File.WriteAllText(path, "0123456789");

			try
			{
				using var sut = OpenLocal(path, FileShare.Read);
				sut.Seek(4);

				using var clone = sut.CloneStream();

				Assert.AreEqual(0UL, clone.Position);
				Assert.AreEqual("0123456789", await ReadAll(clone));
				Assert.AreEqual(4UL, sut.Position);
			}
			finally
			{
				File.Delete(path);
			}
		}

		// WinRT's stream adapter can't clone a FileStream; Uno opens the file again.
		[TestMethod]
		[PlatformCondition(ConditionMode.Exclude, RuntimeTestPlatforms.NativeWinUI)]
		public async Task When_FileStream_Cloned_Then_File_Is_Opened_Again()
		{
			var path = NewPath();

			try
			{
				using var fileStream = new FileStream(path, FileMode.Create, FileAccess.ReadWrite, FileShare.ReadWrite);
				Write(fileStream, "before");

				var sut = fileStream.AsRandomAccessStream();
				using var clone = sut.CloneStream();

				Assert.AreEqual(0UL, clone.Position);
				Assert.AreEqual(6UL, sut.Position);
				Assert.AreEqual("before", await ReadAll(clone));

				// A copy would keep the length it was cloned at; the reopened file sees later writes.
				Write(fileStream, "+after");
				fileStream.Flush();

				Assert.AreEqual("before+after", await ReadAll(clone));
			}
			finally
			{
				File.Delete(path);
			}
		}

		[TestMethod]
		[PlatformCondition(ConditionMode.Exclude, RuntimeTestPlatforms.NativeWinUI)]
		public async Task When_Unshared_FileStream_Cloned_Then_It_Is_Copied()
		{
			var path = NewPath();

			try
			{
				using var fileStream = new FileStream(path, FileMode.Create, FileAccess.ReadWrite, FileShare.None);
				Write(fileStream, "content");

				using var clone = fileStream.AsRandomAccessStream().CloneStream();

				Assert.AreEqual("content", await ReadAll(clone));
				Assert.AreEqual(7L, fileStream.Position);
			}
			finally
			{
				File.Delete(path);
			}
		}

		[TestMethod]
		public async Task When_Reference_From_Stream_Opened_Then_Each_Open_Is_Independent()
		{
			var source = new InMemoryRandomAccessStream();
			await source.WriteAsync(Encoding.UTF8.GetBytes("content").AsBuffer());
			source.Seek(3);

			var sut = RandomAccessStreamReference.CreateFromStream(source);

			using (var first = await sut.OpenReadAsync())
			{
				Assert.AreEqual(0UL, first.Position);
				Assert.AreEqual("content", await ReadAll(first));
				Assert.AreEqual(3UL, source.Position);
			}

			// Disposing what an open returned leaves the source usable.
			using (var second = await sut.OpenReadAsync())
			{
				Assert.AreEqual("content", await ReadAll(second));
			}
			Assert.AreEqual("content", await ReadAll(source));
		}

		private static string NewPath() => Path.Combine(ApplicationData.Current.LocalFolder.Path, $"{Guid.NewGuid()}.txt");

		private static IRandomAccessStream OpenLocal(string path, FileShare share)
#if HAS_UNO
			=> FileRandomAccessStream.CreateLocal(path, FileAccess.Read, share);
#else
			=> throw new NotSupportedException();
#endif

		private static void Write(Stream stream, string text)
		{
			var bytes = Encoding.UTF8.GetBytes(text);
			stream.Write(bytes, 0, bytes.Length);
		}

		private static async Task<string> ReadAll(IRandomAccessStream stream)
		{
			// Read through the stream itself: an input stream from GetInputStreamAt holds its own file handle.
			stream.Seek(0);
			var buffer = await stream.ReadAsync(new Buffer((uint)stream.Size), (uint)stream.Size, InputStreamOptions.None);
			return Encoding.UTF8.GetString(buffer.ToArray());
		}
	}
}
