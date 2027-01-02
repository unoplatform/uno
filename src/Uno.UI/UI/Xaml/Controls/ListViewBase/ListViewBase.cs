using System;
using System.Collections.Generic;
using System.Text;
using View = Microsoft.UI.Xaml.FrameworkElement;
using Uno;
using Uno.Extensions;
using Microsoft.UI.Xaml.Data;
using Windows.Foundation.Collections;
using System.Collections.ObjectModel;
using System.Collections.Specialized;
using Uno.Extensions.Specialized;
using System.Collections;
using System.Linq;
using Microsoft.UI.Xaml.Controls.Primitives;
using Uno.Foundation.Logging;
using Uno.Disposables;
using Uno.Client;
using System.Threading.Tasks;
using System.Threading;
using Windows.Foundation;
using Uno.UI;
using Uno.UI.Helpers.Boxes;
using Microsoft.UI.Xaml.Automation.Peers;
using Microsoft.UI.Xaml.Input;
using Windows.System;
using Uno.UI.Xaml.Input;

namespace Microsoft.UI.Xaml.Controls
{
	public partial class ListViewBase : Selector
	{
		/// <summary>
		/// When this flag is set, the ListViewBase will process every notification from <see cref="INotifyCollectionChanged"/> as if it 
		/// were a 'Reset', triggering a complete refresh of the list. By default this is false.
		/// </summary>
		public bool RefreshOnCollectionChanged { get; set; }

		internal override bool IsSingleSelection => SelectionMode == ListViewSelectionMode.Single;
		internal bool IsSelectionMultiple => SelectionMode == ListViewSelectionMode.Multiple || SelectionMode == ListViewSelectionMode.Extended;

		internal override IList<object> MultiSelectionItems => IsSelectionMultiple ? SelectedItems : null;

		private protected override bool ScrollsSelectionIntoView => true;

		private protected override void ScrollItemIntoView(object item, ScrollIntoViewAlignment alignment, bool animateIfBringIntoView)
			=> ScrollIntoView(item, alignment);
		private bool _modifyingSelectionInternally;

		// The automation peer falls back to this for its name when AutomationProperties.Name isn't set (WinUI's
		// ListViewBase::GetPlainText returns the Header).
		internal override string GetPlainText()
		{
			if (Header is not null)
			{
				var plainText = GetStringFromObject(Header);
				if (!string.IsNullOrEmpty(plainText))
				{
					return plainText;
				}
			}

			return string.Empty;
		}
		private readonly List<object> _oldSelectedItems = new List<object>();

		/// <summary>
		/// Whether an incremental data loading request is currently under way.
		/// </summary>
		private bool _isIncrementalLoadingInFlight;

		private readonly Dictionary<DependencyObject, object> _containersForIndexRepair = new Dictionary<DependencyObject, object>();

		protected override AutomationPeer OnCreateAutomationPeer()
			=> new ListViewBaseAutomationPeer(this);

		protected internal ListViewBase()
		{
			Initialize();

			var selectedItems = new ObservableCollection<object>();
			selectedItems.CollectionChanged += OnSelectedItemsCollectionChanged;
			SelectedItems = selectedItems;
		}

		public event TypedEventHandler<ListViewBase, ContainerContentChangingEventArgs> ContainerContentChanging;

		protected override Size ArrangeOverride(Size finalSize)
		{
			if (!HasItems)
			{
				// If there are no items in the source, try to load at least one.
				TryLoadFirstItem();
			}
			return base.ArrangeOverride(finalSize);
		}

		protected override void OnKeyDown(KeyRoutedEventArgs args)
		{
			// MUX Reference ListViewBase_Partial_Interaction.cpp, OnKeyDown, tag winui3/release/2.7.2, commit 1b5b1a0cc
			var handleEvent = m_bKeyDownArgsFromItem;

			// reset the m_bKeyDownArgsFromItem variable
			SetHandleKeyDownArgsFromItem(false /* fFromItem */);

			base.OnKeyDown(args);

			args.Handled = TryHandleKeyDown(args, handleEvent);
		}

		// Tells our KeyDown handler that the key down args came from an item so we should handle them.
		// Otherwise we should pass them to the scroll view.
		internal void SetHandleKeyDownArgsFromItem(bool fFromItem) => m_bKeyDownArgsFromItem = fFromItem;

		private bool TryHandleKeyDown(KeyRoutedEventArgs args, bool handleEvent)
		{
			if (!IsEnabled)
			{
				return false;
			}

			if (IsInExclusiveInteraction())
			{
				// During an exclusive interaction (drag/drop), disable all keyboard interaction.
				// Handle the event, since other controls don't have the necessary context around drag/drop interactions.
				return true;
			}

			// For Keyboard home/end/page keys, if the key came from something other than an item, we scroll the ScrollViewer.
			// TODO Uno: WinUI also ignores every other keyboard key that didn't come from an item.
			if (!handleEvent && args.Key is VirtualKey.End or VirtualKey.Home or VirtualKey.PageUp or VirtualKey.PageDown)
			{
				ElementScrollViewerScrollInDirection(args.Key);
				return true;
			}

			var focusedElement = XamlRoot is { } xamlRoot ?
				FocusManager.GetFocusedElement(XamlRoot) :
				null;
			var focusedContainer = focusedElement as SelectorItem;

			if (args.Key == VirtualKey.Enter ||
				args.Key == VirtualKey.Space)
			{
				// Invoke focused
				if (focusedContainer != null)
				{
					// MUX Reference ListViewBase_Partial_Interaction.cpp, tag winui3/release/2.7.2, commit 1b5b1a0cc:
					// OnKeyDown calls OnItemPrimaryInteractionGesture with isKeyboardInput = TRUE.
					OnItemClicked(IndexFromContainer(focusedContainer), args.KeyboardModifiers, isKeyboardInput: true);
				}

				return true;
			}
			else
			{
				var orientation = ItemsPanelRoot?.PhysicalOrientation ?? Orientation.Vertical;

				switch (args.Key)
				{
					case VirtualKey.Down when orientation == Orientation.Vertical:
						return TryMoveKeyboardFocusAndSelection(+1, args.KeyboardModifiers);
					case VirtualKey.Up when orientation == Orientation.Vertical:
						return TryMoveKeyboardFocusAndSelection(-1, args.KeyboardModifiers);
					case VirtualKey.Right when orientation == Orientation.Horizontal:
						return TryMoveKeyboardFocusAndSelection(+1, args.KeyboardModifiers);
					case VirtualKey.Left when orientation == Orientation.Horizontal:
						return TryMoveKeyboardFocusAndSelection(-1, args.KeyboardModifiers);
					default:
						return false;
				}
			}
		}

