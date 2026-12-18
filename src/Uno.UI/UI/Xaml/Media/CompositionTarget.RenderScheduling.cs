#nullable enable
using System;
using System.Diagnostics;
using System.Threading;
using Windows.Foundation;
using Uno.Foundation.Logging;
using Uno.UI.Composition;
using Uno.UI.Composition.Drawing;
using Uno.UI.Dispatching;
using Uno.UI.Helpers;
using Uno.UI.Hosting;
using Uno.UI.Xaml.Core;

namespace Microsoft.UI.Xaml.Media;

public partial class CompositionTarget
{
	//                      +---------+            +-------------------------------------------+                                                                                   +---------------+ +-----------------------------+        +-------------------+
	//                      | Visual  |            | CompositionTargetNotNecessarilyOnUIThread |                                                                                   | IXamlRootHost | | CompositionTargetOnUIThread |        | NativeDispatcher  |
	//                      +---------+            +-------------------------------------------+                                                                                   +---------------+ +-----------------------------+        +-------------------+
	// ------------------------\ |                                       |                                                                                                                 |                        |                                 |
	// | some property changes |-|                                       |                                                                                                                 |                        |                                 |
	// |-----------------------| |                                       |                                                                                                                 |                        |                                 |
	//                           |                                       |                                                                                                                 |                        |                                 |
	//                           | RequestNewFrame                       |                                                                                                                 |                        |                                 |
	//                           |-------------------------------------->|                                                                                                                 |                        |                                 |
	//                           |                                       |                                                                                                                 |                        |                                 |
	//                           |                                       | InvalidateRender (the native platform will later call us back likely on the next monitor VSync)                 |                        |                                 |
	//                           |                                       |---------------------------------------------------------------------------------------------------------------->|                        |                                 |
	// ------------------------\ |                                       |                                                                                                                 |                        |                                 |
	// | some property changes |-|                                       |                                                                                                                 |                        |                                 |
	// |-----------------------| |                                       |                                                                                                                 |                        |                                 |
	//                           |                                       |                                                                                                                 |                        |                                 |
	//                           | RequestNewFrame                       |                                                                                                                 |                        |                                 |
	//                           |-------------------------------------->|                                                                                                                 |                        |                                 |
	//                           |        -----------------------------\ |                                                                                                                 |                        |                                 |
	//                           |        | RequestNewFrame is ignored |-|                                                                                                                 |                        |                                 |
	//                           |        |----------------------------| |                                                                                                                 |                        |                                 |
	//                           |                                       |                                                                                                                 |                        |                                 |
	//                           | RequestNewFrame                       |                                                                                                                 |                        |                                 |
	//                           |-------------------------------------->|                                                                                                                 |                        |                                 |
	//                           |        -----------------------------\ |                                                                                                                 |                        |                                 |
	//                           |        | RequestNewFrame is ignored |-|                                                                                                                 |                        |                                 |
	//                           |        |----------------------------| |                                                                                                                 |                        |                                 |
	//                           |                                       |                           ------------------------------------------------------------------------------------\ |                        |                                 |
	//                           |                                       |                           | native platform render callback in response to the previous InvalidateRender call |-|                        |                                 |
	//                           |                                       |                           |-----------------------------------------------------------------------------------| |                        |                                 |
	//                           |                                       |                                                                                                                 |                        |                                 |
	//                           |                                       |                                                                                  OnNativePlatformFrameRequested |                        |                                 |
	//                           |                                       |<----------------------------------------------------------------------------------------------------------------|                        |                                 |
	//                           |                                       |                                                                                                                 |                        |                                 |
	//                           |                                       | Draw the pixels from the last SKPicture and returns native element clip path pair generated in Render()         |                        |                                 |
	//                           |                                       |---------------------------------------------------------------------------------------------------------------->|                        |                                 |
	//                           |                                       |                                                                                                                 |                        |                                 |
	//                           |                                       | EnqueueRender (the NativeDispatcher will call us back when it thinks it's the best time to do so)               |                        |                                 |
	//                           |                                       |--------------------------------------------------------------------------------------------------------------------------------------------------------------------------->|
	//                           |                                       |                                                                                                                 |                        |                                 |
	//                           |                                       |                                                                                                                 |                        |           EnqueueRenderCallback |
	//                           |                                       |                                                                                                                 |                        |<--------------------------------|
	//                           |                                       |                                                                                                                 |           -----------\ |                                 |
	//                           |                                       |                                                                                                                 |           | Render() |-|                                 |
	//                           |                                       |                                                                                                                 |           |----------| |                                 |
	// ------------------------\ |                                       |                                                                                                                 |                        |                                 |
	// | some property changes |-|                                       |                                                                                                                 |                        |                                 |
	// |-----------------------| |                                       |                                                                                                                 |                        |                                 |
	//             ------------\ |                                       |                                                                                                                 |                        |                                 |
	//             | Repeat... |-|                                       |                                                                                                                 |                        |                                 |
	//             |-----------| |                                       |                                                                                                                 |                        |                                 |
	//                           |                                       |                                                                                                                 |                        |                                 |
	private readonly Lock _renderingStateGate = new();

