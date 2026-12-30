using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Combinatorial.MSTest;
using Microsoft.UI;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Documents;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Animation;
using Uno.UI.RuntimeTests.Helpers;
using Windows.UI;
using static Private.Infrastructure.TestServices;
using static Uno.UI.RuntimeTests.Helpers.TextInkHelper;

namespace Uno.UI.RuntimeTests.Tests.Windows_UI_Xaml_Controls;

// Visual order of bidi text, read from the colour of each run's ink. The expected orders are WinUI's.
[TestClass]
[RunsOnUIThread]
[PlatformSensitive]
public class Given_TextBlock_Bidi
{
	private const string LRE = "\u202A";
	private const string RLE = "\u202B";
	private const string PDF = "\u202C";
	private const string RLO = "\u202E";
	private const string RLM = "\u200F";
	private const string LRI = "\u2066";
	private const string RLI = "\u2067";
	private const string FSI = "\u2068";

	private static Run R(string text, Color color, FlowDirection? flowDirection = null)
	{
		var run = new Run { Text = text, Foreground = new SolidColorBrush(color) };
		if (flowDirection is { } direction)
		{
			run.FlowDirection = direction;
		}
		return run;
	}

	private static TextBlock CreateTextBlock(FlowDirection flowDirection, params Inline[] inlines)
	{
		var textBlock = new TextBlock { FontSize = 24, FlowDirection = flowDirection };
		foreach (var inline in inlines)
		{
			textBlock.Inlines.Add(inline);
		}
		return textBlock;
	}

	[TestMethod]
	[GitHubWorkItem("https://github.com/unoplatform/uno/issues/25291")]
	public async Task When_Rtl_TextBlock_Latin_Keeps_Period_At_End()
	{
		var sut = CreateTextBlock(FlowDirection.RightToLeft, R("Hello world", Colors.Blue), R(".", Colors.Red));
		sut.Width = 300;

		try
		{
			var (_, bitmap) = await Show(sut);
			var text = InkX(bitmap, Colors.Blue);
			var period = InkX(bitmap, Colors.Red);

			// "Hello world." is left-to-right text, so the period stays at its end, as on WinUI.
			Assert.IsTrue(period.Min > text.Max, $"The period ({period}) should be drawn right of \"Hello world\" ({text}).");
		}
		finally
		{
			WindowHelper.WindowContent = null;
		}
	}

	[TestMethod]
	public async Task When_Run_FlowDirection_Set_To_Control_Direction_Marks_It()
	{
		// The run's FlowDirection is the control's, but set: WinUI puts an RLM at each end of it, so the paragraph is
		// right-to-left and the period moves to the left of "Hello world".
		var sut = CreateTextBlock(FlowDirection.RightToLeft, R("Hello world", Colors.Blue, FlowDirection.RightToLeft), R(".", Colors.Red));
		sut.Width = 300;

		try
		{
			var (_, bitmap) = await Show(sut);
			var text = InkX(bitmap, Colors.Blue);
			var period = InkX(bitmap, Colors.Red);

			Assert.IsTrue(period.Max < text.Min, $"The period ({period}) should be drawn left of \"Hello world\" ({text}).");
		}
		finally
		{
			WindowHelper.WindowContent = null;
		}
	}

	[TestMethod]
	public async Task When_Run_FlowDirection_Is_Animated_To_Control_Direction_Marks_It()
	{
		// An animated FlowDirection is no local value, but WinUI marks the run's direction for it all the same.
		var run = R("Hello world", Colors.Blue);
		var period = R("..", Colors.Red);
		var sut = CreateTextBlock(FlowDirection.RightToLeft, run, period);
		sut.Width = 300;
		var animation = new ObjectAnimationUsingKeyFrames();
		animation.KeyFrames.Add(new DiscreteObjectKeyFrame { KeyTime = KeyTime.FromTimeSpan(TimeSpan.Zero), Value = FlowDirection.RightToLeft });
		Storyboard.SetTarget(animation, run);
		Storyboard.SetTargetProperty(animation, nameof(Run.FlowDirection));
		var storyboard = new Storyboard();
		storyboard.Children.Add(animation);

		try
		{
			var (host, bitmap) = await Show(sut);
			var (text, dots) = (InkX(bitmap, Colors.Blue), InkX(bitmap, Colors.Red));
			Assert.IsTrue(dots.Min > text.Max, $"Precondition: the period ({dots}) is drawn right of \"Hello world\" ({text}).");

			var filling = false;
			storyboard.Completed += (_, _) => filling = true;
			storyboard.Begin();
			await WindowHelper.WaitFor(() => filling);
			Assert.AreEqual(DependencyProperty.UnsetValue, run.ReadLocalValue(Run.FlowDirectionProperty));

			// The run's value doesn't change, so another change has to lay the text out again.
			period.Text = ".";
			await WindowHelper.WaitForIdle();
			bitmap = await Capture(host);
			(text, dots) = (InkX(bitmap, Colors.Blue), InkX(bitmap, Colors.Red));

			Assert.IsTrue(dots.Max < text.Min, $"The period ({dots}) should be drawn left of \"Hello world\" ({text}).");
		}
		finally
		{
			storyboard.Stop();
			WindowHelper.WindowContent = null;
		}
	}

	public enum SplitCrLf
	{
		MarkedRunEndsWithCr,
		MarkedRunStartsWithLf,
		MarkedRunsOnBothSides,
		MarkedRunIsTheCr,
		MarkedRunIsTheLf,
		LineBreakAfterMarkedRun,
		EmptyMarkedRunBetween,
		MarkedRunInHyperlinkStartsWithLf,
		MarkedAndDifferingRuns,
		DifferingRunEndsWithCr,
		DifferingRunStartsWithLf,
	}

