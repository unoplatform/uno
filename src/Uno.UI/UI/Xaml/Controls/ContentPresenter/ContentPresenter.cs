using System;
using System.Collections.Generic;
using System.Text;
using System.Collections;
using System.Diagnostics;
using System.Linq;
using Uno.Extensions;
using Uno.UI.DataBinding;
using Uno.Foundation.Logging;
using Microsoft.UI.Xaml.Media.Animation;
using Microsoft.UI.Xaml.Data;
using Microsoft.UI.Xaml.Markup;
using Windows.Foundation;
using Uno.UI;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Text;
using Windows.UI.Text;
using Microsoft.UI.Composition;
using Uno.UI.Controls;
using Uno.UI.Helpers.Boxes;
using Uno.UI.Xaml;
using Uno.UI.Xaml.Controls;

using Point = Windows.Foundation.Point;
using Rect = Windows.Foundation.Rect;

#if UNO_REFERENCE_API
using View = Microsoft.UI.Xaml.UIElement;
using ViewGroup = Microsoft.UI.Xaml.UIElement;
using System.Buffers;
using Uno.Disposables;
using Uno.Foundation.Extensibility;
#endif

namespace Microsoft.UI.Xaml.Controls;

/// <summary>
/// Declares a Content presenter
/// </summary>
/// <remarks>
/// The content presenter is used for compatibility with WPF concepts,
/// but the ContentSource property is not available, because there are ControlTemplates for now.
/// </remarks>
[ContentProperty(Name = nameof(Content))]
public partial class ContentPresenter : FrameworkElement, IFrameworkTemplatePoolAware
{

	private bool _firstLoadResetDone;
	private View _contentTemplateRoot;
	private bool _appliedTemplate;

	/// <summary>
	/// Will be set to either the result of ContentTemplateSelector or to ContentTemplate, depending on which is used
	/// </summary>
	private DataTemplate _dataTemplateUsedLastUpdate;

	public ContentPresenter()
	{
		UpdateLastUsedTheme();

		InitializePlatform();
	}

	public BrushTransition BackgroundTransition { get; set; }

	private protected override ContainerVisual CreateElementVisual() => Compositor.GetSharedCompositor().CreateBorderVisual();

	partial void InitializePlatform();

	/// <summary>
	/// Indicates if the content should inherit templated parent from the presenter, or its templated parent.
	/// </summary>
	/// <remarks>Clear this flag to let the control nested directly under this ContentPresenter to inherit the correct templated parent</remarks>
	internal bool SynchronizeContentWithOuterTemplatedParent { get; set; } = true;

	/// <summary>
	/// Flag indicating whether the content presenter uses implicit text block to render its content.
	/// </summary>
	internal bool IsUsingDefaultTemplate { get; private set; }

	/// <summary>
	/// Determines if the current ContentPresenter is hosting a native control.
	/// </summary>
	/// <remarks>This is used to alter the propagation of the templated parent.</remarks>
	internal bool IsNativeHost { get; set; }

	internal DataTemplate SelectedContentTemplate => _dataTemplateUsedLastUpdate;

	#region Content DependencyProperty

	public object Content
	{
		get { return (object)GetValue(ContentProperty); }
		set { SetValue(ContentProperty, value); }
	}

	public static DependencyProperty ContentProperty { get; } =
		DependencyProperty.Register(
			nameof(Content),
			typeof(object),
			typeof(ContentPresenter),
			new FrameworkPropertyMetadata(
				defaultValue: null,
				options: FrameworkPropertyMetadataOptions.AffectsMeasure,
				propertyChangedCallback: (s, e) => ((ContentPresenter)s)?.OnContentChanged(e.OldValue, e.NewValue)
			)
		);

	#endregion

	#region ContentTemplate DependencyProperty

	public DataTemplate ContentTemplate
	{
		get { return (DataTemplate)GetValue(ContentTemplateProperty); }
		set { SetValue(ContentTemplateProperty, value); }
	}

	// Using a DependencyProperty as the backing store for ContentTemplate.  This enables animation, styling, binding, etc...
	public static DependencyProperty ContentTemplateProperty { get; } =
		DependencyProperty.Register(
			nameof(ContentTemplate),
			typeof(DataTemplate),
			typeof(ContentPresenter),
			new FrameworkPropertyMetadata(
				null,
				FrameworkPropertyMetadataOptions.ValueDoesNotInheritDataContext | FrameworkPropertyMetadataOptions.AffectsMeasure,
				(s, e) => ((ContentPresenter)s)?.OnContentTemplateChanged(e.OldValue as DataTemplate, e.NewValue as DataTemplate)
			)
		);
	#endregion

	#region ContentTemplateSelector DependencyProperty

	public DataTemplateSelector ContentTemplateSelector
	{
		get { return (DataTemplateSelector)GetValue(ContentTemplateSelectorProperty); }
		set { SetValue(ContentTemplateSelectorProperty, value); }
	}

	public static DependencyProperty ContentTemplateSelectorProperty { get; } =
		DependencyProperty.Register(
			"ContentTemplateSelector",
			typeof(DataTemplateSelector),
			typeof(ContentPresenter),
			new FrameworkPropertyMetadata(
				null,
				(s, e) => ((ContentPresenter)s)?.OnContentTemplateSelectorChanged(e.OldValue as DataTemplateSelector, e.NewValue as DataTemplateSelector)
			)
		);
	#endregion

	#region Transitions Dependency Property

	public TransitionCollection ContentTransitions
	{
		get { return (TransitionCollection)this.GetValue(ContentTransitionsProperty); }
		set { this.SetValue(ContentTransitionsProperty, value); }
	}

	public static DependencyProperty ContentTransitionsProperty { get; } =
		DependencyProperty.Register("ContentTransitions", typeof(TransitionCollection), typeof(ContentPresenter), new FrameworkPropertyMetadata(null, OnContentTransitionsChanged));

	private static void OnContentTransitionsChanged(object dependencyObject, DependencyPropertyChangedEventArgs args)
	{
		var control = dependencyObject as ContentPresenter;

		if (control != null)
		{
			var oldValue = (TransitionCollection)args.OldValue;
			var newValue = (TransitionCollection)args.NewValue;

			control.UpdateContentTransitions(oldValue, newValue);
		}
	}

	#endregion

	#region BackgroundSizing DepedencyProperty
	[GeneratedDependencyProperty(DefaultValue = default(BackgroundSizing), ChangedCallback = true)]
	public partial BackgroundSizing BackgroundSizing { get; set; }
	private void OnBackgroundSizingChanged(DependencyPropertyChangedEventArgs e)
	{
		this.UpdateBackgroundSizing();
		base.OnBackgroundSizingChangedInner(e);
	}

	#endregion

	#region Foreground Dependency Property

	public
	Brush Foreground
	{
		get { return (Brush)this.GetValue(ForegroundProperty); }
		set { this.SetValue(ForegroundProperty, value); }
	}

	public static DependencyProperty ForegroundProperty { get; } =
		DependencyProperty.Register(
			"Foreground",
			typeof(Brush),
			typeof(ContentPresenter),
			new FrameworkPropertyMetadata(
				SolidColorBrushHelper.Black,
				FrameworkPropertyMetadataOptions.Inherits,
				propertyChangedCallback: (s, e) => ((ContentPresenter)s)?.OnForegroundColorChanged(e.OldValue as Brush, e.NewValue as Brush)
			)
		);

