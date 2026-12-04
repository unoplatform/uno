#nullable enable

using System;
using System.IO;
using System.Linq;
using System.Net.Http.Headers;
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

				if (_stream is FileStream fileStream && TryReopen(fileStream) is { } reopened)
				{
					return reopened.AsRandomAccessStream();
				}

				// The copy goes to an array, which can't hold more than 2 GB.
				if (Size > (ulong)Array.MaxLength)
				{
					throw new NotSupportedException($"A stream of {Size} bytes is too large to clone.");
				}

				var previousPosition = _stream.Position;
				try
				{
					var memoryStream = new MemoryStream((int)_stream.Length);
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

		// A file is cloned by opening it again rather than by copying it into memory. The clone opens whatever the path
		// names now: if the file was replaced since (a save-by-rename), it reads the new file, not the original's content.
		private static FileStream? TryReopen(FileStream stream)
		{
			try
			{
				if (stream.CanWrite)
				{
					stream.Flush();
				}

				var access = (stream.CanRead ? FileAccess.Read : 0) | (stream.CanWrite ? FileAccess.Write : 0);
				return new FileStream(stream.Name, FileMode.Open, access, FileShare.ReadWrite | FileShare.Delete);
			}
			catch (Exception e) when (e is IOException or UnauthorizedAccessException or NotSupportedException)
			{
				// The original was opened without sharing, or the path is gone (a stream built from a handle is named
				// "[Unknown]", so it lands here too): fall back to a copy.
				return null;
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
