using System;
using System.Collections.Generic;
using System.Diagnostics;
using Uno.Disposables;
using System.Text;
using Microsoft.UI.Xaml.Input;
using Windows.UI.Core;
using System.Threading.Tasks;
using Uno.Foundation.Logging;
using Uno.UI;
using Uno.UI.Xaml.Core;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Automation.Peers;
using Windows.Devices.Input;

namespace Microsoft.UI.Xaml.Controls.Primitives
{
	public partial class SelectorItem : ContentControl
	{
		private static class CommonStates
		{
			public const string Selected = "Selected";
			public const string Normal = "Normal";
			public const string Over = "PointerOver";
			public const string Pressed = "Pressed";
			public const string OverSelected = "PointerOverSelected"; // "SelectedPointerOver" for ListBoxItem, ComboBoxItem and PivotHeaderItem
			public const string PressedSelected = "PressedSelected"; // "SelectedPressed" for ListBoxItem, ComboBoxItem and PivotHeaderItem
																	 // On ListViewItem and GridViewItem we also have this state declared in default style,
																	 // however it seems to never been activated
																	 // public const string OverPressed = "PointerOverPressed";
		}

		private static class DisabledStates
		{
			public const string Enabled = "Enabled";
			public const string Disabled = "Disabled";
		}

		private static class MultiSelectStates
		{
			public const string MultiSelectEnabled = "MultiSelectEnabled";
			public const string MultiSelectDisabled = "MultiSelectDisabled";
		}

		private enum ManipulationUpdateKind
		{
			None = 0,
			Begin,
			End,
			Clicked
		}

		private static readonly Stopwatch _chronometer = Stopwatch.StartNew();

		/// <summary>
		/// Delay time before setting the pressed state of an item to false, to allow time for the Pressed visual state to be drawn and perceived.
		/// </summary>
		private static readonly TimeSpan MinTimeBetweenPressStates = TimeSpan.FromMilliseconds(100);

		/// <summary>
		/// Whether the SelectorItem will handle touches. This can be set to false for compatibility with controls where the parent
		/// handles touches (ComboBox-Android, legacy ListView/GridView).
		/// </summary>
		internal bool ShouldHandlePressed { get; set; } = true;

		private bool IsListViewBaseItem => this is ListViewBaseItem;

		/// <remarks>
		/// Ensure that the ContentControl will create its children even
		/// if it has no parent view. This is critical for the recycling panels,
		/// where the content is databound before being assigned to its
		/// parent and displayed.
		/// </remarks>
		protected override bool CanCreateTemplateWithoutParent { get; } = true;

		private string _currentState;
		private uint _goToStateRequest;
		private TimeSpan _pauseStateUpdateUntil;
		private bool _canRaiseClickOnPointerRelease;
		private (PointerIdentifier Pointer, ulong Timestamp) _clickPress;
		// The pointer whose press reached the item unhandled, i.e. which no child took.
		private PointerIdentifier? _pressOnItem;

		protected SelectorItem()
		{
			AddHandler(ManipulationStartedEvent, _onManipulationStarted, handledEventsToo: true);

			// We subscribe with handledEventsToo in order to clean up state even if the "originalSource"
			// of a PointerPressed is a child that captures the pointer and may handle Pointer<Released/Exited|Canceled>
			// without handling PointerPressed. In that case we wouldn't receive a PointerPressed without
			// a matching Pointer<Released|Exited|Canceled> without handledEventsToo.
			// Note: we also subscribe to PointerCaptureLostEvent to cleanup the state when the pointer is canceled by the scroller
			//		 (i.e. with CanceledByDirectManipulation, in that case, we only raise a CaptureLost event, not canceled).
			AddHandler(PointerReleasedEvent, _onPointerReleased, handledEventsToo: true);
			AddHandler(PointerExitedEvent, _onPointerExitedOrCanceled, handledEventsToo: true);
			AddHandler(PointerCanceledEvent, _onPointerExitedOrCanceled, handledEventsToo: true);
			AddHandler(PointerCaptureLostEvent, _onPointerExitedOrCanceled, handledEventsToo: true);
		}