		private bool TryMoveKeyboardFocusAndSelection(int offset, VirtualKeyModifiers modifiers)
		{
			var (prevIndex, prevContainer, prevItem) = FocusedIndexContainerItem;

			var newIndex = prevIndex + offset;
			var newContainer = ContainerFromIndex(newIndex) as SelectorItem;
			var newItem = ItemFromIndex(newIndex);

			if (newIndex < 0 || newIndex >= Items.Count)
			{
				return false;
			}

			FocusedIndexContainerItem = (newIndex, newContainer, newItem);

			switch (SelectionMode)
			{
				case ListViewSelectionMode.None:
					break;
				case ListViewSelectionMode.Single:
					if (SingleSelectionFollowsFocus && !modifiers.HasFlag(VirtualKeyModifiers.Control))
					{
						SelectedIndex = newIndex;
					}
					break;
				case ListViewSelectionMode.Multiple:
					if (modifiers.HasFlag(VirtualKeyModifiers.Shift))
					{
						// if shift is held, the newly-focused item matches the selection
						// of the previously-focused item
						if (IsSelected(prevContainer, prevItem))
						{
							SelectInMultipleSelection(newItem, newContainer);
						}
						else
						{
							UnselectInMultipleSelection(newItem, newContainer);
						}
					}

					// otherwise just focus, don't select
					break;
				case ListViewSelectionMode.Extended:
					ExtendedSelectionCase();
					break;
				default:
					throw new ArgumentOutOfRangeException();
			}

			// StartBringIntoView shouldn't be needed, since the internal ScrollViewer has BringIntoViewOnFocusChange
			// but since that property isn't currently supported, we have to manually BringIntoView.
			newContainer?.StartBringIntoView(new BringIntoViewOptions()
			{
				AnimationDesired = false
			});
			newContainer?.Focus(FocusState.Keyboard);
			return true;

			void ExtendedSelectionCase()
			{

				if (modifiers.HasFlag(VirtualKeyModifiers.Control))
				{
					// just focus, don't select
					return;
				}

				if (modifiers.HasFlag(VirtualKeyModifiers.Shift))
				{
					// if shift is held, all items between the clicked item and the "selection
					// start" are selected. Everything else is unselected.
					var lowerBound = Math.Min(newIndex, ExtendedShiftSelectionStart);
					var upperBound = Math.Max(newIndex, ExtendedShiftSelectionStart);

					for (var currentIndex = 0; currentIndex < Items.Count; currentIndex++)
					{
						var currentItem = ItemFromIndex(currentIndex);
						var currentContainer = ContainerFromItem(currentItem) as SelectorItem;

						if (currentIndex > upperBound || currentIndex < lowerBound)
						{
							UnselectInMultipleSelection(currentItem, currentContainer);
						}
						else
						{
							SelectInMultipleSelection(currentItem, currentContainer);
						}
					}

					return;
				}

				// no modifiers

				// Note: In pointer moves, ctrl-moves also move the ExtendedShiftSelectionStart
				// but here, only non-modifier moves do
				ExtendedShiftSelectionStart = newIndex;

				// Act like single selection mode i.e. set one, unset everything else
				for (var currentIndex = 0; currentIndex < Items.Count; currentIndex++)
				{
					if (currentIndex != newIndex)
					{
						var currentItem = ItemFromIndex(currentIndex);
						var currentContainer = ContainerFromItem(currentItem) as SelectorItem;

						UnselectInMultipleSelection(currentItem, currentContainer);
					}
				}

				SelectInMultipleSelection(newItem, newContainer);
			}
		}

		private bool IsSelected(SelectorItem container, object item) => container?.IsSelected ?? SelectedItems.Contains(item);

		private void OnSelectedItemsCollectionChanged(object sender, NotifyCollectionChangedEventArgs e)
		{
			if (_modifyingSelectionInternally)
			{
				//Internal operations that modify the list are responsible for invoking SelectionChanged, etc if necessary
				_oldSelectedItems.Clear();
				_oldSelectedItems.AddRange(SelectedItems);
				return;
			}

			var items = GetItems();
			if (items == null && _oldSelectedItems.Any())
			{
				// The list is being reset therefore we just need to reset the selection
				ResetSelection();
				return;
			}

			object[] validAdditions;
			object[] validRemovals;
			if (e.Action != NotifyCollectionChangedAction.Reset)
			{
				validAdditions = (e.NewItems ?? Array.Empty<object>()).Where(item => items.Contains(item)).ToObjectArray();
				validRemovals = (e.OldItems ?? Array.Empty<object>()).Where(item => items.Contains(item)).ToObjectArray();
			}
			else
			{
				validAdditions = Array.Empty<object>();
				validRemovals = _oldSelectedItems.Where(item => items.Contains(item)).ToObjectArray();
			}
			try
			{
				_modifyingSelectionInternally = true;
				_isUpdatingSelection = true;
				var itemIndex = SelectedItems.Select(item => (int?)items.IndexOf(item)).FirstOrDefault(index => index > -1);
				if (itemIndex != null)
				{
					SelectedItem = items.ElementAt(itemIndex.Value);
					SelectedIndex = itemIndex.Value;
				}
				else
				{
					SelectedItem = null;
					SelectedIndex = -1;
				}

				TryUpdateSelectorItemIsSelected(validRemovals, false);
				TryUpdateSelectorItemIsSelected(validAdditions, true);
			}
			finally
			{
				_modifyingSelectionInternally = false;
				_isUpdatingSelection = false;
			}
			if (validAdditions.Any() || validRemovals.Any())
			{
				InvokeSelectionChanged(validRemovals, validAdditions);
			}
			_oldSelectedItems.Clear();
			_oldSelectedItems.AddRange(SelectedItems);
		}

		private void TryUpdateSelectorItemIsSelected(object[] items, bool isSelected)
		{
			foreach (var added in items)
			{
				TryUpdateSelectorItemIsSelected(added, isSelected);
			}
		}

		private void ResetSelection()
		{
			try
			{
				_modifyingSelectionInternally = true;

				_oldSelectedItems.Clear();
				_oldSelectedItems.AddRange(SelectedItems);
				SelectedItems.Clear();
			}
			finally
			{
				_modifyingSelectionInternally = false;
			}
		}

		internal override void ChangeSelectedItem(object item, bool oldIsSelected, bool newIsSelected)
		{
			if (!_modifyingSelectionInternally)
			{

				//Handle selection
				switch (SelectionMode)
				{
					case ListViewSelectionMode.None:
						break;
					case ListViewSelectionMode.Single:
						if (_changingSelectedIndex)
						{
							break;
						}

						var index = IndexFromItem(item);
						if (!newIsSelected)
						{
							if (SelectedIndex == index)
							{
								SelectedIndex = -1;
							}
						}
						else if (SelectedIndex == index && !Equals(SelectedItem, item))
						{
							// The selected item was replaced by one that arrives selected: the index stays, the item changes.
							SelectedItem = item;
						}
						else
						{
							SelectedIndex = index;
						}
						break;
					case ListViewSelectionMode.Multiple:
					case ListViewSelectionMode.Extended:
						if (!newIsSelected)
						{
							SelectedItems.Remove(item);
						}
						else
						{
							if (!SelectedItems.Contains(item))
							{
								SelectedItems.Add(item);
							}
						}
						break;
				}
			}
		}

		internal override void OnSelectedItemChanged(object oldSelectedItem, object selectedItem, bool updateItemSelectedState)
		{
			if (_modifyingSelectionInternally)
			{
				return;
			}
			if (IsSelectionMultiple)
			{
				var items = GetItems();
				if (selectedItem == null || items.Contains(selectedItem))
				{
					object[] removedItems = null;
					object[] addedItems = null;
					try
					{
						_modifyingSelectionInternally = true;
						removedItems = SelectedItems.Except(selectedItem).ToObjectArray();
						var isRealSelection = selectedItem != null || items.Contains(null);
						addedItems = SelectedItems.Contains(selectedItem) || !isRealSelection ? Array.Empty<object>() : new[] { selectedItem };
						SelectedItems.Clear();
						if (isRealSelection)
						{
							SelectedItems.Add(selectedItem);
						}
					}
					finally
					{
						_modifyingSelectionInternally = false;
					}
					//Invoke event after resetting flag, in case callbacks in user code modify the collection
					if (addedItems.Length > 0 || removedItems.Length > 0)
					{
						InvokeSelectionChanged(removedItems, addedItems);
					}
				}
				else
				{
					SelectedItem = oldSelectedItem;
				}
			}
			else
			{
				try
				{
					_modifyingSelectionInternally = true;

					if (selectedItem != null)
					{
						SelectedItems.Update(new[] { selectedItem });
					}
					else
					{
						SelectedItems.Clear();
					}
				}
				finally
				{
					_modifyingSelectionInternally = false;
				}

				base.OnSelectedItemChanged(
					oldSelectedItem: oldSelectedItem,
					selectedItem: selectedItem,
					updateItemSelectedState: true);
			}
		}

