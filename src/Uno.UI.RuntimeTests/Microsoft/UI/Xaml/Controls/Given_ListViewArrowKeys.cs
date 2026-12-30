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
}
