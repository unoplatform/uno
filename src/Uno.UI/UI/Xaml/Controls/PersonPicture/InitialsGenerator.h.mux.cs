// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT License. See LICENSE in the project root for license information.
// MUX Reference InitialsGenerator.h

namespace Microsoft.UI.Xaml.Controls;

/// <summary>
/// Value indicating the general character set for a given character.
/// </summary>
internal enum CharacterType
{
	/// <summary>
	/// Indicates we could not match the character set.
	/// </summary>
	Other = 0,

	/// <summary>
	/// Member of the Latin character set.
	/// </summary>
	Standard = 1,

	/// <summary>
	/// Member of a symbolic character set.
	/// </summary>
	Symbolic = 2,

	/// <summary>
	/// Member of a character set which supports glyphs.
	/// </summary>
	Glyph = 3
}
