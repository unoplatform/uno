using System;
using System.Threading.Tasks;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Documents;
using Microsoft.UI.Xaml.Media;
using Uno.UI.RuntimeTests.Helpers;
using static Private.Infrastructure.TestServices;

#nullable enable

namespace Uno.UI.RuntimeTests.Tests.Windows_UI_Xaml_Controls;

// A TextBlock's selection without input: what WinUI's CTextBlock and its selection manager do with programmatic selection
// and content changes.
[TestClass]
[RunsOnUIThread]
public class Given_TextBlock_Selection
{
	// CTextBlock::OnContentChanged: the selection collapses on a change to the text or the inline structure, never on a
	// brush or a decoration.
	[TestMethod]
	[DataRow("Text", true)]
	[DataRow("RunText", true)]
	[DataRow("InlineAdded", true)]
	[DataRow("InlineRemoved", true)]
	[DataRow("Foreground", false)]
	[DataRow("RunForeground", false)]
	[DataRow("TextDecorations", false)]
	public async Task When_Selection_Resets_On_Text_Change(string change, bool resets)
	{
		var run = new Run { Text = "hello world" };
		var sut = new TextBlock { FontSize = 24, IsTextSelectionEnabled = true };
		sut.Inlines.Add(run);
		sut.Inlines.Add(new Run { Text = " again" });
		var raised = 0;
		sut.SelectionChanged += (_, _) => raised++;

		await UITestHelper.Load(sut);
		sut.SelectAll();
		await WindowHelper.WaitForIdle();
		var selected = sut.SelectedText;
		Assert.AreEqual("hello world again", selected);
		raised = 0;

		switch (change)
		{
			case "Text": sut.Text = "other text"; break;
			case "RunText": run.Text = "hello there"; break;
			case "InlineAdded": sut.Inlines.Add(new Run { Text = "!" }); break;
			case "InlineRemoved": sut.Inlines.RemoveAt(1); break;
			case "Foreground": sut.Foreground = new SolidColorBrush(Microsoft.UI.Colors.Red); break;
			case "RunForeground": run.Foreground = new SolidColorBrush(Microsoft.UI.Colors.Red); break;
			case "TextDecorations": sut.TextDecorations = global::Windows.UI.Text.TextDecorations.Underline; break;
		}
		await WindowHelper.WaitForIdle();

#if !HAS_UNO
		// WinUI keeps the cached SelectedText when a Run or the inline structure changes (microsoft/microsoft-ui-xaml#8586).
		if (change == "Text" || !resets)
#endif
		{
			Assert.AreEqual(resets ? "" : selected, sut.SelectedText);
		}
		Assert.AreEqual(0, raised, "the reset raises no SelectionChanged");
		if (resets)
		{
			Assert.AreEqual((0, 0), (sut.SelectionStart!.Offset, sut.SelectionEnd!.Offset), "SelectionStart and SelectionEnd collapse to the start");
		}
	}

	[TestMethod]
	public async Task When_SelectAll_Then_SelectionChanged_Raised_Once()
	{
		var sut = new TextBlock { Text = "hello uno world", IsTextSelectionEnabled = true };
		var raised = 0;
		sut.SelectionChanged += (s, e) =>
		{
			Assert.AreSame(sut, s);
			raised++;
		};
		await UITestHelper.Load(sut);
		Assert.AreEqual((0, 0), (sut.SelectionStart!.Offset, sut.SelectionEnd!.Offset), "a fresh selection is at the start");

		sut.SelectAll();
		Assert.AreEqual((0, "hello uno world"), (raised, sut.SelectedText), "SelectionChanged is queued, not raised during SelectAll");
		await WindowHelper.WaitForIdle();
		Assert.AreEqual(1, raised);

		sut.SelectAll();
		await WindowHelper.WaitForIdle();
		Assert.AreEqual(1, raised, "selecting what is already selected raises nothing");

		sut.Select(sut.ContentStart, sut.ContentStart);
		await WindowHelper.WaitForIdle();
		Assert.AreEqual((2, ""), (raised, sut.SelectedText));
	}

