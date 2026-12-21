using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using Uno.Foundation.Logging;
using Uno.UI;
using Uno.UI.Hosting;
using Uno.UI.Runtime.Hosting;

namespace Uno.UI.Runtime.X11;

internal partial class X11XamlRootHost
{
	private static readonly TimeSpan _renderStopTimeout = TimeSpan.FromSeconds(2);
	private static int _processExitHooked;

	private readonly AutoResetEvent _renderRequested = new(false);
	private volatile bool _renderLoopRunning = true;
	private readonly Thread _renderThread;
	private readonly FramePacer _framePacer;

	private FramePacer CreateFramePacer()
	{
		return new FramePacer(
			FeatureConfiguration.CompositionTarget.FrameRate,
			() => _renderRequested.Set());
	}

	private Thread InitRenderThread()
	{
		if (Interlocked.Exchange(ref _processExitHooked, 1) == 0)
		{
			AppDomain.CurrentDomain.ProcessExit += (_, _) => StopAllRenderLoops();
		}

		var thread = new Thread(RenderLoop)
		{
			IsBackground = true,
			Name = "X11RenderThread",
			Priority = ThreadPriority.AboveNormal
		};
		thread.Start();
		return thread;
	}

	private void RenderLoop()
	{
		while (_renderLoopRunning)
		{
			_renderRequested.WaitOne();
			_framePacer.OnFrameStart();
			_renderer?.Render();
		}
	}

	// Environment.Exit closes no window, so without this a render thread keeps drawing while native
	// teardown unloads the GL driver, and the process segfaults on exit.
	private static void StopAllRenderLoops()
	{
		List<X11XamlRootHost> hosts;
		lock (_x11WindowToXamlRootHostMutex)
		{
			hosts = _x11WindowToXamlRootHost.Values.ToList();
			foreach (var host in hosts)
			{
				host._renderLoopRunning = false;
				host._renderRequested.Set();
			}
		}

		foreach (var host in hosts)
		{
			// A host joins the window map before its render thread is created.
			if (host._renderThread is { } thread && thread != Thread.CurrentThread && !thread.Join(_renderStopTimeout))
			{
				if (typeof(X11XamlRootHost).Log().IsEnabled(LogLevel.Warning))
				{
					typeof(X11XamlRootHost).Log().Warn($"The render thread did not stop within {_renderStopTimeout.TotalSeconds}s of process exit.");
				}
			}
		}
	}

	internal void UpdateRenderTimerFps(double fps)
	{
		if (FeatureConfiguration.CompositionTarget.SetFrameRateAsScreenRefreshRate)
		{
			_framePacer.UpdateTargetFps(fps);
		}
	}

	void IXamlRootHost.InvalidateRender()
	{
		if (!_closed.Task.IsCompleted)
		{
			_framePacer.RequestFrame();
		}
	}
}
