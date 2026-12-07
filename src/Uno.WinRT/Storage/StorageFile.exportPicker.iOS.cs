#nullable enable

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Foundation;
using UIKit;
using UniformTypeIdentifiers;
using Uno.Foundation.Logging;
using Uno.Helpers.Theming;
using Uno.Storage.Internal;
using Uno.UI.Dispatching;
using Windows.ApplicationModel.Core;
using Windows.Storage.Provider;
using IOPath = System.IO.Path;

namespace Windows.Storage;

partial class StorageFile
{
	// Staged files and the placeholders of picked files are in folders of their own, so that files with the same name don't clash. Whatever
	// an earlier run left there (staged files that weren't saved or deleted, or a crash) is deleted before the first file of this run.
	private static readonly Lazy<string> _exportPickerFolder = new(() =>
	{
		var folder = GetExportPickerRoot();
		CleanUpExportPickerFolder(folder);
		return folder;
	});

	// The export sheet of a staged file marks its folder with this, so the clean-up can tell a file that was never passed to
	// CachedFileManager.CompleteUpdatesAsync. Saved names can't start with a dot, so it can't be a staged file.
	private const string ExportPresentedMarker = ".presented";

	private static string GetExportPickerRoot() => IOPath.Combine(IOPath.GetTempPath(), "Uno.FileSavePicker");

	/// <summary>
	/// Deletes the save picker's folder, after warning about each staged file that has content but was never passed to
	/// <see cref="CachedFileManager.CompleteUpdatesAsync"/>, so never saved.
	/// </summary>
	/// <returns>How many files it warned about.</returns>
	internal static int CleanUpExportPickerFolder(string? folder = null)
	{
		folder ??= GetExportPickerRoot();
		var unsaved = 0;

		try
		{
			if (Directory.Exists(folder))
			{
				foreach (var stagingFolder in Directory.EnumerateDirectories(folder))
				{
					if (File.Exists(IOPath.Combine(stagingFolder, ExportPresentedMarker)))
					{
						continue;
					}

					foreach (var file in new DirectoryInfo(stagingFolder).EnumerateFiles().Where(file => file.Length > 0))
					{
						unsaved++;

						if (typeof(ExportPickerStorageFile).Log().IsEnabled(LogLevel.Warning))
						{
							typeof(ExportPickerStorageFile).Log().LogWarning(
								$"{file.Name}, a file from FileSavePicker, was written but never passed to CachedFileManager.CompleteUpdatesAsync, " +
								"so it was never saved. It is deleted now.");
						}
					}
				}
			}
		}
		catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
		{
			// The warning only helps; the folder is still deleted.
		}

		ExportPickerStorageFile.TryDeleteFolder(folder);
		return unsaved;
	}

	/// <summary>
	/// Creates an empty file in a new folder of the temporary directory, which <see cref="CachedFileManager.CompleteUpdatesAsync"/> saves
	/// with the system's export sheet.
	/// </summary>
	internal static StorageFile CreateForExportPicker(string fileName)
	{
		var (path, folder) = CreateExportPickerFile(fileName);
		return new StorageFile(new ExportPickerStorageFile(path, folder));
	}

	/// <summary>
	/// Shows the export sheet on an empty file named <paramref name="fileName"/>, which it moves to the place the user picks.
	/// </summary>
	/// <returns>The file at the picked place, or <see langword="null"/> when the user cancelled.</returns>
	internal static async Task<StorageFile?> PickExportDestinationAsync(string fileName, CancellationToken ct)
	{
		var (path, folder) = CreateExportPickerFile(fileName);

		try
		{
			var (status, url) = await ExportSheet.PresentAsync(path, move: true, ct);

			return status == FileUpdateStatus.Complete && url is not null ? new StorageFile(new PickedDestinationFile(url)) : null;
		}
		finally
		{
			// The placeholder is gone after a pick, and is deleted with its folder after anything else.
			ExportPickerStorageFile.TryDeleteFolder(folder);
		}
	}

