#nullable enable

using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading;
using Foundation;
using Microsoft.Win32.SafeHandles;
using ObjCRuntime;
using Uno.Foundation.Logging;

namespace Uno.Storage.Streams.Internal;

/// <summary>
/// An unbuffered, write-capable stream on a security-scoped file. After iOS offloads an iCloud file and brings it back, it can refuse every
/// in-place change of the file's data with EEXIST. This stream then replaces the file with a copy of itself and repeats the change once.
/// </summary>
/// <remarks>
/// It is unbuffered so that a refused change surfaces on the call that carries the data: the caller buffers above it, and nothing has left the
/// caller's hands when a write is repeated. Writes are positional, so repeating one at the same position can't duplicate bytes.
/// </remarks>
internal sealed partial class RepairingFileStream : Stream
{
	private const int EEXIST = 17;

	private static readonly Dictionary<FileIdentity, RepairGate> _repairGates = new();
	private static readonly HashSet<FileIdentity> _replacedFiles = new();
	private static int _repairs;

	private readonly NSUrl _url;
	private readonly string _path;
	private readonly FileAccess _access;
	private readonly FileShare _share;
	private FileStream _inner;
	private int _repairsSeen;

	public RepairingFileStream(NSUrl url, FileMode mode, FileAccess access, FileShare share)
	{
		_url = url;
		_path = url.Path ?? throw new ArgumentException("The URL has no path.", nameof(url));
		_access = access;
		_share = share;
		_repairsSeen = Repairs;
		_inner = Open(mode);
	}

	/// <summary>How many times this process replaced a refused file with a copy of itself.</summary>
	internal static int Repairs => Volatile.Read(ref _repairs);

	public override bool CanRead => _inner.CanRead;

	public override bool CanSeek => _inner.CanSeek;

	public override bool CanWrite => _inner.CanWrite;

	public override long Length => _inner.Length;

	public override long Position
	{
		get => _inner.Position;
		set => _inner.Position = value;
	}

	public override int Read(byte[] buffer, int offset, int count) => Read(buffer.AsSpan(offset, count));

	public override int Read(Span<byte> buffer)
	{
		ReopenIfReplaced();
		return _inner.Read(buffer);
	}

	public override long Seek(long offset, SeekOrigin origin) => _inner.Seek(offset, origin);

	public override void Flush() => _inner.Flush();

	public override void Write(byte[] buffer, int offset, int count) => Write(buffer.AsSpan(offset, count));

	public override void Write(ReadOnlySpan<byte> buffer)
	{
		ReopenIfReplaced();
		var position = _inner.Position;
		try
		{
			ThrowIfRefusedForTests();
			_inner.Write(buffer);
		}
		catch (IOException e) when (IsRefusedChange(e))
		{
			if (!Recover(position, e))
			{
				throw;
			}

			ThrowIfRefusedForTests();
			_inner.Write(buffer);
		}
	}

	public override void SetLength(long value)
	{
		ReopenIfReplaced();
		var position = _inner.Position;
		try
		{
			ThrowIfRefusedForTests();
			_inner.SetLength(value);
		}
		catch (IOException e) when (IsRefusedChange(e))
		{
			if (!Recover(position, e))
			{
				throw;
			}

			ThrowIfRefusedForTests();
			_inner.SetLength(value);
		}
	}

	protected override void Dispose(bool disposing)
	{
		if (disposing)
		{
			_inner.Dispose();
		}

		base.Dispose(disposing);
	}

	// .NET reports errno as the HResult of a plain IOException on Unix. POSIX defines no EEXIST for write, pwrite or ftruncate.
	internal static bool IsRefusedChange(Exception e) => e.GetType() == typeof(IOException) && e.HResult == EEXIST;

	private FileStream Open(FileMode mode)
	{
		var stream = new FileStream(_path, mode, _access, _share, bufferSize: 0);
		OnOpenedForTests(stream);
		return stream;
	}

	// Replaces the file if it is still the one this stream has open; if something else already replaced it, only opens the new one.
	// A failure here is logged, and the refused change's own exception then reaches the caller.
	private bool Recover(long position, IOException refused)
	{
		var replaced = false;
		try
		{
			var refusedFile = GetIdentity(_inner.SafeFileHandle);
			var gate = EnterRepairGate(refusedFile);
			try
			{
				if (GetIdentity(_path) == refusedFile)
				{
					ReplaceWithCopy();
					replaced = true;
					OnReplacedForTests(refusedFile);
					lock (_repairGates)
					{
						_replacedFiles.Add(refusedFile);
					}

					Interlocked.Increment(ref _repairs);

					if (this.Log().IsEnabled(LogLevel.Warning))
					{
						this.Log().LogWarning(
							$"iOS refused to change '{FileName}' in place (File exists), as it can after the file was offloaded to iCloud. " +
							"The file was replaced with a copy of itself: its content is unchanged, but it is a new file on disk.");
					}
				}
			}
			finally
			{
				ExitRepairGate(refusedFile, gate);
			}

			Reopen(position);
			return true;
		}
		catch (Exception e)
		{
			if (this.Log().IsEnabled(LogLevel.Warning))
			{
				var failure = replaced ? "was replaced with a copy of itself, but could not be opened again" : "could not be replaced";
				this.Log().LogWarning($"iOS refused to change '{FileName}' in place ({refused.Message}), and the file {failure}: {e}");
			}

			return false;
		}
	}

