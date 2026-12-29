#nullable enable

using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.UI.Text;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Documents;
using Microsoft.UI.Xaml.Media;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Windows.Foundation;
using Windows.Storage;
using Windows.UI.Text;
using static Private.Infrastructure.TestServices;

namespace Uno.UI.RuntimeTests.Tests.Windows_UI_Xaml_Media;

// WinUI draws each character of a FontFamily list with the first listed family that has it (CCompositeFontFamily::CreateNew).
// Roboto has Latin but no Arabic, Noto Sans Arabic has Arabic but no Latin letters, Cascadia Code has both.
[TestClass]
[RunsOnUIThread]
public class Given_FontFamily_List
{
	private const string Roboto = "ms-appx:///Uno.UI.RuntimeTests/Assets/Fonts/Roboto-Regular.ttf#Roboto";
	private const string NotoArabic = "ms-appx:///Assets/Fonts/NotoSansArabic-Regular.ttf#Noto Sans Arabic";
	private const string OpenSans = "ms-appx:///Assets/Fonts/OpenSans/OpenSans.ttf#Open Sans";
	private const string Cascadia = "ms-appx:///Assets/Fonts/CascadiaCode-Regular.ttf#Cascadia Code";

	private const string Latin = "WWWWWW";
	private const string Arabic = "\u0628\u0628\u0628\u0628\u0628\u0628";

	public enum Host
	{
		TextBlock,
		Run,
		RichTextBlock,
		TextBox,
		Button,
		Inherited,
	}

	[TestMethod]
	[DataRow(Host.TextBlock)]
	[DataRow(Host.Run)]
	[DataRow(Host.RichTextBlock)]
	[DataRow(Host.TextBox)]
	[DataRow(Host.Button)]
	[DataRow(Host.Inherited)]
	public async Task When_List_Then_Each_Character_Takes_The_First_Family_That_Has_It(Host host)
	{
		var list = Roboto + ", " + Cascadia;
		var elements = new Dictionary<(string family, string text), FrameworkElement>();
		foreach (var family in new[] { list, Roboto, Cascadia })
		{
			foreach (var text in new[] { Latin, Arabic })
			{
				elements[(family, text)] = Create(host, family, text);
			}
		}

		await LoadAndWaitForFonts(elements.Values, () =>
			Width(elements[(list, Latin)]) == Width(elements[(Roboto, Latin)])
			&& Width(elements[(list, Arabic)]) == Width(elements[(Cascadia, Arabic)]));

		Assert.AreNotEqual(Width(elements[(Roboto, Arabic)]), Width(elements[(Cascadia, Arabic)]), "Roboto has no Arabic: the fallback font that draws it is not Cascadia Code.");
		Assert.AreEqual(Width(elements[(Roboto, Latin)]), Width(elements[(list, Latin)]), 0.01, "Roboto, listed first, draws the Latin text.");
		Assert.AreEqual(Width(elements[(Cascadia, Arabic)]), Width(elements[(list, Arabic)]), 0.01, "Cascadia Code, listed second, draws the Arabic text Roboto lacks.");
	}

	[TestMethod]
	public async Task When_Earlier_Family_Has_The_Character_Then_It_Draws_It()
	{
		// Cascadia Code and Noto Sans Arabic both have Arabic: the one listed first draws it.
		var list = Roboto + ", " + Cascadia + ", " + NotoArabic;
		var sut = Create(Host.TextBlock, list, Arabic);
		var cascadia = Create(Host.TextBlock, Cascadia, Arabic);
		var noto = Create(Host.TextBlock, NotoArabic, Arabic);

		await LoadAndWaitForFonts(new[] { sut, cascadia, noto }, () => Width(sut) == Width(cascadia));

		Assert.AreNotEqual(Width(cascadia), Width(noto));
		Assert.AreEqual(Width(cascadia), Width(sut), 0.01);
	}

