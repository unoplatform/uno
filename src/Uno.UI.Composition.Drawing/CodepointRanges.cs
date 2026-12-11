#nullable enable

using System;

namespace Uno.UI.Composition.Drawing;

internal static class CodepointRanges
{
	/// <summary>Whether <paramref name="codepoint"/> is in <paramref name="ranges"/>: sorted [start, end) pairs.</summary>
	public static bool Contains(ReadOnlySpan<int> ranges, int codepoint)
	{
		var low = 0;
		var high = ranges.Length / 2 - 1;
		while (low <= high)
		{
			var middle = low + (high - low) / 2;
			if (codepoint < ranges[2 * middle])
			{
				high = middle - 1;
			}
			else if (codepoint >= ranges[2 * middle + 1])
			{
				low = middle + 1;
			}
			else
			{
				return true;
			}
		}

		return false;
	}
}