	private static (string Path, string Folder) CreateExportPickerFile(string fileName)
	{
		var folder = IOPath.Combine(_exportPickerFolder.Value, Guid.NewGuid().ToString("N"));
		var path = IOPath.Combine(folder, fileName);

		// The picker cleans the name up, so this only makes sure that nothing else can put the file outside its folder.
		if (!string.Equals(IOPath.GetDirectoryName(IOPath.GetFullPath(path)), IOPath.GetFullPath(folder), StringComparison.Ordinal))
		{
			throw new ArgumentException($"'{fileName}' isn't a plain file name.", nameof(fileName));
		}

		Directory.CreateDirectory(folder);

		try
		{
			File.Create(path).Dispose();
		}
		catch
		{
			ExportPickerStorageFile.TryDeleteFolder(folder);
			throw;
		}

		return (path, folder);
	}

	/// <summary>
	/// Completes the updates of a file from the save picker: presents the export sheet for a staged file, and tells the file provider that a
	/// picked file changed. Returns <see langword="null"/> for any other file.
	/// </summary>
	internal Task<FileUpdateStatus>? CompleteSavePickerUpdatesAsync(CancellationToken ct)
		=> Implementation switch
		{
			ExportPickerStorageFile staged => staged.ExportAsync(ct),
			PickedDestinationFile picked => picked.SyncAsync(ct),
			_ => null,
		};

	/// <summary>
	/// The file the save picker returns when no extension is registered: a local file staged in a folder of its own, which
	/// <see cref="CachedFileManager.CompleteUpdatesAsync"/> saves a copy of with the export sheet. It is deleted once it's saved, and stays
	/// otherwise, so that it can be completed again.
	/// </summary>
	private sealed class ExportPickerStorageFile : Local
	{
		private readonly string _folder;
		private readonly object _gate = new();
		private Task<FileUpdateStatus>? _export;

		public ExportPickerStorageFile(string path, string folder)
			: base(path)
		{
			_folder = folder;
		}

		public override StorageProvider Provider => StorageProviders.IosExportPicker;

		public override Task DeleteAsync(CancellationToken ct, StorageDeleteOption options)
		{
			DeleteFileAndFolder();
			return Task.CompletedTask;
		}

		// Each step tolerates a folder that is already gone, such as after a save, or a completion that found the file gone. The staging
		// folder is deleted also when the file was moved out of it.
		private void DeleteFileAndFolder()
		{
			IgnoreMissingFolder(() => File.Delete(Path));
			IgnoreMissingFolder(() => Directory.Delete(_folder, recursive: true));
		}

		private static void IgnoreMissingFolder(Action delete)
		{
			try
			{
				delete();
			}
			catch (DirectoryNotFoundException)
			{
				// Nothing is left to delete.
			}
		}

		/// <summary>
		/// Presents the export sheet, which saves a copy of the file. Once the user saved it, the file is deleted; otherwise it stays, so it can
		/// be completed again. A call made before an earlier one for the file ends gets its result, unless the earlier one is cancelled: then
		/// it shows its own sheet once that one is gone.
		/// </summary>
		public Task<FileUpdateStatus> ExportAsync(CancellationToken ct)
		{
			lock (_gate)
			{
				return _export is { IsCompleted: false } shown ? JoinAsync(shown, ct) : _export = ExportCoreAsync(ct);
			}
		}

		private async Task<FileUpdateStatus> JoinAsync(Task<FileUpdateStatus> shown, CancellationToken ct)
		{
			try
			{
				return await shown.WaitAsync(ct);
			}
			catch (OperationCanceledException) when (!ct.IsCancellationRequested)
			{
				return await ExportAsync(ct);
			}
		}

