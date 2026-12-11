// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT License. See LICENSE in the project root for license information.
// MUX Reference ListBox.g.cpp, tag winui3/release/2.7.2, commit 1b5b1a0c

#nullable enable

using Uno.UI.Helpers.Boxes;

namespace Microsoft.UI.Xaml.Controls;

partial class ListBox
{
	/// <summary>
	/// Gets or sets the selection behavior for the ListBox control.
	/// </summary>
	public SelectionMode SelectionMode
	{
		get => (SelectionMode)GetValue(SelectionModeProperty);
		set => SetValue(SelectionModeProperty, value);
	}

	/// <summary>
	/// Identifies the SelectionMode dependency property.
	/// </summary>
	public static DependencyProperty SelectionModeProperty { get; } =
		DependencyProperty.Register(
			nameof(SelectionMode),
			typeof(SelectionMode),
			typeof(ListBox),
			new FrameworkPropertyMetadata(SelectionMode.Single));

	/// <summary>
	/// Gets or sets a value that indicates whether item selection changes when keyboard focus changes.
	/// </summary>
	public bool SingleSelectionFollowsFocus
	{
		get => (bool)GetValue(SingleSelectionFollowsFocusProperty);
		set => SetValue(SingleSelectionFollowsFocusProperty, Boxer.Box(value));
	}

	/// <summary>
	/// Identifies the SingleSelectionFollowsFocus dependency property.
	/// </summary>
	public static DependencyProperty SingleSelectionFollowsFocusProperty { get; } =
		DependencyProperty.Register(
			nameof(SingleSelectionFollowsFocus),
			typeof(bool),
			typeof(ListBox),
			new FrameworkPropertyMetadata(BoolBoxes.True));
}
