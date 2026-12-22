// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT License. See LICENSE in the project root for license information.
// MUX Reference ItemCollection_Partial.cpp, commit 502893e0a

using System;
using System.Collections;
using System.Collections.Generic;
using Microsoft.UI.Xaml.Data;
using Uno.Disposables;
using Windows.Foundation.Collections;

namespace Microsoft.UI.Xaml.Controls;

partial class ItemCollection
{
	internal ItemCollection()
	{
		m_bInItemChanging = false;
		m_bBusy = false;
	}

	// TODO Uno: ItemCollection and CItemCollection are one object in Uno. The core part is in ItemCollection.core.mux.cs.
	internal void Init(ItemsControl pOwner) => m_wrOwner = new WeakReference<ItemsControl>(pOwner);

	// TODO Uno: Uno does not support cleanup via finalizers. The destructor detaches the VectorChanged handler from
	// the ItemsSource; Uno keeps the subscription weak (see UpdateItemsSourceList) and drops it in UpdateItemsSourceList.
	//
	// Original destructor logic (not executed):
	// ItemCollection::~ItemCollection()
	// {
	//     if (m_epVectorChangedHandler)
	//     {
	//         auto spItemsObservableVector = m_tpItemsObservableVector.GetSafeReference();
	//         if (spItemsObservableVector)
	//         {
	//             VERIFYHR(m_epVectorChangedHandler.DetachEventHandler(spItemsObservableVector.Get()));
	//         }
	//     }
	// }

	// Support the IItemCollection interface.
	// TODO Uno: QueryInterfaceImpl only hands out the IItemCollection marker interface. Not applicable without COM.
	//
	// ItemCollection::QueryInterfaceImpl(
	//     _In_ REFIID iid,
	//     _Outptr_ void** ppObject)
	// {
	//     if (InlineIsEqualGUID(iid, __uuidof(xaml_controls::IItemCollection)))
	//     {
	//         *ppObject = static_cast<xaml_controls::IItemCollection*>(this);
	//     }
	//     else
	//     {
	//         RRETURN(ItemCollectionGenerated::QueryInterfaceImpl(iid, ppObject));
	//     }
	//
	//     AddRefOuter();
	//     RRETURN(S_OK);
	// }

	public IEnumerator<object> GetEnumerator()
	{
		if (ItemsSourceActive())
		{
			// The view has the items of the source as objects, and it's the same enumeration.
			return m_tpItemsView.GetEnumerator();
		}
		else
		{
			return ItemCollectionGenerated_First();
		}
	}

	// get_Size
	public int Count
	{
		get
		{
			if (ItemsSourceActive() && m_tpItemsView is not null)
			{
				return m_tpItemsView.Count;
			}
			else
			{
				return ItemCollectionGenerated_get_Size();
			}
		}
	}

	internal object GetAt(uint index)
	{
		if (ItemsSourceActive() && m_tpItemsView is not null)
		{
			return m_tpItemsView[(int)index];
		}
		else
		{
			return ItemCollectionGenerated_GetAt(index);
		}
	}

	internal IReadOnlyList<object> GetView()
	{
		if (ItemsSourceActive() && m_tpItemsView is not null)
		{
			// TODO Uno: C++ returns E_NOTIMPL when the out parameter `view` is null. Not expressible in C#.
			return m_tpItemsView.AsReadOnly();
		}
		else
		{
			return ItemCollectionGenerated_GetView();
		}
	}

	// IndexOf returns found == false instead of an index when the value is missing.
	internal bool IndexOf(object value, out uint index)
	{
		if (ItemsSourceActive() && m_tpItemsView is not null)
		{
			// TODO Uno: IVector::IndexOf is implemented by the vector itself; IList<object>.IndexOf returns -1 for "not found".
			var i = m_tpItemsView.IndexOf(value);
			index = i < 0 ? 0u : (uint)i;
			return i >= 0;
		}
		else
		{
			return ItemCollectionGenerated_IndexOf(value, out index);
		}
	}

	internal void SetAt(uint index, object item)
	{
		try
		{
			CheckReentrancy();
			//TODO: Report Error ItemCollection_NotSupportedReadOnlyCollection
			// Bug#95997
			if (ItemsSourceActive())
			{
				throw new InvalidOperationException("Items cannot be modified when ItemsSource is set.");
			}

			uint size = (uint)Count;
			if (!(index < size))
			{
				throw new ArgumentOutOfRangeException(nameof(index));
			}

			m_bInItemChanging = true;
			ItemCollectionGenerated_SetAt(index, item);
			RaiseVectorChanged(CollectionChange.ItemChanged, index);
		}
		finally
		{
			m_bInItemChanging = false;
		}
	}