		private async Task<FileUpdateStatus> ExportCoreAsync(CancellationToken ct)
		{
			if (!File.Exists(Path))
			{
				TryDeleteFolder(_folder);
				return FileUpdateStatus.Failed;
			}

			// Marks the file as passed to CompleteUpdatesAsync, so the next run's clean-up doesn't take it for forgotten.
			try
			{
				File.Create(IOPath.Combine(_folder, ExportPresentedMarker)).Dispose();
			}
			catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
			{
				// Only the warning depends on it.
			}

			var (status, _) = await ExportSheet.PresentAsync(Path, move: false, ct);

			// Once saved, the content is where the user picked, so the staged copy is deleted, as the WebAssembly download picker releases
			// its content once the download is triggered. After anything else, it is the only copy, so it stays.
			if (status == FileUpdateStatus.Complete)
			{
				TryDeleteAfterSave();
			}

			return status;
		}

		// A failure doesn't change the result, since the file was saved: what is left is deleted at the next run's first pick.
		private void TryDeleteAfterSave()
		{
			try
			{
				DeleteFileAndFolder();
			}
			catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
			{
				if (this.Log().IsEnabled(LogLevel.Warning))
				{
					this.Log().LogWarning($"Could not delete the saved file {Path} from the save picker folder: {ex.Message}");
				}
			}
		}

		internal static void TryDeleteFolder(string folder)
		{
			try
			{
				if (Directory.Exists(folder))
				{
					Directory.Delete(folder, recursive: true);
				}
			}
			catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
			{
				if (typeof(ExportPickerStorageFile).Log().IsEnabled(LogLevel.Warning))
				{
					typeof(ExportPickerStorageFile).Log().LogWarning($"Could not delete the save picker folder {folder}: {ex.Message}");
				}
			}
		}
	}

	/// <summary>
	/// Presents <see cref="UIDocumentPickerViewController"/> for exporting a file, as a copy or moved. Everything but <see cref="PresentAsync"/>
	/// and <see cref="AskedFor"/> runs on the main thread.
	/// </summary>
	private sealed class ExportSheet
	{
		private static readonly TimeSpan _stallWarningTime = TimeSpan.FromSeconds(15);
		private static readonly TimeSpan _watchInterval = TimeSpan.FromMilliseconds(250);
		private static readonly TimeSpan _lateDelegateTime = TimeSpan.FromSeconds(1);

		// After a move, the file is at the picked place, so a pick that ends without its URL leaves an empty file there. A delegate that is
		// late then gets far longer, while the call can still be cancelled.
		internal static TimeSpan LateMoveDelegateTime { get; set; } = TimeSpan.FromSeconds(30);

		// Keeps the picker and its delegate alive until the sheet is gone: UIKit holds the delegate weakly.
		private static readonly HashSet<ExportSheet> _shown = new();

		// The document picker appears only once its service runs, seconds after it is presented, and UIKit drops another presentation
		// asked for meanwhile, without calling it back. So each sheet waits until the previous one is gone.
		private static Task _previousGone = Task.CompletedTask;

		private static int _askedFor;
		private static int _presentedCount;
		private static int _movedWithoutUrl;

		private readonly TaskCompletionSource<(FileUpdateStatus Status, NSUrl? Url)> _completion = new(TaskCreationOptions.RunContinuationsAsynchronously);
		private readonly TaskCompletionSource _gone = new();
		private readonly string _path;
		private readonly bool _move;
		private readonly CancellationToken _ct;
		private CancellationTokenRegistration _cancellation;
		private NSUrl? _url;
		private UIDocumentPickerViewController? _picker;
		private bool _isPresented;
		private bool _isDropped;
		private bool _isWaitingForLateMove;

		private ExportSheet(string path, bool move, CancellationToken ct)
		{
			_path = path;
			_move = move;
			_ct = ct;
		}

		/// <summary>Completes once the sheets asked for so far, presented or still waiting, are gone.</summary>
		public static Task Idle => WhenIdleAsync();

		/// <summary>Gets how many sheets were asked for.</summary>
		public static int AskedFor => _askedFor;

		/// <summary>Gets how many sheets were presented to UIKit.</summary>
		public static int Presented => _presentedCount;

		/// <summary>Gets whether a sheet is shown.</summary>
		public static bool IsShown => _shown.Any(sheet => sheet._isPresented);