	#endregion

	#region FontWeight

	public FontWeight FontWeight
	{
		get { return (FontWeight)this.GetValue(FontWeightProperty); }
		set { this.SetValue(FontWeightProperty, value); }
	}

	public static DependencyProperty FontWeightProperty { get; } =
		DependencyProperty.Register(
			nameof(FontWeight),
			typeof(FontWeight),
			typeof(ContentPresenter),
			new FrameworkPropertyMetadata(
				FontWeights.Normal,
				FrameworkPropertyMetadataOptions.Inherits | FrameworkPropertyMetadataOptions.AffectsMeasure,
				(s, e) => ((ContentPresenter)s)?.OnFontWeightChanged((FontWeight)e.OldValue, (FontWeight)e.NewValue)
			)
		);

	#endregion

	#region FontSize

	public double FontSize
	{
		get { return (double)this.GetValue(FontSizeProperty); }
		set { this.SetValue(FontSizeProperty, Boxer.Box(value)); }
	}

	public static DependencyProperty FontSizeProperty { get; } =
		DependencyProperty.Register(
			nameof(FontSize),
			typeof(double),
			typeof(ContentPresenter),
			new FrameworkPropertyMetadata(
				14.0,
				FrameworkPropertyMetadataOptions.Inherits | FrameworkPropertyMetadataOptions.AffectsMeasure,
				(s, e) => ((ContentPresenter)s)?.OnFontSizeChanged((double)e.OldValue, (double)e.NewValue)
			)
		);

	#endregion

	#region IsTextScaleFactorEnabled

	public bool IsTextScaleFactorEnabled
	{
		get => (bool)GetValue(IsTextScaleFactorEnabledProperty);
		set => SetValue(IsTextScaleFactorEnabledProperty, value);
	}

	public static DependencyProperty IsTextScaleFactorEnabledProperty { get; } =
		DependencyProperty.Register(
			nameof(IsTextScaleFactorEnabled),
			typeof(bool),
			typeof(ContentPresenter),
			new FrameworkPropertyMetadata(
				BoolBoxes.True,
#if __SKIA__
				// AffectsMeasure only needed where Uno's own measure path calls GetScaledFontSize().
				FrameworkPropertyMetadataOptions.Inherits | FrameworkPropertyMetadataOptions.AffectsMeasure
#else
				FrameworkPropertyMetadataOptions.Inherits
#endif
			)
		);

	#endregion

	#region FontFamily

	public FontFamily FontFamily
	{
		get { return (FontFamily)this.GetValue(FontFamilyProperty); }
		set { this.SetValue(FontFamilyProperty, value); }
	}

	public static DependencyProperty FontFamilyProperty { get; } =
		DependencyProperty.Register(
			nameof(FontFamily),
			typeof(FontFamily),
			typeof(ContentPresenter),
			new FrameworkPropertyMetadata(
				FontFamily.Default,
				FrameworkPropertyMetadataOptions.Inherits | FrameworkPropertyMetadataOptions.AffectsMeasure,
				(s, e) => ((ContentPresenter)s)?.OnFontFamilyChanged(e.OldValue as FontFamily, e.NewValue as FontFamily)
			)
		);
	#endregion

	#region FontStyle

	public FontStyle FontStyle
	{
		get { return (FontStyle)this.GetValue(FontStyleProperty); }
		set { this.SetValue(FontStyleProperty, value); }
	}

	public static DependencyProperty FontStyleProperty { get; } =
		DependencyProperty.Register(
			nameof(FontStyle),
			typeof(FontStyle),
			typeof(ContentPresenter),
			new FrameworkPropertyMetadata(
				FontStyle.Normal,
				FrameworkPropertyMetadataOptions.Inherits | FrameworkPropertyMetadataOptions.AffectsMeasure,
				(s, e) => ((ContentPresenter)s)?.OnFontStyleChanged((FontStyle)e.OldValue, (FontStyle)e.NewValue)
			)
		);
	#endregion

	#region FontStretch

	[GeneratedDependencyProperty(ChangedCallbackName = nameof(OnFontStretchChanged), DefaultValue = FontStretch.Normal, Options = FrameworkPropertyMetadataOptions.Inherits)]
	public partial FontStretch FontStretch { get; set; }
	#endregion

	#region TextWrapping Dependency Property

	public TextWrapping TextWrapping
	{
		get { return (TextWrapping)this.GetValue(TextWrappingProperty); }
		set { this.SetValue(TextWrappingProperty, value); }
	}

	public static DependencyProperty TextWrappingProperty { get; } =
		DependencyProperty.Register(
			"TextWrapping",
			typeof(TextWrapping),
			typeof(ContentPresenter),
			new FrameworkPropertyMetadata(
				defaultValue: TextWrapping.NoWrap,
				propertyChangedCallback: (s, e) => ((ContentPresenter)s).OnTextWrappingChanged()
			)
		);

	private void OnTextWrappingChanged()
	{
		OnTextWrappingChangedPartial();
	}

	partial void OnTextWrappingChangedPartial();

	#endregion

	#region MaxLines Dependency Property

	public int MaxLines
	{
		get { return (int)this.GetValue(MaxLinesProperty); }
		set { this.SetValue(MaxLinesProperty, Boxer.Box(value)); }
	}

	public static DependencyProperty MaxLinesProperty { get; } =
		DependencyProperty.Register(
			nameof(MaxLines),
			typeof(int),
			typeof(ContentPresenter),
			new FrameworkPropertyMetadata(
				defaultValue: IntBoxes.Zero,
				options: FrameworkPropertyMetadataOptions.AffectsMeasure,
				propertyChangedCallback: (s, e) => ((ContentPresenter)s).OnMaxLinesChanged()
			)
		);

	private void OnMaxLinesChanged()
	{
		OnMaxLinesChangedPartial();
	}

	partial void OnMaxLinesChangedPartial();

	#endregion

	#region TextTrimming Dependency Property

	public TextTrimming TextTrimming
	{
		get { return (TextTrimming)this.GetValue(TextTrimmingProperty); }
		set { this.SetValue(TextTrimmingProperty, value); }
	}

	public static DependencyProperty TextTrimmingProperty { get; } =
		DependencyProperty.Register(
			"TextTrimming",
			typeof(TextTrimming),
			typeof(ContentPresenter),
			new FrameworkPropertyMetadata(
				defaultValue: TextTrimming.None,
				propertyChangedCallback: (s, e) => ((ContentPresenter)s).OnTextTrimmingChanged()
			)
		);

	private void OnTextTrimmingChanged()
	{
		OnTextTrimmingChangedPartial();
	}

	partial void OnTextTrimmingChangedPartial();

	#endregion

	#region TextAlignment Dependency Property

	public
		TextAlignment TextAlignment
	{
		get { return (TextAlignment)this.GetValue(TextAlignmentProperty); }
		set { this.SetValue(TextAlignmentProperty, value); }
	}

