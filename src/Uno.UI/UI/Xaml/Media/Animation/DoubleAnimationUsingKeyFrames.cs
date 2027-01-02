using System;
using System.Collections;
using System.Collections.Generic;
using Uno.Disposables;
using System.Text;
using System.Linq;
using Microsoft.UI.Xaml.Markup;
using Uno.Extensions;
using Windows.UI.Core;
using Uno.Foundation.Logging;
using System.Diagnostics;
using Uno.UI.Helpers.Boxes;

namespace Microsoft.UI.Xaml.Media.Animation
{
	[ContentProperty(Name = "KeyFrames")]
	public partial class DoubleAnimationUsingKeyFrames : Timeline, ITimeline, IKeyFramesProvider
	{
		private readonly Stopwatch _activeDuration = new Stopwatch();
		private bool _wasBeginScheduled;
		private bool _wasRequestedToStop;
		private int _replayCount = 1;
		private double? _startingValue;

		// The starting value of the first iteration.
		private double? _firstStartingValue;
		private double _finalValue;
		private double _initialValue;

		private List<IValueAnimator> _animators;
		private IValueAnimator _currentAnimator;

		private readonly CompositeDisposable _subscriptions = new CompositeDisposable();

		public bool EnableDependentAnimation
		{
			get => (bool)this.GetValue(EnableDependentAnimationProperty);
			set => this.SetValue(EnableDependentAnimationProperty, value);
		}
		public static DependencyProperty EnableDependentAnimationProperty { get; } =
			DependencyProperty.Register("EnableDependentAnimation", typeof(bool), typeof(DoubleAnimationUsingKeyFrames), new FrameworkPropertyMetadata(BoolBoxes.False));

		public DoubleAnimationUsingKeyFrames()
		{
			KeyFrames = new DoubleKeyFrameCollection(this, isAutoPropertyInheritanceEnabled: false);
		}

		public DoubleKeyFrameCollection KeyFrames { get; }

		internal override TimeSpan GetCalculatedDuration()
		{
			var duration = Duration;
			if (duration != Duration.Automatic)
			{
				return base.GetCalculatedDuration();
			}

			if (KeyFrames.Any())
			{
				return KeyFrameOrdering.MaxKeyTime(KeyFrames, k => k.KeyTime.TimeSpan)!.Value;
			}

			return base.GetCalculatedDuration();
		}

		void ITimeline.Begin()
		{
			// It's important to keep this line here, and not
			// inside the if (!_wasBeginScheduled)
			// If Begin(), Stop(), Begin() are called successively in sequence,
			// we want _wasRequestedToStop to be false.
			_wasRequestedToStop = false;

			if (IsThemeGenerated)
			{
				// Theme-generated keyframes carry no bindings, so start right away and read the
				// current (possibly animated) value like WinUI's CAnimation::OnBegin does.
				// WinUI registers and takes control even without keyframes (animation.cpp:592-599).
				TakeControlOfTarget();

				if (KeyFrames.Count < 1)
				{
					return;
				}

				_activeDuration.Restart();
				_replayCount = 1;

				Play();
				return;
			}

			if (!_wasBeginScheduled)
			{
				// We dispatch the begin so that we can use bindings on DoubleKeyFrame.Value from RelativeParent.
				// This works because the template bindings are executed just after the constructor.
				// WARNING: This does not allow us to bind DoubleKeyFrame.Value with ViewModel properties.

				_wasBeginScheduled = true;

				// Until then, a previous run must not show or end anything in this one.
				_currentAnimator?.Cancel();

				_ = Dispatcher.RunAsync(CoreDispatcherPriority.High, () =>
				{
					_wasBeginScheduled = false;

					if (KeyFrames.Count < 1 || // nothing to do
						_wasRequestedToStop // was requested to stop, between Begin() and dispatched here
					)
					{
						return;
					}

					_activeDuration.Restart();
					_replayCount = 1;

					//Start the animation
					Play();
				}
				);
			}
		}

		void ITimeline.Pause()
		{
			if (State == TimelineState.Paused)
			{
				return;
			}

			_currentAnimator.Pause();

			State = TimelineState.Paused;
		}

		void ITimeline.Resume()
		{
			if (State != TimelineState.Paused)
			{
				return;
			}

			_currentAnimator.Resume();

			State = TimelineState.Active;
		}

