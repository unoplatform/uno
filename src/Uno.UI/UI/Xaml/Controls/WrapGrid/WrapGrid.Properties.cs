// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT License. See LICENSE in the project root for license information.
// MUX Reference WrapGrid.g.h, commit 502893e0a

using Uno.UI.Helpers.Boxes;

namespace Microsoft.UI.Xaml.Controls;

partial class WrapGrid
{
	/// <summary>
	/// Gets or sets the alignment rules by which child elements are arranged for the horizontal dimension.
	/// </summary>
	public HorizontalAlignment HorizontalChildrenAlignment
	{
		get => (HorizontalAlignment)GetValue(HorizontalChildrenAlignmentProperty);
		set => SetValue(HorizontalChildrenAlignmentProperty, value);
	}

	/// <summary>
	/// Identifies the HorizontalChildrenAlignment dependency property.
	/// </summary>
	public static DependencyProperty HorizontalChildrenAlignmentProperty { get; } =
		DependencyProperty.Register(
			nameof(HorizontalChildrenAlignment),
			typeof(HorizontalAlignment),
			typeof(WrapGrid),
			new FrameworkPropertyMetadata(default(HorizontalAlignment), OnLayoutPropertyChanged));

	/// <summary>
	/// Gets or sets the height of the layout area for each item that is contained in a WrapGrid.
	/// </summary>
	public double ItemHeight
	{
		get => (double)GetValue(ItemHeightProperty);
		set => SetValue(ItemHeightProperty, Boxer.Box(value));
	}

	/// <summary>
	/// Identifies the ItemHeight dependency property.
	/// </summary>
	public static DependencyProperty ItemHeightProperty { get; } =
		DependencyProperty.Register(
			nameof(ItemHeight),
			typeof(double),
			typeof(WrapGrid),
			new FrameworkPropertyMetadata(double.NaN, OnLayoutPropertyChanged));

	/// <summary>
	/// Gets or sets the width of the layout area for each item that is contained in a WrapGrid.
	/// </summary>
	public double ItemWidth
	{
		get => (double)GetValue(ItemWidthProperty);
		set => SetValue(ItemWidthProperty, Boxer.Box(value));
	}

	/// <summary>
	/// Identifies the ItemWidth dependency property.
	/// </summary>
	public static DependencyProperty ItemWidthProperty { get; } =
		DependencyProperty.Register(
			nameof(ItemWidth),
			typeof(double),
			typeof(WrapGrid),
			new FrameworkPropertyMetadata(double.NaN, OnLayoutPropertyChanged));

	/// <summary>
	/// Gets or sets a value that influences the wrap point, also accounting for Orientation.
	/// </summary>
	public int MaximumRowsOrColumns
	{
		get => (int)GetValue(MaximumRowsOrColumnsProperty);
		set => SetValue(MaximumRowsOrColumnsProperty, Boxer.Box(value));
	}

	/// <summary>
	/// Identifies the MaximumRowsOrColumns dependency property.
	/// </summary>
	public static DependencyProperty MaximumRowsOrColumnsProperty { get; } =
		DependencyProperty.Register(
			nameof(MaximumRowsOrColumns),
			typeof(int),
			typeof(WrapGrid),
			new FrameworkPropertyMetadata(IntBoxes.NegativeOne, OnLayoutPropertyChanged));

	/// <summary>
	/// Gets or sets the direction in which child elements are arranged.
	/// </summary>
	public Orientation Orientation
	{
		get => (Orientation)GetValue(OrientationProperty);
		set => SetValue(OrientationProperty, value);
	}

	/// <summary>
	/// Identifies the Orientation dependency property.
	/// </summary>
	public static DependencyProperty OrientationProperty { get; } =
		DependencyProperty.Register(
			nameof(Orientation),
			typeof(Orientation),
			typeof(WrapGrid),
			new FrameworkPropertyMetadata(default(Orientation), OnOrientationPropertyChanged));

	/// <summary>
	/// Gets or sets the alignment rules by which child elements are arranged for the vertical dimension.
	/// </summary>
	public VerticalAlignment VerticalChildrenAlignment
	{
		get => (VerticalAlignment)GetValue(VerticalChildrenAlignmentProperty);
		set => SetValue(VerticalChildrenAlignmentProperty, value);
	}

	/// <summary>
	/// Identifies the VerticalChildrenAlignment dependency property.
	/// </summary>
	public static DependencyProperty VerticalChildrenAlignmentProperty { get; } =
		DependencyProperty.Register(
			nameof(VerticalChildrenAlignment),
			typeof(VerticalAlignment),
			typeof(WrapGrid),
			new FrameworkPropertyMetadata(default(VerticalAlignment), OnLayoutPropertyChanged));
}
