#if __SKIA__
#nullable enable

using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Documents;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Windows.Foundation;
using static Private.Infrastructure.TestServices;

namespace Uno.UI.RuntimeTests.Tests.Windows_UI_Xaml_Documents;

// The UnicodeTextOptions inputs, which RichTextBlock's paragraph layout relies on, checked on the engine directly.
[TestClass]
[RunsOnUIThread]
public partial class Given_UnicodeTextOptions
{
	private const string Latin = "The quick brown fox jumps over the lazy dog while the five boxing wizards jump quickly";
	private const string Hebrew = "אבג דהוז חטי כלמנ סעפ צקרש תאב גדהו";
	private const string ArabicWord = "المستشفياتالعربيةالكبيرة";

	private sealed class Listener : UnicodeText.IFontCacheUpdateListener
	{
		public void Invalidate()
		{
		}
	}

	private static readonly Listener _listener = new();

	private static Run R(string text, FlowDirection? flowDirection = null)
	{
		var run = new Run { Text = text, FontSize = 20 };
		if (flowDirection is { } direction)
		{
			run.FlowDirection = direction;
		}
		return run;
	}

	internal static UnicodeText Layout(
		IEnumerable<Inline> inlines,
		double width,
		FlowDirection flowDirection = FlowDirection.LeftToRight,
		TextTrimming trimming = TextTrimming.None,
		UnicodeTextOptions options = default,
		TextWrapping wrapping = TextWrapping.Wrap,
		bool spellCheck = false,
		ParagraphLayoutInfo? endingParagraphLayout = null)
	{
		var list = inlines.ToList();
		return new UnicodeText(
			new Size(width, double.PositiveInfinity),
			list,
			list[0].FontInfo,
			0,
			0,
			LineStackingStrategy.MaxHeight,
			TextLineBounds.Full,
			flowDirection,
			null,
			wrapping,
			trimming,
			spellCheck,
			_listener,
			false,
			0,
			endingParagraphLayout,
			null,
			null,
			false,
			false,
			out _,
			options: options);
	}

	// Fallback fonts load asynchronously, and a layout made before one arrives shapes with the inline's font. Waits until
	// two layouts made apart give the same glyphs, so the layouts a test compares use the same fonts.
	internal static async Task WaitForFonts(IEnumerable<Inline> inlines, double width, FlowDirection flowDirection = FlowDirection.LeftToRight)
	{
		for (var attempt = 0; attempt < 50; attempt++)
		{
			var before = Glyphs(Layout(inlines, width, flowDirection));
			await WindowHelper.WaitForIdle();
			await Task.Delay(100);
			if (before == Glyphs(Layout(inlines, width, flowDirection)))
			{
				return;
			}
		}

		Assert.Fail("The fonts never settled.");

		static string Glyphs(UnicodeText text)
			=> string.Join("|", Enumerable.Range(0, text.LineCount).SelectMany(i => text.GetLineForTests(i).Clusters).Select(c => string.Join(",", c.Glyphs)));
	}

	private static string Describe(UnicodeText.ClusterForTests cluster)
		=> $"[{cluster.Start},{cluster.End}) rtl={cluster.RightToLeft} x={cluster.X:0.###} w={cluster.Width:0.###} glyphs={string.Join(",", cluster.Glyphs)}";

	internal static void AssertLinesEqual(UnicodeText.LineForTests expected, UnicodeText.LineForTests actual, string context)
	{
		Assert.AreEqual(expected.Start, actual.Start, $"{context}: start");
		Assert.AreEqual(expected.End, actual.End, $"{context}: end");
		Assert.AreEqual(expected.Width, actual.Width, 0.001, $"{context}: width");
		Assert.AreEqual(expected.WidthWithoutTrailingSpaces, actual.WidthWithoutTrailingSpaces, 0.001, $"{context}: width without trailing spaces");
		Assert.AreEqual(expected.Height, actual.Height, 0.001, $"{context}: height");
		Assert.AreEqual(expected.Baseline, actual.Baseline, 0.001, $"{context}: baseline");
		Assert.AreEqual(
			string.Join(" ", expected.Clusters.Select(Describe)),
			string.Join(" ", actual.Clusters.Select(Describe)),
			$"{context}: clusters in visual order");
	}

	private static int HardBreaksBefore(string text, int index)
		=> Enumerable.Range(0, index).Count(i => text[i] == '\n' || (text[i] == '\r' && (i + 1 >= text.Length || text[i + 1] != '\n')));

	// The unwrapped lines before a resume index: one per hard break before it, plus the one the index ends, unless a hard
	// break ends right there.
	private static int PrefixLines(string text, int index)
		=> HardBreaksBefore(text, index) + (text[index - 1] is '\n' or '\r' ? 0 : 1);

	// Lays the text out resumed at each line start of the full layout and compares the lines from there on.
	private static void AssertEveryResumeMatches(Inline[] inlines, double width, FlowDirection flowDirection, TextWrapping wrapping = TextWrapping.Wrap, int minimumLines = 3)
	{
		var full = Layout(inlines, width, flowDirection, wrapping: wrapping);
		Assert.IsTrue(full.LineCount >= minimumLines, $"The text should wrap to at least {minimumLines} lines, not {full.LineCount}.");
		var text = string.Concat(inlines.Select(i => i is Run run ? run.Text : "\n"));

		for (var line = 1; line < full.LineCount; line++)
		{
			var resumeIndex = full.GetLineForTests(line).Start;
			var resumed = Layout(inlines, width, flowDirection, options: new() { ResumeIndex = resumeIndex }, wrapping: wrapping);

			// The text before the resume index stays on unwrapped lines, which end only at hard breaks and at the index.
			Assert.AreEqual(PrefixLines(text, resumeIndex), resumed.FirstResumedLine, $"Resumed at {resumeIndex}: the lines before it");
			Assert.AreEqual(resumeIndex, resumed.GetLineForTests(resumed.FirstResumedLine).Start, $"Resumed at {resumeIndex}: the first resumed line's start");
			Assert.AreEqual(full.IsBaseDirectionRightToLeft, resumed.IsBaseDirectionRightToLeft, $"Resumed at {resumeIndex}: the paragraph direction");
			Assert.AreEqual(full.LineCount - line, resumed.LineCount - resumed.FirstResumedLine, $"Resumed at {resumeIndex}: the resumed line count");
			for (var i = 0; line + i < full.LineCount; i++)
			{
				AssertLinesEqual(full.GetLineForTests(line + i), resumed.GetLineForTests(resumed.FirstResumedLine + i), $"Resumed at {resumeIndex}, line {line + i}");
			}
		}
	}

