// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT License. See LICENSE in the project root for license information.
// MUX Reference PersonPicture.properties.cpp

#pragma warning disable 108 // new keyword hiding
#pragma warning disable 114 // new keyword hiding
using Windows.ApplicationModel.Contacts;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Uno.UI.Helpers.Boxes;

namespace Microsoft.UI.Xaml.Controls;

partial class PersonPicture
{
	/// <summary>
	/// Gets or sets the source of the contact's profile picture.
	/// </summary>
	public ImageSource ProfilePicture
	{
		get => (ImageSource)GetValue(ProfilePictureProperty);
		set => SetValue(ProfilePictureProperty, value);
	}

	/// <summary>
	/// Gets or sets a value that indicates whether a small image is displayed rather than a large image when both are available.
	/// </summary>
	public bool PreferSmallImage
	{
		get => (bool)GetValue(PreferSmallImageProperty);
		set => SetValue(PreferSmallImageProperty, value);
	}

	/// <summary>
	/// Gets or sets a value that indicates whether the PersonPicture represents a group or an individual.
	/// </summary>
	public bool IsGroup
	{
		get => (bool)GetValue(IsGroupProperty);
		set => SetValue(IsGroupProperty, value);
	}

	/// <summary>
	/// Gets or sets the contact's initials.
	/// </summary>
	public string Initials
	{
		get => (string)GetValue(InitialsProperty);
		set => SetValue(InitialsProperty, value);
	}

	/// <summary>
	/// Gets or sets the contact's display name.
	/// </summary>
	public string DisplayName
	{
		get => (string)GetValue(DisplayNameProperty);
		set => SetValue(DisplayNameProperty, value);
	}

	/// <summary>
	/// Gets or sets a Contact object that contains information about the person.
	/// </summary>
	public Contact Contact
	{
		get => (Contact)GetValue(ContactProperty);
		set => SetValue(ContactProperty, value);
	}

	/// <summary>
	/// Gets or sets the contact text to display on the badge.
	/// </summary>
	public string BadgeText
	{
		get => (string)GetValue(BadgeTextProperty);
		set => SetValue(BadgeTextProperty, value);
	}

	/// <summary>
	/// Gets or sets the contact number to display on the badge.
	/// </summary>
	public int BadgeNumber
	{
		get => (int)GetValue(BadgeNumberProperty);
		set => SetValue(BadgeNumberProperty, Boxer.Box(value));
	}

	/// <summary>
	/// Gets or sets the source of an image to display on the badge.
	/// </summary>
	public ImageSource BadgeImageSource
	{
		get => (ImageSource)GetValue(BadgeImageSourceProperty);
		set => SetValue(BadgeImageSourceProperty, value);
	}

	/// <summary>
	/// Gets or sets a Segoe MDL2 Assets font glyph to display on the badge.
	/// </summary>
	public string BadgeGlyph
	{
		get => (string)GetValue(BadgeGlyphProperty);
		set => SetValue(BadgeGlyphProperty, value);
	}

	/// <summary>
	/// Provides calculated values that can be referenced as TemplatedParent sources when defining templates for a PersonPicture. Not intended for general use.
	/// </summary>
	public PersonPictureTemplateSettings TemplateSettings
	{
		get => (PersonPictureTemplateSettings)GetValue(TemplateSettingsProperty);
		internal set => SetValue(TemplateSettingsProperty, value);
	}

	/// <summary>
	/// Identifies the BadgeGlyph dependency property.
	/// </summary>
	public static DependencyProperty BadgeGlyphProperty { get; } =
		DependencyProperty.Register(
			nameof(BadgeGlyph),
			typeof(string),
			typeof(PersonPicture),
			new FrameworkPropertyMetadata("", OnPropertyChanged));

	/// <summary>
	/// Identifies the BadgeImageSource dependency property.
	/// </summary>
	public static DependencyProperty BadgeImageSourceProperty { get; } =
		DependencyProperty.Register(
			nameof(BadgeImageSource),
			typeof(ImageSource),
			typeof(PersonPicture),
			new FrameworkPropertyMetadata(default(ImageSource), OnPropertyChanged));

	/// <summary>
	/// Identifies the BadgeNumber dependency property.
	/// </summary>
	public static DependencyProperty BadgeNumberProperty { get; } =
		DependencyProperty.Register(
			nameof(BadgeNumber),
			typeof(int),
			typeof(PersonPicture),
			new FrameworkPropertyMetadata(IntBoxes.Zero, OnPropertyChanged));

	/// <summary>
	/// Identifies the BadgeText dependency property.
	/// </summary>
	public static DependencyProperty BadgeTextProperty { get; } =
		DependencyProperty.Register(
			nameof(BadgeText),
			typeof(string),
			typeof(PersonPicture),
			new FrameworkPropertyMetadata(string.Empty, OnPropertyChanged));

	/// <summary>
	/// Identifies the Contact dependency property.
	/// </summary>
	public static DependencyProperty ContactProperty { get; } =
		DependencyProperty.Register(
			nameof(Contact),
			typeof(Contact),
			typeof(PersonPicture),
			new FrameworkPropertyMetadata(default(Contact), OnPropertyChanged));

	/// <summary>
	/// Identifies the DisplayName dependency property.
	/// </summary>
	public static DependencyProperty DisplayNameProperty { get; } =
		DependencyProperty.Register(
			nameof(DisplayName),
			typeof(string),
			typeof(PersonPicture),
			new FrameworkPropertyMetadata("", OnPropertyChanged));

	/// <summary>
	/// Identifies the Initials dependency property.
	/// </summary>
	public static DependencyProperty InitialsProperty { get; } =
		DependencyProperty.Register(
			nameof(Initials),
			typeof(string),
			typeof(PersonPicture),
			new FrameworkPropertyMetadata("", OnPropertyChanged));

	/// <summary>
	/// Identifies the IsGroup dependency property.
	/// </summary>
	public static DependencyProperty IsGroupProperty { get; } =
		DependencyProperty.Register(
			nameof(IsGroup),
			typeof(bool),
			typeof(PersonPicture),
			new FrameworkPropertyMetadata(BoolBoxes.False, OnPropertyChanged));

	/// <summary>
	/// Identifies the PreferSmallImage dependency property.
	/// </summary>
	public static DependencyProperty PreferSmallImageProperty { get; } =
		DependencyProperty.Register(
			nameof(PreferSmallImage),
			typeof(bool),
			typeof(PersonPicture),
			new FrameworkPropertyMetadata(BoolBoxes.False, OnPropertyChanged));

	/// <summary>
	/// Identifies the ProfilePicture dependency property.
	/// </summary>
	public static DependencyProperty ProfilePictureProperty { get; } =
		DependencyProperty.Register(
			nameof(ProfilePicture),
			typeof(ImageSource),
			typeof(PersonPicture),
			new FrameworkPropertyMetadata(default(ImageSource), OnPropertyChanged));

	internal static DependencyProperty TemplateSettingsProperty { get; } =
		DependencyProperty.Register(
			nameof(TemplateSettings),
			typeof(PersonPictureTemplateSettings),
			typeof(PersonPicture),
			new FrameworkPropertyMetadata(default(PersonPictureTemplateSettings), OnPropertyChanged));

	private static void OnPropertyChanged(
		DependencyObject sender,
		DependencyPropertyChangedEventArgs args)
	{
		var owner = (PersonPicture)sender;
		owner.OnPropertyChanged(args);
	}
}
