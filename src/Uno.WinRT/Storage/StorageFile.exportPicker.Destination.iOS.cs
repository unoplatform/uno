#nullable enable

using System;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using Foundation;
using ObjCRuntime;
using Uno.Foundation.Logging;
using Uno.Storage.Internal;
using Windows.Storage.Provider;
using IOPath = System.IO.Path;

namespace Windows.Storage;

partial class StorageFile
{
	private static int _heldSaveScopes;

	/// <summary>Gets how many files from the save picker hold access to the place the user picked.</summary>
	internal static int HeldSaveScopes => Volatile.Read(ref _heldSaveScopes);

	/// <summary>
	/// The file the save picker returns: the empty file it moved to the place the user picked. It holds access to that place until it's
	/// deleted or collected, so the app can write it at any time, also through <see cref="StorageFile.Path"/>, as on other platforms.
	/// </summary>
	/// <remarks>
	/// The access lives here, rather than in <see cref="SecurityScopedFile"/> or <see cref="Internal.SecurityScopeManager"/>, since only
	/// a picked save file is kept and written through its path; files from the open pickers take access around each operation. It is taken
	/// on its own retained CFURL, so the finalizer doesn't depend on the NSUrl, which may be finalized first.
	/// </remarks>
	private sealed class PickedDestinationFile : SecurityScopedFile
	{
		private readonly NSUrl _url;
		private IntPtr _scopedUrl;
		private readonly bool _isAccessing;

		public PickedDestinationFile(NSUrl url)
			: base(url, parent: null)
		{
			_url = url;
			_scopedUrl = CFRetain(url.Handle);
			_isAccessing = CFURLStartAccessingSecurityScopedResource(_scopedUrl) != 0;
			Interlocked.Increment(ref _heldSaveScopes);

			if (!_isAccessing)
			{
				LogScopeNotStarted();
			}
		}

		~PickedDestinationFile() => ReleaseScope();

		// Outside the app's container, such as for a place in Files, writes can then be refused. Inside it, no access is needed.
		private void LogScopeNotStarted()
		{
			var home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
			var isInContainer = home.Length > 0 && WithoutPrivatePrefix(Path).StartsWith(WithoutPrivatePrefix(home) + "/", StringComparison.Ordinal);
			var level = isInContainer ? LogLevel.Debug : LogLevel.Warning;

			if (this.Log().IsEnabled(level))
			{
				this.Log().Log(level, $"Could not start access to {IOPath.GetFileName(Path)}, from the save picker: writing it may be refused.");
			}

			static string WithoutPrivatePrefix(string path) => path.StartsWith("/private/", StringComparison.Ordinal) ? path["/private".Length..] : path;
		}

		public override async Task DeleteAsync(CancellationToken ct, StorageDeleteOption options)
		{
			try
			{
				await base.DeleteAsync(ct, options);
			}
			finally
			{
				ReleaseScope();
			}
		}

		/// <summary>
		/// Tells the file provider that the file changed, with a coordinated write, as other apps that edit a file in place do.
		/// </summary>
		/// <returns>
		/// <see cref="FileUpdateStatus.Complete"/>, or <see cref="FileUpdateStatus.Failed"/> when the file is gone, such as deleted in Files, or
		/// the coordination failed.
		/// </returns>
		public async Task<FileUpdateStatus> SyncAsync(CancellationToken ct)
		{
			ct.ThrowIfCancellationRequested();

			if (!File.Exists(Path))
			{
				if (this.Log().IsEnabled(LogLevel.Debug))
				{
					this.Log().LogDebug($"{IOPath.GetFileName(Path)}, from the save picker, wasn't found when its updates were completed.");
				}

				return FileUpdateStatus.Failed;
			}

			// Cancelling the coordinator ends a coordination that waits for another one, such as a provider's.
			using var coordinator = new NSFileCoordinator();
			using var cancellation = ct.Register(coordinator.Cancel);

			try
			{
				var intent = NSFileAccessIntent.CreateWritingIntent(_url, (NSFileCoordinatorWritingOptions)0);
				await coordinator.CoordinateAsync([intent], new NSOperationQueue(), () => { });

				return FileUpdateStatus.Complete;
			}
			catch (UnauthorizedAccessException) when (ct.IsCancellationRequested)
			{
				throw new OperationCanceledException(ct);
			}
			catch (UnauthorizedAccessException ex)
			{
				if (this.Log().IsEnabled(LogLevel.Warning))
				{
					this.Log().LogWarning($"Could not tell the file provider that {IOPath.GetFileName(Path)} changed: {ex.Message}");
				}

				return FileUpdateStatus.Failed;
			}
		}

		private void ReleaseScope()
		{
			var scopedUrl = Interlocked.Exchange(ref _scopedUrl, IntPtr.Zero);
			if (scopedUrl == IntPtr.Zero)
			{
				return;
			}

			if (_isAccessing)
			{
				CFURLStopAccessingSecurityScopedResource(scopedUrl);
			}

			CFRelease(scopedUrl);
			Interlocked.Decrement(ref _heldSaveScopes);
			GC.SuppressFinalize(this);
		}

		[DllImport(Constants.CoreFoundationLibrary)]
		private static extern IntPtr CFRetain(IntPtr cf);

		[DllImport(Constants.CoreFoundationLibrary)]
		private static extern void CFRelease(IntPtr cf);

		[DllImport(Constants.CoreFoundationLibrary)]
		private static extern byte CFURLStartAccessingSecurityScopedResource(IntPtr url);

		[DllImport(Constants.CoreFoundationLibrary)]
		private static extern void CFURLStopAccessingSecurityScopedResource(IntPtr url);
	}
}
