using System;
using System.Text;
using Microsoft.UI.Xaml.Markup;
using Uno.Extensions;
using Uno.UI.Dispatching;

namespace Microsoft.UI.Xaml.Documents
{
	[ContentProperty(Name = nameof(Text))]
	public partial class Run : Inline
	{
		#region Text Dependency Property

		public string Text
		{
			get { return (string)GetValue(TextProperty); }
			set { SetValue(TextProperty, value); }
		}

		public static DependencyProperty TextProperty { get; } =
			DependencyProperty.Register(
				"Text",
				typeof(string),
				typeof(Run),
				new FrameworkPropertyMetadata(
					defaultValue: string.Empty,
					propertyChangedCallback: (s, e) => ((Run)s).OnTextChanged()
				)
			);

		public void OnTextChanged()
		{
			OnTextChangedPartial();
			// The run's length feeds every ancestor's cached position counts, so drop those first.
			MarkDirty();
			InvalidateInlines(true);
		}

		partial void OnTextChangedPartial();

		#endregion

		protected override void OnForegroundChanged()
		{
			base.OnForegroundChanged();
			InvalidateInlinesForForegroundChange();
		}

		protected override void OnFontFamilyChanged()
		{
			base.OnFontFamilyChanged();
			InvalidateInlinesForFormatChange();
		}

		protected override void OnFontSizeChanged()
		{
			base.OnFontSizeChanged();
			InvalidateInlinesForFormatChange();
		}

		protected override void OnFontStyleChanged()
		{
			base.OnFontStyleChanged();
			InvalidateInlinesForFormatChange();
		}

		protected override void OnFontStretchChanged()
		{
			base.OnFontStretchChanged();
			InvalidateInlinesForFormatChange();
		}

		protected override void OnFontWeightChanged()
		{
			base.OnFontWeightChanged();
			InvalidateInlinesForFormatChange();
		}

		protected override void OnBaseLineAlignmentChanged()
		{
			base.OnBaseLineAlignmentChanged();
			InvalidateInlinesForFormatChange();
		}

		protected override void OnCharacterSpacingChanged()
		{
			base.OnCharacterSpacingChanged();
			InvalidateInlinesForFormatChange();
		}

		protected override void OnTextDecorationsChanged()
		{
			base.OnTextDecorationsChanged();
			InvalidateInlinesForFormatChange();
		}

#nullable enable
		// RichEditBox-only formatting lives in a side-car so ordinary runs (every TextBlock.Text) carry one null reference.
		private RichRunFormat? _richFormat;

		private RichRunFormat RichFormat => _richFormat ??= new();

		internal bool HasRichFormat => _richFormat is not null;

		internal InlineObjectInfo? InlineObject
		{
			get => _richFormat?.InlineObject;
			set { if (value is not null || _richFormat is not null) { RichFormat.InlineObject = value; } }
		}

		internal TextAlignment? ParagraphAlignment
		{
			get => _richFormat?.ParagraphAlignment;
			set { if (value is not null || _richFormat is not null) { RichFormat.ParagraphAlignment = value; } }
		}

		internal ParagraphLayoutInfo? ParagraphLayout
		{
			get => _richFormat?.ParagraphLayout;
			set { if (value is not null || _richFormat is not null) { RichFormat.ParagraphLayout = value; } }
		}

		internal global::Windows.UI.Color? CharacterBackground
		{
			get => _richFormat?.CharacterBackground;
			set { if (value is not null || _richFormat is not null) { RichFormat.CharacterBackground = value; } }
		}

		internal global::Microsoft.UI.Text.UnderlineType? RichEditUnderlineType
		{
			get => _richFormat?.UnderlineType;
			set { if (value is not null || _richFormat is not null) { RichFormat.UnderlineType = value; } }
		}

		internal bool IsHidden
		{
			get => _richFormat?.IsHidden ?? false;
			set { if (value || _richFormat is not null) { RichFormat.IsHidden = value; } }
		}

		internal float RichEditBaselineOffset
		{
			get => _richFormat?.BaselineOffset ?? 0;
			set { if (value != 0 || _richFormat is not null) { RichFormat.BaselineOffset = value; } }
		}

		internal float? RichEditKerningThreshold
		{
			get => _richFormat?.KerningThreshold;
			set { if (value is not null || _richFormat is not null) { RichFormat.KerningThreshold = value; } }
		}

		internal string? RichEditLanguageTag
		{
			get => _richFormat?.LanguageTag;
			set { if (value is not null || _richFormat is not null) { RichFormat.LanguageTag = value; } }
		}

		internal global::Microsoft.UI.Text.TextScript RichEditTextScript
		{
			get => _richFormat?.TextScript ?? global::Microsoft.UI.Text.TextScript.Default;
			set { if (value != global::Microsoft.UI.Text.TextScript.Default || _richFormat is not null) { RichFormat.TextScript = value; } }
		}

		internal bool RichEditSmallCaps
		{
			get => _richFormat?.SmallCaps ?? false;
			set { if (value || _richFormat is not null) { RichFormat.SmallCaps = value; } }
		}

		internal bool RichEditOutline
		{
			get => _richFormat?.Outline ?? false;
			set { if (value || _richFormat is not null) { RichFormat.Outline = value; } }
		}

		private sealed class RichRunFormat
		{
			public InlineObjectInfo? InlineObject;
			public TextAlignment? ParagraphAlignment;
			public ParagraphLayoutInfo? ParagraphLayout;
			public global::Windows.UI.Color? CharacterBackground;
			public global::Microsoft.UI.Text.UnderlineType? UnderlineType;
			public bool IsHidden;
			public float BaselineOffset;
			public float? KerningThreshold;
			public string? LanguageTag;
			public global::Microsoft.UI.Text.TextScript TextScript = global::Microsoft.UI.Text.TextScript.Default;
			public bool SmallCaps;
			public bool Outline;
		}

		public global::Microsoft.UI.Xaml.FlowDirection FlowDirection
		{
			get => (global::Microsoft.UI.Xaml.FlowDirection)this.GetValue(FlowDirectionProperty);
			set => this.SetValue(FlowDirectionProperty, value);
		}

		public static global::Microsoft.UI.Xaml.DependencyProperty FlowDirectionProperty { get; } =
			Microsoft.UI.Xaml.DependencyProperty.Register(
				nameof(FlowDirection), typeof(FlowDirection),
				typeof(Run),
				new FrameworkPropertyMetadata(default(FlowDirection), FrameworkPropertyMetadataOptions.Inherits, (DependencyObject dO, DependencyPropertyChangedEventArgs args) => ((Run)dO).OnFlowDirectionChanged()));

		private void OnFlowDirectionChanged() => InvalidateInlinesForFormatChange();

		/// <summary>Set by a control that lays out runs of its own and sets their direction (RichEditBox, math).</summary>
		internal bool OwnerSetsFlowDirection { get; set; }

		/// <summary>
		/// Whether the app set FlowDirection on this run, rather than it being inherited: WinUI then marks the run's
		/// direction even when it is the control's (ParagraphTextSource::GetDirectionalControl).
		/// </summary>
		internal bool HasExplicitFlowDirection
			=> !OwnerSetsFlowDirection
			&& ((DependencyObject)this).GetCurrentHighestValuePrecedence(FlowDirectionProperty)
				is not (DependencyPropertyValuePrecedences.DefaultValue or DependencyPropertyValuePrecedences.Inheritance);
#nullable disable
	}
}
