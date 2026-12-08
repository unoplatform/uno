#nullable enable

using System;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using Uno.Foundation.Logging;
using Uno.UI.Composition.Drawing;

namespace Uno.UI.Runtime.Uwp.Rendering;

/// <summary>
/// Skia draws into a persistent CPU buffer; <see cref="Present"/> uploads it to the <c>CoreWindow</c>
/// swap chain through <see cref="D3D11Presenter"/>.
/// </summary>
/// <remarks>Used from the render thread only, apart from <see cref="Dispose"/> once that thread has stopped.</remarks>
internal sealed unsafe class UwpSoftwareSwapChain : IUwpSwapChain
{
	// Paces the loop when Present doesn't wait for a vertical blank (hidden window, lost device).
	private static readonly TimeSpan _idleFrameInterval = TimeSpan.FromMilliseconds(16);
	private static readonly TimeSpan _viewThreadCreationTimeout = TimeSpan.FromSeconds(5);
	private static readonly TimeSpan _initialRetryDelay = TimeSpan.FromMilliseconds(250);
	private static readonly TimeSpan _maxRetryDelay = TimeSpan.FromSeconds(8);

	private readonly IUwpCoreWindowAdapter _adapter;
	private readonly Action _requestFrame;

	private nint _buffer;
	private int _width;
	private int _height;
	private SoftwareRenderTarget? _target;
	private bool _frameAcquired;

	// The buffer holds a frame that hasn't reached the screen yet, so it is presented again even without new damage.
	private bool _presentPending;

	private D3D11Presenter? _presenter;
	private TimeSpan _retryDelay = _initialRetryDelay;
	private long _nextAttempt;
	private bool _loggedOversize;

	/// <param name="requestFrame">Asks the render loop for another frame, from any thread.</param>
	public UwpSoftwareSwapChain(IUwpCoreWindowAdapter adapter, Action requestFrame)
	{
		_adapter = adapter;
		_requestFrame = requestFrame;
	}

	public GraphicsContextKind Kind => GraphicsContextKind.Software;

	public long LastPresentTicks { get; private set; }

	public bool HasPendingCapture => _presenter?.HasPendingCapture ?? false;

	public void FlushCapture() => _presenter?.FlushCapture();

	// The buffer is reused across frames and uploaded whole on each present, so only damage needs repainting.
	public bool PreservesContents => true;

	public IRenderTarget AcquireRenderTarget(int width, int height)
	{
		width = Math.Max(1, width);
		height = Math.Max(1, height);

		if (_target is null || width != _width || height != _height)
		{
			FreeBuffer();

			var size = (nuint)width * (nuint)height * 4;
			_buffer = (nint)NativeMemory.AllocZeroed(size);
			_width = width;
			_height = height;
			_target = new SoftwareRenderTarget(_buffer, width * 4, width, height);

			if (UwpBackBufferLimits.Exceeds(width, height) && !_loggedOversize)
			{
				_loggedOversize = true;
				this.LogWarn()?.Warn(
					$"The {width}x{height} frame exceeds the {UwpBackBufferLimits.MaxWidth}x{UwpBackBufferLimits.MaxHeight} " +
					"software back buffer cap; lower the rasterization scale to keep CPU rendering affordable.");
			}
		}

		_frameAcquired = true;
		return _target;
	}

	public void Present()
	{
		LastPresentTicks = 0;

		// The compositor calls Present even for a tick that drew nothing (no frame recorded yet, empty bounds).
		if (_frameAcquired)
		{
			_frameAcquired = false;
			_presentPending = true;
		}

		if (!_presentPending || _buffer == 0)
		{
			return;
		}

		// Showing the window again requests a frame, which presents the pending one.
		if (!_adapter.IsVisible)
		{
			Thread.Sleep(_idleFrameInterval);
			return;
		}

		if (EnsurePresenter() is not { } presenter)
		{
			return;
		}

		var start = System.Diagnostics.Stopwatch.GetTimestamp();
		var result = presenter.Present(_buffer, _width * 4, (uint)_width, (uint)_height);
		LastPresentTicks = System.Diagnostics.Stopwatch.GetTimestamp() - start;
		switch (result)
		{
			case UwpPresentResult.Presented:
				_presentPending = false;
				break;

			case UwpPresentResult.Occluded:
				Thread.Sleep(_idleFrameInterval);
				break;

			case UwpPresentResult.DeviceLost:
				// The CPU buffer still holds the whole frame, so presenting it again restores the window.
				this.LogWarn()?.Warn("The D3D11 device was lost; recreating it.");
				_presenter = null;
				presenter.Dispose();
				_requestFrame();
				break;
		}
	}

