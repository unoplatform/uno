using Microsoft.UI.Xaml.Controls;
using System;
using System.Collections.Generic;
using System.Linq;
using Uno.Disposables;
using Uno.Extensions;
using Uno.Foundation.Logging;
using Microsoft.UI.Xaml.Media.Animation;
using Microsoft.UI.Xaml.Markup;
using Uno.UI;
using Uno.UI.Dispatching;
using Windows.Foundation.Collections;
using Uno.UI.DataBinding;

namespace Microsoft.UI.Xaml
{
	[ContentProperty(Name = "States")]
	public sealed partial class VisualStateGroup : DependencyObject, IXNameProvider
	{
		/// <summary>
		/// The xaml scope in force at the time the VisualStateGroup was created.
		/// </summary>
		private readonly XamlScope _xamlScope;
		private readonly SerialDisposable _parentLoadedDisposable = new();

		// VisualStateGroupContext

		// The state the group is in, or is transitioning to.
		private VisualState _activeState;

		// The last state the group reached: a running transition hasn't reached its state yet.
		private VisualState _currentState;

		// The state whose setters are applied: during a transition, still the one the transition started from.
		private VisualState _activeSettersState;

		private Storyboard _stateStoryboard;
		private Storyboard _transitionStoryboard;

		// The storyboard generated for VisualTransition.GeneratedDuration.
		private Storyboard _dynamicStoryboard;
		private int _transitionToken;

		// Whether the setters and the storyboard of the active state still wait for its transition to complete.
		private bool _isTransitionPending;
		private bool _hasActivitySinceLastLeave;

		public event VisualStateChangedEventHandler CurrentStateChanging;

		public event VisualStateChangedEventHandler CurrentStateChanged;

		public VisualStateGroup()
		{
			_xamlScope = ResourceResolver.CurrentScope;

			IsAutoPropertyInheritanceEnabled = false;
			InitializeBinder();

			this.RegisterParentChangedCallbackStrong(this, OnParentChanged);
		}

		/// <summary>
		/// Gets the state the group last reached. While a transition runs, that is the state it comes from.
		/// </summary>
		public VisualState CurrentState => _currentState;

		/// <summary>
		/// The state the group is in, or is transitioning to (VisualStateGroupContext::CurrentVisualStateIndex).
		/// </summary>
		internal VisualState ActiveState => _activeState;

		public string Name { get; internal set; }

		void IXNameProvider.SetXName(string name) => Name = name;

		#region States Dependency Property

		public IList<VisualState> States
		{
			get
			{
				var value = (IList<VisualState>)this.GetValue(StatesProperty);

				if (value == null)
				{
					// WARNING: if you remove this initialization, make sure to review 
					// the GetChildrenProviders method, which assumes that the property
					// may return null for performance reasons.
					var collection = new DependencyObjectCollection<VisualState>(parent: this, isAutoPropertyInheritanceEnabled: false);
					value = collection;

					this.SetValue(StatesProperty, value);
				}

				return value;
			}
			internal set { this.SetValue(StatesProperty, value); }
		}

		public static DependencyProperty StatesProperty { get; } =
			DependencyProperty.Register(
				"States",
				typeof(IList<VisualState>),
				typeof(VisualStateGroup),
				new FrameworkPropertyMetadata(
					defaultValue: null,
					options: FrameworkPropertyMetadataOptions.ValueInheritsDataContext,
					propertyChangedCallback: (s, e) => ((VisualStateGroup)s)?.OnStatesChanged(e)
				)
			);

		#endregion

		#region Transitions DependencyProperty

		public IList<VisualTransition> Transitions
		{
			get
			{
				var value = (IList<VisualTransition>)this.GetValue(TransitionsProperty);

				if (value == null)
				{
					value = new DependencyObjectCollection<VisualTransition>(parent: this, isAutoPropertyInheritanceEnabled: false);
					this.SetValue(TransitionsProperty, value);
				}

				return value;
			}
			internal set { this.SetValue(TransitionsProperty, value); }
		}

