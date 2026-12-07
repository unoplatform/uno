#nullable enable

using System;
using System.Threading.Tasks;

namespace Windows.Storage
{
	partial class StorageFile
	{
		// For the runtime tests of the iOS save picker's export sheet. The runtime tests are compiled against the reference assembly and run on
		// every platform, so these exist everywhere.
#if __IOS__
		internal static Task ExportSheetsIdle => ExportSheet.Idle;

		internal static int ExportSheetsAskedFor => ExportSheet.AskedFor;

		internal static int ExportSheetsPresented => ExportSheet.Presented;

		internal static bool IsExportSheetShown => ExportSheet.IsShown;

		internal static Func<Task> PresentOtherSheet(bool documentPicker) => ExportSheet.PresentOther(documentPicker);

		internal static Task DismissExportSheetThroughPresenter(string? movedTo = null) => ExportSheet.DismissShownThroughPresenter(movedTo);

		internal static bool? IsExportSheetMoving => ExportSheet.ShownMoves;

		internal static bool IsExportSheetWaitingForLateMove => ExportSheet.IsWaitingForLateMove;

		internal static int SavePickerMovesWithoutFile => ExportSheet.MovedWithoutUrl;

		internal static TimeSpan SavePickerLateMoveTime
		{
			get => ExportSheet.LateMoveDelegateTime;
			set => ExportSheet.LateMoveDelegateTime = value;
		}

		internal static void FinishLateExportSheetMove(string destinationPath) => ExportSheet.FinishLateMove(destinationPath);

		// Starts a coordinated write of the file that lasts until the returned action is called, as a file provider that holds a file does.
		internal static async Task<Action> HoldFileCoordination(string path)
		{
			var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
			var release = new global::System.Threading.ManualResetEventSlim();
			var coordinator = new global::Foundation.NSFileCoordinator();
			var intent = global::Foundation.NSFileAccessIntent.CreateWritingIntent(
				global::Foundation.NSUrl.FromFilename(path), (global::Foundation.NSFileCoordinatorWritingOptions)0);

			coordinator.CoordinateAccess([intent], new global::Foundation.NSOperationQueue(), _ =>
			{
				entered.TrySetResult();
				release.Wait();
			});

			await entered.Task;
			return release.Set;
		}

		internal static Task FinishExportSheet(global::Windows.Storage.Provider.FileUpdateStatus status, string? destinationPath = null)
			=> ExportSheet.FinishShown(status, destinationPath);

		internal static string? ExportSheetPath => ExportSheet.ShownPath;

		internal static int SavePickerScopesHeld => HeldSaveScopes;

		internal static int CleanUpSavePickerFolder() => CleanUpExportPickerFolder();
#else
		internal static Task ExportSheetsIdle => Task.CompletedTask;

		internal static int ExportSheetsAskedFor => 0;

		internal static int ExportSheetsPresented => 0;

		internal static bool IsExportSheetShown => false;

		internal static Func<Task> PresentOtherSheet(bool documentPicker) => throw new PlatformNotSupportedException();

		internal static Task DismissExportSheetThroughPresenter(string? movedTo = null) => throw new PlatformNotSupportedException();

		internal static bool? IsExportSheetMoving => null;

		internal static bool IsExportSheetWaitingForLateMove => false;

		internal static int SavePickerMovesWithoutFile => 0;

		internal static TimeSpan SavePickerLateMoveTime { get; set; }

		internal static void FinishLateExportSheetMove(string destinationPath) => throw new PlatformNotSupportedException();

		internal static Task<Action> HoldFileCoordination(string path) => throw new PlatformNotSupportedException();

		internal static Task FinishExportSheet(global::Windows.Storage.Provider.FileUpdateStatus status, string? destinationPath = null)
			=> throw new PlatformNotSupportedException();

		internal static string? ExportSheetPath => null;

		internal static int SavePickerScopesHeld => 0;

		internal static int CleanUpSavePickerFolder() => throw new PlatformNotSupportedException();
#endif
	}
}
