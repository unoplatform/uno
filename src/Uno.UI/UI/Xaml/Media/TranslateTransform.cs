using System;
using System.Collections.Generic;
using System.Numerics;
using System.Text;
using Windows.Foundation;
using Uno.Extensions;
using Uno.UI.Helpers.Boxes;

namespace Microsoft.UI.Xaml.Media
{
	/// <summary>
	/// TranslateTransform :  Based on the WinRT TranslateTransform
	/// https://msdn.microsoft.com/en-us/library/system.windows.media.translatetransform(v=vs.110).aspx
	/// </summary>
	public partial class TranslateTransform : Transform
	{
		internal static Matrix3x2 GetMatrix(double x, double y)
		{
			return Matrix3x2.CreateTranslation((float)x, (float)y);
		}

		private protected override Transform CloneCore()
			=> new TranslateTransform { X = X, Y = Y };

		internal override Matrix3x2 ToMatrix(Point absoluteOrigin)
		{
			return GetMatrix(X, Y);
		}

		protected override bool TryTransformCore(Point inPoint, out Point outPoint)
		{
			outPoint = inPoint + new Point(X, Y);

			return true;
		}

		protected override Rect TransformBoundsCore(Rect rect)
		{
			return rect.Transform(Matrix3x2.CreateTranslation((float)X, (float)Y));
		}

		public double X
		{
			get => (double)GetValue(XProperty);
			set => SetValue(XProperty, Boxer.Box(value));
		}

		public static DependencyProperty XProperty { get; } =
			DependencyProperty.Register("X", typeof(double), typeof(TranslateTransform), new FrameworkPropertyMetadata(DoubleBoxes.Zero, Transform.NotifyChangedCallback));

		public double Y
		{
			get => (double)GetValue(YProperty);
			set => SetValue(YProperty, Boxer.Box(value));
		}

		public static DependencyProperty YProperty { get; } =
			DependencyProperty.Register("Y", typeof(double), typeof(TranslateTransform), new FrameworkPropertyMetadata(DoubleBoxes.Zero, Transform.NotifyChangedCallback));
	}
}