	[TestMethod]
	public async Task When_First_Family_Missing_Then_The_Next_One_Draws_And_Sizes_The_Line()
	{
		var sut = Create(Host.TextBlock, "Uno Missing Family, " + Roboto, Latin);
		var roboto = Create(Host.TextBlock, Roboto, Latin);

		await LoadAndWaitForFonts(new[] { sut, roboto }, () => sut.DesiredSize == roboto.DesiredSize);

		Assert.AreEqual(roboto.DesiredSize.Width, sut.DesiredSize.Width, 0.01);
		Assert.AreEqual(roboto.DesiredSize.Height, sut.DesiredSize.Height, 0.01);
	}

	[TestMethod]
	public async Task When_Combining_Mark_Then_It_Stays_With_Its_Base()
	{
		// Fatha (U+064E) is in Noto Sans Arabic only, as is its base: the pair shapes in one font.
		const string WithMark = "\u0628\u064E";
		var sut = Create(Host.TextBlock, Roboto + ", " + NotoArabic, WithMark);
		var noto = Create(Host.TextBlock, NotoArabic, WithMark);

		await LoadAndWaitForFonts(new[] { sut, noto }, () => Width(sut) == Width(noto));

		Assert.AreEqual(Width(noto), Width(sut), 0.01);
	}

#if HAS_UNO
	[TestMethod]
	public async Task When_Only_A_Later_Family_Has_The_Mark_Then_The_Base_Moves_With_It()
	{
		// Cascadia Code has U+0628 but not U+0657; Noto Sans Arabic has both. The cluster draws in Noto Sans Arabic: split
		// across fonts, the mark would shape apart from its base. WinUI splits it (measured: the base in Cascadia Code).
		const string WithMark = "\u0628\u0657";
		var sut = Create(Host.TextBlock, Cascadia + ", " + NotoArabic, WithMark);
		var noto = Create(Host.TextBlock, NotoArabic, WithMark);
		var cascadia = Create(Host.TextBlock, Cascadia, "\u0628");

		await LoadAndWaitForFonts(new[] { sut, noto, cascadia }, () => Width(sut) == Width(noto));

		Assert.AreNotEqual(Width(cascadia), Width(noto), "Cascadia Code's base is wider than Noto Sans Arabic's.");
		Assert.AreEqual(Width(noto), Width(sut), 0.01);
	}
#endif

	[TestMethod]
	public async Task When_Bold_Then_The_Listed_Family_Is_Bold()
	{
		// Open Sans, listed second, draws the Latin text: in bold, with its bold face.
		var list = NotoArabic + ", " + OpenSans;
		var elements = new Dictionary<(string family, bool bold), TextBlock>();
		foreach (var family in new[] { list, OpenSans })
		{
			foreach (var bold in new[] { false, true })
			{
				var element = (TextBlock)Create(Host.TextBlock, family, Latin);
				element.FontWeight = bold ? FontWeights.Bold : FontWeights.Normal;
				elements[(family, bold)] = element;
			}
		}

		await LoadAndWaitForFonts(elements.Values, () =>
			Width(elements[(list, true)]) == Width(elements[(OpenSans, true)])
			&& Width(elements[(list, false)]) == Width(elements[(OpenSans, false)]));

		Assert.AreNotEqual(Width(elements[(OpenSans, false)]), Width(elements[(OpenSans, true)]), "Bold changes the Latin text's width.");
		Assert.AreEqual(Width(elements[(OpenSans, false)]), Width(elements[(list, false)]), 0.01);
		Assert.AreEqual(Width(elements[(OpenSans, true)]), Width(elements[(list, true)]), 0.01);
	}

