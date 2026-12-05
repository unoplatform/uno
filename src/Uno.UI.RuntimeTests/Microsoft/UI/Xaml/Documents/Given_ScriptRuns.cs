#nullable enable

using System;
using System.Diagnostics;
using System.Linq;
using System.Runtime.InteropServices.WindowsRuntime;
using System.Threading.Tasks;
using Microsoft.UI.Text;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Documents;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Imaging;
using Uno.UI.RuntimeTests.Helpers;
using Windows.UI.Text;

namespace Uno.UI.RuntimeTests.Tests.Windows_UI_Xaml_Documents;

[TestClass]
[RunsOnUIThread]
public partial class Given_ScriptRuns
{
	private const string NotoSansArabic = "ms-appx:///Assets/Fonts/NotoSansArabic-Regular.ttf#Noto Sans Arabic";
	private const string OpenSans = "ms-appx:///Assets/Fonts/OpenSans/OpenSans-Regular.ttf#Open Sans";
	private const string Roboto = "ms-appx:///Uno.UI.RuntimeTests/Assets/Fonts/Roboto-Regular.ttf#Roboto";
	private const string Beh = "\u0628";
	private const string Tatweel = "\u0640";

	public enum TextControl
	{
		TextBlock,
		RichTextBlock,
		TextBox,
	}

	[TestMethod]
	[DataRow("\u064E", DisplayName = "Fatha")]
	[DataRow("\u064F", DisplayName = "Damma")]
	[DataRow("\u0650", DisplayName = "Kasra")]
	[DataRow("\u064B", DisplayName = "Fathatan")]
	[DataRow("\u0651", DisplayName = "Shadda")]
	[DataRow("\u0652", DisplayName = "Sukun")]
	[DataRow("\u0651\u064E", DisplayName = "Shadda and fatha")]
	[DataRow("\u0670", DisplayName = "Superscript alef")]
	[GitHubWorkItem("https://github.com/unoplatform/uno/issues/26961")]
	public async Task When_Arabic_Letters_Carry_Marks_Then_They_Join(string mark)
	{
		// The marks have no advance, so joined letters measure the same with and without them; letters shaped
		// apart take their wider isolated forms.
		var widths = await MeasureAsync(TextControl.TextBlock, Beh + Beh, Beh + mark + Beh + mark);

		AssertSameWidth(widths[0], widths[1], "the letters with marks");
	}

	[TestMethod]
	[DataRow(TextControl.TextBlock)]
	[DataRow(TextControl.RichTextBlock)]
	[DataRow(TextControl.TextBox)]
	[GitHubWorkItem("https://github.com/unoplatform/uno/issues/26961")]
	public async Task When_Arabic_Letters_Carry_Marks_In_Control_Then_They_Join(TextControl control)
	{
		var widths = await MeasureAsync(control, Beh + Beh, Beh + "\u064E" + Beh + "\u064E");

		AssertSameWidth(widths[0], widths[1], "the letters with fathas");
	}

	[TestMethod]
	[GitHubWorkItem("https://github.com/unoplatform/uno/issues/26961")]
	public async Task When_Lam_Alef_Carries_Mark_Then_Ligature_Forms()
	{
		var widths = await MeasureAsync(TextControl.TextBlock, "\u0644\u0627", "\u0644\u064E\u0627");

		AssertSameWidth(widths[0], widths[1], "lam, fatha and alef");
	}

	[TestMethod]
	[GitHubWorkItem("https://github.com/unoplatform/uno/issues/26961")]
	public async Task When_Tatweel_Between_Arabic_Letters_Then_They_Join()
	{
		var widths = await MeasureAsync(TextControl.TextBlock, Beh + Beh, Tatweel, Beh + Tatweel + Beh);

		AssertSameWidth(widths[0] + widths[1], widths[2], "the letters around a tatweel");
	}

