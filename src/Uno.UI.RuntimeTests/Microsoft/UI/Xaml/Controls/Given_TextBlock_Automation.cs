using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Automation.Peers;
using Microsoft.UI.Xaml.Automation.Provider;
using Microsoft.UI.Xaml.Automation.Text;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Documents;
using Microsoft.UI.Xaml.Markup;
using Uno.UI.RuntimeTests.Helpers;
using Windows.Foundation;
using static Private.Infrastructure.TestServices;

#nullable enable

namespace Uno.UI.RuntimeTests.Tests.Windows_UI_Xaml_Controls
{
	[TestClass]
	[RunsOnUIThread]
	public partial class Given_TextBlock_Automation
	{
		public enum Script
		{
			Latin,
			Hebrew,
			Mixed,
		}

		public enum LineEnd
		{
			TextCrLf,
			TextLf,
			LineBreak,
		}

		public enum DirectionRuns
		{
			// Hebrew wrapped in a left-to-right block, the space at the wrap trailing the first line.
			WrapInLeftToRight,
			// The mirror: Latin wrapped in a right-to-left block.
			WrapInRightToLeft,
			// Latin, Hebrew, Latin on one line: three runs.
			ThreeRuns,
			// Digits inside Hebrew in a left-to-right block: the digits run left to right inside the right-to-left run.
			DigitsInHebrew,
			// The same in a right-to-left block.
			DigitsInHebrewRightToLeft,
			// The whole line of the left-to-right block: three runs.
			DigitsInHebrewWholeLine,
		}

		private const double Tolerance = 1;

		private const string Hebrew1 = "אבג"; // alef, bet, gimel
		private const string Hebrew2 = "דהו"; // dalet, he, vav

		private static ITextProvider GetTextProvider(TextBlock element)
		{
			var peer = FrameworkElementAutomationPeer.CreatePeerForElement(element);
			Assert.IsNotNull(peer, "The TextBlock should have an automation peer");
			var provider = peer.GetPattern(PatternInterface.Text) as ITextProvider;
			Assert.IsNotNull(provider, "The TextBlock's peer should expose the Text pattern");
			return provider!;
		}

		private static TextBlock CreateBlock(string text, FlowDirection flow = FlowDirection.LeftToRight, double width = double.NaN)
			=> new TextBlock
			{
				Text = text,
				Width = width,
				TextWrapping = TextWrapping.Wrap,
				FlowDirection = flow,
				UseLayoutRounding = false,
				HorizontalAlignment = HorizontalAlignment.Left,
				VerticalAlignment = VerticalAlignment.Top,
			};

		private static async Task LoadAsync(FrameworkElement element)
		{
			await UITestHelper.Load(element);

			// WaitForIdle on the WinAppSDK head can return before the layout pass.
			await UITestHelper.WaitForRender();
			_rectScale = element.XamlRoot!.RasterizationScale;
		}

		// WinUI's automation rects are in screen pixels; positions are compared with each other, in the element's units.
		private static double _rectScale = 1;

		private static Rect Unscaled(Rect rect)
#if HAS_UNO
			=> rect;
#else
			=> new Rect(rect.X / _rectScale, rect.Y / _rectScale, rect.Width / _rectScale, rect.Height / _rectScale);
#endif

		// The width of a TextBlock holding only this text, laid out as the element under test is.
		private static double WidthOf(string text)
		{
			var block = new TextBlock { Text = text, UseLayoutRounding = false };
			block.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
			return block.DesiredSize.Width;
		}

		// A range over the characters [start, end) of the document, moved there character by character.
		private static ITextRangeProvider RangeOf(ITextProvider provider, int start, int end, int length)
		{
			var range = provider.DocumentRange.Clone();
			Assert.AreEqual(start, range.MoveEndpointByUnit(TextPatternRangeEndpoint.Start, TextUnit.Character, start), "Characters moved at the start");
			Assert.AreEqual(end - length, range.MoveEndpointByUnit(TextPatternRangeEndpoint.End, TextUnit.Character, end - length), "Characters moved at the end");
			return range;
		}

		private static Rect[] BoundsOf(ITextRangeProvider range)
		{
			range.GetBoundingRectangles(out var flat);
			return Enumerable.Range(0, flat.Length / 4).Select(i => Unscaled(new Rect(flat[4 * i], flat[4 * i + 1], flat[4 * i + 2], flat[4 * i + 3]))).ToArray();
		}

		private static string Format(Rect[] rects)
			=> string.Join("; ", rects.Select(r => string.Format(CultureInfo.InvariantCulture, "{0:0.0},{1:0.0} {2:0.0}x{3:0.0}", r.X, r.Y, r.Width, r.Height)));

		// A one-word range reports that word's rect, not the element's; a range across two lines reports one rect per line.
		[TestMethod]
		[DataRow(Script.Latin, true)]
		[DataRow(Script.Hebrew, true)]
		[DataRow(Script.Mixed, true)]
		[DataRow(Script.Latin, false)]
		[DataRow(Script.Hebrew, false)]
		[DataRow(Script.Mixed, false)]
		[RequiresScaling(1f)]
		public async Task When_TextBlock_TextPattern_Range_Bounds(Script script, bool fromRun)
		{
			var (first, second) = script switch
			{
				Script.Latin => ("Alpha", "Beta"),
				Script.Hebrew => (Hebrew1, Hebrew2),
				_ => ("Alpha", Hebrew2),
			};
			var flow = script == Script.Hebrew ? FlowDirection.RightToLeft : FlowDirection.LeftToRight;

			// The width holds either word but not both, so the second word wraps to the second line.
			var width = Math.Max(WidthOf(first), WidthOf(second)) + 4;
			var text = first + " " + second;
			var sut = CreateBlock(fromRun ? "" : text, flow, width);
			if (fromRun)
			{
				sut.Inlines.Clear();
				sut.Inlines.Add(new Run { Text = text });
			}

			await LoadAsync(sut);

			// Rects are in the client's coordinates (the screen on WinUI), so positions are compared with each other.
			var provider = GetTextProvider(sut);
			var lines = BoundsOf(provider.DocumentRange);
			Assert.AreEqual(2, lines.Length, $"The document's rects, one per line: {Format(lines)}");
			Assert.AreEqual(sut.ActualHeight, lines[1].Bottom - lines[0].Top, Tolerance, $"The lines' height: {Format(lines)}");

			// WinUI gives a range from the start of a block filled through Text two characters too many (the space and the
			// next line's first letter): microsoft/microsoft-ui-xaml#13036. Uno answers as for a Run.
#if HAS_UNO
			var checkFirstWord = true;
#else
			var checkFirstWord = fromRun;
#endif
			if (checkFirstWord)
			{
				var firstWord = BoundsOf(RangeOf(provider, 0, first.Length, text.Length));
				Assert.AreEqual(1, firstWord.Length, $"The first word's rects: {Format(firstWord)}");
				Assert.AreEqual(WidthOf(first), firstWord[0].Width, Tolerance, $"The first word's width: {Format(firstWord)}");
				Assert.AreEqual(lines[0].Top, firstWord[0].Top, Tolerance, $"The first word's top: {Format(firstWord)}");
				Assert.AreEqual(lines[0].Height, firstWord[0].Height, Tolerance, $"The first word's height: {Format(firstWord)}");

				// The first word starts the line: at its left, or at its right when the block is right to left.
				if (flow == FlowDirection.LeftToRight)
				{
					Assert.AreEqual(lines[0].Left, firstWord[0].Left, Tolerance, $"The first word's left: {Format(firstWord)}");
				}
				else
				{
					Assert.AreEqual(lines[0].Right, firstWord[0].Right, Tolerance, $"The first word's right: {Format(firstWord)}");
				}
			}

			var secondWord = BoundsOf(RangeOf(provider, first.Length + 1, text.Length, text.Length));
			Assert.AreEqual(1, secondWord.Length, $"The second word's rects: {Format(secondWord)}");
			Assert.AreEqual(WidthOf(second), secondWord[0].Width, Tolerance, $"The second word's width: {Format(secondWord)}");
			Assert.AreEqual(lines[1].Top, secondWord[0].Top, Tolerance, $"The second word is on the second line: {Format(secondWord)}");
		}

