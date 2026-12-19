#if __SKIA__
#nullable enable

using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using Microsoft.UI.Text;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Documents;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Imaging;
using MUXControlsTestApp.Utilities;
using Uno.UI.DevTools.Input;
using Uno.UI.RuntimeTests.Helpers;
using Windows.Foundation;
using Colors = Microsoft.UI.Colors;
using static Private.Infrastructure.TestServices;

namespace Uno.UI.RuntimeTests.Tests.Windows_UI_Xaml_Controls;

public partial class Given_TextBox
{
	[GeneratedRegex(@"\p{L}+")]
	private static partial Regex SquiggleWords();

	private delegate bool WordPicker(ReadOnlySpan<char> word);

	// Marks the words the predicate picks as misspelled, letters only. It allocates nothing per word, so it doesn't count
	// in a keystroke's bytes.
	private sealed class PickedWordsSpellCheckingService(WordPicker isMisspelled) : ISpellCheckingService
	{
		public List<(int correctionStart, int correctionEnd)?> SpellCheck(List<int> wordBoundaries, string text)
		{
			var corrections = new List<(int correctionStart, int correctionEnd)?>(wordBoundaries.Count);
			var wordStart = 0;
			foreach (var wordEnd in wordBoundaries)
			{
				var start = wordStart;
				while (start < wordEnd && !char.IsLetter(text[start]))
				{
					start++;
				}
				var end = start;
				while (end < wordEnd && char.IsLetter(text[end]))
				{
					end++;
				}
				corrections.Add(end > start && isMisspelled(text.AsSpan(start, end - start)) ? (start - wordStart, end - wordStart) : null);
				wordStart = wordEnd;
			}
			return corrections;
		}

		public (int replaceIndexStart, int replaceIndexEnd, List<string> suggestions)? GetSpellCheckSuggestions(string text, List<int> wordBoundaries, int correctionStart, int correctionEnd)
			=> null;
	}

	// Counts the squiggle records of every text box while it lives.
	private sealed class SquiggleRecordCounter : IDisposable
	{
		private readonly IDisposable _observer;

		public SquiggleRecordCounter() => _observer = TextBoxView.ObserveSquiggleRecordsForTesting(_ => Count++);

		public int Count { get; private set; }

		public void Dispose() => _observer.Dispose();
	}

	private static bool IsTypo(ReadOnlySpan<char> word) => word.SequenceEqual("typo");

	private static bool IsAnyWord(ReadOnlySpan<char> word) => true;

	private static bool IsNotOk(ReadOnlySpan<char> word) => !word.SequenceEqual("ok");

	// Lines of six words with one "typo" at a place that changes from line to line.
	private static string TypoLines(int lineCount, string separator)
	{
		var words = new[] { "alpha", "beta", "gamma", "delta", "omega", "kappa" };
		var text = new StringBuilder("start ");
		for (var line = 0; line < lineCount; line++)
		{
			for (var i = 0; i < words.Length; i++)
			{
				text.Append(i == line % words.Length ? "typo" : words[(i + line) % words.Length]).Append(' ');
			}
			text.Append(separator);
		}
		return text.ToString().TrimEnd();
	}

	private static string LoremText(int length)
	{
		const string Lorem = "lorem ipsum dolor sit amet consectetur adipiscing elit sed do eiusmod tempor incididunt ut labore et dolore magna aliqua ";
		var text = new StringBuilder();
		while (text.Length < length)
		{
			text.Append(Lorem);
		}
		return text.ToString(0, length);
	}

	private static TextBox CreateSquiggleBox(string text, bool multiline, FlowDirection flowDirection = FlowDirection.LeftToRight) => new()
	{
		Width = 300,
		Height = multiline ? 130 : 40,
		// Before the text: a single-line TextBox keeps only the first line of what it's given.
		AcceptsReturn = multiline,
		Text = text,
		TextWrapping = multiline ? TextWrapping.Wrap : TextWrapping.NoWrap,
		FlowDirection = flowDirection,
		IsSpellCheckEnabled = true,
		FontSize = 14,
		Padding = new Thickness(13, 7, 9, 5),
		Foreground = new SolidColorBrush(Colors.Black),
		Background = new SolidColorBrush(Colors.White),
		BorderThickness = new Thickness(0),
		CornerRadius = new CornerRadius(0),
	};

	private static async Task<Border> LoadSquiggleRoot(UIElement child)
	{
		var root = new Border { Width = 520, Height = 260, Background = new SolidColorBrush(Colors.White), Child = child };
		await UITestHelper.Load(root);
		await WindowHelper.WaitForIdle();
		// A CPU adapter (WebGPU on lavapipe) can take over a second for a first frame with thousands of squiggles.
		await UITestHelper.WaitForRender(timeoutMS: 10_000);
		return root;
	}

	private static bool IsSquigglePixel(Windows.UI.Color c) => c.R > c.G + 60 && c.R > c.B + 60;

