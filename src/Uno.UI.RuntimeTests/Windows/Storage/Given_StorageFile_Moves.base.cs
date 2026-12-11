#nullable enable

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices.WindowsRuntime;
using System.Threading.Tasks;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Windows.Storage;

namespace Uno.UI.RuntimeTests.Tests.Windows_Storage
{
	/// <summary>
	/// Copies, renames and moves, run on each kind of file by the classes deriving from this one. The expected results are those of
	/// Windows (WinRT's Windows.Storage on NTFS).
	/// </summary>
	public abstract class Given_StorageFile_Moves_Base
	{
		private const string Composed = "Rapport été.txt";
		private const string Decomposed = "Rapport été.txt";

		private readonly List<StorageFolder> _folders = new();

		/// <summary>Creates an empty folder of the kind under test.</summary>
		protected abstract Task<StorageFolder> CreateFolderAsync();

		protected virtual Task DeleteFolderAsync(StorageFolder folder) => folder.DeleteAsync().AsTask();

		/// <summary>Whether the kind renames a file to another spelling of its own name, such as another case, as Windows does.</summary>
		protected virtual bool RenamesToAnotherSpelling => false;

		/// <summary>Whether the kind's folders are folders of the disk the tests run on, whose <see cref="StorageFolder.Path"/> System.IO can use.</summary>
		protected virtual bool IsOnDisk => RenamesToAnotherSpelling;

		/// <summary>False for a kind whose <see cref="StorageFile.IsEqual"/> isn't implemented.</summary>
		protected virtual bool SupportsIsEqual => true;

		protected async Task RunAsync(Func<StorageFolder, StorageFolder, Task> test)
		{
			try
			{
				_folders.Add(await CreateFolderAsync());
				_folders.Add(await CreateFolderAsync());
				await test(_folders[0], _folders[1]);
			}
			finally
			{
				foreach (var folder in _folders)
				{
					await DeleteFolderAsync(folder);
				}

				_folders.Clear();
			}
		}

		[TestMethod]
		[GitHubWorkItem("https://github.com/unoplatform/uno/issues/27348")]
		[DataRow("abc", "0123456789", DisplayName = "Shorter source")]
		[DataRow("0123456789", "abc", DisplayName = "Longer source")]
		[DataRow("", "0123456789", DisplayName = "Empty source")]
		[DataRow("abc", "", DisplayName = "Empty target")]
		public Task When_CopyAndReplace_Then_The_Target_Holds_Exactly_The_Source(string source, string target) => RunAsync(async (folder, _) =>
		{
			var sourceFile = await CreateFileAsync(folder, "source.txt", source);
			var targetFile = await CreateFileAsync(folder, "target.txt", target);

			await sourceFile.CopyAndReplaceAsync(targetFile);

			await AssertContentAsync(folder, "target.txt", source);
			await AssertContentAsync(folder, "source.txt", source);
		});

		[TestMethod]
		[GitHubWorkItem("https://github.com/unoplatform/uno/issues/27348")]
		[DataRow(true, DisplayName = "From a local file")]
		[DataRow(false, DisplayName = "To a local file")]
		public Task When_Copied_And_Moved_Over_A_Longer_Local_File_Or_From_One(bool fromLocal) => RunAsync(async (folder, _) =>
		{
			var local = await ApplicationData.Current.LocalFolder.CreateFolderAsync("uno-moves-" + Guid.NewGuid().ToString("N"));
			try
			{
				var (sourceFolder, targetFolder) = fromLocal ? (local, folder) : (folder, local);
				var source = await CreateFileAsync(sourceFolder, "a.txt", "abc");
				var target = await CreateFileAsync(targetFolder, "t.txt", "0123456789");

				await source.CopyAndReplaceAsync(target);

				await AssertContentAsync(targetFolder, "t.txt", "abc");
				await FileIO.WriteTextAsync(target, "0123456789");

				await source.MoveAndReplaceAsync(target);

				await AssertNamesAsync(sourceFolder);
				await AssertNamesAsync(targetFolder, "t.txt");
				await AssertRefersToAsync(source, targetFolder, "t.txt", "abc");
			}
			finally
			{
				await local.DeleteAsync();
			}
		});

