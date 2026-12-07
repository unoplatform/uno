#if HAS_UNO
#nullable enable

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Runtime.CompilerServices;
using System.Threading.Tasks;
using Windows.Foundation;
using Windows.Storage;
using Windows.Storage.Pickers;
using Windows.Storage.Provider;

namespace Uno.UI.RuntimeTests.Tests.Windows_Storage.Pickers;

// These cover the iOS save picker's default mode, used when no extension is registered: the export sheet moves an empty file to the place
// the user picks, at pick time. The sheet itself needs a user, so the tests end it as the user would: they move the file to a folder of
// their own, as the picker does when the user saves there, or cancel it. [GitHubWorkItem] is on each test: it only applies to methods.
[TestClass]
[PlatformCondition(ConditionMode.Include, RuntimeTestPlatforms.SkiaIOS)]
public class Given_FileSavePicker_PickDestination
{
	private static readonly TimeSpan _sheetTimeout = TimeSpan.FromSeconds(30);

	private IosFileSavePickerMode _mode;
	private string _destination = string.Empty;

	[TestInitialize]
	public void Initialize()
	{
		_mode = WinRTFeatureConfiguration.Storage.Pickers.IosFileSavePickerMode;
		WinRTFeatureConfiguration.Storage.Pickers.IosFileSavePickerMode = IosFileSavePickerMode.PickDestination;

		_destination = Path.Combine(ApplicationData.Current.LocalFolder.Path, "SavePickerTests", Guid.NewGuid().ToString("N"));
		Directory.CreateDirectory(_destination);
	}

	[TestCleanup]
	public void Cleanup()
	{
		WinRTFeatureConfiguration.Storage.Pickers.IosFileSavePickerMode = _mode;
		Directory.Delete(_destination, recursive: true);
	}

	[TestMethod]
	[GitHubWorkItem("https://github.com/unoplatform/uno/issues/25667")]
	public void When_Nothing_Is_Configured_Then_The_Mode_Is_PickDestination()
		=> Assert.AreEqual(IosFileSavePickerMode.PickDestination, _mode);

	[TestMethod]
	[RunsOnUIThread]
	[GitHubWorkItem("https://github.com/unoplatform/uno/issues/25667")]
	public async Task When_Picked_Then_The_Empty_File_At_The_Picked_Place_Can_Be_Written_And_Saved_Again()
	{
		var scopes = StorageFile.SavePickerScopesHeld;
		var askedFor = StorageFile.ExportSheetsAskedFor;
		var (file, placeholder) = await PickAsync("Report", "Report.txt");

		try
		{
			Assert.AreEqual(askedFor + 1, StorageFile.ExportSheetsAskedFor);
			Assert.AreEqual(Path.Combine(_destination, "Report.txt"), file.Path);
			Assert.AreEqual("Report.txt", file.Name);
			Assert.AreEqual("iossecurityscoped", file.Provider.Id);
			Assert.AreEqual(0, new FileInfo(file.Path).Length);
			Assert.IsFalse(Directory.Exists(Path.GetDirectoryName(placeholder)), "The placeholder's folder is left.");
			Assert.AreEqual(scopes + 1, StorageFile.SavePickerScopesHeld);

			await FileIO.WriteTextAsync(file, "Through the stream");
			Assert.AreEqual("Through the stream", File.ReadAllText(file.Path));

			File.WriteAllText(file.Path, "Through the path");
			Assert.AreEqual("Through the path", await FileIO.ReadTextAsync(file));
			Assert.AreEqual(FileUpdateStatus.Complete, await CachedFileManager.CompleteUpdatesAsync(file));

			// Saving again writes the same file.
			await FileIO.WriteTextAsync(file, "Saved again");
			Assert.AreEqual(FileUpdateStatus.Complete, await CachedFileManager.CompleteUpdatesAsync(file));
			Assert.AreEqual("Saved again", File.ReadAllText(Path.Combine(_destination, "Report.txt")));
		}
		finally
		{
			await file.DeleteAsync();
		}

		Assert.IsFalse(File.Exists(file.Path));
		Assert.AreEqual(scopes, StorageFile.SavePickerScopesHeld);
	}

