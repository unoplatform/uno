using System;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.UI;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Documents;
using Microsoft.UI.Xaml.Media;
using Uno.UI.RuntimeTests.Helpers;
using Windows.Foundation;
using static Private.Infrastructure.TestServices;
using static Uno.UI.RuntimeTests.Helpers.TextInkHelper;

#nullable enable

namespace Uno.UI.RuntimeTests.Tests.Windows_UI_Xaml_Controls;

public partial class Given_TextTrimming_MixedDirection
{
	[TestMethod]
	[PlatformCondition(ConditionMode.Include, RuntimeTestPlatforms.Win32)] // Needs a Hebrew fallback font.
	[DataRow("he-latin", FlowDirection.RightToLeft, 160)]
	[DataRow("latin", FlowDirection.RightToLeft, 120)]
	[DataRow("hebrew", FlowDirection.RightToLeft, 100)]
	[DataRow("latin-he", FlowDirection.LeftToRight, 140)]
	public async Task When_Trimmed_Geometry_Follows_Ellipsis(string content, FlowDirection flowDirection, int width)
	{
		// The text's geometry agrees with the drawing: the caret where the text is cut sits between the cut text and the
		// ellipsis, a hit on the ellipsis gives an index in the text it stands for, and the selection of the last visible
		// characters ends beside it.
		var sut = TextBlockOf(content, useText: true, flowDirection, content == "latin" ? TextReadingOrder.UseFlowDirection : TextReadingOrder.DetectFromContent, TextTrimming.CharacterEllipsis, width);
		sut.IsTextSelectionEnabled = true;
		sut.SelectionHighlightColor = new SolidColorBrush(Colors.Yellow);
		try
		{
			var (host, bitmap) = await Show(sut);
			var scale = bitmap.Width / 340.0;
			var (ellipsis, _) = FindEllipsis(bitmap, 0, bitmap.Height - 1);
			var left = ellipsis.Min / scale;
			var right = (ellipsis.Max + 1) / scale;

			// The element's own x runs from its right edge when it's right to left; the screenshot's from the host's left.
			var mirrored = flowDirection == FlowDirection.RightToLeft;
			double ToHost(double x) => mirrored ? width - x : x;

			var line = ((UnicodeText)sut.ParsedText).GetLineForTests(0);
			Assert.IsTrue(line.HasEllipsis, "The line should be trimmed");
			var cut = line.Clusters.Single(c => c.End == line.End && c.Start < c.End && c.Start > 0).Start;
			var view = sut.LayoutView;
			var lineBounds = view.GetVisualLine(0).Bounds;
			var y = lineBounds.Top + lineBounds.Height / 2;

			var caret = view.GetCaretRect(cut, 1);
			var caretX = ToHost(caret.Left + caret.Width / 2);
			var distance = Math.Min(Math.Abs(caretX - left), Math.Abs(caretX - right));
			Assert.IsTrue(distance < 3, $"The caret at the cut ({cut}, x {caretX:0.0}) should touch the ellipsis ({left:0.0}..{right:0.0})");
			var caretOnLeft = Math.Abs(caretX - left) < Math.Abs(caretX - right);

			var middle = (left + right) / 2;
			var hit = view.GetIndexAt(new Point(mirrored ? width - middle : middle, y), false, true);
			Assert.IsTrue(hit >= cut && hit <= sut.Text.Length, $"A hit on the ellipsis should give an index the ellipsis stands for ({cut}..{sut.Text.Length}), not {hit}");

			sut.Focus(FocusState.Programmatic);
			sut.Selection = new TextBlock.Range(cut - 3, cut);
			bitmap = await Capture(host);
			var highlight = DrawnX(bitmap, Colors.Yellow);
			var edge = (caretOnLeft ? highlight.Max + 1 : highlight.Min) / scale;
			Assert.AreEqual(caretOnLeft ? left : right, edge, 3, $"The selection of the last visible characters ({highlight}) should end beside the ellipsis ({ellipsis})");
		}
		finally
		{
			WindowHelper.WindowContent = null;
		}
	}

	private static UnicodeText.LineForTests MeasuredLine(TextBlock textBlock, double width)
	{
		textBlock.Measure(new Size(width, double.PositiveInfinity));
		return ((UnicodeText)textBlock.ParsedText).GetLineForTests(0);
	}