		[TestMethod]
		public Task When_CopyAndReplace_Onto_Itself_Then_It_Is_Refused_And_Kept() => RunAsync(async (folder, _) =>
		{
			var file = await CreateFileAsync(folder, "a.txt", "abc");
			var same = await folder.GetFileAsync("a.txt");

			await AssertCannotReplaceItselfAsync(() => file.CopyAndReplaceAsync(same).AsTask());

			await AssertContentAsync(folder, "a.txt", "abc");
		});

		[TestMethod]
		public Task When_Copied_Onto_Itself_With_ReplaceExisting_Then_It_Is_Refused_And_Kept() => RunAsync(async (folder, _) =>
		{
			var file = await CreateFileAsync(folder, "a.txt", "abc");

			await AssertCannotReplaceItselfAsync(() => file.CopyAsync(folder, "a.txt", NameCollisionOption.ReplaceExisting).AsTask());

			await AssertContentAsync(folder, "a.txt", "abc");
			await AssertNamesAsync(folder, "a.txt");
		});

		[TestMethod]
		[GitHubWorkItem("https://github.com/unoplatform/uno/issues/27344")]
		public Task When_Renamed_Then_The_File_Has_The_New_Name() => RunAsync(async (folder, _) =>
		{
			var file = await CreateFileAsync(folder, "a.txt", "abc");

			await file.RenameAsync("b.txt");

			await AssertNamesAsync(folder, "b.txt");
			await AssertContentAsync(folder, "b.txt", "abc");
			await AssertRefersToAsync(file, folder, "b.txt", "abc");
		});

		[TestMethod]
		[GitHubWorkItem("https://github.com/unoplatform/uno/issues/27344")]
		public Task When_Renamed_An_Empty_File_Then_The_File_Has_The_New_Name() => RunAsync(async (folder, _) =>
		{
			var file = await folder.CreateFileAsync("a.txt");

			await file.RenameAsync("b.txt");

			await AssertNamesAsync(folder, "b.txt");
			await AssertContentAsync(folder, "b.txt", "");
			Assert.AreEqual("b.txt", file.Name);
		});

		[TestMethod]
		[GitHubWorkItem("https://github.com/unoplatform/uno/issues/27344")]
		[DataRow(NameCollisionOption.FailIfExists)]
		[DataRow(NameCollisionOption.GenerateUniqueName)]
		[DataRow(NameCollisionOption.ReplaceExisting)]
		public Task When_Renamed_Onto_An_Existing_Name(NameCollisionOption option) => RunAsync(async (folder, _) =>
		{
			var file = await CreateFileAsync(folder, "a.txt", "abc");
			await CreateFileAsync(folder, "b.txt", "other");

			switch (option)
			{
				case NameCollisionOption.FailIfExists:
					await AssertAlreadyExistsAsync(() => file.RenameAsync("b.txt", option).AsTask());
					await AssertNamesAsync(folder, "a.txt", "b.txt");
					await AssertContentAsync(folder, "a.txt", "abc");
					await AssertContentAsync(folder, "b.txt", "other");
					Assert.AreEqual("a.txt", file.Name);
					break;

				case NameCollisionOption.GenerateUniqueName:
					await file.RenameAsync("b.txt", option);
					await AssertNamesAsync(folder, "b (2).txt", "b.txt");
					await AssertContentAsync(folder, "b (2).txt", "abc");
					await AssertContentAsync(folder, "b.txt", "other");
					await AssertRefersToAsync(file, folder, "b (2).txt", "abc");
					break;

				case NameCollisionOption.ReplaceExisting:
					await file.RenameAsync("b.txt", option);
					await AssertNamesAsync(folder, "b.txt");
					await AssertContentAsync(folder, "b.txt", "abc");
					await AssertRefersToAsync(file, folder, "b.txt", "abc");
					break;
			}
		});

