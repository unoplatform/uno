#nullable enable

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Documents;
using Microsoft.UI.Xaml.Documents.TextFormatting;
using Microsoft.UI.Xaml.Media;
using Uno.UI.Composition.Drawing;
using Uno.UI.Composition.Managed;
using Uno.UI.Composition.Skia;
using Uno.UI.RuntimeTests.Helpers;
using Windows.UI.Text;
using static Private.Infrastructure.TestServices;

namespace Uno.UI.RuntimeTests.Tests.Windows_UI_Xaml_Controls;

// Colour emoji in the browser come from a fallback font fetched on first use. The text is drawn in pure blue on white, so a
// monochrome glyph (or a missing-glyph box) only has pixels between the two, and any other pixel comes from a colour glyph
// (U+1F440 EYES is mostly black and white). Never exact colours or positions, which depend on the font's version.
[TestClass]
[RunsOnUIThread]
[PlatformCondition(ConditionMode.Include, RuntimeTestPlatforms.Wasm)]
public class Given_EmojiRendering
{
	private const double FontSize = 32;
	private const int ColorPixelThreshold = 40;
	private const int RenderTimeoutMs = 3000;
	private static readonly Windows.UI.Color TextColor = Microsoft.UI.Colors.Blue;

	public enum Host
	{
		TextBlock,
		TextBlockRtl,
		Button,
		MenuFlyoutItem,
		TextBox,
	}

	/// <summary>
	/// Named rather than passed literally: a test name travels through the test-results XML, which can't carry an unpaired
	/// surrogate.
	/// </summary>
	public enum SurrogateSample
	{
		LoneHighAtEnd,
		LoneLowAtStart,
		PairSplitAcrossRuns,
	}

	[TestMethod]
	[DataRow("\U0001F44D", DisplayName = "thumbs up")]
	[DataRow("\U0001F440", DisplayName = "eyes")]
	[DataRow("\U0001F355", DisplayName = "pizza")]
	[DataRow("\U0001F600", DisplayName = "grinning face")]
	[DataRow("\u2764\uFE0F", DisplayName = "heart + FE0F")]
	[DataRow("\u270F\uFE0F", DisplayName = "pencil + FE0F")]
	[DataRow("\U0001F5D1\uFE0F", DisplayName = "wastebasket + FE0F")]
	[DataRow("\U0001F44D\U0001F3FD", DisplayName = "thumbs up, medium skin tone")]
	[DataRow("\U0001F468\u200D\U0001F469\u200D\U0001F467", DisplayName = "family ZWJ sequence")]
	[DataRow("\U0001F1E8\U0001F1E6", DisplayName = "flag of Canada")]
	[DataRow("1\uFE0F\u20E3", DisplayName = "keycap 1")]
	[DataRow("\U0001F600\uFE0E", DisplayName = "grinning face + FE0E, which no text font has")]
	[DataRow("\U0001F44D 3", DisplayName = "thumbs up 3")]
	[DataRow("\U0001F440 Eyes", DisplayName = "eyes label")]
	[DataRow("\u270F\uFE0F Edit", DisplayName = "pencil label")]
	[DataRow("\U0001F5D1\uFE0F Delete", DisplayName = "wastebasket label")]
	[DataRow("abc \U0001F600 def", DisplayName = "between Latin words")]
	[DataRow("\u05E9\u05DC\u05D5\u05DD \U0001F600 \u05E2\u05D5\u05DC\u05DD", DisplayName = "between Hebrew words")]
	[DataRow("\u0645\u0631\u062D\u0628\u0627 \U0001F600 \u0639\u0627\u0644\u0645", DisplayName = "between Arabic words")]
	public async Task When_Emoji_Then_Rendered_In_Color(string text)
	{
		await LoadEmojiFont();
		foreach (var host in Enum.GetValues<Host>())
		{
			var colorPixels = await WaitForColorPixels(host, text, expectColor: true);
			Assert.IsGreaterThan(ColorPixelThreshold, colorPixels, $"{host}: '{Describe(text)}' should render colour pixels.");
		}
	}

	[TestMethod]
	[DataRow("\u2764", DisplayName = "heart")]
	[DataRow("\u270F", DisplayName = "pencil")]
	[DataRow("\u26A0", DisplayName = "warning sign")]
	[DataRow("\u25B6", DisplayName = "play button")]
	[DataRow("\U0001F5D1", DisplayName = "wastebasket")]
	[DataRow("\u27A4", DisplayName = "arrowhead")]
	[DataRow("\u25B2", DisplayName = "up triangle")]
	[DataRow("\u25BC", DisplayName = "down triangle")]
	[DataRow("\u266B", DisplayName = "beamed eighth notes")]
	[DataRow("\u2764\uFE0E", DisplayName = "heart + FE0E")]
	[DataRow("\u2615\uFE0E", DisplayName = "hot beverage + FE0E")]
	[DataRow("\u2648\uFE0E", DisplayName = "Aries + FE0E")]
	public async Task When_Text_Presentation_Then_Not_Color(string text)
	{
		// Load the colour font first, so a monochrome result can't come from it not being there yet.
		await LoadEmojiFont();

		// A text font that has the symbol, rather than a missing-glyph box, which would pass the pixel check too.
		var codepoint = char.ConvertToUtf32(text, 0);
		var textFont = text.EndsWith('\uFE0E')
			? await FontDetailsCache.GetTextPresentationFontForCodepoint(codepoint, (float)FontSize, new FontWeight(400), FontStretch.Normal, FontStyle.Normal)
			: await FontDetailsCache.GetFontForCodepoint(codepoint, (float)FontSize, new FontWeight(400), FontStretch.Normal, FontStyle.Normal);
		Assert.IsNotNull(textFont, $"No font for U+{codepoint:X4}.");
		Assert.AreNotEqual(EmojiFallbackData.FontFamily, textFont.FontHandle.FamilyName, $"U+{codepoint:X4} should get a text font.");
		Assert.IsTrue(textFont.FontHandle.ContainsGlyph(codepoint));

		foreach (var host in new[] { Host.TextBlock, Host.Button })
		{
			var colorPixels = await WaitForColorPixels(host, text, expectColor: false);
			Assert.IsLessThan(ColorPixelThreshold / 4, colorPixels, $"{host}: '{Describe(text)}' should stay monochrome text.");
		}
	}

	[TestMethod]
	[DataRow("\U0001F468\u200D\U0001F469\u200D\U0001F467", DisplayName = "family ZWJ sequence")]
	[DataRow("\U0001F44D\U0001F3FD", DisplayName = "thumbs up, medium skin tone")]
	[DataRow("1\uFE0F\u20E3", DisplayName = "keycap 1")]
	public async Task When_Emoji_Sequence_Then_Laid_Out_As_One_Glyph(string sequence)
	{
		// Split into several shaping runs, a sequence would draw its parts side by side.
		await LoadEmojiFont();
		var single = new TextBlock { Text = "\U0001F600", FontSize = FontSize };
		var whole = new TextBlock { Text = sequence, FontSize = FontSize };
		try
		{
			await UITestHelper.Load(new StackPanel { Children = { single, whole } });
			await UITestHelper.WaitFor(
				() => single.ActualWidth > 0 && whole.ActualWidth < single.ActualWidth * 1.5,
				RenderTimeoutMs,
				$"'{Describe(sequence)}' is {whole.ActualWidth} wide, one emoji {single.ActualWidth}.");
		}
		finally
		{
			WindowHelper.WindowContent = null;
		}
	}

	[TestMethod]
	[DataRow("\U0001F44D\U0001F3FD", DisplayName = "thumbs up, medium skin tone")]
	[DataRow("\U0001F468\u200D\U0001F469\u200D\U0001F467", DisplayName = "family ZWJ sequence")]
	[DataRow("\U0001F1E8\U0001F1E6", DisplayName = "flag")]
	public async Task When_App_Font_Is_A_Colour_Emoji_Font_Then_A_Sequence_Stays_In_It_And_Nothing_Is_Downloaded(string sequence)
	{
		// The app's own copy of Noto Color Emoji, named in FontFamily: the sequence is drawn whole from it, in colour, and the
		// fallback's emoji font isn't asked for.
		var requests = UseFallbackService();
		var (family, folder) = await WriteLocalFont("Noto-COLRv1.ttf", await GetEmojiFontBytes());
		try
		{
			Assert.IsTrue(await Preload(family), "The app's font loads.");
			var single = new TextBlock { Text = "\U0001F600", FontFamily = new FontFamily(family), FontSize = FontSize, Foreground = new SolidColorBrush(TextColor) };
			var whole = new TextBlock { Text = sequence, FontFamily = new FontFamily(family), FontSize = FontSize, Foreground = new SolidColorBrush(TextColor) };
			await UITestHelper.Load(new StackPanel { Background = new SolidColorBrush(Microsoft.UI.Colors.White), Children = { single, whole } });
			await UITestHelper.WaitFor(
				() => single.ActualWidth > 0 && whole.ActualWidth < single.ActualWidth * 1.5,
				RenderTimeoutMs,
				$"'{Describe(sequence)}' is {whole.ActualWidth} wide, one emoji {single.ActualWidth}.");

			Assert.IsGreaterThan(ColorPixelThreshold, await WaitForColorPixels(whole));
			Assert.AreEqual(0, requests.Count(requested => requested == EmojiFallbackData.FontFamily), string.Join(", ", requests));
		}
		finally
		{
			RestoreFallbackService();
			await folder.DeleteAsync(Windows.Storage.StorageDeleteOption.PermanentDelete);
		}
	}

	[TestMethod]
	[DataRow("\U0001F44D\U0001F3FD", DisplayName = "thumbs up, medium skin tone")]
	[DataRow("\U0001F468\u200D\U0001F469\u200D\U0001F467", DisplayName = "family ZWJ sequence")]
	[DataRow("\U0001F1E8\U0001F1E6", DisplayName = "flag")]
	public async Task When_App_Font_Is_A_Monochrome_Emoji_Font_Then_A_Sequence_Stays_In_It_And_Nothing_Is_Downloaded(string sequence)
	{
		// As on WinUI, where a sequence that a monochrome emoji font has is drawn whole from it, next to the single emoji it draws.
		var requests = await UseFallbackService(emojiLoads: true);
		var (family, folder) = await WriteLocalFont("NotoEmoji.ttf", await Download(MonochromeEmojiFontUrl));
		try
		{
			Assert.IsTrue(await Preload(family), "The app's font loads.");
			var single = new TextBlock { Text = "\U0001F600", FontFamily = new FontFamily(family), FontSize = FontSize, Foreground = new SolidColorBrush(TextColor) };
			var whole = new TextBlock { Text = sequence, FontFamily = new FontFamily(family), FontSize = FontSize, Foreground = new SolidColorBrush(TextColor) };
			await UITestHelper.Load(new StackPanel { Background = new SolidColorBrush(Microsoft.UI.Colors.White), Children = { single, whole } });
			await Settle();

			Assert.AreEqual(0, requests.Count, string.Join(", ", requests));
			Assert.IsLessThan(single.ActualWidth * 1.5, whole.ActualWidth, $"'{Describe(sequence)}' is one glyph, like the emoji alone.");
			Assert.IsLessThan(ColorPixelThreshold / 4, CountColorPixels(await UITestHelper.ScreenShot(whole)), "Drawn in the text's colour.");
		}
		finally
		{
			RestoreFallbackService();
			await folder.DeleteAsync(Windows.Storage.StorageDeleteOption.PermanentDelete);
		}
	}

	[TestMethod]
	public async Task When_App_Colour_Font_Lacks_A_Codepoint_Of_The_Sequence_Then_The_Whole_Sequence_Takes_The_Emoji_Font()
	{
		// U+20DD COMBINING ENCLOSING CIRCLE joins U+1F600 in one cluster, and Noto Color Emoji doesn't map it: the app's copy can't
		// draw the sequence, so it goes whole to the fallback's emoji font, not split with U+20DD sent to a text font.
		var requests = await UseFallbackService(emojiLoads: true);
		var (family, folder) = await WriteLocalFont("Noto-COLRv1.ttf", await GetEmojiFontBytes());
		try
		{
			Assert.IsTrue(await Preload(family), "The app's font loads.");
			var text = new TextBlock { Text = "\U0001F600\u20DD", FontFamily = new FontFamily(family), FontSize = FontSize, Foreground = new SolidColorBrush(TextColor) };
			await UITestHelper.Load(new StackPanel { Background = new SolidColorBrush(Microsoft.UI.Colors.White), Children = { text } });
			for (var i = 0; i < 50 && !requests.Contains(EmojiFallbackData.FontFamily); i++)
			{
				await Task.Delay(100);
			}

			await Settle();
			Assert.AreEqual(1, requests.Count(requested => requested == EmojiFallbackData.FontFamily), string.Join(", ", requests));
			Assert.AreEqual(0, requests.Count(requested => requested != EmojiFallbackData.FontFamily), "Not split: " + string.Join(", ", requests));
		}
		finally
		{
			RestoreFallbackService();
			await folder.DeleteAsync(Windows.Storage.StorageDeleteOption.PermanentDelete);
		}
	}

	[TestMethod]
	[DataRow(false, DisplayName = "the emoji font loads")]
	[DataRow(true, DisplayName = "the emoji font can't be had at first")]
	public async Task When_App_Font_Has_A_Symbol_In_Monochrome_Then_U_FE0F_Still_Takes_The_Colour_Emoji_Font(bool pausedFirst)
	{
		// Noto Sans Symbols 2 has U+2764 in monochrome: with U+FE0F, the heart is drawn in colour by the emoji font.
		await UseFallbackService(emojiLoads: true);
		var (family, folder) = await WriteLocalFont("NotoSansSymbols2-Regular.ttf", await Download(FallbackFontMaps.FontWeightsToRawUrls["Noto Sans Symbols 2"]["Regular"]));
		try
		{
			Assert.IsTrue(await Preload(family), "The app's font loads.");
			var heart = new TextBlock { Text = "\u2764\uFE0F", FontFamily = new FontFamily(family), FontSize = FontSize, Foreground = new SolidColorBrush(TextColor) };
			if (pausedFirst)
			{
				// While the emoji font can't be had, the app's font draws the heart, but only until the next layout.
				UseUnreachableHost();
			}

			await UITestHelper.Load(new StackPanel { Background = new SolidColorBrush(Microsoft.UI.Colors.White), Children = { heart } });
			if (pausedFirst)
			{
				await Settle();
				Assert.AreEqual(0, CountColorPixels(await UITestHelper.ScreenShot(heart)));
				UseReachableHost(await GetEmojiFontBytes());
				heart.InvalidateMeasure();
			}

			Assert.IsGreaterThan(ColorPixelThreshold, await WaitForColorPixels(heart));
		}
		finally
		{
			RestoreFallbackService();
			await folder.DeleteAsync(Windows.Storage.StorageDeleteOption.PermanentDelete);
		}
	}

	// Noto Emoji, the monochrome design with the sequences Noto Color Emoji has, at a pinned commit (2 MB).
	private const string MonochromeEmojiFontUrl = "https://raw.githubusercontent.com/google/fonts/b979dba422e445492b0eb9951ac52ee0b4d648c3/ofl/notoemoji/NotoEmoji%5Bwght%5D.ttf";

