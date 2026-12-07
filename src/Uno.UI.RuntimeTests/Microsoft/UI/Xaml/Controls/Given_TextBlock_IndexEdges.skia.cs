#nullable enable

using System;
using System.Threading.Tasks;
using Microsoft.UI.Text;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Documents;
using MUXControlsTestApp.Utilities;
using Uno.UI.RuntimeTests.Helpers;
using static Private.Infrastructure.TestServices;

namespace Uno.UI.RuntimeTests.Tests.Windows_UI_Xaml_Controls;

/// <summary>
/// The rect of an index at an end of the text, and of each character, where the text engine draws them. Many features
/// read a caret's position from it (scrolling the caret into view, the IME rect, selection grippers, the selection's
/// ends), so in right-to-left text an index placed at the wrong end of the line sends them to the wrong side.
/// </summary>
[TestClass]
[RunsOnUIThread]
public class Given_TextBlock_IndexEdges
{
	// WinUI (TextPointer.GetCharacterRect, forward): index 0 of "שלום עולם" is at the line's right end in a left-to-right
	// TextBlock (93.1 of 93.1) and in a right-to-left one, and index 0 of a mixed line at its first character's leading edge.
	[TestMethod]
	[GitHubWorkItem("https://github.com/unoplatform/uno/issues/27359")]
	[DataRow("שלום עולם", false)]
	[DataRow("שלום עולם", true)]
	[DataRow("שלום abc", false)]
	[DataRow("שלום abc", true)]
	[DataRow("abc שלום", false)]
	[DataRow("abc שלום", true)]
	[DataRow("abc def", false)]
	[DataRow("abc def", true)]
	[DataRow("12 (34)", false)]
	[DataRow("12 (34)", true)]
	[DataRow("مرحبا بالعالم", false)]
	[DataRow("مرحبا بالعالم", true)]
	public async Task When_Index_Is_At_An_End_Its_Rect_Is_Where_The_Caret_Is(string text, bool rightToLeft)
	{
		var block = new TextBlock
		{
			Text = text,
			FontSize = 20,
			FlowDirection = rightToLeft ? FlowDirection.RightToLeft : FlowDirection.LeftToRight,
			HorizontalAlignment = HorizontalAlignment.Left,
		};
		WindowHelper.WindowContent = block;
		try
		{
			await WindowHelper.WaitForLoaded(block);
			await WindowHelper.WaitForIdle();
			var parsed = block.ParsedText;
			var line = parsed.GetVisualLine(0).Bounds;

			// The caret of index 0 is drawn on the first character's leading edge.
			Assert.AreEqual(parsed.GetGeometryPosition(0).CaretRect.X, parsed.GetRectForIndex(0).X, 0.01, "index 0");

			// The caret after the last character, on its trailing edge.
			var last = parsed.GetGeometryPosition(text.Length - 1);
			var lastIsRightToLeft = (last.Kind & TextGeometryPositionKind.RightToLeft) != 0;
			Assert.AreEqual(lastIsRightToLeft ? last.CharacterRect.Left : last.CharacterRect.Right, parsed.GetRectForIndex(text.Length).X, 0.01, "the end");

			// Every character lies within its line.
			for (var i = 0; i < text.Length; i++)
			{
				var rect = parsed.GetRectForIndex(i);
				Assert.IsTrue(rect.Left >= line.Left - 0.01 && rect.Right <= line.Right + 0.01, $"character {i} at {rect.Left}..{rect.Right}, the line at {line.Left}..{line.Right}");
			}

			if (text is "שלום עולם" or "مرحبا بالعالم")
			{
				Assert.AreEqual(line.Right, parsed.GetRectForIndex(0).X, 0.5, "a right-to-left line starts at its right end");
				Assert.AreEqual(line.Left, parsed.GetRectForIndex(text.Length).X, 0.5, "and ends at its left end");
			}
		}
		finally
		{
			WindowHelper.WindowContent = null;
		}
	}

