// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT License. See LICENSE in the project root for license information.
// MUX Reference GroupItem_Partial.cpp

#nullable enable

using System;
using DirectUI;
using Microsoft.UI.Xaml.Automation.Peers;
using Microsoft.UI.Xaml.Data;
using Microsoft.UI.Xaml.Input;
using Windows.Foundation;

namespace Microsoft.UI.Xaml.Controls;

partial class GroupItem
{
#if !HAS_UNO // TODO Uno: the constructor is in GroupItem.uno.cs, and there is no generator whose ItemsChanged to detach from.
	public GroupItem()
	{
		m_bWasHidden = false;
		m_previousVisibility = Visibility.Collapsed;
	}

	~GroupItem()
	{
		var spGenerator = m_tpGenerator;
		if (spGenerator != null && m_itemsChangedToken.value != 0)
		{
			spGenerator.remove_ItemsChanged(m_itemsChangedToken);
		}

		var spHeaderControl = m_tpHeaderControl;
		if (spHeaderControl != null)
		{
			spHeaderControl.remove_KeyDown(m_headerKeyDownToken);
		}
	}
#endif

	// Handler for KeyDown on our HeaderContent part.
	private void OnHeaderKeyDown(object? pSender, KeyRoutedEventArgs pArgs)
	{
		if (m_tpHeaderControl is null)
		{
			return;
		}

		if (pArgs.Handled)
		{
			return;
		}

		if (!m_tpHeaderControl.IsEnabled)
		{
			return;
		}

		if (m_wrParentListViewBaseWeakRef is not null && m_wrParentListViewBaseWeakRef.TryGetTarget(out var pParentListViewBase))
		{
			var originalKey = pArgs.OriginalKey;
			var key = pArgs.Key;

			bool isHandled = pParentListViewBase.OnGroupHeaderKeyDown(this, originalKey, key);

			if (isHandled)
			{
				pArgs.Handled = true;
			}
		}
	}

	// Helper to get the HeaderContent corresponding to this group.
	internal Control? GetHeaderContent() => m_tpHeaderControl;

	// Helper to update m_tpHeaderControl. Attaches and/or detaches OnHeaderKeyDown.
	private void SetHeaderContentReference(Control? pHeaderContent)
	{
		if (m_tpHeaderControl is not null)
		{
			m_tpHeaderControl.KeyDown -= OnHeaderKeyDown;
		}

		if (pHeaderContent is not null)
		{
			pHeaderContent.KeyDown += OnHeaderKeyDown;
		}

		m_tpHeaderControl = pHeaderContent;
	}

	// Invoked whenever application code or internal processes call
	// ApplyTemplate.
	protected override void OnApplyTemplate()
	{
		base.OnApplyTemplate();

#if HAS_UNO // TODO Uno: the owner generates the containers of the ItemsControl part.
		var previousItemsControl = m_tpItemsControl;
#endif

		m_tpItemsControl = null;

		// Get the parts
		m_tpItemsControl = GetTemplateChild("ItemsControl") as ItemsControl;

		var spHeaderControl = GetTemplateChild("HeaderContent") as Control;
		SetHeaderContentReference(spHeaderControl);

#if HAS_UNO // TODO Uno: the owner generates the containers of the ItemsControl part.
		OnItemsControlPartApplied(previousItemsControl);
#endif

#if !HAS_UNO // TODO Uno: needs the legacy generator's parent group style.
		if (m_tpItemsControl != null && m_tpGenerator != null)
		{
			var spParentGenerator = m_tpGenerator.m_wrParent;
			var pGroupStyleNoRef = spParentGenerator.m_tpGroupStyle;
			if (pGroupStyleNoRef != null)
			{
				var spItemsPanel = pGroupStyleNoRef.Panel;
				m_tpItemsControl.ItemsPanel = spItemsPanel;
			}
		}
#endif
	}

	// determines if this element should be transitioned using the passed in transition
	internal ThemeTransitionContext GetCurrentTransitionContext(int layoutTickId)
	{
		// disabling the Group transitions for now, there are multiple issues needs to address:
		// 1, 469521 MoCo Grouping : Nested Transitions doesn't work
		// 2, Defining the Transition for groups
		// once both are fixed, this will be enabled back
		//if (m_pParentListViewBase)
		//{
		//    IFC_RETURN(m_pParentListViewBase->GetCurrentTransitionContext(layoutTickId, pReturnValue));
		//}
		//else
		//{
		//    // In case of Reset, by default we will return ContentTransition
		//    // There is bug that in case of reset, the parent ListView is null, and we can get correct transition from
		//    // the Parent
		//    // bug: 103077
		//    *pReturnValue = ThemeTransitionContext::ContentTransition;
		//}
		return ThemeTransitionContext.None;
	}