		// A range's children are the links it holds, as WinUI's CTextRangeAdapter::GetLinkChildrenWithinRange gives them.
		[TestMethod]
		[DataRow(Script.Latin)]
		[DataRow(Script.Hebrew)]
		public async Task When_TextBlock_Hyperlink_Automation_Children(Script script)
		{
			var (before, inLink, after) = script == Script.Hebrew ? (Hebrew1 + " ", Hebrew2, " " + Hebrew1) : ("Go to ", "site", " now");
			var flow = script == Script.Hebrew ? FlowDirection.RightToLeft : FlowDirection.LeftToRight;
			var sut = CreateBlock("", flow);
			sut.Inlines.Clear();
			sut.Inlines.Add(new Run { Text = before });
			var link = new Hyperlink();
			link.Inlines.Add(new Run { Text = inLink });
			sut.Inlines.Add(link);
			sut.Inlines.Add(new Run { Text = after });
			await LoadAsync(sut);

			var provider = GetTextProvider(sut);
			var length = provider.DocumentRange.GetText(-1).Length;
			var linkStart = before.Length;
			var linkEnd = linkStart + inLink.Length;
			Assert.AreEqual(before + inLink + after, provider.DocumentRange.GetText(-1));

			// WinUI gives null where a range has no children.
			Assert.AreEqual(1, provider.DocumentRange.GetChildren()?.Length ?? 0, "The document range's children");
			Assert.AreEqual(1, RangeOf(provider, linkStart - 2, linkStart + 2, length).GetChildren()?.Length ?? 0, "A range over part of the link");
			Assert.AreEqual(0, RangeOf(provider, 0, linkStart - 1, length).GetChildren()?.Length ?? 0, "A range before the link");
			Assert.AreEqual(0, RangeOf(provider, linkEnd + 1, length, length).GetChildren()?.Length ?? 0, "A range after the link");

			// The link's peer has the link's own rect on the block's line, after the text before it in reading order.
			var peer = FrameworkElementAutomationPeer.CreatePeerForElement(sut);
			var linkPeer = peer.GetChildren()!.Single();
			var line = BoundsOf(provider.DocumentRange).Single();
			var linkText = BoundsOf(RangeOf(provider, linkStart, linkEnd, length)).Single();
			var bounds = Unscaled(linkPeer.GetBoundingRectangle());
			Assert.AreEqual(WidthOf(inLink), bounds.Width, Tolerance, "The link's width");
			var fromStart = flow == FlowDirection.LeftToRight ? bounds.Left - line.Left : line.Right - bounds.Right;
			Assert.IsTrue(fromStart > WidthOf(before.Trim()), $"The link comes after the text before it: {fromStart}");
			Assert.AreEqual(linkText.X, bounds.X, Tolerance, "The link's left, as its text's range");
			Assert.AreEqual(line.Height, bounds.Height, Tolerance, "The link's height");

#if HAS_UNO
			var children = provider.DocumentRange.GetChildren();
			Assert.AreSame(linkPeer, children[0].AutomationPeer, "The child is the link's peer");
#endif
		}

		// As WinUI's TransformToWorldSpace, a scrolled ScrollViewer clips the rects; a fully clipped one stays, empty.
		[TestMethod]
		[DataRow(false)]
		[DataRow(true)]
		public async Task When_TextBlock_TextPattern_Range_Bounds_Clipped_By_ScrollViewer(bool withLink)
		{
			var sut = CreateBlock("", width: 60);
			sut.Inlines.Clear();
			sut.Inlines.Add(new Run { Text = "Alpha " });
			if (withLink)
			{
				var link = new Hyperlink();
				link.Inlines.Add(new Run { Text = "Beta" });
				sut.Inlines.Add(link);
			}
			else
			{
				sut.Inlines.Add(new Run { Text = "Beta" });
			}

			var panel = new StackPanel();
			panel.Children.Add(sut);
			panel.Children.Add(new Border { Height = 400 });
			var viewer = new ScrollViewer
			{
				Width = 100,
				Height = 100,
				Content = panel,
				HorizontalAlignment = HorizontalAlignment.Left,
				VerticalAlignment = VerticalAlignment.Top,
			};
			await LoadAsync(viewer);

			var provider = GetTextProvider(sut);
			var linkPeer = withLink ? FrameworkElementAutomationPeer.CreatePeerForElement(sut).GetChildren()!.Single() : null;
			var viewport = viewer.TransformToVisual(null).TransformBounds(new Rect(0, 0, viewer.ActualWidth, viewer.ActualHeight));
			// A range ending at the wrap gets a second, empty rect on WinUI, so the first line is read from the document.
			var line1 = BoundsOf(provider.DocumentRange)[0];
			var line2 = BoundsOf(RangeOf(provider, 6, 10, 10)).Single();
			Assert.AreEqual(viewport.Top, line1.Top, Tolerance, $"The first line's top: {Format(new[] { line1 })}");

			// Half the first line out: its rect keeps the visible half, the second line moves up whole.
			var shift = line1.Height / 2;
			await ScrollToAsync(viewer, shift);
			var halfLine2 = new Rect(line2.X, line2.Y - shift, line2.Width, line2.Height);
			AssertRect(halfLine2, BoundsOf(RangeOf(provider, 6, 10, 10)).Single(), "The second line");
			var document = BoundsOf(provider.DocumentRange);
			Assert.HasCount(2, document, Format(document));
			AssertRect(new Rect(line1.X, viewport.Top, line1.Width, line1.Height - shift), document[0], "The document's first line");
			AssertRect(halfLine2, document[1], "The document's second line");
			if (linkPeer is not null)
			{
				AssertRect(halfLine2, Unscaled(linkPeer.GetBoundingRectangle()), "The link");
				Assert.IsFalse(linkPeer.IsOffscreen(), "The link, in view, is on-screen");
				var point = linkPeer.GetClickablePoint();
				var unscaled = Unscaled(new Rect(point.X, point.Y, 0, 0));
				Assert.AreEqual(halfLine2.X, unscaled.X, Tolerance, $"The link's clickable point: {point}");
				Assert.AreEqual(halfLine2.Y, unscaled.Y, Tolerance, $"The link's clickable point: {point}");
			}

			// The whole block out: every rect stays, empty.
			await ScrollToAsync(viewer, sut.ActualHeight + 10);
			foreach (var (range, count) in new[] { (RangeOf(provider, 6, 10, 10), 1), (provider.DocumentRange, 2) })
			{
				var rects = BoundsOf(range);
				Assert.HasCount(count, rects, Format(rects));
				Assert.IsTrue(rects.All(r => r == default), $"Every rect is empty: {Format(rects)}");
			}
			if (linkPeer is not null)
			{
				Assert.AreEqual(default, linkPeer.GetBoundingRectangle(), "The link, scrolled out");
				Assert.IsTrue(linkPeer.IsOffscreen(), "The link, scrolled out, is off-screen");
				Assert.AreEqual(default, linkPeer.GetClickablePoint(), "The link, scrolled out, has no clickable point");
			}
		}

