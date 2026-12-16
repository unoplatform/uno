#nullable enable

using System;
using System.Text;
using System.Threading.Tasks;
using Microsoft.UI.Text;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Uno.UI.RuntimeTests.Helpers;
using Windows.UI.Input.Preview.Injection;
using static Private.Infrastructure.TestServices;

namespace Uno.UI.RuntimeTests.Tests.Windows_UI_Xaml_Controls;

// Like RichEdit on WinUI, text inserted inside a link joins it, while text inserted at either of its edges doesn't.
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
	[DataRow(LinkEdge.Start, "Hi x[l][i][n][k]")]
	[DataRow(LinkEdge.Inside, "Hi [l][i][x][n][k]")]
	[DataRow(LinkEdge.End, "Hi [l][i][n][k]x")]
	public async Task When_Typing_Around_Link_Then_Only_Inside_Joins_It(LinkEdge edge, string expectedMap)
	{
		var (sut, link) = await LoadLinkedRichEditBox();
		var caret = edge switch
		{
			LinkEdge.Start => link.StartPosition,
			LinkEdge.Inside => link.StartPosition + 2,
			_ => link.EndPosition,
		};
		sut.Document.Selection.SetRange(caret, caret);
		await WindowHelper.WaitForIdle();

		var injector = InputInjector.TryCreate() ?? throw new InvalidOperationException("InputInjector.TryCreate() returned null.");
		injector.InjectKeyboardInput(new[]
		{
			new InjectedInputKeyboardInfo { ScanCode = 'x', KeyOptions = InjectedInputKeyOptions.Unicode },
			new InjectedInputKeyboardInfo { ScanCode = 'x', KeyOptions = InjectedInputKeyOptions.Unicode | InjectedInputKeyOptions.KeyUp },
		});
		await WindowHelper.WaitForIdle();

		Assert.AreEqual(expectedMap, GetLinkMap(sut));
	}

	public enum LinkEdge
	{
		Start,
		Inside,
		End,
	}

	private static async Task<(RichEditBox Sut, ITextRange Link)> LoadLinkedRichEditBox()
	{
		var sut = new RichEditBox();
		await UITestHelper.Load(sut);
		sut.Focus(FocusState.Keyboard);
		sut.Document.SetText(TextSetOptions.None, "Hi link");
		var link = sut.Document.GetRange(3, 7);
		link.Link = "\"https://example.com\"";
		await WindowHelper.WaitForIdle();
		return (sut, link);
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
