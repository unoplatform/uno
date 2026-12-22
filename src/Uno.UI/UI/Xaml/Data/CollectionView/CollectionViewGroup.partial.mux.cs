// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT License. See LICENSE in the project root for license information.
// MUX Reference CollectionViewGroup_Partial.cpp, commit 502893e0a

#nullable enable

using System;
using System.Collections;
using System.Collections.Specialized;
using DirectUI;
using Microsoft.UI.Xaml.Interop;
using Uno.Disposables;
using Windows.Foundation.Collections;

namespace Microsoft.UI.Xaml.Data;

partial class CollectionViewGroup
{
	// TODO Uno: the destructor detaches m_epVectorChangedHandler from m_tpObservableItems. The subscription is weak instead (see SetSource).

	public object? Group => m_tpGroup;

	public IObservableVector<object?> GroupItems => m_tpGroupItems;

	// TODO Uno: NOT PORTED - ICustomPropertyProvider (lines 45-133 of CollectionViewGroup_Partial.cpp), except for
	// GetStringRepresentation. Bindings read the CLR properties.
	public override string ToString()
	{
		if (m_tpGroup is not null)
		{
			return FrameworkElement.GetStringFromObject(m_tpGroup);
		}
		else
		{
			return "Microsoft.UI.Xaml.Data.CollectionViewGroup";
		}
	}

	internal void SetSource(object? pSource, object? pItems, GroupedDataCollectionView pOwner)
	{
		// Store the name in the Name DP
		m_tpGroup = pSource;

		// Get the observable vector of items, if there are no items then
		// we will end up with an empty collection
		var spItems = GetObservableVector(pItems, out var fSourceIsObservable);

		// Store the observable collection in the property
		m_tpGroupItems = spItems;

		// TODO: Listen for changes if the source is observable to notify the owner
		if (fSourceIsObservable)
		{
			m_tpObservableItems = spItems;

			// The items must not keep the group alive.
			var weakThis = new WeakReference<CollectionViewGroup>(this);
			void handler(IObservableVector<object?> pSender, IVectorChangedEventArgs pArgs)
			{
				if (weakThis.TryGetTarget(out var pThis))
				{
					pThis.OnItemsVectorChanged(pArgs);
				}
				else
				{
					spItems.VectorChanged -= handler;
				}
			}

			m_tpObservableItems.VectorChanged += handler;
			m_epVectorChangedHandler.Disposable = Disposable.Create(() => spItems.VectorChanged -= handler);

			m_spOwnerRef = new WeakReference<GroupedDataCollectionView>(pOwner);
		}
	}

	internal void ClearOwner() =>
		// Forego the weak reference all together
		m_spOwnerRef = null;

	private static IObservableVector<object?> GetObservableVector(
		object? pSource,
		out bool pfSourceIsObservable)
	{
		// Now try to get an observable vector from the items, if that can't be done then
		// we will manufacture one by reading the items from the source
		var pResult = pSource as IObservableVector<object?>;
		if (pResult is null)
		{
			if (pSource is IList pItemsBindableVector)
			{
				if (pItemsBindableVector is INotifyCollectionChanged pINCC)
				{
					pResult = BindableObservableVectorWrapper.CreateInstance(pItemsBindableVector, pINCC);
				}
				else if (pSource is IBindableObservableVector pBindableObservable)
				{
					pResult = BindableObservableVectorWrapper.CreateInstance(pBindableObservable);
				}
#if HAS_UNO
				else if (pSource is IObservableVector pUntypedObservable)
				{
					pResult = BindableObservableVectorWrapper.CreateInstance(pItemsBindableVector, pUntypedObservable);
				}
#endif
			}
		}

		if (pResult is not null)
		{
			// If the source is observable then remember that
			pfSourceIsObservable = true;
		}
		else
		{
			// The source is not observable, we need to create an observable vector anyway but remember so
			// so we don't listen for changes that will never happen
			ReadOnlyObservableTrackerCollection<object?> pReadOnlyObservable = new();
			pReadOnlyObservable.InitializeFromIterable(pSource);

			pResult = pReadOnlyObservable;

			pfSourceIsObservable = false;
		}

		// Return the new vector
		return pResult;
	}

	private void OnItemsVectorChanged(IVectorChangedEventArgs pArgs)
	{
		// If we can't notify the owner then we're done
		if (m_spOwnerRef is null || !m_spOwnerRef.TryGetTarget(out var spOwner))
		{
			return;
		}

		// Notify the owner
		spOwner.OnGroupItemsChanged(this, pArgs);
	}
}
