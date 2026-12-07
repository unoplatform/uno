#if __UNO__
#nullable enable

using System;
using System.IO;
using System.Threading.Tasks;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Windows.Storage;

namespace Uno.UI.RuntimeTests.Tests.Windows_Storage
{
	// Files reached only through streams, as from the pickers: this runs the code they share on every platform, failures included.
	[TestClass]
	public class Given_StorageFile_Moves_StreamOnly : Given_StorageFile_Moves_Base
	{
		protected override bool IsOnDisk => true;

		protected override Task<StorageFolder> CreateFolderAsync()
		{
			var path = Path.Combine(Path.GetTempPath(), "uno-moves-" + Guid.NewGuid().ToString("N"));
			Directory.CreateDirectory(path);
			return Task.FromResult(StreamOnlyFolder.Get(path));
		}

		protected override Task DeleteFolderAsync(StorageFolder folder)
		{
			StreamOnlyFile.FailingReads.Clear();
			StreamOnlyFile.FailingDeletes.Clear();
			Directory.Delete(folder.Path, recursive: true);
			return Task.CompletedTask;
		}

		[TestMethod]
		[GitHubWorkItem("https://github.com/unoplatform/uno/issues/27344")]
		public Task When_Copy_Fails_Part_Way_Then_No_Copy_Is_Left() => RunAsync(async (folder, _) =>
		{
			var file = await CreateFileAsync(folder, "a.txt", "0123456789");
			StreamOnlyFile.FailingReads[file.Path] = 3;

			await Assert.ThrowsExactlyAsync<InjectedFailureException>(() => file.CopyAsync(folder, "copy.txt").AsTask());

			await AssertNamesAsync(folder, "a.txt");
		});

		[TestMethod]
		[GitHubWorkItem("https://github.com/unoplatform/uno/issues/27348")]
		public Task When_CopyAndReplace_Cannot_Read_The_Source_Then_The_Target_Is_Unchanged() => RunAsync(async (folder, _) =>
		{
			var file = await CreateFileAsync(folder, "a.txt", "abc");
			var target = await CreateFileAsync(folder, "t.txt", "0123456789");
			StreamOnlyFile.FailingReads[file.Path] = 0;

			await Assert.ThrowsExactlyAsync<InjectedFailureException>(() => file.CopyAndReplaceAsync(target).AsTask());

			StreamOnlyFile.FailingReads.Clear();
			await AssertContentAsync(folder, "t.txt", "0123456789");
		});

		[TestMethod]
		[GitHubWorkItem("https://github.com/unoplatform/uno/issues/27348")]
		public Task When_Copied_Over_An_Existing_File_And_The_Source_Cannot_Be_Read_Then_The_Target_Is_Unchanged() => RunAsync(async (folder, other) =>
		{
			var file = await CreateFileAsync(folder, "a.txt", "abc");
			await CreateFileAsync(other, "a.txt", "0123456789");
			StreamOnlyFile.FailingReads[file.Path] = 0;

			await Assert.ThrowsExactlyAsync<InjectedFailureException>(() => file.CopyAsync(other, "a.txt", NameCollisionOption.ReplaceExisting).AsTask());
			await Assert.ThrowsExactlyAsync<InjectedFailureException>(() => file.MoveAsync(other, "a.txt", NameCollisionOption.ReplaceExisting).AsTask());

			StreamOnlyFile.FailingReads.Clear();
			await AssertContentAsync(other, "a.txt", "0123456789");
			await AssertContentAsync(folder, "a.txt", "abc");
		});

		[TestMethod]
		[GitHubWorkItem("https://github.com/unoplatform/uno/issues/27344")]
		public Task When_Move_Fails_Part_Way_Then_The_File_Stays_And_No_Destination_Is_Left() => RunAsync(async (folder, other) =>
		{
			var file = await CreateFileAsync(folder, "a.txt", "0123456789");
			StreamOnlyFile.FailingReads[file.Path] = 3;

			await Assert.ThrowsExactlyAsync<InjectedFailureException>(() => file.MoveAsync(other).AsTask());
			await Assert.ThrowsExactlyAsync<InjectedFailureException>(() => file.RenameAsync("b.txt").AsTask());

			StreamOnlyFile.FailingReads.Clear();
			await AssertNamesAsync(folder, "a.txt");
			await AssertNamesAsync(other);
			await AssertContentAsync(folder, "a.txt", "0123456789");
			Assert.AreEqual("a.txt", file.Name);
		});

		[TestMethod]
		[GitHubWorkItem("https://github.com/unoplatform/uno/issues/27344")]
		public Task When_Move_Cannot_Delete_The_File_Then_It_Stays_And_No_Copy_Is_Left() => RunAsync(async (folder, other) =>
		{
			var file = await CreateFileAsync(folder, "a.txt", "abc");
			StreamOnlyFile.FailingDeletes.Add(file.Path);

			await Assert.ThrowsExactlyAsync<InjectedFailureException>(() => file.MoveAsync(other).AsTask());

			await AssertNamesAsync(folder, "a.txt");
			await AssertNamesAsync(other);
			Assert.AreEqual("a.txt", file.Name);
			Assert.AreEqual(Path.Combine(folder.Path, "a.txt"), file.Path);
		});
	}
}
#endif
