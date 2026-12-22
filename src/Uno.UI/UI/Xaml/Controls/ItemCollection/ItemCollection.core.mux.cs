// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT License. See LICENSE in the project root for license information.
// MUX Reference ItemCollection.cpp, commit 502893e0a

using System;
using System.Collections.Generic;

namespace Microsoft.UI.Xaml.Controls;

// TODO Uno specific: WinUI splits this type in two objects: the DXaml wrapper ItemCollection (ItemCollection_Partial.*)
// and the core object CItemCollection (xamlitemcollection.h / ItemCollection.cpp), reached through the generated
// base class ItemCollectionGenerated. Uno has no core object, so the CItemCollection members are merged here.
partial class ItemCollection
{
	// #pragma region CItemCollection (xamlitemcollection.h)

	// CItemsControl *m_pItemsControl = nullptr;
	private ItemsControl m_pItemsControl;

	// TODO Uno: NOT PORTED - std::weak_ptr<ICollectionChangeCallback> m_wrChangeCallback and its calls. DeferredElement uses
	// it to track the index a deferred (x:Load) item goes back to; Uno realizes those through ElementStub.

	// TODO Uno specific: the storage that CDOCollection provides to CItemCollection.
	private readonly List<object> m_coreItems = new();

	// #pragma endregion

	// TODO Uno: ~CItemCollection() { ClearLogicalParentForItems(); }
	// Uno does not support cleanup via finalizers.

	// Items in the CItemCollection aren't necessarily in the visual tree (e.g. CComboBox items aren't in the tree until the popup
	// is opened), and aren't considered live until then. This is needed because any live Enters we call on the items will not have
	// a matching live Leave (see CItemsControl::LeaveImpl), so we don't allow any live Enters at all via this collection.
	// TODO Uno: CDependencyObject::IsActive override, there is no live Enter/Leave in Uno.
	internal bool IsActive() => false;

	//
	//  CItemCollection::SetOwner
	//
	//  Sets the items control as owner for this collection
	//  and propagates call into the managed side to also establish
	//  the connection there.
	//
	internal void SetOwner(ItemsControl pOwner)
	{
		ItemsControl pItemsControl = null;

		// TODO Uno: CDOCollection::SetOwner(pOwner, pfnOwnerDirtyFlag); there is no core owner / dirty flag.

		if (pOwner is not null)
		{
			pItemsControl = pOwner;

			ItemsControl.SetItemCollectionStatic(this, pItemsControl);
		}
		else
		{
			ClearLogicalParentForItems();
		}
		m_pItemsControl = pItemsControl;
	}

	//
	//  CItemCollection::RemoveAt
	//
	//  Clear Logical child before an item is removed from the collection
	//
	// TODO Uno: named CoreRemoveAt, RemoveAt is the DXaml ItemCollection::RemoveAt (IVector) above.
	private object CoreRemoveAt(uint nIndex)
	{
		var pDO = GetItemDOWithAddRef(nIndex);
		// We assume that we got correct index from managed side.
		// If somebody going to decide to use ItemCollection from native
		// we will assert in case of wrong index.
		// TODO Uno: WinUI boxes every item in a CDependencyObject, here only an element has one.
		if (pDO is not null)
		{
			m_pItemsControl.RemoveLogicalChild(pDO);
		}

		var item = m_coreItems[(int)nIndex];
		m_coreItems.RemoveAt((int)nIndex);
		return item;
	}

	//  CItemCollection::Append
	//
	//  Before calling to base to add the item, validate that
	//  it's OK to be using Items (i.e. that ItemsSource isn't being
	//  used right now).
	//
	// TODO Uno: named CoreAppend, see CoreRemoveAt.
	private uint CoreAppend(object pObject)
	{
		if (m_pItemsControl is null)
		{
			throw new InvalidOperationException();
		}

		// TODO Uno: C++ rejects a null CDependencyObject. A null item is boxed before it gets here, so it's accepted.

		ThrowIfAssociated(pObject);

		uint pnIndex = (uint)m_coreItems.Count;
		m_coreItems.Add(pObject);

		//set the logical parent of the new item to the itemscontrol
		if (pObject is DependencyObject pDO)
		{
			m_pItemsControl.AddLogicalChild(pDO);
		}

		return pnIndex;
	}

