#nullable enable

using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Threading.Tasks;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Documents;
using Microsoft.UI.Xaml.Input;
using Uno.UI.RuntimeTests.Helpers;
using Uno.UI.RuntimeTests.Tests.Windows_UI_Xaml_Documents;
using Windows.Foundation;
using Windows.System;
using static Private.Infrastructure.TestServices;

namespace Uno.UI.RuntimeTests.Tests.Windows_UI_Xaml_Controls
{
	// A wrapped text arranged at a slightly other width than it was measured at, as layout rounding can make it at
	// fractional scales, keeps its lines when a layout there would break them the same way: it places them at the new width
	// instead of laying the text out again. What it then draws and reports must be what a layout at the new width gives.
	public partial class Given_TextBox
	{
		private const string NarrowerLatin = "The quick brown fox jumps over the lazy dog while the five boxing wizards jump quickly. ";
		private const string NarrowerHebrew = "אבג דהוז חטי כלמנ סעפ צקרש תאב גדהו לימוד ספרים ";
		private const string NarrowerMixed = "Hello שלום world עולם 123 lorem ipsum מילים 456 ";
		private const string NarrowerArabic = "المستشفيات العربية الكبيرة في المدينة لطيفة ";

		private sealed class NarrowerListener : UnicodeText.IFontCacheUpdateListener
		{
			public void Invalidate()
			{
			}
		}

		// The layout placed at another size as arrange keeps it (UnicodeText.TryReuseForSize), or null when a layout there
		// would break its lines differently.
		private static UnicodeText? PlaceAt(UnicodeText layout, Size availableSize)
			=> layout.TryReuseForSize(availableSize, out var placed) ? placed : null;

		private static readonly NarrowerListener _narrowerListener = new();

		private static string NarrowerText(string kind) => kind switch
		{
			"latin" => string.Concat(Enumerable.Repeat(NarrowerLatin, 3)),
			"hebrew" => string.Concat(Enumerable.Repeat(NarrowerHebrew, 4)),
			"mixed" => string.Concat(Enumerable.Repeat(NarrowerMixed, 4)),
			"arabic" => string.Concat(Enumerable.Repeat(NarrowerArabic, 4)),
			"trailing spaces" => "lorem ipsum dolor" + new string(' ', 40) + "sit amet consectetur adipiscing elit sed do eiusmod",
			"overlong word" => new string('x', 90) + " short words after it " + new string('y', 70),
			"hard breaks" => "first line\rthe second line is the longest one here\r\rfourth",
			"tabs" => "name\tvalue\tmore words after the tab\tand another one\tend of the line with tabs\tlast",
			_ => throw new ArgumentException(kind),
		};

		// The layout's other inputs, for the rows that vary them.
		private sealed record NarrowerOptions(
			double Height = double.PositiveInfinity,
			float LineHeight = 0,
			LineStackingStrategy Stacking = LineStackingStrategy.MaxHeight,
			TextLineBounds Bounds = TextLineBounds.Full,
			int CharacterSpacing = 0,
			bool IgnoreTrailingCharacterSpacing = false,
			bool AlignmentIncludesTrailingWhitespace = false,
			bool IncludeTrailingWhitespaceInMeasurement = false,
			float DefaultTabStop = 0);

		private static UnicodeText NarrowerLayout(string text, double width, FlowDirection flowDirection, TextAlignment? alignment, int maxLines = 0, TextTrimming trimming = TextTrimming.None, TextWrapping wrapping = TextWrapping.Wrap, bool spellCheck = false, NarrowerOptions? options = null)
		{
			options ??= new NarrowerOptions();
			var run = new Run { Text = text, FontSize = 20, CharacterSpacing = options.CharacterSpacing };
			return new UnicodeText(
				new Size(width, options.Height),
				new Inline[] { run },
				run.FontInfo,
				maxLines,
				options.LineHeight,
				options.Stacking,
				options.Bounds,
				flowDirection,
				alignment,
				wrapping,
				trimming,
				spellCheck,
				_narrowerListener,
				options.IncludeTrailingWhitespaceInMeasurement,
				options.DefaultTabStop,
				null,
				null,
				null,
				options.AlignmentIncludesTrailingWhitespace,
				options.IgnoreTrailingCharacterSpacing,
				out _);
		}

