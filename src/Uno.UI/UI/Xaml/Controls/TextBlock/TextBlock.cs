#pragma warning disable CS0109

using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Collections.Specialized;
using System.Linq;
using Uno.Disposables;
using Uno.Extensions;
using Microsoft.UI.Xaml.Documents;
using Microsoft.UI.Xaml;
using Uno.UI.DataBinding;
using Uno.UI;
using Uno.UI.Helpers;
using Uno.UI.Helpers.Boxes;
using System.Collections;
using System.Diagnostics;
using Microsoft.UI.Xaml.Markup;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Text;
using Windows.UI.Text;
using Windows.Foundation;
using Windows.UI.Input;
using Microsoft.UI.Input;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Automation.Peers;
using Uno;
using Uno.Foundation.Logging;

using RadialGradientBrush = Microsoft.UI.Xaml.Media.RadialGradientBrush;
using Uno.UI.Xaml;
using Uno.UI.Xaml.Input;
using Microsoft.UI.Composition;
using System.Numerics;
using Windows.ApplicationModel.DataTransfer;
using Windows.System;
using Microsoft.UI.Xaml.Documents.BlockLayout;
using Microsoft.UI.Xaml.Documents.TextFormatting;
using Uno.UI.Dispatching;
using Uno.UI.Xaml.Media;
using Uno.UI.Xaml.Core.Scaling;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Internal;

namespace Microsoft.UI.Xaml.Controls
{
	[ContentProperty(Name = nameof(Inlines))]
	public partial class TextBlock : FrameworkElement, IThemeChangeAware, IBlock, UnicodeText.IFontCacheUpdateListener, ITextSelectionGripperHost, ISelectedTextSource, IScrollContentOffsetObserver
	{
		private InlineCollection _inlines;
		private string _inlinesText; // Text derived from the content of Inlines
		private IDisposable _foregroundBrushChangedSubscription;

		// Pointer state for text selection, kept in the lazy selection state as the other pointer fields.
		private bool _isPressed
		{
			get => _selectionState?.IsPressed ?? false;
			set
			{
				if (value || _selectionState is not null)
				{
					EnsureSelectionState().IsPressed = value;
				}
			}
		}

		// stores the selection before a mouse press so that it's restored on pointer cancellation
		private Range _selectionOnPointerPressed
		{
			get => _selectionState?.SelectionOnPointerPressed ?? default;
			set
			{
				if (value != default || _selectionState is not null)
				{
					EnsureSelectionState().SelectionOnPointerPressed = value;
				}
			}
		}

		private Hyperlink HyperlinkOver
		{
			get => _selectionState?.HyperlinkOver;
			set
			{
				if (HyperlinkOver != value)
				{
					EnsureSelectionState().HyperlinkOver = value;
					UpdateProtectedCursor();
				}
			}
		}

		private bool _subscribeToPointerEvents;

		private Action _foregroundChanged;

		private Run _reusableRun;
		private bool _skipInlinesChangedTextSetter;
		private Range _selection;

		// end can be less than or equal to start when the selection starts ahead and then goes back
		// see the selection in TextBox.skia.cs for more info
		internal Range Selection
		{
			get => _selection;
			set
			{
#if __SKIA__
				// Hit-tests read the layout, which only the next measure rebuilds after a text change: keep the selection
				// inside the current text, whatever layout it came from. A TextBox manages its own display block's selection.
				if (OwningTextBox is null)
#endif
				{
					value = new Range(Math.Min(value.start, Text.Length), Math.Min(value.end, Text.Length));
				}

				if (_selection != value)
				{
					_selection = value;
					OnSelectionChanged();
				}
			}
		}

		partial void OnSelectionChanged();

		/// <summary>
		/// Called from OnPointerReleased to handle SelectionFlyout visibility updates.
		/// Implemented in TextBlock.skia.cs.
		/// </summary>
		partial void OnPointerReleasedForSelectionFlyout(PointerRoutedEventArgs e);

#if !UNO_REFERENCE_API
		public TextBlock()
		{
			IFrameworkElementHelper.Initialize(this);
			UpdateLastUsedTheme();

			_hyperlinks.CollectionChanged += HyperlinksOnCollectionChanged;

			InitializeProperties();

			InitializePartial();
		}

		/// <summary>
		/// Calls On[Property]Changed for most DPs to ensure the values are correctly applied to the native control
		/// </summary>
		private void InitializeProperties()
		{
			OnForegroundChanged();
			OnFontFamilyChanged();
			OnFontWeightChanged();
			OnFontStyleChanged();
			OnFontSizeChanged();
			OnTextTrimmingChanged();
			OnTextWrappingChanged();
			OnMaxLinesChanged();
			OnTextAlignmentChanged();
			OnTextChanged(string.Empty, Text);
		}
#endif

		#region Inlines

		/// <summary>
		/// Gets an InlineCollection containing the top-level Inline elements that comprise the contents of the TextBlock.
		/// </summary>
		/// <remarks>
		/// Accessing this property initializes an InlineCollection, whose content will be synchronized with the Text.
		/// This can have a significant impact on performance. Only access this property if absolutely necessary.
		/// </remarks>
		public InlineCollection Inlines
		{
			get
			{
				if (_inlines == null)
				{
					_inlines = new InlineCollection(this);
					UpdateInlines(Text);

					SetupInlines();
				}

				return _inlines;
			}
		}

		partial void SetupInlines();

		// The inlines if something asked for them: a label made from Text alone may never have.
		internal InlineCollection InlinesIfCreated => _inlines;

		internal void InvalidateInlines(bool updateText) => InvalidateInlines(updateText, knownText: null);

		/// <summary>The owning editor's IME composition changed: its underline is drawn again, banded or not.</summary>
		internal void InvalidateComposition()
		{
			InvalidateInlines(false);
			TextBandHost.Find(Visual)?.UpdateComposition(this);
		}

		internal void InvalidateInlines(
			string knownText,
			IReadOnlyList<Inline> removed,
			IReadOnlyList<Inline> inserted)
			=> InvalidateInlines(updateText: true, knownText, removed, inserted);

		internal void InvalidateInlinesWithoutTextUpdate(
			IReadOnlyList<Inline> removed,
			IReadOnlyList<Inline> inserted)
			=> InvalidateInlines(updateText: false, knownText: null, removed, inserted);

		/// <summary>An inline's brush changed: the text is drawn again, but no position moves.</summary>
		internal void InvalidateInlinesForBrush() => InvalidateInlines(updateText: false, knownText: null, brushOnly: true);

		private void InvalidateInlines(
			bool updateText,
			string knownText,
			IReadOnlyList<Inline> removed = null,
			IReadOnlyList<Inline> inserted = null,
			bool brushOnly = false)
		{
			// A formatting change (updateText false, no inline added or removed) keeps every position on its character.
			var contentChanged = updateText || removed is not null && inserted is not null;
			if (contentChanged)
			{
				// Text callbacks and hyperlink discovery must observe the final flattened inline tree.
				Inlines.InvalidateTraversedTree();
			}

			if (updateText)
			{
				if (knownText is not null)
				{
					_inlinesText = knownText;
				}
				else if (Inlines.Count == 1 && Inlines[0] is Run run)
				{
					_inlinesText = run.Text;
				}
				else
				{
					_inlinesText = string.Concat(Inlines.Select(InlineExtensions.GetText));
				}

				if (!_skipInlinesChangedTextSetter)
				{
					Text = _inlinesText;
				}

				if (removed is null || inserted is null)
				{
					UpdateHyperlinks();
				}
				else
				{
					UpdateHyperlinks(removed, inserted);
				}
			}
			else if (removed is not null && inserted is not null)
			{
				UpdateHyperlinks(removed, inserted);
			}

			if (contentChanged && _selectionState is { } selectionState)
			{
				selectionState.View?.OnContentChanged();
				selectionState.SelectedPositions = null;
			}

			OnInlinesChangedPartial();
			InvalidateTextBlock(layoutChanged: !brushOnly);
		}

		partial void OnInlinesChangedPartial();

		#endregion

		#region FontStyle Dependency Property

		public FontStyle FontStyle
		{
			get => (FontStyle)GetValue(FontStyleProperty);
			set => SetValue(FontStyleProperty, value);
		}

		public static DependencyProperty FontStyleProperty { get; } =
			DependencyProperty.Register(
				"FontStyle",
				typeof(FontStyle),
				typeof(TextBlock),
				new FrameworkPropertyMetadata(
					defaultValue: FontStyle.Normal,
					options: FrameworkPropertyMetadataOptions.Inherits | FrameworkPropertyMetadataOptions.AffectsMeasure,
					propertyChangedCallback: (s, e) => ((TextBlock)s).OnFontStyleChanged()
				)
			);

		private void OnFontStyleChanged()
		{
			OnFontStyleChangedPartial();
			InvalidateTextBlock();
		}

		partial void OnFontStyleChangedPartial();

		#endregion

		#region FontStretch Dependency Property

		[GeneratedDependencyProperty(ChangedCallbackName = nameof(OnFontStretchChanged), DefaultValue = FontStretch.Normal, Options = FrameworkPropertyMetadataOptions.Inherits | FrameworkPropertyMetadataOptions.AffectsMeasure)]
		public partial FontStretch FontStretch { get; set; }

		private void OnFontStretchChanged()
		{
			OnFontStretchChangedPartial();
			InvalidateTextBlock();
		}

		partial void OnFontStretchChangedPartial();

		#endregion

		#region TextWrapping Dependency Property

		public TextWrapping TextWrapping
		{
			get => (TextWrapping)GetValue(TextWrappingProperty);
			set => SetValue(TextWrappingProperty, value);
		}

		public static DependencyProperty TextWrappingProperty { get; } =
			DependencyProperty.Register(
				"TextWrapping",
				typeof(TextWrapping),
				typeof(TextBlock),
				new FrameworkPropertyMetadata(
					defaultValue: TextWrapping.NoWrap,
					options: FrameworkPropertyMetadataOptions.AffectsMeasure,
					propertyChangedCallback: (s, e) => ((TextBlock)s).OnTextWrappingChanged()
				)
			);

		private void OnTextWrappingChanged()
		{
			OnTextWrappingChangedPartial();
			InvalidateTextBlock();
		}

		partial void OnTextWrappingChangedPartial();

		#endregion

		#region FontWeight Dependency Property

		public FontWeight FontWeight
		{
			get => (FontWeight)GetValue(FontWeightProperty);
			set => SetValue(FontWeightProperty, value);
		}

		public static DependencyProperty FontWeightProperty { get; } =
			DependencyProperty.Register(
				"FontWeight",
				typeof(FontWeight),
				typeof(TextBlock),
				new FrameworkPropertyMetadata(
					defaultValue: FontWeights.Normal,
					options: FrameworkPropertyMetadataOptions.Inherits | FrameworkPropertyMetadataOptions.AffectsMeasure,
					propertyChangedCallback: (s, e) => ((TextBlock)s).OnFontWeightChanged()
				)
			);

		private void OnFontWeightChanged()
		{
			OnFontWeightChangedPartial();
			InvalidateTextBlock();
		}

		partial void OnFontWeightChangedPartial();

		#endregion

		#region Text Dependency Property

		public
			string Text
		{
			get { return (string)GetValue(TextProperty); }
			set { SetValue(TextProperty, value); }
		}

		public static DependencyProperty TextProperty { get; } =
			DependencyProperty.Register(
				"Text",
				typeof(string),
				typeof(TextBlock),
				new FrameworkPropertyMetadata(
					defaultValue: string.Empty,
					coerceValueCallback: CoerceText,
					options: FrameworkPropertyMetadataOptions.AffectsMeasure,
					propertyChangedCallback: (s, e) =>
						((TextBlock)s).OnTextChanged((string)e.OldValue, (string)e.NewValue)
				)
			);

		internal static object CoerceText(DependencyObject dependencyObject, object baseValue, DependencyPropertyValuePrecedences _) =>
			baseValue is string
				? baseValue
				: string.Empty;

		protected virtual void OnTextChanged(string oldValue, string newValue)
		{
			UpdateInlines(newValue);

#if __SKIA__
			if (OwningTextBox is null)
#endif
			{
				// On skia, we don't want to set the selection here in case TextBox is managing the selection.
				// A drag in progress belongs to the previous text: end it. WinUI does so for Text; for an Inlines or Run change it
				// keeps extending from offset 0.
				_isPressed = false;
				_selectionOnPointerPressed = default;
				Selection = new Range(0, 0);
			}

			OnTextChangedPartial();
			InvalidateTextBlock();

			// When a TextBlock with LiveSetting (Polite/Assertive) has its text changed,
			// raise LiveRegionChanged so screen readers announce the new content.
			// In WinUI3, the OS UIA framework monitors content changes on live region
			// elements automatically. We replicate that behavior here.
			if (AutomationProperties.GetLiveSetting(this) != AutomationLiveSetting.Off)
			{
				AutomationHelper.RaiseEventIfListener(this, AutomationEvents.LiveRegionChanged);
			}

			RaiseAutomationNameChangedIfNeeded(oldValue, newValue);
		}

		partial void OnTextChangedPartial();