	// Where each picked word's squiggle may be drawn, in the root's coordinates: across the word, below its line's middle
	// and down to a little below the line box.
	private static List<Rect> GetSquiggleBoxes(TextBlock displayBlock, string text, WordPicker isMisspelled, UIElement root)
	{
		// Through the display block's text view: its padding and, when mirrored, its mirror.
		var view = displayBlock.LayoutView;
		var toRoot = displayBlock.TransformToVisual(root);
		var boxes = new List<Rect>();
		foreach (Match match in SquiggleWords().Matches(text))
		{
			if (!isMisspelled(match.ValueSpan))
			{
				continue;
			}

			var first = view.GetRectForIndex(match.Index);
			var last = view.GetRectForIndex(match.Index + match.Length - 1);
			var left = Math.Min(first.Left, last.Left);
			var right = Math.Max(first.Right, last.Right);
			var top = first.Top + first.Height / 2;
			var bottom = first.Bottom + 6;
			boxes.Add(toRoot.TransformBounds(new Rect(left, top, right - left, bottom - top)));
		}
		return boxes;
	}

	// A change can go on scrolling the text over the next frames (a new text back to the top, a long line to its start),
	// and a screenshot taken meanwhile need not match the words' places read after it: wait until both stay put across
	// a rendered frame.
	private static async Task WaitForTextToStayPut(ScrollViewer host, UIElement text, UIElement root)
	{
		(double, double, Point) Place() => (host.HorizontalOffset, host.VerticalOffset, text.TransformToVisual(root).TransformPoint(default));

		await WindowHelper.WaitForIdle();
		var place = Place();
		var waited = System.Diagnostics.Stopwatch.StartNew();
		while (waited.ElapsedMilliseconds < 5_000)
		{
			await UITestHelper.WaitForRender(timeoutMS: 10_000);
			await WindowHelper.WaitForIdle();
			var now = Place();
			if (now == place)
			{
				return;
			}
			place = now;
		}
		Assert.Fail($"The text should stop moving, still at {place}");
	}

	private static async Task AssertSquigglesUnderWords(Control box, TextBlock displayBlock, string text, WordPicker isMisspelled, UIElement root, string context)
	{
		var host = box.FindVisualChildByType<ScrollViewer>();
		await WaitForTextToStayPut(host, displayBlock, root);
		var bitmap = await UITestHelper.ScreenShot((FrameworkElement)root);
		var boxes = GetSquiggleBoxes(displayBlock, text, isMisspelled, root);
		var visible = host.TransformToVisual(root).TransformBounds(new Rect(0, 0, host.ActualWidth, host.ActualHeight));
		visible.Intersect(new Rect(0, 0, bitmap.Width, bitmap.Height));

		var stray = new List<(int x, int y)>();
		var hits = new int[boxes.Count];
		for (var y = 0; y < bitmap.Height; y++)
		{
			for (var x = 0; x < bitmap.Width; x++)
			{
				if (!IsSquigglePixel(bitmap.GetPixel(x, y)))
				{
					continue;
				}

				var inBox = false;
				for (var i = 0; i < boxes.Count; i++)
				{
					var b = boxes[i];
					if (x + 0.5 >= b.Left - 2 && x + 0.5 <= b.Right + 2 && y + 0.5 >= b.Top - 2 && y + 0.5 <= b.Bottom + 2)
					{
						hits[i]++;
						inBox = true;
					}
				}

				if (!inBox)
				{
					stray.Add((x, y));
				}
			}
		}

		var shown = boxes.Select((b, i) => (b, i)).Where(e => e.b.Left >= visible.Left + 1 && e.b.Right <= visible.Right - 1 && e.b.Top >= visible.Top + 1 && e.b.Bottom - 4 <= visible.Bottom - 1).ToList();
		Assert.IsTrue(shown.Count > 0, $"{context}: no picked word is in view");
		var missing = shown.Where(e => hits[e.i] == 0).Select(e => e.b).ToList();
		Assert.AreEqual(0, stray.Count, $"{context}: {stray.Count} squiggle pixels under no picked word, the first at {(stray.Count > 0 ? stray[0] : default)}");
		Assert.AreEqual(0, missing.Count, $"{context}: {missing.Count} of {shown.Count} picked words in view have no squiggle, the first at {(missing.Count > 0 ? missing[0] : default)}");
	}

	private static async Task ScrollTo(ScrollViewer scrollViewer, bool vertical, double fraction)
	{
		if (vertical)
		{
			scrollViewer.ChangeView(null, scrollViewer.ScrollableHeight * fraction, null, disableAnimation: true);
		}
		else
		{
			scrollViewer.ChangeView(scrollViewer.ScrollableWidth * fraction, null, null, disableAnimation: true);
		}
		await WindowHelper.WaitForIdle();
	}

	public enum SquiggleTransform
	{
		None,
		// On the TextBox, or on an ancestor: both move the host and the text alike.
		OnTextBox,
		OnAncestor,
		// Between the text and the host, so the layer's placement carries a scale as well as an offset.
		OnText,
	}

	[TestMethod]
	[DataRow(false, false, SquiggleTransform.None)]
	[DataRow(true, false, SquiggleTransform.None)]
	[DataRow(false, true, SquiggleTransform.None)]
	[DataRow(true, true, SquiggleTransform.None)]
	[DataRow(false, false, SquiggleTransform.OnTextBox)]
	[DataRow(true, false, SquiggleTransform.OnTextBox)]
	[DataRow(false, true, SquiggleTransform.OnTextBox)]
	[DataRow(true, true, SquiggleTransform.OnTextBox)]
	[DataRow(true, false, SquiggleTransform.OnAncestor)]
	[DataRow(true, true, SquiggleTransform.OnAncestor)]
	[DataRow(false, false, SquiggleTransform.OnText)]
	[DataRow(true, false, SquiggleTransform.OnText)]
	[DataRow(true, true, SquiggleTransform.OnText)]
	public async Task When_Squiggles_Follow_Scroll(bool multiline, bool rightToLeft, SquiggleTransform transform)
		=> await AssertSquigglesFollowScroll(multiline, rightToLeft, transform);

