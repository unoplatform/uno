using Uno.Extensions;
using System;
using System.Collections.Generic;
using Uno.Disposables;
using System.Text;
using System.Linq;
using Uno.Diagnostics.Eventing;
using Windows.UI.Core;
using Uno.Foundation.Logging;
using Uno.UI.DataBinding;
using System.Diagnostics;
using Uno.UI;

namespace Microsoft.UI.Xaml.Media.Animation
{
	public partial class Timeline
	{
		// Whether an animation reaches its end on time even when no frame comes (a hidden or minimized window). Only one
		// that repeats forever opts out: it would replay without frames for as long as the window stays hidden, while a
		// bounded repeat still has to raise Completed.
		internal static bool EndsWithoutFrames(RepeatBehavior repeatBehavior) => repeatBehavior.Type != RepeatBehaviorType.Forever;

		private protected partial class AnimationImplementation<T> : IDisposable where T : struct
		{
			private static readonly IEventProvider _trace = Tracing.Get(TraceProvider.Id);
			private Timeline _owner;
			private IAnimation<T> AnimationOwner => _owner as IAnimation<T>;
			private EventActivity _traceActivity;

			public static class TraceProvider
			{
				public static readonly Guid Id = Guid.Parse("{CC14F7B2-D92B-429D-81A4-E1E7A1B13D3D}");

				public const int Start = 1;
				public const int Stop = 2;
				public const int Pause = 3;
				public const int Resume = 4;
			}

			private readonly Stopwatch _activeDuration = new Stopwatch();
			private int _replayCount = 1;
			private T? _startingValue;
			private T? _endValue;

			// The starting value of the storyboard's first iteration.
			private T? _firstStartingValue;

			// Initialize the field with zero capacity, as it may stay empty more often than it is being used.
			private readonly CompositeDisposable _subscriptions = new CompositeDisposable(0);

			private IValueAnimator _animator;

			public AnimationImplementation(Timeline owner)
			{
				this._owner = owner;
			}

			private TimelineState State
			{
				get => _owner?.State ?? default(TimelineState);
				set
				{
					if (_owner != null)
					{
						_owner.State = value;
					}
				}
			}
			private TimeSpan? BeginTime => _owner?.BeginTime;
			private Duration Duration => _owner?.Duration ?? default(Duration);
			private FillBehavior FillBehavior => _owner?.FillBehavior ?? default(FillBehavior);

			private T? From => AnimationOwner?.From;
			private T? To => AnimationOwner?.To;
			private T? By => AnimationOwner?.By;
			private IEasingFunction EasingFunction => AnimationOwner?.EasingFunction;
			private bool EnableDependentAnimation => AnimationOwner?.EnableDependentAnimation ?? false;
			private BindingPath PropertyInfo => _owner?.PropertyInfo;

			private string[] GetTraceProperties() => _owner?.GetTraceProperties();

			private void ClearValue() => _owner?.ClearValue();
			private void SetValue(object value) => _owner?.SetValue(value);
			private object GetValue() => _owner?.GetValue();
			private bool NeedsRepeat(Stopwatch activeDuration, int replayCount) => _owner?.NeedsRepeat(activeDuration, replayCount) ?? false;

			public void Begin()
			{
				if (_trace.IsEnabled)
				{
					_traceActivity = _trace.WriteEventActivity(
						TraceProvider.Start,
						EventOpcode.Start,
						payload: GetTraceProperties()
					);
				}

				PropertyInfo?.CloneShareableObjectsInPath();

				_owner?.TakeControlOfTarget();

				_subscriptions.Clear(); //Dispose all and start a new

				_activeDuration.Restart();
				_replayCount = 1;

				if (_owner is { IsReplay: true })
				{
					_startingValue = _firstStartingValue;
				}

				//Start the animation
				Play();
			}

			public void Stop()
			{
				if (_trace.IsEnabled)
				{
					_trace.WriteEventActivity(
						TraceProvider.Stop,
						EventOpcode.Stop,
						_traceActivity,
						payload: GetTraceProperties()
					);
				}

				_animator?.Cancel(); // stop could be called before the initialization
				_startingValue = null;
				ClearValue();
				_owner?.ReleaseControlOfTarget();
				State = TimelineState.Stopped;
			}

