// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT License. See LICENSE in the project root for license information.
// MUX Reference ItemsControl_Partial.cpp, tag winui3/release/2.5.1, commit ba3a8d59e6d

using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Diagnostics;
using DirectUI;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Data;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Uno.UI.Xaml.Input;
using Uno.UI.Helpers.Boxes;
using Windows.Foundation;
using Windows.Foundation.Collections;

namespace Microsoft.UI.Xaml.Controls;

partial class ItemsControl : IGeneratorHost
{
	private protected ICustomGeneratorItemsHost CustomItemsHost =>
#if HAS_UNO // TODO Uno: VirtualizingStackPanel only generates its containers when it has a scroll owner, see #26974.
		m_pItemsHost is ModernCollectionBasePanel { GeneratesContainers: false } ? null :
#endif
		m_pItemsHost as ICustomGeneratorItemsHost;

	internal IItemContainerMapping GetItemContainerMapping() => m_tpMapping;

	/// <summary>
	/// Creates or identifies the element that is used to display the given item.
	/// </summary>
	/// <returns>The element that is used to display the given item.</returns>
	protected virtual DependencyObject GetContainerForItemOverride() => new ContentPresenter();

	// Cleans up the given container previously set up in PrepareContainerForItemOverride.
	// Will remove ItemContainerStyle if the container is not internally generated, and had this style previously set.
	protected virtual void ClearContainerForItemOverride(DependencyObject element, object item)
	{
		if (element is UIElement spContainerAsUIE)
		{
			var isGeneratedContainer = spContainerAsUIE.IsGeneratedContainer;

			// For perf, only clear the style if we didn't generate the container.
			// Since we own the container if we generated it, we can get away with this.
			if (!isGeneratedContainer)
			{
				if (element is FrameworkElement { IsStyleSetFromItemsControl: true } spContainerAsFE)
				{
					// if Style was formerly set from ItemContainerStyle, clear it
					spContainerAsFE.ClearValue(FrameworkElement.StyleProperty);
					spContainerAsFE.IsStyleSetFromItemsControl = false;
				}
			}
			else if (item is FrameworkElement)
			{
				// In cases where we are virtualizing and recycling containers, and the items are
				// FrameworkElements but are not their own containers, we need to clear the parent
				// association of the item with the ContentPresenter/ContentControl in the
				// generated container before that item can be reinserted into a different
				// container, which is common when recycling.
				if (element is ContentPresenter pContentPresenter)
				{
					pContentPresenter.ContentTemplate = null;
					pContentPresenter.ContentTemplateSelector = null;
				}
				else if (element is ContentControl pContentControl)
				{
					pContentControl.ContentTemplate = null;
					pContentControl.ContentTemplateSelector = null;
				}
			}
		}
	}

	/// <summary>
	/// Prepares the specified element to display the specified item.
	/// </summary>
	/// <param name="element">The element that's used to display the specified item.</param>
	/// <param name="item">The item to display.</param>
	protected virtual void PrepareContainerForItemOverride(DependencyObject element, object item)
	{
		var skipExpensivePrepareWork = false;

		// ListViewBase allows us to defer the costly SetContent
		var deferredBehavior = IsPrepareContainerForItemDeferred(element);

		// pItemAsDO == element happens typically when you have containers specified directly in the content of XAML.  In this case we don't want to
		// mess with the content or the template, the user is driving things.
		// In either case, we want to set the ItemContainerStyle if
		// we have one and the user didn't set a local item style.
		if (!ReferenceEquals(item, element))
		{
			var pVirtualizationInformation = (element as UIElement)?.GetVirtualizationInformationOrNull();
			skipExpensivePrepareWork = pVirtualizationInformation is { WantsToSkipContainerPreparation: true };

			var pContentPresenter = element as ContentPresenter;
			var pContentControl = element as ContentControl;
			if (pContentPresenter is null && pContentControl is null)
			{
				// We only know how to initialize ContentPresenters and ContentControls
				return;
			}

			var spItemTemplate = ItemTemplate;
			var spItemTemplateSelector = ItemTemplateSelector;

#if !HAS_UNO // TODO Uno: WinUI fails when both an ItemTemplate and a DisplayMemberPath are set. Uno has always ignored the path then; throwing now would break apps.
			IFCEXPECT(!(spItemTemplate || spItemTemplateSelector) || !strDisplayMemberPath);
#endif

			// In this case there is no DataTemplate the item itself will simply be added to the visual tree.
			if (item is not UIElement && spItemTemplate is null && spItemTemplateSelector is null)
			{
				// All the content presenters can share a single copy of this default template.
				// This hardcoded template will expand to a TextBlock with a databinding to the specified path.
				// TODO Uno: without a path the template of the ContentPresenter does the same, so it's only created for one.
				spItemTemplate = GetDisplayMemberTemplate();
			}

			var isContainerFromTemplateRoot = pVirtualizationInformation is { IsContainerFromTemplateRoot: true };

#if HAS_UNO
			// WinUI blocks the DataContext at the container, but an element of Items still inherits it through its logical parent.
			if (item is UIElement && !isContainerFromTemplateRoot)
			{
				element.ClearValue(FrameworkElement.DataContextProperty);
			}
#endif

			if (pContentPresenter is not null)
			{
				global::System.Diagnostics.Debug.Assert(!deferredBehavior);

				if (isContainerFromTemplateRoot)
				{
					// set data context
					pContentPresenter.DataContext = item;
				}
				else
				{
#if HAS_UNO
					// Update the template once all three properties are set, or a placeholder TextBlock is created and discarded for a selector.
					pContentPresenter.SuppressSetUpdateTemplate = true;
					try
#endif
					{
						pContentPresenter.Content = item;
						pContentPresenter.ContentTemplate = spItemTemplate;
						pContentPresenter.ContentTemplateSelector = spItemTemplateSelector;
					}
#if HAS_UNO
					finally
					{
						pContentPresenter.SuppressSetUpdateTemplate = false;
					}

					pContentPresenter.SetUpdateTemplate();
#endif
				}
			}
			else
			{
				// we are not setting content anymore during prepare, except through the quirk (used in determining the deferral)
				// We are going to set the content when raising the sync version of the ContainerContentChanging event
				// It will be done when the user doesn't 'handle' that event
				if (isContainerFromTemplateRoot)
				{
					// set data context
					pContentControl.DataContext = item;
				}
				else
				{
					// moderncollectionbasepanel will call SetupContainerContentChangingAfterPrepare after prepare
					// and set the content there.
					// if moderncollectionbasepanel works with old (non-tree builder controls) then we need to set content here.
					if (CustomItemsHost is null || this is not ITreeBuilder)
					{
						pContentControl.Content = item;
					}
				}

				if (element is SelectorItem spContainerAsSelectorItem)
				{
					// specify whether this container is a ui placeholder according to us
					spContainerAsSelectorItem.SetIsUIPlaceholder(deferredBehavior);
				}

				if (!skipExpensivePrepareWork && !isContainerFromTemplateRoot)
				{
					pContentControl.ContentTemplate = spItemTemplate;
					pContentControl.ContentTemplateSelector = spItemTemplateSelector;
				}
			}
		}

		if (!skipExpensivePrepareWork)
		{
			// apply the ItemContainer style (if any, and if appropriate).
			ApplyItemContainerStyle(element, item);
		}
	}

	private static ItemsControl GetItemsOwner(DependencyObject element, bool ignoreGrouping)
	{
		ItemsControl spItemsControl = null;

		if (element is not Panel spPanel)
		{
			return null;
		}

		if (!spPanel.IsItemsHost)
		{
			return null;
		}

		if (!ignoreGrouping)
		{
			spItemsControl = spPanel.ItemsOwner;
		}

		if (spItemsControl is null)
		{
			// see if element was generated for an ItemsPresenter
			if (spPanel.GetTemplatedParent() is ItemsPresenter spItemsPresenter)
			{
				// here we should have ItemsPresenter, if we don't we don't know
				// whose panel it is

				// if so use the element whose style beget the ItemsPresenter
				spItemsControl = spItemsPresenter.GetTemplatedParent() as ItemsControl;

				// if we have the presenter which has not ItemsControl as templated parent
				// we should try to find it as first ancestor.
				if (spItemsControl is null)
				{
					DependencyObject spElementAsDO = spItemsPresenter;
					while (spElementAsDO is not null && spElementAsDO is not ItemsControl)
					{
						spElementAsDO = VisualTreeHelper.GetParent(spElementAsDO);
					}

					spItemsControl = spElementAsDO as ItemsControl;
				}
				else if (!ignoreGrouping)
				{
					spItemsControl = spItemsControl.GetItemsOwnerForItemsHost();
				}
			}
		}

		return spItemsControl;
	}

