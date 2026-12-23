// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT License. See LICENSE in the project root for license information.
// MUX Reference MonochromaticOverlayPresenter.properties.cpp, tag winui3/release/2.7.2, commit 1b5b1a0ccc0

#nullable enable

using Windows.UI;

namespace Microsoft.UI.Xaml.Controls.Primitives;

partial class MonochromaticOverlayPresenter
{
	/// <summary>
	/// Gets or sets the color that replaces the colors of the source element. A transparent one keeps them.
	/// </summary>
	public Color ReplacementColor
	{
		get => (Color)GetValue(ReplacementColorProperty);
		set => SetValue(ReplacementColorProperty, value);
	}

	/// <summary>
	/// Identifies the ReplacementColor dependency property.
	/// </summary>
	public static DependencyProperty ReplacementColorProperty { get; } =
		DependencyProperty.Register(
			nameof(ReplacementColor),
			typeof(Color),
			typeof(MonochromaticOverlayPresenter),
			new FrameworkPropertyMetadata(default(Color), OnReplacementColorPropertyChanged));

	/// <summary>
	/// Gets or sets the element to show.
	/// </summary>
	public UIElement? SourceElement
	{
		get => (UIElement?)GetValue(SourceElementProperty);
		set => SetValue(SourceElementProperty, value);
	}

	/// <summary>
	/// Identifies the SourceElement dependency property.
	/// </summary>
	public static DependencyProperty SourceElementProperty { get; } =
		DependencyProperty.Register(
			nameof(SourceElement),
			typeof(UIElement),
			typeof(MonochromaticOverlayPresenter),
			new FrameworkPropertyMetadata(default(UIElement), OnSourceElementPropertyChanged));

	private static void OnReplacementColorPropertyChanged(DependencyObject sender, DependencyPropertyChangedEventArgs args)
	{
		var owner = (MonochromaticOverlayPresenter)sender;
		owner.OnPropertyChanged(args);
	}

	private static void OnSourceElementPropertyChanged(DependencyObject sender, DependencyPropertyChangedEventArgs args)
	{
		var owner = (MonochromaticOverlayPresenter)sender;
		owner.OnPropertyChanged(args);
	}
}
