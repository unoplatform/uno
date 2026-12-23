using Uno.Extensions;
using System;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using System.Text;
using System.Collections.Specialized;
using System.Linq;
using Microsoft.UI.Xaml.Data;
using Uno.Diagnostics.Eventing;
using Microsoft.UI.Xaml.Markup;
using System.Threading;
using Windows.UI.Core;
using Uno.Disposables;
using System.Diagnostics;
using System.Globalization;

namespace Microsoft.UI.Xaml.Media.Animation
{
	[ContentProperty(Name = "Children")]
	public sealed partial class Storyboard : Timeline, ITimeline, IAdditionalChildrenProvider, ITimelineListener
	{
		private static readonly IEventProvider _trace = Tracing.Get(TraceProvider.Id);
		private EventActivity _traceActivity;

		public static class TraceProvider
		{
			public static readonly Guid Id = Guid.Parse("{57A7F5D4-8AA9-453F-A2D5-9F9DCA48BF54}");

			public const int StoryBoard_Start = 1;
			public const int StoryBoard_Stop = 2;
			public const int StoryBoard_Pause = 3;
			public const int StoryBoard_Resume = 4;
		}

		private readonly Stopwatch _activeDuration = new Stopwatch();
		private int _replayCount = 1;
		private int _runningChildren;
		private bool _hasFillingChildren;
		private bool _hasScheduledCompletion;
		private bool _isStartingIteration;

		// The active time at which the current iteration started.
		private TimeSpan _iterationStart;

		public Storyboard()
		{
			Children = new TimelineCollection(owner: this, isAutoPropertyInheritanceEnabled: false);
		}

		public TimelineCollection Children { get; }

		#region TargetName Attached Property
		public static string GetTargetName(Timeline element) => (string)element.GetValue(TargetNameProperty);

		public static void SetTargetName(Timeline element, string name) => element.SetValue(TargetNameProperty, name);

		// Using a DependencyProperty as the backing store for TargetName.  This enables animation, styling, binding, etc...
		public static DependencyProperty TargetNameProperty
		{
			[DynamicDependency(nameof(GetTargetName))]
			[DynamicDependency(nameof(SetTargetName))]
			get;
		} = DependencyProperty.RegisterAttached(
				"TargetName",
				typeof(string),
				typeof(Storyboard),
				new FrameworkPropertyMetadata(string.Empty));
		#endregion

		#region TargetProperty Attached Property
		public static string GetTargetProperty(Timeline element) => (string)element.GetValue(TargetPropertyProperty);

		public static void SetTargetProperty(Timeline element, string path) => element.SetValue(TargetPropertyProperty, path);

		// Using a DependencyProperty as the backing store for TargetProperty.  This enables animation, styling, binding, etc...
		public static DependencyProperty TargetPropertyProperty
		{
			[DynamicDependency(nameof(GetTargetProperty))]
			[DynamicDependency(nameof(SetTargetProperty))]
			get;
		} = DependencyProperty.RegisterAttached(
				"TargetProperty",
				typeof(string),
				typeof(Storyboard),
				new FrameworkPropertyMetadata(string.Empty));
		#endregion

		public static void SetTarget(Timeline timeline, DependencyObject target) => timeline.Target = target;

		/// <summary>
		/// Explicitly sets the target using an ElementNameSubject, in case of lazy
		/// evaluation of the target element.
		/// </summary>
		public static void SetTarget(Timeline timeline, ElementNameSubject target) => timeline.SetElementNameTarget(target);

		/// <summary>
		/// Disposes event subscriptions for an <see cref="ITimeline"/>
		/// </summary>
		/// <param name="child"></param>
		private void DisposeChildRegistrations(ITimeline child)
		{
			child.UnregisterListener(this);
		}

		/// <summary>
		/// Replay this animation.
		/// </summary>
		private void Replay()
		{
			_replayCount++;

			Play();
		}

		public void Begin()
		{
			if (_trace.IsEnabled)
			{
				_traceActivity = _trace.WriteEventActivity(
					TraceProvider.StoryBoard_Start,
					EventOpcode.Start,
					payload: new[] {
						this.GetParent()?.GetType().Name,
						this.GetParent()?.GetDependencyObjectId().ToString(CultureInfo.InvariantCulture),
					}
				);
			}

			_runId++;
			StopClock();

			State = TimelineState.Active;
			_hasFillingChildren = false;
			_replayCount = 1;

			if (BeginDelay is { Ticks: > 0 } beginDelay)
			{
				// The children of a previous run must not go on, or end this one, while it waits.
				DeactivateChildren();
				StartClock(ClockPhase.BeginDelay, beginDelay);
			}
			else
			{
				StartFirstIteration();
			}
		}