		/// <summary>
		/// When the TextBlock's accessible name is derived from its <see cref="Text"/> (i.e. no
		/// explicit <see cref="AutomationProperties.NameProperty"/> overrides it), a runtime Text
		/// change also changes the accessible name. UI Automation must be notified so assistive
		/// technologies (and the semantic DOM on Skia-WASM) re-read the name; otherwise the
		/// accessibility tree keeps the stale name. In WinUI3 the OS UIA framework derives and
		/// re-evaluates the Name from the text automatically — we replicate that here.
		/// </summary>
		private void RaiseAutomationNameChangedIfNeeded(string oldValue, string newValue)
		{
#if __SKIA__
			// Only the accessible-name-from-Text case matters: an explicit AutomationProperties.Name
			// takes precedence in GetNameCore and is already routed via OnNamePropertyChanged, so
			// raising here would be redundant (and would report an unchanged name).
			if (!string.IsNullOrEmpty(AutomationProperties.GetName(this)))
			{
				return;
			}

			// AutomationProperties.LabeledBy also overrides the Text-derived name. When it's set,
			// the accessible name comes from the labeller (which didn't change with our Text), so
			// reporting (oldText -> newText) here would emit a bogus name-change notification.
			if (AutomationProperties.GetLabeledBy(this) is not null)
			{
				return;
			}

			var listener = AutomationPeer.AutomationPeerListener;
			if (listener?.ListenerExistsHelper(AutomationEvents.PropertyChanged) != true)
			{
				return;
			}

			if (GetOrCreateAutomationPeer() is { } peer)
			{
				// Confirm the peer's resolved name truly tracks Text (e.g. ContentPresenter / inline
				// composition could divert it). If not, oldValue/newValue would not be valid old/new
				// accessible names and we'd emit a misleading event.
				var newName = peer.GetName() ?? string.Empty;
				var newText = newValue ?? string.Empty;
				if (!string.Equals(newName, newText, StringComparison.Ordinal))
				{
					return;
				}

				listener.NotifyPropertyChangedEvent(peer, AutomationElementIdentifiers.NameProperty, oldValue ?? string.Empty, newName);
			}
#endif
		}

		#endregion

		#region FontFamily Dependency Property

		public FontFamily FontFamily
		{
			get => (FontFamily)GetValue(FontFamilyProperty);
			set => SetValue(FontFamilyProperty, value);
		}

		public static DependencyProperty FontFamilyProperty { get; } =
			DependencyProperty.Register(
				"FontFamily",
				typeof(FontFamily),
				typeof(TextBlock),
				new FrameworkPropertyMetadata(
					defaultValue: FontFamily.Default,
					options: FrameworkPropertyMetadataOptions.Inherits | FrameworkPropertyMetadataOptions.AffectsMeasure,
					propertyChangedCallback: (s, e) => ((TextBlock)s).OnFontFamilyChanged()
				)
			);

		private void OnFontFamilyChanged()
		{
			OnFontFamilyChangedPartial();
			InvalidateTextBlock();
		}

		partial void OnFontFamilyChangedPartial();

		#endregion

		#region FontSize Dependency Property

		public double FontSize
		{
			get => (double)GetValue(FontSizeProperty);
			set => SetValue(FontSizeProperty, Boxer.Box(value));
		}

		public static DependencyProperty FontSizeProperty { get; } =
			DependencyProperty.Register(
				"FontSize",
				typeof(double),
				typeof(TextBlock),
				new FrameworkPropertyMetadata(
					defaultValue: 14.0,
					options: FrameworkPropertyMetadataOptions.Inherits | FrameworkPropertyMetadataOptions.AffectsMeasure,
					propertyChangedCallback: (s, e) => ((TextBlock)s).OnFontSizeChanged()
				)
			);

		private void OnFontSizeChanged()
		{
			OnFontSizeChangedPartial();
			InvalidateTextBlock();
		}

		partial void OnFontSizeChangedPartial();

		#endregion

		#region IsTextScaleFactorEnabled Dependency Property

		public bool IsTextScaleFactorEnabled
		{
			get => (bool)GetValue(IsTextScaleFactorEnabledProperty);
			set => SetValue(IsTextScaleFactorEnabledProperty, value);
		}

		public static DependencyProperty IsTextScaleFactorEnabledProperty { get; } =
			DependencyProperty.Register(
				nameof(IsTextScaleFactorEnabled),
				typeof(bool),
				typeof(TextBlock),
				new FrameworkPropertyMetadata(
					defaultValue: BoolBoxes.True,
					options: FrameworkPropertyMetadataOptions.Inherits | FrameworkPropertyMetadataOptions.AffectsMeasure
				)
			);

		#endregion

		#region MaxLines Dependency Property

		public int MaxLines
		{
			get => (int)GetValue(MaxLinesProperty);
			set => SetValue(MaxLinesProperty, Boxer.Box(value));
		}

		public static DependencyProperty MaxLinesProperty { get; } =
			DependencyProperty.Register(
				"MaxLines",
				typeof(int),
				typeof(TextBlock),
				new FrameworkPropertyMetadata(
					defaultValue: IntBoxes.Zero,
					options: FrameworkPropertyMetadataOptions.AffectsMeasure,
					propertyChangedCallback: (s, e) => ((TextBlock)s).OnMaxLinesChanged()
				)
			);

		private void OnMaxLinesChanged()
		{
			OnMaxLinesChangedPartial();
			InvalidateTextBlock();
		}

		partial void OnMaxLinesChangedPartial();

		#endregion

		#region TextTrimming Dependency Property

		public TextTrimming TextTrimming
		{
			get => (TextTrimming)GetValue(TextTrimmingProperty);
			set => SetValue(TextTrimmingProperty, value);
		}

		public static DependencyProperty TextTrimmingProperty { get; } =
			DependencyProperty.Register(
				"TextTrimming",
				typeof(TextTrimming),
				typeof(TextBlock),
				new FrameworkPropertyMetadata(
					defaultValue: TextTrimming.None,
					options: FrameworkPropertyMetadataOptions.AffectsMeasure,
					propertyChangedCallback: (s, e) => ((TextBlock)s).OnTextTrimmingChanged()
				)
			);

		private void OnTextTrimmingChanged()
		{
			OnTextTrimmingChangedPartial();
			InvalidateTextBlock();
		}

		partial void OnTextTrimmingChangedPartial();

		#endregion

		#region Foreground Dependency Property

		public
			Brush Foreground
		{
			get => (Brush)GetValue(ForegroundProperty);
			set
			{
				if (value is SolidColorBrush || value is GradientBrush || value is RadialGradientBrush || value is null)
				{
					SetValue(ForegroundProperty, value);
				}
				else
				{
					throw new NotSupportedException("Only SolidColorBrush or GradientBrush's FallbackColor are supported.");
				}
			}
		}

		public static DependencyProperty ForegroundProperty { get; } =
			DependencyProperty.Register(
				"Foreground",
				typeof(Brush),
				typeof(TextBlock),
				new FrameworkPropertyMetadata(
					defaultValue: SolidColorBrushHelper.Black,
					options: FrameworkPropertyMetadataOptions.Inherits,
					propertyChangedCallback: (s, e) => ((TextBlock)s).Subscribe((Brush)e.OldValue, (Brush)e.NewValue)
				)
			);

		private void Subscribe(Brush oldValue, Brush newValue)
		{
			var newOnInvalidateRender = _foregroundChanged ?? (() => OnForegroundChanged());

			_foregroundBrushChangedSubscription?.Dispose();
			_foregroundBrushChangedSubscription = Brush.SetupBrushChanged(newValue, ref _foregroundChanged, newOnInvalidateRender);
			TextBrushes.OnOwnerForegroundChanged(this);
		}

		private void OnForegroundChanged() => OnForegroundChanged(layoutChanged: false);

		private void OnForegroundChanged(bool layoutChanged)
		{
			// The try-catch here is primarily for the benefit of Android. This callback is raised when (say) the brush color changes,
			// which may happen when the system theme changes from light to dark. For app-level resources, a large number of views may
			// be subscribed to changes on the brush, including potentially some that have been removed from the visual tree, collected
			// on the native side, but not yet collected on the managed side (for Xamarin targets).

			// On Android, in practice this could result in ObjectDisposedExceptions when calling RequestLayout(). The try/catch is to
			// ensure that callbacks are correctly raised for remaining views referencing the brush which *are* still live in the visual tree.
			try
			{
				OnForegroundChangedPartial();
				InvalidateTextBlock(layoutChanged);
			}
			catch (Exception e)
			{
				if (this.Log().IsEnabled(LogLevel.Debug))
				{
					this.Log().LogDebug($"Failed to invalidate for brush changed: {e}");
				}
			}
		}

		partial void OnForegroundChangedPartial();

		#endregion

		#region IsTextSelectionEnabled Dependency Property

#if !__SKIA__
		[NotImplemented("IS_UNIT_TESTS", "__NETSTD_REFERENCE__")]
#endif
		public bool IsTextSelectionEnabled
		{
			get => (bool)GetValue(IsTextSelectionEnabledProperty);
			set => SetValue(IsTextSelectionEnabledProperty, value);
		}

#if !__SKIA__
		[NotImplemented("IS_UNIT_TESTS", "__NETSTD_REFERENCE__")]
#endif
		public static DependencyProperty IsTextSelectionEnabledProperty { get; } =
			DependencyProperty.Register(
				nameof(IsTextSelectionEnabled),
				typeof(bool),
				typeof(TextBlock),
				new FrameworkPropertyMetadata(
					defaultValue: BoolBoxes.False,
					propertyChangedCallback: (s, _) => ((TextBlock)s).OnIsTextSelectionEnabledChanged()
				)
			);

		private void OnIsTextSelectionEnabledChanged()
		{
			UpdateProtectedCursor();
			OnIsTextSelectionEnabledChangedPartial();
		}

		// The cursor while hovering a hyperlink takes precedence over the text-selection I-beam,
		// matching WinUI where the innermost element wins the cursor resolution.
		private void UpdateProtectedCursor() =>
			ProtectedCursor = HyperlinkOver is not null
				? InputSystemCursor.Create(InputSystemCursorShape.Hand)
				: IsTextSelectionEnabled
					? InputSystemCursor.Create(InputSystemCursorShape.IBeam)
					: null;

		partial void OnIsTextSelectionEnabledChangedPartial();

		#endregion

		#region TextAlignment Dependency Property

		[GeneratedDependencyProperty(DefaultValue = TextAlignment.Left, ChangedCallback = true, Options = FrameworkPropertyMetadataOptions.AffectsArrange, ChangedCallbackName = nameof(OnTextAlignmentChanged))]
		public new partial TextAlignment TextAlignment { get; set; }

		private void OnTextAlignmentChanged()
		{
			HorizontalTextAlignment = TextAlignment;
			OnTextAlignmentChangedPartial();
			InvalidateTextBlock();
		}

		partial void OnTextAlignmentChangedPartial();

		#endregion

		#region HorizontalTextAlignment Dependency Property

		public new TextAlignment HorizontalTextAlignment
		{
			get => (TextAlignment)GetValue(HorizontalTextAlignmentProperty);
			set => SetValue(HorizontalTextAlignmentProperty, value);
		}

		public static DependencyProperty HorizontalTextAlignmentProperty { get; } =
			DependencyProperty.Register(
				"HorizontalTextAlignment",
				typeof(TextAlignment),
				typeof(TextBlock),
				new FrameworkPropertyMetadata(
					defaultValue: TextAlignment.Left,
					FrameworkPropertyMetadataOptions.AffectsArrange,
					propertyChangedCallback: (s, e) => ((TextBlock)s).OnHorizontalTextAlignmentChanged()
				)
			);

		// This property provides the same functionality as the TextAlignment property.
		// If both properties are set to conflicting values, the last one set is used.
		// https://docs.microsoft.com/en-us/uwp/api/windows.ui.xaml.controls.textbox.horizontaltextalignment#remarks
		private void OnHorizontalTextAlignmentChanged() => TextAlignment = HorizontalTextAlignment;

		#endregion

		#region LineHeight Dependency Property

		public double LineHeight
		{
			get => (double)GetValue(LineHeightProperty);
			set => SetValue(LineHeightProperty, Boxer.Box(value));
		}

		public static DependencyProperty LineHeightProperty { get; } =
			DependencyProperty.Register(
				nameof(LineHeight),
				typeof(double),
				typeof(TextBlock),
				new FrameworkPropertyMetadata(
					DoubleBoxes.Zero,
					FrameworkPropertyMetadataOptions.AffectsMeasure,
					propertyChangedCallback: (s, e) => ((TextBlock)s).OnLineHeightChanged()));

		private void OnLineHeightChanged()
		{
			OnLineHeightChangedPartial();
			InvalidateTextBlock();
		}

		partial void OnLineHeightChangedPartial();

		#endregion

		#region TextLineBounds Dependency Property

		/// <summary>
		/// Gets or sets a value that indicates how the line box height is determined for each line of
		/// text displayed in the <see cref="TextBlock"/>.
		/// </summary>
		public TextLineBounds TextLineBounds
		{
			get => (TextLineBounds)GetValue(TextLineBoundsProperty);
			set => SetValue(TextLineBoundsProperty, value);
		}

		public static DependencyProperty TextLineBoundsProperty { get; } =
			DependencyProperty.Register(
				nameof(TextLineBounds),
				typeof(TextLineBounds),
				typeof(TextBlock),
				new FrameworkPropertyMetadata(
					defaultValue: TextLineBounds.Full,
					options: FrameworkPropertyMetadataOptions.AffectsMeasure,
					propertyChangedCallback: (s, e) => ((TextBlock)s).InvalidateTextBlock()
				)
			);

		#endregion

		#region TextReadingOrder Dependency Property

		/// <summary>
		/// Gets or sets a value that indicates how the reading order of the text is determined: from its content (the
		/// default), or from the <see cref="FrameworkElement.FlowDirection"/>.
		/// </summary>
		// CTextBlock::CTextBlock defaults it to DetectFromContent, and a change invalidates the content. No local cache, so a
		// TextBlock gets no field for it.
		[GeneratedDependencyProperty(DefaultValue = TextReadingOrder.DetectFromContent, LocalCache = false, Options = FrameworkPropertyMetadataOptions.AffectsMeasure)]
		public partial TextReadingOrder TextReadingOrder { get; set; }

