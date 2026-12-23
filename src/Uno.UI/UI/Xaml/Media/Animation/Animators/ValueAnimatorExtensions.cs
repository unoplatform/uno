#nullable enable

using System;
using System.Collections.Generic;

namespace Microsoft.UI.Xaml.Media.Animation;

internal static class ValueAnimatorExtensions
{
	/// <summary>
	/// Gets the length of one iteration. The one of a Duration="Forever" animation doesn't fit a TimeSpan.
	/// </summary>
	internal static TimeSpan GetIterationLength(this IValueAnimator animator)
		=> animator.Duration < TimeSpan.MaxValue.Ticks / TimeSpan.TicksPerMillisecond
			? TimeSpan.FromTicks(animator.Duration * TimeSpan.TicksPerMillisecond)
			: TimeSpan.MaxValue;

	/// <summary>
	/// Gets the length of one iteration of a key frame animation, which plays its animators one after the other.
	/// </summary>
	internal static TimeSpan GetIterationLength(this List<IValueAnimator> animators)
	{
		var length = TimeSpan.Zero;
		foreach (var animator in animators)
		{
			length += animator.GetIterationLength();
		}

		return length;
	}

	/// <summary>
	/// Gets the value of a key frame animation at a time (in milliseconds) of its iteration.
	/// </summary>
	internal static object GetValueAt(this List<IValueAnimator> animators, long playTime)
	{
		var i = 0;
		while (i < animators.Count - 1 && playTime >= animators[i].Duration)
		{
			playTime -= animators[i].Duration;
			i++;
		}

		return animators[i].GetValueAt(playTime);
	}
}
