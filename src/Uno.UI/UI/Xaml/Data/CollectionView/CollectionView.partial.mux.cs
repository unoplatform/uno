// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT License. See LICENSE in the project root for license information.
// MUX Reference CollectionView_Partial.cpp, commit 502893e0a

#nullable enable

using System;
using System.ComponentModel;
using System.Diagnostics;
using Windows.Foundation;
using Windows.Foundation.Collections;

namespace Microsoft.UI.Xaml.Data;

partial class CollectionView
{
	private protected CollectionView()
	{
		m_currentPosition = 0;
		m_isCurrentAfterLast = false;
		m_isCurrentBeforeFirst = false;
	}

	// TODO Uno: NOT PORTED - ICustomPropertyProvider (lines 24-218 of CollectionView_Partial.cpp). Bindings read the CLR properties.

	// ICollectionView
	public object? CurrentItem => m_tpCurrentItem;

	public int CurrentPosition => m_currentPosition;

	public bool IsCurrentAfterLast => m_isCurrentAfterLast;

	public bool IsCurrentBeforeFirst => m_isCurrentBeforeFirst;

	public bool MoveCurrentTo(object? pItem)
	{
		if (OkToChangeCurrent())
		{
			var index = IndexOf(pItem);
			if (index < 0)
			{
				// If the value is not found then we go to
				// the position before the first
				// With nothing being the current item
				SetCurrentIndexAt(-1);
				return false;
			}
			else
			{
				return SetCurrentIndexAt(index);
			}
		}
		else
		{
			return false;
		}
	}

	public bool MoveCurrentToPosition(int index)
	{
		if (OkToChangeCurrent())
		{
			return SetCurrentIndexAt(index);
		}
		else
		{
			return false;
		}
	}

	public bool MoveCurrentToFirst()
	{
		if (OkToChangeCurrent())
		{
			return SetCurrentIndexAt(0);
		}
		else
		{
			return false;
		}
	}

	public bool MoveCurrentToLast()
	{
		if (OkToChangeCurrent())
		{
			var count = Count;

			return SetCurrentIndexAt(count - 1);
		}
		else
		{
			return false;
		}
	}

	public bool MoveCurrentToNext()
	{
		if (OkToChangeCurrent())
		{
			return SetCurrentIndexAt(m_currentPosition + 1);
		}
		else
		{
			return false;
		}
	}

	public bool MoveCurrentToPrevious()
	{
		if (OkToChangeCurrent())
		{
			return SetCurrentIndexAt(m_currentPosition - 1);
		}
		else
		{
			return false;
		}
	}

	// Default implemenation for grouping
	// No grouping data
	public virtual IObservableVector<object?>? CollectionGroups => null;

	// Default implementations for the virtualization methods
	// No more data
	public virtual bool HasMoreItems => false;

	// No loadm ore items implemented by default
	public virtual IAsyncOperation<LoadMoreItemsResult> LoadMoreItemsAsync(uint count) => throw new NotImplementedException();

	// Private methods
	private bool SetCurrentIndexAt(int newIndex)
	{
		var result = false;
		int iNewCurrentIndex;
		object? spCurrentItem = null;

		var size = Count;

		if (newIndex < 0)
		{
			iNewCurrentIndex = -1;
		}
		else if (newIndex >= size)
		{
			iNewCurrentIndex = size;
		}
		else
		{
			iNewCurrentIndex = newIndex;
			result = true;
		}

		if (m_currentPosition != iNewCurrentIndex)
		{
			m_currentPosition = iNewCurrentIndex;
			RaisePropertyChanged(nameof(CurrentPosition));
		}

		// If we have a valid index then
		// acquire the new current item
		if (result)
		{
			spCurrentItem = this[newIndex];
		}

		// Update the current item, if we didn't acquire the
		// current item, because the index was invalid
		// then this will just set it to null
		if (!ReferenceEquals(m_tpCurrentItem, spCurrentItem))
		{
			m_tpCurrentItem = spCurrentItem;
			RaisePropertyChanged(nameof(CurrentItem));
		}

		// Update the IsCurrentAfterLast and IsCurrentBeforeFirst properties
		// accoringly
		var newIsCurrentAfterLast = iNewCurrentIndex >= size;
		if (m_isCurrentAfterLast != newIsCurrentAfterLast)
		{
			m_isCurrentAfterLast = newIsCurrentAfterLast;
			RaisePropertyChanged(nameof(IsCurrentAfterLast));
		}
		var newIsCurrentBeforeFirst = iNewCurrentIndex < 0;
		if (m_isCurrentBeforeFirst != newIsCurrentBeforeFirst)
		{
			m_isCurrentBeforeFirst = newIsCurrentBeforeFirst;
			RaisePropertyChanged(nameof(IsCurrentBeforeFirst));
		}

		RaiseCurrentChanged();

		return result;
	}

