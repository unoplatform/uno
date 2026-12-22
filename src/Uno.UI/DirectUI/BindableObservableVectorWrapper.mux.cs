// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT License. See LICENSE in the project root for license information.
// MUX Reference BindableObservableVectorWrapper.h, BindableObservableVectorWrapper.cpp, commit 502893e0a

#nullable enable

using System;
using System.Collections;
using System.Collections.Specialized;
using Microsoft.UI.Xaml.Data;
using Microsoft.UI.Xaml.Interop;
using Uno.Disposables;
using Windows.Foundation;
using Windows.Foundation.Collections;

namespace DirectUI;

//  Abstract:
//
//      Implements a wrapper arround an IBindableVector that also
//      implements INCC
internal sealed class BindableObservableVectorWrapper : BindableVectorWrapper, IObservableVector<object?>, ISupportIncrementalLoading
{
	public event VectorChangedEventHandler<object?>? VectorChanged;

	// Stands in for m_epCollectionChangedHandler and m_epBindableVectorChangedHandler, only one of them is ever attached.
	private readonly SerialDisposable m_epChangedHandler = new();

	// Virtualization interfaces
	private ISupportIncrementalLoading? m_tpSupportIncrementalLoading;

	private BindableObservableVectorWrapper()
	{
	}

	// TODO Uno: the destructor detaches the change handler from the source. The subscriptions are weak instead.

	// ISupportIncrementalLoading
	public bool HasMoreItems => m_tpSupportIncrementalLoading?.HasMoreItems ?? false;

	public IAsyncOperation<LoadMoreItemsResult> LoadMoreItemsAsync(uint count)
	{
		if (m_tpSupportIncrementalLoading is not null)
		{
			return m_tpSupportIncrementalLoading.LoadMoreItemsAsync(count);
		}
		else
		{
			// We're not doing incremental loading if the source does not support it
			throw new NotImplementedException();
		}
	}

	private void SetINCC(INotifyCollectionChanged pINCC)
	{
		// The source must not keep the wrapper alive.
		var weakThis = new WeakReference<BindableObservableVectorWrapper>(this);
		void handler(object? sender, NotifyCollectionChangedEventArgs args)
		{
			if (weakThis.TryGetTarget(out var pThis))
			{
				pThis.ProcessCollectionChange(args);
			}
			else
			{
				pINCC.CollectionChanged -= handler;
			}
		}

		pINCC.CollectionChanged += handler;
		m_epChangedHandler.Disposable = Disposable.Create(() => pINCC.CollectionChanged -= handler);
	}

	private void SetObservableVector(IBindableObservableVector pObservableVector)
	{
#pragma warning disable Uno0001 // IBindableObservableVector is only implemented by apps
		var weakThis = new WeakReference<BindableObservableVectorWrapper>(this);
		void handler(IBindableObservableVector pSender, object pArgs)
		{
			if (weakThis.TryGetTarget(out var pThis))
			{
				pThis.ProcessVectorChange(pArgs);
			}
			else
			{
				pObservableVector.VectorChanged -= handler;
			}
		}

		pObservableVector.VectorChanged += handler;
		m_epChangedHandler.Disposable = Disposable.Create(() => pObservableVector.VectorChanged -= handler);
#pragma warning restore Uno0001
	}

#if HAS_UNO
	// TODO Uno specific: a vector of anything but object (e.g. UIElementCollection) only exposes the untyped IObservableVector.
	private void SetObservableVector(IObservableVector pObservableVector)
	{
		var weakThis = new WeakReference<BindableObservableVectorWrapper>(this);
		void handler(object pSender, IVectorChangedEventArgs pArgs)
		{
			if (weakThis.TryGetTarget(out var pThis))
			{
				pThis.ProcessVectorChange(pArgs);
			}
			else
			{
				pObservableVector.UntypedVectorChanged -= handler;
			}
		}

		pObservableVector.UntypedVectorChanged += handler;
		m_epChangedHandler.Disposable = Disposable.Create(() => pObservableVector.UntypedVectorChanged -= handler);
	}
#endif

	private void SetVirtualizingInterface(object pSource) => m_tpSupportIncrementalLoading = pSource as ISupportIncrementalLoading;