		// Everything a reader takes from a layout: its lines with their clusters' positions, the caret's rectangle at every
		// index, hit testing across every line, the squiggles, and what it draws with a caret, a selection and squiggles.
		private static void AssertSameLayout(TextBlock owner, UnicodeText expected, UnicodeText actual, double width, string context)
		{
			Assert.AreEqual(expected.LineCount, actual.LineCount, $"{context}: line count");
			for (var i = 0; i < expected.LineCount; i++)
			{
				Given_UnicodeTextOptions.AssertLinesEqual(expected.GetLineForTests(i), actual.GetLineForTests(i), $"{context}, line {i}");
			}

			IParsedText e = expected;
			IParsedText a = actual;
			var length = expected.GetLineForTests(expected.LineCount - 1).End;
			for (var index = 0; index <= length; index++)
			{
				var er = e.GetRectForIndex(index);
				var ar = a.GetRectForIndex(index);
				Assert.IsTrue(
					Math.Abs(er.X - ar.X) < 0.001 && Math.Abs(er.Y - ar.Y) < 0.001 && Math.Abs(er.Width - ar.Width) < 0.001 && Math.Abs(er.Height - ar.Height) < 0.001,
					$"{context}: caret rectangle at {index}: {er} against {ar}");
			}

			for (var line = 0; line < expected.LineCount; line++)
			{
				var top = e.GetRectForIndex(expected.GetLineForTests(line).Start);
				var y = top.Y + top.Height / 2;
				for (var x = -6.0; x <= width + 6; x += 2.5)
				{
					foreach (var extended in new[] { false, true })
					{
						Assert.AreEqual(e.GetIndexAt(new Point(x, y), false, extended), a.GetIndexAt(new Point(x, y), false, extended), $"{context}: hit test at {x},{y} (extended {extended})");
					}
				}
			}

			var squigglesExpected = new List<SpellCheckSquiggle>();
			var squigglesActual = new List<SpellCheckSquiggle>();
			e.AddSpellCheckSquiggles(squigglesExpected, 0, int.MaxValue);
			a.AddSpellCheckSquiggles(squigglesActual, 0, int.MaxValue);
			CollectionAssert.AreEqual(
				squigglesExpected.Select(q => (q.Left, q.MidY, q.Width)).ToList(),
				squigglesActual.Select(q => (q.Left, q.MidY, q.Width)).ToList(),
				$"{context}: squiggles");

			var caret = Math.Min(length, 17);
			var selection = (start: Math.Min(length, 5), length: Math.Max(0, Math.Min(length - 5, 60)));
			var composition = (start: Math.Min(length, 8), length: Math.Max(0, Math.Min(length - 8, 6)));
			CollectionAssert.AreEqual(
				RecordDraw(owner, caret, selection, composition, squiggles: true, text: e).entries,
				RecordDraw(owner, caret, selection, composition, squiggles: true, text: a).entries,
				$"{context}: what it draws (caret, selection, composition underline, squiggles)");
		}

		[TestMethod]
		[DataRow("latin", FlowDirection.LeftToRight, TextWrapping.Wrap)]
		[DataRow("hebrew", FlowDirection.RightToLeft, TextWrapping.Wrap)]
		[DataRow("mixed", FlowDirection.LeftToRight, TextWrapping.Wrap)]
		[DataRow("mixed", FlowDirection.RightToLeft, TextWrapping.Wrap)]
		[DataRow("arabic", FlowDirection.RightToLeft, TextWrapping.Wrap)]
		[DataRow("trailing spaces", FlowDirection.LeftToRight, TextWrapping.Wrap)]
		[DataRow("overlong word", FlowDirection.LeftToRight, TextWrapping.Wrap)]
		[DataRow("overlong word", FlowDirection.RightToLeft, TextWrapping.WrapWholeWords)]
		[DataRow("hard breaks", FlowDirection.RightToLeft, TextWrapping.Wrap)]
		[DataRow("tabs", FlowDirection.LeftToRight, TextWrapping.Wrap)]
		[DataRow("tabs", FlowDirection.RightToLeft, TextWrapping.Wrap)]
		[DataRow("latin", FlowDirection.LeftToRight, TextWrapping.NoWrap)]
		[DataRow("mixed", FlowDirection.RightToLeft, TextWrapping.NoWrap)]
		public async Task When_Layout_Placed_At_Another_Width_Then_It_Equals_A_Layout_There(string kind, FlowDirection flowDirection, TextWrapping wrapping)
		{
			var owner = new TextBlock { Text = "owner" };
			await UITestHelper.Load(owner);
			var previousChecker = UnicodeText.SpellCheckingServiceOverrideForTesting;
			UnicodeText.SpellCheckingServiceOverrideForTesting = new LetterLSpellChecker();
			try
			{
				var text = NarrowerText(kind);
				var placedCount = 0;
				foreach (var alignment in new TextAlignment?[] { null, TextAlignment.Left, TextAlignment.Center, TextAlignment.Right })
				{
					foreach (var width in new[] { 150.0, 233.0 })
					{
						var laidOut = NarrowerLayout(text, width, flowDirection, alignment, wrapping: wrapping, spellCheck: true);
						// Narrower (positive) and wider (negative).
						foreach (var delta in new[] { 0.25, 1 / 2.75, 1.0, 3.0, 10.0, 30.0, -0.25, -1 / 2.75, -1.0, -3.0, -10.0 })
						{
							var narrower = width - delta;
							if (PlaceAt(laidOut, new Size(narrower, double.PositiveInfinity)) is not { } placed)
							{
								continue;
							}

							placedCount++;
							AssertSameLayout(owner, NarrowerLayout(text, narrower, flowDirection, alignment, wrapping: wrapping, spellCheck: true), placed, narrower, $"{kind} {flowDirection} {wrapping} {alignment?.ToString() ?? "detected"}, {width} placed at {narrower}");
						}
					}
				}

				Assert.IsTrue(placedCount > 0, "some other widths keep the lines");
			}
			finally
			{
				UnicodeText.SpellCheckingServiceOverrideForTesting = previousChecker;
				WindowHelper.WindowContent = null;
			}
		}