	private void RaiseVectorChanged(IVectorChangedEventArgs pArgs) => VectorChanged?.Invoke(this, pArgs);

	private protected void ProcessCollectionChange(IVectorChangedEventArgs pArgs)
	{
		var fCurrentChanged = false;
		var fCurrentDeleted = false;

		var change = pArgs.CollectionChange;
		RaiseVectorChanged(pArgs);

		var iCurrentIndex = m_currentPosition;

		switch (change)
		{
			case CollectionChange.ItemInserted:
				{
					var iIndex = (int)pArgs.Index;

					if (iIndex <= iCurrentIndex)
					{
						// An item was insterted before the current item
						// we need to update the current index accordingly
						iCurrentIndex++;
						m_currentPosition = iCurrentIndex;
						RaisePropertyChanged(nameof(CurrentPosition));
					}
				}
				break;

			case CollectionChange.ItemRemoved:
				{
					var iIndex = (int)pArgs.Index;

					if (iIndex < iCurrentIndex)
					{
						// An item was removed before the current item
						// we need to update the current index accordingly
						iCurrentIndex--;
						Debug.Assert(iCurrentIndex >= 0);
						m_currentPosition = iCurrentIndex;
						RaisePropertyChanged(nameof(CurrentPosition));
					}
					else if (iIndex == iCurrentIndex)
					{
						fCurrentChanged = true;
						fCurrentDeleted = true;
					}
				}
				break;

			case CollectionChange.ItemChanged:
				{
					var iIndex = (int)pArgs.Index;

					if (iIndex == iCurrentIndex)
					{
						fCurrentChanged = true;
					}
				}
				break;

			case CollectionChange.Reset:
				if (iCurrentIndex > -1)
				{
					// we had a current item before, we should have one now
					fCurrentChanged = true;
				}
				break;

			default:
				Debug.Assert(false);
				break;
		}

		// We detected that the current item is no longer
		// valid, we will look for a new one
		if (fCurrentChanged)
		{
			// Notify of the fact that the current item is changing
			// but don't allow cancellation
			RaiseCurrentChanging();

			var spCurrentItem = CurrentItem;

			// We need to determine the new index based on the old
			// current item
			if (spCurrentItem is not null)
			{
				int nNewCurrentIndex;

				// In case the current item is deleted we need to maintain
				// the currency as is, or move to the last item
				if (fCurrentDeleted)
				{
					var nNewSize = Count;
					if (iCurrentIndex >= nNewSize)
					{
						nNewCurrentIndex = nNewSize - 1;
					}
					else
					{
						nNewCurrentIndex = iCurrentIndex;
					}

					SetCurrentIndexAt(nNewCurrentIndex);
				}
				else
				{
					nNewCurrentIndex = IndexOf(spCurrentItem);
					if (nNewCurrentIndex >= 0)
					{
						// We found the old current item in the new collection
						// thus adjust the index
						SetCurrentIndexAt(nNewCurrentIndex);
					}
					else
					{
						// We couldn't find the current item in the new collection
						// move to the first index
						SetCurrentIndexAt(0);
					}
				}
			}
			else
			{
				// No exising current item means that we will move
				// the current item to the first item
				SetCurrentIndexAt(0);
			}
		}
	}

	private protected void RaisePropertyChanged(string name) => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));

	private void RaiseCurrentChanged() => CurrentChanged?.Invoke(this, null);

	private void RaiseCurrentChanging(CurrentChangingEventArgs pArgs) => CurrentChanging?.Invoke(this, pArgs);

	private void RaiseCurrentChanging() => RaiseCurrentChanging(new CurrentChangingEventArgs(isCancelable: false));

	private bool OkToChangeCurrent()
	{
		var pEventArgs = new CurrentChangingEventArgs(isCancelable: true);

		RaiseCurrentChanging(pEventArgs);

		return !pEventArgs.Cancel;
	}
}