	private static async Task<byte[]> Download(string url)
	{
		using var bytes = new MemoryStream();
		using var download = await global::Uno.Helpers.AppDataUriEvaluator.ToStream(new Uri(url), CancellationToken.None);
		await download.CopyToAsync(bytes);
		return bytes.ToArray();
	}

	// A font the app reads from its local folder, as FontFamily names it.
	private static async Task<(string Family, Windows.Storage.StorageFolder Folder)> WriteLocalFont(string fileName, byte[] bytes)
	{
		var folder = await Windows.Storage.ApplicationData.Current.LocalFolder.CreateFolderAsync($"EmojiFontTest_{Guid.NewGuid():N}");
		var file = await folder.CreateFileAsync(fileName);
		await Windows.Storage.FileIO.WriteBytesAsync(file, bytes);
		return ($"ms-appdata:///local/{folder.Name}/{fileName}", folder);
	}

	[TestMethod]
	[DataRow("\u00E9\U0001F3FD", "\u00E9", "\U0001F3FD", DisplayName = "accented letter, then a skin tone modifier")]
	[DataRow("\u0416\U0001F3FD", "\u0416", "\U0001F3FD", DisplayName = "Cyrillic letter, then a skin tone modifier")]
	[DataRow("1\U0001F3FD", "1", "\U0001F3FD", DisplayName = "digit, then a skin tone modifier")]
	[DataRow("a\uFE0F", "a", "\uFE0F", DisplayName = "letter, then U+FE0F")]
	[DataRow("1\uFE0F", "1", "\uFE0F", DisplayName = "digit, then U+FE0F without U+20E3")]
	[DataRow("a\u200D\U0001F600", "a\u200D", "\U0001F600", DisplayName = "letter joined by U+200D to an emoji")]
	public async Task When_Sequence_Base_Is_Not_Emoji_Then_It_Stays_In_The_Text_Font(string text, string first, string second)
	{
		// Laid out apart, the two parts are as wide as together; a letter drawn as the emoji font's missing glyph is wider.
		await LoadEmojiFont();
		var whole = new TextBlock { Text = text, FontSize = FontSize };
		var parts = new[] { new TextBlock { Text = first, FontSize = FontSize }, new TextBlock { Text = second, FontSize = FontSize } };
		try
		{
			await UITestHelper.Load(new StackPanel { Children = { whole, parts[0], parts[1] } });
			await UITestHelper.WaitFor(
				() => Math.Abs(whole.ActualWidth - parts[0].ActualWidth - parts[1].ActualWidth) < 1.5,
				RenderTimeoutMs,
				$"'{Describe(text)}' is {whole.ActualWidth} wide, its parts {parts[0].ActualWidth} + {parts[1].ActualWidth}.");
		}
		finally
		{
			WindowHelper.WindowContent = null;
		}
	}

	[TestMethod]
	[DataRow("\U0001F600\u2194", "\U0001F600", DisplayName = "grinning face, then left right arrow")]
	[DataRow("\u2764\uFE0F\u2764", "\u2764\uFE0F", DisplayName = "red heart, then heart")]
	[DataRow("\u2764\u2764\uFE0F", "\u2764\uFE0F", DisplayName = "heart, then red heart")]
	[DataRow("\u2705\u2714", "\u2705", DisplayName = "check mark button, then check mark")]
	public async Task When_Text_Default_Symbol_Follows_Emoji_Then_It_Stays_Monochrome(string text, string emoji)
	{
		// The pair has no more colour than the emoji alone: the symbol is drawn as text, as it is after a space.
		await LoadEmojiFont();
		var alone = await WaitForColorPixels(Host.TextBlock, emoji, expectColor: true);
		var pair = await WaitForColorPixels(Host.TextBlock, text, expectColor: true);
		Assert.IsGreaterThan(ColorPixelThreshold, alone);
		Assert.IsLessThan(alone * 13 / 10, pair, $"'{Describe(text)}' has {pair} colour pixels, '{Describe(emoji)}' alone {alone}.");
	}

	[TestMethod]
	public async Task When_FontFamily_Names_The_Emoji_Font_Then_Emoji_Render_In_Color()
	{
		// Naming the family must not keep it from loading as the fallback later in the session.
		var named = new TextBlock { Text = "abc", FontFamily = new FontFamily(EmojiFallbackData.FontFamily), FontSize = FontSize };
		await UITestHelper.Load(named);
		WindowHelper.WindowContent = null;

		await LoadEmojiFont();
		Assert.IsGreaterThan(ColorPixelThreshold, await WaitForColorPixels(Host.TextBlock, "\U0001F600", expectColor: true));
	}

	[TestMethod]
	[DataRow(EmojiFallbackData.FontFamily)]
	[DataRow("Noto Sans Arabic")]
	public async Task When_FontFamily_Names_A_Fallback_Family_Then_It_Is_Not_Downloaded(string family)
	{
		// Only a preload downloads a fallback family by name; a FontFamily that names one uses it only once it has been downloaded.
		var requests = UseFallbackService();
		try
		{
			await UITestHelper.Load(new TextBlock { Text = "abc", FontFamily = new FontFamily(family), FontSize = FontSize });
			await WindowHelper.WaitForIdle();
			Assert.AreEqual(0, requests.Count, string.Join(", ", requests));
		}
		finally
		{
			RestoreFallbackService();
		}
	}

	[TestMethod]
	public void When_Math_Font_Probed_Then_Nothing_Is_Downloaded()
	{
		// RichEditBox's math content probes Noto Sans Math among other names and keeps only an installed one.
		var requests = UseFallbackService();
		try
		{
			var probe = typeof(Microsoft.UI.Text.RichEditTextDocument).GetMethod("ResolveMathRenderingFontFamilyName", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Static);
			Assert.IsNotNull(probe);
			probe.Invoke(null, null);
			Assert.AreEqual(0, requests.Count, string.Join(", ", requests));
		}
		finally
		{
			RestoreFallbackService();
		}
	}

	[TestMethod]
	public async Task When_Emoji_Font_Preloaded_Then_The_First_Emoji_Asks_For_No_Font()
	{
		var requests = await UseFallbackService(emojiLoads: true);
		try
		{
			Assert.IsTrue(await Preload(EmojiFallbackData.FontFamily));
			CollectionAssert.AreEqual(new[] { EmojiFallbackData.FontFamily }, requests);

			Assert.IsGreaterThan(ColorPixelThreshold, await WaitForColorPixels(Host.TextBlock, "\U0001F600", expectColor: true));
			CollectionAssert.AreEqual(new[] { EmojiFallbackData.FontFamily }, requests, "The emoji found the preloaded font.");
		}
		finally
		{
			RestoreFallbackService();
		}
	}

	[TestMethod]
	[DataRow(false, DisplayName = "one after the other")]
	[DataRow(true, DisplayName = "at the same time")]
	public async Task When_Emoji_Font_Preloaded_Twice_Then_It_Is_Asked_For_Once(bool together)
	{
		var requests = await UseFallbackService(emojiLoads: true);
		try
		{
			if (together)
			{
				var results = await Task.WhenAll(Preload(EmojiFallbackData.FontFamily), Preload(EmojiFallbackData.FontFamily));
				Assert.IsTrue(results.All(loaded => loaded));
			}
			else
			{
				Assert.IsTrue(await Preload(EmojiFallbackData.FontFamily));
				// A cache that forgot the first preload still finds the font loaded.
				FontDetailsCache.ClearForTests();
				Assert.IsTrue(await Preload(EmojiFallbackData.FontFamily));
			}

			CollectionAssert.AreEqual(new[] { EmojiFallbackData.FontFamily }, requests);
		}
		finally
		{
			RestoreFallbackService();
		}
	}

	[TestMethod]
	[DataRow(true, DisplayName = "preload first")]
	[DataRow(false, DisplayName = "emoji first")]
	public async Task When_Emoji_Font_Preloaded_While_An_Emoji_Is_Laid_Out_Then_It_Is_Asked_For_Once(bool preloadFirst)
	{
		var requests = await UseFallbackService(emojiLoads: true);
		try
		{
			Task<bool> preload;
			Task<FontDetails?> emoji;
			if (preloadFirst)
			{
				preload = Preload(EmojiFallbackData.FontFamily);
				emoji = FontDetailsCache.GetFontForCodepoint(0x1F600, (float)FontSize, new FontWeight(400), FontStretch.Normal, FontStyle.Normal);
			}
			else
			{
				emoji = FontDetailsCache.GetFontForCodepoint(0x1F600, (float)FontSize, new FontWeight(400), FontStretch.Normal, FontStyle.Normal);
				preload = Preload(EmojiFallbackData.FontFamily);
			}

			Assert.IsTrue(await preload);
			Assert.IsNotNull(await emoji);
			CollectionAssert.AreEqual(new[] { EmojiFallbackData.FontFamily }, requests);
		}
		finally
		{
			RestoreFallbackService();
		}
	}

	[TestMethod]
	public async Task When_Fallback_Is_Swapped_While_Two_Sizes_Wait_For_One_Download_Then_The_Emoji_Font_Still_Loads()
	{
		// Each test swaps the fallback at its start, which can fall between two sizes resuming from one download: the second
		// must not read bytes the first has already let go of, and no later lookup may keep the failure.
		var bytes = await GetEmojiFontBytes();
		TaskCompletionSource? gate = null;
		var first = NotoFontFallbackService.Create(async (_, _, _, _, _) =>
		{
			if (gate is { } wait)
			{
				await wait.Task;
			}

			return new MemoryStream((byte[])bytes.Clone(), 0, bytes.Length, writable: false, publiclyVisible: true);
		});
		var next = NotoFontFallbackService.Create((_, _, _, _, _) => Task.FromResult<Stream?>(new MemoryStream(bytes, writable: false)));
		static Task<FontDetails?> Emoji(float size) => FontDetailsCache.GetFontForCodepoint(0x1F600, size, new FontWeight(400), FontStretch.Normal, FontStyle.Normal);
		FontFallback.SetFallbackServiceForTests(first);
		FontDetailsCache.ClearForTests();
		try
		{
			// Fonts from an earlier download are collected, so both sizes below wait for a new one.
			Assert.IsNotNull(await Emoji(20f));
			for (var i = 0; i < 5; i++)
			{
				await Task.Delay(50);
				GC.Collect();
				GC.WaitForPendingFinalizers();
			}

			gate = new();
			FontFallback.SetFallbackServiceForTests(first);
			FontDetailsCache.ClearForTests();

			async Task FirstSizeThenSwap()
			{
				await Emoji(21f);
				FontFallback.SetFallbackServiceForTests(next);
				FontDetailsCache.ClearForTests();
			}

			var firstSize = FirstSizeThenSwap();
			var secondSize = Emoji(22f);
			gate.SetResult();
			await firstSize;
			var onNext = await Emoji(23f);
			await secondSize;
			var onNextLater = await Emoji(24f);
			FontFallback.SetFallbackServiceForTests(first);
			FontDetailsCache.ClearForTests();
			var onFirstAgain = await Emoji(25f);

			Assert.IsNotNull(onNext, "The next fallback should load the font.");
			Assert.IsNotNull(onNextLater, "The next fallback should still load the font after the second size resumed.");
			Assert.IsNotNull(onFirstAgain, "The first fallback should load the font again.");
		}
		finally
		{
			RestoreFallbackService();
		}
	}

	[TestMethod]
	public async Task When_Emoji_Font_Preload_Fails_Then_It_Reports_False_And_Is_Not_Asked_For_Again()
	{
		var requests = await UseFallbackService(emojiLoads: false);
		try
		{
			Assert.IsFalse(await Preload(EmojiFallbackData.FontFamily));
			Assert.IsFalse(await Preload(EmojiFallbackData.FontFamily));

			// An emoji then falls back as without a preload: the emoji font isn't asked for again.
			await FontDetailsCache.GetFontForCodepoint(0x1F600, (float)FontSize, new FontWeight(400), FontStretch.Normal, FontStyle.Normal);
			Assert.AreEqual(1, requests.Count(family => family == EmojiFallbackData.FontFamily), string.Join(", ", requests));
		}
		finally
		{
			RestoreFallbackService();
		}
	}

	[TestMethod]
	public async Task When_Preloaded_Before_A_Font_Provider_Is_Registered_Then_It_Reports_False()
	{
		// As in Program.cs before the host is built: no provider yet, so the call says so rather than throw or wait.
		var registered = FontProvider.Current;
		Task<bool> preload;
		try
		{
			FontProvider.Current = null!;
			preload = Preload(EmojiFallbackData.FontFamily);
		}
		finally
		{
			FontProvider.Current = registered;
		}

		Assert.IsTrue(preload.IsCompleted);
		Assert.IsFalse(await preload);
	}

	[TestMethod]
	[DataRow("\u2615\uFE0E", DisplayName = "hot beverage + FE0E")]
	[DataRow("\u2764\uFE0F", DisplayName = "heart + FE0F")]
	[DataRow("\U0001F44D\U0001F3FD", DisplayName = "thumbs up, medium skin tone")]
	[DataRow("\u2713 \u4E2D", DisplayName = "check mark and ideograph")]
	public async Task When_Provider_Has_Fallback_Off_Then_Text_Asks_For_No_Font(string text)
	{
		var requests = await UseFallbackService(emojiLoads: true);
		var registered = FontProvider.Current;
		FontProvider.Current = SkiaBackend.CreateFontProvider(enableFallback: false);
		try
		{
			await UITestHelper.Load(new TextBlock { Text = text, FontSize = FontSize });
			await Settle();
			Assert.AreEqual(0, requests.Count, string.Join(", ", requests));
		}
		finally
		{
			FontProvider.Current = registered;
			RestoreFallbackService();
		}
	}

	[TestMethod]
	[DataRow(false, DisplayName = "Skia font provider")]
	[DataRow(true, DisplayName = "managed font provider")]
	public async Task When_Provider_Has_Fallback_Off_Then_No_Lookup_Or_Preload_Asks_For_A_Font(bool managed)
	{
		var requests = await UseFallbackService(emojiLoads: true);
		var registered = FontProvider.Current;
		FontProvider.Current = managed ? ManagedBackend.CreateFontProvider(enableFallback: false) : SkiaBackend.CreateFontProvider(enableFallback: false);
		try
		{
			Assert.IsNull(await FontDetailsCache.GetFontForCodepoint(0x1F600, (float)FontSize, new FontWeight(400), FontStretch.Normal, FontStyle.Normal));
			Assert.IsNull(await FontDetailsCache.GetTextPresentationFontForCodepoint(0x2615, (float)FontSize, new FontWeight(400), FontStretch.Normal, FontStyle.Normal));
			Assert.IsFalse(await Preload(EmojiFallbackData.FontFamily), "The family isn't available to the app.");
			Assert.AreEqual(0, requests.Count, string.Join(", ", requests));
		}
		finally
		{
			FontProvider.Current = registered;
			RestoreFallbackService();
		}
	}