	// determines if mutations are going fast
	internal bool IsCollectionMutatingFast() => false;

	internal Point GetDropOffsetToRoot()
	{
		Point pReturnValue = default;

		if (m_wrParentListViewBaseWeakRef is not null && m_wrParentListViewBaseWeakRef.TryGetTarget(out var spParentListViewBase))
		{
			pReturnValue = spParentListViewBase.GetDropOffsetToRoot();
		}

		return pReturnValue;
	}

#if !HAS_UNO // TODO Uno: the legacy ItemContainerGenerator overloads; see GroupItem.uno.cs.
	private void PrepareItemContainer(object pGroupItem, ItemsControl pItemsControl)
	{
		IItemContainerGenerator spParentGenerator;
		ICollectionViewGroup spGroup;
		object spGroupData;
		GroupStyle pGroupStyleNoRef = null;
		bool bIsPropertyLocal = false;

		try
		{
			ArgumentNullException.ThrowIfNull(pItemsControl);

			if (m_tpGenerator == null)
			{
				return; // user-declared GroupItem
			}

			spGroup = (ICollectionViewGroup)pGroupItem;
			spGroupData = spGroup.Group;

			m_wrParentListViewBaseWeakRef = null;
			if (pItemsControl is ListViewBase)
			{
				m_wrParentListViewBaseWeakRef = new WeakReference<ListViewBase>((ListViewBase)pItemsControl);
			}

			spParentGenerator = m_tpGenerator.m_wrParent;

			// apply the container style
			pGroupStyleNoRef = spParentGenerator.m_tpGroupStyle;
			if (pGroupStyleNoRef != null)
			{
				Style spStyle = pGroupStyleNoRef.ContainerStyle;

				// no ContainerStyle set, try ContainerStyleSelector
				if (spStyle == null)
				{
					StyleSelector spStyleSelector = pGroupStyleNoRef.ContainerStyleSelector;
					if (spStyleSelector != null)
					{
						spStyle = spStyleSelector.SelectStyle(pGroupItem, this);
					}
				}

				// apply the style, if found
				if (spStyle != null)
				{
					// TODO: Set flag StyleSetFromGenerator
					Style = spStyle;
				}
			}

			// forward the header template information

			bIsPropertyLocal = IsPropertyLocal(ContentProperty);

			if (!bIsPropertyLocal)
			{
				Content = spGroupData;
				SetCollectionViewGroup(spGroup);
			}

			bIsPropertyLocal = IsPropertyLocal(ContentTemplateProperty);

			if (!bIsPropertyLocal && pGroupStyleNoRef != null)
			{
				ContentTemplate = pGroupStyleNoRef.HeaderTemplate;
			}

			bIsPropertyLocal = IsPropertyLocal(ContentTemplateSelectorProperty);

			if (!bIsPropertyLocal && pGroupStyleNoRef != null)
			{
				ContentTemplateSelector = pGroupStyleNoRef.HeaderTemplateSelector;
			}
		}
		catch
		{
			SetCollectionViewGroup(null);
			throw;
		}
	}

	private void ClearContainerForItem(object pGroupItem)
	{
		if (m_tpGenerator == null)
		{
			// user-declared GroupItem
			return;
		}

		var spGroup = (ICollectionViewGroup)pGroupItem;
		var spGroupData = spGroup.Group;

		var spParentGenerator = m_tpGenerator.m_wrParent;

		var spContent = Content;
		bool areEqual = Equals(spGroupData, spContent);
		if (areEqual)
		{
			ClearValue(ContentProperty);
			SetCollectionViewGroup(null);
		}

		var pGroupStyleNoRef = spParentGenerator.m_tpGroupStyle;
		if (pGroupStyleNoRef != null)
		{
			var spContentTemplate = ContentTemplate;
			var spHeaderTemplate = pGroupStyleNoRef.HeaderTemplate;
			if (spContentTemplate == spHeaderTemplate)
			{
				ClearValue(ContentTemplateProperty);
			}

			var spContentTemplateSelector = ContentTemplateSelector;
			var spHeaderTemplateSelector = pGroupStyleNoRef.HeaderTemplateSelector;
			if (spContentTemplateSelector == spHeaderTemplateSelector)
			{
				ClearValue(ContentTemplateSelectorProperty);
			}
		}
		m_tpGenerator.RemoveAll();
	}
#endif

