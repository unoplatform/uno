// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT License. See LICENSE in the project root for license information.
// MUX Reference PersonPictureTemplateSettings.properties.cpp

using Microsoft.UI.Xaml.Media;

namespace Microsoft.UI.Xaml.Controls;

partial class PersonPictureTemplateSettings
{
	/// <summary>
	/// Gets the image brush used by the PersonPicture control.
	/// </summary>
	public ImageBrush ActualImageBrush
	{
		get => (ImageBrush)GetValue(ActualImageBrushProperty);
		internal set => SetValue(ActualImageBrushProperty, value);
	}

	/// <summary>
	/// Identifies the ActualImageBrush dependency property.
	/// </summary>
	public static DependencyProperty ActualImageBrushProperty { get; } =
		DependencyProperty.Register(nameof(ActualImageBrush), typeof(ImageBrush), typeof(PersonPictureTemplateSettings), new FrameworkPropertyMetadata(null));

	/// <summary>
	/// Gets the initials used by the PersonPicture control.
	/// </summary>
	public string ActualInitials
	{
		get => (string)GetValue(ActualInitialsProperty);
		internal set => SetValue(ActualInitialsProperty, value);
	}

	/// <summary>
	/// Identifies the ActualInitials dependency property.
	/// </summary>
	public static DependencyProperty ActualInitialsProperty { get; } =
		DependencyProperty.Register(nameof(ActualInitials), typeof(string), typeof(PersonPictureTemplateSettings), new FrameworkPropertyMetadata(""));
}
