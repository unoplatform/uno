using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using Microsoft.UI;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Private.Infrastructure;
using Uno.UI.RuntimeTests.Helpers;
using Windows.Foundation;

namespace Uno.UI.RuntimeTests.Tests.Windows_UI_Xaml_Controls;

[TestClass]
public class Given_UIElementCollection
{
	[TestMethod]
	[RunsOnUIThread]
	[DataRow(2, 0)]
	[DataRow(2, 2)]
	[DataRow(2, 3)]
	[DataRow(2, 4)]
	public async Task When_Move_To_Valid(int from, int to)
	{
		var panel = await LoadTestPanelAsync();

		panel.Children.Move((uint)from, (uint)to);

		Assert.HasCount(5, panel.Children);
		for (var i = 0; i < panel.Children.Count; i++)
		{
			if (i == to)
			{
				Assert.IsInstanceOfType(panel.Children[i], typeof(Button));
			}
			else
			{
				Assert.IsInstanceOfType(panel.Children[i], typeof(TextBlock));
			}
		}
	}

	[TestMethod]
	[RunsOnUIThread]
	[DataRow(10, 10)]
	[DataRow(2, 5)]
	[DataRow(5, 2)]
	[PlatformCondition(ConditionMode.Exclude, RuntimeTestPlatforms.NativeWinUI)]
	public async Task When_Move_To_Invalid(int from, int to)
	{
		var panel = await LoadTestPanelAsync();

		var act = () => panel.Children.Move((uint)from, (uint)to);
		act.Should().Throw<ArgumentOutOfRangeException>();
	}

	[TestMethod]
	[RunsOnUIThread]
	[DataRow(0, 2)]
	[DataRow(2, 0)]
	[DataRow(1, 2)]
	[DataRow(2, 1)]
	public async Task When_Move_Draws_In_New_Order(int from, int to)
	{
		// Three overlapping squares: the last child is drawn on top.
		var grid = new Grid { Width = 50, Height = 50 };
		grid.Children.Add(new Border { Background = new SolidColorBrush(Colors.Red) });
		grid.Children.Add(new Border { Background = new SolidColorBrush(Colors.Green) });
		grid.Children.Add(new Border { Background = new SolidColorBrush(Colors.Blue) });

		TestServices.WindowHelper.WindowContent = grid;
		await TestServices.WindowHelper.WaitForLoaded(grid);

		grid.Children.Move((uint)from, (uint)to);
		await TestServices.WindowHelper.WaitForIdle();

		var expected = ((SolidColorBrush)((Border)grid.Children[^1]).Background).Color;
		var screenshot = await UITestHelper.ScreenShot(grid);
		ImageAssert.HasColorAt(screenshot, new Point(25, 25), expected, tolerance: 5);
	}

#if __SKIA__
	[TestMethod]
	[RunsOnUIThread]
	[DataRow(0, 4)]
	[DataRow(4, 0)]
	[DataRow(1, 3)]
	[DataRow(3, 1)]
	[DataRow(2, 2)]
	public async Task When_Move_Visual_Children_Follow(int from, int to)
	{
		var panel = await LoadTestPanelAsync();

		panel.Children.Move((uint)from, (uint)to);

		var expected = panel.Children.Select(c => c.Visual).ToArray();
		var actual = panel.Visual.Children.Where(v => expected.Contains(v)).ToArray();
		CollectionAssert.AreEqual(expected, actual);
	}
#endif

	private async Task<StackPanel> LoadTestPanelAsync()
	{
		var panel = new StackPanel();
		panel.Children.Add(new TextBlock() { Text = "0" });
		panel.Children.Add(new TextBlock() { Text = "1" });
		panel.Children.Add(new Button() { Content = "2" });
		panel.Children.Add(new TextBlock() { Text = "3" });
		panel.Children.Add(new TextBlock() { Text = "4" });

		TestServices.WindowHelper.WindowContent = panel;
		await TestServices.WindowHelper.WaitForLoaded(panel);

		return panel;
	}
}
