#nullable enable

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Uno.UI.Composition.Drawing;
using Uno.UI.RuntimeTests.Helpers;
using Windows.UI.Text;
using static Private.Infrastructure.TestServices;

namespace Uno.UI.RuntimeTests.Tests.Windows_UI_Xaml_Controls;

[TestClass]
[RunsOnUIThread]
public class Given_TextBlock_EmojiFallback
{
	[TestMethod]
	public void When_Emoji_Fallback_Is_Triggered_By_Bases_Not_Sequence_Controls()
	{
		Assert.IsTrue(NotoFontFallbackService.IsEmojiCodepoint(0x1F469)); // woman
		Assert.IsTrue(NotoFontFallbackService.IsEmojiCodepoint(0x1F3FD)); // medium skin tone
		Assert.IsTrue(NotoFontFallbackService.IsEmojiCodepoint(0x20E3)); // keycap
		Assert.IsFalse(NotoFontFallbackService.IsEmojiCodepoint('1'));
		Assert.IsFalse(NotoFontFallbackService.IsEmojiCodepoint(0x200D)); // ZWJ
		Assert.IsFalse(NotoFontFallbackService.IsEmojiCodepoint(0xFE0F)); // emoji variation selector
	}

	[TestMethod]
	// Emoji_Presentation=No (emoji-data.txt): monochrome unless U+FE0F asks for the emoji form, as with DirectWrite.
	[DataRow(0x26A0, false, DisplayName = "U+26A0 warning sign")]
	[DataRow(0x25B6, false, DisplayName = "U+25B6 play button")]
	[DataRow(0x2764, false, DisplayName = "U+2764 heavy black heart")]
	[DataRow(0x270F, false, DisplayName = "U+270F pencil")]
	[DataRow(0x1F170, false, DisplayName = "U+1F170 A button")]
	[DataRow(0x1F321, false, DisplayName = "U+1F321 thermometer")]
	[DataRow(0x1F441, false, DisplayName = "U+1F441 eye")]
	[DataRow(0x1F5D1, false, DisplayName = "U+1F5D1 wastebasket")]
	[DataRow(0x1F6F3, false, DisplayName = "U+1F6F3 passenger ship")]
	// Emoji_Presentation=Yes.
	[DataRow(0x231A, true, DisplayName = "U+231A watch")]
	[DataRow(0x2705, true, DisplayName = "U+2705 check mark button")]
	[DataRow(0x1F1E8, true, DisplayName = "U+1F1E8 regional indicator C")]
	[DataRow(0x1F3FD, true, DisplayName = "U+1F3FD medium skin tone")]
	[DataRow(0x1F440, true, DisplayName = "U+1F440 eyes")]
	[DataRow(0x1F600, true, DisplayName = "U+1F600 grinning face")]
	[DataRow(0x1FAE9, true, DisplayName = "U+1FAE9 Unicode 17 emoji")]
	public void When_Emoji_Then_Default_Presentation_Is_From_Unicode_Data(int codepoint, bool defaultsToEmoji)
	{
		Assert.IsTrue(NotoFontFallbackService.IsEmojiCodepoint(codepoint));
		Assert.AreEqual(defaultsToEmoji, NotoFontFallbackService.IsDefaultEmojiPresentation(codepoint));
	}

	[TestMethod]
	public void When_Emoji_Tables_Then_Sorted_And_Presentation_Is_Covered()
	{
		AssertSortedRanges(EmojiFallbackData.Coverage);
		AssertSortedRanges(EmojiFallbackData.DefaultEmojiPresentation);

		var presentation = EmojiFallbackData.DefaultEmojiPresentation;
		for (var i = 0; i < presentation.Length; i += 2)
		{
			for (var codepoint = presentation[i]; codepoint < presentation[i + 1]; codepoint++)
			{
				Assert.IsTrue(NotoFontFallbackService.IsEmojiCodepoint(codepoint), $"U+{codepoint:X4} defaults to emoji but doesn't start emoji fallback.");
			}
		}

		static void AssertSortedRanges(ReadOnlySpan<int> ranges)
		{
			Assert.AreEqual(0, ranges.Length % 2);
			for (var i = 0; i < ranges.Length; i += 2)
			{
				Assert.IsLessThan(ranges[i + 1], ranges[i]);
				if (i > 0)
				{
					Assert.IsLessThan(ranges[i], ranges[i - 1], $"Ranges overlap or touch at U+{ranges[i]:X4}.");
				}
			}
		}
	}

