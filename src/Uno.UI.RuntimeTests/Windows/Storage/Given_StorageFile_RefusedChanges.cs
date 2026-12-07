#if HAS_UNO
#nullable enable

using System;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices.WindowsRuntime;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Windows.Storage;

namespace Uno.UI.RuntimeTests.Tests.Windows_Storage;

// After iOS offloads a picked iCloud file and brings it back, it can refuse every in-place change of the file with EEXIST, until the file is
// replaced. A simulator has no iCloud, so these tests make the system refuse the changes of a file through a test hook, as the device did.
[TestClass]
[PlatformCondition(ConditionMode.Include, RuntimeTestPlatforms.SkiaIOS)]
public class Given_StorageFile_RefusedChanges
{
	private const int EEXIST = 17;

	private string _folder = string.Empty;
	private string _path = string.Empty;

	[TestInitialize]
	public void Initialize()
	{
		_folder = Path.Combine(ApplicationData.Current.LocalFolder.Path, "RefusedChangesTests", Guid.NewGuid().ToString("N"));
		Directory.CreateDirectory(_folder);
		_path = Path.Combine(_folder, "Report.txt");
	}

	[TestCleanup]
	public void Cleanup()
	{
		StorageFile.StopRefusingChangesForTests();
		Directory.Delete(_folder, recursive: true);
	}

	[TestMethod]
	[GitHubWorkItem("https://github.com/unoplatform/uno/issues/27347")]
	public async Task When_Text_Is_Written_Then_The_File_Is_Replaced_Once_And_Holds_The_Text()
	{
		var file = CreateRefusedFile("Old content");
		var repairs = StorageFile.RefusedFileRepairs;
		var fileNumber = StorageFile.GetFileNumberForTests(_path);

		await FileIO.WriteTextAsync(file, "New");

		Assert.AreEqual("New", File.ReadAllText(_path));
		Assert.AreEqual(repairs + 1, StorageFile.RefusedFileRepairs);
		Assert.AreNotEqual(fileNumber, StorageFile.GetFileNumberForTests(_path));

		// The new file takes changes again without another repair.
		await FileIO.WriteTextAsync(file, "Newer");
		Assert.AreEqual("Newer", File.ReadAllText(_path));
		Assert.AreEqual(repairs + 1, StorageFile.RefusedFileRepairs);
	}

	[TestMethod]
	[GitHubWorkItem("https://github.com/unoplatform/uno/issues/27347")]
	public async Task When_Large_Content_Is_Written_Then_All_Of_It_Arrives_Once()
	{
		var file = CreateRefusedFile("Old content");
		var content = new byte[3 * 1024 * 1024 + 123];
		new Random(42).NextBytes(content);

		await FileIO.WriteBytesAsync(file, content);

		CollectionAssert.AreEqual(content, File.ReadAllBytes(_path));
	}

	[TestMethod]
	[GitHubWorkItem("https://github.com/unoplatform/uno/issues/27347")]
	public async Task When_The_File_Is_Empty_Then_Writing_Replaces_It_And_Writes()
	{
		var file = CreateRefusedFile("");
		var repairs = StorageFile.RefusedFileRepairs;

		await FileIO.WriteBytesAsync(file, Encoding.UTF8.GetBytes("First"));

		Assert.AreEqual("First", File.ReadAllText(_path));
		Assert.AreEqual(repairs + 1, StorageFile.RefusedFileRepairs);
	}

	[TestMethod]
	[GitHubWorkItem("https://github.com/unoplatform/uno/issues/27347")]
	public async Task When_A_ReadWrite_Stream_Writes_After_A_Seek_Then_The_Bytes_Land_At_That_Position()
	{
		var file = CreateRefusedFile("0123456789");

		using (var stream = await file.OpenStreamForWriteAsync())
		{
			Assert.AreEqual('0', (char)stream.ReadByte());
			stream.Seek(4, SeekOrigin.Begin);
			stream.Write(Encoding.ASCII.GetBytes("abc"));
			stream.Flush();
			Assert.AreEqual(7, stream.Position);

			stream.Write(Encoding.ASCII.GetBytes("X"));
			Assert.AreEqual(8, stream.Position);
			Assert.AreEqual('8', (char)stream.ReadByte());
		}

		Assert.AreEqual("0123abcX89", File.ReadAllText(_path));
	}