	internal void InsertAt(uint index, object item)
	{
		uint size = 0;

		CheckReentrancy();
		//TODO: Report Error ItemCollection_NotSupportedReadOnlyCollection
		// Bug#95997
		if (ItemsSourceActive())
		{
			throw new InvalidOperationException("Items cannot be modified when ItemsSource is set.");
		}

		size = (uint)Count;
		//TODO: Report Error ArgumentOutOfRangeException
		// Bug#95997
		if (!(index <= size))
		{
			throw new ArgumentOutOfRangeException(nameof(index));
		}

		ItemCollectionGenerated_InsertAt(index, item);
		if (!m_bInItemChanging)
		{
			RaiseVectorChanged(CollectionChange.ItemInserted, index);
		}
	}

	internal void RemoveAt(uint index)
	{
		CheckReentrancy();
		//TODO: Report Error ItemCollection_NotSupportedReadOnlyCollection
		// Bug#95997
		if (ItemsSourceActive())
		{
			throw new InvalidOperationException("Items cannot be modified when ItemsSource is set.");
		}

		uint size = (uint)Count;
		if (!(index < size))
		{
			throw new ArgumentOutOfRangeException(nameof(index));
		}

		ItemCollectionGenerated_RemoveAt(index);
		if (!m_bInItemChanging)
		{
			RaiseVectorChanged(CollectionChange.ItemRemoved, index);
		}
	}

	internal void Append(object item)
	{
		uint index = 0;

		CheckReentrancy();
		//TODO: Report Error ItemCollection_NotSupportedReadOnlyCollection
		// Bug#95997
		if (ItemsSourceActive())
		{
			throw new InvalidOperationException("Items cannot be modified when ItemsSource is set.");
		}

		ItemCollectionGenerated_Append(item);
		index = (uint)Count;
		RaiseVectorChanged(CollectionChange.ItemInserted, index - 1);
	}

	public void Clear()
	{
		CheckReentrancy();
		//TODO: Report Error ItemCollection_NotSupportedReadOnlyCollection
		// Bug#95997
		if (ItemsSourceActive())
		{
			throw new InvalidOperationException("Items cannot be modified when ItemsSource is set.");
		}

		ItemCollectionGenerated_Clear();
		RaiseVectorChanged(CollectionChange.Reset, 0);
	}

	internal void NotifyCollectionReady()
	{
		uint nCount = 0;

		nCount = (uint)Count;

		for (uint index = 0; index < nCount; index++)
		{
			// Notify the ItemsControl of all of the items present in the collection
			RaiseVectorChanged(CollectionChange.ItemInserted, index);
		}
	}

	private void CheckReentrancy()
	{
		if (m_bBusy)
		{
			// TODO Uno: ErrorHelper::OriginateErrorUsingResourceID(E_UNEXPECTED, ERROR_ITEMCOLLECTION_REENTRANCY)
			throw new InvalidOperationException("Cannot change the ItemCollection during a VectorChanged event.");
		}
	}

	private void RaiseVectorChanged(
		CollectionChange action,
		uint index)
	{
		// Create the args
		var pArgs = new VectorChangedEventArgs(action, index);

		OnCollectionChanged(this, pArgs);
	}

	internal void UpdateItemsSourceList(
		IEnumerable pValue)
	{
		IList<object> itemsView;

		// Check if the old value was non null and disconnect from the
		// CollectionChanged event
		if (m_tpItemsObservableVector is not null)
		{
			if (m_epVectorChangedHandler.Disposable is not null)
			{
				m_epVectorChangedHandler.Disposable = null;
			}

			m_tpItemsObservableVector = null;
		}

		// Release the old source and keep the new one
		m_tpItemsView = null;
		m_tpItemsSource = pValue;

		// Attempt to get the new source as an IVector (wrapping it if it isn't one already)
#if HAS_UNO // GetVectorFromSource yields an empty vector for null, which nothing reads as ItemsSourceActive is false.
		if (m_tpItemsSource is null)
		{
			RaiseVectorChanged(CollectionChange.Reset, 0);
			return;
		}
#endif
		itemsView = CollectionViewManager.GetVectorFromSource(m_tpItemsSource);
		m_tpItemsView = itemsView;

		// Check to see too if the vector is observable
		m_tpItemsObservableVector = m_tpItemsView as IObservableVector<object>;

		// If the ItemsSource supports notifications, attach a listener.
		if (m_tpItemsObservableVector is not null)
		{
			// Using weak reference in event handler callback guaranteed that
			// by the time we get callback from custom collection
			// while ItemsCollection marked as unreachable we won't call into it
			// as resolving weak reference returns NULL.
			var weakThis = new WeakReference<ItemCollection>(this);
			var observableVector = m_tpItemsObservableVector;
			void handler(IObservableVector<object> sender, IVectorChangedEventArgs args)
			{
				if (weakThis.TryGetTarget(out var This))
				{
					ItemCollection itemCollection = This;

					itemCollection.OnCollectionChanged(itemCollection, args);
				}
			}

			observableVector.VectorChanged += handler;
			m_epVectorChangedHandler.Disposable = Disposable.Create(() => observableVector.VectorChanged -= handler);
		}

		RaiseVectorChanged(CollectionChange.Reset, 0);
	}