		// The layout's other inputs, one at a time: each must give the same placed layout as a fresh one.
		[TestMethod]
		[DataRow("block line height")]
		[DataRow("tight line bounds")]
		[DataRow("character spacing, trailing ignored")]
		[DataRow("character spacing, trailing kept")]
		[DataRow("alignment includes trailing whitespace")]
		[DataRow("measurement includes trailing whitespace")]
		[DataRow("default tab stop")]
		[DataRow("max lines with a limiting height")]
		public async Task When_Layout_With_Options_Placed_At_Another_Width_Then_It_Equals_A_Layout_There(string option)
		{
			var owner = new TextBlock { Text = "owner" };
			await UITestHelper.Load(owner);
			try
			{
				var options = option switch
				{
					"block line height" => new NarrowerOptions(LineHeight: 34, Stacking: LineStackingStrategy.BlockLineHeight),
					"tight line bounds" => new NarrowerOptions(Bounds: TextLineBounds.Tight),
					"character spacing, trailing ignored" => new NarrowerOptions(CharacterSpacing: 120, IgnoreTrailingCharacterSpacing: true),
					"character spacing, trailing kept" => new NarrowerOptions(CharacterSpacing: 120),
					"alignment includes trailing whitespace" => new NarrowerOptions(AlignmentIncludesTrailingWhitespace: true),
					"measurement includes trailing whitespace" => new NarrowerOptions(IncludeTrailingWhitespaceInMeasurement: true),
					"default tab stop" => new NarrowerOptions(DefaultTabStop: 70),
					"max lines with a limiting height" => new NarrowerOptions(Height: 90),
					_ => throw new ArgumentException(option),
				};
				var maxLines = option == "max lines with a limiting height" ? 6 : 0;
				var text = option == "default tab stop" ? NarrowerText("tabs") : NarrowerText("trailing spaces") + " " + NarrowerText("latin");
				var placedCount = 0;
				foreach (var (flowDirection, alignment) in new[] { (FlowDirection.LeftToRight, (TextAlignment?)TextAlignment.Right), (FlowDirection.RightToLeft, TextAlignment.Center), (FlowDirection.LeftToRight, TextAlignment.Left) })
				{
					var laidOut = NarrowerLayout(text, 233, flowDirection, alignment, maxLines, options: options);
					foreach (var delta in new[] { 0.25, 1 / 2.75, 1.0, 3.0, 10.0, -1 / 2.75, -1.0, -3.0 })
					{
						var narrower = 233 - delta;
						if (PlaceAt(laidOut, new Size(narrower, options.Height)) is not { } placed)
						{
							continue;
						}

						placedCount++;
						AssertSameLayout(owner, NarrowerLayout(text, narrower, flowDirection, alignment, maxLines, options: options), placed, narrower, $"{option} {flowDirection} {alignment}, placed at {narrower}");
					}
				}

				Assert.IsTrue(placedCount > 0, "some other widths keep the lines");
			}
			finally
			{
				WindowHelper.WindowContent = null;
			}
		}