	[TestMethod]
	[DataRow("Supercalifragilistic.pdf", 150)]
	[DataRow("alpha beta gamma", 40)]
	[DataRow("   Supercalifragilistic.pdf", 150)]
	public async Task When_First_Word_Does_Not_Fit_Then_Line_Keeps_What_Fits(string text, int width)
	{
		// WordEllipsis keeps the clusters CharacterEllipsis keeps: the most that fit with the ellipsis, more than one here.
		var word = new TextBlock { Text = text, FontSize = 20, TextTrimming = TextTrimming.WordEllipsis };
		var character = new TextBlock { Text = text, FontSize = 20, TextTrimming = TextTrimming.CharacterEllipsis };
		await UITestHelper.Load(new StackPanel { Children = { word, character } });

		var wordLine = MeasuredLine(word, width);
		var characterLine = MeasuredLine(character, width);
		Assert.IsTrue(wordLine.HasEllipsis, "The line should be trimmed");
		Assert.IsTrue(wordLine.Width <= width, $"The trimmed line ({wordLine.Width}) should fit {width}");
		CollectionAssert.AreEqual(
			characterLine.Clusters.Select(c => (c.Start, c.End)).ToArray(),
			wordLine.Clusters.Select(c => (c.Start, c.End)).ToArray(),
			"WordEllipsis should keep the clusters CharacterEllipsis keeps");
		Assert.IsTrue(wordLine.Clusters.Count(c => c.Start < c.End) > 2, "More than the first cluster should fit");
	}

	[TestMethod]
	public async Task When_First_Word_Remeasured_Near_Width()
	{
		// A layout is reused for the widths it was found to hold at, and the cut inside a word now depends on the width:
		// each width gives what a fresh layout at that width gives.
		var sut = new TextBlock { Text = "Supercalifragilistic.pdf", FontSize = 20, TextTrimming = TextTrimming.WordEllipsis };
		var panel = new StackPanel { Children = { sut } };
		try
		{
			await UITestHelper.Load(panel);
			foreach (var width in new[] { 150.0, 149, 151, 140, 160, 300, 150, 40, 41, 10, 150 })
			{
				var line = MeasuredLine(sut, width);
				var fresh = new TextBlock { Text = sut.Text, FontSize = 20, TextTrimming = TextTrimming.WordEllipsis };
				panel.Children.Add(fresh);
				var expected = MeasuredLine(fresh, width);
				Assert.AreEqual(expected.End, line.End, $"At {width}");
				Assert.AreEqual(expected.HasEllipsis, line.HasEllipsis, $"At {width}");
				Assert.AreEqual(expected.Clusters.Length, line.Clusters.Length, $"At {width}");
			}
		}
		finally
		{
			WindowHelper.WindowContent = null;
		}
	}

	[TestMethod]
	[PlatformSensitive]
	[DataRow(38)]
	[DataRow(60)]
	public async Task When_Object_First_On_Trimmed_Line_Then_It_Stays_Whole(int width)
	{
		// The object is the line's first word: kept whole with the ellipsis after it, and no letter of the long word after
		// it, whether or not the object fits with the ellipsis.
		var sut = new RichTextBlock { Width = width, FontSize = 20, TextTrimming = TextTrimming.WordEllipsis, TextWrapping = TextWrapping.NoWrap };
		sut.Blocks.Add(new Paragraph
		{
			Inlines =
			{
				new InlineUIContainer { Child = new Border { Width = 30, Height = 14, Background = new SolidColorBrush(Colors.Red) } },
				new Run { Text = "Supercalifragilistic", Foreground = new SolidColorBrush(Text) },
			},
		});
		try
		{
			var (_, bitmap) = await Show(sut);
			var scale = bitmap.Width / 340.0;
			var red = DrawnX(bitmap, Colors.Red);
			Assert.AreEqual(30 * scale, red.Max - red.Min + 1, 2 * scale, $"The object should be drawn whole ({red})");
			var (ellipsis, middle) = FindEllipsis(bitmap, 0, bitmap.Height - 1);
			Assert.IsTrue(ellipsis.Min > red.Max, $"The ellipsis ({ellipsis}) should follow the object ({red})");
			Assert.AreEqual(0, LetterColumns(bitmap, Text, 0, middle).Count(x => x > red.Max), "No letter should follow the object");
		}
		finally
		{
			WindowHelper.WindowContent = null;
		}
	}
}
