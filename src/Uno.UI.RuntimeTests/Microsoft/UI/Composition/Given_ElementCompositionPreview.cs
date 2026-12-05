using System.Numerics;
using System.Threading.Tasks;
using Microsoft.UI;
using Microsoft.UI.Composition;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Hosting;
using Microsoft.UI.Xaml.Media;
using Uno.UI.RuntimeTests.Helpers;

namespace Uno.UI.RuntimeTests.Tests.Windows_UI_Composition;

[TestClass]
[RunsOnUIThread]
public class Given_ElementCompositionPreview
{
	public enum ChildChange
	{
		AddedBefore,
		AddedAfter,
		ZIndexSet,
		ZIndexMax,
		RemovedAndAddedAgain,
		MovedToEnd,
	}

	// The child visual covers the left half, the red element all of it: the child visual stays on top.
	[TestMethod]
	[GitHubWorkItem("https://github.com/unoplatform/uno/issues/26951")]
	[GitHubWorkItem("https://github.com/unoplatform/uno/issues/26952")]
	[DataRow(ChildChange.AddedBefore)]
	[DataRow(ChildChange.AddedAfter)]
	[DataRow(ChildChange.ZIndexSet)]
	[DataRow(ChildChange.ZIndexMax)]
	[DataRow(ChildChange.RemovedAndAddedAgain)]
	[DataRow(ChildChange.MovedToEnd)]
	public async Task When_Children_Change_Then_Child_Visual_Drawn_Last(ChildChange change)
	{
		var grid = new Grid
		{
			Width = 100,
			Height = 20,
			Background = new SolidColorBrush(Colors.White),
		};
		var red = new Border { Background = new SolidColorBrush(Colors.Red) };
		await UITestHelper.Load(grid);

		var compositor = ElementCompositionPreview.GetElementVisual(grid).Compositor;
		var blue = compositor.CreateSpriteVisual();
		blue.Brush = compositor.CreateColorBrush(Colors.Blue);
		blue.Size = new Vector2(50, 20);

		switch (change)
		{
			case ChildChange.AddedBefore:
				grid.Children.Add(red);
				ElementCompositionPreview.SetElementChildVisual(grid, blue);
				break;
			case ChildChange.AddedAfter:
				ElementCompositionPreview.SetElementChildVisual(grid, blue);
				grid.Children.Add(red);
				break;
			case ChildChange.ZIndexSet:
				Canvas.SetZIndex(red, 5);
				grid.Children.Add(red);
				ElementCompositionPreview.SetElementChildVisual(grid, blue);
				break;
			case ChildChange.ZIndexMax:
				// The largest value WinUI accepts.
				ElementCompositionPreview.SetElementChildVisual(grid, blue);
				Canvas.SetZIndex(red, 1_000_000);
				grid.Children.Add(red);
				break;
			case ChildChange.RemovedAndAddedAgain:
				grid.Children.Add(red);
				ElementCompositionPreview.SetElementChildVisual(grid, blue);
				grid.Children.Remove(red);
				grid.Children.Add(red);
				break;
			case ChildChange.MovedToEnd:
				grid.Children.Add(red);
				grid.Children.Add(new Border());
				ElementCompositionPreview.SetElementChildVisual(grid, blue);
				grid.Children.Move(0, 1);
				break;
		}

		await UITestHelper.WaitForIdle();
		var screenshot = await UITestHelper.ScreenShot(grid);

		ImageAssert.HasColorAt(screenshot, 25, 10, Colors.Blue, tolerance: 10);
		ImageAssert.HasColorAt(screenshot, 75, 10, Colors.Red, tolerance: 10);
	}

	// Uno doesn't reject a value WinUI does: it still draws under the child visual.
	[TestMethod]
	[GitHubWorkItem("https://github.com/unoplatform/uno/issues/26951")]
	[PlatformCondition(ConditionMode.Exclude, RuntimeTestPlatforms.NativeWinUI)] // WinUI rejects a Canvas.ZIndex above 1,000,000.
	public async Task When_Child_ZIndex_Above_WinUI_Max_Then_Child_Visual_Drawn_Last()
	{
		var grid = new Grid
		{
			Width = 100,
			Height = 20,
			Background = new SolidColorBrush(Colors.White),
		};
		var red = new Border { Background = new SolidColorBrush(Colors.Red) };
		await UITestHelper.Load(grid);

		var compositor = ElementCompositionPreview.GetElementVisual(grid).Compositor;
		var blue = compositor.CreateSpriteVisual();
		blue.Brush = compositor.CreateColorBrush(Colors.Blue);
		blue.Size = new Vector2(50, 20);

		ElementCompositionPreview.SetElementChildVisual(grid, blue);
		Canvas.SetZIndex(red, int.MaxValue);
		grid.Children.Add(red);

		await UITestHelper.WaitForIdle();
		var screenshot = await UITestHelper.ScreenShot(grid);

		ImageAssert.HasColorAt(screenshot, 25, 10, Colors.Blue, tolerance: 10);
		ImageAssert.HasColorAt(screenshot, 75, 10, Colors.Red, tolerance: 10);
	}
}
