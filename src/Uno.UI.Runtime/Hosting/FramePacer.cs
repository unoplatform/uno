using System.Diagnostics;
using Timer = System.Timers.Timer;

namespace Uno.UI.Runtime.Hosting;

/// <summary>
/// Self-correcting frame pacer that tracks absolute target timestamps
/// to eliminate accumulated timer/sleep jitter.
/// This class tracks where each frame should start in absolute time,
/// so overshoot from one frame is absorbed by shortening the next wait.
/// </summary>
/// <remarks>
/// Usage: construct with a callback, then call <see cref="RequestFrame"/>
/// to schedule the callback after the corrected interval.
/// Call <see cref="OnFrameStart"/> at the beginning of each frame.
/// </remarks>
internal class FramePacer : IDisposable
{
	private readonly Timer _timer;
	// Hosts request frames from their event threads while the window closes on another (e.g. an X11 Expose racing
	// the close), so requests and disposal are serialized and a request after disposal is a no-op.
	private readonly Lock _gate = new();
	private bool _disposed;
	private long _nextTargetTick;
	private long _targetIntervalTicks;

	/// <summary>
	/// Creates a frame pacer with an internal one-shot timer.
	/// <paramref name="onTimerElapsed"/> is invoked when it is time
	/// to start the next frame. It must not block: <see cref="RequestFrame"/>
	/// and <see cref="Dispose"/> wait for it.
	/// </summary>
	public FramePacer(double fps, Action onTimerElapsed)
	{
		_targetIntervalTicks = FpsToTicks(fps);
		_timer = new Timer { AutoReset = false, Interval = TargetIntervalMs };
		_timer.Elapsed += (_, _) =>
		{
			// Under the gate, so Dispose waits for a running callback and the host can then release what it uses.
			lock (_gate)
			{
				if (!_disposed)
				{
					onTimerElapsed();
				}
			}
		};
	}

	/// <summary>
	/// The target interval in milliseconds (read-only snapshot; thread-safe).
	/// </summary>
	public double TargetIntervalMs => Interlocked.Read(ref _targetIntervalTicks) / (double)Stopwatch.Frequency * 1000;

	/// <summary>
	/// Update the target frame rate (e.g. when the display refresh rate changes).
	/// </summary>
	public void UpdateTargetFps(double fps)
	{
		Interlocked.Exchange(ref _targetIntervalTicks, FpsToTicks(fps));
	}

	/// <summary>
	/// Schedules the timer callback after the corrected interval.
	/// </summary>
	public void RequestFrame()
	{
		var now = Stopwatch.GetTimestamp();
		var remainingMs = (Interlocked.Read(ref _nextTargetTick) - now) / (double)Stopwatch.Frequency * 1000;
		lock (_gate)
		{
			if (_disposed)
			{
				return;
			}

			_timer.Interval = Math.Clamp(remainingMs, 1, TargetIntervalMs);
			_timer.Enabled = true;
		}
	}

	/// <summary>
	/// Call at the start of each frame. Advances the absolute target time
	/// by one interval. If we've fallen behind (first frame, long stall,
	/// or no frames requested for a while), snaps forward so we don't
	/// try to "catch up" with a burst of rapid frames.
	/// </summary>
	public void OnFrameStart()
	{
		var now = Stopwatch.GetTimestamp();
		var interval = Interlocked.Read(ref _targetIntervalTicks);
		var nextTargetTick = Interlocked.Read(ref _nextTargetTick) + interval;
		if (nextTargetTick <= now)
		{
			nextTargetTick = now + interval;
		}
		Interlocked.Exchange(ref _nextTargetTick, nextTargetTick);
	}

	private static long FpsToTicks(double fps)
	{
		return (long)(Stopwatch.Frequency / fps);
	}

	public void Dispose()
	{
		lock (_gate)
		{
			_disposed = true;
			_timer.Dispose();
		}
	}
}