	[TestMethod]
	[DataRow("LTR")]
	[DataRow("Mixed")]
	[DataRow("Differing run")]
	[DataRow("Emergency break, Latin")]
	[DataRow("Line breaks")]
	[DataRow("Tabs")]
	[DataRow("NoWrap")]
	public async Task When_Resumed_Lines_Equal_Full_Layout_Lines(string row)
	{
		var wrapping = TextWrapping.Wrap;
		var (inlines, width, flowDirection) = row switch
		{
			"LTR" => (new Inline[] { R(Latin) }, 160.0, FlowDirection.LeftToRight),
			// A LineBreak in a RichTextBlock paragraph: hard breaks before the resume index, and after it.
			"Line breaks" => (new Inline[] { R("First part of the text"), new LineBreak(), R("then a second part of it"), new LineBreak(), R(Latin) }, 120.0, FlowDirection.LeftToRight),
			// Tabs before and after each resume index: a resumed line measures its tabs from its own start, as the full layout does.
			"Tabs" => (new Inline[] { R("Key\tvalue and words\tmore\tcolumns to wrap\there and\tthere again\tend") }, 150.0, FlowDirection.LeftToRight),
			"NoWrap" => (new Inline[] { R("One two three four"), new LineBreak(), R("five six"), new LineBreak(), R("seven eight nine ten") }, 50.0, FlowDirection.LeftToRight),
			// Two inlines, so the shaping runs and the line breaks don't coincide.
			"Mixed" => (new Inline[] { R("Uno Platform 7.0 שלום 42 world, "), R("עולם and 1234 more text אבג.") }, 120.0, FlowDirection.LeftToRight),
			// A run whose direction differs from the control's goes through ICU on a copy of the text with an embedding.
			"Differing run" => (new Inline[] { R("Start of the paragraph "), R("שלום world 42, עולם again here", FlowDirection.RightToLeft), R(" and the end of it") }, 110.0, FlowDirection.LeftToRight),
			// A word wider than the line breaks between clusters.
			"Emergency break, Latin" => (new Inline[] { R("ab Pneumonoultramicroscopicsilicovolcanoconiosis cd") }, 70.0, FlowDirection.LeftToRight),
			_ => throw new ArgumentOutOfRangeException(nameof(row)),
		};
		if (row == "NoWrap")
		{
			wrapping = TextWrapping.NoWrap;
		}
		await WaitForFonts(inlines, width, flowDirection);

		AssertEveryResumeMatches(inlines, width, flowDirection, wrapping);
	}

	[TestMethod]
	[PlatformCondition(ConditionMode.Include, RuntimeTestPlatforms.Win32)] // Needs a Hebrew fallback font.
	public async Task When_Resumed_Lines_Equal_Full_Layout_Lines_Rtl()
	{
		var inlines = new Inline[] { R(Hebrew + " " + Hebrew) };
		await WaitForFonts(inlines, 120, FlowDirection.RightToLeft);

		AssertEveryResumeMatches(inlines, 120, FlowDirection.RightToLeft);
	}

	[TestMethod]
	[PlatformCondition(ConditionMode.Include, RuntimeTestPlatforms.Win32)] // Needs an Arabic fallback font.
	public async Task When_Resumed_After_Emergency_Break_Arabic()
	{
		// One Arabic word wider than the line: the lines break inside it, and every glyph keeps the joining form it has in
		// the whole word, because the resumed layout shapes the whole paragraph.
		var inlines = new Inline[] { R(ArabicWord + ArabicWord) };
		await WaitForFonts(inlines, 60, FlowDirection.RightToLeft);

		AssertEveryResumeMatches(inlines, 60, FlowDirection.RightToLeft);
	}

	[TestMethod]
	[PlatformCondition(ConditionMode.Include, RuntimeTestPlatforms.Win32)] // Needs a Hebrew fallback font.
	public async Task When_Resumed_In_Rtl_Paragraph_Starting_With_Latin()
	{
		// The paragraph is right-to-left (its first strong character is Hebrew); the line the layout resumes at starts with
		// Latin. That line keeps the paragraph's level, so it reads as right-to-left text, aligned right.
		const string Token = "UnoPlatformRocks";
		var text = "שלום " + Token + " עולם";
		var inlines = new Inline[] { R(text) };
		await WaitForFonts(inlines, 1000, FlowDirection.LeftToRight);

		// Wide enough for the token alone, too narrow for the Hebrew word before it.
		var tokenStart = text.IndexOf(Token, StringComparison.Ordinal);
		var unwrapped = Layout(inlines, double.PositiveInfinity, FlowDirection.LeftToRight).GetLineForTests(0);
		var tokenWidth = unwrapped.Clusters.Where(c => c.Start >= tokenStart && c.End <= tokenStart + Token.Length).Sum(c => c.Width);
		var width = Math.Ceiling(tokenWidth) + 2;

		var full = Layout(inlines, width, FlowDirection.LeftToRight);
		Assert.IsTrue(full.IsBaseDirectionRightToLeft, "The paragraph should be right-to-left.");
		var tokenLine = Enumerable.Range(0, full.LineCount).Single(i => full.GetLineForTests(i).Start == tokenStart);
		var expected = full.GetLineForTests(tokenLine);
		Assert.AreEqual(width, expected.Clusters.Max(c => c.X + c.Width), 1, "The full layout's line should be aligned right.");

		var resumed = Layout(inlines, width, FlowDirection.LeftToRight, options: new() { ResumeIndex = tokenStart });
		Assert.IsTrue(resumed.IsBaseDirectionRightToLeft, "The resumed layout's paragraph should stay right-to-left.");
		AssertLinesEqual(expected, resumed.GetLineForTests(resumed.FirstResumedLine), "The resumed line");
	}