	public static DependencyProperty TextAlignmentProperty { get; } =
		DependencyProperty.Register(
			"TextAlignment",
			typeof(TextAlignment),
			typeof(ContentPresenter),
			new FrameworkPropertyMetadata(
				defaultValue: TextAlignment.Left,
				propertyChangedCallback: (s, e) => ((ContentPresenter)s).OnTextAlignmentChanged()
			)
		);

	private void OnTextAlignmentChanged()
	{
		OnTextAlignmentChangedPartial();
	}

	partial void OnTextAlignmentChangedPartial();

	#endregion

	#region HorizontalContentAlignment DependencyProperty

	public HorizontalAlignment HorizontalContentAlignment
	{
		get => (HorizontalAlignment)this.GetValue(HorizontalContentAlignmentProperty);
		set => this.SetValue(HorizontalContentAlignmentProperty, value);
	}

	public static DependencyProperty HorizontalContentAlignmentProperty { get; } =
		DependencyProperty.Register(
			nameof(HorizontalContentAlignment),
			typeof(HorizontalAlignment),
			typeof(ContentPresenter),
			new FrameworkPropertyMetadata(
				HorizontalAlignment.Stretch,
				FrameworkPropertyMetadataOptions.AffectsArrange
			)
		);

	#endregion

	#region VerticalContentAlignment DependencyProperty

	public VerticalAlignment VerticalContentAlignment
	{
		get => (VerticalAlignment)this.GetValue(VerticalContentAlignmentProperty);
		set => this.SetValue(VerticalContentAlignmentProperty, value);
	}

	public static DependencyProperty VerticalContentAlignmentProperty { get; } =
		DependencyProperty.Register(
			nameof(VerticalContentAlignment),
			typeof(VerticalAlignment),
			typeof(ContentPresenter),
			new FrameworkPropertyMetadata(
				VerticalAlignment.Stretch,
				FrameworkPropertyMetadataOptions.AffectsArrange
			)
		);

	#endregion

	#region Padding DependencyProperty

	public Thickness Padding
	{
		get { return (Thickness)GetValue(PaddingProperty); }
		set { SetValue(PaddingProperty, value); }
	}

	public static DependencyProperty PaddingProperty { get; } =
		DependencyProperty.Register(
			"Padding",
			typeof(Thickness),
			typeof(ContentPresenter),
			new FrameworkPropertyMetadata(
				default(Thickness),
				FrameworkPropertyMetadataOptions.AffectsMeasure,
				(s, e) => ((ContentPresenter)s)?.OnPaddingChanged((Thickness)e.OldValue, (Thickness)e.NewValue)
			)
		);

	private void OnPaddingChanged(Thickness oldValue, Thickness newValue)
	{
		// TODO: https://github.com/unoplatform/uno/issues/16705
	}

	#endregion

	#region BorderThickness DependencyProperty

	public Thickness BorderThickness
	{
		get { return (Thickness)GetValue(BorderThicknessProperty); }
		set { SetValue(BorderThicknessProperty, value); }
	}

	public static DependencyProperty BorderThicknessProperty { get; } =
		DependencyProperty.Register(
			nameof(BorderThickness),
			typeof(Thickness),
			typeof(ContentPresenter),
			new FrameworkPropertyMetadata(
				default(Thickness),
				FrameworkPropertyMetadataOptions.AffectsMeasure,
				(s, e) => ((ContentPresenter)s)?.OnBorderThicknessChanged((Thickness)e.OldValue, (Thickness)e.NewValue)
			)
		);

	private void OnBorderThicknessChanged(Thickness oldValue, Thickness newValue)
	{
		this.UpdateBorderThickness();
	}

	#endregion

	#region BorderBrush DependencyProperty

	public Brush BorderBrush
	{
		get { return (Brush)GetValue(BorderBrushProperty); }
		set { SetValue(BorderBrushProperty, value); }
	}

	public static DependencyProperty BorderBrushProperty { get; } =
		DependencyProperty.Register(
			"BorderBrush",
			typeof(Brush),
			typeof(ContentPresenter),
			new FrameworkPropertyMetadata(
				null,
				(s, e) => ((ContentPresenter)s)?.OnBorderBrushChanged((Brush)e.OldValue, (Brush)e.NewValue)
			)
		);

	private void OnBorderBrushChanged(Brush oldValue, Brush newValue)
	{
		this.UpdateBorderBrush();
	}


	#endregion

	#region CornerRadius DependencyProperty
	private static CornerRadius GetCornerRadiusDefaultValue() => default(CornerRadius);

	[GeneratedDependencyProperty(ChangedCallback = true)]
	public partial CornerRadius CornerRadius { get; set; }

	private protected virtual void OnCornerRadiusChanged(CornerRadius oldValue, CornerRadius newValue)
	{
		this.UpdateCornerRadius();
	}

	#endregion

	// MUX Reference ContentPresenter.cpp (CContentPresenter::ApplyTemplate), tag winui3/release/2.5.1
	// The implicit Content/ContentTemplate bindings are set up from the measure pass, before the template expands,
	// so the first layout already presents the templated parent's content.
	private protected override void ApplyTemplate(out bool addedVisuals)
	{
		SetDefaultTemplateBindings();
		RetryPresentingContent();
		base.ApplyTemplate(out addedVisuals);

		// MUX Reference framework.cpp (CFrameworkElement::InvokeApplyTemplate): OnApplyTemplate runs from measure too.
		// Uno-specific: Uno's presenter never reports added visuals here, so it runs once, shared with the Loaded fallback.
		if (!_appliedTemplate)
		{
			_appliedTemplate = true;
			OnApplyTemplate();
		}
	}

	protected override void OnApplyTemplate()
	{
		base.OnApplyTemplate();

		// Uno-specific: also runs on Loaded, for a templated parent assigned after the first measure.
		SetDefaultTemplateBindings();
	}