		private void Play()
		{
			_iterationStart = _activeDuration.Elapsed;

			var hasExplicitDuration = TryGetExplicitDuration(out var duration);
			if (hasExplicitDuration)
			{
				StartClock(ClockPhase.Iteration, duration);
			}

			_runningChildren = Children?.Count ?? 0;
			if (_runningChildren > 0)
			{
				_isStartingIteration = true;
				for (int i = 0; i < Children.Count; i++)
				{
					ITimeline child = Children[i];

					DisposeChildRegistrations(child);

					child.RegisterListener(this);

					Children[i].BeginIteration(isReplay: _replayCount > 1 || IsReplay);
					child.Begin();
				}
				_isStartingIteration = false;
			}
			else if (!hasExplicitDuration)
			{
				_hasScheduledCompletion = true;
				_ = Dispatcher.RunAsync(CoreDispatcherPriority.Normal, () =>
				{
					_hasScheduledCompletion = false;
					if (State == TimelineState.Stopped)
					{
						// If the storyboard was force-stopped,
						// we don't stop again and don't trigger Completed.
						return;
					}

					// No children, so we complete immediately
					State = TimelineState.Stopped;
					OnCompleted();
				});
			}
		}

		public void Stop()
		{
			if (_trace.IsEnabled)
			{
				_trace.WriteEventActivity(
					eventId: TraceProvider.StoryBoard_Stop,
					opCode: EventOpcode.Stop,
					activity: _traceActivity,
					payload: new object[] { Target?.GetType().ToString(), PropertyInfo?.Path }
				);
			}

			_runId++;
			StopClock();

			State = TimelineState.Stopped;
			_hasFillingChildren = false;

			if (Children != null)
			{
				for (int i = 0; i < Children.Count; i++)
				{
					ITimeline child = Children[i];

					child.Stop();
					DisposeChildRegistrations(child);
				}
			}
			_runningChildren = 0;
		}

		public void Resume()
		{
			if (_trace.IsEnabled)
			{
				_trace.WriteEventActivity(
					eventId: TraceProvider.StoryBoard_Resume,
					opCode: EventOpcode.Send,
					activity: _traceActivity,
					payload: new object[] { Target?.GetType().ToString(), PropertyInfo?.Path }
				);
			}

			if (_hasScheduledCompletion)
			{
				return;
			}

			if (State != TimelineState.Paused)
			{
				return;
			}

			State = TimelineState.Active;
			ResumeClock();

			if (Children != null)
			{
				for (int i = 0; i < Children.Count; i++)
				{
					if (IsRunning(Children[i]))
					{
						((ITimeline)Children[i]).Resume();
					}
				}
			}
		}

		public void Pause()
		{
			if (_trace.IsEnabled)
			{
				_trace.WriteEventActivity(
					eventId: TraceProvider.StoryBoard_Pause,
					opCode: EventOpcode.Send,
					activity: _traceActivity,
					payload: new object[] { Target?.GetType().ToString(), PropertyInfo?.Path }
				);
			}

			if (_hasScheduledCompletion)
			{
				return;
			}

			if (State != TimelineState.Active)
			{
				// It has ended, or never began.
				return;
			}

			State = TimelineState.Paused;
			PauseClock();

			if (Children != null)
			{
				for (int i = 0; i < Children.Count; i++)
				{
					// A child that has ended must not be started again by Resume.
					if (IsRunning(Children[i]))
					{
						((ITimeline)Children[i]).Pause();
					}
				}
			}
		}

		public void Seek(TimeSpan offset)
		{
			if (!SeekClock(ref offset))
			{
				return;
			}

			if (Children != null)
			{
				for (int i = 0; i < Children.Count; i++)
				{
					// The storyboard's clock can go on after the end of a child.
					if (_clockPhase == ClockPhase.None || IsRunning(Children[i]))
					{
						((ITimeline)Children[i]).Seek(offset);
					}
				}
			}
		}

		// Every timeline seeks the same way for both.
		public void SeekAlignedToLastTick(TimeSpan offset) => Seek(offset);

		public void SkipToFill()
		{
			if (IsCutOff)
			{
				// It ended without a fill.
				return;
			}

			// MUX Reference: CStoryboard::CompleteInternal (storyboard.cpp): a storyboard that never expires has no fill.
			if (_clockPhase != ClockPhase.None && !HasFiniteExpiration(this))
			{
				return;
			}

			if (_clockPhase == ClockPhase.BeginDelay)
			{
				State = TimelineState.Active;
				StartFirstIteration();
			}

			if (_clockPhase == ClockPhase.Iteration)
			{
				End(_clockLength, isExpired: true);
				return;
			}

			if (Children != null)
			{
				for (int i = 0; i < Children.Count; i++)
				{
					// A child that was cut off by the end of its storyboard already shows the storyboard's fill.
					if (!Children[i].IsCutOff)
					{
						((ITimeline)Children[i]).SkipToFill();
					}
				}
			}
		}

