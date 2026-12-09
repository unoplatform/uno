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
	[PlatformCondition(ConditionMode.Include, RuntimeTestPlatforms.SkiaWin32)] // Needs a Hebrew fallback font.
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
}
