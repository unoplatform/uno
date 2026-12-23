#nullable enable

using System;
using System.Diagnostics;
using Microsoft.UI.Dispatching;

namespace Microsoft.UI.Xaml.Media.Animation;

// The storyboard's own clock: it waits for BeginTime, and gives an iteration the length of an explicit Duration.
// Without them, a storyboard starts at once and an iteration lasts as long as its children.
public sealed partial class Storyboard
{
	private enum ClockPhase
	{
		None,
		BeginDelay,
		Iteration,
	}

	// Created by the first storyboard run that needs them.
	private Stopwatch? _clock;
	private DispatcherQueueTimer? _clockTimer;
	private ClockPhase _clockPhase;
	private TimeSpan _clockLength;
	private TimeSpan _clockOffset;

	// Changes whenever a run begins or ends, so a loop over the children can tell that a Completed handler ended its run.
	private int _runId;

	private TimeSpan BeginDelay => BeginTime is { } beginTime && beginTime > TimeSpan.Zero ? beginTime : TimeSpan.Zero;

	// MUX Reference: CParallelTimeline::GetNaturalDuration (ParallelTimeline.cpp), which also ignores Duration="Forever"
	private bool TryGetExplicitDuration(out TimeSpan duration)
	{
		var value = Duration;
		duration = value.HasTimeSpan && value.TimeSpan > TimeSpan.Zero ? value.TimeSpan : TimeSpan.Zero;
		return value.HasTimeSpan;
	}

	private void StartClock(ClockPhase phase, TimeSpan length)
	{
		_clockPhase = phase;
		_clockLength = length;
		_clockOffset = TimeSpan.Zero;
		(_clock ??= new()).Restart();
		ArmClockTimer(_clock);
	}

	private void StopClock()
	{
		_clockPhase = ClockPhase.None;
		PauseClock();
	}

	private void PauseClock()
	{
		_clock?.Stop();
		_clockTimer?.Stop();
	}

	private void ResumeClock()
	{
		if (_clockPhase != ClockPhase.None && _clock is { } clock)
		{
			clock.Start();
			ArmClockTimer(clock);
		}
	}

	private void SetClockTime(TimeSpan time)
	{
		if (_clock is { } clock)
		{
			_clockOffset = time - clock.Elapsed;

			if (clock.IsRunning)
			{
				ArmClockTimer(clock);
			}
		}
	}

	// This order can't overflow, however long the storyboard is.
	private TimeSpan GetRemainingTime(Stopwatch clock) => _clockLength - clock.Elapsed - _clockOffset;

	private void ArmClockTimer(Stopwatch clock)
	{
		if (_clockTimer is null)
		{
			_clockTimer = new DispatcherQueueTimer { IsRepeating = false };
			_clockTimer.Tick += OnClockTimerTick;
		}

		// A timer can't wait for more than 49 days. The tick arms it again when it is early.
		var remaining = Math.Clamp(GetRemainingTime(clock).Ticks, 0, TimeSpan.TicksPerDay);
		_clockTimer.Interval = TimeSpan.FromTicks(remaining);
		_clockTimer.Start();
	}

	private void OnClockTimerTick(DispatcherQueueTimer sender, object args)
	{
		if (_clock is { } clock && GetRemainingTime(clock) > TimeSpan.Zero)
		{
			ArmClockTimer(clock);
			return;
		}

		if (!IsEndedByStoryboard())
		{
			OnClockExpired();
		}
	}

	private void OnClockExpired()
	{
		if (_clockPhase == ClockPhase.BeginDelay)
		{
			StartFirstIteration();
		}
		else if (_clockLength > TimeSpan.Zero && NeedsRepeat(_activeDuration, _replayCount))
		{
			Replay();
		}
		else
		{
			// MUX Reference: CTimeline::ComputeEffectiveDuration (Timeline.cpp): a zero duration is never repeated.
			End(_clockLength, isExpired: true);
		}
	}

	private void StartFirstIteration()
	{
		StopClock();
		_activeDuration.Restart();
		Play();
	}

	/// <summary>
	/// Moves the storyboard's clock, and makes the offset, which includes BeginTime, relative to the children.
	/// </summary>
	/// <returns>False if the children have not started at that time.</returns>
	private bool SeekClock(ref TimeSpan offset)
	{
		if (_clockPhase == ClockPhase.BeginDelay)
		{
			// TODO Uno: WinUI seeks into the children too when the offset is past BeginTime. Here they start from their beginning.
			SetClockTime(offset < BeginDelay ? offset : BeginDelay);
			return false;
		}

		offset = offset > BeginDelay ? offset - BeginDelay : TimeSpan.Zero;

		if (_clockPhase == ClockPhase.Iteration)
		{
			SetClockTime(offset);
		}

		return true;
	}

	/// <summary>
	/// Whether the child has not reached its own end in the current iteration.
	/// </summary>
	private bool IsRunning(Timeline child) => child.HasListener(this);

	/// <summary>
	/// Ends the storyboard at a time of its current iteration, which its running children may outlast.
	/// </summary>
	/// <param name="isExpired">False if a parent storyboard cuts this one off, which then holds whatever its FillBehavior.</param>
	private void End(TimeSpan iterationTime, bool isExpired)
	{
		var runId = ++_runId;
		StopClock();

		for (var i = 0; i < Children.Count; i++)
		{
			var child = Children[i];
			if (!IsRunning(child))
			{
				continue;
			}

			DisposeChildRegistrations(child);
			((ITimeline)child).HoldAt(iterationTime);

			if (runId != _runId)
			{
				return;
			}
		}

		_runningChildren = 0;

		if (isExpired && FillBehavior == FillBehavior.Stop)
		{
			Stop();
			IsCutOff = true;
		}
		else
		{
			State = TimelineState.Filling;
		}

		OnCompleted();
	}

	void ITimeline.HoldAt(TimeSpan time)
	{
		var activeTime = time - BeginDelay;
		if (_clockPhase == ClockPhase.BeginDelay || activeTime < TimeSpan.Zero)
		{
			Stop();
			IsCutOff = true;
			OnCompleted();
		}
		else if (TryGetExplicitDuration(out var duration))
		{
			var isExpired = GetIterationTime(activeTime, duration, out var iterationTime);
			End(iterationTime, isExpired);
		}
		else
		{
			End(activeTime - _iterationStart, isExpired: false);
		}
	}
}