	[TestMethod]
	[CombinatorialData]
	public async Task When_Runs_Split_CrLf(SplitCrLf split, FlowDirection controlDirection)
	{
		// A mark or an embedding character of a run must not come between a CR and an LF that two inlines split: ICU would
		// end two paragraphs there, and measuring the line that holds both threw.
		var differing = controlDirection is FlowDirection.LeftToRight ? FlowDirection.RightToLeft : FlowDirection.LeftToRight;
		Run Blue(string end, FlowDirection? direction = null) => R("\u00E9......" + end, Colors.Blue, direction);
		Run Red(string start, FlowDirection? direction = null) => R(start + "x......", Colors.Red, direction);
		Hyperlink Link(Run run)
		{
			var link = new Hyperlink();
			link.Inlines.Add(run);
			return link;
		}

		Inline[] inlines = split switch
		{
			SplitCrLf.MarkedRunEndsWithCr => [Blue("\r", controlDirection), Red("\n")],
			SplitCrLf.MarkedRunStartsWithLf => [Blue("\r"), Red("\n", controlDirection)],
			SplitCrLf.MarkedRunsOnBothSides => [Blue("\r", controlDirection), Red("\n", controlDirection)],
			SplitCrLf.MarkedRunIsTheCr => [Blue(""), R("\r", Colors.Green, controlDirection), Red("\n")],
			SplitCrLf.MarkedRunIsTheLf => [Blue("\r"), R("\n", Colors.Green, controlDirection), Red("")],
			SplitCrLf.LineBreakAfterMarkedRun => [Blue("\r", controlDirection), new LineBreak(), Red("")],
			SplitCrLf.EmptyMarkedRunBetween => [Blue("\r"), R("", Colors.Green, controlDirection), Red("\n")],
			SplitCrLf.MarkedRunInHyperlinkStartsWithLf => [Blue("\r"), Link(Red("\n", controlDirection))],
			SplitCrLf.MarkedAndDifferingRuns => [Blue("\r", controlDirection), Red("\n", differing)],
			SplitCrLf.DifferingRunEndsWithCr => [Blue("\r", differing), Red("\n")],
			SplitCrLf.DifferingRunStartsWithLf => [Blue("\r"), Red("\n", differing)],
			_ => throw new ArgumentOutOfRangeException(nameof(split)),
		};
		var sut = CreateTextBlock(controlDirection, inlines);
		sut.Width = 300;

		try
		{
			sut.Measure(new Windows.Foundation.Size(300, 400));
			var (_, bitmap) = await Show(sut, height: 160);
			var first = InkY(bitmap, Colors.Blue);
			var second = InkY(bitmap, Colors.Red);

			Assert.IsTrue(first.Bottom >= 0 && second.Top > first.Bottom, $"The second text ({second}) should be drawn below the first ({first}).");

			// The first run's own mark or embedding still applies to it: the dots move to its left where it makes the
			// text right-to-left.
			var ink = Letters(bitmap, Colors.Blue);
			var dotsOnTheRight = split switch
			{
				SplitCrLf.MarkedRunEndsWithCr or SplitCrLf.MarkedRunsOnBothSides or SplitCrLf.LineBreakAfterMarkedRun or SplitCrLf.MarkedAndDifferingRuns
					=> controlDirection is FlowDirection.LeftToRight,
				SplitCrLf.DifferingRunEndsWithCr => differing is FlowDirection.LeftToRight,
				_ => true,
			};
			Assert.AreEqual(dotsOnTheRight, DotsOnTheRight(ink), $"Whether the dots are right of the first letter: ink {ink.Ink}, letters {ink.Letters}.");
		}
		finally
		{
			WindowHelper.WindowContent = null;
		}
	}

	[TestMethod]
	[GitHubWorkItem("https://github.com/unoplatform/uno/issues/26722")]
	[DataRow("RLO")]
	[DataRow("RLO with a differing run")]
	[DataRow("RLE with a trailing neutral")]
	[DataRow("User RLE straddling a differing run")]
	[DataRow("Nesting at the deepest level")]
	public async Task When_Bidi_Controls_In_Text(string row)
	{
		var sut = row switch
		{
			// RLO reverses "abcd" whatever its letters are, so "cd" is drawn left of "ab".
			"RLO" => CreateTextBlock(
				FlowDirection.LeftToRight,
				R("1", Colors.Black), R(RLO + "ab", Colors.Blue), R("cd" + PDF, Colors.Red)),
			"RLO with a differing run" => CreateTextBlock(
				FlowDirection.LeftToRight,
				R("1", Colors.Black), R(RLO + "ab", Colors.Blue), R("cd" + PDF, Colors.Red), R(" xy", Colors.Green, FlowDirection.RightToLeft)),
			// The trailing "!!" takes the direction of the right-to-left embedding, so it moves left of "ab".
			"RLE with a trailing neutral" => CreateTextBlock(
				FlowDirection.LeftToRight,
				R("x " + RLE, Colors.Black), R("ab", Colors.Blue), R("!!" + PDF, Colors.Red), R(" y", Colors.Black)),
			// The user's RLE opens before the run; the user's PDF inside the run closes the run's own embedding
			// first, so "ef" is drawn left of "ab" and "cd" right of it.
			"User RLE straddling a differing run" => CreateTextBlock(
				FlowDirection.LeftToRight,
				R("x ", Colors.Black), R(RLE + "ab", Colors.Red), R("cd" + PDF + " ef", Colors.Blue, FlowDirection.RightToLeft), R(" gh", Colors.Green)),
			// 125 nested embeddings put "ab" at level 126, one above the deepest explicit level.
			"Nesting at the deepest level" => CreateTextBlock(
				FlowDirection.LeftToRight,
				R(string.Concat(Enumerable.Range(0, 125).Select(i => i % 2 == 0 ? RLE : LRE)) + "ab", Colors.Blue),
				R("!!" + string.Concat(Enumerable.Repeat(PDF, 125)), Colors.Red),
				R(" xy", Colors.Green, FlowDirection.RightToLeft)),
			_ => throw new ArgumentOutOfRangeException(nameof(row)),
		};

		try
		{
			var (_, bitmap) = await Show(sut);
			var blue = InkX(bitmap, Colors.Blue);
			var red = InkX(bitmap, Colors.Red);

			if (row == "User RLE straddling a differing run")
			{
				Assert.IsTrue(blue.Min < red.Min && blue.Max > red.Max, $"The run ({blue}) should be drawn on both sides of \"ab\" ({red}).");
			}
			else
			{
				Assert.IsTrue(red.Max < blue.Min, $"The red text ({red}) should be drawn left of the blue text ({blue}).");
			}
		}
		finally
		{
			WindowHelper.WindowContent = null;
		}
	}