	private D3D11Presenter? EnsurePresenter()
	{
		if (_presenter is not null)
		{
			return _presenter;
		}

		if (Environment.TickCount64 < _nextAttempt)
		{
			return null;
		}

		var width = (uint)_width;
		var height = (uint)_height;
		try
		{
			_presenter = new D3D11Presenter(_adapter.CoreWindowUnknown, width, height);
		}
		catch (Exception renderThreadError)
		{
			// CreateSwapChainForCoreWindow is known to work on the view thread (verified on Xbox), so try there too.
			this.LogWarn()?.Warn($"Creating the D3D11 presenter on the render thread failed ({renderThreadError.Message}); retrying on the view thread.");
			_presenter = CreatePresenterOnViewThread(width, height);
		}

		if (_presenter is null)
		{
			ScheduleRetry();
		}
		else
		{
			_retryDelay = _initialRetryDelay;
			if (this.Log().IsEnabled(LogLevel.Information))
			{
				this.Log().Info($"D3D11 presenter created: feature level {_presenter.FeatureLevel}{(_presenter.IsWarp ? " (WARP)" : "")}.");
			}
		}

		return _presenter;
	}

	private void ScheduleRetry()
	{
		var delay = _retryDelay;
		_retryDelay = TimeSpan.FromTicks(Math.Min(delay.Ticks * 2, _maxRetryDelay.Ticks));
		_nextAttempt = Environment.TickCount64 + (long)delay.TotalMilliseconds;

		this.LogWarn()?.Warn($"No D3D11 presenter; retrying in {delay.TotalSeconds:0.##} s.");
		_ = Task.Delay(delay).ContinueWith(_ => _requestFrame(), TaskScheduler.Default);
	}

	private D3D11Presenter? CreatePresenterOnViewThread(uint width, uint height)
	{
		D3D11Presenter? presenter = null;
		Exception? error = null;
		var abandoned = false;
		var gate = new object();

		// Not disposed: on a timeout the posted callback still sets it later.
		ManualResetEventSlim done = new(false);

		_adapter.Post(() =>
		{
			D3D11Presenter? created = null;
			try
			{
				created = new D3D11Presenter(_adapter.CoreWindowUnknown, width, height);
			}
			catch (Exception e)
			{
				error = e;
			}

			lock (gate)
			{
				if (abandoned)
				{
					created?.Dispose();
				}
				else
				{
					presenter = created;
				}
			}

			done.Set();
		});

		if (!done.Wait(_viewThreadCreationTimeout))
		{
			lock (gate)
			{
				abandoned = true;
				if (presenter is null)
				{
					this.LogError()?.Error("Timed out creating the D3D11 presenter on the view thread.");
					return null;
				}
			}
		}

		if (error is not null)
		{
			this.LogError()?.Error("Creating the D3D11 presenter on the view thread failed.", error);
		}

		return presenter;
	}

	private void FreeBuffer()
	{
		if (_buffer != 0)
		{
			NativeMemory.Free((void*)_buffer);
			_buffer = 0;
		}

		_target = null;
	}

	public void Dispose()
	{
		_presenter?.Dispose();
		_presenter = null;
		FreeBuffer();
	}

	private sealed class SoftwareRenderTarget(nint pixels, int rowBytes, int width, int height) : ISoftwareRenderTarget
	{
		public nint Pixels => pixels;

		public int RowBytes => rowBytes;

		public int Width => width;

		public int Height => height;

		public GraphicsColorFormat ColorFormat => GraphicsColorFormat.Bgra8888;

		public void Dispose()
		{
		}
	}
}