	// The same with a right-to-left TextBox's text mirrored as in WinUI (its display block keeps the element mirror): the
	// layer's placement takes the mirror from the text view.
	[TestMethod]
	[DataRow(false, SquiggleTransform.None)]
	[DataRow(true, SquiggleTransform.None)]
	[DataRow(true, SquiggleTransform.OnTextBox)]
	[DataRow(true, SquiggleTransform.OnText)]
	public async Task When_Mirrored_Squiggles_Follow_Scroll(bool multiline, SquiggleTransform transform)
	{
		TextBlock.MirrorsRightToLeftForTesting = true;
		try
		{
			await AssertSquigglesFollowScroll(multiline, rightToLeft: true, transform);
		}
		finally
		{
			TextBlock.MirrorsRightToLeftForTesting = false;
		}
	}

	private static async Task AssertSquigglesFollowScroll(bool multiline, bool rightToLeft, SquiggleTransform transform)
	{
		try
		{
			UnicodeText.SpellCheckingServiceOverrideForTesting = new PickedWordsSpellCheckingService(IsTypo);
			var text = TypoLines(multiline ? 30 : 4, multiline ? "\r" : "");
			var box = CreateSquiggleBox(text, multiline, rightToLeft ? FlowDirection.RightToLeft : FlowDirection.LeftToRight);
			UIElement content = box;
			if (transform == SquiggleTransform.OnTextBox)
			{
				box.RenderTransform = new CompositeTransform { ScaleX = 1.5, ScaleY = 1.5, TranslateX = 7, TranslateY = 3 };
			}
			else if (transform == SquiggleTransform.OnAncestor)
			{
				content = new Border { Child = box, RenderTransform = new CompositeTransform { ScaleX = 1.25, ScaleY = 1.4, TranslateX = 11, TranslateY = 5 } };
			}
			var root = await LoadSquiggleRoot(content);
			var displayBlock = box.Core.TextBoxView.DisplayBlock;
			var scrollViewer = box.FindVisualChildByType<ScrollViewer>();
			if (transform == SquiggleTransform.OnText)
			{
				displayBlock.RenderTransform = new ScaleTransform { ScaleX = 1.25, ScaleY = 1.25 };
				displayBlock.InvalidateMeasure();
				await WindowHelper.WaitForIdle();
				await UITestHelper.WaitForRender();
				var placement = box.Core.TextBoxView.SquigglePlacement!.Value;
				// Right to left, the text is mirrored in the host as well.
				Assert.AreEqual(1.25f, Math.Abs(placement.M11), 0.001f, "the placement carries the text's scale");
			}
			Assert.IsTrue(multiline ? scrollViewer.ScrollableHeight > 100 : scrollViewer.ScrollableWidth > 100, "the text scrolls");

			await AssertSquigglesUnderWords(box, displayBlock, text, IsTypo, root, "at the top");
			// A fraction that isn't a whole number of lines or words.
			await ScrollTo(scrollViewer, multiline, 0.43);
			await AssertSquigglesUnderWords(box, displayBlock, text, IsTypo, root, "in the middle");
			await ScrollTo(scrollViewer, multiline, 1);
			await AssertSquigglesUnderWords(box, displayBlock, text, IsTypo, root, "at the end");
			await ScrollTo(scrollViewer, multiline, 0);
			await AssertSquigglesUnderWords(box, displayBlock, text, IsTypo, root, "back at the top");
		}
		finally
		{
			UnicodeText.SpellCheckingServiceOverrideForTesting = null;
			WindowHelper.WindowContent = null;
			await WindowHelper.WaitForIdle();
		}
	}

	[TestMethod]
	public async Task When_RichEditBox_Squiggles_Follow_Scroll()
	{
		// RichEditBox hosts the same view and layer as TextBox, one paragraph's squiggles after another.
		try
		{
			using var records = new SquiggleRecordCounter();
			UnicodeText.SpellCheckingServiceOverrideForTesting = new PickedWordsSpellCheckingService(IsTypo);
			var text = TypoLines(30, "");
			var box = new RichEditBox
			{
				Width = 300,
				Height = 130,
				IsSpellCheckEnabled = true,
				FontSize = 14,
				Padding = new Thickness(13, 7, 9, 5),
				Foreground = new SolidColorBrush(Colors.Black),
				Background = new SolidColorBrush(Colors.White),
				BorderThickness = new Thickness(0),
				CornerRadius = new CornerRadius(0),
			};
			box.Document.SetText(TextSetOptions.None, text);
			var root = await LoadSquiggleRoot(box);
			var view = ((IImeSessionHost)box).TextBoxView!;
			var scrollViewer = box.FindVisualChildByType<ScrollViewer>();
			Assert.IsTrue(scrollViewer.ScrollableHeight > 100, "the text scrolls");

			await AssertSquigglesUnderWords(box, view.DisplayBlock, text, IsTypo, root, "at the top");
			var recorded = records.Count;
			await ScrollTo(scrollViewer, vertical: true, 0.43);
			await AssertSquigglesUnderWords(box, view.DisplayBlock, text, IsTypo, root, "in the middle");
			await ScrollTo(scrollViewer, vertical: true, 1);
			await AssertSquigglesUnderWords(box, view.DisplayBlock, text, IsTypo, root, "at the end");
			Assert.AreEqual(recorded, records.Count, "a scroll moves the squiggles' recording, it doesn't record them again");
		}
		finally
		{
			UnicodeText.SpellCheckingServiceOverrideForTesting = null;
			WindowHelper.WindowContent = null;
			await WindowHelper.WaitForIdle();
		}
	}