		[TestMethod]
		[DataRow(NameCollisionOption.FailIfExists)]
		[DataRow(NameCollisionOption.GenerateUniqueName)]
		[DataRow(NameCollisionOption.ReplaceExisting)]
		public Task When_Renamed_To_Its_Own_Name_Then_It_Is_Kept(NameCollisionOption option) => RunAsync(async (folder, _) =>
		{
			var file = await CreateFileAsync(folder, "a.txt", "abc");

			// As on Windows: left as it is with GenerateUniqueName, refused otherwise.
			switch (option)
			{
				case NameCollisionOption.FailIfExists:
					await AssertAlreadyExistsAsync(() => file.RenameAsync("a.txt", option).AsTask());
					break;
				case NameCollisionOption.ReplaceExisting:
					await AssertCannotReplaceItselfAsync(() => file.RenameAsync("a.txt", option).AsTask());
					break;
				default:
					await file.RenameAsync("a.txt", option);
					break;
			}

			await AssertNamesAsync(folder, "a.txt");
			await AssertContentAsync(folder, "a.txt", "abc");
			Assert.AreEqual("a.txt", file.Name);
		});

		[TestMethod]
		[GitHubWorkItem("https://github.com/unoplatform/uno/issues/27344")]
		[DataRow(NameCollisionOption.FailIfExists)]
		[DataRow(NameCollisionOption.GenerateUniqueName)]
		[DataRow(NameCollisionOption.ReplaceExisting)]
		public Task When_Renamed_To_Its_Own_Name_In_Another_Case(NameCollisionOption option) => RunAsync(async (folder, _) =>
		{
			var file = await CreateFileAsync(folder, "a.txt", "abc");

			// Whether the kind's lookup, and the disk under it, take "A.txt" for "a.txt". Only a kind on a real disk can be asked about
			// the disk: the iOS simulator looks names up case-sensitively, as iOS does, on a case-insensitive disk.
			var lookupInsensitive = await folder.TryGetItemAsync("A.txt") is not null;
			var diskInsensitive = IsOnDisk ? IsSameName(folder.Path, "a.txt", "A.txt") : lookupInsensitive;

			// As on Windows, where names are case-insensitive: refused with FailIfExists, renamed otherwise. A kind that can't rename a file
			// to another spelling of its name refuses the other options too.
			if (lookupInsensitive && diskInsensitive && (option == NameCollisionOption.FailIfExists || !RenamesToAnotherSpelling))
			{
				await (option == NameCollisionOption.FailIfExists
					? AssertAlreadyExistsAsync(() => file.RenameAsync("A.txt", option).AsTask())
					: AssertCannotReplaceItselfAsync(() => file.RenameAsync("A.txt", option).AsTask()));
				await AssertNamesAsync(folder, "a.txt");
				Assert.AreEqual("a.txt", file.Name);
				return;
			}

			// The simulator only: the lookup misses the file that the disk then finds, so the rename either goes ahead or is refused by the disk.
			if (lookupInsensitive != diskInsensitive && (option == NameCollisionOption.FailIfExists || !RenamesToAnotherSpelling))
			{
				try
				{
					await file.RenameAsync("A.txt", option);
				}
				catch (Exception e) when (e is UnauthorizedAccessException or IOException)
				{
					await AssertNamesAsync(folder, "a.txt");
					Assert.AreEqual("a.txt", file.Name);
					return;
				}
			}
			else
			{
				await file.RenameAsync("A.txt", option);
			}

			await AssertNamesAsync(folder, "A.txt");
			await AssertRefersToAsync(file, folder, "A.txt", "abc");
		});

