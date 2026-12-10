// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT License. See LICENSE in the project root for license information.
// MUX Reference TextDrawingContext.h, tag winui3/release/2.4.0, commit e8442d07a

#nullable enable

using System;
using Windows.Foundation;

namespace Microsoft.UI.Xaml.Documents.RichTextServices;

/// <summary>
/// Describes text visual content using draw commands. It is actually storing a
/// set of rendering instructions that will later be used by the graphics system.
/// </summary>
internal abstract class TextDrawingContext
{
	// TODO Uno: DrawGlyphRun (an FssGlyphRun) and the DWrite-typed DrawGlyphs overload (cluster map,
	// shaping properties, IFssFontFace) are not ported: the Skia engine shapes and records whole lines,
	// so glyph runs never reach the drawing context.

	// Generates rendering data for a line. (underline / strikethrough)
	public abstract void DrawLine(
		Point position,
		double width,
		double thickness,
		byte bidirectionalLevel,
		WeakReference<DependencyObject>? brushSource,
		Rect? clipRect);

	// Clears all rendering data.
	public abstract void Clear();

	// Determines whether rendering data has been already populated.
	public abstract bool HasRenderingData { get; }

	// Sets line parameters.
	public abstract void SetLineInfo(
		double viewportWidth,
		bool invertHorizontalAxis,
		double yOffset,
		double verticalAdvance);

	// Sets whether color fonts should be enabled for text drawing operations.
	public abstract void SetIsColorFontEnabled(bool isColorFontEnabled);

	// Sets the palette index to use for color glyphs if color fonts are enabled.
	public abstract void SetColorFontPaletteIndex(uint colorFontPaletteIndex);
}
