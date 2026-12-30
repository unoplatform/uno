using Microsoft.UI.Xaml.Controls;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace Uno.UI.Tests.Windows_UI_XAML_Controls.TextBlockTests
{
	// A text height rounded to physical pixels: up for a TextBlock, to the nearest pixel for a TextBox's text (RichEdit).
	// The heights are chosen so that height x scale is exact in binary: a whole physical pixel and exactly half a pixel.
	[UITestClass]
	public class Given_TextBlock_HeightRounding
	{
		[TestMethod]
		// Open Sans 14: 19.0703 DIPs of text.
		[DataRow(19.0703, 1.0, 20, 19)]
		[DataRow(19.0703, 1.25, 24, 24)]
		[DataRow(19.0703, 1.5, 29, 29)]
		[DataRow(19.0703, 1.75, 34, 33)]
		[DataRow(19.0703, 2.0, 39, 38)]
		[DataRow(19.0703, 3.0, 58, 57)]
		// Already a whole physical pixel: nothing to round.
		[DataRow(19.0, 1.0, 19, 19)]
		[DataRow(4.0, 1.25, 5, 5)]
		[DataRow(2.0, 1.5, 3, 3)]
		[DataRow(4.0, 1.75, 7, 7)]
		[DataRow(9.5, 2.0, 19, 19)]
		[DataRow(7.0, 3.0, 21, 21)]
		// Exactly half a pixel: up, and away from zero to the nearest.
		[DataRow(19.5, 1.0, 20, 20)]
		[DataRow(2.0, 1.25, 3, 3)]
		[DataRow(1.0, 1.5, 2, 2)]
		[DataRow(2.0, 1.75, 4, 4)]
		[DataRow(1.25, 2.0, 3, 3)]
		[DataRow(0.5, 3.0, 2, 2)]
		public void When_Text_Height_Is_Rounded(double height, double scale, int upPixels, int nearestPixels)
		{
			var up = TextBlock.RoundTextHeight(height, scale, toNearest: false);
			var nearest = TextBlock.RoundTextHeight(height, scale, toNearest: true);

			Assert.AreEqual(upPixels / scale, up, 1e-9, "Rounded up");
			Assert.AreEqual(nearestPixels / scale, nearest, 1e-9, "Rounded to the nearest pixel");

			// The rounding adjustment a TextBlock draws its text lower by: never negative, always under a physical pixel.
			var adjustment = up - height;
			Assert.IsTrue(adjustment >= 0 && adjustment < 1 / scale, $"Adjustment {adjustment}");
		}
	}
}