		private void OnSelectionChanged(object sender, SelectionChangedEventArgs e)
		{
			// In Single mode, we respond to SelectedIndex changing, which is more reliable if there are duplicate items
			if (IsSelectionMultiple)
			{
				if (e.AddedItems is not null)
				{
					foreach (var item in e.AddedItems)
					{
						SetSelectedState(IndexFromItem(item), true);
					}
				}

				if (e.RemovedItems is not null)
				{
					foreach (var item in e.RemovedItems)
					{
						SetSelectedState(IndexFromItem(item), false);
					}
				}
			}
		}

		internal override void OnSelectedIndexChanged(int oldSelectedIndex, int newSelectedIndex)
		{
			base.OnSelectedIndexChanged(oldSelectedIndex, newSelectedIndex);
			if (ExtendedShiftSelectionStart == -1)
			{
				// only changed if it wasn't already set. This matches the behaviour on WinUI.
				ExtendedShiftSelectionStart = newSelectedIndex;
			}

			try
			{
				_changingSelectedIndex = true;
				SetSelectedState(oldSelectedIndex, false);
				SetSelectedState(newSelectedIndex, true);
			}
			finally
			{
				_changingSelectedIndex = false;
			}
		}

		public event ItemClickEventHandler ItemClick;

		private void Initialize()
		{
			SelectionChanged += OnSelectionChanged;
		}

		public IList<object> SelectedItems { get; }

		internal (int index, SelectorItem container, object item) FocusedIndexContainerItem { get; set; } = (-1, null, null);

		/// <summary>
		/// Marks the starting index of a selection when shift is held and (a pointer is clicked
		/// or Down/Up keys are pressed)
		/// </summary>
		internal int ExtendedShiftSelectionStart { get; set; } = -1;

		internal bool ShouldShowHeader => Header != null || HeaderTemplate != null;
		internal bool ShouldShowFooter => Footer != null || FooterTemplate != null;

		protected override void OnApplyTemplate()
		{
			base.OnApplyTemplate();

			OnApplyTemplatePartial();
		}
		partial void OnApplyTemplatePartial();

		partial void OnSelectionModeChangedPartial(ListViewSelectionMode oldSelectionMode, ListViewSelectionMode newSelectionMode)
		{
			SelectedIndex = -1;
			ExtendedShiftSelectionStart = -1;
			FocusedIndexContainerItem = (-1, null, null);

			foreach (var item in SelectedItems.ToList())
			{
				SetSelectedState(IndexFromItem(item), false);
			}
			SelectedItems.Clear();

			// MUX Reference ListViewBase_Partial.cpp, line 161: UpdateVisibleAndCachedItemsSelectionAndVisualState(false /* updateIsSelected */)
			UpdateItemsMultiSelectVisualState();

			ApplyMultiSelectStateToCachedItems();
		}

		partial void ApplyMultiSelectStateToCachedItems();

		// MUX Reference ListViewBase_Partial_Selection.cpp, commit 8463f45
		// Called after the Selector has changed the selected item.  We determine
		// whether or not we want to call the base implementation which will focus the
		// newSelectedIndex for us.
		private protected override void OnSelectionChanged(
			int oldSelectedIndex,
			int newSelectedIndex,
			object pOldSelectedItem,
			object pNewSelectedItem,
			bool animateIfBringIntoView = false,
			FocusNavigationDirection focusNavigationDirection = FocusNavigationDirection.None)
		{
			// Don't focus any new item during a reorder.
			if (!_isProcessingReorder)
			{
				var mode = SelectionMode;

				// Prevent selection from changing when SelectionMode is None
				if (mode != ListViewSelectionMode.None)
				{
					var movedExistingSelection = (newSelectedIndex != -1) && (oldSelectedIndex == -1);
					var selectionChanged = oldSelectedIndex != newSelectedIndex;

					// Only call base to focus the item if we actually moved
					// the selection or if there was a change when SelectionMode is Single
					if (movedExistingSelection ||
						(selectionChanged && (mode == ListViewSelectionMode.Single)))
					{
						// Focus the item.
						base.OnSelectionChanged(
							oldSelectedIndex,
							newSelectedIndex,
							pOldSelectedItem,
							pNewSelectedItem,
							animateIfBringIntoView,
							focusNavigationDirection);
					}
				}
			}
		}

		// MUX Reference ListViewBase_Partial_Interaction.cpp, commit 58b6a55
		// The primary scenario is touch narrator mocking a tap, so this takes the non-keyboard interaction path.
		internal void AutomationItemClick(SelectorItem item) => OnItemClicked(item, VirtualKeyModifiers.None);

#nullable enable
		// MUX Reference ListViewBase_Partial_Interaction.cpp, tag winui3/release/2.7.2, commit 1b5b1a0cc
		// (AutomationHeaderItemClick, OnGroupHeaderKeyDown, OnGroupHeaderKeyUp, OnHeaderItemTap, ToggleSemanticZoomActiveView,
		// FindFirstSelectableItemInGroup, GetGroupInformation, GetGroupCount, FocusItem and IsItemFocusable).

		// Automation Helper for HeaderItemClick
		internal void AutomationHeaderItemClick(ListViewBaseHeaderItem headerItem)
		{
			bool isHandled = false;

			ToggleSemanticZoomActiveView(headerItem, out isHandled);
		}

		// Handles a key press on a group header.
		internal void OnGroupHeaderKeyDown(
			object? pItem,
			VirtualKey originalKey,
			VirtualKey key,
			out bool pHandled)
		{
			pHandled = false;

			// Ignore already handled events
			if (IsInExclusiveInteraction())
			{
				// During an exclusive interaction (drag/drop), disable all keyboard interaction.
				// Handle the event, since other controls don't have the necessary context around drag/drop interactions.
				pHandled = true;
			}
			else
			{
				switch (key)
				{
					// Enter, Space (gamepad 'A' maps to space)
					case VirtualKey.Enter:
					case VirtualKey.Space:
						ToggleSemanticZoomActiveView(pItem, out pHandled);
						break;
				}
			}
		}

		// Handles a key press on a group header.
		internal void OnGroupHeaderKeyUp(
			object? pItem,
			VirtualKey originalKey,
			VirtualKey key,
			out bool pHandled)
		{
			pHandled = false;

			// Ignore already handled events
			if (IsInExclusiveInteraction())
			{
				// During an exclusive interaction (drag/drop), disable all  interaction.
				// Handle the event, since other controls don't have the necessary context around drag/drop interactions.
				pHandled = true;
			}
			else
			{
				switch (key)
				{
					// Enter, Space (gamepad 'A' maps to space)
					case VirtualKey.Enter:
					case VirtualKey.Space:
						ToggleSemanticZoomActiveView(pItem, out pHandled);
						break;
				}
			}
		}

		// Handles the tap gesture for a ListViewHeaderBaseItem
		internal void OnHeaderItemTap(
			object? pItem,
			out bool pIsHandled) =>
			ToggleSemanticZoomActiveView(pItem, out pIsHandled);

		// Toggles the SemanticZoom active view
		// Can be called either through KeyDown (Enter) or Tap
		private void ToggleSemanticZoomActiveView(
			object? pItem,
			out bool pHandled)
		{
			bool canChangeViews = true;
			SemanticZoom? spSemanticZoom;

			pHandled = false;

			// Get the SemanticZoom owner
			spSemanticZoom = SemanticZoomOwner;

			if (spSemanticZoom is not null)
			{
				// If we cannot change views, doing a view change will
				// result in an IFCEXPECT - When doing keydown or Tap we
				// do not want to crash the app, so we just don't change views
				// in that case.
				canChangeViews = spSemanticZoom.CanChangeViews;
				if (canChangeViews)
				{
					bool isZoomedInView = false;
					isZoomedInView = IsZoomedInView;
					if (spSemanticZoom is not null && isZoomedInView)
					{
						SemanticZoom spSemanticZoomConcrete;

						m_tpSZRequestingItem = pItem;

						// Call ToggleActiveViewFromHeaderItem
						spSemanticZoomConcrete = spSemanticZoom;
						pHandled = spSemanticZoomConcrete.ToggleActiveViewFromHeaderItem();
					}
				}
			}
		}

