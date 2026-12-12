#if __SKIA__
using System;
using System.Threading.Tasks;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Documents;
using Microsoft.UI.Xaml.Documents.TextFormatting;
using Microsoft.UI.Xaml.Media;
using Uno.UI.Composition.Drawing;
using static Private.Infrastructure.TestServices;

#nullable enable

namespace Uno.UI.RuntimeTests.Tests.Windows_UI_Xaml_Controls;

// A TextBlock reuses its shaping while its runs are unchanged. A line's extent also reads the TextLineBounds and each run's
// declared regular face, so a change of either must reach the next layout through that reuse.
[TestClass]
[RunsOnUIThread]
public class Given_TextLineMetrics_Cache
{
	private const string LineGapFont = "ms-appx:///Uno.UI.RuntimeTests/Assets/Fonts/UnoLineGapTest.ttf";
	private const string LineGapFontFamily = LineGapFont + "#Uno Line Gap Test";
	private const string OpenSansFont = "ms-appx:///Assets/Fonts/OpenSans/OpenSans-Regular.ttf";
	private const string OpenSansFontFamily = OpenSansFont + "#Open Sans";
	private const double FontSize = 20;
	private const double Tolerance = 0.05;

	[TestMethod]
	[DataRow(TextLineBounds.TrimToBaseline)]
	[DataRow(TextLineBounds.TrimToCapHeight)]
	[DataRow(TextLineBounds.Tight)]
	[GitHubWorkItem("https://github.com/unoplatform/uno/issues/26830")]
	public async Task When_TextLineBounds_Changes_With_The_Shaping_Kept(TextLineBounds textLineBounds)
	{
		await LoadFontAsync(LineGapFontFamily);
		await LoadFontAsync(OpenSansFontFamily);
		var SUT = CreateMixedFamilies();
		var panel = new StackPanel { HorizontalAlignment = HorizontalAlignment.Left, UseLayoutRounding = false, Children = { SUT } };
		try
		{
			WindowHelper.WindowContent = panel;
			await WindowHelper.WaitForLoaded(SUT);
			await WindowHelper.WaitForIdle();
			var shaped = (UnicodeText)SUT.ParsedText;
			Assert.IsTrue(shaped.KeepsShaping, "The layout keeps no shaping.");
			var fullHeight = SUT.DesiredSize.Height;

			SUT.TextLineBounds = textLineBounds;
			SUT.UpdateLayout();
			Assert.IsTrue(((UnicodeText)SUT.ParsedText).SharesShapingWith(shaped), "A TextLineBounds change shaped the text again.");

			var fresh = CreateMixedFamilies();
			fresh.TextLineBounds = textLineBounds;
			panel.Children.Add(fresh);
			await WindowHelper.WaitForLoaded(fresh);
			await WindowHelper.WaitForIdle();

			Assert.AreNotEqual(fullHeight, fresh.DesiredSize.Height, Tolerance, "The bounds don't change the height: the test can't tell.");
			Assert.AreEqual(fresh.DesiredSize.Height, SUT.DesiredSize.Height, Tolerance, "Height after the change");
			Assert.AreEqual(fresh.BaselineOffset, SUT.BaselineOffset, Tolerance, "Baseline after the change");
		}
		finally
		{
			WindowHelper.WindowContent = null;
		}
	}