	// The part of GetItemsOwner that redirects the ItemsControl of a GroupItem to the outer one.
	private ItemsControl GetItemsOwnerForItemsHost()
	{
		if (this.GetTemplatedParent() is GroupItem { m_tpGenerator: not null } spGroupItem)
		{
			return GetItemsOwner(VisualTreeHelper.GetParent(spGroupItem), ignoreGrouping: false);
		}

		return this;
	}

	private static ItemsControl ItemsControlFromItemContainer(DependencyObject container, bool ignoreGrouping)
	{
		if (container is not UIElement)
		{
			return null;
		}

		// First test logical parent.
		// If container is item of ItemsControl then logical parent will not be null.
		var spParent = (container as FrameworkElement)?.LogicalParentOverride;

		if (spParent is ItemsControl spItemsControl)
		{
			// this is the right ItemsControl as long as the item
			// is (or is eligible to be) its own container
			// if item is eligible to be its own container
			// then return ItemsControl
			// if item is not eligible to be its own container
			// then we return null for ItemsControl because we test
			// the DependencyObject which is actually just an item of ItemsControl
			return spItemsControl.IsItemItsOwnContainer(container) ? spItemsControl : null;
		}
		else
		{
			// if logical parent is null or it is not ItemsControl then test visual parent
			return GetItemsOwner(VisualTreeHelper.GetParent(container), ignoreGrouping);
		}
	}

	// Calls ChangeVisualState on all child SelectorItems (including items inside a GroupItem),
	// with optimizations for the virtualization provided by IOrientedVirtualizingPanel.
	internal void ChangeSelectorItemsVisualState(bool bUseTransitions)
	{
		if (ItemsHost is { } spItemsHost)
		{
			var spChildren = spItemsHost is OrientedVirtualizingPanel spItemsHostAsIOrientedPanel
				? spItemsHostAsIOrientedPanel.GetRealizedChildren()
				: spItemsHost.Children;

			var childCount = spChildren.Count;
			for (var i = 0; i < childCount; i++)
			{
				var spCurrentChild = spChildren[i];

				if (spCurrentChild is GroupItem spCurrentChildAsGroupItem)
				{
					spCurrentChildAsGroupItem.ChangeSelectorItemsVisualState(true);
				}
				else if (spCurrentChild is SelectorItem spCurrentChildAsSelectorItem)
				{
					spCurrentChildAsSelectorItem.UpdateVisualState(true);
				}
			}
		}
	}

	internal void SetVirtualizationStateByPanel()
	{
		if (!VirtualizingStackPanel.GetIsVirtualizing(this))
		{
			VirtualizingStackPanel.SetIsVirtualizing(this, true);
			m_isVirtualizingPropertySetByPanel = true;
		}
	}

	// This code gets called from Automation Provider e.g. ItemAutomationPeer and must not be called from any
	// internal APIs in the control itself. It basically returns the Container for the DataItem in case it exist.
	internal virtual UIElement UIA_GetContainerForDataItemOverride(object pItem, int itemIndex)
	{
		UIElement ppContainer = null;
		bool isOwnContainer = false;

		if (pItem is not null)
		{
			isOwnContainer = IsItemItsOwnContainer(pItem);

			if (isOwnContainer)
			{
				ppContainer = pItem as UIElement;
			}
		}

		if (!isOwnContainer)
		{
			// TODO: once UIA is handling null items propertly by passing indices (bug 366772) call to UIA_GetContainerForDataItemOverride
			// should set the itemIndex parameter appropriately.  For now, to fix the drag and drop of null items scenario this
			// behavior is special cased and old code is executed (ContainerFromItem) by passing -1.
			DependencyObject spContainerAsDO = itemIndex != -1 ? ContainerFromIndex(itemIndex) : ContainerFromItem(pItem);

			ppContainer = spContainerAsDO as UIElement;
		}

		return ppContainer;
	}

	private protected IGroupHeaderMapping GetGroupHeaderMapping() => m_tpGroupMapping;

	//  When the ItemsSourceProperty is set or cleared, we update the internal _itemsSourceAsList,
	//  and notify the core ItemsControl.
	private protected virtual void OnItemsSourceChanged(object pNewValue)
	{
#if HAS_UNO
		BeginHostChange();
		try
		{
			OnItemsSourceChangedCore(pNewValue);
		}
		finally
		{
			EndHostChange();
		}
	}

	private void OnItemsSourceChangedCore(object pNewValue)
	{
#endif
		// Give all the existing visual children a chance to clean up in ClearContainerForItemOverride().
#if HAS_UNO // TODO Uno: WinUI's Control::LeaveImpl moves focus off the recycled container as the refresh removes it.
		// Uno's equivalent is the unload focus handling (#26250), so focus is restored below instead.
		var focusState = CustomItemsHost is not null && HasFocus()
			? (Uno.UI.Xaml.Core.VisualTree.GetFocusManagerForElement(this)?.FocusedElement as UIElement)?.FocusState
			: null;
#endif

		ClearContainers(bHostIsReplaced: false);

#if HAS_UNO

		// WinUI's binding expression hands the View to ItemsSource, never the CollectionViewSource.
		TryObserveCollectionViewSource(pNewValue);
		if (pNewValue is CollectionViewSource cvs)
		{
			pNewValue = cvs.View;
		}
#endif

		// Update ItemCollection with new ItemsSource reference.
		// May be a null, which means clearing. But must be a IEnumerable derived instance.
		var spSource = pNewValue as IEnumerable;
		if (pNewValue is not null && spSource is null)
		{
			throw new ArgumentException("The ItemsSource must be null or an IEnumerable.", nameof(ItemsSource));
		}

		Items.UpdateItemsSourceList(spSource);

#if HAS_UNO
		if (focusState is { } previousFocusState)
		{
			OnFocusedContainerRefreshed(previousFocusState);
		}
#endif
	}

	internal static void SetItemCollectionStatic(
		ItemCollection pNativeItemCollection,
		ItemsControl pNativeItemsControl)
	{
		pNativeItemCollection.Init(pNativeItemsControl);

		pNativeItemsControl.SetItemCollection(pNativeItemCollection);
	}

	private void SetItemCollection(ItemCollection pItemCollection)
	{
		m_tpItems = pItemCollection;

		// this tells old style grouping to hook into groupeddatacollection
		InitializeItemContainerGenerator();

		m_tpItems.VectorChanged += (pSender, pArgs) => OnItemsChanged((object)pArgs);

		GroupStyle.VectorChanged += OnGroupStyleChanged;
	}

	// If not using a modern panel, create an ICG appropriate for the grouping scenario
	// and hook up its event handlers.
	// If using a modern panel, we null out the ICG and store an IICM pointer
	private void InitializeItemContainerGenerator()
	{
		if (m_tpItems is not null)
		{
			var itemsHostInvalid = IsItemsHostInvalid;
			var spCustomItemsHost = CustomItemsHost;

			// We should only be doing this work if we don't already have an ICG,
			// or if a ModernCollectionPanel is being swapped in or out
			global::System.Diagnostics.Debug.Assert(m_tpGenerator is null || spCustomItemsHost is not null);

			if (spCustomItemsHost is not null && !itemsHostInvalid)
			{
				// Our panel is going to do its thing implementing IICM.
				// Set the IICM property and ensure the IICG property is null
				m_tpMapping = spCustomItemsHost.GetItemContainerMapping();

				m_tpGroupMapping = spCustomItemsHost.GetGroupHeaderMapping();

				spCustomItemsHost.RegisterItemsHost(this);

				if (m_tpGenerator is not null)
				{
					m_tpGenerator.ItemsChanged -= OnGeneratorItemsChanged;
					m_tpGenerator.DetachHost();
					m_tpGenerator = null;
				}
			}
			else if (m_tpGenerator is null)
			{
				// We are not using a modern panel, so hook up all that plumbing
				if (this.GetTemplatedParent() is GroupItem { m_tpGenerator: { } groupItemGenerator })
				{
					m_tpGenerator = groupItemGenerator;
				}
				else
				{
					m_tpGenerator = ItemContainerGenerator.CreateGenerator(this);
				}
				m_tpMapping = m_tpGenerator;
				m_tpGroupMapping = null;

				m_tpGenerator.ItemsChanged += OnGeneratorItemsChanged;
			}
		}
	}

	private protected virtual void OnItemsHostAvailable()
	{
		// Different panel types can have different ICG setups, so we'd better make sure we have the right one.
		// m_tpGenerator can be null when changing the ItemsPanel property while the ItemsSource is null.
		if (CustomItemsHost is not null || m_tpGenerator is null)
		{
			InitializeItemContainerGenerator();
		}
	}

	private void ClearVisualChildren(bool bHostIsReplaced) => ClearContainers(bHostIsReplaced);

	private void RecreateVisualChildren() => AddContainers();