		public static DependencyProperty TransitionsProperty { get; } =
			DependencyProperty.Register(
				"Transitions",
				typeof(IList<VisualTransition>),
				typeof(VisualStateGroup),
				new FrameworkPropertyMetadata(
					defaultValue: null)
			);

		#endregion

		//Adds Event Handlers when collections changed
		private void OnStatesChanged(DependencyPropertyChangedEventArgs e)
		{
			if (e.OldValue is DependencyObjectCollection<VisualState> oldStates)
			{
				oldStates.VectorChanged -= VisualStateChanged;
			}

			if (e.NewValue is DependencyObjectCollection<VisualState> states)
			{
				states.VectorChanged += VisualStateChanged;
			}

			RefreshStateTriggers();
		}

		//Modifies the Owner FrameworkElement when Collection is modified
		private void VisualStateChanged(object sender, IVectorChangedEventArgs e)
		{
			OnOwnerElementChanged();
			RefreshStateTriggers();
		}

		private void OnParentChanged(object instance, object key, DependencyObjectParentChangedEventArgs args)
		{
			RefreshStateTriggers(force: true);

			_parentLoadedDisposable.Disposable = null;
			if (this.GetParent() is IFrameworkElement fe)
			{
				OnOwnerElementChanged();
				// On Skia, we match WinUI and initialize the visual triggers of a Control in
				// EmterImpl and/or InvokeApplyTemplate. Somehow the state triggers are also
				// applied when the VisualStates are being set on a non-Control. We fallback
				// to listening to Loaded to evaluate the triggers in that case.
				if (fe is not Control)
				{
					fe.Loaded += OnOwnerElementLoaded;
				}
				fe.Unloaded += OnOwnerElementUnloaded;
				_parentLoadedDisposable.Disposable = Disposable.Create(() =>
				{
					if (fe is not Control)
					{
						fe.Loaded -= OnOwnerElementLoaded;
					}
					fe.Unloaded -= OnOwnerElementUnloaded;
				});
			}
		}

		private void OnOwnerElementChanged()
		{
			ExecuteOnTriggers(t => t.OnOwnerElementChanged());
		}

		internal void OnOwnerElementLoaded(object sender, RoutedEventArgs args)
		{
			ExecuteOnTriggers(t => t.OnOwnerElementLoaded());
		}

		// VisualStateManagerActuator::InitializeStateTriggers
		internal void InitializeStateTriggers(Control owner, bool forceUpdate)
		{
			OnOwnerElementLoaded(owner, null);
			RefreshStateTriggers(forceUpdate);
		}

		private void OnOwnerElementUnloaded(object sender, RoutedEventArgs args)
		{
			ExecuteOnTriggers(t => t.OnOwnerElementUnloaded());
			SnapToEndOnLeave();
		}

		// MUX Reference: CVisualStateManager2::OnVisualStateGroupCollectionLeave, VisualStateManagerActuator::SnapToEnd
		// Outside of the tree, animations skip to their end value. A running transition ends without completing: the setters
		// and the storyboard that wait for it are dropped, and CurrentState stays the state the transition started from.
		private void SnapToEndOnLeave()
		{
			if (!_hasActivitySinceLastLeave)
			{
				return;
			}

			_hasActivitySinceLastLeave = false;
			var activeStoryboards = GetActiveStoryboards((_transitionStoryboard, _stateStoryboard, _dynamicStoryboard));
			if (_isTransitionPending)
			{
				_isTransitionPending = false;
				_transitionToken++;
			}

			// They keep their end value, also when the state changes later.
			_transitionStoryboard = null;
			_dynamicStoryboard = null;

			foreach (var storyboard in activeStoryboards)
			{
				storyboard.SkipToFillPrivate();
			}
		}