		private void OnTextReadingOrderChanged() => InvalidateTextBlock();

		#endregion

		#region LineStackingStrategy Dependency Property

		public LineStackingStrategy LineStackingStrategy
		{
			get => (LineStackingStrategy)GetValue(LineStackingStrategyProperty);
			set => SetValue(LineStackingStrategyProperty, value);
		}

		public static DependencyProperty LineStackingStrategyProperty { get; } =
			DependencyProperty.Register(
				nameof(LineStackingStrategy),
				typeof(LineStackingStrategy),
				typeof(TextBlock),
				new FrameworkPropertyMetadata(
					LineStackingStrategy.MaxHeight,
					FrameworkPropertyMetadataOptions.AffectsMeasure,
					propertyChangedCallback: (s, e) => ((TextBlock)s).OnLineStackingStrategyChanged()));

		private void OnLineStackingStrategyChanged()
		{
			OnLineStackingStrategyChangedPartial();
			InvalidateTextBlock();
		}

		partial void OnLineStackingStrategyChangedPartial();

		#endregion

		#region Padding Dependency Property

		public Thickness Padding
		{
			get => (Thickness)GetValue(PaddingProperty);
			set => SetValue(PaddingProperty, value);
		}

		public static DependencyProperty PaddingProperty { get; } =
			DependencyProperty.Register(
				nameof(Padding),
				typeof(Thickness),
				typeof(TextBlock),
				new FrameworkPropertyMetadata(
					default(Thickness),
					FrameworkPropertyMetadataOptions.AffectsMeasure,
					propertyChangedCallback: (s, e) => ((TextBlock)s).OnPaddingChanged()));

		private void OnPaddingChanged()
		{
			OnPaddingChangedPartial();
			InvalidateTextBlock();

			// The text is drawn offset by the padding, which may leave the parsed layout drawing the same.
			InvalidateInlineAndRequireRepaint();
		}

		partial void OnPaddingChangedPartial();

		#endregion

		#region CharacterSpacing Dependency Property

		// Text content draws an inherited CharacterSpacing too, where WinUI's DirectWrite path ignores it
		// (CTextBlock::UpdateFastPathOptOutConditions; microsoft/microsoft-ui-xaml#13035).
		public int CharacterSpacing
		{
			get => (int)GetValue(CharacterSpacingProperty);
			set => SetValue(CharacterSpacingProperty, Boxer.Box(value));
		}

		public static DependencyProperty CharacterSpacingProperty { get; } =
			DependencyProperty.Register(
				nameof(CharacterSpacing),
				typeof(int),
				typeof(TextBlock),
				new FrameworkPropertyMetadata(
					defaultValue: IntBoxes.Zero,
					options: FrameworkPropertyMetadataOptions.Inherits | FrameworkPropertyMetadataOptions.AffectsMeasure,
					propertyChangedCallback: (s, e) => ((TextBlock)s).OnCharacterSpacingChanged()
				)
			);

		private void OnCharacterSpacingChanged()
		{
			OnCharacterSpacingChangedPartial();
			InvalidateTextBlock();
		}

		partial void OnCharacterSpacingChangedPartial();

		#endregion

		#region TextDecorations

		public TextDecorations TextDecorations
		{
			get => (TextDecorations)GetValue(TextDecorationsProperty);
			set => SetValue(TextDecorationsProperty, value);
		}

		public static DependencyProperty TextDecorationsProperty { get; } =
			DependencyProperty.Register(
				nameof(TextDecorations),
				typeof(TextDecorations),
				typeof(TextBlock),
				new FrameworkPropertyMetadata(
					defaultValue: TextDecorations.None,
					options: FrameworkPropertyMetadataOptions.Inherits | FrameworkPropertyMetadataOptions.AffectsMeasure,
					propertyChangedCallback: (s, e) => ((TextBlock)s).OnTextDecorationsChanged()
				)
			);

		private void OnTextDecorationsChanged()
		{
			OnTextDecorationsChangedPartial();
			InvalidateTextBlock();
		}

		partial void OnTextDecorationsChangedPartial();

		#endregion

		#region TextHighlighters

		public IList<TextHighlighter> TextHighlighters { get; } = new ObservableCollection<TextHighlighter>();

		#endregion

		#region DependencyProperty: IsTextTrimmed
		private TypedEventHandler<TextBlock, IsTextTrimmedChangedEventArgs> _isTextTrimmedChanged;

#if __SKIA__
		public event ContextMenuOpeningEventHandler ContextMenuOpening;
#endif

		public event TypedEventHandler<TextBlock, IsTextTrimmedChangedEventArgs> IsTextTrimmedChanged
		{
			add
			{
				_isTextTrimmedChanged += value;
			}
			remove
			{
				_isTextTrimmedChanged -= value;
			}
		}

		public static DependencyProperty IsTextTrimmedProperty { get; } = DependencyProperty.Register(
			nameof(IsTextTrimmed),
			typeof(bool),
			typeof(TextBlock),
			new FrameworkPropertyMetadata(BoolBoxes.False, propertyChangedCallback: (s, e) => ((TextBlock)s).OnIsTextTrimmedChanged()));

		public bool IsTextTrimmed
		{
			get
			{
				return (bool)GetValue(IsTextTrimmedProperty);
			}

			private set => SetValue(IsTextTrimmedProperty, value);
		}

		private void OnIsTextTrimmedChanged()
		{
			OnIsTextTrimmedChangedPartial();

			// WinUI queues this event, so handlers run after the layout pass that changed the value (#26187).
			if (_isTextTrimmedChanged is not null)
			{
				NativeDispatcher.Main.Enqueue(() => _isTextTrimmedChanged?.Invoke(this, new()));
			}
		}

		partial void OnIsTextTrimmedChangedPartial();

		#endregion

		// While font family itself didn't change, OnFontFamilyChanged will invalidate whatever
		// needed for the rendering to happen correctly on the next frame.
		internal void OnFontLoaded() => OnFontFamilyChanged();

		/// <summary>
		/// Gets whether the TextBlock is using the fast path in which Inlines
		/// have not been initialized and don't need to be synchronized.
		/// </summary>
		private bool UseInlinesFastPath => _inlines == null;

		private void UpdateInlines(string text)
		{
			if (UseInlinesFastPath)
			{
				return;
			}

			if (!this.IsDependencyPropertySet(TextProperty))
			{
				_skipInlinesChangedTextSetter = true;
				Inlines.Clear();
				_skipInlinesChangedTextSetter = false;
				ClearTextPartial();
			}
			else if (text != _inlinesText)
			{
				// Inlines must be updated
				_skipInlinesChangedTextSetter = true;

				if (Inlines.Count == 1 && Inlines[0] is Run run)
				{
					run.Text = text;
				}
				else
				{
					if (Inlines.Count > 0)
					{
						Inlines.Clear();
						ClearTextPartial();
					}

					(_reusableRun ??= new Run()).Text = text;

					Inlines.Add(_reusableRun);
				}

				_skipInlinesChangedTextSetter = false;
			}
		}

		partial void ClearTextPartial();

		#region pointer events

		// Ported from: TextSelectionManager.cpp OnRightTapped (lines 895-938)
		// WinUI focuses the TextBlock on right-tap so that when the context flyout
		// opens and steals focus, the LostFocus handler can set
		// _forceFocusedForContextFlyout, keeping the selection highlight visible.
		private static readonly RightTappedEventHandler OnRightTapped = (object sender, RightTappedRoutedEventArgs e) =>
		{
			if (sender is not TextBlock that || !that.IsTextSelectionEnabled)
			{
				return;
			}

			if (e.Handled)
			{
				return;
			}

#if __SKIA__
			if (!that.IsFocused && !Internal.TextControlFlyoutHelper.IsOpen(that.ContextFlyout))
			{
				that.Focus(FocusState.Pointer);
			}
#endif
		};

		private static readonly PointerEventHandler OnPointerPressed = (object sender, PointerRoutedEventArgs e) =>
		{
			if (sender is not TextBlock that)
			{
				return;
			}

			if (!e.GetCurrentPoint(null).Properties.IsLeftButtonPressed)
			{
				return;
			}

			that._isPressed = true;

			if (that.FindHyperlinkAt(e) is Hyperlink hyperlink)
			{
				if (!that.CapturePointer(e.Pointer))
				{
					return;
				}

				hyperlink.SetPointerPressed(e.Pointer);
				e.Handled = true;
				that.CompleteGesture(); // Make sure to mute Tapped
			}
			else if (that.IsTextSelectionEnabled && e.Pointer.PointerDeviceType is PointerDeviceType.Mouse)
			{
				var point = e.GetCurrentPoint(that);

#if __SKIA__ // GetCharacterIndexAtPoint returns -1 if point isn't on any char. For pointers, we still want to get the closest char
				var index = that.GetCharacterIndexAtPoint(point.Position, true);
#else // TODO: add an option to get the closest char to point
				var index = that.GetCharacterIndexAtPoint(point.Position);
#endif
				that._selectionOnPointerPressed = that.Selection;
				if (index >= 0) // should always be true if above TODO is addressed
				{
					that.Selection = new Range(index, index);
				}

				e.Handled = true;
				// Ported from: TextSelectionManager.cpp OnHolding/OnRightTapped
				// Don't take focus if the context flyout is open.
#if __SKIA__
				// A mouse interaction drops any touch grippers that were showing.
				that.HideGrippers();
				if (!Internal.TextControlFlyoutHelper.IsOpen(that.ContextFlyout))
#endif
				{
					that.Focus(FocusState.Pointer);
				}

				that.CapturePointer(e.Pointer);
			}
#if __SKIA__
			else if (that.IsTextSelectionEnabled && e.Pointer.PointerDeviceType is PointerDeviceType.Touch or PointerDeviceType.Pen)
			{
				// Touch/pen: remember the press for hold/tap detection on release. We don't select or
				// capture here, and we don't set Handled, so the Holding (long-press -> context menu)
				// and Tapped/Released gestures still fire. Selection happens in OnPointerReleasedForSelectionFlyout.
				that._lastPointerDownPoint = e.GetCurrentPoint(null);
				that._selectionAtFlyoutClosingPress = that.SelectionFlyout is { } selectionFlyout && (selectionFlyout.IsOpen || selectionFlyout.WasDismissedBy(e))
					? that.Selection
					: null;
				// Dismiss the selection flyout on press; the gesture re-shows it (tap) or yields to the context menu (hold).
				that.DismissSelectionFlyoutForPointerPress();
				if (!Internal.TextControlFlyoutHelper.IsOpen(that.ContextFlyout))
				{
					that.Focus(FocusState.Pointer);
				}
			}
#endif
		};

		private static readonly PointerEventHandler OnPointerReleased = (object sender, PointerRoutedEventArgs e) =>
		{
			if (sender is not TextBlock that)
			{
				return;
			}

			if (that._isPressed && that.IsTextSelectionEnabled && that.FindHyperlinkAt(e) is { })
			{
				// if we release on a hyperlink, we don't select anything
				that.Selection = new Range(0, 0);
			}

			that._isPressed = false;

			if (that.IsCaptured(e.Pointer))
			{
				var hyperlink = that.FindHyperlinkAt(e);
				// On UWP we don't get the Tapped event if we tapped a hyperlink, so make sure to abort it.
				if (hyperlink is { })
				{
					that.CompleteGesture();
				}

				// On UWP we don't get any CaptureLost, so make sure to manually release the capture silently
				that.ReleasePointerCapture(e.Pointer.UniqueId, muteEvent: true);

				// KNOWN ISSUE:
				// On UWP the 'click' event is raised **after** the PointerReleased ... but deferring the event on the Dispatcher
				// would move it after the PointerExited. So prefer to raise it before (actually like a Button).
				if (!(hyperlink?.ReleasePointerPressed(e.Pointer) ?? false))
				{
					// We failed to find the hyperlink that made this capture but we ** silently ** removed the capture,
					// so we won't receive the CaptureLost. So make sure to AbortPointerPressed on the Hyperlink which made the capture.
					that.AbortHyperlinkCaptures(e.Pointer);
				}
			}

			// Modeled after WinUI TextSelectionManager.cpp UpdateSelectionFlyoutVisibility:
			// After pointer release, handle touch/pen selection and queue a SelectionFlyout visibility update.
			that.OnPointerReleasedForSelectionFlyout(e);
			e.Handled |= that.IsTextSelectionEnabled;
		};

		private static readonly PointerEventHandler OnPointerCaptureLost = (object sender, PointerRoutedEventArgs e) =>
		{
			if (sender is TextBlock that)
			{
				that._isPressed = false;
				if (e.Pointer.PointerDeviceType is PointerDeviceType.Mouse)
				{
					that.Selection = that._selectionOnPointerPressed;
				}

				// A pan that starts with the finger on the text ends the press here, with no release to consume the record.
				if (e.CanceledByDirectManipulation)
				{
					that._selectionAtFlyoutClosingPress = null;
				}

				e.Handled = that.AbortHyperlinkCaptures(e.Pointer);
			}
		};

		// A press the system cancels gets no release either.
		private static readonly PointerEventHandler OnPointerCanceled = (sender, e) =>
		{
			if (sender is TextBlock that)
			{
				that._selectionAtFlyoutClosingPress = null;
			}
		};