	[TestMethod]
	public async Task When_Resumed_Line_Starts_At_Resume_Index()
	{
		// The resume index ends a line even where the text would fit: the previous layout broke there at its own width.
		var inlines = new Inline[] { R("ab cd ef") };
		await WaitForFonts(inlines, 1000);

		var resumed = Layout(inlines, 1000, options: new() { ResumeIndex = 3 });

		Assert.AreEqual(2, resumed.LineCount);
		Assert.AreEqual(1, resumed.FirstResumedLine);
		Assert.AreEqual(0, resumed.GetLineForTests(0).Start);
		Assert.AreEqual(3, resumed.GetLineForTests(0).End);
		Assert.AreEqual(3, resumed.GetLineForTests(1).Start);
		Assert.AreEqual(8, resumed.GetLineForTests(1).End);
	}

	[TestMethod]
	[DataRow(FlowDirection.LeftToRight)]
	[DataRow(FlowDirection.RightToLeft)]
	public async Task When_Resumed_Around_Information_Separators(FlowDirection flowDirection)
	{
		// U+001C-U+001E end no line. A layout resumed right before or right after one starts its first resumed line there,
		// and the lines before it end there, so neither crosses the separator. The "é" keeps the left-to-right layout off
		// the ASCII shortcut.
		const string Text = "Some words\u001Cthen more\u001D words\u001E to wrap é";
		var inlines = new Inline[] { R(Text) };
		await WaitForFonts(inlines, 80, flowDirection);

		AssertEveryResumeMatches(inlines, 80, flowDirection);
		for (var index = 0; index < Text.Length; index++)
		{
			if (Text[index] is not (>= '\u001C' and <= '\u001E'))
			{
				continue;
			}
			foreach (var resumeIndex in new[] { index, index + 1 })
			{
				var resumed = Layout(inlines, 80, flowDirection, options: new() { ResumeIndex = resumeIndex });
				Assert.AreEqual(1, resumed.FirstResumedLine, $"Resumed at {resumeIndex}: the lines before it");
				Assert.AreEqual(resumeIndex, resumed.GetLineForTests(0).End, $"Resumed at {resumeIndex}: the end of the line before it");
				Assert.AreEqual(resumeIndex, resumed.GetLineForTests(1).Start, $"Resumed at {resumeIndex}: the first resumed line's start");
			}
		}
	}

	[TestMethod]
	public void When_Separator_Or_Any_Bidi_Class_Between_Words()
	{
		// Every range of a line that ICU reorders lies within one of ICU's paragraphs: every character of bidi class B, S and
		// WS, every hard line break, and one character of each other bidi class, the explicit formatting characters included.
		var characters = new[]
		{
			0x0A, 0x0D, 0x1C, 0x1D, 0x1E, 0x85, 0x2029, // B
			0x09, 0x0B, 0x1F, // S
			0x0C, 0x20, 0x1680, 0x2000, 0x2001, 0x2002, 0x2003, 0x2004, 0x2005, 0x2006, 0x2007, 0x2008, 0x2009, 0x200A, 0x2028, 0x205F, 0x3000, // WS
			'A', 0x05D0, 0x0627, '1', '+', '#', 0x0660, ',', 0x0301, 0x200B, '!', // L, R, AL, EN, ES, ET, AN, CS, NSM, BN, ON
			0x202A, 0x202B, 0x202C, 0x202D, 0x202E, 0x2066, 0x2067, 0x2068, 0x2069, // LRE, RLE, PDF, LRO, RLO, LRI, RLI, FSI, PDI
		};
		foreach (var c in characters)
		{
			AssertLaysOutBetweenWords(c);
		}
	}

	[TestMethod]
	[Timeout(120_000)]
	// About 127,000 layouts: 2 s on Skia Desktop (Win32), but 17 s on WASM and more on a phone.
	[PlatformCondition(ConditionMode.Include, RuntimeTestPlatforms.SkiaDesktop)]
	public void When_Any_Character_Between_Words()
	{
		for (var c = 0; c <= 0xFFFF; c++)
		{
			if (c is < 0xD800 or > 0xDFFF)
			{
				AssertLaysOutBetweenWords(c);
			}
		}
	}

	private static void AssertLaysOutBetweenWords(int c)
	{
		var text = "ab" + (char)c + "cd";
		try
		{
			Layout(new Inline[] { R(text) }, 1000, FlowDirection.RightToLeft);
			Layout(new Inline[] { R("x "), R(text, FlowDirection.RightToLeft) }, 1000, FlowDirection.LeftToRight);
		}
		catch (Exception e)
		{
			Assert.Fail($"U+{c:X4}: {e.Message}");
		}
	}

	[TestMethod]
	[DataRow(new[] { 1, 4, 9 }, new[] { 2, 3, 10 }, new[] { 1, 2, 3, 4, 9, 10 })]
	[DataRow(new[] { 1, 4, 9 }, new[] { 4, 9 }, new[] { 1, 4, 9 })]
	[DataRow(new[] { 5, 6 }, new[] { 1, 2, 5 }, new[] { 1, 2, 5, 6 })]
	[DataRow(new int[0], new[] { 3, 7 }, new[] { 3, 7 })]
	[DataRow(new[] { 3, 7 }, new int[0], new[] { 3, 7 })]
	public void When_Breaks_Merge(int[] breaks, int[] added, int[] expected)
	{
		// Two ascending lists of break positions merge into the first, in order, keeping each position once.
		var merged = new List<int>(breaks);
		UnicodeText.MergeSortedBreaks(merged, new List<int>(added));
		CollectionAssert.AreEqual(expected, merged);
	}