		private void ExecuteOnTriggers(Action<StateTriggerBase> action)
		{
			for (var stateIndex = 0; stateIndex < States.Count; stateIndex++)
			{
				var state = States[stateIndex];
				if (state.StateTriggersOrDefault is not { } triggers)
				{
					continue;
				}

				for (var triggerIndex = 0; triggerIndex < triggers.Count; triggerIndex++)
				{
					var trigger = triggers[triggerIndex];

					action(trigger);
				}
			}
		}

		internal void RaiseCurrentStateChanging(VisualState oldState, VisualState newState)
			=> NotifyVisualStateEvent(oldState, newState, static group => group.CurrentStateChanging);

		internal void RaiseCurrentStateChanged(VisualState oldState, VisualState newState)
			=> NotifyVisualStateEvent(oldState, newState, static group => group.CurrentStateChanged);

		// MUX Reference: CVisualStateGroup::NotifyVisualStateEvent
		private void NotifyVisualStateEvent(VisualState oldState, VisualState newState, Func<VisualStateGroup, VisualStateChangedEventHandler> getHandler)
		{
			if (this.GetParent() is not UIElement { IsActiveInVisualTree: true } || getHandler(this) is null)
			{
				return;
			}

			var control = FindFirstAncestorControl();
			VisualStateChangedEventArgs args = new() { Control = control, NewState = newState, OldState = oldState };

			// To maintain SL5 comptability, the VisualStateChanged/Changing events need to arrive with their sender set
			// to the template root, not the VSG
			object sender = control?.GetTemplateRoot() ?? (object)this;

			// CEventManager::Raise posts the event to the dispatcher (it is not raised synchronously).
			NativeDispatcher.Main.Enqueue(() => getHandler(this)?.Invoke(sender, args), NativeDispatcherPriority.Normal);
		}

		private Control FindFirstAncestorControl()
		{
			// The owner may not be an actual control, so we return the first control we find in the ancestors.
			// This matches the UWP behavior.
			return (this.GetParent() as FrameworkElement)?.FindFirstParent<Control>();
		}