	[TestMethod]
	public void When_List_Then_Source_Is_As_Written()
	{
		const string Value = " Segoe Fluent Icons ,Arial ";

		Assert.AreEqual(Value, new FontFamily(Value).Source);
	}

#if HAS_UNO
	[TestMethod]
	[DataRow("Arial", null)]
	[DataRow("Consolas, Arial", "Consolas|Arial")]
	[DataRow("  Consolas ,Arial  ", "Consolas|Arial")]
	[DataRow(" Consolas ", "Consolas")]
	[DataRow("Consolas, , Arial", "Consolas|Arial")]
	[DataRow(", Consolas,", "Consolas")]
	[DataRow("Consolas,,Arial", "Consolas,Arial")]
	[DataRow("Consolas,,, Arial", "Consolas,|Arial")]
	[DataRow("Consol%61s", "Consolas")]
	[DataRow("Consolas%2C Arial", "Consolas, Arial")]
	[DataRow("'Consolas', Arial", "'Consolas'|Arial")]
	[DataRow("ms-appx:///Fonts/My%20Font.ttf # My%20Font , Arial", "ms-appx:///Fonts/My%20Font.ttf#My Font|Arial")]
	[DataRow("ms-appx:///Fonts/My%20Font.ttf, Arial", "ms-appx:///Fonts/My%20Font.ttf|Arial")]
	[DataRow("#Consolas, Arial", "Consolas|Arial")]
	[DataRow("#Consolas", "Consolas")]
	[DataRow("ms-appx:///Fonts/f.ttf # Name", "ms-appx:///Fonts/f.ttf#Name")]
	[DataRow("ms-appx:///Fonts/f.ttf#Name", null)]
	[DataRow("100% Sans", "100% Sans")]
	public void When_Parsed_Then_Families_Are_Split_As_WinUI_Does(string source, string? expected)
	{
		var families = FontFamily.ParseFamilyList(source);

		Assert.AreEqual(expected, families is null ? null : string.Join("|", families));
	}

	[TestMethod]
	public void When_List_Names_Symbol_Font_Then_That_Family_Uses_The_Symbols_Font()
	{
		var fontFamily = new FontFamily("Segoe Fluent Icons, Arial");

		CollectionAssert.AreEqual(new[] { FeatureConfiguration.Font.SymbolsFont, "Arial" }, fontFamily.ListedFamilies);
	}

	[TestMethod]
	public async Task When_First_Family_Is_Loading_Then_A_Later_One_Does_Not_Stand_In()
	{
		await using var fonts = await FreshFonts.Create();
		await FontFamilyHelper.PreloadAsync(Cascadia, FontWeights.Normal, FontStretch.Normal, FontStyle.Normal);

		// Laid out at once, while the new copy of Roboto is still being read; Cascadia Code is ready.
		var sut = Create(Host.TextBlock, fonts.Roboto + ", " + Cascadia, Latin);
		sut.Measure(new Size(10_000, 1_000));
		var whileLoading = Width(sut);

		var cascadia = Create(Host.TextBlock, Cascadia, Latin);
		var roboto = Create(Host.TextBlock, Roboto, Latin);
		await LoadAndWaitForFonts(new[] { sut, cascadia, roboto }, () => Width(sut) == Width(roboto));

		Assert.AreNotEqual(Width(cascadia), whileLoading, "Cascadia Code drew the text while Roboto, listed first, was loading.");
		Assert.AreEqual(Width(roboto), Width(sut), 0.01);
	}

	[TestMethod]
	public async Task When_List_Changes_After_Its_First_Family_Then_The_Text_Follows()
	{
		// Roboto, first in both lists, is the text's own font either way: only the later family tells them apart.
		var sut = Create(Host.TextBlock, Roboto + ", " + Cascadia, Arabic);
		var cascadia = Create(Host.TextBlock, Cascadia, Arabic);
		var noto = Create(Host.TextBlock, NotoArabic, Arabic);
		await LoadAndWaitForFonts(new[] { sut, cascadia, noto }, () => Width(sut) == Width(cascadia));
		Assert.AreNotEqual(Width(cascadia), Width(noto), "Cascadia Code and Noto Sans Arabic draw the text alike: the test can't tell.");
		Assert.AreEqual(Width(cascadia), Width(sut), 0.01, "Before the change");

		((TextBlock)sut).FontFamily = new FontFamily(Roboto + ", " + NotoArabic);
		await WaitFor(() => Width(sut) == Width(noto));

		Assert.AreEqual(Width(noto), Width(sut), 0.01, "After the change");
	}

