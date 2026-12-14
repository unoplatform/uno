namespace Microsoft.UI.Xaml.Media.Animation
{
	partial class SplineColorKeyFrame : ColorKeyFrame
	{
		// CSplineColorKeyFrame::Create
		public SplineColorKeyFrame()
		{
			KeySpline = new KeySpline();
		}

		internal override float GetEffectiveProgress(float progress) => KeySpline is { } keySpline ? keySpline.GetSplineProgress(progress) : 0;
	}
}
