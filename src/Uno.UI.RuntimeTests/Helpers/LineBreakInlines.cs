using System;
using System.Linq;
using System.Text;
using Microsoft.UI.Text;
using Microsoft.UI.Xaml.Documents;

namespace Uno.UI.RuntimeTests.Helpers;

/// <summary>
/// Builds inlines from a compact description, for tests of line breaks that fall on inline boundaries. The inlines are
/// separated by '|': "LB" is a LineBreak, "*text" a bold Run, "[text]" a Span holding a Run, "H[text]" a Hyperlink
/// holding a Run, and anything else (the empty string included) a Run with that text.
/// </summary>
internal static class LineBreakInlines
{
	public static Inline[] Build(string description)
		=> description.Split('|').Select(Build1).ToArray();

	private static Inline Build1(string part)
	{
		if (part == "LB")
		{
			return new LineBreak();
		}
		if (part.StartsWith("*", StringComparison.Ordinal))
		{
			return new Run { Text = part.Substring(1), FontWeight = FontWeights.Bold };
		}
		if (part.StartsWith("H[", StringComparison.Ordinal) && part.EndsWith("]", StringComparison.Ordinal))
		{
			var hyperlink = new Hyperlink();
			hyperlink.Inlines.Add(new Run { Text = part.Substring(2, part.Length - 3) });
			return hyperlink;
		}
		if (part.StartsWith("[", StringComparison.Ordinal) && part.EndsWith("]", StringComparison.Ordinal))
		{
			var span = new Span();
			span.Inlines.Add(new Run { Text = part.Substring(1, part.Length - 2) });
			return span;
		}
		return new Run { Text = part };
	}

	/// <summary>The line of each offset from <paramref name="start"/> up to <paramref name="end"/>, one digit per offset.</summary>
	public static string GetLineOfEachOffset(TextPointer start, TextPointer end, double lineHeight)
	{
		var lines = new StringBuilder();
		for (var pointer = start; pointer is not null && pointer.Offset < end.Offset; pointer = pointer.GetPositionAtOffset(1, LogicalDirection.Forward))
		{
			lines.Append((int)Math.Round(pointer.GetCharacterRect(LogicalDirection.Forward).Y / lineHeight));
		}
		return lines.ToString();
	}
}