	[TestMethod]
	public void When_Continuation_Follows_Hard_Break()
	{
		// HarfBuzz joins a combining mark, a variation selector, a joiner or a tag character to the character before it,
		// even a line break; the line still ends right after the break, where ICU's paragraph ends.
		var lineBreaks = new[] { "\n", "\r", "\r\n", "\u000B", "\u000C", "\u0085", char.ConvertFromUtf32(0x2028), char.ConvertFromUtf32(0x2029) };
		var continuations = new[] { 0x0301, 0x20DD, 0xFE0F, 0x200D, 0x200C, 0xE0020, 0xE0041, 0xE007F, 0x1F3FB };
		foreach (var lineBreak in lineBreaks)
		{
			foreach (var continuation in continuations)
			{
				foreach (var flowDirection in new[] { FlowDirection.LeftToRight, FlowDirection.RightToLeft })
				{
					var context = $"U+{(int)lineBreak[^1]:X4} then U+{continuation:X4}, {flowDirection}";
					UnicodeText layout = default;
					try
					{
						layout = Layout(new Inline[] { R("ab" + lineBreak + char.ConvertFromUtf32(continuation) + "cd") }, 1000, flowDirection);
					}
					catch (Exception e)
					{
						Assert.Fail($"{context}: {e.Message}");
					}

					Assert.AreEqual(2, layout.LineCount, $"{context}: lines");
					Assert.AreEqual(2 + lineBreak.Length, layout.GetLineForTests(0).End, $"{context}: the end of the first line");
				}
			}
		}
	}

	[TestMethod]
	[DataRow(FlowDirection.LeftToRight, false)]
	[DataRow(FlowDirection.RightToLeft, false)]
	[DataRow(FlowDirection.LeftToRight, true)]
	[DataRow(FlowDirection.RightToLeft, true)]
	public void When_Continuation_Follows_Line_Break_Split_Across_Runs(FlowDirection flowDirection, bool marked)
	{
		// The break is found in the whole text, not in a run, so a CRLF split across two runs is one break, and the line
		// ends after its LF, before the tag character that starts the second run's text. The direction marks of runs whose
		// FlowDirection is set to the control's stay out of the pair.
		var tag = char.ConvertFromUtf32(0xE0041);
		FlowDirection? runDirection = marked ? flowDirection : null;
		var layout = Layout(new Inline[] { R("ab\r", runDirection), R("\n" + tag + "cd", runDirection) }, 1000, flowDirection);

		Assert.AreEqual(2, layout.LineCount);
		Assert.AreEqual(4, layout.GetLineForTests(0).End);
	}

	[TestMethod]
	[DataRow(FlowDirection.LeftToRight)]
	[DataRow(FlowDirection.RightToLeft)]
	public async Task When_Resumed_After_Hard_Break_Before_Continuation(FlowDirection flowDirection)
	{
		// Resumed right after an LF and right after a CRLF, each followed by a tag character that would join the break.
		var tag = char.ConvertFromUtf32(0xE0041);
		var inlines = new Inline[] { R("ab\n" + tag + "cd\r\n" + tag + "ef é") };
		await WaitForFonts(inlines, 1000, flowDirection);

		AssertEveryResumeMatches(inlines, 1000, flowDirection);
	}

	[TestMethod]
	[DataRow("\u001E" + "אבג", FlowDirection.LeftToRight, false)]
	[DataRow("\u001C" + "אבג", FlowDirection.RightToLeft, true)]
	[DataRow("\u001D" + "abc", FlowDirection.RightToLeft, true)]
	[DataRow("אבג" + "\u001E" + "abc", FlowDirection.LeftToRight, true)]
	[DataRow("abc" + "\u001E" + "אבג", FlowDirection.RightToLeft, false)]
	public void When_Paragraph_Direction_With_Information_Separator(string text, FlowDirection flowDirection, bool rightToLeft)
	{
		// As on WinUI, the search for the paragraph's first strong character stops at the separator; with none before it,
		// the paragraph takes the control's direction.
		Assert.AreEqual(rightToLeft, UnicodeText.IsRightToLeftParagraph(text, flowDirection));
	}

	[TestMethod]
	public async Task When_Resumed_At_Text_End()
	{
		// A previous layout fit "abc" and its line break, but not the empty line after it: the resumed layout starts on
		// that ending line, which no engine line covers.
		var inlines = new Inline[] { R("abc"), new LineBreak() };
		await WaitForFonts(inlines, 200);

		var full = Layout(inlines, 200);
		var resumed = Layout(inlines, 200, options: new() { ResumeIndex = 4 });

		Assert.AreEqual(1, full.LineCount);
		Assert.AreEqual(2, full.VisualLineCount, "The full layout has an ending line.");
		Assert.AreEqual(resumed.LineCount, resumed.FirstResumedLine, "No engine line starts at the text end.");
		Assert.AreEqual(full.VisualLineCount, resumed.VisualLineCount);
		var expected = full.GetVisualLine(1);
		var actual = resumed.GetVisualLine(resumed.LineCount);
		Assert.AreEqual(expected.Start, actual.Start);
		Assert.AreEqual(expected.Length, actual.Length);
		Assert.AreEqual(expected.Bounds, actual.Bounds);
		Assert.AreEqual(expected.Baseline, actual.Baseline, 0.001);
	}

