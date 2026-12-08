#nullable enable

using System;
using System.Diagnostics;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.UI.Composition;
using Uno.Foundation.Logging;
using Uno.UI.Composition.Drawing;
using Uno.UI.Hosting;
using CompositionTarget = Microsoft.UI.Xaml.Media.CompositionTarget;

namespace Uno.UI.Runtime.Uwp.Rendering;

/// <summary>
/// Owns the window's graphics backend and its render thread, which drives
/// <c>CompositionTarget.OnNativePlatformFrameRequested</c> into a <see cref="UwpAngleSwapChain"/> (GPU), a
/// <see cref="UwpWebGpuSwapChain"/> (when the app registers the WebGPU renderer), or into a
/// <see cref="UwpSoftwareSwapChain"/> when the GPU path is unavailable or forced off.
/// </summary>
internal sealed class UwpRenderer : IDisposable
{
	private static readonly TimeSpan _stopTimeout = TimeSpan.FromSeconds(1);
	private static readonly TimeSpan _retryDelay = TimeSpan.FromMilliseconds(16);

	private readonly IXamlRootHost _host;
	private readonly IUwpSwapChain _swapChain;
	private readonly UwpRenderStats? _stats;
	private readonly IDrawingFactory _factory;
	private readonly AutoResetEvent _frameRequested = new(false);
	private readonly Thread _thread;
	private volatile bool _disposed;

	public UwpRenderer(IXamlRootHost host, UwpHostBuilder builder)
	{
		_host = host;
		var adapter = builder.Adapter;

		var softwareReason = builder.ResolveSoftwareRenderingReason();
		string? gpuDescription = null;
		GraphicsRegistry.ContextFactory = kind => Task.FromResult<ISwapChain?>(kind switch
		{
			GraphicsContextKind.OpenGLES when softwareReason is null => CreateGpuSwapChain(adapter, ref softwareReason, ref gpuDescription),
			GraphicsContextKind.WebGpu when softwareReason is null => CreateWebGpuSwapChain(adapter, ref gpuDescription),
			GraphicsContextKind.Software => new UwpSoftwareSwapChain(adapter, Invalidate),
			_ => null,
		});
		var init = GraphicsRegistry.Initialize();
		Compositor.GetSharedCompositor().IsSoftwareRenderer = init.Context.Kind == GraphicsContextKind.Software;

		_swapChain = (IUwpSwapChain)init.Context;
		_factory = init.Renderer;

		var renderer = init.Context.Kind == GraphicsContextKind.Software
			? $"software (Skia CPU raster, {softwareReason ?? "the GPU backend declined"})"
			: $"GPU ({gpuDescription})";
		if (this.Log().IsEnabled(LogLevel.Information))
		{
			this.Log().Info($"UWP host renderer: {renderer}.");
		}

		_stats = UwpRenderStats.TryCreate(adapter.ApplicationDataRootPath);
		_stats?.Write($"--- renderer: {renderer}");

		_thread = new Thread(RenderLoop)
		{
			IsBackground = true,
			Name = "Uno UWP render thread",
		};
		_thread.Start();
	}

	private static ISwapChain? CreateGpuSwapChain(IUwpCoreWindowAdapter adapter, ref string? failureReason, ref string? description)
	{
		if (UwpAngleSwapChain.TryCreate(adapter, out var failure) is { } swapChain)
		{
			description = swapChain.Description;
			return swapChain;
		}

		failureReason = $"GPU unavailable: {failure}";
		typeof(UwpRenderer).LogWarn()?.Warn($"The UWP host can't render on the GPU ({failure}); falling back to software.");
		return null;
	}

	// Declining hands negotiation to the app's next backend (Skia, then software), so no failure reason is kept.
	private static ISwapChain? CreateWebGpuSwapChain(IUwpCoreWindowAdapter adapter, ref string? description)
	{
		if (UwpWebGpuSwapChain.TryCreate(adapter, (float)adapter.RawPixelsPerViewPixel, out var failure) is { } swapChain)
		{
			description = swapChain.Description;
			return swapChain;
		}

		typeof(UwpRenderer).LogWarn()?.Warn($"The UWP host can't render with WebGPU ({failure}).");
		return null;
	}

	/// <summary>Diagnostics hooks for the input trace: a frame was requested, a frame was rendered (render thread).</summary>
	internal Action? FrameRequested { get; set; }

	internal Action? FrameRendered { get; set; }

	/// <summary>The negotiated backend, or <see langword="null"/> until one is available.</summary>
	public IDrawingFactory? Factory => _factory;

	/// <summary>Requests a frame. Any thread; never blocks.</summary>
	public void Invalidate()
	{
		// A late request can arrive after disposal, when the event may be gone.
		if (_disposed)
		{
			return;
		}

		FrameRequested?.Invoke();

		try
		{
			_frameRequested.Set();
		}
		catch (ObjectDisposedException)
		{
		}
	}

	private void RenderLoop()
	{
		try
		{
			while (!_disposed)
			{
				_frameRequested.WaitOne();
				if (_disposed)
				{
					break;
				}

				try
				{
					Render();
				}
				catch (Exception ex)
				{
					this.LogError()?.Error("Error during UWP rendering", ex);
				}
			}
		}
		finally
		{
			// The swap chain's D3D context belongs to this thread, so it is released here.
			_swapChain.Dispose();
		}
	}

	private void Render()
	{
		// The first requests can come before the visual tree exists. Dropping one would stall rendering, because the
		// compositor latches its request until a frame runs, so wait for the tree instead.
		CompositionTarget? ct;
		while ((ct = _host.RootElement?.Visual.CompositionTarget as CompositionTarget) is null)
		{
			if (_disposed)
			{
				return;
			}

			Thread.Sleep(15);
		}

		var start = _stats is null ? 0 : Stopwatch.GetTimestamp();
		ct.OnNativePlatformFrameRequested(_swapChain);
		_stats?.OnFrame(Stopwatch.GetTimestamp() - start, _swapChain.LastPresentTicks);
		FrameRendered?.Invoke();

		// wgpu drops a frame whose back buffer it couldn't acquire in time. The offscreen still holds it, so ask again
		// rather than leave the window stale until something else changes.
		if (_swapChain is UwpWebGpuSwapChain { LastPresentSucceeded: false })
		{
			_ = Task.Delay(_retryDelay).ContinueWith(_ => Invalidate(), TaskScheduler.Default);
		}
	}

	public void Dispose()
	{
		if (_disposed)
		{
			return;
		}

		_disposed = true;
		_frameRequested.Set();

		if (_thread.Join(_stopTimeout))
		{
			_frameRequested.Dispose();
		}
		else
		{
			// Still mid-frame: it releases the swap chain itself on exit; leak the event rather than race it.
			this.LogWarn()?.Warn("The UWP render thread did not stop in time; it releases the swap chain when it exits.");
		}
	}
}
