#nullable enable

// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT License. See LICENSE in the project root for license information.
// MUX Reference dxaml\phone\lib\PhoneTypes.g.cpp

using System;
using Uno.UI.Helpers.Boxes;
using Windows.Foundation;

namespace Microsoft.UI.Xaml.Controls;

partial class TimePickerFlyout
{
	/// <summary>
	/// Gets or sets the clock system to use.
	/// </summary>
	public string ClockIdentifier
	{
		get => (string)this.GetValue(ClockIdentifierProperty);
		set => SetValue(ClockIdentifierProperty, value);
	}

	public static DependencyProperty ClockIdentifierProperty { get; } =
		DependencyProperty.Register(
			nameof(ClockIdentifier),
			typeof(string),
			typeof(TimePickerFlyout),
			new FrameworkPropertyMetadata(
				defaultValue: (string)TimePickerFlyout.GetDefaultClockIdentifier(),
				options: FrameworkPropertyMetadataOptions.None)
		);

	public int MinuteIncrement
	{
		get => (int)GetValue(MinuteIncrementProperty);
		set => SetValue(MinuteIncrementProperty, Boxer.Box(value));
	}

	public static DependencyProperty MinuteIncrementProperty { get; } =
		DependencyProperty.Register(
			nameof(MinuteIncrement),
			typeof(int),
			typeof(TimePickerFlyout),
			new FrameworkPropertyMetadata(
				defaultValue: Boxer.Box((int)TimePickerFlyout.GetDefaultMinuteIncrement()),
				options: FrameworkPropertyMetadataOptions.None)
		);

	public TimeSpan Time
	{
		get => (TimeSpan)this.GetValue(TimeProperty);
		set => SetValue(TimeProperty, value);
	}

	public static DependencyProperty TimeProperty { get; } =
		DependencyProperty.Register(
			nameof(Time),
			typeof(TimeSpan),
			typeof(TimePickerFlyout),
			new FrameworkPropertyMetadata(
				defaultValue: (TimeSpan)TimePickerFlyout.GetDefaultTime(),
				options: FrameworkPropertyMetadataOptions.None)
		);

	/// <summary>
	/// Occurs when the user has selected a time in the time picker flyout.
	/// </summary>
	public event TypedEventHandler<TimePickerFlyout, TimePickedEventArgs>? TimePicked;

#if HAS_UNO // TODO Uno specific: The presenter can be styled per flyout.
	public Style TimePickerFlyoutPresenterStyle
	{
		get => (Style)this.GetValue(TimePickerFlyoutPresenterStyleProperty);
		set => this.SetValue(TimePickerFlyoutPresenterStyleProperty, value);
	}

	public static DependencyProperty TimePickerFlyoutPresenterStyleProperty { get; } =
		DependencyProperty.Register(
			nameof(TimePickerFlyoutPresenterStyle),
			typeof(Style),
			typeof(TimePickerFlyout),
			new FrameworkPropertyMetadata(
				default(Style),
				FrameworkPropertyMetadataOptions.ValueDoesNotInheritDataContext
				));
#endif
}
