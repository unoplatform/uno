using System;
using System.IO;
using System.Text;
using System.Text.Json;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Uno.UI.Xaml.Media;
using Windows.UI.Text;

namespace Uno.UI.Tests.Windows_UI_Xaml_Media;

[UITestClass]
public class Given_FontManifestParsing
{
	private static FontManifest Parse(string json, bool bom = false)
	{
		var bytes = Encoding.UTF8.GetBytes(json);
		if (bom)
		{
			bytes = [0xEF, 0xBB, 0xBF, .. bytes];
		}

		return FontManifestHelpers.DeserializeManifest(new MemoryStream(bytes));
	}

	[TestMethod]
	public void When_Manifest_Has_Fonts()
	{
		var manifest = Parse("""
			{
			  "fonts": [
			    {
			      "font_style": "Normal",
			      "font_weight": 300,
			      "font_stretch": "Condensed",
			      "family_name": "ms-appx:///Fonts/Light.ttf"
			    },
			    {
			      "font_style": "Italic",
			      "font_weight": 700,
			      "font_stretch": "Normal",
			      "family_name": "ms-appx:///Fonts/BoldItalic.ttf"
			    }
			  ]
			}
			""");

		Assert.HasCount(2, manifest.Fonts);
		Assert.AreEqual(FontStyle.Normal, manifest.Fonts[0].FontStyle);
		Assert.AreEqual((ushort)300, manifest.Fonts[0].FontWeight);
		Assert.AreEqual(FontStretch.Condensed, manifest.Fonts[0].FontStretch);
		Assert.AreEqual("ms-appx:///Fonts/Light.ttf", manifest.Fonts[0].FamilyName);
		Assert.AreEqual(FontStyle.Italic, manifest.Fonts[1].FontStyle);
		Assert.AreEqual((ushort)700, manifest.Fonts[1].FontWeight);
		Assert.AreEqual(FontStretch.Normal, manifest.Fonts[1].FontStretch);
		Assert.AreEqual("ms-appx:///Fonts/BoldItalic.ttf", manifest.Fonts[1].FamilyName);
	}

	[TestMethod]
	public void When_Manifest_Has_Bom_Comments_And_Trailing_Commas()
	{
		var manifest = Parse("""
			{
			  // the only face
			  "fonts": [
			    {
			      "font_style": "Oblique",
			      "font_weight": 400, /* regular */
			      "font_stretch": "SemiExpanded",
			      "family_name": "ms-appx:///Fonts/Regular.ttf",
			    },
			  ],
			}
			""", bom: true);

		Assert.HasCount(1, manifest.Fonts);
		Assert.AreEqual(FontStyle.Oblique, manifest.Fonts[0].FontStyle);
		Assert.AreEqual(FontStretch.SemiExpanded, manifest.Fonts[0].FontStretch);
		Assert.AreEqual("ms-appx:///Fonts/Regular.ttf", manifest.Fonts[0].FamilyName);
	}

	[TestMethod]
	public void When_Enums_Are_Numbers_Or_Lowercase()
	{
		var manifest = Parse("""
			{ "fonts": [ { "font_style": 2, "font_weight": 400, "font_stretch": "ultraExpanded", "family_name": "a.ttf" } ] }
			""");

		Assert.AreEqual(FontStyle.Italic, manifest.Fonts[0].FontStyle);
		Assert.AreEqual(FontStretch.UltraExpanded, manifest.Fonts[0].FontStretch);
	}

	[TestMethod]
	public void When_Manifest_Has_Unknown_Properties()
	{
		var manifest = Parse("""
			{
			  "version": { "major": 1, "tags": [ "a", { "b": [] } ] },
			  "fonts": [ { "comment": [ 1, 2 ], "font_weight": 500, "family_name": "a.ttf", "extra": { "x": null } } ],
			  "trailer": "x"
			}
			""");

		Assert.HasCount(1, manifest.Fonts);
		Assert.AreEqual((ushort)500, manifest.Fonts[0].FontWeight);
		Assert.AreEqual("a.ttf", manifest.Fonts[0].FamilyName);
		Assert.AreEqual(FontStyle.Normal, manifest.Fonts[0].FontStyle);
		Assert.AreEqual(default(FontStretch), manifest.Fonts[0].FontStretch);
	}

	[TestMethod]
	public void When_Fonts_Are_Missing_Or_Null()
	{
		Assert.IsNull(Parse("""{ "name": "x" }""").Fonts);
		Assert.IsNull(Parse("""{ "fonts": null }""").Fonts);
		Assert.IsEmpty(Parse("""{ "fonts": [] }""").Fonts);
	}

	[TestMethod]
	public void When_Manifest_Is_Not_An_Object()
	{
		Assert.IsNull(Parse("[]"));
		Assert.IsNull(Parse("42"));
	}

	[TestMethod]
	public void When_Manifest_Is_Malformed()
	{
		Assert.Throws<JsonException>(() => Parse(""));
		Assert.Throws<JsonException>(() => Parse("""{ "fonts": [ { "font_weight": 400, """));
		Assert.ThrowsExactly<InvalidOperationException>(() => Parse("""{ "fonts": [ { "font_weight": "bold" } ] }"""));
		Assert.ThrowsExactly<ArgumentException>(() => Parse("""{ "fonts": [ { "font_style": "Slanted" } ] }"""));
	}
}
