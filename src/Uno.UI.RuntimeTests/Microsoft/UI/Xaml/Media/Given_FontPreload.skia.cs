using System;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.UI.Text;
using Microsoft.UI.Xaml.Documents.TextFormatting;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using SkiaSharp;
using Uno.UI.Composition.Drawing;
using Windows.UI.Text;

#nullable enable

namespace Uno.UI.RuntimeTests.Tests.Windows_UI_Xaml_Media
{
	[TestClass]
	[RunsOnUIThread]
	public class Given_FontPreload
	{
		private const string ManifestFont = "ms-appx:///Assets/Fonts/OpenSans/OpenSans.ttf";

		[TestMethod]
		[PlatformCondition(ConditionMode.Exclude, RuntimeTestPlatforms.SkiaWasm)] // The browser has no installed fonts.
		public async Task When_Installed_Family_Then_True()
		{
			Assert.IsTrue(await Preload(GetInstalledFamily()));
		}

		[TestMethod]
		[PlatformCondition(ConditionMode.Exclude, RuntimeTestPlatforms.SkiaWasm)]
		public async Task When_Installed_Family_Other_Style_Then_True()
		{
			// Whether the family has a black italic face or the style is synthesized, the face is that family's.
			Assert.IsTrue(await Preload(GetInstalledFamily(), FontWeights.Black, FontStyle.Italic));
		}

		[TestMethod]
		public async Task When_Family_Unknown_Then_False()
		{
			Assert.IsFalse(await Preload($"Uno Missing {Guid.NewGuid():N}"));
		}

		[TestMethod]
		public async Task When_Default_Text_Family_Missing_Then_True()
		{
			// The platform's default font stands in for a default family it lacks (Segoe UI outside Windows), by design.
			var original = FeatureConfiguration.Font.DefaultTextFontFamily;
			var family = $"Uno Missing {Guid.NewGuid():N}";
			FeatureConfiguration.Font.DefaultTextFontFamily = family;
			try
			{
				Assert.IsTrue(await Preload(family));
			}
			finally
			{
				FeatureConfiguration.Font.DefaultTextFontFamily = original;
				FontDetailsCache.ClearForTests();
			}
		}

		[TestMethod]
		public async Task When_Family_List_Then_False()
		{
			// Pins today's behavior: text looks the whole string up as one family name, which no font has, so the default
			// font draws it. Once lists are split, a list whose first family is missing and second installed is true.
			var installed = OperatingSystem.IsBrowser() ? "Arial" : GetInstalledFamily();
			Assert.IsFalse(await Preload($"Uno Missing {Guid.NewGuid():N}, {installed}"));
		}

		[TestMethod]
		public async Task When_Uri_File_Missing_Then_False()
		{
			await WithInstalledDefaultFamily(async () =>
				Assert.IsFalse(await Preload($"ms-appx:///Assets/Fonts/uno-missing-{Guid.NewGuid():N}.ttf")));
		}

		[TestMethod]
		public async Task When_Uri_File_Not_A_Font_Then_False()
		{
			await WithInstalledDefaultFamily(async () =>
				Assert.IsFalse(await Preload("ms-appx:///Uno.UI.RuntimeTests/Assets/UnoA4.png")));
		}

		[TestMethod]
		public async Task When_Uri_File_Is_A_Font_Then_True()
		{
			Assert.IsTrue(await Preload("ms-appx:///Uno.UI.RuntimeTests/Assets/Fonts/Roboto-Regular.ttf"));
		}

		[TestMethod]
		public async Task When_Manifest_Has_No_Face_For_The_Style_Then_The_Nearest_Counts()
		{
			// The manifest has no black italic face: its nearest face, of the same family, is the one text uses.
			Assert.IsTrue(await Preload(ManifestFont, FontWeights.Black, FontStyle.Italic));
		}

		[TestMethod]
		public async Task When_Manifest_Faces_All_Load_Then_True()
		{
			Assert.IsTrue(await global::Microsoft.UI.Xaml.FontFamilyHelper.PreloadAllFontsInManifest(new Uri(ManifestFont)));
		}

		[TestMethod]
		public async Task When_Manifest_Face_Missing_Then_False()
		{
			// One face is the Roboto test font, the other a file that doesn't exist.
			await WithInstalledDefaultFamily(async () =>
				Assert.IsFalse(await global::Microsoft.UI.Xaml.FontFamilyHelper.PreloadAllFontsInManifest(
					new Uri("ms-appx:///Uno.UI.RuntimeTests/Assets/Fonts/PreloadMissingFace.ttf"))));
		}

		[TestMethod]
		[DataRow("Segoe UI", false)]
		[DataRow(ManifestFont, true)]
		public void When_Startup_Preloads_Default_Family_Then_Only_A_File_Is_Looked_Up_As_A_Manifest(string family, bool isFile)
		{
			// A family name parses as a relative URI, and building its ".manifest" sibling threw at every start-up.
			Assert.AreEqual(isFile, global::Microsoft.UI.Xaml.FontFamilyHelper.TryGetFontFileUri(family, out _));
		}

		private static Task<bool> Preload(string family)
			=> Preload(family, FontWeights.Normal, FontStyle.Normal);

		private static Task<bool> Preload(string family, FontWeight weight, FontStyle style)
			=> global::Microsoft.UI.Xaml.FontFamilyHelper.PreloadAsync(family, weight, FontStretch.Normal, style);

		// A font that fails to load is replaced by the default text font. On desktop, make that an installed family, as the
		// default Segoe UI is on Windows: the stand-in is then a genuine font, which the preload must not take for the one
		// asked for. The browser has no installed family.
		private static async Task WithInstalledDefaultFamily(Func<Task> test)
		{
			var original = FeatureConfiguration.Font.DefaultTextFontFamily;
			if (!OperatingSystem.IsBrowser())
			{
				FeatureConfiguration.Font.DefaultTextFontFamily = GetInstalledFamily();
			}

			FontDetailsCache.ClearForTests();
			try
			{
				await test();
			}
			finally
			{
				FeatureConfiguration.Font.DefaultTextFontFamily = original;
				FontDetailsCache.ClearForTests();
			}
		}

		// A family the font manager lists, preferring the platform's default; names starting with '.' are hidden system
		// families that can't be looked up by name.
		private static string GetInstalledFamily()
		{
			var installed = SKFontManager.Default.FontFamilies.Where(f => !f.StartsWith('.')).ToList();
			var defaultFamily = FontProvider.Current.GetDefaultFont(FontWeights.Normal, FontStretch.Normal, FontStyle.Normal, 14f).FamilyName;
			if (installed.Contains(defaultFamily))
			{
				return defaultFamily;
			}

			if (installed.Count == 0)
			{
				Assert.Inconclusive("The font manager lists no installed families.");
			}

			return installed[0];
		}
	}
}
