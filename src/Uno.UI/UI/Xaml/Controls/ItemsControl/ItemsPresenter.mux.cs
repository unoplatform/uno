// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT License. See LICENSE in the project root for license information.
// MUX Reference ItemsPresenter.cpp, commit 502893e0a

#nullable enable

using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Media;
using Uno.UI;
using Uno.UI.Xaml;

namespace Microsoft.UI.Xaml.Controls;

// WinUI's core CItemsPresenter.
partial class ItemsPresenter
{
	//-------------------------------------------------------------------------
	//
	//  Synopsis:   override CUIElement::AddChild() to ensure there is only one child.
	//
	//-------------------------------------------------------------------------
	internal void AddChild(Panel pChild)
	{
		// Clear the associations so that we can insert into the visual tree.
		if (VisualTreeHelper.GetParent(pChild) is UIElement pParent)
		{
			pParent.RemoveChild(pChild);
		}

		ClearItemsHost();

		base.AddChild(pChild);
	}

	internal void ClearItemsHost() => ClearChildren();

	// CItemsPresenter::SetValue, KnownPropertyIndex::ItemsPresenter_ItemsPanel
	// TODO Uno: ItemsPresenter.ItemsPanel is not a property, the ItemsControl calls this in place of its template binding.
	internal void OnItemsPanelChanged()
	{
		// we force the ApplyTemplate to run again, which has the logic necessary to
		// register this new panel and invalidates the itemshost.
		ClearItemsHost();
		InvalidateMeasure();
	}

	private protected override void ApplyTemplate(out bool fAddedVisuals)
	{
		base.ApplyTemplate(out fAddedVisuals);

		if (!HasTemplateChild())
		{
			// Find our parent pItemsControl and ask him to fill in the panel and elements.
			var pItemsControl =
				this.FindFirstParent<ItemsControl>() ??
				// The items-control may not exist in the direct visual-tree,
				// if it is defined within a popup/flyout, as in the case of ComboBox.
				this.FindFirstParent<PopupPanel>()?.Popup?.FindFirstParent<ItemsControl>();

			// If we coudn't find an items control then just return
			// this will make this element a noop element
			if (pItemsControl is null ||
				pItemsControl.RegisterItemsPresenter(this) != this)
			{
				return;
			}

			AddItemsHost(pItemsControl);

			// Since ItemsPresenter is not a Control, CFE::ApplyTemplate does nothing and hence returns
			// fAddedVisuals as false. However, we *do* add a visual under the ItemsPresenter in the AddItemsHost
			// function - hence set it to true. We need this because we need to have the OnApplyTemplate invoked
			// which is where we will validate which Panel can be inside which Control.
			fAddedVisuals = true;
		}
	}

	//
	// CItemsPresenter::AddPanelForItemsControl
	//
	// Only called from ApplyTemplate to create in the ItemsHost panel.
	//
	//
	private void AddItemsHost(ItemsControl pItemsControl)
	{
		pItemsControl.InvalidateItemsHost(bHostIsReplaced: true);

		// Create the user defined panel.
		var pPanel = (pItemsControl.ItemsPanel as IFrameworkTemplateInternal)?.LoadContent(this) as Panel;
		if (pPanel is null)
		{
			pPanel = new StackPanel();

			// set the presenter as templated parent for host panel when we created it
			pPanel.SetTemplatedParent(this);
		}

		pItemsControl.SetItemsHost(pPanel);
	}
}