		/// <summary>
		/// ContainerContentChanging arguments held back until this container has its template,
		/// see <see cref="ListViewBase.ContainerPreparedForItem"/>.
		/// </summary>
		internal (object Item, int Index)? PendingContainerContentChanging { get; set; }

		protected override void OnApplyTemplate()
		{
			base.OnApplyTemplate();

			UpdateVisualStates(useTransitions: IsLoaded);
		}

		private protected override void OnContentTemplateRootChanged()
		{
			base.OnContentTemplateRootChanged();

			// The materialized item template is what ContainerContentChanging handlers work with.
			// The root can be reported while this container's own template is still being loaded,
			// before it is attached: that report is picked up by the measure that follows.
			if (ContentTemplateRoot is not null && TemplatedRoot is not null)
			{
				RaisePendingContainerContentChanging();
			}
		}

		protected override global::Windows.Foundation.Size MeasureOverride(global::Windows.Foundation.Size availableSize)
		{
			// The template is applied right before this measure.
			if (ContentTemplateRoot is not null)
			{
				RaisePendingContainerContentChanging();
			}

			// Fallback for a template that never reports a root (no ContentPresenter, or Template is null).
			// Not raised here: a ContentPresenter without explicit Content/ContentTemplate bindings only gets
			// them on its Loaded, after this measure, so give it until the queued callback to report.
			if (PendingContainerContentChanging is not null && !_pendingContainerContentChangingFallbackQueued)
			{
				_pendingContainerContentChangingFallbackQueued = true;
				_ = DispatcherQueue.TryEnqueue(() =>
				{
					_pendingContainerContentChangingFallbackQueued = false;
					RaisePendingContainerContentChanging();
				});
			}

			return base.MeasureOverride(availableSize);
		}

		private bool _pendingContainerContentChangingFallbackQueued;

		private void RaisePendingContainerContentChanging()
		{
			if (PendingContainerContentChanging is { } pending)
			{
				PendingContainerContentChanging = null;
				(ItemsControl.ItemsControlFromItemContainer(this) as ListViewBase)?.RaiseContainerContentChanging(pending.Item, this, pending.Index);
			}
		}

		private protected Selector Selector => ItemsControl.ItemsControlFromItemContainer(this) as Selector;

		internal override UIElement VisualParent => Selector ?? base.VisualParent;

		private bool IsItemClickEnabled
		{
			get
			{
				if (!(Selector is ListViewBase listViewBase))
				{
					return true;
				}

				return listViewBase.IsItemClickEnabled || listViewBase.SelectionMode != ListViewSelectionMode.None;
			}
		}

		private protected override void OnIsEnabledChanged(IsEnabledChangedEventArgs e)
		{
			UpdateDisabledStates(useTransitions: IsLoaded);

			base.OnIsEnabledChanged(e);
		}

		partial void OnIsSelectedChangedPartial(bool oldIsSelected, bool newIsSelected)
		{
			UpdateCommonStates(useTransitions: IsLoaded);
			OnIsSelectedChanged();

			Selector?.NotifyListItemSelected(this, oldIsSelected, newIsSelected);

			if (IsListViewBaseItem)
			{
				// MUX Reference SelectorItem_Partial.cpp, line 77
				ChangeVisualState(true);
			}

			// Raise IsSelected property changed event for accessibility (WinUI parity).
			// Screen readers use this to announce selection state changes.
			// A container being prepared or recycled only mirrors its new item: that isn't a selection change.
			if (Selector?.IsPreparingContainer != true && AutomationPeer.ListenerExistsHelper(AutomationEvents.PropertyChanged))
			{
				// A ListBoxItem's container peer carries the event too: Uno never recycles ListBox
				// containers, so its IsSelected always belongs to the item it shows.
				var peer = GetOrCreateAutomationPeer();
				if (peer is Automation.Peers.SelectorItemAutomationPeer or Automation.Peers.ListBoxItemAutomationPeer)
				{
					peer.RaisePropertyChangedEvent(
						Automation.SelectionItemPatternIdentifiers.IsSelectedProperty,
						oldIsSelected,
						newIsSelected);
				}
			}
		}