		[TestMethod]
		[DataRow("")]
		[DataRow(".")]
		[DataRow("..")]
		[DataRow("sub/b.txt")]
		[DataRow("../b.txt")]
		[DataRow("b\0.txt")]
		public Task When_Renamed_Moved_Or_Copied_To_A_Name_That_Isnt_One_Then_It_Is_Refused(string name) => RunAsync(async (folder, other) =>
		{
			var file = await CreateFileAsync(folder, "a.txt", "abc");

			// As on Windows: a name with a folder separator fails with "invalid name" (0x8007007B) there, the others as invalid arguments.
			var windowsHResult = name.Contains('/') ? unchecked((int)0x8007007B) : unchecked((int)0x80070057);
			await AssertInvalidNameAsync(() => file.RenameAsync(name).AsTask(), windowsHResult);
			await AssertInvalidNameAsync(() => file.MoveAsync(other, name).AsTask(), windowsHResult);
			await AssertInvalidNameAsync(() => file.CopyAsync(other, name).AsTask(), windowsHResult);

			await AssertNamesAsync(folder, "a.txt");
			await AssertNamesAsync(other);
			await AssertRefersToAsync(file, folder, "a.txt", "abc");
		});

		[TestMethod]
		[GitHubWorkItem("https://github.com/unoplatform/uno/issues/27344")]
		public Task When_Renamed_To_An_Accented_Name_Then_The_File_Has_That_Name() => RunAsync(async (folder, _) =>
		{
			var file = await CreateFileAsync(folder, "a.txt", "abc");

			await file.RenameAsync(Composed);

			// iOS reports names decomposed, so either form is the name.
			var listed = (await folder.GetFilesAsync()).Single();
			Assert.IsTrue(listed.Name is Composed or Decomposed, listed.Name);
			Assert.IsTrue(file.Name is Composed or Decomposed, file.Name);
			Assert.AreEqual("abc", await FileIO.ReadTextAsync(listed));
			Assert.AreEqual("abc", await FileIO.ReadTextAsync(file));
		});

		[TestMethod]
		[GitHubWorkItem("https://github.com/unoplatform/uno/issues/27344")]
		public Task When_Moved_To_Another_Folder_Then_The_File_Is_There() => RunAsync(async (folder, other) =>
		{
			var file = await CreateFileAsync(folder, "a.txt", "abc");

			await file.MoveAsync(other);

			await AssertNamesAsync(folder);
			await AssertNamesAsync(other, "a.txt");
			await AssertRefersToAsync(file, other, "a.txt", "abc");
		});

		[TestMethod]
		[GitHubWorkItem("https://github.com/unoplatform/uno/issues/27344")]
		public Task When_Moved_To_Another_Folder_With_A_New_Name_Then_The_File_Is_There() => RunAsync(async (folder, other) =>
		{
			var file = await CreateFileAsync(folder, "a.txt", "abc");

			await file.MoveAsync(other, "n.txt");

			await AssertNamesAsync(folder);
			await AssertNamesAsync(other, "n.txt");
			await AssertRefersToAsync(file, other, "n.txt", "abc");
		});

		[TestMethod]
		[GitHubWorkItem("https://github.com/unoplatform/uno/issues/27344")]
		public Task When_Moved_A_Large_File_Then_Its_Content_Is_Kept() => RunAsync(async (folder, other) =>
		{
			var content = Enumerable.Range(0, 3 * 1024 * 1024 + 17).Select(i => (byte)(i * 31 % 251)).ToArray();
			var file = await folder.CreateFileAsync("large.bin");
			await FileIO.WriteBytesAsync(file, content);

			await file.MoveAsync(other);

			var moved = await other.GetFileAsync("large.bin");
			CollectionAssert.AreEqual(content, (await FileIO.ReadBufferAsync(moved)).ToArray());
			await AssertNamesAsync(folder);
		});

		[TestMethod]
		[GitHubWorkItem("https://github.com/unoplatform/uno/issues/27344")]
		public Task When_MoveAndReplace_Onto_A_Longer_File_Then_It_Holds_Exactly_The_Source() => RunAsync(async (folder, other) =>
		{
			var file = await CreateFileAsync(folder, "a.txt", "abc");
			var target = await CreateFileAsync(other, "t.txt", "0123456789");

			await file.MoveAndReplaceAsync(target);

			await AssertNamesAsync(folder);
			await AssertNamesAsync(other, "t.txt");
			await AssertContentAsync(other, "t.txt", "abc");
			await AssertRefersToAsync(file, other, "t.txt", "abc");
		});

