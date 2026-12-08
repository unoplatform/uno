#nullable enable

using System;
using System.Threading;
using Uno.Foundation.Logging;
using Uno.UI.Composition.Drawing;
using Windows.Win32.Graphics.Direct3D;
using Windows.Win32.Graphics.Direct3D11;

namespace Uno.UI.Runtime.Uwp.Rendering;

/// <summary>
/// GPU rendering: Skia draws through OpenGL ES on ANGLE, which runs on the <see cref="D3D11Presenter"/>'s own
/// device and renders into a persistent D3D11 texture. <see cref="Present"/> copies that texture to the
/// <c>CoreWindow</c> swap chain, so the 1080p cap, stretching and vsync pacing match the software path.
/// </summary>
/// <remarks>Created on the view thread; used from the render thread only, including <see cref="Dispose"/>.</remarks>
internal sealed unsafe class UwpAngleSwapChain : IUwpSwapChain, IGLDeviceContext
{
	private static readonly TimeSpan _idleFrameInterval = TimeSpan.FromMilliseconds(16);

	private readonly IUwpCoreWindowAdapter _adapter;
	private readonly D3D11Presenter _presenter;
	private readonly nint _eglDevice;
	private readonly nint _display;
	private readonly nint _config;
	private readonly nint _context;

	private ID3D11Texture2D* _texture;
	private nint _surface;
	private int _width;
	private int _height;
	private RenderTarget? _target;
	private bool _contentsPreserved;
	private bool _frameAcquired;
	private bool _presentPending;
	private bool _deviceLost;

	private UwpAngleSwapChain(IUwpCoreWindowAdapter adapter, D3D11Presenter presenter, nint eglDevice, nint display, nint config, nint context)
	{
		_adapter = adapter;
		_presenter = presenter;
		_eglDevice = eglDevice;
		_display = display;
		_config = config;
		_context = context;
	}

	/// <summary>Describes the GL stack, for the log line naming the active renderer.</summary>
	public string Description { get; private set; } = "";

	/// <summary>
	/// Creates the device, the swap chain and an ANGLE context on them, or returns <see langword="null"/> (with the
	/// reason) when any piece is missing, so negotiation falls back to software.
	/// </summary>
	public static UwpAngleSwapChain? TryCreate(IUwpCoreWindowAdapter adapter, out string? failure)
	{
		if (!AngleEgl.TryLoad(out failure))
		{
			return null;
		}

		D3D11Presenter presenter;
		try
		{
			presenter = new D3D11Presenter(adapter.CoreWindowUnknown, 1, 1);
		}
		catch (Exception e)
		{
			failure = $"no D3D11 swap chain ({e.Message})";
			return null;
		}

		if (presenter.IsWarp || presenter.FeatureLevel < D3D_FEATURE_LEVEL.D3D_FEATURE_LEVEL_10_0)
		{
			// ANGLE on WARP would only be a slower CPU renderer than Skia's own.
			failure = $"the D3D11 device is {(presenter.IsWarp ? "WARP" : presenter.FeatureLevel.ToString())}";
			presenter.Dispose();
			return null;
		}

		nint eglDevice = 0, display = 0, context = 0;
		try
		{
			eglDevice = AngleEgl.CreateDeviceANGLE(AngleEgl.EGL_D3D11_DEVICE_ANGLE, (nint)presenter.Device, null);
			if (eglDevice == 0)
			{
				throw new InvalidOperationException($"eglCreateDeviceANGLE failed ({AngleEgl.ErrorText()})");
			}

			display = AngleEgl.GetPlatformDisplayEXT(AngleEgl.EGL_PLATFORM_DEVICE_EXT, eglDevice, null);
			int major, minor;
			if (display == 0 || AngleEgl.Initialize(display, &major, &minor) != AngleEgl.EGL_TRUE)
			{
				throw new InvalidOperationException($"eglInitialize failed ({AngleEgl.ErrorText()})");
			}

			var config = ChooseConfig(display, AngleEgl.EGL_OPENGL_ES3_BIT, out var clientVersion);
			if (config == 0)
			{
				config = ChooseConfig(display, AngleEgl.EGL_OPENGL_ES2_BIT, out clientVersion);
			}

			if (config == 0)
			{
				throw new InvalidOperationException($"no EGL config ({AngleEgl.ErrorText()})");
			}

			var contextAttributes = stackalloc int[] { AngleEgl.EGL_CONTEXT_CLIENT_VERSION, clientVersion, AngleEgl.EGL_NONE };
			context = AngleEgl.CreateContext(display, config, 0, contextAttributes);
			if (context == 0)
			{
				throw new InvalidOperationException($"eglCreateContext failed ({AngleEgl.ErrorText()})");
			}

			var swapChain = new UwpAngleSwapChain(adapter, presenter, eglDevice, display, config, context);

			// Proves the whole chain (texture, pbuffer, current context) before negotiation commits to it.
			if (!swapChain.TryEnsureSurface(1, 1, out failure))
			{
				swapChain.Dispose();
				return null;
			}

			swapChain.Description =
				$"ANGLE {AngleEgl.GlString(AngleEgl.GL_VERSION)} on {AngleEgl.GlString(AngleEgl.GL_RENDERER)}, " +
				$"D3D11 feature level {presenter.FeatureLevel}";

			// Contexts are current per thread; the render thread takes it from here.
			AngleEgl.MakeCurrent(display, 0, 0, 0);
			return swapChain;
		}
		catch (Exception e)
		{
			failure = e.Message;
			if (context != 0)
			{
				AngleEgl.DestroyContext(display, context);
			}

			if (display != 0)
			{
				AngleEgl.Terminate(display);
			}

			if (eglDevice != 0)
			{
				AngleEgl.ReleaseDeviceANGLE(eglDevice);
			}

			presenter.Dispose();
			return null;
		}
	}