		internal protected virtual void OnIsSelectedChanged() { }

		/// <summary>
		/// Override context requested handling for ListViewItem and GridViewItem.
		/// If the item doesn't have a ContextFlyout, try to use the parent ListView/GridView's ContextFlyout.
		/// </summary>
		/// <param name="args">The event args from the ContextRequested event.</param>
		/// <remarks>
		/// Ported from WinUI ListViewBaseItem_Partial.cpp:1252-1271
		/// </remarks>
		private protected override void OnContextRequestedImpl(ContextRequestedEventArgs args)
		{
#if HAS_UNO
			// Only apply this behavior to ListViewItem and GridViewItem
			// WinUI puts this logic in ListViewBaseItem, which is internal.
			if (!IsListViewBaseItem)
			{
				base.OnContextRequestedImpl(args);
				return;
			}
#endif

			// First, try to show flyout on this item
			ShowContextFlyout(args, this);

			// If not handled and we have a parent ListView/GridView with ContextFlyout, try that
			if (!args.Handled && Selector is ListViewBase parentListView)
			{
				ShowContextFlyout(args, parentListView);
			}
		}

		private void UpdateCommonStatesWithoutNeedsLayout(bool useTransitions, PointerDeviceType deviceType, ManipulationUpdateKind manipulationUpdate)
		{
			using (InterceptSetNeedsLayout())
			{
				UpdateCommonStates(useTransitions, deviceType == PointerDeviceType.Mouse, manipulationUpdate);
			}
		}

		private void UpdateVisualStates(bool useTransitions)
		{
			if (IsListViewBaseItem)
			{
				// ListViewBaseItem drives its states through ChangeVisualState.
				return;
			}

			if (GetTemplateRoot() is { })
			{
				UpdateCommonStates(useTransitions);
				UpdateDisabledStates(useTransitions);
				UpdateMultiSelectStates(useTransitions);
			}
		}

		private void UpdateCommonStates(bool useTransitions, bool isMouse = false, ManipulationUpdateKind manipulationUpdate = ManipulationUpdateKind.None)
		{
			if (IsListViewBaseItem)
			{
				return;
			}

			// On Windows, the pressed state appears only after a few, and won't appear at all if you quickly start to scroll with the finger.
			// So here we make sure to delay the beginning of a manipulation to match this behavior (and avoid flickering when scrolling)
			// We also make sure that when user taps (Enter->Pressed->Move*->Release->Exit) on the item, he is able to see the pressed (selected) state.
			var state = GetCommonState(IsEnabled, IsSelected, IsPointerOver, _canRaiseClickOnPointerRelease);
			var requestId = ++_goToStateRequest; // Request ID is use to ensure to apply only the last requested state.

			TimeSpan delay; // delay to apply the 'state'
			bool pause; // should we force a pause after applying the 'state'
			if (manipulationUpdate == ManipulationUpdateKind.Clicked
				&& _currentState != CommonStates.PressedSelected
				&& _currentState != CommonStates.Pressed)
			{
				// When clicked (i.e. pointer released), but not yet in pressed state, we force to go immediately in pressed state
				// Then we let the standard go to state process (i.e. with delay handling) reach the final expected state.
				var pressedState = GetCommonState(IsEnabled, IsSelected, IsPointerOver, isPressed: true);
				_currentState = pressedState;
				VisualStateManager.GoToState(this, pressedState, useTransitions);

				_pauseStateUpdateUntil = _chronometer.Elapsed + MinTimeBetweenPressStates;

				delay = MinTimeBetweenPressStates;
				pause = false;
			}
			else if (manipulationUpdate == ManipulationUpdateKind.Begin)
			{
				// We delay the beginning of a manipulation to avoid flickers, but not for "exact" devices which has hover states
				// (i.e. mouse when not on iOS)
				if (isMouse)
				{
					_currentState = state;
					VisualStateManager.GoToState(this, state, useTransitions);
					return;
				}

				delay = MinTimeBetweenPressStates;
				pause = true;
			}
			else
			{
				delay = _pauseStateUpdateUntil - _chronometer.Elapsed;
				pause = false;
			}

			if (delay <= TimeSpan.Zero)
			{
				_currentState = state;
				VisualStateManager.GoToState(this, state, useTransitions);
			}
			else
			{
				_ = CoreDispatcher.Main.RunAsync(CoreDispatcherPriority.Normal, async () =>
				{
					await Task.Delay(delay);

					if (_goToStateRequest != requestId
						// If element has been unloaded (e.g. click on a ComboBoxItem) native animations of the target state won't run.
						// Then even if on next load we request UpdateCommonStates,
						// the VSM will determine that state didn't changed and will just ignore the request.
						// Note: The issue is probably in the VSM to allow a GoToState while not in visual tree,
						//		 but this is the most common case and teh safest place to patch.
						|| !IsLoaded)
					{
						return;
					}

					_currentState = state;
					VisualStateManager.GoToState(this, state, true);

					if (pause)
					{
						_pauseStateUpdateUntil = _chronometer.Elapsed + MinTimeBetweenPressStates;
					}
				});
			}
		}

