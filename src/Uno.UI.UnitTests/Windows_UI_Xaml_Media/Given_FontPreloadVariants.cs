using Microsoft.UI.Text;
using Microsoft.UI.Xaml;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Uno.UI;
using Uno.UI.Xaml.Media;
using Windows.UI.Text;

namespace Uno.UI.Tests.Windows_UI_Xaml_Media;

[UITestClass]
public class Given_FontPreloadVariants
{
	private const FontPreloadVariants Default =
		FontPreloadVariants.Normal | FontPreloadVariants.SemiBold | FontPreloadVariants.Bold;

	private static FontInfo Font(ushort weight, FontStretch stretch = FontStretch.Normal, FontStyle style = FontStyle.Normal)
		=> new() { FamilyName = "ms-appx:///test.ttf", FontWeight = weight, FontStretch = stretch, FontStyle = style };

	[TestMethod]
	[GitHubWorkItem("https://github.com/unoplatform/uno/issues/24079")]
	public void When_Default_Then_Upright_Regular_Semibold_Bold_Selected()
	{
		Assert.IsTrue(FontFamilyHelper.IsVariantSelected(Font(FontWeights.Normal.Weight), Default));
		Assert.IsTrue(FontFamilyHelper.IsVariantSelected(Font(FontWeights.SemiBold.Weight), Default));
		Assert.IsTrue(FontFamilyHelper.IsVariantSelected(Font(FontWeights.Bold.Weight), Default));
	}

	[TestMethod]
	public void When_Default_Then_Other_Weights_Excluded()
	{
		Assert.IsFalse(FontFamilyHelper.IsVariantSelected(Font(FontWeights.Thin.Weight), Default));
		Assert.IsFalse(FontFamilyHelper.IsVariantSelected(Font(FontWeights.Light.Weight), Default));
		Assert.IsFalse(FontFamilyHelper.IsVariantSelected(Font(FontWeights.Medium.Weight), Default));
		Assert.IsFalse(FontFamilyHelper.IsVariantSelected(Font(FontWeights.ExtraBold.Weight), Default));
		Assert.IsFalse(FontFamilyHelper.IsVariantSelected(Font(FontWeights.Black.Weight), Default));
	}

	[TestMethod]
	[DataRow(FontStyle.Italic)]
	[DataRow(FontStyle.Oblique)]
	public void When_Italic_Not_Requested_Then_Slanted_Styles_Excluded(FontStyle style)
	{
		var slantedRegular = Font(FontWeights.Normal.Weight, style: style);

		Assert.IsFalse(FontFamilyHelper.IsVariantSelected(slantedRegular, Default));
		Assert.IsTrue(FontFamilyHelper.IsVariantSelected(slantedRegular, Default | FontPreloadVariants.Italic));
	}

	[TestMethod]
	public void When_Condensed_Not_Requested_Then_Condensed_Excluded()
	{
		var condensedRegular = Font(FontWeights.Normal.Weight, stretch: FontStretch.Condensed);

		Assert.IsFalse(FontFamilyHelper.IsVariantSelected(condensedRegular, Default));
		Assert.IsTrue(FontFamilyHelper.IsVariantSelected(condensedRegular, Default | FontPreloadVariants.Condensed));
	}

	[TestMethod]
	public void When_Condensed_Requested_Then_Weight_Still_Filtered()
	{
		var condensedLight = Font(FontWeights.Light.Weight, stretch: FontStretch.Condensed);

		Assert.IsFalse(FontFamilyHelper.IsVariantSelected(condensedLight, Default | FontPreloadVariants.Condensed));
	}

	[TestMethod]
	public void When_None_Then_Nothing_Selected()
		=> Assert.IsFalse(FontFamilyHelper.IsVariantSelected(Font(FontWeights.Normal.Weight), FontPreloadVariants.None));

	[TestMethod]
	public void When_All_Then_Every_Variant_Selected()
	{
		var variants = FontPreloadVariants.All;

		Assert.IsTrue(FontFamilyHelper.IsVariantSelected(Font(FontWeights.Thin.Weight), variants));
		Assert.IsTrue(FontFamilyHelper.IsVariantSelected(Font(FontWeights.Black.Weight, FontStretch.Condensed, FontStyle.Italic), variants));
	}

	[TestMethod]
	public void When_Weight_Is_Between_Named_Values_Then_Rounded_Up()
	{
		// OpenType allows arbitrary weights; 350 sits between Light (300) and Normal (400).
		Assert.IsTrue(FontFamilyHelper.IsVariantSelected(Font(350), Default));
		Assert.IsFalse(FontFamilyHelper.IsVariantSelected(Font(350), FontPreloadVariants.Light));
	}

	[TestMethod]
	public void When_Stretch_Is_Undefined_Then_Treated_As_Normal_Width()
	{
		// A manifest omitting font_stretch deserializes to Undefined, which describes a normal-width face.
		Assert.IsTrue(FontFamilyHelper.IsVariantSelected(Font(FontWeights.Normal.Weight, FontStretch.Undefined), Default));
	}

	[TestMethod]
	public void When_All_Then_Manifest_Is_Not_Filtered()
	{
		var fonts = new[] { Font(FontWeights.Thin.Weight, FontStretch.Condensed, FontStyle.Italic) };

		Assert.AreSame(fonts, FontFamilyHelper.SelectVariants(fonts, FontPreloadVariants.All));
	}

	[TestMethod]
	public void When_Some_Variants_Match_Then_Only_Those_Are_Selected()
	{
		var regular = Font(FontWeights.Normal.Weight);
		var fonts = new[] { regular, Font(FontWeights.Thin.Weight), Font(FontWeights.Normal.Weight, style: FontStyle.Italic) };

		var selected = FontFamilyHelper.SelectVariants(fonts, Default);

		Assert.AreEqual(1, selected.Count);
		Assert.AreSame(regular, selected[0]);
	}

	[TestMethod]
	public void When_No_Variant_Matches_Then_Whole_Manifest_Is_Selected()
	{
		var fonts = new[] { Font(FontWeights.Thin.Weight), Font(FontWeights.Light.Weight) };

		// A family with no upright regular/semi-bold/bold face must not be left with nothing preloaded.
		Assert.AreSame(fonts, FontFamilyHelper.SelectVariants(fonts, Default));
	}

	[TestMethod]
	public void When_No_Weight_Requested_Then_Nothing_Is_Selected()
	{
		var fonts = new[] { Font(FontWeights.Normal.Weight), Font(FontWeights.Bold.Weight, style: FontStyle.Italic) };

		// Italic and Condensed only widen a weight selection; on their own they must preload nothing
		// rather than match no face and fall back to the whole manifest.
		Assert.IsFalse(FontFamilyHelper.SelectsAnyFace(FontPreloadVariants.Italic | FontPreloadVariants.Condensed));
		Assert.AreEqual(0, FontFamilyHelper.SelectVariants(fonts, FontPreloadVariants.Italic | FontPreloadVariants.Condensed).Count);
		Assert.AreEqual(0, FontFamilyHelper.SelectVariants(fonts, FontPreloadVariants.None).Count);
	}
}