	[TestMethod]
	[GitHubWorkItem("https://github.com/unoplatform/uno/issues/26961")]
	public async Task When_Zero_Width_Joiner_Between_Arabic_Letters_Then_They_Join()
	{
		var widths = await MeasureAsync(TextControl.TextBlock, Beh + Beh, Beh + "\u200D" + Beh);

		AssertSameWidth(widths[0], widths[1], "the letters around a zero width joiner");
	}

	[TestMethod]
	[GitHubWorkItem("https://github.com/unoplatform/uno/issues/26961")]
	public async Task When_Zero_Width_Non_Joiner_Between_Arabic_Letters_Then_They_Stay_Apart()
	{
		var widths = await MeasureAsync(TextControl.TextBlock, Beh, Beh + "\u200C" + Beh);

		AssertSameWidth(2 * widths[0], widths[1], "the letters around a zero width non-joiner");
	}

	[TestMethod]
	[DataRow("P", ".")]
	[DataRow("T", ",")]
	[DataRow("L", "\"")]
	[GitHubWorkItem("https://github.com/unoplatform/uno/issues/26961")]
	public async Task When_Letter_Touches_Punctuation_Then_Pair_Is_Kerned(string letter, string punctuation)
	{
		// Roboto kerns these pairs by 4 to 6.5 px at 40 px. Punctuation shares its word's run, so the kerning applies.
		var widths = await MeasureTextBlocksAsync(Roboto, letter, punctuation, letter + punctuation);

		Assert.IsTrue(
			widths[2] < widths[0] + widths[1] - 2,
			$"'{letter}{punctuation}' should be kerned: {widths[2]:0.###} wide, against {widths[0]:0.###} + {widths[1]:0.###} apart.");
	}

	[TestMethod]
	[GitHubWorkItem("https://github.com/unoplatform/uno/issues/26961")]
	public async Task When_Space_Precedes_Word_Then_Pair_Is_Kerned()
	{
		// Roboto kerns a space against 'T' (0.78 px at 40 px) and doesn't kern 'A'. The space shapes with the word after
		// it, so "T T" is at least that much narrower than "A A" beyond what its letters account for.
		var widths = await MeasureTextBlocksAsync(Roboto, "T", "A", "T T", "A A");

		var kerning = (widths[2] - widths[3]) - 2 * (widths[0] - widths[1]);
		Assert.IsTrue(kerning < -0.5, $"The space should be kerned against the 'T' after it: {kerning:0.###} px.");
	}

	[TestMethod]
	// Needs a system colour emoji font, as on Windows, macOS, iOS and Android. Linux images don't reliably have one, and
	// the browser has no emoji fallback font yet.
	[PlatformCondition(ConditionMode.Exclude, RuntimeTestPlatforms.SkiaX11 | RuntimeTestPlatforms.SkiaFrameBuffer | RuntimeTestPlatforms.SkiaWasm)]
	[GitHubWorkItem("https://github.com/unoplatform/uno/issues/26961")]
	public async Task When_Element_Font_Has_Joiner_Then_Emoji_Sequence_Stays_Whole()
	{
		// Noto Sans Arabic maps U+200D but no emoji: the joiners must stay in the emoji font with the people they join,
		// or the family shows as three faces side by side.
		var family = new FontFamily(NotoSansArabic);
#if HAS_UNO
		Assert.IsTrue(await FontFamilyHelper.PreloadAsync(family, FontWeights.Normal, FontStretch.Normal, FontStyle.Normal), "Noto Sans Arabic failed to load.");
#endif
		var face = new TextBlock { Text = "\U0001F468", FontSize = 40, FontFamily = family, HorizontalAlignment = HorizontalAlignment.Left, UseLayoutRounding = false };
		var sequence = new TextBlock { Text = "\U0001F468\u200D\U0001F469\u200D\U0001F467", FontSize = 40, FontFamily = family, HorizontalAlignment = HorizontalAlignment.Left, UseLayoutRounding = false };
		await UITestHelper.Load(new StackPanel { Children = { face, sequence } });

		// A fallback font can arrive after the first layout; the text lays out again when it does.
		bool IsWhole() => face.ActualWidth > 0 && sequence.ActualWidth < 1.5 * face.ActualWidth;
		var waited = Stopwatch.StartNew();
		while (!IsWhole() && waited.ElapsedMilliseconds < 30000)
		{
			await Task.Delay(100);
		}

		Assert.IsTrue(IsWhole(), $"The family should draw as one emoji: {sequence.ActualWidth:0.###} wide, one face {face.ActualWidth:0.###}.");
	}