	[TestMethod]
	[DataRow(TextTrimming.CharacterEllipsis)]
	[DataRow(TextTrimming.WordEllipsis)]
	public async Task When_TrimmingWidth_Differs_From_WrappingWidth(TextTrimming trimming)
	{
		// The lines break at the wrapping width; each line wider than the trimming width ends with an ellipsis within it.
		var inlines = new Inline[] { R(Latin) };
		await WaitForFonts(inlines, 200);
		const float TrimmingWidth = 120;

		var baseLayout = Layout(inlines, 200, trimming: trimming);
		var twin = Layout(inlines, 200, trimming: trimming, options: new() { TrimmingWidth = TrimmingWidth });

		Assert.AreEqual(baseLayout.LineCount, twin.LineCount);
		var trimmed = 0;
		for (var i = 0; i < baseLayout.LineCount; i++)
		{
			var expected = baseLayout.GetLineForTests(i);
			var actual = twin.GetLineForTests(i);
			Assert.IsFalse(expected.HasEllipsis, $"Line {i} fits the wrapping width.");
			if (expected.WidthWithoutTrailingSpaces > TrimmingWidth)
			{
				trimmed++;
				Assert.IsTrue(actual.HasEllipsis, $"Line {i} ({expected.WidthWithoutTrailingSpaces}) is wider than {TrimmingWidth}.");
				Assert.AreEqual(expected.Start, actual.Start, $"Line {i}: start");
				Assert.AreEqual(expected.End, actual.End, $"Line {i}: end");
				Assert.IsTrue(actual.Width <= TrimmingWidth, $"Line {i}: {actual.Width} should fit {TrimmingWidth}.");
				Assert.IsTrue(actual.Width > TrimmingWidth / 2, $"Line {i}: {actual.Width} keeps what fits.");
			}
			else
			{
				AssertLinesEqual(expected, actual, $"Line {i}");
			}
		}
		Assert.IsTrue(trimmed >= 2, $"Only {trimmed} lines were trimmed.");

		// In a resumed layout, the unwrapped lines before the resume index are a previous layout's and are never trimmed.
		var resumeIndex = baseLayout.GetLineForTests(2).Start;
		var resumedTwin = Layout(inlines, 200, trimming: trimming, options: new() { TrimmingWidth = TrimmingWidth, ResumeIndex = resumeIndex });
		Assert.AreEqual(1, resumedTwin.FirstResumedLine);
		Assert.IsFalse(resumedTwin.GetLineForTests(0).HasEllipsis, "The line before the resume index");
		for (var i = 2; i < twin.LineCount; i++)
		{
			AssertLinesEqual(twin.GetLineForTests(i), resumedTwin.GetLineForTests(i - 1), $"Resumed line {i}");
		}
	}

	[TestMethod]
	public async Task When_ForcedEllipsisLine()
	{
		// A paragraph ellipsis: the line fits, but text after it won't be shown, so it ends with an ellipsis and is the last line.
		var inlines = new Inline[] { R(Latin) };
		await WaitForFonts(inlines, 200);

		var baseLayout = Layout(inlines, 200, trimming: TextTrimming.CharacterEllipsis);
		var twin = Layout(inlines, 200, trimming: TextTrimming.CharacterEllipsis, options: new() { ForcedEllipsisLine = 1 });

		Assert.IsTrue(baseLayout.LineCount >= 3);
		Assert.IsFalse(baseLayout.GetLineForTests(1).HasEllipsis, "The line fits.");
		Assert.AreEqual(2, twin.LineCount, "The lines after the forced one are dropped.");
		AssertLinesEqual(baseLayout.GetLineForTests(0), twin.GetLineForTests(0), "Line 0");
		var forced = twin.GetLineForTests(1);
		Assert.IsTrue(forced.HasEllipsis);
		Assert.AreEqual(baseLayout.GetLineForTests(1).Start, forced.Start);
		Assert.AreEqual(Latin.Length, forced.End, "The ellipsis stands for the rest of the text.");
		Assert.IsTrue(forced.Width <= 200, $"{forced.Width} should fit 200.");

		// Without trimming there is no ellipsis to force.
		var untrimmed = Layout(inlines, 200, options: new() { ForcedEllipsisLine = 1 });
		Assert.IsFalse(untrimmed.GetLineForTests(1).HasEllipsis);

		// In a resumed layout, the line counts from the start of the text, prefix lines included.
		var resumeIndex = baseLayout.GetLineForTests(1).Start;
		var fullTwin = Layout(inlines, 200, trimming: TextTrimming.CharacterEllipsis, options: new() { ForcedEllipsisLine = 2 });
		var resumedTwin = Layout(inlines, 200, trimming: TextTrimming.CharacterEllipsis, options: new() { ResumeIndex = resumeIndex, ForcedEllipsisLine = 2 });
		Assert.AreEqual(1, resumedTwin.FirstResumedLine);
		Assert.AreEqual(3, resumedTwin.LineCount);
		AssertLinesEqual(fullTwin.GetLineForTests(1), resumedTwin.GetLineForTests(1), "Resumed line 1");
		AssertLinesEqual(fullTwin.GetLineForTests(2), resumedTwin.GetLineForTests(2), "Resumed forced line 2");
		Assert.IsTrue(resumedTwin.GetLineForTests(2).HasEllipsis);

		// A line before the resume index belongs to a previous layout: forcing it would drop every resumed line.
		Assert.ThrowsExactly<ArgumentOutOfRangeException>(() => Layout(inlines, 200, trimming: TextTrimming.CharacterEllipsis, options: new() { ResumeIndex = resumeIndex, ForcedEllipsisLine = 0 }));
	}

	[TestMethod]
	public async Task When_Resumed_NoWrap_Line_Starts_At_Resume_Index()
	{
		// Without wrapping, the resume index still ends a line, and the rest stays on one line however wide.
		var inlines = new Inline[] { R("ab cd ef gh ij") };
		await WaitForFonts(inlines, 10);

		var resumed = Layout(inlines, 10, options: new() { ResumeIndex = 3 }, wrapping: TextWrapping.NoWrap);

		Assert.AreEqual(2, resumed.LineCount);
		Assert.AreEqual(1, resumed.FirstResumedLine);
		Assert.AreEqual(3, resumed.GetLineForTests(1).Start);
		Assert.AreEqual(14, resumed.GetLineForTests(1).End);
	}

