#nullable enable

using System;
using System.Globalization;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.UI.Text;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Automation.Peers;
using Microsoft.UI.Xaml.Automation.Provider;
using Microsoft.UI.Xaml.Automation.Text;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Uno.UI.RuntimeTests.Helpers;
using Windows.Foundation;
using static Private.Infrastructure.TestServices;

namespace Uno.UI.RuntimeTests.Tests.Windows_UI_Xaml_Controls;

// Text object model positions in a box whose text is scrolled: screen coordinates (PointOptions.None)
// follow the drawn text, client coordinates are the text's own and don't move.
public partial class Given_RichEditBox
{
	private const string ScrolledLtrLine = "Line {0:D2} with a long horizontal tail that runs past the viewport";
	private const string ScrolledRtlLine = "שורה {0:D2} עם זנב ארוך מאוד שעובר את רוחב התיבה";

	[TestMethod]
	public async Task When_Scrolled_GetPoint_In_Screen_Coordinates_Follows_The_Text()
	{
		var editor = CreateScrolledEditor();
		try
		{
			await LoadScrolledEditor(editor, editor, ScrolledLines("Line {0:D2}", 20));
			var scale = editor.XamlRoot!.RasterizationScale;
			var start = "Line 00\rLine 01\r".Length;
			var word = editor.Document.GetRange(start, start + 7);
			var before = GetScrolledPoints(word, PointOptions.None);

			await ScrollEditor(editor, null, 20);
			var after = GetScrolledPoints(word, PointOptions.None);

			for (var i = 0; i < before.Length; i++)
			{
				var message = $"point {i}: before {before[i]}, after {after[i]}, scale {scale}";
				Assert.AreEqual(before[i].X, after[i].X, 1, message);
				Assert.AreEqual(before[i].Y - 20 * scale, after[i].Y, 1, message);
			}
		}
		finally
		{
			WindowHelper.WindowContent = null;
		}
	}

	[TestMethod]
	public async Task When_Scrolled_GetRangeFromPoint_In_Screen_Coordinates_Hits_The_Text_Under_The_Point()
	{
		var editor = CreateScrolledEditor();
		try
		{
			await LoadScrolledEditor(editor, editor, ScrolledLines("Line {0:D2}", 20));
			var scale = editor.XamlRoot!.RasterizationScale;
			var start = "Line 00\rLine 01\r".Length;
			editor.Document.GetRange(start, start + 7).GetPoint(
				HorizontalCharacterAlignment.Left,
				VerticalCharacterAlignment.Top,
				PointOptions.None,
				out var before);

			await ScrollEditor(editor, null, 20);

			// A point inside "Line 02" before scrolling, and where that text is after scrolling.
			var old = new Point(before.X - 10 * scale, before.Y + 9 * scale);
			var moved = new Point(old.X, old.Y - 20 * scale);
			Assert.AreEqual("Line 02", GetScrolledLineAt(editor, moved, PointOptions.None));
			Assert.AreEqual("Line 03", GetScrolledLineAt(editor, old, PointOptions.None));
		}
		finally
		{
			WindowHelper.WindowContent = null;
		}
	}

	[TestMethod]
	// WinUI's GetRect returns client coordinates for PointOptions.None, which don't move with the scroll, although its
	// GetPoint and GetRangeFromPoint use screen coordinates. Uno returns screen coordinates, as GetPoint does.
	[PlatformCondition(ConditionMode.Exclude, RuntimeTestPlatforms.WinAppSDK)]
	public async Task When_Scrolled_GetRect_In_Screen_Coordinates_Follows_The_Text()
	{
		var editor = CreateScrolledEditor();
		try
		{
			await LoadScrolledEditor(editor, editor, ScrolledLines(ScrolledLtrLine, 20));
			var scale = editor.XamlRoot!.RasterizationScale;
			var start = FormatScrolledLine(ScrolledLtrLine, 0).Length + FormatScrolledLine(ScrolledLtrLine, 1).Length + 2;
			var word = editor.Document.GetRange(start + 10, start + 16);
			word.GetRect(PointOptions.None, out var before, out _);
			word.GetPoint(HorizontalCharacterAlignment.Left, VerticalCharacterAlignment.Top, PointOptions.None | PointOptions.Start, out var beforeStart);

			await ScrollEditor(editor, 30, 20);
			word.GetRect(PointOptions.None, out var after, out _);
			word.GetPoint(HorizontalCharacterAlignment.Left, VerticalCharacterAlignment.Top, PointOptions.None | PointOptions.Start, out var afterStart);

			var message = $"before {before}, after {after}, scale {scale}";
			Assert.AreEqual(before.X - 30 * scale, after.X, 1, message);
			Assert.AreEqual(before.Y - 20 * scale, after.Y, 1, message);
			Assert.AreEqual(before.Width, after.Width, 1, message);
			Assert.AreEqual(before.Height, after.Height, 1, message);

			// The rect and the point of the range's start describe the same text.
			Assert.AreEqual(afterStart.X, after.X, 1, $"start point {afterStart}, rect {after}");
			Assert.AreEqual(afterStart.Y, after.Y, 1, $"start point {afterStart}, rect {after}");
		}
		finally
		{
			WindowHelper.WindowContent = null;
		}
	}