	// The per-property DefaultValue/IsPropertyTemplateBound checks make this safe to run repeatedly.
	private void SetDefaultTemplateBindings()
	{
		// Applying the template will not delete existing visuals. This will be done conditionally
		// when the template is invalidated.
		// Uno specific: since we don't call this early enough, we have to comment out the condition
		// if (GetChildren().Count == 0)
		{
			ContentControl pTemplatedParent = GetTemplatedParent() as ContentControl;

			// Only ContentControl has the two properties below.  Other parents would just fail to bind since they don't have these
			// two content related properties.
			if (pTemplatedParent != null
				)
			{
				// bool needsRefresh = false;
				DependencyProperty pdpTarget;

				// By default Content and ContentTemplate are template are bound.
				// If no template binding exists already then hook them up now
				// pdpTarget = GetPropertyByIndexInline(KnownPropertyIndex::ContentPresenter_SelectedContentTemplate);
				// IFCEXPECT(pdpTarget);
				// if (IsPropertyDefault(pdpTarget) && !IsPropertyTemplateBound(pdpTarget))
				// {
				// 	const CDependencyProperty* pdpSource = pTemplatedParent->GetPropertyByIndexInline(KnownPropertyIndex::ContentControl_SelectedContentTemplate);
				// 	IFCEXPECT(pdpSource);
				//
				// 	IFC(SetTemplateBinding(pdpTarget, pdpSource));
				// 	needsRefresh = true;
				// }

				// UNO Specific: SelectedContentTemplate is not implemented, we hook ContentTemplateSelector instead
				pdpTarget = ContentPresenter.ContentTemplateSelectorProperty;
				global::System.Diagnostics.Debug.Assert(pdpTarget is { });
				var store = ((DependencyObject)this);
				if (CanHookUpToTemplatedParent(pdpTarget))
				{
					DependencyProperty pdpSource = ContentControl.ContentTemplateSelectorProperty;
					global::System.Diagnostics.Debug.Assert(pdpSource is { });

					store.SetTemplateBinding(pdpTarget, pdpSource);
					// needsRefresh = true;
				}

				pdpTarget = ContentPresenter.ContentTemplateProperty;
				global::System.Diagnostics.Debug.Assert(pdpTarget is { });
				if (CanHookUpToTemplatedParent(pdpTarget))
				{
					DependencyProperty pdpSource = ContentControl.ContentTemplateProperty;
					global::System.Diagnostics.Debug.Assert(pdpSource is { });

					store.SetTemplateBinding(pdpTarget, pdpSource);
					// needsRefresh = true;
				}

				pdpTarget = ContentPresenter.ContentProperty;
				global::System.Diagnostics.Debug.Assert(pdpTarget is { });
				if (CanHookUpToTemplatedParent(pdpTarget))
				{
					DependencyProperty pdpSource = ContentControl.ContentProperty;
					global::System.Diagnostics.Debug.Assert(pdpSource is { });

					store.SetTemplateBinding(pdpTarget, pdpSource);
					// needsRefresh = true;
				}

				// Uno specific: uno bindings don't work this way
				// Setting up the binding doesn't get you the values.  We need to call refresh to get the latest value
				// for m_pContentTemplate, SelectedContentTemplate and/or m_pContent for the tests below.
				// if (needsRefresh)
				// {
				// 	IFC(pTemplatedParent->RefreshTemplateBindings(TemplateBindingsRefreshType::All));
				// }
			}
		}
	}

	protected virtual void OnForegroundColorChanged(Brush oldValue, Brush newValue)
	{
		OnForegroundColorChangedPartial(oldValue, newValue);
	}

	partial void OnForegroundColorChangedPartial(Brush oldValue, Brush newValue);

	protected virtual void OnFontWeightChanged(FontWeight oldValue, FontWeight newValue)
	{
		OnFontWeightChangedPartial(oldValue, newValue);
	}

	partial void OnFontWeightChangedPartial(FontWeight oldValue, FontWeight newValue);

	protected virtual void OnFontFamilyChanged(FontFamily oldValue, FontFamily newValue)
	{
		OnFontFamilyChangedPartial(oldValue, newValue);
	}

	partial void OnFontFamilyChangedPartial(FontFamily oldValue, FontFamily newValue);

	protected virtual void OnFontSizeChanged(double oldValue, double newValue)
	{
		OnFontSizeChangedPartial(oldValue, newValue);
	}

	partial void OnFontSizeChangedPartial(double oldValue, double newValue);

	protected virtual void OnFontStyleChanged(FontStyle oldValue, FontStyle newValue)
	{
		OnFontStyleChangedPartial(oldValue, newValue);
	}

	partial void OnFontStyleChangedPartial(FontStyle oldValue, FontStyle newValue);

	private protected virtual void OnFontStretchChanged(FontStretch oldValue, FontStretch newValue)
	{
		OnFontStretchChangedPartial(oldValue, newValue);
	}

	partial void OnFontStretchChangedPartial(FontStretch oldValue, FontStretch newValue);

	protected virtual void OnContentChanged(object oldValue, object newValue)
	{
		DataTemplate resolvedTemplate = null;
		var isTemplateResolved = false;
		var contentTemplate = ContentTemplate;
		var contentTemplateSelector = ContentTemplateSelector;

		// MUX: CContentPresenter::Content only invalidates when no template is in use: a root that a template made stays and follows
		// the new Content. Any other root is the old Content itself or the placeholder for its text, and goes.
		if ((oldValue is View || newValue is View)
			&& _contentTemplateRoot is { } root
			&& (ReferenceEquals(root, oldValue) || root is ImplicitTextBlock))
		{
			ContentTemplateRoot = null;
		}
		else if (ContentTemplateRoot is not null)
		{
			// WinUI drops the outgoing template child (CContentPresenter::Invalidate) before the new content becomes
			// the DataContext (CContentPresenter::ApplyTemplate), so the old tree never rebinds to the new content.
			resolvedTemplate = ResolveContentTemplateOrPendingSelector();
			isTemplateResolved = true;

			if (!Equals(resolvedTemplate, _dataTemplateUsedLastUpdate))
			{
				ContentTemplateRoot = null;
			}
		}

		// We need to overrides the local value of DataContext with Content's value here.
		// But if the content value is the result of a binding without explicit sources: TemplatedParent, ElementName...
		// Then we can't do so, because updating the DC will cause the binding to evaluate again, and yield invalid value.
		if (GetBindingExpression(ContentProperty) is not { } expression ||
			expression.IsExplicitlySourced ||
			expression.ParentBinding.IsTemplateBinding)
		{
			TrySetDataContextFromContent(newValue);
		}

		TryRegisterNativeElement(oldValue, newValue);

		// The DataContext change runs bindings synchronously, which can change the template inputs or set Content
		// again, so the template resolved above is only reused if they are unchanged.
		isTemplateResolved &= ReferenceEquals(Content, newValue)
			&& ReferenceEquals(ContentTemplate, contentTemplate)
			&& ReferenceEquals(ContentTemplateSelector, contentTemplateSelector);

		SetUpdateTemplate(resolvedTemplate, isTemplateResolved);

		// The root can be materialized before this Content matches the templated parent's (it is for
		// ListViewItem/GridViewItem), so the report made when the root changed may have been skipped.
		// MUX: CContentPresenter::SetValue (ContentPresenter_Content).
		ReportContentTemplateRootToTemplatedParent();
	}

	private void TrySetDataContextFromContent(object value)
	{
		if (value == null)
		{
			this.ClearValue(DataContextProperty, DependencyPropertyValuePrecedences.Local);
		}
		else
		{
			if (!(value is View))
			{
				// If the content is not a view, we apply the content as the
				// DataContext of the materialized content.
				DataContext = value;
			}
			else
			{
				// Restore DataContext propagation if the content is a view
				this.ClearValue(DataContextProperty, DependencyPropertyValuePrecedences.Local);
			}
		}
	}

	protected virtual void OnContentTemplateChanged(DataTemplate oldContentTemplate, DataTemplate newContentTemplate)
	{
		if (ContentTemplateRoot != null)
		{
			ContentTemplateRoot = null;
		}

		SetUpdateTemplate();
	}

	protected virtual void OnContentTemplateSelectorChanged(DataTemplateSelector oldContentTemplateSelector, DataTemplateSelector newContentTemplateSelector)
	{
		SetUpdateTemplate();
	}

	partial void UnregisterContentTemplateRoot();

