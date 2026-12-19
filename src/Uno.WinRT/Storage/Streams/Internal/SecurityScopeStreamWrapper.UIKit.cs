#nullable enable

using System;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using Foundation;
using Uno.Storage.Internal;

namespace Uno.Storage.Streams.Internal
{
	internal class SecurityScopeStreamWrapper : Stream
	{
		private const int BufferSize = 4096;

		private readonly Stream _innerStream;
		private readonly NSUrl _url;

		private IDisposable? _securityScope;

		internal SecurityScopeStreamWrapper(NSUrl url, FileMode mode, FileAccess access, FileShare share)
		{
			_url = url;
			_securityScope = _url.BeginSecurityScopedAccess();

			// Buffered above the repairing stream, so that a change it has to repeat is still in its hands.
			try
			{
				_innerStream = (access & FileAccess.Write) != 0
					? new BufferedStream(new RepairingFileStream(url, mode, access, share), BufferSize)
					: new FileStream(url.Path!, mode, access, share, BufferSize);
			}
			catch
			{
				ReleaseScope();
				GC.SuppressFinalize(this);
				throw;
			}
		}

		public override bool CanRead => _innerStream.CanRead;

		public override bool CanSeek => _innerStream.CanSeek;

		public override bool CanWrite => _innerStream.CanWrite;

		public override long Length => _innerStream.Length;

		public override long Position
		{
			get => _innerStream.Position;
			set => _innerStream.Position = value;
		}

		public override void Flush() => _innerStream.Flush();

		public override int Read(byte[] buffer, int offset, int count) => _innerStream.Read(buffer, offset, count);

		public override long Seek(long offset, SeekOrigin origin) => _innerStream.Seek(offset, origin);

		public override void SetLength(long value) => _innerStream.SetLength(value);

		public override void Write(byte[] buffer, int offset, int count) => _innerStream.Write(buffer, offset, count);

		protected override void Dispose(bool disposing)
		{
			try
			{
				if (disposing)
				{
					// The final flush still writes, so it must run inside the scope.
					_innerStream.Dispose();
				}
			}
			finally
			{
				ReleaseScope();
				base.Dispose(disposing);
			}
		}

		public override async ValueTask DisposeAsync()
		{
			try
			{
				await _innerStream.DisposeAsync().ConfigureAwait(false);
			}
			finally
			{
				ReleaseScope();
				GC.SuppressFinalize(this);
			}
		}

		// A stream that was never disposed: its buffered writes are flushed inside the scope before the scope is released,
		// since the inner stream's own finalizer may run after this one.
		~SecurityScopeStreamWrapper()
		{
			try
			{
				if (_innerStream.CanWrite)
				{
					_innerStream.Flush();
				}
			}
			catch
			{
				// As a stream's finalizer does, a failed final flush is dropped.
			}
			finally
			{
				ReleaseScope();
			}
		}

		private void ReleaseScope() => Interlocked.Exchange(ref _securityScope, null)?.Dispose();
	}
}
