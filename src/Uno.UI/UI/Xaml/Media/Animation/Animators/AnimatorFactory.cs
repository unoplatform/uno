using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using Windows.UI;

namespace Microsoft.UI.Xaml.Media.Animation
{
	internal static partial class AnimatorFactory
	{
		/// <summary>
		/// Creates the actual animator instance
		/// </summary>
		internal static IValueAnimator Create<T>(Timeline timeline, T startingValue, T targetValue) where T : struct
		{
			if (timeline.Duration.HasTimeSpan && timeline.Duration.TimeSpan == TimeSpan.Zero)
			{
				return new ImmediateAnimator<T>(targetValue);
			}

			if (startingValue is float startingFloat && targetValue is float targetFloat)
			{
				return CreateDouble(timeline, startingFloat, targetFloat);
			}

			if (startingValue is double startingDouble && targetValue is double targetDouble)
			{
				return CreateDouble(timeline, startingDouble, targetDouble);
			}

			if (startingValue is ColorOffset startingColor && targetValue is ColorOffset targetColor)
			{
				return CreateColor(timeline, startingColor, targetColor);
			}

			throw new NotSupportedException();
		}

		// Set here rather than by the caller: a DoubleAnimation animates floats with a CPUBoundAnimator<double>.
		private static IValueAnimator CreateDouble(Timeline timeline, double startingValue, double targetValue)
			=> new DispatcherDoubleAnimator(startingValue, targetValue) { EndsWithoutFrames = Timeline.EndsWithoutFrames(timeline.RepeatBehavior) };

		private static IValueAnimator CreateColor(Timeline timeline, ColorOffset startingValue, ColorOffset targetValue)
			=> new DispatcherColorAnimator(startingValue, targetValue) { EndsWithoutFrames = Timeline.EndsWithoutFrames(timeline.RepeatBehavior) };
	}
}
