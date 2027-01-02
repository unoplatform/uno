using System;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Uno.UI.RuntimeTests.Helpers;
using Uno.UI.RuntimeTests.Tests.Windows_Storage.Streams;
using Windows.Storage;
using Windows.Storage.Streams;

namespace Uno.UI.RuntimeTests.Tests
{
	[TestClass]
	public class Given_StorageFile
	{
		String _filename;

		[TestInitialize]
		public void Init()
		{
			_filename = "deletefile-" + DateTime.Now.ToString("yyyyMMddHHmmss") + ".txt";
		}

		[TestCleanup]
		public void Cleanup()
		{
		}

		[TestMethod]
		public async Task When_DeleteFile()
		{

			var _folder = Windows.Storage.ApplicationData.Current.LocalFolder;
			Assert.IsNotNull(_folder, "cannot get LocalFolder - error outside tested method");

			Windows.Storage.StorageFile _file = null;

			try
			{
				_file = await _folder.CreateFileAsync(_filename, Windows.Storage.CreationCollisionOption.FailIfExists);
				Assert.IsNotNull(_file, "cannot create file - error outside tested method");
			}
			catch
			{
				Assert.Fail("CreateFile exception - error outside tested method");
			}

			// try delete file
			try
			{
				await _file.DeleteAsync();
			}
			catch
			{
				Assert.Fail("DeleteAsync exception - error in tested method");
			}

			// check if method works
			var _fileAfter = await _folder.TryGetItemAsync("test-deletingfile.txt");
			Assert.IsNull(_fileAfter, "file is not deleted - tested method fails");
		}

		[TestMethod]
		[PlatformCondition(ConditionMode.Exclude, RuntimeTestPlatforms.WinAppSDK)]
		public async Task When_OpenRead()
		{
			var path = GetRandomFilePath();
			var file = await (await GetFile(path)).OpenReadAsync();
			var direct = File.Open(path, FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.ReadWrite);

			await StreamTestHelper.Test(writeTo: direct, readOn: file);

			try
			{
				await StreamTestHelper.WriteData(file);
				Assert.Fail("should have failed");
			}
			catch (NotSupportedException)
			{
			}
		}

		[TestMethod]
		[PlatformCondition(ConditionMode.Exclude, RuntimeTestPlatforms.WinAppSDK)]
		public async Task When_Open_Read()
		{
			var path = GetRandomFilePath();
			var file = await (await GetFile(path)).OpenAsync(FileAccessMode.Read);
			var direct = File.Open(path, FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.ReadWrite);

			await StreamTestHelper.Test(writeTo: direct, readOn: file);

			try
			{
				await StreamTestHelper.WriteData(file);
				Assert.Fail("should have failed");
			}
			catch (NotSupportedException)
			{
			}
		}

		[TestMethod]
		[PlatformCondition(ConditionMode.Exclude, RuntimeTestPlatforms.WinAppSDK)]
		public async Task When_Open_ReadWrite()
		{
			var path = GetRandomFilePath();
			var file = await (await GetFile(path)).OpenAsync(FileAccessMode.ReadWrite);
			var direct = File.Open(path, FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.ReadWrite);

			await StreamTestHelper.Test(writeTo: direct, readOn: file);
			await StreamTestHelper.Test(writeTo: file, readOn: direct);
		}

		[TestMethod]
		[PlatformCondition(ConditionMode.Exclude, RuntimeTestPlatforms.WinAppSDK)]
		public async Task When_Open_Read_AndGetInputStream()
		{
			var path = GetRandomFilePath();
			var file = (await (await GetFile(path)).OpenAsync(FileAccessMode.Read)).GetInputStreamAt(0);
			var direct = File.Open(path, FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.ReadWrite);

			await StreamTestHelper.Test(writeTo: direct, readOn: file);
		}

		[TestMethod]
		[PlatformCondition(ConditionMode.Exclude, RuntimeTestPlatforms.WinAppSDK)]
		public async Task When_Open_Read_AndGetOutputStream()
		{
			var path = GetRandomFilePath();
			var storageFile = await GetFile(path);
			var stream = await storageFile.OpenAsync(FileAccessMode.Read);
			Assert.Throws<NotSupportedException>(() => stream.GetOutputStreamAt(0));
		}

		[TestMethod]
		[PlatformCondition(ConditionMode.Exclude, RuntimeTestPlatforms.WinAppSDK)]
		public async Task When_Open_ReadWrite_AndGetInputStream()
		{
			var path = GetRandomFilePath();
			var file = (await (await GetFile(path)).OpenAsync(FileAccessMode.ReadWrite)).GetInputStreamAt(0);
			var direct = File.Open(path, FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.ReadWrite);

			await StreamTestHelper.Test(writeTo: direct, readOn: file);
		}