	private View ContentTemplateRoot
	{
		get
		{
			return _contentTemplateRoot;
		}

		set
		{
			var previousValue = _contentTemplateRoot;

			if (previousValue != null)
			{
				// A dropped DataTemplate root isn't reused (pooling is off): its bindings to this presenter would otherwise
				// still set the Content it showed into it, after a new root has taken that Content.
				if (previousValue is UIElement droppedRoot && ReferenceEquals(droppedRoot.GetTemplatedParent(), this))
				{
					ClearTemplateBindingsTo(droppedRoot);
				}

				CleanupView(previousValue);

				UnregisterContentTemplateRoot();

				UpdateContentTransitions(this.ContentTransitions, null);
			}

			_contentTemplateRoot = value;

			if (_contentTemplateRoot != null)
			{
				RegisterContentTemplateRoot();

				UpdateContentTransitions(null, this.ContentTransitions);
			}

			ReportContentTemplateRootToTemplatedParent();
		}
	}

	private void ClearTemplateBindingsTo(UIElement element)
	{
		if (ReferenceEquals(element.GetTemplatedParent(), this))
		{
			// As on WinUI, an element shown through such a binding leaves the dropped root: the content property lets go of it.
			element.ClearTemplateBindings(releasesElements: true);
		}

		foreach (var child in element.GetChildren())
		{
			ClearTemplateBindingsTo(child);
		}

		if (element is Primitives.Popup { Child: { } popupChild })
		{
			ClearTemplateBindingsTo(popupChild);
		}
	}

	/// <summary>
	/// Surfaces the materialized root through <see cref="ContentControl.ContentTemplateRoot"/>, the WinUI
	/// accessor for it. A template can host several presenters for the same templated parent (a dialog
	/// title, a command bar); the one presenting the parent's own Content is identified by comparing the
	/// Content dependency-property values, since ContentControl.Content's getter falls back to DataContext.
	/// </summary>
	private void ReportContentTemplateRootToTemplatedParent()
	{
		if (GetTemplatedParent() is ContentControl contentControl
			&& Equals(contentControl.GetValue(ContentControl.ContentProperty), GetValue(ContentProperty)))
		{
			contentControl.ContentTemplateRoot = _contentTemplateRoot;
		}
	}

	private void UpdateContentTransitions(TransitionCollection oldValue, TransitionCollection newValue)
	{
		var contentRoot = this.ContentTemplateRoot as IFrameworkElement;

		if (contentRoot == null)
		{
			return;
		}

		if (oldValue != null)
		{
			foreach (var item in oldValue)
			{
				item.DetachFromElement(contentRoot);
			}
		}

		if (newValue != null)
		{
			foreach (var item in newValue)
			{
				item.AttachToElement(contentRoot);
			}
		}
	}

	/// <summary>
	/// Cleanup the view from its binding references
	/// </summary>
	/// <param name="previousValue"></param>
	private void CleanupView(View previousValue)
	{
		if (!(previousValue is IFrameworkElement) && previousValue is DependencyObject dependencyObject)
		{
			dependencyObject.SetParent(null);
		}
	}

	internal override void EnterImpl(EnterParams @params, int depth)
	{
		base.EnterImpl(@params, depth);

		if (ResetDataContextOnFirstLoad() || ContentTemplateRoot == null)
		{
			SetUpdateTemplate();
		}

		// We do this in Enter not Loaded since Loaded is a lot more tricky
		// (e.g. you can have Unloaded without Loaded, you can have multiple loaded events without unloaded in between, etc.)
		if (IsNativeHost)
		{
			AttachNativeElement();
		}
	}

	internal override void LeaveImpl(LeaveParams @params)
	{
		base.LeaveImpl(@params);

		if (IsNativeHost)
		{
			DetachNativeElement(Content);
		}
	}

	private protected override void OnLoaded()
	{
		base.OnLoaded();


		// WinUI has some special handling for ContentPresenter and ContentControl where even though they aren't Controls,
		// they use OnApplyTemplate. As a workaround for now, we just call OnApplyTemplate here.
		if (!_appliedTemplate)
		{
			_appliedTemplate = true;
			OnApplyTemplate();
		}



	}

	private protected override void OnUnloaded()
	{
		base.OnUnloaded();

	}

	private bool ResetDataContextOnFirstLoad()
	{
		if (!_firstLoadResetDone)
		{
			_firstLoadResetDone = true;

			// This test avoids the ContentPresenter from resetting
			// the DataContext to null (or the inherited value) and then back to
			// the content and have two-way bindings propagating the null value
			// back to the source.
			if (!ReferenceEquals(DataContext, Content) &&
				this.GetCurrentHighestValuePrecedence(DataContextProperty) != DependencyPropertyValuePrecedences.Inheritance)
			{
				// On first load UWP clears the local value of a ContentPresenter.
				// The reason for this behavior is unknown.
				this.ClearValue(DataContextProperty, DependencyPropertyValuePrecedences.Local);

				TrySetDataContextFromContent(Content);
			}

			return true;
		}

		return false;
	}

	void IFrameworkTemplatePoolAware.OnTemplateRecycled()
	{
		// This needs to be cleared on recycle, to prevent
		// SetUpdateTemplate from being skipped in OnLoaded.
		_firstLoadResetDone = false;

		// The templated parent must not keep pointing at a root that is going back to the pool.
		if (GetTemplatedParent() is ContentControl contentControl
			&& contentControl.ContentTemplateRoot == _contentTemplateRoot)
		{
			contentControl.ContentTemplateRoot = null;
		}
	}

	protected override void OnVisibilityChanged(Visibility oldValue, Visibility newValue)
	{
		base.OnVisibilityChanged(oldValue, newValue);

		if (oldValue == Visibility.Collapsed && newValue == Visibility.Visible)
		{
			SetUpdateTemplate();
		}
		else if (newValue == Visibility.Collapsed)
		{
			RetryRefusedPresenter();
		}
	}

	public void UpdateContentTemplateRoot() => UpdateContentTemplateRoot(resolvedTemplate: null, isTemplateResolved: false);

