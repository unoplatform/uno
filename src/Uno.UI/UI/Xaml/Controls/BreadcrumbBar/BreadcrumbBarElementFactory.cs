// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT License. See LICENSE in the project root for license information.
// MUX Reference BreadcrumbBarElementFactory.cpp

#nullable enable

using System.Linq;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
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
		// Uno specific: an element has one place in the tree. It stays in the bar that shows it, so that it is there when the bar gets
		// wider; the ellipsis flyout, a second place in ItemsSource and another bar show its text instead.
		if (args.Data is UIElement element and not BreadcrumbBarItem
			&& element.FindFirstParent<BreadcrumbBarItem>(includeCurrent: false) is { } holder
			&& ReferenceEquals(holder.Content, element))
		{
			return new BreadcrumbBarItem { SuppliedEntry = element, Content = GetAccessibleText(element) };
		}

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

		var newContent = GetNewContent(m_itemTemplateWrapper);

		// Element is already a BreadcrumbBarItem, so we just return it.
		if (newContent is BreadcrumbBarItem breadcrumbItem)
		{
			// Uno specific: an item the app supplied keeps the content the app gave it. WinUI sets it to the item itself,
			// and then never shows the bar.
			if (ReferenceEquals(breadcrumbItem, args.Data))
			{
				return GetSuppliedItem(breadcrumbItem);
			}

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

	// The same for an item of the app, for which a copy stands in. A bar that has left the tree, or an earlier template of the bar,
	// can still have the item as a child.
	private static BreadcrumbBarItem GetSuppliedItem(BreadcrumbBarItem item)
	{
		var holder = item.GetParentElement() as ItemsRepeater;

		if (holder is not { IsActiveInVisualTree: true })
		{
			if (holder is not null)
			{
				item.RemoveFromParentElement();
			}

			item.SuppliedEntry = item;
			return item;
		}

		var copy = new BreadcrumbBarItem { SuppliedEntry = item, IsEnabled = item.IsEnabled };
		AutomationProperties.SetName(copy, AutomationProperties.GetName(item));

		if (item.Content is UIElement content)
		{
			var name = item.GetOrCreateAutomationPeer()?.GetName();
			copy.Content = string.IsNullOrEmpty(name) ? GetAccessibleText(content) : name;
		}
		else
		{
			copy.Content = item.Content;
			copy.ContentTemplate = item.ContentTemplate;
		}

		return copy;
	}

	// What stands in for an element that stays in the bar: its accessible name, or else the text in it.
	private static string? GetAccessibleText(UIElement element)
	{
		if (element.Visibility == Visibility.Collapsed)
		{
			return null;
		}

		var text = AutomationProperties.GetName(element);

		// The text of an icon is a glyph of its font.
		if (string.IsNullOrEmpty(text) && element is not IconElement)
		{
			text = element.GetOrCreateAutomationPeer()?.GetName();

			if (string.IsNullOrEmpty(text))
			{
				text = string.Join(" ", element.GetChildren().Select(GetAccessibleText).Where(t => !string.IsNullOrEmpty(t)));
			}
		}

		return text;
	}

	private protected override void RecycleElementCore(global::Microsoft.UI.Xaml.ElementFactoryRecycleArgs args)
	{
		// Uno specific: the content and template of an app's item, or of a stand-in, aren't the bar's to reuse.
		if (args.Element is BreadcrumbBarItem { SuppliedEntry: not null } suppliedItem)
		{
			suppliedItem.ResetVisualProperties();
			return;
		}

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