	// Create GroupItemAutomationPeer to represent the GroupItem.
	protected override AutomationPeer OnCreateAutomationPeer() => new GroupItemAutomationPeer(this);

	// Call ChangeSelectorItemsVisualState on our ItemsControl template part.
	// This results in a call to ChangeVisualState on all child SelectorItems (including items inside another GroupItem),
	// with optimizations for the virtualization provided by IOrientedVirtualizingPanel.
	internal void ChangeSelectorItemsVisualState(bool bUseTransitions) => m_tpItemsControl!.ChangeSelectorItemsVisualState(bUseTransitions);

	internal void SetCollectionViewGroup(ICollectionViewGroup? pGroup) => m_tpCVG = pGroup;

	internal ICollectionViewGroup? GetCollectionViewGroup() => m_tpCVG;

	// Obtains the index of the group this GroupItem is representing.
	internal int GetGroupIndex()
	{
		int pGroupIndex = -1;

		if (m_wrParentListViewBaseWeakRef is not null && m_wrParentListViewBaseWeakRef.TryGetTarget(out var spIParentListViewBase))
		{
			var spCollectionView = ((IGeneratorHost)spIParentListViewBase).CollectionView;
			if (spCollectionView is not null)
			{
				var spCollectionGroups = spCollectionView.CollectionGroups;
				if (spCollectionGroups is not null)
				{
					uint groupCount = (uint)spCollectionGroups.Count;

					for (uint i = 0; i < groupCount; i++)
					{
						var spCurrent = spCollectionGroups[(int)i];
						bool areEqual = ReferenceEquals(m_tpCVG, spCurrent);
						if (areEqual)
						{
							pGroupIndex = (int)i;
							break;
						}
					}
				}
			}
		}

		return pGroupIndex;
	}

	internal ItemsControl? GetTemplatedItemsControl() => m_tpItemsControl;

#if !HAS_UNO // TODO Uno: hiding and recycling only apply to the legacy generator's GroupItems.
	// GroupItem will be asked to hide if it is empty and GroupStyle.HidesIfEmpty is TRUE. In this case
	// set Visibility to collapsed and add a listener to the generator to track if this group becomes non-empty.
	private void Hide()
	{
		m_itemsChangedToken = default;
		m_tpGenerator.ItemsChanged += OnItemsChangedHandler;

		m_previousVisibility = Visibility;
		Visibility = Visibility.Collapsed;
		m_bWasHidden = true;
	}

	private void OnItemsChangedHandler(object sender, ItemsChangedEventArgs args)
	{
		uint nGroupSize = 0;

		var spItem = GetValue(ItemContainerGenerator.ItemForItemContainerProperty);
		var spGroup = spItem as ICollectionViewGroup;

		// Group may be NULL if this container was unlinked e.g. OnRefresh.
		if (spGroup != null)
		{
			nGroupSize = (uint)spGroup.GroupItems.Count;
		}

		// If the group becomes non-empty, un-hide the UI by removing the placeholder.
		if (nGroupSize > 0)
		{
			if (m_itemsChangedToken.value != 0)
			{
				if (m_tpGenerator != null)
				{
					// Detach the generator's event handler and reset the generator.
					m_tpGenerator.ItemsChanged -= OnItemsChangedHandler;
				}
				m_itemsChangedToken = default;
			}

			// Restore the previous visibility.
			Visibility = m_previousVisibility;
			m_bWasHidden = false;
		}
	}
#endif

	// Places focus on the group header, if possible. Note the default GroupItem style has a non-focusable HeaderContent
	// part, meaning that there needs to be focusable content within HeaderContent for this to work.
	internal bool FocusHeader(FocusState focusState)
	{
		bool pDidSetFocus = false;

		if (m_tpHeaderControl is not null)
		{
			pDidSetFocus = m_tpHeaderControl.Focus(focusState);
		}

		return pDidSetFocus;
	}

