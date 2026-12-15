using System;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Markup;
using Uno.UI.RuntimeTests.Helpers;
using static Private.Infrastructure.TestServices;

namespace Uno.UI.RuntimeTests.Tests.Windows_UI_Xaml_Controls;

[TestClass]
[RunsOnUIThread]
public class Given_WrapGrid
{
	[TestMethod]
	// The panel scrolls across its stacking orientation, so the default (Vertical) has horizontal snap points.
	[DataRow(Orientation.Vertical, true, false)]
	[DataRow(Orientation.Horizontal, false, true)]
	public void When_Orientation_Then_Snap_Points_Regular_In_Scroll_Direction(Orientation orientation, bool horizontal, bool vertical)
	{
		WrapGrid sut = new() { Orientation = orientation };

		Assert.AreEqual(horizontal, sut.AreHorizontalSnapPointsRegular);
		Assert.AreEqual(vertical, sut.AreVerticalSnapPointsRegular);
	}

	[TestMethod]
	[DataRow(Orientation.Horizontal)]
	[DataRow(Orientation.Vertical)]
	public void When_No_Realized_Items_Then_No_Regular_Snap_Points(Orientation requested)
	{
		WrapGrid sut = new() { Margin = new Thickness(10) };

		foreach (var alignment in new[] { SnapPointsAlignment.Near, SnapPointsAlignment.Center, SnapPointsAlignment.Far })
		{
			var interval = sut.GetRegularSnapPoints(requested, alignment, out var offset);

			Assert.AreEqual(0f, interval);
			Assert.AreEqual(0f, offset);
		}
	}

	[TestMethod]
	[DataRow(Orientation.Vertical)]
	[DataRow(Orientation.Horizontal)]
	public async Task When_GridView_ItemsPanel_In_ScrollViewer_Then_Layout_Does_Not_Throw(Orientation orientation)
	{
		GridView gridView = new()
		{
			ItemsSource = Enumerable.Range(0, 5).ToArray(),
			ItemsPanel = (ItemsPanelTemplate)XamlReader.Load(
				$"""
				<ItemsPanelTemplate xmlns='http://schemas.microsoft.com/winfx/2006/xaml/presentation'>
				    <WrapGrid Orientation='{orientation}' />
				</ItemsPanelTemplate>
				"""),
		};
		ScrollViewer scrollViewer = new() { Width = 200, Height = 200, Content = gridView };

		try
		{
			await UITestHelper.Load(scrollViewer, x => x.IsLoaded);

			// Throws here rather than on the layout tick, where it would take the process down.
			gridView.InvalidateMeasure();
			gridView.UpdateLayout();
			await WindowHelper.WaitForIdle();

			Assert.IsInstanceOfType(gridView.ItemsPanelRoot, typeof(WrapGrid));
		}
		finally
		{
			WindowHelper.WindowContent = null;
		}
	}
}
