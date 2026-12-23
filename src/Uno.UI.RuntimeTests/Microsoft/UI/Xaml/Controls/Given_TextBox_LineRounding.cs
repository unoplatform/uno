using System;
using System.Threading.Tasks;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Uno.UI.RuntimeTests.Helpers;
using static Private.Infrastructure.TestServices;

#nullable enable

namespace Uno.UI.RuntimeTests.Tests.Windows_UI_Xaml_Controls
{
	// WinUI's TextBox is RichEdit, which rounds the text's height to the nearest physical pixel, where a TextBlock rounds
	// it up. The expectation comes from the same text in a TextBlock laid out without rounding. Open Sans has no line gap,
	// so its TextBlock and TextBox lines are the same height before rounding.
	[TestClass]
	[RunsOnUIThread]
	public class Given_TextBox_LineRounding
	{
		private const string OpenSans = "ms-appx:///Assets/Fonts/OpenSans/OpenSans-Regular.ttf#Open Sans";

		[TestMethod]
		[RequiresScaling(1f)]
		[DataRow(12.0, 1)]
		[DataRow(14.0, 1)]
		[DataRow(15.0, 1)]
		[DataRow(16.0, 1)]
		[DataRow(20.0, 1)]
		[DataRow(14.0, 3)]
		[DataRow(10.0, 3)]
		public async Task When_TextBox_Text_Height_Is_Rounded(double fontSize, int lines)
		{
			var text = string.Join("\r", System.Linq.Enumerable.Repeat("Ag", lines));
			var reference = new TextBlock { Text = text.Replace('\r', '\n'), FontFamily = new FontFamily(OpenSans), FontSize = fontSize, UseLayoutRounding = false };
			var textBox = new TextBox
			{
				AcceptsReturn = lines > 1,
				FontFamily = new FontFamily(OpenSans),
				FontSize = fontSize,
				MinHeight = 0,
				Padding = new Thickness(0),
				BorderThickness = new Thickness(0),
				Width = 200,
			};
			textBox.Text = text;

			var panel = new StackPanel { HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top };
			panel.Children.Add(reference);
			panel.Children.Add(textBox);
			WindowHelper.WindowContent = panel;
			await WindowHelper.WaitForLoaded(panel);
			await WindowHelper.WaitForIdle();

			var scale = WindowHelper.XamlRoot.RasterizationScale;
			var expected = Math.Round(reference.DesiredSize.Height * scale, MidpointRounding.AwayFromZero) / scale;
			Assert.AreEqual(expected, textBox.ActualHeight, 0.01, $"TextBox height for a {reference.DesiredSize.Height:0.###} high text");
		}
	}
}