		// HyperlinkAutomationPeer::IsOffscreenCore: a link in view answers as its block does (on Uno an Opacity of 0 makes the
		// block off-screen, on WinUI it doesn't: the link follows either way).
		[TestMethod]
		[DataRow(1.0)]
		[DataRow(0.0)]
		public async Task When_TextBlock_Link_In_View_IsOffscreen_Follows_The_Block(double opacity)
		{
			var sut = CreateLinkBlock(width: 200);
			sut.Opacity = opacity;
			await LoadAsync(sut);

			var blockPeer = FrameworkElementAutomationPeer.CreatePeerForElement(sut);
			var linkPeer = blockPeer.GetChildren()!.Single();
			var bounds = linkPeer.GetBoundingRectangle();
			Assert.IsTrue(bounds.Width > 0 && bounds.Height > 0, $"The link is in view: {bounds}");
			Assert.AreEqual(blockPeer.IsOffscreen(), linkPeer.IsOffscreen(), $"Opacity {opacity}: the block's IsOffscreen is {blockPeer.IsOffscreen()}");
		}

		// A block with its first line in view and its link's line scrolled out: the link is off-screen, with an empty
		// BoundingRectangle, as WinUI's main branch reports it (microsoft-ui-xaml 184065ab5f, "Fix Hyperlink IsOffscreen to
		// report true when its inline range is clipped out of view"). WinAppSDK 2.5.1 predates that fix and reports the block's
		// answer, on-screen.
		[TestMethod]
		[PlatformCondition(ConditionMode.Exclude, RuntimeTestPlatforms.WinAppSDK)]
		public async Task When_TextBlock_Link_Line_Scrolled_Out_Link_IsOffscreen()
		{
			var sut = CreateLinkBlock(width: 60);
			var probe = CreateBlock("Alpha");
			await LoadAsync(probe);
			var lineHeight = probe.ActualHeight;

			var panel = new StackPanel();
			panel.Children.Add(sut);
			panel.Children.Add(new Border { Height = 400 });
			var viewer = new ScrollViewer
			{
				Width = 100,
				Height = lineHeight,
				Content = panel,
				HorizontalAlignment = HorizontalAlignment.Left,
				VerticalAlignment = VerticalAlignment.Top,
			};
			await LoadAsync(viewer);

			var blockPeer = FrameworkElementAutomationPeer.CreatePeerForElement(sut);
			var linkPeer = blockPeer.GetChildren()!.Single();
			Assert.IsTrue(sut.ActualHeight > lineHeight * 1.5, $"The link wraps to a second line: block {sut.ActualHeight}, line {lineHeight}");
			Assert.IsFalse(blockPeer.IsOffscreen(), "The block's first line is in view");
			Assert.AreEqual(default, linkPeer.GetBoundingRectangle(), "The link's line is out of view");
			Assert.IsTrue(linkPeer.IsOffscreen(), "The link, out of view, is off-screen");
		}

		// "Alpha " then a link, "Beta", which a narrow block wraps to the second line.
		private static TextBlock CreateLinkBlock(double width)
		{
			var sut = CreateBlock("", width: width);
			sut.Inlines.Clear();
			sut.Inlines.Add(new Run { Text = "Alpha " });
			var link = new Hyperlink();
			link.Inlines.Add(new Run { Text = "Beta" });
			sut.Inlines.Add(link);
			return sut;
		}

		private static async Task ScrollToAsync(ScrollViewer viewer, double offset)
		{
			viewer.ChangeView(null, offset, null, disableAnimation: true);
			for (var i = 0; i < 20 && Math.Abs(viewer.VerticalOffset - offset) > 0.5; i++)
			{
				await WindowHelper.WaitForIdle();
			}
			await UITestHelper.WaitForRender();
			Assert.AreEqual(offset, viewer.VerticalOffset, 0.5, "The viewer's offset");
		}

		private static void AssertRect(Rect expected, Rect actual, string what)
		{
			Assert.AreEqual(expected.X, actual.X, Tolerance, $"{what}'s left: {Format(new[] { actual })}");
			Assert.AreEqual(expected.Y, actual.Y, Tolerance, $"{what}'s top: {Format(new[] { actual })}");
			Assert.AreEqual(expected.Width, actual.Width, Tolerance, $"{what}'s width: {Format(new[] { actual })}");
			Assert.AreEqual(expected.Height, actual.Height, Tolerance, $"{what}'s height: {Format(new[] { actual })}");
		}

		// Line moves follow the laid-out lines, including those wrapping produces after a line end.
		[TestMethod]
		[DataRow(Script.Latin)]
		[DataRow(Script.Hebrew)]
		[RequiresScaling(1f)]
		public async Task When_TextBlock_TextPattern_Moves_By_Line(Script script)
		{
			var (a, b, c) = script == Script.Latin ? ("Alpha", "Beta", "Gamma") : (Hebrew1, Hebrew2, Hebrew1);
			var flow = script == Script.Latin ? FlowDirection.LeftToRight : FlowDirection.RightToLeft;

			// Three laid-out lines: two words wrapped apart, then the line after the line end.
			var width = new[] { a, b, c }.Max(WidthOf) + 4;
			var text = a + " " + b + "\n" + c;
			var sut = CreateBlock(text, flow, width);
			await LoadAsync(sut);

			var provider = GetTextProvider(sut);
			var line = provider.DocumentRange.Clone();
			line.MoveEndpointByRange(TextPatternRangeEndpoint.End, line, TextPatternRangeEndpoint.Start);
			line.ExpandToEnclosingUnit(TextUnit.Line);

			var lines = new List<string> { line.GetText(-1) };
			Assert.AreEqual(1, BoundsOf(line).Length, $"The first line's rects: {Format(BoundsOf(line))}");
			while (line.Move(TextUnit.Line, 1) == 1)
			{
				lines.Add(line.GetText(-1));
				Assert.IsTrue(lines.Count <= 3, "More lines than laid out: " + string.Join(" | ", lines));
			}

			Assert.AreEqual(3, lines.Count, "Lines: " + string.Join(" | ", lines));
			Assert.AreEqual(text, string.Concat(lines), "The lines together read the text once");
			Assert.AreEqual(c, lines[2], "The line after the line end");

			Assert.AreEqual(-2, line.Move(TextUnit.Line, -2), "Moving back to the first line");
			Assert.AreEqual(lines[0], line.GetText(-1), "The first line again");
		}