	[TestMethod]
	[DataRow(false)]
	[DataRow(true)]
	public async Task When_Scrolled_Horizontally_GetPoint_In_Screen_Coordinates_Follows_The_Text(bool rightToLeft)
	{
		var editor = CreateScrolledEditor(rightToLeft);
		var line = rightToLeft ? ScrolledRtlLine : ScrolledLtrLine;
		try
		{
			await LoadScrolledEditor(editor, editor, ScrolledLines(line, 5));
			var scale = editor.XamlRoot!.RasterizationScale;
			var start = FormatScrolledLine(line, 0).Length + 1;
			var word = editor.Document.GetRange(start + 10, start + 16);
			var viewer = GetGeometryScrollViewer(editor);
			var offsetBefore = viewer.HorizontalOffset;
			var before = GetScrolledPoints(word, PointOptions.None);

			// A right-to-left box can open scrolled (WinUI's does).
			await ScrollEditor(editor, offsetBefore == 30 ? 0 : 30, null);
			var after = GetScrolledPoints(word, PointOptions.None);

			// The offset counts in the box's own frame, which right-to-left mirrors: a larger one moves the text
			// left in a left-to-right box and right in a right-to-left one.
			var scrolled = viewer.HorizontalOffset - offsetBefore;
			var shift = (rightToLeft ? scrolled : -scrolled) * scale;
			for (var i = 0; i < before.Length; i++)
			{
				var message = $"point {i}: before {before[i]}, after {after[i]}, scale {scale}";
				Assert.AreEqual(before[i].X + shift, after[i].X, 1, message);
				Assert.AreEqual(before[i].Y, after[i].Y, 1, message);
			}
		}
		finally
		{
			WindowHelper.WindowContent = null;
		}
	}

	[TestMethod]
	[DataRow(false)]
	[DataRow(true)]
	public async Task When_Scrolled_Client_Coordinates_Do_Not_Move(bool rightToLeft)
	{
		var editor = CreateScrolledEditor(rightToLeft);
		var line = rightToLeft ? ScrolledRtlLine : ScrolledLtrLine;
		try
		{
			await LoadScrolledEditor(editor, editor, ScrolledLines(line, 20));
			var start = FormatScrolledLine(line, 0).Length + FormatScrolledLine(line, 1).Length + 2;
			var word = editor.Document.GetRange(start + 10, start + 16);
			var before = GetScrolledPoints(word, PointOptions.ClientCoordinates);
			word.GetRect(PointOptions.ClientCoordinates, out var beforeRect, out _);

			await ScrollEditor(editor, 30, 20);
			var after = GetScrolledPoints(word, PointOptions.ClientCoordinates);
			word.GetRect(PointOptions.ClientCoordinates, out var afterRect, out _);

			for (var i = 0; i < before.Length; i++)
			{
				var message = $"point {i}: before {before[i]}, after {after[i]}";
				Assert.AreEqual(before[i].X, after[i].X, 1, message);
				Assert.AreEqual(before[i].Y, after[i].Y, 1, message);
			}

			Assert.AreEqual(beforeRect.X, afterRect.X, 1, $"before {beforeRect}, after {afterRect}");
			Assert.AreEqual(beforeRect.Y, afterRect.Y, 1, $"before {beforeRect}, after {afterRect}");
		}
		finally
		{
			WindowHelper.WindowContent = null;
		}
	}