	[TestMethod]
	public async Task When_App_Provider_Has_Its_Own_Fallback_Then_It_Decides_For_U_FE0E_Too()
	{
		var requests = await UseFallbackService(emojiLoads: true);
		var registered = FontProvider.Current;
		var own = registered.GetDefaultFont(new FontWeight(400), FontStretch.Normal, FontStyle.Normal, (float)FontSize);
		var provider = new AppFontProvider(registered) { MatchCharacter = codepoint => codepoint == 0x2615 ? new(own) : default };
		FontProvider.Current = provider;
		try
		{
			var font = await FontDetailsCache.GetTextPresentationFontForCodepoint(0x2615, (float)FontSize, new FontWeight(400), FontStretch.Normal, FontStyle.Normal);
			Assert.AreSame(own, font?.FontHandle);
			Assert.AreEqual(0, requests.Count, string.Join(", ", requests));
		}
		finally
		{
			FontProvider.Current = registered;
			RestoreFallbackService();
		}
	}

	[TestMethod]
	public async Task When_App_Provider_Wraps_The_Built_In_One_Then_U_FE0E_And_Preload_Still_Use_The_Fallback()
	{
		// The wrapper the custom fonts article shows.
		var requests = await UseFallbackService(emojiLoads: true);
		var registered = FontProvider.Current;
		FontProvider.Current = new AppFontProvider(registered);
		try
		{
			// No text family loads here, so the text fonts are asked for first and the emoji font last.
			var font = await FontDetailsCache.GetTextPresentationFontForCodepoint(0x2615, (float)FontSize, new FontWeight(400), FontStretch.Normal, FontStyle.Normal);
			Assert.AreEqual(EmojiFallbackData.FontFamily, font?.FontHandle.FamilyName);
			Assert.IsGreaterThan(1, requests.Count, string.Join(", ", requests));
			Assert.AreEqual(EmojiFallbackData.FontFamily, requests[^1], string.Join(", ", requests));

			requests = await UseFallbackService(emojiLoads: true);
			Assert.IsTrue(await Preload(EmojiFallbackData.FontFamily));
			CollectionAssert.AreEqual(new[] { EmojiFallbackData.FontFamily }, requests);
		}
		finally
		{
			FontProvider.Current = registered;
			RestoreFallbackService();
		}
	}

	private sealed class AppFontProvider(IFontProvider inner) : IFontProvider
	{
		public Func<int, ValueTask<IFont?>>? MatchCharacter { get; init; }

		public IFontFile LoadFontFile(Stream stream) => inner.LoadFontFile(stream);

		public IFont? CreateFont(byte[] data, string? familyNameHint, FontWeight weight, FontStretch stretch, FontStyle style, float fontSize)
			=> inner.CreateFont(data, familyNameHint, weight, stretch, style, fontSize);

		public IFont? MatchFamily(string familyName, FontWeight weight, FontStretch stretch, FontStyle style, float fontSize)
			=> inner.MatchFamily(familyName, weight, stretch, style, fontSize);

		public ValueTask<IFont?> MatchFamilyAsync(string familyName, FontWeight weight, FontStretch stretch, FontStyle style, float fontSize)
			=> inner.MatchFamilyAsync(familyName, weight, stretch, style, fontSize);

		public async ValueTask<IFont?> MatchCharacterAsync(int codepoint, FontWeight weight, FontStretch stretch, FontStyle style, float fontSize)
		{
			// An app's provider can look elsewhere first, so the call to the built-in fallback resumes later.
			await Task.Yield();
			return await (MatchCharacter is { } match ? match(codepoint) : FontFallback.MatchCharacterAsync(this, codepoint, weight, stretch, style, fontSize));
		}

		public IFont GetDefaultFont(FontWeight weight, FontStretch stretch, FontStyle style, float fontSize)
			=> inner.GetDefaultFont(weight, stretch, style, fontSize);
	}

	[TestMethod]
	public async Task When_Unknown_Family_Preloaded_Then_Nothing_Is_Asked_For()
	{
		var requests = UseFallbackService();
		try
		{
			// A name the fallback doesn't know preloads as any other name would.
			await Preload("No Such Family");
			Assert.AreEqual(0, requests.Count, string.Join(", ", requests));
		}
		finally
		{
			RestoreFallbackService();
		}
	}

	[TestMethod]
	[DataRow(false, DisplayName = "no emoji font")]
	[DataRow(true, DisplayName = "the emoji font loads")]
	public async Task When_Host_Unreachable_Then_One_Request_Says_So(bool emojiFontLoads)
	{
		// Offline, or a content security policy that blocks the host: every request fails before reaching it. Two failures in a
		// row say the host is out of reach; the families after them aren't tried (they were 74 for this kind of page). The emoji
		// font and the Arabic text's font are asked for in the same layout pass, before either has failed. The first failure
		// is taken as one dropped request and made again at once: the emoji font's, or the Arabic font's after the emoji
		// font's answer.
		var bytes = emojiFontLoads ? await GetEmojiFontBytes() : null;
		var requests = new List<string>();
		var failuresBefore = FallbackReachability.LoggedForTests;
		var emojiAskedTwice = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
		FontFallback.SetFallbackServiceForTests(NotoFontFallbackService.Create(async (family, _, _, _, _) =>
		{
			await Record(requests, family);
			if (family == EmojiFallbackData.FontFamily)
			{
				if (requests.Count(asked => asked == EmojiFallbackData.FontFamily) == 2)
				{
					emojiAskedTwice.TrySetResult();
				}

				await Task.Delay(1);
			}
			else if (bytes is null)
			{
				// The emoji font's failure is the dropped one: the Arabic font fails once that request has been made again.
				try
				{
					await emojiAskedTwice.Task.WaitAsync(TimeSpan.FromSeconds(10));
				}
				catch (TimeoutException)
				{
				}
			}
			else
			{
				await Task.Delay(200);
			}

			return family == EmojiFallbackData.FontFamily && bytes is not null
				? new MemoryStream(bytes, writable: false)
				: throw Offline();
		}, new FallbackReachability()));
		FontDetailsCache.ClearForTests();
		try
		{
			await UITestHelper.Load(new StackPanel
			{
				Children =
				{
					new TextBlock { Text = "\U0001F468\u200D\U0001F469\u200D\U0001F467 \U0001F1E8\U0001F1E6 1\uFE0F\u20E3 \U0001F44D\U0001F3FD \u2764\uFE0F" },
					new TextBlock { Text = "\u0645\u0631\u062D\u0628\u0627 \u2713 \u2605 \u25B6 \u05E9\u05DC\u05D5\u05DD" },
				},
			});
			for (var i = 0; i < 10; i++)
			{
				await Task.Delay(100);
				await WindowHelper.WaitForIdle();
			}

			AssertUnderRequestCap();
			var textRequests = requests.Where(family => family != EmojiFallbackData.FontFamily).ToList();
			Assert.AreEqual(emojiFontLoads ? 1 : 2, requests.Count(family => family == EmojiFallbackData.FontFamily), string.Join(", ", requests));
			Assert.AreEqual(emojiFontLoads ? 2 : 1, textRequests.Count, string.Join(", ", requests));
			Assert.AreEqual(1, FallbackReachability.LoggedForTests - failuresBefore, "One warning, for the host.");
		}
		finally
		{
			RestoreFallbackService();
		}
	}

	[TestMethod]
	[DataRow(0x200D, DisplayName = "U+200D zero width joiner")]
	[DataRow(0x200C, DisplayName = "U+200C zero width non-joiner")]
	[DataRow(0xFE0F, DisplayName = "U+FE0F variation selector 16")]
	[DataRow(0xE0041, DisplayName = "U+E0041 tag latin capital letter A")]
	[DataRow(0x2060, DisplayName = "U+2060 word joiner")]
	[DataRow(0x00AD, DisplayName = "U+00AD soft hyphen")]
	[DataRow(0x180B, DisplayName = "U+180B Mongolian free variation selector one")]
	public async Task When_Character_Draws_Nothing_Then_No_Font_Is_Requested(int codepoint)
	{
		var requests = new List<string>();
		var SUT = new CoverageTableFontFallbackService(Coverage, Recorder(requests, _ => new MemoryStream(new byte[] { 1 })));

		Assert.IsNull(await SUT.GetFontFamilyForCodepoint(codepoint));
		Assert.AreEqual(0, requests.Count, string.Join(", ", requests));
	}

	[TestMethod]
	public async Task When_One_Font_Is_Missing_Then_The_Next_Family_Is_Tried()
	{
		// A 404 says that one file isn't there, not that the host is out of reach: the walk to the next family stays. The
		// text fonts' download throws with the status, as AppDataUriEvaluator.OpenReadAsync does.
		var requests = new List<string>();
		var reachability = new FallbackReachability();
		var SUT = new CoverageTableFontFallbackService(
			Coverage,
			async (family, _, _, _, ct) =>
			{
				await Record(requests, family);
				return await NotoFontFallbackService.FetchTextFontStream(new Uri("https://fonts.example/" + Uri.EscapeDataString(family)), (_, _) => requests.Count == 1
					? throw new HttpRequestException("Response status code does not indicate success: 404 (Not Found).", null, HttpStatusCode.NotFound)
					: Task.FromResult<Stream>(new MemoryStream(new byte[] { 1 })), TimeSpan.FromSeconds(10), ct);
			},
			reachability);

		var family = await SUT.GetFontFamilyForCodepoint(0x0627).WaitAsync(TimeSpan.FromSeconds(10));
		Assert.AreEqual(2, requests.Count, string.Join(", ", requests));
		Assert.AreEqual(requests[1], family);
		Assert.IsTrue(reachability.CanRequest, "An answer, not a failure to get the file.");
	}

	[TestMethod]
	public async Task When_Host_Answers_With_An_Error_Status_Then_The_Pause_Ends()
	{
		var reachability = new FallbackReachability(static () => Start);
		reachability.ReportFailure("Noto Sans", Offline());
		var SUT = new CoverageTableFontFallbackService(
			Coverage,
			Recorder(new List<string>(), static _ => throw new HttpRequestException("404 (Not Found)", null, HttpStatusCode.NotFound)),
			reachability);

		Assert.IsFalse(await SUT.FetchFontFamily("Noto Sans Math"));
		Assert.IsTrue(reachability.CanRequest, "The host is there, although this one file isn't.");
	}

	[TestMethod]
	public async Task When_Download_Stops_Then_Downloads_Pause_And_The_Family_Is_Asked_Again_Later()
	{
		// A download that stops (here, after its first bytes) didn't return the file. The first one is made again at once; when
		// that one stops too, the walk stops, and the family isn't marked failed: after the pause, it is asked for again.
		var now = Start;
		var requests = new List<string>();
		var reachability = new FallbackReachability(() => now);
		var SUT = new CoverageTableFontFallbackService(
			Coverage,
			async (family, _, _, _, ct) =>
			{
				await Record(requests, family);
				return await NotoFontFallbackService.FetchTextFontStream(new Uri("https://fonts.example/" + Uri.EscapeDataString(family)), (_, _) => Task.FromResult<Stream>(requests.Count <= 2
					? new TricklingThenStalledStream()
					: new MemoryStream(new byte[] { 1 })), TimeSpan.FromMilliseconds(300), ct);
			},
			reachability);

		Assert.IsNull(await SUT.GetFontFamilyForCodepoint(0x0627).WaitAsync(TimeSpan.FromSeconds(10)));
		Assert.IsFalse(reachability.CanRequest);
		Assert.AreEqual(2, requests.Count, "The walk stops at the second failure. " + string.Join(", ", requests));

		now += TimeSpan.FromSeconds(30);
		Assert.IsNotNull(await SUT.GetFontFamilyForCodepoint(0x0627).WaitAsync(TimeSpan.FromSeconds(10)));
		Assert.AreEqual(3, requests.Count, string.Join(", ", requests));
		Assert.AreEqual(1, requests.Distinct().Count(), "The same family, asked for again. " + string.Join(", ", requests));
	}

	[TestMethod]
	public async Task When_A_Text_Font_Downloads_Slowly_Then_It_Arrives()
	{
		// Only a stall fails a download, not its total time: 12 bytes, one every 100 ms, against a 300 ms stall timeout.
		var stream = await NotoFontFallbackService.FetchTextFontStream(
			new Uri("https://fonts.example/NotoSansCJK.otf"),
			(_, _) => Task.FromResult<Stream>(new SlowStream(12, TimeSpan.FromMilliseconds(100))),
			TimeSpan.FromMilliseconds(300),
			CancellationToken.None).WaitAsync(TimeSpan.FromSeconds(10));

		Assert.AreEqual(12, stream!.Length);
	}

	[TestMethod]
	[DataRow("short", DisplayName = "the body ends before the length it gives")]
	[DataRow("not a font", DisplayName = "a complete body that isn't a font")]
	public async Task When_Emoji_Font_Response_Is_Short_Or_Not_A_Font_Then_Only_A_Short_One_Pauses(string body)
	{
		// A body that ends before its length is a download that stopped: made again at once, then downloads pause, and the font
		// is asked for again after the pause. A complete response that isn't a font is the host's answer: no pause, and it isn't asked for again (it fails
		// where it is loaded).
		var bytes = await GetEmojiFontBytes();
		var now = Start;
		var requests = new List<string>();
		var reachability = new FallbackReachability(() => now);
		var SUT = NotoFontFallbackService.Create(async (family, _, _, _, ct) =>
		{
			await Record(requests, family);
			return family == EmojiFallbackData.FontFamily
				? await NotoFontFallbackService.FetchEmojiFontStream((_, _) => Task.FromResult<Stream>(body == "short"
					? new AnnouncedStream(bytes[..(bytes.Length / 2)], bytes.Length)
					: new MemoryStream(new byte[1000], writable: false)), TimeSpan.FromSeconds(10), ct)
				: null;
		}, reachability);

		await SUT.GetFontFamilyForCodepoint(0x1F600).WaitAsync(TimeSpan.FromSeconds(10));
		Assert.AreEqual(body != "short", reachability.CanRequest, "Only a body that ends early pauses downloads.");

		now += TimeSpan.FromSeconds(30);
		await SUT.GetFontFamilyForCodepoint(0x1F603).WaitAsync(TimeSpan.FromSeconds(10));
		Assert.AreEqual(body == "short" ? 3 : 1, requests.Count(family => family == EmojiFallbackData.FontFamily), string.Join(", ", requests));
	}

	// A response whose length says more than its body holds.
	private sealed class AnnouncedStream(byte[] content, long length) : MemoryStream(content, writable: false)
	{
		public override long Length => length;
	}

	[TestMethod]
	public async Task When_Downloads_Are_Paused_Then_A_Lookup_Resolves_At_Once()
	{
		var now = Start;
		var requests = new List<string>();
		var SUT = new CoverageTableFontFallbackService(Coverage, Recorder(requests, _ => throw Offline()), new FallbackReachability(() => now));

		Assert.IsNull(await SUT.GetFontFamilyForCodepoint(0x0627).WaitAsync(TimeSpan.FromSeconds(10)));
		var lookup = SUT.GetFontFamilyForCodepoint(0x2713);
		Assert.IsTrue(lookup.IsCompleted, "Nothing waits.");
		Assert.IsNull(await lookup);
		Assert.AreEqual(2, requests.Count, "The first failure, made again at once, and the one that paused. " + string.Join(", ", requests));
	}