	[TestMethod]
	[GitHubWorkItem("https://github.com/unoplatform/uno/issues/26722")]
	[DataRow("RLE")]
	[DataRow("RLO")]
	[DataRow("LRI")]
	[DataRow("RLI")]
	[DataRow("FSI")]
	public async Task When_Differing_Run_Leaves_Control_Open(string opener)
	{
		var control = opener switch
		{
			"RLE" => RLE,
			"RLO" => RLO,
			"LRI" => LRI,
			"RLI" => RLI,
			"FSI" => FSI,
			_ => throw new ArgumentOutOfRangeException(nameof(opener)),
		};
		var sut = CreateTextBlock(
			FlowDirection.LeftToRight,
			R("ab ", Colors.Black), R(control + "cd", Colors.Blue, FlowDirection.RightToLeft), R(" ef", Colors.Red), R(" gh", Colors.Green));

		try
		{
			var (_, bitmap) = await Show(sut);
			var black = InkX(bitmap, Colors.Black);
			var blue = InkX(bitmap, Colors.Blue);
			var red = InkX(bitmap, Colors.Red);
			var green = InkX(bitmap, Colors.Green);
			var description = $"black {black}, blue {blue}, red {red}, green {green}";

			// Measured on WinUI. The run's own end closes the embedding the text left open instead of the run's, so
			// after an RLE or RLO the run's right-to-left embedding goes on to the end of the paragraph and " ef gh"
			// is drawn before "cd". After an isolate the text after the run keeps its order.
			if (opener is "RLE" or "RLO")
			{
				Assert.IsTrue(black.Max < red.Min && red.Max < green.Min && green.Max < blue.Min, $"Expected \"ab ef gh cd\": {description}.");
			}
			else
			{
				Assert.IsTrue(black.Max < blue.Min && blue.Max < red.Min && red.Max < green.Min, $"Expected \"ab cd ef gh\": {description}.");
			}
		}
		finally
		{
			WindowHelper.WindowContent = null;
		}
	}

	[TestMethod]
	[DataRow(FlowDirection.LeftToRight)]
	[DataRow(FlowDirection.RightToLeft)]
	public async Task When_Differing_Run_In_Paragraph_Of_Its_Own_Direction(FlowDirection controlDirection)
	{
		// The run is embedded although its paragraph already has its direction, as on WinUI: in a left-to-right control,
		// a paragraph that starts with a right-to-left mark draws "gh def abc". The mirror case reads naturally.
		var sut = controlDirection is FlowDirection.LeftToRight
			? CreateTextBlock(controlDirection, R(RLM + "abc ", Colors.Red), R("def", Colors.Blue, FlowDirection.RightToLeft), R(" gh", Colors.Green))
			: CreateTextBlock(controlDirection, R("abc ", Colors.Red), R("def", Colors.Blue, FlowDirection.LeftToRight), R(" gh", Colors.Green));

		try
		{
			var (_, bitmap) = await Show(sut);
			var red = InkX(bitmap, Colors.Red);
			var blue = InkX(bitmap, Colors.Blue);
			var green = InkX(bitmap, Colors.Green);
			var description = $"red {red}, blue {blue}, green {green}";

			if (controlDirection is FlowDirection.LeftToRight)
			{
				Assert.IsTrue(green.Max < blue.Min && blue.Max < red.Min, $"Expected \"gh def abc\": {description}.");
			}
			else
			{
				Assert.IsTrue(red.Max < blue.Min && blue.Max < green.Min, $"Expected \"abc def gh\": {description}.");
			}
		}
		finally
		{
			WindowHelper.WindowContent = null;
		}
	}

	[TestMethod]
	[DataRow(FlowDirection.LeftToRight, false)]
	[DataRow(FlowDirection.RightToLeft, false)]
	[DataRow(FlowDirection.LeftToRight, true)]
	[DataRow(FlowDirection.RightToLeft, true)]
	public Task When_Differing_Run_Wraps(FlowDirection controlDirection, bool trimmed)
		=> AssertDifferingRunWraps(controlDirection, trimmed, "");

	[TestMethod]
	[DataRow(FlowDirection.LeftToRight, false)]
	[DataRow(FlowDirection.RightToLeft, false)]
	[DataRow(FlowDirection.LeftToRight, true)]
	[DataRow(FlowDirection.RightToLeft, true)]
	public Task When_Differing_Run_With_Information_Separators_Wraps(FlowDirection controlDirection, bool trimmed)
		// Every number but the first ends with separators, which split the runs' embeddings (measured on WinUI).
		=> AssertDifferingRunWraps(controlDirection, trimmed, "\u001C\u001D\u001E");

	private static async Task AssertDifferingRunWraps(FlowDirection controlDirection, bool trimmed, string separators)
	{
		// One number per colour, each its own run in the direction opposite to the control's, so that lines break (or the
		// line is trimmed) inside the embedding. Numbers, unlike Latin words, read right to left in a right-to-left
		// embedding. A right-to-left mark starts the right-to-left control's paragraph.
		var colors = new[] { Colors.Red, Colors.Blue, Colors.Green, Colors.Magenta, Colors.Orange, Colors.Purple };
		var runDirection = controlDirection is FlowDirection.LeftToRight ? FlowDirection.RightToLeft : FlowDirection.LeftToRight;
		var sut = CreateTextBlock(controlDirection, R(controlDirection is FlowDirection.LeftToRight ? "x " : RLM + "x ", Colors.Black));
		foreach (var (color, index) in colors.Select((color, index) => (color, index)))
		{
			sut.Inlines.Add(R(new string((char)('1' + index), 2) + separators[..Math.Min(index, separators.Length)] + " ", color, runDirection));
		}
		sut.Width = trimmed ? 150 : 110;
		sut.TextWrapping = trimmed ? TextWrapping.NoWrap : TextWrapping.Wrap;
		sut.TextTrimming = trimmed ? TextTrimming.CharacterEllipsis : TextTrimming.None;

		try
		{
			var (_, bitmap) = await Show(sut, height: 240);
			var words = colors
				.Select((color, index) => (index, x: InkX(bitmap, color), y: InkY(bitmap, color)))
				.Where(word => !word.x.IsEmpty)
				.ToArray();
			if (trimmed)
			{
				// The ellipsis takes the colour of the last word drawn.
				words = words[..^1];
			}
			// Digits have no descenders, so the bottom of their ink is their line's baseline.
			var lines = words
				.OrderBy(word => word.y.Bottom)
				.Aggregate(new List<List<(int index, InkSpan x, (int Top, int Bottom) y)>>(), (lines, word) =>
				{
					if (lines.Count == 0 || word.y.Bottom - lines[^1][0].y.Bottom > 8)
					{
						lines.Add([]);
					}
					lines[^1].Add(word);
					return lines;
				})
				.Select(line => line.OrderBy(word => word.index).ToArray())
				.ToArray();
			var description = string.Join("; ", words.Select(word => $"word {word.index}: x {word.x}, bottom {word.y.Bottom}"));

			Assert.IsTrue(trimmed ? lines.Length == 1 : lines.Length >= 2, $"Expected {(trimmed ? "one line" : "several lines")}: {description}.");
			Assert.IsTrue(lines.Any(line => line.Length >= 2), $"Expected a line holding several words: {description}.");
			foreach (var line in lines)
			{
				for (var i = 1; i < line.Length; i++)
				{
					// Within a line, the embedded numbers read in the run's direction, and those after a separator in the
					// paragraph's (the control's, here).
					var direction = separators.Length > 0 && line[i - 1].index > 0 ? controlDirection : runDirection;
					var inOrder = direction is FlowDirection.RightToLeft
						? line[i].x.Max < line[i - 1].x.Min
						: line[i - 1].x.Max < line[i].x.Min;
					Assert.IsTrue(inOrder, $"Words {line[i - 1].index} and {line[i].index} are out of order: {description}.");
				}
			}
		}
		finally
		{
			WindowHelper.WindowContent = null;
		}
	}

