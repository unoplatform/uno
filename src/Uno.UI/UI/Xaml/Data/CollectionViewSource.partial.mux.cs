// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT License. See LICENSE in the project root for license information.
// MUX Reference CollectionViewSource_Partial.cpp, commit 502893e0a

#nullable enable

using System;
using System.Collections;

namespace Microsoft.UI.Xaml.Data;

partial class CollectionViewSource
{
	private void OnSourceChanged(object? pNewSource)
	{
		// Validate the source
		if (!IsSourceValid(pNewSource))
		{
			throw new ArgumentException("The source must be null or an IEnumerable that isn't an ICollectionView.", nameof(Source));
		}

		EnsureView(pNewSource);
	}

	private void OnIsSourceGroupedChanged() =>
		// The source doesn't need to be checked again because it was checked
		// whenever it was set
		EnsureView(Source);

	private void OnItemsPathChanged() => EnsureView(Source);

	private void EnsureView(object? pNewSource)
	{
		ICollectionView? pView = null;

		// Only try to create a collection view if we have a source
		// otherwise we will just set the value to NULL
		if (pNewSource is not null)
		{
			pView = CollectionViewManager.GetViewRecord(pNewSource, this);

			// Move the item to the first position on the newly created collection
			// if we have one
			pView.MoveCurrentToFirst();
		}

		// Set the read only property
		View = pView;

		// TODO Uno: CVSViewChangedEventSource is not ported, the property changed callback of View stands in for it.
	}

	private static bool IsSourceValid(object? pSource) =>
		(pSource is null || pSource is IEnumerable) && pSource is not ICollectionView;
}
