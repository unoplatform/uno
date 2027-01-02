namespace Microsoft.UI.Xaml.Media.Animation
{
	partial class SplineColorKeyFrame : ColorKeyFrame
	{
		// CSplineColorKeyFrame::Create
		public SplineColorKeyFrame()
		{
			KeySpline = new KeySpline();
		}

		/// <summary>
		/// Gets or sets the two control points that define animation progress for this key frame.
		/// </summary>
		public KeySpline KeySpline
		{
			get => (KeySpline)GetValue(KeySplineProperty);
			set => SetValue(KeySplineProperty, value);
		}

		/// <summary>
		/// Identifies the KeySpline dependency property.
		/// </summary>
		public static DependencyProperty KeySplineProperty { get; } =
			DependencyProperty.Register(nameof(KeySpline), typeof(KeySpline), typeof(SplineColorKeyFrame), new FrameworkPropertyMetadata(null));

		internal override float GetEffectiveProgress(float progress) => KeySpline is { } keySpline ? keySpline.GetSplineProgress(progress) : 0;
	}
}