		private static readonly PointerEventHandler OnPointerMoved = (sender, e) =>
		{
			if (sender is not TextBlock that)
			{
				return;
			}

			var hyperlink = that.FindHyperlinkAt(e);
			if (that.HyperlinkOver != hyperlink)
			{
				that.HyperlinkOver?.ReleasePointerOver(e.Pointer);
				that.HyperlinkOver = hyperlink;
				hyperlink?.SetPointerOver(e.Pointer);
			}

			if (that._isPressed && that.IsTextSelectionEnabled && e.Pointer.PointerDeviceType is PointerDeviceType.Mouse)
			{
				var point = e.GetCurrentPoint(that);
#if __SKIA__ // GetCharacterIndexAtPoint returns -1 if point isn't on any char. For pointers, we still want to get the closest char
				var index = that.GetCharacterIndexAtPoint(point.Position, true);
#else // TODO: add an option to get the closest char to point
				var index = that.GetCharacterIndexAtPoint(point.Position);
#endif
				if (index >= 0) // should always be true if above TODO is addressed
				{
					that.Selection = that.Selection with { end = index };
				}
			}
		};

		private static readonly PointerEventHandler OnPointerEntered = (sender, e) =>
		{
			if (sender is not TextBlock { HasHyperlink: true } that)
			{
				return;
			}

			// This assertion fails because we don't release pointer captures on PointerExited in InputManager
			// TODO: make it such that this assertion doesn't fail
			// global::System.Diagnostics.Debug.Assert(that.HyperlinkOver == null);

			var hyperlink = that.FindHyperlinkAt(e);

			that.HyperlinkOver = hyperlink;
			hyperlink?.SetPointerOver(e.Pointer);
		};

		private static readonly PointerEventHandler OnPointerExit = (sender, e) =>
		{
			if (sender is not TextBlock { HasHyperlink: true } that)
			{
				return;
			}

			that.HyperlinkOver?.ReleasePointerOver(e.Pointer);
			that.HyperlinkOver = null;
		};

		private bool AbortHyperlinkCaptures(Pointer pointer)
		{
			var aborted = false;
			foreach (var hyperlink in _hyperlinks.ToList()) // .ToList() : for a strange reason on WASM the collection gets modified
			{
				aborted |= hyperlink.AbortPointerPressed(pointer);
				aborted |= hyperlink.ReleasePointerOver(pointer);
			}

			aborted |= HyperlinkOver?.ReleasePointerOver(pointer) ?? false;
			HyperlinkOver = null;

			return aborted;
		}

		private readonly ObservableCollection<Hyperlink> _hyperlinks = new();
		// Lazy: almost no TextBlock contains a hyperlink.
		private HashSet<Hyperlink> _hyperlinkSet;

		private void HyperlinksOnCollectionChanged(object sender, NotifyCollectionChangedEventArgs e) => RecalculateSubscribeToPointerEvents();

		private void RecalculateSubscribeToPointerEvents()
		{
			SubscribeToPointerEvents = HasHyperlink
				|| IsTextSelectionEnabled
				;
		}

		private void UpdateHyperlinks()
		{
			global::System.Diagnostics.Debug.Assert(HyperlinkOver is null || _hyperlinks.Count(h => h == HyperlinkOver) == 1);

			if (UseInlinesFastPath) // i.e. no Inlines
			{
				if (HasHyperlink)
				{
					// Make sure to clear the pressed state of removed hyperlinks
					foreach (var hyperlink in _hyperlinks)
					{
						hyperlink.AbortAllPointerState();
					}

					HyperlinkOver = null;
					_hyperlinks.Clear();
					_hyperlinkSet?.Clear();
				}

				return;
			}

			HyperlinkOver = null;
			var previousHyperLinks = _hyperlinkSet is { Count: > 0 } ? new HashSet<Hyperlink>(_hyperlinkSet) : null;
			_hyperlinks.Clear();
			_hyperlinkSet?.Clear();
			foreach (var inline in Inlines.TraversedTree.preorderTree)
			{
				if (inline is not Hyperlink hyperlink)
				{
					continue;
				}

				if ((_hyperlinkSet ??= new()).Add(hyperlink))
				{
					_hyperlinks.Add(hyperlink);
				}
				previousHyperLinks?.Remove(hyperlink);
			}

			// Make sure to clear the pressed state of removed hyperlinks
			if (previousHyperLinks is not null)
			{
				foreach (var removed in previousHyperLinks)
				{
					removed.AbortAllPointerState();
				}
			}
		}

		private void UpdateHyperlinks(IReadOnlyList<Inline> removed, IReadOnlyList<Inline> inserted)
		{
			HyperlinkOver = null;
			List<Hyperlink> changedHyperlinks = null;
			foreach (var inline in removed)
			{
				CollectHyperlinks(inline, ref changedHyperlinks);
			}
			if (changedHyperlinks is not null && _hyperlinkSet is not null)
			{
				foreach (var hyperlink in changedHyperlinks)
				{
					if (_hyperlinkSet.Remove(hyperlink))
					{
						_hyperlinks.Remove(hyperlink);
						hyperlink.AbortAllPointerState();
					}
				}
			}

			changedHyperlinks?.Clear();
			foreach (var inline in inserted)
			{
				CollectHyperlinks(inline, ref changedHyperlinks);
			}
			if (changedHyperlinks is not null)
			{
				foreach (var hyperlink in changedHyperlinks)
				{
					if ((_hyperlinkSet ??= new()).Add(hyperlink))
					{
						_hyperlinks.Add(hyperlink);
					}
				}
			}
		}

		private static void CollectHyperlinks(Inline inline, ref List<Hyperlink> hyperlinks)
		{
			if (inline is Hyperlink hyperlink)
			{
				(hyperlinks ??= new()).Add(hyperlink);
			}
			if (inline is Span span)
			{
				foreach (var child in span.Inlines)
				{
					CollectHyperlinks(child, ref hyperlinks);
				}
			}
		}

		private bool HasHyperlink
		{
			get
			{
				var hasHyperlink = _hyperlinks.Count > 0;

				global::System.Diagnostics.Debug.Assert(!(!hasHyperlink && HyperlinkOver is not null));

				return hasHyperlink;
			}
		}

		private bool SubscribeToPointerEvents
		{
			get => _subscribeToPointerEvents;
			set
			{
				if (_subscribeToPointerEvents == value)
				{
					return;
				}

				_subscribeToPointerEvents = value;

				// Update events subscriptions if needed
				// Note: we subscribe to those events only if needed as they increase marshaling on Android and WASM
				if (value)
				{
					InsertHandler(PointerPressedEvent, OnPointerPressed);
					InsertHandler(PointerReleasedEvent, OnPointerReleased);
					InsertHandler(PointerMovedEvent, OnPointerMoved);
					InsertHandler(PointerEnteredEvent, OnPointerEntered);
					InsertHandler(PointerExitedEvent, OnPointerExit);
					InsertHandler(PointerCaptureLostEvent, OnPointerCaptureLost);
					InsertHandler(PointerCanceledEvent, OnPointerCanceled);
					InsertHandler(RightTappedEvent, OnRightTapped);
				}
				else
				{
					RemoveHandler(PointerPressedEvent, OnPointerPressed);
					RemoveHandler(PointerReleasedEvent, OnPointerReleased);
					RemoveHandler(PointerMovedEvent, OnPointerMoved);
					RemoveHandler(PointerEnteredEvent, OnPointerEntered);
					RemoveHandler(PointerExitedEvent, OnPointerExit);
					RemoveHandler(PointerCaptureLostEvent, OnPointerCaptureLost);
					RemoveHandler(PointerCanceledEvent, OnPointerCanceled);
					RemoveHandler(RightTappedEvent, OnRightTapped);
				}
			}
		}

		private Hyperlink FindHyperlinkAt(PointerRoutedEventArgs e)
		{
#if __SKIA__
			// Most text has no link: skip resolving the character under the pointer.
			return HasHyperlink ? LayoutView.GetHyperlinkAt(e.GetCurrentPoint(this).Position) : null;
#else
			return null;
#endif
		}
		#endregion

		// layoutChanged: an input of the text's layout changed, so positions have no rect until MeasureOverride lays it out again.
		// A brush only changes what is drawn (CTextBlock only re-renders): the text is laid out again here to draw it, but the
		// layout a rect comes from stays right.
		internal void InvalidateTextBlock(bool layoutChanged = true)
		{
			if (layoutChanged)
			{
				_textLayoutVersion |= TextLayoutStaleBit;
			}

			InvalidateTextBlockPartial();
			InvalidateMeasure();
		}

		// Layout inputs without a changed callback here, own or inherited. WinUI invalidates the content for both when inherited
		// (MarkInheritedPropertyDirty) and for a FlowDirection set on the block (OnPropertySetImpl); a scale flag set on the
		// block leaves it without rects until its next layout too (observed on native WinUI).
		internal override void OnPropertyChanged2(DependencyPropertyChangedEventArgs args)
		{
			base.OnPropertyChanged2(args);

			if (args.Property == FlowDirectionProperty || args.Property == IsTextScaleFactorEnabledProperty)
			{
				InvalidateTextBlock();
			}
		}

		// MUX Reference TextBlock.cpp, CTextBlock::EnterImpl and LeaveImpl: entering or leaving the live tree invalidates the
		// content, as the inherited properties may change.
		internal override void EnterImpl(EnterParams @params, int depth)
		{
			base.EnterImpl(@params, depth);

			if (@params.IsLive)
			{
				InvalidateTextBlock();
			}
		}

		internal override void LeaveImpl(LeaveParams @params)
		{
			base.LeaveImpl(@params);

			if (@params.IsLive)
			{
				InvalidateTextBlock();
			}
		}

		partial void InvalidateTextBlockPartial();

		protected override AutomationPeer OnCreateAutomationPeer() => new TextBlockAutomationPeer(this);

		// MUX Reference TextBlock_Partial.cpp, commit d505d1ddf
		internal override string GetPlainText() => Text;

		public override string GetAccessibilityInnerText() => Text;

		private protected override double GetActualWidthCore() => GetTextSizeWithPadding().Width;
		private protected override double GetActualHeightCore() => GetTextSizeWithPadding().Height;

		// MUX Reference TextBlock.cpp, tag winui3/release/2.4.0, commit e8442d07a
		// CTextBlock::GetActualWidth/GetActualHeight: the size of the text as last laid out (in measure, or again in
		// arrange) plus the padding. Neither the margin, the Width/MinWidth/MaxWidth, the arrange slot nor layout rounding
		// plays a part, and it is 0 before the first measure.
		private Size GetTextSizeWithPadding()
		{
			var textSize = _lastParsedTextCreationValues.outSize;
			if (textSize.IsEmpty)
			{
				return default;
			}

			// MUX Reference ParagraphNode.cpp, tag winui3/release/2.4.0, commit e8442d07a
			// ParagraphNode::MeasureCore: Clip takes WinUI's block layout path, where a trimmed line counts no wider than the
			// width it was measured at (an arrange at another width doesn't change it).
			if (TextTrimming == TextTrimming.Clip && textSize.Width > _textLayoutWidth)
			{
				textSize.Width = _textLayoutWidth;
			}

			return textSize.Add(Padding);
		}

		internal override void UpdateThemeBindings(Data.ResourceUpdateReason updateReason)
		{
			base.UpdateThemeBindings(updateReason);

			UpdateLastUsedTheme();

			if (_inlines is not null)
			{
				var enumerator = _inlines.GetEnumeratorFast();
				while (enumerator.MoveNext())
				{
					UpdateChildThemeBindings((DependencyObject)enumerator.Current, updateReason, this);
				}
			}
		}

		internal override bool CanHaveChildren() => true;

		public new bool Focus(FocusState value) => base.Focus(value);

		internal override bool IsFocusable =>
#if __CROSSRUNTIME__
			// WinUI: CTextBlock::IsFocusable requires IsActive() (the element is in the live tree).
			IsActiveOrAttachedUnderActiveAncestor() &&
#endif
			IsVisible() &&
			// Uno-specific: On Android Skia, we force GetCaretBrowsingModeEnable so that TextBlocks can be navigated
			// with TalkBack. In this case, we want IsFocusable to be true for the TextBlock to be considered
			// by UnoExploreByTouchHelper.GetVisibleVirtualViews
			/*IsEnabled() &&*/ (IsTextSelectionEnabled || IsTabStop || FocusProperties.GetCaretBrowsingModeEnable()) &&
			AreAllAncestorsVisible();

		// The way this works in WinUI is by the MarkInheritedPropertyDirty call in CFrameworkElement::NotifyThemeChangedForInheritedProperties
		// There is a special handling for Foreground specifically there. A theme switch also leaves WinUI's block without rects
		// until its next layout (measured), so it counts as a layout change here, unlike a brush change.
		void IThemeChangeAware.OnThemeChanged() => OnForegroundChanged(layoutChanged: true);

		internal record struct Range(int start, int end);

#nullable enable
		// The caret thickness is actually always 1-pixel wide regardless of how big the text is
		internal const float CaretThickness = 1;

		private Action? _selectionHighlightColorChanged;
		private IDisposable? _selectionHighlightBrushChangedSubscription;
		private readonly VirtualKeyModifiers _platformCtrlKey = Uno.UI.Helpers.DeviceTargetHelper.PlatformCommandModifier;
		private readonly Dictionary<TextHighlighter, IDisposable> _textHighlighterDisposables = new();

		private protected override ContainerVisual CreateElementVisual() => new TextVisual(Compositor.GetSharedCompositor(), this);

		private bool _renderSelection;
		private (int index, CompositionBrush brush)? _caretPaint;
		private long _textLayoutVersion;
		private double _textLayoutWidth = double.NaN;

		// Set in _textLayoutVersion from a change to the text or its layout until MeasureOverride lays it out again, as
		// WinUI's page node stays measure-dirty: a collapsed or detached block gets clean layout flags without a measure.
		private const long TextLayoutStaleBit = 1L << 62;

