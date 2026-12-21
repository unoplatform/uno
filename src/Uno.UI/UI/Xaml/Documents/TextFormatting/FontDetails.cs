#nullable enable

using Uno.UI.Composition.Drawing;

namespace Microsoft.UI.Xaml.Documents.TextFormatting;

// The text layer talks only to the neutral <see cref="IFont"/> handle: it shapes runs (<see cref="IFont.Shape"/>),
// serves metrics/coverage, and turns glyphs into drawables. The shaper (HarfBuzz) is an implementation detail of the
// handle, so nothing here references a Skia or HarfBuzz type. Font resolution (family/style → handle) is owned by the
// backend's <see cref="IFontProvider"/>.
internal record FontDetails(IFont FontHandle, float FontSize, float FontScaleX)
{
	// CCompositeFontFamily::DetermineDefaultLineMetrics: lineSpacing = LineGap + Ascent + Descent, baseline = Ascent,
	// so the line gap sits below the descent.
	internal float LineHeight => GetLineHeight(includeLineGap: true);

	// A font picked by font fallback. WinUI takes a line's metrics from the declared family only; Uno still lets a
	// fallback font's ascent and descent enter the line, but not its line gap.
	internal bool IsFallback { get; init; }

	// WinUI's TextBox, PasswordBox and RichEditBox lay text out with RichEdit, which leaves the line gap out.
	internal float GetLineHeight(bool includeLineGap)
		=> FontHandle.Descent - FontHandle.Ascent + (includeLineGap && !IsFallback ? FontHandle.LineGap : 0);

	// CCompositeFontFamily::GetTextLineBoundsMetrics — returns the baseline and line spacing for this
	// font constrained by TextLineBounds. Full yields the unconstrained metrics.
	internal (float baseline, float lineSpacing) GetTextLineBoundsMetrics(TextLineBounds textLineBounds, bool includeLineGap = true)
	{
		var baseline = -FontHandle.Ascent;
		var lineSpacing = GetLineHeight(includeLineGap);
		var capHeight = FontHandle.CapHeight;

		return textLineBounds switch
		{
			TextLineBounds.TrimToCapHeight => (capHeight, lineSpacing - baseline + capHeight),
			TextLineBounds.TrimToBaseline => (baseline, baseline),
			TextLineBounds.Tight => (capHeight, capHeight),
			_ => (baseline, lineSpacing),
		};
	}

	internal static FontDetails Create(IFont fontHandle, float fontSize) => new(fontHandle, fontSize, 1.0f);

	internal static FontDetails CreateFallback(IFont fontHandle, float fontSize) => new(fontHandle, fontSize, 1.0f) { IsFallback = true };
}