	private bool _renderRequested; // only set or read under _renderingStateGate
	private bool _renderedAheadOfTime; // only set or read under _renderingStateGate
	private bool _renderRequestedAfterAheadOfTimePaint; // only set or read under _renderingStateGate
	private bool _shouldEnqueueRenderOnNextNativePlatformFrameRequested = true; // only set from the UI thread, only reset from the rendering/gpu thread

	// A frame's render can run before the layout tick that a change in the same step queued. Its record then waits for
	// that tick, which records the frame itself once layout is clean. UI thread only.
	private Action? _recordAfterLayoutTick;
	private bool _isRecordAfterLayoutTickQueued;
	private bool _hasLayoutSettledSinceDeferral;
	// Set when no tick could bring layout clean (a layout cycle): records stop waiting for it until it settles.
	private bool _isLayoutUnsettled;

	// Every host answers a request with a frame, so a request left unanswered is a host bug that would otherwise
	// leave the app silently frozen. Written from the rendering thread, read from the UI thread.
	private long _lastNativeFrameTimestamp = Stopwatch.GetTimestamp();
	private long _renderRequestTimestamp; // only set or read under _renderingStateGate
	private long _lastStalledRenderLogTimestamp;
	private int _stalledRenderReports;
	// RequestNewFrame runs on every composition property change; the stall check behind it only needs to run now and then.
	private long _nextStalledRenderCheckTick;

	private const int StalledRenderReportMs = 2000;
	private const int StalledRenderReportIntervalMs = 5000;

	/// <summary>Reports per stall, so a window the host legitimately stopped drawing (minimized) doesn't log forever.</summary>
	private const int MaxStalledRenderReports = 3;

	private bool RenderRequested
	{
		get => _renderRequested;
		set
		{
			_renderRequested = value;
			this.LogTrace()?.Trace($"CompositionTarget#{GetHashCode()} {nameof(_renderRequested)} = {_renderRequested}");
		}
	}

