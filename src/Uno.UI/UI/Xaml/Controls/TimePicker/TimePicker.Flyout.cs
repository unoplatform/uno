using System;
using Uno;
using Uno.Foundation.Extensibility;
using Uno.UI;
using Uno.UI.Helpers.Boxes;

namespace Microsoft.UI.Xaml.Controls;

partial class TimePicker
{
	private static bool DEFAULT_NATIVE_STYLE = OperatingSystem.IsAndroid() || OperatingSystem.IsIOS();

	[UnoOnly]
	public static DependencyProperty UseNativeStyleProperty { get; } = DependencyProperty.Register(
		"UseNativeStyle",
		typeof(bool),
		typeof(TimePicker),
		new FrameworkPropertyMetadata(Boxer.Box(DEFAULT_NATIVE_STYLE)));

	/// <summary>
	/// [UnoOnly] If we should use the native picker for the platform.
	/// IMPORTANT: must be set before the first time the picker is opened.
	/// </summary>
	[UnoOnly]
	public bool UseNativeStyle
	{
		get => (bool)GetValue(UseNativeStyleProperty);
		set => SetValue(UseNativeStyleProperty, Boxer.Box(value));
	}

	[UnoOnly]
	public static DependencyProperty UseNativeMinMaxDatesProperty { get; } = DependencyProperty.Register(
		"UseNativeMinMaxDates",
		typeof(bool),
		typeof(TimePicker),
		new FrameworkPropertyMetadata(BoolBoxes.False));

	/// <summary>
	/// [UnoOnly] When using native pickers (through the UseNativeStyle property),
	/// setting this to true will interpret MinYear/MaxYear as MinDate and MaxDate.
	/// </summary>
	/// <remarks>
	/// This property has no effect when not using native pickers.
	/// </remarks>
	[UnoOnly]
	public bool UseNativeMinMaxDates
	{
		get => (bool)GetValue(UseNativeMinMaxDatesProperty);
		set => SetValue(UseNativeMinMaxDatesProperty, Boxer.Box(value));
	}

	/// <summary>
	/// FlyoutPresenterStyle is an Uno-only property to allow the styling of the TimePicker's FlyoutPresenter.
	/// </summary>
	[UnoOnly]
	public Style FlyoutPresenterStyle
	{
		get => (Style)this.GetValue(FlyoutPresenterStyleProperty);
		set => this.SetValue(FlyoutPresenterStyleProperty, value);
	}

	[UnoOnly]
	public static DependencyProperty FlyoutPresenterStyleProperty { get; } =
		DependencyProperty.Register(
			nameof(FlyoutPresenterStyle),
			typeof(Style),
			typeof(TimePicker),
			new FrameworkPropertyMetadata(
				default(Style),
				FrameworkPropertyMetadataOptions.ValueDoesNotInheritDataContext));

	internal static TimePickerFlyout CreateFlyout(TimePicker timePicker)
	{
		TimePickerFlyout flyout;
		if (timePicker.UseNativeStyle && ApiExtensibility.CreateInstance<ISkiaNativeTimePickerProviderExtension>(null, out var provider))
		{
			flyout = provider.CreateNativeTimePickerFlyout();

			// Native flyouts report the picked time only through this event, not through the ShowAtAsync result.
			flyout.TimePicked += (_, args) => timePicker.SelectedTime = args.NewTime;
		}
		else
		{
			flyout = new TimePickerFlyout();
		}

		if (timePicker.FlyoutPresenterStyle is { } presenterStyle)
		{
			flyout.TimePickerFlyoutPresenterStyle = presenterStyle;
		}

		return flyout;
	}
}