		/// <param name="move">Whether the file is moved to the picked place, rather than copied there.</param>
		/// <returns>
		/// <see cref="FileUpdateStatus.Complete"/> and the file's URL at the picked place when the user saved the file, under its name or
		/// another one, and <see cref="FileUpdateStatus.Incomplete"/> when they closed the sheet without saving it, or app code dismissed it,
		/// also with the controller it was presented from. The task fails with <see cref="InvalidOperationException"/> when the sheet can't be
		/// presented, also when UIKit drops its presentation.
		/// </returns>
		public static Task<(FileUpdateStatus Status, NSUrl? Url)> PresentAsync(string path, bool move, CancellationToken ct)
		{
			Interlocked.Increment(ref _askedFor);

			var sheet = new ExportSheet(path, move, ct);
			NativeDispatcher.Main.Enqueue(sheet.Start);
			return sheet._completion.Task;
		}

		private static async Task WhenIdleAsync()
		{
			// A sheet whose Start is still queued runs before this, so it is waited for too.
			var queued = new TaskCompletionSource();
			NativeDispatcher.Main.Enqueue(() => queued.TrySetResult());
			await queued.Task;

			await _previousGone;
		}

		private async void Start()
		{
			var previousGone = _previousGone;
			_previousGone = _gone.Task;

			try
			{
				_cancellation = _ct.Register(() => NativeDispatcher.Main.Enqueue(Cancel));

				await previousGone;
				var presenter = IsCancelled() ? null : await GetPresenterAsync();

				if (presenter is null || IsCancelled())
				{
					SetGone();
					return;
				}

				_url = NSUrl.FromFilename(_path);
				_picker = new UIDocumentPickerViewController([_url], asCopy: !_move)
				{
					ShouldShowFileExtensions = true,
					Delegate = new PickerDelegate(this),
				};

				_picker.OverrideUserInterfaceStyle = CoreApplication.RequestedTheme == SystemTheme.Light ?
					UIUserInterfaceStyle.Light : UIUserInterfaceStyle.Dark;

				_shown.Add(this);
				_presentedCount++;
				presenter.PresentViewController(_picker, true, OnPresented);
				_ = WatchPresentationAsync(presenter, _picker);
			}
			catch (Exception ex)
			{
				if (_completion.TrySetException(ex))
				{
					_cancellation.Dispose();
				}
				else if (this.Log().IsEnabled(LogLevel.Warning))
				{
					this.Log().LogWarning($"The export sheet failed after it was cancelled: {ex}");
				}

				SetGone();
			}
		}

		// The token's callback only queues the cancellation, so a cancellation requested meanwhile is applied here, before anything is presented.
		private bool IsCancelled()
		{
			if (_ct.IsCancellationRequested)
			{
				Cancel();
			}

			return _completion.Task.IsCompleted;
		}

		private void OnPresented()
		{
			_isPresented = true;

			// A sheet that was cancelled before it appeared, or taken for dropped, is closed now: UIKit ignores a dismissal before then.
			if (_completion.Task.IsCompleted)
			{
				Dismiss();
			}
		}

		private void Cancel()
		{
			if (!_completion.TrySetCanceled(_ct))
			{
				return;
			}

			_cancellation.Dispose();
			WarnIfMovedWithoutUrl();

			// Otherwise the sheet is closed once it appears, or isn't presented at all.
			if (_isPresented)
			{
				Dismiss();
			}
		}

		// The picker has closed itself when its delegate is called.
		private void Finish(FileUpdateStatus status, NSUrl? url = null)
		{
			if (_completion.TrySetResult((status, url)))
			{
				_cancellation.Dispose();
			}

			SetGone();
		}

		private void Dismiss()
		{
			if (_picker?.PresentingViewController is { } presenter)
			{
				presenter.DismissViewController(true, SetGone);
			}
			else
			{
				SetGone();
			}
		}

		private void SetGone()
		{
			_shown.Remove(this);

			// After the UIKit callback returns. A dropped picker is left to the GC, so OnPresented can still close it if UIKit presents it late.
			NativeDispatcher.Main.Enqueue(() =>
			{
				if (!_isDropped || _isPresented)
				{
					_picker?.Dispose();
					_picker = null;
				}

				_url?.Dispose();
				_url = null;
				_gone.TrySetResult();
			});
		}