	[TestMethod]
	public async Task When_InlineContainer_Placeholder()
	{
		var first = new InlineUIContainer();
		var second = new InlineUIContainer();
		var measured = new List<InlineUIContainer>();
		InlineObjectInfo? Measure(InlineUIContainer container)
		{
			measured.Add(container);
			return new InlineObjectInfo(null, null, 90, 50, 40, Microsoft.UI.Text.VerticalCharacterAlignment.Baseline);
		}
		var options = new UnicodeTextOptions { InlineContainers = Measure };
		await WaitForFonts(new Inline[] { R("ab cd") }, 1000);

		// Without the option a container takes no character, as before.
		var withoutOption = Layout(new Inline[] { R("ab "), first, R(" cd") }, 1000);
		Assert.AreEqual(1, withoutOption.LineCount);
		Assert.AreEqual(6, withoutOption.GetLineForTests(0).End);

		// With it, a container is one U+FFFC character as wide as the element, and the line grows to hold it.
		var textOnly = Layout(new Inline[] { R("ab "), R(" cd") }, 1000).GetLineForTests(0);
		var line = Layout(new Inline[] { R("ab "), first, R(" cd") }, 1000, options: options).GetLineForTests(0);
		CollectionAssert.AreEqual(new[] { first }, measured);
		Assert.AreEqual(7, line.End);
		var placeholder = line.Clusters.Single(c => c.Start == 3);
		Assert.AreEqual(4, placeholder.End);
		Assert.AreEqual(90, placeholder.Width, 0.001);
		Assert.AreEqual(textOnly.Width + 90, line.Width, 0.001);
		// Baseline-aligned 40 above and 10 below the baseline.
		Assert.AreEqual(Math.Max(textOnly.Baseline, 40) + Math.Max(textOnly.Height - textOnly.Baseline, 10), line.Height, 0.001);
		Assert.AreEqual(Math.Max(textOnly.Baseline, 40), line.Baseline, 0.001);

		// U+FFFC breaks on both sides, even between letters, so the object and the text after it move down whole.
		var wrapped = Layout(new Inline[] { R("ab"), first, R("cd") }, 100, options: options);
		CollectionAssert.AreEqual(new[] { 0, 2, 3 }, Enumerable.Range(0, wrapped.LineCount).Select(i => wrapped.GetLineForTests(i).Start).ToArray());

		// A null result is an empty placeholder.
		var empty = Layout(new Inline[] { R("ab"), first, R("cd") }, 1000, options: new() { InlineContainers = _ => null }).GetLineForTests(0);
		Assert.AreEqual(0, empty.Clusters.Single(c => c.Start == 2).Width, 0.001);

		// A container before the resume index belongs to a previous layout: it gets an empty placeholder, unmeasured.
		measured.Clear();
		var resumed = Layout(new Inline[] { R("ab"), first, R("cd"), second, R("ef") }, 1000, options: options with { ResumeIndex = 5 });
		CollectionAssert.AreEqual(new[] { second }, measured);
		Assert.AreEqual(1, resumed.FirstResumedLine);
		Assert.AreEqual(0, resumed.GetLineForTests(0).Clusters.Single(c => c.Start == 2).Width, 0.001);
		Assert.AreEqual(90, resumed.GetLineForTests(1).Clusters.Single(c => c.Start == 5).Width, 0.001);
	}

	// Every cluster of every line, read back through the line API: hits on each half, caret x, caret stops, bounds.
	private static void AssertLineApiRoundTrips(UnicodeText layout, string context)
	{
		for (var lineIndex = 0; lineIndex < layout.LineCount; lineIndex++)
		{
			var line = layout.GetLineForTests(lineIndex);
			var info = layout.GetLineInfo(lineIndex);
			var at = $"{context}, line {lineIndex}";
			Assert.AreEqual(line.Start, info.Start, $"{at}: start");
			Assert.AreEqual(line.End, info.End, $"{at}: end");
			Assert.AreEqual(line.WidthWithoutTrailingSpaces, info.Width, 0.001, $"{at}: width");
			Assert.AreEqual(line.Width, info.WidthIncludingTrailingWhitespace, 0.001, $"{at}: width with trailing whitespace");
			Assert.AreEqual(line.Height, info.Height, 0.001, $"{at}: height");
			Assert.AreEqual(line.Baseline, info.Baseline, 0.001, $"{at}: baseline");
			Assert.AreEqual(line.Clusters[0].X, info.AlignmentOffset, 0.001, $"{at}: alignment offset");
			// The content starts after the trailing whitespace, which is on the left of a right-to-left line.
			var trailingWhitespaceWidth = line.Clusters.Where(c => c.Start >= line.End - info.NewlineLength - info.TrailingWhitespaceLength).Sum(c => c.Width);
			Assert.AreEqual(info.AlignmentOffset + (info.RightToLeft ? trailingWhitespaceWidth : 0), info.X0, 0.01, $"{at}: x0");

			var contentEnd = info.End - info.NewlineLength;
			foreach (var cluster in line.Clusters)
			{
				if (cluster.Start >= contentEnd)
				{
					continue; // the line break
				}

				var c = $"{at}, cluster [{cluster.Start},{cluster.End})";
				var leading = cluster.RightToLeft ? cluster.X + cluster.Width : cluster.X;
				var trailing = cluster.RightToLeft ? cluster.X : cluster.X + cluster.Width;
				Assert.AreEqual((cluster.Start, cluster.End), layout.GetCaretStop(cluster.Start), $"{c}: caret stop");
				Assert.AreEqual(leading, layout.GetCaretX(lineIndex, cluster.Start), 0.01, $"{c}: caret x");
				Assert.AreEqual((cluster.Start, 0), layout.HitTestLine(lineIndex, leading + (trailing - leading) / 4), $"{c}: hit on the leading half");
				Assert.AreEqual((cluster.Start, cluster.End - cluster.Start), layout.HitTestLine(lineIndex, trailing - (trailing - leading) / 4), $"{c}: hit on the trailing half");
				var span = layout.GetRangeBoundsInLine(lineIndex, cluster.Start, cluster.End).Single();
				Assert.AreEqual(cluster.X, span.Left, 0.01, $"{c}: bounds left");
				Assert.AreEqual(cluster.X + cluster.Width, span.Right, 0.01, $"{c}: bounds right");
				Assert.AreEqual(cluster.RightToLeft, span.RightToLeft, $"{c}: bounds direction");
			}

			// The whole line: one span per direction run, in visual order.
			var spans = layout.GetRangeBoundsInLine(lineIndex, info.Start, info.End);
			var runs = 1 + Enumerable.Range(1, line.Clusters.Length - 1).Count(i => line.Clusters[i].RightToLeft != line.Clusters[i - 1].RightToLeft);
			Assert.AreEqual(runs, spans.Count, $"{at}: spans");
			Assert.AreEqual(line.Clusters[0].X, spans[0].Left, 0.01, $"{at}: first span");
			Assert.AreEqual(line.Clusters[^1].X + line.Clusters[^1].Width, spans[^1].Right, 0.01, $"{at}: last span");

			// Beside the line: its start on the side the text flows from, the end of its content on the other.
			var last = line.Clusters.Single(c => c.Start < contentEnd && c.End >= contentEnd);
			var startHit = (info.Start, 0);
			var endHit = (last.Start, contentEnd - last.Start);
			Assert.AreEqual(info.RightToLeft ? endHit : startHit, layout.HitTestLine(lineIndex, info.AlignmentOffset - 5), $"{at}: hit left of the line");
			Assert.AreEqual(info.RightToLeft ? startHit : endHit, layout.HitTestLine(lineIndex, info.AlignmentOffset + info.WidthIncludingTrailingWhitespace + 5), $"{at}: hit right of the line");
		}
	}