	[TestMethod]
	public async Task When_Scroll_Does_Not_Rerecord_Squiggles()
	{
		try
		{
			using var records = new SquiggleRecordCounter();
			UnicodeText.SpellCheckingServiceOverrideForTesting = new PickedWordsSpellCheckingService(IsAnyWord);
			var box = CreateSquiggleBox(LoremText(4000), multiline: true);
			await LoadSquiggleRoot(box);
			var scrollViewer = box.FindVisualChildByType<ScrollViewer>();
			var recorded = records.Count;
			Assert.IsTrue(recorded > 0, "the squiggles were recorded");

			for (var step = 1; step <= 5; step++)
			{
				scrollViewer.ChangeView(null, step * 37.3, null, disableAnimation: true);
				await WindowHelper.WaitForIdle();
				await UITestHelper.WaitForRender();
			}

			Assert.AreEqual(37.3 * 5, scrollViewer.VerticalOffset, 0.5, "the text scrolled");
			Assert.AreEqual(recorded, records.Count, "a scroll moves the squiggles' recording, it doesn't record them again");
		}
		finally
		{
			UnicodeText.SpellCheckingServiceOverrideForTesting = null;
			WindowHelper.WindowContent = null;
			await WindowHelper.WaitForIdle();
		}
	}

	[TestMethod]
	public async Task When_Scroll_Step_Bytes_Do_Not_Grow_With_Squiggles()
	{
		try
		{
			UnicodeText.SpellCheckingServiceOverrideForTesting = new PickedWordsSpellCheckingService(IsAnyWord);
			// The same text without squiggles and with ~3,000. The record count is the exact check: a scroll step records no
			// squiggle. Under WebGPU a record also shows in the step's bytes (0.7 to 2.9 MB at this size); on Skia it
			// allocates next to nothing.
			var text = LoremText(20_000);
			var off = await MeasureScrollStepBytes(text, spellCheck: false);
			var on = await MeasureScrollStepBytes(text, spellCheck: true);
			var report = $"a scroll step allocates {off:N0} B with spell check off and {on:N0} B with ~3,000 squiggles";
			Console.WriteLine(report);
			Assert.IsTrue(on - off < 2 * 1024 * 1024, report);
		}
		finally
		{
			UnicodeText.SpellCheckingServiceOverrideForTesting = null;
			WindowHelper.WindowContent = null;
			await WindowHelper.WaitForIdle();
		}

		static async Task<long> MeasureScrollStepBytes(string text, bool spellCheck)
		{
			var box = CreateSquiggleBox(text, multiline: true);
			box.IsSpellCheckEnabled = spellCheck;
			await LoadSquiggleRoot(box);
			var scrollViewer = box.FindVisualChildByType<ScrollViewer>();
			await UITestHelper.WaitForRender();
			var bitmap = new Microsoft.UI.Xaml.Media.Imaging.RenderTargetBitmap();
			await bitmap.RenderAsync(box);
			using var records = new SquiggleRecordCounter();
			var most = 0L;
			for (var step = 1; step <= 8; step++)
			{
				// The step, its layout and a draw of the box, all inside the window on this thread. A frame isn't waited for in
				// it: it would also count whatever else the window does then, which varies from about 0.4 to 8 MB on Linux.
				var before = GC.GetAllocatedBytesForCurrentThread();
				scrollViewer.ChangeView(null, step * 60, null, disableAnimation: true);
				box.UpdateLayout();
				var draw = bitmap.RenderAsync(box);
				most = Math.Max(most, GC.GetAllocatedBytesForCurrentThread() - before);
				Assert.AreEqual(step * 60, scrollViewer.VerticalOffset, "the step scrolled the box");
				if (!OperatingSystem.IsBrowser())
				{
					// The browser reads the pixels back asynchronously; the desktop draws before RenderAsync returns.
					Assert.AreEqual(global::Windows.Foundation.AsyncStatus.Completed, draw.Status, "the box was drawn inside the window");
				}
				await draw;
			}
			// The frames after the steps count too.
			await WindowHelper.WaitForIdle();
			await UITestHelper.WaitForRender();
			Assert.AreEqual(0, records.Count, "a scroll step records no squiggle");
			WindowHelper.WindowContent = null;
			await WindowHelper.WaitForIdle();
			return most;
		}
	}