	[TestMethod]
	[DataRow(false, false)]
	[DataRow(false, true)]
	[DataRow(true, false)]
	[DataRow(true, true)]
	public async Task When_Scrolled_GetPoint_Round_Trips_Through_GetRangeFromPoint(bool rightToLeft, bool client)
	{
		var editor = CreateScrolledEditor(rightToLeft);
		var line = rightToLeft ? ScrolledRtlLine : ScrolledLtrLine;
		var options = client ? PointOptions.ClientCoordinates : PointOptions.None;
		try
		{
			await LoadScrolledEditor(editor, editor, ScrolledLines(line, 20));
			var lineStart = FormatScrolledLine(line, 0).Length + FormatScrolledLine(line, 1).Length + 2;
			var indices = new[] { lineStart + 8, lineStart + 12, lineStart + 20 };
			var before = indices.Select(index => GetScrolledRoundTrip(editor, index, options)).ToArray();

			await ScrollEditor(editor, 30, 20);
			var after = indices.Select(index => GetScrolledRoundTrip(editor, index, options)).ToArray();

			for (var i = 0; i < indices.Length; i++)
			{
				// Scrolling doesn't change which position a character's own point hits.
				Assert.AreEqual(before[i], after[i], $"index {indices[i]}: before scrolling {before[i]}, after {after[i]}");
				if (!rightToLeft)
				{
					Assert.AreEqual(indices[i], after[i], $"index {indices[i]}");
				}
			}
		}
		finally
		{
			WindowHelper.WindowContent = null;
		}
	}

	[TestMethod]
	public async Task When_Scrolled_Inside_A_Scrolled_ScrollViewer_GetPoint_In_Screen_Coordinates_Follows_The_Text()
	{
		var editor = CreateScrolledEditor();
		var panel = new StackPanel();
		panel.Children.Add(new Border { Height = 200, Width = 10 });
		panel.Children.Add(editor);
		panel.Children.Add(new Border { Height = 400, Width = 10 });
		var outer = new ScrollViewer
		{
			Width = 300,
			Height = 300,
			Content = panel,
			HorizontalAlignment = HorizontalAlignment.Left,
			VerticalAlignment = VerticalAlignment.Top,
		};
		try
		{
			await LoadScrolledEditor(outer, editor, ScrolledLines("Line {0:D2}", 20));
			var scale = editor.XamlRoot!.RasterizationScale;
			var start = "Line 00\rLine 01\r".Length;
			var word = editor.Document.GetRange(start, start + 7);
			var before = GetScrolledPoints(word, PointOptions.None);

			outer.ChangeView(null, 50, null, disableAnimation: true);
			await WindowHelper.WaitFor(() => Math.Abs(outer.VerticalOffset - 50) < 0.5);
			await ScrollEditor(editor, null, 20);
			var after = GetScrolledPoints(word, PointOptions.None);

			for (var i = 0; i < before.Length; i++)
			{
				var message = $"point {i}: before {before[i]}, after {after[i]}, scale {scale}";
				Assert.AreEqual(before[i].X, after[i].X, 1, message);
				Assert.AreEqual(before[i].Y - 70 * scale, after[i].Y, 1, message);
			}
		}
		finally
		{
			WindowHelper.WindowContent = null;
		}
	}

	[TestMethod]
	public async Task When_Scaled_And_Scrolled_GetPoint_In_Screen_Coordinates_Follows_The_Text()
	{
		var editor = CreateScrolledEditor();
		editor.RenderTransform = new ScaleTransform { ScaleX = 1.5, ScaleY = 1.5 };
		editor.RenderTransformOrigin = new Point(0, 0);
		try
		{
			await LoadScrolledEditor(editor, editor, ScrolledLines("Line {0:D2}", 20));
			var scale = editor.XamlRoot!.RasterizationScale;
			var start = "Line 00\rLine 01\r".Length;
			var word = editor.Document.GetRange(start, start + 7);
			var before = GetScrolledPoints(word, PointOptions.None);

			await ScrollEditor(editor, null, 20);
			var after = GetScrolledPoints(word, PointOptions.None);

			for (var i = 0; i < before.Length; i++)
			{
				var message = $"point {i}: before {before[i]}, after {after[i]}, scale {scale}";
				Assert.AreEqual(before[i].X, after[i].X, 1, message);
				Assert.AreEqual(before[i].Y - 20 * 1.5 * scale, after[i].Y, 1, message);
			}
		}
		finally
		{
			WindowHelper.WindowContent = null;
		}
	}

