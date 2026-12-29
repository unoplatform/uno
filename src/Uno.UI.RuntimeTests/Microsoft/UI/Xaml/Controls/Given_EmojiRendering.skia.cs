#nullable enable

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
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
	[DataRow("\U0001F44D\U0001F3FD", DisplayName = "thumbs up, medium skin tone")]
	[DataRow("\U0001F468\u200D\U0001F469\u200D\U0001F467", DisplayName = "family ZWJ sequence")]
	public async Task When_Colour_Emoji_Font_Is_Listed_After_A_Text_Font_Then_A_Sequence_Stays_In_It(string sequence)
	{
		// FontFamily="Roboto, <the app's copy of Noto Color Emoji>": the listed colour font draws the sequence whole, as the
		// first family would, and the fallback's emoji font isn't asked for.
		var requests = UseFallbackService();
		var (emoji, folder) = await WriteLocalFont("Noto-COLRv1.ttf", await GetEmojiFontBytes());
		var family = RobotoFont + ", " + emoji;
		try
		{
			Assert.IsTrue(await Preload(family), "The listed fonts load.");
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
	public async Task When_Monochrome_Emoji_Font_Is_Listed_After_A_Text_Font_Then_A_Sequence_Stays_In_It()
	{
		// As for a font that isn't in a list: nothing is downloaded, unless U+FE0F asks for colour.
		var requests = await UseFallbackService(emojiLoads: true);
		var (emoji, folder) = await WriteLocalFont("NotoEmoji.ttf", await Download(MonochromeEmojiFontUrl));
		var family = RobotoFont + ", " + emoji;
		try
		{
			Assert.IsTrue(await Preload(family), "The listed fonts load.");
			var sequence = new TextBlock { Text = "\U0001F44D\U0001F3FD", FontFamily = new FontFamily(family), FontSize = FontSize, Foreground = new SolidColorBrush(TextColor) };
			await UITestHelper.Load(new Border { Background = new SolidColorBrush(Microsoft.UI.Colors.White), Child = sequence });
			await Settle();

			Assert.AreEqual(0, requests.Count, string.Join(", ", requests));
			Assert.IsLessThan(ColorPixelThreshold / 4, CountColorPixels(await UITestHelper.ScreenShot(sequence)), "Drawn in the text's colour.");

			sequence.Text = "\U0001F44D\uFE0F";
			Assert.IsGreaterThan(ColorPixelThreshold, await WaitForColorPixels(sequence));
		}
		finally
		{
			RestoreFallbackService();
			await folder.DeleteAsync(Windows.Storage.StorageDeleteOption.PermanentDelete);
		}
	}

	[TestMethod]
	public async Task When_Listed_Fallback_Family_Cannot_Draw_A_Character_Then_It_Is_Not_Downloaded()
	{
		// Noto Sans Arabic is listed but has no CJK: the CJK text doesn't download it, only the font the fallback picks for CJK.
		var requests = UseFallbackService();
		try
		{
			var text = new TextBlock { Text = "\u65E5\u672C", FontFamily = new FontFamily(RobotoFont + ", Noto Sans Arabic"), FontSize = FontSize };
			await UITestHelper.Load(text);
			for (var i = 0; i < 50 && requests.Count == 0; i++)
			{
				await Task.Delay(100);
			}

			await Settle();
			Assert.AreNotEqual(0, requests.Count, "The CJK text asks the fallback for a font.");
			CollectionAssert.DoesNotContain(requests, "Noto Sans Arabic", string.Join(", ", requests));
		}
		finally
		{
			RestoreFallbackService();
		}
	}

	[TestMethod]
	[DataRow(false, DisplayName = "listed after the text's font")]
	[DataRow(true, DisplayName = "listed first")]
	public async Task When_Listed_Fallback_Family_Downloads_After_The_Text_Was_Laid_Out_Then_Its_Next_Layout_Takes_It(bool listedFirst)
	{
		// Laid out before any download, the text passes the family over and keeps no miss for it, wherever it is listed: the
		// preload then reports it loaded, and the text's next layout draws with it.
		var (requests, gate) = await UseListedFallbackFamily(succeeds: true);
		gate.SetResult();
		var family = listedFirst ? ListedFallbackFamily + ", " + RobotoFont : RobotoFont + ", " + ListedFallbackFamily;
		try
		{
			var waiting = UnicodeText.FamilyListenersForTests(ListedFallbackFamily);
			var sut = new TextBlock { Text = ArabicText, FontFamily = new FontFamily(family), FontSize = FontSize };
			var expected = new TextBlock { Text = ArabicText, FontFamily = new FontFamily(CascadiaFont), FontSize = FontSize };
			await UITestHelper.Load(new StackPanel { Children = { sut, expected } });
			await Settle();
			CollectionAssert.DoesNotContain(requests, ListedFallbackFamily, "Naming the family doesn't download it.");
			Assert.AreEqual(waiting, UnicodeText.FamilyListenersForTests(ListedFallbackFamily), "Nothing downloads the family, so the text doesn't wait for it.");
			Assert.AreNotEqual(expected.ActualWidth, sut.ActualWidth, "Before the download, the listed family can't draw.");

			Assert.IsTrue(await Preload(family), "Each listed family loads.");
			sut.InvalidateMeasure();
			await UITestHelper.WaitFor(
				() => sut.ActualWidth == expected.ActualWidth,
				RenderTimeoutMs,
				$"The text is {sut.ActualWidth} wide, {expected.ActualWidth} in the listed family.");
		}
		finally
		{
			RestoreFallbackService();
		}
	}

	[TestMethod]
	public async Task When_Listed_Fallback_Family_Is_Downloading_Then_Each_Waiting_Text_Is_Laid_Out_Again_Once()
	{
		// While a preload downloads the family, the texts that pass it over wait for it, each once however often it is laid
		// out, and each is laid out again once when it arrives.
		const int Texts = 1000;
		var (requests, gate) = await UseListedFallbackFamily(succeeds: true);
		var family = RobotoFont + ", " + ListedFallbackFamily;
		try
		{
			var preload = Preload(family);
			await WaitForRequest(requests);

			var panel = new StackPanel();
			for (var i = 0; i < Texts; i++)
			{
				panel.Children.Add(new TextBlock { Text = ArabicText, FontFamily = new FontFamily(family), FontSize = FontSize });
			}

			var expected = new TextBlock { Text = ArabicText, FontFamily = new FontFamily(CascadiaFont), FontSize = FontSize };
			panel.Children.Add(expected);
			await UITestHelper.Load(new ScrollViewer { Content = panel });
			foreach (var child in panel.Children)
			{
				child.InvalidateMeasure();
			}

			await Settle();
			Assert.AreEqual(Texts, UnicodeText.FamilyListenersForTests(ListedFallbackFamily));

			var relayouts = UnicodeText.FamilyRelayoutsForTests;
			gate.SetResult();
			Assert.IsTrue(await preload, "Each listed family loads.");
			var sut = (TextBlock)panel.Children[Texts - 1];
			await UITestHelper.WaitFor(
				() => sut.ActualWidth == expected.ActualWidth,
				RenderTimeoutMs,
				$"The text is {sut.ActualWidth} wide, {expected.ActualWidth} in the listed family.");
			await Settle();

			Assert.AreEqual(Texts, UnicodeText.FamilyRelayoutsForTests - relayouts);
			Assert.AreEqual(0, UnicodeText.FamilyListenersForTests(ListedFallbackFamily));
		}
		finally
		{
			RestoreFallbackService();
		}
	}

	[TestMethod]
	public async Task When_Listed_Fallback_Family_Download_Fails_Then_The_Waiting_Text_Is_Released_And_Not_Laid_Out_Again()
	{
		var (requests, gate) = await UseListedFallbackFamily(succeeds: false);
		var family = RobotoFont + ", " + ListedFallbackFamily;
		try
		{
			var preload = Preload(family);
			await WaitForRequest(requests);
			await UITestHelper.Load(new TextBlock { Text = ArabicText, FontFamily = new FontFamily(family), FontSize = FontSize });
			await Settle();
			Assert.AreEqual(1, UnicodeText.FamilyListenersForTests(ListedFallbackFamily));

			var relayouts = UnicodeText.FamilyRelayoutsForTests;
			gate.SetResult();
			Assert.IsFalse(await preload, "The listed fallback family didn't load.");
			await Settle();

			Assert.AreEqual(0, UnicodeText.FamilyListenersForTests(ListedFallbackFamily));
			Assert.AreEqual(0, UnicodeText.FamilyRelayoutsForTests - relayouts);
		}
		finally
		{
			RestoreFallbackService();
		}
	}

	[TestMethod]
	public async Task When_Text_Waiting_For_A_Listed_Fallback_Family_Leaves_The_Tree_Then_It_Is_Collected()
	{
		var (requests, gate) = await UseListedFallbackFamily(succeeds: true);
		var family = RobotoFont + ", " + ListedFallbackFamily;
		try
		{
			// The fallback's own lookup for the Arabic letters settles first (this fallback has no Arabic font), so that only the
			// wait for the listed family could keep the text: a text waiting for the fallback's answer is held until it comes.
			await UITestHelper.Load(new TextBlock { Text = ArabicText, FontFamily = new FontFamily(RobotoFont), FontSize = FontSize });
			for (int i = 0, settled = 0; i < 50 && settled < 3; i++)
			{
				var count = requests.Count;
				await Settle();
				settled = requests.Count == count ? settled + 1 : 0;
			}

			WindowHelper.WindowContent = null;
			var preload = Preload(family);
			await WaitForRequest(requests);
			var waiting = UnicodeText.FamilyListenersForTests(ListedFallbackFamily);
			var reference = await LoadWaitingText(family);
			Assert.AreEqual(waiting + 1, UnicodeText.FamilyListenersForTests(ListedFallbackFamily), "The text waits for the family.");

			WindowHelper.WindowContent = null;
			var references = new List<WeakReference> { reference };
			await LeakTestHelper.CollectAsync(references);
			Assert.IsFalse(reference.IsAlive, "The download still holds the text.");

			gate.SetResult();
			await preload;
		}
		finally
		{
			RestoreFallbackService();
		}
	}

	// In its own method, so no local of the caller keeps the text alive.
	private static async Task<WeakReference> LoadWaitingText(string family)
	{
		var text = new TextBlock { Text = ArabicText, FontFamily = new FontFamily(family), FontSize = FontSize };
		await UITestHelper.Load(text);
		await Settle();
		return new WeakReference(text);
	}

	// Cascadia Code's bytes stand in for a fallback family the fallback never picks for Arabic (Noto Sans Armenian), so the
	// Arabic it draws is told apart by width. Its download waits for the gate, then succeeds or fails (no bytes).
	private const string ListedFallbackFamily = "Noto Sans Armenian";
	private const string ArabicText = "\u0628\u0628\u0628\u0628\u0628\u0628";

	private static async Task<(List<string> Requests, TaskCompletionSource Gate)> UseListedFallbackFamily(bool succeeds)
	{
		var cascadia = succeeds ? await ReadAppFont(CascadiaFont.Split('#')[0]) : null;
		var requests = new List<string>();
		var gate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
		FontFallback.SetFallbackServiceForTests(NotoFontFallbackService.Create(async (family, _, _, _, _) =>
		{
			requests.Add(family);
			await Task.Yield();
			if (family == ListedFallbackFamily)
			{
				await gate.Task;
				return cascadia is null ? null : new MemoryStream(cascadia, writable: false);
			}

			await Task.Yield();
			return null;
		}));
		FontDetailsCache.ClearForTests();
		return (requests, gate);
	}

	private static async Task WaitForRequest(List<string> requests)
	{
		for (var i = 0; i < 50 && !requests.Contains(ListedFallbackFamily); i++)
		{
			await Task.Delay(100);
		}

		CollectionAssert.Contains(requests, ListedFallbackFamily, "The preload asks for the family.");
	}

	private const string RobotoFont = "ms-appx:///Uno.UI.RuntimeTests/Assets/Fonts/Roboto-Regular.ttf#Roboto";
	private const string CascadiaFont = "ms-appx:///Assets/Fonts/CascadiaCode-Regular.ttf#Cascadia Code";

	private static async Task<byte[]> ReadAppFont(string uri)
	{
		var file = await Windows.Storage.StorageFile.GetFileFromApplicationUriAsync(new Uri(uri));
		using var stream = await file.OpenStreamForReadAsync();
		using var copy = new MemoryStream();
		await stream.CopyToAsync(copy);
		return copy.ToArray();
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
	public async Task When_App_Font_Has_A_Symbol_In_Monochrome_Then_U_FE0F_Still_Takes_The_Colour_Emoji_Font()
	{
		// Noto Sans Symbols 2 has U+2764 in monochrome: with U+FE0F, the heart is drawn in colour by the emoji font.
		await UseFallbackService(emojiLoads: true);
		var (family, folder) = await WriteLocalFont("NotoSansSymbols2-Regular.ttf", await Download(FallbackFontMaps.FontWeightsToRawUrls["Noto Sans Symbols 2"]["Regular"]));
		try
		{
			Assert.IsTrue(await Preload(family), "The app's font loads.");
			var heart = new TextBlock { Text = "\u2764\uFE0F", FontFamily = new FontFamily(family), FontSize = FontSize, Foreground = new SolidColorBrush(TextColor) };
			await UITestHelper.Load(new StackPanel { Background = new SolidColorBrush(Microsoft.UI.Colors.White), Children = { heart } });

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

	private static async Task Settle()
	{
		for (var i = 0; i < 5; i++)
		{
			await Task.Delay(20);
			await WindowHelper.WaitForIdle();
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
			requests.Add(family);
			await Task.Yield();
			return family == EmojiFallbackData.FontFamily && bytes is not null ? new MemoryStream(bytes, writable: false) : null;
		}));
		FontDetailsCache.ClearForTests();
		return requests;
	}

	private static void RestoreFallbackService()
	{
		WindowHelper.WindowContent = null;
		FontFallback.SetFallbackServiceForTests(null);
		FontDetailsCache.ClearForTests();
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