		// MUX Reference: VisualStateManagerActuator::ChangeVisualState
		internal void GoToState(
			IFrameworkElement element,
			VisualState state,
			bool useTransitions,
			Action<VisualState> onStateChanged)
		{
			global::System.Diagnostics.Debug.Assert(state is null || States.Contains(state));

			if (this.Log().IsEnabled(Uno.Foundation.Logging.LogLevel.Debug))
			{
				this.Log().DebugFormat("Go to state [{0}/{1}] on [{2}]", Name, state?.Name, element);
			}

			// State triggers go back to no state at all without a transition (SynchronouslyResetToNullState).
			var transition = useTransitions && state is not null ? FindTransition(_activeState?.Name, state.Name) : null;

			// As accessing to VisualState and VisualTransition properties (Storyboard and Setters) may trigger the materialization of the VisualState,
			// we ensure that this materialization occurs only in the right resource scope.
			// Note: the "current" should have already been materialized.
			//
			// VisualState Storyboards/Setters materialized here resolve {ThemeResource} against the
			// element's own theme via ResolveOwnerTheme.
			Storyboard transitionStoryboard, destinationStoryboard;
			SetterBaseCollection previousSetters, destinationSetters;
			try
			{
				ResourceResolver.PushNewScope(_xamlScope);

				// Scope the owner's effective theme so a lazy-materialized VisualState's keyframes/setters
				// resolve the part's own theme, not the stale ambient (ResolveOwnerTheme; WinUI themes the
				// storyboard at Enter). Skipped during a theme walk — the core slot already carries the new
				// theme while the owner's per-object theme is still stale, so a re-entrant GoToState (a
				// StateTrigger flipping mid-walk) keeps the walk theme.
				var ownerIsProcessingThemeWalk = (element as DependencyObject) is DependencyObject provider
					&& provider.IsProcessingThemeWalk;
				using var themeScope = ownerIsProcessingThemeWalk
					? default
					: Uno.UI.Xaml.Core.CoreServices.Instance
						.ScopeRequestedThemeForSubTree(ThemeResolution.ResolveOwnerTheme(element as DependencyObject));

				previousSetters = _activeSettersState?.Setters;
				destinationSetters = state?.Setters;
				destinationStoryboard = state?.Storyboard;
				transitionStoryboard = transition?.Storyboard;
			}
			finally
			{
				ResourceResolver.PopScope();
			}

			// The storyboards were materialized after the element entered the tree, so they missed the theme WinUI gives
			// them at Enter (CDependencyObject::EnterImpl theme block). Without it, a later resolution of their {ThemeResource}
			// references (e.g. on Loading) falls back to the application theme, and the animations apply that value.
			if (element is DependencyObject { IsProcessingThemeWalk: false } themedOwner && themedOwner.GetTheme() is var ownerTheme && ownerTheme != Theme.None)
			{
				transitionStoryboard?.NotifyThemeChanged(ownerTheme);
				destinationStoryboard?.NotifyThemeChanged(ownerTheme);
			}

			// TODO Uno: NOT PORTED - CalculateAndMarkDynamicTimelineSteadyState. FadeInThemeAnimation and FadeOutThemeAnimation always
			// run for their full duration here. WinUI only applies their end value without transitions, or when a VisualTransition
			// was found, which then runs them instead (GenerateThemeAnimationTransitions, not ported either).

			// A zero-duration transition doesn't delay the target state: both start right away (VisualTransition::IsZeroDuration).
			var zeroDurationTransition = transition is null || transition.IsZeroDuration();

			// Completes no more transition but the one started here: an interrupted transition never reaches its state.
			var transitionToken = ++_transitionToken;
			_isTransitionPending = !zeroDurationTransition;
			_hasActivitySinceLastLeave = true;

			// If the visual transition is of a non-zero duration we'll try to build a storyboard that smoothly
			// transitions any properties that aren't explicitly transitioned in the VisualTransition's Storyboard.
			var previousStoryboards = (Transition: _transitionStoryboard, State: _stateStoryboard, Dynamic: _dynamicStoryboard);
			var dynamicStoryboard = zeroDurationTransition
				? null
				: DynamicTransitionStoryboardGenerator.GenerateDynamicTransitionAnimations(
					transition,
					GetActiveStoryboards(previousStoryboards),
					destinationStoryboard,
					ResolveSetters(element, previousSetters),
					ResolveSetters(element, destinationSetters));

			// Uno specific: updated before anything is applied, where WinUI does it once everything started. WinUI defers
			// the properties that can call into the app; here their callbacks run right away and may change the state again.
			_activeState = state;
			_stateStoryboard = destinationStoryboard;
			_transitionStoryboard = transitionStoryboard;
			_dynamicStoryboard = dynamicStoryboard;

			var pendingCallbacks = 0;
			if (!zeroDurationTransition)
			{
				// The target state starts once every storyboard of the transition completed.
				// Note: As of 2021-08-16 win 19043, if the transition is Repeat=Forever, we actually never apply the state!
				SubscribeToCompletion(dynamicStoryboard);
				if (transitionStoryboard is not null)
				{
					SubscribeToCompletion(transitionStoryboard);
				}
			}

			// Finally we're far enough along to attempt to actually start all these storyboards. These
			// actions can potentially fail if they can't resolve their TargetName properties.
			if (transitionStoryboard is not null)
			{
				StartTransitionStoryboard(transitionStoryboard);
			}

			if (zeroDurationTransition)
			{
				ApplyDestinationState();
			}

			if (dynamicStoryboard is not null && transitionToken == _transitionToken)
			{
				StartTransitionStoryboard(dynamicStoryboard);
			}

			// Finally remove the existing storyboards, starting the new storyboards ensures we do
			// a smooth handoff of the timelines.
			StopInactiveStoryboards(previousStoryboards);

			// Remove the old property setters, but not those of a property that was just (or will be) set, whether by
			// setter or storyboard.
			RemoveInactiveSetters(element, previousSetters);

			if (transitionToken != _transitionToken)
			{
				// A callback of the app changed the state meanwhile.
				return;
			}

			if (zeroDurationTransition)
			{
				// Not an active storyboard anymore: WinUI doesn't stop it when the state changes, so its values stay.
				_transitionStoryboard = null;
				CompleteTransitionToState();
			}
			else if (pendingCallbacks == 0)
			{
				FinishVisualTransition();
			}

			void SubscribeToCompletion(Storyboard storyboard)
			{
				pendingCallbacks++;
				storyboard.Completed += OnStoryboardCompleted;
			}

			void OnStoryboardCompleted(object sender, object args)
			{
				var storyboard = (Storyboard)sender;
				if (transitionToken == _transitionToken && !storyboard.IsCompletedEventFired())
				{
					// The event of an earlier run, still queued when this transition started the storyboard again.
					return;
				}

				storyboard.Completed -= OnStoryboardCompleted;

				if (transitionToken == _transitionToken && --pendingCallbacks == 0)
				{
					FinishVisualTransition();
				}
			}

			void StartTransitionStoryboard(Storyboard storyboard)
			{
				if (!AttemptStartStoryboard(storyboard) && pendingCallbacks > 0)
				{
					// It will never complete.
					storyboard.Completed -= OnStoryboardCompleted;
					pendingCallbacks--;
				}
			}

			// VisualStateManagerActuator::FinishVisualTransition
			void FinishVisualTransition()
			{
				_isTransitionPending = false;
				ApplyDestinationState();
				if (transitionToken != _transitionToken)
				{
					return;
				}

				// The new state's storyboard starts before the transition stops, for smooth handoff.
				var finishedStoryboards = (_transitionStoryboard, _stateStoryboard, _dynamicStoryboard);
				_transitionStoryboard = null;
				_dynamicStoryboard = null;
				StopInactiveStoryboards(finishedStoryboards);

				CompleteTransitionToState();
			}

			void ApplyDestinationState()
			{
				_activeSettersState = state;
				ApplySetters(element, destinationSetters);

				// TODO Uno: Uno re-enters the current state on forced trigger refreshes, where WinUI's GoToState is a no-op:
				// a running storyboard of the re-entered state keeps running rather than restarting.
				if (transitionToken == _transitionToken
					&& destinationStoryboard is not null
					&& (destinationStoryboard != previousStoryboards.State || destinationStoryboard.IsInStoppedState()))
				{
					AttemptStartStoryboard(destinationStoryboard);
				}
			}

			void CompleteTransitionToState()
			{
				var previousState = _currentState;
				_currentState = state;
				onStateChanged(previousState);
			}
		}

