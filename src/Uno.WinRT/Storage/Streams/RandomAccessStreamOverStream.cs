#nullable enable

using System;
using System.IO;
using System.Linq;
using System.Net.Http.Headers;
using Microsoft.Win32.SafeHandles;
using Windows.Foundation;
using Windows.Storage.Streams;
using Uno;

namespace Windows.Storage.Streams
{
	public sealed partial class RandomAccessStreamOverStream : IRandomAccessStream, IInputStream, IOutputStream, IDisposable, IStreamWrapper
	{
		private readonly Stream _stream;
		private readonly bool _disallowDispose;
		private readonly object _cloneGate = new();

		internal RandomAccessStreamOverStream(Stream stream, bool disallowDispose = false)
		{
			_stream = stream;
			_disallowDispose = disallowDispose;
		}

		Stream IStreamWrapper.FindStream() => _stream;

		/// <inheritdoc />
		public bool CanRead => _stream.CanRead;

		/// <inheritdoc />
		public bool CanWrite => _stream.CanWrite;

		/// <inheritdoc />
		public ulong Position => (ulong)_stream.Position;

		/// <inheritdoc />
		public ulong Size
		{
			get => (ulong)_stream.Length;
			set => _stream.SetLength((long)value);
		}

		public IInputStream GetInputStreamAt(ulong position)
		{
			Seek(position);
			return this;
		}

		public IOutputStream GetOutputStreamAt(ulong position)
		{
			Seek(position);
			return this;
		}

		public void Seek(ulong position)
			=> _stream.Seek((long)position, SeekOrigin.Begin);

		/// <inheritdoc />
		public IAsyncOperationWithProgress<IBuffer, uint> ReadAsync(IBuffer buffer, uint count, InputStreamOptions options)
			=> _stream.ReadAsyncOperation(buffer, count, options);

		/// <inheritdoc />
		public IAsyncOperationWithProgress<uint, uint> WriteAsync(IBuffer buffer)
			=> _stream.WriteAsyncOperation(buffer);

		/// <inheritdoc />
		public IAsyncOperation<bool> FlushAsync()
			=> _stream.FlushAsyncOperation();

		/// <inheritdoc />
		public IRandomAccessStream CloneStream()
		{
			lock (_cloneGate)
			{
				if (_stream is MemoryStream memStream)
				{
					var bytes = memStream.ToArray();
					return new MemoryStream(bytes).AsRandomAccessStream();
				}

				// Derived streams can override I/O, and write-only streams can be append-only.
				// Pipes can't seek, and opening one again can block.
				if (_stream is FileStream { CanRead: true, CanSeek: true } fileStream
					&& fileStream.GetType() == typeof(FileStream)
					&& Path.IsPathFullyQualified(fileStream.Name))
				{
					var canWrite = fileStream.CanWrite;
					if (canWrite)
					{
						fileStream.Flush();
					}

					SafeFileHandle? handle = null;
					var handleReferenced = false;
					try
					{
						// Only Linux can reopen a file through its handle. Elsewhere the path is used, so a file that was
						// replaced after it was opened is deliberately accepted: the clone then reads the new file.
						var path = fileStream.Name;
						if (OperatingSystem.IsLinux() && Directory.Exists("/proc/self/fd"))
						{
							// Keep the descriptor valid until the clone opens the same file.
							handle = fileStream.SafeFileHandle;
							handle.DangerousAddRef(ref handleReferenced);
							path = $"/proc/self/fd/{handle.DangerousGetHandle()}";
						}

						var clone = File.Open(path, new FileStreamOptions
						{
							Mode = FileMode.Open,
							Access = canWrite ? FileAccess.ReadWrite : FileAccess.Read,
							// FileStream does not expose its original share flags. Existing handles still enforce their sharing rules.
							Share = FileShare.ReadWrite | FileShare.Delete,
							Options = fileStream.IsAsync ? FileOptions.Asynchronous : FileOptions.None,
							// Read directly from the file so later reads see flushed writes.
							BufferSize = 0,
						});
						return new RandomAccessStreamOverStream(clone);
					}
					catch (Exception e) when (e is IOException or UnauthorizedAccessException)
					{
						// The file can't be opened again (sharing, or the path is gone): copy it through the existing handle.
					}
					finally
					{
						if (handleReferenced)
						{
							handle!.DangerousRelease();
						}
					}
				}

				// The copy goes to an array, which can't hold more than 2 GB.
				if (Size > (ulong)Array.MaxLength)
				{
					throw new NotSupportedException($"A stream of {Size} bytes is too large to clone.");
				}

				var previousPosition = _stream.Position;
				try
				{
					var memoryStream = new MemoryStream((int)Size);
					_stream.Position = 0;
					_stream.CopyTo(memoryStream);
					memoryStream.Position = 0;
					return memoryStream.AsRandomAccessStream();
				}
				finally
				{
					_stream.Position = previousPosition;
				}
			}
		}

		/// <inheritdoc />
		public void Dispose()
		{
			if (_disallowDispose)
			{
				return;
			}

			_stream.Dispose();
		}
	}
}
