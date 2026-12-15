// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace Microsoft.UI.Xaml.Controls.Primitives;

public partial class ListViewItemPresenter : ContentPresenter
{
	public ListViewItemPresenter()
	{
		// WinUI's ListViewItemPresenter applies ContentMargin around its content; the Uno control template
		// feeds it from the ListViewItem's Padding (ContentMargin="{TemplateBinding Padding}"). As this
		// presenter derives from ContentPresenter, forward the value to Padding, which ContentPresenter
		// already honors while measuring and arranging its content.
		RegisterPropertyChangedCallback(ContentMarginProperty, OnContentMarginChanged);
	}

	private static void OnContentMarginChanged(DependencyObject sender, DependencyProperty dp)
	{
		var presenter = (ListViewItemPresenter)sender;
		presenter.Padding = presenter.ContentMargin;
	}

	protected override bool GoToElementStateCore(string stateName, bool useTransitions)
	{
		// Return false to indicate we didn't handle the state change.
		// This allows VisualStateManager to fall through and apply visual states
		// from the control template's visual state groups.
		return false;
	}
}
