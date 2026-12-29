#nullable enable

using System;
using System.Collections.Generic;

namespace Microsoft.UI.Xaml.Media.Animation;

// Key frame ordering without LINQ, which runs every time a key frame animation starts: OrderBy/Max keyed on
// KeyTime/TimeSpan allocate an iterator and sorter per call and need value-type generic instantiations.
internal static class KeyFrameOrdering
{
	/// <summary>The key frames sorted by key time; frames with equal key times keep their collection order.</summary>
	internal static List<T> ByKeyTime<T>(IList<T> frames, Func<T, TimeSpan> keyTime)
		where T : class
	{
		var sorted = new List<T>(frames.Count);
		foreach (var frame in frames)
		{
			var time = keyTime(frame);
			var index = sorted.Count;
			while (index > 0 && keyTime(sorted[index - 1]) > time)
			{
				index--;
			}

			sorted.Insert(index, frame);
		}

		return sorted;
	}

	/// <summary>The largest key time, or null when there is no frame.</summary>
	internal static TimeSpan? MaxKeyTime<T>(IList<T> frames, Func<T, TimeSpan> keyTime)
		where T : class
	{
		TimeSpan? max = null;
		foreach (var frame in frames)
		{
			var time = keyTime(frame);
			if (max is null || time > max.Value)
			{
				max = time;
			}
		}

		return max;
	}

	/// <summary>The last frame, in collection order, among those with the largest key time.</summary>
	internal static T? LastAtMaxKeyTime<T>(IList<T> frames, Func<T, TimeSpan> keyTime)
		where T : class
	{
		T? last = null;
		var max = TimeSpan.MinValue;
		foreach (var frame in frames)
		{
			var time = keyTime(frame);
			if (last is null || time >= max)
			{
				last = frame;
				max = time;
			}
		}

		return last;
	}

	/// <summary>The first frame, in collection order, among those with the largest key time.</summary>
	internal static T? FirstAtMaxKeyTime<T>(IList<T> frames, Func<T, TimeSpan> keyTime)
		where T : class
	{
		T? first = null;
		var max = TimeSpan.MinValue;
		foreach (var frame in frames)
		{
			var time = keyTime(frame);
			if (first is null || time > max)
			{
				first = frame;
				max = time;
			}
		}

		return first;
	}
}