	[TestMethod]
	[GitHubWorkItem("https://github.com/unoplatform/uno/issues/26830")]
	public async Task When_Regular_Face_Loads_After_A_Bold_Run_Was_Shaped()
	{
		// A bold run's line takes its family's regular face. While that face loads, a stand-in measures the line; once it has
		// loaded, the line must be measured with it, although the bold face that draws the run is the same.
		var lineGapFont = (await LoadFontAsync(LineGapFontFamily)).FontHandle;
		var provider = new LateRegularFontProvider(FontProvider.Current, $"Uno Late Regular {Guid.NewGuid():N}", lineGapFont);
		var originalProvider = FontProvider.Current;
		TextBlock Create() => new TextBlock
		{
			UseLayoutRounding = false,
			Inlines = { new Run { Text = "Ag", FontFamily = new FontFamily(provider.Family), FontSize = FontSize, FontWeight = Microsoft.UI.Text.FontWeights.Bold } },
		};

		var SUT = Create();
		var panel = new StackPanel { HorizontalAlignment = HorizontalAlignment.Left, UseLayoutRounding = false, Children = { SUT } };
		try
		{
			FontProvider.Current = provider;
			WindowHelper.WindowContent = panel;
			await WindowHelper.WaitForLoaded(SUT);
			await WindowHelper.WaitForIdle();
			var standInHeight = SUT.DesiredSize.Height;
			var version = SUT.TextLayoutVersion;

			provider.Regular.SetResult(lineGapFont);
			await WindowHelper.WaitFor(() => SUT.TextLayoutVersion != version, message: "The text wasn't laid out again once the regular face loaded.");
			await WindowHelper.WaitForIdle();

			var fresh = Create();
			panel.Children.Add(fresh);
			await WindowHelper.WaitForLoaded(fresh);
			await WindowHelper.WaitForIdle();

			Assert.AreNotEqual(standInHeight, fresh.DesiredSize.Height, Tolerance, "The stand-in measures the line as the face does: the test can't tell.");
			Assert.AreEqual(fresh.DesiredSize.Height, SUT.DesiredSize.Height, Tolerance, "Height once the regular face loaded");
		}
		finally
		{
			provider.Regular.TrySetResult(null);
			FontProvider.Current = originalProvider;
			WindowHelper.WindowContent = null;
		}
	}

	// A line-gap font run and an Open Sans run on one line: the line takes the largest ascent and the largest descent.
	private static TextBlock CreateMixedFamilies()
		=> new TextBlock
		{
			FontFamily = new FontFamily(LineGapFontFamily),
			FontSize = FontSize,
			UseLayoutRounding = false,
			Inlines =
			{
				new Run { Text = "Ag" },
				new Run { Text = "Ag", FontFamily = new FontFamily(OpenSansFontFamily) },
			},
		};

	private static Task<FontDetails> LoadFontAsync(string family)
		=> FontDetailsCache.GetFont(family, (float)FontSize, Microsoft.UI.Text.FontWeights.Normal, Windows.UI.Text.FontStretch.Normal, Windows.UI.Text.FontStyle.Normal).loadedTask;

	/// <summary>Serves a family whose bold face is there at once and whose regular face comes from a task the test completes.</summary>
	private sealed class LateRegularFontProvider(IFontProvider inner, string family, IFont font) : IFontProvider
	{
		public string Family => family;

		public TaskCompletionSource<IFont?> Regular { get; } = new();

		public IFont? CreateFont(byte[] data, string? familyNameHint, Windows.UI.Text.FontWeight weight, Windows.UI.Text.FontStretch stretch, Windows.UI.Text.FontStyle style, float fontSize)
			=> inner.CreateFont(data, familyNameHint, weight, stretch, style, fontSize);

		public IFont? MatchFamily(string familyName, Windows.UI.Text.FontWeight weight, Windows.UI.Text.FontStretch stretch, Windows.UI.Text.FontStyle style, float fontSize)
			=> inner.MatchFamily(familyName, weight, stretch, style, fontSize);

		public ValueTask<IFont?> MatchFamilyAsync(string familyName, Windows.UI.Text.FontWeight weight, Windows.UI.Text.FontStretch stretch, Windows.UI.Text.FontStyle style, float fontSize)
			=> familyName != family
				? inner.MatchFamilyAsync(familyName, weight, stretch, style, fontSize)
				: weight.Weight == Microsoft.UI.Text.FontWeights.Normal.Weight ? new(Regular.Task) : new(font);

		public ValueTask<IFont?> MatchCharacterAsync(int value, Windows.UI.Text.FontWeight weight, Windows.UI.Text.FontStretch stretch, Windows.UI.Text.FontStyle style, float fontSize)
			=> inner.MatchCharacterAsync(value, weight, stretch, style, fontSize);

		public IFont GetDefaultFont(Windows.UI.Text.FontWeight weight, Windows.UI.Text.FontStretch stretch, Windows.UI.Text.FontStyle style, float fontSize)
			=> inner.GetDefaultFont(weight, stretch, style, fontSize);
	}
}
#endif