		// Gets the first selectable item within the given group.
		// Can start from the end or the beginning of the group.
		private void FindFirstSelectableItemInGroup(
			uint groupIndex,
			bool fromBeginning,
			int startIndexInCollection,
			out int pFirstSelectableItemIndexInCollection,
			out bool pFoundSelectableItem)
		{
			IItemContainerMapping? spMapping = null;
			ItemCollection spItems;
			uint nCount = 0;
			uint groupStartIndex = 0;
			uint groupSize = 0;
			bool isGroupValid = false;
			bool isFocusable = false;
			int startIndex = -1;

			pFoundSelectableItem = false;
			pFirstSelectableItemIndexInCollection = -1;

			GetGroupInformation(
				groupIndex,
				out groupStartIndex,
				out groupSize,
				out isGroupValid);
			if (!isGroupValid)
			{
				// IFCEXPECT(isGroupValid)
				throw new InvalidOperationException("Invalid group index.");
			}

			spItems = Items;
			nCount = (uint)spItems.Count;

			if (startIndexInCollection >= 0)
			{
				startIndex = startIndexInCollection;
			}
			else
			{
				startIndex = (int)groupStartIndex;
				if (!fromBeginning)
				{
					startIndex += (int)groupSize - 1;
				}
			}

			for (int currentItemIndex = startIndex;
				currentItemIndex < (int)nCount && currentItemIndex >= (int)groupStartIndex && currentItemIndex < (int)(groupStartIndex + groupSize) && currentItemIndex >= 0;
				currentItemIndex += (fromBeginning ? 1 : -1))
			{
				object? spItem = null;
				spItem = spItems[currentItemIndex];
#if !HAS_UNO
				// TODO Uno: ItemsControl has no IsFocusableHelper; Selector.IsSelectableHelper is its Uno port.
				ItemsControl.IsFocusableHelper(spItem, out isFocusable);
#else
				isFocusable = IsSelectableHelper(spItem);
#endif
				if (isFocusable)
				{
					if (spMapping is null)
					{
#if !HAS_UNO
						// TODO Uno: ItemsControl has no GetItemContainerMapping; Uno panels do not implement IItemContainerMapping.
						GetItemContainerMapping(out spMapping);
#else
						// TODO Uno specific: The ItemsControl itself is the mapping, as WinUI uses for panels that are not modern panels.
						spMapping = this;
#endif
					}

					IsItemFocusable(spMapping, (uint)currentItemIndex, true /*unrealizedItemsAssumedFocusable*/, out isFocusable);
					if (isFocusable)
					{
						pFoundSelectableItem = true;
						pFirstSelectableItemIndexInCollection = currentItemIndex;
						break;
					}
				}
			}
		}

		// Fetches group details, given a group index.
		private void GetGroupInformation(
			uint groupIndex,
			out uint pGroupStartIndex,
			out uint pGroupSize,
			out bool pIsValid)
		{
			ICollectionView spCollectionView;
			IObservableVector<object> spCollectionGroups;
			uint groupCount = 0;

			pGroupStartIndex = 0;
			pGroupSize = 0;
			pIsValid = false;

			spCollectionView = (ICollectionView)GetItems();
			spCollectionGroups = spCollectionView.CollectionGroups;

			groupCount = (uint)spCollectionGroups.Count;

			if (groupCount > groupIndex)
			{
				uint i = 0;

				for (i = 0; i <= groupIndex && i < groupCount; i++)
				{
					var spCurrentGroup = (ICollectionViewGroup)spCollectionGroups[(int)i];
					pGroupSize = (uint)spCurrentGroup.GroupItems.Count;

					if (i != groupIndex)
					{
						pGroupStartIndex += pGroupSize;
					}
				}
				pIsValid = true;
			}
		}

		// Gets the number of groups we have.
		private void GetGroupCount(
			out int pGroupCount)
		{
			uint groupCount = 0;

			ICollectionView spCollectionView;
			IObservableVector<object> spCollectionGroups;

			spCollectionView = (ICollectionView)GetItems();
			spCollectionGroups = spCollectionView.CollectionGroups;

			groupCount = (uint)spCollectionGroups.Count;

			pGroupCount = (int)groupCount;
		}

		// Focus a ListViewBaseItem.
		internal void FocusItem(
			FocusState focusState,
			ListViewBaseItem pItem)
		{
			int index = -1;
			bool focused = false;

			// TODO: Cleanup the mechanics around SetFocusedItem because it's currently
			// kind of complicated.  We've also got several methods with similar names
			// that do kind of the same things in different ways.  I'm waiting until we
			// get to InteractionManager before deciding how to split things up.
			//
			// This FocusItem(item) does the following:
			//  1. This method
			//    a. Gets and optionally stores the to-be-focused item's index as last
			//    b. Calls Focus(...) on the item
			//  3. The item handles OnGotFocus and calls its FocusChanged
			//  4. The item's FocusChanged will invoke Selector.ItemFocused
			//  5. Selector.ItemFocused stores the currently focused index
			//  6. (in parallel with 3) Any unfocused item will call
			//     Selector.ItemUnfocused
			//  7. If the caller of this SetFocusedItem also changes selection, then
			//     Selector.OnSelectionChanged will call SetFocusedItem as well.  The
			//     danger of just skipping 1a is that we may be called via ItemClick
			//     scenarios where no additional selection will take place.4
			//
			// The other SetFocusedItem(index, scroll) does the following:
			//  1. Optionally stores the to-be-focused item's index as last
			//  2. Calls Selector.SetSelectedItem which will
			//    a. Ensure the bounds of the index
			//    b. Optionally scroll the item into view (if it's desired and it can)
			//    c. Optionally lookup the container from the index and focus it
			//  3. The item handles OnGotFocus and calls its FocusChanged
			//  4. The item's FocusChanged will invoke Selector.ItemFocused
			//  5. Selector.ItemFocused stores the currently focused index
			//  6. (in parallel with 3) Any unfocused item will call
			//     Selector.ItemUnfocused

			// Get the index of the item
			index = IndexFromContainer(pItem);

#if !HAS_UNO
			// TODO Uno: LVB_DEBUG tracing is not available.
			// IGNOREHR(gps->DebugTrace(XCP_TRACE_OUTPUT_MSG /*traceType*/, L"LVB(%s)[0x%p]: FocusItem. focusState=%d, index=%d",
			//     ctl::is<xaml_controls::IGridView>(this) ? L"GV" : L"LV", this, focusState, index));
#endif

			// Store the index of the last focused item so we can jump back to this item
			// if ListViewBase loses and regains focus
			if (index >= 0)
			{
				SetLastFocusedIndex(index);
			}

			// Focus the item
			pItem.FocusSelfOrChild(focusState, false /*animateIfBringIntoView*/, out focused, FocusNavigationDirection.None, InputActivationBehavior.RequestActivation);
		}

		// Checks whether the item container returned for the given index
		// by pGenerator is focusable.
		private void IsItemFocusable(
			IItemContainerMapping pMapping,
			uint itemIndex,
			bool unrealizedItemsAssumedFocusable,
			out bool pIsFocusable)
		{
			DependencyObject? spContainerAsIDO;

			pIsFocusable = false;

			spContainerAsIDO = pMapping.ContainerFromIndex((int)itemIndex);

			if (spContainerAsIDO is not null)
			{
				object? spContainerAsI;
				bool isFocusable = false;

				spContainerAsI = spContainerAsIDO;
#if !HAS_UNO
				// TODO Uno: ItemsControl has no IsFocusableHelper; Selector.IsSelectableHelper is its Uno port.
				ItemsControl.IsFocusableHelper(spContainerAsI, out isFocusable);
#else
				isFocusable = IsSelectableHelper(spContainerAsI);
#endif
				pIsFocusable = isFocusable;
			}
			else if (unrealizedItemsAssumedFocusable)
			{
				pIsFocusable = true;
			}
		}
#nullable restore