		// Wrapping breaks after a hyphen between letters, and never before a hyphen (UAX #14 LB21: no break before HY), so
		// "$123-" stays whole whether or not the number breaks after it. Each block is narrower than its text and a little
		// wider than its first part.
		[TestMethod]
		[DataRow("Alpha-Beta", "Alpha-", true)]
		[DataRow("$123-.456", "$123-", false)]
		[RequiresScaling(1f)]
		public async Task When_TextBlock_Wraps_At_Hyphen(string text, string firstLineStart, bool breaksThere)
		{
			var sut = CreateBlock(text, width: WidthOf(firstLineStart) + 4);
			await LoadAsync(sut);

			var provider = GetTextProvider(sut);
			var line = provider.DocumentRange.Clone();
			line.MoveEndpointByRange(TextPatternRangeEndpoint.End, line, TextPatternRangeEndpoint.Start);
			line.ExpandToEnclosingUnit(TextUnit.Line);
			var lines = new List<string> { line.GetText(-1) };
			while (line.Move(TextUnit.Line, 1) == 1 && lines.Count <= text.Length)
			{
				lines.Add(line.GetText(-1));
			}

			var all = "Lines: " + string.Join(" | ", lines);
			Assert.AreEqual(text, string.Concat(lines), "The lines together read the text once");
			if (breaksThere)
			{
				Assert.AreEqual(firstLineStart, lines[0], all);
			}
			else
			{
				StringAssert.StartsWith(lines[0], firstLineStart, all);
			}
		}

		// Word moves from the end of the text stop at each word start, as they do forward from the start.
		// WinUI counts two more stops backward than there are words (-1 and -2 both land on "gamma", -4 and -5 on
		// "alpha "): microsoft/microsoft-ui-xaml#13076.
		[TestMethod]
		[PlatformCondition(ConditionMode.Exclude, RuntimeTestPlatforms.WinAppSDK)]
		[DataRow(false)]
		[DataRow(true)]
		public async Task When_TextBlock_TextPattern_Moves_By_Word_Backward(bool fromRun)
		{
			var provider = await LoadWordsAsync(fromRun);

			Assert.AreEqual((-1, "gamma"), MoveByWord(provider, fromEnd: true, -1));
			Assert.AreEqual((-2, "beta "), MoveByWord(provider, fromEnd: true, -2));
			Assert.AreEqual((-3, "alpha "), MoveByWord(provider, fromEnd: true, -3));
			Assert.AreEqual((-3, "alpha "), MoveByWord(provider, fromEnd: true, -4));
			Assert.AreEqual((-3, "alpha "), MoveByWord(provider, fromEnd: true, int.MinValue));
		}

		[TestMethod]
		[DataRow(false)]
		[DataRow(true)]
		public async Task When_TextBlock_TextPattern_Moves_By_Word_Forward(bool fromRun)
		{
			var provider = await LoadWordsAsync(fromRun);

			Assert.AreEqual((1, "beta "), MoveByWord(provider, fromEnd: false, 1));
			Assert.AreEqual((2, "gamma"), MoveByWord(provider, fromEnd: false, 2));
			Assert.AreEqual((2, "gamma"), MoveByWord(provider, fromEnd: false, 3));
			Assert.AreEqual((2, "gamma"), MoveByWord(provider, fromEnd: false, int.MaxValue));
		}

		private static async Task<ITextProvider> LoadWordsAsync(bool fromRun)
		{
			const string text = "alpha beta gamma";
			var sut = CreateBlock(fromRun ? "" : text);
			if (fromRun)
			{
				sut.Inlines.Clear();
				sut.Inlines.Add(new Run { Text = text });
			}
			await LoadAsync(sut);
			return GetTextProvider(sut);
		}

		// Moves a degenerate range at the start or the end of the text by words; the range comes back as the word it lands on.
		private static (int Moved, string Word) MoveByWord(ITextProvider provider, bool fromEnd, int count)
		{
			var range = provider.DocumentRange.Clone();
			var edge = fromEnd ? TextPatternRangeEndpoint.End : TextPatternRangeEndpoint.Start;
			range.MoveEndpointByRange(fromEnd ? TextPatternRangeEndpoint.Start : TextPatternRangeEndpoint.End, range, edge);
			var moved = range.Move(TextUnit.Word, count);
			return (moved, range.GetText(-1));
		}

		public enum WordContent
		{
			Text,
			Runs,
			LineBreak,
		}

		// A word move counts one unit per word whichever runs hold the words, and one for a LineBreak, which is a unit of
		// its own as in WinUI. WinUI's main branch counts a step that passes only element tags too: microsoft/microsoft-ui-xaml#13076.
		[TestMethod]
		[PlatformCondition(ConditionMode.Exclude, RuntimeTestPlatforms.WinAppSDK)]
		[DataRow(WordContent.Text, "(2, gamma) (-3, alpha )")]
		[DataRow(WordContent.Runs, "(2, gamma) (-3, alpha )")]
		[DataRow(WordContent.LineBreak, "(3, gamma) (-4, alpha )")]
		public async Task When_TextBlock_TextPattern_Moves_By_Word_Counts_Words(WordContent content, string expected)
		{
			var sut = CreateBlock(content == WordContent.Text ? "alpha beta gamma" : "");
			if (content != WordContent.Text)
			{
				sut.Inlines.Clear();
				if (content == WordContent.Runs)
				{
					sut.Inlines.Add(new Run { Text = "alpha " });
					sut.Inlines.Add(new Run { Text = "beta " });
				}
				else
				{
					sut.Inlines.Add(new Run { Text = "alpha beta" });
					sut.Inlines.Add(new LineBreak());
				}
				sut.Inlines.Add(new Run { Text = "gamma" });
			}
			await LoadAsync(sut);
			var provider = GetTextProvider(sut);

			Assert.AreEqual(expected, $"{MoveByWord(provider, fromEnd: false, int.MaxValue)} {MoveByWord(provider, fromEnd: true, int.MinValue)}");
		}

		public enum WordStart
		{
			AfterLastCharacter,
			DocumentEnd,
			EndBackOneWord,
			EndBackOneCharacter,
			LastWordStart,
		}

		// The word enclosing a degenerate range near the end of the text.
		[TestMethod]
		[DataRow(false, WordStart.AfterLastCharacter, "gamma")]
		[DataRow(false, WordStart.DocumentEnd, "")]
		[DataRow(false, WordStart.EndBackOneWord, "gamma")]
		[DataRow(false, WordStart.EndBackOneCharacter, "gamma")]
		[DataRow(false, WordStart.LastWordStart, "gamma")]
		[DataRow(true, WordStart.AfterLastCharacter, "gamma")]
		[DataRow(true, WordStart.DocumentEnd, "")]
		[DataRow(true, WordStart.EndBackOneWord, "gamma")]
		[DataRow(true, WordStart.EndBackOneCharacter, "gamma")]
		[DataRow(true, WordStart.LastWordStart, "gamma")]
		public async Task When_TextBlock_TextPattern_Word_Expanded_Near_Text_End(bool fromRun, WordStart start, string expected)
		{
			var provider = await LoadWordTextAsync(fromRun);
			var range = provider.DocumentRange.Clone();
			switch (start)
			{
				case WordStart.AfterLastCharacter:
					range.MoveEndpointByUnit(TextPatternRangeEndpoint.Start, TextUnit.Character, 16);
					break;
				case WordStart.LastWordStart:
					range.MoveEndpointByRange(TextPatternRangeEndpoint.End, range, TextPatternRangeEndpoint.Start);
					range.Move(TextUnit.Character, 11);
					break;
				default:
					range.MoveEndpointByRange(TextPatternRangeEndpoint.Start, range, TextPatternRangeEndpoint.End);
					if (start != WordStart.DocumentEnd)
					{
						range.Move(start == WordStart.EndBackOneWord ? TextUnit.Word : TextUnit.Character, -1);
					}
					break;
			}

			range.ExpandToEnclosingUnit(TextUnit.Word);
			Assert.AreEqual(expected, range.GetText(-1));
		}