		// UIKit drops a presentation without a callback when the presenter is busy with another delayed one or left the window, and closes
		// a shown sheet without calling the delegate when app code dismisses it. Neither is reported, so this polls until the sheet is gone.
		private async Task WatchPresentationAsync(UIViewController presenter, UIDocumentPickerViewController picker)
		{
			var askedAt = Stopwatch.GetTimestamp();
			var warned = false;

			while (true)
			{
				await DelayAsync(_watchInterval);

				if (!_shown.Contains(this))
				{
					return;
				}

				if (_isPresented)
				{
					if (IsGone(picker))
					{
						await FinishGoneAsync();
						return;
					}

					continue;
				}

				if (GetDropReason(presenter, picker) is { } reason)
				{
					Drop(reason);
					return;
				}

				// A drop that can't be seen, such as for a presentation that never ends, blocks the later sheets, so this says when that seems
				// to happen.
				if (!warned && Stopwatch.GetElapsedTime(askedAt) > _stallWarningTime && this.Log().IsEnabled(LogLevel.Warning))
				{
					warned = true;
					this.Log().LogWarning(
						$"The export sheet for {IOPath.GetFileName(_path)} asked for {_stallWarningTime.TotalSeconds:0} s ago hasn't appeared: " +
						"UIKit may have dropped its presentation. Later export sheets wait for it.");
				}
			}
		}

		private static string? GetDropReason(UIViewController presenter, UIDocumentPickerViewController picker)
		{
			if (presenter.PresentedViewController is { } presented)
			{
				return presented.Handle == picker.Handle ? null : $"{presented.GetType().Name} was still appearing";
			}

			return presenter.ViewIfLoaded?.Window is null ? $"{presenter.GetType().Name}, which it was presented from, left the window first" : null;
		}

		// Out of the window, and neither appearing nor going away. While the picker is shown full screen, only its presenter is out of the
		// window.
		private static bool IsGone(UIDocumentPickerViewController picker)
			=> picker.PresentingViewController is null && !picker.IsBeingPresented && !picker.IsBeingDismissed && picker.ViewIfLoaded?.Window is null;

		// A sheet gone without a delegate call was most likely dismissed by app code. The delegate still gets a moment to come in late
		// before the call ends as Incomplete.
		private async Task FinishGoneAsync()
		{
			if (_move && !File.Exists(_path))
			{
				_isWaitingForLateMove = true;
				await Task.WhenAny(_completion.Task, DelayAsync(LateMoveDelegateTime));
				_isWaitingForLateMove = false;
			}
			else
			{
				await DelayAsync(_lateDelegateTime);
			}

			if (_shown.Contains(this))
			{
				FinishCancelled();
			}
		}

		// The picker reported a cancel, or its delegate never came.
		private void FinishCancelled()
		{
			if (!_completion.Task.IsCompleted)
			{
				WarnIfMovedWithoutUrl();
			}

			Finish(FileUpdateStatus.Incomplete);
		}

		// A moved placeholder means the picker saved an empty file to the place the user picked, but the app gets no file to write.
		private void WarnIfMovedWithoutUrl()
		{
			if (!_move || !_isPresented || File.Exists(_path))
			{
				return;
			}

			Interlocked.Increment(ref _movedWithoutUrl);

			if (this.Log().IsEnabled(LogLevel.Warning))
			{
				this.Log().LogWarning(
					$"The save sheet moved {IOPath.GetFileName(_path)} to the place the user picked, but the pick ended without it. An empty file " +
					"may be left there, and may have replaced an existing file.");
			}
		}

		// The call ends with an exception rather than Failed, which is for a file that is gone: this one can be completed again.
		private void Drop(string reason)
		{
			_isDropped = true;

			var exception = new InvalidOperationException(
				$"The export sheet for {IOPath.GetFileName(_path)} wasn't shown: UIKit dropped its presentation, as {reason}.");

			if (_completion.TrySetException(exception))
			{
				_cancellation.Dispose();
			}

			SetGone();
		}