		[TestMethod]
		public Task When_MoveAndReplace_Onto_Itself_Then_It_Is_Refused_And_Kept() => RunAsync(async (folder, _) =>
		{
			var file = await CreateFileAsync(folder, "a.txt", "abc");
			var same = await folder.GetFileAsync("a.txt");

			await AssertCannotReplaceItselfAsync(() => file.MoveAndReplaceAsync(same).AsTask());

			await AssertNamesAsync(folder, "a.txt");
			await AssertContentAsync(folder, "a.txt", "abc");
		});

		protected static async Task<StorageFile> CreateFileAsync(StorageFolder folder, string name, string content)
		{
			var file = await folder.CreateFileAsync(name);
			if (content.Length > 0)
			{
				await FileIO.WriteTextAsync(file, content);
			}

			return file;
		}

		protected static async Task AssertContentAsync(StorageFolder folder, string name, string expected)
			=> Assert.AreEqual(expected, await FileIO.ReadTextAsync(await folder.GetFileAsync(name)), name);

		protected static async Task AssertNamesAsync(StorageFolder folder, params string[] expected)
			=> CollectionAssert.AreEqual(
				expected,
				(await folder.GetFilesAsync()).Select(f => f.Name).OrderBy(n => n, StringComparer.Ordinal).ToArray(),
				string.Join(", ", (await folder.GetFilesAsync()).Select(f => f.Name)));

		/// <summary>Whether the file system takes <paramref name="otherName"/> for the existing <paramref name="name"/>, as asked of it rather than of System.IO.</summary>
		protected static bool IsSameName(string folderPath, string name, string otherName)
		{
			var otherPath = Path.Combine(folderPath, otherName);
			try
			{
				new FileStream(otherPath, FileMode.CreateNew).Dispose();
			}
			catch (IOException)
			{
				return true;
			}

			File.Delete(otherPath);
			return false;
		}

		// Uno throws the .NET type named here; WinRT throws by HRESULT, as a plain exception for some.
		protected static async Task AssertThrowsAsync<TException>(Func<Task> action, int windowsHResult)
			where TException : Exception
		{
#if HAS_UNO
			await Assert.ThrowsExactlyAsync<TException>(action);
#else
			var error = await Assert.ThrowsAsync<Exception>(action);
			Assert.AreEqual(windowsHResult, error.HResult, error.ToString());
#endif
		}

		protected static Task AssertAlreadyExistsAsync(Func<Task> action)
			=> AssertThrowsAsync<UnauthorizedAccessException>(action, unchecked((int)0x800700B7));

		protected static Task AssertCannotReplaceItselfAsync(Func<Task> action)
			=> AssertThrowsAsync<IOException>(action, unchecked((int)0x80270003));

		protected static Task AssertInvalidNameAsync(Func<Task> action, int windowsHResult = unchecked((int)0x80070057))
			=> AssertThrowsAsync<ArgumentException>(action, windowsHResult);

		/// <summary>The file object now refers to the file at its new place, as a lookup of that place does.</summary>
		protected async Task AssertRefersToAsync(StorageFile file, StorageFolder folder, string name, string content)
		{
			Assert.AreEqual(name, file.Name);
			Assert.AreEqual(name, Path.GetFileName(file.Path));
			Assert.AreEqual(content, await FileIO.ReadTextAsync(file));

			var parent = await file.GetParentAsync();
			Assert.IsNotNull(parent);
			Assert.AreEqual(folder.Path, parent.Path);

			if (SupportsIsEqual)
			{
				Assert.IsTrue(file.IsEqual(await folder.GetFileAsync(name)));
			}

			await file.DeleteAsync();
			Assert.IsNull(await folder.TryGetItemAsync(name));
		}
	}
}
