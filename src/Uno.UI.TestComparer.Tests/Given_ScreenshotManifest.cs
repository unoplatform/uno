using AwesomeAssertions;
using SkiaSharp;
using Uno.UI.TestComparer.Imaging;
using Uno.UI.TestComparer.Manifest;

namespace Uno.UI.TestComparer.Tests;

[TestClass]
public class Given_ScreenshotManifest
{
	[TestMethod]
	public void When_Built_Then_Keys_Are_File_Names_And_Paths_Are_Relative()
	{
		var root = TestImages.CreateTempDirectory();
		TestImages.Solid(4, 4, 1, 2, 3).Save(root, "UITests-20261209-1/Sample1.png");
		TestImages.Solid(6, 5, 1, 2, 3).Save(root, "UITests-20261209-1/Sample1-dark.png");

		var manifest = ScreenshotManifest.Build(root);

		manifest.Images.Keys.Should().BeEquivalentTo("Sample1.png", "Sample1-dark.png");
		manifest.Images["Sample1-dark.png"].Path.Should().Be("UITests-20261209-1/Sample1-dark.png");
		manifest.Images["Sample1-dark.png"].Width.Should().Be(6);
		manifest.Images["Sample1-dark.png"].Height.Should().Be(5);
	}

	[TestMethod]
	public void When_Same_Pixels_Encoded_Differently_Then_Hash_Is_Equal()
	{
		var root = TestImages.CreateTempDirectory();
		var image = TestImages.Solid(32, 32, 10, 200, 30).With(3, 3, 9, 9, 250, 1, 1);
		File.WriteAllBytes(Path.Join(root, "a.png"), Encode(image, SKPngEncoderFilterFlags.NoFilters, 0));
		File.WriteAllBytes(Path.Join(root, "b.png"), Encode(image, SKPngEncoderFilterFlags.AllFilters, 9));
		File.ReadAllBytes(Path.Join(root, "a.png")).Should().NotEqual(File.ReadAllBytes(Path.Join(root, "b.png")));

		var manifest = ScreenshotManifest.Build(root);

		manifest.Images["a.png"].Hash.Should().Be(manifest.Images["b.png"].Hash);
	}

	[TestMethod]
	public void When_Pixels_Differ_Then_Hash_Differs()
	{
		var root = TestImages.CreateTempDirectory();
		var image = TestImages.Solid(8, 8, 0, 0, 0);
		image.Save(root, "a.png");
		image.With(1, 1, 1, 1, 0, 0, 1).Save(root, "b.png");

		var manifest = ScreenshotManifest.Build(root);

		manifest.Images["a.png"].Hash.Should().NotBe(manifest.Images["b.png"].Hash);
	}

	[TestMethod]
	public void When_Saved_And_Loaded_Then_Round_Trips()
	{
		var root = TestImages.CreateTempDirectory();
		TestImages.Solid(3, 3, 9, 9, 9).Save(root, "x/One.png");
		var manifest = ScreenshotManifest.Build(root);
		var path = Path.Join(root, ScreenshotManifest.FileName);

		manifest.Save(path);
		var loaded = ScreenshotManifest.Load(path);

		loaded.Images.Should().BeEquivalentTo(manifest.Images);
	}

	[TestMethod]
	public void When_Built_Then_Existing_Manifest_And_Non_Png_Files_Are_Ignored()
	{
		var root = TestImages.CreateTempDirectory();
		TestImages.Solid(3, 3, 9, 9, 9).Save(root, "One.png");
		File.WriteAllText(Path.Join(root, "notes.txt"), "hi");
		ScreenshotManifest.Build(root).Save(Path.Join(root, ScreenshotManifest.FileName));

		var manifest = ScreenshotManifest.Build(root);

		manifest.Images.Keys.Should().BeEquivalentTo("One.png");
	}

	[TestMethod]
	public void When_Capture_Listed_As_Unstable_Then_Entry_Is_Flagged()
	{
		var root = TestImages.CreateTempDirectory();
		TestImages.Solid(3, 3, 9, 9, 9).Save(root, "UITests-1/Spinner.png");
		TestImages.Solid(3, 3, 9, 9, 9).Save(root, "UITests-1/Static.png");
		File.WriteAllLines(Path.Join(root, "UITests-1", ScreenshotManifest.UnstableCapturesFileName), ["Spinner.png"]);

		var manifest = ScreenshotManifest.Build(root);

		manifest.Images["Spinner.png"].Unstable.Should().BeTrue();
		manifest.Images["Static.png"].Unstable.Should().BeFalse();
	}

	[TestMethod]
	public void When_Unstable_List_Is_In_Another_Folder_Then_It_Does_Not_Apply()
	{
		var root = TestImages.CreateTempDirectory();
		TestImages.Solid(3, 3, 9, 9, 9).Save(root, "UITests-1/Spinner.png");
		TestImages.Solid(3, 3, 9, 9, 9).Save(root, "UITests-2/Other.png");
		File.WriteAllLines(Path.Join(root, "UITests-2", ScreenshotManifest.UnstableCapturesFileName), ["Spinner.png"]);

		var manifest = ScreenshotManifest.Build(root);

		manifest.Images["Spinner.png"].Unstable.Should().BeFalse();
	}

	[TestMethod]
	public void When_Png_Is_Unreadable_Then_It_Is_Skipped()
	{
		var root = TestImages.CreateTempDirectory();
		TestImages.Solid(3, 3, 9, 9, 9).Save(root, "Good.png");
		File.WriteAllBytes(Path.Join(root, "Broken.png"), []);

		var manifest = ScreenshotManifest.Build(root);

		manifest.Images.Keys.Should().BeEquivalentTo("Good.png");
		manifest.Unreadable.Should().BeEquivalentTo("Broken.png");
	}

	private static byte[] Encode(RgbaImage image, SKPngEncoderFilterFlags filters, int zlibLevel)
	{
		using var bitmap = image.ToBitmap();
		using var pixmap = bitmap.PeekPixels();
		using var data = pixmap.Encode(new SKPngEncoderOptions(filters, zlibLevel))!;
		return data.ToArray();
	}
}
