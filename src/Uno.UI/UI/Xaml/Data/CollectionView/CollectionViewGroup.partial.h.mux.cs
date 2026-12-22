// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT License. See LICENSE in the project root for license information.
// MUX Reference CollectionViewGroup_Partial.h, commit 502893e0a

#nullable enable

using System;
using Uno.Disposables;
using Windows.Foundation.Collections;

namespace Microsoft.UI.Xaml.Data;

partial class CollectionViewGroup
{
	private WeakReference<GroupedDataCollectionView>? m_spOwnerRef;
	private IObservableVector<object?>? m_tpObservableItems;
	private object? m_tpGroup;
	private IObservableVector<object?> m_tpGroupItems = null!; // set by SetSource

	private readonly SerialDisposable m_epVectorChangedHandler = new();
}