		private bool _forceFocusedForContextFlyout
		{
			get => _selectionState?.ForceFocusedForContextFlyout ?? false;
			set
			{
				if (value || _selectionState is not null)
				{
					EnsureSelectionState().ForceFocusedForContextFlyout = value;
				}
			}
		}

		// Touch-selection grippers (knobs), driven by the shared TextSelectionGripperPresenter. Unlike
		// TextBox there is no caret/insertion point in a TextBlock, so the grippers only ever appear in
		// pairs around a non-empty selection (GripperMode is only ever Hidden or Both).
		private TextSelectionGripperPresenter? _gripperPresenter
		{
			get => _selectionState?.GripperPresenter;
			set
			{
				if (value is not null || _selectionState is not null)
				{
					EnsureSelectionState().GripperPresenter = value;
				}
			}
		}

		private bool _grippersShown
		{
			get => _selectionState?.GrippersShown ?? false;
			set
			{
				if (value || _selectionState is not null)
				{
					EnsureSelectionState().GrippersShown = value;
				}
			}
		}

		private Microsoft.UI.Input.PointerPoint? _lastPointerDownPoint
		{
			get => _selectionState?.LastPointerDownPoint;
			set
			{
				if (value is not null || _selectionState is not null)
				{
					EnsureSelectionState().LastPointerDownPoint = value;
				}
			}
		}

		// The selection when a touch press found the selection flyout open, or closed it on its way in (a transient flyout
		// passes that press on once closed, see FlyoutBase.WasDismissedBy). A tap that leaves the selection as it was
		// just closes the flyout, rather than showing it again.
		private Range? _selectionAtFlyoutClosingPress;

		private (Size availableSize, Size outSize, TextAlignment? alignment) _lastParsedTextCreationValues = (Size.Empty, Size.Empty, TextAlignment.Left);
		private IParsedText _parsedText = Microsoft.UI.Xaml.Documents.ParsedText.Empty;

		// Draw replays the parsed text, so a new parse (in measure or arrange) is what calls for a repaint; an arrange
		// that only moves the block keeps its recording.
		internal IParsedText ParsedText
		{
			get => _parsedText;
			private set
			{
				if (!ReferenceEquals(_parsedText, value))
				{
					var previous = _parsedText;
					var drawsTheSame = DrawsTheSame(previous, value);
					_parsedText = value;
					// A banded block stack's next view: the arrange that follows records again only the bands of the lines it
					// changed (TextBandHost.Update), not every band.
					if (!drawsTheSame
						&& (value is not BlockStackParsedText || previous is not BlockStackParsedText || TextBandHost.Find(Visual) is null))
					{
						InvalidateInlineAndRequireRepaint();
					}
					OwningTextBox?.OnDisplayBlockParsedTextChanged();
				}
			}
		}

		// A block resized with its container (a card's title) is laid out again at each width, usually into the same lines.
		// The new layout is always taken; only its recording is kept when it would draw exactly the same. A TextBox reads
		// the layout's available width for its caret, so its display block always repaints.
		private bool DrawsTheSame(IParsedText current, IParsedText next)
			=> OwningTextBox is null
				&& CustomTextLayout is null
				&& current is UnicodeText currentText
				&& next is UnicodeText nextText
				&& currentText.DrawsLike(nextText);

		/// <summary>
		/// Whether this TextBlock's own coordinates are mirrored, as in WinUI: a right-to-left element is mirrored, and its
		/// text view maps its coordinates back for the engine, which lays out and draws physically.
		/// </summary>
		internal bool IsTextMirrored => FlowDirection == FlowDirection.RightToLeft;

		/// <summary>
		/// The text in this element's coordinates: every hit-test, rect and draw of the text goes through it, so the padding
		/// and the mirror are applied in one place.
		/// </summary>
		internal TextLayoutView LayoutView => new(ParsedText, Padding, RenderSize.Width, IsTextMirrored);

		// Maps a rect of this block to the space of an editor ScrollViewer's horizontal offset, and back. The offset runs the
		// way the ScrollViewer's content is drawn, and the rect the way this block is drawn: they run opposite ways when an odd
		// number of flow-direction mirrors is applied from this block up to the ScrollViewer. The mirrors are read as applied,
		// not predicted from the directions, so the scroll goes where the text is drawn even while a mirror is stale.
		// The offset is the content's position in the presenter's own space, so the walk stops below the presenter: a mirror
		// on it or above it maps the viewport onto itself. A block outside any presenter keeps its rect.
		internal Rect ToScrollOffsetSpace(ScrollViewer scrollViewer, Rect rect)
		{
			var mirrored = false;
			for (var element = (DependencyObject)this; element is not ScrollContentPresenter && element != scrollViewer; element = VisualTreeHelper.GetParent(element))
			{
				if (element is null)
				{
					return rect;
				}

				if (element is UIElement { IsFlowDirectionMirrorApplied: true })
				{
					mirrored = !mirrored;
				}
			}

			if (mirrored)
			{
				rect.X = scrollViewer.ExtentWidth - rect.Right;
			}

			return rect;
		}

		// Whether an editor's ScrollViewer has a viewport laid out with this block's current text, so that a scroll to one
		// of its rects lands where the rect will be drawn. Not while the box is collapsed, out of the tree or not arranged yet.
		internal bool IsLaidOutIn(ScrollViewer scrollViewer)
		{
			if (!IsActiveInVisualTree
				|| scrollViewer.ViewportWidth <= 0
				|| IsMeasureDirty
				|| IsArrangeDirty
				|| scrollViewer.IsMeasureDirty
				|| scrollViewer.IsArrangeDirty)
			{
				return false;
			}

			// A collapsed box keeps its last viewport and isn't laid out again until it shows.
			for (var element = (DependencyObject)this; element is not null; element = VisualTreeHelper.GetParent(element))
			{
				if (element is UIElement { Visibility: not Visibility.Visible })
				{
					return false;
				}
			}

			return true;
		}

		// The rect to scroll into view for the caret at index, the active end of a selection whose other end is otherEnd: the
		// caret where it is drawn, and also the selected character beside it on the same line, so that the end of the
		// highlight comes into view with the caret. Where the line runs one way that character is already on the side the view
		// comes from, and the scroll is the caret's; in a bidirectional line it can be drawn on the far side of the caret.
		internal Rect GetActiveEndRect(int index, int otherEnd, int textLength, double viewportWidth)
		{
			var view = LayoutView;
			var caret = view.GetCaretRect(index, CaretThickness);
			var neighbor = otherEnd < index ? index - 1 : index;
			if (otherEnd == index || neighbor < 0 || neighbor >= textLength)
			{
				return caret;
			}

			var character = view.GetGeometryPosition(neighbor).CharacterRect;
			if (character.Top < caret.Bottom && caret.Top < character.Bottom)
			{
				var both = caret;
				both.Union(character);

				// Wider than the viewport, the pair can't be shown whole, and the caret comes first.
				if (both.Width + CaretThickness <= viewportWidth)
				{
					return both;
				}
			}

			return caret;
		}

		private ParagraphLayoutInfo? _endingParagraphLayout;
		internal ParagraphLayoutInfo? EndingParagraphLayout
		{
			get => _endingParagraphLayout;
			set
			{
				if (!ReferenceEquals(_endingParagraphLayout, value))
				{
					_endingParagraphLayout = value;
					InvalidateMeasure();
				}
			}
		}

		private TextAlignment? _endingParagraphAlignment;
		internal TextAlignment? EndingParagraphAlignment
		{
			get => _endingParagraphAlignment;
			set
			{
				if (_endingParagraphAlignment != value)
				{
					_endingParagraphAlignment = value;
					InvalidateMeasure();
				}
			}
		}

		private bool _alignmentIncludesTrailingWhitespace;
		internal bool AlignmentIncludesTrailingWhitespace
		{
			get => _alignmentIncludesTrailingWhitespace;
			set
			{
				if (_alignmentIncludesTrailingWhitespace != value)
				{
					_alignmentIncludesTrailingWhitespace = value;
					InvalidateMeasure();
				}
			}
		}

		private bool _ignoreTrailingCharacterSpacing;
		internal bool IgnoreTrailingCharacterSpacing
		{
			get => _ignoreTrailingCharacterSpacing;
			set
			{
				if (_ignoreTrailingCharacterSpacing != value)
				{
					_ignoreTrailingCharacterSpacing = value;
					InvalidateMeasure();
				}
			}
		}

		internal event EventHandler? DrawingFinished;

		internal void RaiseDrawingFinished() => DrawingFinished?.Invoke(this, EventArgs.Empty);

		internal int BandCountForTesting => TextBandHost.Find(Visual)?.Count ?? 0;

		internal int BandVisualCountForTesting => TextBandHost.Find(Visual)?.VisualCount ?? 0;

		internal long TextLayoutVersion => _textLayoutVersion & ~TextLayoutStaleBit;

		internal bool IsTextLayoutStale => (_textLayoutVersion & TextLayoutStaleBit) != 0;

		internal double TextLayoutWidth => _textLayoutWidth;

		public TextBlock()
		{
			UpdateLastUsedTheme();

			_hyperlinks.CollectionChanged += HyperlinksOnCollectionChanged;
			((ObservableCollection<TextHighlighter>)TextHighlighters).CollectionChanged += OnTextHighlightersChanged;

			Tapped += static (s, e) => ((TextBlock)s).OnTapped(e);
			DoubleTapped += static (s, e) => ((TextBlock)s).OnDoubleTapped(e);
			KeyDown += static (s, e) => ((TextBlock)s).OnKeyDown(e);

			GotFocus += (_, _) =>
			{
				_forceFocusedForContextFlyout = false;
				UpdateSelectionRendering();
			};
			LostFocus += (_, _) =>
			{
				_forceFocusedForContextFlyout = ShouldForceFocusedVisualState();
				UpdateSelectionRendering();

				if (!_forceFocusedForContextFlyout)
				{
					HideGrippers();
				}
			};
		}

		public static DependencyProperty SelectionFlyoutProperty { get; } =
			DependencyProperty.Register(
				nameof(SelectionFlyout), typeof(FlyoutBase), typeof(TextBlock),
				new FrameworkPropertyMetadata(default(FlyoutBase), FrameworkPropertyMetadataOptions.ValueDoesNotInheritDataContext));

		public FlyoutBase SelectionFlyout
		{
			get => (FlyoutBase)GetValue(SelectionFlyoutProperty);
			set => SetValue(SelectionFlyoutProperty, value);
		}

		// Lays text out as a TextBox does (without the font's line gap), for a copy of a TextBox's text.
		internal bool ExcludeLineGap { get; init; }

		/// <summary>
		/// The text-input engine this block renders for, when it is a control's display block rather than a
		/// standalone <see cref="TextBlock"/>. Typed as the engine, not the control, so it is set for a
		/// <see cref="PasswordBox"/> as well — the engine drives selection and caret for both.
		/// </summary>
		internal ITextBoxViewHost? OwningTextBox { get; init; }

		void IScrollContentOffsetObserver.OnScrollOffsetApplied() => OwningTextBox?.OnDisplayBlockScrolled();

		private bool _isSpellCheckEnabled;

		internal bool IsSpellCheckEnabled
		{
			get => _isSpellCheckEnabled;
			set
			{
				if (_isSpellCheckEnabled != value)
				{
					_isSpellCheckEnabled = value;
					// The corrections are computed with the layout.
					InvalidateMeasure();
				}
			}
		}

		private float _defaultTabStop = 48;

		internal float DefaultTabStop
		{
			get => _defaultTabStop;
			set
			{
				if (!_defaultTabStop.Equals(value))
				{
					_defaultTabStop = value;
					InvalidateMeasure();
				}
			}
		}

		private protected override void OnLoaded()
		{
			base.OnLoaded();
#if DEBUG
			Visual.Comment = $"{Visual.Comment}#text";
#endif
		}

		private protected override void OnUnloaded()
		{
			base.OnUnloaded();

			_forceFocusedForContextFlyout = false;
			HideGrippers();
			TextBandHost.Find(Visual)?.DiscardRecordings();
		}