		/// <summary>
		/// Moves a storyboard that ends to its fill values, computing them again, and stops one that never ends.
		/// </summary>
		// MUX Reference: CStoryboard::Complete (storyboard.cpp)
		internal void Complete()
		{
			if (HasFiniteExpiration(this))
			{
				EnsureKeyFrameThemeResources(this);
				SkipToFill();
			}
			else
			{
				Stop();
			}
		}

		// Like Begin, resolve the key frames for their target's theme before applying the end values. SkipToFill
		// can't do it: it also refills the storyboard during a theme walk, when the key frames already hold the new theme.
		private static void EnsureKeyFrameThemeResources(Storyboard storyboard)
		{
			var children = storyboard.Children;
			for (var i = 0; i < children.Count; i++)
			{
				switch (children[i])
				{
					case ObjectAnimationUsingKeyFrames objectAnimation:
						objectAnimation.EnsureKeyFrameThemeResources();
						break;
					case Storyboard child:
						EnsureKeyFrameThemeResources(child);
						break;
				}
			}
		}

		private static bool HasFiniteExpiration(Timeline timeline)
		{
			var storyboard = timeline as Storyboard;

			if (storyboard is not null && storyboard.TryGetExplicitDuration(out var duration) && duration == TimeSpan.Zero)
			{
				// A zero duration is never repeated.
				return true;
			}

			switch (timeline.RepeatBehavior.Type)
			{
				case RepeatBehaviorType.Forever:
					return false;
				case RepeatBehaviorType.Duration:
					return true;
			}

			switch (timeline.Duration.Type)
			{
				case DurationType.Forever when storyboard is null:
					return false;
				case DurationType.TimeSpan:
					return true;
			}

			// The duration of a storyboard is automatic then, and ends with the last child.
			if (storyboard is not null)
			{
				for (var i = 0; i < storyboard.Children.Count; i++)
				{
					if (!HasFiniteExpiration(storyboard.Children[i]))
					{
						return false;
					}
				}
			}

			return true;
		}

		void ITimeline.Deactivate() => Deactivate();

		internal void Deactivate()
		{
			_runId++;
			StopClock();

			State = TimelineState.Stopped;
			_hasFillingChildren = false;

			DeactivateChildren();
		}

		private void DeactivateChildren()
		{
			if (Children != null)
			{
				for (int i = 0; i < Children.Count; i++)
				{
					ITimeline child = Children[i];

					child.Deactivate();
					DisposeChildRegistrations(child);
				}

				_runningChildren = 0;
			}
		}

		public ClockState GetCurrentState()
		{
			switch (State)
			{
				case TimelineState.Filling:
					return ClockState.Filling;
				case TimelineState.Stopped:
					return ClockState.Stopped;
				default:
				case TimelineState.Active:
				case TimelineState.Paused:
					return ClockState.Active;
			}
		}

		public TimeSpan GetCurrentTime()
		{
			throw new NotImplementedException();
		}

		void ITimelineListener.ChildFailed(Timeline child)
		{
			DisposeChildRegistrations(child);

			Interlocked.Decrement(ref _runningChildren);

			// OnFailed is not called here because it relates to an individual
			// child, where completed relates to all children being completed.
		}

		bool ITimelineListener.ChildEnding(Timeline child)
		{
			if (IsEndedByStoryboard())
			{
				return true;
			}

			if (_clockPhase == ClockPhase.Iteration && _clock is { } clock && GetRemainingTime(clock) <= TimeSpan.Zero)
			{
				// A child can end while it begins. The timer ends the storyboard then, once every child has begun.
				if (!_isStartingIteration)
				{
					OnClockExpired();
				}

				return true;
			}

			return false;
		}

		void ITimelineListener.ChildCompleted(Timeline child)
		{
			DisposeChildRegistrations(child);

			Interlocked.Decrement(ref _runningChildren);
			_hasFillingChildren |= (child.FillBehavior != FillBehavior.Stop);

			if (_runningChildren == 0 && _clockPhase == ClockPhase.None)
			{
				if (NeedsRepeat(_activeDuration, _replayCount))
				{
					Replay(); // replay the animation
					return;
				}
				if (State == TimelineState.Active)
				{
					State = _hasFillingChildren ? TimelineState.Filling : TimelineState.Stopped;
				}

				OnCompleted();
			}
		}

		private protected override void Dispose(bool disposing)
		{
			base.Dispose(disposing);

			StopClock();

			if (Children != null)
			{
				for (int i = 0; i < Children.Count; i++)
				{
					Children[i].Dispose();
				}
			}
		}

		IEnumerable<DependencyObject> IAdditionalChildrenProvider.GetAdditionalChildObjects() => Children;

		private protected override void OnThemeChanged()
		{
			if (State == TimelineState.Filling)
			{
				// If we're filling, reapply the fill to reapply values that may have changed with the app theme
				SkipToFill();
			}
		}
	}
}
