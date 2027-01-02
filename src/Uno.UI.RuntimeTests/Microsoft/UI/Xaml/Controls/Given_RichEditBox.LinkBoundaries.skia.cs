#nullable enable

using System;
using System.Threading.Tasks;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Uno.UI.RuntimeTests.Helpers;
using Windows.UI.Input.Preview.Injection;
using static Private.Infrastructure.TestServices;

namespace Uno.UI.RuntimeTests.Tests.Windows_UI_Xaml_Controls;

// Skia only, because InputInjector types into the control. The other link tests are in LinkBoundaries.cs.
public partial class Given_RichEditBox
{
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
}
