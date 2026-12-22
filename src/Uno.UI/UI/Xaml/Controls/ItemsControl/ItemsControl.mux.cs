// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT License. See LICENSE in the project root for license information.
// MUX Reference ItemsControl.cpp, commit 502893e0a

#nullable enable

namespace Microsoft.UI.Xaml.Controls;

// WinUI's core CItemsControl. Uno has a single object for it and the DXaml ItemsControl.
partial class ItemsControl
{
	//
	//  CItemsControl::EnsureItemCollection
	//
	//  Create the CItemCollection (for the Items property) if it's not
	//  created already.
	//
	private void EnsureItemCollection()
	{
		if (m_tpItems is null)
		{
			ItemCollection pItemCollection = new();

			pItemCollection.SetOwner(this);

			// TODO Uno: WinUI enters the new collection here. CItemCollection::IsActive is always false, so its items never get a live enter.
		}
	}

	// MUX Reference framework.cpp (CFrameworkElement::AddLogicalChild)
	internal void AddLogicalChild(DependencyObject pNewLogicalChild)
	{
		if (pNewLogicalChild is FrameworkElement pChild && pChild.LogicalParentOverride != this)
		{
			pChild.LogicalParentOverride ??= this;
		}
	}

	// MUX Reference framework.cpp (CFrameworkElement::RemoveLogicalChild)
	internal void RemoveLogicalChild(DependencyObject pOldLogicalChild)
	{
		if (pOldLogicalChild is FrameworkElement pChild && pChild.LogicalParentOverride == this)
		{
			pChild.LogicalParentOverride = null;
		}
	}

	// TODO Uno: the items host lifecycle (InvalidateItemsHost, ValidateItemsHost) is not ported yet, the change notification handles a clear.
	internal void InvalidateItemsHost(bool bHostIsReplaced)
	{
	}
}