	[TestMethod]
	// WinUI keeps these spaces in the run's right-to-left embedding, between "ab" and the run (a 36 px gap here).
	// Uno resets spaces at the end of a line to the paragraph's level, as UAX #9 L1 says, and always has.
	[PlatformCondition(ConditionMode.Exclude, RuntimeTestPlatforms.WinAppSDK)]
	public async Task When_Differing_Run_Ends_With_Spaces()
	{
		var sut = CreateTextBlock(FlowDirection.LeftToRight, R("ab", Colors.Black), R("cd!!     ", Colors.Blue, FlowDirection.RightToLeft));

		try
		{
			var (_, bitmap) = await Show(sut);
			var text = InkX(bitmap, Colors.Black);
			var run = InkX(bitmap, Colors.Blue);

			Assert.IsTrue(run.Min - text.Max < 12, $"The right-to-left run ({run}) should follow \"ab\" ({text}), its trailing spaces at the end of the line.");
		}
		finally
		{
			WindowHelper.WindowContent = null;
		}
	}

	[TestMethod]
	public async Task When_Differing_Run_Spans_Paragraph_Separator()
	{
		// The run's left-to-right embedding covers its second paragraph too: the dots stay right of "cd" although
		// the paragraph starts with a right-to-left mark.
		var sut = CreateTextBlock(FlowDirection.RightToLeft, R("\n" + RLM + "cd......", Colors.Red, FlowDirection.LeftToRight));
		sut.Width = 300;

		try
		{
			var (_, bitmap) = await Show(sut);
			var ink = Letters(bitmap, Colors.Red);

			Assert.IsTrue(DotsOnTheRight(ink), $"The dots should be right of \"cd\": ink {ink.Ink}, letters {ink.Letters}.");
		}
		finally
		{
			WindowHelper.WindowContent = null;
		}
	}

	[TestMethod]
	[DataRow(FlowDirection.RightToLeft)]
	[DataRow(FlowDirection.LeftToRight)]
	public async Task When_Run_FlowDirection_Differs_From_Control(FlowDirection controlDirection)
	{
		var runDirection = controlDirection is FlowDirection.RightToLeft ? FlowDirection.LeftToRight : FlowDirection.RightToLeft;
		var sut = controlDirection is FlowDirection.RightToLeft
			? CreateTextBlock(controlDirection, R("abc ", Colors.Red), R("def", Colors.Blue, runDirection), R(" jkl", Colors.Green), R(".", Colors.Magenta))
			: CreateTextBlock(controlDirection, R("abc ", Colors.Red), R("def", Colors.Blue, runDirection), R("!!", Colors.Magenta, runDirection), R(" jkl", Colors.Green));

		try
		{
			var (_, bitmap) = await Show(sut);
			var red = InkX(bitmap, Colors.Red);
			var blue = InkX(bitmap, Colors.Blue);
			var green = InkX(bitmap, Colors.Green);
			var magenta = InkX(bitmap, Colors.Magenta);
			var description = $"red {red}, blue {blue}, green {green}, magenta {magenta}";

			if (controlDirection is FlowDirection.RightToLeft)
			{
				// Left-to-right text with an explicitly left-to-right run reads naturally, period last.
				Assert.IsTrue(red.Max < blue.Min && blue.Max < green.Min && green.Max < magenta.Min, $"Expected \"abc def jkl.\": {description}.");
			}
			else
			{
				// The right-to-left run is embedded: its trailing "!!" moves to its left.
				Assert.IsTrue(red.Max < magenta.Min && magenta.Max < blue.Min && blue.Max < green.Min, $"Expected \"abc !!def jkl\": {description}.");
			}
		}
		finally
		{
			WindowHelper.WindowContent = null;
		}
	}

	// U+001C-U+001E are paragraph separators to the bidi algorithm (class B), but no line ends at them. As on WinUI, the
	// text around one stays on one line and in one bidi paragraph, and the character itself draws nothing.
	[TestMethod]
	[DataRow(0x1C, FlowDirection.LeftToRight)]
	[DataRow(0x1C, FlowDirection.RightToLeft)]
	[DataRow(0x1D, FlowDirection.LeftToRight)]
	[DataRow(0x1D, FlowDirection.RightToLeft)]
	[DataRow(0x1E, FlowDirection.LeftToRight)]
	[DataRow(0x1E, FlowDirection.RightToLeft)]
	public async Task When_Information_Separator_Between_Latin_Words(int separator, FlowDirection flowDirection)
	{
		// The "é" keeps the left-to-right layout off the ASCII shortcut, so it goes through ICU too.
		var sut = CreateTextBlock(flowDirection, R("abc", Colors.Red), R(((char)separator).ToString(), Colors.Green), R("déf", Colors.Blue));

		try
		{
			var (_, bitmap) = await Show(sut);
			var red = InkX(bitmap, Colors.Red);
			var blue = InkX(bitmap, Colors.Blue);
			var description = $"red {red}, blue {blue}";

			Assert.IsTrue(red.Max < blue.Min, $"Expected \"abc déf\": {description}.");
			AssertOneLine(bitmap, Colors.Red, Colors.Blue);
			Assert.IsTrue(InkX(bitmap, Colors.Green).IsEmpty, "The separator should draw nothing.");
		}
		finally
		{
			WindowHelper.WindowContent = null;
		}
	}

