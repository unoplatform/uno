#nullable enable

using System;
using System.Runtime.InteropServices;
using System.Threading;
using Uno.Foundation.Logging;
using Uno.UI.Composition.Drawing;

namespace Uno.UI.Runtime.Uwp.Rendering;

/// <summary>
/// Skia draws into a persistent CPU buffer; <see cref="Present"/> uploads it to the <c>CoreWindow</c>
/// swap chain through <see cref="D3D11Presenter"/>.
/// </summary>
/// <remarks>Used from the render thread only, apart from <see cref="Dispose"/> once that thread has stopped.</remarks>
internal sealed unsafe class UwpSoftwareSwapChain : ISwapChain
{
	// Paces the loop when Present doesn't wait for a vertical blank (hidden window, lost device).
	private static readonly TimeSpan _idleFrameInterval = TimeSpan.FromMilliseconds(16);
	private static readonly TimeSpan _viewThreadCreationTimeout = TimeSpan.FromSeconds(5);

	private readonly IUwpCoreWindowAdapter _adapter;

	private nint _buffer;
	private int _width;
	private int _height;
	private SoftwareRenderTarget? _target;
	private bool _frameAcquired;

	private D3D11Presenter? _presenter;
	private bool _presenterFailed;
	private bool _loggedOversize;

	public UwpSoftwareSwapChain(IUwpCoreWindowAdapter adapter)
	{
		_adapter = adapter;
	}

	public GraphicsContextKind Kind => GraphicsContextKind.Software;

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
		// The compositor calls Present even for a tick that drew nothing (no frame recorded yet, empty bounds).
		if (!_frameAcquired)
		{
			return;
		}

		_frameAcquired = false;

		if (!_adapter.IsVisible || EnsurePresenter() is not { } presenter)
		{
			Thread.Sleep(_idleFrameInterval);
			return;
		}

		var result = presenter.Present(_buffer, _width * 4, (uint)_width, (uint)_height);
		switch (result)
		{
			case UwpPresentResult.Occluded:
				Thread.Sleep(_idleFrameInterval);
				break;

			case UwpPresentResult.DeviceLost:
				// The CPU buffer still holds the whole frame, so the next present restores the window.
				this.LogWarn()?.Warn("The D3D11 device was lost; it is recreated on the next frame.");
				_presenter = null;
				presenter.Dispose();
				break;
		}
	}

	private D3D11Presenter? EnsurePresenter()
	{
		if (_presenter is not null || _presenterFailed)
		{
			return _presenter;
		}

		try
		{
			_presenter = new D3D11Presenter(_adapter.CoreWindowUnknown);
		}
		catch (Exception renderThreadError)
		{
			// CreateSwapChainForCoreWindow is known to work on the view thread (M0), so try there before giving up.
			this.LogWarn()?.Warn($"Creating the D3D11 presenter on the render thread failed ({renderThreadError.Message}); retrying on the view thread.");
			_presenter = CreatePresenterOnViewThread();
		}

		if (_presenter is null)
		{
			_presenterFailed = true;
		}
		else if (this.Log().IsEnabled(LogLevel.Information))
		{
			this.Log().Info($"D3D11 presenter created: feature level {_presenter.FeatureLevel}{(_presenter.IsWarp ? " (WARP)" : "")}.");
		}

		return _presenter;
	}

	private D3D11Presenter? CreatePresenterOnViewThread()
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
				created = new D3D11Presenter(_adapter.CoreWindowUnknown);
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
					this.LogError()?.Error("Timed out creating the D3D11 presenter on the view thread; nothing will be presented.");
					return null;
				}
			}
		}

		if (error is not null)
		{
			this.LogError()?.Error("Creating the D3D11 presenter failed; nothing will be presented.", error);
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