	[TestMethod]
	[RunsOnUIThread]
	[GitHubWorkItem("https://github.com/unoplatform/uno/issues/25667")]
	public async Task When_The_Sheet_Is_Cancelled_Then_Null_Is_Returned_And_Nothing_Is_Left()
	{
		var movedWithoutFile = StorageFile.SavePickerMovesWithoutFile;
		var scopes = StorageFile.SavePickerScopesHeld;
		var pick = StartPick("Report");
		var placeholder = await WaitUntilShownAsync();

		await StorageFile.FinishExportSheet(FileUpdateStatus.Incomplete).WaitAsync(_sheetTimeout);

		Assert.IsNull(await AsTask(pick).WaitAsync(_sheetTimeout));
		Assert.IsFalse(Directory.Exists(Path.GetDirectoryName(placeholder)), "The placeholder's folder is left.");
		Assert.IsEmpty(Directory.GetFileSystemEntries(_destination));
		Assert.AreEqual(scopes, StorageFile.SavePickerScopesHeld);
		Assert.AreEqual(movedWithoutFile, StorageFile.SavePickerMovesWithoutFile, "A real cancel was reported as a move.");
		await WaitUntilIdleAsync();
	}

	// The picker can report a cancel although it moved the file, as the iOS 26.0 simulator did after Replace.
	[TestMethod]
	[RunsOnUIThread]
	[GitHubWorkItem("https://github.com/unoplatform/uno/issues/25667")]
	public async Task When_The_Picker_Reports_A_Cancel_After_Moving_Then_Null_Is_Returned_With_A_Warning()
	{
		var movedWithoutFile = StorageFile.SavePickerMovesWithoutFile;
		var pick = StartPick("Report");
		await WaitUntilShownAsync();

		await StorageFile.FinishExportSheet(FileUpdateStatus.Incomplete, Path.Combine(_destination, "Report.txt")).WaitAsync(_sheetTimeout);

		Assert.IsNull(await AsTask(pick).WaitAsync(_sheetTimeout));
		Assert.AreEqual(movedWithoutFile + 1, StorageFile.SavePickerMovesWithoutFile);
		Assert.IsTrue(File.Exists(Path.Combine(_destination, "Report.txt")));
		await WaitUntilIdleAsync();
	}

	// The picker is gone without a delegate call after it moved the file: the pick waits for the delegate.
	[TestMethod]
	[RunsOnUIThread]
	[GitHubWorkItem("https://github.com/unoplatform/uno/issues/25667")]
	public async Task When_The_Delegate_Is_Late_After_A_Move_Then_The_Pick_Waits_For_It()
	{
		var destination = Path.Combine(_destination, "Report.txt");
		var pick = StartPick("Report");
		await WaitUntilShownAsync();

		StorageFile? file = null;

		try
		{
			await StorageFile.DismissExportSheetThroughPresenter(destination).WaitAsync(_sheetTimeout);
			await WaitUntilAsync(() => StorageFile.IsExportSheetWaitingForLateMove, "The pick didn't wait for the late delegate.");
			StorageFile.FinishLateExportSheetMove(destination);

			file = await AsTask(pick).WaitAsync(_sheetTimeout);
			Assert.IsNotNull(file);
			Assert.AreEqual(destination, file.Path);
		}
		finally
		{
			// Ends a pick left waiting for the delegate, so that the next test's sheet isn't held behind it.
			if (pick.Status == AsyncStatus.Started)
			{
				pick.Cancel();
			}

			if (file is not null)
			{
				await file.DeleteAsync();
			}

			await WaitUntilIdleAsync();
		}
	}

	[TestMethod]
	[RunsOnUIThread]
	[GitHubWorkItem("https://github.com/unoplatform/uno/issues/25667")]
	public async Task When_The_Delegate_Never_Comes_After_A_Move_Then_Null_Is_Returned_With_A_Warning()
	{
		var movedWithoutFile = StorageFile.SavePickerMovesWithoutFile;
		var lateMoveTime = StorageFile.SavePickerLateMoveTime;
		StorageFile.SavePickerLateMoveTime = TimeSpan.FromSeconds(2);

		try
		{
			var pick = StartPick("Report");
			await WaitUntilShownAsync();

			await StorageFile.DismissExportSheetThroughPresenter(Path.Combine(_destination, "Report.txt")).WaitAsync(_sheetTimeout);
			await WaitUntilAsync(() => StorageFile.IsExportSheetWaitingForLateMove, "The pick didn't wait for the late delegate.");

			Assert.IsNull(await AsTask(pick).WaitAsync(_sheetTimeout));
			Assert.AreEqual(movedWithoutFile + 1, StorageFile.SavePickerMovesWithoutFile);
		}
		finally
		{
			StorageFile.SavePickerLateMoveTime = lateMoveTime;
			await WaitUntilIdleAsync();
		}
	}