	internal bool ItemsSourceActive() => m_tpItemsSource is not null;

	private void OnCollectionChanged(
		IObservableVector<object> pSender,
		IVectorChangedEventArgs e)
	{
		ItemsControl spOwner = null;

#if HAS_UNO
		m_wrOwner?.TryGetTarget(out spOwner);
		var changingOwner = m_bBusy ? null : spOwner;
		changingOwner?.BeginHostChange();
#endif

		try
		{
			CheckReentrancy();

			// Raise the event
			m_bBusy = true;

			spOwner = null;
			m_wrOwner?.TryGetTarget(out spOwner);

#if HAS_UNO
			if (spOwner is ListViewBase { RefreshOnCollectionChanged: true })
			{
				e = new VectorChangedEventArgs(CollectionChange.Reset, 0);
			}
#endif

			if (spOwner is not null)
			{
				spOwner.NotifyOfSourceChangedInternal(pSender, e);
			}

#if HAS_UNO
			VectorChanged?.Invoke(pSender, e);
			_untypedVectorChanged?.Invoke(pSender, e);
#else
			// pEventSource->Raise(pSender, e)
#endif
		}
		finally
		{
			m_bBusy = false;
#if HAS_UNO
			changingOwner?.EndHostChange();
#endif
		}
	}

	//-----------------------------------------------------------------------------
	//
	//  DisconnectVisualChildrenRecursive
	//
	//  During a DisconnectVisualChildrenRecursive tree walk, clear all items and then this collection
	//  itself (unless this is generated from ItemsSource).
	//
	//-----------------------------------------------------------------------------

	internal void DisconnectVisualChildrenRecursive()
	{
		uint count = 0;

		// If this is generated from ItemsSource, we don't do anything.  Note, however, that
		// the items might still be visited by the visual tree walk.
		if (ItemsSourceActive())
		{
			return;
		}

		// See if there's anything to do
		count = (uint)Count;
		if (count == 0)
		{
			return;
		}

		// Disconnect each of the items (if it's a UIElement)
		for (uint i = 0; i < count; i++)
		{
			var pItem = GetAt(i);
			var pElement = pItem as UIElement;

			if (pElement is not null)
			{
				Media.VisualTreeHelper.DisconnectChildrenRecursive(pElement);
			}
		}

		// Clear the collection itself
		Clear();
	}

#if HAS_UNO
	// TODO Uno specific: members with no C++ counterpart, required by the IList<object> / IObservableVector surface
	// that the generated base (ItemCollectionGenerated) provides in WinUI.

	IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();

	public uint Size => (uint)Count;

	public bool IsReadOnly => false; // Items do not reflect read-only attribute of ItemsSource (matches UWP)

	public object this[int index]
	{
		get => GetAt((uint)index);
		set => SetAt((uint)index, value);
	}

	public void Add(object item) => Append(item);

	public void Insert(int index, object item) => InsertAt((uint)index, item);

	public void RemoveAt(int index) => RemoveAt((uint)index);

	public int IndexOf(object item) => IndexOf(item, out var index) ? (int)index : -1;

	public bool Contains(object item) => IndexOf(item, out _);

	public bool Remove(object item)
	{
		if (IndexOf(item, out var index))
		{
			RemoveAt(index);
			return true;
		}

		return false;
	}

	public void CopyTo(object[] array, int arrayIndex)
	{
		foreach (var item in this)
		{
			array[arrayIndex++] = item;
		}
	}

	event VectorChangedEventHandler IObservableVector.UntypedVectorChanged
	{
		add => _untypedVectorChanged += value;
		remove => _untypedVectorChanged -= value;
	}
#endif
}