	private void ClearContainers(bool bHostIsReplaced)
	{
		SetIsItemsHostInvalid(true);

		var spItemsHost = ItemsHost;

		if (spItemsHost is null)
		{
			return;
		}

		var spVirtualizingPanel = spItemsHost as VirtualizingPanel;
		var spCustomItemsHost = CustomItemsHost;

		if (spVirtualizingPanel is null && spCustomItemsHost is null)
		{
			spItemsHost.Children.Clear();
		}
		else
		{
			if (spCustomItemsHost is not null)
			{
				// I believe that since our panel takes care of the ICG responsibilities, that both cases go hand in hand...
				spCustomItemsHost.Refresh();
				if (bHostIsReplaced)
				{
					spCustomItemsHost.DisconnectItemsHost();
					InitializeItemContainerGenerator();
				}
			}
			else
			{
				if (bHostIsReplaced)
				{
					spVirtualizingPanel.Children.Clear();
					spVirtualizingPanel.OnClearChildrenInternal();
				}
				else
				{
					var nCount = m_tpItems?.Count ?? 0;
					if (nCount > 0)
					{
						m_tpGenerator.Refresh();
					}
				}
			}
		}
	}

	private void AddContainers()
	{
		GeneratorPosition position = new(-1, 0);

		if (m_tpItems is null)
		{
			return;
		}

		if (IsItemsHostInvalid)
		{
			return;
		}

		var spItemsHost = ItemsHost;

		if (spItemsHost is not null)
		{
			OnItemsHostAvailable();
		}

		if (spItemsHost is null)
		{
			return;
		}

		if (spItemsHost is VirtualizingPanel pVirtualizingPanel)
		{
			int tick = CoreImports.LayoutManager_GetLayoutTickForTransition(spItemsHost);
			pVirtualizingPanel.SetItemsHostValidatedTick(tick);    // communicate the tick in which this host got validated (first time on screen).
			return;
		}

		var nCount = m_tpItems.Count;
		if (nCount == 0)
		{
			return;
		}

		// Don't do this ICG work if our panel has a custom container generator.
		if (CustomItemsHost is not null)
		{
			return;
		}

		global::System.Diagnostics.Debug.Assert(m_tpGenerator is not null);

		m_tpGenerator.StartAt(position, GeneratorDirection.Forward, true);

		for (var nIndex = 0; nIndex < nCount; ++nIndex)
		{
			var spDO = m_tpGenerator.GenerateNext(out var isNewlyRealized);
			if (spDO is not null)
			{
				AddVisualChild(nIndex, spDO, isNewlyRealized);
			}
			else
			{
				// reach end of CollectionViewGroup(s)
				break;
			}
		}

		m_tpGenerator.Stop();
	}

	private void RefreshContainers()
	{
		if (m_tpGenerator is not null)
		{
#if HAS_UNO
			BeginHostChange();
			try
#endif
			{
				m_tpGenerator.Refresh();
			}
#if HAS_UNO
			finally
			{
				EndHostChange();
			}
#endif
		}
		else
		{
			CustomItemsHost?.Refresh();
		}
	}

	private void OnGeneratorItemsChanged(object pSender, ItemsChangedEventArgs e)
	{
		var spItemsHost = ItemsHost;

		if (spItemsHost is null || IsItemsHostInvalid || spItemsHost is VirtualizingPanel)
		{
			return;
		}

		var intAction = e.Action;
		var position = e.Position;

		switch ((CollectionChange)intAction)
		{
			case CollectionChange.ItemInserted:
				AddContainerForPosition(position);
				break;
			case CollectionChange.ItemRemoved:
				RemoveContainerForPosition(position);
				break;
			case CollectionChange.ItemChanged:
				RemoveContainerForPosition(position);
				AddContainerForPosition(position);
				break;
			case CollectionChange.Reset:
				ClearContainers(bHostIsReplaced: false);
				break;
			default:
				break;
		}
	}

	private void AddContainerForPosition(GeneratorPosition position)
	{
		m_tpGenerator.StartAt(position, GeneratorDirection.Forward, true);
		var spDO = m_tpGenerator.GenerateNext(out var isNewlyRealized);
		m_tpGenerator.Stop();

		// if spDO is NULL, which means we reached the end of the items (because of a group)
		if (spDO is not null)
		{
			var nIndex = m_tpGenerator.IndexFromGeneratorPosition(position);
			AddVisualChild(nIndex, spDO, isNewlyRealized);
		}
	}

	private void RemoveContainerForPosition(GeneratorPosition position) => ItemsHost.Children.RemoveAt(position.Index);

	private void AddVisualChild(
		int nContainerIndex,
		DependencyObject pContainer,
		bool bNeedPrepareContainer)
	{
		var spUIElement = (UIElement)pContainer;

		var spChildren = ItemsHost.Children;

		if (nContainerIndex < spChildren.Count)
		{
			spChildren.Insert(nContainerIndex, spUIElement);
		}
		else
		{
			spChildren.Add(spUIElement);
		}

		if (bNeedPrepareContainer)
		{
			m_tpGenerator.PrepareItemContainer(pContainer);
		}
	}

	private protected virtual void NotifyOfSourceChanged(
		IObservableVector<object> pSender,
		IVectorChangedEventArgs e)
	{
		// this is callback from ItemsCollection. By this point generator must exist.
		// todo: for now I've kept this method out of ICG2, maybe that should be moved in there at some point.
		if (CustomItemsHost is { } spCustomItemsHost)
		{
			// new style panels: the panel implements internal IICG2 interface
			spCustomItemsHost.NotifyOfItemsChanging(e);
		}
		else if (m_tpGenerator is not null)
		{
			// old style panels: m_tpGenerator is pointing to an ICG implementations
			m_tpGenerator.NotifyOfSourceChanged(pSender, e);
		}
	}

	// Called by ItemCollection, which is not derived from ItemsControl.
	internal void NotifyOfSourceChangedInternal(IObservableVector<object> pSender, IVectorChangedEventArgs e) => NotifyOfSourceChanged(pSender, e);

	private void OnItemsChanged(IVectorChangedEventArgs pArgs)
	{
		UpdateTickContextCounters();

		var action = pArgs.CollectionChange;
		switch (action)
		{
			case CollectionChange.Reset:
				{
					m_resetItemsThisLayoutTick = true;
					// load should no longer come into play:
					m_loadedTick = 0;
					break;
				}
			case CollectionChange.ItemInserted:
				{
					m_elementCountAddedThisLayoutTick += 1;
					break;
				}
			case CollectionChange.ItemRemoved:
				{
					m_elementCountRemovedThisLayoutTick += 1;
					break;
				}
		}

		if (CustomItemsHost is { } spCustomItemsHost)
		{
			// new style panels: the panel implements internal IICG2 interface
			spCustomItemsHost.NotifyOfItemsChanged(pArgs);
		}

#if HAS_UNO // TODO Uno specific: WinUI's peers are weak wrappers, Uno's peer caches the items.
		(CachedAutomationPeer as Automation.Peers.ItemsControlAutomationPeer)?.OnItemsChanged(pArgs);
#endif
	}

	/// <summary>
	/// Invoked when the value of the Items property changes.
	/// </summary>
	/// <param name="e">Event data. Not specifically typed in the current implementation.</param>
	protected virtual void OnItemsChanged(object e)
	{
		// Don't override this. The method exist temporary until we have IDL limitation for IVectorChangedEventArgs
		OnItemsChanged((IVectorChangedEventArgs)e);
	}

	private void OnGroupStyleChanged(
		IObservableVector<GroupStyle> pSender,
		IVectorChangedEventArgs e)
		=> RefreshContainers();

	#region IGeneratorHost
	IList<object> IGeneratorHost.View => Items;

	ICollectionView IGeneratorHost.CollectionView => UnwrapItemsSource() as ICollectionView;

	bool IGeneratorHost.IsItemItsOwnContainer(object item) => IsItemItsOwnContainerOverride(item);

	DependencyObject IGeneratorHost.GetContainerForItem(object item, DependencyObject recycledContainer)
	{
		DependencyObject container;

		if (IsItemItsOwnContainerOverride(item))
		{
			// Or, if the item is its own container, just use it as is.
			container = item as DependencyObject ?? throw new InvalidOperationException("The item must be a UIElement to be its own container.");
		}
		else
		{
			// Otherwise create a visual to render the item (a ContentPresenter by default)
			// or use the passed in recycledContainer.
			container = recycledContainer is UIElement ? recycledContainer : GetContainerForItemOverride();

			if (container is not UIElement containerAsUIE)
			{
				throw new InvalidOperationException("GetContainerForItemOverride must return a UIElement.");
			}

			// Record that this container was generated. We need this so we can skip un-setting the container's Style in
			// CleanupContainerForItem.
			containerAsUIE.IsGeneratedContainer = true;
		}

		// TODO Uno: ContentControl::SetContentIsNotLogical is not ported, Uno's ContentControl doesn't make its content logical.

		return container;
	}