	[TestMethod]
	public async Task When_Downloads_Are_Paused_Then_A_Text_Default_Emoji_Takes_The_Loaded_Emoji_Font()
	{
		// U+2764 asks a text font first: while downloads are paused that resolves at once, and the loaded emoji font draws it.
		var bytes = await GetEmojiFontBytes();
		var requests = new List<string>();
		FontFallback.SetFallbackServiceForTests(NotoFontFallbackService.Create(async (family, _, _, _, _) =>
		{
			await Record(requests, family);
			await Task.Yield();
			return family == EmojiFallbackData.FontFamily ? new MemoryStream(bytes, writable: false) : throw Offline();
		}, new FallbackReachability()));
		FontDetailsCache.ClearForTests();
		try
		{
			await LoadEmojiFont();
			await UITestHelper.Load(new TextBlock { Text = "\u0645\u0631\u062D\u0628\u0627" });
			await Settle();
			WindowHelper.WindowContent = null;

			Assert.IsGreaterThan(ColorPixelThreshold, await WaitForColorPixels(Host.TextBlock, "\u2764", expectColor: true));
		}
		finally
		{
			RestoreFallbackService();
		}
	}

	[TestMethod]
	public async Task When_A_Pause_Has_Run_Out_Then_The_Next_Text_That_Needs_The_Font_Asks_Again()
	{
		// Nothing is scheduled for a pause's end: no text asks during the pause, and the first text, drawn without its emoji, is
		// left as it is once the pause has run out. The next text that needs the font makes the request, and its answer lays the
		// first one out again.
		var bytes = await GetEmojiFontBytes();
		var now = Start;
		var reachable = false;
		var requests = new List<string>();
		FontFallback.SetFallbackServiceForTests(NotoFontFallbackService.Create(async (family, _, _, _, _) =>
		{
			await Record(requests, family);
			await Task.Yield();
			return family == EmojiFallbackData.FontFamily && reachable ? new MemoryStream(bytes, writable: false) : throw Offline();
		}, new FallbackReachability(() => now)));
		FontDetailsCache.ClearForTests();
		try
		{
			var first = new TextBlock { Text = "\U0001F600", FontSize = FontSize, Foreground = new SolidColorBrush(TextColor) };
			var panel = new StackPanel { Background = new SolidColorBrush(Microsoft.UI.Colors.White), Children = { first } };
			await UITestHelper.Load(panel);
			await Settle();
			Assert.AreEqual(0, CountColorPixels(await UITestHelper.ScreenShot(first)), "Drawn without the emoji while unreachable.");
			var asked = requests.Count;

			panel.Children.Add(new TextBlock { Text = "\U0001F603", FontSize = FontSize, Foreground = new SolidColorBrush(TextColor) });
			await Settle();
			Assert.AreEqual(asked, requests.Count, "No request during the pause. " + string.Join(", ", requests));

			reachable = true;
			now += TimeSpan.FromSeconds(30);
			await Settle();
			Assert.AreEqual(asked, requests.Count, "No request until a text needs the font. " + string.Join(", ", requests));
			Assert.AreEqual(0, CountColorPixels(await UITestHelper.ScreenShot(first)), "The first text isn't laid out again by itself.");

			var next = new TextBlock { Text = "\U0001F600", FontSize = FontSize, Foreground = new SolidColorBrush(TextColor) };
			panel.Children.Add(next);
			Assert.IsGreaterThan(ColorPixelThreshold, await WaitForColorPixels(next), string.Join(", ", requests));
			Assert.AreEqual(1, requests.Skip(asked).Count(family => family == EmojiFallbackData.FontFamily), string.Join(", ", requests));

			Assert.IsGreaterThan(ColorPixelThreshold, await WaitForColorPixels(first), string.Join(", ", requests));
		}
		finally
		{
			RestoreFallbackService();
		}
	}

	[TestMethod]
	[DataRow("InvalidateMeasure")]
	[DataRow("Resize")]
	[DataRow("HideAndShow")]
	[DataRow("RemoveAndAdd")]
	[DataRow("SameText")]
	public async Task When_Text_Drawn_Without_Its_Font_Is_Laid_Out_Again_Then_It_Asks_Again(string action)
	{
		// The glyphs shaped without the font aren't kept: any later layout asks for it. The second service has had no failure,
		// so no answer from it lays the text out again: only the action does.
		var bytes = await GetEmojiFontBytes();
		var text = new TextBlock { Text = "\U0001F600", FontSize = FontSize, Foreground = new SolidColorBrush(TextColor) };
		var panel = new StackPanel { Width = 200, Background = new SolidColorBrush(Microsoft.UI.Colors.White), Children = { text } };
		UseUnreachableHost();
		try
		{
			await UITestHelper.Load(panel);
			await Settle();
			var requests = UseReachableHost(bytes);
			await Settle();
			Assert.AreEqual(0, requests.Count, string.Join(", ", requests));
			Assert.AreEqual(0, CountColorPixels(await UITestHelper.ScreenShot(panel)), "Drawn without the emoji.");

			switch (action)
			{
				case "InvalidateMeasure":
					text.InvalidateMeasure();
					break;
				case "Resize":
					panel.Width = 300;
					break;
				case "HideAndShow":
					text.Visibility = Visibility.Collapsed;
					await Settle();
					text.Visibility = Visibility.Visible;
					break;
				case "RemoveAndAdd":
					panel.Children.Remove(text);
					await Settle();
					panel.Children.Add(text);
					break;
				default:
					text.Text = "";
					text.Text = "\U0001F600";
					break;
			}

			Assert.IsGreaterThan(ColorPixelThreshold, await WaitForColorPixels(panel), string.Join(", ", requests));
		}
		finally
		{
			RestoreFallbackService();
		}
	}

	[TestMethod]
	public async Task When_Text_Has_Characters_Without_A_Font_Then_It_Is_Still_Shaped_Once()
	{
		// No font is worth waiting for: a line break and U+FE0F have none, and the host isn't failing.
		var requests = UseReachableHost(await GetEmojiFontBytes());
		var text = new TextBlock { Text = "\U0001F600\n\uFE0F\u200F", FontSize = FontSize, Foreground = new SolidColorBrush(TextColor) };
		try
		{
			await UITestHelper.Load(new StackPanel { Background = new SolidColorBrush(Microsoft.UI.Colors.White), Children = { text } });
			Assert.IsGreaterThan(ColorPixelThreshold, await WaitForColorPixels(text), string.Join(", ", requests));
			await Settle();

			// Each shaping scans the emoji's cluster.
			var scans = UnicodeText.EmojiClusterScansForTests;
			for (var i = 0; i < 3; i++)
			{
				text.InvalidateMeasure();
				await Settle();
			}

			Assert.AreEqual(scans, UnicodeText.EmojiClusterScansForTests);
		}
		finally
		{
			RestoreFallbackService();
		}
	}

	[TestMethod]
	public async Task When_Host_Answers_After_A_Failure_Then_Each_Waiting_Text_Is_Laid_Out_Again_Once()
	{
		// The failed request's texts aren't laid out while downloads are paused, nor when the pause has run out or another request
		// fails; an answer (here, a preload's) lays each one out once, and they draw their emoji.
		var bytes = await GetEmojiFontBytes();
		var now = Start;
		var reachable = false;
		var requests = new List<string>();
		FontFallback.SetFallbackServiceForTests(NotoFontFallbackService.Create(
			Recorder(requests, _ => reachable ? new MemoryStream(bytes, writable: false) : throw Offline()),
			new FallbackReachability(() => now)));
		FontDetailsCache.ClearForTests();
		try
		{
			var texts = Enumerable.Range(0, 200).Select(_ => new CountingTextBlock { Text = "\U0001F600", Foreground = new SolidColorBrush(TextColor) }).ToList();
			var panel = new StackPanel { Background = new SolidColorBrush(Microsoft.UI.Colors.White) };
			texts.ForEach(panel.Children.Add);
			await UITestHelper.Load(panel);
			await Settle();
			var measures = texts.Select(static text => text.Measures).ToList();

			await Settle();
			now += TimeSpan.FromSeconds(30);
			await Settle();
			Assert.AreEqual(2, requests.Count, "The first failure, made again at once, and the one that paused. " + string.Join(", ", requests));
			Assert.IsFalse(await Preload(EmojiFallbackData.FontFamily));
			await Settle();
			CollectionAssert.AreEqual(measures, texts.Select(static text => text.Measures).ToList(), "Nothing is laid out again without an answer.");

			reachable = true;
			Assert.IsTrue(await Preload(EmojiFallbackData.FontFamily));
			Assert.IsGreaterThan(ColorPixelThreshold, await WaitForColorPixels(texts[0]), string.Join(", ", requests));
			await Settle();
			CollectionAssert.AreEqual(measures.Select(static count => count + 1).ToList(), texts.Select(static text => text.Measures).ToList(), "Each text is laid out once.");
			Assert.AreEqual(4, requests.Count, string.Join(", ", requests));
		}
		finally
		{
			RestoreFallbackService();
		}
	}

	[TestMethod]
	public async Task When_Host_Answers_Then_The_Waiting_Texts_Are_Let_Go()
	{
		// The texts waiting for the host are held weakly: one dropped meanwhile is collected. An answer lets go of the others:
		// a text laid out again on one answer isn't laid out again on the next.
		var bytes = await GetEmojiFontBytes();
		var reachable = false;
		FontFallback.SetFallbackServiceForTests(NotoFontFallbackService.Create(
			Recorder(new List<string>(), _ => reachable ? new MemoryStream(bytes, writable: false) : throw Offline()),
			new FallbackReachability(static () => Start)));
		FontDetailsCache.ClearForTests();
		try
		{
			var dropped = await LoadAndDropWaitingTexts(1000);
			for (var i = 0; i < 20 && dropped.Count(static reference => reference.IsAlive) >= 100; i++)
			{
				await Settle();
				GC.Collect();
				GC.WaitForPendingFinalizers();
			}

			Assert.IsLessThan(100, dropped.Count(static reference => reference.IsAlive), "A dropped text isn't kept for the host's answer.");

			var text = new CountingTextBlock { Text = "\U0001F600" };
			await UITestHelper.Load(text);
			await Settle();
			reachable = true;
			Assert.IsTrue(await Preload(EmojiFallbackData.FontFamily));
			await Settle();
			await Settle();
			var measures = text.Measures;

			reachable = false;
			Assert.IsFalse(await Preload("Noto Sans Math"));
			reachable = true;
			Assert.IsTrue(await Preload("Noto Sans Math"));
			await Settle();
			await Settle();
			Assert.AreEqual(measures, text.Measures, "Laid out again on the first answer only.");
		}
		finally
		{
			RestoreFallbackService();
		}
	}

	// Texts that wait for the host, laid out and then dropped: only weak references to them are left.
	private static async Task<List<WeakReference>> LoadAndDropWaitingTexts(int count)
	{
		var texts = new List<WeakReference>();
		var panel = new StackPanel();
		for (var i = 0; i < count; i++)
		{
			var text = new TextBlock { Text = "\U0001F600" };
			texts.Add(new WeakReference(text));
			panel.Children.Add(text);
		}

		await UITestHelper.Load(panel);
		await Settle();
		WindowHelper.WindowContent = null;
		return texts;
	}

	private sealed partial class CountingTextBlock : TextBlock
	{
		public int Measures { get; private set; }

		protected override Windows.Foundation.Size MeasureOverride(Windows.Foundation.Size availableSize)
		{
			Measures++;
			return base.MeasureOverride(availableSize);
		}
	}

	[TestMethod]
	public async Task When_The_First_Request_Is_Dropped_On_A_Page_Without_Emoji_Then_Every_Script_Asks_For_Its_Font()
	{
		// No answer has come yet, and none would come to lay the page out again: the session's first failure is taken as one
		// dropped request too, and made again at once.
		var bytes = await GetEmojiFontBytes();
		var requests = new List<string>();
		var loggedBefore = FallbackReachability.LoggedForTests;
		FontFallback.SetFallbackServiceForTests(NotoFontFallbackService.Create(async (family, _, _, _, _) =>
		{
			await Record(requests, family);
			var first = requests.Count == 1;
			await Task.Yield();
			return first ? throw Offline() : new MemoryStream(bytes, writable: false);
		}, new FallbackReachability()));
		FontDetailsCache.ClearForTests();
		try
		{
			var panel = new StackPanel();
			foreach (var text in new[] { "\u0645\u0631\u062D\u0628\u0627", "\u0E2A\u0E27\u0E31\u0E2A\u0E14\u0E35", "\u0928\u092E\u0938\u094D\u0924\u0947" })
			{
				panel.Children.Add(new TextBlock { Text = text });
			}

			await UITestHelper.Load(panel);
			await UITestHelper.WaitFor(() => requests.Count >= 4, RenderTimeoutMs, string.Join(", ", requests));
			await Settle();
			CollectionAssert.AreEquivalent(new[] { requests[0], requests[0], "Noto Sans Thai", "Noto Sans Devanagari" }, requests, string.Join(", ", requests));
			Assert.AreEqual(0, FallbackReachability.LoggedForTests - loggedBefore, "One dropped request isn't an outage.");
		}
		finally
		{
			RestoreFallbackService();
		}
	}

	[TestMethod]
	[DataRow(false, DisplayName = "before the emoji font arrives")]
	[DataRow(true, DisplayName = "after the emoji font has arrived")]
	public async Task When_One_Request_Is_Dropped_Then_Every_Script_On_The_Page_Asks_For_Its_Font(bool emojiFirst)
	{
		// The Arabic font's request is dropped, before or after the emoji font's answer: either way it is made again at once, and
		// nothing else changes on the page.
		var bytes = await GetEmojiFontBytes();
		var requests = new List<string>();
		var dropped = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
		FontFallback.SetFallbackServiceForTests(NotoFontFallbackService.Create(async (family, _, _, _, _) =>
		{
			await Record(requests, family);
			await Task.Yield();
			if (family == EmojiFallbackData.FontFamily)
			{
				if (!emojiFirst)
				{
					await dropped.Task;
					await Task.Delay(100);
				}
			}
			else if (!dropped.Task.IsCompleted)
			{
				await Task.Delay(emojiFirst ? 500 : 1);
				dropped.SetResult();
				throw Offline();
			}

			return new MemoryStream(bytes, writable: false);
		}, new FallbackReachability()));
		FontDetailsCache.ClearForTests();
		try
		{
			var texts = new[] { "\U0001F600", "\u0645\u0631\u062D\u0628\u0627", "\u0E2A\u0E27\u0E31\u0E2A\u0E14\u0E35", "\u0928\u092E\u0938\u094D\u0924\u0947" };
			var panel = new StackPanel();
			foreach (var text in texts)
			{
				panel.Children.Add(new TextBlock { Text = text });
			}

			await UITestHelper.Load(panel);
			await UITestHelper.WaitFor(() => requests.Count >= 5, RenderTimeoutMs, string.Join(", ", requests));
			await Settle();
			var arabic = requests.First(static family => family != EmojiFallbackData.FontFamily);
			CollectionAssert.AreEquivalent(
				new[] { EmojiFallbackData.FontFamily, arabic, arabic, "Noto Sans Thai", "Noto Sans Devanagari" },
				requests,
				string.Join(", ", requests));
		}
		finally
		{
			RestoreFallbackService();
		}
	}

