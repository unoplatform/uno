using System;
using System.Collections.Generic;
using Uno.Disposables;
using System.Text;
using Windows.Foundation;
using Uno.Extensions;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Uno.Foundation.Logging;
using Uno;
using Uno.UI.Helpers;
using Uno.UI.Helpers.Boxes;
using Microsoft.UI.Composition;
using System.Numerics;
using Windows.Graphics;
using Uno.UI.Composition.Drawing;

namespace Microsoft.UI.Xaml.Shapes
{
	public abstract partial class Shape : FrameworkElement
	{
		private const double DefaultStrokeThicknessWhenNoStrokeDefined = 0.0;

#if !__SKIA__
		private Action _brushChanged;
		private Action _strokeBrushChanged;
		private IDisposable _brushChangedSubscription;
		private IDisposable _strokeBrushChangedSubscription;
#endif

		/// <summary>
		/// Returns 0.0 if Stroke is <c>null</c>, otherwise, StrokeThickness
		/// </summary>
		/// <remarks>Path does not need to define a stroke, in that case StrokeThickness should just return 0.
		/// Other shapes like Ellipse and Polygon will not draw if Stroke is null so returning 0 will have no effect
		///</remarks>
		private protected double ActualStrokeThickness => Stroke == null
			? DefaultStrokeThicknessWhenNoStrokeDefined
			: LayoutRound(StrokeThickness);

		#region Fill Dependency Property
		//This field is never accessed. It just exists to create a reference, because the DP causes issues with ImageBrush of the backing bitmap being prematurely garbage-collected. (Bug with ConditionalWeakTable? https://bugzilla.xamarin.com/show_bug.cgi?id=21620)
		private Brush _fillStrongref;
		public Brush Fill
		{
			get => (Brush)this.GetValue(FillProperty);
			set
			{
				this.SetValue(FillProperty, value);
				_fillStrongref = value;
			}
		}

		public static DependencyProperty FillProperty { get; } = DependencyProperty.Register(
			"Fill",
			typeof(Brush),
			typeof(Shape),
			new FrameworkPropertyMetadata(
				defaultValue: null,
				options: FrameworkPropertyMetadataOptions.ValueInheritsDataContext | FrameworkPropertyMetadataOptions.LogicalChild,
				propertyChangedCallback: (s, e) => ((Shape)s).OnFillChanged((Brush)e.OldValue, (Brush)e.NewValue)
			)
		);

		private void OnFillChanged(Brush oldValue, Brush newValue)
		{
#if __SKIA__
			// On Skia, OnFillBrushChanged will call GetOrCreateCompositionBrush and assign this to _shape.FillBrush
			// In this case, we don't really want to listen to brush changes as the Brush is responsible for synchronizing its internal composition brush
			OnFillBrushChanged();
#else
			_brushChangedSubscription?.Dispose();
			_brushChangedSubscription = Brush.SetupBrushChanged(newValue, ref _brushChanged, () => OnFillBrushChanged());
#endif
		}

		#endregion

		#region Stroke Dependency Property
		public Brush Stroke
		{
			get => (Brush)this.GetValue(StrokeProperty);
			set => this.SetValue(StrokeProperty, value);
		}

		public static DependencyProperty StrokeProperty { get; } = DependencyProperty.Register(
			nameof(Stroke),
			typeof(Brush),
			typeof(Shape),
			new FrameworkPropertyMetadata(
				defaultValue: null,
				propertyChangedCallback: (s, e) => ((Shape)s).OnStrokeChanged((Brush)e.OldValue, (Brush)e.NewValue)
			) // Perf: WinUI uses AffectsMeasure, we optimize this and only invalidate measure if needed
		);

		private void OnStrokeChanged(Brush oldValue, Brush newValue)
		{
			if ((oldValue is null) ^ (newValue is null))
			{
				// Moving from null to non-null or vice-versa affects measure.
				InvalidateMeasure();
			}

#if __SKIA__
			// On Skia, OnStrokeBrushChanged will call GetOrCreateCompositionBrush and assign this to _shape.StrokeBrush
			// In this case, we don't really want to listen to brush changes as the Brush is responsible for synchronizing its internal composition brush
			OnStrokeBrushChanged();
#else
			_strokeBrushChangedSubscription?.Dispose();
			_strokeBrushChangedSubscription = Brush.SetupBrushChanged(newValue, ref _strokeBrushChanged, () => OnStrokeBrushChanged());
#endif
		}