		[TestMethod]
		[PlatformCondition(ConditionMode.Exclude, RuntimeTestPlatforms.WinAppSDK)]
		public async Task When_Open_ReadWrite_AndGetOutputStream()
		{
			var path = GetRandomFilePath();
			var file = (await (await GetFile(path)).OpenAsync(FileAccessMode.ReadWrite)).GetOutputStreamAt(0);
			var direct = File.Open(path, FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.ReadWrite);

			await StreamTestHelper.Test(writeTo: file, readOn: direct);
		}

		[TestMethod]
		[PlatformCondition(ConditionMode.Exclude, RuntimeTestPlatforms.WinAppSDK)]
		public async Task When_CloneStream_Then_PositionAreNotShared()
		{
			var path = GetRandomFilePath();

			await StreamTestHelper.WriteData(File.Open(path, FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.ReadWrite));

			var file1 = await (await GetFile(path)).OpenAsync(FileAccessMode.ReadWrite);
			var file2 = file1.CloneStream();

			file1.Seek(5);

			Assert.AreNotEqual(file1.Position, file2.Position);
		}

		[TestMethod]
		[GitHubWorkItem("https://github.com/unoplatform/uno/issues/27226")]
		[PlatformCondition(ConditionMode.Exclude, RuntimeTestPlatforms.WinAppSDK | RuntimeTestPlatforms.Win32 | RuntimeTestPlatforms.Islands)]
		public async Task When_FileDeleted_Then_ReopensFailWithoutRecreatingFile()
		{
			var path = Path.GetTempFileName();
			try
			{
				var file = await StorageFile.GetFileFromPathAsync(path);
				using var stream = await file.OpenAsync(FileAccessMode.ReadWrite);
				File.Delete(path);

				Assert.ThrowsExactly<FileNotFoundException>(() => stream.CloneStream().Dispose());
				Assert.ThrowsExactly<FileNotFoundException>(() => stream.GetInputStreamAt(0).Dispose());
				Assert.ThrowsExactly<FileNotFoundException>(() => stream.GetOutputStreamAt(0).Dispose());
				Assert.IsFalse(File.Exists(path));
			}
			finally
			{
				File.Delete(path);
			}
		}

		[TestMethod]
		[GitHubWorkItem("https://github.com/unoplatform/uno/issues/25866")]
		public async Task When_CloneStream_Then_ContentType_Is_Kept()
		{
			var file = await StorageFile.GetFileFromApplicationUriAsync(new Uri("ms-appx:///Assets/ingredient3.png"));
			using var stream = await file.OpenReadAsync();
			Assert.AreEqual("image/png", stream.ContentType);

			using var clone = stream.CloneStream();

			Assert.AreEqual("image/png", Assert.IsInstanceOfType<IRandomAccessStreamWithContentType>(clone).ContentType);
		}

		[TestMethod]
		public async Task When_CreateFile_GenerateUnique_Not_Exists()
		{
			var path = "";
			try
			{
				path = GetRandomFolderPath();
				var folder = await StorageFolder.GetFolderFromPathAsync(path);

				// Create some other file
				await folder.CreateFileAsync("something.txt");

				var createdFile = await folder.CreateFileAsync("test.txt", CreationCollisionOption.GenerateUniqueName);

				// No suffix should be generated
				Assert.AreEqual("test.txt", createdFile.Name);
			}
			finally
			{
				Directory.Delete(path, true);
			}
		}

		[TestMethod]
		public async Task When_CreateFile_GenerateUnique_Exists()
		{
			var path = "";
			try
			{
				path = GetRandomFolderPath();
				var folder = await StorageFolder.GetFolderFromPathAsync(path);

				await folder.CreateFileAsync("test.txt");

				var createdFile = await folder.CreateFileAsync("test.txt", CreationCollisionOption.GenerateUniqueName);

				Assert.AreEqual("test (2).txt", createdFile.Name);
			}
			finally
			{
				Directory.Delete(path, true);
			}
		}

		[TestMethod]
		public async Task When_CreateFile_GenerateUnique_Exists_No_Extension()
		{
			var path = "";
			try
			{
				path = GetRandomFolderPath();
				var folder = await StorageFolder.GetFolderFromPathAsync(path);

				await folder.CreateFileAsync("test");

				var createdFile = await folder.CreateFileAsync("test", CreationCollisionOption.GenerateUniqueName);

				Assert.AreEqual("test (2)", createdFile.Name);
			}
			finally
			{
				Directory.Delete(path, true);
			}
		}

