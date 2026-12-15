#nullable enable

using System;
using System.Threading;
using Uno.Disposables;
using Uno.Foundation.Logging;
using Uno.UI.Composition.Drawing;
using Uno.UI.Runtime;

namespace Uno.UI.Runtime.X11;

/// <summary>
/// Neutral OpenGL <see cref="ISwapChain"/> for X11: makes the window's GLX context current and hands the
/// renderer a neutral <see cref="IGLRenderTarget"/>. <see cref="Present"/> swaps buffers and releases current.
/// </summary>
internal sealed class X11OpenGLGraphicsContext : ISwapChain, IGLDeviceContext, IGraphicsContextCurrent, IX11GpuTeardownContext
{
	private const uint DefaultFramebuffer = 0; // the GLX buffer created in X11XamlRootHost, rendered directly on screen

	private readonly X11Window _x11Window;
	private X11GLRenderTarget? _target;
	private IntPtr _externalPbuffer;
	private bool _externalPbufferFailed;
	// The GLX context can be current on one thread at a time. The compositor uses it on X11RenderThread from
	// AcquireRenderTarget through Present; an external renderer (SKCanvasElement's paint hook) uses it on the UI
	// thread inside MakeCurrent(). Both sides hold this lock for the whole bind..release span, so a paint-time
	// bind waits for a present in flight instead of racing it (glXMakeCurrent silently fails while the context
	// is current elsewhere, which made the external renderer run its GL calls against no context at all).
	private readonly object _glOwnerLock = new();
	// Whether the compositor acquired a target this tick; it skips drawing entirely when there is no recorded
	// frame yet or the bounds are empty, and swapping then shows an uninitialised back buffer.
	private bool _frameAcquired;

	public X11OpenGLGraphicsContext(X11Window x11Window)
	{
		if (x11Window.glXInfo is null)
		{
			throw new NotSupportedException("The window has no GLX context; the OpenGL graphics context cannot be created.");
		}

		_x11Window = x11Window;
	}

	public GraphicsContextKind Kind => GraphicsContextKind.OpenGL;

	public Func<string, nint> GetProcAddress => X11NativeOpenGLWrapper.GetProcAddressStatic;

	// SwapBuffers leaves the default framebuffer undefined, so the frame is composed into a retained FBO this host
	// owns and blitted over at present; that copy is what carries the previous frame forward.
	public bool PreservesContents => _contentsPreserved;

	private readonly GLRetainedFramebuffer _retained = new(X11NativeOpenGLWrapper.GetProcAddressStatic);
	private bool _contentsPreserved;

	public IRenderTarget AcquireRenderTarget(int width, int height)
	{
		width = Math.Max(1, width);
		height = Math.Max(1, height);
		var glXInfo = _x11Window.glXInfo!.Value;
		Monitor.Enter(_glOwnerLock);
		try
		{
			using var lockDisposable = X11Helper.XLock(_x11Window.Display);
			MakeCurrentRaw();
			var retained = _retained.TryResize(width, height, out _contentsPreserved);
			var id = retained ? _retained.FramebufferId : DefaultFramebuffer;
			if (_target is null || _target.Width != width || _target.Height != height || _target.FramebufferId != id)
			{
				// Single-sampled: Skia's coverage AA does not need the window's multisampling, and a multisampled
				// attachment would need resolving before the blit.
				_target = new X11GLRenderTarget(width, height, retained ? 0 : glXInfo.sampleCount, retained ? _retained.StencilBits : glXInfo.stencilBits, id);
			}
			_frameAcquired = true;
			return _target;
		}
		catch
		{
			Monitor.Exit(_glOwnerLock);
			throw;
		}
	}

	public void Present()
	{
		if (!_frameAcquired)
		{
			return;
		}
		_frameAcquired = false;

		try
		{
			using var lockDisposable = X11Helper.XLock(_x11Window.Display);
			_retained.BlitToDefault();
			GlxInterface.glXSwapBuffers(_x11Window.Display, _x11Window.Window);
			GlxInterface.glXMakeCurrent(_x11Window.Display, X11Helper.None, IntPtr.Zero);
		}
		finally
		{
			Monitor.Exit(_glOwnerLock);
		}
	}