		#endregion

		#region StrokeThickness Dependency Property
		public double StrokeThickness
		{
			get => (double)this.GetValue(StrokeThicknessProperty);
			set => this.SetValue(StrokeThicknessProperty, Boxer.Box(value));
		}

		public static DependencyProperty StrokeThicknessProperty { get; } = DependencyProperty.Register(
			nameof(StrokeThickness),
			typeof(double),
			typeof(Shape),
			new FrameworkPropertyMetadata(
				defaultValue: DoubleBoxes.One,
				propertyChangedCallback: (s, e) => ((Shape)s).OnStrokeThicknessChanged()
			) // Perf: WinUI uses AffectsMeasure, we optimize this and only invalidate measure if Stroke is not null
		);

		private void OnStrokeThicknessChanged()
		{
			if (Stroke is not null)
			{
				// Changing stroke thickness will only have effect if Stroke is not null.
				InvalidateMeasure();
			}
		}
		#endregion

		#region Stretch Dependency Property
		public Stretch Stretch
		{
			get => (Stretch)this.GetValue(StretchProperty);
			set => this.SetValue(StretchProperty, value);
		}

		public static DependencyProperty StretchProperty { get; } = DependencyProperty.Register(
			"Stretch",
			typeof(Stretch),
			typeof(Shape),
			new FrameworkPropertyMetadata(
				defaultValue: Stretch.None, // Note: Rectangle and Ellipse default to Fill, see DependencyProperty.GetDefaultValue
				options: FrameworkPropertyMetadataOptions.AffectsMeasure
			)
		);
		#endregion

		#region StrokeDashArray Dependency Property
		public DoubleCollection StrokeDashArray
		{
			get => (DoubleCollection)this.GetValue(StrokeDashArrayProperty);
			set => this.SetValue(StrokeDashArrayProperty, value);
		}

		public static DependencyProperty StrokeDashArrayProperty { get; } = DependencyProperty.Register(
			"StrokeDashArray",
			typeof(DoubleCollection),
			typeof(Shape),
			new FrameworkPropertyMetadata(
				defaultValue: null,
				options: FrameworkPropertyMetadataOptions.AffectsArrange
			)
		);
		#endregion

		#region StrokeStartLineCap Dependency Property
		public PenLineCap StrokeStartLineCap
		{
			get => (PenLineCap)this.GetValue(StrokeStartLineCapProperty);
			set => this.SetValue(StrokeStartLineCapProperty, value);
		}

		public static DependencyProperty StrokeStartLineCapProperty { get; } = DependencyProperty.Register(
			nameof(StrokeStartLineCap),
			typeof(PenLineCap),
			typeof(Shape),
			new FrameworkPropertyMetadata(
				defaultValue: PenLineCap.Flat,
				options: FrameworkPropertyMetadataOptions.AffectsArrange
			)
		);
		#endregion

		#region StrokeEndLineCap Dependency Property
		public PenLineCap StrokeEndLineCap
		{
			get => (PenLineCap)this.GetValue(StrokeEndLineCapProperty);
			set => this.SetValue(StrokeEndLineCapProperty, value);
		}

		public static DependencyProperty StrokeEndLineCapProperty { get; } = DependencyProperty.Register(
			nameof(StrokeEndLineCap),
			typeof(PenLineCap),
			typeof(Shape),
			new FrameworkPropertyMetadata(
				defaultValue: PenLineCap.Flat,
				options: FrameworkPropertyMetadataOptions.AffectsArrange
			)
		);
		#endregion

		#region StrokeLineJoin Dependency Property
		public PenLineJoin StrokeLineJoin
		{
			get => (PenLineJoin)this.GetValue(StrokeLineJoinProperty);
			set => this.SetValue(StrokeLineJoinProperty, value);
		}