		[TestMethod]
		public async Task When_CreateFile_GenerateUnique_Exists_Increments()
		{
			var path = "";
			try
			{
				path = GetRandomFolderPath();
				var folder = await StorageFolder.GetFolderFromPathAsync(path);

				await folder.CreateFileAsync("test.txt");

				await folder.CreateFileAsync("test.txt", CreationCollisionOption.GenerateUniqueName);
				var createdFile = await folder.CreateFileAsync("test.txt", CreationCollisionOption.GenerateUniqueName);

				Assert.AreEqual("test (3).txt", createdFile.Name);
			}
			finally
			{
				Directory.Delete(path, true);
			}
		}

		[TestMethod]
		public async Task When_CreateFile_GenerateUnique_Multiple()
		{
			var path = "";
			try
			{
				path = GetRandomFolderPath();
				var folder = await StorageFolder.GetFolderFromPathAsync(path);

				await folder.CreateFileAsync("test.txt");

				for (int i = 2; i < 20; i++)
				{
					await folder.CreateFileAsync($"test ({i}).txt");
				}

				var createdFile = await folder.CreateFileAsync("test.txt", CreationCollisionOption.GenerateUniqueName);

				Assert.AreEqual("test (20).txt", createdFile.Name);
			}
			finally
			{
				Directory.Delete(path, true);
			}
		}

		[TestMethod]
		public async Task When_CreateFile_GenerateUnique_Multiple_With_Gap()
		{
			var path = "";
			try
			{
				path = GetRandomFolderPath();
				var folder = await StorageFolder.GetFolderFromPathAsync(path);

				await folder.CreateFileAsync("test.txt");

				for (int i = 2; i < 20; i++)
				{
					await folder.CreateFileAsync($"test ({i}).txt");
				}

				var gapFile = await folder.GetFileAsync("test (14).txt");
				await gapFile.DeleteAsync();

				var createdFile = await folder.CreateFileAsync("test.txt", CreationCollisionOption.GenerateUniqueName);

				Assert.AreEqual("test (14).txt", createdFile.Name);
			}
			finally
			{
				Directory.Delete(path, true);
			}
		}

		[TestMethod]
		public async Task When_CreateFile_GenerateUnique_Exists_Folder()
		{
			var path = "";
			try
			{
				path = GetRandomFolderPath();
				var folder = await StorageFolder.GetFolderFromPathAsync(path);

				await folder.CreateFileAsync("test.txt");
				await folder.CreateFolderAsync("test (2).txt");

				var createdFile = await folder.CreateFileAsync("test.txt", CreationCollisionOption.GenerateUniqueName);

				Assert.AreEqual("test (3).txt", createdFile.Name);
			}
			finally
			{
				Directory.Delete(path, true);
			}
		}

		[TestMethod]
		public async Task When_Open_By_Encoded_URI_With_Space()
		{
			var uri = new Uri($"ms-appx:///Assets/Asset With Spaces.svg");

			try
			{
				var file = await (await StorageFile.GetFileFromApplicationUriAsync(uri)).OpenReadAsync();
				Assert.IsNotNull(file);
			}
			catch (Exception ex)
			{
				Assert.Fail("URI was not decoded " + ex.Message);
			}
		}

		[TestMethod]
		[PlatformCondition(ConditionMode.Exclude, RuntimeTestPlatforms.WinAppSDK)]
		public async Task When_Open_Multiple_Reads_Single_Write()
		{
			var uri = new Uri($"ms-appx:///Assets/Asset With Spaces.svg");
			var file = await StorageFile.GetFileFromApplicationUriAsync(uri);
			_ = await file.OpenStreamForReadAsync();
			_ = await file.OpenStreamForReadAsync();
			_ = await file.OpenStreamForWriteAsync();
			_ = await file.OpenStreamForReadAsync();
		}

		[TestMethod]
		public async Task When_Project_Transitive_Asset()
		{
			var uri = new Uri($"ms-appx:///Uno.UI.RuntimeTests/Assets/TransientAsset01.txt");

			try
			{
				var file = await StorageFile.GetFileFromApplicationUriAsync(uri);
				Assert.AreEqual("My Transient Asset 01", (await FileIO.ReadLinesAsync(file))[0]);
				Assert.IsNotNull(file);
			}
			catch (Exception ex)
			{
				Assert.Fail("Transitive asset could not be found: " + ex);
			}
		}

