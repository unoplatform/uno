// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT License. See LICENSE in the project root for license information.
// MUX Reference PersonPicture.h

using Windows.Foundation;
using Windows.Storage.Streams;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Shapes;

namespace Microsoft.UI.Xaml.Controls;

partial class PersonPicture
{
	/// <summary>
	/// XAML Element for the first TextBlock matching x:Name of InitialsTextBlock.
	/// </summary>
	TextBlock m_initialsTextBlock;

	/// <summary>
	/// XAML Element for the first TextBlock matching x:Name of BadgeNumberTextBlock.
	/// </summary>
	TextBlock m_badgeNumberTextBlock;

	/// <summary>
	/// XAML Element for the first TextBlock matching x:Name of BadgeGlyphIcon.
	/// </summary>
	FontIcon m_badgeGlyphIcon;

	/// <summary>
	/// XAML Element for the first ImageBrush matching x:Name of BadgeImageBrush.
	/// </summary>
	ImageBrush m_badgeImageBrush;

	/// <summary>
	/// XAML Element for the first Ellipse matching x:Name of BadgingBackgroundEllipse.
	/// </summary>
	Ellipse m_badgingEllipse;

	/// <summary>
	/// XAML Element for the first Ellipse matching x:Name of BadgingEllipse.
	/// </summary>
	Ellipse m_badgingBackgroundEllipse;

	/// <summary>
	/// The async operation object representing the loading and assignment of the Thumbnail.
	/// </summary>
	IAsyncOperation<IRandomAccessStreamWithContentType> m_profilePictureReadAsync;

	/// <summary>
	/// The initials from the DisplayName property.
	/// </summary>
	string m_displayNameInitials = string.Empty; // Uno specific: hstring can't be null in C++.

	/// <summary>
	/// The initials from the Contact property.
	/// </summary>
	string m_contactDisplayNameInitials = string.Empty; // Uno specific: hstring can't be null in C++.

	/// <summary>
	/// The ImageSource from the Contact property.
	/// </summary>
	ImageSource m_contactImageSource;

#if HAS_UNO
	// Uno specific: winerror.h value checked by LoadImageAsync.
	private const int E_INVALIDARG = unchecked((int)0x80070057);
#endif
}