		/// <summary>
		/// Re-applies the setters of the current state and completes its storyboards, so the values bound
		/// in them are evaluated again. This is what WinUI does when asked, without transitions, to go
		/// to the state it is already in.
		/// </summary>
		// MUX Reference: VisualStateManagerActuator::SnapToEnd, CVisualStateManager2::GoToStateOptimizedImpl
		internal void SnapToEndAndReapplySetters(IFrameworkElement element)
		{
			if (_activeState is null)
			{
				return;
			}

			foreach (var storyboard in GetActiveStoryboards((_transitionStoryboard, _stateStoryboard, _dynamicStoryboard)))
			{
				storyboard.Complete();
			}

			_activeSettersState = _activeState;
			ApplySetters(element, _activeState.Setters, forceDeferOperation: true);
		}

		private void ApplySetters(IFrameworkElement element, SetterBaseCollection setters, bool forceDeferOperation = false)
		{
			if (setters is not { Count: > 0 } || element is null)
			{
				return;
			}

			// Setter.ApplyValue resolves {ThemeResource} setters against the element's own theme
			// (ResourceResolver.ApplyThemeResource → ResolveOwnerTheme).
			try
			{
				// Setter.ApplyValue can resolve some theme resources.
				// We need to invoke them using the right resource context.
				ResourceResolver.PushNewScope(_xamlScope);

				for (var i = 0; i < setters.Count; i++)
				{
					if (setters[i] is not Setter setter)
					{
						continue;
					}

					if (forceDeferOperation)
					{
						setter.DeferApplyValue(element, () => ReapplySetter(setter, element));
					}
					else
					{
						setter.ApplyValue(element);
						setter.EnqueueDeferredSetterOperation(element, DeferredAnimationOperation.DeferredOperation.Set, () => ReapplySetter(setter, element));
					}
				}
			}
			finally
			{
				ResourceResolver.PopScope();
			}
		}

