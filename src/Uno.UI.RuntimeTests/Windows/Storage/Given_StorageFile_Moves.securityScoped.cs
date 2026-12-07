#if __UNO__
#nullable enable

using System;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Windows.Storage;

namespace Uno.UI.RuntimeTests.Tests.Windows_Storage
{
	// Files and folders as the iOS pickers return them.
	[TestClass]
	[PlatformCondition(ConditionMode.Include, RuntimeTestPlatforms.SkiaIOS)]
	public class Given_StorageFile_Moves_SecurityScoped : Given_StorageFile_Moves_Base
	{
		private static readonly DateTime _longAgo = new(2001, 2, 3, 4, 5, 6, DateTimeKind.Utc);

		protected override Task<StorageFolder> CreateFolderAsync()
		{
			var path = Path.Combine(Path.GetTempPath(), "uno-moves-" + Guid.NewGuid().ToString("N"));
			Directory.CreateDirectory(path);
			return Task.FromResult(StorageFolder.GetSecurityScopedFolderForTests(path));
		}

		protected override Task DeleteFolderAsync(StorageFolder folder)
		{
			Directory.Delete(folder.Path, recursive: true);
			return Task.CompletedTask;
		}

		protected override bool RenamesToAnotherSpelling => true;

		[TestMethod]
		[GitHubWorkItem("https://github.com/unoplatform/uno/issues/27344")]
		public Task When_Renamed_Or_Moved_Within_Its_Picked_Folder_Then_It_Is_The_Same_File() => RunAsync(async (folder, _) =>
		{
			var file = await CreateFileAsync(folder, "a.txt", "abc");
			var sub = await folder.CreateFolderAsync("sub");
			File.SetLastWriteTimeUtc(file.Path, _longAgo);

			// A copy would be written now: renamed in place, the file keeps its dates.
			await file.RenameAsync("b.txt");
			Assert.AreEqual(_longAgo, File.GetLastWriteTimeUtc(file.Path));

			await file.MoveAsync(sub, "c.txt");
			Assert.AreEqual(_longAgo, File.GetLastWriteTimeUtc(file.Path));
			await AssertRefersToAsync(file, sub, "c.txt", "abc");
		});

		[TestMethod]
		[GitHubWorkItem("https://github.com/unoplatform/uno/issues/27344")]
		public Task When_Moved_Into_Another_Picked_Folder_Then_It_Is_Copied_Then_Deleted() => RunAsync(async (folder, other) =>
		{
			var file = await CreateFileAsync(folder, "a.txt", "abc");
			File.SetLastWriteTimeUtc(file.Path, _longAgo);

			// Another picked folder may belong to another provider: the file goes through the shared path, as a new file there.
			await file.MoveAsync(other, "c.txt");

			Assert.AreNotEqual(_longAgo, File.GetLastWriteTimeUtc(file.Path));
			await AssertNamesAsync(folder);
			await AssertRefersToAsync(file, other, "c.txt", "abc");
		});

		[TestMethod]
		[GitHubWorkItem("https://github.com/unoplatform/uno/issues/27344")]
		public Task When_The_Folder_Refuses_The_Rename_Then_The_File_Is_Kept() => RunAsync(async (folder, _) =>
		{
			var file = await CreateFileAsync(folder, "a.txt", "abc");

			// The system refuses the rename itself, then the copy the shared path falls back on: the app gets the copy's error.
#pragma warning disable CA1416 // The class runs on iOS only.
			var directory = new DirectoryInfo(folder.Path);
			var mode = directory.UnixFileMode;
			directory.UnixFileMode = UnixFileMode.UserRead | UnixFileMode.UserExecute;
			try
			{
				await Assert.ThrowsExactlyAsync<UnauthorizedAccessException>(() => file.RenameAsync("b.txt").AsTask());
			}
			finally
			{
				directory.UnixFileMode = mode;
			}
#pragma warning restore CA1416

			await AssertNamesAsync(folder, "a.txt");
			await AssertRefersToAsync(file, folder, "a.txt", "abc");
		});

		[TestMethod]
		[GitHubWorkItem("https://github.com/unoplatform/uno/issues/27344")]
		public Task When_Renamed_While_Open_Then_The_Stream_Still_Reads() => RunAsync(async (folder, _) =>
		{
			var file = await CreateFileAsync(folder, "a.txt", "abc");

			using (var stream = await file.OpenStreamForReadAsync())
			{
				await file.RenameAsync("b.txt");

				Assert.AreEqual("abc", await new StreamReader(stream).ReadToEndAsync());
			}

			await AssertNamesAsync(folder, "b.txt");
			await AssertRefersToAsync(file, folder, "b.txt", "abc");
		});