		protected override Size MeasureOverride(Size availableSize)
		{
			var padding = Padding;
			var availableSizeWithoutPadding = availableSize.Subtract(padding).AtLeastZero();
			if (ParsedText is MathParsedText)
			{
				ParsedText = Microsoft.UI.Xaml.Documents.ParsedText.Empty;
			}
			// Unwrapped, untrimmed text breaks into the same lines and has the same size at any width, which only places the
			// lines (alignment, right-to-left). An unbounded measure, as a horizontally scrolling viewer gives, lays it out at the
			// width it was last laid out at, the arrange's, so the arrange keeps it instead of laying the text out again.
			var layoutSize = availableSizeWithoutPadding;
			if (double.IsPositiveInfinity(layoutSize.Width)
				&& TextWrapping == TextWrapping.NoWrap
				&& TextTrimming == TextTrimming.None
				&& _lastParsedTextCreationValues.availableSize.Width is var lastWidth
				&& double.IsFinite(lastWidth))
			{
				layoutSize.Width = lastWidth;
			}

			// The kept recording may be cut at the arranged width (CutMayDependOnArrangedWidth), and this measure forgets the
			// width it was cut by: a new layout that draws like the old one doesn't repaint, and the next arrange sees only the
			// new widths.
			if (CutMayDependOnArrangedWidth() && availableSizeWithoutPadding.Width != _textLayoutWidth)
			{
				Visual.Compositor.InvalidateRender(Visual);
			}

			ParsedText = ParseText(layoutSize, out var desiredSize);
			if (TextTrimming == TextTrimming.Clip)
			{
				// MUX Reference ParagraphNode.cpp, ParagraphNode::MeasureCore: a trimmed block asks for no more than the
				// constraint, or FrameworkElement would arrange it at its whole width and it couldn't clip to its slot.
				desiredSize.Width = Math.Min(desiredSize.Width, availableSizeWithoutPadding.Width);
			}
			_textLayoutWidth = availableSizeWithoutPadding.Width;
			_textLayoutVersion = TextLayoutVersion + 1;

			desiredSize = desiredSize.Add(padding);

			if (GetUseLayoutRounding())
			{
				// In order to prevent text clipping as a result of layout rounding at
				// scales other than 1.0x, the ceiling of the rescaled size is used.
				var plateauScale = RootScale.GetRasterizationScaleForElement(this);
				Size pageNodeSize = desiredSize;
				desiredSize.Width = ((int)Math.Ceiling(pageNodeSize.Width * plateauScale)) / plateauScale;
				desiredSize.Height = ((int)Math.Ceiling(pageNodeSize.Height * plateauScale)) / plateauScale;

				// LsTextLine is not aware of layoutround and uses baseline height to place the rendered text.
				// However, because the height of the *block is potentionally layoutround-ed up, we should adjust the
				// placement of text by the difference.  Horizontal adjustment is not of concern since
				// LsTextLine uses arranged size which is already layoutround-ed.
				//_layoutRoundingHeightAdjustment = desiredSize.Height - pageNodeSize.Height;
			}

			BlockLayoutHelpers.OnBaselineElementMeasured(this);
			return desiredSize;
		}

		private IParsedText ParseText(Size availableSizeWithoutPadding, out Size size)
		{
			var isTextBoxOwned = OwningTextBox is not null;
			var adjustedTextAlignment = GetAdjustedTextAlignment();
			var inlines = Inlines.TraversedTree.leafTree;
			var defaultFontDetails = GetDefaultFontDetails();
			IParsedText ret = CustomTextLayout is { } customLayout
				? customLayout.Create(
					availableSizeWithoutPadding,
					inlines,
					defaultFontDetails,
					this,
					Foreground,
					adjustedTextAlignment,
					out size)
				: new UnicodeText(
					availableSizeWithoutPadding,
					inlines,
					defaultFontDetails,
					MaxLines,
					(float)LineHeight,
					LineStackingStrategy,
					TextLineBounds,
					FlowDirection,
					adjustedTextAlignment,
					TextWrapping,
					TextTrimming,
					IsSpellCheckEnabled,
					this,
					isTextBoxOwned,
					DefaultTabStop,
					EndingParagraphLayout,
					EndingParagraphAlignment,
					Foreground,
					AlignmentIncludesTrailingWhitespace,
					IgnoreTrailingCharacterSpacing,
					out size,
					includeLineGap: !isTextBoxOwned && !ExcludeLineGap,
					// A TextBlock is one paragraph in one direction, read from its whole text as WinUI reads inlines
					// (TextStore::DetermineParagraphTextReadingOrder). A TextBox's display reads each of its lines on its own.
					// An editor spaces its text as RichEdit does, after every character.
					options: TextReadingOrder is TextReadingOrder.DetectFromContent
						? new UnicodeTextOptions { DetectDirectionOnce = !isTextBoxOwned, SpaceAsTextBlock = !isTextBoxOwned }
						: new UnicodeTextOptions { ParagraphDirection = FlowDirection, SpaceAsTextBlock = !isTextBoxOwned },
					// The text of a TextBox or RichEditBox changes with each edit, so its display block shapes it for each layout.
					previousLayout: isTextBoxOwned ? null : ParsedText);

			if (isTextBoxOwned)
			{
				size.Width += CaretThickness;
			}

			_lastParsedTextCreationValues = (availableSizeWithoutPadding, size, adjustedTextAlignment);
			return ret;
		}

		private TextAlignment? GetAdjustedTextAlignment() =>
			OwningTextBox is { IsTextAlignmentDetectedFromContent: true }
				? null
				: TextAlignment;

		// the entire body of the text block is considered hit-testable
		internal override bool HitTest(Point point)
		{
			// This is equivalent to using TransformToVisual but without the unnecessary MatrixTransform allocation.
			var transform = GetTransform(this, (UIElement)this.GetParent());
			var success = Matrix3x2.Invert(transform, out var inverted);
			return success && inverted.Transform(LayoutSlotWithMarginsAndAlignments).Contains(point);
		}

		partial void OnIsTextSelectionEnabledChangedPartial()
		{
			RecalculateSubscribeToPointerEvents();
			UpdateSelectionRendering();

			if (!IsTextSelectionEnabled)
			{
				HideGrippers();
			}

			// Enable context menu gestures when text selection is enabled.
			// This ensures ContextRequested is raised for the default TextCommandBarFlyout.
			// We need to call this explicitly because TextBlock's default ContextFlyout is set via
			// GetDefaultValue (not via SetValue), which doesn't trigger OnContextFlyoutChanged.
			if (IsTextSelectionEnabled)
			{
				EnsureContextMenuGesturesEnabled();
			}
		}

		private void UpdateSelectionRendering()
		{
			if (OwningTextBox is null) // TextBox manages RenderSelection itself
			{
				RenderSelection = IsTextSelectionEnabled && (IsFocused || _forceFocusedForContextFlyout);
			}
		}

		// Ported from: TextSelectionManager.cpp ShouldForceFocusedVisualState (lines 3422-3428)
		private bool ShouldForceFocusedVisualState()
		{
			return TextControlFlyoutHelper.IsGettingFocus(SelectionFlyout, this)
				|| TextControlFlyoutHelper.IsGettingFocus(ContextFlyout, this);
		}

		// Ported from: TextSelectionManager.cpp ForceFocusLoss (lines 3430-3444)
		internal void ForceFocusLoss()
		{
			_forceFocusedForContextFlyout = false;
			UpdateSelectionRendering();
			HideGrippers();
		}

		protected override Size ArrangeOverride(Size finalSize)
		{
			var padding = Padding;
			var availableSizeWithoutPadding = finalSize.Subtract(padding);
			if (TextRules.KeepsCutLine(TextTrimming))
			{
				// The arrange keeps the lines measure kept, at any height: the cut line is clipped, not dropped or joined by
				// the next one (MUX Reference ParagraphNode.cpp, ParagraphNode::ArrangeCore).
				availableSizeWithoutPadding.Height = _lastParsedTextCreationValues.availableSize.Height;
			}

			// There's no reason to re-parse the text if the available size hasn't changed since the last measure/arrange.
			// Note that MeasureOverride doesn't have these checks. If something in the text block has changed that would
			// require a re-parse, the ParseText call during the measure pass will catch it. There are no changes that
			// would require a re-parse that would invalidate arrange but not measure, except TextAlignment, which we explicitly check.
			// A size change only counts in a dimension the layout used: a single left-aligned line is arranged at any height.
			var sizeChanged = _lastParsedTextCreationValues.availableSize != availableSizeWithoutPadding
				&& !ParsedText.IsLayoutValidFor(availableSizeWithoutPadding);
			if (_lastParsedTextCreationValues.alignment != GetAdjustedTextAlignment())
			{
				ParsedText = ParseText(availableSizeWithoutPadding, out _);
			}
			else if (sizeChanged)
			{
				if (CustomTextLayout is null
					&& ParsedText is UnicodeText measured
					&& measured.TryReuseForSize(availableSizeWithoutPadding, out var reused))
				{
					// Typically a block arranged at its desired width, narrower than the width it was measured with: its lines
					// break as they did in measure, so it keeps that layout and only takes the new size, for alignment.
					ParsedText = reused;
					_lastParsedTextCreationValues.availableSize = availableSizeWithoutPadding;
				}
				else if (CustomTextLayout is null
					&& TextTrimming == TextTrimming.Clip
					&& ParsedText is UnicodeText { KeepsWholeText: true } clipped)
				{
					// MUX Reference ParagraphNode.cpp, tag winui3/release/2.4.0, commit e8442d07a
					// ParagraphNode::ArrangeCore: a clipped block keeps the lines it was measured with and places them in the
					// arranged width; it isn't laid out again. WinUI formats each kept line again from its start at the arrange
					// width, so the measured line ends are only WinUI's when measure dropped no line (MaxLines, the height);
					// otherwise the text is laid out again at the arranged width.
					ParsedText = clipped.AtSize(availableSizeWithoutPadding);
					_lastParsedTextCreationValues.availableSize = availableSizeWithoutPadding;
				}
				else
				{
					ParsedText = ParseText(availableSizeWithoutPadding, out _);
				}
			}

			var result = base.ArrangeOverride(finalSize);
			IsTextTrimmed = TextRules.IsTrimmed(ParsedText, TextTrimming, availableSizeWithoutPadding.Width, this);
			// Long text is recorded in bands, laid out here, outside the render walk.
			TextBandHost.Update(this, (TextVisual)Visual, ParsedText, padding, result.Width, IsTextMirrored);

			return result;
		}

		/// <summary>Whether a <c>Clip</c> line is wider than the text area, <paramref name="textWidth"/> wide.</summary>
		// The layout is never wider than its measured width, so a block that fits reads nothing more.
		internal bool CutsLine(double textWidth)
			=> _lastParsedTextCreationValues.outSize.Width > textWidth
				&& TextTrimming == TextTrimming.Clip
				&& TextRules.ClipCutsLine(ParsedText, textWidth, this);

		/// <summary>Whether an arrange at another width may change where the drawing cuts the line (<see cref="CutsLine"/>).</summary>
		// A block is arranged at least at its desired width, the line's or the measure's if narrower: a line cut at an earlier
		// arranged width is wider than the measure's width, and one cut at the new width is wider than that.
		internal bool CutMayDependOnArrangedWidth()
			=> TextTrimming == TextTrimming.Clip
				&& _lastParsedTextCreationValues.outSize.Width > Math.Min(_textLayoutWidth, LayoutView.ContentWidth);

		/// <summary>
		/// Clips the drawing at the end of the text area, for a cut line (<see cref="CutsLine"/>). The session draws in the
		/// engine's coordinates (<see cref="TextLayoutView.PushContentTransform"/>), <paramref name="textWidth"/> wide.
		/// </summary>
		internal void PushCutClip(Uno.UI.Composition.Drawing.IDrawingSession session, double textWidth)
		{
			// MUX Reference ParagraphNode.cpp, ParagraphNode::TrimLineIfNecessary: WinUI collapses a cut line at the
			// paragraph's width, at its end only. The lines are drawn whole here, so the drawing is clipped at that end,
			// and nowhere else: the element, padding included, stays as it is for hit-testing and its own clip. The clip is
			// the whole block's, so a fitting line's overhang past the end is cut too.
			// Far reaches past any glyph's overhang; vertically the clip spans the layout's height (bands draw at the
			// text's own y), so no line of a long text falls outside it.
			const double Far = 1_000_000;
			var top = -Far;
			var height = _lastParsedTextCreationValues.outSize.Height + 2 * Far;
			session.ClipRect(ParsedText.IsBaseDirectionRightToLeft
				? new Rect(0, top, Far, height)
				: new Rect(-Far, top, Far + textWidth, height));
		}

		internal bool RenderSelection
		{
			set
			{
				if (_renderSelection != value)
				{
					_renderSelection = value;
					InvalidateSelectionHighlight();
				}
			}
		}

		internal (int index, CompositionBrush brush)? RenderCaret
		{
			get => _caretPaint;
			set
			{
				if (_caretPaint != value)
				{
					if (TextBandHost.Find(Visual) is { } bands)
					{
						// The caret is in the top layer of its line's band.
						if (_caretPaint is { } old)
						{
							bands.InvalidateIndex(old.index, TextDrawLayers.Top);
						}
						_caretPaint = value;
						bands.SetCaret(value?.index);
						if (value is { } caret)
						{
							bands.InvalidateIndex(caret.index, TextDrawLayers.Top);
						}
						return;
					}

					_caretPaint = value;
					InvalidateInlineAndRequireRepaint();
				}
			}
		}

		internal void Draw(in Visual.PaintingSession session)
		{
			if (TextBandHost.Find(Visual) is not null)
			{
				return; // its bands draw the text
			}

#if DEBUG
			RichTextPagePainter.CheckCompositionMirrors(this, new TextFlowMirror(RenderSize.Width, IsTextMirrored));
#endif
			var view = LayoutView;
			view.PushContentTransform(session.Session);
			if (CutsLine(view.ContentWidth))
			{
				PushCutClip(session.Session, view.ContentWidth);
			}
			DrawText(session, 0, int.MaxValue, TextDrawLayers.All);
			session.Session.Restore();
			DrawingFinished?.Invoke(this, EventArgs.Empty);
		}