	/// <param name="resolvedTemplate">The template already resolved by the caller, so the selector is not run twice.</param>
	private void UpdateContentTemplateRoot(DataTemplate resolvedTemplate, bool isTemplateResolved)
	{
		if (Visibility == Visibility.Collapsed)
		{
			return;
		}

		//If ContentTemplateRoot is null, it must be updated even if the templates haven't changed
		if (ContentTemplateRoot == null)
		{
			_dataTemplateUsedLastUpdate = null;
		}

		//ContentTemplate/ContentTemplateSelector will only be applied to a control with no Template, normally the innermost element
		var dataTemplate = isTemplateResolved ? resolvedTemplate : ResolveContentTemplateOrPendingSelector();

		// Subscribe to template updates so presenter can refresh when factory changes (when feature is activated)
		if (TemplateManager.IsDataTemplateDynamicUpdateEnabled)
		{
			void OnCurrentTemplateUpdated()
			{
				// Force re-materialization on template update
				_dataTemplateUsedLastUpdate = null;
				SetUpdateTemplate();
			}

			Uno.UI.TemplateUpdateSubscription.Attach(this, dataTemplate, OnCurrentTemplateUpdated);
		}

		View content = null;
		var contentResolved = false;
		View PresentableContent()
		{
			if (!contentResolved)
			{
				contentResolved = true;
				content = GetPresentableContent();
			}

			return content;
		}

		// Only apply the template if it has changed
		if (!object.Equals(dataTemplate, _dataTemplateUsedLastUpdate))
		{
			_dataTemplateUsedLastUpdate = dataTemplate;

			// The old root lets go of an element Content first, so that the new one can take it (MUX: CContentPresenter::SetValue
			// invalidates the tree when the selected template changes, before the next one is applied).
			if (ContentTemplateRoot is not null)
			{
				ContentTemplateRoot = null;
			}

			ContentTemplateRoot = dataTemplate?.LoadContentCached(this) ?? PresentableContent();
			if (ContentTemplateRoot != null)
			{
				IsUsingDefaultTemplate = false;
			}
		}

		if (Content != null
			&& !(Content is View)
			&& ContentTemplateRoot == null
		)
		{
			// Use basic default root for non-View Content if no template is supplied
			SetContentTemplateRootToPlaceholder();
		}

		if (ContentTemplateRoot == null && Content is View && dataTemplate == null && PresentableContent() is { } contentView)
		{
			// No template and Content is a View, set it directly as root
			ContentTemplateRoot = contentView;
		}

		IsUsingDefaultTemplate = ContentTemplateRoot is ImplicitTextBlock;
	}

	// The template the presenter applies: its own, else the one its templated parent's selector will provide once hooked up.
	private DataTemplate ResolveContentTemplateOrPendingSelector()
		=> this.ResolveContentTemplate() ?? ResolveTemplateFromPendingSelectorHookUp();

	/// <summary>
	/// The templated parent's ContentTemplateSelector is hooked up during the presenter's first measure pass
	/// (via ApplyTemplate), but Content can arrive earlier as soon as the control template is materialized.
	/// Resolve what that hook-up will provide rather than materializing a throwaway ImplicitTextBlock placeholder
	/// before the first measure.
	/// Calling the selector speculatively means it runs twice per container (here and once hooked up); fine for cached templates.
	/// </summary>
	private DataTemplate ResolveTemplateFromPendingSelectorHookUp()
	{
		if (_appliedTemplate
			|| IsNativeHost
			|| Content is null
			|| ContentTemplateSelector is not null
			|| GetTemplatedParent() is not ContentControl { ContentTemplateSelector: { } selector } templatedParent
			|| !CanHookUpToTemplatedParent(ContentTemplateSelectorProperty))
		{
			return null;
		}

		// Once hooked up too, the templated parent's ContentTemplate takes precedence over its selector.
		if (templatedParent.ContentTemplate is not null && CanHookUpToTemplatedParent(ContentTemplateProperty))
		{
			return null;
		}

		return DataTemplateHelper.ResolveTemplate(null, selector, Content, this);
	}

	// MUX: IsPropertyDefault(pdpTarget) && !IsPropertyTemplateBound(pdpTarget) in CContentPresenter::ApplyTemplate.
	private bool CanHookUpToTemplatedParent(DependencyProperty property)
		=> this.GetCurrentHighestValuePrecedence(property) == DependencyPropertyValuePrecedences.DefaultValue
			&& !this.IsPropertyTemplateBound(property);

	private void SetContentTemplateRootToPlaceholder()
	{
		if (this.Log().IsEnabled(Uno.Foundation.Logging.LogLevel.Debug))
		{
			this.Log().DebugFormat("No ContentTemplate was specified for {0} and content is not a UIView, defaulting to TextBlock.", GetType().Name);
		}

		if (!IsNativeHost)
		{
			ContentTemplateRoot = CreateDefaultContent(this);
			IsUsingDefaultTemplate = true;
		}
	}

	/// <summary>
	/// The text that shows a content that isn't an element: the content itself, or its <paramref name="displayMemberPath"/>.
	/// </summary>
	/// <remarks>
	/// WinUI CContentPresenter::CreateDefaultContent makes both kinds, so that they look the same. Its text is a template part, which
	/// the app's implicit TextBlock style doesn't reach (ResourceResolver::ResolveImplicitStyleKeyImpl): <see cref="ImplicitTextBlock"/>.
	/// </remarks>
	internal static ImplicitTextBlock CreateDefaultContent(DependencyObject templatedParent, string displayMemberPath = null)
	{
		var textBlock = new ImplicitTextBlock(templatedParent);
		textBlock.SetTemplatedParent(templatedParent);

		if (displayMemberPath is null)
		{
			TemplateBind(TextBlock.TextProperty, nameof(Content));
		}
		else
		{
			textBlock.SetBinding(TextBlock.TextProperty, new Binding { Path = new PropertyPath(displayMemberPath), Mode = BindingMode.OneWay });
		}

		TemplateBind(TextBlock.HorizontalAlignmentProperty, nameof(HorizontalContentAlignment));
		TemplateBind(TextBlock.VerticalAlignmentProperty, nameof(VerticalContentAlignment));
		TemplateBind(TextBlock.TextWrappingProperty, nameof(TextWrapping));
		TemplateBind(TextBlock.MaxLinesProperty, nameof(MaxLines));
		TemplateBind(TextBlock.TextAlignmentProperty, nameof(TextAlignment));

		return textBlock;

		void TemplateBind(DependencyProperty property, string path) =>
			textBlock.SetBinding(property, new Binding(path)
			{
				RelativeSource = RelativeSource.TemplatedParent
			});
	}

	partial void RegisterContentTemplateRoot();

	public Brush Background
	{
		get => (Brush)GetValue(BackgroundProperty);
		set => SetValue(BackgroundProperty, value);
	}

	public static DependencyProperty BackgroundProperty { get; } =
		DependencyProperty.Register(
			nameof(Background),
			typeof(Brush),
			typeof(ContentPresenter),
			new FrameworkPropertyMetadata(null, propertyChangedCallback: (s, e) => ((ContentPresenter)s)?.OnBackgroundChanged(e)));

	/// <remarks>
	/// Don't call base, the UpdateBorder() method handles drawing the background.
	/// </remarks>
	private protected virtual void OnBackgroundChanged(DependencyPropertyChangedEventArgs e)
	{
		this.UpdateBackground();
		BorderHelper.SetUpBrushTransitionIfAllowed(
			(BorderVisual)this.Visual,
			e.OldValue as Brush,
			e.NewValue as Brush,
			this.BackgroundTransition,
			((DependencyObject)this).GetCurrentHighestValuePrecedence(BackgroundProperty) == DependencyPropertyValuePrecedences.Animations);
	}

	internal override void UpdateThemeBindings(ResourceUpdateReason updateReason)
	{
		base.UpdateThemeBindings(updateReason);
		UpdateLastUsedTheme();
	}