		[TestMethod]
		public async Task When_GetFileFromApplicationUriAsync_Is_Passed_AppData()
		{
			var file1 = await StorageFile.GetFileFromApplicationUriAsync(new Uri("ms-appx:///Assets/ingredient3.png"));
			await file1.CopyAsync(ApplicationData.Current.LocalFolder, "ingredient3.png", NameCollisionOption.ReplaceExisting);

			var file2 = await StorageFile.GetFileFromApplicationUriAsync(new Uri("ms-appdata:///local/ingredient3.png"));
			var bytes1 = (await file1.OpenStreamForReadAsync()).ReadAllBytes();
			var bytes2 = (await file2.OpenStreamForReadAsync()).ReadAllBytes();
			Assert.IsTrue(bytes1.SequenceEqual(bytes2));
		}

		[TestMethod]
		[DataRow("ms-appx:///Uno.UI.RuntimeTests/Assets/Fonts/uno-fluentui-assets-runtimetest01.ttf", "uno-fluentui-assets-runtimetest01.ttf")]
		[DataRow("ms-appx:///Assets/Asset With Spaces.svg", "Asset With Spaces.svg")]
		[DataRow("ms-appx:///Assets/0_leading_number_asset.png", "0_leading_number_asset.png")]
		public async Task When_Package_File_Name_Is_Encoded_In_Android_Package(string uri, string expectedName)
		{
			var file = await StorageFile.GetFileFromApplicationUriAsync(new Uri(uri));

			Assert.AreEqual(expectedName, file.Name);
#if HAS_UNO
			// WinUI's DisplayName is the shell's display name, which may keep the extension.
			Assert.AreEqual(Path.GetFileNameWithoutExtension(expectedName), file.DisplayName);
#endif
			Assert.AreEqual(Path.GetExtension(expectedName), file.FileType);
			Assert.AreEqual(expectedName, Path.GetFileName(file.Path));

			byte[] content;
			using (var stream = await file.OpenStreamForReadAsync())
			{
				content = stream.ReadAllBytes();
			}

			Assert.IsTrue(content.Length > 0, "The package file has no content.");

			var folder = await ApplicationData.Current.LocalFolder.CreateFolderAsync(Guid.NewGuid().ToString());
			try
			{
				var copy = await file.CopyAsync(folder);
				Assert.AreEqual(expectedName, copy.Name);

				using var copyStream = await (await folder.GetFileAsync(expectedName)).OpenStreamForReadAsync();
				CollectionAssert.AreEqual(content, copyStream.ReadAllBytes());
			}
			finally
			{
				await folder.DeleteAsync();
			}
		}

		[TestMethod]
		[PlatformCondition(ConditionMode.Exclude, RuntimeTestPlatforms.WinAppSDK)]
		public async Task When_GetFileFromPath_With_Spaces_OpenAsync_Returns_Content()
		{
			var folder = ApplicationData.Current.LocalFolder;
			var fileName = "test file with spaces.txt";
			var expectedContent = "hello world";

			var file = await folder.CreateFileAsync(fileName, CreationCollisionOption.ReplaceExisting);
			await FileIO.WriteTextAsync(file, expectedContent);

			try
			{
				// Simulate the portal URI → path conversion that X11 pickers perform.
				// The xdg-desktop-portal returns file:// URIs where spaces are %20-encoded.
				var fileUri = new Uri(file.Path);
				Assert.IsTrue(fileUri.AbsoluteUri.Contains("%20"), "URI should contain percent-encoded spaces");

				// Uri.LocalPath decodes %20 → space; Uri.AbsolutePath does not.
				var decodedPath = fileUri.LocalPath;
				Assert.IsFalse(decodedPath.Contains("%20"), "LocalPath should decode percent-encoded characters");

				var storageFile = await StorageFile.GetFileFromPathAsync(decodedPath);
				using var stream = await storageFile.OpenStreamForReadAsync();
				Assert.IsTrue(stream.Length > 0, "Stream from file with spaces in path should not be empty");

				using var reader = new StreamReader(stream);
				var content = await reader.ReadToEndAsync();
				Assert.AreEqual(expectedContent, content);
			}
			finally
			{
				await file.DeleteAsync();
			}
		}

		private string GetRandomFilePath()
			=> Path.Combine(ApplicationData.Current.LocalFolder.Path, $"{Guid.NewGuid()}.txt");

		private string GetRandomFolderPath()
		{
			var path = Path.Combine(ApplicationData.Current.LocalFolder.Path, Guid.NewGuid().ToString());
			Directory.CreateDirectory(path);
			return path;
		}

		public async Task<StorageFile> GetFile(string filePath)
			=> await StorageFile.GetFileFromPathAsync(filePath);
	}
}
