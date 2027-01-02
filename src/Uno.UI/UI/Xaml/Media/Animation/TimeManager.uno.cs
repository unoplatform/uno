#nullable enable

using System;
using Microsoft.UI.Composition;
using Microsoft.UI.Dispatching;

namespace Microsoft.UI.Xaml.Media.Animation;

/// <summary>The part of WinUI's IFrameScheduler the timing tree uses to ask for its next tick.</summary>
internal interface IFrameScheduler
{
	/// <summary>Requests a tick in <paramref name="delayInMilliseconds"/>, or on the next frame when 0.</summary>
	void RequestAdditionalFrame(uint delayInMilliseconds);
}

partial class TimeManager
{
	private static TimeManager? _instance;

	private FrameScheduler? _frameScheduler;
	private double _lastFrameTimeInSeconds;
	private bool _hasTickedThisFrame;

	/// <summary>
	/// Whether a timer ticks while no window produces frames. The unit test host turns it off: it runs dispatched work
	/// inline, so a tick could land in the middle of any operation.
	/// </summary>
	internal static bool IsFallbackTimerEnabled { get; set; } = true;

	/// <summary>The time manager of the core (CCoreServices::GetTimeManager).</summary>
	internal static TimeManager Instance => _instance ??= new TimeManager();

	internal IFrameScheduler GetFrameScheduler() => _frameScheduler ??= new FrameScheduler(this);

	internal static void RequestAdditionalFrame(uint delayInMilliseconds = 0)
	{
		// Running timelines ask the scheduler directly, so this is always a call that waits for its tick.
		Instance.HasCallWaitingForTick = true;
		Instance.GetFrameScheduler().RequestAdditionalFrame(delayInMilliseconds);
	}

	// RefreshAlignedClock::GetLastTickTimeInSeconds: the time of the frame being produced.
	private double GetLastTickTimeInSeconds() => _lastFrameTimeInSeconds;

	// RefreshAlignedClock::GetNextTickTimeInSeconds
	private static double GetNextTickTimeInSeconds() => GetCurrentClockTimeInSeconds();

	private static double GetCurrentClockTimeInSeconds()
		=> Compositor.GetSharedCompositor().TimestampInTicks / (double)TimeSpan.TicksPerSecond;

	/// <summary>
	/// The first tick of a frame (CCoreServices::Tick, before layout).
	/// </summary>
	private void TickFrame(double frameTimeInSeconds)
	{
		// A tick outside of a frame may have moved the clock past the time of this frame.
		_lastFrameTimeInSeconds = Math.Max(frameTimeInSeconds, _lastFrameTimeInSeconds);
		_hasTickedThisFrame = true;
		HasSkippedAnimations = false;
		HasCallWaitingForTick = false;
		FrameTickCount++;

		try
		{
			Tick(newTimelinesOnly: false, GetFrameScheduler());
		}
		catch
		{
			Uno.UI.Xaml.Core.CoreServices.Instance.FlushDeferredAnimationOperationQueue(doDeferredOperation: false);
			throw;
		}

		// If there are any pending SetValue calls (queued during Tick), invoke them now (CCoreServices::Tick).
		Uno.UI.Xaml.Core.CoreServices.Instance.FlushDeferredAnimationOperationQueue();
	}

	/// <summary>
	/// Whether the last tick skipped a dependent animation, for instance because nothing uses its target yet.
	/// </summary>
	internal bool HasSkippedAnimations { get; set; }

	/// <summary>
	/// An element now uses a brush, transform, geometry or projection: a skipped animation of it can start. WinUI requests
	/// a frame for any such change; here a transform that is still the identity changes nothing on screen, so no frame comes.
	/// </summary>
	internal static void OnObjectAssociated()
	{
		if (_instance is { HasSkippedAnimations: true })
		{
			RequestAdditionalFrame();
		}
	}

	/// <summary>
	/// Ticks when a frame is produced that no timeline asked for. WinUI ticks on every frame; here that is only needed
	/// for a skipped animation, whose target may be in use by now.
	/// </summary>
	internal void TickSkippedAnimations()
	{
		if (HasSkippedAnimations && !_hasTickedThisFrame)
		{
			TickFrame(GetCurrentClockTimeInSeconds());
		}
	}

	/// <summary>
	/// The second tick of a frame, after layout: ticks the timelines begun during layout (Loaded handlers, visual state
	/// changes) so their first values are part of the frame being rendered.
	/// </summary>
	internal void TickNewTimelinesAfterLayout()
	{
		if (_hasTickedThisFrame)
		{
			_hasTickedThisFrame = false;
			Tick(newTimelinesOnly: true, GetFrameScheduler());
		}
		else if (m_pTimelineListHead != m_pTimelinePreviousHead)
		{
			// A layout pass without a frame tick before it: the clock is the one of an earlier frame.
			TickNewTimelines();
		}
	}

	/// <summary>
	/// Ticks the timelines begun since the last tick, so that tests can observe their first values without waiting for a frame.
	/// </summary>
	internal void TickNewTimelines()
	{
		// Outside of a frame the last tick time is stale: the timelines would begin in the past.
		EnsureTimeStarted();
		_lastFrameTimeInSeconds = Math.Max(GetCurrentClockTimeInSeconds(), _lastFrameTimeInSeconds);
		if (!m_lockTimeToZero)
		{
			m_rLastTickTime = _lastFrameTimeInSeconds - m_rTimeStarted;
		}

		Tick(newTimelinesOnly: true, GetFrameScheduler());
	}

