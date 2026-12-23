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
		private bool _hasScheduledCompletion;
		private bool _hasEndedWhilePaused;

		// Changes whenever a run begins or ends, so a loop over the children can tell that its run is over.
		private int _runVersion;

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

			_runVersion++;
			State = TimelineState.Active;
			_replayCount = 1;
			_activeDuration.Restart();

			Play();
		}

		private void Play()
		{
			_hasEndedWhilePaused = false;
			_runningChildren = Children?.Count ?? 0;
			if (_runningChildren > 0)
			{
				for (int i = 0; i < Children.Count; i++)
				{
					ITimeline child = Children[i];

					DisposeChildRegistrations(child);

					child.RegisterListener(this);

					child.Begin();
				}
			}
			else
			{
				_hasScheduledCompletion = true;
				_ = Dispatcher.RunAsync(CoreDispatcherPriority.Normal, () =>
				{
					_hasScheduledCompletion = false;
					if (State != TimelineState.Active)
					{
						// If the storyboard was force-stopped, or already completed by an earlier Begin,
						// we don't end it again and don't trigger Completed.
						return;
					}

					// No children, so we complete immediately
					State = FillBehavior == FillBehavior.Stop ? TimelineState.Stopped : TimelineState.Filling;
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

			StopCore();
		}

		private void StopCore()
		{
			_runVersion++;
			_hasEndedWhilePaused = false;
			State = TimelineState.Stopped;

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

			if (_hasScheduledCompletion || State != TimelineState.Paused)
			{
				return;
			}

			if (_hasEndedWhilePaused)
			{
				// TODO Uno: WinUI only ends it once its original duration has elapsed.
				// The flag stays set until it ends, so pausing it again in between keeps it pending.
				State = TimelineState.Active;
				var runVersion = _runVersion;
				_ = Dispatcher.RunAsync(CoreDispatcherPriority.Normal, () =>
				{
					if (runVersion == _runVersion && State == TimelineState.Active && _hasEndedWhilePaused)
					{
						_hasEndedWhilePaused = false;
						End();
					}
				});
				return;
			}

			if (Children != null && Children.Count > 0)
			{
				State = TimelineState.Active;

				for (int i = 0; i < Children.Count; i++)
				{
					ITimeline child = Children[i];

					child.Resume();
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

			// MUX Reference storyboard.cpp (CStoryboard::PausePrivate), tag winui3/release/2.5.4-experimental, commit 7b1270934:
			// a stopped storyboard is ignored. Pausing an ended (filling) one has no visible effect on WinUI (Given_Storyboard runtime tests).
			if (_hasScheduledCompletion || State != TimelineState.Active)
			{
				return;
			}

			State = TimelineState.Paused;

			if (_hasEndedWhilePaused)
			{
				// Resumed but not ended yet: its children are done, so only the next Resume ends it.
				return;
			}

			if (Children != null)
			{
				for (int i = 0; i < Children.Count; i++)
				{
					ITimeline child = Children[i];

					child.Pause();
				}
			}
		}

		public void Seek(TimeSpan offset)
		{
			if (Children != null)
			{
				for (int i = 0; i < Children.Count; i++)
				{
					ITimeline child = Children[i];

					child.Seek(offset);
				}
			}
		}

		public void SeekAlignedToLastTick(TimeSpan offset)
		{
			if (Children != null)
			{
				for (int i = 0; i < Children.Count; i++)
				{
					ITimeline child = Children[i];

					child.SeekAlignedToLastTick(offset);
				}
			}
		}
		public void SkipToFill()
		{
			if (State == TimelineState.Stopped && FillBehavior == FillBehavior.Stop)
			{
				// There is no fill to skip to, whether the storyboard ended, was stopped or never began.
				// TODO Uno: WinUI ignores this on any stopped storyboard (CStoryboard::SkipToFill, storyboard.cpp), see Timeline.SetValue.
				return;
			}

			if (Children != null)
			{
				// Skipping the last running child ends the storyboard, and Completed may begin it again.
				// The children after it have already ended, and must not write their values anymore.
				var runVersion = _runVersion;
				for (int i = 0; i < Children.Count && runVersion == _runVersion; i++)
				{
					ITimeline child = Children[i];

					child.SkipToFill();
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
			switch (timeline.RepeatBehavior.Type)
			{
				case RepeatBehaviorType.Forever:
					return false;
				case RepeatBehaviorType.Duration:
					return true;
			}

			switch (timeline.Duration.Type)
			{
				case DurationType.Forever:
					return false;
				case DurationType.TimeSpan:
					return true;
			}

			// An automatic duration ends with the last child.
			if (timeline is Storyboard storyboard)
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

		internal void Deactivate()
		{
			State = TimelineState.Stopped;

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

		internal void TurnOverAnimationsTo(Storyboard storyboard)
		{
			var affectedProperties = storyboard.Children.TargetedProperties;

			for (int i = 0; i < Children.Count; i++)
			{
				var child = Children[i];

				var id = child.GetTimelineTargetFullName();

				if (affectedProperties.Contains(id))
				{
					((ITimeline)child).Deactivate();
				}
				else
				{
					((ITimeline)child).Stop();
				}
			}

			State = TimelineState.Stopped;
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

		void ITimelineListener.ChildCompleted(Timeline child)
		{
			DisposeChildRegistrations(child);

			Interlocked.Decrement(ref _runningChildren);

			if (_runningChildren == 0)
			{
				if (NeedsRepeat(_activeDuration, _replayCount))
				{
					Replay(); // replay the animation
					return;
				}

				if (State == TimelineState.Paused)
				{
					// SkipToFill on a paused storyboard: it keeps its end values and ends once resumed.
					_hasEndedWhilePaused = true;
					return;
				}

				End();
			}
		}

		private void End()
		{
			_runVersion++;
			if (State == TimelineState.Active)
			{
				if (FillBehavior == FillBehavior.Stop)
				{
					// MUX Reference Timeline.cpp (CTimeline::ComputeCurrentClockState) and TimelineGroup.cpp (CTimelineGroup::FinalizeIteration),
					// tag winui3/release/2.5.4-experimental, commit 7b1270934
					// The children release their values whatever their own FillBehavior, before Completed is raised.
					StopCore();
				}
				else
				{
					State = TimelineState.Filling;
				}
			}

			OnCompleted();
		}

		private protected override void Dispose(bool disposing)
		{
			base.Dispose(disposing);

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
