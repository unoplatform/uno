// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT License. See LICENSE in the project root for license information.
// MUX Reference VectorCollectionView_Partial.cpp, commit 502893e0a

#nullable enable

using System;
using System.Collections.Generic;
using Uno.Disposables;
using Windows.Foundation;
using Windows.Foundation.Collections;

namespace Microsoft.UI.Xaml.Data;

partial class VectorCollectionView
{
	private protected VectorCollectionView()
	{
	}

	// TODO Uno: the destructor detaches m_epVectorChangedHandler from m_tpSource. The subscription is weak instead (see SetSource).

	// IVector<IInspectable *>
	public override object? this[int index]
	{
		get => m_tpSource[index];
		set => m_tpSource[index] = value;
	}

	public override int Count => m_tpSource.Count;

	public override int IndexOf(object? value) => m_tpSource.IndexOf(value);

	public override void Insert(int index, object? item) => m_tpSource.Insert(index, item);

	public override void RemoveAt(int index) => m_tpSource.RemoveAt(index);

	public override void Add(object? item) => m_tpSource.Add(item);

	public override void Clear() => m_tpSource.Clear();

	// IIterable<IInspectable *>
	public override IEnumerator<object?> GetEnumerator() => m_tpSource.GetEnumerator();

	// ISupportIncrementalLoading portion of ICollectionView
	public override bool HasMoreItems => m_tpSupportIncrementalLoading?.HasMoreItems ?? false;

	public override IAsyncOperation<LoadMoreItemsResult> LoadMoreItemsAsync(uint count)
	{
		// If we don't have incremental loading capabilities then
		// this method is not implemented
		if (m_tpSupportIncrementalLoading is null)
		{
			throw new NotImplementedException();
		}

		return m_tpSupportIncrementalLoading.LoadMoreItemsAsync(count);
	}

	private void OnSourceVectorChanged(IVectorChangedEventArgs pArgs) => ProcessCollectionChange(pArgs);

	private protected void SetSource(IList<object?> pSource)
	{
		m_tpSource = pSource;

		// Capture the virtualization interface
		m_tpSupportIncrementalLoading = m_tpSource as ISupportIncrementalLoading;

		// Capture the observable interface.
		//
		// A source that implements IBindableObservableVector, but not IObservableVector<IInspectable *>
		// will be wrapped in a BindableObservableVectorWrapper.
		if (m_tpSource is IObservableVector<object?> spObservable)
		{
			// The source must not keep the view alive.
			var weakThis = new WeakReference<VectorCollectionView>(this);
			void handler(IObservableVector<object?> pSender, IVectorChangedEventArgs pArgs)
			{
				if (weakThis.TryGetTarget(out var pegThis))
				{
					pegThis.OnSourceVectorChanged(pArgs);
				}
				else
				{
					spObservable.VectorChanged -= handler;
				}
			}

			spObservable.VectorChanged += handler;
			m_epVectorChangedHandler.Disposable = Disposable.Create(() => spObservable.VectorChanged -= handler);
		}
	}

	// Factory static method
	internal static ICollectionView CreateInstance(IList<object?> pSource)
	{
		VectorCollectionView spCV = new();
		spCV.SetSource(pSource);

		return spCV;
	}
}
