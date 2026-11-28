#nullable enable

using System;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Uno.UI.RuntimeTests.Helpers;
using Windows.Foundation;
using static Private.Infrastructure.TestServices;

namespace Uno.UI.RuntimeTests.Tests.Windows_UI_Xaml_Controls;

// Unwrapped text measured without a width limit (a horizontal StackPanel, an Auto grid column, a horizontally scrolling
// viewer) asks for its natural size whatever width it was laid out at before: as the text grows and shrinks, its desired
// size is a fresh TextBlock's of the same text.
[TestClass]
[RunsOnUIThread]
public class Given_TextBlock_UnwrappedMeasure
{
	[TestMethod]
	[DataRow("stack panel", "center")]
	[DataRow("stack panel", "right")]
	[DataRow("stack panel", "rtl")]
	[DataRow("auto column", "center")]
	[DataRow("auto column", "right")]
	[DataRow("auto column", "rtl")]
	[DataRow("scroll viewer", "center")]
	[DataRow("scroll viewer", "right")]
	[DataRow("scroll viewer", "rtl")]
	public async Task When_Unwrapped_Text_Grows_And_Shrinks_Then_Desired_Size_Is_Its_Natural_Size(string host, string placement)
	{
		var block = Configure(new TextBlock(), placement);
		FrameworkElement container = host switch
		{
			"stack panel" => new StackPanel { Orientation = Orientation.Horizontal, Width = 300, Children = { block } },
			"auto column" => AutoColumn(block),
			_ => new ScrollViewer { Width = 300, HorizontalScrollBarVisibility = ScrollBarVisibility.Auto, HorizontalScrollMode = ScrollMode.Enabled, Content = block },
		};

		// A fresh TextBlock of the same text, measured without limits in a Canvas: the natural size.
		var reference = new Canvas();
		WindowHelper.WindowContent = new StackPanel { Children = { container, reference } };
		try
		{
			await WindowHelper.WaitForLoaded(container);
			foreach (var words in new[] { 1, 6, 30, 60, 30, 6, 1 })
			{
				var text = string.Join(" ", Enumerable.Repeat("word", words)) + "\rlast line";
				block.Text = text;
				var fresh = Configure(new TextBlock { Text = text }, placement);
				reference.Children.Clear();
				reference.Children.Add(fresh);
				// WinUI lays out on its next frame, which an idle callback can precede: wait for the layout pass that measures
				// the reference, the same pass that measures the block.
				await WindowHelper.WaitFor(() => fresh.DesiredSize.Width > 0);

				Assert.AreEqual(fresh.DesiredSize, block.DesiredSize, $"{words} words: the desired size of the text, after it was laid out at {block.ActualWidth}");
			}
		}
		finally
		{
			WindowHelper.WindowContent = null;
		}
	}

	private static TextBlock Configure(TextBlock block, string placement)
	{
		block.TextWrapping = TextWrapping.NoWrap;
		block.TextAlignment = placement switch { "center" => TextAlignment.Center, "right" => TextAlignment.Right, _ => TextAlignment.Left };
		block.FlowDirection = placement == "rtl" ? FlowDirection.RightToLeft : FlowDirection.LeftToRight;
		return block;
	}

	private static Grid AutoColumn(TextBlock block)
	{
		var grid = new Grid { Width = 300, ColumnDefinitions = { new ColumnDefinition { Width = GridLength.Auto }, new ColumnDefinition() } };
		grid.Children.Add(block);
		return grid;
	}
}