		// Wider, the first width at which some line takes the next word (the breaker's comparison then fits) must be laid out
		// again; any width below it keeps the lines.
		[TestMethod]
		[DataRow("latin", FlowDirection.LeftToRight, TextWrapping.Wrap)]
		[DataRow("hebrew", FlowDirection.RightToLeft, TextWrapping.Wrap)]
		[DataRow("overlong word", FlowDirection.LeftToRight, TextWrapping.Wrap)]
		[DataRow("trailing spaces", FlowDirection.LeftToRight, TextWrapping.Wrap)]
		[DataRow("tabs", FlowDirection.LeftToRight, TextWrapping.Wrap)]
		[DataRow("overlong word", FlowDirection.LeftToRight, TextWrapping.WrapWholeWords)]
		public async Task When_Placed_Wider_Then_It_Stops_At_The_First_Width_That_Breaks_Differently(string kind, FlowDirection flowDirection, TextWrapping wrapping)
		{
			var owner = new TextBlock { Text = "owner" };
			await UITestHelper.Load(owner);
			try
			{
				var text = NarrowerText(kind);
				const double width = 233;
				var laidOut = NarrowerLayout(text, width, flowDirection, TextAlignment.Right, wrapping: wrapping);
				int[] Ends(UnicodeText t) => Enumerable.Range(0, t.LineCount).Select(i => t.GetLineForTests(i).End).ToArray();
				var ends = Ends(laidOut);

				// The smallest width, to float precision, at which a layout breaks the lines differently.
				var same = width;
				var differs = width + 3000;
				Assert.IsFalse(ends.SequenceEqual(Ends(NarrowerLayout(text, differs, flowDirection, TextAlignment.Right, wrapping: wrapping))), "a much wider width breaks the lines differently");
				while ((float)differs > (float)same && MathF.BitDecrement((float)differs) > (float)same)
				{
					var middle = (same + differs) / 2;
					if (ends.SequenceEqual(Ends(NarrowerLayout(text, middle, flowDirection, TextAlignment.Right, wrapping: wrapping))))
					{
						same = middle;
					}
					else
					{
						differs = middle;
					}
				}

				var first = (double)(float)differs;
				var below = (double)MathF.BitDecrement((float)first);
				Assert.IsNull(PlaceAt(laidOut, new Size(first, double.PositiveInfinity)), $"{first}: a line takes more there");
				var placed = PlaceAt(laidOut, new Size(below, double.PositiveInfinity));
				Assert.IsNotNull(placed, $"{below}: every line breaks the same way just below it");
				AssertSameLayout(owner, NarrowerLayout(text, below, flowDirection, TextAlignment.Right, wrapping: wrapping), placed.Value, below, $"{kind} {wrapping} placed at {below}");
			}
			finally
			{
				WindowHelper.WindowContent = null;
			}
		}

		// The width of the widest line keeps it; a hair less breaks it, so the layout must not be placed there.
		[TestMethod]
		[DataRow("latin", FlowDirection.LeftToRight, TextWrapping.Wrap)]
		[DataRow("hebrew", FlowDirection.RightToLeft, TextWrapping.Wrap)]
		[DataRow("overlong word", FlowDirection.LeftToRight, TextWrapping.Wrap)]
		[DataRow("trailing spaces", FlowDirection.LeftToRight, TextWrapping.Wrap)]
		public async Task When_Placed_At_The_Widest_Line_Then_It_Fits_And_Narrower_Does_Not(string kind, FlowDirection flowDirection, TextWrapping wrapping)
		{
			var owner = new TextBlock { Text = "owner" };
			await UITestHelper.Load(owner);
			try
			{
				var text = NarrowerText(kind);
				var laidOut = NarrowerLayout(text, 233, flowDirection, TextAlignment.Right, wrapping: wrapping);
				var widest = Enumerable.Range(0, laidOut.LineCount).Max(i => laidOut.GetLineForTests(i).WidthWithoutTrailingSpaces);
				Assert.IsTrue(widest < 233, "the text wraps inside the width");

				var placed = PlaceAt(laidOut, new Size(widest, double.PositiveInfinity));
				Assert.IsNotNull(placed, "the widest line fits its own width");
				AssertSameLayout(owner, NarrowerLayout(text, widest, flowDirection, TextAlignment.Right, wrapping: wrapping), placed.Value, widest, $"{kind} at its widest line {widest}");

				var tooNarrow = widest - 0.01;
				Assert.IsNull(PlaceAt(laidOut, new Size(tooNarrow, double.PositiveInfinity)), "the widest line no longer fits");
				var relaid = NarrowerLayout(text, tooNarrow, flowDirection, TextAlignment.Right, wrapping: wrapping);
				Assert.IsFalse(
					Enumerable.Range(0, laidOut.LineCount).Select(i => laidOut.GetLineForTests(i).End)
						.SequenceEqual(Enumerable.Range(0, relaid.LineCount).Select(i => relaid.GetLineForTests(i).End)),
					"a layout there breaks the lines differently");
			}
			finally
			{
				WindowHelper.WindowContent = null;
			}
		}