	private static nint ChooseConfig(nint display, int renderableType, out int clientVersion)
	{
		clientVersion = renderableType == AngleEgl.EGL_OPENGL_ES3_BIT ? 3 : 2;
		var attributes = stackalloc int[]
		{
			AngleEgl.EGL_RED_SIZE, 8,
			AngleEgl.EGL_GREEN_SIZE, 8,
			AngleEgl.EGL_BLUE_SIZE, 8,
			AngleEgl.EGL_ALPHA_SIZE, 8,
			AngleEgl.EGL_STENCIL_SIZE, 8,
			AngleEgl.EGL_SURFACE_TYPE, AngleEgl.EGL_PBUFFER_BIT,
			AngleEgl.EGL_RENDERABLE_TYPE, renderableType,
			AngleEgl.EGL_NONE,
		};

		nint config;
		int count;
		return AngleEgl.ChooseConfig(display, attributes, &config, 1, &count) == AngleEgl.EGL_TRUE && count > 0 ? config : 0;
	}

	public GraphicsContextKind Kind => GraphicsContextKind.OpenGLES;

	public long LastPresentTicks { get; private set; }

	public bool HasPendingCapture => _presenter.HasPendingCapture;

	public void FlushCapture() => _presenter.FlushCapture();

	public Func<string, nint> GetProcAddress => AngleEgl.GetProcAddress;

	// The texture outlives the frame, so only damage needs repainting until it is recreated.
	public bool PreservesContents => _contentsPreserved;

	public IRenderTarget AcquireRenderTarget(int width, int height)
	{
		width = Math.Max(1, width);
		height = Math.Max(1, height);

		var preserved = _texture is not null && width == _width && height == _height;
		if (!TryEnsureSurface(width, height, out var failure))
		{
			throw new InvalidOperationException($"The ANGLE render surface could not be created: {failure}");
		}

		_contentsPreserved = preserved;
		if (_target is null || _target.Width != width || _target.Height != height)
		{
			_target = new RenderTarget(width, height);
		}

		_frameAcquired = true;
		return _target;
	}

	public void Present()
	{
		LastPresentTicks = 0;
		if (_frameAcquired)
		{
			_frameAcquired = false;
			_presentPending = true;

			// ANGLE batches; the texture copy on the same device only sees what was flushed.
			AngleEgl.GlFlush();
		}

		if (!_presentPending || _texture is null || _deviceLost)
		{
			return;
		}

		if (!_adapter.IsVisible)
		{
			Thread.Sleep(_idleFrameInterval);
			return;
		}

		var start = System.Diagnostics.Stopwatch.GetTimestamp();
		var result = _presenter.Present(_texture, (uint)_width, (uint)_height);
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
				// Skia's GL context is bound to this device for the app's lifetime, so there is no way back.
				_deviceLost = true;
				this.LogError()?.Error("The D3D11 device under ANGLE was lost; the window stops updating. Restart the app, or force software rendering.");
				break;
		}
	}

	private bool TryEnsureSurface(int width, int height, out string? failure)
	{
		failure = null;

		if (_texture is null || width != _width || height != _height)
		{
			// Skia's surface wraps framebuffer 0 of whatever is current, so it rebuilds on the size change.
			AngleEgl.MakeCurrent(_display, 0, 0, 0);
			ReleaseSurface();

			try
			{
				_texture = _presenter.CreateRenderTexture((uint)width, (uint)height);
			}
			catch (Exception e)
			{
				failure = $"CreateTexture2D failed ({e.Message})";
				return false;
			}

			_width = width;
			_height = height;

			var attributes = stackalloc int[] { AngleEgl.EGL_WIDTH, width, AngleEgl.EGL_HEIGHT, height, AngleEgl.EGL_NONE };
			_surface = AngleEgl.CreatePbufferFromClientBuffer(_display, AngleEgl.EGL_D3D_TEXTURE_ANGLE, (nint)_texture, _config, attributes);
			if (_surface == 0)
			{
				failure = $"eglCreatePbufferFromClientBuffer failed ({AngleEgl.ErrorText()})";
				ReleaseSurface();
				return false;
			}
		}

		if (AngleEgl.MakeCurrent(_display, _surface, _surface, _context) != AngleEgl.EGL_TRUE)
		{
			failure = $"eglMakeCurrent failed ({AngleEgl.ErrorText()})";
			return false;
		}

		return true;
	}

	private void ReleaseSurface()
	{
		if (_surface != 0)
		{
			AngleEgl.DestroySurface(_display, _surface);
			_surface = 0;
		}

		if (_texture is not null)
		{
			_texture->Release();
			_texture = null;
		}
	}

	public void Dispose()
	{
		AngleEgl.MakeCurrent(_display, 0, 0, 0);
		ReleaseSurface();
		AngleEgl.DestroyContext(_display, _context);
		AngleEgl.Terminate(_display);
		AngleEgl.ReleaseDeviceANGLE(_eglDevice);
		_presenter.Dispose();
	}

	private sealed class RenderTarget(int width, int height) : IGLRenderTarget
	{
		public uint FramebufferId => 0;

		public int SampleCount => 0;

		public int StencilBits => 8;

		public int Width => width;

		public int Height => height;

		public GraphicsColorFormat ColorFormat => GraphicsColorFormat.Bgra8888;

		// Row 0 of the D3D texture is copied to the top of the back buffer as is.
		public bool IsTopDown => true;

		public void Dispose()
		{
		}
	}
}