		/// <returns>The controller to present from, or <see langword="null"/> if the sheet was cancelled meanwhile.</returns>
		private async Task<UIViewController?> GetPresenterAsync()
		{
			var waitStart = Stopwatch.GetTimestamp();
			var warned = false;

			while (!IsCancelled())
			{
				var root = UIApplication.SharedApplication.KeyWindow?.RootViewController
					?? throw new InvalidOperationException("The export sheet can't be presented: the app has no key window.");

				// While something is presented full screen, UIKit takes the root's view out of the window.
				if (root.PresentedViewController is null && root.ViewIfLoaded?.Window is null)
				{
					throw new InvalidOperationException("The export sheet can't be presented: the app's window isn't on screen.");
				}

				var controller = root;
				while (controller.PresentedViewController is { } presented)
				{
					controller = presented;
				}

				// UIKit refuses to present from a controller that is still appearing or going away, so this waits for it to settle. A presented
				// controller that isn't in a window yet, such as a document picker waiting for its service, is still appearing.
				if (!controller.IsBeingPresented && !controller.IsBeingDismissed && controller.ViewIfLoaded?.Window is not null)
				{
					return controller;
				}

				if (controller.GetTransitionCoordinator() is not { } coordinator || !await WaitForTransitionAsync(coordinator))
				{
					await DelayAsync(TimeSpan.FromMilliseconds(100));
				}

				if (!warned && Stopwatch.GetElapsedTime(waitStart) > _stallWarningTime && this.Log().IsEnabled(LogLevel.Warning))
				{
					warned = true;
					this.Log().LogWarning(
						$"The export sheet has waited {_stallWarningTime.TotalSeconds:0} s for {controller.GetType().Name} to finish appearing or going away.");
				}
			}

			return null;
		}

		/// <summary>
		/// For the runtime tests: presents a sheet from the top-most controller outside the export sheets' queue, as other code of the app
		/// would: a document picker for opening files, which appears only once its service runs, or a plain controller. The returned function
		/// dismisses it once it has appeared.
		/// </summary>
		public static Func<Task> PresentOther(bool documentPicker)
		{
			var root = UIApplication.SharedApplication.KeyWindow?.RootViewController
				?? throw new InvalidOperationException("The app has no key window.");

			var presenter = root;
			while (presenter.PresentedViewController is { } presented)
			{
				presenter = presented;
			}

			UIViewController other = documentPicker ? new UIDocumentPickerViewController([UTTypes.Data], asCopy: true) : new UIViewController();
			presenter.PresentViewController(other, true, null);

			return async () =>
			{
				UIViewController? otherPresenter;
				while ((otherPresenter = other.PresentingViewController) is null || other.IsBeingPresented)
				{
					await DelayAsync(TimeSpan.FromMilliseconds(100));
				}

				await otherPresenter.DismissViewControllerAsync(true);
				other.Dispose();
			};
		}

		/// <summary>
		/// For the runtime tests: dismisses the shown export sheet through the controller it was presented from, which stays, as app code
		/// that closes what is presented would.
		/// </summary>
		public static Task DismissShownThroughPresenter(string? movedTo)
		{
			if (_shown.FirstOrDefault(sheet => sheet._isPresented) is not { _picker.PresentingViewController: { } presenter } sheet)
			{
				throw new InvalidOperationException("No export sheet is shown.");
			}

			if (movedTo is not null)
			{
				File.Move(sheet._path, movedTo, overwrite: true);
			}

			return presenter.DismissViewControllerAsync(true);
		}

		/// <summary>For the runtime tests: gets whether the shown picker moves its file, as UIKit reports its mode.</summary>
		public static bool? ShownMoves
			=> _shown.FirstOrDefault(sheet => sheet._isPresented)?._picker?.DocumentPickerMode is { } mode ? mode == UIDocumentPickerMode.MoveToService : null;