	// Called when the GroupItem receives focus.
	protected override void OnGotFocus(RoutedEventArgs e)
	{
		FocusState focusState = FocusState.Programmatic;

		base.OnGotFocus(e);

		var spOriginalSource = e.OriginalSource;
		if (spOriginalSource is UIElement spFocusedElement)
		{
			focusState = spFocusedElement.FocusState;
		}

		bool hasFocus = HasFocus();
		FocusChanged(hasFocus, focusState);
	}

	// Called when the GroupItem loses focus.
	protected override void OnLostFocus(RoutedEventArgs e)
	{
		FocusState focusState = FocusState.Unfocused;

		base.OnLostFocus(e);

		var spOriginalSource = e.OriginalSource;
		if (spOriginalSource is UIElement spFocusedElement)
		{
			focusState = spFocusedElement.FocusState;
		}

		bool hasFocus = HasFocus();
		FocusChanged(hasFocus, focusState);
	}

	// Update our parent ListView when group focus changes so it can manage
	// the currently focused header, if appropriate.
	private void FocusChanged(bool hasFocus, FocusState howFocusChanged)
	{
		bool isFocusedByPointer = !(FocusState.Keyboard == howFocusChanged ||
									FocusState.Programmatic == howFocusChanged);

		if (m_wrParentListViewBaseWeakRef is not null && m_wrParentListViewBaseWeakRef.TryGetTarget(out var pParentListViewBaseNoRef))
		{
			// If the parent ListView doesn't have a focused group, then focus
			// is coming from outside of the ListView.
			// If this is the case and we're not being focused by pointer, ask our LVB to
			// forward focus to the correct element.
			if (!isFocusedByPointer && !pParentListViewBaseNoRef.HasFocusedGroup())
			{
				bool headerHasFocus = false;
				if (m_tpHeaderControl is not null)
				{
					headerHasFocus = m_tpHeaderControl.HasFocus();
				}
				// If this GroupItem is obtaining focus from outside the
				// ListView, then it's merely the first focusable header and we
				// really want to focus the last focused group header.  Pass this
				// notification along to our parent who will focus the last
				// focused header.  (Note: Our parent will usually have
				// IsTabStop=False so it won't receive its own GotFocus and
				// LostFocus notifications.)
				pParentListViewBaseNoRef.OnGroupFocusChanged(hasFocus, headerHasFocus, howFocusChanged);
			}
			else if (hasFocus)
			{
				pParentListViewBaseNoRef.GroupItemFocused(this);
			}
			else
			{
				pParentListViewBaseNoRef.GroupItemUnfocused(this);
			}
		}
	}

#if !HAS_UNO // TODO Uno: hiding and recycling only apply to the legacy generator's GroupItems.
	// Unloads all containers to main generator container recycling queue
	private void Recycle()
	{
		if (m_tpItemsControl != null)
		{
			var spItemsHost = m_tpItemsControl.ItemsPanelRoot;

			// we should ignore transitions during recycling
			if (spItemsHost != null)
			{
				spItemsHost.IsIgnoringTransitions = true;
			}
		}

		if (m_bWasHidden)
		{
			if (m_itemsChangedToken.value != 0)
			{
				if (m_tpGenerator != null)
				{
					// Detach the generator's event handler and reset the generator.
					m_tpGenerator.ItemsChanged -= OnItemsChangedHandler;
				}
				m_itemsChangedToken = default;
			}
			// Restore the previous visibility.
			Visibility = m_previousVisibility;

			// initialize to initial state as c~tor does
			m_bWasHidden = false;
			m_previousVisibility = Visibility.Collapsed;
		}

		// unload containers and clear items host panel
		if (m_tpGenerator != null)
		{
			m_tpGenerator.Refresh();
		}
	}

	// Provides the behavior for the Arrange pass of layout.  Classes
	// can override this method to define their own Arrange pass
	// behavior.
	protected override Size ArrangeOverride(Size finalSize)
	{
		var returnValue = base.ArrangeOverride(finalSize);

		if (m_tpItemsControl != null)
		{
			var spItemsHost = m_tpItemsControl.ItemsPanelRoot;

			if (spItemsHost != null)
			{
				spItemsHost.IsIgnoringTransitions = false;
			}
		}

		return returnValue;
	}

	private void SetGenerator(IItemContainerGenerator? pGenerator) => m_tpGenerator = pGenerator;
#endif
}