	void IGeneratorHost.PrepareItemContainer(DependencyObject container, object item)
	{
		// GroupItems are special - their information comes from a different place
		if (container is GroupItem spGroupItem)
		{
			spGroupItem.PrepareItemContainer(item, this);
		}
		else
		{
			var virtualizationInformation = (container as UIElement)?.GetVirtualizationInformationOrNull();

			PreProcessContentPreparation(container, item);

			if (virtualizationInformation is null || !virtualizationInformation.MaySkipPreparation)
			{
				PrepareContainerForItemOverride(container, item);

				if (virtualizationInformation is not null)
				{
					virtualizationInformation.IsPrepared = true;
				}

#if HAS_UNO // TODO Uno specific: Uno's automation peers cache their children.
				if (Automation.Peers.AutomationPeer.AutomationPeerListener is not null)
				{
					CachedAutomationPeer?.InvalidatePeer();
				}
#endif
			}
		}
	}

	private protected virtual void PreProcessContentPreparation(DependencyObject container, object item)
	{
	}

	void IGeneratorHost.ClearContainerForItem(DependencyObject container, object item)
	{
		// GroupItems are special - their information comes from a different place
		if (container is GroupItem spGroupItem)
		{
			spGroupItem.ClearContainerForItem(item);
		}
		else
		{
			ClearContainerForItemOverride(container, item);

#if HAS_UNO // TODO Uno specific: resets the state of a container that Uno keeps outside of the ported classes.
			UIElement.PrepareForRecycle(container);
#endif

			if ((container as UIElement)?.GetVirtualizationInformationOrNull() is { } virtualizationInformation)
			{
				virtualizationInformation.IsPrepared = false;
			}
		}
	}

	bool IGeneratorHost.IsHostForItemContainer(DependencyObject container) => IsHostForItemContainer(container);

	GroupStyle IGeneratorHost.GetGroupStyle(ICollectionViewGroup group, uint level)
	{
		// a. Use global selector
		if (GroupStyleSelector?.SelectGroupStyle(group, level) is { } selectedGroupStyle)
		{
			return selectedGroupStyle;
		}

		// b. lookup in GroupStyle list
		var groupStyles = GroupStyle;
		var count = (uint)(groupStyles?.Count ?? 0);

		// use last entry for all higher levels
		return count > 0 ? groupStyles[(int)Math.Min(count - 1, level)] : null;
	}

	void IGeneratorHost.SetIsGrouping(bool isGrouping)
	{
		// Cache the value. This is safe because the DP is read-only, so the only way
		// to set this value is internally through this code-path.
		if (isGrouping != m_isGrouping)
		{
			IsGrouping = isGrouping;
			m_isGrouping = isGrouping;
		}
	}

	private bool m_isGrouping;

	DependencyObject IGeneratorHost.GetHeaderForGroup(object group)
	{
		// we do not support passing in your own groups yet
		var container = GetHeaderForGroupOverride();

		// Record that this container was generated. We need this so we can skip un-setting the container's Style in
		// CleanupContainerForItem.
		container.IsGeneratedContainer = true;

		return container;
	}

	void IGeneratorHost.PrepareGroupContainer(DependencyObject container, ICollectionViewGroup group) => PrepareGroupContainer(container, group);

	private protected virtual void PrepareGroupContainer(DependencyObject container, ICollectionViewGroup group)
	{
		var contentControl = (ContentControl)container;
		var groupStyle = ((IGeneratorHost)this).GetGroupStyle(group, 0);

		// ordering here is important. First set content, so that the right content is sent
		// to the selector.

		// content
		contentControl.Content = group.Group;

		// template
		contentControl.ContentTemplate = groupStyle?.HeaderTemplate;

		// template selector
		contentControl.ContentTemplateSelector = groupStyle?.HeaderTemplateSelector;

		// style
		if (contentControl.ReadLocalValue(StyleProperty) == DependencyProperty.UnsetValue || contentControl.IsStyleSetFromItemsControl)
		{
			// If we have been given a style to set, let's do it
			if (groupStyle?.HeaderContainerStyle is { } headerStyle)
			{
				contentControl.Style = headerStyle;
				contentControl.IsStyleSetFromItemsControl = true;
			}
			else
			{
				// If we don't have one, clear the property and let the default/implicit take over
				contentControl.ClearValue(StyleProperty);
				contentControl.IsStyleSetFromItemsControl = false;
			}
		}
	}

	void IGeneratorHost.ClearGroupContainerForGroup(DependencyObject container, ICollectionViewGroup group) => ClearGroupContainerForGroup(container, group);

	private protected virtual void ClearGroupContainerForGroup(DependencyObject container, ICollectionViewGroup group)
	{
	}

	void IGeneratorHost.SetupContainerContentChangingAfterPrepare(DependencyObject container, object item, int itemIndex, Size measureSize)
		=> SetupContainerContentChangingAfterPrepare(container, item, itemIndex, measureSize);

	private protected virtual void SetupContainerContentChangingAfterPrepare(DependencyObject container, object item, int itemIndex, Size measureSize)
	{
	}

	void IGeneratorHost.RegisterWorkFromArgs(ContainerContentChangingEventArgs args) => RegisterWorkFromArgs(args);

	private protected virtual void RegisterWorkFromArgs(ContainerContentChangingEventArgs args)
	{
	}

	void IGeneratorHost.RegisterWorkForContainer(UIElement container) => RegisterWorkForContainer(container);

	private protected virtual void RegisterWorkForContainer(UIElement container)
	{
	}

	// For certain situations (such as drag/drop), the host may hang onto a container for an extended
	// period of time. That particular container shouldn't ever be recycled as long as it's being used.
	// This method asks whether or not the given container is eligible for recycling.
	bool IGeneratorHost.CanRecycleContainer(DependencyObject container) => CanRecycleContainer(container);

	private protected virtual bool CanRecycleContainer(DependencyObject container) => true;

	// itemscontrol has no clue
	DependencyObject IGeneratorHost.SuggestContainerForContainerFromItemLookup() => SuggestContainerForContainerFromItemLookup();

	private protected virtual DependencyObject SuggestContainerForContainerFromItemLookup() => null;

	bool IGeneratorHost.ShouldRaiseChoosingItemContainer() => ShouldRaiseChoosingItemContainer();

	private protected virtual bool ShouldRaiseChoosingItemContainer() => false;

	void IGeneratorHost.RaiseChoosingItemContainer(ChoosingItemContainerEventArgs args) => RaiseChoosingItemContainer(args);

	private protected virtual void RaiseChoosingItemContainer(ChoosingItemContainerEventArgs args)
	{
	}

	void IGeneratorHost.RaiseContainerContentChangingOnRecycle(UIElement container, object item) => RaiseContainerContentChangingOnRecycle(container, item);

	private protected virtual void RaiseContainerContentChangingOnRecycle(UIElement container, object item)
	{
	}

	bool IGeneratorHost.ShouldRaiseChoosingGroupHeaderContainer() => ShouldRaiseChoosingGroupHeaderContainer();

	private protected virtual bool ShouldRaiseChoosingGroupHeaderContainer() => false;

	void IGeneratorHost.RaiseChoosingGroupHeaderContainer(ChoosingGroupHeaderContainerEventArgs args) => RaiseChoosingGroupHeaderContainer(args);

	private protected virtual void RaiseChoosingGroupHeaderContainer(ChoosingGroupHeaderContainerEventArgs args)
	{
	}

	void IGeneratorHost.VirtualizationFinished() => VirtualizationFinished();

	private protected virtual void VirtualizationFinished()
	{
	}

	Rect IGeneratorHost.OverrideContainerArrangeBounds(int index, Rect suggestedBounds) => OverrideContainerArrangeBounds(index, suggestedBounds);

	private protected virtual Rect OverrideContainerArrangeBounds(int index, Rect suggestedBounds) => suggestedBounds;
	#endregion

	// Compute the TransitionContext
	private ThemeTransitionContext GetCurrentTransitionContext()
	{
		ThemeTransitionContext themeTransitionContext = ThemeTransitionContext.None;

		if (m_resetItemsThisLayoutTick)
		{
			// if content is changed, the colelction is reset or dataSource is changed, this animation runs
			themeTransitionContext = ThemeTransitionContext.ContentTransition;
		}
		// Reorder Ticks checks are above add/remove because if there is reorder, it will update the ItemsSource
		// which eventually updates m_elementCountAddedThisLayoutTick/m_elementCountRemovedThisLayoutTick
		else if (m_elementCountReorderedThisLayoutTick == 1)
		{
			// if single reorder happens
			themeTransitionContext = ThemeTransitionContext.SingleReorderList;
		}
		else if (m_elementCountReorderedThisLayoutTick > 1)
		{
			// if multiple reorder happens
			themeTransitionContext = ThemeTransitionContext.MultipleReorderList;
		}
		else if (m_elementCountAddedThisLayoutTick == 1 && m_elementCountRemovedThisLayoutTick == 0)
		{
			// if only 1 item gets added or removed
			themeTransitionContext = ThemeTransitionContext.SingleAddList;
		}
		else if (m_elementCountAddedThisLayoutTick == 0 && m_elementCountRemovedThisLayoutTick == 1)
		{
			themeTransitionContext = ThemeTransitionContext.SingleDeleteList;
		}
		else if (m_elementCountAddedThisLayoutTick > 0)
		{
			themeTransitionContext = ThemeTransitionContext.MultipleAddList;
		}
		else if (m_elementCountAddedThisLayoutTick == 0 && m_elementCountRemovedThisLayoutTick > 0)
		{
			themeTransitionContext = ThemeTransitionContext.MultipleDeleteList;
		}

		return themeTransitionContext;
	}

