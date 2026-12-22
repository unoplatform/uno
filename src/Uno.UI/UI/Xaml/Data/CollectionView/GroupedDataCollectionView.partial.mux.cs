// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT License. See LICENSE in the project root for license information.
// MUX Reference GroupedDataCollectionView_Partial.cpp, commit 502893e0a

#nullable enable

using System;
using System.Collections.Generic;
using System.Diagnostics;
using DirectUI;
using Uno.Disposables;
using Windows.Foundation.Collections;

namespace Microsoft.UI.Xaml.Data;

partial class GroupedDataCollectionView
{
	private GroupedDataCollectionView()
	{
		m_nNumberOfItemsInAllGroups = cNumberOfItemsNotCached;
	}

	// TODO Uno: the destructor detaches m_epVectorChangedHandler from m_tpObservable. The subscription is weak instead (see SetSource).

	private protected override object? GetAt(int index)
	{
		var nGroupBaseIndex = 0;

		var nGroups = m_tpCollectionGroups.Count;

		for (var i = 0; i < nGroups; i++)
		{
			var pGroup = GetGroupAt(i);
			var nGroupSize = GetGroupSize(pGroup);

			// The index is in this group, retrieve the
			// the item from it and return it
			if (index < (nGroupBaseIndex + nGroupSize))
			{
				return GetGroupItem(pGroup, index - nGroupBaseIndex);
			}

			// The index is not in this group, update the base index and
			// move on to the next group
			nGroupBaseIndex += nGroupSize;
		}

		return null;
	}

	public override int Count
	{
		get
		{
			if (m_nNumberOfItemsInAllGroups == cNumberOfItemsNotCached)
			{
				m_nNumberOfItemsInAllGroups = CalculateCount();
			}

			return m_nNumberOfItemsInAllGroups;
		}
	}

	public override int IndexOf(object? value)
	{
		var nCurrentIndex = 0;

		var nGroups = m_tpCollectionGroups.Count;

		for (var i = 0; i < nGroups; i++)
		{
			var pGroup = GetGroupAt(i);
			var pItems = GetGroupItems(pGroup);

			var nGroupSize = pItems.Count;
			var index = pItems.IndexOf(value);

			// If we found the value in the current group we need to
			// offset the index by the current cumulative index
			if (index >= 0)
			{
				return index + nCurrentIndex;
			}

			// Advance to the next group
			nCurrentIndex += nGroupSize;
		}

		return -1;
	}

	// IIterable<IInspectable *>
	public override IEnumerator<object?> GetEnumerator()
	{
		// WinUI's TrackerIterator calls GetAt for each index, which looks the group up again every time.
		for (var i = 0; i < m_tpCollectionGroups.Count; i++)
		{
			var pItems = GetGroupItems(GetGroupAt(i));
			for (var j = 0; j < pItems.Count; j++)
			{
				yield return pItems[j];
			}
		}
	}

	// And finally return the groups
	public override IObservableVector<object?>? CollectionGroups => m_tpCollectionGroups;

	// IPropertyPathListenerHost
	string IPropertyPathListenerHost.GetTraceString() =>
		// TODO: Return a good trace string for the CollectionView
		string.Empty;

	void IPropertyPathListenerHost.SourceChanged()
	{
		// This should never happen
		Debug.Assert(false);
		throw new InvalidOperationException();
	}

	internal void OnGroupItemsChanged(
		ICollectionViewGroup pGroup,
		IVectorChangedEventArgs pArgs)
	{
		var nGroupIndex = m_tpCollectionGroups.IndexOf(pGroup);
		if (nGroupIndex < 0)
		{
			throw new InvalidOperationException("The group is not part of this view.");
		}

		var nGroupBaseIndex = GetBaseIndexOfGroup(nGroupIndex);

		var change = pArgs.CollectionChange;

		switch (change)
		{
			case CollectionChange.ItemInserted:
				NotifyOfItemChange(nGroupBaseIndex + (int)pArgs.Index, change);
				break;

			case CollectionChange.ItemRemoved:
				NotifyOfItemChange(nGroupBaseIndex + (int)pArgs.Index, change);
				break;

			case CollectionChange.ItemChanged:
				NotifyOfItemChange(nGroupBaseIndex + (int)pArgs.Index, change);
				break;

			case CollectionChange.Reset:
				NotifyOfItemChange(nGroupIndex, change);
				break;
		}
	}