	[TestMethod]
	public async Task When_Squiggles_Scroll_Into_View()
	{
		// The squiggles come from the layout, so words that were never drawn before have theirs as soon as they show.
		try
		{
			UnicodeText.SpellCheckingServiceOverrideForTesting = new PickedWordsSpellCheckingService(IsTypo);
			var text = TypoLines(200, "\r");
			var box = CreateSquiggleBox(text, multiline: true);
			var root = await LoadSquiggleRoot(box);
			var displayBlock = box.Core.TextBoxView.DisplayBlock;
			var scrollViewer = box.FindVisualChildByType<ScrollViewer>();

			await ScrollTo(scrollViewer, vertical: true, 1);
			await AssertSquigglesUnderWords(box, displayBlock, text, IsTypo, root, "at the end");
			await ScrollTo(scrollViewer, vertical: true, 0.61);
			await AssertSquigglesUnderWords(box, displayBlock, text, IsTypo, root, "back in the middle");
		}
		finally
		{
			UnicodeText.SpellCheckingServiceOverrideForTesting = null;
			WindowHelper.WindowContent = null;
			await WindowHelper.WaitForIdle();
		}
	}

	[TestMethod]
	public async Task When_New_Parse_Updates_Squiggles()
	{
		var scaled = false;
		try
		{
			using var records = new SquiggleRecordCounter();
			UnicodeText.SpellCheckingServiceOverrideForTesting = new PickedWordsSpellCheckingService(IsTypo);
			var text = TypoLines(12, "\r");
			var box = CreateSquiggleBox(text, multiline: true);
			var root = await LoadSquiggleRoot(box);
			var view = box.Core.TextBoxView;
			var displayBlock = view.DisplayBlock;
			var scrollViewer = box.FindVisualChildByType<ScrollViewer>();
			await ScrollTo(scrollViewer, vertical: true, 0.3);
			await AssertSquigglesUnderWords(box, displayBlock, text, IsTypo, root, "loaded");

			async Task Change(Action change, string context, bool newParse = true)
			{
				var recorded = records.Count;
				change();
				await WindowHelper.WaitForIdle();
				await UITestHelper.WaitForRender();
				if (newParse)
				{
					Assert.IsTrue(records.Count > recorded, $"{context}: the squiggles were recorded again");
				}
				await AssertSquigglesUnderWords(box, displayBlock, text, IsTypo, root, context);
			}

			await Change(() => box.Text = text = "moved " + TypoLines(12, "\r").Replace("typo", "typo typo"), "after a text change");

			box.IsSpellCheckEnabled = false;
			await WindowHelper.WaitForIdle();
			await UITestHelper.WaitForRender();
			Assert.IsNull(view.SquiggleStrokes, "spell check off releases the layer");
			var off = await UITestHelper.ScreenShot(root);
			Assert.IsFalse(Enumerable.Range(0, off.Height).Any(y => Enumerable.Range(0, off.Width).Any(x => IsSquigglePixel(off.GetPixel(x, y)))), "spell check off draws no squiggle");
			await Change(() => box.IsSpellCheckEnabled = true, "after spell check is turned back on");
			await Change(() => box.FontSize = 19, "after a font size change");
			await Change(() => box.Width = 230, "after a width change");
			// The recording is replayed at the new scale: it needs no new one, only the squiggles in the right place.
			await Change(() =>
			{
				WindowHelper.SetTestScaling(1.5f);
				scaled = true;
			}, "after a rasterization scale change", newParse: false);
		}
		finally
		{
			if (scaled)
			{
				WindowHelper.UnsetTestScaling();
			}
			UnicodeText.SpellCheckingServiceOverrideForTesting = null;
			WindowHelper.WindowContent = null;
			await WindowHelper.WaitForIdle();
		}
	}

	[TestMethod]
	public async Task When_Squiggle_Strokes_Reused()
	{
		try
		{
			UnicodeText.SpellCheckingServiceOverrideForTesting = new PickedWordsSpellCheckingService(IsAnyWord);
			var box = CreateSquiggleBox(LoremText(3000) + " end", multiline: true);
			await LoadSquiggleRoot(box);
			var view = box.Core.TextBoxView;
			var strokes = view.SquiggleStrokes!;
			var (builds, hits, kept) = (strokes.BuildCount, strokes.HitCount, strokes.Count);
			Assert.IsTrue(kept > 0, "the strokes are kept");

			// A keystroke that adds an unflagged word: every other word keeps its width, so no stroke is built again.
			UnicodeText.SpellCheckingServiceOverrideForTesting = new PickedWordsSpellCheckingService(IsNotOk);
			box.Text += " ok";
			await WindowHelper.WaitForIdle();
			await UITestHelper.WaitForRender();

			Assert.AreEqual(builds, strokes.BuildCount, "the re-record built no stroke");
			Assert.AreEqual(hits + kept, strokes.HitCount, "the re-record reused every kept stroke");
			Assert.AreEqual(kept, strokes.Count);
		}
		finally
		{
			UnicodeText.SpellCheckingServiceOverrideForTesting = null;
			WindowHelper.WindowContent = null;
			await WindowHelper.WaitForIdle();
		}
	}

