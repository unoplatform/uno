using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using Microsoft.UI.Xaml.Controls;
using Windows.UI.Text;
using Microsoft.UI.Xaml.Documents.TextFormatting;
using Uno.UI.Dispatching;
using FontWeights = Microsoft.UI.Text.FontWeights;

namespace Microsoft.UI.Xaml.Documents
{
	public partial class Inline : TextElement
	{
		protected Inline()
		{
		}

		internal void InvalidateInlines(bool updateText) => InvalidateInlines(updateText, inherited: false);

		internal void InvalidateInlines(bool updateText, bool inherited)
		{
			switch (this.GetParent())
			{
				case Span span:
					span.InvalidateInlines(updateText, inherited);
					break;
				case TextBlock textBlock:
					textBlock.InvalidateInlines(updateText);
					break;
				case Block block:
					block.InvalidateInlines(contentChanged: !inherited);
					break;
				default:
					break;
			}
		}

		// CUIElement::MarkInheritedPropertyDirty walks only GetChildren(), so an inherited formatting change
		// on the owning RichTextBlock never reaches CTextElement::MarkDirty -> CRichTextBlock::OnContentChanged;
		// the owner just runs its own InvalidateContent. Whether the change is also a content change is decided
		// in OnPropertyChanged2, which knows where the value came from.
		private protected void InvalidateInlinesForFormatChange() => InvalidateInlines(updateText: false, inherited: true);

		// CTextElement::SetValue -> MarkDirty: a value set on or cleared from this element, as opposed to one it only
		// inherits, is a content change. ClearValue takes that path too, even when the element inherits a value again.
		internal override void OnPropertyChanged2(DependencyPropertyChangedEventArgs args)
		{
			base.OnPropertyChanged2(args);

			if (IsContentFormattingProperty(args.Property) &&
				(args.OldPrecedence < DependencyPropertyValuePrecedences.Inheritance || args.NewPrecedence < DependencyPropertyValuePrecedences.Inheritance))
			{
				InvalidateInlines(updateText: false, inherited: false);
			}
		}

		// CRichTextBlock::OnContentChanged only re-renders for a Foreground change.
		private static bool IsContentFormattingProperty(DependencyProperty property)
			=> property == FontFamilyProperty
			|| property == FontSizeProperty
			|| property == FontStyleProperty
			|| property == FontStretchProperty
			|| property == FontWeightProperty
			|| property == CharacterSpacingProperty
			|| property == TextDecorationsProperty
			|| property == IsTextScaleFactorEnabledProperty
			|| property == BaseLineAlignmentProperty
			|| property == Run.FlowDirectionProperty;

#nullable enable
		private FontDetails? _fontInfo;

		internal FontDetails FontInfo => _fontInfo ??= GetFontInfo(FontWeight, FontStretch, FontStyle);

		private FontDetails? _lineMetricsFontInfo;

		// CCompositeFontFamily::DetermineDefaultLineMetrics: a line's metrics come from the declared family's regular
		// face, whatever weight, style or fallback font draws the text.
		internal FontDetails LineMetricsFontInfo
			=> FontWeight.Weight == FontWeights.Normal.Weight && FontStretch == FontStretch.Normal && FontStyle == FontStyle.Normal
				? FontInfo
				: _lineMetricsFontInfo ??= GetFontInfo(FontWeights.Normal, FontStretch.Normal, FontStyle.Normal);

		private FontDetails GetFontInfo(FontWeight weight, FontStretch stretch, FontStyle style)
		{
			var scaledSize = Uno.UI.Xaml.Core.TextScaleHelper.GetScaledFontSize(FontSize, Uno.UI.Xaml.Core.CoreServices.Instance.FontScale, IsTextScaleFactorEnabled && !Uno.UI.FeatureConfiguration.Font.IgnoreTextScaleFactor);
			var (details, task) = FontDetailsCache.GetFont(FontFamily?.Source, (float)scaledSize, weight, stretch, style);
			if (task.IsCompletedSuccessfully)
			{
				return task.Result;
			}

			task.ContinueWith(_ =>
			{
				NativeDispatcher.Main.Enqueue(OnFontLoaded);
			});
			return details;
		}

		internal float LineHeight => FontInfo.LineHeight;

		internal float AboveBaselineHeight => -FontInfo.FontHandle.Ascent;

		internal float BelowBaselineHeight => FontInfo.FontHandle.Descent;

		protected override void OnFontFamilyChanged()
		{
			base.OnFontFamilyChanged();
			InvalidateInlinesForFormatChange();
			InvalidateFontInfo();
		}

		protected override void OnFontStyleChanged()
		{
			base.OnFontStyleChanged();
			InvalidateInlinesForFormatChange();
			InvalidateFontInfo();
		}

		protected override void OnFontStretchChanged()
		{
			base.OnFontStretchChanged();
			InvalidateInlinesForFormatChange();
			InvalidateFontInfo();
		}

		protected override void OnFontWeightChanged()
		{
			base.OnFontWeightChanged();
			InvalidateInlinesForFormatChange();
			InvalidateFontInfo();
		}

		protected override void OnFontSizeChanged()
		{
			base.OnFontSizeChanged();
			InvalidateInlinesForFormatChange();
			InvalidateFontInfo();
		}

		private void InvalidateFontInfo() => (_fontInfo, _lineMetricsFontInfo) = (null, null);

		private protected override void OnIsTextScaleFactorEnabledChanged()
		{
			base.OnIsTextScaleFactorEnabledChanged();
			InvalidateFontInfo();
			InvalidateInlinesForFormatChange();
		}

		/// <summary>
		/// Invalidates the cached font info due to a text scale factor change.
		/// Called from CoreServices.RecursiveInvalidateTextScale().
		/// </summary>
		internal virtual void InvalidateTextScaleFontInfo() => InvalidateFontInfo();
#nullable disable

	}
}