	/// <inheritdoc />
	public IDisposable MakeCurrent()
	{
		// Wait until the compositor's frame (which owns the context from AcquireRenderTarget to Present) is done:
		// a GLX context cannot be current on two threads, and glXMakeCurrent just fails while it is in use elsewhere.
		Monitor.Enter(_glOwnerLock);
		try
		{
			IntPtr previousContext = GlxInterface.glXGetCurrentContext();
			IntPtr previousDrawable = GlxInterface.glXGetCurrentDrawable();
			using (X11Helper.XLock(_x11Window.Display))
			{
				MakeCurrentExternal();
			}

			return Disposable.Create(() =>
			{
				try
				{
					using var unlockDisposable = X11Helper.XLock(_x11Window.Display);
					GlxInterface.glXMakeCurrent(_x11Window.Display, previousDrawable, previousContext);
				}
				finally
				{
					Monitor.Exit(_glOwnerLock);
				}
			});
		}
		catch
		{
			Monitor.Exit(_glOwnerLock);
			throw;
		}
	}

	/// <summary>
	/// Binds a pbuffer instead of the window. The window's default framebuffer is not a complete FBO for a
	/// context created from another visual — which is exactly what a foreign GL consumer (an external video
	/// renderer) probes first, so it silently falls back to a degraded path. A pbuffer is always complete.
	/// </summary>
	private void MakeCurrentExternal()
	{
		IntPtr pbuffer = EnsureExternalPbuffer();
		if (pbuffer != IntPtr.Zero && GlxInterface.glXMakeCurrent(_x11Window.Display, pbuffer, _x11Window.glXInfo!.Value.context))
		{
			return;
		}

		MakeCurrentRaw();
	}

	private IntPtr EnsureExternalPbuffer()
	{
		if (_externalPbuffer != IntPtr.Zero || _externalPbufferFailed)
		{
			return _externalPbuffer;
		}

		IntPtr display = _x11Window.Display;
		int[] attribs = new int[]
		{
			GlxConsts.GLX_DRAWABLE_TYPE, GlxConsts.GLX_PBUFFER_BIT,
			GlxConsts.GLX_RED_SIZE, 8,
			GlxConsts.GLX_GREEN_SIZE, 8,
			GlxConsts.GLX_BLUE_SIZE, 8,
			GlxConsts.GLX_ALPHA_SIZE, 8,
			(int)X11Helper.None,
		};

		unsafe
		{
			IntPtr* fbConfigs = GlxInterface.glXChooseFBConfig(display, XLib.XDefaultScreen(display), attribs, out int count);
			if (fbConfigs == null || count == 0)
			{
				_externalPbufferFailed = true;
				this.LogError()?.Error("glXChooseFBConfig found no pbuffer-capable config for the external GL consumer.");
				return IntPtr.Zero;
			}

			try
			{
				// The pbuffer has to belong to the same FBConfig family as the context: glXMakeCurrent silently
				// fails for a mismatched one, and then the external consumer sees no current context at all.
				for (int i = 0; i < count && _externalPbuffer == IntPtr.Zero; i++)
				{
					IntPtr pbuffer = GlxInterface.glXCreatePbuffer(display, fbConfigs[i], new[] { (int)X11Helper.None });
					if (pbuffer == IntPtr.Zero)
					{
						continue;
					}

					if (GlxInterface.glXMakeCurrent(display, pbuffer, _x11Window.glXInfo!.Value.context))
					{
						_externalPbuffer = pbuffer;
						break;
					}

					_ = GlxInterface.glXDestroyPbuffer(display, pbuffer);
				}
			}
			finally
			{
				_ = XLib.XFree((IntPtr)fbConfigs);
			}
		}

		if (_externalPbuffer == IntPtr.Zero)
		{
			_externalPbufferFailed = true;
			this.LogError()?.Error("glXCreatePbuffer produced no drawable that this context accepts.");
		}

		return _externalPbuffer;
	}

	private void MakeCurrentRaw()
	{
		if (!GlxInterface.glXMakeCurrent(_x11Window.Display, _x11Window.Window, _x11Window.glXInfo!.Value.context))
		{
			this.LogError()?.Error("glXMakeCurrent failed for the OpenGL graphics context.");
		}
	}

	public void MakeCurrentForTeardown()
	{
		using var lockDisposable = X11Helper.XLock(_x11Window.Display);
		MakeCurrentRaw();
	}

	public void Dispose()
	{
		using var lockDisposable = X11Helper.XLock(_x11Window.Display);
		// The GL objects belong to this context, so they have to go while it is still current.
		MakeCurrentRaw();
		_retained.Dispose();
		GlxInterface.glXMakeCurrent(_x11Window.Display, X11Helper.None, IntPtr.Zero);
	}

	private sealed class X11GLRenderTarget(int width, int height, int sampleCount, int stencilBits, uint framebufferId) : IGLRenderTarget
	{
		public uint FramebufferId => framebufferId;
		public int SampleCount => sampleCount;
		public int StencilBits => stencilBits;
		public int Width => width;
		public int Height => height;
		public GraphicsColorFormat ColorFormat => GraphicsColorFormat.Rgba8888;
		public void Dispose() { }
	}
}
