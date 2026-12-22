// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT License. See LICENSE in the project root for license information.
// MUX Reference ItemCollection_Partial.h, commit 502893e0a

using System;
using System.Collections;
using System.Collections.Generic;
using Uno.Disposables;
using Windows.Foundation.Collections;

namespace Microsoft.UI.Xaml.Controls;

// Represents a ItemCollection.
//
partial class ItemCollection
{
	// Internal IItemCollection interface so we can QI for it.
	// TODO Uno: IItemCollection is an empty marker interface used only for safe casting (QueryInterfaceImpl).
	// Uno has no COM QI, ItemCollection is cast directly.
	//
	// MIDL_INTERFACE("76a9221d-4ca2-46e0-8bb5-3e45f8b4cfd7")
	// IItemCollection : public IInspectable
	// {
	//     // empty interface. Only for safe casting.
	// };

	// friend class ItemsControl;

	// TODO Uno: C++ public/protected/private IFACEMETHOD declarations (First, GetAt, get_Size, GetView, IndexOf,
	// SetAt, InsertAt, RemoveAt, Append, Clear, the constructor, destructor and QueryInterfaceImpl, Init,
	// NotifyCollectionReady, UpdateItemsSourceList, ItemsSourceActive, DisconnectVisualChildrenRecursive,
	// RaiseVectorChanged, CheckReentrancy, OnCollectionChanged) are declarations only; C# has no header
	// declarations, the bodies are in ItemCollection.partial.mux.cs.

	// weak reference to the ItemsControl
	private WeakReference<ItemsControl> m_wrOwner;
	private bool m_bInItemChanging;
	private bool m_bBusy;
	private IEnumerable m_tpItemsSource; // TrackerPtr<wfc::IIterable<IInspectable*>>
	private IList<object> m_tpItemsView; // TrackerPtr<wfc::IVector<IInspectable*>>
	private IObservableVector<object> m_tpItemsObservableVector; // TrackerPtr<wfc::IObservableVector<IInspectable*>>

	// ctl::EventPtr<VectorChangedEventCallback>
	private readonly SerialDisposable m_epVectorChangedHandler = new();

#if HAS_UNO
	// TODO Uno specific: the generated base class (ItemCollectionGenerated) exposes the VectorChanged event source
	// (GetVectorChangedEventSource). Uno has no generated base, so the events live here.
	public event VectorChangedEventHandler<object> VectorChanged;

	// The untyped IObservableVector, still implemented by ItemCollection for sources that only expose that.
	private event VectorChangedEventHandler _untypedVectorChanged;
#endif
}