	// The bounds of a range over a whole line (what UI Automation reports for it) span the line, whichever way the line runs.
	[TestMethod]
	[RequiresScaling(1f)]
	[GitHubWorkItem("https://github.com/unoplatform/uno/issues/27359")]
	[DataRow("שלום עולם", false)]
	[DataRow("שלום עולם", true)]
	[DataRow("abc def", false)]
	[DataRow("abc def", true)]
	public async Task When_A_Range_Covers_A_Whole_Line_Its_Bounds_Span_The_Line(string text, bool rightToLeftBox)
	{
		var box = new RichEditBox
		{
			Width = 260,
			FontSize = 20,
			FlowDirection = rightToLeftBox ? FlowDirection.RightToLeft : FlowDirection.LeftToRight,
		};
		box.Document.SetText(TextSetOptions.None, text);
		WindowHelper.WindowContent = box;
		try
		{
			await WindowHelper.WaitForLoaded(box);
			await WindowHelper.WaitForIdle();
			var lineWidth = box.FindVisualChildByType<TextBlock>().ParsedText.GetVisualLine(0).Bounds.Width;

			Assert.IsTrue(box.TryGetAccessibilityRangeBounds(0, text.Length, out var bounds), "the range has bounds");

			Assert.AreEqual(lineWidth, bounds.Width, 1, "the range's width");
		}
		finally
		{
			WindowHelper.WindowContent = null;
		}
	}

	// A user's view: an editor with a line too long for it, the caret put at the line's end, then back at its start (Home).
	// The editor scrolls to show the caret, as WinUI does once it has focus: a Hebrew line starts at its right end (the
	// largest offset in a left-to-right box, 0 in a right-to-left one, whose offset counts from the right), a Latin one at its
	// left end. WinUI, focused at the start of a long line in a 260-wide left-to-right RichEditBox: Hebrew 409 of 409,
	// Latin 0 of 454.
	[TestMethod]
	[RequiresScaling(1f)]
	[GitHubWorkItem("https://github.com/unoplatform/uno/issues/27359")]
	[DataRow("TextBox", false, true)]
	[DataRow("TextBox", false, false)]
	[DataRow("RichEditBox", false, true)]
	[DataRow("RichEditBox", false, false)]
	public async Task When_Caret_Moves_To_An_End_Of_A_Long_Line_The_Editor_Scrolls_To_It(string control, bool rightToLeftBox, bool hebrew)
	{
		var text = hebrew
			? "שלום עולם זה טקסט ארוך בעברית שאינו נכנס בשורה אחת של התיבה בכלל"
			: "The quick brown fox jumps over the lazy dog, again and again, until the end";
		Control box = control == "TextBox"
			? new TextBox { Text = text, Width = 260, FontSize = 20 }
			: new RichEditBox { Width = 260, FontSize = 20, TextWrapping = TextWrapping.NoWrap };
		box.FlowDirection = rightToLeftBox ? FlowDirection.RightToLeft : FlowDirection.LeftToRight;
		if (box is RichEditBox richEditBox)
		{
			richEditBox.Document.SetText(TextSetOptions.None, text);
		}
		WindowHelper.WindowContent = box;
		try
		{
			await WindowHelper.WaitForLoaded(box);
			box.Focus(FocusState.Programmatic);
			await WindowHelper.WaitForIdle();
			var scrollViewer = box.FindVisualChildByType<ScrollViewer>();
			await WaitForScrollToSettle(scrollViewer);
			Assert.IsTrue(scrollViewer.ScrollableWidth > 100, "the line doesn't fit");

			// The offset that shows the line's right end, and the one that shows its left end (2: the line's own inset).
			var right = rightToLeftBox ? 0 : scrollViewer.ScrollableWidth;
			var left = rightToLeftBox ? scrollViewer.ScrollableWidth : 0;

			Select(text.Length);
			await WaitForScrollToSettle(scrollViewer);
			Assert.AreEqual(hebrew ? left : right, scrollViewer.HorizontalOffset, 2, "at the end of the line");

			Select(0);
			await WaitForScrollToSettle(scrollViewer);
			Assert.AreEqual(hebrew ? right : left, scrollViewer.HorizontalOffset, 2, "at the start of the line");
		}
		finally
		{
			WindowHelper.WindowContent = null;
		}

		void Select(int index)
		{
			if (box is RichEditBox reb)
			{
				reb.Document.Selection.SetRange(index, index);
			}
			else
			{
				((TextBox)box).Select(index, 0);
			}
		}
	}

	// Until the offset has held for a few frames: an animated scroll has ended.
	private static async Task WaitForScrollToSettle(ScrollViewer scrollViewer)
	{
		var (offset, still) = (double.NaN, 0);
		for (var frame = 0; frame < 200 && still < 5; frame++)
		{
			await UITestHelper.WaitForRender();
			still = scrollViewer.HorizontalOffset == offset ? still + 1 : 0;
			offset = scrollViewer.HorizontalOffset;
		}
		Assert.IsTrue(still >= 5, "the scroll settled");
	}
}