	protected override Size ArrangeOverride(Size finalSize)
	{
		var child = GetTemplateChildNoRef();

		if (child != null)
		{
			var padding = Padding;
			var borderThickness = BorderThickness;

			var innerRect = new Rect(
				padding.Left + borderThickness.Left,
				padding.Top + borderThickness.Top,
				finalSize.Width - padding.Left - padding.Right - borderThickness.Left - borderThickness.Right,
				finalSize.Height - padding.Top - padding.Bottom - borderThickness.Top - borderThickness.Bottom
			);

			var availableSize = new Size(innerRect.Width, innerRect.Height);

			// Using GetElementDesiredSize to properly handle native controls.
			var desiredSize = GetElementDesiredSize(child);

			var contentWidth = HorizontalContentAlignment == HorizontalAlignment.Stretch ?
				availableSize.Width : desiredSize.Width;
			var contentHeight = VerticalContentAlignment == VerticalAlignment.Stretch ?
				availableSize.Height : desiredSize.Height;
			var contentSize = new Size(contentWidth, contentHeight);

			var offset = CalculateContentOffset(availableSize, contentSize);

			var arrangeRect = new Rect(
				innerRect.X + offset.X,
				innerRect.Y + offset.Y,
				contentSize.Width,
				contentSize.Height);

			if (child is UIElement childAsUIElement)
			{
				childAsUIElement.EnsureLayoutStorage();
			}
			ArrangeElement(child, arrangeRect);
		}

		return finalSize;
	}

	private Point CalculateContentOffset(Size availableSize, Size contentSize)
	{
		var horizontalAlignment = HorizontalContentAlignment;
		var verticalAlignment = VerticalContentAlignment;

		if (horizontalAlignment == HorizontalAlignment.Stretch &&
			contentSize.Width > availableSize.Width)
		{
			horizontalAlignment = HorizontalAlignment.Left;
		}

		if (verticalAlignment == VerticalAlignment.Stretch &&
			contentSize.Height > availableSize.Height)
		{
			verticalAlignment = VerticalAlignment.Top;
		}

		double offsetX;
		if (horizontalAlignment == HorizontalAlignment.Center ||
			horizontalAlignment == HorizontalAlignment.Stretch)
		{
			offsetX = (availableSize.Width - contentSize.Width) / 2;
		}
		else if (horizontalAlignment == HorizontalAlignment.Right)
		{
			offsetX = availableSize.Width - contentSize.Width;
		}
		else
		{
			offsetX = 0;
		}

		double offsetY;
		if (verticalAlignment == VerticalAlignment.Center ||
			verticalAlignment == VerticalAlignment.Stretch)
		{
			offsetY = (availableSize.Height - contentSize.Height) / 2;
		}
		else if (verticalAlignment == VerticalAlignment.Bottom)
		{
			offsetY = availableSize.Height - contentSize.Height;
		}
		else
		{
			offsetY = 0;
		}

		return new Point(offsetX, offsetY);
	}

	protected override Size MeasureOverride(Size size)
	{
		var padding = Padding;
		var borderThickness = BorderThickness;

		var child = GetTemplateChildNoRef();
		Size measuredSize = default;
		if (child is not null)
		{
			measuredSize = MeasureElement(child,
				new Size(
					size.Width - padding.Left - padding.Right - borderThickness.Left - borderThickness.Right,
					size.Height - padding.Top - padding.Bottom - borderThickness.Top - borderThickness.Bottom
				));
			if (child is UIElement childAsUIElement)
			{
				childAsUIElement.EnsureLayoutStorage();
			}
		}

#if UNO_SUPPORTS_NATIVEHOST
		if (IsNativeHost)
		{
			measuredSize = MeasureNativeElement(measuredSize, size);
		}
#endif

		return new Size(
			measuredSize.Width + padding.Left + padding.Right + borderThickness.Left + borderThickness.Right,
			measuredSize.Height + padding.Top + padding.Bottom + borderThickness.Top + borderThickness.Bottom
		);
	}

	private protected override Thickness GetBorderThickness() => BorderThickness;

	internal override bool CanHaveChildren() => true;

	internal override bool IsViewHit() => Border.IsViewHitImpl(this);

	/// <summary>
	/// Registers the provided native element in the native shell
	/// </summary>
	partial void TryRegisterNativeElement(object oldValue, object newValue);

	/// <summary>
	/// Attaches the current native element in the native shell
	/// </summary>
	partial void AttachNativeElement();

	/// <summary>
	/// Detaches the current native element from the native shell
	/// </summary>
	partial void DetachNativeElement(object content);


	internal bool SuppressSetUpdateTemplate { get; set; }

	internal void SetUpdateTemplate() => SetUpdateTemplate(resolvedTemplate: null, isTemplateResolved: false);

	private void SetUpdateTemplate(DataTemplate resolvedTemplate, bool isTemplateResolved)
	{
		if (SuppressSetUpdateTemplate)
		{
			return;
		}

		UpdateContentTemplateRoot(resolvedTemplate, isTemplateResolved);
		SetUpdateTemplatePartial();
	}

	partial void SetUpdateTemplatePartial();

	internal string GetTextBlockText()
	{
		if (IsUsingDefaultTemplate && ContentTemplateRoot is ImplicitTextBlock tb)
		{
			return tb.Text;
		}

		return null;
	}

	private Lazy<INativeElementHostingExtension> _nativeElementHostingExtension;
	private static readonly HashSet<ContentPresenter> _nativeHosts = new();

	private bool _nativeElementAttached;
	private SerialDisposable _frameRenderedDisposable = new();
	private Rect? _lastArrangeRect;

	internal static bool HasNativeElements() => _nativeHosts.Count > 0;

	/// <summary>The content of the native host whose visual is <paramref name="visual"/>, or null.</summary>
	internal static object GetNativeHostContent(Visual visual)
	{
		foreach (var host in _nativeHosts)
		{
			if (host.Visual == visual)
			{
				return host.Content;
			}
		}

		return null;
	}

	partial void InitializePlatform()
	{
		_nativeElementHostingExtension = new Lazy<INativeElementHostingExtension>(() =>
		{
			try
			{
				ApiExtensibility.CreateInstance<INativeElementHostingExtension>(this, out var extension);
				return extension;
			}
			catch (Exception e) // this catches weird cases like an enqueued Loaded event on a ContentPresenter that dispatches after the window of that ContentPresenter is closed
			{
				if (this.Log().IsEnabled(LogLevel.Error))
				{
					this.Log().LogError($"Couldn't create an {nameof(INativeElementHostingExtension)}.", e);
				}
				return null;
			}
		});
	}

	partial void TryRegisterNativeElement(object oldValue, object newValue)
	{
		if (IsNativeHost && IsInLiveTree)
		{
			DetachNativeElement(oldValue);
		}

		if (_nativeElementHostingExtension.Value?.IsNativeElement(newValue) ?? false)
		{
			IsNativeHost = true;
			Visual.SetAsNativeHostVisual(true);

			if (ContentTemplate is not null)
			{
				throw new InvalidOperationException("ContentTemplate cannot be set when the Content is a native element");
			}
			if (ContentTemplateSelector is not null)
			{
				throw new InvalidOperationException("ContentTemplateSelector cannot be set when the Content is a native element");
			}

			if (IsInLiveTree)
			{
				//If in visual tree, attach immediately. If not, don't attach since Enter will attach later.
				AttachNativeElement();
				ArrangeNativeElement();
			}
		}
		else
		{
			IsNativeHost = false;
			Visual.SetAsNativeHostVisual(null);
		}
	}