	[TestMethod]
	[PlatformCondition(ConditionMode.Include, RuntimeTestPlatforms.SkiaWasm)]
	public async Task When_Emoji_Font_Loaded_Then_Coverage_Matches_Its_Cmap()
	{
		var font = (await GetEmojiFont(16)).FontHandle;

		// The font's codepoints that only occur inside sequences, which don't start fallback by themselves.
		static bool IsSequenceOnly(int codepoint)
			=> codepoint is ' ' or '#' or '*' or (>= '0' and <= '9') or 0x200D or (>= 0xE0020 and <= 0xE007F) or (>= 0xE000 and <= 0xF8FF);

		var mismatches = new List<string>();
		foreach (var (start, end) in new[] { (0, 0x20000), (0xE0000, 0xE0080) })
		{
			for (var codepoint = start; codepoint < end; codepoint++)
			{
				var inFont = font.ContainsGlyph(codepoint);
				var inTable = NotoFontFallbackService.IsEmojiCodepoint(codepoint);
				if (inTable != (inFont && !IsSequenceOnly(codepoint)))
				{
					mismatches.Add($"U+{codepoint:X4} (font {inFont}, table {inTable})");
				}
			}
		}

		Assert.AreEqual(0, mismatches.Count, string.Join(", ", mismatches.Take(20)));
	}

	[TestMethod]
	[PlatformCondition(ConditionMode.Include, RuntimeTestPlatforms.SkiaWasm)]
	public async Task When_Emoji_Fallback_Loads_Shapes_And_Renders_Zwj_Cluster()
	{
		const string emoji = "\U0001F469\U0001F3FD\u200D\U0001F4BB"; // woman technologist, medium skin tone
		var textBlock = new TextBlock { FontSize = 48, Text = emoji };
		var host = new Border { Width = 180, Height = 90, Background = new SolidColorBrush(Microsoft.UI.Colors.White), Child = textBlock };
		try
		{
			await UITestHelper.Load(host);

			var details = await GetEmojiFont((float)textBlock.FontSize);
			Assert.AreEqual(EmojiFallbackData.FontFamily, details.FontHandle.FamilyName);

			var glyphRun = details.FontHandle.Shape(emoji, TextDirection.LeftToRight);
			Assert.AreEqual(1, glyphRun.Count, "The skin-tone ZWJ sequence should shape as one emoji glyph.");

			// The text may have been laid out before the font resolved; its arrival must re-lay it out with the color font.
			var chromaticPixels = 0;
			for (var attempt = 0; attempt < 50 && chromaticPixels <= 20; attempt++)
			{
				await WindowHelper.WaitForIdle();
				chromaticPixels = CountColorPixels(await UITestHelper.ScreenShot(host));
				await Task.Delay(100);
			}

			Assert.IsGreaterThan(20, chromaticPixels, "COLRv1 rendering should produce colored pixels rather than a monochrome tofu box.");
		}
		finally
		{
			WindowHelper.WindowContent = null;
		}
	}

	private static async Task<Microsoft.UI.Xaml.Documents.TextFormatting.FontDetails> GetEmojiFont(float fontSize)
	{
		var details = await Microsoft.UI.Xaml.Documents.TextFormatting.FontDetailsCache.GetFontForCodepoint(
			0x1F600,
			fontSize,
			new FontWeight(400),
			FontStretch.Normal,
			FontStyle.Normal);
		Assert.IsNotNull(details, "The WASM fallback service should load Noto COLRv1 on first emoji use.");
		return details;
	}

	private static int CountColorPixels(RawBitmap bitmap)
	{
		var count = 0;
		for (var y = 0; y < bitmap.Height; y++)
		{
			for (var x = 0; x < bitmap.Width; x++)
			{
				var pixel = bitmap.GetPixel(x, y);
				var maximum = Math.Max(pixel.R, Math.Max(pixel.G, pixel.B));
				var minimum = Math.Min(pixel.R, Math.Min(pixel.G, pixel.B));
				if (pixel.A > 200 && maximum - minimum > 24)
				{
					count++;
				}
			}
		}

		return count;
	}

}
