using System;
using System.Collections.Generic;
using System.Numerics;
using System.Text;
using Windows.Foundation;
using Uno.UI.Helpers.Boxes;

namespace Microsoft.UI.Xaml.Media
{
	/// <summary>
	/// CompositeTransform :  Based on the WinRT Composite transform
	/// https://searchcode.com/codesearch/view/10522146/
	/// </summary>
	public partial class CompositeTransform : Transform
	{
		private protected override Transform CloneCore()
			=> new CompositeTransform
			{
				CenterX = CenterX,
				CenterY = CenterY,
				Rotation = Rotation,
				ScaleX = ScaleX,
				ScaleY = ScaleY,
				SkewX = SkewX,
				SkewY = SkewY,
				TranslateX = TranslateX,
				TranslateY = TranslateY,
			};

		internal override Matrix3x2 ToMatrix(Point absoluteOrigin)
		{
			// Creates native transform which applies multiple transformations in this order:
			// Scale(ScaleX, ScaleY)
			// Skew(SkewX, SkewY)
			// Rotate(Rotation)
			// Translate(TranslateX, TranslateY)
			// https://msdn.microsoft.com/en-us/library/windows/apps/windows.ui.xaml.media.compositetransform.aspx

			// All sub-transforms must share the same combined center (RenderTransformOrigin
			// expressed in absolute coordinates by the caller, plus this transform's own
			// CenterX/CenterY). Otherwise Skew/Rotate would pivot on a different point than
			// Scale and the composite would no longer match WinUI when RenderTransformOrigin
			// is non-zero.
			var combinedCenterX = absoluteOrigin.X + CenterX;
			var combinedCenterY = absoluteOrigin.Y + CenterY;

			var matrix = Matrix3x2.Identity;

			matrix *= ScaleTransform.GetMatrix(combinedCenterX, combinedCenterY, ScaleX, ScaleY);
			matrix *= SkewTransform.GetMatrix(combinedCenterX, combinedCenterY, SkewX, SkewY);
			matrix *= RotateTransform.GetMatrix(combinedCenterX, combinedCenterY, Rotation);
			matrix *= TranslateTransform.GetMatrix(TranslateX, TranslateY);

			return matrix;
		}

		public double CenterX
		{
			get => (double)this.GetValue(CenterXProperty);
			set => this.SetValue(CenterXProperty, Boxer.Box(value));
		}

		public static DependencyProperty CenterXProperty { get; } =
			DependencyProperty.Register("CenterX", typeof(double), typeof(CompositeTransform), new FrameworkPropertyMetadata(DoubleBoxes.Zero, NotifyChangedCallback));

		public double CenterY
		{
			get => (double)this.GetValue(CenterYProperty);
			set => this.SetValue(CenterYProperty, Boxer.Box(value));
		}

		public static DependencyProperty CenterYProperty { get; } =
			DependencyProperty.Register("CenterY", typeof(double), typeof(CompositeTransform), new FrameworkPropertyMetadata(DoubleBoxes.Zero, NotifyChangedCallback));

		public double Rotation
		{
			get => (double)this.GetValue(RotationProperty);
			set => this.SetValue(RotationProperty, Boxer.Box(value));
		}

		public static DependencyProperty RotationProperty { get; } =
			DependencyProperty.Register("Rotation", typeof(double), typeof(CompositeTransform), new FrameworkPropertyMetadata(DoubleBoxes.Zero, NotifyChangedCallback));

		public double ScaleX
		{
			get => (double)this.GetValue(ScaleXProperty);
			set => this.SetValue(ScaleXProperty, Boxer.Box(value));
		}

		public static DependencyProperty ScaleXProperty { get; } =
			DependencyProperty.Register("ScaleX", typeof(double), typeof(CompositeTransform), new FrameworkPropertyMetadata(DoubleBoxes.One, NotifyChangedCallback));

		public double ScaleY
		{
			get => (double)this.GetValue(ScaleYProperty);
			set => this.SetValue(ScaleYProperty, Boxer.Box(value));
		}

		public static DependencyProperty ScaleYProperty { get; } =
			DependencyProperty.Register("ScaleY", typeof(double), typeof(CompositeTransform), new FrameworkPropertyMetadata(DoubleBoxes.One, NotifyChangedCallback));

		public double SkewX
		{
			get => (double)this.GetValue(SkewXProperty);
			set => this.SetValue(SkewXProperty, Boxer.Box(value));
		}

		public static DependencyProperty SkewXProperty { get; } =
			DependencyProperty.Register("SkewX", typeof(double), typeof(CompositeTransform), new FrameworkPropertyMetadata(DoubleBoxes.Zero, NotifyChangedCallback));

		public double SkewY
		{
			get => (double)this.GetValue(SkewYProperty);
			set => this.SetValue(SkewYProperty, Boxer.Box(value));
		}

		public static DependencyProperty SkewYProperty { get; } =
			DependencyProperty.Register("SkewY", typeof(double), typeof(CompositeTransform), new FrameworkPropertyMetadata(DoubleBoxes.Zero, NotifyChangedCallback));

		public double TranslateX
		{
			get => (double)this.GetValue(TranslateXProperty);
			set => this.SetValue(TranslateXProperty, Boxer.Box(value));
		}

		public static DependencyProperty TranslateXProperty { get; } =
			DependencyProperty.Register("TranslateX", typeof(double), typeof(CompositeTransform), new FrameworkPropertyMetadata(DoubleBoxes.Zero, NotifyChangedCallback));

		public double TranslateY
		{
			get => (double)this.GetValue(TranslateYProperty);
			set => this.SetValue(TranslateYProperty, Boxer.Box(value));
		}

		public static DependencyProperty TranslateYProperty { get; } =
			DependencyProperty.Register("TranslateY", typeof(double), typeof(CompositeTransform), new FrameworkPropertyMetadata(DoubleBoxes.Zero, NotifyChangedCallback));

	}
}