	[TestMethod]
	[GitHubWorkItem("https://github.com/unoplatform/uno/issues/27347")]
	public async Task When_Unflushed_Data_Is_Disposed_Then_It_Is_Written()
	{
		var file = CreateRefusedFile("0123456789");

		await using (var stream = await file.OpenStreamForWriteAsync())
		{
			stream.Seek(2, SeekOrigin.Begin);
			await stream.WriteAsync(Encoding.ASCII.GetBytes("zz"));
		}

		Assert.AreEqual("01zz456789", File.ReadAllText(_path));
	}

	[TestMethod]
	[GitHubWorkItem("https://github.com/unoplatform/uno/issues/27347")]
	public async Task When_A_Random_Access_Stream_Is_Truncated_And_Written_Then_It_Holds_The_New_Content()
	{
		var file = CreateRefusedFile("0123456789");

		using (var stream = await file.OpenAsync(FileAccessMode.ReadWrite))
		{
			stream.Size = 0;
			await stream.WriteAsync(Encoding.ASCII.GetBytes("Short").AsBuffer());
			await stream.FlushAsync();
			Assert.AreEqual(5UL, stream.Position);
		}

		Assert.AreEqual("Short", File.ReadAllText(_path));
	}

	[TestMethod]
	[GitHubWorkItem("https://github.com/unoplatform/uno/issues/27347")]
	[DataRow(false, DisplayName = "the replaced file stays refused")]
	[DataRow(true, DisplayName = "the replaced file takes changes")]
	public async Task When_Two_Streams_Write_Then_The_File_Is_Replaced_Once_And_Holds_Both_Writes(bool replacedFileAcceptsChanges)
	{
		var file = CreateRefusedFile("0123456789", replacedFileAcceptsChanges);
		var repairs = StorageFile.RefusedFileRepairs;

		using var first = await file.OpenAsync(FileAccessMode.ReadWrite);
		using var second = first.GetOutputStreamAt(6);

		await first.WriteAsync(Encoding.ASCII.GetBytes("AAAA").AsBuffer());
		await first.FlushAsync();
		await second.WriteAsync(Encoding.ASCII.GetBytes("BB").AsBuffer());
		await second.FlushAsync();

		Assert.AreEqual("AAAA45BB89", File.ReadAllText(_path));
		Assert.AreEqual(repairs + 1, StorageFile.RefusedFileRepairs);
	}

	[TestMethod]
	[GitHubWorkItem("https://github.com/unoplatform/uno/issues/27347")]
	public async Task When_The_File_Is_Replaced_By_Copying_Onto_It_Then_It_Holds_The_Copy()
	{
		// The source is longer than the file it replaces: CopyAndReplaceAsync doesn't truncate the target, so a shorter source would
		// leave the target's tail, refused or not.
		var file = CreateRefusedFile("Old content");
		var source = Path.Combine(_folder, "Source.txt");
		File.WriteAllText(source, "Copied content");

		await (await StorageFile.GetFileFromPathAsync(source)).CopyAndReplaceAsync(file);

		Assert.AreEqual("Copied content", File.ReadAllText(_path));
	}

	[TestMethod]
	[GitHubWorkItem("https://github.com/unoplatform/uno/issues/27347")]
	public async Task When_The_File_Comes_From_A_Picked_Folder_Then_Writing_Repairs_It()
	{
		File.WriteAllText(_path, "Old content");
		var folder = StorageFolder.GetSecurityScopedFolderForTests(_folder);
		var file = await folder.GetFileAsync("Report.txt");
		var opened = await folder.CreateFileAsync("Report.txt", CreationCollisionOption.OpenIfExists);
		StorageFile.RefuseChangesForTests(_path);

		await FileIO.WriteTextAsync(file, "Through the folder");
		Assert.AreEqual("Through the folder", File.ReadAllText(_path));

		await FileIO.WriteTextAsync(opened, "Opened if it exists");
		Assert.AreEqual("Opened if it exists", File.ReadAllText(_path));
	}

