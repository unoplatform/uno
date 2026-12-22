// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT License. See LICENSE in the project root for license information.

// MUX Reference TrackerCollections.h, tag winui3/release/2.5.1, commit ba3a8d59e6d

#nullable enable

using System.Collections;
using System;
using System.Collections.Generic;
using Windows.Foundation;
using Windows.Foundation.Collections;

namespace DirectUI;

// TrackerCollection<T> itself lives in JoltCollections.h.cs. IndexOf and Contains aren't virtual there,
// so this class re-implements IList<T> to make them compare through PropertyValue.
internal class ObservableTrackerCollection<T> : TrackerCollection<T>, IObservableVector<T>, IList<T>
{
	public event VectorChangedEventHandler<T>? VectorChanged;

	// Overrides of the write portion of IVector<T> since that is the
	// part that can cause changes
	public override T this[int index]
	{
		get => base[index];
		set
		{
			if ((uint)index >= (uint)Count)
			{
				throw new ArgumentOutOfRangeException(nameof(index));
			}

			base[index] = value;

			RaiseVectorChanged(CollectionChange.ItemChanged, (uint)index);
		}
	}

	public override void Insert(int index, T item)
	{
		if ((uint)index > (uint)Count)
		{
			throw new ArgumentOutOfRangeException(nameof(index));
		}

		base.Insert(index, item);

		RaiseVectorChanged(CollectionChange.ItemInserted, (uint)index);
	}

	public override void RemoveAt(int index)
	{
		if ((uint)index >= (uint)Count)
		{
			throw new ArgumentOutOfRangeException(nameof(index));
		}

		base.RemoveAt(index);

		RaiseVectorChanged(CollectionChange.ItemRemoved, (uint)index);
	}

	public override void Add(T item)
	{
		base.Add(item);

		RaiseVectorChanged(CollectionChange.ItemInserted, (uint)Count - 1);
	}

	public override void RemoveAtEnd()
	{
		if (Count == 0)
		{
			throw new ArgumentOutOfRangeException();
		}

		RemoveAt(Count - 1);
	}

	public override void Clear()
	{
		base.Clear();

		RaiseVectorChanged(CollectionChange.Reset, 0);
	}

	public new int IndexOf(T item)
	{
		for (var i = 0; i < Count; i++)
		{
			if (PropertyValue.AreEqualImpl(item, base[i]))
			{
				return i;
			}
		}

		return -1;
	}

	public new bool Contains(T item) => IndexOf(item) >= 0;

	public override bool Remove(T item)
	{
		var index = IndexOf(item);
		if (index < 0)
		{
			return false;
		}

		RemoveAt(index);
		return true;
	}

	private void RaiseVectorChanged(CollectionChange action, uint index) =>
		VectorChanged?.Invoke(this, new VectorChangedEventArgs(action, index));
}

internal class ReadOnlyTrackerCollection<T> : TrackerCollection<T>
{
	// Override the "writting" methods to treat this
	// as a read only array
	public override T this[int index]
	{
		get => base[index];
		set => throw new NotImplementedException();
	}

	public override void Insert(int index, T item) => throw new NotImplementedException();

	public override void RemoveAt(int index) => throw new NotImplementedException();

	public override void Add(T item) => throw new NotImplementedException();

	public override bool Remove(T item) => throw new NotImplementedException();

	public override void RemoveAtEnd() => throw new NotImplementedException();

	public override void Clear() => throw new NotImplementedException();

	// Internal methods to modify the collection
	internal void InternalSetAt(int index, T item) => base[index] = item;

	internal void InternalInsertAt(int index, T item) => base.Insert(index, item);

	internal void InternalRemoveAt(int index) => base.RemoveAt(index);

	internal void InternalAppend(T item) => base.Add(item);

	internal void InternalRemoveAtEnd() => base.RemoveAtEnd();

	internal void InternalClear() => base.Clear();
}

internal class ReadOnlyObservableTrackerCollection<T> : ObservableTrackerCollection<T>
{
	// Override the "writting" methods to treat this
	// as a read only array
	public override T this[int index]
	{
		get => base[index];
		set => throw new NotImplementedException();
	}

	public override void Insert(int index, T item) => throw new NotImplementedException();

	public override void RemoveAt(int index) => throw new NotImplementedException();

	public override void Add(T item) => throw new NotImplementedException();

	public override bool Remove(T item) => throw new NotImplementedException();

	public override void RemoveAtEnd() => throw new NotImplementedException();

	public override void Clear() => throw new NotImplementedException();

	// Internal methods to modify the collection
	internal void InternalSetAt(int index, T item) => base[index] = item;

	internal void InternalInsertAt(int index, T item) => base.Insert(index, item);

	internal void InternalRemoveAt(int index) => base.RemoveAt(index);

	internal void InternalAppend(T item) => base.Add(item);

	// ObservableTrackerCollection.RemoveAtEnd would come back through the read-only RemoveAt.
	internal void InternalRemoveAtEnd() => base.RemoveAt(Count - 1);

	internal void InternalClear() => base.Clear();
}

internal static class ReadOnlyTrackerCollectionExtensions
{
	// MUX Reference JoltCollections.h (InitializeReadOnlyCollectionFromIterable)
	internal static void InitializeFromIterable(this ReadOnlyTrackerCollection<object?> pCollection, object? pSource)
	{
		if (pSource is not IEnumerable pItems)
		{
			// The source is not bindable, so nothing to do
			return;
		}

		foreach (var pItem in pItems)
		{
			pCollection.InternalAppend(pItem);
		}
	}

	internal static void InitializeFromIterable(this ReadOnlyObservableTrackerCollection<object?> pCollection, object? pSource)
	{
		if (pSource is not IEnumerable pItems)
		{
			// The source is not bindable, so nothing to do
			return;
		}

		foreach (var pItem in pItems)
		{
			pCollection.InternalAppend(pItem);
		}
	}
}
