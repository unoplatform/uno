#nullable enable
using System;
using System.Collections.ObjectModel;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using MUXControlsTestApp.Utilities;
using Uno.UI.RuntimeTests.Helpers;
using static Private.Infrastructure.TestServices;

namespace Uno.UI.RuntimeTests.Tests.Windows_UI_Xaml_Controls;

[TestClass]
[RunsOnUIThread]
public class Given_ListViewArrowKeys
{
	[TestCleanup]
	public void Cleanup() => WindowHelper.WindowContent = null;

	[TestMethod]
	[DataRow(true, true, true)]
	[DataRow(true, true, false)]
	[DataRow(true, false, true)]
	[DataRow(true, false, false)]
	// Not with the row selected: WinUI itself then moves the focus to the row before it
	[DataRow(false, false, true)]
	[DataRow(false, false, false)]
	[PlatformCondition(ConditionMode.Exclude, RuntimeTestPlatforms.WinAppSDK)] // KeyboardHelper raises no keys there.
	public async Task When_Rows_Above_Focused_Row_Change(bool insert, bool selected, bool down)
	{
		ObservableCollection<string> rows = new(Enumerable.Range(0, 8).Select(i => $"Row {i}"));
		ListView list = new() { Width = 200, Height = 500, SingleSelectionFollowsFocus = true, ItemsSource = rows };
		await UITestHelper.Load(list);
		if (selected)
		{
			list.SelectedIndex = 4;
		}

		((Control)list.ContainerFromIndex(4)).Focus(FocusState.Keyboard);
		await WindowHelper.WaitForIdle();

		for (var i = 0; i < 2; i++)
		{
			if (insert)
			{
				rows.Insert(0, "New");
			}
			else
			{
				rows.RemoveAt(0);
			}
		}

		await WindowHelper.WaitForIdle();
		Assert.AreEqual("Row 4", FocusedRow());

		await (down ? KeyboardHelper.Down() : KeyboardHelper.Up());
		await WindowHelper.WaitForIdle();

		Assert.AreEqual(down ? "Row 5" : "Row 3", FocusedRow());
		Assert.AreEqual(down ? "Row 5" : "Row 3", list.SelectedItem);

		object FocusedRow() => list.ItemFromContainer((DependencyObject)FocusManager.GetFocusedElement(list.XamlRoot!)!);
	}

	[TestMethod]
	[GitHubWorkItem("https://github.com/unoplatform/uno/issues/24714")]
	[PlatformCondition(ConditionMode.Exclude, RuntimeTestPlatforms.WinAppSDK)] // KeyboardHelper raises no keys there.
	public async Task When_Page_Keys_Not_From_An_Item_Then_List_Scrolls()
	{
		Button header = new() { Content = "Header" };
		ListView list = new() { Width = 200, Height = 300, Header = header, ItemsSource = Enumerable.Range(0, 100).Select(i => $"Row {i}").ToList() };
		await UITestHelper.Load(list);
		var scrollViewer = list.FindVisualChildByType<ScrollViewer>()!;
		header.Focus(FocusState.Keyboard);
		await WindowHelper.WaitForIdle();

		await KeyboardHelper.PageDown();
		await WindowHelper.WaitForIdle();
		Assert.AreEqual(scrollViewer.ViewportHeight, scrollViewer.VerticalOffset, 1, "PageDown");

		await KeyboardHelper.PressKeySequence("$d$_pageup#$u$_pageup");
		await WindowHelper.WaitForIdle();
		Assert.AreEqual(0, scrollViewer.VerticalOffset, 1, "PageUp");
	}

	[TestMethod]
	[DataRow(true)]
	[DataRow(false)]
	[PlatformCondition(ConditionMode.Exclude, RuntimeTestPlatforms.WinAppSDK)] // KeyboardHelper raises no keys there.
	public async Task When_Arrow_Past_The_Edge_Item_Then_Scrolls_A_Line(bool down)
	{
		ListView list = new()
		{
			Width = 200,
			Height = 300,
			Header = new Border { Height = 400 },
			Footer = new Border { Height = 400 },
			ItemsSource = Enumerable.Range(0, 20).Select(i => $"Row {i}").ToList(),
		};
		await UITestHelper.Load(list);
		var scrollViewer = list.FindVisualChildByType<ScrollViewer>()!;

		var edge = down ? 19 : 0;
		list.ScrollIntoView(list.Items[edge]);
		await WindowHelper.WaitFor(() => list.ContainerFromIndex(edge) is not null);
		await WindowHelper.WaitForIdle();
		((Control)list.ContainerFromIndex(edge)).Focus(FocusState.Keyboard);
		await WindowHelper.WaitForIdle();
		var before = scrollViewer.VerticalOffset;

		await (down ? KeyboardHelper.Down() : KeyboardHelper.Up());
		await WindowHelper.WaitForIdle();

		if (down)
		{
			Assert.IsGreaterThan(before, scrollViewer.VerticalOffset);
		}
		else
		{
			Assert.IsLessThan(before, scrollViewer.VerticalOffset);
		}

		Assert.IsLessThan(200, Math.Abs(scrollViewer.VerticalOffset - before), "A line, not a page");
	}
}