		void ITimeline.Seek(TimeSpan offset)
		{
			var msOffset = (long)offset.TotalMilliseconds;
			IValueAnimator targetAnimator = null;
			foreach (var animator in _animators)
			{
				if (msOffset < animator.Duration)
				{
					targetAnimator = animator;
					break;
				}
				msOffset -= animator.Duration;
			}

			if (targetAnimator != _currentAnimator)
			{
				_currentAnimator.Cancel();
				_currentAnimator = targetAnimator;
			}

			_currentAnimator.CurrentPlayTime = (long)offset.TotalMilliseconds; //Offset is CurrentPlayTime (starting point for animation)

			if (State == TimelineState.Active || State == TimelineState.Paused)
			{
				_ = CoreDispatcher.Main.RunAsync(
					CoreDispatcherPriority.Normal,
					() =>
					{
						if (State is TimelineState.Active or TimelineState.Paused)
						{
							OnFrame(_currentAnimator);

							_currentAnimator.Pause();
						}
					});
			}
		}

		void ITimeline.SeekAlignedToLastTick(TimeSpan offset)
		{
			// Same as Seek
			((ITimeline)this).Seek(offset);
		}

		void ITimeline.SkipToFill()
		{
			if (_wasBeginScheduled)
			{
				// Otherwise the scheduled Begin would play the animation again after it was filled.
				_wasRequestedToStop = true;
			}

			if (_currentAnimator is { IsRunning: true })
			{
				_currentAnimator.Cancel();//Stop the animator if it is running
				_startingValue = null;
			}

			SetValue(KeyFrameOrdering.LastAtMaxKeyTime(KeyFrames, k => k.KeyTime.TimeSpan)?.Value);//Set property to its final value

			OnEnd();
		}

		void ITimeline.HoldAt(TimeSpan time)
		{
			if (_wasBeginScheduled && !_wasRequestedToStop)
			{
				_wasRequestedToStop = true;

				if (KeyFrames.Count > 0)
				{
					_replayCount = 1;
					Play();
				}
			}

			if (!TryHoldAt(time, _currentAnimator, () => _animators.GetIterationLength(), playTime => _animators.GetValueAt(playTime)))
			{
				((ITimeline)this).SkipToFill();
				return;
			}

			_subscriptions.Clear();
			OnCompleted();
		}

		void ITimeline.Deactivate()
		{
			if (_currentAnimator is { IsRunning: true })
			{
				_currentAnimator.Cancel();//Stop the animator if it is running
				_startingValue = null;
			}

			State = TimelineState.Stopped;
			_wasRequestedToStop = true;
		}

		void ITimeline.Stop()
		{
			_currentAnimator?.Cancel(); // stop could be called before the initialization
			_startingValue = null;
			ClearValue();
			ReleaseControlOfTarget();

			State = TimelineState.Stopped;
			_wasRequestedToStop = true;
		}

		/// <summary>
		/// Creates a new animator and animates the view
		/// </summary>
		private void Play()
		{
			_subscriptions.Clear(); // Dispose all current animators
			InitializeAnimators(); // Create the animator

			if (!EnableDependentAnimation && this.GetIsDependantAnimation())
			{ // Don't start the animator its a dependent animation
				return;
			}

			UseHardware();//Ensure that the GPU is used for animations

			_currentAnimator = _animators.First();
			if (BeginTime.HasValue)
			{ // Set the start delay
				_currentAnimator.StartDelay = (long)BeginTime.Value.TotalMilliseconds;
			}

			if (IsThemeGenerated && (BeginTime ?? TimeSpan.Zero) <= TimeSpan.Zero)
			{
				// Write the t=0 value now: the animator only writes on its first tick, after the next render.
				// Must precede Start, as a zero-duration animator completes synchronously inside it.
				SetValue(_initialValue);
			}

			_currentAnimator.Start();
			State = TimelineState.Active;
		}