	[TestMethod]
	// WinUI's RichEditBox peer gives in-process code no ITextProvider for PatternInterface.Text.
	[PlatformCondition(ConditionMode.Exclude, RuntimeTestPlatforms.WinAppSDK)]
	public async Task When_Scrolled_Automation_Text_Range_Follows_The_Text()
	{
		var editor = CreateScrolledEditor();
		try
		{
			await LoadScrolledEditor(editor, editor, ScrolledLines("Line {0:D2}", 20));
			var scale = editor.XamlRoot!.RasterizationScale;
			var provider = FrameworkElementAutomationPeer.CreatePeerForElement(editor)?.GetPattern(PatternInterface.Text) as ITextProvider
				?? throw new AssertFailedException("No text provider.");
			var range = provider.DocumentRange.FindText("Line 02", false, false)
				?? throw new AssertFailedException("\"Line 02\" not found.");
			range.GetBoundingRectangles(out var before);

			await ScrollEditor(editor, null, 20);
			range.GetBoundingRectangles(out var after);

			var message = $"before [{string.Join(", ", before)}], after [{string.Join(", ", after)}], scale {scale}";
			Assert.IsTrue(before.Length >= 4 && after.Length >= 4, message);
			Assert.AreEqual(before[0], after[0], 1, message);
			Assert.AreEqual(before[1] - 20 * scale, after[1], 1, message);

			var hit = provider.RangeFromPoint(new Point(after[0] + after[2] / 2, after[1] + after[3] / 2));
			hit.ExpandToEnclosingUnit(TextUnit.Line);
			Assert.AreEqual("Line 02", hit.GetText(-1).TrimEnd('\r'));
		}
		finally
		{
			WindowHelper.WindowContent = null;
		}
	}

	[TestMethod]
	public async Task When_Scrolled_SetPoint_In_Screen_Coordinates_Moves_To_The_Text_Under_The_Point()
	{
		var editor = CreateScrolledEditor();
		try
		{
			await LoadScrolledEditor(editor, editor, ScrolledLines("Line {0:D2}", 20));
			var scale = editor.XamlRoot!.RasterizationScale;
			var start = "Line 00\rLine 01\r".Length;
			editor.Document.GetRange(start, start + 7).GetPoint(
				HorizontalCharacterAlignment.Left,
				VerticalCharacterAlignment.Top,
				PointOptions.None,
				out var before);

			await ScrollEditor(editor, null, 20);

			// A point inside "Line 02" where that text is after scrolling.
			var moved = new Point(before.X - 10 * scale, before.Y + 9 * scale - 20 * scale);
			var range = editor.Document.GetRange(0, 0);
			range.SetPoint(moved, PointOptions.None, false);
			range.Expand(TextRangeUnit.Line);
			range.GetText(TextGetOptions.None, out var text);
			Assert.AreEqual("Line 02", text.TrimEnd('\r'), $"point {moved}");
		}
		finally
		{
			WindowHelper.WindowContent = null;
		}
	}

	[TestMethod]
	[DataRow(false, false)]
	[DataRow(false, true)]
	[DataRow(true, false)]
	[DataRow(true, true)]
	public async Task When_Scrolled_SetPoint_Hits_The_Same_Position_As_GetRangeFromPoint(bool rightToLeft, bool client)
	{
		var editor = CreateScrolledEditor(rightToLeft);
		var line = rightToLeft ? ScrolledRtlLine : ScrolledLtrLine;
		var options = client ? PointOptions.ClientCoordinates : PointOptions.None;
		try
		{
			await LoadScrolledEditor(editor, editor, ScrolledLines(line, 20));
			var lineStart = FormatScrolledLine(line, 0).Length + FormatScrolledLine(line, 1).Length + 2;
			var indices = new[] { lineStart + 8, lineStart + 12, lineStart + 20 };
			var before = indices.Select(index => GetScrolledRoundTrip(editor, index, options)).ToArray();

			await ScrollEditor(editor, 30, 20);

			for (var i = 0; i < indices.Length; i++)
			{
				var point = GetScrolledRoundTripPoint(editor, indices[i], options);
				var range = editor.Document.GetRange(0, 0);
				range.SetPoint(point, options, false);

				// A character's own point, set after scrolling, lands where it did before scrolling.
				Assert.AreEqual(before[i], range.StartPosition, $"index {indices[i]}: point {point}");
			}
		}
		finally
		{
			WindowHelper.WindowContent = null;
		}
	}

