// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT License. See LICENSE in the project root for license information.
// MUX Reference ItemsControl.cpp, commit 502893e0a

#nullable enable

namespace Microsoft.UI.Xaml.Controls;

// WinUI's core CItemsControl. Uno has a single object for it and the DXaml ItemsControl.
partial class ItemsControl
{
	private Panel? m_pItemsHost;
	private ItemsPresenter? m_pItemsPresenter;
	private bool m_bItemsHostInvalid = true;

	// CItemsControl::SetValue, KnownPropertyIndex::ItemsControl_ItemsHost
	internal void SetItemsHost(Panel? value)
	{
		if (m_pItemsHost != null)
		{
			// invalidate old items host panel
			InvalidateItemsHost(bHostIsReplaced: true);

#if HAS_UNO // TODO Uno: ClearVisualChildren only runs for a host with children, and the host's subscriptions are not weak as in WinUI.
			if (CustomItemsHost is { } customItemsHost && m_pItemsHost.Children.Count == 0)
			{
				customItemsHost.DisconnectItemsHost();
			}
#endif

			// and set IsItemsHost property to false
			m_pItemsHost.SetItemsOwner(null);
		}

		m_pItemsHost = value;

		if (m_pItemsHost != null)
		{
			// set IsItemsHost property of the new panel to true
			// TODO Uno: WinUI resolves the owner lazily (ItemsControl::GetItemsOwner) and caches it on the panel.
			m_pItemsHost.SetItemsOwner(GetItemsOwnerForItemsHost());

			m_pItemsPresenter?.AddChild(m_pItemsHost);
			ValidateItemsHost();
		}
		else
		{
			m_pItemsPresenter?.ClearItemsHost();
		}
	}

	// CItemsControl::SetValue, KnownPropertyIndex::ItemsControl_IsItemsHostInvalid
	private void SetIsItemsHostInvalid(bool value)
	{
		// Store current value of ItemsHost invalidation
		var bItemsHostInvalid = m_bItemsHostInvalid;

		m_bItemsHostInvalid = value;

		if (value)
		{
			InvalidateItemsHostAfterSetValue(bItemsHostInvalid);
		}
	}

	private void InvalidateItemsHostAfterSetValue(bool bItemsHostInvalid)
	{
		// if m_bItemsHostInvalid has been changed by CControl::SetValue
		// reset flag and call Invalidate
		// it allows us to perform a real Invalidation
		if (bItemsHostInvalid != m_bItemsHostInvalid)
		{
			m_bItemsHostInvalid = false;
		}
		InvalidateItemsHost(bHostIsReplaced: false);
	}

	// CItemsControl::SetValue, KnownPropertyIndex::Control_Template
	private protected override void OnTemplateChanged(DependencyPropertyChangedEventArgs e)
	{
		// If template has not changed, don't unapply current template, for
		// better perf.
		if (m_pItemsHost != null
			&& e.OldValue != e.NewValue)
		{
			// we have to throw old ItemsHost and ItemsPresenter
			// to reuse ItemsControl for different template
			SetItemsHost(null);
			if (m_pItemsPresenter != null)
			{
				ItemsPresenter.Dispose(m_pItemsPresenter);
			}
			m_pItemsPresenter = null;
		}

		base.OnTemplateChanged(e);
	}

	//
	//  CItemsControl::MeasureOverride
	//
	//  Generate visual trees for the items if necessary, then forward measure to the
	//  items host panel.
	//
	private protected override void OnBeforeMeasureOverride()
	{
		// See if we need to re-generate the item visual trees.
		if (m_bItemsHostInvalid && m_pItemsHost != null)
		{
#if HAS_UNO
			if (m_hostChangeDepth > 0)
			{
				m_isHostValidationPending = true;
			}
			else
#endif
			{
				ValidateItemsHost();
			}
		}

		base.OnBeforeMeasureOverride();
	}

#if HAS_UNO
	private int m_hostChangeDepth;
	private bool m_isHostValidationPending;

	// TODO Uno specific: a layout that runs while a change is processed (e.g. UpdateLayout called from a VectorChanged handler)
	// would generate containers that the generator then drops from its map. The host is only validated once the change is done.
	internal void BeginHostChange() => m_hostChangeDepth++;

	internal void EndHostChange()
	{
		if (--m_hostChangeDepth == 0 && m_isHostValidationPending)
		{
			m_isHostValidationPending = false;
			InvalidateMeasure();
		}
	}
#endif

	//
	//  CItemsControl::InvalidateItemsHost
	//
	//  Clear the items host panel and queue a layout pass.
	//  We'll re-generate new visual trees on Measure.
	//
	internal void InvalidateItemsHost(bool bHostIsReplaced)
	{
		if (m_bItemsHostInvalid)
		{
			// This is a redundant call
			return;
		}

		// Flag that we need to do work in ValidateItemsHost
		m_bItemsHostInvalid = true;

		// Force layout (we re-generate the item visual trees during Measure).
		InvalidateMeasure();

		// Clear the children from the items host
		if (m_pItemsHost != null)
		{
			m_pItemsHost.InvalidateMeasure();

			// Get the children collection for the items host
			var pChildren = m_pItemsHost.Children;

			// Be sure to check the count to prevent recursion from the managed ClearVisualChildren() function.
			if (pChildren is { Count: > 0 })
			{
				ClearVisualChildren(bHostIsReplaced);
			}
		}
	}

	//
	//  CItemsControl::ValidateItemsHost
	//
	//  If necessary, generate item visual trees and put them
	//  into the items host panel.
	//
	private void ValidateItemsHost()
	{
		// Even if recreating the children fails, don't call this again.
		m_bItemsHostInvalid = false;

		// Recreate all the visual children
		RecreateVisualChildren();
	}

	private protected override void ApplyTemplate(out bool fAddedVisuals)
	{
		base.ApplyTemplate(out fAddedVisuals);
		if (GetFirstChildNoAddRef() is null)
		{
			// When the spec issue 29744 is ready bring the checking for
			// empty template thus we will fix bug#17615 and won't break SLC

			ItemsPresenter pItemsPresenter = new();
			pItemsPresenter.SetTemplatedParent(this);
			AddChild(pItemsPresenter);
			fAddedVisuals = true;
		}
	}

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

	//
	//  CItemsControl::CreationComplete
	//
	// TODO Uno: NOT PORTED - it raises an ItemInserted per item once the parser is done (NotifyAllItemsAdded), because the
	// parser appends to the core collection without notifying. Uno's XAML goes through ItemCollection.Add, which notifies.

	//
	//  CItemsControl::RegisterItemsPresenter
	//
	// When ItemsPresenter is created it should register itself on ItemsControl
	// First presenter comming to ItemsControl is master presenter.
	// Other presenters should be ignored.
	//
	internal ItemsPresenter RegisterItemsPresenter(ItemsPresenter pItemsPresenter)
	{
		// We only hook up the first ItemsPresenter.  It is possible, but not useful, for ItemsPresenter(s) to be created as elements
		// in the Items collection (or as a child of some other UIElement in the collection).  We do not want these spurious
		// ItemsPresenter(s) to be hooked up as the presenter.
		m_pItemsPresenter ??= pItemsPresenter;

		return m_pItemsPresenter;
	}
}