	[TestMethod]
	[DataRow(0x1C, FlowDirection.LeftToRight)]
	[DataRow(0x1C, FlowDirection.RightToLeft)]
	[DataRow(0x1D, FlowDirection.LeftToRight)]
	[DataRow(0x1D, FlowDirection.RightToLeft)]
	[DataRow(0x1E, FlowDirection.LeftToRight)]
	[DataRow(0x1E, FlowDirection.RightToLeft)]
	[PlatformCondition(ConditionMode.Include, RuntimeTestPlatforms.Win32 | RuntimeTestPlatforms.WinAppSDK)] // Needs a Hebrew font.
	public async Task When_Information_Separator_Between_Hebrew_Words(int separator, FlowDirection flowDirection)
	{
		var sut = CreateTextBlock(flowDirection, R("אבג", Colors.Red), R(((char)separator).ToString(), Colors.Green), R("דהו", Colors.Blue));

		try
		{
			var (_, bitmap) = await Show(sut);
			var red = InkX(bitmap, Colors.Red);
			var blue = InkX(bitmap, Colors.Blue);

			Assert.IsTrue(blue.Max < red.Min, $"The second word ({blue}) should be drawn left of the first ({red}).");
			AssertOneLine(bitmap, Colors.Red, Colors.Blue);
			Assert.IsTrue(InkX(bitmap, Colors.Green).IsEmpty, "The separator should draw nothing.");
		}
		finally
		{
			WindowHelper.WindowContent = null;
		}
	}

	[TestMethod]
	[DataRow(0x1C, FlowDirection.LeftToRight)]
	[DataRow(0x1E, FlowDirection.LeftToRight)]
	[DataRow(0x1E, FlowDirection.RightToLeft)]
	[PlatformCondition(ConditionMode.Include, RuntimeTestPlatforms.Win32 | RuntimeTestPlatforms.WinAppSDK)] // Needs a Hebrew font.
	public async Task When_Information_Separator_Before_Hebrew(int separator, FlowDirection flowDirection)
	{
		// One paragraph, whose first strong character is Latin, so "def" stays right of the Hebrew word. Had the separator
		// started a right-to-left paragraph, "def" would be drawn left of it.
		var sut = CreateTextBlock(flowDirection, R("abc", Colors.Red), R(((char)separator).ToString(), Colors.Green), R("אבג ", Colors.Blue), R("def", Colors.Magenta));

		try
		{
			var (_, bitmap) = await Show(sut);
			var red = InkX(bitmap, Colors.Red);
			var blue = InkX(bitmap, Colors.Blue);
			var magenta = InkX(bitmap, Colors.Magenta);
			var description = $"red {red}, blue {blue}, magenta {magenta}";

			Assert.IsTrue(red.Max < blue.Min && blue.Max < magenta.Min, $"Expected \"abc גבא def\": {description}.");
			AssertOneLine(bitmap, Colors.Red, Colors.Magenta);
		}
		finally
		{
			WindowHelper.WindowContent = null;
		}
	}

	[TestMethod]
	[DataRow(0x1C, FlowDirection.LeftToRight)]
	[DataRow(0x1D, FlowDirection.LeftToRight)]
	[DataRow(0x1E, FlowDirection.LeftToRight)]
	[DataRow(0x1C, FlowDirection.RightToLeft)]
	[DataRow(0x1D, FlowDirection.RightToLeft)]
	[DataRow(0x1E, FlowDirection.RightToLeft)]
	public async Task When_Information_Separator_In_Differing_Run(int separator, FlowDirection controlDirection)
	{
		// Measured on WinUI: the separator takes the paragraph's level, as a paragraph separator would, so the run's
		// embedding is split there and "!!" no longer moves left of "ab" in a right-to-left run. The paragraph goes on: its
		// first strong character, in "xy", sets the direction of all of it.
		var runDirection = controlDirection is FlowDirection.LeftToRight ? FlowDirection.RightToLeft : FlowDirection.LeftToRight;
		var sut = CreateTextBlock(controlDirection, R("xy ", Colors.Black), R("ab", Colors.Blue, runDirection), R((char)separator + "!!", Colors.Red, runDirection));

		try
		{
			var (_, bitmap) = await Show(sut);
			var blue = InkX(bitmap, Colors.Blue);
			var red = InkX(bitmap, Colors.Red);
			var description = $"blue {blue}, red {red}";

			Assert.IsTrue(blue.Max < red.Min, $"Expected \"!!\" right of \"ab\": {description}.");
			AssertOneLine(bitmap, Colors.Blue, Colors.Red);
		}
		finally
		{
			WindowHelper.WindowContent = null;
		}
	}

	[TestMethod]
	[DataRow("LF", 0xE0041, FlowDirection.LeftToRight)]
	[DataRow("LF", 0xE0041, FlowDirection.RightToLeft)]
	[DataRow("CR", 0xE0041, FlowDirection.LeftToRight)]
	[DataRow("CRLF", 0xE0041, FlowDirection.LeftToRight)]
	[DataRow("NEL", 0xE0041, FlowDirection.LeftToRight)]
	[DataRow("PS", 0xE0041, FlowDirection.LeftToRight)]
	[DataRow("LF", 0x0301, FlowDirection.LeftToRight)]
	[DataRow("LF", 0xFE0F, FlowDirection.RightToLeft)]
	public async Task When_Continuation_Follows_Line_Break(string lineBreak, int continuation, FlowDirection flowDirection)
	{
		// A tag character (U+E0041) or a combining mark joins the character before it when shaped, even a line break.
		// As on WinUI, the line still ends at the break.
		var separator = lineBreak switch
		{
			"LF" => "\n",
			"CR" => "\r",
			"CRLF" => "\r\n",
			"NEL" => "\u0085",
			"PS" => ((char)0x2029).ToString(),
			_ => throw new ArgumentOutOfRangeException(nameof(lineBreak)),
		};
		var sut = new TextBlock { FontSize = 24, FlowDirection = flowDirection, Foreground = new SolidColorBrush(Colors.Red), Text = "ab" + separator + char.ConvertFromUtf32(continuation) + "cd" };

		try
		{
			var (_, bitmap) = await Show(sut);

			Assert.AreEqual(2, InkLines(bitmap, Colors.Red), "Expected two lines.");
		}
		finally
		{
			WindowHelper.WindowContent = null;
		}
	}

	[TestMethod]
	[DataRow(0x1C, FlowDirection.LeftToRight)]
	[DataRow(0x1E, FlowDirection.RightToLeft)]
	public async Task When_Information_Separator_Starts_Line(int separator, FlowDirection flowDirection)
	{
		var sut = CreateTextBlock(flowDirection, R("abc\n" + (char)separator, Colors.Red), R("déf", Colors.Blue));

		try
		{
			var (_, bitmap) = await Show(sut);
			var (redTop, _) = InkY(bitmap, Colors.Red);
			var (blueTop, _) = InkY(bitmap, Colors.Blue);

			Assert.AreEqual(1, InkLines(bitmap, Colors.Red), "\"abc\" should take one line.");
			Assert.AreEqual(1, InkLines(bitmap, Colors.Blue), "\"déf\" should take one line.");
			Assert.IsTrue(blueTop > redTop + 20, $"\"déf\" (top {blueTop}) should be on the line after \"abc\" (top {redTop}).");
		}
		finally
		{
			WindowHelper.WindowContent = null;
		}
	}