	// TextSelectionManager::SelectAllText: selecting all again raises nothing, whatever fills the block.
	[TestMethod]
	[DataRow("Inlines")]
	[DataRow("RichTextBlock")]
	public async Task When_SelectAll_Twice_Then_SelectionChanged_Raised_Once(string content)
	{
		var raised = 0;
		FrameworkElement sut;
		Action selectAll;
		if (content == "RichTextBlock")
		{
			var rtb = new RichTextBlock();
			rtb.Blocks.Add(new Paragraph { Inlines = { new Run { Text = "hello uno world" } } });
			rtb.SelectionChanged += (_, _) => raised++;
			(sut, selectAll) = (rtb, rtb.SelectAll);
		}
		else
		{
			var tb = new TextBlock { IsTextSelectionEnabled = true };
			tb.Inlines.Add(new Run { Text = "hello uno world" });
			tb.SelectionChanged += (_, _) => raised++;
			(sut, selectAll) = (tb, tb.SelectAll);
		}

		await UITestHelper.Load(sut);
		selectAll();
		await WindowHelper.WaitForIdle();
		Assert.AreEqual(1, raised);

		selectAll();
		await WindowHelper.WaitForIdle();
		Assert.AreEqual(1, raised, "selecting what is already selected raises nothing");
	}

	// CTextBlock::SelectAll and Select act only while selection is enabled.
	[TestMethod]
	public async Task When_Not_Selectable_Then_SelectAll_Does_Nothing()
	{
		var sut = new TextBlock { Text = "hello uno world" };
		var raised = 0;
		sut.SelectionChanged += (_, _) => raised++;
		await UITestHelper.Load(sut);

		sut.SelectAll();
		sut.Select(sut.ContentStart, sut.ContentEnd);
		await WindowHelper.WaitForIdle();

		Assert.AreEqual(("", 0), (sut.SelectedText, raised));
		Assert.IsNull(sut.SelectionStart, "no selection without IsTextSelectionEnabled");
	}

	// Native WinUI keeps the selection manager while selection is off: SelectionStart reads null, SelectedText keeps its
	// value, and turning selection back on brings the selection back.
	[TestMethod]
	public async Task When_Selection_Disabled_Then_Selection_Kept()
	{
		var sut = new TextBlock { Text = "hello uno world", IsTextSelectionEnabled = true };
		await UITestHelper.Load(sut);
		sut.SelectAll();
		Assert.AreEqual("hello uno world", sut.SelectedText);
		var offsets = (sut.SelectionStart!.Offset, sut.SelectionEnd!.Offset);

		sut.IsTextSelectionEnabled = false;
		await WindowHelper.WaitForIdle();
		Assert.AreEqual("hello uno world", sut.SelectedText, "turned off");
		Assert.IsNull(sut.SelectionStart, "turned off");

		sut.IsTextSelectionEnabled = true;
		await WindowHelper.WaitForIdle();
		Assert.AreEqual("hello uno world", sut.SelectedText, "turned on again");
		Assert.AreEqual(offsets, (sut.SelectionStart!.Offset, sut.SelectionEnd!.Offset), "turned on again");
	}

	// CTextBlock::LeaveImpl destroys the selection manager: a block taken out of the tree loses its selection, without a
	// SelectionChanged, and is back at the start when it's added again.
	[TestMethod]
	public async Task When_Removed_From_Tree_Then_Selection_Cleared()
	{
		var sut = new TextBlock { Text = "hello uno world", IsTextSelectionEnabled = true };
		var host = new Border { Child = sut };
		await UITestHelper.Load(host);
		sut.SelectAll();
		await WindowHelper.WaitForIdle();
		Assert.AreEqual("hello uno world", sut.SelectedText);
		var raised = 0;
		sut.SelectionChanged += (_, _) => raised++;

		host.Child = null;
		await WindowHelper.WaitForIdle();
		var removed = sut.SelectedText;

		host.Child = sut;
		await WindowHelper.WaitForLoaded(sut);
		await WindowHelper.WaitForIdle();

		Assert.AreEqual(
			"removed '' | added again '' 0/0 | raised 0",
			$"removed '{removed}' | added again '{sut.SelectedText}' {sut.SelectionStart?.Offset}/{sut.SelectionEnd?.Offset} | raised {raised}");
	}
}
