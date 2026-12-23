#nullable enable

// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT License. See LICENSE in the project root for license information.
// MUX Reference dxaml\phone\lib\PhoneTypes.g.cpp

using Uno.UI.Helpers.Boxes;

namespace Microsoft.UI.Xaml.Controls;

partial class TimePickerFlyoutPresenter
{
	/// <summary>
	/// Gets or sets a value that indicates whether the default shadow effect is shown.
	/// </summary>
	public bool IsDefaultShadowEnabled
	{
		get => (bool)GetValue(IsDefaultShadowEnabledProperty);
		set => SetValue(IsDefaultShadowEnabledProperty, Boxer.Box(value));
	}

	/// <summary>
	/// Identifies the IsDefaultShadowEnabled dependency property.
	/// </summary>
	public static DependencyProperty IsDefaultShadowEnabledProperty { get; } =
		DependencyProperty.Register(
			nameof(IsDefaultShadowEnabled),
			typeof(bool),
			typeof(TimePickerFlyoutPresenter),
			new FrameworkPropertyMetadata(TimePickerFlyoutPresenter.GetDefaultIsDefaultShadowEnabled()));
}