		[TestMethod]
		[GitHubWorkItem("https://github.com/unoplatform/uno/issues/27344")]
		[DataRow(NameCollisionOption.FailIfExists)]
		[DataRow(NameCollisionOption.GenerateUniqueName)]
		[DataRow(NameCollisionOption.ReplaceExisting)]
		public Task When_Renamed_Composed_Onto_A_Decomposed_Name(NameCollisionOption option) => RunAsync(async (folder, _) =>
		{
			var file = await CreateFileAsync(folder, "a.txt", "abc");
			File.WriteAllText(Path.Combine(folder.Path, "é.txt"), "other");
			var sameName = IsSameName(folder.Path, "é.txt", "é.txt");

			if (!sameName)
			{
				await file.RenameAsync("é.txt", option);
				Assert.AreEqual(2, (await folder.GetFilesAsync()).Count);
				return;
			}

			// One name to the file system, so a collision, handled as any other.
			switch (option)
			{
				case NameCollisionOption.FailIfExists:
					await AssertAlreadyExistsAsync(() => file.RenameAsync("é.txt", option).AsTask());
					Assert.AreEqual(2, (await folder.GetFilesAsync()).Count);
					await AssertContentAsync(folder, "a.txt", "abc");
					Assert.AreEqual("other", File.ReadAllText(Path.Combine(folder.Path, "é.txt")));
					break;

				case NameCollisionOption.GenerateUniqueName:
					await file.RenameAsync("é.txt", option);
					Assert.AreEqual(2, (await folder.GetFilesAsync()).Count);
					Assert.IsTrue(file.Name is "é (2).txt" or "é (2).txt", file.Name);
					Assert.AreEqual("abc", await FileIO.ReadTextAsync(file));
					Assert.AreEqual("other", File.ReadAllText(Path.Combine(folder.Path, "é.txt")));
					break;

				case NameCollisionOption.ReplaceExisting:
					await file.RenameAsync("é.txt", option);
					Assert.AreEqual(1, (await folder.GetFilesAsync()).Count);
					Assert.AreEqual("abc", File.ReadAllText(Path.Combine(folder.Path, "é.txt")));
					break;
			}
		});

		[TestMethod]
		[GitHubWorkItem("https://github.com/unoplatform/uno/issues/27344")]
		public Task When_Renamed_To_An_Accented_Name_Then_It_Reports_The_Name_As_iOS_Does() => RunAsync(async (folder, _) =>
		{
			const string composed = "é.txt";
			var file = await CreateFileAsync(folder, "a.txt", "abc");

			await file.RenameAsync(composed);

			// iOS reports the name of the new URL decomposed (é), as for any picked item.
			Assert.AreEqual(composed.Normalize(), file.Name.Normalize());
			Assert.AreEqual(file.Name, Path.GetFileName(file.Path));
			Assert.AreEqual("abc", await FileIO.ReadTextAsync(file));
			var listed = (await folder.GetFilesAsync()).Single();
			Assert.AreEqual(composed.Normalize(), listed.Name.Normalize());
			Assert.IsTrue(file.IsEqual(listed));
		});

		[TestMethod]
		[GitHubWorkItem("https://github.com/unoplatform/uno/issues/27344")]
		public Task When_A_File_Picked_Alone_Is_Renamed_Then_It_Is_Refused_And_Kept() => RunAsync(async (folder, _) =>
		{
			var path = Path.Combine(folder.Path, "a.txt");
			File.WriteAllText(path, "abc");
			var picked = StorageFile.GetSecurityScopedFileForTests(path);

			// Without the folder, the app has no access to the place of the new name.
			await Assert.ThrowsExactlyAsync<InvalidOperationException>(() => picked.RenameAsync("b.txt").AsTask());

			await AssertNamesAsync(folder, "a.txt");
			Assert.AreEqual("a.txt", picked.Name);
			Assert.AreEqual("abc", await FileIO.ReadTextAsync(picked));
		});

		[TestMethod]
		[GitHubWorkItem("https://github.com/unoplatform/uno/issues/27344")]
		public Task When_Moved_Into_The_Apps_Folder_Then_It_Is_A_Local_File() => RunAsync(async (folder, _) =>
		{
			var file = await CreateFileAsync(folder, "a.txt", "abc");
			var local = await ApplicationData.Current.TemporaryFolder.CreateFolderAsync("uno-moves-" + Guid.NewGuid().ToString("N"));
			try
			{
				await file.MoveAsync(local);

				await AssertNamesAsync(folder);
				Assert.AreEqual(local.Provider.Id, file.Provider.Id);
				Assert.AreEqual(Path.Combine(local.Path, "a.txt"), file.Path);
				Assert.AreEqual("abc", await FileIO.ReadTextAsync(file));
				Assert.IsTrue(file.IsEqual(await local.GetFileAsync("a.txt")));
			}
			finally
			{
				await local.DeleteAsync();
			}
		});
	}
}
#endif