	// Note: This implementation assumes that there's no virtualization of groups only of items
	// and thus we can always get a full vector of all of the groups
	private void SetSource(
		IList<object?> pSource,
		PropertyPath? pItemsPath)
	{
		m_tpSource = pSource;

		m_tpObservable = pSource as IObservableVector<object?>;

		CreatePropertyPathListener(pItemsPath);

		m_tpCollectionGroups = new ReadOnlyObservableTrackerCollection<object?>();
		RaisePropertyChanged(nameof(CollectionGroups));

		CalculateGroups();

		if (m_tpObservable is { } observable)
		{
			// The source must not keep the view alive.
			var weakThis = new WeakReference<GroupedDataCollectionView>(this);
			void handler(IObservableVector<object?> pSender, IVectorChangedEventArgs pArgs)
			{
				if (weakThis.TryGetTarget(out var pegThis))
				{
					pegThis.OnGroupsChange(pArgs);
				}
				else
				{
					observable.VectorChanged -= handler;
				}
			}

			observable.VectorChanged += handler;
			m_epVectorChangedHandler.Disposable = Disposable.Create(() => observable.VectorChanged -= handler);
		}
	}

	private void CreatePropertyPathListener(PropertyPath? pItemsPath)
	{
		// If there's no items path then we short cut, this will also mean
		// that the group object is also the source of the items, i.e. it is iterable
		if (pItemsPath is null)
		{
			return;
		}

		var szPath = pItemsPath.Path;

		// TODO: Can we percolate the fact that we're called from the parser so we
		// can resolve fully qualified DPs as well?
		PropertyPathParser parser = new();
		parser.SetSource(szPath, null);

		PropertyPathListener spListener = new();
		spListener.Initialize(this, parser, fListenToChanges: false, fUseWeakReferenceForSource: false);
		m_tpListener = spListener;
	}

	private void CalculateGroups()
	{
		var pGroups = m_tpCollectionGroups;

		ClearGroupsOwner();
		pGroups.InternalClear();

		var nSize = m_tpSource.Count;

		for (var i = 0; i < nSize; i++)
		{
			var pGroup = m_tpSource[i];
			var pCVG = CalculateCollectionViewGroup(pGroup);

			pGroups.InternalAppend(pCVG);
		}
	}

	private CollectionViewGroup CalculateCollectionViewGroup(object? pGroup)
	{
		try
		{
			CollectionViewGroup spCVG = new();
			object? spItems = null;

			// If we have a listener then use it to get to the items object
			// otherwise the object itself is the source of the items
			if (m_tpListener is not null)
			{
				m_tpListener.SetSource(pGroup);
				if (m_tpListener.FullPathExists())
				{
					spItems = m_tpListener.GetValue();
				}
			}
			else
			{
				spItems = pGroup;
			}

			// Initialize the group
			spCVG.SetSource(pGroup, spItems, this);

			// And return the newly created group to the caller
			return spCVG;
		}
		finally
		{
			// Always clean up the listener so we don't keep a hidden reference to the
			// group object
			m_tpListener?.SetSource(null);
		}
	}

	private int CalculateCount()
	{
		// Long path sum the count of each group
		var count = 0;

		var nGroups = m_tpCollectionGroups.Count;

		for (var i = 0; i < nGroups; i++)
		{
			count += GetGroupSize(GetGroupAt(i));
		}

		return count;
	}

	internal static ICollectionView CreateInstance(
		IList<object?> pSource,
		PropertyPath? pItemsPath)
	{
		GroupedDataCollectionView spCV = new();
		spCV.SetSource(pSource, pItemsPath);

		return spCV;
	}