	[TestMethod]
	public async Task When_Listed_Family_Of_A_Cluster_Loads_Later_Then_Text_Is_Laid_Out_Again()
	{
		// Roboto has the "a" and not the fatha, Noto Sans Arabic the fatha and not the "a"; Cascadia Code, still loading, has
		// both. Each character alone finds a loaded family, so only the pair waits for Cascadia Code.
		const string WithMark = "a\u064E";
		await using var fonts = await FreshFonts.Create();
		var sut = Create(Host.TextBlock, Roboto + ", " + NotoArabic + ", " + fonts.Cascadia, WithMark);
		var expected = Create(Host.TextBlock, Roboto + ", " + NotoArabic + ", " + Cascadia, WithMark);
		var withoutCascadia = Create(Host.TextBlock, Roboto + ", " + NotoArabic, WithMark);

		await Load(new[] { sut, expected, withoutCascadia });
		await WaitFor(() => Width(sut) == Width(expected) && Width(expected) != Width(withoutCascadia));

		Assert.AreNotEqual(Width(withoutCascadia), Width(expected), "Cascadia Code doesn't change the pair: the test can't tell.");
		Assert.AreEqual(Width(expected), Width(sut), 0.01);
	}

	[TestMethod]
	public async Task When_Listed_Family_Loads_Later_Then_Text_Is_Laid_Out_Again()
	{
		await using var fonts = await FreshFonts.Create();
		var sut = Create(Host.TextBlock, Roboto + ", " + fonts.NotoArabic, Arabic);
		var noto = Create(Host.TextBlock, NotoArabic, Arabic);

		await Load(new[] { sut, noto });
		await WaitFor(() => Width(sut) == Width(noto));

		Assert.AreEqual(Width(noto), Width(sut), 0.01);
	}

	[TestMethod]
	[PlatformCondition(ConditionMode.Include, RuntimeTestPlatforms.UnoPlatform)]
	public async Task When_Listed_Family_Draws_Then_Layout_Allocates_No_More_Than_With_That_Family_Alone()
	{
		// Every character misses Roboto and is looked up in the list: that lookup must not allocate.
		var text = new string('\u0628', 4000);
		var sut = (TextBlock)Create(Host.TextBlock, Roboto + ", " + NotoArabic, text);
		var noto = (TextBlock)Create(Host.TextBlock, NotoArabic, text);
		await LoadAndWaitForFonts(new[] { sut, noto }, () => Width(sut) == Width(noto));

		var listed = MinimumLayoutAllocation(sut);
		var alone = MinimumLayoutAllocation(noto);

		// Anything allocated per character would show as tens of kilobytes here.
		Assert.IsTrue(listed <= alone + 1024, $"Laying out {text.Length} characters from the list allocated {listed} bytes, {alone} with Noto Sans Arabic alone.");
	}

	private static long MinimumLayoutAllocation(TextBlock textBlock)
	{
		var available = new Size(100_000, 1_000);
		var minimum = long.MaxValue;
		for (var i = 0; i < 5; i++)
		{
			textBlock.InvalidateMeasure();
			var before = GC.GetAllocatedBytesForCurrentThread();
			textBlock.Measure(available);
			minimum = Math.Min(minimum, GC.GetAllocatedBytesForCurrentThread() - before);
		}

		return minimum;
	}

	// Copies of the test fonts under a new path, so that they are loaded for the first time.
	private sealed class FreshFonts : IAsyncDisposable
	{
		private readonly StorageFolder _folder;

		private FreshFonts(StorageFolder folder) => _folder = folder;