	[TestMethod]
	public async Task When_Squiggle_Strokes_Bounded()
	{
		SpellCheckSquiggleStrokes.MaxCount = 32;
		try
		{
			// 6,000 words of 3 to 18 random letters: over 3,000 distinct widths, as in a text in a language the dictionary
			// doesn't know. The squiggles record in bands of 32 lines, each with its cache: the first band's words have more
			// widths than its cache keeps (its cap lowered to 32 here).
			var random = new Random(42);
			var text = new StringBuilder();
			for (var i = 0; i < 6000; i++)
			{
				var length = 3 + random.Next(16);
				for (var j = 0; j < length; j++)
				{
					text.Append((char)('a' + random.Next(26)));
				}
				text.Append(' ');
			}

			UnicodeText.SpellCheckingServiceOverrideForTesting = new PickedWordsSpellCheckingService(IsNotOk);
			// The same keystroke with spell check off: what is left of the difference is the squiggles' work.
			var plain = CreateSquiggleBox(text.ToString(), multiline: true);
			plain.IsSpellCheckEnabled = false;
			await LoadSquiggleRoot(plain);
			var plainBytes = await KeystrokeBytes(plain, await DrawOnce(plain));

			var box = CreateSquiggleBox(text.ToString(), multiline: true);
			await LoadSquiggleRoot(box);
			var strokes = box.Core.TextBoxView.SquiggleStrokes!;
			Assert.IsTrue(strokes.BuildCount > SpellCheckSquiggleStrokes.MaxCount + 20, $"{strokes.BuildCount} strokes built");
			Assert.AreEqual(SpellCheckSquiggleStrokes.MaxCount, strokes.Count, "the cache keeps at most its cap");

			// A keystroke that keeps every word: the strokes that fit are reused, and the cache is scanned a bounded number
			// of times, not once per stroke that doesn't fit.
			var bitmap = await DrawOnce(box);
			var (builds, hits, scans) = (strokes.BuildCount, strokes.HitCount, strokes.ScanSteps);
			var bytes = await KeystrokeBytes(box, bitmap);
			var rebuilt = strokes.BuildCount - builds;
			var report = $"{rebuilt} strokes rebuilt, {strokes.HitCount - hits} reused, {strokes.ScanSteps - scans} scan steps, {bytes:N0} B against {plainBytes:N0} B with spell check off";
			Assert.AreEqual(SpellCheckSquiggleStrokes.MaxCount, strokes.HitCount - hits, report);
			// One scan to make room, one to release what the recording didn't use: not one per stroke that doesn't fit.
			Assert.IsTrue(strokes.ScanSteps - scans <= 2 * SpellCheckSquiggleStrokes.MaxCount, report);
			// The strokes that don't fit are built again (WebGPU flattens each new one, 40 to 60 KB for a wave of up to 18
			// letters), plus each squiggle's draw record.
			Assert.IsTrue(bytes - plainBytes < rebuilt * 96 * 1024 + 6000 * 1536, report);

			// What the next recording doesn't use goes.
			UnicodeText.SpellCheckingServiceOverrideForTesting = new PickedWordsSpellCheckingService(IsTypo);
			box.Text = "one typo here";
			await WindowHelper.WaitForIdle();
			await UITestHelper.WaitForRender();
			Assert.AreEqual(1, strokes.Count, "only the stroke of the one squiggle is kept");
		}
		finally
		{
			SpellCheckSquiggleStrokes.MaxCount = SpellCheckSquiggleStrokes.DefaultMaxCount;
			UnicodeText.SpellCheckingServiceOverrideForTesting = null;
			WindowHelper.WindowContent = null;
			await WindowHelper.WaitForIdle();
		}

		static async Task<Microsoft.UI.Xaml.Media.Imaging.RenderTargetBitmap> DrawOnce(TextBox target)
		{
			var bitmap = new Microsoft.UI.Xaml.Media.Imaging.RenderTargetBitmap();
			await bitmap.RenderAsync(target);
			return bitmap;
		}

		// The keystroke, its layout and a draw of the box, all inside the window on this thread. A frame isn't waited for in
		// it: it would also count whatever else the window does then, which varies from about 0 to 1.8 MB.
		static async Task<long> KeystrokeBytes(TextBox target, Microsoft.UI.Xaml.Media.Imaging.RenderTargetBitmap bitmap)
		{
			var before = GC.GetAllocatedBytesForCurrentThread();
			target.Text += " ok";
			target.UpdateLayout();
			var draw = bitmap.RenderAsync(target);
			var bytes = GC.GetAllocatedBytesForCurrentThread() - before;
			if (!OperatingSystem.IsBrowser())
			{
				// The browser reads the pixels back asynchronously; the desktop draws before RenderAsync returns.
				Assert.AreEqual(global::Windows.Foundation.AsyncStatus.Completed, draw.Status, "the box was drawn inside the window");
			}
			await draw;
			return bytes;
		}
	}