		// VisualStateManagerActuator::SelectExistingPropertySettersToRemove and StopAndRemovePropertySetters: a property that
		// the active state sets, or that one of the running storyboards animates, takes over without going back to its base
		// value. Everything else the previous setters changed is restored.
		private void RemoveInactiveSetters(IFrameworkElement element, SetterBaseCollection previousSetters)
		{
			if (previousSetters is not { Count: > 0 } || element is null)
			{
				return;
			}

			var activeSetters = _activeState?.Setters;
			TimelineLookupList activeTimelines = null;

			for (var i = 0; i < previousSetters.Count; i++)
			{
				if (previousSetters[i] is Setter setter
					&& !(setter.TryResolveTarget(element, out var targetObject, out var targetProperty) && IsActive(targetObject, targetProperty)))
				{
					setter.ClearValue();
					setter.EnqueueDeferredSetterOperation(element, DeferredAnimationOperation.DeferredOperation.Clear);
				}
			}

			bool IsActive(DependencyObject targetObject, DependencyProperty targetProperty)
			{
				for (var i = 0; i < activeSetters?.Count; i++)
				{
					if (activeSetters[i] is Setter activeSetter
						&& activeSetter.TryResolveTarget(element, out var activeObject, out var activeProperty)
						&& ReferenceEquals(activeObject, targetObject)
						&& activeProperty == targetProperty)
					{
						return true;
					}
				}

				activeTimelines ??= new(new[] { _transitionStoryboard, _stateStoryboard, _dynamicStoryboard });
				foreach (var timeline in activeTimelines)
				{
					if (ReferenceEquals(timeline.m_do, targetObject) && timeline.m_property == targetProperty)
					{
						return true;
					}
				}

				return false;
			}
		}

		// Applies a {ThemeResource} setter again, in the resource context of the visual states.
		private void ReapplySetter(Setter setter, IFrameworkElement element)
		{
			try
			{
				ResourceResolver.PushNewScope(_xamlScope);
				setter.ApplyValue(element);
			}
			finally
			{
				ResourceResolver.PopScope();
			}
		}

		// VisualStateManagerActuator::AttemptStartStoryboard
		private bool AttemptStartStoryboard(Storyboard storyboard)
		{
			try
			{
				storyboard.BeginPrivate(true);
			}
			catch (InvalidOperationException e)
			{
				// TODO Uno: WinUI lets GoToState fail when a storyboard target can't be resolved. Uno still resolves some
				// targets lazily (x:Load, deferred elements), so the failure is logged instead.
				if (this.Log().IsEnabled(LogLevel.Warning))
				{
					this.Log().Warn($"Failed to begin a storyboard of the visual state group {Name}: {e.Message}");
				}

				return false;
			}

			// We do this next bit because of course VSM is a special snowflake and unlike when
			// Storyboards are typically started, VSM applies their first-frame values synchronously.
			Storyboard.ZeroSeekAlignedToLastTick(storyboard);

			// TODO Uno: When animations aren't enabled, WinUI skips all non-essential transition storyboards to their end frame.
			return true;
		}