	[TestMethod]
	[GitHubWorkItem("https://github.com/unoplatform/uno/issues/26961")]
	public async Task When_Letter_Carries_Combining_Accent_Then_It_Draws_As_Precomposed()
	{
		// Shaped with its letter, the accent is placed by the font (here, composed into the letter's own glyph).
		var family = new FontFamily(OpenSans);
#if HAS_UNO
		Assert.IsTrue(await FontFamilyHelper.PreloadAsync(family, FontWeights.Normal, FontStretch.Normal, FontStyle.Normal), "Open Sans failed to load.");
#endif
		var precomposed = new TextBlock { Text = "\u00E9", FontSize = 40, FontFamily = family };
		var combining = new TextBlock { Text = "e\u0301", FontSize = 40, FontFamily = family };
		await UITestHelper.Load(new StackPanel { Children = { precomposed, combining } });

		var expected = await GetPixelsAsync(precomposed);
		var actual = await GetPixelsAsync(combining);

		Assert.AreEqual(expected.Length, actual.Length, "Both renders should have the same size.");
		Assert.AreEqual(0, expected.Where((b, i) => b != actual[i]).Count(), "'e' + U+0301 should draw exactly as the precomposed letter.");
	}

	[TestMethod]
	[GitHubWorkItem("https://github.com/unoplatform/uno/issues/26961")]
	public async Task When_Marked_Arabic_Spans_Lines_Then_Each_Line_Joins()
	{
		var family = new FontFamily(NotoSansArabic);
#if HAS_UNO
		Assert.IsTrue(await FontFamilyHelper.PreloadAsync(family, FontWeights.Normal, FontStretch.Normal, FontStyle.Normal), "Noto Sans Arabic failed to load.");
#endif
		var marked = Beh + "\u064E" + Beh + "\u064E";
		var oneLine = new TextBlock { Text = Beh + Beh, FontSize = 40, FontFamily = family, FlowDirection = FlowDirection.RightToLeft, HorizontalAlignment = HorizontalAlignment.Left };
		var twoLines = new TextBlock { Text = marked + "\n" + marked, FontSize = 40, FontFamily = family, FlowDirection = FlowDirection.RightToLeft, HorizontalAlignment = HorizontalAlignment.Left };
		await UITestHelper.Load(new StackPanel { Children = { oneLine, twoLines } });

		AssertSameWidth(oneLine.ActualWidth, twoLines.ActualWidth, "each line of marked letters");
		Assert.IsTrue(twoLines.ActualHeight > 1.5 * oneLine.ActualHeight, $"The text should take two lines: {twoLines.ActualHeight:0.###} high, one line {oneLine.ActualHeight:0.###}.");
	}

