#nullable enable

using System.Text;
using System.Threading.Tasks;
using Microsoft.UI.Text;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Uno.UI.RuntimeTests.Helpers;
using static Private.Infrastructure.TestServices;

namespace Uno.UI.RuntimeTests.Tests.Windows_UI_Xaml_Controls;

// Like RichEdit on WinUI, text joins a link when it's inserted inside it or replaces a part of it, not next to it.
// Brackets mark linked characters in the expected maps (paragraph marks are left out).
public partial class Given_RichEditBox
{
	[TestMethod]
	public async Task When_Text_Set_On_Collapsed_Range_At_Link_End_Then_Not_Linked()
	{
		var (sut, link) = await LoadLinkedRichEditBox();

		var after = link.GetClone();
		after.Collapse(false);
		after.SetText(TextSetOptions.Unhide, " ");

		Assert.AreEqual("Hi [l][i][n][k] ", GetLinkMap(sut));
	}

	[TestMethod]
	[DataRow(2, 3, "Hix[l][i][n][k] world", DisplayName = "Before the link")]
	[DataRow(7, 8, "Hi [l][i][n][k]xworld", DisplayName = "After the link")]
	[DataRow(7, 13, "Hi [l][i][n][k]x", DisplayName = "Rest of the text")]
	[DataRow(3, 4, "Hi [x][i][n][k] world", DisplayName = "First character of the link")]
	[DataRow(4, 6, "Hi [l][x][k] world", DisplayName = "Middle of the link")]
	[DataRow(6, 7, "Hi [l][i][n][x] world", DisplayName = "Last character of the link")]
	public async Task When_Text_Around_Link_Is_Replaced_Then_Only_Its_Own_Text_Stays_Linked(int start, int end, string expectedMap)
	{
		foreach (var typed in new[] { true, false })
		{
			Assert.AreEqual(expectedMap, await ReplaceInLinkedText(start, end, typed), $"typed: {typed}");
		}
	}

	[TestMethod]
	[DataRow(true, "Hi [x] world")]
	[DataRow(false, "Hi x world")]
	public async Task When_Whole_Link_Is_Replaced_Then_Only_Typing_Keeps_It(bool typed, string expectedMap)
		=> Assert.AreEqual(expectedMap, await ReplaceInLinkedText(3, 7, typed));

	// Only the new text is checked. WinUI removes the whole link here, Uno keeps the rest of it: https://github.com/unoplatform/uno/issues/27942
	[TestMethod]
	[DataRow(2, 5, DisplayName = "Into the link")]
	[DataRow(5, 9, DisplayName = "Out of the link")]
	[DataRow(2, 8, DisplayName = "Over the whole link")]
	public async Task When_Text_Across_Link_Edge_Is_Replaced_Then_New_Text_Not_Linked(int start, int end)
	{
		foreach (var typed in new[] { true, false })
		{
			var map = await ReplaceInLinkedText(start, end, typed);
			Assert.Contains("x", map, $"typed: {typed}");
			Assert.DoesNotContain("[x]", map, $"typed: {typed}");
		}
	}

	private static async Task<string> ReplaceInLinkedText(int start, int end, bool typed)
	{
		var (sut, _) = await LoadLinkedRichEditBox("Hi link world");
		var from = GetVisiblePosition(sut, start);
		var to = GetVisiblePosition(sut, end - 1) + 1;
		if (typed)
		{
			sut.Document.Selection.SetRange(from, to);
			sut.Document.Selection.TypeText("x");
		}
		else
		{
			sut.Document.GetRange(from, to).SetText(TextSetOptions.Unhide, "x");
		}

		await WindowHelper.WaitForIdle();
		return GetLinkMap(sut);
	}

	private static async Task<(RichEditBox Sut, ITextRange Link)> LoadLinkedRichEditBox(string text = "Hi link")
	{
		var sut = new RichEditBox();
		await UITestHelper.Load(sut);
		sut.Focus(FocusState.Keyboard);
		sut.Document.SetText(TextSetOptions.None, text);
		var link = sut.Document.GetRange(3, 7);
		link.Link = "\"https://example.com\"";
		await WindowHelper.WaitForIdle();
		return (sut, link);
	}

	// RichEdit stores a link's address as hidden text in front of it, so positions after it are shifted on WinUI.
	private static int GetVisiblePosition(RichEditBox sut, int visibleIndex)
	{
		var end = sut.Document.GetRange(0, int.MaxValue).EndPosition;
		var visible = 0;
		for (var position = 0; position < end; position++)
		{
			sut.Document.GetRange(position, position + 1).GetText(TextGetOptions.NoHidden, out var text);
			if (!string.IsNullOrEmpty(text) && visible++ == visibleIndex)
			{
				return position;
			}
		}

		throw new AssertFailedException($"The document has only {visible} visible characters, looking for index {visibleIndex}.");
	}

	private static string GetLinkMap(RichEditBox sut)
	{
		var end = sut.Document.GetRange(0, int.MaxValue).EndPosition;
		var map = new StringBuilder();
		for (var i = 0; i < end; i++)
		{
			var range = sut.Document.GetRange(i, i + 1);
			range.GetText(TextGetOptions.NoHidden, out var text);
			if (string.IsNullOrEmpty(text) || text == "\r")
			{
				continue;
			}

			map.Append(string.IsNullOrEmpty(range.Link) ? text : $"[{text}]");
		}

		return map.ToString();
	}
}