		/// <summary>
		/// Initializes the animators and
		/// </summary>
		private void InitializeAnimators()
		{
			if (_replayCount == 1 && !IsReplay)
			{
				_firstStartingValue = null;
			}

			var startingValue = _firstStartingValue ??= ComputeFromValue();

			var fromValue = startingValue;
			_initialValue = startingValue;
			double toValue;
			var previousKeyTime = TimeSpan.Zero;

			// Build the animators
			_animators = new List<IValueAnimator>(KeyFrames.Count);

			var index = 0;
			foreach (var keyFrame in KeyFrameOrdering.ByKeyTime(KeyFrames, k => k.KeyTime.TimeSpan))
			{
				toValue = keyFrame.Value;
				if (index == 0 && keyFrame.KeyTime.TimeSpan <= TimeSpan.Zero)
				{
					_initialValue = toValue;
				}
				if (index + 1 == KeyFrames.Count)
				{
					_finalValue = toValue;
				}
				var animator = AnimatorFactory.Create(this, fromValue, toValue);
				var duration = keyFrame.KeyTime.TimeSpan - previousKeyTime;
				animator.SetDuration((long)duration.TotalMilliseconds);
				animator.SetEasingFunction(keyFrame.GetEasingFunction());
				animator.DisposeWith(_subscriptions);
				_animators.Add(animator);

				// For next iteration
				fromValue = toValue;
				previousKeyTime = keyFrame.KeyTime.TimeSpan;

				if (ReportEachFrame())
				{
					//Called each frame
					animator.Update += (sender, e) =>
					{
						// A late frame must not show a value from after the end of the storyboard. The last one asks in OnAnimatorEnd.
						var current = (IValueAnimator)sender;
						if (current.IsRunning && IsEndedByStoryboard())
						{
							return;
						}

						OnFrame(current);
					};
				}

				var i = index;

				animator.AnimationEnd += (a, _) =>
				{
					// Nor may the late end of a key frame start the next one.
					if (i < KeyFrames.Count - 1 && IsEndedByStoryboard())
					{
						return;
					}

					OnFrame((IValueAnimator)a);
					OnAnimatorEnd(i);
				};
				++index;
			}
		}

		private void OnAnimatorEnd(int i)
		{
			var nextAnimatorIndex = i + 1;

			// if it's the last animation part, in the end of the DoubleAnimationUsingKeyFrames
			if (nextAnimatorIndex == KeyFrames.Count)
			{
				if (this.Log().IsEnabled(Uno.Foundation.Logging.LogLevel.Debug))
				{
					this.Log().Debug("DoubleAnimationUsingKeyFrames has ended.");
				}

				if (IsEndedByStoryboard())
				{
					return;
				}

				OnEnd();
				_startingValue = null;
			}
			else
			{
				_currentAnimator = _animators[nextAnimatorIndex];
				_currentAnimator.Start();
			}
		}

		/// <summary>
		/// Calculates the From value of the animation
		/// For simplification animations are based on to and from values
		/// </summary>
		private double ComputeFromValue() => GetDefaultTargetValue() ?? 0f;

		private double? GetDefaultTargetValue() => _startingValue ?? (double?)GetValue();

		/// <summary>
		/// Replay this animation.
		/// </summary>
		private void Replay()
		{
			_replayCount++;

			Play();
		}

		/// <summary>
		/// Replays the Animation if required, Sets the final state, Raises the Completed event.
		/// </summary>
		private void OnEnd()
		{
			_subscriptions.Clear(); // Dispose all current animators

			// If the animation was GPU based, remove the animated value
			if (NeedsRepeat(_activeDuration, _replayCount))
			{
				Replay(); // replay the animation
				return;
			}
			if (FillBehavior == FillBehavior.HoldEnd)//Two types of fill behaviors : HoldEnd - Keep displaying the last frame
			{
				HoldValue();
				State = TimelineState.Filling;
			}
			else// HoldEnd -Put back the initial state
			{
				State = TimelineState.Stopped;
				ClearValue();
				ReleaseControlOfTarget();
			}

			OnCompleted();
		}


		/// <summary>
		/// Dispose the Double animation.
		/// </summary>
		private protected override void Dispose(bool disposing)
		{
			if (disposing)
			{
				_subscriptions.Dispose();

				DisposePartial();
			}

			base.Dispose(disposing);
		}

		partial void OnFrame(IValueAnimator currentAnimator);
		partial void DisposePartial();
		partial void UseHardware();
		partial void HoldValue();


		IEnumerable IKeyFramesProvider.GetKeyFrames() => KeyFrames;

		private bool ReportEachFrame() => true;

		partial void OnFrame(IValueAnimator currentAnimator)
		{
			SetValue(currentAnimator.AnimatedValue);
		}
	}
}
