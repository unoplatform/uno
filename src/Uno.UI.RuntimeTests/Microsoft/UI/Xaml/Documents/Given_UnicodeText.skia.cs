#if __SKIA__
#nullable enable

using System.Linq;
using System.Reflection;
using System.Threading.Tasks;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Documents;
using Microsoft.UI.Xaml.Documents.TextFormatting;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Private.Infrastructure;
using Uno.UI.RuntimeTests.Helpers;

namespace Uno.UI.RuntimeTests.Tests.Windows_UI_Xaml_Documents;

[TestClass]
[RunsOnUIThread]
public class Given_UnicodeText
{
	private const char HighSurrogate = '\uD83D';
	private const char LowSurrogate = '\uDE00';
	private const string Emoji = "😀";

	/// <summary>
	/// The samples are named rather than passed literally: a test name and an assertion message both
	/// travel through the test-results XML, which cannot carry an unpaired surrogate.
	/// </summary>
	public enum SurrogateSample
	{
		LoneHigh,
		LoneLow,
		HighBetweenCharacters,
		ValidPair,
	}

	private static string TextFor(SurrogateSample sample) => sample switch
	{
		SurrogateSample.LoneHigh => HighSurrogate.ToString(),
		SurrogateSample.LoneLow => LowSurrogate.ToString(),
		SurrogateSample.HighBetweenCharacters => $"a{HighSurrogate}b",
		_ => Emoji,
	};

	private static string Escape(string text)
		=> string.Concat(text.Select(c => char.IsSurrogate(c) ? $"U+{(int)c:X4}" : c.ToString()));

	[TestMethod]
	[DataRow(SurrogateSample.LoneHigh)]
	[DataRow(SurrogateSample.LoneLow)]
	[DataRow(SurrogateSample.HighBetweenCharacters)]
	[DataRow(SurrogateSample.ValidPair)]
	public async Task When_Text_Contains_Unpaired_Surrogate(SurrogateSample sample)
	{
		// Text layout must tolerate unpaired surrogates: they occur transiently while a surrogate
		// pair is being typed one code unit at a time.
		var text = TextFor(sample);
		var textBlock = new TextBlock { Text = text };
		await UITestHelper.Load(textBlock, x => x.IsLoaded);
		await TestServices.WindowHelper.WaitForIdle();

		Assert.AreEqual(Escape(text), Escape(textBlock.Text));
	}

	[TestMethod]
	[DataRow(SurrogateSample.LoneHigh)]
	[DataRow(SurrogateSample.LoneLow)]
	[DataRow(SurrogateSample.HighBetweenCharacters)]
	[DataRow(SurrogateSample.ValidPair)]
	public async Task When_TextBox_Text_Contains_Unpaired_Surrogate(SurrogateSample sample)
	{
		var text = TextFor(sample);
		var textBox = new TextBox { Text = text };
		await UITestHelper.Load(textBox, x => x.IsLoaded);
		await TestServices.WindowHelper.WaitForIdle();

		Assert.AreEqual(Escape(text), Escape(textBox.Text));
	}

	[TestMethod]
	[DataRow(0x2066)] // LEFT-TO-RIGHT ISOLATE
	[DataRow(0x2067)] // RIGHT-TO-LEFT ISOLATE
	[DataRow(0x2068)] // FIRST STRONG ISOLATE
	[DataRow(0x2069)] // POP DIRECTIONAL ISOLATE
	[DataRow(0x2060)] // WORD JOINER
	public async Task When_Default_Ignorable_Missing_From_Font_Keeps_The_Font(int codepoint)
	{
		// A control the font lacks draws nothing, so it stays in the text's font. Sent to font fallback, it splits the
		// shaping run, and a fallback font without a blank glyph for it (Apple's LastResort) draws a box.
		var textBlock = new TextBlock { Text = $"ab{char.ConvertFromUtf32(codepoint)}cd", FontSize = 24 };
		await UITestHelper.Load(textBlock, x => x.IsLoaded);

		// A fallback font loads asynchronously and lays the text out again once it has: give it that chance.
		await Task.Delay(500);
		textBlock.InvalidateMeasure();
		await TestServices.WindowHelper.WaitForIdle();

		var fonts = ClusterFonts(textBlock);
		if (((FontDetails)fonts[1]!).FontHandle.ContainsGlyph(codepoint))
		{
			Assert.Inconclusive($"The text's font has U+{codepoint:X4}");
		}

		Assert.AreEqual(fonts[1], fonts[2], $"U+{codepoint:X4} should stay in the font of the text before it");
	}