	[TestMethod]
	[RunsOnUIThread]
	[GitHubWorkItem("https://github.com/unoplatform/uno/issues/25667")]
	public async Task When_The_Pick_Is_Cancelled_While_Waiting_For_A_Late_Delegate_Then_It_Ends_With_A_Warning()
	{
		var movedWithoutFile = StorageFile.SavePickerMovesWithoutFile;
		var pick = StartPick("Report");
		await WaitUntilShownAsync();

		await StorageFile.DismissExportSheetThroughPresenter(Path.Combine(_destination, "Report.txt")).WaitAsync(_sheetTimeout);
		await WaitUntilAsync(() => StorageFile.IsExportSheetWaitingForLateMove, "The pick didn't wait for the late delegate.");
		pick.Cancel();

		await Assert.ThrowsAsync<OperationCanceledException>(async () => await AsTask(pick).WaitAsync(_sheetTimeout));
		Assert.AreEqual(movedWithoutFile + 1, StorageFile.SavePickerMovesWithoutFile);
		await WaitUntilIdleAsync();
	}

	// A file provider can hold a file's coordination, such as while it is offline.
	[TestMethod]
	[RunsOnUIThread]
	[GitHubWorkItem("https://github.com/unoplatform/uno/issues/25667")]
	public async Task When_The_Coordination_Waits_Then_Completing_Can_Be_Cancelled()
	{
		var (file, _) = await PickAsync("Report", "Report.txt");
		var release = await StorageFile.HoldFileCoordination(file.Path);
		IAsyncOperation<FileUpdateStatus>? completion = null;

		try
		{
			completion = CachedFileManager.CompleteUpdatesAsync(file);
			Assert.AreEqual(AsyncStatus.Started, completion.Status);

			completion.Cancel();

			await Assert.ThrowsAsync<OperationCanceledException>(async () => await AsTask(completion).WaitAsync(_sheetTimeout));
		}
		finally
		{
			release();
			await file.DeleteAsync();
		}
	}

	[TestMethod]
	[RunsOnUIThread]
	[GitHubWorkItem("https://github.com/unoplatform/uno/issues/25667")]
	public async Task When_The_Pick_Is_Cancelled_Then_The_Sheet_Closes_And_Nothing_Is_Left()
	{
		var pick = StartPick("Report");
		var placeholder = await WaitUntilShownAsync();

		pick.Cancel();

		await Assert.ThrowsAsync<OperationCanceledException>(async () => await pick);
		await WaitUntilIdleAsync();
		Assert.IsFalse(Directory.Exists(Path.GetDirectoryName(placeholder)), "The placeholder's folder is left.");
	}

	// Replace: the user picks the place of a file the app already holds. Both files hold access until each is deleted, even when the
	// delete fails because the other one deleted the file.
	[TestMethod]
	[RunsOnUIThread]
	[GitHubWorkItem("https://github.com/unoplatform/uno/issues/25667")]
	public async Task When_A_Held_File_Is_Replaced_Then_Both_Hold_Their_Access_Until_Deleted()
	{
		var scopes = StorageFile.SavePickerScopesHeld;
		var (first, _) = await PickAsync("Report", "Report.txt");
		StorageFile? second = null;

		try
		{
			await FileIO.WriteTextAsync(first, "Old");
			(second, _) = await PickAsync("Report", "Report.txt");

			Assert.AreEqual(first.Path, second.Path);
			Assert.AreEqual(0, new FileInfo(second.Path).Length);
			Assert.AreEqual(scopes + 2, StorageFile.SavePickerScopesHeld);

			await FileIO.WriteTextAsync(second, "New");
			Assert.AreEqual("New", File.ReadAllText(first.Path));

			await second.DeleteAsync();
			Assert.AreEqual(scopes + 1, StorageFile.SavePickerScopesHeld);
		}
		finally
		{
			await Assert.ThrowsAsync<UnauthorizedAccessException>(async () => await first.DeleteAsync());
		}

		Assert.AreEqual(scopes, StorageFile.SavePickerScopesHeld);
	}