		private void UpdateDisabledStates(bool useTransitions)
		{
			if (IsListViewBaseItem)
			{
				return;
			}

			// TODO: This may need to be adjusted later when we remove the Visual State mixins.
			var state = IsEnabled ? DisabledStates.Enabled : DisabledStates.Disabled;
			VisualStateManager.GoToState(this, state, useTransitions);
		}

		internal void UpdateMultiSelectStates(bool useTransitions)
		{
			if (IsListViewBaseItem)
			{
				// ListViewBaseItem drives its states through ChangeVisualState.
				return;
			}

			if (Selector is ListViewBase { SelectionMode: ListViewSelectionMode.Multiple, IsMultiSelectCheckBoxEnabled: true })
			{
				// We can safely always go to multiselect state
				VisualStateManager.GoToState(this, MultiSelectStates.MultiSelectEnabled, useTransitions);
			}
			else
			{
				// Retrieve the current state (which 'lives' on the SelectorItem's template root, and may change if it is re-templated)
				var currentState = VisualStateManager.GetCurrentState(this, nameof(MultiSelectStates))?.Name;
				if (currentState == MultiSelectStates.MultiSelectEnabled)
				{
					// The MultiSelectDisabled state goes through VisibleRect then collapsed, which means Disabled state can't be
					// invoked if the state is already disabled without having the selected check box appearing briefly. (Issue #403)
					VisualStateManager.GoToState(this, MultiSelectStates.MultiSelectDisabled, useTransitions);
				}
			}
		}

		private string GetCommonState(bool isEnabled, bool isSelected, bool isOver, bool isPressed)
		{
			var state = CommonStates.Normal;

			if (isEnabled)
			{
				if (isSelected && isPressed)
				{
					state = CommonStates.PressedSelected;
				}
				else if (FeatureConfiguration.SelectorItem.UseOverStates
					&& isSelected && isOver)
				{
					state = CommonStates.OverSelected;
				}
				else if (isSelected)
				{
					state = CommonStates.Selected;
				}
				else if (isPressed)
				{
					state = CommonStates.Pressed;
				}
				else if (FeatureConfiguration.SelectorItem.UseOverStates
					&& isOver)
				{
					state = CommonStates.Over;
				}
			}
			else
			{
				// If item is disabled, we only care about selection state
				if (isSelected)
				{
					state = CommonStates.Selected;
				}
			}

			return state;
		}

		internal override void PrepareForRecycle()
		{
			// It's important to clear the index on the way out (recycle) and not wait to set it on the way in (reuse)
			// because this property is used e.g. in ItemsControl.ContainerFromIndexInner which is used by e.g.
			// ListView to get a clicked container.
			ClearValue(ItemsControl.IndexForItemContainerProperty);

			base.PrepareForRecycle();
		}

		private protected override void OnLoaded()
		{
			base.OnLoaded();

			UpdateVisualStates(true);
		}

