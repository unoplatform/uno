#nullable enable
using System;

namespace Uno.UI;

/// <summary>
/// Font variants preloaded at startup, used by <see cref="FeatureConfiguration.Font.PreloadedVariants"/>.
/// </summary>
/// <remarks>
/// Weight flags select upright, normal-width faces. <see cref="Italic"/> and <see cref="Condensed"/>
/// widen that selection to the italic (or oblique) and non-normal-width forms of the selected weights. At least one
/// weight flag is required: <see cref="Italic"/> or <see cref="Condensed"/> on their own preload nothing.
/// </remarks>
[Flags]
public enum FontPreloadVariants
{
	/// <summary>No font is preloaded; every face loads on first use.</summary>
	None = 0,

	Thin = 1 << 0,
	ExtraLight = 1 << 1,
	Light = 1 << 2,
	Normal = 1 << 3,
	Medium = 1 << 4,
	SemiBold = 1 << 5,
	Bold = 1 << 6,
	ExtraBold = 1 << 7,
	Black = 1 << 8,

	/// <summary>The upright, normal-width face of every weight.</summary>
	AllWeights = Thin | ExtraLight | Light | Normal | Medium | SemiBold | Bold | ExtraBold | Black,

	/// <summary>Also preload the italic and oblique forms of each selected weight.</summary>
	Italic = 1 << 16,

	/// <summary>Also preload the non-normal widths (condensed and expanded) of each selected weight.</summary>
	Condensed = 1 << 17,

	/// <summary>Every variant declared by the font manifest.</summary>
	All = ~0,
}