		// Uno-specific: stands in for Selector.UpdateVisibleAndCachedItemsSelectionAndVisualState(false), which is not ported.
		// Recycled containers are refreshed by PrepareContainerForItemOverride.
		private void UpdateItemsMultiSelectVisualState()
		{
			foreach (var item in GetItemsPanelChildren().OfType<SelectorItem>())
			{
				if (item is ListViewBaseItem)
				{
					item.UpdateVisualState(useTransitions: true);
				}
				else
				{
					item.UpdateMultiSelectStates(useTransitions: item.IsLoaded);
				}
			}
		}

		internal override void OnItemClicked(int clickedIndex, VirtualKeyModifiers modifiers) => OnItemClicked(clickedIndex, modifiers, isKeyboardInput: false);

		private void OnItemClicked(int clickedIndex, VirtualKeyModifiers modifiers, bool isKeyboardInput)
		{
			// Note: don't call base.OnItemClicked(), because we override the default single-selection-only handling

			var clickedItem = ItemFromIndex(clickedIndex);
			var clickedContainer = ContainerFromIndex(clickedIndex) as SelectorItem;

			var (focusedIndex, focusedContainer, focusedItem) = FocusedIndexContainerItem;
			FocusedIndexContainerItem = (clickedIndex, clickedContainer, clickedItem);

			// MUX Reference ListViewBase_Partial_Interaction.cpp (OnItemPrimaryInteractionGesture), tag winui3/release/2.7.2, commit 1b5b1a0cc
			// Get the SemanticZoom owner
			var spSemanticZoom = SemanticZoomOwner;

			var isZoomedInView = IsZoomedInView;

			// If we're in a SemanticZoom, the primary interaction gesture in the ZoomedOutView
			// should be used to jump back into the ZoomedInView
			if (spSemanticZoom is not null && !isZoomedInView)
			{
				if (clickedContainer is ListViewBaseItem pItem)
				{
					var focusedIndexInZoomedOutView = -1;

					// Make the item the target of our jump
					FocusItem(isKeyboardInput ? FocusState.Keyboard : FocusState.Pointer, pItem);
					focusedIndexInZoomedOutView = IndexFromContainer(pItem);
					SetFocusedIndex(focusedIndexInZoomedOutView);

					// Jump to this item
					spSemanticZoom.ToggleActiveViewWithFocusState(
						isKeyboardInput ? FocusState.Keyboard : FocusState.Pointer);
				}

				return;
			}

			// If we're not the ZoomedOutView of a SemanticZoom,
			// do a regular primary interaction.

			if (IsItemClickEnabled)
			{
				// This is required for the NavigationView which references a non-public issue (#17546992 in NavigationViewList)
				IsItemItsOwnContainerOverride(clickedItem);

				ItemClick?.Invoke(this, new ItemClickEventArgs { ClickedItem = clickedItem });
			}

			//Handle selection
			switch (SelectionMode)
			{
				case ListViewSelectionMode.None:
					break;
				case ListViewSelectionMode.Single:
					SingleSelectionCase();
					break;
				case ListViewSelectionMode.Multiple:
					MultipleSelectionCase();
					break;
				case ListViewSelectionMode.Extended:
					ExtendedSelectionCase();
					break;
			}

			void SingleSelectionCase()
			{

				if (ItemsSource is ICollectionView collectionView)
				{
					//NOTE: Windows seems to call MoveCurrentTo(item); we set position instead to have expected behavior when you have duplicate items in the list.
					collectionView.MoveCurrentToPosition(clickedIndex);

					// The CollectionView may have intercepted the change
					clickedIndex = collectionView.CurrentPosition;
				}

				if (modifiers.HasFlag(VirtualKeyModifiers.Control) && clickedIndex == SelectedIndex)
				{
					SelectedIndex = -1;
				}
				else
				{
					SelectedIndex = clickedIndex;
				}
			}

			void MultipleSelectionCase()
			{

				if (!modifiers.HasFlag(VirtualKeyModifiers.Shift))
				{
					FlipSelectionInMultipleSelection(clickedItem, clickedContainer);
					return;
				}

				// if shift is held, all items between the clicked item and the previously
				// focused item match the selection of the previously focused item
				var newSelection = IsSelected(focusedContainer, focusedItem);

				var multipleLowerBound = Math.Min(focusedIndex, clickedIndex);
				var multipleUpperBound = Math.Max(focusedIndex, clickedIndex);

				for (var currentIndex = multipleLowerBound; currentIndex <= multipleUpperBound; currentIndex++)
				{
					var currentItem = ItemFromIndex(currentIndex);
					var currentContainer = ContainerFromItem(currentItem) as SelectorItem;

					if (IsSelected(currentContainer, currentItem) != newSelection)
					{
						FlipSelectionInMultipleSelection(currentItem, currentContainer);
					}
				}
			}

			void ExtendedSelectionCase()
			{

				if (modifiers.HasFlag(VirtualKeyModifiers.Shift))
				{
					// if shift is held, all items between the clicked item and the previously
					// focused item are selected. Everything else is unselected.
					var extendedLowerBound = Math.Min(clickedIndex, ExtendedShiftSelectionStart);
					var extendedUpperBound = Math.Max(clickedIndex, ExtendedShiftSelectionStart);

					for (var currentIndex = 0; currentIndex < Items.Count; currentIndex++)
					{
						var currentItem = ItemFromIndex(currentIndex);
						var currentContainer = ContainerFromItem(currentItem) as SelectorItem;

						if (currentIndex > extendedUpperBound || currentIndex < extendedLowerBound)
						{
							UnselectInMultipleSelection(currentItem, currentContainer);
						}
						else
						{
							SelectInMultipleSelection(currentItem, currentContainer);
						}
					}

					return;
				}

				// any click but a shift-click marks the start of a new selection
				// even if the click actually unselects an item
				ExtendedShiftSelectionStart = clickedIndex;

				if (modifiers.HasFlag(VirtualKeyModifiers.Control))
				{
					FlipSelectionInMultipleSelection(clickedItem, clickedContainer);
					return;
				}

				// no modifiers
				// Act like single selection mode i.e. set one, unset everything else
				for (var currentIndex = 0; currentIndex < Items.Count; currentIndex++)
				{
					if (currentIndex != clickedIndex)
					{
						var currentItem = ItemFromIndex(currentIndex);
						var currentContainer = ContainerFromItem(currentItem) as SelectorItem;

						UnselectInMultipleSelection(currentItem, currentContainer);
					}
				}

				SelectInMultipleSelection(clickedItem, clickedContainer);
			}
		}

		private void FlipSelectionInMultipleSelection(object item, SelectorItem container)
		{
			bool wasSelected = SelectedItems.Remove(item);
			if (!wasSelected)
			{
				SelectedItems.Add(item);
			}

			if (container is { })
			{
				container.IsSelected = !wasSelected;
			}
		}

		private void SelectInMultipleSelection(object item, SelectorItem container)
		{
			if (!SelectedItems.Contains(item))
			{
				SelectedItems.Add(item);
				if (container is { } selectorItem)
				{
					selectorItem.IsSelected = true;
				}
			}
		}

		private void UnselectInMultipleSelection(object item, SelectorItem container)
		{
			if (SelectedItems.Remove(item))
			{
				if (container is { } selectorItem)
				{
					selectorItem.IsSelected = false;
				}
			}
		}