	[TestMethod]
	[DataRow(0x115F)] // HANGUL CHOSEONG FILLER
	[DataRow(0x1160)] // HANGUL JUNGSEONG FILLER
	[DataRow(0x3164)] // HANGUL FILLER
	[DataRow(0xFFA0)] // HALFWIDTH HANGUL FILLER
	[DataRow(0x180B)] // MONGOLIAN FREE VARIATION SELECTOR ONE
	[DataRow(0x180E)] // MONGOLIAN VOWEL SEPARATOR
	[DataRow(0x180F)] // MONGOLIAN FREE VARIATION SELECTOR FOUR
	[DataRow(0x1BCA0)] // SHORTHAND FORMAT LETTER OVERLAP
	[DataRow(0x1BCA3)] // SHORTHAND FORMAT UP STEP
	public async Task When_Default_Ignorable_That_Fonts_Draw_Is_Missing_From_Font_Falls_Back(int codepoint)
	{
		// Unicode calls these default-ignorable, but fonts draw them (the Hangul fillers as spacing glyphs, the Mongolian
		// selectors in a Mongolian font). Kept in a font that lacks them, they would draw its missing-glyph box or nothing
		// where master drew the fallback font's glyph: they go to font fallback.
		var textBlock = new TextBlock { Text = $"ab{char.ConvertFromUtf32(codepoint)}cd", FontSize = 24 };
		await UITestHelper.Load(textBlock, x => x.IsLoaded);
		await Task.Delay(500);
		textBlock.InvalidateMeasure();
		await TestServices.WindowHelper.WaitForIdle();

		var fonts = ClusterFonts(textBlock);
		if (((FontDetails)fonts[1]!).FontHandle.ContainsGlyph(codepoint))
		{
			Assert.Inconclusive($"The text's font has U+{codepoint:X4}");
		}

		var fallback = SkiaSharp.SKFontManager.Default.MatchCharacter(codepoint);
		if (fallback is null)
		{
			Assert.Inconclusive($"No font on this system has U+{codepoint:X4}");
		}

		Assert.AreNotEqual(fonts[1], fonts[2], $"U+{codepoint:X4} should take a font that has it ({fallback.FamilyName})");
	}

	[TestMethod]
	[DataRow(0x00AD)]
	[DataRow(0x034F)]
	[DataRow(0x061C)]
	[DataRow(0x17B4)]
	[DataRow(0x17B5)]
	[DataRow(0x200B)]
	[DataRow(0x200F)]
	[DataRow(0x202A)]
	[DataRow(0x202E)]
	[DataRow(0x2060)]
	[DataRow(0x206F)]
	[DataRow(0xFE00)]
	[DataRow(0xFE0F)]
	[DataRow(0xFEFF)]
	[DataRow(0xFFF0)]
	[DataRow(0xFFF8)]
	[DataRow(0x1D173)]
	[DataRow(0x1D17A)]
	[DataRow(0xE0000)]
	[DataRow(0xE0001)]
	[DataRow(0xE007F)]
	[DataRow(0xE0100)]
	[DataRow(0xE0FFF)]
	public async Task When_Default_Ignorable_Draws_Nothing(int codepoint)
	{
		// Every character the text's font keeps because HarfBuzz hides it (both ends of each range): it adds no width
		// between two letters and draws no ink, in whatever font.
		var text = char.ConvertFromUtf32(codepoint);
		var panel = new StackPanel { Background = new Microsoft.UI.Xaml.Media.SolidColorBrush(Microsoft.UI.Colors.White) };
		var ab = new TextBlock { Text = "ab", FontSize = 24, Foreground = new Microsoft.UI.Xaml.Media.SolidColorBrush(Microsoft.UI.Colors.Black), HorizontalAlignment = Microsoft.UI.Xaml.HorizontalAlignment.Left };
		var between = new TextBlock { Text = $"a{text}b", FontSize = 24, Foreground = new Microsoft.UI.Xaml.Media.SolidColorBrush(Microsoft.UI.Colors.Black), HorizontalAlignment = Microsoft.UI.Xaml.HorizontalAlignment.Left };
		var alone = new TextBlock { Text = $" {text} ", FontSize = 24, Foreground = new Microsoft.UI.Xaml.Media.SolidColorBrush(Microsoft.UI.Colors.Black), HorizontalAlignment = Microsoft.UI.Xaml.HorizontalAlignment.Left };
		panel.Children.Add(ab);
		panel.Children.Add(between);
		panel.Children.Add(alone);
		await UITestHelper.Load(panel, x => x.IsLoaded);
		await Task.Delay(500);
		between.InvalidateMeasure();
		alone.InvalidateMeasure();
		await TestServices.WindowHelper.WaitForIdle();

		Assert.AreEqual(ab.ActualWidth, between.ActualWidth, 0.5, $"U+{codepoint:X4} should add no width");
		var shot = await UITestHelper.ScreenShot(panel);
		var top = (int)alone.TransformToVisual(panel).TransformPoint(default).Y;
		var inked = 0;
		for (var y = top; y < shot.Height; y++)
		{
			for (var x = 0; x < (int)alone.ActualWidth && x < shot.Width; x++)
			{
				var color = shot.GetPixel(x, y);
				inked += color.R + color.G + color.B < 600 ? 1 : 0;
			}
		}

		Assert.AreEqual(0, inked, $"U+{codepoint:X4} should draw nothing");
	}