		public static DependencyProperty StrokeLineJoinProperty { get; } = DependencyProperty.Register(
			nameof(StrokeLineJoin),
			typeof(PenLineJoin),
			typeof(Shape),
			new FrameworkPropertyMetadata(
				defaultValue: PenLineJoin.Miter,
				options: FrameworkPropertyMetadataOptions.AffectsArrange
			)
		);
		#endregion

		#region StrokeMiterLimit Dependency Property
		public double StrokeMiterLimit
		{
			get => (double)this.GetValue(StrokeMiterLimitProperty);
			set => this.SetValue(StrokeMiterLimitProperty, Boxer.Box(value));
		}

		public static DependencyProperty StrokeMiterLimitProperty { get; } = DependencyProperty.Register(
			nameof(StrokeMiterLimit),
			typeof(double),
			typeof(Shape),
			new FrameworkPropertyMetadata(
				defaultValue: 10.0,
				options: FrameworkPropertyMetadataOptions.AffectsArrange
			)
		);
		#endregion

		#region StrokeDashCap Dependency Property
		public PenLineCap StrokeDashCap
		{
			get => (PenLineCap)this.GetValue(StrokeDashCapProperty);
			set => this.SetValue(StrokeDashCapProperty, value);
		}

		public static DependencyProperty StrokeDashCapProperty { get; } = DependencyProperty.Register(
			nameof(StrokeDashCap),
			typeof(PenLineCap),
			typeof(Shape),
			new FrameworkPropertyMetadata(
				defaultValue: PenLineCap.Flat,
				options: FrameworkPropertyMetadataOptions.AffectsArrange
			)
		);
		#endregion

		#region StrokeDashOffset Dependency Property
		public double StrokeDashOffset
		{
			get => (double)this.GetValue(StrokeDashOffsetProperty);
			set => this.SetValue(StrokeDashOffsetProperty, Boxer.Box(value));
		}

		public static DependencyProperty StrokeDashOffsetProperty { get; } = DependencyProperty.Register(
			nameof(StrokeDashOffset),
			typeof(double),
			typeof(Shape),
			new FrameworkPropertyMetadata(
				defaultValue: DoubleBoxes.Zero,
				options: FrameworkPropertyMetadataOptions.AffectsArrange
			)
		);
		#endregion

		// Do not invoke base.IsViewHit(): We don't have to have de FrameworkElement.Background to be hit testable!
		internal override bool IsViewHit()
			=> Fill != null
#if __SKIA__ // we only add this condition for Skia and Wasm because these are the only platforms with proper hit-testing support for shapes. If we add it for other platforms, we get a different but still inaccurate behaviour, so we prefer to keep the behaviour as is.
				// TODO: Verify if this should also consider StrokeThickness (likely it should)
				|| Stroke != null
#endif
				;

#nullable enable
		private readonly CompositionSpriteShape _shape;
		private readonly CompositionPathGeometry _geometry;

		private protected CompositionSpriteShape SpriteShape => _shape;

		protected Shape()
		{
			var visual = Visual;
			var compositor = visual.Compositor;

			_geometry = compositor.CreatePathGeometry();
			_shape = compositor.CreateSpriteShape(_geometry);
#if DEBUG
			_shape.Comment = "#path";
#endif

			((ShapeVisual)visual).Shapes.Add(_shape);
		}

		private Rect GetPathBoundingBox(IGeometry path)
			=> path.Bounds;

		private protected override ContainerVisual CreateElementVisual() => Compositor.GetSharedCompositor().CreateShapeVisual();

		// The geometry last rendered, when this shape built it for itself and so drops it once replaced. Shapes build a
		// new one on every arrange; left to the finalizer, each would survive a collection. A geometry some source keeps
		// (a StreamGeometry's) is not owned. Recordings that still draw it hold their own reference.
		private IGeometry? _ownedRenderedPath;

		/// <summary>Set by a shape before <see cref="Render"/> when the path it passes was built for this render alone.</summary>
		private protected bool RenderPathIsOwned { get; set; }

		private void ReplaceOwnedRenderedPath(IGeometry? path)
		{
			var previous = _ownedRenderedPath;
			_ownedRenderedPath = RenderPathIsOwned ? path : null;
			RenderPathIsOwned = false;
			if (previous is not null && !ReferenceEquals(previous, path))
			{
				previous.Dispose();
			}
		}