	private void OnGroupsChange(IVectorChangedEventArgs pArgs)
	{
		var pGroups = m_tpCollectionGroups;

		var change = pArgs.CollectionChange;

		// TODO: Update the items collection as needed
		// This should also take care of updating the base class

		switch (change)
		{
			case CollectionChange.ItemInserted:
				{
					// A new group has appeared, we calculate a new ICVG and add it
					// to the collection
					var changeIndex = (int)pArgs.Index;
					var pGroup = m_tpSource[changeIndex];
					var pCVG = CalculateCollectionViewGroup(pGroup);
					pGroups.InternalInsertAt(changeIndex, pCVG);
					NotifyOfGroupChange(changeIndex, change, pCVG);
				}
				break;

			case CollectionChange.ItemRemoved:
				{
					// A group has been deleted, remove it from the group collection
					var changeIndex = (int)pArgs.Index;
					var pCVG = GetGroupAt(changeIndex);
					NotifyOfGroupChange(changeIndex, change, pCVG);
					pGroups.InternalRemoveAt(changeIndex);
					pCVG.ClearOwner();
				}
				break;

			case CollectionChange.ItemChanged:
				{
					// A group has been changed, this will be notified as a
					// removal of the group and an insertion of the group
					var changeIndex = (int)pArgs.Index;
					var pOldCVG = GetGroupAt(changeIndex);
					NotifyOfGroupChange(changeIndex, CollectionChange.ItemRemoved, pOldCVG);
					pOldCVG.ClearOwner();

					var pGroup = m_tpSource[changeIndex];
					var pCVG = CalculateCollectionViewGroup(pGroup);
					pGroups.InternalSetAt(changeIndex, pCVG);
					NotifyOfGroupChange(changeIndex, CollectionChange.ItemInserted, pCVG);
				}
				break;

			case CollectionChange.Reset:
				// The group collections has totally changed, recalculate the entire set of groups
				CalculateGroups();
				NotifyOfGroupChange(0, change);
				break;
		}
	}

	private void NotifyOfItemChange(
		int nIndex,
		CollectionChange change)
	{
		switch (change)
		{
			case CollectionChange.ItemInserted:
#if HAS_UNO // TODO Uno: WinUI wraps the uncached marker around and then reports a wrong size until the next reset.
				if (m_nNumberOfItemsInAllGroups != cNumberOfItemsNotCached)
#endif
				{
					m_nNumberOfItemsInAllGroups++;
				}
				break;
			case CollectionChange.ItemRemoved:
#if HAS_UNO // TODO Uno: see above
				if (m_nNumberOfItemsInAllGroups != cNumberOfItemsNotCached)
#endif
				{
					m_nNumberOfItemsInAllGroups--;
				}
				break;
			case CollectionChange.Reset:
				m_nNumberOfItemsInAllGroups = cNumberOfItemsNotCached;    // need to do a slow calc next time we request it
				break;
		}

		ProcessCollectionChange(new VectorChangedEventArgs(change, (uint)nIndex));
	}

	private void NotifyOfGroupChange(
		int nIndex,
		CollectionChange change,
		CollectionViewGroup? pCVG = null)
	{
		var nGroupSize = 0;
		var nGroupBaseIndex = 0;
		var changeToReport = CollectionChange.Reset;

		switch (change)
		{
			case CollectionChange.ItemInserted:
				nGroupSize = GetGroupSize(pCVG!);
				nGroupBaseIndex = GetBaseIndexOfGroup(nIndex);
				changeToReport = change;
				break;

			case CollectionChange.ItemRemoved:
				nGroupSize = GetGroupSize(pCVG!);
				nGroupBaseIndex = GetBaseIndexOfGroup(nIndex);
				changeToReport = change;
				break;

			case CollectionChange.ItemChanged:
				// This should never be reported
				Debug.Assert(false);
				return;

			case CollectionChange.Reset:
				NotifyOfItemChange(0, change);
				return;
		}

		// Simulate the change for each individual item in the flattened list
		for (var i = nGroupSize - 1; i >= 0; i--)
		{
			NotifyOfItemChange(nGroupBaseIndex + i, changeToReport);
		}
	}

	private int GetBaseIndexOfGroup(int nGroupIndex)
	{
		var nCurrentIndex = 0;

		if (nGroupIndex >= m_tpCollectionGroups.Count)
		{
			throw new InvalidOperationException();
		}

		for (var i = 0; i < nGroupIndex; i++)
		{
			// Advance to the next group
			nCurrentIndex += GetGroupSize(GetGroupAt(i));
		}

		return nCurrentIndex;
	}

	private static IList<object?> GetGroupItems(CollectionViewGroup pGroup) => pGroup.GroupItems;

	private static object? GetGroupItem(CollectionViewGroup pGroup, int nIndex) => GetGroupItems(pGroup)[nIndex];

	private CollectionViewGroup GetGroupAt(int nIndex) => (CollectionViewGroup)m_tpCollectionGroups[nIndex]!;

	private static int GetGroupSize(CollectionViewGroup pGroup) => GetGroupItems(pGroup).Count;

	private void ClearGroupsOwner()
	{
		var nGroups = m_tpCollectionGroups.Count;

		for (var i = 0; i < nGroups; i++)
		{
			GetGroupAt(i).ClearOwner();
		}
	}
}