		private static List<Storyboard> GetActiveStoryboards((Storyboard, Storyboard, Storyboard) storyboards)
		{
			List<Storyboard> active = new();
			Add(storyboards.Item1);
			Add(storyboards.Item2);
			Add(storyboards.Item3);
			return active;

			void Add(Storyboard storyboard)
			{
				if (storyboard is not null && !storyboard.IsInStoppedState())
				{
					active.Add(storyboard);
				}
			}
		}

		// VisualStateManagerActuator::StopAndRemoveStoryboards: stops the storyboards that don't belong to the active state.
		private void StopInactiveStoryboards((Storyboard, Storyboard, Storyboard) storyboards)
		{
			Stop(storyboards.Item1);
			Stop(storyboards.Item2);
			Stop(storyboards.Item3);

			void Stop(Storyboard storyboard)
			{
				if (storyboard is not null
					&& storyboard != _transitionStoryboard
					&& storyboard != _stateStoryboard
					&& storyboard != _dynamicStoryboard)
				{
					storyboard.StopPrivate();
				}
			}
		}

		// The resolved setters of a state, for the visual transition generator.
		private List<ResolvedVisualStateSetter> ResolveSetters(IFrameworkElement element, SetterBaseCollection setters)
		{
			var resolved = new List<ResolvedVisualStateSetter>();
			if (setters is null || element is null)
			{
				return resolved;
			}

			try
			{
				ResourceResolver.PushNewScope(_xamlScope);

				foreach (var setterBase in setters)
				{
					if (setterBase is Setter setter && setter.TryResolveVisualStateSetter(element, out var resolvedSetter))
					{
						resolved.Add(resolvedSetter);
					}
				}
			}
			finally
			{
				ResourceResolver.PopScope();
			}

			return resolved;
		}


		// MUX Reference: CVisualStateManager::GetTransition
		private VisualTransition FindTransition(string from, string to)
		{
			VisualTransition best = null;
			VisualTransition @default = null;

			// Use a scoring system:
			//      1 point if it matches the from state
			//      2 points for matching the to state (3 points for both)
			// Highest score wins (else use default transition)
			var bestScore = -1;
			foreach (var transition in Transitions)
			{
				if (transition.From.IsNullOrEmpty() && transition.To.IsNullOrEmpty())
				{
					@default = transition;
					continue;
				}

				var score = -1;
				var shouldSkip = false;

				if (string.Equals(from, transition.From, StringComparison.OrdinalIgnoreCase))
				{
					score += 1;
				}
				else if (!transition.From.IsNullOrEmpty())
				{
					// If, upon a transition having a state string that doesn't match the current state we're in,
					// we only disqualify it if it matches NO states in the VisualStateGroup.
					shouldSkip = HasState(transition.From);
				}

				if (string.Equals(to, transition.To, StringComparison.OrdinalIgnoreCase))
				{
					score += 2;
				}
				else if (!transition.To.IsNullOrEmpty())
				{
					shouldSkip = HasState(transition.To);
				}

				if (!shouldSkip && score > bestScore)
				{
					bestScore = score;
					best = transition;
				}
			}

			return best ?? @default;

			bool HasState(string name)
			{
				foreach (var state in States)
				{
					if (string.Equals(state.Name, name, StringComparison.Ordinal))
					{
						return true;
					}
				}

				return false;
			}
		}

