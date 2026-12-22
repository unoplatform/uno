// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT License. See LICENSE in the project root for license information.
// MUX Reference CollectionViewManager.cpp, commit 502893e0a

#nullable enable

using System;
using System.Collections;
using System.Collections.Generic;
using System.Collections.Specialized;
using DirectUI;
using Microsoft.UI.Xaml.Interop;
using Windows.Foundation.Collections;

namespace Microsoft.UI.Xaml.Data;

internal static class CollectionViewManager
{
	internal static ICollectionView GetViewRecord(
		object pSource,
		CollectionViewSource pCVS)
	{
		// First thing to try is to see if the source is a collection view factory
		// in which case we need to call it and defer all of the smarts about grouping
		// to it. If not then we will try to create a suitable collection view.
#pragma warning disable Uno0001 // ICollectionViewFactory is only implemented by apps
		if (pSource is ICollectionViewFactory pCVF)
		{
			return pCVF.CreateView();
		}
#pragma warning restore Uno0001

		if (pCVS.IsSourceGrouped)
		{
			return CreateGroupedView(pSource, pCVS.ItemsPath);
		}
		else
		{
			return CreateNewView(pSource);
		}
	}

	private static ICollectionView CreateNewView(object pSource)
	{
		// First try Vector and VectorView
		// Vector interfaces IVector<IInspectable *> and IBindableVector
		if (pSource is IList<object?>)
		{
			return VectorCollectionView.CreateInstance(GetVectorFromSource(pSource));
		}
		else if (pSource is IList)
		{
			return VectorCollectionView.CreateInstance(GetVectorFromSource(pSource));
		}
		// Vector view interfaces IVectorView<IInspectable *> and IBindableVectorView
		else if (pSource is IReadOnlyList<object?> pVectorView)
		{
			return VectorViewCollectionView.CreateInstance(pVectorView);
		}
		// Second try IIterable interfaces, first the generic one then the non-generic one
		else if (pSource is IEnumerable pIterable)
		{
			return IterableCollectionView.CreateInstance(pIterable);
		}

		// We do not know how to create a view for this object
		throw new ArgumentException("A collection view can't be created for this source.", nameof(pSource));
	}

	private static ICollectionView CreateGroupedView(
		object pSource,
		PropertyPath? pItemsPath)
		=> GroupedDataCollectionView.CreateInstance(GetVectorFromSource(pSource), pItemsPath);

	internal static IList<object?> GetVectorFromSource(object? source)
	{
		// Try to convert the source to a vector we can understand in the following order:
		//  IObservableVector<IInspectable *>
		//  IBindableVector
		//      try INCC and create BindableObservableVectorWrapper
		//      try IBindableObservableVector and create BindableObservableVectorWrapper
		//      reintepret_cast to wfc::IVector<IInspectable*>* since it is binary compatible with IBindableVector
		//  IVector<IInspectable*>
		//  IIterable<IInspectable*>
		//  IBindableIterable

		if (source is IObservableVector<object?> observableResult)
		{
			return observableResult;
		}
		else if (source is IList bindableVector)
		{
			if (source is INotifyCollectionChanged incc)
			{
				return BindableObservableVectorWrapper.CreateInstance(bindableVector, incc);
			}
			else if (source is IBindableObservableVector bindableObservable)
			{
				return BindableObservableVectorWrapper.CreateInstance(bindableObservable);
			}
#if HAS_UNO
			else if (source is IObservableVector untypedObservable)
			{
				return BindableObservableVectorWrapper.CreateInstance(bindableVector, untypedObservable);
			}
#endif
			else
			{
				// IList is not binary compatible with IList<object>, so it's wrapped unless it is one already.
				return source as IList<object?> ?? BindableVectorWrapper.CreateInstance(bindableVector);
			}
		}
		else if (source is IList<object?> regularVector)
		{
			return regularVector;
		}
		else
		{
			ReadOnlyTrackerCollection<object?> readOnlyCollection = new();
			readOnlyCollection.InitializeFromIterable(source);
			return readOnlyCollection;
		}
	}
}