		private void SetSelectedState(int clickedIndex, bool selected)
		{
			if (ContainerFromIndex(clickedIndex) is SelectorItem selectorItem)
			{
				selectorItem.IsSelected = selected;
			}
		}

		internal protected override void OnDataContextChanged(DependencyPropertyChangedEventArgs e)
		{
			base.OnDataContextChanged(e);

			// Propagate the DataContext manually, since ItemsPanelRoot isn't really part of the visual tree
			ItemsPanelRoot?.SetValue(DataContextProperty, DataContext, DependencyPropertyValuePrecedences.Inheritance);

			OnDataContextChangedPartial();
		}

		partial void OnDataContextChangedPartial();

		internal object ResolveFooterContext()
		{
			return ResolveHeaderOrFooterContext(FooterProperty, FooterTemplateProperty);
		}

		internal override void OnItemsSourceSingleCollectionChanged(object sender, NotifyCollectionChangedEventArgs args, int section)
		{
			if (RefreshOnCollectionChanged)
			{
				completeRefresh();
				return;
			}

			// https://blog.stephencleary.com/2009/07/interpreting-notifycollectionchangedeve.html
			switch (args.Action)
			{
				case NotifyCollectionChangedAction.Add:
					if (AreEmptyGroupsHidden && (sender as IEnumerable).Count() == args.NewItems.Count)
					{
						//If HidesIfEmpty is true and a group becomes non-empty it is 'new' from the view of UICollectionView and we need to reset state
						// TODO: This could call AddGroup now that it's implemented
						completeRefresh();
						return;
					}
					if (this.Log().IsEnabled(Uno.Foundation.Logging.LogLevel.Debug))
					{
						this.Log().Debug($"Inserting {args.NewItems.Count} items starting at {args.NewStartingIndex}");
					}

					// Because new items are added, the containers for existing items with higher indices
					// will be moved, and we must make sure to increase their indices
					SaveContainersBeforeAddForIndexRepair(args.NewItems, args.NewStartingIndex, args.NewItems.Count);
					AddItems(args.NewStartingIndex, args.NewItems.Count, section);
					RepairIndices();

					break;
				case NotifyCollectionChangedAction.Remove:
					if (AreEmptyGroupsHidden && (sender as IEnumerable).None())
					{
						//If HidesIfEmpty is true and a group becomes empty it is 'vanished' from the view of UICollectionView and we need to reset state
						// TODO: This could call RemoveGroup now that it's implemented
						completeRefresh();
						return;
					}
					if (this.Log().IsEnabled(Uno.Foundation.Logging.LogLevel.Debug))
					{
						this.Log().Debug($"Deleting {args.OldItems.Count} items starting at {args.OldStartingIndex}");
					}

					SaveContainersBeforeRemoveForIndexRepair(args.OldStartingIndex, args.OldItems.Count);
					var removedContainers = CaptureContainers(args.OldStartingIndex, args.OldItems.Count);
					RemoveItems(args.OldStartingIndex, args.OldItems.Count, section);
					RepairIndices();
					DetachRemovedOwnContainers(removedContainers);
					CleanUpContainers(removedContainers);

					break;
				case NotifyCollectionChangedAction.Replace:
					if (this.Log().IsEnabled(Uno.Foundation.Logging.LogLevel.Debug))
					{
						this.Log().Debug($"Replacing {args.NewItems.Count} items starting at {args.NewStartingIndex}");
					}

					ReplaceItems(args.NewStartingIndex, args.NewItems.Count, section);
					UnselectReplacedItems(args.OldItems);

					break;
				case NotifyCollectionChangedAction.Move:
					var moveCount = args.OldItems?.Count ?? args.NewItems?.Count ?? 0;
					if (moveCount == 0 || args.OldStartingIndex == args.NewStartingIndex)
					{
						break;
					}

					if (this.Log().IsEnabled(Uno.Foundation.Logging.LogLevel.Debug))
					{
						this.Log().Debug($"Moving {moveCount} items from {args.OldStartingIndex} to {args.NewStartingIndex}");
					}

					var flatOldIdx = GetIndexFromIndexPath(Uno.UI.IndexPath.FromRowSection(args.OldStartingIndex, section));
					var flatNewIdx = GetIndexFromIndexPath(Uno.UI.IndexPath.FromRowSection(args.NewStartingIndex, section));
					SaveContainersBeforeMoveForIndexRepair(flatOldIdx, flatNewIdx, moveCount);
					MoveItems(args.OldStartingIndex, args.NewStartingIndex, moveCount, section);
					RepairIndices();

					break;
				case NotifyCollectionChangedAction.Reset:
					CleanUpAllContainers();
					Refresh();
					break;
			}

			//Call base after so that list state is 'fresh' when we update SelectedItem
			base.OnItemsSourceSingleCollectionChanged(sender, args, section);

			void completeRefresh()
			{
				Refresh();
				ObserveCollectionChanged();
				base.OnItemsSourceSingleCollectionChanged(sender, args, section);
			}
		}

		/// <summary>
		/// Stores materialized containers starting a given index, so that their
		/// ItemsControl.IndexForContainerProperty can be updated after the collection changes.		
		/// </summary>
		/// <param name="startingIndex">The minimum index of containers we care about.</param>
		/// <param name="indexChange">How does the index change.</param>
		private void SaveContainersBeforeAddForIndexRepair(IList addedItems, int startingIndex, int indexChange)
		{
			_containersForIndexRepair.Clear();
			foreach (var container in MaterializedContainers)
			{
				var currentIndex = (int)container.GetValue(ItemsControl.IndexForItemContainerProperty);
				if (currentIndex is -1 && container is ContentControl ctrl)
				{
					var offset = addedItems.IndexOf(ctrl.Content);
					if (offset >= 0)
					{
						_containersForIndexRepair.Add(container, startingIndex + offset);
					}
				}
				else if (currentIndex >= startingIndex)
				{
					// we store the index, that should be set after the collection change
					_containersForIndexRepair.Add(container, currentIndex + indexChange);
				}
			}
		}

		/// <summary>
		/// Stores materialized containers starting a given index, so that their
		/// ItemsControl.IndexForContainerProperty can be updated after the collection changes.		
		/// </summary>
		/// <param name="startingIndex">The minimum index of containers we care about.</param>
		/// <param name="indexChange">How does the index change.</param>
		private void SaveContainersBeforeRemoveForIndexRepair(int startingIndex, int indexChange)
		{
			_containersForIndexRepair.Clear();

			var firstRemainingIndex = startingIndex + indexChange;
			foreach (var container in MaterializedContainers)
			{
				var currentIndex = (int)container.GetValue(ItemsControl.IndexForItemContainerProperty);
				if (currentIndex < startingIndex)
				{
					continue;
				}

				if (currentIndex < firstRemainingIndex)
				{
					_containersForIndexRepair.Add(container, IntBoxes.NegativeOne);
				}
				else
				{
					// we store the index, that should be set after the collection change
					_containersForIndexRepair.Add(container, currentIndex - indexChange);
				}
			}
		}

		/// <summary>
		/// Stores materialized containers in the affected range so that their
		/// <see cref="ItemsControl.IndexForItemContainerProperty"/> can be updated after a Move.
		/// </summary>
		private void SaveContainersBeforeMoveForIndexRepair(int oldStartingIndex, int newStartingIndex, int count)
		{
			_containersForIndexRepair.Clear();

			if (oldStartingIndex == newStartingIndex)
			{
				return;
			}

			foreach (var container in MaterializedContainers)
			{
				var currentIndex = (int)container.GetValue(ItemsControl.IndexForItemContainerProperty);

				if (currentIndex >= oldStartingIndex && currentIndex < oldStartingIndex + count)
				{
					// Moved item — preserve relative offset within the range
					_containersForIndexRepair.Add(container, newStartingIndex + (currentIndex - oldStartingIndex));
				}
				else if (oldStartingIndex < newStartingIndex)
				{
					// Forward move: items in gap (oldEnd, newEnd] shift down by count
					if (currentIndex > oldStartingIndex + count - 1 && currentIndex <= newStartingIndex + count - 1)
					{
						_containersForIndexRepair.Add(container, currentIndex - count);
					}
				}
				else
				{
					// Backward move: items in gap [newStartingIndex, oldStartingIndex) shift up by count
					if (currentIndex >= newStartingIndex && currentIndex < oldStartingIndex)
					{
						_containersForIndexRepair.Add(container, currentIndex + count);
					}
				}
			}
		}