		internal void RefreshStateTriggers(bool force = false)
		{
			// If no visual state in this group has triggers, we should not try to overwrite
			// the currently set state with "null" - skip the refresh.
			if (!HasStateTriggers())
			{
				return;
			}

			// The setters and storyboards have nothing to look their targets up from yet.
			if (this.GetParent() is not IFrameworkElement parent)
			{
				return;
			}

			var newState = GetActiveTrigger();
			var oldState = _activeState;

			var currentStateHasTriggers = oldState?.StateTriggersOrDefault is { Count: > 0 };
			if (newState is null && !currentStateHasTriggers)
			{
				// We didn't activate any trigger state, we should keep the current non-trigger state.
				return;
			}

			if (newState == oldState)
			{
				if (!force)
				{
					return;
				}
				else if (newState is null || _currentState != newState)
				{
					// There is nothing to apply again, or the transition to the state still runs.
					return;
				}
			}

			if (this.Log().IsEnabled(LogLevel.Debug))
			{
				this.Log().Debug($"[{this}].RefreshStateTriggers() activeState={newState}, oldState={oldState}");
			}

			if (newState == oldState)
			{
				GoToState(parent, newState, useTransitions: false, static _ => { });
				return;
			}

			RaiseCurrentStateChanging(_currentState, newState);

			// WinUI means to apply the initial state without transitions, but never sets VariantMap::m_isInitialEvaluation.
			GoToState(parent, newState, useTransitions: true, previousState => RaiseCurrentStateChanged(previousState, newState));
		}

		private bool HasStateTriggers()
		{
			for (var stateIndex = 0; stateIndex < States.Count; stateIndex++)
			{
				var state = States[stateIndex];
				if (state.StateTriggersOrDefault is { Count: > 0 })
				{
					return true;
				}
			}
			return false;
		}

		/// <remarks>
		/// This method is not using LINQ for performance considerations.
		/// </remarks>
		private VisualState GetActiveTrigger()
		{
			// As documented there:
			// https://docs.microsoft.com/en-us/uwp/api/windows.ui.xaml.visualstategroup#remarks
			// We're using a priority-based mechanism

			// When using StateTriggers to control visual states, the trigger engine uses the following precedence
			// rules to score triggers and determine which trigger, and the corresponding VisualState, will be active:
			//
			// 1. Custom trigger that derives from StateTriggerBase
			// 2. AdaptiveTrigger activated due to MinWindowWidth
			// 3. AdaptiveTrigger activated due to MinWindowHeight
			//
			// If there are multiple active triggers at a time that have a conflict in scoring(i.e.two active custom
			// triggers), then the first one declared in the markup file takes precedence.

			(VisualState State, double MinWidth, double MinHeight) adaptiveCandidate = (default, -1, -1);

			for (var stateIndex = 0; stateIndex < States.Count; stateIndex++)
			{
				var state = States[stateIndex];
				if (state.StateTriggersOrDefault is not { } triggers)
				{
					continue;
				}

				for (var triggerIndex = 0; triggerIndex < triggers.Count; triggerIndex++)
				{
					var trigger = triggers[triggerIndex];

					// the first active CustomTrigger is an automatic winner.
					if (trigger.CurrentPrecedence == StateTriggerPrecedence.CustomTrigger)
					{
						return state;
					}

					// between AdaptiveTriggers, they are ranked by MinWindowWidth (descending),
					// then by MinWindowHeight (descending), and finally in the declaration order.
					if (trigger.CurrentPrecedence == StateTriggerPrecedence.AdaptiveTrigger &&
						trigger is AdaptiveTrigger adaptiveTrigger)
					{
						var minWidth = adaptiveTrigger.MinWindowWidth;
						var minHeight = adaptiveTrigger.MinWindowHeight;

						// compare by MinWindowWidth first
						if (minWidth > adaptiveCandidate.MinWidth)
						{
							adaptiveCandidate = (state, minWidth, minHeight);
							break;
						}
						// compare by MinWindowHeight only if MinWindowWidth are equal
						if (minWidth == adaptiveCandidate.MinWidth &&
							minHeight > adaptiveCandidate.MinHeight)
						{
							adaptiveCandidate = (state, minWidth, minHeight);
							break;
						}
						// if MinWindowWidth and MinWindowHeight are both equal,
						// then previous candidate wins for being declared first.
					}
				}
			}

			return adaptiveCandidate.State;
		}

		public override string ToString()
			=> Name ?? $"<unnamed group {GetHashCode()}>";
	}
}