	//
	//  CItemCollection::Insert
	//
	//  Before calling to base to insert the item, validate that
	//  it's OK to be using Items (i.e. that ItemsSource isn't being
	//  used right now).
	//
	private void CoreInsert(uint nIndex, object pObject)
	{
		if (m_pItemsControl is null)
		{
			throw new InvalidOperationException();
		}

		// TODO Uno: see CoreAppend regarding the null check.

		ThrowIfAssociated(pObject);

		m_coreItems.Insert((int)nIndex, pObject);

		//set the logical parent of the new item to the itemscontrol
		if (pObject is DependencyObject pDO)
		{
			m_pItemsControl.AddLogicalChild(pDO);
		}
	}

	//
	//  CItemCollection::Clear
	//
	//  ItemsControl needs to call ClearContainerForItemOverride for each of the items *before* they go away.
	//
	private void CoreClear()
	{
		if (m_pItemsControl is null)
		{
			throw new InvalidOperationException();
		}

		ClearLogicalParentForItems();

		m_coreItems.Clear();
		m_pItemsControl.InvalidateItemsHost(/*bHostIsReplaced*/ false);
	}

	//-------------------------------------------------------------------------
	//
	//  Function:   ClearLogicalParentForItems
	//
	//  Synopsis:   clears logical parent property on all items of the collection
	//                   if pLogicalParent is the logical parent.
	//
	//-------------------------------------------------------------------------
	private void ClearLogicalParentForItems()
	{
		if (m_pItemsControl is null)
		{
			return;
		}

		for (uint itemIndex = 0; itemIndex < m_coreItems.Count; itemIndex++)
		{
			var pItem = GetItemDOWithAddRef(itemIndex);
			if (pItem is not null)
			{
				m_pItemsControl.RemoveLogicalChild(pItem);
			}
		}
	}

	private void MoveInternal(int nIndex, int nPosition)
	{
		global::System.Diagnostics.Debug.Assert(nIndex >= 0);
		global::System.Diagnostics.Debug.Assert(nPosition >= 0);

		// TODO Uno: CDOCollection::MoveInternal(nIndex, nPosition); same semantics as CCollection move (remove, insert at position).
		var item = m_coreItems[nIndex];
		m_coreItems.RemoveAt(nIndex);
		m_coreItems.Insert(nPosition, item);
	}

	// TODO Uno: CDOCollection::GetItemDOWithAddRef; the "DO" is the item itself when it is a DependencyObject.
	private DependencyObject GetItemDOWithAddRef(uint index) => m_coreItems[(int)index] as DependencyObject;

	// TODO Uno specific: stands in for CDependencyObject::SetAssociated, which fails for an element that is in a collection already.
	private void ThrowIfAssociated(object item)
	{
		if (item is UIElement && m_coreItems.Contains(item))
		{
			throw new InvalidOperationException("Element is already the child of another element.");
		}
	}

	// #pragma region ItemCollectionGenerated (the DXaml generated base, which delegates to the core object)

	private IEnumerator<object> ItemCollectionGenerated_First() => m_coreItems.GetEnumerator();

	private int ItemCollectionGenerated_get_Size() => m_coreItems.Count;

	private object ItemCollectionGenerated_GetAt(uint index) => m_coreItems[(int)index];

	private IReadOnlyList<object> ItemCollectionGenerated_GetView() => m_coreItems.AsReadOnly();

	private bool ItemCollectionGenerated_IndexOf(object value, out uint index)
	{
		var i = m_coreItems.IndexOf(value);
		index = i < 0 ? 0u : (uint)i;
		return i >= 0;
	}

	// MUX Reference JoltCollections.h (PresentationFrameworkCollectionTemplateBase::SetAt)
	private void ItemCollectionGenerated_SetAt(uint index, object item)
	{
		// Two step process to simulate setting a particular
		// position on the collection
		InsertAt(index, item);
		RemoveAt(index + 1);
	}

	private void ItemCollectionGenerated_InsertAt(uint index, object item) => CoreInsert(index, item);

	private void ItemCollectionGenerated_RemoveAt(uint index) => CoreRemoveAt(index);

	private void ItemCollectionGenerated_Append(object item) => CoreAppend(item);

	private void ItemCollectionGenerated_Clear() => CoreClear();

	// #pragma endregion
}