	[TestMethod]
	[DataRow("translate")]
	[DataRow("rotate")]
	public async Task When_Transformed_And_Scrolled_GetPoint_In_Screen_Coordinates_Follows_The_Text(string transform)
	{
		var editor = CreateScrolledEditor();
		editor.RenderTransformOrigin = new Point(0, 0);
		editor.RenderTransform = transform == "rotate"
			? new RotateTransform { Angle = 90 }
			: new TranslateTransform { X = 15, Y = 10 };

		// Room for the rotated box, which turns about its top-left corner.
		var host = new Border
		{
			Padding = new Thickness(150, 20, 20, 20),
			Child = editor,
			HorizontalAlignment = HorizontalAlignment.Left,
			VerticalAlignment = VerticalAlignment.Top,
		};
		try
		{
			await LoadScrolledEditor(host, editor, ScrolledLines("Line {0:D2}", 20));
			var scale = editor.XamlRoot!.RasterizationScale;
			var start = "Line 00\rLine 01\r".Length;
			var word = editor.Document.GetRange(start, start + 7);
			var before = GetScrolledPoints(word, PointOptions.None);

			await ScrollEditor(editor, null, 20);
			var after = GetScrolledPoints(word, PointOptions.None);

			// The text moves 20 up in the box: a quarter turn clockwise makes that 20 to the right on screen.
			var shift = transform == "rotate" ? new Point(20 * scale, 0) : new Point(0, -20 * scale);
			for (var i = 0; i < before.Length; i++)
			{
				var message = $"point {i}: before {before[i]}, after {after[i]}, scale {scale}";
				Assert.AreEqual(before[i].X + shift.X, after[i].X, 1, message);
				Assert.AreEqual(before[i].Y + shift.Y, after[i].Y, 1, message);
			}
		}
		finally
		{
			WindowHelper.WindowContent = null;
		}
	}

	[TestMethod]
	[DataRow(false)]
	[DataRow(true)]
	public async Task When_Out_Of_View_GetPoint_In_Screen_Coordinates_Reports_The_Drawn_Text(bool allowOffClient)
	{
		var editor = CreateScrolledEditor();
		var options = allowOffClient ? PointOptions.AllowOffClient : PointOptions.None;
		try
		{
			await LoadScrolledEditor(editor, editor, ScrolledLines("Line {0:D2}", 20));
			var scale = editor.XamlRoot!.RasterizationScale;
			var viewer = GetGeometryScrollViewer(editor);
			var lineLength = "Line 00".Length + 1;
			var first = GetScrolledLineStart(editor, 0, options);

			// How far "Line 15" is below "Line 00" in the text, from client coordinates, which don't move with the
			// scroll; "Line 15" is read with the box scrolled to show it.
			var clientFirst = GetScrolledLineStart(editor, 0, PointOptions.ClientCoordinates);
			await ScrollEditor(editor, null, 250);
			var distance = GetScrolledLineStart(editor, 15 * lineLength, PointOptions.ClientCoordinates).Y - clientFirst.Y;
			await ScrollEditor(editor, null, 0);
			var offsetBefore = viewer.VerticalOffset;

			// "Line 15" is below the viewport: the call may scroll it into view first.
			var point = GetScrolledLineStart(editor, 15 * lineLength, options);
			var offsetAfter = viewer.VerticalOffset;

			// Either way, the point is where "Line 15" is drawn once the call returns.
			// WinUI rounds client coordinates to whole DIPs and screen ones to whole pixels, hence the tolerance.
			var expectedY = first.Y + (distance - (offsetAfter - offsetBefore)) * scale;
			var message = $"line 0 {first}, distance {distance}, line 15 {point}, offset {offsetBefore} -> {offsetAfter}, scale {scale}";
			Assert.AreEqual(first.X, point.X, 1, message);
			Assert.AreEqual(expectedY, point.Y, 3, message);
		}
		finally
		{
			WindowHelper.WindowContent = null;
		}
	}

