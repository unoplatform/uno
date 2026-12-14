using AwesomeAssertions;
using Uno.UI.TestComparer.Imaging;

namespace Uno.UI.TestComparer.Tests;

[TestClass]
public class Given_PixelMatch
{
	private static readonly PixelMatchOptions Defaults = new();

	[TestMethod]
	public void When_Identical_Then_No_Difference()
	{
		var image = TestImages.Solid(40, 30, 10, 20, 30).With(5, 5, 10, 10, 200, 100, 50);

		var result = PixelMatch.Compare(image, image.Clone(), Defaults);

		result.DifferentPixels.Should().Be(0);
		result.SizeMismatch.Should().BeFalse();
	}

	[TestMethod]
	public void When_Block_Changes_Color_Then_Every_Block_Pixel_Differs()
	{
		var before = TestImages.Solid(50, 50, 255, 255, 255);
		var after = before.With(10, 10, 10, 10, 255, 0, 0);

		var result = PixelMatch.Compare(before, after, Defaults);

		result.DifferentPixels.Should().Be(100);
	}

	[TestMethod]
	public void When_Change_Is_Below_Threshold_Then_It_Is_Ignored()
	{
		var before = TestImages.Solid(20, 20, 128, 128, 128);
		var after = TestImages.Solid(20, 20, 130, 129, 127);

		var result = PixelMatch.Compare(before, after, Defaults);

		result.DifferentPixels.Should().Be(0);
	}

	[TestMethod]
	public void When_Only_AntiAliased_Edge_Changes_Then_It_Is_Not_Counted()
	{
		// Black | gray edge column | white: only the edge's shade differs.
		var baseImage = TestImages.Solid(11, 9, 0, 0, 0).With(6, 0, 5, 9, 255, 255, 255);
		var before = baseImage.With(5, 0, 1, 9, 128, 128, 128);
		var after = baseImage.With(5, 0, 1, 9, 160, 160, 160);

		var result = PixelMatch.Compare(before, after, Defaults);

		result.DifferentPixels.Should().Be(0);
		result.AntiAliasedPixels.Should().Be(9);
	}

	[TestMethod]
	public void When_Size_Differs_Then_Reported_As_Mismatch()
	{
		var result = PixelMatch.Compare(TestImages.Solid(10, 10, 0, 0, 0), TestImages.Solid(10, 12, 0, 0, 0), Defaults);

		result.SizeMismatch.Should().BeTrue();
		result.DifferentPixels.Should().Be(120);
		result.Diff.Should().BeNull();
	}

	[TestMethod]
	public void When_Different_Then_Diff_Image_Highlights_Changed_Pixels()
	{
		var before = TestImages.Solid(8, 8, 255, 255, 255);
		var after = before.With(2, 2, 1, 1, 0, 0, 0);

		var result = PixelMatch.Compare(before, after, Defaults);

		result.Diff.Should().NotBeNull();
		result.Diff!.GetPixel(2, 2).Should().Be((255, 0, 0));
		result.Diff.GetPixel(0, 0).Should().NotBe((255, 0, 0));
	}
}