	// Keep Both: the picker saves under another name, and the file returned is the one it saved.
	[TestMethod]
	[RunsOnUIThread]
	[GitHubWorkItem("https://github.com/unoplatform/uno/issues/25667")]
	public async Task When_Both_Are_Kept_Then_The_File_Has_The_Name_The_Picker_Gave()
	{
		var (first, _) = await PickAsync("Report", "Report.txt");
		StorageFile? second = null;

		try
		{
			await FileIO.WriteTextAsync(first, "First");
			(second, _) = await PickAsync("Report", "Report 2.txt");

			Assert.AreEqual("Report 2.txt", second.Name);
			Assert.AreEqual(Path.Combine(_destination, "Report 2.txt"), second.Path);

			await FileIO.WriteTextAsync(second, "Second");
			Assert.AreEqual("First", File.ReadAllText(first.Path));
			Assert.AreEqual("Second", File.ReadAllText(second.Path));
		}
		finally
		{
			await first.DeleteAsync();

			if (second is not null)
			{
				await second.DeleteAsync();
			}
		}
	}

	[TestMethod]
	[RunsOnUIThread]
	[GitHubWorkItem("https://github.com/unoplatform/uno/issues/25667")]
	public async Task When_The_File_Is_Collected_Then_Its_Access_Is_Released()
	{
		var scopes = StorageFile.SavePickerScopesHeld;
		var (file, path) = await PickAndForgetAsync();

		Assert.AreEqual(scopes + 1, StorageFile.SavePickerScopesHeld);

		// Collected away from this stack, which the GC may scan conservatively.
		for (var i = 0; i < 10 && file.IsAlive; i++)
		{
			await Task.Run(() =>
			{
				GC.Collect();
				GC.WaitForPendingFinalizers();
			});
		}

		Assert.IsFalse(file.IsAlive, "The file wasn't collected.");
		Assert.AreEqual(scopes, StorageFile.SavePickerScopesHeld);
		Assert.IsTrue(File.Exists(path), "Collecting the file deleted it.");
	}

	[TestMethod]
	[RunsOnUIThread]
	[GitHubWorkItem("https://github.com/unoplatform/uno/issues/25667")]
	public async Task When_The_File_Was_Deleted_Elsewhere_Then_Completing_Fails()
	{
		var scopes = StorageFile.SavePickerScopesHeld;
		var (file, _) = await PickAsync("Report", "Report.txt");

		File.Delete(file.Path);

		Assert.AreEqual(FileUpdateStatus.Failed, await CachedFileManager.CompleteUpdatesAsync(file));
		await Assert.ThrowsAsync<UnauthorizedAccessException>(async () => await file.DeleteAsync());
		Assert.AreEqual(scopes, StorageFile.SavePickerScopesHeld);
	}

	[TestMethod]
	[RunsOnUIThread]
	[GitHubWorkItem("https://github.com/unoplatform/uno/issues/25667")]
	[DataRow(".txt/../../existing.txt")]
	[DataRow(".t:xt")]
	public async Task When_A_Choice_Extension_Is_Unsafe_Then_The_Placeholder_Skips_It(string unsafeExtension)
	{
		var picker = new FileSavePicker { SuggestedFileName = "Report" };
		picker.FileTypeChoices.Add("Unsafe", new List<string> { unsafeExtension });
		picker.FileTypeChoices.Add("Plain Text", new List<string> { ".txt" });

		var pick = picker.PickSaveFileAsync();
		var placeholder = await WaitUntilShownAsync();

		try
		{
			Assert.AreEqual("Report.txt", Path.GetFileName(placeholder));
			Assert.AreEqual(Path.Combine(Path.GetTempPath(), "Uno.FileSavePicker"), Path.GetDirectoryName(Path.GetDirectoryName(placeholder)));
		}
		finally
		{
			pick.Cancel();
			await WaitUntilIdleAsync();
		}
	}