			public void Resume()
			{
				if (State != TimelineState.Paused)
				{
					return;
				}

				if (_trace.IsEnabled)
				{
					_trace.WriteEventActivity(
						TraceProvider.Resume,
						EventOpcode.Send,
						_traceActivity,
						payload: GetTraceProperties()
					);
				}

				_animator.Resume();

				State = TimelineState.Active;
			}

			public void Pause()
			{
				if (State == TimelineState.Paused)
				{
					return;
				}

				if (_trace.IsEnabled)
				{
					_trace.WriteEventActivity(
						TraceProvider.Pause,
						EventOpcode.Send,
						_traceActivity,
						payload: GetTraceProperties()
					);
				}

				_animator.Pause();

				State = TimelineState.Paused;
			}

			public void Seek(TimeSpan offset)
			{
				_animator.CurrentPlayTime = (long)offset.TotalMilliseconds; //Offset is CurrentPlayTime (starting point for animation)

				if (State == TimelineState.Active || State == TimelineState.Paused)
				{
					_ = CoreDispatcher.Main.RunAsync(
						CoreDispatcherPriority.Normal,
						() =>
						{
							if (State is TimelineState.Active or TimelineState.Paused)
							{
								OnFrame();
								_animator.Pause();
							}
						});
				}
			}

			public void SeekAlignedToLastTick(TimeSpan offset)
			{
				// Same as Seek
				Seek(offset);
			}

			public void SkipToFill()
			{
				if (_animator is { IsRunning: true })
				{
					_animator.Cancel(); // Stop the animator if it is running
					_startingValue = null;
				}

				// The end of an animation without a To is relative to the value it started from. That one can't be read
				// any more: the target shows the animated value.
				SetValue(To.HasValue ? To.Value : _endValue ?? ComputeToValue());

				OnEnd();
			}

			public void Deactivate()
			{
				_animator?.Cancel(); // Stop the animator if it is running
				_startingValue = null;

				State = TimelineState.Stopped;
			}

			public void HoldAt(TimeSpan time)
			{
				if (!_owner.TryHoldAt(time, _animator, () => _animator.GetIterationLength(), playTime => _animator.GetValueAt(playTime)))
				{
					SkipToFill();
					return;
				}

				_animator?.Dispose();
				_startingValue = null;
				_owner.OnCompleted();
			}

			/// <summary>
			/// Replay this animation.
			/// </summary>
			private void Replay()
			{
				_replayCount++;

				Play();
			}

			/// <summary>
			/// Initializes the animator and Events
			/// </summary>
			private void InitializeAnimator()
			{
				_startingValue = ComputeFromValue();
				_firstStartingValue = _startingValue;

				_endValue = ComputeToValue();

				_animator = AnimatorFactory.Create(_owner, _startingValue.Value, _endValue.Value);

				_animator.SetEasingFunction(this.EasingFunction); //Set the Easing Function of the animator

				SetAnimatorDuration();//Set the duration of the animator

				_animator.DisposeWith(_subscriptions);

				if (ReportEachFrame())
				{
					//Called each frame
					_animator.Update += OnAnimatorUpdate;
				}
				else
				{
					_animator.AnimationEnd += OnAnimatorAnimationEndFrame;
				}

				//Called at the end
				_animator.AnimationEnd += OnAnimatorAnimationEnd;

				_animator.AnimationCancel += OnAnimatorCancelled;
				_animator.AnimationFailed += OnAnimatorFailed;
			}

			private void OnAnimatorAnimationEnd(object sender, EventArgs e)
			{
				if (this.Log().IsEnabled(Uno.Foundation.Logging.LogLevel.Debug))
				{
					this.Log().Debug("TimeLine has ended.");
				}

				if (_owner.IsEndedByStoryboard())
				{
					return;
				}

				OnEnd();
			}

			private void OnAnimatorAnimationEndFrame(object sender, EventArgs e) => OnFrame();

			private void OnAnimatorAnimationPause(object sender, EventArgs e) => OnFrame();

			private void OnAnimatorUpdate(object sender, EventArgs e)
			{
				// A late frame must not show a value from after the end of the storyboard. The last one asks in OnAnimatorAnimationEnd.
				if (((IValueAnimator)sender).IsRunning && _owner.IsEndedByStoryboard())
				{
					return;
				}

				OnFrame();
			}