	void ICompositionTarget.RequestNewFrame()
	{
		// Every composition property change lands here, thousands per frame while animating, and nearly always a frame
		// is already on its way. The UI thread is the only one that clears these flags, so there it can tell without the
		// lock; another thread, or any state that needs a change, takes the path below. After an ahead-of-time paint the
		// path below asks the host on every call, which hosts rely on (WASM re-syncs the TextBox overlay), so that stays.
		if (_renderRequested && !_renderedAheadOfTime && NativeDispatcher.Main.HasThreadAccess)
		{
			ReportIfRenderRequestStalled();
			return;
		}

		var shouldEnqueue = false;
		lock (_renderingStateGate)
		{
			LogRenderState();
			AssertRenderStateMachine();
			if (!_renderedAheadOfTime && !RenderRequested)
			{
				RenderRequested = true;
				_renderRequestTimestamp = Stopwatch.GetTimestamp();
				shouldEnqueue = true;
			}
			else if (_renderedAheadOfTime)
			{
				_renderRequestedAfterAheadOfTimePaint = true;

				// Still ask for a frame. Clearing this state depends on one arriving to run the render callback,
				// and the only other request is the one the ahead-of-time paint made.
				shouldEnqueue = true;
			}
			AssertRenderStateMachine();
			LogRenderState();
		}

		if (shouldEnqueue)
		{
			AskHostForFrame();
			this.LogTrace()?.Trace($"CompositionTarget#{GetHashCode()}: {nameof(ICompositionTarget.RequestNewFrame)} invalidated render");
		}
		else
		{
			this.LogTrace()?.Trace($"CompositionTarget#{GetHashCode()}: {nameof(ICompositionTarget.RequestNewFrame)} found no need to invalidate render.");
			ReportIfRenderRequestStalled();
		}
	}

	/// <summary>
	/// Logs a render request the host has left unanswered. Only reports: re-asking or re-arming the handshake would
	/// queue a second render for a frame that is merely slow.
	/// </summary>
	private void ReportIfRenderRequestStalled()
	{
		var now = Environment.TickCount64;
		if (_stalledRenderReports >= MaxStalledRenderReports || now < Volatile.Read(ref _nextStalledRenderCheckTick))
		{
			return;
		}
		Volatile.Write(ref _nextStalledRenderCheckTick, now + 100);

		long requestTimestamp;
		lock (_renderingStateGate)
		{
			requestTimestamp = _renderRequestTimestamp;
		}

		// Measured from the request, not the last frame: an idle window gets no frames, so that would age a new request.
		var requestAgeMs = (long)Stopwatch.GetElapsedTime(requestTimestamp).TotalMilliseconds;
		if (Interlocked.Read(ref _lastNativeFrameTimestamp) >= requestTimestamp
			|| requestAgeMs < StalledRenderReportMs
			|| _stalledRenderReports >= MaxStalledRenderReports)
		{
			return;
		}

		var lastLog = Interlocked.Read(ref _lastStalledRenderLogTimestamp);
		if (lastLog != 0 && Stopwatch.GetElapsedTime(lastLog).TotalMilliseconds < StalledRenderReportIntervalMs)
		{
			return;
		}

		Interlocked.Exchange(ref _lastStalledRenderLogTimestamp, Stopwatch.GetTimestamp());
		_stalledRenderReports++;

		if (this.Log().IsEnabled(LogLevel.Warning))
		{
			this.Log().Warn(
				$"CompositionTarget#{GetHashCode()}: a render request has been outstanding for {requestAgeMs}ms with no "
				+ $"frame from the host (renderRequested={_renderRequested}, renderedAheadOfTime={_renderedAheadOfTime}, "
				+ $"requestedAfterAheadOfTimePaint={_renderRequestedAfterAheadOfTimePaint}).");
		}
	}

	/// <summary>
	/// Called once the window's host is registered. A request made before it existed latched with nobody asked, and
	/// every later request coalesces into it, so the new host is asked for the frame it is owed.
	/// </summary>
	internal void OnHostAttached()
	{
		if (IsWaitingForFrame)
		{
			AskHostForFrame();
		}
	}

	/// <summary>Whether a frame was requested, or an ahead-of-time record still waits for the frame that presents it.</summary>
	internal bool IsWaitingForFrame
	{
		get
		{
			lock (_renderingStateGate)
			{
				return RenderRequested || _renderedAheadOfTime;
			}
		}
	}

	private void AskHostForFrame()
	{
		if (ContentRoot.XamlRoot is { } xamlRoot && XamlRootMap.GetHostForRoot(xamlRoot) is { } host)
		{
			host.InvalidateRender();
		}
	}

