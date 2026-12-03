#nullable enable

using System;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.UI.Text;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Documents;
using MUXControlsTestApp.Utilities;
using Uno.UI.RuntimeTests.Helpers;
using Uno.UI.DevTools.Input;
using Windows.Foundation;
using Windows.UI.Input.Preview.Injection;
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
	// left end. WinUI, focused at the start of a long line in a 260-wide RichEditBox: Hebrew 409 of 409 left to right, 0 of
	// 409 right to left; Latin 0 of 454 left to right, 454 of 454 right to left.
	[TestMethod]
	[RequiresScaling(1f)]
	[GitHubWorkItem("https://github.com/unoplatform/uno/issues/27359")]
	[DataRow("TextBox", false, true)]
	[DataRow("TextBox", true, true)]
	[DataRow("TextBox", false, false)]
	[DataRow("TextBox", true, false)]
	[DataRow("RichEditBox", false, true)]
	[DataRow("RichEditBox", true, true)]
	[DataRow("RichEditBox", false, false)]
	[DataRow("RichEditBox", true, false)]
	public Task When_Caret_Moves_To_An_End_Of_A_Long_Line_The_Editor_Scrolls_To_It(string control, bool rightToLeftBox, bool hebrew)
		=> CheckEndsScrolledIntoView(control, rightToLeftBox, hebrew, otherDirectionScrollViewer: false, scrollIntoView: false);

	// ITextRange.ScrollIntoView reads the same rects and compares them with the same offset.
	[TestMethod]
	[RequiresScaling(1f)]
	[GitHubWorkItem("https://github.com/unoplatform/uno/issues/27359")]
	[DataRow(false, true)]
	[DataRow(true, true)]
	[DataRow(false, false)]
	[DataRow(true, false)]
	public Task When_Range_At_An_End_Is_Scrolled_Into_View_The_RichEditBox_Shows_It(bool rightToLeftBox, bool hebrew)
		=> CheckEndsScrolledIntoView("RichEditBox", rightToLeftBox, hebrew, otherDirectionScrollViewer: false, scrollIntoView: true);

	// A template can give the editor's ScrollViewer the other direction than the box. The caret still scrolls into view: the
	// scroll follows the flow-direction mirrors applied between the text and the ScrollViewer.
	[TestMethod]
	[RequiresScaling(1f)]
	[GitHubWorkItem("https://github.com/unoplatform/uno/issues/27359")]
	[DataRow("TextBox", false, true)]
	[DataRow("TextBox", true, true)]
	[DataRow("TextBox", false, false)]
	[DataRow("TextBox", true, false)]
	[DataRow("RichEditBox", false, true)]
	[DataRow("RichEditBox", true, true)]
	[DataRow("RichEditBox", false, false)]
	[DataRow("RichEditBox", true, false)]
	public Task When_The_ScrollViewer_Has_The_Other_Direction_The_Caret_Still_Scrolls_To_An_End(string control, bool rightToLeftBox, bool hebrew)
		=> CheckEndsScrolledIntoView(control, rightToLeftBox, hebrew, otherDirectionScrollViewer: true, scrollIntoView: false);

	// Each way of moving the caret or a selection to an end of a long line leaves it drawn in view, judged by the ink of the
	// red highlight and the glyph under it, not by offsets: End, Home, typing at either end, a range at either end, and
	// ITextRange.ScrollIntoView. An app's template can give the ScrollViewer the other direction than the box. The Latin-first
	// mixed line starts with a left-to-right run that its paragraph may lay out either way.
	[TestMethod]
	[RequiresScaling(1f)]
	[GitHubWorkItem("https://github.com/unoplatform/uno/issues/27359")]
	[PlatformCondition(ConditionMode.Exclude, RuntimeTestPlatforms.WinAppSDK)]
	[DataRow("TextBox", false, "Latin", false)]
	[DataRow("TextBox", true, "Latin", false)]
	[DataRow("TextBox", false, "Mixed", false)]
	[DataRow("TextBox", true, "Mixed", false)]
	[DataRow("TextBox", false, "Latin", true)]
	[DataRow("TextBox", true, "Latin", true)]
	[DataRow("TextBox", false, "Mixed", true)]
	[DataRow("TextBox", true, "Mixed", true)]
	[DataRow("RichEditBox", false, "Latin", false)]
	[DataRow("RichEditBox", true, "Latin", false)]
	[DataRow("RichEditBox", false, "Mixed", false)]
	[DataRow("RichEditBox", true, "Mixed", false)]
	[DataRow("RichEditBox", false, "Latin", true)]
	[DataRow("RichEditBox", true, "Latin", true)]
	[DataRow("RichEditBox", false, "Mixed", true)]
	[DataRow("RichEditBox", true, "Mixed", true)]
	[DataRow("PasswordBox", false, "Latin", false)]
	[DataRow("PasswordBox", true, "Latin", false)]
	[DataRow("PasswordBox", false, "Mixed", false)]
	[DataRow("PasswordBox", true, "Mixed", false)]
	[DataRow("PasswordBox", false, "Latin", true)]
	[DataRow("PasswordBox", true, "Latin", true)]
	[DataRow("PasswordBox", false, "Mixed", true)]
	[DataRow("PasswordBox", true, "Mixed", true)]
	public Task When_Caret_Or_Selection_Moves_To_An_End_It_Is_Drawn_In_View(string control, bool rightToLeftBox, string kind, bool otherDirectionScrollViewer)
		=> CheckEndsDrawnInView(control, rightToLeftBox, kind, otherDirectionScrollViewer ? () => OtherDirectionTemplate(control, rightToLeftBox) : null);

	// A template can give the ScrollViewer's presenter the other direction. The scroll offset is the text's position in the
	// presenter's own space, which that mirror maps onto itself, so the selected end still comes into view.
	[TestMethod]
	[RequiresScaling(1f)]
	[GitHubWorkItem("https://github.com/unoplatform/uno/issues/27359")]
	[PlatformCondition(ConditionMode.Exclude, RuntimeTestPlatforms.WinAppSDK)]
	[DataRow("TextBox", false)]
	[DataRow("TextBox", true)]
	[DataRow("RichEditBox", false)]
	[DataRow("RichEditBox", true)]
	public Task When_The_ScrollContentPresenter_Has_The_Other_Direction_The_Selected_End_Is_Drawn_In_View(string control, bool rightToLeftBox)
		=> CheckEndsDrawnInView(control, rightToLeftBox, "Latin", () => OtherDirectionPresenterTemplate(control, rightToLeftBox));

	private static async Task CheckEndsDrawnInView(string control, bool rightToLeftBox, string kind, Func<ControlTemplate>? template)
	{
		var text = kind == "Latin"
			? "The quick brown fox jumps over the lazy dog, again and again, until the end"
			: "Hello שלום עולם world again זה טקסט ארוך and more text at the end";
		var outOfView = new System.Collections.Generic.List<string>();
		foreach (var step in new[] { "End", "Home", "TypeEnd", "TypeHome", "RangeStart", "RangeEnd", "ScrollIntoViewStart", "ScrollIntoViewEnd" })
		{
			if ((step.StartsWith("ScrollIntoView", StringComparison.Ordinal) && control != "RichEditBox")
				|| (step.StartsWith("Range", StringComparison.Ordinal) && control == "PasswordBox"))
			{
				continue;
			}

			var red = new Microsoft.UI.Xaml.Media.SolidColorBrush(Microsoft.UI.Colors.Red);
			Control box = control switch
			{
				"TextBox" => new TextBox { Text = text, SelectionHighlightColor = red, IsSpellCheckEnabled = false },
				"RichEditBox" => new RichEditBox { SelectionHighlightColor = red, IsSpellCheckEnabled = false },
				_ => new PasswordBox { Password = text, SelectionHighlightColor = red, PasswordRevealMode = PasswordRevealMode.Visible },
			};
			(box.Width, box.FontSize, box.FlowDirection) = (200, 20, rightToLeftBox ? FlowDirection.RightToLeft : FlowDirection.LeftToRight);
			if (box is RichEditBox richEditBox)
			{
				richEditBox.TextWrapping = TextWrapping.NoWrap;
				richEditBox.Document.SetText(TextSetOptions.None, text);
			}
			if (template is not null)
			{
				box.Template = template();
			}
			WindowHelper.WindowContent = new StackPanel { Width = 400, FlowDirection = FlowDirection.LeftToRight, Children = { box } };
			try
			{
				await WindowHelper.WaitForLoaded(box);
				var scrollViewer = box.FindVisualChildByType<ScrollViewer>();
				box.Focus(FocusState.Programmatic);
				await WaitForScrollToSettle(scrollViewer);
				var atEnd = step.EndsWith("End", StringComparison.Ordinal);
				if (step is "End" or "Home" or "TypeEnd" or "TypeHome")
				{
					await PressKey(atEnd ? "_end" : "_home");
					await WaitForScrollToSettle(scrollViewer);
					if (step.StartsWith("Type", StringComparison.Ordinal))
					{
						await KeyboardHelper.InputText("abcdefghijklmn", box);
						await WaitForScrollToSettle(scrollViewer);
					}

					// The character before the caret (after it at the start), selected with the keyboard.
					var beside = atEnd || step == "TypeHome" ? "_left" : "_right";
					await KeyboardHelper.PressKeySequence($"$d$_shift#$d${beside}#$u${beside}#$u$_shift", box);
				}
				else
				{
					var (start, end) = atEnd ? (text.Length - 10, text.Length) : (0, 10);
					if (box is TextBox textBox)
					{
						textBox.Select(start, end - start);
					}
					else
					{
						((RichEditBox)box).Document.Selection.SetRange(start, end);
					}
					if (step.StartsWith("ScrollIntoView", StringComparison.Ordinal))
					{
						await WaitForScrollToSettle(scrollViewer);
						scrollViewer.ChangeView(scrollViewer.HorizontalOffset > scrollViewer.ScrollableWidth / 2 ? 0 : scrollViewer.ScrollableWidth, null, null, disableAnimation: true);
						await WaitForScrollToSettle(scrollViewer);
						((RichEditBox)box).Document.GetRange(start, end).ScrollIntoView(atEnd ? PointOptions.None : PointOptions.Start);
					}
				}
				await WaitForScrollToSettle(scrollViewer);

				var (columns, glyph) = await HighlightInk(box);
				if (columns < 5 || glyph == 0)
				{
					outOfView.Add($"{step}: {columns} red columns, {glyph} glyph pixels at offset {scrollViewer.HorizontalOffset:0} of {scrollViewer.ScrollableWidth:0}");
				}
			}
			finally
			{
				WindowHelper.WindowContent = null;
				await WindowHelper.WaitForIdle();
			}

			Task PressKey(string key) => KeyboardHelper.PressKeySequence($"$d${key}#$u${key}", box);
		}

		Assert.AreEqual(0, outOfView.Count, "out of view: " + string.Join("; ", outOfView));
	}

	// The template's ScrollViewer given the other direction from code once the box is shown. The text has its own direction,
	// so it keeps the mirror it was arranged with until it is arranged again; the scroll follows the mirror that is drawn,
	// so the selected character at either end is in view.
	[TestMethod]
	[RequiresScaling(1f)]
	[GitHubWorkItem("https://github.com/unoplatform/uno/issues/27359")]
	[PlatformCondition(ConditionMode.Exclude, RuntimeTestPlatforms.WinAppSDK)]
	[DataRow("TextBox", false)]
	[DataRow("TextBox", true)]
	[DataRow("RichEditBox", false)]
	[DataRow("RichEditBox", true)]
	public async Task When_The_ScrollViewer_Direction_Is_Set_From_Code_After_Load_The_Selected_End_Is_Drawn_In_View(string control, bool rightToLeftBox)
	{
		var text = "The quick brown fox jumps over the lazy dog, again and again, until the end";
		var outOfView = new System.Collections.Generic.List<string>();
		foreach (var atEnd in new[] { true, false })
		{
			var red = new Microsoft.UI.Xaml.Media.SolidColorBrush(Microsoft.UI.Colors.Red);
			Control box = control == "TextBox"
				? new TextBox { Text = text, SelectionHighlightColor = red, IsSpellCheckEnabled = false }
				: new RichEditBox { SelectionHighlightColor = red, IsSpellCheckEnabled = false, TextWrapping = TextWrapping.NoWrap };
			(box.Width, box.FontSize, box.FlowDirection) = (200, 20, rightToLeftBox ? FlowDirection.RightToLeft : FlowDirection.LeftToRight);
			if (box is RichEditBox richEditBox)
			{
				richEditBox.Document.SetText(TextSetOptions.None, text);
			}
			WindowHelper.WindowContent = new StackPanel { Width = 400, FlowDirection = FlowDirection.LeftToRight, Children = { box } };
			try
			{
				await WindowHelper.WaitForLoaded(box);
				var scrollViewer = box.FindVisualChildByType<ScrollViewer>();
				scrollViewer.FlowDirection = rightToLeftBox ? FlowDirection.LeftToRight : FlowDirection.RightToLeft;
				await WindowHelper.WaitForIdle();

				// The state this row needs (https://github.com/unoplatform/uno/issues/27360):
				// the block still draws with the mirror of the old direction.
				var block = scrollViewer.FindVisualChildByType<TextBlock>();
				Assert.AreNotEqual(!block.GetFlowDirectionTransform().IsIdentity, block.IsFlowDirectionMirrorApplied, "the text keeps its old mirror");
				box.Focus(FocusState.Programmatic);
				await WaitForScrollToSettle(scrollViewer);

				var (key, beside) = atEnd ? ("_end", "_left") : ("_home", "_right");
				await KeyboardHelper.PressKeySequence($"$d${key}#$u${key}", box);
				await WaitForScrollToSettle(scrollViewer);
				await KeyboardHelper.PressKeySequence($"$d$_shift#$d${beside}#$u${beside}#$u$_shift", box);
				await WaitForScrollToSettle(scrollViewer);

				var (columns, glyph) = await HighlightInk(box);
				if (columns < 5 || glyph == 0)
				{
					outOfView.Add($"{(atEnd ? "End" : "Home")}: {columns} red columns, {glyph} glyph pixels at offset {scrollViewer.HorizontalOffset:0} of {scrollViewer.ScrollableWidth:0}");
				}
			}
			finally
			{
				WindowHelper.WindowContent = null;
				await WindowHelper.WaitForIdle();
			}
		}

		Assert.AreEqual(0, outOfView.Count, "out of view: " + string.Join("; ", outOfView));
	}

	// The caret moved by keys through Hebrew letters toward the viewport's right edge, alone or as the end of a selection.
	// A caret in a right-to-left letter is drawn at the letter's right edge, and the scroll brings in that edge. Left to
	// right, the Hebrew run after "abc " starts at its right end, past the viewport; right to left, the caret goes from the
	// line's end, on the left, toward its start.
	[TestMethod]
	[RequiresScaling(1f)]
	[GitHubWorkItem("https://github.com/unoplatform/uno/issues/27359")]
	[PlatformCondition(ConditionMode.Exclude, RuntimeTestPlatforms.WinAppSDK)]
	[DataRow("TextBox", false, false)]
	[DataRow("TextBox", true, false)]
	[DataRow("TextBox", false, true)]
	[DataRow("TextBox", true, true)]
	[DataRow("RichEditBox", false, false)]
	[DataRow("RichEditBox", true, false)]
	[DataRow("RichEditBox", false, true)]
	[DataRow("RichEditBox", true, true)]
	public async Task When_Caret_Moves_Through_Right_To_Left_Letters_It_Is_Drawn_In_View(string control, bool rightToLeftBox, bool select)
	{
		const string hebrew = "שלום עולם זה טקסט ארוך בעברית שאינו נכנס בשורה אחת של התיבה בכלל";
		var text = rightToLeftBox ? hebrew : "abc " + hebrew;
		var box = CreateBox(control, rightToLeftBox, text);
		if (rightToLeftBox && box is RichEditBox richEditBox)
		{
			// The arrows read a RichEditBox paragraph right to left by its own flag, which text set from code doesn't get.
			richEditBox.Document.GetRange(0, text.Length).ParagraphFormat.RightToLeft = FormatEffect.On;
		}
		WindowHelper.WindowContent = new StackPanel { Width = 400, FlowDirection = FlowDirection.LeftToRight, Children = { box } };
		try
		{
			await WindowHelper.WaitForLoaded(box);
			var scrollViewer = box.FindVisualChildByType<ScrollViewer>();
			box.Focus(FocusState.Programmatic);
			var start = rightToLeftBox ? text.Length : 0;
			SelectIn(box, start, 0);
			await WaitForScrollToSettle(scrollViewer);

			var outOfView = new System.Collections.Generic.List<string>();
			var active = start;
			for (var step = 0; step < 12; step++)
			{
				await KeyboardHelper.PressKeySequence(select ? "$d$_shift#$d$_right#$u$_right#$u$_shift" : "$d$_right#$u$_right", box);
				await WaitForScrollToSettle(scrollViewer);
				var previous = active;
				active = ActiveEnd(box, start);
				var (left, right, width) = DrawnCaret(box, active);
				if (left < -0.5 || right > width + 0.5)
				{
					outOfView.Add($"index {active}: caret x {left:0.0}..{right:0.0} in 0..{width:0}");
				}
				else if (select && active != previous && text[Math.Min(previous, active)] is >= '\u05D0' and <= '\u05EA')
				{
					// Judged by the ink as well: the highlight of the letter just selected ends at the caret, in view.
					var columns = await HighlightRunEndingAt(box, (left + right) / 2);
					if (columns < 5)
					{
						outOfView.Add($"index {active}: {columns} red columns end at the caret x {left:0.0}..{right:0.0}");
					}
				}
			}

			Assert.IsTrue(Math.Abs(active - start) >= 10, $"the caret moved through the letters ({start} to {active})");
			Assert.AreEqual(0, outOfView.Count, "out of view: " + string.Join("; ", outOfView));
		}
		finally
		{
			WindowHelper.WindowContent = null;
			await WindowHelper.WaitForIdle();
		}
	}

	// A selected character wider than the viewport beside the caret: the pair can't be shown whole, and the scroll shows the
	// caret rather than the character's far side.
	[TestMethod]
	[RequiresScaling(1f)]
	[GitHubWorkItem("https://github.com/unoplatform/uno/issues/27359")]
	[PlatformCondition(ConditionMode.Exclude, RuntimeTestPlatforms.WinAppSDK)]
	[DataRow("TextBox")]
	[DataRow("RichEditBox")]
	public async Task When_The_Selected_Character_Is_Wider_Than_The_Viewport_The_Caret_Is_Drawn_In_View(string control)
	{
		var text = "WWWWWWWW";
		var box = CreateBox(control, rightToLeft: false, text);
		(box.Width, box.MinWidth, box.FontSize) = (70, 0, 100);
		WindowHelper.WindowContent = new StackPanel { Width = 400, FlowDirection = FlowDirection.LeftToRight, Children = { box } };
		try
		{
			await WindowHelper.WaitForLoaded(box);
			var scrollViewer = box.FindVisualChildByType<ScrollViewer>();
			box.Focus(FocusState.Programmatic);
			await WaitForScrollToSettle(scrollViewer);
			await KeyboardHelper.PressKeySequence("$d$_end#$u$_end", box);
			await WaitForScrollToSettle(scrollViewer);
			await KeyboardHelper.PressKeySequence("$d$_shift#$d$_left#$u$_left#$u$_shift", box);
			await WaitForScrollToSettle(scrollViewer);

			var (left, right, width) = DrawnCaret(box, text.Length - 1);
			Assert.IsTrue(width < 60, $"the viewport ({width:0}) is narrower than a character");
			Assert.IsTrue(left >= -0.5 && right <= width + 0.5, $"caret x {left:0.0}..{right:0.0} in 0..{width:0}");
		}
		finally
		{
			WindowHelper.WindowContent = null;
			await WindowHelper.WaitForIdle();
		}
	}

	// The box's direction changed and a selection made in the same tick: the scroll waits for the layout that draws the new
	// direction, so the selected end is drawn in view.
	[TestMethod]
	[RequiresScaling(1f)]
	[GitHubWorkItem("https://github.com/unoplatform/uno/issues/27359")]
	[PlatformCondition(ConditionMode.Exclude, RuntimeTestPlatforms.WinAppSDK)]
	[DataRow("TextBox", true)]
	[DataRow("TextBox", false)]
	[DataRow("RichEditBox", true)]
	[DataRow("RichEditBox", false)]
	public async Task When_The_Direction_Changes_With_A_Selection_In_The_Same_Tick_The_Selected_End_Is_Drawn_In_View(string control, bool rightToLeftBox)
	{
		var text = "The quick brown fox jumps over the lazy dog, again and again, until the end";
		var box = CreateBox(control, rightToLeftBox, text);
		WindowHelper.WindowContent = new StackPanel { Width = 400, FlowDirection = FlowDirection.LeftToRight, Children = { box } };
		try
		{
			await WindowHelper.WaitForLoaded(box);
			var scrollViewer = box.FindVisualChildByType<ScrollViewer>();
			box.Focus(FocusState.Programmatic);
			SelectIn(box, 0, 0);
			await WaitForScrollToSettle(scrollViewer);

			box.FlowDirection = rightToLeftBox ? FlowDirection.LeftToRight : FlowDirection.RightToLeft;
			SelectIn(box, text.Length - 1, 1);
			await WaitForScrollToSettle(scrollViewer);

			var (columns, glyph) = await HighlightInk(box);
			Assert.IsTrue(columns >= 5 && glyph > 0, $"{columns} red columns, {glyph} glyph pixels at offset {scrollViewer.HorizontalOffset:0} of {scrollViewer.ScrollableWidth:0}");
		}
		finally
		{
			WindowHelper.WindowContent = null;
			await WindowHelper.WaitForIdle();
		}
	}

	private static Control CreateBox(string control, bool rightToLeft, string text)
	{
		var red = new Microsoft.UI.Xaml.Media.SolidColorBrush(Microsoft.UI.Colors.Red);
		Control box = control == "TextBox"
			? new TextBox { Text = text, SelectionHighlightColor = red, IsSpellCheckEnabled = false }
			: new RichEditBox { SelectionHighlightColor = red, IsSpellCheckEnabled = false, TextWrapping = TextWrapping.NoWrap };
		(box.Width, box.FontSize, box.FlowDirection) = (200, 20, rightToLeft ? FlowDirection.RightToLeft : FlowDirection.LeftToRight);
		if (box is RichEditBox richEditBox)
		{
			richEditBox.Document.SetText(TextSetOptions.None, text);
		}
		return box;
	}

	private static void SelectIn(Control box, int start, int length)
	{
		if (box is TextBox textBox)
		{
			textBox.Select(start, length);
		}
		else
		{
			((RichEditBox)box).Document.Selection.SetRange(start, start + length);
		}
	}

	// The selection's end away from anchor.
	private static int ActiveEnd(Control box, int anchor)
	{
		var (start, end) = box is TextBox textBox
			? (textBox.SelectionStart, textBox.SelectionStart + textBox.SelectionLength)
			: (((RichEditBox)box).Document.Selection.StartPosition, ((RichEditBox)box).Document.Selection.EndPosition);
		return start == anchor ? end : start;
	}

	// Where the caret at index is drawn, in the presenter's space, whose 0..width is the viewport.
	private static (double left, double right, double width) DrawnCaret(Control box, int index)
	{
		var presenter = box.FindVisualChildByType<ScrollContentPresenter>();
		var block = presenter.FindVisualChildByType<TextBlock>();
		var caret = TextPhysical.Rect(block, block.ParsedText.GetCaretRect(index, TextBlock.CaretThickness));
		var viewport = presenter.TransformToVisual(null).TransformBounds(new Rect(0, 0, presenter.ActualWidth, presenter.ActualHeight));
		return (caret.Left - viewport.Left, caret.Right - viewport.Left, presenter.ActualWidth);
	}

	// The length of the run of red highlight columns in the viewport whose left or right edge is within 2 px of x (from the
	// viewport's left on screen, as DrawnCaret gives it); 0 when no run ends there. The screenshot is of the left-to-right
	// window content: one of a right-to-left element comes back in that element's own, mirrored, space.
	private static async Task<int> HighlightRunEndingAt(Control box, double x)
	{
		await WindowHelper.WaitForIdle();
		var presenter = box.FindVisualChildByType<ScrollContentPresenter>();
		var root = (FrameworkElement)WindowHelper.WindowContent;
		var bitmap = await UITestHelper.ScreenShot(root);
		var toRoot = presenter.TransformToVisual(root);
		var view = toRoot.TransformBounds(new Rect(0, 0, presenter.ActualWidth, presenter.ActualHeight));
		x += view.Left;
		var (from, to) = ((int)Math.Ceiling(view.Left), Math.Min(bitmap.Width, (int)Math.Floor(view.Right)));
		var red = new bool[to];
		for (var column = from; column < to; column++)
		{
			for (var y = (int)Math.Ceiling(view.Top); y < Math.Min(bitmap.Height, (int)Math.Floor(view.Bottom)) && !red[column]; y++)
			{
				var pixel = bitmap.GetPixel(column, y);
				red[column] = pixel.R - pixel.G > 80 && pixel.R - pixel.B > 80;
			}
		}
		for (var first = from; first < to; first++)
		{
			if (!red[first] || (first > from && red[first - 1]))
			{
				continue;
			}
			var end = first;
			while (end < to && red[end])
			{
				end++;
			}
			if (Math.Abs(first - x) <= 2 || Math.Abs(end - x) <= 2)
			{
				return end - first;
			}
		}
		return 0;
	}

	// The columns of the red highlight in the box, and the light (glyph) pixels inside it.
	private static async Task<(int columns, int glyph)> HighlightInk(FrameworkElement box)
	{
		await WindowHelper.WaitForIdle();
		var bitmap = await UITestHelper.ScreenShot(box);
		var (left, right, top, bottom, columns) = (int.MaxValue, int.MinValue, int.MaxValue, int.MinValue, 0);
		for (var x = 0; x < bitmap.Width; x++)
		{
			var any = false;
			for (var y = 0; y < bitmap.Height; y++)
			{
				var pixel = bitmap.GetPixel(x, y);
				if (pixel.R - pixel.G > 80 && pixel.R - pixel.B > 80)
				{
					any = true;
					(left, right, top, bottom) = (Math.Min(left, x), Math.Max(right, x), Math.Min(top, y), Math.Max(bottom, y));
				}
			}
			columns += any ? 1 : 0;
		}
		var glyph = 0;
		for (var x = Math.Max(0, left); x <= right; x++)
		{
			for (var y = Math.Max(0, top); y <= bottom; y++)
			{
				var pixel = bitmap.GetPixel(x, y);
				if (!(pixel.R - pixel.G > 80 && pixel.R - pixel.B > 80) && pixel.G > 140 && pixel.B > 140)
				{
					glyph++;
				}
			}
		}
		return (columns, glyph);
	}

	// The visible window of a scrolled RichEditBox (TextRangeUnit.Window) starts at the first character shown, which the box
	// finds by hit-testing its viewport in the text's own space.
	[TestMethod]
	[RequiresScaling(1f)]
	[GitHubWorkItem("https://github.com/unoplatform/uno/issues/27359")]
	[DataRow(false, false, false)]
	[DataRow(false, true, false)]
	[DataRow(true, false, false)]
	[DataRow(true, true, false)]
	[DataRow(false, false, true)]
	[DataRow(false, true, true)]
	[DataRow(true, false, true)]
	[DataRow(true, true, true)]
	public async Task When_RichEditBox_Is_Scrolled_Its_Window_Starts_At_The_First_Character_Shown(bool rightToLeftBox, bool scrolledToTheEnd, bool otherDirectionScrollViewer)
	{
		const string text = "The quick brown fox jumps over the lazy dog, again and again, until the end";
		var box = new RichEditBox
		{
			Width = 260,
			FontSize = 20,
			TextWrapping = TextWrapping.NoWrap,
			FlowDirection = rightToLeftBox ? FlowDirection.RightToLeft : FlowDirection.LeftToRight,
		};
		box.Document.SetText(TextSetOptions.None, text);
		if (otherDirectionScrollViewer)
		{
			box.Template = OtherDirectionTemplate("RichEditBox", rightToLeftBox);
		}
		WindowHelper.WindowContent = box;
		try
		{
			await WindowHelper.WaitForLoaded(box);
			await WindowHelper.WaitForIdle();
			var scrollViewer = box.FindVisualChildByType<ScrollViewer>();
			await WaitForScrollToSettle(scrollViewer);
			Assert.IsTrue(scrollViewer.ScrollableWidth > 100, "the line doesn't fit");

			// Scrolled to one end of the line or the other; a right-to-left ScrollViewer counts its offset from the right.
			var rightToLeftScrollViewer = scrollViewer.FlowDirection == FlowDirection.RightToLeft;
			scrollViewer.ChangeView(scrolledToTheEnd != rightToLeftScrollViewer ? scrollViewer.ScrollableWidth : 0, null, null, disableAnimation: true);
			await WaitForScrollToSettle(scrollViewer);

			// The first character drawn wholly inside the viewport, from where the text is on screen.
			var block = box.FindVisualChildByType<TextBlock>();
			var viewport = scrollViewer.TransformToVisual(null).TransformBounds(new Rect(0, 0, scrollViewer.ViewportWidth, scrollViewer.ViewportHeight));
			var firstShown = Enumerable.Range(0, text.Length).First(i =>
			{
				var rect = TextPhysical.Rect(block, block.ParsedText.GetRectForIndex(i));
				return rect.Left >= viewport.Left - 0.5 && rect.Right <= viewport.Right + 0.5;
			});

			var range = box.Document.GetRange(text.Length, text.Length);
			range.MoveStart(TextRangeUnit.Window, -1);

			// The window may also take in a character just outside the viewport: the box's padding insets the text in its
			// ScrollViewer, and the offset doesn't count that inset, in either direction.
			var start = TextPhysical.Rect(block, block.ParsedText.GetRectForIndex(range.StartPosition));
			var outside = viewport.Left - start.Right;
			Assert.IsTrue(
				range.StartPosition <= firstShown && outside <= box.Padding.Left,
				$"the window starts at {range.StartPosition} ({outside:0.0} px outside the viewport), the first character shown is {firstShown}");
		}
		finally
		{
			WindowHelper.WindowContent = null;
		}
	}

	private static async Task CheckEndsScrolledIntoView(string control, bool rightToLeftBox, bool hebrew, bool otherDirectionScrollViewer, bool scrollIntoView)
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
		if (otherDirectionScrollViewer)
		{
			box.Template = OtherDirectionTemplate(control, rightToLeftBox);
		}
		WindowHelper.WindowContent = box;
		try
		{
			await WindowHelper.WaitForLoaded(box);
			var scrollViewer = box.FindVisualChildByType<ScrollViewer>();
			if (!scrollIntoView)
			{
				box.Focus(FocusState.Programmatic);
			}
			await WindowHelper.WaitForIdle();
			await WaitForScrollToSettle(scrollViewer);
			Assert.IsTrue(scrollViewer.ScrollableWidth > 100, "the line doesn't fit");

			// The offset that shows the line's right end, and the one that shows its left end (2: the line's own inset). A
			// right-to-left ScrollViewer counts its offset from the right.
			var rightToLeftScrollViewer = scrollViewer.FlowDirection == FlowDirection.RightToLeft;
			var right = rightToLeftScrollViewer ? 0 : scrollViewer.ScrollableWidth;
			var left = rightToLeftScrollViewer ? scrollViewer.ScrollableWidth : 0;

			MoveTo(text.Length);
			await WaitForScrollToSettle(scrollViewer);
			Assert.AreEqual(hebrew ? left : right, scrollViewer.HorizontalOffset, 2, "at the end of the line");

			MoveTo(0);
			await WaitForScrollToSettle(scrollViewer);
			Assert.AreEqual(hebrew ? right : left, scrollViewer.HorizontalOffset, 2, "at the start of the line");
		}
		finally
		{
			WindowHelper.WindowContent = null;
		}

		void MoveTo(int index)
		{
			if (box is RichEditBox reb)
			{
				if (scrollIntoView)
				{
					reb.Document.GetRange(index, index).ScrollIntoView(PointOptions.Start);
				}
				else
				{
					reb.Document.Selection.SetRange(index, index);
				}
			}
			else
			{
				((TextBox)box).Select(index, 0);
			}
		}
	}

	// An app's template for the box whose ScrollViewer has the other direction than the box, as the default template's
	// ContentElement with a FlowDirection of its own.
	private static ControlTemplate OtherDirectionTemplate(string control, bool rightToLeftBox)
		=> (ControlTemplate)Microsoft.UI.Xaml.Markup.XamlReader.Load($$"""
			<ControlTemplate xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation"
				xmlns:x="http://schemas.microsoft.com/winfx/2006/xaml"
				TargetType="{{control}}">
				<Grid>
					<Border x:Name="BorderElement"
						Background="{TemplateBinding Background}"
						BorderBrush="{TemplateBinding BorderBrush}"
						BorderThickness="{TemplateBinding BorderThickness}" />
					<ScrollViewer x:Name="ContentElement"
						FlowDirection="{{(rightToLeftBox ? "LeftToRight" : "RightToLeft")}}"
						HorizontalScrollMode="{TemplateBinding ScrollViewer.HorizontalScrollMode}"
						HorizontalScrollBarVisibility="{TemplateBinding ScrollViewer.HorizontalScrollBarVisibility}"
						VerticalScrollMode="{TemplateBinding ScrollViewer.VerticalScrollMode}"
						VerticalScrollBarVisibility="{TemplateBinding ScrollViewer.VerticalScrollBarVisibility}"
						IsHorizontalRailEnabled="{TemplateBinding ScrollViewer.IsHorizontalRailEnabled}"
						IsVerticalRailEnabled="{TemplateBinding ScrollViewer.IsVerticalRailEnabled}"
						Margin="{TemplateBinding BorderThickness}"
						Padding="{TemplateBinding Padding}"
						IsTabStop="False"
						ZoomMode="Disabled" />
				</Grid>
			</ControlTemplate>
			""");

	// An app's template for the box whose ScrollViewer keeps the box's direction and gives its presenter the other one.
	private static ControlTemplate OtherDirectionPresenterTemplate(string control, bool rightToLeftBox)
		=> (ControlTemplate)Microsoft.UI.Xaml.Markup.XamlReader.Load($$"""
			<ControlTemplate xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation"
				xmlns:x="http://schemas.microsoft.com/winfx/2006/xaml"
				TargetType="{{control}}">
				<Grid>
					<Border x:Name="BorderElement"
						Background="{TemplateBinding Background}"
						BorderBrush="{TemplateBinding BorderBrush}"
						BorderThickness="{TemplateBinding BorderThickness}" />
					<ScrollViewer x:Name="ContentElement"
						HorizontalScrollMode="{TemplateBinding ScrollViewer.HorizontalScrollMode}"
						HorizontalScrollBarVisibility="{TemplateBinding ScrollViewer.HorizontalScrollBarVisibility}"
						VerticalScrollMode="{TemplateBinding ScrollViewer.VerticalScrollMode}"
						VerticalScrollBarVisibility="{TemplateBinding ScrollViewer.VerticalScrollBarVisibility}"
						IsHorizontalRailEnabled="{TemplateBinding ScrollViewer.IsHorizontalRailEnabled}"
						IsVerticalRailEnabled="{TemplateBinding ScrollViewer.IsVerticalRailEnabled}"
						Margin="{TemplateBinding BorderThickness}"
						Padding="{TemplateBinding Padding}"
						IsTabStop="False"
						ZoomMode="Disabled">
						<ScrollViewer.Template>
							<ControlTemplate TargetType="ScrollViewer">
								<ScrollContentPresenter x:Name="ScrollContentPresenter"
									FlowDirection="{{(rightToLeftBox ? "LeftToRight" : "RightToLeft")}}"
									Margin="{TemplateBinding Padding}" />
							</ControlTemplate>
						</ScrollViewer.Template>
					</ScrollViewer>
				</Grid>
			</ControlTemplate>
			""");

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

	// A touch tap selects a word of a right-to-left TextBlock: each selection gripper stands on its end of the highlight,
	// where that end's caret is drawn (on master both stood one character to the left: 165 and 216 for 180..229).
	[TestMethod]
	[RequiresScaling(1f)]
	[GitHubWorkItem("https://github.com/unoplatform/uno/issues/27019")]
	public async Task When_A_Tap_Selects_A_Right_To_Left_Word_The_Grippers_Stand_On_Its_Highlight()
	{
		var textBlock = new TextBlock
		{
			Text = "שלום עולם שלום עולם",
			FontSize = 22,
			Width = 300,
			Padding = new Thickness(20, 0, 20, 0),
			FlowDirection = FlowDirection.RightToLeft,
			IsTextSelectionEnabled = true,
			SelectionHighlightColor = new Microsoft.UI.Xaml.Media.SolidColorBrush(Microsoft.UI.Colors.Red),
		};
		try
		{
			await UITestHelper.Load(textBlock);
			// The block's 300 px box, which its screenshot shows: its ActualWidth is only its text's, placed at the right edge here.
			var bounds = textBlock.TransformToVisual(null).TransformBounds(new Rect(0, 0, textBlock.RenderSize.Width, textBlock.RenderSize.Height));
			var injector = InputInjector.TryCreate() ?? throw new InvalidOperationException("Failed to init the InputInjector");
			using (var finger = injector.GetFinger())
			{
				finger.Press(new Point(bounds.X + 225, bounds.Y + bounds.Height / 2));
				finger.Release();
			}
			await WindowHelper.WaitForIdle();
			Assert.AreEqual("עולם", textBlock.SelectedText.TrimEnd(), "the tap selects the second word from the right");
			await WindowHelper.WaitFor(() => textBlock.SelectionGrippersForTesting is not null, message: "the grippers show");
			await WindowHelper.WaitForIdle();
			await UITestHelper.WaitForRender();

			var bitmap = await UITestHelper.ScreenShot(textBlock);
			var (left, right) = (int.MaxValue, int.MinValue);
			for (var x = 0; x < bitmap.Width; x++)
			{
				for (var y = 0; y < bitmap.Height; y++)
				{
					var pixel = bitmap.GetPixel(x, y);
					if (pixel.R - pixel.G > 80 && pixel.R - pixel.B > 80)
					{
						(left, right) = (Math.Min(left, x), Math.Max(right, x + 1));
					}
				}
			}
			var grippers = textBlock.SelectionGrippersForTesting!.Value;
			var xs = new[] { grippers.start.GetAbsoluteBounds(), grippers.end.GetAbsoluteBounds() }
				.Select(r => r.X + r.Width / 2 - bounds.X)
				.OrderBy(x => x)
				.ToArray();
			var values = $"selection {left}..{right}, grippers at {xs[0]:0.##} and {xs[1]:0.##}";
			Assert.IsTrue(right > left, "the highlight is drawn");
			Assert.AreEqual(left, xs[0], 2, "a gripper on the highlight's left edge: " + values);
			Assert.AreEqual(right, xs[1], 2, "a gripper on the highlight's right edge: " + values);
		}
		finally
		{
			foreach (var popup in Microsoft.UI.Xaml.Media.VisualTreeHelper.GetOpenPopupsForXamlRoot(WindowHelper.XamlRoot))
			{
				popup.IsOpen = false;
			}
			WindowHelper.WindowContent = null;
			await WindowHelper.WaitForIdle();
		}
	}

	// A template whose ContentElement isn't a ScrollViewer: the editors have nothing to scroll, so keys and a selection
	// leave the scroll code at once, without an exception.
	[TestMethod]
	[RequiresScaling(1f)]
	[GitHubWorkItem("https://github.com/unoplatform/uno/issues/27359")]
	[PlatformCondition(ConditionMode.Exclude, RuntimeTestPlatforms.WinAppSDK)]
	[DataRow("TextBox")]
	[DataRow("RichEditBox")]
	public async Task When_The_ContentElement_Is_Not_A_ScrollViewer_Keys_And_A_Selection_Run(string control)
	{
		var text = "The quick brown fox jumps over the lazy dog, again and again, until the end";
		var box = CreateBox(control, rightToLeft: true, text);
		box.Template = (ControlTemplate)Microsoft.UI.Xaml.Markup.XamlReader.Load($$"""
			<ControlTemplate xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation"
				xmlns:x="http://schemas.microsoft.com/winfx/2006/xaml"
				TargetType="{{control}}">
				<Grid>
					<ContentControl x:Name="ContentElement" IsTabStop="False" />
				</Grid>
			</ControlTemplate>
			""");
		WindowHelper.WindowContent = new StackPanel { Width = 400, FlowDirection = FlowDirection.LeftToRight, Children = { box } };
		try
		{
			await WindowHelper.WaitForLoaded(box);
			Assert.IsNull(box.FindVisualChildByType<ScrollViewer>(), "the template has no ScrollViewer");
			box.Focus(FocusState.Programmatic);
			await WindowHelper.WaitForIdle();
			await KeyboardHelper.PressKeySequence("$d$_end#$u$_end", box);
			await KeyboardHelper.PressKeySequence("$d$_home#$u$_home", box);
			await KeyboardHelper.PressKeySequence("$d$_shift#$d$_left#$u$_left#$u$_shift", box);
			SelectIn(box, text.Length - 1, 1);
			await WindowHelper.WaitForIdle();
			Assert.AreEqual(text.Length, ActiveEnd(box, text.Length - 1), "the selection is set");
		}
		finally
		{
			WindowHelper.WindowContent = null;
			await WindowHelper.WaitForIdle();
		}
	}
}