		private static readonly ManipulationStartedEventHandler _onManipulationStarted = (snd, _) =>
		{
			if (snd is SelectorItem that)
			{
				// If children are dealing with manipulation (like a SwipeControl),
				// we don't want to trigger the ItemClick nor the selection,
				// even if the pointer remained on this SelectorItem during the whole manipulation.
				that._canRaiseClickOnPointerRelease = false;
			}
		};

		private static readonly PointerEventHandler _onPointerReleased = (snd, e) => ((SelectorItem)snd).OnPointerReleasedPrivate(e);
		private static readonly PointerEventHandler _onPointerExitedOrCanceled = (snd, e) => ((SelectorItem)snd).CleanUpPointerState(e);

		/// <inheritdoc />
		protected override void OnPointerEntered(PointerRoutedEventArgs args)
		{
			base.OnPointerEntered(args);
			UpdateCommonStatesWithoutNeedsLayout(true, (PointerDeviceType)args.Pointer.PointerDeviceType, ManipulationUpdateKind.Begin);
		}

		/// <inheritdoc />
		protected override void OnPointerPressed(PointerRoutedEventArgs args)
		{
			_pressOnItem = args.Pointer.UniqueId;

			if (ShouldHandlePressed
				&& IsItemClickEnabled
				&& args.GetCurrentPoint(null) is { Properties.IsLeftButtonPressed: true } point)
			{
				// Note: We do allow PointerCaptureResult.AlreadyCaptured as if element has been flagged as CanDrag
				//		 (common in ListView that do allow re-ordering ;) ),
				//		 the pointer might have already been captured for this SelectorItem.

				// Another finger does not replace the press which armed the click: its release decides whether it was a hold.
				if (!_canRaiseClickOnPointerRelease || _clickPress.Pointer == point.Pointer)
				{
					_clickPress = (point.Pointer, point.Timestamp);
				}

				_canRaiseClickOnPointerRelease = true;
			}

			args.Handled = ShouldHandlePressed;

			base.OnPointerPressed(args);
			UpdateCommonStatesWithoutNeedsLayout(true, (PointerDeviceType)args.Pointer.PointerDeviceType, ManipulationUpdateKind.Begin);
		}

		/// <inheritdoc />
		private void OnPointerReleasedPrivate(PointerRoutedEventArgs args)
		{
			if (args.Handled)
			{
				CleanUpPointerState(args);
			}
			else
			{
				// Selector item focus should be triggered only when pointer is released.
				// Like WinUI, an item doesn't take it from a child which was held, and a ListViewBaseItem doesn't take it on a touch hold
				// (WinUI focuses it from its RightTapped for a pen, which is not ported).
				if (args.GestureFollowing != GestureModes.RightTapped
					|| (_pressOnItem == args.Pointer.UniqueId
						&& !(IsListViewBaseItem && (PointerDeviceType)args.Pointer.PointerDeviceType == PointerDeviceType.Touch)))
				{
					Focus(FocusState.Pointer);
				}

				ForgetPressOnItem(args);

				var update = ManipulationUpdateKind.End;

				// Another finger's release leaves the click armed: only the release of the press which armed it raises it.
				if (_canRaiseClickOnPointerRelease && args.Pointer.UniqueId == _clickPress.Pointer)
				{
					_canRaiseClickOnPointerRelease = false;

					if (!IsListViewBaseItemHold(args))
					{
						update = ManipulationUpdateKind.Clicked;
						Selector?.OnItemClicked(this, args.KeyModifiers);
					}
				}

				args.Handled = ShouldHandlePressed;
				UpdateCommonStatesWithoutNeedsLayout(true, (PointerDeviceType)args.Pointer.PointerDeviceType, update);
			}
		}