	/// <summary>
	/// Whether a storyboard call takes effect on the next tick, and the number of frames ticked so far: lets the tests wait
	/// for its values, without waiting while an animation merely runs.
	/// </summary>
	internal bool HasCallWaitingForTick { get; private set; }

	internal uint FrameTickCount { get; private set; }

	/// <summary>
	/// Whether something still has to progress while no frame is produced (a hidden or minimized window): a timeline that
	/// ends, which must complete on time, or a deferred operation. A timeline that never ends waits for the frames instead.
	/// </summary>
	internal bool NeedsTickWithoutFrames()
	{
		if (Uno.UI.Xaml.Core.CoreServices.Instance.HasDeferredAnimationOperations)
		{
			return true;
		}

		for (var node = m_pTimelineListHead; node is not null; node = node.m_pNextNoRef)
		{
			if (node.m_pTimeline is { } timeline && timeline.IsInActiveState() && timeline.HasExpirationTime())
			{
				return true;
			}
		}

		return false;
	}

	private sealed class RootTimeline : Timeline
	{
	}

	/// <summary>
	/// Turns tick requests into frame-driver ticks (immediate) or timers (delayed).
	/// </summary>
	/// <remarks>
	/// Frames stop while no window shows anything (hidden or minimized), but time does not: a fallback timer ticks directly
	/// when a requested frame is overdue, so storyboards still progress and complete.
	/// </remarks>
	private sealed class FrameScheduler : IFrameScheduler
	{
		private const double FallbackTickIntervalInSeconds = 0.1;

		private readonly TimeManager _owner;
		private readonly EventHandler<long> _onFrameStarting;
		private bool _isFrameRequested;
		private double _lastTickRealTime;

		private DispatcherQueueTimer? _delayTimer;
		private double _delayTimerDueTime = double.MaxValue;

		private DispatcherQueueTimer? _fallbackTimer;

		public FrameScheduler(TimeManager owner)
		{
			_owner = owner;
			_onFrameStarting = OnFrameStarting;
		}

		public void RequestAdditionalFrame(uint delayInMilliseconds)
		{
			if (delayInMilliseconds == 0)
			{
				RequestImmediateFrame();
			}
			else
			{
				ScheduleDelayedFrame(delayInMilliseconds);
			}
		}

		private void RequestImmediateFrame()
		{
			// Also when a frame is already requested: the timer stops while only endless timelines run.
			EnsureFallbackTimer();

			_isFrameRequested = true;

			// Not cached: the frame source drops its drivers when the last window closes.
			var frameTicks = Compositor.GetSharedCompositor().FrameTicks;
			if (!frameTicks.IsSubscribed(_onFrameStarting))
			{
				frameTicks.FrameStarting += _onFrameStarting;
			}
		}

		private void OnFrameStarting(object? sender, long timestamp) => Tick(timestamp / (double)TimeSpan.TicksPerSecond);

		private void Tick(double frameTimeInSeconds)
		{
			_isFrameRequested = false;
			_lastTickRealTime = GetCurrentClockTimeInSeconds();

			try
			{
				_owner.TickFrame(frameTimeInSeconds);
			}
			catch
			{
				// The timelines behind the one that failed still need their tick.
				RequestImmediateFrame();
				throw;
			}

			if (!_isFrameRequested)
			{
				Compositor.GetSharedCompositor().FrameTicks.FrameStarting -= _onFrameStarting;
			}
		}

		private void EnsureFallbackTimer()
		{
			if (!IsFallbackTimerEnabled)
			{
				return;
			}

			if (_fallbackTimer is null)
			{
				_fallbackTimer = new DispatcherQueueTimer { IsRepeating = true, Interval = TimeSpan.FromSeconds(FallbackTickIntervalInSeconds) };
				_fallbackTimer.Tick += OnFallbackTimerTick;
			}

			if (!_fallbackTimer.IsRunning)
			{
				_lastTickRealTime = GetCurrentClockTimeInSeconds();
				_fallbackTimer.Start();
			}
		}

		private void OnFallbackTimerTick(DispatcherQueueTimer sender, object args)
		{
			if (!_isFrameRequested)
			{
				sender.Stop();
				return;
			}

			var now = GetCurrentClockTimeInSeconds();
			if (now - _lastTickRealTime >= FallbackTickIntervalInSeconds)
			{
				if (!_owner.NeedsTickWithoutFrames())
				{
					sender.Stop();
					return;
				}

				Tick(now);

				// Not part of a frame: there is no layout pass to follow.
				_owner._hasTickedThisFrame = false;
			}
		}

		private void ScheduleDelayedFrame(uint delayInMilliseconds)
		{
			var dueTime = GetCurrentClockTimeInSeconds() + delayInMilliseconds / 1000.0;
			if (_delayTimer is { IsRunning: true } && dueTime >= _delayTimerDueTime)
			{
				return;
			}

			if (_delayTimer is null)
			{
				_delayTimer = new DispatcherQueueTimer { IsRepeating = false };
				_delayTimer.Tick += OnDelayTimerTick;
			}

			_delayTimer.Stop();
			_delayTimerDueTime = dueTime;
			_delayTimer.Interval = TimeSpan.FromMilliseconds(delayInMilliseconds);
			_delayTimer.Start();
		}

		private void OnDelayTimerTick(DispatcherQueueTimer sender, object args)
		{
			_delayTimerDueTime = double.MaxValue;
			RequestImmediateFrame();
		}
	}
}