	[TestMethod]
	[GitHubWorkItem("https://github.com/unoplatform/uno/issues/27347")]
	public async Task When_The_Repair_Fails_Then_The_Refusal_Reaches_The_App_And_The_File_Is_Unchanged()
	{
		File.WriteAllText(_path, "Old content");
		var file = StorageFile.GetSecurityScopedFileForTests(_path);
		StorageFile.RefuseChangesForTests(_path, failRepairs: true);
		var repairs = StorageFile.RefusedFileRepairs;

		var error = await Assert.ThrowsExactlyAsync<IOException>(() => FileIO.WriteTextAsync(file, "New").AsTask());

		Assert.AreEqual(EEXIST, error.HResult);
		Assert.AreEqual("Old content", File.ReadAllText(_path));
		Assert.AreEqual(repairs, StorageFile.RefusedFileRepairs);
	}

	[TestMethod]
	[GitHubWorkItem("https://github.com/unoplatform/uno/issues/27347")]
	public async Task When_The_Repair_Fails_With_Data_In_The_Buffer_Then_Flushing_And_Disposing_Report_The_Refusal()
	{
		File.WriteAllText(_path, "Old content");
		var file = StorageFile.GetSecurityScopedFileForTests(_path);
		StorageFile.RefuseChangesForTests(_path, failRepairs: true);

		var stream = await file.OpenStreamForWriteAsync();
		await stream.WriteAsync(Encoding.ASCII.GetBytes("New"));

		var flushError = await Assert.ThrowsExactlyAsync<IOException>(() => stream.FlushAsync());
		Assert.AreEqual(EEXIST, flushError.HResult);

		// The data is still buffered, so disposing tries again and reports the same refusal.
		var disposeError = Assert.ThrowsExactly<IOException>(() => stream.Dispose());
		Assert.AreEqual(EEXIST, disposeError.HResult);

		var bytesError = await Assert.ThrowsExactlyAsync<IOException>(() => FileIO.WriteBytesAsync(file, Encoding.ASCII.GetBytes("Bytes")).AsTask());
		Assert.AreEqual(EEXIST, bytesError.HResult);

		Assert.AreEqual("Old content", File.ReadAllText(_path));
	}

	[TestMethod]
	[GitHubWorkItem("https://github.com/unoplatform/uno/issues/27347")]
	[DataRow(false, DisplayName = "the replaced file stays refused")]
	[DataRow(true, DisplayName = "the replaced file takes changes")]
	public async Task When_The_Second_Stream_Writes_First_Then_The_File_Is_Replaced_Once_And_Holds_Both_Writes(bool replacedFileAcceptsChanges)
	{
		var file = CreateRefusedFile("0123456789", replacedFileAcceptsChanges);
		var repairs = StorageFile.RefusedFileRepairs;

		using var first = await file.OpenStreamForWriteAsync();
		using var second = await file.OpenAsync(FileAccessMode.ReadWrite);

		second.Seek(6);
		await second.WriteAsync(Encoding.ASCII.GetBytes("BB").AsBuffer());
		await second.FlushAsync();
		first.Write(Encoding.ASCII.GetBytes("AAAA"));
		first.Flush();

		Assert.AreEqual("AAAA45BB89", File.ReadAllText(_path));
		Assert.AreEqual(repairs + 1, StorageFile.RefusedFileRepairs);
	}

	[TestMethod]
	[GitHubWorkItem("https://github.com/unoplatform/uno/issues/27347")]
	[DataRow(false, DisplayName = "the replaced file stays refused")]
	[DataRow(true, DisplayName = "the replaced file takes changes")]
	public async Task When_Three_Streams_Write_Then_The_File_Is_Replaced_Once(bool replacedFileAcceptsChanges)
	{
		var file = CreateRefusedFile("0123456789", replacedFileAcceptsChanges);
		var repairs = StorageFile.RefusedFileRepairs;

		using var first = await file.OpenStreamForWriteAsync();
		using var second = await file.OpenStreamForWriteAsync();
		using var third = await file.OpenAsync(FileAccessMode.ReadWrite);

		first.Write(Encoding.ASCII.GetBytes("A"));
		first.Flush();
		third.Seek(9);
		await third.WriteAsync(Encoding.ASCII.GetBytes("C").AsBuffer());
		await third.FlushAsync();
		second.Seek(5, SeekOrigin.Begin);
		second.Write(Encoding.ASCII.GetBytes("B"));
		second.Flush();

		Assert.AreEqual("A1234B678C", File.ReadAllText(_path));
		Assert.AreEqual(repairs + 1, StorageFile.RefusedFileRepairs);
	}