	// A stream left on a replaced file (another stream repaired it, or this stream's reopen failed) would read and write a file that has no
	// name any more, whatever iOS does with it. Until a repair happens in the process, this costs one read of the counter.
	private void ReopenIfReplaced()
	{
		var repairs = Volatile.Read(ref _repairs);
		if (repairs == _repairsSeen)
		{
			return;
		}

		var file = GetIdentity(_inner.SafeFileHandle);
		bool replaced;
		lock (_repairGates)
		{
			replaced = _replacedFiles.Contains(file);
		}

		if (replaced)
		{
			try
			{
				Reopen(_inner.Position);
			}
			catch (Exception e)
			{
				if (this.Log().IsEnabled(LogLevel.Warning))
				{
					this.Log().LogWarning($"'{FileName}' was replaced with a copy of itself, and this stream could not open the copy: {e}");
				}

				throw;
			}
		}

		_repairsSeen = repairs;
	}

	private void Reopen(long position)
	{
		var reopened = Open(FileMode.Open);
		try
		{
			ThrowIfReopenFailsForTests();
			reopened.Position = position;
		}
		catch
		{
			reopened.Dispose();
			throw;
		}

		_inner.Dispose();
		_inner = reopened;
	}

	private string FileName => System.IO.Path.GetFileName(_path);

	// Writing the content back atomically gives a new file with the same content, which iOS lets the app change again.
	private void ReplaceWithCopy()
	{
		ThrowIfRepairFailsForTests();

		var fileManager = NSFileManager.DefaultManager;
		var attributes = fileManager.GetAttributes(_path, out _);

		using (var content = NSData.FromUrl(_url, NSDataReadingOptions.Mapped, out var readError))
		{
			if (content is null)
			{
				throw ToException(readError);
			}

			if (!content.Save(_url, NSDataWritingOptions.Atomic, out var writeError))
			{
				throw ToException(writeError);
			}
		}

		if (attributes is not null)
		{
			var kept = new NSFileAttributes { CreationDate = attributes.CreationDate, PosixPermissions = attributes.PosixPermissions };
			if (!fileManager.SetAttributes(kept, _path, out var attributesError) && this.Log().IsEnabled(LogLevel.Debug))
			{
				this.Log().Debug($"Could not keep the creation date and permissions of '{FileName}' after replacing it: {attributesError}");
			}
		}
	}

	private Exception ToException(NSError? error)
		=> error is null ? new IOException($"Could not copy '{FileName}'.") : new NSErrorException(error);

	// Two streams refused on the same file must not both copy it: the second copy would leave the first stream on a file no longer at the path.
	private static RepairGate EnterRepairGate(FileIdentity file)
	{
		RepairGate? gate;
		lock (_repairGates)
		{
			if (!_repairGates.TryGetValue(file, out gate))
			{
				_repairGates[file] = gate = new RepairGate();
			}

			gate.Users++;
		}

		Monitor.Enter(gate);
		return gate;
	}

	private static void ExitRepairGate(FileIdentity file, RepairGate gate)
	{
		Monitor.Exit(gate);

		lock (_repairGates)
		{
			if (--gate.Users == 0)
			{
				_repairGates.Remove(file);
			}
		}
	}

	private static FileIdentity GetIdentity(SafeFileHandle handle)
	{
		var added = false;
		try
		{
			handle.DangerousAddRef(ref added);
			return fstat((int)handle.DangerousGetHandle(), out var status) == 0
				? new(status.Device, status.Inode)
				: throw new IOException($"fstat failed with errno {Marshal.GetLastPInvokeError()}.");
		}
		finally
		{
			if (added)
			{
				handle.DangerousRelease();
			}
		}
	}

	private static FileIdentity GetIdentity(string path)
		=> stat(path, out var status) == 0
			? new(status.Device, status.Inode)
			: throw new IOException($"stat failed with errno {Marshal.GetLastPInvokeError()}.");

	[DllImport(Constants.libSystemLibrary, SetLastError = true)]
	private static extern int fstat(int fd, out StatBuffer status);

	[DllImport(Constants.libSystemLibrary, SetLastError = true)]
	private static extern int stat([MarshalAs(UnmanagedType.LPUTF8Str)] string path, out StatBuffer status);

	// The start of Darwin's struct stat (64-bit inode numbers, the only layout on iOS and tvOS), padded to its full size.
	[StructLayout(LayoutKind.Explicit, Size = 144)]
	private struct StatBuffer
	{
		[FieldOffset(0)]
		public int Device;

		[FieldOffset(8)]
		public ulong Inode;
	}

	private readonly record struct FileIdentity(int Device, ulong Inode);

	private sealed class RepairGate
	{
		public int Users;
	}

	partial void ThrowIfRefusedForTests();

	partial void OnOpenedForTests(FileStream stream);

	partial void ThrowIfRepairFailsForTests();

	partial void ThrowIfReopenFailsForTests();

	partial void OnReplacedForTests(FileIdentity file);
}
