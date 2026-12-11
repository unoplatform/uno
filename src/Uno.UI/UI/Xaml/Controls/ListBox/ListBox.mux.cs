// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT License. See LICENSE in the project root for license information.

// MUX Reference ListBox_Partial.cpp, tag winui3/release/2.7.2, commit 1b5b1a0c

#nullable enable

using System;
using System.Collections.Generic;
using Microsoft.UI.Xaml.Automation.Peers;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Input;
using Uno.UI.Xaml.Core;
using Windows.Foundation.Collections;
using Windows.System;

namespace Microsoft.UI.Xaml.Controls;

partial class ListBox
{
	// anchor index shouldn't be negative.
	private uint? m_pAnchorIndex;

	public ListBox()
	{
		DefaultStyleKey = typeof(ListBox);

		Initialize();
	}

	internal override void OnPropertyChanged2(DependencyPropertyChangedEventArgs args)
	{
		base.OnPropertyChanged2(args);

		if (args.Property == SelectionModeProperty)
		{
			OnSelectionModeChanged((SelectionMode)args.NewValue);
		}
		else if (args.Property == IsSelectionActiveProperty)
		{
			OnIsSelectionActiveChanged();
		}
	}

	// Handler for selection mode changed event.
	private void OnSelectionModeChanged(SelectionMode newValue)
	{
		if (SelectionMode.Single == newValue)
		{
			var selectedIndex = SelectedIndex;

			if (selectedIndex > -1)
			{
				MakeSingleSelection((uint)selectedIndex, false /*animateIfBringIntoView*/, null);
			}
		}

		// Update the selection mode
		UpdateCVSynchronizationState();
	}

	// Called when the IsEnabled property changes.
	private protected override void OnIsEnabledChanged(IsEnabledChangedEventArgs e)
	{
		base.OnIsEnabledChanged(e);

		UpdateVisualState(true);
	}

	// Change to the correct visual state for the ListBox.
	private protected override void ChangeVisualState(bool useTransitions)
	{
		var bIsEnabled = IsEnabled;
		var bHasFocus = HasFocus();

		if (!bIsEnabled)
		{
			GoToState(useTransitions, "Disabled");
		}
		else
		{
			GoToState(useTransitions, "Normal");
		}

		if (bHasFocus)
		{
			GoToState(useTransitions, "Focused");
		}
		else
		{
			GoToState(useTransitions, "Unfocused");
		}
	}

	/// <summary>
	/// Gets the list of currently selected items for the ListBox control.
	/// </summary>
	public IList<object> SelectedItems => (IList<object>)SelectedItemsInternal!;

	// Property to control whether or not Selector will allow multiple items to be selected at once
	internal override bool CanSelectMultiple => SelectionMode.Single != SelectionMode;

	// Determines if the specified item is (or is eligible to be) its own container.
	protected override bool IsItemItsOwnContainerOverride(object item) => item is ListBoxItem;

	// Creates or identifies the element that is used to display the given item.
	protected override DependencyObject GetContainerForItemOverride() => new ListBoxItem { IsGeneratedContainer = true };

	// Called when the control got focus.
	protected override void OnGotFocus(RoutedEventArgs e)
	{
		base.OnGotFocus(e);

		if (!IsFocusEngagementEnabled || IsFocusEngaged)
		{
			var hasFocus = HasFocus();
			var isOriginalSource = ReferenceEquals(e.OriginalSource, this);

			FocusChanged(hasFocus, isOriginalSource);
		}
	}

	// Called when the control lost focus.
	protected override void OnLostFocus(RoutedEventArgs e)
	{
		base.OnLostFocus(e);

		var hasFocus = HasFocus();
		var isOriginalSource = ReferenceEquals(e.OriginalSource, this);
		FocusChanged(hasFocus, isOriginalSource);
	}

	// Called when the focus has changed.
	private void FocusChanged(bool hasFocus, bool self)
	{
		if (self)
		{
			IsSelectionActive = hasFocus;

			if (hasFocus)
			{
				SetFocusedItem(GetFocusedIndex() < 0 ? 0 : GetFocusedIndex(), true);
			}
		}

		UpdateVisualState(true);
	}

