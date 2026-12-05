#if __SKIA__
using System;
using System.Globalization;
using System.Threading.Tasks;
using Microsoft.UI.Text;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Documents;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Imaging;
using Uno.UI.RuntimeTests.Helpers;
using Windows.Foundation;
using static Private.Infrastructure.TestServices;

namespace Uno.UI.RuntimeTests.Tests.Windows_UI_Xaml_Controls;

/// <summary>
/// A text with characters that shape to no glyph (a joiner or variation selector cut from its sequence, which the font
/// deletes) must lay out, and those characters take no space and draw nothing. UnoNoSpace-Regular.ttf, a modified subset of
/// Roboto (see THIRD-PARTY-NOTICES.md), maps these characters but has no space glyph, so HarfBuzz deletes them on every
/// platform, as Apple Color Emoji does on macOS.
/// </summary>
[TestClass]
[RunsOnUIThread]
public class Given_Text_EmptyShapingRun
{
	private const string NoSpaceFont = "ms-appx:///Uno.UI.RuntimeTests/Assets/Fonts/UnoNoSpace-Regular.ttf#Uno No Space";

	[TestMethod]
	[DataRow("200D", DisplayName = "Zero width joiner")]
	[DataRow("200C", DisplayName = "Zero width non-joiner")]
	[DataRow("FE0F", DisplayName = "Emoji variation selector")]
	[DataRow("FE0E", DisplayName = "Text variation selector")]
	[DataRow("2060", DisplayName = "Word joiner")]
	[DataRow("00AD", DisplayName = "Soft hyphen")]
	[DataRow("200F", DisplayName = "Right-to-left mark")]
	[DataRow("E007F", DisplayName = "Cancel tag")]
	[GitHubWorkItem("https://github.com/unoplatform/uno/issues/27039")]
	public async Task When_Text_Ends_In_A_Character_Shaped_To_Nothing(string codepoint)
	{
		var ignorable = FromHex(codepoint);
		await LoadNoSpaceFont();

		foreach (var text in new[] { "ab" + ignorable, ignorable, "a" + ignorable + "\nb", "ab " + ignorable + ignorable })
		{
			foreach (var wrapping in new[] { TextWrapping.NoWrap, TextWrapping.Wrap })
			{
				var context = $"{Describe(text)} {wrapping}";

				var textBlock = new TextBlock { FontFamily = new FontFamily(NoSpaceFont), TextWrapping = wrapping, Text = text };
				await LayOut(textBlock, context);
				var width = textBlock.ActualWidth;

				if (text == "ab" + ignorable && wrapping is TextWrapping.NoWrap)
				{
					// The deleted character takes no width.
					var reference = new TextBlock { FontFamily = new FontFamily(NoSpaceFont), Text = "ab" };
					await LayOut(reference, "reference");
					Assert.IsTrue(reference.ActualWidth > 0, "reference");
					Assert.AreEqual(reference.ActualWidth, width, 0.01, context);
				}

				await LayOut(new TextBox { FontFamily = new FontFamily(NoSpaceFont), TextWrapping = wrapping, Text = text }, "TextBox " + context);

				var richEditBox = new RichEditBox { FontFamily = new FontFamily(NoSpaceFont), TextWrapping = wrapping };
				richEditBox.Document.SetText(TextSetOptions.None, text);
				await LayOut(richEditBox, "RichEditBox " + context);

				var richTextBlock = new RichTextBlock { FontFamily = new FontFamily(NoSpaceFont), TextWrapping = wrapping };
				var paragraph = new Paragraph();
				paragraph.Inlines.Add(new Run { Text = text });
				richTextBlock.Blocks.Add(paragraph);
				await LayOut(richTextBlock, "RichTextBlock " + context);
			}
		}
	}

	[TestMethod]
	[DataRow("200D", DisplayName = "Zero width joiner")]
	[DataRow("FE0F", DisplayName = "Emoji variation selector")]
	[DataRow("00AD", DisplayName = "Soft hyphen")]
	[DataRow("E007F", DisplayName = "Cancel tag")]
	[GitHubWorkItem("https://github.com/unoplatform/uno/issues/27039")]
	[PlatformSensitive]
	public async Task When_A_Character_Is_Shaped_To_Nothing_It_Draws_Nothing(string codepoint)
	{
		var ignorable = FromHex(codepoint);
		await LoadNoSpaceFont();

		// The font has no space glyph, so nothing visible may stand in for the deleted character, at the end or in the middle.
		var expected = await Render("ab");
		Assert.IsTrue(await ImageAssert.AreRenderTargetBitmapsEqualAsync(expected, await Render("ab" + ignorable)), "At the end of the text");
		Assert.IsTrue(await ImageAssert.AreRenderTargetBitmapsEqualAsync(expected, await Render("a" + ignorable + "b")), "In the middle of the text");
	}

