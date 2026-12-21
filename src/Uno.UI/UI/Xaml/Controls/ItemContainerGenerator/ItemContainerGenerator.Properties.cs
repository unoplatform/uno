// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT License. See LICENSE in the project root for license information.
// MUX Reference ItemContainerGenerator.g.h, commit 502893e0a

using Uno.UI.Helpers.Boxes;

namespace Microsoft.UI.Xaml.Controls;

partial class ItemContainerGenerator
{
	internal static DependencyProperty ItemForItemContainerProperty { get; } =
		DependencyProperty.RegisterAttached(
			"ItemForItemContainer",
			typeof(object),
			typeof(ItemContainerGenerator),
			new FrameworkPropertyMetadata(null));

	internal static DependencyProperty IsRecycledContainerProperty { get; } =
		DependencyProperty.RegisterAttached(
			"IsRecycledContainer",
			typeof(bool),
			typeof(ItemContainerGenerator),
			new FrameworkPropertyMetadata(BoolBoxes.False));
}