	[TestMethod]
	public async Task When_Requests_Keep_Failing_Then_The_Pauses_Grow_And_The_Sixth_Failure_That_Pauses_Stops_Downloads()
	{
		// The first failure is made again at once. Then the pauses run 30 seconds, 1, 2, 4 and 5 minutes, each followed by one
		// request from the next lookup; the sixth failure that pauses stops downloads until a reload. Three warnings: the
		// first failure that pauses, the files not fetched meanwhile, and the stop.
		var now = Start;
		var requests = new List<string>();
		var loggedBefore = FallbackReachability.LoggedForTests;
		var reachability = new FallbackReachability(() => now);
		var SUT = new CoverageTableFontFallbackService(Coverage, Recorder(requests, _ => throw Offline()), reachability);

		Assert.IsNull(await SUT.GetFontFamilyForCodepoint(0x0627).WaitAsync(TimeSpan.FromSeconds(10)));
		foreach (var minutes in new[] { 0.5, 1, 2, 4, 5 })
		{
			var asked = requests.Count;
			now += TimeSpan.FromMinutes(minutes) - TimeSpan.FromSeconds(1);
			Assert.IsNull(await SUT.GetFontFamilyForCodepoint(0x0627).WaitAsync(TimeSpan.FromSeconds(10)));
			Assert.AreEqual(asked, requests.Count, $"Still paused, a second before {minutes} minutes.");

			now += TimeSpan.FromSeconds(1);
			Assert.IsNull(await SUT.GetFontFamilyForCodepoint(0x0627).WaitAsync(TimeSpan.FromSeconds(10)));
			Assert.AreEqual(asked + 1, requests.Count, $"Asked again after {minutes} minutes.");
		}

		now += TimeSpan.FromHours(1);
		Assert.IsNull(await SUT.GetFontFamilyForCodepoint(0x0627).WaitAsync(TimeSpan.FromSeconds(10)));
		Assert.AreEqual(FallbackReachability.MaxFailures + 1, requests.Count, "Stopped after six failures that paused. " + string.Join(", ", requests));
		Assert.AreEqual(3, FallbackReachability.LoggedForTests - loggedBefore, "A warning for the first failure that pauses, once the files not fetched, and one for the stop.");
		StringAssert.Contains(FallbackReachability.LastLogForTests, $"{FallbackReachability.MaxFailures + 1} times in a row: fallback font downloads have stopped", "The count includes the first failure, which didn't pause.");
	}

	[TestMethod]
	public async Task When_A_Download_Succeeds_After_Failures_Then_The_Count_Starts_Over()
	{
		var now = Start;
		var reachable = false;
		var requests = new List<string>();
		var reachability = new FallbackReachability(() => now);
		var SUT = new CoverageTableFontFallbackService(
			Coverage,
			Recorder(requests, _ => reachable ? new MemoryStream(new byte[] { 1 }) : throw Offline()),
			reachability);
		for (var i = 0; i < FallbackReachability.MaxFailures - 1; i++)
		{
			now += TimeSpan.FromMinutes(5);
			reachability.ReportFailure("Noto Sans", Offline());
		}

		reachable = true;
		now += TimeSpan.FromMinutes(5);
		Assert.IsNotNull(await SUT.GetFontFamilyForCodepoint(0x0627).WaitAsync(TimeSpan.FromSeconds(10)));

		reachable = false;
		Assert.IsNull(await SUT.GetFontFamilyForCodepoint(0x05D0).WaitAsync(TimeSpan.FromSeconds(10)));
		reachable = true;
		Assert.IsFalse(reachability.CanRequest);
		Assert.IsTrue(await SUT.FetchFontFamily("Noto Sans Math"));
		Assert.IsTrue(reachability.CanRequest, "An answer ends the pause at once.");

		reachable = false;
		Assert.IsFalse(await SUT.FetchFontFamily("Noto Sans Thai"));
		Assert.IsFalse(await SUT.FetchFontFamily("Noto Sans Thai"));
		Assert.IsFalse(reachability.CanRequest);
		now += TimeSpan.FromSeconds(30);
		Assert.IsTrue(reachability.CanRequest, "The success started the count over: the first pause again, not a stop.");
	}

	[TestMethod]
	public async Task When_A_Request_Fails_After_An_Answer_Then_It_Is_Tried_Again_At_Once()
	{
		// The host has just answered, so one failure is a dropped request: the same lookup asks again, with no pause and no
		// warning. A second failure in a row is an outage.
		var requests = new List<string>();
		var failing = 0;
		var loggedBefore = FallbackReachability.LoggedForTests;
		var reachability = new FallbackReachability(static () => Start);
		var SUT = new CoverageTableFontFallbackService(
			Coverage,
			Recorder(requests, _ => failing-- > 0 ? throw Offline() : new MemoryStream(new byte[] { 1 })),
			reachability);
		Assert.IsTrue(await SUT.FetchFontFamily("Noto Sans Math"));

		failing = 1;
		Assert.IsNotNull(await SUT.GetFontFamilyForCodepoint(0x0627).WaitAsync(TimeSpan.FromSeconds(10)));
		Assert.AreEqual(3, requests.Count, string.Join(", ", requests));
		Assert.AreEqual(requests[1], requests[2], "The same family.");
		Assert.IsTrue(reachability.CanRequest);
		Assert.AreEqual(0, FallbackReachability.LoggedForTests - loggedBefore);

		failing = int.MaxValue;
		Assert.IsNull(await SUT.GetFontFamilyForCodepoint(0x05D0).WaitAsync(TimeSpan.FromSeconds(10)));
		Assert.AreEqual(5, requests.Count, string.Join(", ", requests));
		Assert.IsFalse(reachability.CanRequest);
		Assert.AreEqual(1, FallbackReachability.LoggedForTests - loggedBefore);
	}

	[TestMethod]
	public async Task When_Preloads_Fail_During_A_Pause_Then_They_Do_Not_Count()
	{
		// An app that preloads several fonts while the network is briefly down: one outage, so the first pause, not the stop. A
		// preload isn't made again: the first failure doesn't pause, the second one does.
		var now = Start;
		var requests = new List<string>();
		var reachability = new FallbackReachability(() => now);
		var SUT = new CoverageTableFontFallbackService(Coverage, Recorder(requests, _ => throw Offline()), reachability);
		var families = Coverage.SelectMany(range => range.Families).Distinct().Take(FallbackReachability.MaxFailures + 2).ToList();
		foreach (var family in families)
		{
			Assert.IsFalse(await SUT.FetchFontFamily(family));
			now += TimeSpan.FromSeconds(1);
		}

		Assert.AreEqual(families.Count, requests.Count, "Each preload is tried.");
		Assert.IsFalse(reachability.CanRequest);
		now = Start + TimeSpan.FromSeconds(30);
		Assert.IsFalse(reachability.CanRequest, "The pause started with the second preload.");
		now += TimeSpan.FromSeconds(1);
		Assert.IsTrue(reachability.CanRequest, "One failure that paused: 30 seconds after it, whatever failed since.");
	}

	[TestMethod]
	public async Task When_Downloads_Stopped_Then_A_Preload_Tries_And_One_That_Succeeds_Starts_Them_Again()
	{
		var now = Start;
		var reachable = false;
		var requests = new List<string>();
		var loggedBefore = FallbackReachability.LoggedForTests;
		var reachability = new FallbackReachability(() => now);
		var SUT = new CoverageTableFontFallbackService(
			Coverage,
			Recorder(requests, _ => reachable ? new MemoryStream(new byte[] { 1 }) : throw Offline()),
			reachability);
		// The first failure doesn't pause; the six after it stop downloads.
		for (var i = 0; i <= FallbackReachability.MaxFailures; i++)
		{
			now += TimeSpan.FromMinutes(5);
			reachability.ReportFailure("Noto Sans", Offline());
		}

		now += TimeSpan.FromHours(1);
		Assert.IsFalse(reachability.CanRequest);
		Assert.IsFalse(await SUT.FetchFontFamily("Noto Sans Math"), "A preload still tries.");
		Assert.AreEqual(1, requests.Count, string.Join(", ", requests));
		Assert.IsFalse(reachability.CanRequest, "A preload that fails doesn't lift the stop.");
		Assert.AreEqual(3, FallbackReachability.LoggedForTests - loggedBefore, "Nothing more is logged after the stop.");

		reachable = true;
		Assert.IsTrue(await SUT.FetchFontFamily("Noto Sans Math"));
		Assert.IsTrue(reachability.CanRequest, "A preload that succeeds starts downloads again.");
		Assert.IsNotNull(await SUT.GetFontFamilyForCodepoint(0x0627).WaitAsync(TimeSpan.FromSeconds(10)));
	}

	[TestMethod]
	public async Task When_Requests_Fail_Together_Then_They_Count_As_One_Failure()
	{
		// The emoji font and a text font asked for in the same layout pass fail together: one failure, so the first pause. The
		// first to fail is made again at once, and fails during the pause.
		var now = Start;
		var requests = new List<string>();
		var bothAsked = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
		var reachability = new FallbackReachability(() => now);
		var SUT = NotoFontFallbackService.Create(async (family, _, _, _, _) =>
		{
			await Record(requests, family);
			if (requests.Count == 2)
			{
				bothAsked.TrySetResult();
			}

			await bothAsked.Task;
			throw Offline();
		}, reachability);

		await Task.WhenAll(SUT.GetFontFamilyForCodepoint(0x1F600), SUT.GetFontFamilyForCodepoint(0x0627)).WaitAsync(TimeSpan.FromSeconds(10));
		Assert.AreEqual(3, requests.Count, string.Join(", ", requests));
		Assert.IsFalse(reachability.CanRequest);

		now += TimeSpan.FromSeconds(30);
		Assert.IsTrue(reachability.CanRequest, "One failure: the 30-second pause.");
	}

	// The source for the fallback with packaged files and downloads recorded: the given files are "packaged", every uri opened
	// is recorded, and a packaged file answers with its own bytes.
	private sealed class PackagedSource(Func<string, bool> packaged, Func<Uri, Stream> answer)
	{
		public List<string> Opened { get; } = new();
		public HashSet<string> NotPackagedAnyMore { get; } = new();

		private int _asks;

		// A lookup that asked again in a loop fails here rather than hanging the test.
		public Task<bool> IsPackaged(string file)
			=> ++_asks > 1000
				? throw new InvalidOperationException("The packaged files were asked about in a loop.")
				: Task.FromResult(packaged(file) && !NotPackagedAnyMore.Contains(file));

		public Func<string, FontWeight, FontStretch, FontStyle, CancellationToken, Task<Stream?>> Provider
			=> NotoFontFallbackService.CreateFontStreamProvider(IsPackaged, async (uri, _) =>
			{
				await Record(Opened, uri.ToString());
				return answer(uri);
			}, file => NotPackagedAnyMore.Add(file));

		public void SetPackaged(string file, bool packaged)
		{
			if (packaged)
			{
				NotPackagedAnyMore.Remove(file);
			}
			else
			{
				NotPackagedAnyMore.Add(file);
			}
		}

		public int Remote => Opened.Count(uri => uri.StartsWith("https:", StringComparison.Ordinal));
	}

	// Nillambari stands in for an app's subsetted NotoSansArabic-Regular.ttf: it has U+0627 ALEF and not U+0620 KASHMIRI YEH,
	// which the table gives Noto Sans Arabic alone.
	private const string SubsetArabicUri = "ms-appx:///Assets/Fonts/Nillambari-K7y1W.ttf";
	private const string FullArabicUri = "ms-appx:///Assets/Fonts/NotoSansArabic-Regular.ttf";
	private const int Alef = 0x0627;
	private const int KashmiriYeh = 0x0620;

	private static async Task<byte[]> ReadAppFile(string uri)
	{
		using var stream = await global::Uno.Helpers.AppDataUriEvaluator.OpenReadAsync(new Uri(uri), CancellationToken.None);
		using var copy = new MemoryStream();
		await stream.CopyToAsync(copy);
		return copy.ToArray();
	}

	private static async Task<IFont?> MatchCharacter(int codepoint)
		=> await FontFallback.MatchCharacterAsync(FontProvider.Current, codepoint, new FontWeight(400), FontStretch.Normal, FontStyle.Normal, 20).AsTask().WaitAsync(TimeSpan.FromSeconds(10));

	[TestMethod]
	[DataRow(false, DisplayName = "the download arrives")]
	[DataRow(true, DisplayName = "the download answers 404")]
	public async Task When_Packaged_Copy_Lacks_A_Character_Then_The_Download_Replaces_It(bool notFound)
	{
		// The copy draws what it has without a download; the first character it lacks downloads the family's file, which then draws
		// every character of the family. A 404 keeps the copy for what it has, and isn't asked again.
		var subset = await ReadAppFile(SubsetArabicUri);
		var full = await ReadAppFile(FullArabicUri);
		var arabicFile = NotoFontFallbackService.FileNameOf("Noto Sans Arabic");
		var source = new PackagedSource(file => file == arabicFile, uri => uri.Scheme == "ms-appx"
			? new MemoryStream(subset)
			: notFound ? throw new HttpRequestException("Not found", null, HttpStatusCode.NotFound) : new MemoryStream(full));
		FontFallback.SetFallbackServiceForTests(NotoFontFallbackService.Create(source.Provider, new FallbackReachability(), source.IsPackaged, source.SetPackaged));
		try
		{
			var alef = await MatchCharacter(Alef);
			Assert.IsNotNull(alef);
			Assert.IsTrue(alef.ContainsGlyph(Alef));
			Assert.AreEqual(0, source.Remote, string.Join(", ", source.Opened));

			var yeh = await MatchCharacter(KashmiriYeh);
			Assert.AreEqual(1, source.Remote, string.Join(", ", source.Opened));
			if (notFound)
			{
				Assert.IsNull(yeh, "Not drawn with a font that lacks it.");
				Assert.AreSame(alef, await MatchCharacter(Alef), "The copy stays for what it has.");
				Assert.IsNull(await MatchCharacter(KashmiriYeh));
			}
			else
			{
				Assert.IsNotNull(yeh);
				Assert.IsTrue(yeh.ContainsGlyph(KashmiriYeh));
				Assert.AreSame(yeh, await MatchCharacter(Alef), "The download draws the characters the copy drew too.");
				Assert.IsNotNull(await MatchCharacter(0x063B));

				// U+0640 TATWEEL: the table lists Noto Sans Adlam first; the replaced family keeps the copy's place before it.
				var tatweel = await MatchCharacter(0x0640);
				Assert.IsNotNull(tatweel);
				Assert.IsTrue(tatweel.ContainsGlyph(0x0640));
			}

			Assert.AreEqual(1, source.Remote, "Downloaded once: " + string.Join(", ", source.Opened));
		}
		finally
		{
			FontFallback.SetFallbackServiceForTests(null);
		}
	}

