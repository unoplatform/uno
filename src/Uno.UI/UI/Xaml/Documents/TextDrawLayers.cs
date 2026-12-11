#nullable enable

using System;

namespace Microsoft.UI.Xaml.Documents;

/// <summary>
/// The layers of a text's drawing, in the order a recording draws them: every layer of every line is over the layers below
/// it, whatever line it belongs to (WinUI's order: <c>D2DTextDrawingContext::HWRender</c> draws the decoration lines, then
/// the glyph runs, then the images).
/// </summary>
[Flags]
internal enum TextDrawLayers
{
	/// <summary>Run backgrounds, the high-contrast backplate, selection and highlighter fills.</summary>
	Fills = 1,

	/// <summary>Underlines and strikethroughs.</summary>
	Decorations = 2,

	/// <summary>The glyph runs.</summary>
	Glyphs = 4,

	/// <summary>Tab leaders, list markers, inline images and composition underlines.</summary>
	Top = 8,

	/// <summary>The caret, over everything else.</summary>
	Caret = 16,

	All = Fills | Decorations | Glyphs | Top | Caret,
}