		/// <summary>
		/// Fills <paramref name="highlighters"/> with what a draw highlights: the text's highlighters, then the selection's,
		/// kept in <paramref name="selectionHighlighter"/> and changed only when the selection or its color change, so a band's
		/// draw allocates nothing for them.
		/// </summary>
		internal void CollectHighlighters(List<TextHighlighter> highlighters, ref TextHighlighter? selectionHighlighter)
		{
			highlighters.Clear();
			var textHighlighters = TextHighlighters;
			for (var i = 0; i < textHighlighters.Count; i++)
			{
				highlighters.Add(textHighlighters[i]);
			}

			// Like CTextBlock::UpdateSelectionHighlightColor, a null brush means the default selection color.
			var selectionHighlightColor = SelectionHighlightColor ?? DefaultBrushes.SelectionHighlightColor;
			if (_renderSelection && selectionHighlightColor.Color.A != 0)
			{
				selectionHighlighter ??= new TextHighlighter { Ranges = { default } };
				if (!ReferenceEquals(selectionHighlighter.Background, selectionHighlightColor))
				{
					selectionHighlighter.Background = selectionHighlightColor;
				}
				if (!ReferenceEquals(selectionHighlighter.Foreground, DefaultBrushes.SelectedTextForegroundColor))
				{
					selectionHighlighter.Foreground = DefaultBrushes.SelectedTextForegroundColor;
				}
				var (start, length) = (Math.Min(Selection.start, Selection.end), Math.Abs(Selection.start - Selection.end));
				if (selectionHighlighter.Ranges[0].StartIndex != start || selectionHighlighter.Ranges[0].Length != length)
				{
					selectionHighlighter.Ranges[0] = new TextRange { StartIndex = start, Length = length };
				}
				highlighters.Add(selectionHighlighter);
			}
		}

		/// <summary>
		/// Draws these lines' layers of the text, from the text's origin (inside the padding), with <paramref name="highlighters"/>
		/// from <see cref="CollectHighlighters"/>, or the current ones when null. A draw of some lines fills
		/// <paramref name="lineDraws"/> with them (a new list when null).
		/// </summary>
		internal void DrawText(in Visual.PaintingSession session, int firstLine, int lineCount, TextDrawLayers layers, List<TextHighlighter>? highlighters = null, List<UnicodeText.LineDraw>? lineDraws = null)
		{
			TextBrushes.Update(this);

			// Like CTextBlock::UpdateSelectionHighlightColor, a null brush means the default selection color.
			var selectionHighlightColor = SelectionHighlightColor ?? DefaultBrushes.SelectionHighlightColor;
			IEnumerable<TextHighlighter> highligherters = highlighters ?? (_renderSelection && selectionHighlightColor.Color.A != 0 ? TextHighlighters.Append(new TextHighlighter
			{
				Background = selectionHighlightColor,
				Foreground = DefaultBrushes.SelectedTextForegroundColor,
				Ranges =
				{
					new TextRange
					{
						StartIndex = Math.Min(Selection.start, Selection.end),
						Length = Math.Abs(Selection.start - Selection.end)
					}
				}
			}) : TextHighlighters);
			(int startIndex, int length)? compositionRange = null;
			if (OwningTextBox is { IsComposing: true, CompositionUnderlineLength: > 0 } owningTextBox)
			{
				compositionRange = (owningTextBox.CompositionUnderlineStart, owningTextBox.CompositionUnderlineLength);
			}
			var caret = _caretPaint is { } c ? (c.index, c.brush, CaretThickness) : ((int, CompositionBrush, float)?)null;
			if (firstLine == 0 && lineCount == int.MaxValue && layers == TextDrawLayers.All)
			{
				ParsedText.Draw(this, session, caret, highligherters, compositionRange);
			}
			else if (ParsedText is BlockStackParsedText stack)
			{
				stack.Draw(this, session, caret, highligherters, compositionRange, firstLine, lineCount, layers);
			}
			else
			{
				var text = (UnicodeText)ParsedText;
				lineDraws ??= new();
				lineDraws.Clear();
				var endLine = (int)Math.Min((long)Math.Max(0, firstLine) + Math.Max(0, lineCount), text.VisualLineCount);
				for (var line = Math.Max(0, firstLine); line < endLine; line++)
				{
					lineDraws.Add(text.GetLineDrawAt(line, 0));
				}

				var buffers = UnicodeText.RentDrawBuffers();
				try
				{
					text.DrawLayers(this, session, lineDraws, 0, caret, highligherters, compositionRange, layers, pageLine: 0, highlightOffset: 0, buffers);
					if ((layers & TextDrawLayers.Glyphs) != 0)
					{
						UnicodeText.FlushGlyphs(session.Session, buffers);
					}
				}
				finally
				{
					UnicodeText.ReturnDrawBuffers(buffers);
				}
			}
		}

		/// <summary>
		/// Gets the line height of the TextBlock either
		/// based on the LineHeight property or the default
		/// font line height.
		/// </summary>
		/// <returns>Computed line height</returns>
		private FontDetails GetDefaultFontDetails()
		{
			var scaledSize = Uno.UI.Xaml.Core.TextScaleHelper.GetScaledFontSize(FontSize, Uno.UI.Xaml.Core.CoreServices.Instance.FontScale, IsTextScaleFactorEnabled && !Uno.UI.FeatureConfiguration.Font.IgnoreTextScaleFactor);
			var (details, task) = FontDetailsCache.GetFont(FontFamily?.Source, (float)scaledSize, FontWeight, FontStretch, FontStyle);
			if (task.IsCompletedSuccessfully)
			{
				return task.Result;
			}
			else
			{
				task.ContinueWith(_ =>
				{
					NativeDispatcher.Main.Enqueue(OnFontLoaded);
				});
				return details;
			}
		}

		private int GetCharacterIndexAtPoint(Point point, bool extended = false) => LayoutView.GetIndexAt(point, false, extended);

		// A brush its inlines draw with changed in place: the parsed text keeps the brush and reads its color when it draws.
		internal void InvalidateInk(TextDrawLayers layers)
		{
			if (TextBandHost.Find(Visual) is { } bands)
			{
				bands.InvalidateLayers(layers);
			}
			else
			{
				Visual.Compositor.InvalidateRender(Visual);
			}
		}

		// Invalidate Inlines measure and repaint text when any IBlock properties used during measuring change:

		private void InvalidateInlineAndRequireRepaint()
		{
			if (TextBandHost.Find(Visual) is { } bands)
			{
				bands.SetCaret(_caretPaint?.index);
				bands.InvalidateLayers(TextDrawLayers.All);
			}
			else
			{
				Visual.Compositor.InvalidateRender(Visual);
			}
		}

		// InvalidateTextBlock and an inlines change invalidate measure, and the parse that follows repaints (see ParsedText),
		// so they do not invalidate the render themselves: a block that is collapsed or not in the tree is not measured
		// and stays off the compositor.
		partial void OnForegroundChangedPartial() => InvalidateInlineAndRequireRepaint();
		partial void OnMaxLinesChangedPartial() => InvalidateInlineAndRequireRepaint();
		partial void OnTextWrappingChangedPartial() => InvalidateInlineAndRequireRepaint();
		partial void OnLineHeightChangedPartial() => InvalidateInlineAndRequireRepaint();
		partial void OnLineStackingStrategyChangedPartial() => InvalidateInlineAndRequireRepaint();
		partial void OnSelectionHighlightColorChangedPartial(SolidColorBrush brush) => InvalidateSelectionHighlight();

		private void OnTextHighlightersChanged(object? sender, NotifyCollectionChangedEventArgs e)
		{
			if (e.OldItems is not null)
			{
				foreach (var item in e.OldItems)
				{
					if (item is TextHighlighter highlighter)
					{
						if (_textHighlighterDisposables.Remove(highlighter, out var disposable))
						{
							disposable.Dispose();
						}
					}
				}
			}
			if (e.NewItems is not null)
			{
				foreach (var item in e.NewItems)
				{
					if (item is TextHighlighter highlighter)
					{
						var backgroundDisposable = highlighter.RegisterDisposablePropertyChangedCallback(TextHighlighter.BackgroundProperty, (_, _) => OnTextHighlighterPropertyChanged(highlighter));
						var foregroundDisposable = highlighter.RegisterDisposablePropertyChangedCallback(TextHighlighter.ForegroundProperty, (_, _) => OnTextHighlighterPropertyChanged(highlighter));
						NotifyCollectionChangedEventHandler onCollectionChanged = (_, e) => OnTextHighlighterRangesChanged(e);
						var rangesDisposable = Disposable.Create(() => ((ObservableCollection<TextRange>)highlighter.Ranges).CollectionChanged -= onCollectionChanged);
						((ObservableCollection<TextRange>)highlighter.Ranges).CollectionChanged += onCollectionChanged;
						var disposable = new CompositeDisposable();
						disposable.Add(backgroundDisposable);
						disposable.Add(foregroundDisposable);
						disposable.Add(rangesDisposable);
						_textHighlighterDisposables.Add(highlighter, disposable);
					}
				}
			}

			TextBrushes.OnHighlightersChanged(this, TextHighlighters);
			if (TextBandHost.Find(Visual) is { } bands && e.Action is not NotifyCollectionChangedAction.Reset)
			{
				InvalidateHighlighterBands(bands, e.OldItems);
				InvalidateHighlighterBands(bands, e.NewItems);
			}
			else
			{
				InvalidateHighlights();
			}

			static void InvalidateHighlighterBands(TextBandHost bands, IList? highlighters)
			{
				foreach (var item in highlighters ?? Array.Empty<object>())
				{
					if (item is TextHighlighter highlighter)
					{
						bands.InvalidateRanges(highlighter.Ranges, HighlightLayers);
					}
				}
			}
		}

		// A highlight changes its characters' fills and their glyphs' color: a highlighter without a foreground takes the
		// theme's, and under high contrast any highlight background makes the glyphs the selection foreground.
		private const TextDrawLayers HighlightLayers = TextDrawLayers.Fills | TextDrawLayers.Glyphs;

		private void OnTextHighlighterRangesChanged(NotifyCollectionChangedEventArgs e)
		{
			if (TextBandHost.Find(Visual) is { } bands && e.Action is not NotifyCollectionChangedAction.Reset)
			{
				bands.InvalidateRanges(e.OldItems, HighlightLayers);
				bands.InvalidateRanges(e.NewItems, HighlightLayers);
			}
			else
			{
				// Cleared: the old ranges are gone with the event.
				InvalidateHighlights();
			}
		}

		private void OnTextHighlighterPropertyChanged(TextHighlighter highlighter)
		{
			TextBrushes.OnHighlightersChanged(this, TextHighlighters);
			if (TextBandHost.Find(Visual) is { } bands)
			{
				bands.InvalidateRanges(highlighter.Ranges, HighlightLayers);
			}
			else
			{
				InvalidateInlineAndRequireRepaint();
			}
		}

		private void InvalidateHighlights()
		{
			if (TextBandHost.Find(Visual) is { } bands)
			{
				bands.InvalidateLayers(HighlightLayers);
			}
			else
			{
				InvalidateInlineAndRequireRepaint();
			}
		}

		// The selection is drawn, or not, or in another color: the bands of the selected characters.
		private void InvalidateSelectionHighlight()
		{
			if (TextBandHost.Find(Visual) is { } bands)
			{
				bands.InvalidateRange(Selection.start, Selection.end, HighlightLayers);
			}
			else
			{
				InvalidateInlineAndRequireRepaint();
			}
		}

		// A banded text records again only the bands of the characters whose selected state changed.
		private void InvalidateSelection()
		{
			if (TextBandHost.Find(Visual) is { } bands)
			{
				var drawn = bands.DrawnSelection;
				bands.DrawnSelection = Selection;
				if (_renderSelection)
				{
					bands.InvalidateSelectionChange(drawn, Selection, HighlightLayers);
				}
			}
			else
			{
				InvalidateInlineAndRequireRepaint();
			}
		}

		// A font the layout fell back from has loaded.
		void UnicodeText.IFontCacheUpdateListener.Invalidate() => InvalidateTextBlock();

		void IBlock.Invalidate(bool updateText) => InvalidateInlineAndRequireRepaint();
		string IBlock.GetText() => Text;

		partial void OnSelectionChanged()
		{
			InvalidateSelection();

			var start = Math.Min(Selection.start, Selection.end);
			var end = Math.Max(Selection.start, Selection.end);
			SelectedTextCache.OnSelectionChanged(this, SelectedTextProperty);

			if (start == end)
			{
				// No selection left to grab: drop the touch grippers.
				HideGrippers();
			}
		}

		partial void SetupInlines() => RenderSelection = IsTextSelectionEnabled;

		private void OnKeyDown(KeyRoutedEventArgs args)
		{
			switch (args.Key)
			{
				case VirtualKey.C when args.KeyboardModifiers.HasFlag(_platformCtrlKey):
					CopySelectionToClipboard();
					args.Handled = true;
					break;
				case VirtualKey.A when args.KeyboardModifiers.HasFlag(_platformCtrlKey):
					SelectAll();
					args.Handled = true;
					break;
			}
		}

		private void OnTapped(TappedRoutedEventArgs e)
		{
			// Touch tapping is owned by the pointer-released touch path
			if (IsTextSelectionEnabled && e.PointerDeviceType == PointerDeviceType.Mouse)
			{
				Selection = default;
			}
		}

		private void OnDoubleTapped(DoubleTappedRoutedEventArgs e)
		{
			if (IsTextSelectionEnabled)
			{
				if (GetCharacterIndexAtPoint(e.GetPosition(this), true) is var index and >= 0)
				{
					var chunk = ParsedText.GetWordAt(index, true);

					Selection = new Range(chunk.start, chunk.start + chunk.length);

					if (e.PointerDeviceType is not PointerDeviceType.Mouse && chunk.length > 0)
					{
						ShowGrippers();
					}
				}
			}
		}

		public void CopySelectionToClipboard()
		{
			if (Selection.start != Selection.end)
			{
				var text = SelectedText;
				var dataPackage = new DataPackage();
				dataPackage.SetText(text);
				Clipboard.SetContent(dataPackage);
			}
		}

		public void SelectAll() => Selection = new Range(0, Text.Length);

		// TODO: move to TextBlock.cs when we implement SelectionHighlightColor for the other platforms
		#region SelectionHighlightColor (DP)
		public SolidColorBrush SelectionHighlightColor
		{
			get => (SolidColorBrush)GetValue(SelectionHighlightColorProperty);
			set => SetValue(SelectionHighlightColorProperty, value);
		}