	[TestMethod]
	[DataRow("paused", DisplayName = "downloads paused")]
	[DataRow("stopped", DisplayName = "downloads stopped after failures")]
	public async Task When_Packaged_Copy_Lacks_A_Character_While_Downloads_Are_Paused_Then_It_Draws_What_It_Has(string network)
	{
		// Nothing is requested: the copy draws what it has, the character it lacks isn't available now, and the warning about the
		// pause names the file. Once the pause has run out, the next lookup's download replaces it.
		var now = Start;
		var subset = await ReadAppFile(SubsetArabicUri);
		var full = await ReadAppFile(FullArabicUri);
		var arabicFile = NotoFontFallbackService.FileNameOf("Noto Sans Arabic");
		var source = new PackagedSource(file => file == arabicFile, uri => new MemoryStream(uri.Scheme == "ms-appx" ? subset : full));
		var reachability = new FallbackReachability(() => now, fileName: NotoFontFallbackService.FileNameOf);
		FontFallback.SetFallbackServiceForTests(NotoFontFallbackService.Create(source.Provider, reachability, source.IsPackaged, source.SetPackaged));
		try
		{
			// The session's first failure doesn't pause.
			for (var i = 0; i <= (network == "paused" ? 1 : FallbackReachability.MaxFailures); i++)
			{
				now += TimeSpan.FromMinutes(5);
				reachability.ReportFailure("Noto Sans", Offline());
			}

			var alef = await MatchCharacter(Alef);
			Assert.IsNotNull(alef);
			Assert.IsNull(await MatchCharacter(KashmiriYeh));
			Assert.AreSame(alef, await MatchCharacter(Alef), "The copy stays for what it has.");
			Assert.AreEqual(0, source.Remote, string.Join(", ", source.Opened));

			if (network == "paused")
			{
				now += TimeSpan.FromSeconds(30);
				reachability.ReportFailure("Noto Sans Hebrew", Offline());
				StringAssert.Contains(FallbackReachability.LastLogForTests, arabicFile, "The files not fetched meanwhile.");

				now += TimeSpan.FromMinutes(1);
				var yeh = await MatchCharacter(KashmiriYeh);
				Assert.IsNotNull(yeh);
				Assert.IsTrue(yeh.ContainsGlyph(KashmiriYeh));
				Assert.AreEqual(1, source.Remote, string.Join(", ", source.Opened));
			}
		}
		finally
		{
			FontFallback.SetFallbackServiceForTests(null);
		}
	}

	[TestMethod]
	public async Task When_Packaged_Copy_Is_Complete_Then_Nothing_Is_Downloaded()
	{
		var full = await ReadAppFile(FullArabicUri);
		var arabicFile = NotoFontFallbackService.FileNameOf("Noto Sans Arabic");
		var source = new PackagedSource(file => file == arabicFile, _ => new MemoryStream(full));
		FontFallback.SetFallbackServiceForTests(NotoFontFallbackService.Create(source.Provider, new FallbackReachability(), source.IsPackaged, source.SetPackaged));
		try
		{
			foreach (var codepoint in new[] { Alef, KashmiriYeh, 0x063B, 0x06F0 })
			{
				var font = await MatchCharacter(codepoint);
				Assert.IsNotNull(font, $"U+{codepoint:X4}");
				Assert.IsTrue(font.ContainsGlyph(codepoint), $"U+{codepoint:X4}");
			}

			Assert.AreEqual(0, source.Remote, string.Join(", ", source.Opened));
		}
		finally
		{
			FontFallback.SetFallbackServiceForTests(null);
		}
	}

	[TestMethod]
	[DataRow("\U0001F355", DisplayName = "U+1F355 pizza, missing")]
	[DataRow("\U0001F44D\U0001F3FD", DisplayName = "U+1F44D thumbs up with a skin tone, the skin tone missing")]
	[DataRow("\U0001F1FA\U0001F1E6", DisplayName = "the flag of Ukraine, U+1F1E6 missing")]
	[DataRow("\u2764\uFE0F", DisplayName = "U+2764 heavy black heart with U+FE0F, missing")]
	[DataRow("#\uFE0F\u20E3", DisplayName = "keycap #, the # missing")]
	[DataRow("\U0001F3F4\U000E0067\U000E0062\U000E0065\U000E006E\U000E0067\U000E007F", DisplayName = "the flag of England, the tags missing")]
	public async Task When_Packaged_Emoji_Font_Lacks_A_Codepoint_Of_The_Sequence_Then_The_Download_Draws_It(string text)
	{
		// The copy has U+1F600 (which U+2764 U+FE0F looks the emoji font up by), U+1F44D, U+1F1FA, U+1F1F8, U+20E3 and U+1F3F4,
		// drawn as a monochrome "A".
		// A sequence with a codepoint it lacks, whether the base or not, replaces it with the download and is drawn in colour.
		// The text fonts are Roboto, which has none of these, so a text font taking U+2764 would draw it without colour.
		var subset = await ReadAppFile("ms-appx:///Uno.UI.RuntimeTests/Assets/Fonts/EmojiSubset.ttf");
		var textFont = await ReadAppFile("ms-appx:///Uno.UI.RuntimeTests/Assets/Fonts/Roboto-Regular.ttf");
		var full = await GetEmojiFontBytes();
		var emojiFile = NotoFontFallbackService.FileNameOf(EmojiFallbackData.FontFamily);
		var source = new PackagedSource(file => file == emojiFile, uri => new MemoryStream(uri.Scheme == "ms-appx"
			? subset
			: uri.AbsolutePath.EndsWith("/" + emojiFile, StringComparison.Ordinal) ? full : textFont));
		FontFallback.SetFallbackServiceForTests(NotoFontFallbackService.Create(source.Provider, new FallbackReachability(), source.IsPackaged, source.SetPackaged));
		FontDetailsCache.ClearForTests();
		try
		{
			await LoadEmojiFont();
			Assert.AreEqual(0, source.Remote, string.Join(", ", source.Opened));

			Assert.IsGreaterThan(ColorPixelThreshold, await WaitForColorPixels(Host.TextBlock, text, expectColor: true), string.Join(", ", source.Opened));
			Assert.AreEqual(1, source.Opened.Count(uri => uri.StartsWith("https:", StringComparison.Ordinal) && uri.EndsWith("/" + emojiFile, StringComparison.Ordinal)), string.Join(", ", source.Opened));
		}
		finally
		{
			RestoreFallbackService();
		}
	}

	[TestMethod]
	public async Task When_Packaged_Emoji_Subset_Lacks_U1F600_Then_It_Draws_The_Emoji_It_Has()
	{
		// The copy has only U+1F44D: it draws it without a download, though the emoji font is otherwise looked up by U+1F600.
		var subset = await ReadAppFile("ms-appx:///Uno.UI.RuntimeTests/Assets/Fonts/EmojiSubsetWithout1F600.ttf");
		var full = await GetEmojiFontBytes();
		var emojiFile = NotoFontFallbackService.FileNameOf(EmojiFallbackData.FontFamily);
		var source = new PackagedSource(file => file == emojiFile, uri => new MemoryStream(uri.Scheme == "ms-appx" ? subset : full));
		FontFallback.SetFallbackServiceForTests(NotoFontFallbackService.Create(source.Provider, new FallbackReachability(), source.IsPackaged, source.SetPackaged));
		FontDetailsCache.ClearForTests();
		try
		{
			var thumbsUp = await FontDetailsCache.GetFontForCodepoint(0x1F44D, (float)FontSize, new FontWeight(400), FontStretch.Normal, FontStyle.Normal);
			Assert.IsNotNull(thumbsUp);

			var ink = 0;
			var colorPixels = await Render(Host.TextBlock, "\U0001F44D", async element =>
			{
				for (var i = 0; i < 30 && ink <= ColorPixelThreshold; i++)
				{
					await WindowHelper.WaitForIdle();
					ink = CountInkPixels(await UITestHelper.ScreenShot(element));
				}
			});
			Assert.IsGreaterThan(ColorPixelThreshold, ink, "Drawn.");
			Assert.IsLessThanOrEqualTo(ColorPixelThreshold, colorPixels, "Drawn by the monochrome copy.");
			Assert.AreEqual(0, source.Remote, string.Join(", ", source.Opened));
		}
		finally
		{
			RestoreFallbackService();
		}
	}

	[TestMethod]
	public async Task When_Packaged_Emoji_Font_Is_Complete_Then_A_Tag_It_Lacks_Downloads_Nothing()
	{
		// The pinned file maps only the tags a subdivision flag uses (0-9, a-z, the cancel tag): another tag after an emoji, as in
		// pasted text, is one cluster with it, and mustn't make an app that ships the complete file download it again.
		var full = await GetEmojiFontBytes();
		var emojiFile = NotoFontFallbackService.FileNameOf(EmojiFallbackData.FontFamily);
		var source = new PackagedSource(file => file == emojiFile, _ => new MemoryStream(full));
		FontFallback.SetFallbackServiceForTests(NotoFontFallbackService.Create(source.Provider, new FallbackReachability(), source.IsPackaged, source.SetPackaged));
		FontDetailsCache.ClearForTests();
		try
		{
			await LoadEmojiFont();
			Assert.IsTrue(FontFallback.IsEmojiFontPackagedCopy);

			Assert.IsGreaterThan(ColorPixelThreshold, await WaitForColorPixels(Host.TextBlock, "\U0001F600\U000E0041", expectColor: true));
			await WindowHelper.WaitForIdle();
			Assert.AreEqual(0, source.Remote, string.Join(", ", source.Opened));
		}
		finally
		{
			RestoreFallbackService();
		}
	}

	[TestMethod]
	public async Task When_Download_Of_A_Packaged_Copy_Is_Not_A_Font_Then_The_Copy_Stays()
	{
		// A proxy or captive portal answering 200 with a page: the copy keeps drawing what it has, with one warning, and the download
		// isn't asked for again.
		var subset = await ReadAppFile(SubsetArabicUri);
		var arabicFile = NotoFontFallbackService.FileNameOf("Noto Sans Arabic");
		var page = System.Text.Encoding.UTF8.GetBytes("<!DOCTYPE html><html><body>Sign in to continue</body></html>");
		var source = new PackagedSource(file => file == arabicFile, uri => new MemoryStream(uri.Scheme == "ms-appx" ? subset : page));
		var loggedBefore = FallbackReachability.LoggedForTests;
		FontFallback.SetFallbackServiceForTests(NotoFontFallbackService.Create(source.Provider, new FallbackReachability(), source.IsPackaged, source.SetPackaged));
		try
		{
			var alef = await MatchCharacter(Alef);
			Assert.IsNotNull(alef);

			Assert.IsNull(await MatchCharacter(KashmiriYeh));
			Assert.AreSame(alef, await MatchCharacter(Alef), "The copy stays for what it has.");
			Assert.IsNull(await MatchCharacter(KashmiriYeh));
			Assert.AreEqual(1, source.Remote, string.Join(", ", source.Opened));
			Assert.AreEqual(1, FallbackReachability.LoggedForTests - loggedBefore, "One warning.");
		}
		finally
		{
			FontFallback.SetFallbackServiceForTests(null);
		}
	}

	[TestMethod]
	public async Task When_Download_Of_A_Packaged_Copy_Lacks_The_Character_Then_It_Still_Replaces_The_Copy()
	{
		// The text fonts' files can change after the table was made: a download that dropped the character that asked for it still
		// draws the family's other characters, and the character is missing as from any downloaded font, with no second request.
		var subset = await ReadAppFile(SubsetArabicUri);
		var download = await ReadAppFile("ms-appx:///Uno.UI.RuntimeTests/Assets/Fonts/ArabicWithoutKashmiriYeh.ttf");
		var arabicFile = NotoFontFallbackService.FileNameOf("Noto Sans Arabic");
		var source = new PackagedSource(file => file == arabicFile, uri => new MemoryStream(uri.Scheme == "ms-appx" ? subset : download));
		FontFallback.SetFallbackServiceForTests(NotoFontFallbackService.Create(source.Provider, new FallbackReachability(), source.IsPackaged, source.SetPackaged));
		try
		{
			var alef = await MatchCharacter(Alef);
			Assert.IsNotNull(alef);
			Assert.IsFalse(alef.ContainsGlyph(0x063B), "The copy lacks U+063B.");

			var yeh = await MatchCharacter(KashmiriYeh);
			Assert.AreEqual(1, source.Remote, string.Join(", ", source.Opened));
			Assert.IsNotNull(yeh, "The download, though it lacks the character.");
			Assert.IsFalse(yeh.ContainsGlyph(KashmiriYeh));

			var keheh = await MatchCharacter(0x063B);
			Assert.IsNotNull(keheh);
			Assert.IsTrue(keheh.ContainsGlyph(0x063B), "The download replaced the copy.");
			Assert.AreSame(keheh, await MatchCharacter(Alef));
			await MatchCharacter(KashmiriYeh);
			Assert.AreEqual(1, source.Remote, "Downloaded once: " + string.Join(", ", source.Opened));
		}
		finally
		{
			FontFallback.SetFallbackServiceForTests(null);
		}
	}

	[TestMethod]
	[DataRow(0x2713, "Noto Sans Math", DisplayName = "a text font")]
	[DataRow(0x1F600, EmojiFallbackData.FontFamily, DisplayName = "the emoji font")]
	public async Task When_Font_File_Is_Packaged_Then_It_Is_Used_As_It_Is_Instead_Of_The_Download(int codepoint, string family)
	{
		var file = NotoFontFallbackService.FileNameOf(family);
		var packagedBytes = new byte[] { 7, 7, 7 };
		var loggedBefore = FallbackReachability.LoggedForTests;
		var source = new PackagedSource(name => name == file, uri => uri.Scheme == "ms-appx" ? new MemoryStream(packagedBytes) : new MemoryStream(new byte[] { 1 }));
		var SUT = NotoFontFallbackService.Create(source.Provider, new FallbackReachability(), source.IsPackaged);

		Assert.AreEqual(family, await SUT.GetFontFamilyForCodepoint(codepoint).WaitAsync(TimeSpan.FromSeconds(10)));
		using var stream = await SUT.GetFontStreamForFontFamily(family, new FontWeight(400), FontStretch.Normal, FontStyle.Normal);
		CollectionAssert.AreEqual(new[] { "ms-appx:///" + NotoFontFallbackService.PackagedFontFolder + file }, source.Opened);
		CollectionAssert.AreEqual(packagedBytes, ((MemoryStream)stream!).ToArray(), "Other bytes than the download's: used as they are.");
		Assert.AreEqual(loggedBefore, FallbackReachability.LoggedForTests, "Nothing logged about a packaged file's content.");
	}