	[TestMethod]
	[DataRow(FlowDirection.LeftToRight)]
	[DataRow(FlowDirection.RightToLeft)]
	public async Task When_Information_Separators_With_MaxLines(FlowDirection flowDirection)
	{
		var sut = new TextBlock
		{
			FontSize = 24,
			Width = 120,
			FlowDirection = flowDirection,
			TextWrapping = TextWrapping.Wrap,
			MaxLines = 1,
			Foreground = new SolidColorBrush(Colors.Red),
			Text = "abc\u001Edéf ghi\u001Cjkl mno\u001Dpqr",
		};

		try
		{
			var (_, bitmap) = await Show(sut);

			Assert.AreEqual(1, InkLines(bitmap, Colors.Red), "Expected one line.");
		}
		finally
		{
			WindowHelper.WindowContent = null;
		}
	}

	[TestMethod]
	// WinUI ends the override at the separator, as at a paragraph separator, so "d!" is drawn right of "c" there. ICU reads
	// the separator as a segment separator, which doesn't end it.
	[PlatformCondition(ConditionMode.Exclude, RuntimeTestPlatforms.WinAppSDK)]
	public async Task When_Override_Spans_Information_Separator()
	{
		var sut = CreateTextBlock(
			FlowDirection.LeftToRight,
			R(RLO + "a", Colors.Red), R("b", Colors.Blue), R("\u001C", Colors.Green), R("c", Colors.Magenta), R("d!" + PDF, Colors.Orange));

		try
		{
			var (_, bitmap) = await Show(sut);
			var c = InkX(bitmap, Colors.Magenta);
			var d = InkX(bitmap, Colors.Orange);

			Assert.IsTrue(d.Max < c.Min, $"The override should reverse \"cd!\": c {c}, d! {d}.");
		}
		finally
		{
			WindowHelper.WindowContent = null;
		}
	}

	// The number of lines one colour's ink takes: bands of rows with ink, apart by more than a few rows.
	private static int InkLines(RawBitmap bitmap, Color color)
	{
		var lines = 0;
		var lastRow = -100;
		for (var y = 0; y < bitmap.Height; y++)
		{
			if (!InkX(bitmap, color, y, y).IsEmpty)
			{
				if (y - lastRow > 6)
				{
					lines++;
				}
				lastRow = y;
			}
		}
		return lines;
	}

	// Text of the two colours sits on one line: their ink starts at the same height.
	private static void AssertOneLine(RawBitmap bitmap, Color first, Color second)
	{
		var (firstTop, firstBottom) = InkY(bitmap, first);
		var (secondTop, secondBottom) = InkY(bitmap, second);
		Assert.IsTrue(
			Math.Abs(firstBottom - secondBottom) < 6 && firstBottom - firstTop < 40 && secondBottom - secondTop < 40,
			$"Expected one line: rows {firstTop}..{firstBottom} and {secondTop}..{secondBottom}.");
	}

	// Each right-to-left word in braces is drawn in its own colour, the rest in black.
	private static readonly Color[] WordColors = [Colors.Red, Colors.Blue, Colors.Green];

	private static (string Sample, FlowDirection ControlDirection, FlowDirection? RunDirection, double? Width) ShapingSample(string row) => row switch
	{
		// unoplatform/uno#25979's strings.
		"Arabic ending in a number" => ("{نیا} {چاند} 1", FlowDirection.RightToLeft, null, null),
		"Arabic ending in a digit" => ("{پیر} 9", FlowDirection.RightToLeft, null, null),
		"Arabic date" => ("{منگل} 3 {نومبر} 2026 · 14:58", FlowDirection.RightToLeft, null, null),
		// Shaped right to left before the fix too (its last run is right to left); kept as a check against WinUI.
		"Arabic starting with a number" => ("10 {اکتوبر}", FlowDirection.RightToLeft, null, null),
		"Arabic with several direction changes" => ("{نیا} 1 {چاند} abc {پیر} 9", FlowDirection.RightToLeft, null, null),
		"Arabic wrapping before a number" => ("{نیا} {چاند} 1234567890123", FlowDirection.RightToLeft, null, 200),
		// The runs are embedded in a copy of the text that only ICU reads.
		"Right-to-left runs in a left-to-right control" => ("{نیا} {چاند} 1", FlowDirection.LeftToRight, FlowDirection.RightToLeft, null),
		_ => throw new ArgumentOutOfRangeException(nameof(row)),
	};

	private static TextBlock CreateShapingTextBlock(string sample, FlowDirection controlDirection, FlowDirection? runDirection)
	{
		var textBlock = new TextBlock { FontSize = 32, FlowDirection = controlDirection };
		var word = 0;
		foreach (var (part, index) in sample.Split('{', '}').Select((part, index) => (part, index)))
		{
			if (part.Length > 0)
			{
				textBlock.Inlines.Add(R(part, index % 2 == 1 ? WordColors[word++] : Colors.Black, runDirection));
			}
		}
		return textBlock;
	}

	// Fallback fonts, which Arabic and Hebrew need, load asynchronously in Uno, and a layout made before one arrives
	// draws boxes. Where no font has the glyphs, the text and the reference it is compared with would both draw boxes,
	// so the test is inconclusive. Windows, where WinUI runs, has the fonts.
	internal static async Task<RawBitmap> ShowWithFonts(FrameworkElement element, double height = 120)
	{
		var (host, bitmap) = await Show(element, width: 600, height: height);
#if __SKIA__
		var inlines = element switch
		{
			TextBlock textBlock => textBlock.Inlines.ToArray(),
			TextBox textBox => new Inline[] { new Run { Text = textBox.Text, FontSize = textBox.FontSize } },
			_ => throw new ArgumentOutOfRangeException(nameof(element)),
		};
		if (!await Uno.UI.RuntimeTests.Tests.Windows_UI_Xaml_Documents.Given_UnicodeTextOptions.WaitForGlyphs(inlines, 1000, element.FlowDirection))
		{
			Assert.Inconclusive("No font here has glyphs for all of the text.");
		}
		bitmap = await Capture(host);
#endif
		return bitmap;
	}

