#nullable enable

using System.Collections.Generic;
using System.Linq;
using Microsoft.UI.Text;
using Microsoft.UI.Xaml.Controls;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace Uno.UI.RuntimeTests.Tests.Windows_UI_Xaml_Controls;

public partial class Given_RichEditBox
{
	// GetIndex(TextRangeUnit.Link) at each visible position, as captured on WinUI. WinUI keeps a hidden field code inside
	// each link, so positions are mapped through the visible text to compare both.
	[TestMethod]
	[RunsOnUIThread]
	[DataRow("a b", "", "1 0 0 0")]
	[DataRow("a one b two c", "one,two", "1 0 0 0 0 0 2 2 2 2 2 2 3 3")]
	[DataRow("one b two c", "one,two", "1 1 1 1 2 2 2 2 2 2 3 3")]
	[DataRow("a onetwo b", "one,two", "1 0 0 0 0 2 2 2 2 2 2")]
	[DataRow("a onetwo b three c", "one,two,three", "1 0 0 0 0 2 2 2 2 2 2 2 2 2 2 2 2 3 3")]
	public void When_Tom_Link_Unit_Index_Matches_WinUI(string text, string links, string expected)
	{
		var document = new RichEditBox().Document;
		document.SetText(TextSetOptions.None, text);
		var ordinal = 0;
		foreach (var word in links.Split(',', System.StringSplitOptions.RemoveEmptyEntries))
		{
			var range = document.GetRange(0, int.MaxValue);
			range.FindText(word, int.MaxValue, FindOptions.Case);
			range.Link = $"\"https://{++ordinal}.example\"";
		}

		var indexes = GetVisiblePositions(document).Select(position => document.GetRange(position, position).GetIndex(TextRangeUnit.Link));

		Assert.AreEqual(expected, string.Join(" ", indexes));
	}

	// The story position of each visible character (hidden text and paragraph marks skipped), plus the one after the last.
	private static List<int> GetVisiblePositions(RichEditTextDocument document)
	{
		var end = document.GetRange(0, int.MaxValue).EndPosition;
		var positions = new List<int>();
		for (var position = 0; position < end; position++)
		{
			document.GetRange(position, position + 1).GetText(TextGetOptions.NoHidden, out var text);
			if (!string.IsNullOrEmpty(text) && text != "\r")
			{
				positions.Add(position);
			}
		}

		positions.Add(positions[^1] + 1);
		return positions;
	}
}