		// What the lines depend on besides where they break: such a layout is laid out again at any other width.
		[TestMethod]
		public void When_Lines_Depend_On_The_Width_Otherwise_Then_They_Are_Not_Placed()
		{
			var text = NarrowerText("latin");
			var justified = NarrowerLayout(text, 233, FlowDirection.LeftToRight, TextAlignment.Justify);
			Assert.IsNull(PlaceAt(justified, new Size(232, double.PositiveInfinity)), "justified lines are stretched to the width");

			// Trimming fits an ellipsis to the width: a trimmed layout is placed only at widths where it would fall the same.
			var trimmed = NarrowerLayout(text, 233, FlowDirection.LeftToRight, TextAlignment.Left, maxLines: 2, trimming: TextTrimming.CharacterEllipsis);
			foreach (var width in new[] { 232.0, 230.0, 220.0, 240.0 })
			{
				if (PlaceAt(trimmed, new Size(width, double.PositiveInfinity)) is { } placedTrimmed)
				{
					var freshTrimmed = NarrowerLayout(text, width, FlowDirection.LeftToRight, TextAlignment.Left, maxLines: 2, trimming: TextTrimming.CharacterEllipsis);
					Assert.AreEqual(freshTrimmed.LineCount, placedTrimmed.LineCount, $"trimmed, placed at {width}: line count");
					for (var i = 0; i < freshTrimmed.LineCount; i++)
					{
						Given_UnicodeTextOptions.AssertLinesEqual(freshTrimmed.GetLineForTests(i), placedTrimmed.GetLineForTests(i), $"trimmed, placed at {width}, line {i}");
					}
				}
			}

			var limited = NarrowerLayout(text, 233, FlowDirection.LeftToRight, TextAlignment.Right, maxLines: 2);
			var placed = PlaceAt(limited, new Size(232, double.PositiveInfinity));
			Assert.IsNotNull(placed, "MaxLines without trimming drops whole lines, which break the same way");
			Assert.AreEqual(NarrowerLayout(text, 232, FlowDirection.LeftToRight, TextAlignment.Right, maxLines: 2).LineCount, placed.Value.LineCount);

			var unwrapped = NarrowerLayout(text, 233, FlowDirection.RightToLeft, TextAlignment.Center, wrapping: TextWrapping.NoWrap);
			Assert.IsNotNull(PlaceAt(unwrapped, new Size(150, double.PositiveInfinity)), "unwrapped lines don't depend on the width");
			Assert.IsNotNull(PlaceAt(unwrapped, new Size(400, double.PositiveInfinity)), "at any width");
		}

		// Measures its text at one width and arranges it a pixel narrower (or wider, with a negative Narrower), at the same
		// height, keeping what each pass left.
		private sealed class NarrowerArrangePanel : Panel
		{
			public double MeasureWidth { get; set; } = 233;

			public double Narrower { get; set; } = 1;

			public IParsedText? Measured { get; private set; }

			public IParsedText? Arranged { get; private set; }

			protected override Size MeasureOverride(Size availableSize)
			{
				var child = (TextBlock)Children[0];
				child.Measure(new Size(MeasureWidth, 5000));
				Measured = child.ParsedText;
				return new Size(MeasureWidth, child.DesiredSize.Height);
			}

			protected override Size ArrangeOverride(Size finalSize)
			{
				var child = (TextBlock)Children[0];
				child.Arrange(new Rect(0, 0, MeasureWidth - Narrower, 5000));
				Arranged = child.ParsedText;
				return finalSize;
			}
		}