		// No word follows the last character: a word move from there moves nothing and leaves the start, and the
		// enclosing word is still the last one. WinUI's main branch counts a step over the run's end there and encloses
		// nothing: microsoft/microsoft-ui-xaml#13076.
		[TestMethod]
		[PlatformCondition(ConditionMode.Exclude, RuntimeTestPlatforms.WinAppSDK)]
		[DataRow(false)]
		[DataRow(true)]
		public async Task When_TextBlock_TextPattern_Word_Forward_After_Last_Character(bool fromRun)
		{
			var provider = await LoadWordTextAsync(fromRun);
			var range = provider.DocumentRange.Clone();
			range.MoveEndpointByUnit(TextPatternRangeEndpoint.Start, TextUnit.Character, 16);
			var before = range.Clone();

			var moved = range.MoveEndpointByUnit(TextPatternRangeEndpoint.Start, TextUnit.Word, 1);
			var stayed = range.CompareEndpoints(TextPatternRangeEndpoint.Start, before, TextPatternRangeEndpoint.Start) == 0;
			range.ExpandToEnclosingUnit(TextUnit.Word);

			Assert.AreEqual("0, same start, gamma", $"{moved}, {(stayed ? "same start" : "start moved")}, {range.GetText(-1)}");
		}

		// The last word is one range from its start, from inside it and from right after its last character, so reading by
		// words, collapsing each range to its end and expanding again, gives it once.
		[TestMethod]
		[DataRow("Text")]
		[DataRow("Run")]
		[DataRow("RichTextBlock")]
		public async Task When_TextPattern_Expands_To_Last_Word(string content)
		{
			ITextProvider provider;
			if (content == "RichTextBlock")
			{
				var paragraph = new Paragraph();
				paragraph.Inlines.Add(new Run { Text = "alpha beta gamma" });
				var sut = new RichTextBlock();
				sut.Blocks.Add(paragraph);
				await LoadAsync(sut);
				provider = (ITextProvider)FrameworkElementAutomationPeer.CreatePeerForElement(sut)!.GetPattern(PatternInterface.Text)!;
			}
			else
			{
				provider = await LoadWordTextAsync(fromRun: content == "Run");
			}

			ITextRangeProvider ExpandAt(int characters)
			{
				var range = provider.DocumentRange.Clone();
				range.MoveEndpointByUnit(TextPatternRangeEndpoint.Start, TextUnit.Character, characters);
				range.ExpandToEnclosingUnit(TextUnit.Word);
				return range;
			}

			// 'gamma' is 11 to 16, after two element starts, and the range ends after the end of its run.
			var expected = "";
			var actual = "";
			foreach (var characters in new[] { 11, 13, 15, 16 })
			{
				var range = ExpandAt(characters);
				var next = range.Clone();
				next.MoveEndpointByRange(TextPatternRangeEndpoint.Start, next, TextPatternRangeEndpoint.End);
				next.ExpandToEnclosingUnit(TextUnit.Word);
				expected += $"{characters}: [gamma] 13 to 19, next []\n";
				actual += $"{characters}: [{range.GetText(-1)}] {GetPositions(provider, range)}, next [{next.GetText(-1)}]\n";
			}

			var reader = provider.DocumentRange.Clone();
			reader.MoveEndpointByRange(TextPatternRangeEndpoint.End, reader, TextPatternRangeEndpoint.Start);
			expected += "[alpha ][beta ][gamma][][][]";
			for (var i = 0; i < 6; i++)
			{
				reader.ExpandToEnclosingUnit(TextUnit.Word);
				actual += $"[{reader.GetText(-1)}]";
				reader.MoveEndpointByRange(TextPatternRangeEndpoint.Start, reader, TextPatternRangeEndpoint.End);
			}

			Assert.AreEqual(expected, actual);
		}

		// Without a word to enclose, the range holds the element tags around the start, and an inline object among them.
		[TestMethod]
		[DataRow("<RichTextBlock><Paragraph /></RichTextBlock>", 0, "0 to 1")]
		[DataRow("<RichTextBlock><Paragraph><Run Text='' /></Paragraph></RichTextBlock>", 0, "0 to 3")]
		[DataRow("<RichTextBlock><Paragraph><Run Text='' /></Paragraph></RichTextBlock>", 2, "0 to 3")]
		[DataRow("<RichTextBlock><Paragraph><InlineUIContainer><Border Width='10' Height='10' /></InlineUIContainer></Paragraph></RichTextBlock>", 0, "0 to 3")]
		[DataRow("<RichTextBlock><Paragraph><Run Text='' /><InlineUIContainer><Border Width='10' Height='10' /></InlineUIContainer><Run Text='' /></Paragraph></RichTextBlock>", 0, "0 to 7")]
		[DataRow("<RichTextBlock><Paragraph><Run Text='' /><InlineUIContainer><Border Width='10' Height='10' /></InlineUIContainer><Run Text='' /></Paragraph></RichTextBlock>", 4, "0 to 7")]
		[DataRow("<TextBlock Text='' />", 0, "0 to 3")]
		[DataRow("<TextBlock><Run Text='' /></TextBlock>", 0, "0 to 3")]
		public async Task When_TextPattern_Expands_To_Word_Without_Text(string xaml, int start, string expected)
		{
			var panel = (Grid)XamlReader.Load($"<Grid xmlns='http://schemas.microsoft.com/winfx/2006/xaml/presentation' Width='100' Height='40'>{xaml}</Grid>");
			await UITestHelper.Load(panel, x => x.IsLoaded);
			var sut = (FrameworkElement)panel.Children[0];
			var provider = (ITextProvider)FrameworkElementAutomationPeer.CreatePeerForElement(sut)!.GetPattern(PatternInterface.Text)!;

			ITextRangeProvider range;
			if (start == 0)
			{
				range = provider.DocumentRange.Clone();
				range.MoveEndpointByRange(TextPatternRangeEndpoint.End, range, TextPatternRangeEndpoint.Start);
			}
			else
			{
				// No unit moves a range inside the tags, but the selection can be there.
				var richTextBlock = (RichTextBlock)sut;
				var pointer = richTextBlock.ContentStart!.GetPositionAtOffset(start, LogicalDirection.Forward)!;
				richTextBlock.Select(pointer, pointer);
				range = provider.GetSelection()[0];
			}
			Assert.AreEqual($"{start} to {start}", GetPositions(provider, range));

			range.ExpandToEnclosingUnit(TextUnit.Word);

			Assert.AreEqual($"{expected}, []", $"{GetPositions(provider, range)}, [{range.GetText(-1)}]");
		}