	// Each code unit's font, from the clusters of the TextBlock's layout.
	private static object?[] ClusterFonts(TextBlock textBlock)
	{
		var text = (UnicodeText)textBlock.ParsedText;
		var flags = BindingFlags.NonPublic | BindingFlags.Instance;
		var clusters = (System.Collections.IEnumerable)typeof(UnicodeText).GetField("_clusters", flags)!.GetValue(text)!;
		var fonts = new object?[textBlock.Text.Length];
		foreach (var cluster in clusters)
		{
			var start = (int)cluster.GetType().GetField("start")!.GetValue(cluster)!;
			var end = (int)cluster.GetType().GetField("end")!.GetValue(cluster)!;
			var font = cluster.GetType().GetField("fontDetails")!.GetValue(cluster);
			for (var i = start; i < end; i++)
			{
				fonts[i] = font;
			}
		}

		return fonts;
	}

	[TestMethod]
	public async Task When_TextBox_Text_Grows_Into_Surrogate_Pair()
	{
		// Mirrors typing a surrogate pair one code unit at a time, which is how a pair arrives
		// through keyboard injection and through a real IME commit.
		var textBox = new TextBox();
		await UITestHelper.Load(textBox, x => x.IsLoaded);

		textBox.Text = HighSurrogate.ToString();
		await TestServices.WindowHelper.WaitForIdle();

		textBox.Text = Emoji;
		await TestServices.WindowHelper.WaitForIdle();

		Assert.AreEqual(Escape(Emoji), Escape(textBox.Text));
	}

	[TestMethod]
	[DataRow(0xF6D9)] // Adobe Symbol's private-use characters, which fontconfig matches to URW's Type 1 symbol font
	[DataRow(0xF8E8)]
	public async Task When_Fallback_Font_Has_No_Tables_The_Character_Still_Draws(int codepoint)
	{
		// A font without sfnt tables (Type 1, bitmap) can't be shaped: fallback skips it, and the character takes another
		// font's glyph or the missing-glyph box, which both take width. It must neither throw nor vanish (no width).
		var ab = new TextBlock { Text = "ab", FontSize = 24, HorizontalAlignment = Microsoft.UI.Xaml.HorizontalAlignment.Left };
		var between = new TextBlock { Text = $"a{char.ConvertFromUtf32(codepoint)}b", FontSize = 24, HorizontalAlignment = Microsoft.UI.Xaml.HorizontalAlignment.Left };
		var panel = new StackPanel();
		panel.Children.Add(ab);
		panel.Children.Add(between);
		await UITestHelper.Load(panel, x => x.IsLoaded);

		// A fallback font may load asynchronously (a download in the browser): measure again until the glyph shows up.
		await UITestHelper.WaitFor(
			() =>
			{
				if (between.ActualWidth > ab.ActualWidth + 1)
				{
					return true;
				}

				between.InvalidateMeasure();
				return false;
			},
			timeoutMS: 10000,
			message: $"U+{codepoint:X4} should take a glyph's width: it still measured no wider than \"ab\" after 10 s");
	}

	[TestMethod]
	[DataRow("éx", 2)] // COMBINING ACUTE ACCENT
	[DataRow("ẍy", 2)] // COMBINING DIAERESIS
	[DataRow("ậb", 3)] // COMBINING DOT BELOW and COMBINING CIRCUMFLEX ACCENT, as Vietnamese stacks them
	[DataRow("b‍c", 2)] // ZERO WIDTH JOINER
	public async Task When_Inherited_Character_Follows_Letter_Then_It_Shapes_With_It(string text, int firstClusterEnd)
	{
		// A combining mark or a joiner (Script=Inherited) is shaped with the letter before it, which HarfBuzz then attaches it
		// to (or composes it with) in one cluster. Shaped apart, the mark would sit where its glyph's own offset puts it.
		var textBlock = new TextBlock { Text = text, FontSize = 24 };
		await UITestHelper.Load(textBlock, x => x.IsLoaded);

		var clusters = ((UnicodeText)textBlock.ParsedText).GetLineForTests(0).Clusters;
		Assert.AreEqual(0, clusters[0].Start);
		Assert.AreEqual(firstClusterEnd, clusters[0].End, $"The first cluster of {Escape(text)} should end after its marks.");
	}
}
#endif
