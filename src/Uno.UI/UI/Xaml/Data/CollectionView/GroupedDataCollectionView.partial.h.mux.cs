// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT License. See LICENSE in the project root for license information.
// MUX Reference GroupedDataCollectionView_Partial.h, commit 502893e0a

#nullable enable

using System.Collections.Generic;
using DirectUI;
using Uno.Disposables;
using Windows.Foundation.Collections;

namespace Microsoft.UI.Xaml.Data;

partial class GroupedDataCollectionView
{
	private const int cNumberOfItemsNotCached = -1;
	private int m_nNumberOfItemsInAllGroups;

	private IList<object?> m_tpSource = null!; // set by SetSource
	private IObservableVector<object?>? m_tpObservable;
	private ReadOnlyObservableTrackerCollection<object?> m_tpCollectionGroups = null!; // set by SetSource

	private PropertyPathListener? m_tpListener;

	private readonly SerialDisposable m_epVectorChangedHandler = new();
}
