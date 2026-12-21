// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT License. See LICENSE in the project root for license information.
// MUX Reference GroupItem_Partial.h

#nullable enable

using System;
using Microsoft.UI.Xaml.Data;

namespace Microsoft.UI.Xaml.Controls;

/// <summary>
/// Represents a UI for group of items.
/// </summary>
partial class GroupItem
{
	internal ItemContainerGenerator? m_tpGenerator;
	// TODO Uno: a C# event has no registration token, so this only records that the handler is attached.
	private bool m_itemsChangedToken;
	private Visibility m_previousVisibility = Visibility.Collapsed;
	private bool m_bWasHidden;
	private ItemsControl? m_tpItemsControl;
	private WeakReference<ListViewBase>? m_wrParentListViewBaseWeakRef;
	private ICollectionViewGroup? m_tpCVG;
	private Control? m_tpHeaderControl;
}
