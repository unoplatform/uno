// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT License. See LICENSE in the project root for license information.
// MUX Reference RadioMenuFlyoutItem.properties.cpp

using System.ComponentModel;
using System.Diagnostics.CodeAnalysis;
using Uno.UI.Helpers.Boxes;

namespace Microsoft.UI.Xaml.Controls;

partial class RadioMenuFlyoutItem
{
	/// <summary>
	/// Identifies the RadioMenuFlyoutItem.AreCheckStatesEnabled XAML attached property.
	/// </summary>
	public static DependencyProperty AreCheckStatesEnabledProperty
	{
		[DynamicDependency(nameof(GetAreCheckStatesEnabled))]
		[DynamicDependency(nameof(SetAreCheckStatesEnabled))]
		get;
	} = DependencyProperty.RegisterAttached(
		"AreCheckStatesEnabled",
		typeof(bool),
		typeof(RadioMenuFlyoutItem),
		new FrameworkPropertyMetadata(BoolBoxes.False, OnAreCheckStatesEnabledPropertyChanged));

	/// <summary>
	/// Identifies the GroupName dependency property.
	/// </summary>
	public static DependencyProperty GroupNameProperty { get; } =
		DependencyProperty.Register(
			nameof(GroupName),
			typeof(string),
			typeof(RadioMenuFlyoutItem),
			new FrameworkPropertyMetadata(string.Empty, (s, e) => ((RadioMenuFlyoutItem)s).OnPropertyChanged(e)));

	/// <summary>
	/// Identifies the IsChecked dependency property.
	/// </summary>
	public static DependencyProperty IsCheckedProperty { get; } =
		DependencyProperty.Register(
			nameof(IsChecked),
			typeof(bool),
			typeof(RadioMenuFlyoutItem),
			new FrameworkPropertyMetadata(BoolBoxes.False, (s, e) => ((RadioMenuFlyoutItem)s).OnPropertyChanged(e)));

	/// <summary>
	/// Sets the value of the RadioMenuFlyoutItem.AreCheckStatesEnabled XAML attached property on the specified MenuFlyoutSubItem.
	/// </summary>
	public static void SetAreCheckStatesEnabled(MenuFlyoutSubItem @object, bool value) =>
		@object.SetValue(AreCheckStatesEnabledProperty, Boxer.Box(value));

	/// <summary>
	/// Gets the value of the RadioMenuFlyoutItem.AreCheckStatesEnabled XAML attached property from the specified MenuFlyoutSubItem.
	/// </summary>
	public static bool GetAreCheckStatesEnabled(MenuFlyoutSubItem @object) =>
		(bool)@object.GetValue(AreCheckStatesEnabledProperty);

#if HAS_UNO
	// TODO Uno specific: Not in WinUI, kept for binary compatibility. Remove in the next major version.
	[EditorBrowsable(EditorBrowsableState.Never)]
	public static void SetAreCheckStatesEnabled(DependencyObject obj, bool value) =>
		obj.SetValue(AreCheckStatesEnabledProperty, Boxer.Box(value));

	[EditorBrowsable(EditorBrowsableState.Never)]
	public static bool GetAreCheckStatesEnabled(DependencyObject obj) =>
		(bool)obj.GetValue(AreCheckStatesEnabledProperty);
#endif

	/// <summary>
	/// Gets or sets the name that specifies which RadioMenuFlyoutItem controls are mutually exclusive.
	/// </summary>
	public string GroupName
	{
		get => (string)GetValue(GroupNameProperty);
		set => SetValue(GroupNameProperty, value);
	}

	/// <summary>
	/// Gets or sets whether the RadioMenuFlyoutItem is checked.
	/// </summary>
	public bool IsChecked
	{
		get => (bool)GetValue(IsCheckedProperty);
		set => SetValue(IsCheckedProperty, value);
	}
}