	[TestMethod]
	[GitHubWorkItem("https://github.com/unoplatform/uno/issues/27347")]
	public async Task When_Something_Else_Replaced_The_File_Then_The_Stream_Writes_To_The_New_File_Without_Copying_It()
	{
		var file = CreateRefusedFile("Old content");
		var repairs = StorageFile.RefusedFileRepairs;
		using var stream = await file.OpenStreamForWriteAsync();

		var folder = StorageFolder.GetSecurityScopedFolderForTests(_folder);
		await folder.CreateFileAsync("Report.txt", CreationCollisionOption.ReplaceExisting);
		var replacementNumber = StorageFile.GetFileNumberForTests(_path);

		stream.Write(Encoding.ASCII.GetBytes("New"));
		stream.Flush();

		Assert.AreEqual("New", File.ReadAllText(_path));
		Assert.AreEqual(replacementNumber, StorageFile.GetFileNumberForTests(_path));
		Assert.AreEqual(repairs, StorageFile.RefusedFileRepairs);
	}

	[TestMethod]
	[GitHubWorkItem("https://github.com/unoplatform/uno/issues/27347")]
	[DataRow(false, DisplayName = "the replaced file stays refused")]
	[DataRow(true, DisplayName = "the replaced file takes changes")]
	public async Task When_Reopening_The_Replaced_File_Fails_Then_The_Next_Write_Reopens_It_Without_Copying_Again(bool replacedFileAcceptsChanges)
	{
		var file = CreateRefusedFile("0123456789");
		StorageFile.RefuseChangesForTests(_path, failNextReopen: true, replacedFileAcceptsChanges: replacedFileAcceptsChanges);
		var repairs = StorageFile.RefusedFileRepairs;
		using var stream = await file.OpenStreamForWriteAsync();

		stream.Seek(2, SeekOrigin.Begin);
		stream.Write(Encoding.ASCII.GetBytes("ab"));
		var error = Assert.ThrowsExactly<IOException>(() => stream.Flush());
		Assert.AreEqual(EEXIST, error.HResult);
		Assert.AreEqual(repairs + 1, StorageFile.RefusedFileRepairs);
		Assert.AreEqual("0123456789", File.ReadAllText(_path));

		// The stream is still on the replaced file, with the bytes in its buffer. The next flush moves it to the file at the path first,
		// whether or not the replaced file still refuses changes.
		stream.Flush();

		Assert.AreEqual("01ab456789", File.ReadAllText(_path));
		Assert.AreEqual(repairs + 1, StorageFile.RefusedFileRepairs);
	}

	[TestMethod]
	[GitHubWorkItem("https://github.com/unoplatform/uno/issues/27347")]
	public async Task When_Another_Stream_Repaired_The_File_Then_A_ReadWrite_Stream_Reads_The_New_File()
	{
		var file = CreateRefusedFile("Old content");

		using var writer = await file.OpenStreamForWriteAsync();
		using var other = await file.OpenStreamForWriteAsync();

		writer.SetLength(0);
		writer.Write(Encoding.ASCII.GetBytes("New"));
		writer.Flush();

		using var reader = new StreamReader(other);
		Assert.AreEqual("New", reader.ReadToEnd());
	}

	[TestMethod]
	[GitHubWorkItem("https://github.com/unoplatform/uno/issues/27347")]
	public async Task When_A_Reader_Was_Opened_Before_The_Repair_Then_It_Keeps_Serving_The_Earlier_File()
	{
		var file = CreateRefusedFile("Old content");

		using var stream = await file.OpenAsync(FileAccessMode.ReadWrite);
		using var reader = stream.GetInputStreamAt(0);

		stream.Size = 0;
		await stream.WriteAsync(Encoding.ASCII.GetBytes("New").AsBuffer());
		await stream.FlushAsync();

		var read = await reader.ReadAsync(new global::Windows.Storage.Streams.Buffer(64), 64, global::Windows.Storage.Streams.InputStreamOptions.None);
		Assert.AreEqual("Old content", Encoding.ASCII.GetString(read.ToArray()));
		Assert.AreEqual("New", File.ReadAllText(_path));
	}