	internal virtual ThemeTransitionContext GetCurrentTransitionContext(int layoutTickId)
	{
		ThemeTransitionContext themeTransitionContext = ThemeTransitionContext.None;

		// If new ID, just use currently calculated TransitionContext
		if (layoutTickId != m_previousTickCounterId)
		{
			UpdateTickContextCounters();

			// loaded is an async event, so the tick might not come in until later
			if (m_loadedTick == loadCounterToken)
			{
				m_loadedTick = layoutTickId;
			}

			// If layoutTick is same as the one during Load, call EntraceTransition
			if (m_loadedTick == layoutTickId)
			{
				// Entrance Transition should happen only on First time, this animation runs only first time
				themeTransitionContext = ThemeTransitionContext.Entrance;
			}
			else
			{
				themeTransitionContext = GetCurrentTransitionContext();
			}
			m_themeTransitionContext = themeTransitionContext;
		}

		// Store current id to use in the next cycle
		m_previousTickCounterId = layoutTickId;
		return m_themeTransitionContext;
	}

	// Any context related operation must be guarded with this call.
	// It will reset all context counters if we get new tick.
	// If the tick haven't changed then we keep increasing operation counters
	private void UpdateTickContextCounters()
	{
		short currentTickCounterId = CoreImports.LayoutManager_GetLayoutTickForTransition(this);

		// as we store one tick less from current we should adjust comparison.
		if (currentTickCounterId - 1 != m_previousTickCounterId)
		{
			m_elementCountAddedThisLayoutTick = 0;
			m_elementCountRemovedThisLayoutTick = 0;
			m_elementCountReorderedThisLayoutTick = 0;
			m_resetItemsThisLayoutTick = false;
		}

		// We should not store current id before we get GetCurrentTransitionContext call.
		// Otherwise we won't re-calculate a transition context.
		m_previousTickCounterId = currentTickCounterId - 1;
	}

	internal virtual Point GetDropOffsetToRoot() => default;

	// callback from ReorderItems operation. We use it to update reorder counts for transitions context.
	internal void OnItemsReordered(uint nCount)
	{
		UpdateTickContextCounters();
		m_elementCountReorderedThisLayoutTick += (int)nCount;

		if (CustomItemsHost is { } customItemsHost)
		{
			customItemsHost.NotifyOfItemsReordered(nCount);
		}
	}

	// indicates that we should defer setting the content
	private protected virtual bool IsPrepareContainerForItemDeferred(DependencyObject element) => false;

	// Helper to find out GroupItemIndex from GroupItem
	private protected void GetGroupItemIndex(object groupItem, out uint pGroupItemIndex, out bool pFound)
	{
		pFound = false;
		pGroupItemIndex = 0;

		// If groupItem is nullptr, return found= false
		if (groupItem is null)
		{
			return;
		}

		if (IsGrouping)
		{
			IList<object> spView = null;

			// TODO Uno: there is no legacy generator view, so the collection view groups serve both cases.
			if (CustomItemsHost is not null)
			{
				// If we have a modern panel, there are no nested ItemsControls, so we can get our collection view directly
				// We are probably going through a few extra steps to match ICG's IVector<IInspectable> view, but
				// I'd rather not risk breaking backwards compatibility on old apps
				if (UnwrapItemsSource() is ICollectionView spCollectionView)
				{
					spView = spCollectionView.CollectionGroups;
				}
			}
			else
			{
				// Only works for legacy panels. ModernCollectionPanels don't have an ICG or GroupItems
				spView = m_tpGenerator?.View;
			}

			if (spView is not null)
			{
				// Go through all CollectionViewGroups, get Group from it and check whether it is given group or not
				uint numGroups = (uint)spView.Count;
				for (uint index = 0; index < numGroups; ++index)
				{
					var spGroup = (ICollectionViewGroup)spView[(int)index];
					if (Equals(spGroup.Group, groupItem))
					{
						pFound = true;
						pGroupItemIndex = index;
						break;
					}
				}
			}
		}
	}

	public DependencyObject GroupHeaderContainerFromItemContainer(DependencyObject itemContainer)
	{
		// ICG doesn't implement IGHM interface, so we need to manually dispatch to the right handler
		// TODO Uno: nothing to hook up here, the Items collection always exists.
		var groupMapping = GetGroupHeaderMapping() ?? throw new InvalidOperationException("The items panel does not map group headers.");
		return groupMapping.GroupHeaderContainerFromItemContainer(itemContainer);
	}

	internal object GroupFromHeader(DependencyObject header)
	{
		var groupMapping = GetGroupHeaderMapping() ?? throw new InvalidOperationException("The items panel does not map group headers.");
		return groupMapping.GroupFromHeader(header);
	}

	internal DependencyObject HeaderFromGroup(object group)
	{
		var groupMapping = GetGroupHeaderMapping() ?? throw new InvalidOperationException("The items panel does not map group headers.");
		return groupMapping.HeaderFromGroup(group);
	}

	internal int IndexFromHeader(DependencyObject header, bool excludeHiddenEmptyGroups)
	{
		var groupMapping = GetGroupHeaderMapping() ?? throw new InvalidOperationException("The items panel does not map group headers.");
		return groupMapping.IndexFromHeader(header, excludeHiddenEmptyGroups);
	}

	internal DependencyObject HeaderFromIndex(int index)
	{
		var groupMapping = GetGroupHeaderMapping();
		if (groupMapping is not null)
		{
			return groupMapping.HeaderFromIndex(index);
		}

		// TODO Uno: the legacy ItemContainerGenerator.ContainerFromGroupIndex path is not ported.
		return null;
	}

	#region IContainerRecyclingContext
	private DataTemplateSelectorRecyclingContext DataSelectorRecyclingContext => m_dataSelectorRecyclingContext ??= new(this);

	void IContainerRecyclingContext.PrepareForItemRecycling(object item) => DataSelectorRecyclingContext.PrepareForItemRecycling(item);

	bool IContainerRecyclingContext.IsCompatible(UIElement candidate) => DataSelectorRecyclingContext.IsCompatible(candidate);

	void IContainerRecyclingContext.StopRecycling() => DataSelectorRecyclingContext.StopRecycling();

	UIElement IContainerRecyclingContext.SelectedContainer
	{
		get => DataSelectorRecyclingContext.SelectedContainer;
		set => DataSelectorRecyclingContext.SelectedContainer = value;
	}

	void IContainerRecyclingContext.ConfigureSelectedContainer(UIElement container) => DataSelectorRecyclingContext.ConfigureSelectedContainer(container);

	internal IContainerRecyclingContext GetRecyclingContext()
	{
		IContainerRecyclingContext ppReturnValue = null;

		// Return ItemsControl's IContainerRecyclingContext interface only if it has a ItemTemplateSelector implementing IDataTemplateSelector and NO ItemTemplate
		if (ItemTemplate is null)
		{
			var spDataTemplateSelector = ItemTemplateSelector;
			if (spDataTemplateSelector is not null)
			{
				DataSelectorRecyclingContext.SetDataTemplateSelector(spDataTemplateSelector);
				if (spDataTemplateSelector is not null)
				{
					ppReturnValue = this;
				}
				else
				{
					ppReturnValue = null;
				}
			}
		}

		return ppReturnValue;
	}

	// This helper class implements the selection of a recycling candidate based on its SelectedDataTemplate
	// As of today, ItemsControl simply delegates the corresponding calls to its unique
	// DataTemplateSelectorRecyclingContext member
	// (We are using a separate class as the lifecycle of private fields is the preparation of a single
	//  item and hence different from the ItemsControl itself. Anyway, as item's preparations are run
	//  on a single thread, we do not need to create separate instances and prefer to avoid the associated
	//  performance cost)
	// A recycling cycle is started with PrepareForItemRecycling and terminated with StopRecycling
	// (or the preparation of another item)
	private sealed class DataTemplateSelectorRecyclingContext
	{
		// Lifetime of DataTemplateSelectorRecyclingContext is identical to its owner
		private readonly ItemsControl m_pOwner;
		private DataTemplateSelector m_tpSelector;
		private UIElement m_tpSelectedContainer;
		private DataTemplate m_tpSelectedTemplate;
		private object m_tpDataItem;

