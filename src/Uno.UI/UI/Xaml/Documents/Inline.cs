using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using Microsoft.UI.Xaml.Controls;
using Windows.UI.Text;
using Microsoft.UI.Xaml.Documents.TextFormatting;
using Uno.UI.Dispatching;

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
					textBlock.InvalidateInlines(updateText, inherited);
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

		// A brush only colors what is drawn: RichTextBlock repaints with the new brush and keeps its layouts, as WinUI's
		// CRichTextBlock::OnContentChanged only re-renders for a Foreground change. TextBlock lays its inlines out again.
		private protected void InvalidateInlinesForForegroundChange()
		{
			switch (this.GetParent())
			{
				case Span span:
					span.InvalidateInlinesForForegroundChange();
					break;
				case Block block:
					block.InvalidateForeground();
					break;
				default:
					InvalidateInlinesForFormatChange();
					break;
			}
		}

		// CTextElement::SetValue -> MarkDirty: a value set on or cleared from this element, as opposed to one it only
		// inherits, is a content change. ClearValue takes that path too, even when the element inherits a value again.
		internal override void OnPropertyChanged2(DependencyPropertyChangedEventArgs args)
		{
			base.OnPropertyChanged2(args);

			if (args.OldPrecedence < DependencyPropertyValuePrecedences.Inheritance || args.NewPrecedence < DependencyPropertyValuePrecedences.Inheritance)
			{
				if (IsContentFormattingProperty(args.Property))
				{
					InvalidateInlines(updateText: false, inherited: false);
				}
				else
				{
					// CTextBlock::OnContentChanged takes any property, Foreground included, out of the fast path.
					GetOwningTextBlock()?.OnContentChanged();
				}
			}
		}

		private TextBlock GetOwningTextBlock()
		{
			var parent = this.GetParent();
			while (parent is Span span)
			{
				parent = span.GetParent();
			}

			return parent as TextBlock;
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

		internal FontDetails FontInfo
		{
			get
			{
				if (_fontInfo is null)
				{
					var scaledSize = Uno.UI.Xaml.Core.TextScaleHelper.GetScaledFontSize(FontSize, Uno.UI.Xaml.Core.CoreServices.Instance.FontScale, IsTextScaleFactorEnabled && !Uno.UI.FeatureConfiguration.Font.IgnoreTextScaleFactor);
					var (details, task) = FontDetailsCache.GetFont(FontFamily?.Source, (float)scaledSize, FontWeight, FontStretch, FontStyle);
					if (task.IsCompletedSuccessfully)
					{
						_fontInfo = task.Result;
					}
					else
					{
						task.ContinueWith(_ =>
						{
							NativeDispatcher.Main.Enqueue(OnFontLoaded);
						});
						_fontInfo = details;
					}
				}

				return _fontInfo;
			}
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

		private void InvalidateFontInfo() => _fontInfo = null;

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
		internal virtual void InvalidateTextScaleFontInfo() => _fontInfo = null;
#nullable disable

	}
}
