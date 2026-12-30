using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using Microsoft.UI;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Private.Infrastructure;
using Uno.UI.RuntimeTests.Helpers;
using Windows.Foundation;
using Color = Windows.UI.Color;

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
	public async Task When_Set_Same_Element_Then_Throws_And_It_Stays_Attached()
	{
		var panel = await LoadTestPanelAsync();
		var button = (FrameworkElement)panel.Children[2];

		Exception error = null;
		try
		{
			panel.Children[2] = button;
		}
		// Uno throws InvalidOperationException, WinUI a COMException (E_NER_INVALID_OPERATION).
		catch (Exception e) when (e is InvalidOperationException or System.Runtime.InteropServices.COMException)
		{
			error = e;
		}
		await TestServices.WindowHelper.WaitForIdle();

		Assert.IsNotNull(error, "WinUI throws: the element is already a child.");
		Assert.AreEqual(unchecked((int)0x800F1000), error.HResult);
		Assert.AreSame(button, panel.Children[2]);
		Assert.AreSame(panel, VisualTreeHelper.GetParent(button));
		Assert.IsTrue(button.IsLoaded);
	}

	[TestMethod]
	[RunsOnUIThread]
	public async Task When_Set_Element_From_Other_Index_Then_Throws()
	{
		var panel = await LoadTestPanelAsync();
		var children = panel.Children.ToArray();

		var threw = false;
		try
		{
			panel.Children[0] = panel.Children[2];
		}
		// Uno throws InvalidOperationException, WinUI a COMException (E_NER_INVALID_OPERATION).
		catch (Exception e) when (e is InvalidOperationException or System.Runtime.InteropServices.COMException)
		{
			threw = true;
		}
		await TestServices.WindowHelper.WaitForIdle();

		Assert.IsTrue(threw, "WinUI throws: the element is already a child.");
		CollectionAssert.AreEqual(children, panel.Children.ToArray());
		Assert.IsTrue(children.All(c => VisualTreeHelper.GetParent(c) == panel));
	}

	[TestMethod]
	[RunsOnUIThread]
	[DataRow(10, 10)]
	[DataRow(2, 5)]
	[DataRow(5, 2)]
	[PlatformCondition(ConditionMode.Exclude, RuntimeTestPlatforms.WinAppSDK)]
	public async Task When_Move_To_Invalid(int from, int to)
	{
		var panel = await LoadTestPanelAsync();

		var act = () => panel.Children.Move((uint)from, (uint)to);
		act.Should().Throw<ArgumentOutOfRangeException>();
	}

	// Red covers 0-40 and green 20-60, so the element on top owns the 20-40 overlap.
	[TestMethod]
	[RunsOnUIThread]
	[GitHubWorkItem("https://github.com/unoplatform/uno/issues/26952")]
	[DataRow(1, 0, null, null)]
	[DataRow(0, 1, null, null)]
	[DataRow(1, 0, 1, 1)]
	[DataRow(0, 1, 1, 1)]
	[DataRow(1, 0, 0, 1)]
	[DataRow(1, 0, 1, 0)]
	public async Task When_Move_Then_Drawn_And_HitTested_In_New_Order(int from, int to, int? redZIndex, int? greenZIndex)
	{
		var red = CreateStrip(Colors.Red, 0);
		var green = CreateStrip(Colors.Green, 20);
		if (redZIndex is { } redZ)
		{
			Canvas.SetZIndex(red, redZ);
		}
		if (greenZIndex is { } greenZ)
		{
			Canvas.SetZIndex(green, greenZ);
		}
		var grid = new Grid
		{
			Width = 100,
			Height = 20,
			Background = new SolidColorBrush(Colors.White),
		};
		grid.Children.Add(red);
		grid.Children.Add(green);
		await UITestHelper.Load(grid);

		// [red, green] becomes [green, red] in both directions.
		grid.Children.Move((uint)from, (uint)to);
		await UITestHelper.WaitForIdle();

		Assert.AreSame(green, grid.Children[0]);
		var expectedTop = (greenZIndex ?? 0) > (redZIndex ?? 0) ? green : red;
		var expectedColor = expectedTop == red ? Colors.Red : Colors.Green;

		var screenshot = await UITestHelper.ScreenShot(grid);
		ImageAssert.HasColorAt(screenshot, 30, 10, expectedColor, tolerance: 10);
		ImageAssert.HasColorAt(screenshot, 10, 10, Colors.Red, tolerance: 10);
		ImageAssert.HasColorAt(screenshot, 50, 10, Colors.Green, tolerance: 10);

		var overlap = grid.TransformToVisual(null).TransformPoint(new Point(30, 10));
#if HAS_UNO
		// Uno's FindElementsInHostCoordinates lists elements in tree order, not top-most first: ask the pointer's hit-test.
		var hit = VisualTreeHelper.HitTest(overlap, grid.XamlRoot?.VisualTree.RootElement).element;
#else
		var hit = VisualTreeHelper.FindElementsInHostCoordinates(overlap, grid).OfType<Border>().First();
#endif
		Assert.AreSame(expectedTop, hit);
	}

	[TestMethod]
	[RunsOnUIThread]
	[GitHubWorkItem("https://github.com/unoplatform/uno/issues/27158")]
	[PlatformCondition(ConditionMode.Exclude, RuntimeTestPlatforms.WinAppSDK)]
	[DataRow(0, 4)]
	[DataRow(4, 0)]
	[DataRow(1, 3)]
	[DataRow(3, 1)]
	[DataRow(2, 2)]
	public async Task When_Move_Visual_Children_Follow(int from, int to)
	{
#if __SKIA__
		var panel = await LoadTestPanelAsync();

		panel.Children.Move((uint)from, (uint)to);

		var expected = panel.Children.Select(c => c.Visual).ToArray();
		var actual = panel.Visual.Children.Where(v => expected.Contains(v)).ToArray();
		CollectionAssert.AreEqual(expected, actual);
#endif
	}

	private static Border CreateStrip(Color color, double left) => new()
	{
		Width = 40,
		Height = 20,
		HorizontalAlignment = HorizontalAlignment.Left,
		Margin = new Thickness(left, 0, 0, 0),
		Background = new SolidColorBrush(color),
	};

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