	[TestMethod]
	[DataRow("spell check off")]
	[DataRow("text cleared")]
	[DataRow("last typo fixed")]
	[DataRow("unloaded")]
	public async Task When_Squiggle_Strokes_Released(string change)
	{
		try
		{
			UnicodeText.SpellCheckingServiceOverrideForTesting = new PickedWordsSpellCheckingService(IsTypo);
			var text = TypoLines(12, "\r");
			var box = CreateSquiggleBox(text, multiline: true);
			var host = new Border { Child = box };
			var root = await LoadSquiggleRoot(host);
			var view = box.Core.TextBoxView;
			var strokes = view.SquiggleStrokes!;
			Assert.IsTrue(strokes.Count > 0, "the strokes are kept");
			var kept = strokes.KeptStrokesForTesting.Select(g => new WeakReference(g)).ToList();

			switch (change)
			{
				case "spell check off":
					box.IsSpellCheckEnabled = false;
					break;
				case "text cleared":
					box.Text = "";
					break;
				case "last typo fixed":
					box.Text = text.Replace("typo", "type");
					break;
				default:
					host.Child = null;
					break;
			}
			await WindowHelper.WaitForIdle();
			await UITestHelper.WaitForRender(2);

			Assert.AreEqual(0, strokes.Count, $"{change}: the cache lets go of its strokes");
			if (change != "unloaded")
			{
				Assert.IsNull(view.SquiggleStrokes, $"{change}: the layer goes");
				await LeakTestHelper.CollectAsync(kept);
				Assert.IsFalse(kept.Any(w => w.IsAlive), $"{change}: a stroke is still reachable");
			}
			else
			{
				// Loaded again, it draws its squiggles again.
				host.Child = box;
				await WindowHelper.WaitForLoaded(box);
				await WindowHelper.WaitForIdle();
				await UITestHelper.WaitForRender();
				Assert.IsTrue(view.SquiggleStrokes!.Count > 0, "reloaded: the strokes are built again");
				await AssertSquigglesUnderWords(box, view.DisplayBlock, text, IsTypo, root, "reloaded");
			}
		}
		finally
		{
			UnicodeText.SpellCheckingServiceOverrideForTesting = null;
			WindowHelper.WindowContent = null;
			await WindowHelper.WaitForIdle();
		}
	}

	[TestMethod]
	public async Task When_No_Squiggle_Layer_Without_Squiggles()
	{
		// A text box with nothing to underline pays nothing for the layer: no visual on its content element.
		try
		{
			UnicodeText.SpellCheckingServiceOverrideForTesting = new PickedWordsSpellCheckingService(IsTypo);
			var spellCheckOff = CreateSquiggleBox("a typo here", multiline: false);
			spellCheckOff.IsSpellCheckEnabled = false;
			var noTypo = CreateSquiggleBox("no mistake here", multiline: false);
			var withTypo = CreateSquiggleBox("one typo here", multiline: false);
			var passwordBox = new PasswordBox { Width = 200, Password = "typo" };
			var autoSuggestBox = new AutoSuggestBox { Width = 200, Text = "hello" };
			var numberBox = new NumberBox { Width = 200, Value = 42 };
			var panel = new StackPanel { Children = { spellCheckOff, noTypo, withTypo, passwordBox, autoSuggestBox, numberBox } };
			await UITestHelper.Load(panel);
			await WindowHelper.WaitForIdle();

			static SpellCheckSquiggleStrokes? Layer(TextBoxView view) => view.SquiggleStrokes;

			Assert.IsNull(Layer(spellCheckOff.Core.TextBoxView), "a TextBox with spell check off");
			Assert.IsNull(Layer(noTypo.Core.TextBoxView), "a TextBox with no misspelled word");
			Assert.IsNotNull(Layer(withTypo.Core.TextBoxView), "a TextBox with a misspelled word");
			Assert.IsNull(Layer(passwordBox.Core.TextBoxView), "a PasswordBox");
			Assert.IsNull(Layer(autoSuggestBox.FindVisualChildByType<TextBox>().Core.TextBoxView), "an AutoSuggestBox");
			Assert.IsNull(Layer(numberBox.FindVisualChildByType<TextBox>().Core.TextBoxView), "a NumberBox");

			withTypo.Text = "fixed it";
			await WindowHelper.WaitForIdle();
			Assert.IsNull(Layer(withTypo.Core.TextBoxView), "a TextBox whose last misspelled word was fixed");
		}
		finally
		{
			UnicodeText.SpellCheckingServiceOverrideForTesting = null;
			WindowHelper.WindowContent = null;
			await WindowHelper.WaitForIdle();
		}
	}