	private static Point GetScrolledLineStart(RichEditBox editor, int index, PointOptions options)
	{
		editor.Document.GetRange(index, index + 7).GetPoint(
			HorizontalCharacterAlignment.Left,
			VerticalCharacterAlignment.Top,
			options | PointOptions.Start,
			out var point);
		return point;
	}

	private static RichEditBox CreateScrolledEditor(bool rightToLeft = false)
		=> new()
		{
			Width = 240,
			Height = 100,
			TextWrapping = TextWrapping.NoWrap,
			HorizontalAlignment = HorizontalAlignment.Left,
			VerticalAlignment = VerticalAlignment.Top,
			FlowDirection = rightToLeft ? FlowDirection.RightToLeft : FlowDirection.LeftToRight,
		};

	private static string ScrolledLines(string format, int count)
		=> string.Join("\r", Enumerable.Range(0, count).Select(i => FormatScrolledLine(format, i)));

	private static string FormatScrolledLine(string format, int index)
		=> string.Format(CultureInfo.InvariantCulture, format, index);

	private static async Task LoadScrolledEditor(FrameworkElement content, RichEditBox editor, string text)
	{
		WindowHelper.WindowContent = content;
		await WindowHelper.WaitForLoaded(editor);
		editor.Document.SetText(TextSetOptions.None, text);
		await SettleScrolledEditor();
	}

	private static async Task ScrollEditor(RichEditBox editor, double? horizontalOffset, double? verticalOffset)
	{
		var viewer = GetGeometryScrollViewer(editor);
		viewer.ChangeView(horizontalOffset, verticalOffset, null, disableAnimation: true);
		await WindowHelper.WaitFor(() =>
			(horizontalOffset is not { } h || Math.Abs(viewer.HorizontalOffset - h) < 0.5)
			&& (verticalOffset is not { } v || Math.Abs(viewer.VerticalOffset - v) < 0.5));
		await SettleScrolledEditor();
	}

	private static async Task SettleScrolledEditor()
	{
		await WindowHelper.WaitForIdle();
#if !HAS_UNO
		// WinUI can report idle before its layout pass.
		await UITestHelper.WaitForRender();
#endif
	}

	// The range's end and start points, top and baseline: what GetPoint gives for each alignment.
	private static Point[] GetScrolledPoints(ITextRange range, PointOptions options)
	{
		range.GetPoint(HorizontalCharacterAlignment.Left, VerticalCharacterAlignment.Top, options, out var endTop);
		range.GetPoint(HorizontalCharacterAlignment.Left, VerticalCharacterAlignment.Top, options | PointOptions.Start, out var startTop);
		range.GetPoint(HorizontalCharacterAlignment.Left, VerticalCharacterAlignment.Baseline, options | PointOptions.Start, out var startBaseline);
		return new[] { endTop, startTop, startBaseline };
	}

	// The position hit by a point a quarter into the character at index, on its baseline.
	private static int GetScrolledRoundTrip(RichEditBox editor, int index, PointOptions options)
		=> editor.Document.GetRangeFromPoint(GetScrolledRoundTripPoint(editor, index, options), options).StartPosition;

	private static Point GetScrolledRoundTripPoint(RichEditBox editor, int index, PointOptions options)
	{
		var character = editor.Document.GetRange(index, index + 1);
		character.GetPoint(HorizontalCharacterAlignment.Left, VerticalCharacterAlignment.Baseline, options | PointOptions.Start, out var leading);
		character.GetPoint(HorizontalCharacterAlignment.Left, VerticalCharacterAlignment.Baseline, options, out var trailing);
		var lift = options.HasFlag(PointOptions.ClientCoordinates) ? 2 : 2 * editor.XamlRoot!.RasterizationScale;
		return new Point(leading.X + (trailing.X - leading.X) / 4, leading.Y - lift);
	}

	private static string GetScrolledLineAt(RichEditBox editor, Point point, PointOptions options)
	{
		var hit = editor.Document.GetRangeFromPoint(point, options);
		hit.Expand(TextRangeUnit.Line);
		hit.GetText(TextGetOptions.None, out var text);
		return text.TrimEnd('\r');
	}
}