	[TestMethod]
	public async Task When_Font_File_Is_Not_Packaged_Then_It_Is_Downloaded()
	{
		var source = new PackagedSource(_ => false, _ => new MemoryStream(new byte[] { 1 }));
		var SUT = NotoFontFallbackService.Create(source.Provider, new FallbackReachability(), source.IsPackaged);

		Assert.AreEqual("Noto Sans Math", await SUT.GetFontFamilyForCodepoint(0x2713).WaitAsync(TimeSpan.FromSeconds(10)));
		Assert.AreEqual(1, source.Remote, string.Join(", ", source.Opened));
		Assert.IsTrue(source.Opened[0].EndsWith("/" + NotoFontFallbackService.FileNameOf("Noto Sans Math"), StringComparison.Ordinal));
	}

	[TestMethod]
	public async Task When_Host_Is_Unreachable_Then_Packaged_Files_Still_Draw_And_The_Missing_One_Is_Named()
	{
		// Arabic isn't packaged: its download fails twice (the first is made again at once), and the warning names its file. Math
		// and the emoji font are: they are read during the pause, and no other download is tried.
		var now = Start;
		var packaged = new[] { NotoFontFallbackService.FileNameOf("Noto Sans Math"), NotoFontFallbackService.FileNameOf(EmojiFallbackData.FontFamily) };
		var source = new PackagedSource(packaged.Contains, uri => uri.Scheme == "ms-appx" ? new MemoryStream(new byte[] { 1 }) : throw Offline());
		var reachability = new FallbackReachability(() => now, fileName: NotoFontFallbackService.FileNameOf);
		var SUT = NotoFontFallbackService.Create(source.Provider, reachability, source.IsPackaged);

		Assert.IsNull(await SUT.GetFontFamilyForCodepoint(0x0627).WaitAsync(TimeSpan.FromSeconds(10)));
		StringAssert.Contains(FallbackReachability.LastLogForTests, NotoFontFallbackService.PackagedFontFolder + NotoFontFallbackService.FileNameOf("Noto Sans Arabic"), "The warning names the file to ship.");
		Assert.IsFalse(reachability.CanRequest);

		Assert.AreEqual("Noto Sans Math", await SUT.GetFontFamilyForCodepoint(0x2713).WaitAsync(TimeSpan.FromSeconds(10)));
		Assert.AreEqual(EmojiFallbackData.FontFamily, await SUT.GetFontFamilyForCodepoint(0x1F600).WaitAsync(TimeSpan.FromSeconds(10)));
		Assert.AreEqual(2, source.Remote, string.Join(", ", source.Opened));
		Assert.IsFalse(reachability.CanRequest, "A packaged file says nothing about the host.");
	}

	[TestMethod]
	public async Task When_Host_Is_Unreachable_And_Every_File_Is_Packaged_Then_Nothing_Is_Requested_Remotely()
	{
		var source = new PackagedSource(_ => true, uri => uri.Scheme == "ms-appx" ? new MemoryStream(new byte[] { 1 }) : throw Offline());
		var reachability = new FallbackReachability(() => Start);
		var SUT = NotoFontFallbackService.Create(source.Provider, reachability, source.IsPackaged);

		Assert.AreEqual("Noto Sans Arabic", await SUT.GetFontFamilyForCodepoint(0x0627).WaitAsync(TimeSpan.FromSeconds(10)));
		Assert.AreEqual("Noto Sans Math", await SUT.GetFontFamilyForCodepoint(0x2713).WaitAsync(TimeSpan.FromSeconds(10)));
		Assert.AreEqual(EmojiFallbackData.FontFamily, await SUT.GetFontFamilyForCodepoint(0x1F600).WaitAsync(TimeSpan.FromSeconds(10)));
		Assert.AreEqual(0, source.Remote, string.Join(", ", source.Opened));
		Assert.IsTrue(reachability.CanRequest, "Nothing failed.");
	}

	[TestMethod]
	[DataRow(0x061F, "Noto Sans Arabic", "paused", DisplayName = "U+061F, Arabic packaged, downloads paused")]
	[DataRow(0x061F, "Noto Sans Arabic", "stopped", DisplayName = "U+061F, Arabic packaged, downloads stopped")]
	[DataRow(0x061F, "Noto Sans Arabic", "online", DisplayName = "U+061F, Arabic packaged, online")]
	[DataRow(0x0964, "Noto Sans Devanagari", "paused", DisplayName = "U+0964, Devanagari packaged, downloads paused")]
	[DataRow(0x0964, "Noto Sans Devanagari", "stopped", DisplayName = "U+0964, Devanagari packaged, downloads stopped")]
	[DataRow(0x0964, "Noto Sans Devanagari", "online", DisplayName = "U+0964, Devanagari packaged, online")]
	[DataRow(0x2713, "Noto Sans Symbols 2", "paused", DisplayName = "U+2713, Symbols 2 packaged, downloads paused")]
	[DataRow(0x2713, "Noto Sans Symbols 2", "online", DisplayName = "U+2713, Symbols 2 packaged, online")]
	[DataRow(0x2190, "Noto Sans CJK", "paused", DisplayName = "U+2190, the CJK file packaged, downloads paused")]
	[DataRow(0x2190, "Noto Sans CJK", "online", DisplayName = "U+2190, the CJK file packaged, online")]
	[DataRow(0x4F60, "Noto Sans CJK", "paused", DisplayName = "U+4F60, the CJK file packaged, downloads paused")]
	[DataRow(0x4F60, "Noto Sans CJK", "online", DisplayName = "U+4F60, the CJK file packaged, online")]
	public async Task When_A_Packaged_Family_Covers_A_Character_Then_It_Is_Chosen_Before_Any_Download(int codepoint, string packagedFamily, string network)
	{
		// The table lists another family first for these (Adlam, Bengali, Math), or filters it out until it is known to be packaged
		// (Symbols 2, CJK). A packaged family that covers the character comes first, online too, even as the first character the
		// service sees; while the host is out of reach the lookup ends at once (a loop would trip the source's call cap).
		var packagedFile = NotoFontFallbackService.FileNameOf(packagedFamily);
		var source = new PackagedSource(file => file == packagedFile, uri => uri.Scheme == "ms-appx" || network == "online" ? new MemoryStream(new byte[] { 1 }) : throw Offline());
		var now = Start;
		var reachability = new FallbackReachability(() => now);
		var SUT = NotoFontFallbackService.Create(source.Provider, reachability, source.IsPackaged);
		for (var i = 0; i < network switch { "paused" => 1, "stopped" => FallbackReachability.MaxFailures, _ => 0 }; i++)
		{
			now += TimeSpan.FromMinutes(5);
			reachability.ReportFailure("Noto Sans", Offline());
		}

		Assert.AreEqual(packagedFamily, await SUT.GetFontFamilyForCodepoint(codepoint).WaitAsync(TimeSpan.FromSeconds(10)));
		Assert.AreEqual(0, source.Remote, string.Join(", ", source.Opened));
	}

	[TestMethod]
	public async Task When_A_Lookup_Pass_Can_Fetch_Nothing_Then_The_Lookup_Ends()
	{
		// Whatever the selection does, a pass that fetches nothing ends the lookup as "not available": here every family answers
		// "packaged" when the lookup asks and "needs the host" when the fetch does, which would otherwise ask again for ever.
		var asks = new Dictionary<string, int>();
		var requests = new List<string>();
		var reachability = new FallbackReachability(() => Start);
		// The session's first failure doesn't pause; the second does.
		reachability.ReportFailure("Noto Sans", Offline());
		reachability.ReportFailure("Noto Sans", Offline());
		var SUT = new CoverageTableFontFallbackService(
			Coverage,
			Recorder(requests, _ => new MemoryStream(new byte[] { 1 })),
			reachability,
			family =>
			{
				asks[family] = asks.GetValueOrDefault(family) + 1;
				if (asks.Values.Sum() > 1000)
				{
					throw new InvalidOperationException("The lookup asked again in a loop.");
				}

				return Task.FromResult(asks[family] % 2 == 0);
			});

		Assert.IsNull(await SUT.GetFontFamilyForCodepoint(0x0627).WaitAsync(TimeSpan.FromSeconds(10)));
		Assert.AreEqual(0, requests.Count, string.Join(", ", requests));
	}

	[TestMethod]
	public async Task When_The_App_Ships_A_Fallback_Font_Then_The_Real_Asset_List_Finds_It()
	{
		// No fakes: SamplesApp ships Assets/Fonts/NotoSansArabic-Regular.ttf, and not Noto Sans Math.
		Assert.AreEqual("NotoSansArabic-Regular.ttf", NotoFontFallbackService.FileNameOf("Noto Sans Arabic"));
		Assert.IsTrue(await NotoFontFallbackService.IsPackagedAsync(NotoFontFallbackService.FileNameOf("Noto Sans Arabic")).WaitAsync(TimeSpan.FromSeconds(30)));
		Assert.IsFalse(await NotoFontFallbackService.IsPackagedAsync(NotoFontFallbackService.FileNameOf("Noto Sans Math")).WaitAsync(TimeSpan.FromSeconds(30)));
	}

	[TestMethod]
	public void When_Downloads_Stay_Paused_Then_The_Files_Not_Fetched_Are_Named_Once()
	{
		// The first failure that pauses names its file; the next one names, once, the files not fetched meanwhile: the first five
		// and a count. The session's first failure, before them, is one dropped request: nothing is logged above Debug.
		var now = Start;
		var reachability = new FallbackReachability(() => now, fileName: static family => family + ".ttf");
		var loggedBefore = FallbackReachability.LoggedForTests;

		reachability.ReportFailure("A", Offline());
		Assert.AreEqual(loggedBefore, FallbackReachability.LoggedForTests);
		reachability.ReportFailure("A", Offline());
		StringAssert.Contains(FallbackReachability.LastLogForTests, NotoFontFallbackService.PackagedFontFolder + "A.ttf");
		reachability.ReportFailure("B", Offline());
		foreach (var family in new[] { "C", "B", "D", "E", "F", "G", "G", "F", "G" })
		{
			reachability.NoteNotFetched(family);
		}

		now += TimeSpan.FromSeconds(30);
		reachability.ReportFailure("H", Offline());
		Assert.AreEqual($"Not fetched while fallback font downloads were paused: B.ttf, C.ttf, D.ttf, E.ttf, F.ttf and 2 more. To draw the text that needs them without the network, ship these files under {NotoFontFallbackService.PackagedFontFolder}.", FallbackReachability.LastLogForTests);

		now += TimeSpan.FromMinutes(1);
		reachability.ReportFailure("I", Offline());
		Assert.AreEqual(2, FallbackReachability.LoggedForTests - loggedBefore, "Once per outage.");

		// The stop names them again, with a file first needed since: here, one of the "more".
		for (var i = 0; i < 3; i++)
		{
			now += TimeSpan.FromMinutes(5);
			reachability.ReportFailure("I", Offline());
		}

		StringAssert.EndsWith(FallbackReachability.LastLogForTests, $"ship these files under {NotoFontFallbackService.PackagedFontFolder}: B.ttf, C.ttf, D.ttf, E.ttf, F.ttf and 3 more.");

		// An answer ends the outage: the next one names its own files.
		reachability.ReportAnswered();
		reachability.ReportFailure("A", Offline());
		reachability.ReportFailure("A", Offline());
		reachability.NoteNotFetched("C");
		now += TimeSpan.FromSeconds(30);
		reachability.ReportFailure("D", Offline());
		StringAssert.Contains(FallbackReachability.LastLogForTests, "paused: C.ttf, D.ttf. To draw");
	}

	[TestMethod]
	[DataRow(false, DisplayName = "the download fails too")]
	[DataRow(true, DisplayName = "the download succeeds")]
	public async Task When_Packaged_File_Fails_To_Load_Then_It_Is_Downloaded_Once(bool downloadSucceeds)
	{
		// The packaged copy isn't read again, and the family goes the remote way under the same pauses: no loop. A download that
		// succeeds, whatever was tried before it, clears the pause, and the next character that needs a font fetches it.
		var now = Start;
		var emojiFile = NotoFontFallbackService.FileNameOf(EmojiFallbackData.FontFamily);
		var hostBack = false;
		var source = new PackagedSource(file => file == emojiFile, uri =>
		{
			if (uri.Scheme == "ms-appx")
			{
				throw new IOException("Unreadable.");
			}

			hostBack |= uri.ToString().EndsWith(emojiFile, StringComparison.Ordinal) && downloadSucceeds;
			return hostBack ? new MemoryStream(new byte[] { 1 }) : throw Offline();
		});
		var reachability = new FallbackReachability(() => now);
		var SUT = NotoFontFallbackService.Create(source.Provider, reachability, source.IsPackaged);

		// A text font fails first: downloads are paused; then, after the pause, the first emoji.
		Assert.IsNull(await SUT.GetFontFamilyForCodepoint(0x0627).WaitAsync(TimeSpan.FromSeconds(10)));
		now += TimeSpan.FromSeconds(30);
		var emoji = await SUT.GetFontFamilyForCodepoint(0x1F600).WaitAsync(TimeSpan.FromSeconds(10));
		for (var i = 0; i < 3; i++)
		{
			await SUT.GetFontFamilyForCodepoint(0x1F601 + i).WaitAsync(TimeSpan.FromSeconds(10));
		}

		Assert.AreEqual(1, source.Opened.Count(uri => uri.StartsWith("ms-appx:", StringComparison.Ordinal)), string.Join(", ", source.Opened));
		Assert.AreEqual(1, source.Opened.Count(uri => uri.StartsWith("https:", StringComparison.Ordinal) && uri.EndsWith(emojiFile, StringComparison.Ordinal)), string.Join(", ", source.Opened));
		Assert.AreEqual(downloadSucceeds, emoji is not null);
		Assert.AreEqual(downloadSucceeds, reachability.CanRequest, "A remote answer clears the pause; a packaged failure doesn't touch it.");
		if (downloadSucceeds)
		{
			Assert.IsNotNull(await SUT.GetFontFamilyForCodepoint(0x0627).WaitAsync(TimeSpan.FromSeconds(10)), "The next missing character fetches.");
		}
	}

	[TestMethod]
	[DataRow("fails", DisplayName = "the asset list fails")]
	[DataRow("slow", DisplayName = "the asset list outlasts its time")]
	public async Task When_Asset_List_Lookup_Fails_Then_The_File_Counts_As_Not_Packaged(string how)
	{
		var packaged = await NotoFontFallbackService.IsPackaged(
			async _ =>
			{
				if (how == "fails")
				{
					throw new InvalidOperationException("The asset list couldn't be read.");
				}

				await Task.Delay(1500);
				return true;
			},
			"NotoSansMath-Regular.ttf",
			TimeSpan.FromMilliseconds(300));

		Assert.IsFalse(packaged);
	}

	[TestMethod]
	public async Task When_Text_Has_No_Emoji_Then_No_Sequence_Is_Scanned()
	{
		// A long non-Latin text, and numbers, cost one table lookup per character, not a grapheme cluster scan.
		var text = string.Concat(Enumerable.Repeat("\u0416\u0438\u0437\u043D\u044C \u4E2D\u6587 2024 ", 1000));
		var before = UnicodeText.EmojiClusterScansForTests;
		var textBlock = new TextBlock { Text = text, TextWrapping = TextWrapping.Wrap, Width = 400 };
		try
		{
			await UITestHelper.Load(textBlock);
			Assert.AreEqual(before, UnicodeText.EmojiClusterScansForTests, "No emoji, so no sequence should be scanned.");
		}
		finally
		{
			WindowHelper.WindowContent = null;
		}
	}