		/// <summary>For the runtime tests: gets whether a sheet whose picker is gone after a move waits for its late delegate.</summary>
		public static bool IsWaitingForLateMove => _shown.Any(sheet => sheet._isWaitingForLateMove);

		/// <summary>For the runtime tests: gets how many picks ended without a file after the picker moved it.</summary>
		public static int MovedWithoutUrl => Volatile.Read(ref _movedWithoutUrl);

		/// <summary>For the runtime tests: calls the delegate of the sheet that waits for it late, as the picker does after saving there.</summary>
		public static void FinishLateMove(string destinationPath)
		{
			var sheet = _shown.FirstOrDefault(sheet => sheet._isWaitingForLateMove) ?? throw new InvalidOperationException("No export sheet waits.");
			sheet.Finish(FileUpdateStatus.Complete, NSUrl.FromFilename(destinationPath));
		}

		/// <summary>For the runtime tests: gets the path of the file the shown export sheet saves.</summary>
		public static string? ShownPath => _shown.FirstOrDefault(sheet => sheet._isPresented)?._path;

		/// <summary>
		/// For the runtime tests: closes the shown export sheet, then ends it with a status, as the picker does when the user is done. With
		/// <paramref name="destinationPath"/>, the file is first moved or copied there, as the picker's mode says, replacing what is there,
		/// as the picker does when the user saves to that place; with <see cref="FileUpdateStatus.Incomplete"/>, the picker then reports a
		/// cancel anyway.
		/// </summary>
		public static Task FinishShown(FileUpdateStatus status, string? destinationPath)
		{
			if (_shown.FirstOrDefault(sheet => sheet._isPresented) is not { _picker.PresentingViewController: { } presenter } sheet)
			{
				throw new InvalidOperationException("No export sheet is shown.");
			}

			var moves = sheet._picker.DocumentPickerMode == UIDocumentPickerMode.MoveToService;
			var finished = new TaskCompletionSource();
			presenter.DismissViewController(true, () =>
			{
				try
				{
					if (destinationPath is not null)
					{
						if (moves)
						{
							File.Move(sheet._path, destinationPath, overwrite: true);
						}
						else
						{
							File.Copy(sheet._path, destinationPath, overwrite: true);
						}
					}

					if (status == FileUpdateStatus.Incomplete)
					{
						sheet.FinishCancelled();
					}
					else
					{
						sheet.Finish(status, destinationPath is null ? null : NSUrl.FromFilename(destinationPath));
					}

					finished.TrySetResult();
				}
				catch (Exception ex)
				{
					finished.TrySetException(ex);
				}
			});

			return finished.Task;
		}

		private static async Task<bool> WaitForTransitionAsync(IUIViewControllerTransitionCoordinator coordinator)
		{
			var transition = new TaskCompletionSource();

			// Resumes after UIKit's completion callback, as SetGone does.
			if (!coordinator.AnimateAlongsideTransition(_ => { }, _ => NativeDispatcher.Main.Enqueue(() => transition.TrySetResult())))
			{
				return false;
			}

			await transition.Task;
			return true;
		}

		// Resumes on the main thread.
		private static Task DelayAsync(TimeSpan delay)
		{
			var elapsed = new TaskCompletionSource();
			_ = Task.Delay(delay).ContinueWith(_ => NativeDispatcher.Main.Enqueue(() => elapsed.TrySetResult()), TaskScheduler.Default);
			return elapsed.Task;
		}

		private sealed class PickerDelegate : UIDocumentPickerDelegate
		{
			private readonly ExportSheet _sheet;

			public PickerDelegate(ExportSheet sheet) => _sheet = sheet;

			// Also called when the sheet is swiped down.
			public override void WasCancelled(UIDocumentPickerViewController controller) => _sheet.FinishCancelled();

			public override void DidPickDocument(UIDocumentPickerViewController controller, NSUrl[] urls)
				=> _sheet.Finish(urls.Length > 0 ? FileUpdateStatus.Complete : FileUpdateStatus.Incomplete, urls.FirstOrDefault());
		}
	}
}