	// Responds to the KeyDown event.
	protected override void OnKeyDown(KeyRoutedEventArgs args)
	{
		var handled = false;
		VirtualKeyModifiers nModifierKeys;
		var mode = SelectionMode.Single;
		var newFocusedIndex = -1;

		base.OnKeyDown(args);
		handled = args.Handled;
		if (handled)
		{
			return;
		}

		var key = args.Key;
#if HAS_UNO
		// TODO Uno: injected keys don't update the key state GetKeyboardModifiers reads, so the event's modifiers are used.
		using var modifiersScope = SetCurrentInputModifiers(args.KeyboardModifiers);
#endif

		switch (key)
		{
			case VirtualKey.Enter:
				{
					// TODO: Query for accepts return attached property when bug#99090 is fixed
					var acceptsReturn = true;
					if (!acceptsReturn)
					{
						break;
					}
				}
				goto case VirtualKey.Space;
			case VirtualKey.Space:
				nModifierKeys = GetKeyboardModifiers();
				if (VirtualKeyModifiers.Menu != (nModifierKeys &
					(VirtualKeyModifiers.Menu | VirtualKeyModifiers.Menu)))
				{
					// KeyRoutedEventArgs.OriginalSource (used by WPF) isn't available in Silverlight; use FocusManager.GetFocusedElement instead
					if (args.OriginalSource is ListBoxItem spListBoxItem)
					{
						HandleItemSelection(spListBoxItem, false);
						handled = true;
					}
				}
				break;
			case VirtualKey.Home:
			case VirtualKey.End:
			case VirtualKey.PageUp:
			case VirtualKey.GamepadLeftTrigger:
			case VirtualKey.GamepadLeftShoulder:
			case VirtualKey.PageDown:
			case VirtualKey.GamepadRightTrigger:
			case VirtualKey.GamepadRightShoulder:
			case VirtualKey.Left:
			case VirtualKey.Up:
			case VirtualKey.Right:
			case VirtualKey.Down:
				{
					newFocusedIndex = GetFocusedIndex();
					HandleNavigationKey(key, /*scrollViewport*/ true, ref newFocusedIndex);
				}
				break;
			case VirtualKey.A:
				mode = SelectionMode;
				if (mode != SelectionMode.Single)
				{
					nModifierKeys = GetKeyboardModifiers();
					if (VirtualKeyModifiers.Control ==
						(nModifierKeys & VirtualKeyModifiers.Control))
					{
						var itemCount = Items.Size;
						var itemCountSelected = (uint)SelectedItems.Count;

						if (itemCount != 0)
						{
							if (itemCount == itemCountSelected)
							{
								DeselectAllItems();
							}
							else
							{
								SelectAllItems();
							}
							handled = true;
						}
					}
				}
				break;
			default:
				global::System.Diagnostics.Debug.Assert(!handled);
				break;
		}

		if (newFocusedIndex != -1 && newFocusedIndex != GetFocusedIndex())
		{
			handled = true;
			var nCount = Items.Size;

			newFocusedIndex = Math.Min(newFocusedIndex, (int)nCount - 1);
			if (0 <= newFocusedIndex)
			{
				mode = SelectionMode;
				nModifierKeys = GetKeyboardModifiers();

				if (mode == SelectionMode.Extended &&
					(VirtualKeyModifiers.Shift ==
						(nModifierKeys & VirtualKeyModifiers.Shift)))
				{
					// if keyboard Modifier is Shift key and mode is Extended we need to reselect range
					// and set focus to focused index and bring it into the view if necessary.
					MakeRangeSelection(
						(uint)newFocusedIndex,
						/*clearOldSelection*/ !(VirtualKeyModifiers.Control ==
						(nModifierKeys & VirtualKeyModifiers.Control)));
				}
				else if ((VirtualKeyModifiers.Control ==
						 (nModifierKeys & VirtualKeyModifiers.Control)) ||
						 mode == SelectionMode.Multiple)
				{
					// if keyboard Modifier is Ctrl key or mode is Multiple we just want to move the focus
					// to focused index and bring it into the view if necessary.
				}
				else
				{
					var singleSelectionFollowsFocus = SingleSelectionFollowsFocus;

					// If mode is single selection, select only if DoesSingleSelectionFollowsFocus is true
					if ((mode == SelectionMode.Single && singleSelectionFollowsFocus) ||
						mode != SelectionMode.Single)
					{
						// for all other cases we should select just this item and move focus
						// to focused index and bring it into the view if necessary.
						MakeSingleSelection((uint)newFocusedIndex, false /*animateIfBringIntoView*/, null);
					}
				}

				SetFocusedItem(newFocusedIndex, true /*shouldScrollIntoView*/, false /*forceFocus*/, FocusState.Keyboard);
			}
		}

		if (handled)
		{
			args.Handled = true;
		}
	}

	// Handler for when a ListBoxItem is clicked
	// allows different behavior based on the current SelectionMode
	internal override bool OnSelectorItemClicked(SelectorItem pSelectorItem)
	{
		bool pFocused;

		if (pSelectorItem is ListBoxItem spListBoxItem)
		{
			var alreadyHasFocus = spListBoxItem.HasFocus();

			pFocused = spListBoxItem.Focus(FocusState.Pointer);

			if (pFocused)
			{
				HandleItemSelection(spListBoxItem, true);
			}

			pFocused = spListBoxItem.HasFocus();
			if (pFocused && !alreadyHasFocus)
			{
				spListBoxItem.SetExpectingGotFocusEventFromParentInteraction(true);
			}
		}
		else
		{
			pFocused = base.OnSelectorItemClicked(pSelectorItem);
		}

		return pFocused;
	}