	private void ProcessCollectionChange(NotifyCollectionChangedEventArgs pArgs)
	{
#if HAS_UNO
		// TODO Uno specific: WinUI only reads the first item of a change that covers several, which leaves its views
		// out of sync. Uno supports such changes (#1362), so they are raised as one change per item.
		if (TryProcessMultipleItemsChange(pArgs))
		{
			return;
		}
#endif

		switch (pArgs.Action)
		{
			case NotifyCollectionChangedAction.Add:
				RaiseVectorChanged(pArgs, CollectionChange.ItemInserted, pArgs.NewStartingIndex);
				break;

			case NotifyCollectionChangedAction.Remove:
				RaiseVectorChanged(pArgs, CollectionChange.ItemRemoved, pArgs.OldStartingIndex);
				break;

			case NotifyCollectionChangedAction.Replace:
				RaiseVectorChanged(pArgs, CollectionChange.ItemChanged, pArgs.NewStartingIndex);
				break;

			// TODO: Map Move to a remove and add
			case NotifyCollectionChangedAction.Move:
			case NotifyCollectionChangedAction.Reset:
				RaiseVectorChanged(CollectionChange.Reset, 0);
				break;
		}
	}

#if HAS_UNO
	private bool TryProcessMultipleItemsChange(NotifyCollectionChangedEventArgs pArgs)
	{
		switch (pArgs.Action)
		{
			case NotifyCollectionChangedAction.Add when pArgs.NewItems is { Count: > 1 } newItems && pArgs.NewStartingIndex >= 0:
				for (var i = 0; i < newItems.Count; i++)
				{
					RaiseVectorChanged(CollectionChange.ItemInserted, pArgs.NewStartingIndex + i);
				}
				return true;

			case NotifyCollectionChangedAction.Remove when pArgs.OldItems is { Count: > 1 } oldItems && pArgs.OldStartingIndex >= 0:
				for (var i = 0; i < oldItems.Count; i++)
				{
					RaiseVectorChanged(CollectionChange.ItemRemoved, pArgs.OldStartingIndex);
				}
				return true;

			case NotifyCollectionChangedAction.Replace when pArgs.NewItems is { Count: > 1 } replacedItems && pArgs.NewStartingIndex >= 0:
				for (var i = 0; i < replacedItems.Count; i++)
				{
					RaiseVectorChanged(CollectionChange.ItemChanged, pArgs.NewStartingIndex + i);
				}
				return true;

			default:
				return false;
		}
	}
#endif

	private void ProcessVectorChange(object pArgs) => RaiseVectorChanged((IVectorChangedEventArgs)pArgs);

	private void RaiseVectorChanged(CollectionChange action, int index) => RaiseVectorChanged(new VectorChangedEventArgs(action, (uint)index));

	// Uno specific: the args carry the original change, so that automation peers know which items left.
	private void RaiseVectorChanged(NotifyCollectionChangedEventArgs pArgs, CollectionChange action, int index) =>
		RaiseVectorChanged(new VectorChangedEventArgs(pArgs, action, (uint)index));

	private void RaiseVectorChanged(IVectorChangedEventArgs pArgs) => VectorChanged?.Invoke(this, pArgs);

	internal static BindableObservableVectorWrapper CreateInstance(IList pVector, INotifyCollectionChanged pINCC)
	{
		BindableObservableVectorWrapper pResult = new();
		pResult.SetVector(pVector);
		pResult.SetINCC(pINCC);
		pResult.SetVirtualizingInterface(pVector);
		return pResult;
	}

	internal static BindableObservableVectorWrapper CreateInstance(IBindableObservableVector pObservableVector)
	{
		BindableObservableVectorWrapper pResult = new();
		pResult.SetVector(pObservableVector);
		pResult.SetObservableVector(pObservableVector);
		pResult.SetVirtualizingInterface(pObservableVector);
		return pResult;
	}

#if HAS_UNO
	internal static BindableObservableVectorWrapper CreateInstance(IList pVector, IObservableVector pObservableVector)
	{
		BindableObservableVectorWrapper pResult = new();
		pResult.SetVector(pVector);
		pResult.SetObservableVector(pObservableVector);
		pResult.SetVirtualizingInterface(pVector);
		return pResult;
	}
#endif
}