		// The range's ends, as positions from the start of the document.
		private static string GetPositions(ITextProvider provider, ITextRangeProvider range)
		{
			var document = provider.DocumentRange;
			var start = range.CompareEndpoints(TextPatternRangeEndpoint.Start, document, TextPatternRangeEndpoint.Start);
			var end = range.CompareEndpoints(TextPatternRangeEndpoint.End, document, TextPatternRangeEndpoint.Start);
			return $"{start} to {end}";
		}

		private static async Task<ITextProvider> LoadWordTextAsync(bool fromRun)
		{
			var sut = CreateBlock(fromRun ? "" : "alpha beta gamma");
			if (fromRun)
			{
				sut.Inlines.Clear();
				sut.Inlines.Add(new Run { Text = "alpha beta gamma" });
			}
			await LoadAsync(sut);
			return GetTextProvider(sut);
		}

		// The text pattern reads a LineBreak as "\r\n" (CInlineCollection::GetText with insertNewlines), and line ends
		// in the text as they are.
		[TestMethod]
		[DataRow(LineEnd.TextCrLf)]
		[DataRow(LineEnd.TextLf)]
		[DataRow(LineEnd.LineBreak)]
		public async Task When_TextBlock_TextPattern_GetText_CRLF(LineEnd lineEnd)
		{
			var sut = CreateBlock(lineEnd switch
			{
				LineEnd.TextCrLf => "One\r\nTwo",
				LineEnd.TextLf => "One\nTwo",
				_ => "",
			});
			if (lineEnd == LineEnd.LineBreak)
			{
				sut.Inlines.Clear();
				sut.Inlines.Add(new Run { Text = "One" });
				sut.Inlines.Add(new LineBreak());
				sut.Inlines.Add(new Run { Text = "Two" });
			}

			await LoadAsync(sut);

			var provider = GetTextProvider(sut);
			var text = provider.DocumentRange.GetText(-1);
			var expected = lineEnd switch
			{
				LineEnd.TextCrLf => "One\r\nTwo",
				LineEnd.TextLf => "One\nTwo",
				_ => "One\r\nTwo",
			};
			Assert.AreEqual(Escape(expected), Escape(text), "The text pattern's text");

#if HAS_UNO
			// Uno's TextBlock.Text reads a LineBreak as "\n" (unoplatform/uno#26417).
			if (lineEnd != LineEnd.LineBreak)
#endif
			{
				Assert.AreEqual(Escape(sut.Text), Escape(text), "The text pattern's text against TextBlock.Text");
			}

			// A LineBreak is one character unit, though it reads as two characters; a "\r\n" in the text is two units.
			var afterOne = provider.DocumentRange.Clone();
			var moves = lineEnd == LineEnd.TextCrLf ? 5 : 4;
			Assert.AreEqual(moves, afterOne.MoveEndpointByUnit(TextPatternRangeEndpoint.Start, TextUnit.Character, moves));
			Assert.AreEqual("Two", afterOne.GetText(-1), "After the first word and the line end");
		}

		// CTextAdapter::RangeFromPoint hit-tests the view: a point on a word gives a range inside that word.
		[TestMethod]
		[DataRow(Script.Latin)]
		[DataRow(Script.Hebrew)]
		[DataRow(Script.Mixed)]
		[RequiresScaling(1f)]
		public async Task When_TextBlock_TextPattern_RangeFromPoint(Script script)
		{
			var (first, second) = script switch
			{
				Script.Latin => ("Alpha", "Beta"),
				Script.Hebrew => (Hebrew1, Hebrew2),
				_ => ("Alpha", Hebrew2),
			};
			var flow = script == Script.Hebrew ? FlowDirection.RightToLeft : FlowDirection.LeftToRight;
			var text = first + " " + second;
			var sut = CreateBlock("", flow);
			sut.Inlines.Clear();
			sut.Inlines.Add(new Run { Text = text });
			await LoadAsync(sut);

			// The point is in the root's units, as CTextAdapter::RangeFromPoint takes it (it reverse-transforms the point to
			// the element), which is what BoundsOf gives.
			var provider = GetTextProvider(sut);
			foreach (var (word, start, end) in new[] { (first, 0, first.Length), (second, first.Length + 1, text.Length) })
			{
				var wordRange = RangeOf(provider, start, end, text.Length);
				var rect = BoundsOf(wordRange).Single();
				var hit = provider.RangeFromPoint(new Point(rect.X + rect.Width / 2, rect.Y + rect.Height / 2));

				Assert.IsTrue(hit.CompareEndpoints(TextPatternRangeEndpoint.Start, wordRange, TextPatternRangeEndpoint.Start) >= 0, $"The hit on {word} starts in it");
				Assert.IsTrue(hit.CompareEndpoints(TextPatternRangeEndpoint.Start, wordRange, TextPatternRangeEndpoint.End) < 0, $"The hit on {word} starts before its end");
				Assert.AreEqual(string.Empty, hit.GetText(-1), $"The hit on {word} is a point");
			}
		}

		// Beside or below the text, a point hits the nearest line: its start or end beside it, the point's x below it.
		[TestMethod]
		[DataRow(FlowDirection.LeftToRight)]
		[DataRow(FlowDirection.RightToLeft)]
		[RequiresScaling(1f)]
		public async Task When_TextBlock_TextPattern_RangeFromPoint_Outside(FlowDirection flow)
		{
			var text = flow == FlowDirection.LeftToRight ? "Alpha Beta" : Hebrew1 + " " + Hebrew2;
			var sut = CreateBlock("", flow, width: 300);
			sut.Height = 100;
			sut.TextAlignment = TextAlignment.Center;
			sut.Inlines.Clear();
			sut.Inlines.Add(new Run { Text = text });
			await LoadAsync(sut);

			// In the root's units, as CTextAdapter::RangeFromPoint takes it (it reverse-transforms the point to the element),
			// which is what BoundsOf gives.
			var provider = GetTextProvider(sut);
			var line = BoundsOf(provider.DocumentRange).Single();
			var (leftText, rightText) = flow == FlowDirection.LeftToRight ? ("", text) : (text, "");
			var (beside, below) = (20, line.Height + 30);
			foreach (var (name, point, before) in new[]
			{
				("left", new Point(line.Left - beside, line.Top + line.Height / 2), leftText),
				("right", new Point(line.Right + beside, line.Top + line.Height / 2), rightText),
				("below left", new Point(line.Left - beside, line.Top + below), leftText),
				("below right", new Point(line.Right + beside, line.Top + below), rightText),
			})
			{
				var hit = provider.RangeFromPoint(point);
				Assert.AreEqual(string.Empty, hit.GetText(-1), $"The hit {name} of the text is a point");
				Assert.AreEqual(before, TextBefore(provider, hit), $"The text before the hit {name} of the text");
			}

			// Below the middle: the point's x on the line, between two words.
			var x = line.Left + line.Width / 2;
			var underMiddle = TextBefore(provider, provider.RangeFromPoint(new Point(x, line.Top + below)));
			Assert.AreEqual(TextBefore(provider, provider.RangeFromPoint(new Point(x, line.Top + line.Height / 2))), underMiddle, "Below the text, the point's x on the line");
			Assert.IsTrue(underMiddle.Length > 0 && underMiddle.Length < text.Length, $"Below the middle, inside the text: [{underMiddle}]");
		}