	// Select item(s) based on current selection mode
	private void HandleItemSelection(
		ListBoxItem pListBoxItem,
		bool isMouseSelection)
	{
		var mode = SelectionMode;

		VirtualKeyModifiers nModifierKeys;

		switch (mode)
		{
			case SelectionMode.Single:
				nModifierKeys = GetKeyboardModifiers();
				if (VirtualKeyModifiers.Control ==
					(nModifierKeys & VirtualKeyModifiers.Control))
				{
					MakeToggleSelection(pListBoxItem);
				}
				else
				{
					MakeSingleSelection(pListBoxItem);
				}
				break;

			case SelectionMode.Multiple:
				MakeToggleSelection(pListBoxItem);
				break;

			case SelectionMode.Extended:
				nModifierKeys = GetKeyboardModifiers();
				if ((VirtualKeyModifiers.Shift ==
					(nModifierKeys & VirtualKeyModifiers.Shift)) &&
					(VirtualKeyModifiers.Control ==
					(nModifierKeys & VirtualKeyModifiers.Control)))
				{
					if (isMouseSelection)
					{
						MakeRangeSelection(pListBoxItem, /*clearOldSelection*/ false);
					}
				}
				else if (VirtualKeyModifiers.Shift ==
					(nModifierKeys & VirtualKeyModifiers.Shift))
				{
					MakeRangeSelection(pListBoxItem, /*clearOldSelection*/ true);
				}
				else if (VirtualKeyModifiers.Control ==
					(nModifierKeys & VirtualKeyModifiers.Control))
				{
					MakeToggleSelection(pListBoxItem);
				}
				else
				{
					MakeSingleSelection(pListBoxItem);
				}
				break;
		}

		ElementSoundPlayerService.RequestInteractionSoundForElementStatic(ElementSoundKind.Invoke, this);
	}

	// Called when the IsSelectionActive property has changed.
	private void OnIsSelectionActiveChanged()
	{
		var nSelectedCount = m_selection.GetNumItemsSelected();
		if (nSelectedCount > 0)
		{
			for (uint i = 0; i < nSelectedCount; ++i)
			{
				var itemIndex = m_selection.GetIndexAt(i);
				var spContainer = ContainerFromIndex((int)itemIndex);
				if (spContainer is ListBoxItem spListBoxItem)
				{
					spListBoxItem.ChangeVisualStateFromOwner(true);
				}
			}
		}
	}

	// Additional processing that occures after Selector has changed the selected item.
	private protected override void OnSelectionChanged(
		int oldSelectedIndex,
		int newSelectedIndex,
		object? pOldSelectedItem,
		object? pNewSelectedItem,
		bool animateIfBringIntoView = false,
		FocusNavigationDirection focusNavigationDirection = FocusNavigationDirection.None)
	{
		var shouldCallBase = false;

		shouldCallBase = ((newSelectedIndex != -1) && (oldSelectedIndex == -1));
		if (!shouldCallBase && (oldSelectedIndex != newSelectedIndex))
		{
			var mode = SelectionMode;
			shouldCallBase = (SelectionMode.Single == mode);
		}

		if (shouldCallBase)
		{
			base.OnSelectionChanged(oldSelectedIndex, newSelectedIndex, pOldSelectedItem, pNewSelectedItem, animateIfBringIntoView, focusNavigationDirection);
		}
	}

	// Handler for when the Items collection is changed. We should adjust _anchorIndex
	// if any item before that index were added or removed.
	protected override void OnItemsChanged(object e)
	{
		var action = CollectionChange.Reset;
		uint index = 0;

		base.OnItemsChanged(e);

		if (m_pAnchorIndex is null)
		{
			return;
		}

		var pArgs = (IVectorChangedEventArgs)e;
		action = pArgs.CollectionChange;

		switch (action)
		{
			case CollectionChange.Reset:
				m_pAnchorIndex = null;
				break;

			case CollectionChange.ItemInserted:
				index = pArgs.Index;
				if (index <= m_pAnchorIndex)
				{
					m_pAnchorIndex++;
				}
				break;

			case CollectionChange.ItemRemoved:
				index = pArgs.Index;
				if (index == m_pAnchorIndex)
				{
					m_pAnchorIndex = null;
				}
				else if (index < m_pAnchorIndex)
				{
					m_pAnchorIndex--;
				}
				break;

			case CollectionChange.ItemChanged:
				index = pArgs.Index;
				if (index == m_pAnchorIndex)
				{
					m_pAnchorIndex = null;
				}
				break;
		}
	}