	// The other picker appears only once its service runs, seconds after it is asked for, and UIKit drops the sheet asked for meanwhile. The
	// pick fails, and a later pick shows its sheet.
	[TestMethod]
	[RunsOnUIThread]
	[GitHubWorkItem("https://github.com/unoplatform/uno/issues/25667")]
	public async Task When_Another_Picker_Is_Still_Appearing_Then_The_Pick_Fails_And_A_Later_One_Is_Shown()
	{
		var dismissOther = StorageFile.PresentOtherSheet(documentPicker: true);
		var isOtherShown = true;
		IAsyncOperation<StorageFile?>? later = null;

		try
		{
			var dropped = StartPick("Report");

			await Assert.ThrowsAsync<InvalidOperationException>(async () => await AsTask(dropped).WaitAsync(_sheetTimeout));
			await WaitUntilIdleAsync();
			var stagingRoot = Path.Combine(Path.GetTempPath(), "Uno.FileSavePicker");
			Assert.IsFalse(Directory.Exists(stagingRoot) && Directory.GetFileSystemEntries(stagingRoot).Length > 0, "A placeholder is left.");

			isOtherShown = false;
			await dismissOther().WaitAsync(_sheetTimeout);

			later = StartPick("Report");
			await WaitUntilShownAsync();
		}
		finally
		{
			try
			{
				if (isOtherShown)
				{
					await dismissOther().WaitAsync(_sheetTimeout);
				}
			}
			finally
			{
				later?.Cancel();
				await WaitUntilIdleAsync();
			}
		}
	}

	// In a method of its own, so that nothing on the test's stack holds the file.
	[MethodImpl(MethodImplOptions.NoInlining)]
	private async Task<(WeakReference File, string Path)> PickAndForgetAsync()
	{
		var (file, _) = await PickAsync("Report", "Report.txt");
		return (new WeakReference(file), file.Path);
	}

	private IAsyncOperation<StorageFile?> StartPick(string suggestedFileName)
	{
		var picker = new FileSavePicker { SuggestedFileName = suggestedFileName };
		picker.FileTypeChoices.Add("Plain Text", new List<string> { ".txt" });

		return picker.PickSaveFileAsync();
	}

	// Saves under destinationName in the test's folder, as the picker does when the user saves there.
	private async Task<(StorageFile File, string Placeholder)> PickAsync(string suggestedFileName, string destinationName)
	{
		var pick = StartPick(suggestedFileName);
		var placeholder = await WaitUntilShownAsync();
		Assert.AreEqual(true, StorageFile.IsExportSheetMoving, "The sheet doesn't move the file to the picked place.");

		await StorageFile.FinishExportSheet(FileUpdateStatus.Complete, Path.Combine(_destination, destinationName)).WaitAsync(_sheetTimeout);

		var file = await AsTask(pick).WaitAsync(_sheetTimeout);
		Assert.IsNotNull(file);
		await WaitUntilIdleAsync();

		return (file, placeholder);
	}

	/// <returns>The path of the placeholder the shown sheet saves.</returns>
	private static async Task<string> WaitUntilShownAsync()
	{
		await WaitUntilAsync(() => StorageFile.IsExportSheetShown, $"The export sheet didn't appear within {_sheetTimeout.TotalSeconds:0} s.");

		return StorageFile.ExportSheetPath ?? throw new InvalidOperationException("The shown sheet has no path.");
	}

	private static async Task WaitUntilAsync(Func<bool> condition, string timeoutMessage)
	{
		var waited = Stopwatch.StartNew();

		while (!condition())
		{
			if (waited.Elapsed > _sheetTimeout)
			{
				Assert.Fail(timeoutMessage);
			}

			await Task.Delay(100);
		}
	}

	private static async Task WaitUntilIdleAsync()
	{
		var idle = StorageFile.ExportSheetsIdle;

		if (await Task.WhenAny(idle, Task.Delay(_sheetTimeout)) != idle)
		{
			Assert.Fail($"An export sheet wasn't gone within {_sheetTimeout.TotalSeconds:0} s.");
		}
	}

	private static async Task<T> AsTask<T>(IAsyncOperation<T> operation) => await operation;
}
#endif