	[TestMethod]
	public async Task When_Line_API_Round_Trips()
	{
		var container = new InlineUIContainer();
		var inlines = new Inline[] { R("The quick brown fox jumps "), container, R(" over the lazy dog\nand a second paragraph") };
		var options = new UnicodeTextOptions
		{
			// Mostly below the baseline, so its top isn't the line's.
			InlineContainers = _ => new InlineObjectInfo(null, null, 90, 50, 10, Microsoft.UI.Text.VerticalCharacterAlignment.Baseline),
		};
		await WaitForFonts(inlines, 160);

		var layout = Layout(inlines, 160, options: options);
		Assert.IsTrue(layout.LineCount >= 4);
		AssertLineApiRoundTrips(layout, "LTR");

		// The object: its bounds sit on the baseline, and a hit on its right half is past it (N9).
		var objectIndex = 26;
		var objectLine = Enumerable.Range(0, layout.LineCount).Single(i => layout.GetLineForTests(i).Clusters.Any(c => c.Start == objectIndex));
		var objectCluster = layout.GetLineForTests(objectLine).Clusters.Single(c => c.Start == objectIndex);
		var info = layout.GetLineInfo(objectLine);
		var (index, bounds) = layout.GetInlineObjectsInLine(objectLine).Single();
		Assert.AreEqual(objectIndex, index);
		Assert.IsTrue(info.Baseline > 10);
		Assert.AreEqual(new Rect(objectCluster.X, info.Top + info.Baseline - 10, 90, 50), bounds);
		Assert.AreEqual((objectIndex, 1), layout.HitTestLine(objectLine, objectCluster.X + 60));
		Assert.IsTrue(Enumerable.Range(0, layout.LineCount).All(i => i == objectLine || layout.GetInlineObjectsInLine(i).Count == 0), "Only one line has an object.");

		// The ending line after a trailing line break.
		var ending = Layout(new Inline[] { R("abc"), new LineBreak() }, 160);
		var endingInfo = ending.GetLineInfo(1);
		Assert.IsTrue(endingInfo.IsEndingLine);
		Assert.AreEqual(4, endingInfo.Start);
		Assert.AreEqual((4, 0), ending.HitTestLine(1, 50));
		Assert.AreEqual(ending.GetVisualLine(1).Bounds.Top, endingInfo.Top, 0.001);
	}

	[TestMethod]
	public async Task When_Line_Reports_Trailing_Whitespace_And_Line_Break()
	{
		// As TextLine reports them: the whitespace after the last other character, then the line break.
		var inlines = new Inline[] { R("abc  "), new LineBreak(), R("de \r\nf ") };
		await WaitForFonts(inlines, 500);
		var layout = Layout(inlines, 500);
		var lines = Enumerable.Range(0, layout.LineCount).Select(layout.GetLineInfo).ToArray();
		Assert.AreEqual("0-6 2+1, 6-11 1+2, 11-13 1+0", string.Join(", ", lines.Select(l => $"{l.Start}-{l.End} {l.TrailingWhitespaceLength}+{l.NewlineLength}")));

		// A wrapped line keeps the space it wrapped after, and has no line break.
		var wrapped = Layout(new Inline[] { R("aaaa bbbbbbbbbbbbbbbbbbbb") }, 70).GetLineInfo(0);
		Assert.AreEqual((5, 1, 0), (wrapped.End, wrapped.TrailingWhitespaceLength, wrapped.NewlineLength));

		// An ellipsis ends what the line shows, so the trimmed-away spaces after it don't count.
		var trimmed = Layout(new Inline[] { R("aaaa bbbb cccc dddd   ") }, 60, trimming: TextTrimming.CharacterEllipsis, wrapping: TextWrapping.NoWrap).GetLineInfo(0);
		Assert.IsTrue(trimmed.HasEllipsis);
		Assert.AreEqual(0, trimmed.TrailingWhitespaceLength);
	}

