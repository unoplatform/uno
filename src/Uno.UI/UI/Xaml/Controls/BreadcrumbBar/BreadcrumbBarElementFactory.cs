// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT License. See LICENSE in the project root for license information.
// MUX Reference BreadcrumbBarElementFactory.cpp

#nullable enable

using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Uno.UI.Extensions;

namespace Microsoft.UI.Xaml.Controls;

internal partial class BreadcrumbElementFactory : ElementFactory
{
	private IElementFactory? m_itemTemplateWrapper = null;

	public BreadcrumbElementFactory()
	{
	}

	internal void UserElementFactory(object? newValue)
	{
		if (newValue is DataTemplate dataTemplate)
		{
			m_itemTemplateWrapper = new ItemTemplateWrapper(dataTemplate);
		}
		else if (newValue is DataTemplateSelector selector)
		{
			m_itemTemplateWrapper = new ItemTemplateWrapper(selector);
		}
		else if (newValue is IElementFactory customElementFactory)
		{
			m_itemTemplateWrapper = customElementFactory;
		}
#if HAS_UNO
		// TODO Uno: remove with IElementFactoryShim.
		else if (newValue is IElementFactoryShim shim)
		{
			m_itemTemplateWrapper = new ElementFactoryShimAdapter(shim);
		}
#endif
	}

	private protected override UIElement GetElementCore(global::Microsoft.UI.Xaml.ElementFactoryGetArgs args)
	{
		object? GetNewContent(IElementFactory? itemTemplateWrapper)
		{
			if (args.Data is BreadcrumbBarItem)
			{
				return args.Data;
			}

			if (itemTemplateWrapper != null)
			{
				return itemTemplateWrapper.GetElement(args);
			}
			return args.Data;
		}

		// Uno specific: the ellipsis flyout lists the same items as the bar, so a row takes the element that is the content of a
		// hidden item, and an item of the bar takes it back from the row of a closed flyout.
		if (args.Data is UIElement dataElement and not BreadcrumbBarItem
			&& dataElement.FindFirstParent<BreadcrumbBarItem>(includeCurrent: false) is { } holder
			&& ReferenceEquals(holder.Content, dataElement))
		{
			dataElement.RemoveFromParentElement();
		}

		var newContent = GetNewContent(m_itemTemplateWrapper);

		// Element is already a BreadcrumbBarItem, so we just return it.
		if (newContent is BreadcrumbBarItem breadcrumbItem)
		{
			// When the list has not changed the returned item is still a BreadcrumbBarItem but the
			// item is not reset, so we set the content here
			breadcrumbItem.Content = args.Data;
			return breadcrumbItem;
		}

		var newBreadcrumbBarItem = new BreadcrumbBarItem();
		newBreadcrumbBarItem.Content = args.Data;

		// If a user provided item template exists, we pass the template down
		// to the ContentPresenter of the BreadcrumbBarItem.
		if (m_itemTemplateWrapper is ItemTemplateWrapper itemTemplateWrapper)
		{
			newBreadcrumbBarItem.ContentTemplate = itemTemplateWrapper.Template;
		}

		return newBreadcrumbBarItem;
	}

	private protected override void RecycleElementCore(global::Microsoft.UI.Xaml.ElementFactoryRecycleArgs args)
	{
		if (args.Element is { } element)
		{
			bool isEllipsisDropDownItem = false; // Use of isEllipsisDropDownItem is workaround for
												 // crashing bug when attempting to show ellipsis dropdown after clicking one of its items.

			if (element is BreadcrumbBarItem breadcrumbItem)
			{
				var breadcrumbItemImpl = breadcrumbItem;
				breadcrumbItemImpl.ResetVisualProperties();

				isEllipsisDropDownItem = breadcrumbItemImpl.IsEllipsisDropDownItem();

				// Uno specific: an item made here or by the item template drops the element item it shows, so the next item to show
				// that element can take it (WinUI raises 0x800F1000 there). An item that is its own content is left alone.
				if (breadcrumbItem.Content is UIElement content && !ReferenceEquals(content, breadcrumbItem))
				{
					breadcrumbItem.ClearValue(ContentControl.ContentProperty);
				}
			}

			if (m_itemTemplateWrapper != null && isEllipsisDropDownItem)
			{
				m_itemTemplateWrapper.RecycleElement(args);
			}
		}
	}
}