	// Two drawings of a word with the same glyphs agree within anti-aliasing; a letter in another form (an Arabic letter
	// that doesn't join its neighbour) moves the extent or the mass of the ink by several pixels at this size.
	internal static void AssertSameShape(InkProfile expected, InkProfile actual, string context)
	{
		Assert.IsFalse(actual.Span.IsEmpty, $"{context}: no ink.");
		Assert.IsTrue(
			Math.Abs(expected.Width - actual.Width) <= 3 && Math.Abs(expected.Center - actual.Center) <= 3.5,
			$"{context} should be drawn as on its own: {actual}, alone {expected}.");
	}

	[TestMethod]
	[DataRow("Arabic ending in a number")]
	[DataRow("Arabic ending in a digit")]
	[DataRow("Arabic date")]
	[DataRow("Arabic starting with a number")]
	[DataRow("Arabic with several direction changes")]
	[DataRow("Arabic wrapping before a number")]
	[DataRow("Right-to-left runs in a left-to-right control")]
	public async Task When_Rtl_Words_Next_To_Ltr_Runs(string row)
	{
		// Each right-to-left word is shaped in its own direction whatever comes after it, so it is drawn as on its own
		// (unoplatform/uno#25979: "نیا چاند 1" drew its first letter apart from the rest of its word).
		var (sample, controlDirection, runDirection, width) = ShapingSample(row);
		var words = sample.Split('{', '}').Where((_, index) => index % 2 == 1).ToArray();
		var sut = CreateShapingTextBlock(sample, controlDirection, runDirection);
		if (width is { } w)
		{
			sut.Width = w;
			sut.TextWrapping = TextWrapping.Wrap;
		}
		var alone = CreateShapingTextBlock(string.Join(" ", words.Select(word => "{" + word + "}")), FlowDirection.RightToLeft, null);

		try
		{
			var bitmap = await ShowWithFonts(sut, height: 200);
			if (width is not null)
			{
				var (wordsTop, wordsBottom) = InkY(bitmap, WordColors[0]);
				var (numberTop, _) = InkY(bitmap, Colors.Black);
				Assert.IsTrue(numberTop > wordsBottom - 4, $"The number (top {numberTop}) should wrap below the words ({wordsTop}..{wordsBottom}).");
			}
			var actual = words.Select((_, index) => Profile(bitmap, WordColors[index])).ToArray();
			var expectedBitmap = await ShowWithFonts(alone, height: 200);

			for (var index = 0; index < words.Length; index++)
			{
				AssertSameShape(Profile(expectedBitmap, WordColors[index]), actual[index], $"Word {index + 1}");
			}
		}
		finally
		{
			WindowHelper.WindowContent = null;
		}
	}

	[TestMethod]
	[DataRow("Latin in Arabic")]
	[DataRow("Latin in Hebrew")]
	[DataRow("Latin in right-to-left runs of a left-to-right control")]
	[DataRow("Wrapping between the Latin and the Arabic")]
	public async Task When_Ltr_Text_With_Brackets_In_Rtl_Text(string row)
	{
		// "a(b)" is left to right, inside right-to-left words, so it is shaped left to right and its brackets aren't
		// mirrored, as on WinUI. It used to be shaped right to left with the whole paragraph, and drawn "a)b(".
		var (before, after, controlDirection, runDirection, width) = row switch
		{
			"Latin in Arabic" => ("نیا ", " چاند", FlowDirection.RightToLeft, (FlowDirection?)null, (double?)null),
			"Latin in Hebrew" => ("שלום ", " עולם", FlowDirection.RightToLeft, null, null),
			// Each run is embedded on its own, in a copy of the text that only ICU reads.
			"Latin in right-to-left runs of a left-to-right control" => ("نیا ", " چاند", FlowDirection.LeftToRight, FlowDirection.RightToLeft, null),
			"Wrapping between the Latin and the Arabic" => ("نیا ", " چاند", FlowDirection.RightToLeft, null, 120),
			_ => throw new ArgumentOutOfRangeException(nameof(row)),
		};
		var sut = CreateTextBlock(controlDirection, R(before, Colors.Black, runDirection), R("a(b)", Colors.Red, runDirection), R(after, Colors.Blue, runDirection));
		sut.FontSize = 32;
		if (width is { } w)
		{
			sut.Width = w;
			sut.TextWrapping = TextWrapping.Wrap;
		}

		try
		{
			var bitmap = await ShowWithFonts(sut, height: 200);
			if (width is not null)
			{
				var (latinTop, latinBottom) = InkY(bitmap, Colors.Red);
				var (wordTop, _) = InkY(bitmap, Colors.Blue);
				Assert.IsTrue(wordTop > latinBottom - 4, $"The last word (top {wordTop}) should wrap below \"a(b)\" ({latinTop}..{latinBottom}).");
			}
			var pieces = Pieces(bitmap, Colors.Red);
			var description = string.Join(", ", pieces);

			Assert.AreEqual(4, pieces.Count, $"Expected \"a\", \"(\", \"b\" and \")\" apart: {description}.");
			Assert.IsFalse(BulgesRight(bitmap, Colors.Red, pieces[1]), $"The opening bracket ({pieces[1]}) should be drawn as \"(\": {description}.");
			Assert.IsTrue(BulgesRight(bitmap, Colors.Red, pieces[3]), $"The closing bracket ({pieces[3]}) should be drawn as \")\": {description}.");
		}
		finally
		{
			WindowHelper.WindowContent = null;
		}
	}

	[TestMethod]
	public async Task When_Rtl_Bracket_Before_Number_Is_Mirrored()
	{
		// "(" resolves to the right-to-left paragraph's direction and "1" to left-to-right, so the bracket's run ends
		// before the number's: it is shaped right to left and mirrored, as on WinUI. The font has the glyphs everywhere.
		var sut = CreateTextBlock(FlowDirection.RightToLeft, R("(", Colors.Red), R("1", Colors.Blue));
		sut.FontSize = 48;

		try
		{
			var (_, bitmap) = await Show(sut);
			var bracket = InkX(bitmap, Colors.Red);
			var number = InkX(bitmap, Colors.Blue);

			Assert.IsTrue(number.Max < bracket.Min, $"The bracket ({bracket}) should be drawn right of the number ({number}).");
			Assert.IsTrue(BulgesRight(bitmap, Colors.Red, bracket), $"The bracket ({bracket}) should be drawn mirrored, as \")\".");
		}
		finally
		{
			WindowHelper.WindowContent = null;
		}
	}