		// Below a block that drops lines (MaxLines), a point is on the hidden text, as a selection drag there selects on into it:
		// the text's end at any x across the block, just below the line shown or further down.
		[TestMethod]
		[DataRow(FlowDirection.LeftToRight, false)]
		[DataRow(FlowDirection.RightToLeft, false)]
		[DataRow(FlowDirection.LeftToRight, true)]
		[DataRow(FlowDirection.RightToLeft, true)]
		[RequiresScaling(1f)]
		public async Task When_TextBlock_TextPattern_RangeFromPoint_Below_Dropped_Lines(FlowDirection flow, bool farBelow)
		{
			var text = flow == FlowDirection.LeftToRight
				? "Alpha Beta Gamma Delta Epsilon"
				: Hebrew1 + " " + Hebrew2 + " " + Hebrew1 + " " + Hebrew2;
			var sut = CreateBlock(text, flow, width: 80);
			sut.MaxLines = 1;
			await LoadAsync(sut);

			var provider = GetTextProvider(sut);
			var bounds = sut.GetAbsoluteBounds();
			var pastEnd = flow == FlowDirection.LeftToRight ? bounds.Right + 10 : bounds.Left - 10;
			var onLine = TextBefore(provider, provider.RangeFromPoint(new Point(pastEnd, bounds.Top + bounds.Height / 2)));
			Assert.IsTrue(onLine.Length > 0 && onLine.Length < text.Length, $"Past the end of the line shown, that line: [{onLine}]");

			var y = farBelow ? bounds.Bottom + 3 * bounds.Height : bounds.Bottom + 10;
			foreach (var (name, x) in new[] { ("left", bounds.Left + 2), ("middle", bounds.Left + bounds.Width / 2), ("right", bounds.Right - 2), ("past the end", pastEnd) })
			{
				Assert.AreEqual(text, TextBefore(provider, provider.RangeFromPoint(new Point(x, y))), $"Below the line shown, at the {name}: the hidden text's end");
			}
		}

		// Below a trimmed single line, a point is on that line at its x (the page node's nearest line): a character of the
		// line, or on the ellipsis the first character it hides (the text's end in WinUI's TextBlock.Text).
		[TestMethod]
		[DataRow(FlowDirection.LeftToRight)]
		[DataRow(FlowDirection.RightToLeft)]
		[RequiresScaling(1f)]
		public async Task When_TextBlock_TextPattern_RangeFromPoint_Below_Trimmed_Line(FlowDirection flow)
		{
			var text = flow == FlowDirection.LeftToRight
				? "Alpha Beta Gamma Delta Epsilon"
				: Hebrew1 + " " + Hebrew2 + " " + Hebrew1 + " " + Hebrew2;
			var sut = CreateBlock(text, flow, width: 80);
			sut.TextWrapping = TextWrapping.NoWrap;
			sut.TextTrimming = TextTrimming.CharacterEllipsis;
			await LoadAsync(sut);

			var provider = GetTextProvider(sut);
			var bounds = sut.GetAbsoluteBounds();
			string At(double x, double y) => TextBefore(provider, provider.RangeFromPoint(new Point(x, y)));
			var (onY, belowY) = (bounds.Top + bounds.Height / 2, bounds.Bottom + 10);
			var middle = bounds.Left + bounds.Width / 2;
			var (start, ellipsis) = flow == FlowDirection.LeftToRight ? (bounds.Left + 2, bounds.Right - 2) : (bounds.Right - 2, bounds.Left + 2);

			var onMiddle = At(middle, onY);
			Assert.IsTrue(onMiddle.Length > 0 && onMiddle.Length < text.Length, $"On the line's middle, inside the text: [{onMiddle}]");
			Assert.AreEqual(onMiddle, At(middle, belowY), "Below the middle, the point's x on the line");
			Assert.AreEqual("", At(start, belowY), "Below the line's start, the text's start");
#if HAS_UNO
			// Uno: one rule for every host, a hit on the ellipsis is the first character it hides, as in a WinUI Run; WinUI's
			// TextBlock.Text hits the text's end there.
			var onEllipsis = At(ellipsis, onY);
			Assert.IsTrue(onEllipsis.Length > onMiddle.Length && onEllipsis.Length < text.Length, $"On the ellipsis, the first character it hides: [{onEllipsis}]");
			Assert.AreEqual(onEllipsis, At(ellipsis, belowY), "Below the ellipsis, the point's x on the line");
#else
			Assert.AreEqual(text, At(ellipsis, belowY), "Below the ellipsis, the text's end");
#endif
		}

		// The document's text before a range's start. A degenerate range at the document's start compares 2 past it on
		// WinUI (the content start's reserved positions), so positions are compared through the text.
		private static string TextBefore(ITextProvider provider, ITextRangeProvider range)
		{
			var before = provider.DocumentRange.Clone();
			before.MoveEndpointByRange(TextPatternRangeEndpoint.End, range, TextPatternRangeEndpoint.Start);
			return before.GetText(-1);
		}

		// A range across a direction change on a line gives one rect per direction run, in logical order, each covering its
		// own characters, even where the two runs touch (a one-letter run).
		[TestMethod]
		[DataRow(FlowDirection.LeftToRight, false)]
		[DataRow(FlowDirection.RightToLeft, false)]
		[DataRow(FlowDirection.LeftToRight, true)]
		[DataRow(FlowDirection.RightToLeft, true)]
		public async Task When_TextBlock_TextPattern_Range_Bounds_Across_Direction_Change(FlowDirection flow, bool oneLetter)
		{
			// [start, split) runs in the block's direction, [split, end) the other way.
			var (text, start, split, end) = flow == FlowDirection.LeftToRight
				? ("Alpha " + (oneLetter ? Hebrew2[..1] : Hebrew2), 4, 6, oneLetter ? 7 : 8)
				: (Hebrew1 + (oneLetter ? " B" : " Beta"), 2, 4, oneLetter ? 5 : 6);
			var sut = CreateBlock("", flow);
			sut.Inlines.Clear();
			sut.Inlines.Add(new Run { Text = text });
			await LoadAsync(sut);

			var provider = GetTextProvider(sut);
			var characters = Enumerable.Range(start, end - start).Select(i => BoundsOf(RangeOf(provider, i, i + 1, text.Length)).Single()).ToArray();
			var rects = BoundsOf(RangeOf(provider, start, end, text.Length));

			Assert.AreEqual(2, rects.Length, $"One rect per direction: {Format(rects)}");
			AssertCovers(rects[0], characters[..(split - start)], "The first segment");
			AssertCovers(rects[1], characters[(split - start)..], "The second segment");
			Assert.AreEqual(characters.Sum(c => c.Width), rects.Sum(r => r.Width), Tolerance, $"The range's characters' width: {Format(rects)}");
		}

