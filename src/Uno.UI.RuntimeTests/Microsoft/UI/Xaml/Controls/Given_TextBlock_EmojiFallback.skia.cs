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
	[TestCleanup]
	public void ForgetFailures() => FallbackReachability.IsHostFailing = false;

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
	[PlatformCondition(ConditionMode.Include, RuntimeTestPlatforms.Wasm)]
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
	[PlatformCondition(ConditionMode.Include, RuntimeTestPlatforms.Wasm)]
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

	[TestMethod]
	[PlatformCondition(ConditionMode.Include, RuntimeTestPlatforms.Wasm)]
	public async Task When_Emoji_Font_Used_At_Several_Sizes_Then_Its_File_Is_Loaded_Once()
	{
		var provider = new CountingProvider(FontProvider.Current);
		foreach (var size in new[] { 13.5f, 17.5f, 29.5f, 41.5f })
		{
			var font = await FontFallback.MatchCharacterAsync(provider, 0x1F600, new FontWeight(400), FontStretch.Normal, FontStyle.Normal, size);
			Assert.IsNotNull(font, $"No emoji font at {size}.");
			Assert.IsTrue(font.ContainsGlyph(0x1F600));
		}

		Assert.AreEqual(1, provider.LoadFontFileCalls, "Each size should be built from the one loaded file, not load the font's bytes again.");
	}

	[TestMethod]
	[PlatformCondition(ConditionMode.Include, RuntimeTestPlatforms.Wasm)]
	public async Task When_Emoji_Font_Fetched_Then_Its_Bytes_Are_Read_Once()
	{
		var before = GC.GetAllocatedBytesForCurrentThread();
		using var stream = await NotoFontFallbackService.FetchEmojiFontStream(CancellationToken.None);
		var allocated = GC.GetAllocatedBytesForCurrentThread() - before;

		Assert.IsNotNull(stream);
		Assert.IsTrue(((MemoryStream)stream).TryGetBuffer(out var buffer), "The fallback service should get the array itself, not a copy.");
		Assert.AreEqual(buffer.Count, buffer.Array!.Length, "One array of the font's size.");
		// The array, read at the size the response announces: not a buffer grown or copied again.
		Assert.IsLessThan(buffer.Count * 5L / 4, allocated, $"Fetching the {buffer.Count}-byte font allocated {allocated} bytes.");
	}

	[TestMethod]
	[DataRow(true, DisplayName = "the response gives its length")]
	[DataRow(false, DisplayName = "the response gives no length")]
	public async Task When_Font_Is_Read_Then_One_Array_Of_Its_Size_Is_Kept(bool announced)
	{
		var font = new byte[300_000];
		new Random(1).NextBytes(font);

		using var stream = await NotoFontFallbackService.ReadFontBytes(new ChunkedStream(font, announced), CancellationToken.None);

		Assert.IsTrue(((MemoryStream)stream).TryGetBuffer(out var buffer));
		Assert.AreEqual(font.Length, buffer.Array!.Length, "Exactly the font's size, trimmed once when the length wasn't known.");
		CollectionAssert.AreEqual(font, buffer.Array);
	}

	[TestMethod]
	public async Task When_Body_Ends_Before_The_Length_It_Gives_Then_The_Download_Stopped()
	{
		// A download cut short, not a different file: it is tried again after a pause, not marked failed.
		await Assert.ThrowsExactlyAsync<IOException>(() => NotoFontFallbackService.ReadFontBytes(new ChunkedStream(new byte[300_000], announced: true, length: 400_000), CancellationToken.None));
	}

	[TestMethod]
	public async Task When_Length_Is_Far_Past_Any_Font_Then_It_Is_Not_Allocated_Up_Front()
	{
		// A header can claim anything: 2 GB announced for a 300 KB body is a download that stopped, read without allocating 2 GB.
		var before = GC.GetAllocatedBytesForCurrentThread();
		await Assert.ThrowsExactlyAsync<IOException>(() => NotoFontFallbackService.ReadFontBytes(new ChunkedStream(new byte[300_000], announced: true, length: 2_000_000_000), CancellationToken.None));
		Assert.IsLessThan(64L * 1024 * 1024, GC.GetAllocatedBytesForCurrentThread() - before);
	}

	[TestMethod]
	[PlatformCondition(ConditionMode.Include, RuntimeTestPlatforms.Wasm)]
	[DataRow("not a font", DisplayName = "the response isn't a font")]
	[DataRow("404", DisplayName = "an error status")]
	public async Task When_Emoji_Font_Fails_Then_A_Symbol_That_A_Text_Font_Has_Is_Drawn_With_It(string how)
	{
		// U+26A1 is drawn in colour by the emoji font, and a text font has it too. When the emoji font can't be used, whether
		// the host answered with an error status or with bytes that aren't a font, the text font draws it.
		const int highVoltage = 0x26A1;
		var requests = new List<string>();
		FontFallback.SetFallbackServiceForTests(NotoFontFallbackService.Create(async (family, _, _, _, ct) =>
		{
			requests.Add(family);
			if (family == EmojiFallbackData.FontFamily)
			{
				await Task.Yield();
				return how == "404"
					? throw new System.Net.Http.HttpRequestException("Not found", null, System.Net.HttpStatusCode.NotFound)
					: new MemoryStream(new byte[1000], writable: false);
			}

			return await NotoFontFallbackService.FetchTextFontStream(new Uri(FallbackFontMaps.FontWeightsToRawUrls[family]["Regular"]), global::Uno.Helpers.AppDataUriEvaluator.OpenReadAsync, TimeSpan.FromSeconds(30), ct);
		}, new FallbackReachability()));
		try
		{
			var provider = new CountingProvider(FontProvider.Current);
			var font = await FontFallback.MatchCharacterAsync(provider, highVoltage, new FontWeight(400), FontStretch.Normal, FontStyle.Normal, 20);

			Assert.IsNotNull(font, string.Join(", ", requests));
			Assert.IsTrue(font.ContainsGlyph(highVoltage));
			Assert.AreEqual(1, requests.Count(family => family == EmojiFallbackData.FontFamily), string.Join(", ", requests));
		}
		finally
		{
			FontFallback.SetFallbackServiceForTests(null);
		}
	}

	// A response that arrives in chunks, with or without its length (by default, the content's).
	private sealed class ChunkedStream(byte[] content, bool announced, long? length = null) : Stream
	{
		private int _position;

		public override bool CanRead => true;
		public override bool CanSeek => false;
		public override bool CanWrite => false;
		public override long Length => announced ? length ?? content.Length : throw new NotSupportedException();
		public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); }

		public override int Read(byte[] buffer, int offset, int count) => throw new NotSupportedException();

		public override ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
		{
			var count = Math.Min(Math.Min(buffer.Length, 7_000), content.Length - _position);
			content.AsSpan(_position, count).CopyTo(buffer.Span);
			_position += count;
			return ValueTask.FromResult(count);
		}

		public override void Flush()
		{
		}

		public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();

		public override void SetLength(long value) => throw new NotSupportedException();

		public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
	}

	[TestMethod]
	[PlatformCondition(ConditionMode.Include, RuntimeTestPlatforms.Wasm)]
	public async Task When_Emoji_Response_Is_Not_A_Font_Then_It_Fails_Once_Where_It_Is_Loaded()
	{
		// Used as it arrives, as a text font is: bytes that aren't a font fail to load, logged once, and aren't asked for again.
		// The host answered, so the failure count starts over.
		var now = TimeSpan.FromHours(1);
		var reachability = new FallbackReachability(() => now);
		var requests = new List<string>();
		FontFallback.SetFallbackServiceForTests(NotoFontFallbackService.Create(async (family, _, _, _, _) =>
		{
			requests.Add(family);
			await Task.Yield();
			return new MemoryStream(new byte[1000], writable: false);
		}, reachability));
		try
		{
			reachability.ReportFailure("Noto Sans", new System.Net.Http.HttpRequestException("TypeError: Failed to fetch"));
			now += TimeSpan.FromSeconds(30);

			var provider = new CountingProvider(FontProvider.Current);
			for (var i = 0; i < 3; i++)
			{
				Assert.IsNull(await FontFallback.MatchCharacterAsync(provider, 0x1F600 + i, new FontWeight(400), FontStretch.Normal, FontStyle.Normal, 20));
			}

			Assert.AreEqual(1, requests.Count(family => family == EmojiFallbackData.FontFamily), string.Join(", ", requests));
			Assert.AreEqual(1, provider.LoadFontFileCalls, "The bytes are loaded once, and the failure kept.");

			reachability.ReportFailure("Noto Sans", new System.Net.Http.HttpRequestException("TypeError: Failed to fetch"));
			Assert.IsTrue(reachability.CanRequest, "An answer: one failure is a dropped request.");
			reachability.ReportFailure("Noto Sans", new System.Net.Http.HttpRequestException("TypeError: Failed to fetch"));
			now += TimeSpan.FromSeconds(30);
			Assert.IsTrue(reachability.CanRequest, "The next one pauses for 30 seconds, as the first one does.");
		}
		finally
		{
			FontFallback.SetFallbackServiceForTests(null);
		}
	}

	[TestMethod]
	public async Task When_Emoji_Font_Fails_To_Load_Then_It_Is_Tried_Again_Once_And_Paused()
	{
		var attempts = 0;
		var coverage = new[] { new FontFallbackCoverageRange(0x1F600, 0x1F650, [EmojiFallbackData.FontFamily]) };
		var SUT = new CoverageTableFontFallbackService(coverage, (_, _, _, _, _) =>
		{
			attempts++;
			throw new IOException("The download stopped.");
		});

		for (var i = 0; i < 5; i++)
		{
			Assert.IsNull(await SUT.GetFontFamilyForCodepoint(0x1F600 + i));
			Assert.IsNull(await SUT.GetFontStreamForFontFamily(EmojiFallbackData.FontFamily, new FontWeight(400), FontStretch.Normal, FontStyle.Normal));
		}

		Assert.AreEqual(2, attempts, "The first failure is made again at once; the second pauses downloads.");
	}

	[TestMethod]
	[PlatformCondition(ConditionMode.Include, RuntimeTestPlatforms.Wasm)]
	public async Task When_Fallback_Family_Named_Before_It_Is_Fetched_Then_It_Still_Loads()
	{
		// Noto Sans Tifinagh: a fallback family nothing else here needs, so it hasn't been fetched yet.
		const string family = "Noto Sans Tifinagh";
		const int yab = 0x2D31;
		var provider = new CountingProvider(FontProvider.Current);
		Assert.IsNull(await FontFallback.MatchFamilyAsync(provider, family, new FontWeight(400), FontStretch.Normal, FontStyle.Normal, 16), "Not fetched yet.");

		var font = await FontFallback.MatchCharacterAsync(provider, yab, new FontWeight(400), FontStretch.Normal, FontStyle.Normal, 16);
		Assert.IsNotNull(font, "Naming the family first must not keep it from loading as a fallback.");
		Assert.IsTrue(font.ContainsGlyph(yab));
		Assert.IsNotNull(await FontFallback.MatchFamilyAsync(provider, family, new FontWeight(400), FontStretch.Normal, FontStyle.Normal, 16), "Fetched now, so it resolves by name too.");
	}

	[TestMethod]
	public async Task When_Emoji_Font_Download_Stalls_Then_It_Is_Tried_Again_Once_And_Paused()
	{
		var attempts = 0;
		var SUT = new CoverageTableFontFallbackService(
			[new(0x1F600, 0x1F650, [EmojiFallbackData.FontFamily])],
			(_, _, _, _, ct) =>
			{
				attempts++;
				return NotoFontFallbackService.FetchEmojiFontStream((_, _) => Task.FromResult<Stream>(new StalledStream()), TimeSpan.FromMilliseconds(200), ct);
			});

		for (var i = 0; i < 3; i++)
		{
			var lookup = SUT.GetFontFamilyForCodepoint(0x1F600 + i);
			Assert.AreSame(lookup, await Task.WhenAny(lookup, Task.Delay(10000)), "The stalled download should time out.");
			Assert.IsNull(await lookup);
		}

		Assert.AreEqual(2, attempts, "The first failure is made again at once; the second pauses downloads.");
	}

	[TestMethod]
	public async Task When_Emoji_Font_Download_Is_Slow_But_Progressing_Then_It_Is_Not_Timed_Out()
	{
		// 30 chunks, 50 ms apart: 1.5 s in all, far past the 200 ms the test allows between two bytes.
		using var stream = await NotoFontFallbackService.FetchEmojiFontStream((_, _) => Task.FromResult<Stream>(new TricklingStream(chunks: 30, delayMs: 50)), TimeSpan.FromMilliseconds(200), CancellationToken.None);

		Assert.AreEqual(30_000, stream!.Length, "Every chunk arrived.");
	}

	// A response whose body arrives slowly, a chunk at a time.
	private sealed class TricklingStream(int chunks, int delayMs) : Stream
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
			if (_sent == chunks)
			{
				return 0;
			}

			await Task.Delay(delayMs, cancellationToken);
			_sent++;
			var length = Math.Min(1000, buffer.Length);
			buffer.Span[..length].Fill(1);
			return length;
		}

		public override void Flush()
		{
		}

		public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();

		public override void SetLength(long value) => throw new NotSupportedException();

		public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
	}

	// A response whose body never arrives.
	private sealed class StalledStream : Stream
	{
		public override bool CanRead => true;
		public override bool CanSeek => false;
		public override bool CanWrite => false;
		public override long Length => throw new NotSupportedException();
		public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); }

		public override int Read(byte[] buffer, int offset, int count) => throw new NotSupportedException();

		public override async ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
		{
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

	[TestMethod]
	[PlatformCondition(ConditionMode.Include, RuntimeTestPlatforms.Wasm)]
	public async Task When_Packaged_File_Opened_For_Reading_Then_It_Streams_Over_Http()
	{
		var uri = new Uri("ms-appx:///Assets/Fonts/NotoSansArabic-Regular.ttf");
		var file = await Windows.Storage.StorageFile.GetFileFromApplicationUriAsync(uri);
		var expected = (long)(await file.GetBasicPropertiesAsync()).Size;

		using var stream = await global::Uno.Helpers.AppDataUriEvaluator.OpenReadAsync(uri, CancellationToken.None);
		using var copy = new MemoryStream();
		await stream.CopyToAsync(copy);

		// Not a copy of the file in the local file system, which keeps the whole file in memory for the session.
		Assert.IsNotInstanceOfType<FileStream>(stream);
		Assert.AreEqual(expected, copy.Length);
	}

	private const string TextFamily = "Noto Sans Symbols 2";

	private static NotoFontFallbackService.EmojiAwareFallbackService CreateEmojiAware(bool textLoads, bool emojiLoads, List<string> fetched)
	{
		// U+2764 defaults to text, U+231A to emoji; the text font covers both, like Noto Sans Symbols 2.
		var text = new CoverageTableFontFallbackService([new(0x231A, 0x231B, [TextFamily]), new(0x2764, 0x2765, [TextFamily])], Provider(textLoads, fetched));
		var emoji = new CoverageTableFontFallbackService([new(0x231A, 0x231B, [EmojiFallbackData.FontFamily]), new(0x2764, 0x2765, [EmojiFallbackData.FontFamily])], Provider(emojiLoads, fetched));
		return new NotoFontFallbackService.EmojiAwareFallbackService(text, emoji);

		static Func<string, FontWeight, FontStretch, FontStyle, CancellationToken, Task<Stream?>> Provider(bool loads, List<string> fetched)
			=> (family, _, _, _, _) =>
			{
				fetched.Add(family);
				return loads ? Task.FromResult<Stream?>(new MemoryStream(new byte[] { 1 })) : throw new System.Net.Http.HttpRequestException(family, null, System.Net.HttpStatusCode.NotFound);
			};
	}

	[TestMethod]
	[DataRow(true, true, 0x2764, TextFamily, DisplayName = "text default, both load")]
	[DataRow(false, true, 0x2764, EmojiFallbackData.FontFamily, DisplayName = "text default, text font fails")]
	[DataRow(true, true, 0x231A, EmojiFallbackData.FontFamily, DisplayName = "emoji default, both load")]
	[DataRow(true, false, 0x231A, TextFamily, DisplayName = "emoji default, emoji font fails")]
	public async Task When_A_Fallback_Font_Fails_Then_The_Other_Draws_It(bool textLoads, bool emojiLoads, int codepoint, string expected)
	{
		var SUT = CreateEmojiAware(textLoads, emojiLoads, []);
		Assert.AreEqual(expected, await SUT.GetFontFamilyForCodepoint(codepoint));
	}

	[TestMethod]
	public async Task When_Text_Presentation_Asked_Then_Text_Font_Even_For_Emoji_Default()
	{
		var SUT = CreateEmojiAware(textLoads: true, emojiLoads: true, []);
		Assert.AreEqual(TextFamily, await SUT.GetTextFontFamilyForCodepoint(0x231A));

		var withoutTextFont = CreateEmojiAware(textLoads: false, emojiLoads: true, []);
		Assert.AreEqual(EmojiFallbackData.FontFamily, await withoutTextFont.GetTextFontFamilyForCodepoint(0x231A), "No text font has it.");
	}

	[TestMethod]
	public async Task When_Last_Resort_Font_Loaded_Then_Others_Keep_What_They_Covered()
	{
		var fetched = new List<string>();
		var SUT = new CoverageTableFontFallbackService(
			[new(0x25B6, 0x25B7, ["Noto Sans Math", TextFamily]), new(0x2764, 0x2765, [TextFamily])],
			(family, _, _, _, _) =>
			{
				fetched.Add(family);
				return Task.FromResult<Stream?>(new MemoryStream(new byte[] { 1 }));
			});

		Assert.AreEqual(TextFamily, await SUT.GetFontFamilyForCodepoint(0x2764));
		Assert.AreEqual("Noto Sans Math", await SUT.GetFontFamilyForCodepoint(0x25B6), "A symbol another font covers shouldn't move to the font added last.");
		CollectionAssert.AreEqual(new[] { TextFamily, "Noto Sans Math" }, fetched);
	}

	[TestMethod]
	public async Task When_Font_Fails_Then_Last_Resort_Font_Covers_Its_Codepoints()
	{
		var SUT = new CoverageTableFontFallbackService(
			[new(0x25B6, 0x25B7, ["Noto Sans Math", TextFamily])],
			// Noto Sans Math answers with an error: that file is missing, and the walk goes on to the last resort.
			(family, _, _, _, _) => family == TextFamily ? Task.FromResult<Stream?>(new MemoryStream(new byte[] { 1 })) : throw new System.Net.Http.HttpRequestException(family, null, System.Net.HttpStatusCode.NotFound));

		Assert.AreEqual(TextFamily, await SUT.GetFontFamilyForCodepoint(0x25B6));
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

	private sealed class CountingProvider(IFontProvider inner) : IFontProvider
	{
		public int LoadFontFileCalls { get; private set; }

		public IFontFile LoadFontFile(Stream stream)
		{
			LoadFontFileCalls++;
			return inner.LoadFontFile(stream);
		}

		public IFont? CreateFont(byte[] data, string? familyNameHint, FontWeight weight, FontStretch stretch, FontStyle style, float fontSize)
			=> inner.CreateFont(data, familyNameHint, weight, stretch, style, fontSize);

		public IFont? MatchFamily(string familyName, FontWeight weight, FontStretch stretch, FontStyle style, float fontSize)
			=> inner.MatchFamily(familyName, weight, stretch, style, fontSize);

		public ValueTask<IFont?> MatchFamilyAsync(string familyName, FontWeight weight, FontStretch stretch, FontStyle style, float fontSize)
			=> inner.MatchFamilyAsync(familyName, weight, stretch, style, fontSize);

		public ValueTask<IFont?> MatchCharacterAsync(int codepoint, FontWeight weight, FontStretch stretch, FontStyle style, float fontSize)
			=> inner.MatchCharacterAsync(codepoint, weight, stretch, style, fontSize);

		public IFont GetDefaultFont(FontWeight weight, FontStretch stretch, FontStyle style, float fontSize)
			=> inner.GetDefaultFont(weight, stretch, style, fontSize);
	}
}