	[TestMethod]
	[DataRow("a\n\u0301", DisplayName = "Combining acute after a line feed")]
	[DataRow("a\r\n\u0301", DisplayName = "Combining acute after CRLF")]
	[DataRow("a\u2029\u200D", DisplayName = "Zero width joiner after a paragraph separator")]
	[DataRow("\u0628\n\u064E\u0628", DisplayName = "Fatha at the start of a line")]
	[GitHubWorkItem("https://github.com/unoplatform/uno/issues/26961")]
	public async Task When_Mark_Starts_A_Line_Then_Text_Takes_Two_Lines(string text)
	{
		// A mark stays in the run of the character before it, but a run ends at a hard line break: in the break's run, the
		// mark would join the break's cluster, and the line would run past the paragraph's end (ubidi_setLine throws).
		var family = new FontFamily(NotoSansArabic);
#if HAS_UNO
		Assert.IsTrue(await FontFamilyHelper.PreloadAsync(family, FontWeights.Normal, FontStretch.Normal, FontStyle.Normal), "Noto Sans Arabic failed to load.");
#endif
		foreach (var control in new[] { TextControl.TextBlock, TextControl.RichTextBlock, TextControl.TextBox })
		{
			var oneLine = Create(control, "a", family);
			var element = Create(control, text, family);

			// Measured directly first, so a layout exception surfaces here.
			element.Measure(new Windows.Foundation.Size(1000, 1000));
			await UITestHelper.Load(new StackPanel { Children = { oneLine, element } });

			if (control is not TextControl.TextBox)
			{
				Assert.IsTrue(element.ActualHeight > 1.5 * oneLine.ActualHeight, $"{control}: the text should take two lines: {element.ActualHeight:0.###} high, one line {oneLine.ActualHeight:0.###}.");
			}
		}
	}

	private static async Task<byte[]> GetPixelsAsync(FrameworkElement element)
	{
		var bitmap = new RenderTargetBitmap();
		await bitmap.RenderAsync(element);
		return (await bitmap.GetPixelsAsync()).ToArray();
	}

	private static async Task<double[]> MeasureTextBlocksAsync(string familyName, params string[] texts)
	{
		var family = new FontFamily(familyName);
#if HAS_UNO
		Assert.IsTrue(await FontFamilyHelper.PreloadAsync(family, FontWeights.Normal, FontStretch.Normal, FontStyle.Normal), $"{familyName} failed to load.");
#endif
		var panel = new StackPanel();
		var blocks = new TextBlock[texts.Length];
		for (var i = 0; i < texts.Length; i++)
		{
			// Unrounded, so a kerning pair shows in full.
			blocks[i] = new TextBlock { Text = texts[i], FontSize = 40, FontFamily = family, HorizontalAlignment = HorizontalAlignment.Left, UseLayoutRounding = false };
			panel.Children.Add(blocks[i]);
		}

		await UITestHelper.Load(panel);

		return blocks.Select(b => b.ActualWidth).ToArray();
	}

	private static void AssertSameWidth(double expected, double actual, string what)
		=> Assert.AreEqual(expected, actual, 0.5, $"Width of {what}: expected {expected:0.###} (joined), got {actual:0.###}.");

	private static async Task<double[]> MeasureAsync(TextControl control, params string[] texts)
	{
		var family = new FontFamily(NotoSansArabic);
#if HAS_UNO
		Assert.IsTrue(await FontFamilyHelper.PreloadAsync(family, FontWeights.Normal, FontStretch.Normal, FontStyle.Normal), "Noto Sans Arabic failed to load.");
#endif
		var panel = new StackPanel();
		var elements = new FrameworkElement[texts.Length];
		for (var i = 0; i < texts.Length; i++)
		{
			elements[i] = Create(control, texts[i], family);
			panel.Children.Add(elements[i]);
		}

		await UITestHelper.Load(panel);

		var widths = new double[texts.Length];
		for (var i = 0; i < texts.Length; i++)
		{
			widths[i] = elements[i].ActualWidth;
		}

		return widths;
	}

	private static FrameworkElement Create(TextControl control, string text, FontFamily family) => control switch
	{
		TextControl.RichTextBlock => new RichTextBlock
		{
			FontFamily = family,
			FontSize = 40,
			HorizontalAlignment = HorizontalAlignment.Left,
			Blocks = { new Paragraph { Inlines = { new Run { Text = text } } } },
		},
		TextControl.TextBox => new TextBox
		{
			FontFamily = family,
			FontSize = 40,
			HorizontalAlignment = HorizontalAlignment.Left,
			Text = text,
		},
		_ => new TextBlock
		{
			FontFamily = family,
			FontSize = 40,
			HorizontalAlignment = HorizontalAlignment.Left,
			Text = text,
		},
	};
}
