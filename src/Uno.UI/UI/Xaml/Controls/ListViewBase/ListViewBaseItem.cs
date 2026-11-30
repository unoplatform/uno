// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT License. See LICENSE in the project root for license information.
// MUX Reference XamlOM/Model/Microsoft.UI.Xaml.Controls.cs, tag winui3/release/2.5.1

using Microsoft.UI.Xaml.Controls.Primitives;
using Uno.UI.Helpers.Boxes;

namespace Microsoft.UI.Xaml.Controls;

// UNO ONLY: public because subclasses are public; WinUI hides it from IDL.
// All members of this class MUST be internal (or private protected).
[global::System.ComponentModel.EditorBrowsable(global::System.ComponentModel.EditorBrowsableState.Never)]
public abstract partial class ListViewBaseItem : SelectorItem
{
	internal bool IsDraggable
	{
		get => (bool)GetValue(IsDraggableProperty);
		private set => SetValue(IsDraggableProperty, value);
	}

	internal static DependencyProperty IsDraggableProperty { get; } =
		DependencyProperty.Register(
			nameof(IsDraggable),
			typeof(bool),
			typeof(ListViewBaseItem),
			new FrameworkPropertyMetadata(BoolBoxes.False));

	internal ListViewBaseItem()
	{
	}

	// Uno: item drags go through UIElement's drag and drop instead of WinUI's core DragDrop service.
	internal bool IsListViewDragSource { get; set; }

	private protected override void OnDragStarting(DragStartingEventArgs args)
	{
		if (IsListViewDragSource)
		{
			ListViewBase.OnItemContainerDragStarting(this, args);
		}
	}

	private protected override void OnDragStartCanceled() => (ItemsControl.ItemsControlFromItemContainer(this) as ListViewBase)?.OnItemContainerDragStartCanceled(this);
}