	[TestMethod]
	[DataRow(false, DisplayName = "without CJK text")]
	[DataRow(true, DisplayName = "with CJK text, punctuation first")]
	public async Task When_Page_Of_Mixed_Text_Laid_Out_Then_Exactly_These_Fallback_Families_Are_Fetched(bool withCjk)
	{
		// A guard for the fallback's choices: what a page of everyday text makes the browser download, by family name (Noto Sans Math
		// for the check mark and arrows, Noto Sans Symbols 2 for bare symbols no other font has, Noto Sans CJK only for CJK text). The
		// requests are recorded, not downloaded: every family gets the emoji font's bytes, a font that loads, so this checks only which
		// families were asked for (bytes that don't load would send the fallback on to the next family).
		var bytes = await GetEmojiFontBytes();
		var fetched = new List<string>();
		FontFallback.SetFallbackServiceForTests(NotoFontFallbackService.Create(async (family, _, _, _, _) =>
		{
			await Record(fetched, family);
			await Task.Yield();
			return new MemoryStream(bytes, writable: false);
		}));
		try
		{
			var page = new StackPanel
			{
				Children =
				{
					new TextBlock { Text = "Plain text 0123456789, no emoji at all." },
					new TextBlock { Text = "\u2713 \u2192 \u2191 \u2193 \u2022 \u2026 \u2014 \u00A9" },
					new TextBlock { Text = "\U0001F44D 3 \U0001F604 2 \u2764\uFE0F 1 \U0001F468\u200D\U0001F469\u200D\U0001F467" },
					new TextBlock { Text = "\u2764 \u270F" },
					new Button { Content = "\U0001F5D1\uFE0F Delete" },
				},
			};
			if (withCjk)
			{
				// An ideographic space and brackets first, then ideographs: all of it takes Noto Sans CJK.
				page.Children.Add(new TextBlock { Text = "\u3000\u300C\u4F60\u597D\uFF0C\u4E16\u754C\uFF01\u300D\u3010\u91CD\u8981\u3011" });
				page.Children.Add(new TextBlock { Text = "\u4FA1\u683C \u2192 100\u5186" });
			}

			await UITestHelper.Load(page);
			for (var i = 0; i < 10; i++)
			{
				await Task.Delay(100);
				await WindowHelper.WaitForIdle();
			}

			var expected = new List<string> { EmojiFallbackData.FontFamily, "Noto Sans Math", "Noto Sans Symbols 2" };
			if (withCjk)
			{
				expected.Add("Noto Sans CJK");
			}

			CollectionAssert.AreEquivalent(
				expected,
				fetched,
				string.Join(", ", fetched));
		}
		finally
		{
			WindowHelper.WindowContent = null;
			FontFallback.SetFallbackServiceForTests(null);
		}
	}

	[TestMethod]
	[DataRow(SurrogateSample.LoneHighAtEnd)]
	[DataRow(SurrogateSample.LoneLowAtStart)]
	[DataRow(SurrogateSample.PairSplitAcrossRuns)]
	public async Task When_Emoji_Next_To_Lone_Surrogate_Then_Laid_Out(SurrogateSample sample)
	{
		// Typing or an IME commit can leave half a surrogate pair in the text for a moment; an inline boundary can split one.
		await LoadEmojiFont();
		var textBlock = new TextBlock { FontSize = FontSize, Foreground = new SolidColorBrush(TextColor) };
		switch (sample)
		{
			case SurrogateSample.LoneHighAtEnd:
				textBlock.Text = "\U0001F600 \uD83D";
				break;
			case SurrogateSample.LoneLowAtStart:
				textBlock.Text = "\uDE00 \U0001F600";
				break;
			default:
				textBlock.Inlines.Add(new Run { Text = "\U0001F600 \uD83D" });
				textBlock.Inlines.Add(new Run { Text = "\uDE00 \U0001F44D" });
				break;
		}

		var root = new StackPanel { Background = new SolidColorBrush(Microsoft.UI.Colors.White), Padding = new Thickness(8), Children = { textBlock } };
		try
		{
			await UITestHelper.Load(root);
			var colorPixels = 0;
			for (var start = Environment.TickCount64; colorPixels <= ColorPixelThreshold && Environment.TickCount64 - start < RenderTimeoutMs;)
			{
				await WindowHelper.WaitForIdle();
				colorPixels = CountColorPixels(await UITestHelper.ScreenShot(textBlock));
			}

			Assert.IsGreaterThan(ColorPixelThreshold, colorPixels, "The whole emoji next to the lone surrogate should render in colour.");
		}
		finally
		{
			WindowHelper.WindowContent = null;
		}
	}

	// A response whose first bytes arrive, then nothing more.
	private sealed class TricklingThenStalledStream : Stream
	{
		private bool _sent;

		public override bool CanRead => true;
		public override bool CanSeek => false;
		public override bool CanWrite => false;
		public override long Length => throw new NotSupportedException();
		public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); }

		public override int Read(byte[] buffer, int offset, int count) => throw new NotSupportedException();

		public override async ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
		{
			if (!_sent)
			{
				_sent = true;
				buffer.Span[0] = 1;
				return 1;
			}

			await Task.Delay(Timeout.Infinite, cancellationToken);
			return 0;
		}

		public override void Flush()
		{
		}

		public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();

		public override void SetLength(long value) => throw new NotSupportedException();

		public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
	}

	private static async Task Settle()
	{
		for (var i = 0; i < 5; i++)
		{
			await Task.Delay(20);
			await WindowHelper.WaitForIdle();
		}

		AssertUnderRequestCap();
	}

	private static readonly TimeSpan Start = TimeSpan.FromHours(1);

	private static HttpRequestException Offline() => new("TypeError: Failed to fetch");

	// Past this many font requests, a test's fallback has lost its pause: the request never completes, and the test fails
	// rather than hanging.
	private const int RequestCap = 50;
	private static bool _overRequestCap;

	[TestCleanup]
	public void ForgetFailures() => FallbackReachability.IsHostFailing = false;

	[TestInitialize]
	public void ResetRequestCap() => _overRequestCap = false;

	private static Task Record(List<string> requests, string family)
	{
		requests.Add(family);
		if (requests.Count <= RequestCap)
		{
			return Task.CompletedTask;
		}

		_overRequestCap = true;
		return Task.Delay(Timeout.Infinite);
	}

	private static void AssertUnderRequestCap()
	{
		if (_overRequestCap)
		{
			_overRequestCap = false;
			Assert.Fail($"More than {RequestCap} font requests: the fallback asked in a loop.");
		}
	}

	// Colour pixels in an element already on screen, once they show up (5 seconds at most).
	private static async Task<int> WaitForColorPixels(FrameworkElement element)
	{
		var colorPixels = 0;
		for (var i = 0; i < 50 && colorPixels <= ColorPixelThreshold; i++)
		{
			await Task.Delay(100);
			colorPixels = CountColorPixels(await UITestHelper.ScreenShot(element));
		}

		return colorPixels;
	}

	// Sends one byte per interval, and never stalls.
	private sealed class SlowStream(int length, TimeSpan interval) : Stream
	{
		private int _sent;

		public override bool CanRead => true;
		public override bool CanSeek => false;
		public override bool CanWrite => false;
		public override long Length => throw new NotSupportedException();
		public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); }

		public override int Read(byte[] buffer, int offset, int count) => throw new NotSupportedException();

		public override async ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
		{
			if (_sent == length)
			{
				return 0;
			}

			await Task.Delay(interval, cancellationToken);
			buffer.Span[0] = 1;
			_sent++;
			return 1;
		}

		public override void Flush()
		{
		}

		public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();

		public override void SetLength(long value) => throw new NotSupportedException();

		public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
	}

	private static readonly List<FontFallbackCoverageRange> Coverage = FallbackFontMaps.CodepointsToFontFamilies.Select(row => new FontFallbackCoverageRange(row.start, row.end, row.fonts)).ToList();

	// A font source that records the families asked for and answers with what the test gives.
	private static Func<string, FontWeight, FontStretch, FontStyle, CancellationToken, Task<Stream?>> Recorder(List<string> requests, Func<string, Stream?> answer)
		=> async (family, _, _, _, _) =>
		{
			await Record(requests, family);
			await Task.Yield();
			return answer(family);
		};

	private static Task<bool> Preload(string family)
		=> global::Microsoft.UI.Xaml.FontFamilyHelper.PreloadAsync(family, new FontWeight(400), FontStretch.Normal, FontStyle.Normal);

	// The browser's fallback with a recorded source: the emoji font's real bytes (or none, as if offline), and nothing for
	// the text families. Returns the families asked for, in order.
	private static List<string> UseFallbackService() => UseFallbackService(null);

	private static async Task<List<string>> UseFallbackService(bool emojiLoads)
		=> UseFallbackService(emojiLoads ? await GetEmojiFontBytes() : null);

	private static List<string> UseFallbackService(byte[]? bytes)
	{
		var requests = new List<string>();
		FontFallback.SetFallbackServiceForTests(NotoFontFallbackService.Create(async (family, _, _, _, _) =>
		{
			await Record(requests, family);
			await Task.Yield();
			return family == EmojiFallbackData.FontFamily && bytes is not null ? new MemoryStream(bytes, writable: false) : null;
		}));
		FontDetailsCache.ClearForTests();
		return requests;
	}

	// Every request fails, and downloads stay paused.
	private static void UseUnreachableHost()
	{
		FontFallback.SetFallbackServiceForTests(NotoFontFallbackService.Create(Recorder(new List<string>(), static _ => throw Offline()), new FallbackReachability(static () => Start)));
		FontDetailsCache.ClearForTests();
	}

	// The host is back, with no failure on record; the fonts the texts already use are kept.
	private static List<string> UseReachableHost(byte[] emojiBytes)
	{
		var requests = new List<string>();
		FontFallback.SetFallbackServiceForTests(NotoFontFallbackService.Create(Recorder(requests, _ => new MemoryStream(emojiBytes, writable: false)), new FallbackReachability()));
		return requests;
	}

	private static void RestoreFallbackService()
	{
		WindowHelper.WindowContent = null;
		FontFallback.SetFallbackServiceForTests(null);
		FontDetailsCache.ClearForTests();
		AssertUnderRequestCap();
	}

	private static byte[]? _emojiFontBytes;

	// The pinned font's bytes, downloaded once, to stand in for a fetch the test records.
	internal static async Task<byte[]> GetEmojiFontBytes()
	{
		if (_emojiFontBytes is null)
		{
			using var stream = (MemoryStream)(await NotoFontFallbackService.FetchEmojiFontStream(global::Uno.Helpers.AppDataUriEvaluator.OpenReadAsync, TimeSpan.FromMinutes(2), CancellationToken.None))!;
			_emojiFontBytes = stream.ToArray();
		}

		return _emojiFontBytes;
	}

	// The first emoji fetches the font; once it is there, text that uses it renders within a few frames.
	private static async Task LoadEmojiFont()
	{
		var font = await FontDetailsCache.GetFontForCodepoint(0x1F600, (float)FontSize, new FontWeight(400), FontStretch.Normal, FontStyle.Normal);
		Assert.IsNotNull(font, "The colour emoji font should load.");
	}

	private static string Describe(string text)
		=> string.Join(" ", text.EnumerateRunes().Select(r => $"U+{r.Value:X4}"));

	// Colour pixels in the element beyond those of the same element showing plain text (a focus or accent border).
	private static async Task<int> WaitForColorPixels(Host host, string text, bool expectColor)
	{
		var baseline = await Render(host, "A", static _ => Task.CompletedTask);
		var result = 0;
		await Render(host, text, async element =>
		{
			var start = Environment.TickCount64;
			var timeout = expectColor ? RenderTimeoutMs : 1000;
			while (true)
			{
				result = CountColorPixels(await UITestHelper.ScreenShot(element)) - baseline;
				if ((expectColor && result > ColorPixelThreshold) || Environment.TickCount64 - start > timeout)
				{
					return;
				}

				await Task.Delay(200);
				await WindowHelper.WaitForIdle();
			}
		});
		return result;
	}

	private static async Task<int> Render(Host host, string text, Func<FrameworkElement, Task> measure)
	{
		var root = new StackPanel { Background = new SolidColorBrush(Microsoft.UI.Colors.White), Padding = new Thickness(8) };
		FrameworkElement element;
		MenuFlyout? flyout = null;
		switch (host)
		{
			case Host.Button:
				element = new Button { Content = text, FontSize = FontSize, Foreground = new SolidColorBrush(TextColor) };
				root.Children.Add(element);
				break;
			case Host.TextBox:
				element = new TextBox { Text = text, FontSize = FontSize, MinWidth = 200, Foreground = new SolidColorBrush(TextColor) };
				root.Children.Add(element);
				break;
			case Host.MenuFlyoutItem:
				element = new MenuFlyoutItem { Text = text, FontSize = FontSize, Foreground = new SolidColorBrush(TextColor) };
				flyout = new MenuFlyout { Items = { (MenuFlyoutItem)element } };
				root.Children.Add(new Button { Content = "Open", Flyout = flyout });
				break;
			default:
				element = new TextBlock
				{
					Text = text,
					FontSize = FontSize,
					Foreground = new SolidColorBrush(TextColor),
					FlowDirection = host is Host.TextBlockRtl ? FlowDirection.RightToLeft : FlowDirection.LeftToRight,
				};
				root.Children.Add(element);
				break;
		}

		try
		{
			await UITestHelper.Load(root);
			if (flyout is not null)
			{
				flyout.ShowAt(root.Children[0] as FrameworkElement);
				await WindowHelper.WaitFor(() => element.IsLoaded && element.ActualWidth > 0);
				await WindowHelper.WaitForIdle();
			}

			await measure(element);
			return CountColorPixels(await UITestHelper.ScreenShot(element));
		}
		finally
		{
			flyout?.Hide();
			WindowHelper.WindowContent = null;
			await WindowHelper.WaitForIdle();
		}
	}

	// Pixels of the blue text, or of anything else drawn darker than the white background.
	private static int CountInkPixels(RawBitmap bitmap)
	{
		var count = 0;
		for (var y = 0; y < bitmap.Height; y++)
		{
			for (var x = 0; x < bitmap.Width; x++)
			{
				var pixel = bitmap.GetPixel(x, y);
				if (pixel.A > 200 && pixel.R < 128)
				{
					count++;
				}
			}
		}

		return count;
	}

	private static int CountColorPixels(RawBitmap bitmap)
	{
		var count = 0;
		for (var y = 0; y < bitmap.Height; y++)
		{
			for (var x = 0; x < bitmap.Width; x++)
			{
				// Blue over white keeps B at 255 and R equal to G.
				var pixel = bitmap.GetPixel(x, y);
				if (pixel.A > 200 && (pixel.B < 230 || Math.Abs(pixel.R - pixel.G) > 40))
				{
					count++;
				}
			}
		}

		return count;
	}
}