		public DataTemplateSelectorRecyclingContext(ItemsControl pOwner) => m_pOwner = pOwner;

		public void SetDataTemplateSelector(DataTemplateSelector pSelector) => m_tpSelector = pSelector;

		public UIElement SelectedContainer
		{
			get => m_tpSelectedContainer;
			// Store the selection
			set => m_tpSelectedContainer = value;
		}

		// Store the selected data template in the VirtualizationInformation associated
		// to the UIElement in order to avoid calling another time DataTemplateSelector::SelectTemplate
		public void ConfigureSelectedContainer(UIElement container)
		{
			// Make sure that the UIEmement has a virtualization information associated
			container.InitVirtualizationInformation();

			// And get the corresponding pointer
			// if InitVirtualizationInformation succeeded, we are ensured that GetVirtualizationInformation
			// will not return NULL
			var pVirtualizationInformation = container.GetVirtualizationInformation();

			// m_tpSelectedTemplate should not be NULL but it is not a problem if it was:
			// it would simply mean that ContentControl will call DataTemplateSelector::SelectTemplate
			// which would be fine in this situation
			pVirtualizationInformation.SelectedTemplate = m_tpSelectedTemplate;
		}

		public void PrepareForItemRecycling(object item)
		{
			m_tpDataItem = item;
			m_tpSelectedContainer = null;
			m_tpSelectedTemplate = null;

			// We should never be called without a TemplateSelector being set but we check anyway
			// As the rest of the code is already resilient to the absence of a selected template
			if (m_tpSelector is not null)
			{
				m_tpSelectedTemplate = m_tpSelector.SelectTemplate(item);
			}
		}

		public void StopRecycling()
		{
			m_tpDataItem = null;
			m_tpSelectedContainer = null;
			m_tpSelectedTemplate = null;
		}

		public bool IsCompatible(UIElement candidate)
		{
			bool returnValue = true;

			// If we don't have a selectedTemplate, all containers are considered as "compatible"
			if (m_tpSelectedTemplate is not null)
			{
				var pVirtualizationInformation = candidate.GetVirtualizationInformationOrNull();
				if (pVirtualizationInformation is null)
				{
#if !HAS_UNO // TODO Uno: ContentControl has no SelectedContentTemplate, so every candidate is compatible.
					// The container has never been virtualized : we fallback asking the container for its SelectedDataTemplate
					var spContentControl = (ContentControl)candidate;
					var spSelectedDataTemplate = spContentControl.SelectedContentTemplate;
					returnValue = (spSelectedDataTemplate == m_tpSelectedTemplate);
#endif
				}
				else
				{
					returnValue = (pVirtualizationInformation.SelectedTemplate == m_tpSelectedTemplate);
				}
			}

			return returnValue;
		}
	}
	#endregion

#if !HAS_UNO // TODO Uno: x:Load deferral of items is not supported (no DeferredElementStateChange).
	private void NotifyDeferredElementStateChanged(
		KnownPropertyIndex propertyIndex,
		DeferredElementStateChange state,
		uint collectionIndex,
		DependencyObject realizedElement)
	{
		if (propertyIndex == KnownPropertyIndex.ItemsControl_Items)
		{
			object realizedElementAsIInspectable = realizedElement;

			switch (state)
			{
				case DeferredElementStateChange.Realized:
					m_tpItems.Insert((int)collectionIndex, realizedElementAsIInspectable);
					break;

				case DeferredElementStateChange.Deferred:
					{
						int index = m_tpItems.IndexOf(realizedElementAsIInspectable);

						if (index >= 0)
						{
							m_tpItems.RemoveAt(index);
						}
						// if not found, it's ok.  It might have been removed programatically.
					}
					break;

				default:
					Debug.Assert(false);
					break;
			}
		}
		else
		{
			// Should not be calling framework for any other properties
			Debug.Assert(false);
		}
	}
#endif

	// Gets first element that should take focus while processing a Tab keystroke.
	// Return nullptr to default to FocusManager logic.
	internal override DependencyObject GetFirstFocusableElementOverride()
	{
		bool usesDefaultControlTemplate = UsesDefaultControlTemplate();

		if (!usesDefaultControlTemplate)
		{
			// Prevent any custom handling from controls like the Pivot which has a more complex tree structure.
			return null;
		}

		return GetFirstOrLastFocusableElement(
			true  /*isForFirstFocusableElement*/,
			false /*isBackward*/,
			false /*skipHeader*/,
			false /*skipItemsAndGroupHeaders*/,
			false /*skipFooter*/);
	}

	// Gets last element that should take focus while processing a Shift-Tab keystroke.
	// Return nullptr to default to FocusManager logic.
	internal override DependencyObject GetLastFocusableElementOverride()
	{
		bool usesDefaultControlTemplate = UsesDefaultControlTemplate();

		if (!usesDefaultControlTemplate)
		{
			// Prevent any custom handling from controls like the Pivot which has a more complex tree structure.
			return null;
		}

		// When shift-tabbing into the ItemsControl, land on the first focusable element when its TabNavigation is Once,
		// and last focusable element for Local or Cycle, like a ListViewBase that never had focus.
		KeyboardNavigationMode navigationMode = TabNavigation;

		return GetFirstOrLastFocusableElement(
			navigationMode == KeyboardNavigationMode.Once /*isForFirstFocusableElement*/,
			true  /*isBackward*/,
			false /*skipHeader*/,
			false /*skipItemsAndGroupHeaders*/,
			false /*skipFooter*/);
	}

	// Returns a focusable child of this ItemsControl while processing ItemsControl::GetFirstFocusableElementOverride,
	// ItemsControl::GetLastFocusableElementOverride or ItemsControl::ProcessTabStopOverride.
	// isBackward: Indicates whether this is for a Tab or Shift-Tab processing.
	// skipHeader: Indicates whether returning the ItemsPresenter.Header or one of its focusable children is allowed.
	// skipItemsAndGroupHeaders: Indicates whether returning an item or group header is allowed.
	// skipFooter: Indicates whether returning the ItemsPresenter.Footer or one of its focusable children is allowed.
	// Because ItemsControl does not track a potential last focused child, it mostly acts like a ListViewBase which
	// never had focus:
	// - for TabNavigation==Once,
	//   * Tab targets the first focusable element within the first focusable item (isForFirstFocusableElement==True, isBackward==False).
	//   * Shift-Tab targets the last focusable element within the first focusable item (isForFirstFocusableElement==True, isBackward==True).
	// - for TabNavigation==Local/Cycle,
	//   * Tab targets the first focusable element within the first focusable item (isForFirstFocusableElement==True, isBackward==False).
	//   * Shift-Tab targets the last focusable element within the last focusable item (isForFirstFocusableElement==False, isBackward==True).
	private DependencyObject GetFirstOrLastFocusableElement(
		bool isForFirstFocusableElement,
		bool isBackward,
		bool skipHeader,
		bool skipItemsAndGroupHeaders,
		bool skipFooter)
	{
		if ((!isBackward && !skipHeader) || (isBackward && !skipFooter))
		{
			ContentControl focusableHeaderOrFooterContainer = GetFocusableHeaderOrFooterContainer(!isBackward /*isForHeader*/);

			if (focusableHeaderOrFooterContainer is not null)
			{
				if (isBackward)
				{
					// Get the last focusable element within the header/footer, or the header/footer itself.
					return FocusManager.FindLastFocusableElement(focusableHeaderOrFooterContainer);
				}
				else
				{
					// Get the first focusable element within the header/footer, or the header/footer itself.
					return FocusManager.FindFirstFocusableElement(focusableHeaderOrFooterContainer);
				}
			}
		}

		if (!skipItemsAndGroupHeaders)
		{
			// ShouldCustomizeTabNavigation returns whether the ItemsPanel is a ModernCollectionBasePanel or not (shouldCustomizeTabNavigation is set to True for modern panels).
			bool shouldCustomizeTabNavigation = ShouldCustomizeTabNavigation();

			bool scrollIntoViewAndPrepareContainer = false;

			// The first (for isForFirstFocusableElement==True) or last (for isForFirstFocusableElement==False) item may not be realized.
			// In those cases, that item must be realized and prepared first and selected as the focusable element.
			// This only needs to be done for modern panels as VirtualizingStackPanel and StackPanel do run into unrealized items.
			if (shouldCustomizeTabNavigation)
			{
				var focusManager = Uno.UI.Xaml.Core.VisualTree.GetFocusManagerForElement(this);

				Debug.Assert(focusManager is not null);

				if (focusManager is not null && ((!isBackward && focusManager.IsMovingFocusToNextTabStop()) || (isBackward && focusManager.IsMovingFocusToPreviousTabStop())))
				{
					// The FocusManager is processing the Tab key to actually navigate to an element (as opposed to only accessing a tab stop).
					scrollIntoViewAndPrepareContainer = true;
				}
			}

			GroupItem groupItem = null;
			int itemCount = GetItemCount();

			int targetFocusedIndex = -1;

			if (itemCount > 0)
			{
				// Pick the first or last item, depending on isForFirstFocusableElement.
				targetFocusedIndex = isForFirstFocusableElement ? 0 : itemCount - 1;

				if (IsGrouping)
				{
					// Pick the group of the first or last item, depending on isForFirstFocusableElement.
					GetGroupFromItem(
						(uint)targetFocusedIndex,
						out _,
						out groupItem,
						out _,
						out _);
				}
			}

			DependencyObject focusableResult = null;

			if (groupItem is not null)
			{
				// This branch is handling the grouped VirtualizingStackPanel cases.
				// In particular, tabbing order is:
				// - ItemsPresenter.Header
				// - Group Header #1
				// - Item #1 in group #1
				// - Group Header #2
				// - Item #1 in group #2
				// ...
				// - Group Header #n
				// - Item #1 in group #n
				// Shift-tabbing goes in exact reverse order. Note that ItemsPresenter.Footer
				// is not supported.
				focusableResult = groupItem;
			}
			else if (targetFocusedIndex >= 0)
			{
				focusableResult = ContainerFromIndex(targetFocusedIndex);

				if (scrollIntoViewAndPrepareContainer)
				{
					DependencyObject itemContainerCandidate = focusableResult;

					// Make sure the target index is realized and prepared so it can be declared focusable and tabbed into.
					// Since this method brings the target index into view, it is only invoked when the FocusManager is processing
					// the Tab key to actually navigate to an element (as opposed to only accessing a tab stop).
					focusableResult = GetScrolledIntoViewAndPreparedContainer(targetFocusedIndex, itemContainerCandidate);
				}
			}

			if (focusableResult is not null)
			{
				if (isBackward)
				{
					// Get the last focusable element within the item/group header, or the item/group header itself.
					return FocusManager.FindLastFocusableElement(focusableResult);
				}
				else
				{
					// Get the first focusable element within the item/group header, or the item/group header itself.
					return FocusManager.FindFirstFocusableElement(focusableResult);
				}
			}
		}

		if ((!isBackward && !skipFooter) || (isBackward && !skipHeader))
		{
			ContentControl focusableHeaderOrFooterContainer = GetFocusableHeaderOrFooterContainer(isBackward /*isForHeader*/);

			if (focusableHeaderOrFooterContainer is not null)
			{
				if (isBackward)
				{
					// Get the last focusable element within the header/footer, or the header/footer itself.
					return FocusManager.FindLastFocusableElement(focusableHeaderOrFooterContainer);
				}
				else
				{
					// Get the first focusable element within the header/footer, or the header/footer itself.
					return FocusManager.FindFirstFocusableElement(focusableHeaderOrFooterContainer);
				}
			}
		}

		return null;
	}