	[TestMethod]
	[DataRow("RTL")]
	[DataRow("Mixed")]
	[DataRow("Differing run")]
	[PlatformCondition(ConditionMode.Include, RuntimeTestPlatforms.Win32)] // Needs a Hebrew fallback font.
	public async Task When_Line_API_Round_Trips_Bidi(string row)
	{
		var (inlines, flowDirection) = row switch
		{
			"RTL" => (new Inline[] { R(Hebrew + " 123 " + Hebrew + "  ") }, FlowDirection.RightToLeft),
			"Mixed" => (new Inline[] { R("Uno Platform 7.0 \u05E9\u05DC\u05D5\u05DD 42 world, \u05E2\u05D5\u05DC\u05DD and 1234 more text \u05D0\u05D1\u05D2.") }, FlowDirection.LeftToRight),
			"Differing run" => (new Inline[] { R("Start of the paragraph "), R("\u05E9\u05DC\u05D5\u05DD world 42, \u05E2\u05D5\u05DC\u05DD again", FlowDirection.RightToLeft), R(" and the end") }, FlowDirection.LeftToRight),
			_ => throw new ArgumentOutOfRangeException(nameof(row)),
		};
		await WaitForFonts(inlines, 130, flowDirection);

		var layout = Layout(inlines, 130, flowDirection);
		Assert.IsTrue(layout.LineCount >= 3);
		AssertLineApiRoundTrips(layout, row);
	}

	[TestMethod]
	// H and L are Hebrew and Latin, C a container, D a container after it, R "12!" set to read right to left, _ a space.
	[DataRow("CHL", "LHC")]
	[DataRow("HCL", "LCH")]
	[DataRow("HLC", "LCH")]
	[DataRow("LCH", "LCH")]
	[DataRow("CLH", "CLH")]
	[DataRow("LHC", "LCH")]
	[DataRow("L_HC_L", "L_CH_L")]
	[DataRow("H_LC_H", "H_LC_H")]
	[DataRow("LH_C", "LH_C")]
	[DataRow("LHCDL", "LDCHL")]
	[DataRow("L_RCL", "L_CRL")]
	public async Task When_InlineContainer_Between_Directions(string content, string expected)
	{
		// Measured on WinUI's RichTextBlock: a container takes the direction of the text before it, inside that text's own
		// embedding too, not the paragraph's as an object between two directions does in ICU.
		var inlines = content.Select(c => c switch
		{
			'C' or 'D' => (Inline)new InlineUIContainer(),
			'H' => R("\u05D0\u05D1\u05D2"),
			'R' => R("12!", FlowDirection.RightToLeft),
			'_' => R(" "),
			_ => R("abc"),
		}).ToArray();
		var owners = string.Concat(content.Select(c => c switch { 'H' or 'L' or 'R' => new string(c, 3), _ => c.ToString() }));
		await WaitForFonts(inlines, 1000);

		var options = new UnicodeTextOptions { InlineContainers = _ => new InlineObjectInfo(null, null, 20, 10, 10, Microsoft.UI.Text.VerticalCharacterAlignment.Baseline) };
		var line = Layout(inlines, 1000, options: options).GetLineForTests(0);

		var actual = new System.Text.StringBuilder();
		foreach (var cluster in line.Clusters.OrderBy(c => c.X))
		{
			var owner = owners[cluster.Start];
			if (actual.Length == 0 || actual[^1] != owner)
			{
				actual.Append(owner);
			}
		}
		Assert.AreEqual(expected, actual.ToString());
	}

	[TestMethod]
	public void When_ResumeIndex_Outside_Text_Throws()
	{
		Assert.ThrowsExactly<ArgumentOutOfRangeException>(() => Layout(new Inline[] { R("abc") }, 100, options: new() { ResumeIndex = 4 }));
	}

	[TestMethod]
	[DataRow("a\uD83D\uDE00e\u0301\r\nffi b")]
	[DataRow("\uD83D\uDE00 b")] // The index moves back to the start of the text, where nothing is left before it.
	[DataRow("\r\nb")]
	public async Task When_ResumeIndex_Inside_Cluster_Starts_At_Cluster(string text)
	{
		// A surrogate pair, a combining mark, a CRLF and a ligature candidate. Whether the mark or "ffi" makes one cluster
		// depends on the font, so the layout's own clusters say which indices are inside one. Inside a cluster or between
		// \r and \n the layout resumes at its start (a font that arrived since the previous layout can join the characters
		// around the break); at every other index it resumes there.
		var inlines = new Inline[] { R(text) };
		await WaitForFonts(inlines, 1000);
		var full = Layout(inlines, 1000);
		var clusters = Enumerable.Range(0, full.LineCount).SelectMany(i => full.GetLineForTests(i).Clusters).ToList();
		var boundaries = clusters.SelectMany(c => new[] { c.Start, c.End }).ToHashSet();
		Assert.AreEqual(text.Contains('\uD83D'), clusters.Any(c => c.End - c.Start > 1 && text[c.Start] != '\r'), "The surrogate pair should be one cluster.");

		for (var index = 1; index < text.Length; index++)
		{
			var start = index;
			while (start > 0 && (!boundaries.Contains(start) || (text[start - 1] == '\r' && text[start] == '\n')))
			{
				start--;
			}

			var resumed = Layout(inlines, 1000, options: new() { ResumeIndex = index });
			Assert.AreEqual(start == 0 ? 0 : PrefixLines(text, start), resumed.FirstResumedLine, $"Index {index}");
			Assert.AreEqual(start, resumed.GetLineForTests(resumed.FirstResumedLine).Start, $"Index {index}");
		}
	}
}
#endif
