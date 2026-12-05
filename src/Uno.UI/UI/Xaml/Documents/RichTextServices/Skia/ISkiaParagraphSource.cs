// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT License. See LICENSE in the project root for license information.

#nullable enable

namespace Microsoft.UI.Xaml.Documents.RichTextServices;

/// <summary>
/// Uno-specific bridge between a <see cref="TextSource"/> and the Skia
/// <see cref="ParsedText"/> engine. WinUI feeds the line formatter character
/// runs one at a time; Uno's ParsedText lays out a whole paragraph in a single
/// pass from its leaf inlines, so the Uno text source exposes that input here.
/// </summary>
internal interface ISkiaParagraphSource
{
	// The pre-order leaf inlines of the paragraph, as consumed by ParsedText.
	Inline[] GetLeafInlines();

	// The default line height (the line height of the paragraph's default font), used
	// when the paragraph is empty.
	float DefaultLineHeight { get; }

	// The resolved line height for the paragraph (0 = automatic).
	float LineHeight { get; }

	// The resolved line stacking strategy for the paragraph.
	LineStackingStrategy LineStackingStrategy { get; }

	// Creates and formats the ObjectRun of an InlineUIContainer, measuring its child against the embedded element host.
	// Like WinUI's GetTextRun it is only called for objects the layout reaches, so a continuation never formats (and
	// re-hosts) the objects of a previous link.
	(ObjectRun Run, ObjectRunMetrics Metrics)? FormatInlineObject(InlineUIContainer container, float paragraphWidth);
}