		public string Roboto => $"ms-appdata:///local/{_folder.Name}/Roboto-Regular.ttf#Roboto";

		public string NotoArabic => $"ms-appdata:///local/{_folder.Name}/NotoSansArabic-Regular.ttf#Noto Sans Arabic";

		public string Cascadia => $"ms-appdata:///local/{_folder.Name}/CascadiaCode-Regular.ttf#Cascadia Code";

		public static async Task<FreshFonts> Create()
		{
			var folder = await ApplicationData.Current.LocalFolder.CreateFolderAsync($"FontListTest_{Guid.NewGuid():N}", CreationCollisionOption.FailIfExists);
			foreach (var uri in new[] { "ms-appx:///Uno.UI.RuntimeTests/Assets/Fonts/Roboto-Regular.ttf", "ms-appx:///Assets/Fonts/NotoSansArabic-Regular.ttf", "ms-appx:///Assets/Fonts/CascadiaCode-Regular.ttf" })
			{
				var file = await StorageFile.GetFileFromApplicationUriAsync(new Uri(uri));
				// Named from the URI: on Android, a package file's Name has '_' for each '-'.
				await file.CopyAsync(folder, uri.Substring(uri.LastIndexOf('/') + 1), NameCollisionOption.ReplaceExisting);
			}

			return new FreshFonts(folder);
		}

		public async ValueTask DisposeAsync()
		{
			WindowHelper.WindowContent = null;
			try
			{
				await _folder.DeleteAsync(StorageDeleteOption.PermanentDelete);
			}
			catch (Exception e)
			{
				// Best effort: a throw here would hide the test's own result.
				Console.WriteLine($"Failed to delete '{_folder.Name}': {e}");
			}
		}
	}
#endif

	private static double Width(FrameworkElement element) => element.DesiredSize.Width;

	private static FrameworkElement Create(Host host, string family, string text)
	{
		var fontFamily = new FontFamily(family);
		switch (host)
		{
			case Host.TextBlock:
				return new TextBlock { Text = text, FontSize = 30, FontFamily = fontFamily };
			case Host.Run:
				var textBlock = new TextBlock { FontSize = 30 };
				textBlock.Inlines.Add(new Run { Text = text, FontFamily = fontFamily });
				return textBlock;
			case Host.RichTextBlock:
				var paragraph = new Paragraph();
				paragraph.Inlines.Add(new Run { Text = text });
				var richTextBlock = new RichTextBlock { FontSize = 30, FontFamily = fontFamily };
				richTextBlock.Blocks.Add(paragraph);
				return richTextBlock;
			case Host.TextBox:
				return new TextBox { Text = text, FontSize = 30, MinWidth = 0, FontFamily = fontFamily };
			case Host.Button:
				return new Button { Content = text, FontSize = 30, FontFamily = fontFamily };
			default:
				return new ContentControl { Content = new TextBlock { Text = text }, FontSize = 30, FontFamily = fontFamily };
		}
	}

	private static async Task Load(IEnumerable<FrameworkElement> elements)
	{
		var panel = new StackPanel { HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top };
		foreach (var element in elements)
		{
			element.HorizontalAlignment = HorizontalAlignment.Left;
			element.UseLayoutRounding = false;
			panel.Children.Add(element);
		}

		WindowHelper.WindowContent = panel;
		await WindowHelper.WaitForLoaded(panel);
		await WindowHelper.WaitForIdle();
	}

	private static async Task LoadAndWaitForFonts(IEnumerable<FrameworkElement> elements, Func<bool> loaded)
	{
		await Load(elements);
		await WaitFor(loaded);
	}

	// Fonts from files load asynchronously, and the text is laid out again when they arrive: the assertions that follow
	// tell what was drawn if they never do.
	private static async Task WaitFor(Func<bool> condition)
	{
		for (var i = 0; i < 50 && !condition(); i++)
		{
			await Task.Delay(100);
			await WindowHelper.WaitForIdle();
		}
	}
}