	// Helper for determining if this ItemsControl uses the default control template made of a single CItemsPresenter child.
	// The ItemsControl::ProcessTabStopOverride, ItemsControl::GetFirstFocusableElementOverride and ItemsControl::GetLastFocusableElementOverride
	// methods only implement custom handling when usesDefaultControlTemplate is set to True. This is to preserve any particular handling that a sub-class control,
	// like the Pivot, may do while using a more complex ControlTemplate.
	private bool UsesDefaultControlTemplate()
	{
		int childrenCount = VisualTreeHelper.GetChildrenCount(this);

		if (childrenCount != 1)
		{
			return false;
		}

		DependencyObject child = VisualTreeHelper.GetChild(this, 0);

		return child is ItemsPresenter;
	}

	// Overriding default Tab key processing to account for potential
	// ItemsPresenter.Header and ItemsPresenter.Footer elements.
	internal override TabStopProcessingResult ProcessTabStopOverride(
		DependencyObject pFocusedElement,
		DependencyObject pCandidateTabStopElement,
		bool isBackward,
		bool didCycleFocusAtRootVisualScope)
	{
		DependencyObject ppNewTabStop = null;
		bool pIsTabStopOverridden = false;

		bool usesDefaultControlTemplate = UsesDefaultControlTemplate();

		if (!usesDefaultControlTemplate)
		{
			// Prevent any custom handling from controls like the Pivot which has a more complex tree structure.
			return new(pIsTabStopOverridden, ppNewTabStop);
		}

		ContentControl focusableHeaderOrFooterContainer = GetFocusableHeaderOrFooterContainer(true /*isForHeader*/);

		bool hasFocusableHeader = focusableHeaderOrFooterContainer is not null;

		focusableHeaderOrFooterContainer = GetFocusableHeaderOrFooterContainer(false /*isForHeader*/);

		bool hasFocusableFooter = focusableHeaderOrFooterContainer is not null;

		if (!hasFocusableHeader && !hasFocusableFooter)
		{
			// No special processing is required when there are no focusable header/footer.
			return new(pIsTabStopOverridden, ppNewTabStop);
		}

		GetElementType(pFocusedElement, out bool isCurrentAChild, out bool isCurrentInHeader, out bool isCurrentInFooter);
		Debug.Assert(isCurrentAChild);

		GetElementType(pCandidateTabStopElement, out bool isCandidateAChild, out _, out _);

		if (!isCandidateAChild)
		{
			// When tabbing, make sure the first focusable item, group header, or Footer if any gets focus, instead of exiting the ItemsControl.
			if (!isBackward && (isCurrentInHeader || (!isCurrentInFooter && hasFocusableFooter)))
			{
				ppNewTabStop = GetFirstOrLastFocusableElement(
					true /*isForFirstFocusableElement*/,
					false /*isBackward*/,
					true /*skipHeader*/,
					!isCurrentInHeader /*skipItemsAndGroupHeaders*/,
					false /*skipFooter*/);
			}
			// When shift-tabbing, make sure the first or last focusable item (depending on TabNavigation mode), group header, or Header if any gets focus, instead of exiting the ItemsControl.
			else if (isBackward && (isCurrentInFooter || (!isCurrentInHeader && hasFocusableHeader)))
			{
				KeyboardNavigationMode navigationMode = TabNavigation;

				ppNewTabStop = GetFirstOrLastFocusableElement(
					navigationMode == KeyboardNavigationMode.Once /*isForFirstFocusableElement*/,
					true /*isBackward*/,
					false /*skipHeader*/,
					!isCurrentInFooter /*skipItemsAndGroupHeaders*/,
					true /*skipFooter*/);
			}

			pIsTabStopOverridden = ppNewTabStop is not null;
		}

		return new(pIsTabStopOverridden, ppNewTabStop);
	}

	// Indicates whether the provided element is:
	// - a child of this ItemsControl,
	// - the ItemsPresenter.Header container or one of its children,
	// - the ItemsPresenter.Footer container or one of its children.
	private void GetElementType(
		DependencyObject element,
		out bool isAChild,
		out bool isInHeader,
		out bool isInFooter)
	{
		isAChild = false;
		isInHeader = false;
		isInFooter = false;

		DependencyObject current = element;
		ContentControl headerContainer = null;
		ContentControl footerContainer = null;

		ItemsPresenter itemsPresenter = ItemsPresenter;

		if (itemsPresenter is not null)
		{
			headerContainer = itemsPresenter.HeaderContainer;
			footerContainer = itemsPresenter.FooterContainer;
		}

		while (current is not null)
		{
			// We are interested in the closest element to the ItemsControl, therefore keep searching
			// until we are at the root of hierarchy or parent ItemsControl.

			if (ReferenceEquals(this, current))
			{
				isAChild = true;
				break;
			}

			// Is it a header?
			if (ReferenceEquals(headerContainer, current))
			{
				isAChild = true;
				isInHeader = true;
				break;
			}
			else
			{
				// Maybe a footer?
				if (ReferenceEquals(footerContainer, current))
				{
					isAChild = true;
					isInFooter = true;
					break;
				}
			}

			// Advance to parent.
			current = VisualTreeHelper.GetParent(current);
		}

		Debug.Assert(!(!isAChild && isInHeader));
		Debug.Assert(!(!isAChild && isInFooter));
	}

	// This method returns a value indicating whether the object is selectable.
	private protected static bool IsFocusableHelper(object pObject)
	{
		var spControl = pObject as Control;
		bool isFocusable = spControl is null;

		if (spControl is not null)
		{
			bool isEnabled = spControl.IsEnabled;
			bool isTabStop = spControl.IsTabStop;
			bool canHaveFocusableChildren = false;

			if (!isTabStop && isEnabled)
			{
				// If IsTabStop = FALSE, we cannot set focus on this element. But it may be possible to set focus on
				// an element in its subtree, in which case, it should still be selectable. FocusManager::CanHaveFocusableChildren
				// checks for a focusable child in the subtree.
				// The isEnabled check saves the p/invoke in the case that the item is not enabled, when it wouldn't be selectable anyway.
				canHaveFocusableChildren = FocusProperties.CanHaveFocusableChildren(spControl);
			}

			isFocusable = isEnabled && (isTabStop || canHaveFocusableChildren);
		}

		if (isFocusable)
		{
			if (pObject is UIElement spObjectAsIUIE)
			{
				isFocusable = spObjectAsIUIE.Visibility != Visibility.Collapsed;
			}
		}

		return isFocusable;
	}