		public static DependencyProperty SelectionHighlightColorProperty { get; } =
			DependencyProperty.Register(
				nameof(SelectionHighlightColor),
				typeof(SolidColorBrush),
				typeof(TextBlock),
				new FrameworkPropertyMetadata(
					DefaultBrushes.SelectionHighlightColor,
					propertyChangedCallback: (s, e) => ((TextBlock)s)?.OnSelectionHighlightColorChanged((SolidColorBrush)e.OldValue, (SolidColorBrush)e.NewValue)));

		private void OnSelectionHighlightColorChanged(SolidColorBrush? oldBrush, SolidColorBrush? newBrush)
		{
			oldBrush ??= DefaultBrushes.SelectionHighlightColor;
			newBrush ??= DefaultBrushes.SelectionHighlightColor;

			_selectionHighlightBrushChangedSubscription?.Dispose();
			_selectionHighlightBrushChangedSubscription = Brush.SetupBrushChanged(newBrush, ref _selectionHighlightColorChanged, () => OnSelectionHighlightColorChangedPartial(newBrush));
		}

		partial void OnSelectionHighlightColorChangedPartial(SolidColorBrush brush);
		#endregion

		#region SelectedText (DP - readonly)
		public static DependencyProperty SelectedTextProperty { get; } =
			DependencyProperty.Register(
				nameof(SelectedText), typeof(string),
				typeof(TextBlock),
				new FrameworkPropertyMetadata(string.Empty) { PropMethodCall = SelectedTextCache.PropertyMethod });

		public string SelectedText => (string)this.GetValue(SelectedTextProperty);

		bool ISelectedTextSource.HasSelection => Selection.start != Selection.end;

		string ISelectedTextSource.BuildSelectedText()
		{
			if (OwningTextBox is { DisplayBlockHoldsNoText: true })
			{
				return string.Empty;
			}

			var text = Text ?? string.Empty;
			var start = Math.Min(Math.Min(Selection.start, Selection.end), text.Length);
			var end = Math.Min(Math.Max(Selection.start, Selection.end), text.Length);
			return text[start..end];
		}
		#endregion

		/// <summary>
		/// Returns a mask that represents the alpha channel of the text as a CompositionBrush.
		/// This brush can be used with CompositionMaskBrush or DropShadow.Mask to create shaped effects.
		/// </summary>
		/// <returns>A CompositionBrush representing the text as an alpha mask.</returns>
		public CompositionBrush GetAlphaMask()
		{
			var compositor = Compositor.GetSharedCompositor();
			var surface = new AlphaMaskSurface(compositor, Visual);
			var brush = compositor.CreateSurfaceBrush(surface);
			brush.Stretch = CompositionStretch.None;
			return brush;
		}

		#region SelectionFlyout Support
		// Ported from: microsoft-ui-xaml2/src/dxaml/xcp/core/text/common/TextSelectionManager.cpp (lines 3381-3420)
		// TextSelectionManager::UpdateSelectionFlyoutVisibility

		private PointerDeviceType _lastInputDeviceType
		{
			get => _selectionState?.LastInputDeviceType ?? default;
			set
			{
				if (value != default || _selectionState is not null)
				{
					EnsureSelectionState().LastInputDeviceType = value;
				}
			}
		}

		private Point _lastPointerPosition
		{
			get => _selectionState?.LastPointerPosition ?? default;
			set
			{
				if (value != default || _selectionState is not null)
				{
					EnsureSelectionState().LastPointerPosition = value;
				}
			}
		}

		private bool _isSelectionFlyoutUpdateQueued
		{
			get => _selectionState?.IsSelectionFlyoutUpdateQueued ?? false;
			set
			{
				if (value || _selectionState is not null)
				{
					EnsureSelectionState().IsSelectionFlyoutUpdateQueued = value;
				}
			}
		}

		private bool HasSelectionFlyout() => SelectionFlyout is not null;

		/// <summary>
		/// Called from OnPointerReleased to handle touch/pen tap selection and queue a SelectionFlyout
		/// visibility update. Mouse input is handled on the pressed/move side and ignored here (matching WinUI).
		/// </summary>
		partial void OnPointerReleasedForSelectionFlyout(PointerRoutedEventArgs e)
		{
			// Mouse doesn't get the gripper/selection-flyout treatment (matching WinUI behavior).
			if (e.Pointer.PointerDeviceType is PointerDeviceType.Mouse || !IsTextSelectionEnabled)
			{
				return;
			}

			var down = _lastPointerDownPoint;
			_lastPointerDownPoint = null;

			if (FindHyperlinkAt(e) is not null)
			{
				// Tapping a hyperlink: navigation is handled elsewhere, don't start a selection.
				return;
			}

			if (down is null)
			{
				return;
			}

			var touchHoldTime = e.GetCurrentPoint(null).Timestamp - down.Timestamp;
			if (touchHoldTime >= Microsoft.UI.Input.GestureRecognizer.HoldMinDelayMicroseconds)
			{
				// Long-press: the context menu was already opened through the Holding gesture
				// (ContextRequested).
				return;
			}

			TouchTap(e.GetCurrentPoint(this).Position);
			QueueUpdateSelectionFlyoutVisibility(e.Pointer.PointerDeviceType, e.GetCurrentPoint(this).Position);
		}

		private void QueueUpdateSelectionFlyoutVisibility(PointerDeviceType deviceType, Point position)
		{
			_lastInputDeviceType = deviceType;
			_lastPointerPosition = position;

			// Prevent duplicate queued updates (matching TextBox behavior)
			if (!_isSelectionFlyoutUpdateQueued)
			{
				_isSelectionFlyoutUpdateQueued = true;
				DispatcherQueue.TryEnqueue(() => UpdateSelectionFlyoutVisibility());
			}
		}

		private void UpdateSelectionFlyoutVisibility()
		{
			// Reset the queued flag
			_isSelectionFlyoutUpdateQueued = false;

			var selectionAtFlyoutClosingPress = _selectionAtFlyoutClosingPress;
			_selectionAtFlyoutClosingPress = null;

			if (!HasSelectionFlyout() || TextControlFlyoutHelper.IsOpen(ContextFlyout))
			{
				return;
			}

			var selectionLength = Math.Abs(Selection.end - Selection.start);
			var showMode = FlyoutShowMode.Transient;
			var shouldShow = false;

			switch (_lastInputDeviceType)
			{
				case PointerDeviceType.Mouse:
					// Mouse doesn't show SelectionFlyout (matching WinUI behavior)
					shouldShow = false;
					break;
				case PointerDeviceType.Pen:
				case PointerDeviceType.Touch:
					if (selectionLength > 0 && selectionAtFlyoutClosingPress != Selection)
					{
						shouldShow = true;
						showMode = FlyoutShowMode.Transient;
					}
					break;
				default:
					shouldShow = false;
					break;
			}

			if (shouldShow)
			{
				// Get selection bounds and adjust flyout position (Y = top of selection)
				var position = _lastPointerPosition;

				var startIndex = Math.Min(Selection.start, Selection.end);
				var endIndex = Math.Max(Selection.start, Selection.end);
				var view = LayoutView;
				var startRect = view.GetRectForIndex(startIndex);
				var endRect = view.GetRectForIndex(endIndex);
				var selectionTop = Math.Min(startRect.Top, endRect.Top);

				position = new Point(position.X, selectionTop);

				if (SelectionFlyout is { } selectionFlyout)
				{
					TextControlFlyoutHelper.ShowAt(selectionFlyout, this, position, showMode);
				}
			}
			else
			{
				// Close SelectionFlyout if it's open and we shouldn't show it
				if (SelectionFlyout?.IsOpen == true)
				{
					SelectionFlyout.Hide();
				}
			}

			// Reset input device type after processing (matching WinUI behavior)
			_lastInputDeviceType = default;
		}
		#endregion

		#region Touch selection grippers
		// The gripper visuals and all the drag/positioning mechanics live in the shared
		// TextSelectionGripperPresenter (also used by TextBox). A TextBlock has no caret/insertion point,
		// so its GripperMode is only ever Hidden or Both (a non-empty selection).

		// Test hook: the pair of selection grippers when they are currently showing, otherwise null.
		internal (CaretWithStemAndThumb start, CaretWithStemAndThumb end)? SelectionGrippersForTesting
			=> _gripperPresenter?.VisibleGrippersForTesting;

		private void ShowGrippers()
		{
			if (!IsTextSelectionEnabled)
			{
				return;
			}

			_gripperPresenter ??= new TextSelectionGripperPresenter(this);
			_grippersShown = true;
			_gripperPresenter.Update();
		}

		private void HideGrippers()
		{
			_grippersShown = false;
			_gripperPresenter?.Hide();
		}

		// Touch tap handling: select the tapped word (and show the grippers), or keep an existing
		// selection if the tap landed inside it. The point is relative to the TextBlock.
		private void TouchTap(Point point)
		{
			var index = Math.Max(0, LayoutView.GetIndexAt(point, true, true));

			var selStart = Math.Min(Selection.start, Selection.end);
			var selEnd = Math.Max(Selection.start, Selection.end);
			if (selStart != selEnd && selStart <= index && index < selEnd)
			{
				// Tapped inside the current selection: keep it and re-show the grippers/flyout.
				ShowGrippers();
				return;
			}

			var chunk = ParsedText.GetWordAt(index, true);
			Selection = new Range(chunk.start, chunk.start + chunk.length);
			if (chunk.length > 0)
			{
				ShowGrippers();
			}
			else
			{
				HideGrippers();
			}
		}

		#region ITextSelectionGripperHost
		IGripperTextSurface ITextSelectionGripperHost.GripperTextSurface => this;

		// Ancestor-clipped, not the raw bounds: see the matching comment on TextBox.
		Rect ITextSelectionGripperHost.GetClipBounds(UIElement element) => this.GetGlobalBoundsWithOptions(
			ignoreClipping: false,
			ignoreClippingOnScrollContentPresenters: false,
			useTargetInformation: false);

		GripperMode ITextSelectionGripperHost.GripperMode => _grippersShown ? GripperMode.Both : GripperMode.Hidden;

		int ITextSelectionGripperHost.SelectionLowerIndex => Math.Min(Selection.start, Selection.end);

		int ITextSelectionGripperHost.SelectionUpperIndex => Math.Max(Selection.start, Selection.end);

		void ITextSelectionGripperHost.SetGripperSelection(int start, int end) => Selection = new Range(start, end);

		// A TextBlock never reports GripperMode.EndOnly, so this is only a defensive fallback.
		void ITextSelectionGripperHost.MoveGripperCaret(int index) => Selection = new Range(index, index);

		// A TextBlock doesn't scroll its own content, so there's nothing to bring into view.
		void ITextSelectionGripperHost.ScrollForGripper(bool isEndGripper) { }

		void ITextSelectionGripperHost.OnGripperPressed(PointerRoutedEventArgs args) => DismissSelectionFlyoutForPointerPress();

		void ITextSelectionGripperHost.OnGripperPointerLost() { }

		// Dismiss the selection flyout (the floating copy bar) when a touch interaction begins, so it
		// doesn't linger next to a context menu opened on the same gesture.
		internal void DismissSelectionFlyoutForPointerPress() => TextControlFlyoutHelper.CloseIfOpen(SelectionFlyout);

		void ITextSelectionGripperHost.RequestGripperContextMenu(PointerRoutedEventArgs args)
		{
			var contextArgs = new ContextRequestedEventArgs();
			contextArgs.SetGlobalPoint(args.GetCurrentPoint(null).Position);
			OnContextRequested(this, contextArgs);
		}

		// A TextBlock only ever shows Both-mode grippers over a real selection, so there's never a collapsed
		// caret to re-open the flyout over; allowEmptySelection is irrelevant here.
		void ITextSelectionGripperHost.QueueGripperSelectionFlyout(PointerRoutedEventArgs args, bool allowEmptySelection)
		{
			// The only flyout update that no press on the text precedes: a record left by an earlier press isn't this tap's.
			_selectionAtFlyoutClosingPress = null;
			QueueUpdateSelectionFlyoutVisibility(args.Pointer.PointerDeviceType, args.GetCurrentPoint(this).Position);
		}

		// Both grippers sit on the current selection's edges, so tapping either one keeps the selection and
		// re-shows the grippers/flyout — there's no insertion handle (or editable caret) to re-place, so press
		// and anchorIndex are unused here.
		bool ITextSelectionGripperHost.OnGripperTapped(Microsoft.UI.Input.PointerPoint press, int anchorIndex)
		{
			ShowGrippers();
			return true;
		}
		#endregion
		#endregion

		/// <summary>
		/// Fires the ContextMenuOpening event synchronously and returns whether it was handled.
		/// </summary>
		/// <remarks>
		/// Ported from CTextBlock::FireContextMenuOpeningEventSynchronously (TextBlock.cpp:4107)
		/// and TextControlHelper::OnContextMenuOpeningHandler (TextControlHelper.h:10).
		///
		/// WinUI does this->TransformToRoot(point) then divides by rasterization scale.
		/// In Uno/Skia, TransformToVisual(null) already yields DIP coordinates.
		/// </remarks>
		internal bool FireContextMenuOpeningEventSynchronously(Point point)
		{
			// WinUI: TransformToRoot + pointerPosition /= zoomScale
			var rootPoint = TransformToVisual(null).TransformPoint(point);

			var args = new ContextMenuEventArgs(rootPoint.X, rootPoint.Y);
			ContextMenuOpening?.Invoke(this, args);
			return args.Handled;
		}
#nullable disable
	}
}