	partial void AttachNativeElement()
	{
#if DEBUG
		global::System.Diagnostics.Debug.Assert(IsNativeHost && XamlRoot is not null && !_nativeElementAttached);
#endif
		_nativeElementAttached = true;
		_nativeElementHostingExtension.Value!.AttachNativeElement(Content);
		_nativeHosts.Add(this);
		var ct = ((CompositionTarget)Visual.CompositionTarget)!;
		ct.FrameRendered += OnFrameRendered;
		_frameRenderedDisposable.Disposable = Disposable.Create(() => ct.FrameRendered -= OnFrameRendered);
	}

	private void OnFrameRendered()
	{
		if (_nativeElementAttached)
		{
			ArrangeNativeElement();
		}
	}

	partial void DetachNativeElement(object content)
	{
#if DEBUG
		global::System.Diagnostics.Debug.Assert(IsNativeHost);
#endif
		_nativeHosts.Remove(this);
		_lastArrangeRect = null;
		_frameRenderedDisposable.Disposable = null;
		if (_nativeElementAttached)
		{
			_nativeElementAttached = false;
			_nativeElementHostingExtension.Value!.DetachNativeElement(content);
		}
	}

	/// <summary>
	/// Called by the platform's native element hosting when the hosted native element (or one of its
	/// descendants) takes platform keyboard focus.
	/// </summary>
	/// <remarks>
	/// The pointer press that moved platform focus never reaches XAML, so the previously focused element would
	/// keep XAML focus (and e.g. a TextBox its caret) while the keystrokes go to the native element.
	/// XAML focus moves to the nearest focusable ancestor, or is cleared if there is none.
	/// Uno specific: WinUI keeps the focused element in that last case and marks its window as unfocused instead.
	/// The platforms don't say what moved focus, so the move is reported as <see cref="FocusState.Pointer"/>,
	/// which draws no keyboard focus visual around the native element.
	/// </remarks>
	internal void OnNativeElementGotFocus()
	{
		if (!_nativeElementAttached || Uno.UI.Xaml.Core.VisualTree.GetFocusManagerForElement(this) is not { } focusManager)
		{
			return;
		}

		focusManager.OnNativeElementGotFocus(this, FindNativeElementFocusTarget());
	}

	/// <summary>
	/// Called by the platform's native element hosting when the hosted native element loses platform focus to something outside XAML.
	/// </summary>
	internal void OnNativeElementLostFocus()
		=> Uno.UI.Xaml.Core.VisualTree.GetFocusManagerForElement(this)?.OnNativeElementLostFocus(this);

	internal bool IsNativeElementAttached => _nativeElementAttached;

	internal UIElement FindNativeElementFocusTarget()
	{
		for (var parent = VisualTreeHelper.GetParent(this); parent is not null; parent = VisualTreeHelper.GetParent(parent))
		{
			if (Uno.UI.Xaml.Input.FocusProperties.IsFocusable(parent))
			{
				return Uno.UI.Xaml.Input.FocusSelection.ShouldUpdateFocus(parent, FocusState.Pointer)
					? parent as UIElement
					: null;
			}
		}

		return null;
	}

	private Size MeasureNativeElement(Size childMeasuredSize, Size availableSize)
	{
		global::System.Diagnostics.Debug.Assert(IsNativeHost);
		var ret = _nativeElementHostingExtension.Value!.MeasureNativeElement(Content, childMeasuredSize, availableSize);
		if (ret.Width is double.PositiveInfinity or double.NaN)
		{
			ret.Width = 0;
		}
		if (ret.Height is double.PositiveInfinity or double.NaN)
		{
			ret.Height = 0;
		}
		return ret;
	}

	internal static void UpdateNativeHostContentPresentersOpacities()
	{
		foreach (var contentPresenter in _nativeHosts)
		{
			double finalOpacity = 1;
			UIElement parent = contentPresenter;
			while (parent is not null)
			{
				finalOpacity *= parent.Opacity;
				parent = parent.GetParent() as UIElement;
			}

			contentPresenter._nativeElementHostingExtension!.Value.ChangeNativeElementOpacity(contentPresenter.Content, finalOpacity);
		}
	}

	/// <remarks>
	/// <see cref="nativeVisualsInZOrder"/> is read-only and won't be modified.
	/// </remarks>
	internal static void OnNativeHostsRenderOrderChanged(CompositionTarget compositionTarget, List<Visual> nativeVisualsInZOrder)
	{
		var rentedArray = ArrayPool<(int, ContentPresenter)>.Shared.Rent(_nativeHosts.Count);
		using var _ = new DisposableStruct<(int, ContentPresenter)[]>(static rentedArray => ArrayPool<(int, ContentPresenter)>.Shared.Return(rentedArray, clearArray: true), rentedArray);

		var count = 0;
		foreach (var host in _nativeHosts)
		{
			// The list only covers the window of `compositionTarget`: another window's hosts are not missing from it.
			if (host.Visual.CompositionTarget == compositionTarget)
			{
				rentedArray[count++] = (nativeVisualsInZOrder.IndexOf(host.Visual), host);
			}
		}
		new Span<(int, ContentPresenter)>(rentedArray, 0, count).Sort((one, two) => one.Item1 - two.Item1);

		for (var index = 0; index < count; index++)
		{
			var host = rentedArray[index].Item2;
			var order = rentedArray[index].Item1;

			if (host._nativeElementAttached)
			{
				if (order == -1)
				{
					// We're detaching the native element as it's no longer in view, but conceptually, it's still in the tree, so IsNativeHost is still true
					Debug.Assert(host.IsNativeHost);
					host._nativeElementAttached = false;
					host._lastArrangeRect = null;
					host._frameRenderedDisposable.Disposable = null;
					host._nativeElementHostingExtension.Value!.DetachNativeElement(host.Content);
				}
				else
				{
					if (host._nativeElementHostingExtension.Value.SupportsZIndex())
					{
						host._nativeElementHostingExtension.Value.SetZIndex(host.Content, index);
					}
					else
					{
						host.DetachNativeElement(host.Content);
						host.AttachNativeElement();
						host.ArrangeNativeElement();
					}
				}
			}
			else if (order != -1)
			{
				host.AttachNativeElement();
				host.ArrangeNativeElement();
				if (host._nativeElementHostingExtension.Value.SupportsZIndex())
				{
					host._nativeElementHostingExtension.Value.SetZIndex(host.Content, index);
				}
			}
		}
	}

	private void ArrangeNativeElement()
	{
		var arrangeRect = this.GetAbsoluteBoundsRect();

		// An element arranged at a non-finite offset (e.g. Canvas.Left = NaN) isn't rendered, and a
		// NaN frame must not reach the native view (UIKit throws on it).
		if (!double.IsFinite(arrangeRect.X) || !double.IsFinite(arrangeRect.Y))
		{
			return;
		}

		if (_lastArrangeRect != arrangeRect)
		{
			_lastArrangeRect = arrangeRect;
			_nativeElementHostingExtension.Value!.ArrangeNativeElement(Content, arrangeRect);
		}
	}

	internal object CreateSampleComponent(string text)
	{
		return _nativeElementHostingExtension.Value?.CreateSampleComponent(text);
	}
}
