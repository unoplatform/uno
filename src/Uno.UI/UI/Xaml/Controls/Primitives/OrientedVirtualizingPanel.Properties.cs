// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT License. See LICENSE in the project root for license information.
// MUX Reference OrientedVirtualizingPanel.g.h, commit 502893e0a

namespace Microsoft.UI.Xaml.Controls.Primitives;

partial class OrientedVirtualizingPanel
{
	// OrientedVirtualizingPanelFactory's private attached property.
	private static DependencyProperty IsContainerGeneratedForInsertProperty { get; } =
		DependencyProperty.RegisterAttached(
			"IsContainerGeneratedForInsert",
			typeof(bool),
			typeof(OrientedVirtualizingPanel),
			new FrameworkPropertyMetadata(Uno.UI.Helpers.Boxes.BoolBoxes.False));

	private protected static bool GetIsContainerGeneratedForInsert(UIElement element) =>
		(bool)element.GetValue(IsContainerGeneratedForInsertProperty);

	private protected static void SetIsContainerGeneratedForInsert(UIElement element, bool value) =>
		element.SetValue(IsContainerGeneratedForInsertProperty, Uno.UI.Helpers.Boxes.Boxer.Box(value));
}