		/// <summary>
		/// Sets the indices of stored materialized containers to the appropriate index after
		/// collection change.
		/// </summary>
		private void RepairIndices()
		{
			foreach (var containerPair in _containersForIndexRepair)
			{
				containerPair.Key.SetValue(ItemsControl.IndexForItemContainerProperty, containerPair.Value);
			}
			_containersForIndexRepair.Clear();
		}

		private void CleanUpAllContainers()
		{
			if (ShouldItemsControlManageChildren)
			{
				return;
			}

			foreach (var container in MaterializedContainers)
			{
				CleanUpContainer(container);
			}
			ItemsPanelRoot?.Children?.Clear();
		}

		private ICollection<DependencyObject> CaptureContainers(int startingIndex, int length)
		{
			if (ShouldItemsControlManageChildren)
			{
				return Array.Empty<DependencyObject>();
			}

			var containers = new List<DependencyObject>(length);
			foreach (var container in MaterializedContainers)
			{
				var index = (int)container.GetValue(ItemsControl.IndexForItemContainerProperty);
				if (startingIndex <= index && index < startingIndex + length)
				{
					containers.Add(container);
				}
			}
			return containers;
		}

		private void CleanUpContainers(ICollection<DependencyObject> containersToCleanup)
		{
			foreach (var container in containersToCleanup)
			{
				CleanUpContainer(container);
			}
		}

		// Uno specific: the layouter takes a removed container out of the panel only at its next measure. An item that is its
		// own container leaves the panel now, as with WinUI's generator, so the app can add it again right away (a move).
		private static void DetachRemovedOwnContainers(ICollection<DependencyObject> removedContainers)
		{
			foreach (var container in removedContainers)
			{
				if (container is UIElement { IsOwnContainer: true } element)
				{
					element.RemoveFromParentElement();
				}
			}
		}

		protected override void OnItemsSourceChanged(DependencyPropertyChangedEventArgs e)
		{
			base.OnItemsSourceChanged(e);

			InitializeDataSourceSelectionInfo();
		}

		internal override void OnItemsSourceGroupsChanged(object sender, NotifyCollectionChangedEventArgs args)
		{
			if (RefreshOnCollectionChanged)
			{
				Refresh();
				ObserveCollectionChanged();
				base.OnItemsSourceGroupsChanged(sender, args);
				return;
			}

			switch (args.Action)
			{
				case NotifyCollectionChangedAction.Add:
					//Add group header(s), group items
					for (int i = args.NewStartingIndex; i < args.NewStartingIndex + args.NewItems.Count; i++)
					{
						// On Android we add all items before any group headers; otherwise, since group headers are 'after' all items in the indexing 
						// used by the RecyclerView adapter, the additions will not be registered correctly.
						AddGroupItems(i);
					}
					for (int i = args.NewStartingIndex; i < args.NewStartingIndex + args.NewItems.Count; i++)
					{
						// Notify add of groups that are visible to the native list
						if (!AreEmptyGroupsHidden || GetGroupCount(i) > 0)
						{
							var adjustedIndex = AdjustGroupIndexForHidesIfEmpty(i);
							AddGroup(adjustedIndex);
						}
					}
					break;
				case NotifyCollectionChangedAction.Remove:
					// For Android, remove old group items and add new group items
					for (int i = args.OldItems.Count - 1; i >= 0; i--)
					{
						RemoveGroupItems(args.OldStartingIndex + i, GetCachedGroupCount(args.OldStartingIndex + i));
					}
					for (int i = args.OldItems.Count - 1; i >= 0; i--)
					{
						// Notify remove of groups that are visible to the native list
						if (!AreEmptyGroupsHidden || GetCachedGroupCount(args.OldStartingIndex + i) > 0)
						{
							var adjustedIndex = AdjustGroupIndexForHidesIfEmpty(args.OldStartingIndex + i);
							RemoveGroup(adjustedIndex);
						}
					}
					break;
				case NotifyCollectionChangedAction.Replace:
					// For Android, remove old group items and add new group items
					for (int i = args.OldItems.Count - 1; i >= 0; i--)
					{
						RemoveGroupItems(args.OldStartingIndex + i, GetCachedGroupCount(args.OldStartingIndex + i));
					}
					for (int i = args.NewStartingIndex; i < args.NewStartingIndex + args.NewItems.Count; i++)
					{
						AddGroupItems(i);
					}

					for (int i = args.NewStartingIndex; i < args.NewStartingIndex + args.NewItems.Count; i++)
					{
						var adjustedIndex = AdjustGroupIndexForHidesIfEmpty(i);
						ReplaceGroup(adjustedIndex);
					}
					break;
				default:
					//TODO: handle Move
					Refresh();
					break;
			}

			ObserveCollectionChanged();

			base.OnItemsSourceGroupsChanged(sender, args);
		}

		/// <summary>
		/// Update onscreen group header DataContext when ICollectionViewGroup.Group property changes.
		/// </summary>
		internal override void OnGroupPropertyChanged(ICollectionViewGroup group, int groupIndex)
		{
			base.OnGroupPropertyChanged(group, groupIndex);

			var groupContainer = ContainerFromGroupIndex(groupIndex);

			if (groupContainer != null)
			{
				groupContainer.DataContext = group.Group;
			}
		}

		protected override void PrepareContainerForItemOverride(DependencyObject element, object item)
		{
			// Index will be repaired by virtue of ItemsControl
			_containersForIndexRepair.Remove(element);

			// MUX Reference ListViewBase_Partial.cpp, lines 238-266
			if (element is ListViewBaseItem listViewBaseItem)
			{
				// Update all states at once whichever changes are made by bases classes
				// Suspends the VisualState changes in order to "batch" them at the end of the preparation
				using (new StateChangeSuspender(listViewBaseItem))
				{
					listViewBaseItem.ClearInteractionState();

					// Will call UpdateVisualState for us.
					base.PrepareContainerForItemOverride(element, item);
				}
			}
			else
			{
				// Uno-specific: WinUI does nothing for non-ListViewBaseItem containers.
				base.PrepareContainerForItemOverride(element, item);

				if (element is SelectorItem selectorItem)
				{
					selectorItem.UpdateMultiSelectStates(useTransitions: selectorItem.IsLoaded);
				}
			}
		}

		internal override void ContainerPreparedForItem(object item, SelectorItem itemContainer, int itemIndex)
		{
			base.ContainerPreparedForItem(item, itemContainer, itemIndex);

			PrepareContainerForDragDrop(itemContainer);

			// WinUI raises ContainerContentChanging once the container has its template, so handlers can
			// use ContentTemplateRoot. A new container only gets its template on its first measure, after
			// it is added to the panel: hold the event until its template root is reported (SelectorItem).
			// A collapsed container is never measured: like WinUI, raise it now, without a template root.
			if (itemContainer is { TemplatedRoot: null, Visibility: not Visibility.Collapsed })
			{
				itemContainer.PendingContainerContentChanging = (item, itemIndex);
			}
			else
			{
				if (itemContainer is not null)
				{
					itemContainer.PendingContainerContentChanging = null;
				}

				RaiseContainerContentChanging(item, itemContainer, itemIndex);
			}
		}