		// One rect per direction run of each line, in logical order, each covering its own characters. A space trailing a
		// wrapped line may be in its line's rect or not (WinUI gives it no rect at some scales).
		[TestMethod]
		[DataRow(DirectionRuns.WrapInLeftToRight, true)]
		[DataRow(DirectionRuns.WrapInRightToLeft, true)]
		[DataRow(DirectionRuns.DigitsInHebrew, true)]
		[DataRow(DirectionRuns.DigitsInHebrewRightToLeft, true)]
		[DataRow(DirectionRuns.WrapInLeftToRight, false)]
		[DataRow(DirectionRuns.WrapInRightToLeft, false)]
		[DataRow(DirectionRuns.ThreeRuns, false)]
		[DataRow(DirectionRuns.DigitsInHebrew, false)]
		[DataRow(DirectionRuns.DigitsInHebrewRightToLeft, false)]
		[DataRow(DirectionRuns.DigitsInHebrewWholeLine, false)]
		public async Task When_TextBlock_TextPattern_Range_Bounds_Direction_Runs(DirectionRuns kase, bool fromRun)
			=> await AssertDirectionRuns(kase, fromRun);

		// A range over a whole line of a Run gets one rect per direction run too, as a range over part of it does and as
		// any range of Text content does. WinUI's page node gives the whole line one rect there (1 rect, 53.6 wide, for
		// "ab דה cd"; 1 rect, 50.0 wide, for "אב 12 גד"), as UI Automation's one rect per line allows; it covers the
		// same area, so Uno keeps one rect per run everywhere and this runs on Uno only.
		[TestMethod]
		[PlatformCondition(ConditionMode.Exclude, RuntimeTestPlatforms.WinAppSDK)]
		[DataRow(DirectionRuns.ThreeRuns)]
		[DataRow(DirectionRuns.DigitsInHebrewWholeLine)]
		public async Task When_TextBlock_TextPattern_Range_Bounds_Direction_Runs_Whole_Line_Of_Run(DirectionRuns kase)
			=> await AssertDirectionRuns(kase, fromRun: true);

		private static async Task AssertDirectionRuns(DirectionRuns kase, bool fromRun)
		{
			// Each segment lists the characters its rect covers; a trailing space is left out of them.
			var (text, flow, width, start, end, segments) = kase switch
			{
				DirectionRuns.WrapInLeftToRight => (Hebrew1 + " " + Hebrew2, FlowDirection.LeftToRight, WidthOf(Hebrew1) + 2, 0, 7, new[] { (0, 3), (4, 7) }),
				DirectionRuns.WrapInRightToLeft => ("Alpha Beta", FlowDirection.RightToLeft, WidthOf("Alpha") + 2, 0, 10, new[] { (0, 5), (6, 10) }),
				DirectionRuns.ThreeRuns => ("ab " + Hebrew2[..2] + " cd", FlowDirection.LeftToRight, double.NaN, 0, 8, new[] { (0, 3), (3, 5), (5, 8) }),
				DirectionRuns.DigitsInHebrew => (Hebrew1[..2] + " 12 " + Hebrew2[..2], FlowDirection.LeftToRight, double.NaN, 1, 4, new[] { (1, 3), (3, 4) }),
				DirectionRuns.DigitsInHebrewWholeLine => (Hebrew1[..2] + " 12 " + Hebrew2[..2], FlowDirection.LeftToRight, double.NaN, 0, 8, new[] { (0, 3), (3, 5), (5, 8) }),
				_ => (Hebrew1[..2] + " 12 " + Hebrew2[..2], FlowDirection.RightToLeft, double.NaN, 1, 4, new[] { (1, 3), (3, 4) }),
			};
			var sut = CreateBlock(fromRun ? "" : text, flow, width);
			if (fromRun)
			{
				sut.Inlines.Clear();
				sut.Inlines.Add(new Run { Text = text });
			}
			await LoadAsync(sut);

			var provider = GetTextProvider(sut);
			var rects = BoundsOf(RangeOf(provider, start, end, text.Length));
			var space = WidthOf("a b") - WidthOf("ab");

			Assert.AreEqual(segments.Length, rects.Length, $"One rect per direction run of each line: {Format(rects)}");
			for (var i = 0; i < segments.Length; i++)
			{
				var (from, to) = segments[i];
				var characters = Enumerable.Range(from, to - from).Select(c => BoundsOf(RangeOf(provider, c, c + 1, text.Length)).Single()).ToArray();
				var what = $"Rect {i} over [{from}, {to})";
				Assert.IsTrue(rects[i].Left <= characters.Min(c => c.Left) + Tolerance, $"{what}'s left: {Format(new[] { rects[i] })} over {Format(characters)}");
				Assert.IsTrue(rects[i].Right >= characters.Max(c => c.Right) - Tolerance, $"{what}'s right: {Format(new[] { rects[i] })} over {Format(characters)}");
				Assert.AreEqual(characters.Max(c => c.Right) - characters.Min(c => c.Left), rects[i].Width, space + Tolerance, $"{what}'s width: {Format(new[] { rects[i] })} over {Format(characters)}");
			}
		}

		private static void AssertCovers(Rect actual, Rect[] characters, string what)
		{
			Assert.AreEqual(characters.Min(c => c.Left), actual.Left, Tolerance, $"{what}'s left: {Format(new[] { actual })} over {Format(characters)}");
			Assert.AreEqual(characters.Max(c => c.Right), actual.Right, Tolerance, $"{what}'s right: {Format(new[] { actual })} over {Format(characters)}");
		}

		// CTextAdapter::GetSelection reads a TextBlock's selection through its selection pointers.
		[TestMethod]
		public async Task When_TextBlock_TextPattern_GetSelection()
		{
			var run = new Run { Text = "Hello world" };
			var sut = CreateBlock("");
			sut.Inlines.Clear();
			sut.Inlines.Add(run);
			await LoadAsync(sut);
			var provider = GetTextProvider(sut);

			// WinUI returns no array without a selection; Uno returns an empty one.
			Assert.AreEqual(0, provider.GetSelection()?.Length ?? 0, "A TextBlock that doesn't select");

			sut.IsTextSelectionEnabled = true;
			await UITestHelper.WaitForRender();
			sut.Select(run.ContentStart!.GetPositionAtOffset(6, LogicalDirection.Forward)!, run.ContentEnd!);
			var selection = GetTextProvider(sut).GetSelection();
			Assert.AreEqual(1, selection?.Length ?? 0, "The selection's range");
			Assert.AreEqual("world", selection![0].GetText(-1));
		}

		// CTextAdapter::GetSupportedTextSelection: Single once the block selects (CTextBlock::GetSelectionManager), and a
		// range's Select selects through it (TextRangeAdapter::Select).
		[TestMethod]
		public async Task When_TextBlock_TextPattern_Supports_Selection()
		{
			var sut = CreateBlock("Hello world");
			await LoadAsync(sut);
			Assert.AreEqual(SupportedTextSelection.None, GetTextProvider(sut).SupportedTextSelection, "A TextBlock that doesn't select");

			sut.IsTextSelectionEnabled = true;
			await UITestHelper.WaitForRender();
			var provider = GetTextProvider(sut);
			Assert.AreEqual(SupportedTextSelection.Single, provider.SupportedTextSelection, "A selectable TextBlock");

			var range = provider.DocumentRange;
			range.MoveEndpointByUnit(TextPatternRangeEndpoint.Start, TextUnit.Character, 6);
			range.Select();
			Assert.AreEqual("world", sut.SelectedText);
		}

		private static string Escape(string text) => text.Replace("\r", "\\r").Replace("\n", "\\n");
	}
}