	private void EnqueueRenderCallback()
	{
		this.LogTrace()?.Trace($"CompositionTarget#{GetHashCode()}: {nameof(EnqueueRenderCallback)}");
		NativeDispatcher.CheckThreadAccess();

		try
		{
			Interlocked.Exchange(ref _shouldEnqueueRenderOnNextNativePlatformFrameRequested, true);

			// Once per native frame, before a record this callback may make.
			SampleFrameTimestamp();

			lock (_renderingStateGate)
			{
				LogRenderState();
				AssertRenderStateMachine();
				if (_renderedAheadOfTime)
				{
					_renderedAheadOfTime = false;
					if (_renderRequestedAfterAheadOfTimePaint)
					{
						_renderRequestedAfterAheadOfTimePaint = false;
						this.LogTrace()?.Trace($"CompositionTarget#{GetHashCode()}: {nameof(EnqueueRenderCallback)}: rendered ahead of time and got a new frame request since. Doing nothing this tick and rescheduling another tick");
						((ICompositionTarget)this).RequestNewFrame();
					}
					else
					{
						this.LogTrace()?.Trace($"{nameof(EnqueueRenderCallback)}: rendered ahead of time and no new frame was requested since.");
					}
				}
				else if (RenderRequested && !TryDeferRecordToLayoutTick())
				{
					RenderRequested = false;
					this.LogTrace()?.Trace($"CompositionTarget#{GetHashCode()}: {nameof(Draw)} fired from {nameof(EnqueueRenderCallback)}");
					Render();
				}
				AssertRenderStateMachine();
				LogRenderState();
			}
		}
		finally
		{
			// One native frame, one tick: ticking from every dispatcher pump would free-run the drivers between two
			// vsyncs, sampling clock jitter into the motion and running a layout pass each time.
			// Armed even when the render throws, so a reported exception does not stop the frame loop.
			ArmFrameTick();
		}
	}

	/// <summary>
	/// Leaves the record to the pending layout tick when the tree still has layout to do, as WinUI lays out before
	/// every render walk: recording now would show what the step changed without the layout it needs.
	/// </summary>
	/// <remarks>
	/// The tick records ahead of time once layout is clean. If it could not, a record queued behind it does, so a tree
	/// whose layout never settles is still recorded every frame.
	/// </remarks>
	private bool TryDeferRecordToLayoutTick()
	{
		if (FrameRenderHelper.CanRecordFrame(ContentRoot.VisualTree.RootElement))
		{
			_isLayoutUnsettled = false;
			return false;
		}

		if (_isLayoutUnsettled || !CoreServices.IsLayoutTickPending)
		{
			return false;
		}

		_hasLayoutSettledSinceDeferral = false;
		if (!_isRecordAfterLayoutTickQueued)
		{
			_isRecordAfterLayoutTickQueued = true;
			NativeDispatcher.Main.Enqueue(_recordAfterLayoutTick ??= RecordAfterLayoutTick, NativeDispatcherPriority.Normal);
		}

		this.LogTrace()?.Trace($"CompositionTarget#{GetHashCode()}: {nameof(TryDeferRecordToLayoutTick)}: layout is pending, recording after the layout tick");
		return true;
	}

	private void RecordAfterLayoutTick()
	{
		_isRecordAfterLayoutTickQueued = false;
		if (_isHostGone)
		{
			return;
		}

		// Work queued after the tick can dirty layout again; that waits for the next tick. If no tick
		// has settled layout since the deferral, it won't settle (a layout cycle): record it as it is.
		var hasSettled = _hasLayoutSettledSinceDeferral;
		var shouldRender = false;
		lock (_renderingStateGate)
		{
			LogRenderState();
			AssertRenderStateMachine();
			if (RenderRequested && !_renderedAheadOfTime && !(hasSettled && TryDeferRecordToLayoutTick()))
			{
				RenderRequested = false;
				shouldRender = true;
			}
			AssertRenderStateMachine();
			LogRenderState();
		}

		if (shouldRender)
		{
			_isLayoutUnsettled = !hasSettled && !FrameRenderHelper.CanRecordFrame(ContentRoot.VisualTree.RootElement);
			this.LogTrace()?.Trace($"CompositionTarget#{GetHashCode()}: {nameof(RecordAfterLayoutTick)}: Calling {nameof(Draw)} (layout unsettled: {_isLayoutUnsettled})");
			Render();
		}
	}