		internal void RaiseContainerContentChanging(object item, SelectorItem itemContainer, int itemIndex)
			=> ContainerContentChanging?.Invoke(this, new ContainerContentChangingEventArgs(item, itemContainer, itemIndex));

		internal override void ContainerClearedForItem(object item, SelectorItem itemContainer)
		{
			if (itemContainer is not null)
			{
				itemContainer.PendingContainerContentChanging = null;
			}

			ClearContainerForDragDrop(itemContainer);

			base.ContainerClearedForItem(item, itemContainer);
		}

		/// <summary>
		/// Insert items in a newly inserted group. This is only needed on Android, which doesn't natively support the concept of a group.
		/// </summary>
		partial void AddGroupItems(int groupIndex);

		/// <summary>
		/// Remove items in a disappearing group. This is only needed on Android, which doesn't natively support the concept of a group.
		/// </summary>
		partial void RemoveGroupItems(int groupIndex, int groupCount);

		/// <summary>
		/// In a multi-selection, unselects the replaced items, which are no longer in the list, and keeps the rest selected.
		/// </summary>
		private void UnselectReplacedItems(IList oldItems)
		{
			if (!IsSelectionMultiple || oldItems is null)
			{
				return;
			}

			var removed = oldItems.Cast<object>().Where(SelectedItems.Contains).ToObjectArray();
			if (removed.Length == 0)
			{
				return;
			}

			var items = GetItems();
			try
			{
				_modifyingSelectionInternally = true;
				_isUpdatingSelection = true;
				foreach (var item in removed)
				{
					SelectedItems.Remove(item);
				}

				var itemIndex = SelectedItems.Select(item => (int?)items.IndexOf(item)).FirstOrDefault(index => index > -1);
				SelectedItem = itemIndex is { } index ? items.ElementAt(index) : null;
				SelectedIndex = itemIndex ?? -1;
			}
			finally
			{
				_modifyingSelectionInternally = false;
				_isUpdatingSelection = false;
			}

			InvokeSelectionChanged(removed, Array.Empty<object>());
		}

		/// <summary>
		/// Carry out collection Replace action. We just rebind the existing item, rather than calling the native replace method, to minimize 'flicker' when the item is nearly the same. 
		/// </summary>
		private void ReplaceItems(int firstItem, int count, int section)
		{
			for (int i = 0; i < count; i++)
			{
				var unoIndexPath = Uno.UI.IndexPath.FromRowSection(firstItem + i, section);
				var flatIndex = GetIndexFromIndexPath(unoIndexPath);
				var container = MaterializedContainers.FirstOrDefault(c => (int)c.GetValue(IndexForItemContainerProperty) == flatIndex);
				if (container is UIElement { IsGeneratedContainer: false } || (container != null && IsItemItsOwnContainer(ItemFromIndex(flatIndex))))
				{
					// The old or the new item is its own container, so the element in the panel changes: swap it like a
					// remove and an insert, rather than re-preparing the old element for the new item.
					container.SetValue(IndexForItemContainerProperty, IntBoxes.NegativeOne);
					RemoveItems(unoIndexPath.Row, 1, section);
					AddItems(unoIndexPath.Row, 1, section);
					CleanUpContainer(container);
				}
				else if (container != null)
				{
					PrepareContainerForIndex(container, flatIndex);
				}
				else
				{
					// On Android, if we can't find a materialized view to rebind, we call the native replace-equivalent to make sure that
					// views awaiting recycling are correctly marked as needing rebinding.
					NativeReplaceItems(i, 1, section);
				}
			}
		}

		partial void NativeReplaceItems(int firstItem, int count, int section);

		internal object ResolveHeaderContext()
		{
			return ResolveHeaderOrFooterContext(HeaderProperty, HeaderTemplateProperty);
		}

		/// <summary>
		/// Resolve the context to use for header/footer. This should be the Header/Footer properties if they are set;
		/// if not, but the HeaderTemplate/FooterTemplate is non-null, then the ListViewBase's DataContext should be used.
		/// </summary>
		private object ResolveHeaderOrFooterContext(DependencyProperty contextProperty, DependencyProperty templateProperty)
		{
			if (this.IsDependencyPropertySet(contextProperty))
			{
				return GetValue(contextProperty);
			}
			else if (GetValue(templateProperty) != null)
			{
				return DataContext;
			}
			else
			{
				return null;
			}
		}

		internal override bool IsSelected(int index)
		{
			if (SelectionMode == ListViewSelectionMode.None)
			{
				return false;
			}
			else if (DataSourceAsSelectionInfo is { } info)
			{
				return info.IsSelected(index);
			}
			else if (SelectionMode == ListViewSelectionMode.Single)
			{
				return index == SelectedIndex;
			}
			else if (SelectionMode is ListViewSelectionMode.Multiple or ListViewSelectionMode.Extended)
			{
				return SelectedItems.Any(item => IndexFromItem(item).Equals(index));
			}
			else
			{
				return false;
			}
		}

		/// <summary>
		/// Try to fetch more items, if the ItemsSource supports <see cref="ISupportIncrementalLoading"/>.
		/// </summary>
		/// <param name="currentLastItem">The last item index currently visible. (In practice this may also be less than the last visible index, without ill effects.)</param>
		internal void TryLoadMoreItems(int currentLastItem)
		{
			if (CanLoadItems)
			{
				// IncrementalLoadingThreshold = 0 means 'load when we have less than a page of items left to show'
				var desiredItemBuffer = (IncrementalLoadingThreshold + 1) * PageSize;
				var remainingItems = NumberOfItems - 1 - currentLastItem;
				if (remainingItems <= desiredItemBuffer)
				{
					var pageSize = Math.Max(1, PageSize); //TODO: PageSize should probably report how many items *could* fit on the page (based on item extent /viewport height), not how many actually do
					TryLoadMoreItemsInner((int)(DataFetchSize * pageSize));
				}
			}
		}

		private void TryLoadFirstItem()
		{
			if (CanLoadItems)
			{
				TryLoadMoreItemsInner(1);
			}
		}

		/// <summary>
		/// True if the source is an <see cref="ISupportIncrementalLoading"/> with more items, incremental loading is enabled, and no request is pending.
		/// </summary>
		private bool CanLoadItems => !_isIncrementalLoadingInFlight
			&& IncrementalLoadingTrigger == IncrementalLoadingTrigger.Edge
			&& SourceHasMoreItems;

		private bool SourceHasMoreItems => (GetItems() is ISupportIncrementalLoading incrementalSource && incrementalSource.HasMoreItems) ||
			(GetItems() is ICollectionView collectionView && collectionView.HasMoreItems);

		private void TryLoadMoreItemsInner(int count)
		{
			_isIncrementalLoadingInFlight = true;
			_ = LoadMoreItemsAsync(GetItems(), (uint)count);
		}

		private async Task LoadMoreItemsAsync(object incrementalSource, uint count)
		{
			LoadMoreItemsResult result = default(LoadMoreItemsResult);
			try
			{
				if (incrementalSource is ISupportIncrementalLoading supportIncrementalLoading)
				{
					result = await supportIncrementalLoading.LoadMoreItemsAsync(count);
				}
				else if (incrementalSource is ICollectionView collectionView)
				{
					result = await collectionView.LoadMoreItemsAsync(count);
				}
				else
				{
					throw new InvalidOperationException();
				}
			}
			catch (Exception e)
			{
				if (this.Log().IsEnabled(Uno.Foundation.Logging.LogLevel.Warning))
				{
					this.Log().Warn($"{nameof(LoadMoreItemsAsync)} failed.", e);
				}
			}
			finally
			{
				_isIncrementalLoadingInFlight = false;
			}

			// If we got some items, try to get some more if we haven't filled the desired buffer. This is mainly needed to handle an 
			// unfilled viewport because PageSize doesn't return the 'potential' number of visible items.
			if (result.Count > 0)
			{
				TryLoadMoreItems();
			}
		}
	}
}