	[TestMethod]
	[DataRow("200D", DisplayName = "Zero width joiner")]
	[DataRow("FE0F", DisplayName = "Emoji variation selector")]
	[DataRow("00AD", DisplayName = "Soft hyphen")]
	[GitHubWorkItem("https://github.com/unoplatform/uno/issues/27039")]
	public async Task When_A_Character_Shaped_To_Nothing_Is_In_The_Middle_The_Next_Character_Keeps_Its_Place(string codepoint)
	{
		await LoadNoSpaceFont();

		// The character takes no width and stays out of the next character's position: the "b" starts where it does in "ab".
		var reference = new TextBlock { FontFamily = new FontFamily(NoSpaceFont), Text = "ab" };
		await LayOut(reference, "reference");
		var startOfB = reference.ParsedText.GetRectForIndex(1).X;
		Assert.IsTrue(startOfB > 0, "reference");

		var textBlock = new TextBlock { FontFamily = new FontFamily(NoSpaceFont), Text = "a" + FromHex(codepoint) + "b" };
		await LayOut(textBlock, "TextBlock");

		var character = textBlock.ParsedText.GetRectForIndex(1);
		var next = textBlock.ParsedText.GetRectForIndex(2);
		Assert.AreEqual(startOfB, next.X, 0.01, "The next character starts where it does without the character.");
		Assert.IsTrue(next.Width > 0, "The next character keeps its width.");
		Assert.IsTrue(character.Right <= next.X + 0.01, $"The character ({character}) extends into the next one ({next}).");
	}

	[TestMethod]
	[DataRow("1F468 200D", DisplayName = "Emoji and a joiner")]
	[DataRow("1F468 200D 1F469 200D", DisplayName = "Two emoji and a joiner")]
	[DataRow("31 FE0F", DisplayName = "Keycap without its enclosing mark")]
	[DataRow("1F1FA", DisplayName = "Half a regional indicator pair")]
	[DataRow("301", DisplayName = "Combining mark without a base")]
	[DataRow("D83D", DisplayName = "Unpaired high surrogate")]
	[DataRow("DC68", DisplayName = "Unpaired low surrogate")]
	[GitHubWorkItem("https://github.com/unoplatform/uno/issues/27039")]
	public async Task When_Text_Ends_In_A_Cut_Sequence(string codepoints)
	{
		var sequence = FromHex(codepoints);

		foreach (var text in new[] { "0" + sequence, sequence, "0" + sequence + "\n1" })
		{
			foreach (var wrapping in new[] { TextWrapping.NoWrap, TextWrapping.Wrap })
			{
				var context = $"{Describe(text)} {wrapping}";
				await LayOut(new TextBlock { TextWrapping = wrapping, Text = text }, "TextBlock " + context);
				await LayOut(new TextBox { TextWrapping = wrapping, Text = text }, "TextBox " + context);
			}
		}
	}

	[TestMethod]
	[GitHubWorkItem("https://github.com/unoplatform/uno/issues/27039")]
	public async Task When_Width_Changes_The_Reused_Shaping_Keeps_The_Empty_Run()
	{
		await LoadNoSpaceFont();

		// The second and third layouts reuse the shaping of the first.
		var textBlock = new TextBlock { FontFamily = new FontFamily(NoSpaceFont), TextWrapping = TextWrapping.Wrap, Text = "ab ab" + FromHex("200D") };
		await LayOut(textBlock, "first");
		var height = textBlock.ActualHeight;

		textBlock.Width = 5;
		await LayOut(textBlock, "narrow");
		Assert.IsTrue(textBlock.ActualHeight > height, "The narrow layout should wrap.");

		textBlock.Width = double.NaN;
		await LayOut(textBlock, "wide again");
		Assert.AreEqual(height, textBlock.ActualHeight, 0.01);
	}

	private static async Task<RenderTargetBitmap> Render(string text)
	{
		var host = new Border
		{
			Width = 200,
			Height = 60,
			Background = new SolidColorBrush(Microsoft.UI.Colors.White),
			Child = new TextBlock { FontFamily = new FontFamily(NoSpaceFont), FontSize = 40, Foreground = new SolidColorBrush(Microsoft.UI.Colors.Black), Text = text },
		};
		await LayOut(host, Describe(text));

		var bitmap = new RenderTargetBitmap();
		await bitmap.RenderAsync(host);
		return bitmap;
	}

	private static async Task LoadNoSpaceFont()
		=> Assert.IsTrue(await FontFamilyHelper.PreloadAsync(new FontFamily(NoSpaceFont), FontWeights.Normal, global::Windows.UI.Text.FontStretch.Normal, global::Windows.UI.Text.FontStyle.Normal), "The test font failed to load.");

	private static async Task LayOut(FrameworkElement element, string context)
	{
		try
		{
			WindowHelper.WindowContent = element;
			// Measured directly first, so a layout exception surfaces here rather than as an element that never loads.
			element.Measure(new Size(1000, 1000));
			await WindowHelper.WaitForLoaded(element, x => x.IsLoaded);
			element.UpdateLayout();
			await WindowHelper.WaitForIdle();
			element.Measure(new Size(5, 1000));
			element.Measure(new Size(1000, 1000));
		}
		catch (Exception e)
		{
			throw new AssertFailedException($"{context}: {e}", e);
		}
	}

	private static string FromHex(string codepoints)
	{
		var result = "";
		foreach (var part in codepoints.Split(' '))
		{
			var value = int.Parse(part, NumberStyles.HexNumber, CultureInfo.InvariantCulture);
			// A lone surrogate isn't a code point: keep it as the single UTF-16 unit.
			result += value is >= 0xD800 and <= 0xDFFF ? ((char)value).ToString() : char.ConvertFromUtf32(value);
		}

		return result;
	}

	private static string Describe(string text)
	{
		var result = "";
		foreach (var c in text)
		{
			result += ((int)c).ToString("X4", CultureInfo.InvariantCulture) + " ";
		}

		return result.TrimEnd();
	}
}
#endif