		private static object Lines(IParsedText text)
			=> typeof(UnicodeText).GetField("_lines", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue((UnicodeText)text)!;

		[TestMethod]
		[DataRow("latin", FlowDirection.LeftToRight, TextAlignment.Left, 1)]
		[DataRow("latin", FlowDirection.LeftToRight, TextAlignment.Center, 1)]
		[DataRow("latin", FlowDirection.LeftToRight, TextAlignment.Right, 1)]
		[DataRow("hebrew", FlowDirection.RightToLeft, TextAlignment.Left, 1)]
		[DataRow("hebrew", FlowDirection.RightToLeft, TextAlignment.Center, 1)]
		[DataRow("hebrew", FlowDirection.RightToLeft, TextAlignment.Right, 1)]
		[DataRow("mixed", FlowDirection.RightToLeft, TextAlignment.DetectFromContent, 1)]
		[DataRow("trailing spaces", FlowDirection.LeftToRight, TextAlignment.Right, 1)]
		[DataRow("overlong word", FlowDirection.LeftToRight, TextAlignment.Center, 1)]
		[DataRow("latin", FlowDirection.LeftToRight, TextAlignment.Right, -1)]
		[DataRow("hebrew", FlowDirection.RightToLeft, TextAlignment.Center, -1)]
		[DataRow("trailing spaces", FlowDirection.LeftToRight, TextAlignment.Left, -1)]
		public async Task When_TextBlock_Arranged_At_Another_Width_Then_Its_Lines_Are_Placed(string kind, FlowDirection flowDirection, TextAlignment alignment, int narrower)
		{
			var text = NarrowerText(kind);
			var block = new TextBlock { Text = text, FontSize = 20, TextWrapping = TextWrapping.Wrap, FlowDirection = flowDirection, TextAlignment = alignment };
			var panel = new NarrowerArrangePanel { Narrower = narrower, Children = { block } };
			var fresh = new TextBlock { Text = text, FontSize = 20, TextWrapping = TextWrapping.Wrap, FlowDirection = flowDirection, TextAlignment = alignment, VerticalAlignment = VerticalAlignment.Top };
			var freshHost = new Grid { Children = { fresh } };
			try
			{
				WindowHelper.WindowContent = new StackPanel { Children = { panel, freshHost } };
				await WindowHelper.WaitForIdle();

				// A text measured within a pixel of the width wants that pixel back, and gets it: move the width until it doesn't.
				for (var attempt = 0; attempt < 20 && block.DesiredSize.Width > panel.MeasureWidth - panel.Narrower; attempt++)
				{
					panel.MeasureWidth += 0.5;
					panel.InvalidateMeasure();
					panel.UpdateLayout();
				}

				var arrangedWidth = panel.MeasureWidth - panel.Narrower;
				Assert.AreEqual(arrangedWidth, ((ITextLayoutReader)(UnicodeText)panel.Arranged!).AvailableSize.Width, 0.0001, "arranged at another width than measured");
				Assert.AreSame(Lines(panel.Measured!), Lines(panel.Arranged!), "the arrange placed the measured lines instead of laying the text out again");

				freshHost.Width = arrangedWidth;
				freshHost.UpdateLayout();
				AssertSameLayout(block, (UnicodeText)fresh.ParsedText, (UnicodeText)block.ParsedText, arrangedWidth, $"{kind} {flowDirection} {alignment}");
			}
			finally
			{
				WindowHelper.WindowContent = null;
			}
		}

		// Short lines, which leave the width some room: the text's desired width is then less than its available width,
		// which is what lets layout rounding arrange it narrower.
		private static string ShortLines(string words, int length, int lineLength)
		{
			var builder = new System.Text.StringBuilder();
			var column = 0;
			for (var i = 0; builder.Length < length; i++)
			{
				var c = words[i % words.Length];
				if (column >= lineLength && c == ' ')
				{
					builder.Append('\r');
					column = 0;
				}
				else
				{
					builder.Append(c);
					column++;
				}
			}

			return builder.ToString();
		}

		// At 2.75 the TextBox template's one-pixel margin is off the device-pixel grid, and layout rounding can arrange the
		// text a device pixel away from the width it measured it at. A keystroke must still lay out only the block it edits.
		// The right-to-left rows use Hebrew text, drawn with whatever fallback font the platform has: their widths, and so
		// the box width the search ends at (and whether the arrange is narrower or wider there), differ between platforms.
		[TestMethod]
		[RequiresScaling(2.75f)]
		[DataRow(FlowDirection.LeftToRight, TextAlignment.Left)]
		[DataRow(FlowDirection.LeftToRight, TextAlignment.Center)]
		[DataRow(FlowDirection.RightToLeft, TextAlignment.Left)]
		[DataRow(FlowDirection.RightToLeft, TextAlignment.Right)]
		public async Task When_TextBox_Arranged_At_Another_Width_Then_A_Keystroke_Lays_Out_One_Block(FlowDirection flowDirection, TextAlignment alignment)
		{
			using var blockLength = BlockLength(64);
			// Typing goes into the short first line, which never becomes the widest: the text keeps its desired width.
			var text = "a\r" + (flowDirection == FlowDirection.RightToLeft ? ShortLines(NarrowerHebrew, 3000, 25) : ShortLines(NarrowerLatin, 3000, 40));
			var box = await LoadMultiline(text, whole: false, width: 300, configure: b =>
			{
				b.FlowDirection = flowDirection;
				b.TextAlignment = alignment;
			});
			try
			{
				var block = box.TextBoxView!.DisplayBlock;
				var feed = (TextBoxBlockFeed)block.CustomTextLayout!;
				var stack = feed.Stack;

				// Narrow the box a device pixel at a time until the width the stack was last laid out or placed at is at least
				// half a device pixel away from the width the text was measured at. That last width is the arrange's, unless
				// every block was kept and the stack wasn't asked again: the keystroke below reads both widths for itself.
				var found = false;
				for (var step = 0; step < 300 && !found; step++)
				{
					box.UpdateLayout();
					found = Math.Abs(Microsoft.UI.Xaml.Controls.Primitives.LayoutInformation.GetAvailableSize(block).Width - stack.Table.Width) >= 0.5 / 2.75;
					if (!found)
					{
						box.Width -= 1 / 2.75;
					}
				}

				Assert.IsTrue(found, "a width at which the stack's width is a device pixel away from the width the text was measured at");
				box.Focus(FocusState.Programmatic);
				box.Select(1, 0);
				await WindowHelper.WaitForIdle();

				// Settle on the keystroke's pair of widths first: the text's first layout may have been at the narrower one.
				box.SafeRaiseEvent(UIElement.KeyDownEvent, new KeyRoutedEventArgs(box, VirtualKey.None, VirtualKeyModifiers.None, unicodeKey: 'k'));
				box.UpdateLayout();
				await WindowHelper.WaitForIdle();

				var before = stack.Table.Entries.Take(stack.Table.Count).Select(e => e.Block).ToList();
				var laidOut = 0;
				var widths = new List<double>();
				using (BlockStack.ObserveLayoutsForTesting((s, report) =>
				{
					if (ReferenceEquals(s, stack))
					{
						laidOut += report.BlocksLaidOut;
						widths.Add(s.Table.Width);
					}
				}))
				{
					box.SafeRaiseEvent(UIElement.KeyDownEvent, new KeyRoutedEventArgs(box, VirtualKey.None, VirtualKeyModifiers.None, unicodeKey: 'k'));
					box.UpdateLayout();
					await WindowHelper.WaitForIdle();
				}

				// The measure lays the stack out first, then the arrange.
				Assert.AreEqual(2, widths.Distinct().Count(), $"measured and arranged at two widths ({string.Join(", ", widths)})");
				Console.WriteLine($"{flowDirection} {alignment}: measured at {widths[0]}, arranged {(widths[^1] < widths[0] ? "narrower" : "wider")} at {widths[^1]}");
				Assert.AreEqual(1, laidOut, $"{laidOut} of {stack.Table.Count} blocks laid out for one keystroke");

				// Start-aligned left-to-right blocks draw the same at either width: the stack keeps them, with their squiggles
				// and drawing. Others move with the width, so each is placed anew.
				var kept = stack.Table.Entries.Take(stack.Table.Count).Count(e => before.Contains(e.Block));
				if (flowDirection == FlowDirection.LeftToRight && alignment == TextAlignment.Left)
				{
					Assert.AreEqual(stack.Table.Count - 1, kept, "every block but the edited one kept");
				}

				AssertBlocksAsLaidOutAtTheirWidth(box);
			}
			finally
			{
				WindowHelper.WindowContent = null;
			}
		}

		// A real resize of a stack, narrower or wider: the blocks whose lines break the same way at the new width are placed,
		// the others (a line no longer fits, or takes another word) laid out again, and the table's positions follow both.
		[TestMethod]
		[DataRow(TextAlignment.Left, 480, 455)]
		[DataRow(TextAlignment.Center, 480, 455)]
		[DataRow(TextAlignment.Left, 455, 480)]
		[DataRow(TextAlignment.Center, 455, 480)]
		public async Task When_TextBox_Resized_Then_Fitting_Blocks_Are_Placed_And_Others_Laid_Out(TextAlignment alignment, double from, double to)
		{
			using var blockLength = BlockLength(64);
			// Paragraphs of 120 to 240 characters, each a block of its own, wrapped to a few lines of different widths.
			var j = 0;
			var paragraphs = Enumerable.Range(0, 30).Select(k => Words(ref j, 120 + k * 37 % 120));
			var box = await LoadMultiline(string.Join("\r", paragraphs), whole: false, width: from, configure: b => b.TextAlignment = alignment);
			try
			{
				var stack = ((TextBoxBlockFeed)box.TextBoxView!.DisplayBlock.CustomTextLayout!).Stack;
				// Each layout of the stack at a new width, with how many blocks it laid out (a width change runs more than one).
				var layouts = new List<(double width, int laidOut)>();
				using (BlockStack.ObserveLayoutsForTesting((s, report) =>
				{
					if (ReferenceEquals(s, stack))
					{
						layouts.Add((s.Table.Width, report.BlocksLaidOut));
					}
				}))
				{
					box.Width = to;
					box.UpdateLayout();
					await WindowHelper.WaitForIdle();
				}

				var count = stack.Table.Count;
				Assert.IsTrue(
					layouts.Any(l => l.laidOut > 0 && l.laidOut < count),
					$"a layout that placed some blocks and laid out the others ({string.Join("; ", layouts.Select(l => $"{l.width}: {l.laidOut} of {count}"))})");
				AssertBlocksAsLaidOutAtTheirWidth(box);

				var table = stack.Table;
				var top = 0.0;
				for (var i = 0; i < table.Count; i++)
				{
					Assert.AreEqual(top, table.Entries[i].Top, 0.01, $"block {i}: top");
					top += table.Entries[i].Block!.Size.Height;
				}
			}
			finally
			{
				WindowHelper.WindowContent = null;
			}
		}

		private static readonly string[] _placedWords =
		{
			"a", "of", "the", "quick", "brown", "jumps", "wizards", "extraordinarily", "antidisestablishmentarianism",
			"שלום", "עולם", "מילים", "العربية", "المدينة", "123", "4.5", "co-operate", "well-known", "x\u00ADy\u00ADz\u00ADw",
			"zero\u200Bwidth\u200Bbreak", "日本語の文章です", "漢字", "WWWWWWWW", "iiiiiiiiii", "\t", "\tend", "x\ty", "😀👍", "e\u0301te\u0301",
		};

		private static string PlacedText(Random random)
		{
			var builder = new System.Text.StringBuilder();
			var count = random.Next(8, 60);
			for (var i = 0; i < count; i++)
			{
				builder.Append(_placedWords[random.Next(_placedWords.Length)]);
				builder.Append(random.Next(12) switch
				{
					0 => "",
					1 => "  ",
					2 => "     ",
					3 => "\r",
					4 => " - ",
					_ => " ",
				});
			}

			return builder.ToString();
		}

		// Random texts (hyphens, soft hyphens, zero-width spaces, CJK, emoji, tabs, runs of spaces, hard breaks, overlong
		// words, Hebrew and Arabic) under random layout inputs, placed at widths around their own and at both bounds with
		// their float neighbours, then placed again from the placed copy. Every placement must equal a fresh layout there.
		// Each comparison is with a fresh layout in the same fonts, so the platform's fallback fonts change which widths are
		// placed, not whether a placement is right.
		[TestMethod]
		[DataRow(1)]
		[DataRow(2)]
		[DataRow(3)]
		public void When_Random_Text_Placed_At_Other_Widths_Then_It_Equals_A_Layout_There(int seed)
		{
			var random = new Random(seed * 7919);
			var (compared, placed, chained) = (0, 0, 0);
			for (var sample = 0; sample < 12; sample++)
			{
				var text = PlacedText(random);
				var flow = random.Next(2) == 0 ? FlowDirection.LeftToRight : FlowDirection.RightToLeft;
				TextAlignment? alignment = random.Next(4) switch { 0 => null, 1 => TextAlignment.Left, 2 => TextAlignment.Center, _ => TextAlignment.Right };
				var wrapping = random.Next(4) == 0 ? TextWrapping.WrapWholeWords : TextWrapping.Wrap;
				var options = random.Next(3) switch
				{
					0 => new NarrowerOptions(CharacterSpacing: 80, IgnoreTrailingCharacterSpacing: random.Next(2) == 0),
					1 => new NarrowerOptions(IncludeTrailingWhitespaceInMeasurement: true, AlignmentIncludesTrailingWhitespace: random.Next(2) == 0),
					_ => new NarrowerOptions(),
				};
				var width = 40 + random.NextDouble() * 260;
				var laidOut = NarrowerLayout(text, width, flow, alignment, wrapping: wrapping, options: options);
				int[] Ends(UnicodeText t) => Enumerable.Range(0, t.LineCount).Select(i => t.GetLineForTests(i).End).ToArray();
				var ends = Ends(laidOut);
				var (low, high) = laidOut.ReusableWidths;

				var widths = new List<double>();
				for (var w = width - 40; w <= width + 80; w += 0.37 + random.NextDouble())
				{
					widths.Add(w);
				}

				foreach (var bound in new[] { low, high }.Where(float.IsFinite))
				{
					widths.AddRange(new double[] { bound, MathF.BitDecrement(bound), MathF.BitIncrement(bound), MathF.BitDecrement(MathF.BitDecrement(bound)) });
				}

				foreach (var w in widths.Where(w => w > 1))
				{
					compared++;
					if (PlaceAt(laidOut, new Size(w, double.PositiveInfinity)) is not { } at)
					{
						continue;
					}

					placed++;
					var context = $"seed {seed} sample {sample} {flow} {alignment} {wrapping} {options} W={width:R} W'={w:R} [{low:R}, {high:R}) \"{text.Replace("\r", "\\r").Replace("\t", "\\t")}\"";
					var fresh = NarrowerLayout(text, w, flow, alignment, wrapping: wrapping, options: options);
					CollectionAssert.AreEqual(Ends(fresh), ends, $"{context}: placed, but a layout there breaks differently");
					AssertSamePlacement(fresh, at, context);

					// Placed again from the placed copy, which keeps the first layout's bounds.
					var w2 = width + (random.NextDouble() - 0.5) * 30;
					if (w2 > 1 && PlaceAt(at, new Size(w2, double.PositiveInfinity)) is { } again)
					{
						chained++;
						AssertSamePlacement(NarrowerLayout(text, w2, flow, alignment, wrapping: wrapping, options: options), again, $"{context}, then at {w2:R}");
					}
					else if (w2 > 1)
					{
						Assert.IsNull(PlaceAt(laidOut, new Size(w2, double.PositiveInfinity)), $"{context}, then at {w2:R}: the layout places there, its placed copy doesn't");
					}
				}
			}

			Console.WriteLine($"seed {seed}: {compared} widths, {placed} placed, {chained} placed again from a placed copy");
			Assert.IsTrue(placed > 0, "some widths are placed");

			static void AssertSamePlacement(UnicodeText expected, UnicodeText actual, string context)
			{
				Assert.AreEqual(expected.LineCount, actual.LineCount, $"{context}: line count");
				for (var i = 0; i < expected.LineCount; i++)
				{
					Given_UnicodeTextOptions.AssertLinesEqual(expected.GetLineForTests(i), actual.GetLineForTests(i), $"{context}, line {i}");
				}

				IParsedText e = expected;
				IParsedText a = actual;
				var length = expected.LineCount == 0 ? 0 : expected.GetLineForTests(expected.LineCount - 1).End;
				for (var index = 0; index <= length; index += 3)
				{
					var er = e.GetRectForIndex(index);
					var ar = a.GetRectForIndex(index);
					Assert.IsTrue(Math.Abs(er.X - ar.X) < 0.001 && Math.Abs(er.Y - ar.Y) < 0.001 && Math.Abs(er.Width - ar.Width) < 0.001, $"{context}: caret at {index}: {er} against {ar}");
				}
			}
		}
	}
}