	// This method is invoked by ItemsControl::GetScrolledIntoViewAndPreparedContainer, while tabbing or shift-tabbing
	// into the control. For an ItemsControl, it is only exercised when ItemsControl::ShouldCustomizeTabNavigation
	// returns True because an IModernCollectionBasePanel-implementing panel is used. For non-modern panels like the
	// StackPanel and VirtualizingStackPanel, the target element either already exists or is created synchronously by
	// the panel and then brought into view by CFocusManager through CInputPaneHandler::EnsureFocusedElementBringIntoView.
	private protected virtual void ScrollIntoView(
		uint index,
		bool isGroupItemIndex,
		bool isHeader,
		bool isFooter,
		bool isFromPublicAPI,
		bool ensureContainerRealized,
		bool animateIfBringIntoView,
		ScrollIntoViewAlignment alignment,
		double offset = 0.0,
		uint currentGroupIndex = 0)
	{
		// Our modern panel can deal with group headers and items, not with the header or footer
		if (isHeader || isFooter)
		{
			return;
		}

		Panel panel = ItemsPanelRoot;

		if (panel is not null)
		{
			var modernPanel = ModernCollectionBasePanel.AsGeneratingPanel(panel); // TODO Uno: a generating panel, see ModernCollectionBasePanel.AsGeneratingPanel (#26974).
			Debug.Assert(modernPanel is not null);

			if (isGroupItemIndex)
			{
				uint neighboringItemIndex = 0;
				if (animateIfBringIntoView)
				{
					neighboringItemIndex = modernPanel.GetNeighboringItemIndex(currentGroupIndex, index /*newGroupIndex*/);
				}

				modernPanel.ScrollGroupHeaderIntoView(
					index,
					alignment,
					offset,
					ensureContainerRealized /*forceSynchronous*/,
					animateIfBringIntoView /*animate*/,
					neighboringItemIndex);
			}
			else
			{
				modernPanel.ScrollItemIntoView(
					index,
					alignment,
					offset,
					ensureContainerRealized /*forceSynchronous*/,
					animateIfBringIntoView /*animate*/);
			}
		}
	}

	// Returns the Header or Footer container if it exists and is focusable.
	private protected ContentControl GetFocusableHeaderOrFooterContainer(bool isForHeader)
	{
		ItemsPresenter itemsPresenter = ItemsPresenter;

		if (itemsPresenter is null)
		{
			return null;
		}

		ContentControl contentContainer;

		if (isForHeader)
		{
			contentContainer = itemsPresenter.HeaderContainer;
		}
		else
		{
			itemsPresenter.LoadFooter(true);
			contentContainer = itemsPresenter.FooterContainer;
		}

		if (contentContainer is null)
		{
			return null;
		}

		bool isFocusable = IsFocusableHelper(contentContainer);

		return isFocusable ? contentContainer : null;
	}

	// Get the ICollectionViewGroup associated with an item.
	// TODO Uno: out parameters can't be omitted, so the visual tree shortcut and the group walk both always run.
	private protected void GetGroupFromItem(
		uint itemIndex,
		out ICollectionViewGroup ppGroup,
		out GroupItem ppGroupItem,
		out int pGroupIndex,
		out int pIndexInGroup)
	{
		ppGroup = null;
		pIndexInGroup = -1;
		ppGroupItem = null;
		pGroupIndex = -1;

		// First try to find the corresponding group by taking a short cut through
		// the visual tree. Skip this if we only need to find the index in the group.
		// This implementation cannot find the index in the group, so we must defer
		// to the other implementation below in that case.
		{
			GroupItem groupItem = null;

			// Get the current item's container
			DependencyObject container = ContainerFromIndex((int)itemIndex);

			// Walk up the visual tree looking for a GroupItem
			while (container is not null)
			{
				// Keep walking until we reach a GroupItem or we hit ourself
				groupItem = container as GroupItem;

				if (groupItem is not null || container == this)
				{
					// We found the item.
					ppGroupItem = groupItem;
					break;
				}

				container = VisualTreeHelper.GetParent(container);
			}

			// Use the GroupItem's Content if we were able to find it
			if (groupItem is not null)
			{
				ICollectionViewGroup contentGroup = groupItem.GetCollectionViewGroup();
				if (contentGroup is not null)
				{
					ppGroup = contentGroup;
				}
			}
		}

		// If we can't find the group using the visual tree (i.e., it hasn't been
		// realized yet), or we need to get the item's index within the group,
		// we'll just walk each of the groups checking their count to
		// see where the given item index belongs.
		{
			uint total = 0;

			var collectionGroups = (UnwrapItemsSource() as ICollectionView)?.CollectionGroups;

			// Walk through each of the groups to determine if it
			// contains the current item in which case we'll use it as
			// the destination
			uint size = (uint)collectionGroups.Count;

			for (uint i = 0; i < size; i++)
			{
				var currentGroup = (ICollectionViewGroup)collectionGroups[(int)i];
				uint groupSize = (uint)currentGroup.GroupItems.Count;

				total += groupSize;
				if (itemIndex < total)
				{
					ppGroup ??= currentGroup;
					pIndexInGroup = (int)(itemIndex - (total - groupSize));
					pGroupIndex = (int)i;
					break;
				}
			}
		}
	}

	// Realizes, scrolls into view and prepares the item at the provided index so it can be tabbed into.
	private protected DependencyObject GetScrolledIntoViewAndPreparedContainer(
		int index,
		DependencyObject itemContainerCandidate)
	{
		Debug.Assert(index >= 0);

		bool isPositionedInGarbageSection = false;

		DependencyObject itemContainer = itemContainerCandidate;

		if (itemContainer is not null)
		{
			// Check if the candidate item is currently off screen so it can be brought into view first.
			if (itemContainer is UIElement itemContainerUIE)
			{
				Panel itemsPanel = ItemsPanelRoot;

				if (ModernCollectionBasePanel.AsGeneratingPanel(itemsPanel) is not null) // TODO Uno: a generating panel, see ModernCollectionBasePanel.AsGeneratingPanel (#26974).
				{
					isPositionedInGarbageSection = ModernCollectionBasePanel.ElementIsPositionedInGarbageSection(itemContainerUIE);
				}
			}
		}

		if (itemContainer is null || isPositionedInGarbageSection)
		{
			// Synchronously realize item at the provided index.
			ScrollIntoView(
				(uint)index,
				false /*isGroupItemIndex*/,
				false /*isHeader*/,
				false /*isFooter*/,
				false /*isFromPublicAPI*/,
				true  /*ensureContainerRealized*/,
				false /*animateIfBringIntoView*/,
				ScrollIntoViewAlignment.Default);

			// Retrieve the item now that it was realized.
			itemContainer = ContainerFromIndex(index);

			// This last phase makes sure the target container is fully prepared to be eligible for focus.
			if (itemContainer is not null)
			{
				BuildTreeService buildTreeService = DXamlCore.Current.GetBuildTreeService();

				if (buildTreeService is not null)
				{
					BudgetManager budgetManager = DXamlCore.Current.GetBudgetManager();

					// Temporarily turning off the new container build budget to guarantee that the target item
					// at the provided index is fully prepared (gets its new Content and DataContext) so that it
					// can be declared focusable my the FocusManager. Otherwise the default 40ms allocation
					// comes short and it may be declared ineligible for focus, not having a Content set.
					budgetManager.SetUseUnbudgetedContainerBuild(true);

					try
					{
						bool workLeft;
						// Allow as many BuildTrees calls as there are active workers so that the ListViewBase worker
						// gets a chance to do its work as it is progressively moved into the front of the active list.
						int maxBuildTreesCalls = buildTreeService.ActiveWorkersCount;

						do
						{
							workLeft = buildTreeService.BuildTrees();
							maxBuildTreesCalls--;
						}
						while (maxBuildTreesCalls > 0 && workLeft);
					}
					finally
					{
						DXamlCore.Current.GetBudgetManager().SetUseUnbudgetedContainerBuild(false);
					}
				}
			}
		}

		return itemContainer;
	}

	// Helper for determining if this ItemsControl uses an IModernCollectionBasePanel-implementing panel.
	private protected bool ShouldCustomizeTabNavigation() => ModernCollectionBasePanel.AsGeneratingPanel(ItemsPanelRoot) is not null; // TODO Uno: a generating panel, see ModernCollectionBasePanel.AsGeneratingPanel (#26974).
}