	// Create ListBoxAutomationPeer to represent the ListBox.
	protected override AutomationPeer OnCreateAutomationPeer() => new ListBoxAutomationPeer(this);

	/// <summary>
	/// Causes the object to scroll into view.
	/// </summary>
	/// <param name="item">The object to scroll to.</param>
	// If it is not visible, it is aligned either at the top or bottom of the viewport.
	public void ScrollIntoView(object item) =>
		ScrollIntoViewInternal(item, /*isHeader*/false, /*isFooter*/false, /*isFromPublicAPI*/true, ScrollIntoViewAlignment.Default);

	// Handles selection of single item, and only that item
	internal override void MakeSingleSelection(
		uint index,
		bool animateIfBringIntoView,
		object? pSelectedItem,
		FocusNavigationDirection focusNavigationDirection = FocusNavigationDirection.None)
	{
		var mode = SelectionMode;

		if (SelectionMode.Extended == mode)
		{
			m_pAnchorIndex = index;
		}

		base.MakeSingleSelection(index, animateIfBringIntoView, pSelectedItem, focusNavigationDirection);
	}

	// Handles selection of single item, and only that item
	private void MakeSingleSelection(
		ListBoxItem pListBoxItem,
		FocusNavigationDirection focusNavigationDirection = FocusNavigationDirection.None)
	{
		var index = IndexFromContainer(pListBoxItem);
		var spSelectedItem = ItemFromContainer(pListBoxItem);

		if (index < 0)
		{
			throw new InvalidOperationException();
		}

		MakeSingleSelection((uint)index, false /*animateIfBringIntoView*/, spSelectedItem, focusNavigationDirection);
	}

	// Toggle IsSelected of item
	private void MakeToggleSelection(ListBoxItem pListBoxItem)
	{
		var mode = SelectionMode;

		if (SelectionMode.Extended == mode)
		{
			var index = IndexFromContainer(pListBoxItem);
			if (index < 0)
			{
				throw new InvalidOperationException();
			}

			m_pAnchorIndex = (uint)index;
		}

		var isSelected = pListBoxItem.IsSelected;
		isSelected = !isSelected;
		pListBoxItem.IsSelected = isSelected;
	}

	// Select a range of items beginning with current anchor
	private void MakeRangeSelection(
		uint index,
		bool clearOldSelection)
	{
		uint anchorIndex = 0;
		var newIndex = index;

		global::System.Diagnostics.Debug.Assert(SelectionMode.Single != SelectionMode, "Invalid selection mode in range selection");

		if (m_pAnchorIndex is not null)
		{
			anchorIndex = m_pAnchorIndex.Value;
		}

		if (anchorIndex > index)
		{
			newIndex = anchorIndex;
			anchorIndex = index;
		}

		// call the Selector::SelectRangeInternal
		SelectRangeInternal((int)anchorIndex /* firstIndex */, newIndex - anchorIndex + 1 /* length */, clearOldSelection /* clearOldSelection */);
	}

	// Select a range of items beginning with current anchor
	private void MakeRangeSelection(
		ListBoxItem pListBoxItem,
		bool clearOldSelection)
	{
		var index = IndexFromContainer(pListBoxItem);

		if (index < 0)
		{
			throw new InvalidOperationException();
		}

		MakeRangeSelection((uint)index, clearOldSelection);
	}

	/// <summary>
	/// Selects all the items in the ListBox.
	/// </summary>
	/// <exception cref="NotSupportedException">The SelectionMode is Single.</exception>
	public void SelectAll()
	{
		var mode = SelectionMode;
		if (mode == SelectionMode.Single)
		{
			// IFC(ErrorHelper::OriginateErrorUsingResourceID(E_NOT_SUPPORTED, ERROR_INVALID_MULTIPLE_SELECT));
			throw new NotSupportedException("SelectAll is not supported when the SelectionMode is Single.");
		}

		SelectAllItems();
	}

	// Selects all the items.
	private void SelectAllItems()
	{
		var nCount = Items.Size;

		if (nCount > 0)
		{
			// call the Selector::SelectRangeInternal
			SelectRangeInternal(0 /* firstIndex */, nCount /* length */, false /* clearOldSelection */);
		}
	}

	// Deselect all the items.
	private void DeselectAllItems() => ClearSelection();

	// Prepares object's state
	private void Initialize() => Loaded += OnLoaded;

	// Loaded event handler.
	private void OnLoaded(object sender, RoutedEventArgs e) => UpdateVisualState(false);
}