			/// <summary>
			/// Creates a new animator and animates the view
			/// </summary>
			private void Play()
			{
				_animator?.Dispose();

				InitializeAnimator(); // Create the animator

				if (!EnableDependentAnimation && _owner.GetIsDependantAnimation())
				{ // Don't start the animator its a dependent animation
					return;
				}

				UseHardware();//Ensure that the GPU is used for animations

				if (BeginTime.HasValue)
				{ // Set the start delay
					_animator.StartDelay = (long)BeginTime.Value.TotalMilliseconds;
				}

				_animator.Start();
				State = TimelineState.Active;
			}

			/// <summary>
			/// Sets the duration of the animator.
			/// </summary>
			private void SetAnimatorDuration()
			{
				switch (Duration.Type)
				{
					case DurationType.Automatic:
						_animator.SetDuration(1000);
						//Default 1 sec animations
						break;
					case DurationType.Forever:
						_animator.SetDuration(long.MaxValue);
						//Nothing is forever, but this is pretty close
						break;
					case DurationType.TimeSpan:
						//If the duration is a timespan use it
						_animator.SetDuration((long)Duration.TimeSpan.TotalMilliseconds);
						break;
				}
			}

			/// <summary>
			/// Replays the Animation if required, Sets the final state, Raises the Completed event.
			/// </summary>
			private void OnEnd()
			{
				_animator?.Dispose();

				// If the animation was GPU based, remove the animated value

				if (NeedsRepeat(_activeDuration, _replayCount))
				{
					Replay(); // replay the animation
					return;
				}

				// There are two types of fill behaviors:
				if (FillBehavior == FillBehavior.HoldEnd) // HoldEnd: Keep displaying the last frame
				{
					State = TimelineState.Filling;
				}
				else // Stop: Put back the initial state
				{
					State = TimelineState.Stopped;

					ClearValue();
					_owner?.ReleaseControlOfTarget();
				}

				_owner.OnCompleted();
				_startingValue = null;
			}

			/// <summary>
			/// Stops the timeline when an animator failed
			/// </summary>
			private void OnAnimatorFailed(object sender, EventArgs e)
			{
				// Failed - Put back the initial state, and don't try to replay.
				State = TimelineState.Stopped;

				ClearValue();

				_owner.OnFailed();
			}

			/// <summary>
			/// Sets the final state
			/// </summary>
			private void OnAnimatorCancelled(object sender, EventArgs e)
			{
				if (this.Log().IsEnabled(Uno.Foundation.Logging.LogLevel.Debug))
				{
					this.Log().Debug("DoubleAnimation was cancelled.");
				}

				// Means the animation is stopped because the animator was cancelled.
				// This may happen either if someone stops the animation beforehand or
				// if the animator is stopped at deactivation.  This means that even though
				// we should consider the animation to be stopped, we shouldn't clear any animated
				// value in order to support deactivation scenarios.
				State = TimelineState.Stopped;
			}

			/// <summary>
			/// Calculates the From value of the animation
			/// For simplicity, animations are based on to and from values
			/// </summary>
			private T ComputeFromValue()
			{
				if (From.HasValue)
				{
					return (T)From.Value;
				}

				if (By.HasValue && To.HasValue)
				{
					return AnimationOwner.Subtract(To.Value, By.Value);
				}

				return GetDefaultTargetValue() ?? default(T);
			}

			private T? GetDefaultTargetValue()
			{
				if (_startingValue != null)
				{
					return _startingValue;
				}
				else
				{
					var value = GetValueCore();
					if (value != null)
					{
						return AnimationOwner.Convert(value);
					}
				}

				return null;
			}

			private object GetValueCore()
			{
				return GetValue();
			}

			/// <summary>
			/// Calculates the To value of the animation
			/// For simplicity, animations are based on to and from values
			/// </summary>
			private T ComputeToValue()
			{
				if (To.HasValue)
				{
					return To.Value;
				}

				if (!By.HasValue)
				{
					return GetDefaultTargetValue() ?? default;
				}

				return From.HasValue
					? AnimationOwner.Add(From.Value, By.Value)
					: AnimationOwner.Add(GetDefaultTargetValue() ?? default, By.Value);

			}

			/// <summary>
			/// Dispose the Double animation.
			/// </summary>
			public void Dispose()
			{
				_subscriptions.Dispose();

				_owner = null;

				DisposePartial();
			}

			partial void DisposePartial();

			partial void OnFrame();
			partial void UseHardware();
		}

		partial class AnimationImplementation<T>
		{
			private bool ReportEachFrame() => true;
			partial void OnFrame()
			{
				SetValue(_animator.AnimatedValue);
			}
		}
	}
}