		// WinUI's ListViewBaseItem runs its tap interaction (ItemClick and selection) only when a Tapped follows (ListViewBaseItem_Partial.cpp, OnPointerReleased),
		// while a touch or pen hold is followed by a RightTapped. ListBoxItem and ComboBoxItem still select on a hold.
		private bool IsListViewBaseItemHold(PointerRoutedEventArgs args)
		{
			if (!IsListViewBaseItem)
			{
				return false;
			}

			var isHold = args.GestureFollowing == GestureModes.RightTapped;

			// A hold which drifted out of the tap range is followed by neither a RightTapped nor a Tapped.
			if (!isHold
				&& Uno.WinRTFeatureConfiguration.GestureRecognizer.SuppressTapOnHold
				&& (PointerDeviceType)args.Pointer.PointerDeviceType is PointerDeviceType.Touch or PointerDeviceType.Pen)
			{
				var release = args.GetCurrentPoint(null);
				isHold = Microsoft.UI.Input.GestureRecognizer.IsHold(release.Pointer, _clickPress.Timestamp, release.Timestamp);
			}

			if (isHold && this.Log().IsEnabled(LogLevel.Debug))
			{
				this.Log().Debug($"{args.Pointer.UniqueId} hold on {this}: no ItemClick nor selection.");
			}

			return isHold;
		}

		/// <inheritdoc />
		private void CleanUpPointerState(PointerRoutedEventArgs args)
		{
			ForgetPressOnItem(args);

			// Not like a Button, if the pointer goes out of this item, we abort the ItemClick
			_canRaiseClickOnPointerRelease = false;
			UpdateCommonStatesWithoutNeedsLayout(true, (PointerDeviceType)args.Pointer.PointerDeviceType, ManipulationUpdateKind.End);
		}

		// A pen keeps its id from a press to the next one, which a child may take.
		private void ForgetPressOnItem(PointerRoutedEventArgs args)
		{
			if (_pressOnItem == args.Pointer.UniqueId)
			{
				_pressOnItem = null;
			}
		}

		protected override void OnGotFocus(RoutedEventArgs e)
		{
			base.OnGotFocus(e);

			if (!IsListViewBaseItem)
			{
				ChangeVisualState(true);
			}

			if (Selector is ListViewBase lvb)
			{
				var index = lvb.IndexFromContainer(this);
				lvb.FocusedIndexContainerItem = (index, this, lvb.ItemFromIndex(index));
			}

			NotifySelectorOfFocusChange(e);
		}

		protected override void OnLostFocus(RoutedEventArgs e)
		{
			base.OnLostFocus(e);

			if (!IsListViewBaseItem)
			{
				ChangeVisualState(true);
			}

			NotifySelectorOfFocusChange(e);
		}

		// Like the FocusChanged of WinUI's SelectorItem subclasses; only ListViewBaseItem also reports focus changes inside its content.
		private void NotifySelectorOfFocusChange(RoutedEventArgs e)
		{
			if (Selector is not { } selector
				|| (!IsListViewBaseItem && e.OriginalSource != this))
			{
				return;
			}

			if (HasFocus())
			{
				selector.ItemFocused(this);
			}
			else
			{
				selector.ItemUnfocused(this);
			}
		}

		private IDisposable InterceptSetNeedsLayout()
		{
			return null;
		}

		// MUX Reference SelectorItem_Partial.cpp, lines 105-148, tag winui3/release/2.5.1
		// Change to the correct visual state for the SelectorItem.
		private protected override void ChangeVisualState(
			// true to use transitions when updating the visual state, false
			// to snap directly to the new visual state.
			bool bUseTransitions)
		{
			// Update the VisualStates of parent classes
			base.ChangeVisualState(bUseTransitions);

			// And batch the changes of the VisualStates for SelectorItem and derived classes
			ChangeVisualStateWithContext(bUseTransitions);
		}

		// Change to the correct visual state for the SelectorItem using
		// an existing VisualStateManagerBatchContext
		private protected virtual void ChangeVisualStateWithContext(
			// true to use transitions when updating the visual state, false
			// to snap directly to the new visual state.
			bool bUseTransitions)
		{
			// DataVirtualization state group
			// TODO Uno: no data placeholders (m_isPlaceholder / m_isUIPlaceholder), so always DataAvailable.
			GoToState(bUseTransitions, "DataAvailable");
		}
	}
}