	[TestMethod]
	[PlatformCondition(ConditionMode.Exclude, RuntimeTestPlatforms.WinAppSDK)] // Uno's text engine
	public async Task When_Bidi_Buffers_Outlive_SetPara()
	{
#if HAS_UNO
		// ICU keeps the pointers it gets in ubidi_setPara and reads them again for each line, and the engine keeps an
		// index map for that line loop. Between the two, overwrite the pooled arrays of those sizes (Uno's own pools)
		// that a buffer returned too early would come back as. The GC can move the text too, but a forced collection
		// didn't make the old code fail, so this test can't catch a text copy that is dropped.
		UnicodeText.ParagraphBidiResolvedForTests = length =>
		{
			var levels = Uno.Buffers.ArrayPool<byte>.Shared.Rent(length);
			Array.Clear(levels);
			Uno.Buffers.ArrayPool<byte>.Shared.Return(levels);
			var map = Uno.Buffers.ArrayPool<int>.Shared.Rent(length + 1);
			Array.Clear(map);
			Uno.Buffers.ArrayPool<int>.Shared.Return(map);
			GC.Collect(2, GCCollectionMode.Forced, blocking: true, compacting: true);
		};

		try
		{
			var sut = CreateTextBlock(FlowDirection.LeftToRight, R("ab", Colors.Blue, FlowDirection.RightToLeft), R("!!", Colors.Red, FlowDirection.RightToLeft));
			var (_, bitmap) = await Show(sut);
			var blue = InkX(bitmap, Colors.Blue);
			var red = InkX(bitmap, Colors.Red);

			Assert.IsTrue(red.Max < blue.Min, $"\"!!\" ({red}) should be drawn left of \"ab\" ({blue}), as in the right-to-left embedding.");
		}
		finally
		{
			UnicodeText.ParagraphBidiResolvedForTests = null;
			WindowHelper.WindowContent = null;
		}
#else
		await Task.CompletedTask;
#endif
	}

	[TestMethod]
	public async Task When_Run_FlowDirection_Changes_On_A_Loaded_TextBlock()
	{
		// A TextBlock reuses its shaping while its runs are unchanged, so a run's direction must count as a change.
		var blueRun = R("ab", Colors.Blue);
		var redRun = R("!!", Colors.Red);
		var sut = CreateTextBlock(FlowDirection.LeftToRight, blueRun, redRun);
		try
		{
			var (host, bitmap) = await Show(sut);
			var (blue, red) = (InkX(bitmap, Colors.Blue), InkX(bitmap, Colors.Red));
			Assert.IsTrue(blue.Max < red.Min, $"Precondition: \"ab\" ({blue}) is drawn left of \"!!\" ({red}).");

			blueRun.FlowDirection = FlowDirection.RightToLeft;
			redRun.FlowDirection = FlowDirection.RightToLeft;
			await WindowHelper.WaitForIdle();
			bitmap = await Capture(host);
			(blue, red) = (InkX(bitmap, Colors.Blue), InkX(bitmap, Colors.Red));

			Assert.IsTrue(red.Max < blue.Min, $"\"!!\" ({red}) should now be drawn left of \"ab\" ({blue}), as in the right-to-left embedding.");
		}
		finally
		{
			WindowHelper.WindowContent = null;
		}
	}

	[TestMethod]
	[PlatformCondition(ConditionMode.Exclude, RuntimeTestPlatforms.WinAppSDK)] // Uno's shaping cache
	public async Task When_Width_Changes_A_Reused_Shaping_Keeps_The_Run_Embedding()
	{
#if HAS_UNO
		// A layout that reuses the shaping opens the paragraph bidi again for its line reordering: the runs' embedding must
		// come back with it.
		var sut = CreateTextBlock(FlowDirection.LeftToRight, R("ab", Colors.Blue, FlowDirection.RightToLeft), R("!!", Colors.Red, FlowDirection.RightToLeft));
		sut.TextWrapping = TextWrapping.Wrap;
		sut.Width = 300;
		try
		{
			var (host, bitmap) = await Show(sut);
			var (blue, red) = (InkX(bitmap, Colors.Blue), InkX(bitmap, Colors.Red));
			Assert.IsTrue(red.Max < blue.Min, $"Precondition: \"!!\" ({red}) is drawn left of \"ab\" ({blue}).");
			var before = (UnicodeText)sut.ParsedText;

			sut.Width = 240;
			await WindowHelper.WaitForIdle();
			Assert.IsTrue(((UnicodeText)sut.ParsedText).SharesShapingWith(before), "Precondition: the width change reuses the shaping.");
			bitmap = await Capture(host);
			(blue, red) = (InkX(bitmap, Colors.Blue), InkX(bitmap, Colors.Red));

			Assert.IsTrue(red.Max < blue.Min, $"\"!!\" ({red}) should still be drawn left of \"ab\" ({blue}) once the shaping is reused.");
		}
		finally
		{
			WindowHelper.WindowContent = null;
		}
#else
		await Task.CompletedTask;
#endif
	}

	// The visually leftmost character of a right-to-left line, here the paragraph's last one, is drawn on the left: its
	// rectangle (and so its caret and selection) is there too, not at the line's right edge.
	[TestMethod]
	[PlatformCondition(ConditionMode.Include, RuntimeTestPlatforms.Win32)] // Uno's text engine; needs a Hebrew font.
	public async Task When_Rtl_Line_Leftmost_Character_Rect_Is_On_Its_Ink()
	{
#if HAS_UNO
		var sut = CreateTextBlock(FlowDirection.RightToLeft, R("שלום עול", Colors.Red), R("ם", Colors.Blue));
		sut.Width = 300;
		try
		{
			var (host, bitmap) = await Show(sut);
			var last = DrawnX(bitmap, Colors.Blue);
			Assert.IsTrue(last.Max < InkX(bitmap, Colors.Red).Min, $"Precondition: the last character ({last}) is drawn leftmost.");
			// The engine's rect is physical, from the element's left edge, whether or not the element is mirrored: place it
			// from the element's box, which a mirror leaves where it is.
			var engine = sut.ParsedText.GetRectForIndex(sut.Text.Length - 1);
			var box = sut.TransformToVisual(host).TransformBounds(new Windows.Foundation.Rect(0, 0, sut.RenderSize.Width, sut.RenderSize.Height));
			var rect = new Windows.Foundation.Rect(box.X + engine.X, box.Y + engine.Y, engine.Width, engine.Height);

			Assert.IsTrue(rect.Left <= last.Min + 3 && rect.Right >= last.Max - 3, $"The last character's rectangle ({rect}) should cover its ink ({last}).");
		}
		finally
		{
			WindowHelper.WindowContent = null;
		}
#else
		await Task.CompletedTask;
#endif
	}
}