	[TestMethod]
	[GitHubWorkItem("https://github.com/unoplatform/uno/issues/27347")]
	public async Task When_The_Stream_Shares_Nothing_Then_Writing_Repairs_The_File()
	{
		var file = CreateRefusedFile("Old content");

		// OpenAsync always shares the access it asks for, so only this internal route opens the file with FileShare.None (an exclusive lock).
		using (var stream = await file.OpenStream(CancellationToken.None, FileAccessMode.ReadWrite, StorageOpenOptions.None))
		{
			stream.SetLength(0);
			stream.Write(Encoding.ASCII.GetBytes("Not shared"));
		}

		Assert.AreEqual("Not shared", File.ReadAllText(_path));
	}

	[TestMethod]
	[GitHubWorkItem("https://github.com/unoplatform/uno/issues/27347")]
	public async Task When_Text_Is_Appended_Then_It_Lands_After_The_Content()
	{
		var file = CreateRefusedFile("Start");

		await FileIO.AppendTextAsync(file, " and more");

		Assert.AreEqual("Start and more", File.ReadAllText(_path));
	}

	[TestMethod]
	[GitHubWorkItem("https://github.com/unoplatform/uno/issues/27347")]
	public async Task When_The_File_Takes_Changes_Then_It_Is_Never_Replaced()
	{
		File.WriteAllText(_path, "0123456789");
		var file = StorageFile.GetSecurityScopedFileForTests(_path);
		var repairs = StorageFile.RefusedFileRepairs;
		var fileNumber = StorageFile.GetFileNumberForTests(_path);

		await FileIO.WriteTextAsync(file, "Text");
		await FileIO.AppendTextAsync(file, " and more");
		await FileIO.WriteBytesAsync(file, Encoding.ASCII.GetBytes("Bytes"));
		using (var stream = await file.OpenStreamForWriteAsync())
		{
			stream.SetLength(0);
			stream.Write(Encoding.ASCII.GetBytes("Stream"));
		}
		using (var stream = await file.OpenAsync(FileAccessMode.ReadWrite))
		{
			stream.Seek(6);
			await stream.WriteAsync(Encoding.ASCII.GetBytes("!").AsBuffer());
			await stream.FlushAsync();
		}

		Assert.AreEqual("Stream!", File.ReadAllText(_path));
		Assert.AreEqual(repairs, StorageFile.RefusedFileRepairs);
		Assert.AreEqual(fileNumber, StorageFile.GetFileNumberForTests(_path));
	}

	[TestMethod]
	[GitHubWorkItem("https://github.com/unoplatform/uno/issues/27347")]
	public async Task When_The_File_Is_Repaired_Then_It_Keeps_Its_Content_Size_Creation_Date_And_Permissions()
	{
		var content = new byte[64 * 1024];
		new Random(7).NextBytes(content);
		File.WriteAllBytes(_path, content);
		var created = new DateTime(2020, 1, 2, 3, 4, 5, DateTimeKind.Utc);
		File.SetCreationTimeUtc(_path, created);
		var mode = UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.GroupRead;
		File.SetUnixFileMode(_path, mode);
		var file = StorageFile.GetSecurityScopedFileForTests(_path);
		var fileNumber = StorageFile.GetFileNumberForTests(_path);
		StorageFile.RefuseChangesForTests(_path);

		// Rewriting the first byte as it is changes nothing but the file's identity.
		using (var stream = await file.OpenStreamForWriteAsync())
		{
			stream.Write(content.AsSpan(0, 1));
		}

		Assert.AreNotEqual(fileNumber, StorageFile.GetFileNumberForTests(_path));
		CollectionAssert.AreEqual(content, File.ReadAllBytes(_path));
		Assert.AreEqual(created, File.GetCreationTimeUtc(_path));
		Assert.AreEqual(mode, File.GetUnixFileMode(_path));
		Assert.AreEqual((ulong)content.Length, (await file.GetBasicPropertiesAsync()).Size);

		await FileIO.WriteTextAsync(file, "Still writable");
		Assert.AreEqual("Still writable", await FileIO.ReadTextAsync(file));
	}

	private StorageFile CreateRefusedFile(string content, bool replacedFileAcceptsChanges = false)
	{
		File.WriteAllText(_path, content);
		var file = StorageFile.GetSecurityScopedFileForTests(_path);
		StorageFile.RefuseChangesForTests(_path, replacedFileAcceptsChanges: replacedFileAcceptsChanges);
		return file;
	}
}
#endif