	[TestMethod]
	[DataRow(false)]
	[DataRow(true)]
#if !HAS_INPUT_INJECTOR
	[Ignore("InputInjector is not supported on this platform.")]
#endif
	public async Task When_Squiggles_Move_With_Text_In_Every_Frame(bool wheel)
	{
		// An animated or wheel scroll moves the text frame by frame; the squiggles must be where the text is in every
		// frame drawn, not a frame behind.
		var target = default(Microsoft.UI.Xaml.Media.CompositionTarget);
		Action? onFrame = null;
		try
		{
			UnicodeText.SpellCheckingServiceOverrideForTesting = new PickedWordsSpellCheckingService(IsTypo);
			var box = CreateSquiggleBox(TypoLines(60, "\r"), multiline: true);
			await LoadSquiggleRoot(box);
			var view = box.Core.TextBoxView;
			var host = box.FindVisualChildByType<ScrollViewer>();
			target = (Microsoft.UI.Xaml.Media.CompositionTarget)box.Visual.CompositionTarget!;
			var (frames, moved, behind) = (0, 0, 0);
			var last = float.NaN;
			var firstBehind = "";
			onFrame = () =>
			{
				if (view.SquigglePlacement is not { } placement)
				{
					return;
				}

				var padding = view.DisplayBlock.Padding;
				var expected = System.Numerics.Matrix3x2.CreateTranslation((float)padding.Left, (float)padding.Top) * UIElement.GetTransform(view.DisplayBlock, host);
				frames++;
				if (expected.M32 != last)
				{
					moved++;
					last = expected.M32;
				}

				if (Math.Abs(placement.M42 - expected.M32) > 0.01 || Math.Abs(placement.M41 - expected.M31) > 0.01)
				{
					behind++;
					firstBehind = firstBehind.Length > 0 ? firstBehind : $"frame {frames}: squiggles at {placement.M42}, text at {expected.M32}";
				}
			};
			target.FrameRendered += onFrame;

			if (wheel)
			{
				var injector = Windows.UI.Input.Preview.Injection.InputInjector.TryCreate() ?? throw new InvalidOperationException("Failed to init the InputInjector");
				using var mouse = injector.GetMouse();
				var bounds = box.TransformToVisual(WindowHelper.XamlRoot.Content).TransformBounds(new Rect(0, 0, box.ActualWidth, box.ActualHeight));
				mouse.MoveTo(new Point(bounds.X + bounds.Width / 2, bounds.Y + bounds.Height / 2));
				// A notch per frame: on iOS and macOS a wheel notch scrolls at once rather than animating, so ten notches
				// injected together would move the text in a single frame.
				for (var notch = 0; notch < 10; notch++)
				{
					mouse.Wheel(-120);
					await UITestHelper.WaitForRender();
				}
			}
			else
			{
				host.ChangeView(null, 400, null, disableAnimation: false);
			}

			for (var i = 0; i < 200 && !(host.VerticalOffset > 50 && moved > 3); i++)
			{
				await UITestHelper.WaitForRender();
			}
			Assert.IsTrue(host.VerticalOffset > 50, $"the text scrolled to {host.VerticalOffset}");
			// Until the motion ends.
			for (var (i, previous) = (0, -1.0); i < 120 && host.VerticalOffset != previous; i++)
			{
				previous = host.VerticalOffset;
				await UITestHelper.WaitForRender(3);
			}

			Assert.IsTrue(moved > 3, $"the text moved over {moved} of {frames} frames");
			Assert.AreEqual(0, behind, $"{behind} of {frames} frames drew the squiggles away from the text; {firstBehind}");
		}
		finally
		{
			if (target is not null && onFrame is not null)
			{
				target.FrameRendered -= onFrame;
			}
			UnicodeText.SpellCheckingServiceOverrideForTesting = null;
			WindowHelper.WindowContent = null;
			await WindowHelper.WaitForIdle();
		}
	}

	[TestMethod]
	public async Task When_Keystroke_Bytes_Near_Spell_Check_Off()
	{
		// Each squiggle costs its draw record on a re-record (under 1 KB under WebGPU), and nothing else: its stroke is
		// reused, so a backend that caches shapes per geometry (WebGPU) doesn't flatten it again, which cost ~40 KB.
		const int PerSquiggle = 1536;
		const int Constant = 96 * 1024;
		try
		{
			UnicodeText.SpellCheckingServiceOverrideForTesting = new PickedWordsSpellCheckingService(IsNotOk);
			var results = new List<string>();
			foreach (var length in new[] { 2_000, 8_000 })
			{
				var text = LoremText(length);
				var squiggles = SquiggleWords().Matches(text).Count;
				var on = await MeasureKeystrokeBytes(text, spellCheck: true);
				var off = await MeasureKeystrokeBytes(text, spellCheck: false);
				results.Add($"{squiggles} squiggles: {on:N0} B, spell check off {off:N0} B");
				Assert.IsTrue(on - off < Constant + squiggles * PerSquiggle, string.Join("; ", results));
			}
		}
		finally
		{
			UnicodeText.SpellCheckingServiceOverrideForTesting = null;
			WindowHelper.WindowContent = null;
			await WindowHelper.WaitForIdle();
		}

		// The keystroke, its layout and a draw of the box, all inside the window on this thread. A frame isn't waited for in
		// it: it would also count whatever else the window does then, which varies from about 0 to 1.8 MB.
		static async Task<long> MeasureKeystrokeBytes(string text, bool spellCheck)
		{
			var box = CreateSquiggleBox(text, multiline: true);
			box.IsSpellCheckEnabled = spellCheck;
			await LoadSquiggleRoot(box);
			await UITestHelper.WaitForRender();
			var bitmap = new RenderTargetBitmap();
			await bitmap.RenderAsync(box);
			var fewest = long.MaxValue;
			for (var i = 0; i < 4; i++)
			{
				var before = GC.GetAllocatedBytesForCurrentThread();
				box.Text += " ok";
				box.UpdateLayout();
				var draw = bitmap.RenderAsync(box);
				var bytes = GC.GetAllocatedBytesForCurrentThread() - before;
				if (!OperatingSystem.IsBrowser())
				{
					// The browser reads the pixels back asynchronously; the desktop draws before RenderAsync returns.
					Assert.AreEqual(global::Windows.Foundation.AsyncStatus.Completed, draw.Status, "the box was drawn inside the window");
				}
				await draw;
				fewest = Math.Min(fewest, bytes);
				await WindowHelper.WaitForIdle();
				await UITestHelper.WaitForRender();
			}
			WindowHelper.WindowContent = null;
			await WindowHelper.WaitForIdle();
			return fewest;
		}
	}
}
#endif