		private protected virtual void Render(IGeometry? path, double? scaleX = null, double? scaleY = null, double? renderOriginX = null, double? renderOriginY = null)
		{
			if (path is not IGeometrySource2D source)
			{
				_geometry.Path = null;
				ReplaceOwnedRenderedPath(null);
				return;
			}

			_geometry.Path = new CompositionPath(source);
			// Stretch goes through the geometry-only transform channel so it doesn't scale the
			// stroke (matching WinUI Path/Rectangle, where StrokeThickness stays constant
			// regardless of Stretch). The public CompositionShape.Scale stays at identity here
			// — it's reserved for true Composition-API transforms (used by AnimatedVisualSource
			// generated code), which DO scale strokes via the canvas.
			_shape.SetGeometryTransform(scaleX != null && scaleY != null
				? Matrix3x2.CreateScale((float)scaleX.Value, (float)scaleY.Value)
				: Matrix3x2.Identity);
			_shape.Offset = LayoutRound(new Vector2((float)(renderOriginX ?? 0), (float)(renderOriginY ?? 0)));

			UpdateRender();
			ReplaceOwnedRenderedPath(path);
		}

		private void UpdateRender()
		{
			OnFillBrushChanged();
			OnStrokeBrushChanged();
			UpdateStrokeThickness();
			UpdateStrokeDashArray();
			UpdateStrokeCaps();
			UpdateStrokeLineJoin();
			UpdateStrokeMiterLimit();
			UpdateStrokeDashOffset();
		}

		private void OnFillBrushChanged()
		{
			_shape.FillBrush = Fill?.GetOrCreateCompositionBrush(Visual.Compositor);
		}

		private void UpdateStrokeThickness()
		{
			_shape.StrokeThickness = (float)ActualStrokeThickness;
		}

		private void UpdateStrokeDashArray()
		{
			var strokeDashArray = StrokeDashArray;
			if (strokeDashArray is null)
			{
				_shape.ClearStrokeDashArray();
				return;
			}

			// XAML dashes are multiples of StrokeThickness; Composition takes absolute lengths. WinUI scales by the
			// declared thickness, not the layout-rounded one the stroke is drawn with.
			var thickness = StrokeThickness;
			var compositionStrokeDashArray = new CompositionStrokeDashArray(_shape.Compositor);
			for (int i = 0; i < strokeDashArray.Count; i++)
			{
				compositionStrokeDashArray.Add((float)(strokeDashArray[i] * thickness));
			}

			_shape.StrokeDashArray = compositionStrokeDashArray;
		}

		private void OnStrokeBrushChanged()
		{
			_shape.StrokeBrush = Stroke?.GetOrCreateCompositionBrush(Visual.Compositor);
		}

		private void UpdateStrokeCaps()
		{
			_shape.StrokeStartCap = (CompositionStrokeCap)StrokeStartLineCap;
			_shape.StrokeEndCap = (CompositionStrokeCap)StrokeEndLineCap;
			_shape.StrokeDashCap = (CompositionStrokeCap)StrokeDashCap;
		}

		private void UpdateStrokeLineJoin()
		{
			_shape.StrokeLineJoin = (CompositionStrokeLineJoin)StrokeLineJoin;
		}

		private void UpdateStrokeMiterLimit()
		{
			_shape.StrokeMiterLimit = (float)StrokeMiterLimit;
		}

		private void UpdateStrokeDashOffset()
		{
			_shape.StrokeDashOffset = (float)(StrokeDashOffset * StrokeThickness);
		}

		/// <summary>
		/// Returns a mask that represents the alpha channel of the shape as a CompositionBrush.
		/// This brush can be used with CompositionMaskBrush or DropShadow.Mask to create shaped effects.
		/// </summary>
		/// <returns>A CompositionBrush representing the shape as an alpha mask.</returns>
		public CompositionBrush GetAlphaMask()
		{
			var compositor = Compositor.GetSharedCompositor();
			var surface = new AlphaMaskSurface(compositor, Visual);
			var brush = compositor.CreateSurfaceBrush(surface);
			brush.Stretch = CompositionStretch.None;
			return brush;
		}
#nullable disable
	}
}
