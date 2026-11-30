#nullable enable

using Microsoft.UI.Xaml.Controls.Text.Core;
using Microsoft.UI.Xaml.Documents;
using Microsoft.UI.Xaml.Documents.BlockLayout;

namespace Microsoft.UI.Xaml.Controls;

/// <summary>
/// The lines of a <see cref="RichTextBlock"/>'s or <see cref="RichTextBlockOverflow"/>'s page, by paragraph: a paint of
/// some of its lines finds their first paragraph by binary search.
/// </summary>
internal sealed class RichTextPageLines
{
	private readonly PageNode _page;
	private readonly RichTextBlock _master;
	// Per child of the page, in order: the node, its top in the page (the heights of the children before it), and its first
	// page line, with the page's line count after the last.
	private readonly BlockNode[] _children;
	private readonly double[] _tops;
	private readonly int[] _firstLines;
	// Per child, its first character in the master's indices, with the end of the last child's after it: computed when a
	// change of characters or a paint of highlights first asks, as it reads every paragraph's text length.
	private int[]? _flatStarts;

	private RichTextPageLines(PageNode page, RichTextBlock master, int count)
	{
		(_page, _master) = (page, master);
		_children = new BlockNode[count];
		_tops = new double[count];
		_firstLines = new int[count + 1];

		var (index, top, line) = (0, 0.0, 0);
		for (var child = page.GetFirstChild(); child is not null; child = child.GetNext(), index++)
		{
			(_children[index], _tops[index], _firstLines[index]) = (child, top, line);
			top += child.GetRenderSize().Height;
			line += RichTextPagePainter.GetRecords(child)?.Count ?? 0;
		}
		_firstLines[count] = line;
	}

	internal PageNode Page => _page;

	internal int LineCount => _firstLines[^1];

	internal int ChildCount => _children.Length;

	// The steps of the binary searches, for tests.
	internal static int SearchStepsForTesting { get; set; }

	/// <summary>The table of a page that is laid out and drawn.</summary>
	internal static RichTextPageLines Create(PageNode page, RichTextBlock master)
	{
		var count = 0;
		for (var child = page.GetFirstChild(); child is not null; child = child.GetNext())
		{
			count++;
		}
		return new RichTextPageLines(page, master, count);
	}

	internal BlockNode GetChild(int index) => _children[index];

	internal double GetTop(int index) => _tops[index];

	internal int GetFirstLine(int index) => _firstLines[index];

	/// <summary>The child that holds the page line <paramref name="line"/>: the last one that starts at or before it.</summary>
	internal int FindChild(int line)
	{
		var (low, high) = (0, _children.Length - 1);
		while (low < high)
		{
			SearchStepsForTesting++;
			var middle = low + (high - low + 1) / 2;
			if (_firstLines[middle] <= line)
			{
				low = middle;
			}
			else
			{
				high = middle - 1;
			}
		}
		return low;
	}

	/// <summary>The first character of a child in the master's indices: its paragraph's start.</summary>
	internal int GetFlatStart(int index)
	{
		if (_flatStarts is null)
		{
			var starts = new int[_children.Length + 1];
			var start = RichTextPagePainter.GetParagraphStart(_master, (int)_page.GetFirstChildIndex());
			for (var i = 0; i < _children.Length; i++)
			{
				starts[i] = start;
				if (_children[i] is ParagraphNode { } node && node.GetParagraph() is { } paragraph)
				{
					start += RichTextBlock.GetParagraphTextLength(paragraph);
				}
				start += RichTextBlockView.InterParagraphSeparatorLength;
			}
			starts[^1] = start;
			_flatStarts = starts;
		}

		return _flatStarts[index];
	}
}