	/// <summary>
	/// This method is called from each platform's rendering logic in response to the native windowing/composition
	/// engine's signal requesting the Uno app to draw something _right now_, usually synced to the refresh rate
	/// of the screen (e.g. Android's IRenderer.OnDrawFrame). This class does not assume that this method will only
	/// be called once per <see cref="IXamlRootHost.InvalidateRender"/> call, but the contract allows any number
	/// of repeated calls, even if no new invalidations are requested.
	/// </summary>
	internal IGeometry OnNativePlatformFrameRequested(ISwapChain swapChain, global::System.Numerics.Matrix4x4? rootTransform = null, Action<IDrawingSession>? overlay = null)
	{
		this.LogTrace()?.Trace($"CompositionTarget#{GetHashCode()}: {nameof(OnNativePlatformFrameRequested)}");

		Interlocked.Exchange(ref _lastNativeFrameTimestamp, Stopwatch.GetTimestamp());
		_stalledRenderReports = 0;

		if (Interlocked.Exchange(ref _shouldEnqueueRenderOnNextNativePlatformFrameRequested, false))
		{
			NativeDispatcher.Main.EnqueueRender(this, EnqueueRenderCallback);
		}

		// Present in a finally: a swapchain that takes a device lock in AcquireRenderTarget releases it in
		// Present, so a throwing frame would otherwise hold it forever and deadlock the next teardown.
		Rect[]? presentDamage = null;
		try
		{
			return Draw(swapChain, out presentDamage, rootTransform, overlay);
		}
		finally
		{
			swapChain.Present(presentDamage);
			RaiseFramePresented();
		}
	}

	internal void OnRenderFrameOpportunity()
	{
		// If we get an opportunity to get call Render earlier than EnqueuePaintCallback, then we do that
		// but skip the Render call in the next EnqueuePaintCallback so that overall we're still keeping
		// the rate of Render calls the same.
		NativeDispatcher.CheckThreadAccess();

		if (FrameRenderHelper.CanRecordFrame(ContentRoot.VisualTree.RootElement))
		{
			var shouldRender = false;
			lock (_renderingStateGate)
			{
				LogRenderState();
				AssertRenderStateMachine();
				if (RenderRequested && !_renderedAheadOfTime)
				{
					RenderRequested = false;
					_renderedAheadOfTime = true;
					shouldRender = true;
				}
				_isLayoutUnsettled = false;
				_hasLayoutSettledSinceDeferral = true;
				AssertRenderStateMachine();
				LogRenderState();
			}

			if (shouldRender)
			{
				this.LogTrace()?.Trace($"CompositionTarget#{GetHashCode()}: {nameof(OnRenderFrameOpportunity)}: Calling {nameof(Draw)} early ");
				Render();
			}
		}
	}

	[Conditional("DEBUG")]
	private void AssertRenderStateMachine()
	{
		lock (_renderingStateGate)
		{
			Debug.Assert(!_renderRequestedAfterAheadOfTimePaint || _renderedAheadOfTime);
			Debug.Assert(!_renderedAheadOfTime || !RenderRequested);
		}
	}

	private void LogRenderState()
	{
		if (this.Log().IsEnabled(LogLevel.Trace))
		{
			lock (_renderingStateGate)
			{
				this.Log().Trace($"CompositionTarget#{GetHashCode()}: Render state machine: {nameof(_renderRequested)} = {_renderRequested}, {nameof(_renderedAheadOfTime)} = {_renderedAheadOfTime}, {nameof(_renderRequestedAfterAheadOfTimePaint)}={_renderRequestedAfterAheadOfTimePaint}");
			}
		}
	}
}
