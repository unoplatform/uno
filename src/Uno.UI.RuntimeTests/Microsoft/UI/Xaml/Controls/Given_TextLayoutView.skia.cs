#nullable enable

using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using System.Text;
using System.Threading.Tasks;
using Microsoft.UI.Text;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Documents;
using Microsoft.UI.Xaml.Documents.TextFormatting;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Uno.UI.RuntimeTests.Helpers;
using Windows.Foundation;
using Windows.UI.Input.Preview.Injection;
using Uno.UI.DevTools.Input;
using Uno.UI.Extensions;
using Uno.UI;
using Colors = Microsoft.UI.Colors;
using static Private.Infrastructure.TestServices;

namespace Uno.UI.RuntimeTests.Tests.Windows_UI_Xaml_Controls;

/// <summary>
/// Every text coordinate of a TextBlock goes through its <see cref="TextLayoutView"/>: the padding and, for a mirrored
/// element, the mirror. The "mirrored" rows turn on the convention WinUI uses (a right-to-left TextBlock keeps the element
/// mirror and its text is mirrored back at the engine boundary) through <see cref="TextBlock.MirrorsRightToLeftForTesting"/>,
/// and check that ink, hit-tests and every rect a feature reads land where they land with the mirror cancelled.
/// </summary>
[TestClass]
[RunsOnUIThread]
public class Given_TextLayoutView
{
	private const string Hebrew = "שלום עולם";
	private const string Arabic = "مرحبا بالعالم";
	private const string Mixed = "abc שלום def";

	private static IDisposable Mirror(bool mirrored)
	{
		TextBlock.MirrorsRightToLeftForTesting = mirrored;
		return Uno.Disposables.Disposable.Create(() => TextBlock.MirrorsRightToLeftForTesting = false);
	}

	// Touch selection leaves popups open (grippers, thumbs, the selection flyout); the next pass's press would land on them.
	private static async Task CloseOpenPopups()
	{
		foreach (var popup in VisualTreeHelper.GetOpenPopupsForXamlRoot(WindowHelper.XamlRoot))
		{
			popup.IsOpen = false;
		}
		await WindowHelper.WaitForIdle();
	}

	private static async Task<Border> LoadOnWhite(UIElement child, double width = 400, double height = double.NaN)
	{
		var root = new Border
		{
			Width = width,
			Height = height,
			Background = new SolidColorBrush(Colors.White),
			HorizontalAlignment = HorizontalAlignment.Left,
			VerticalAlignment = VerticalAlignment.Top,
			Child = child,
		};
		await UITestHelper.Load(root);
		await WindowHelper.WaitForIdle();
		await UITestHelper.WaitForRender();
		return root;
	}

	private static bool IsBlue(Windows.UI.Color c) => c.A > 200 && c.B > 160 && c.R < 110 && c.G < 110;

	// Opaque only: a screenshot of an element alone reads its transparent pixels as (0, 0, 0, 0).
	private static bool IsInk(Windows.UI.Color c) => c.A > 200 && (c.R < 235 || c.G < 235 || c.B < 235);

	private static bool IsDark(Windows.UI.Color c) => c.A > 200 && c.R < 120 && c.G < 120 && c.B < 120;

	private static bool IsYellowish(Windows.UI.Color c) => c.A > 200 && c.R > 200 && c.G > 200 && c.B < 120;

	// The box of the pixels that match, in the bitmap's pixels; null when none does.
	private static Rect? FindInk(RawBitmap bitmap, Func<Windows.UI.Color, bool> match)
	{
		int left = int.MaxValue, top = int.MaxValue, right = -1, bottom = -1;
		for (var y = 0; y < bitmap.Height; y++)
		{
			for (var x = 0; x < bitmap.Width; x++)
			{
				if (match(bitmap.GetPixel(x, y)))
				{
					left = Math.Min(left, x);
					top = Math.Min(top, y);
					right = Math.Max(right, x);
					bottom = Math.Max(bottom, y);
				}
			}
		}
		return right < 0 ? (Rect?)null : new Rect(left, top, right - left + 1, bottom - top + 1);
	}

	private static async Task<Rect> InkOf(FrameworkElement element, Func<Windows.UI.Color, bool> match, string context)
	{
		await WindowHelper.WaitForIdle();
		await UITestHelper.WaitForRender();
		var bitmap = await UITestHelper.ScreenShot(element);
		// A fallback font may load asynchronously (a download in the browser): look again until its glyphs are drawn.
		for (var attempt = 0; attempt < 50 && FindInk(bitmap, match) is null; attempt++)
		{
			await Task.Delay(200);
			bitmap = await UITestHelper.ScreenShot(element);
		}
		var scale = bitmap.Width / element.ActualWidth;
		var ink = FindInk(bitmap, match) ?? throw new AssertFailedException($"{context}: no ink found (missing font or blank render)");
		return new Rect(ink.X / scale, ink.Y / scale, ink.Width / scale, ink.Height / scale);
	}

	private static void AssertRect(Rect expected, Rect actual, double tolerance, string context)
	{
		var ok = Math.Abs(expected.Left - actual.Left) <= tolerance
			&& Math.Abs(expected.Top - actual.Top) <= tolerance
			&& Math.Abs(expected.Right - actual.Right) <= tolerance
			&& Math.Abs(expected.Bottom - actual.Bottom) <= tolerance;
		Assert.IsTrue(ok, $"{context}: expected {expected}, got {actual} (tolerance {tolerance})");
	}

	private static TextBlock CreateThreeRuns(string before, string target, string after, FlowDirection flowDirection, Thickness padding, Inline? targetInline = null)
	{
		var textBlock = new TextBlock
		{
			Width = 360,
			FontSize = 24,
			FlowDirection = flowDirection,
			Padding = padding,
			Foreground = new SolidColorBrush(Colors.Black),
		};
		textBlock.Inlines.Add(new Run { Text = before });
		textBlock.Inlines.Add(targetInline ?? new Run { Text = target, Foreground = new SolidColorBrush(Colors.Blue) });
		textBlock.Inlines.Add(new Run { Text = after });
		return textBlock;
	}

	// A text of two lines or more, so a hit-test that forgets Padding.Top lands on the line below.
	private const string WrappedTail = " def ghi jkl mno pqr stu vwx yz abc def ghi jkl mno";

	// Left to right, a hit-test ignored the padding: a link was hit Padding.Left to the right of the pointer and, with a
	// top padding, Padding.Top lower.
	[TestMethod]
	[PlatformSensitive]
	[DataRow(FlowDirection.LeftToRight, false, 0)]
	[DataRow(FlowDirection.RightToLeft, false, 0)]
	[DataRow(FlowDirection.RightToLeft, true, 0)]
	[DataRow(FlowDirection.LeftToRight, false, 40)]
	[DataRow(FlowDirection.RightToLeft, false, 40)]
	[DataRow(FlowDirection.RightToLeft, true, 40)]
	public async Task When_Padding_Hyperlink_Clicked_Where_Drawn(FlowDirection flowDirection, bool mirrored, int top)
	{
		using var mirror = Mirror(mirrored);
		var clicks = 0;
		var link = new Hyperlink { Foreground = new SolidColorBrush(Colors.Blue), Inlines = { new Run { Text = "Link" } } };
		link.Click += (_, _) => clicks++;
		var textBlock = CreateThreeRuns("abc ", "", top > 0 ? WrappedTail : " def", flowDirection, new Thickness(40, top, 0, 0), link);
		textBlock.TextWrapping = TextWrapping.Wrap;
		try
		{
			var injector = InputInjector.TryCreate() ?? throw new InvalidOperationException("Failed to init the InputInjector");
			using var mouse = injector.GetMouse();
			mouse.MoveTo(new Point(1, 1)); // off the link, so it draws in its own color

			await LoadOnWhite(textBlock);
			var ink = await InkOf(textBlock, IsBlue, "the link");
			var origin = textBlock.GetAbsoluteBounds();
			mouse.MoveTo(new Point(origin.X + ink.X + ink.Width / 2, origin.Y + ink.Y + ink.Height / 2));
			await WindowHelper.WaitForIdle();
			mouse.Press();
			mouse.Release();
			await WindowHelper.WaitForIdle();
			mouse.MoveTo(new Point(1, 1));

			Assert.AreEqual(1, clicks, $"a click on the link's ink at {ink} raises Click");
		}
		finally
		{
			WindowHelper.WindowContent = null;
		}
	}

	// Left to right, a mouse selection started Padding.Left too far to the right.
	[TestMethod]
	[PlatformSensitive]
	[DataRow(FlowDirection.LeftToRight, false, "abc ", "word", " def")]
	[DataRow(FlowDirection.RightToLeft, false, "abc ", "word", " def")]
	[DataRow(FlowDirection.RightToLeft, true, "abc ", "word", " def")]
	[DataRow(FlowDirection.RightToLeft, false, "אבג ", "שלום", " דהו")]
	[DataRow(FlowDirection.RightToLeft, true, "אבג ", "שלום", " דהו")]
	[DataRow(FlowDirection.RightToLeft, true, "كتب ", "سلام", " علم")]
	[DataRow(FlowDirection.LeftToRight, false, "abc ", "שלום", " def")]
	[DataRow(FlowDirection.LeftToRight, true, "abc ", "שלום", " def")]
	[DataRow(FlowDirection.RightToLeft, true, "אבג ", "word", " דהו")]
	[DataRow(FlowDirection.LeftToRight, false, "abc ", "word", WrappedTail)]
	[DataRow(FlowDirection.RightToLeft, true, "abc ", "word", WrappedTail)]
	public async Task When_Padding_Selection_Starts_Under_Pointer(FlowDirection flowDirection, bool mirrored, string before, string target, string after)
	{
		using var mirror = Mirror(mirrored);
		// A wrapped text gets a top padding of more than a line, as the link test's wrapped rows.
		var top = after.Length > 10 ? 40 : 0;
		var textBlock = CreateThreeRuns(before, target, after, flowDirection, new Thickness(40, top, 0, 0));
		textBlock.TextWrapping = TextWrapping.Wrap;
		textBlock.IsTextSelectionEnabled = true;
		try
		{
			await LoadOnWhite(textBlock);
			var ink = await InkOf(textBlock, IsBlue, "the target word");
			var origin = textBlock.GetAbsoluteBounds();
			var y = origin.Y + ink.Y + ink.Height / 2;
			// The word's logical start is on its right when it is right-to-left script.
			var targetIsRtl = target.Any(c => c >= 0x0590 && c <= 0x06FF);
			var (from, to) = targetIsRtl ? (ink.Right - 3, ink.Left + 3) : (ink.Left + 3, ink.Right - 3);

			var injector = InputInjector.TryCreate() ?? throw new InvalidOperationException("Failed to init the InputInjector");
			using var mouse = injector.GetMouse();
			mouse.MoveTo(new Point(origin.X + from, y));
			await WindowHelper.WaitForIdle();
			mouse.Press();
			mouse.MoveTo(new Point(origin.X + to, y), steps: 5);
			mouse.Release();
			await WindowHelper.WaitForIdle();
			mouse.MoveTo(new Point(1, 1));

			Assert.AreEqual(target, textBlock.SelectedText, $"a drag across the ink {ink} selects the word");
		}
		finally
		{
			WindowHelper.WindowContent = null;
		}
	}

	// The view puts the engine's rects and hit-tests inside the padding.
	[TestMethod]
	public async Task When_LayoutView_Maps_Padding_And_Engine()
	{
		var textBlock = new TextBlock { Text = "Hello world, again", FontSize = 20, Padding = new Thickness(40, 10, 7, 3) };
		try
		{
			await LoadOnWhite(textBlock);
			var view = textBlock.LayoutView;
			var engine = textBlock.ParsedText;
			for (var i = 0; i <= textBlock.Text.Length; i++)
			{
				var e = engine.GetRectForIndex(i);
				AssertRect(new Rect(e.X + 40, e.Y + 10, e.Width, e.Height), view.GetRectForIndex(i), 0.001, $"rect of {i}");
				Assert.AreEqual(e.Left + 40, view.GetIndexX(i), 0.001, $"x of {i}");
				var p = new Point(e.X + e.Width / 2, e.Y + e.Height / 2);
				Assert.AreEqual(engine.GetIndexAt(p, false, true), view.GetIndexAt(new Point(p.X + 40, p.Y + 10), false, true), $"hit-test in {i}");
			}

			var line = engine.GetVisualLine(0);
			var viewLine = view.GetVisualLine(0);
			AssertRect(new Rect(line.Bounds.X + 40, line.Bounds.Y + 10, line.Bounds.Width, line.Bounds.Height), viewLine.Bounds, 0.001, "line bounds");
			Assert.AreEqual(line.Baseline + 10, viewLine.Baseline, 0.001, "baseline");
			Assert.AreEqual(engine.ClampYToLines(-100) + 10, view.ClampYToLines(-90), 0.001, "a y above the text clamps to the first line");
			Assert.AreEqual(engine.GetBaselineForIndex(3) + 10, view.GetBaselineForIndex(3), 0.001, "baseline of an index");
			Assert.AreEqual(engine.GetRectForIndex(3).Left + 40, view.ToElementX(engine.GetRectForIndex(3).Left), 0.001, "an engine x in the element");
			Assert.AreEqual(Matrix3x2.CreateTranslation(40, 10), view.ContentTransform, "content transform");
		}
		finally
		{
			WindowHelper.WindowContent = null;
		}
	}

	// N1: the view's mirrored branch, over a real layout: rects and hit-tests equal the engine's mirrored around the content
	// box, both ways, and the content transform agrees with the rects.
	[TestMethod]
	[DataRow("Hello world, again")]
	[DataRow(Hebrew)]
	[DataRow(Mixed)]
	public async Task When_LayoutView_Mirrors_Content_Box(string text)
	{
		var padding = new Thickness(40, 12, 10, 0);
		var textBlock = new TextBlock { Text = text, FontSize = 20, Width = 300, Padding = padding };
		try
		{
			await LoadOnWhite(textBlock);
			var engine = textBlock.ParsedText;
			var width = textBlock.RenderSize.Width;
			var contentWidth = width - padding.Left - padding.Right;
			var view = new TextLayoutView(engine, padding, width, isMirrored: true);
			Assert.IsTrue(view.IsMirrored);
			for (var i = 0; i < text.Length; i++)
			{
				var e = engine.GetRectForIndex(i);
				var expected = new Rect(padding.Left + contentWidth - e.Right, e.Y + padding.Top, e.Width, e.Height);
				AssertRect(expected, view.GetRectForIndex(i), 0.001, $"rect of {i}");
				AssertRect(e, MirrorBack(view.GetRectForIndex(i)), 0.001, $"rect of {i} mapped back");
				Assert.AreEqual(padding.Left + contentWidth - e.Left, view.GetIndexX(i), 0.001, $"x of {i}");

				var enginePoint = new Point(e.X + e.Width / 4, e.Y + e.Height / 2);
				var elementPoint = new Point(padding.Left + contentWidth - enginePoint.X, enginePoint.Y + padding.Top);
				Assert.AreEqual(engine.GetIndexAt(enginePoint, false, true), view.GetIndexAt(elementPoint, false, true), $"hit-test in {i}");
				var transformed = Vector2.Transform(new Vector2((float)enginePoint.X, (float)enginePoint.Y), view.ContentTransform);
				Assert.AreEqual(elementPoint.X, transformed.X, 0.01, $"content transform of {i}");
				Assert.AreEqual(elementPoint.Y, transformed.Y, 0.01, $"content transform of {i}, y");
			}

			Rect MirrorBack(Rect r) => new(padding.Left + contentWidth - r.Right, r.Y - padding.Top, r.Width, r.Height);
		}
		finally
		{
			WindowHelper.WindowContent = null;
		}
	}

	// The display block of a TextBox has no padding and, with the mirror cancelled, its view gives the engine's numbers: the
	// switch to the view changes nothing for TextBox, PasswordBox and RichEditBox.
	[TestMethod]
	[DataRow(FlowDirection.LeftToRight)]
	[DataRow(FlowDirection.RightToLeft)]
	public async Task When_TextBox_Caret_Rect_Through_View_Equals_Before(FlowDirection flowDirection)
	{
		var box = new TextBox { Width = 300, Text = "Hello " + Hebrew + " world", FlowDirection = flowDirection };
		try
		{
			await LoadOnWhite(box);
			box.Focus(FocusState.Programmatic);
			await WindowHelper.WaitForIdle();
			var displayBlock = box.Core.TextBoxView!.DisplayBlock;
			var view = displayBlock.LayoutView;
			Assert.IsFalse(view.IsMirrored);
			for (var i = 0; i <= box.Text.Length; i++)
			{
				AssertRect(displayBlock.ParsedText.GetRectForIndex(i), view.GetRectForIndex(i), 0, $"rect of {i}");
				Assert.AreEqual(displayBlock.ParsedText.GetRectForIndex(i).Left, view.GetIndexX(i), 0, $"x of {i}");
			}

			// The IME rect, from where the caret is drawn.
			box.Select(6, 0);
			await WindowHelper.WaitForIdle();
			Assert.IsTrue(((IImeSessionHost)box.Core).TryGetCandidateWindowRect(out var candidate));
			var caret = displayBlock.ParsedText.GetCaretRect(6, TextBlock.CaretThickness);
			var top = displayBlock.TransformToVisual(null).TransformPoint(new Point(caret.Left, caret.Top));
			AssertRect(new Rect(top.X, top.Y, 1, caret.Height), candidate, 0.001, "candidate rect");
		}
		finally
		{
			WindowHelper.WindowContent = null;
		}
	}

	public enum Content
	{
		Latin,
		Hebrew,
		Arabic,
		Mixed,
	}

	private static string TextOf(Content content) => content switch
	{
		Content.Hebrew => Hebrew,
		Content.Arabic => Arabic,
		Content.Mixed => Mixed,
		_ => "Hello world",
	};

	// Mirrored, a right-to-left TextBlock draws its text where it does with the mirror cancelled: the engine draws under a
	// counter-mirror. Symmetric padding keeps the content box in place.
	[TestMethod]
	[PlatformSensitive]
	[DataRow(Content.Latin, TextAlignment.Left)]
	[DataRow(Content.Hebrew, TextAlignment.Left)]
	[DataRow(Content.Arabic, TextAlignment.Left)]
	[DataRow(Content.Mixed, TextAlignment.Left)]
	[DataRow(Content.Hebrew, TextAlignment.Right)]
	[DataRow(Content.Latin, TextAlignment.Right)]
	[DataRow(Content.Arabic, TextAlignment.Center)]
	[DataRow(Content.Mixed, TextAlignment.Center)]
	[DataRow(Content.Hebrew, TextAlignment.Justify)]
	[DataRow(Content.Hebrew, TextAlignment.DetectFromContent)]
	[DataRow(Content.Latin, TextAlignment.DetectFromContent)]
	public async Task When_Mirrored_TextBlock_Ink_Unchanged(Content content, TextAlignment alignment)
	{
		var text = TextOf(content);
		var inks = new Rect[2];
		var highlights = new Rect[2];
		for (var pass = 0; pass < 2; pass++)
		{
			using var mirror = Mirror(pass == 1);
			var textBlock = new TextBlock
			{
				Text = text + " " + text,
				Width = 300,
				FontSize = 22,
				TextWrapping = TextWrapping.Wrap,
				TextAlignment = alignment,
				FlowDirection = FlowDirection.RightToLeft,
				Padding = new Thickness(20, 4, 20, 4),
				Foreground = new SolidColorBrush(Colors.Black),
			};
			var highlighter = new TextHighlighter { Background = new SolidColorBrush(Colors.Yellow) };
			highlighter.Ranges.Add(new TextRange { StartIndex = 2, Length = 4 });
			textBlock.TextHighlighters.Add(highlighter);
			try
			{
				await LoadOnWhite(textBlock);
				Assert.AreEqual(pass == 1, textBlock.LayoutView.IsMirrored, "the view's mirror follows the switch");
				inks[pass] = await InkOf(textBlock, IsDark, "text");
				highlights[pass] = await InkOf(textBlock, IsYellowish, "highlighter");
			}
			finally
			{
				WindowHelper.WindowContent = null;
			}
		}

		AssertRect(inks[0], inks[1], 1, "text ink, mirrored against cancelled");
		AssertRect(highlights[0], highlights[1], 1, "highlighter, mirrored against cancelled");
	}

	// Mirrored, the start padding (Padding.Left) is on the right, as in WinUI: the text moves by the difference.
	[TestMethod]
	[PlatformSensitive]
	[DataRow(Content.Latin)]
	[DataRow(Content.Arabic)]
	public async Task When_Mirrored_Padding_Is_At_Start(Content content)
	{
		var inks = new Rect[2];
		for (var pass = 0; pass < 2; pass++)
		{
			using var mirror = Mirror(pass == 1);
			var textBlock = new TextBlock
			{
				Text = TextOf(content),
				Width = 300,
				FontSize = 22,
				TextAlignment = TextAlignment.Center,
				FlowDirection = FlowDirection.RightToLeft,
				Padding = new Thickness(40, 0, 0, 0),
				Foreground = new SolidColorBrush(Colors.Black),
			};
			try
			{
				await LoadOnWhite(textBlock);
				inks[pass] = await InkOf(textBlock, IsInk, "text");
			}
			finally
			{
				WindowHelper.WindowContent = null;
			}
		}

		// Centered in [40, 300] with the mirror cancelled, in [0, 260] mirrored.
		Assert.AreEqual(inks[0].Left - 40, inks[1].Left, 1, $"cancelled {inks[0]}, mirrored {inks[1]}");
	}

	// A selection and its highlight, a hit-test and the caret of a right-to-left TextBox: where they are with the mirror
	// cancelled, which is where its text is drawn. The IME rect is the caret's (the rect, not its left point, is transformed).
	[TestMethod]
	[PlatformSensitive]
	[DataRow(Content.Latin)]
	[DataRow(Content.Hebrew)]
	[DataRow(Content.Arabic)]
	[DataRow(Content.Mixed)]
	public async Task When_Mirrored_TextBox_Matches_Cancelled(Content content)
	{
		var text = TextOf(content);
		var results = new (Rect ink, Rect selection, Rect caret, Rect candidate, int hit)[2];
		for (var pass = 0; pass < 2; pass++)
		{
			using var mirror = Mirror(pass == 1);
			var box = new TextBox
			{
				Width = 300,
				FontSize = 20,
				Text = text,
				FlowDirection = FlowDirection.RightToLeft,
				Foreground = new SolidColorBrush(Colors.Black),
			};
			try
			{
				await LoadOnWhite(box);
				var displayBlock = box.Core.TextBoxView!.DisplayBlock;
				Assert.AreEqual(pass == 1, displayBlock.LayoutView.IsMirrored, "the display block's view follows the switch");
				// Before focus: no caret blinking in the ink.
				results[pass].ink = await InkOf(displayBlock, IsDark, "text");
				box.Focus(FocusState.Programmatic);
				await WindowHelper.WaitForIdle();
				results[pass].caret = displayBlock.TransformToVisual(null).TransformBounds(displayBlock.LayoutView.GetCaretRect(3, TextBlock.CaretThickness));
				box.Select(3, 0);
				await WindowHelper.WaitForIdle();
				Assert.IsTrue(((IImeSessionHost)box.Core).TryGetCandidateWindowRect(out results[pass].candidate));

				// Just past the caret of index 3, physically, through the display block's own coordinates.
				var inRoot = new Point(results[pass].caret.X + 2, results[pass].caret.Y + results[pass].caret.Height / 2);
				var local = displayBlock.TransformToVisual(null).Inverse!.TransformPoint(inRoot);
				results[pass].hit = displayBlock.LayoutView.GetIndexAt(local, false, true);

				box.Select(1, 4);
				await WindowHelper.WaitForIdle();
				results[pass].selection = await InkOf(displayBlock, c => c.A > 200 && c.B > 150 && c.R < 120, "selection");
			}
			finally
			{
				WindowHelper.WindowContent = null;
			}
		}

		AssertRect(results[0].ink, results[1].ink, 1, "text ink");
		AssertRect(results[0].selection, results[1].selection, 1, "selection highlight");
		AssertRect(results[0].caret, results[1].caret, 0.01, "caret in the root");
		AssertRect(results[0].candidate, results[1].candidate, 0.01, "IME candidate rect");
		Assert.AreEqual(results[0].hit, results[1].hit, "hit-test in the middle of the text");
	}

	// The selection grippers of a right-to-left TextBlock: at the ends of the drawn selection for Latin, and mirrored where
	// they are with the mirror off for every script.
	[TestMethod]
	[PlatformSensitive]
	[DataRow(Content.Latin)]
	[DataRow(Content.Hebrew)]
	public async Task When_Mirrored_TextBlock_Grippers_Match_Cancelled(Content content)
	{
		var results = new (double left, double right, Rect highlight)[2];
		for (var pass = 0; pass < 2; pass++)
		{
			using var mirror = Mirror(pass == 1);
			var textBlock = new TextBlock
			{
				Text = TextOf(content) + " " + TextOf(content),
				FontSize = 22,
				Width = 300,
				FlowDirection = FlowDirection.RightToLeft,
				// A top padding of more than a line: a gripper that forgets it is a line too high.
				Padding = new Thickness(20, 40, 20, 0),
				IsTextSelectionEnabled = true,
				SelectionHighlightColor = new SolidColorBrush(Colors.Blue),
			};
			try
			{
				// After the first pass's tap: a tap within the double-tap time would count as a second tap.
				await Task.Delay(pass == 0 ? 0 : 800);
				await CloseOpenPopups();
				await UITestHelper.Load(textBlock);
				var bounds = textBlock.GetAbsoluteBounds();
				var injector = InputInjector.TryCreate() ?? throw new InvalidOperationException("Failed to init the InputInjector");
				// A new pointer id per pass: a second contact with the same id in one test isn't taken as a new press.
				using var finger = injector.GetFinger(id: (uint)(100 + 10 * (int)content + pass));
				// On the first word, which right-to-left text puts on the right whichever way it is mirrored.
				finger.Press(new Point(bounds.X + bounds.Width * 3 / 4, bounds.Y + bounds.Height / 2));
				finger.Release();
				await WindowHelper.WaitForIdle();
				Assert.IsFalse(string.IsNullOrEmpty(textBlock.SelectedText), $"pass {pass}: the tap in {bounds} selects a word");
				await WindowHelper.WaitFor(() => textBlock.SelectionGrippersForTesting is not null, message: $"pass {pass}: the grippers show for '{textBlock.SelectedText}'");
				await WindowHelper.WaitForIdle();
				await UITestHelper.WaitForRender();

				var highlight = await InkOf(textBlock, IsBlue, "selection");
				var shown = textBlock.SelectionGrippersForTesting!.Value;
				var xs = new[] { shown.start.GetAbsoluteBoundsRect(), shown.end.GetAbsoluteBoundsRect() }.Select(r => r.X + r.Width / 2 - bounds.X).OrderBy(x => x).ToArray();
				results[pass] = (xs[0], xs[1], highlight);
				var top = shown.end.GetAbsoluteBoundsRect().Y - bounds.Y;
				Assert.AreEqual(highlight.Top, top, 3, $"pass {pass}: the grippers hang from the selected line (selection {highlight}, gripper top {top})");
				if (content == Content.Latin)
				{
					Assert.AreEqual(highlight.Left, xs[0], 2, $"pass {pass}: a gripper at the selection's left edge (selection {highlight}, grippers at {xs[0]}, {xs[1]})");
					Assert.AreEqual(highlight.Right, xs[1], 2, $"pass {pass}: a gripper at the selection's right edge (selection {highlight}, grippers at {xs[0]}, {xs[1]})");
				}
			}
			finally
			{
				await CloseOpenPopups();
				WindowHelper.WindowContent = null;
				await WindowHelper.WaitForIdle();
			}
		}

		// Right-to-left script: each gripper takes the left of its end's character rect, which isn't the selection's edge
		// there; mirroring must not move it.
		AssertRect(results[0].highlight, results[1].highlight, 1, "selection highlight");
		Assert.AreEqual(results[0].left, results[1].left, 1, "the left gripper, mirrored against cancelled");
		Assert.AreEqual(results[0].right, results[1].right, 1, "the right gripper, mirrored against cancelled");
	}

	// The loupe's copy is mirrored around its own width, not its source's: the caret it magnifies is at its center.
	[TestMethod]
	[DataRow(false, Content.Latin)]
	[DataRow(true, Content.Latin)]
	[DataRow(true, Content.Hebrew)]
	public async Task When_Loupe_Copy_Centers_The_Caret(bool mirrored, Content content)
	{
		using var mirror = Mirror(mirrored);
		var box = new TextBox { Width = 300, FontSize = 20, Text = TextOf(content), FlowDirection = FlowDirection.RightToLeft };
		var loupe = new TextBoxTouchLoupe();
		try
		{
			await LoadOnWhite(box);
			var displayBlock = box.Core.TextBoxView!.DisplayBlock;
			const int caret = 3;
			var localCaret = displayBlock.LayoutView.GetCaretRect(caret, TextBlock.CaretThickness);
			loupe.Show(WindowHelper.XamlRoot, displayBlock, localCaret, displayBlock.TransformToVisual(null), displayBlock.ParsedText.GetRectForIndex(caret).Left);
			await WindowHelper.WaitForIdle();
			await UITestHelper.WaitForRender();

			var copy = loupe.TextForTesting;
			Assert.AreEqual(mirrored, copy.LayoutView.IsMirrored, "the copy is mirrored like its source");
			var frame = (FrameworkElement)VisualTreeHelper.GetParent(copy);
			var center = frame.TransformToVisual(null).TransformPoint(new Point(frame.ActualWidth / 2, frame.ActualHeight / 2));
			var copyCaret = copy.TransformToVisual(null).TransformPoint(new Point(copy.LayoutView.GetIndexX(caret), 0));
			Assert.AreEqual(center.X, copyCaret.X, 1.5, "the copy's caret is at the loupe's center");
		}
		finally
		{
			loupe.Hide();
			WindowHelper.WindowContent = null;
		}
	}

	// A long right-to-left TextBlock is drawn in bands of lines: each band's box and draw go through the view.
	[TestMethod]
	[PlatformSensitive]
	[DataRow(Content.Hebrew)]
	[DataRow(Content.Mixed)]
	public async Task When_Mirrored_Banded_Text_Matches_Cancelled(Content content)
	{
		var lines = string.Join("\n", Enumerable.Range(0, 200).Select(i => TextOf(content) + " " + i));
		var results = new (Rect ink, Rect selection, Rect pastFirstBand)[2];
		for (var pass = 0; pass < 2; pass++)
		{
			using var mirror = Mirror(pass == 1);
			var textBlock = new TextBlock
			{
				Text = lines,
				FontSize = 14,
				FlowDirection = FlowDirection.RightToLeft,
				Padding = new Thickness(10, 0, 10, 0),
				IsTextSelectionEnabled = true,
				Foreground = new SolidColorBrush(Colors.Black),
				SelectionHighlightColor = new SolidColorBrush(Colors.Blue),
			};
			var scrollViewer = new ScrollViewer { Content = textBlock, Width = 300, Height = 300 };
			try
			{
				await LoadOnWhite(scrollViewer);
				Assert.IsNotNull(TextBandHost.Find(textBlock.Visual), "the text is banded");
				textBlock.Selection = new TextBlock.Range(25, 700);
				await WindowHelper.WaitForIdle();
				results[pass].ink = await InkOf(scrollViewer, IsDark, "text");
				results[pass].selection = await InkOf(scrollViewer, IsBlue, "selection");

				// Further down, in a band that wasn't in view at first.
				scrollViewer.ChangeView(null, 40 * 14 * 1.4, null, disableAnimation: true);
				await WindowHelper.WaitForIdle();
				results[pass].pastFirstBand = await InkOf(scrollViewer, IsDark, "text after the scroll");
			}
			finally
			{
				WindowHelper.WindowContent = null;
			}
		}

		AssertRect(results[0].ink, results[1].ink, 1, "text ink");
		AssertRect(results[0].selection, results[1].selection, 1, "selection across bands");
		AssertRect(results[0].pastFirstBand, results[1].pastFirstBand, 1, "text ink further down");
	}

	// RichEditBox: its geometry (the text object model's rects and points) and its ink, mirrored or not.
	[TestMethod]
	[PlatformSensitive]
	[DataRow(Content.Hebrew)]
	[DataRow(Content.Arabic)]
	[DataRow(Content.Mixed)]
	public async Task When_Mirrored_RichEditBox_Matches_Cancelled(Content content)
	{
		var text = TextOf(content);
		var results = new (Rect ink, Rect caret, Rect range, int hit)[2];
		for (var pass = 0; pass < 2; pass++)
		{
			using var mirror = Mirror(pass == 1);
			var box = new RichEditBox { Width = 300, FontSize = 20, FlowDirection = FlowDirection.RightToLeft, Foreground = new SolidColorBrush(Colors.Black) };
			try
			{
				await LoadOnWhite(box);
				box.Document.SetText(TextSetOptions.None, text);
				await WindowHelper.WaitForIdle();
				var displayBlock = ((IImeSessionHost)box).TextBoxView!.DisplayBlock;
				Assert.AreEqual(pass == 1, displayBlock.LayoutView.IsMirrored, "the display block's view follows the switch");
				results[pass].ink = await InkOf(displayBlock, IsDark, "text");
				box.Document.GetRange(3, 3).GetRect(PointOptions.ClientCoordinates, out results[pass].caret, out _);
				box.Document.GetRange(1, 6).GetRect(PointOptions.ClientCoordinates, out results[pass].range, out _);
				var middle = new Point(results[pass].range.X + results[pass].range.Width / 2, results[pass].range.Y + results[pass].range.Height / 2);
				results[pass].hit = box.Document.GetRangeFromPoint(middle, PointOptions.ClientCoordinates).StartPosition;
			}
			finally
			{
				WindowHelper.WindowContent = null;
			}
		}

		AssertRect(results[0].ink, results[1].ink, 1, "text ink");
		AssertRect(results[0].caret, results[1].caret, 0.01, "caret rect");
		AssertRect(results[0].range, results[1].range, 0.01, "range rect");
		Assert.AreEqual(results[0].hit, results[1].hit, "range from a point");
	}

	// A touch press-and-hold in a RichEditBox places the caret under the finger, mirrored or not. The Holding event is
	// raised directly (Started, touch), which is what calls the caret placement.
	[TestMethod]
	[DataRow(Content.Hebrew)]
	[DataRow(Content.Mixed)]
	[DataRow(Content.Latin)]
	public async Task When_Mirrored_RichEditBox_Hold_Places_Caret(Content content)
	{
		var text = TextOf(content) + " " + TextOf(content);
		var carets = new (int start, int end)[2];
		for (var pass = 0; pass < 2; pass++)
		{
			using var mirror = Mirror(pass == 1);
			var box = new RichEditBox { Width = 300, FontSize = 20, FlowDirection = FlowDirection.RightToLeft };
			try
			{
				await LoadOnWhite(box);
				box.Document.SetText(TextSetOptions.None, text);
				await WindowHelper.WaitForIdle();
				var displayBlock = ((IImeSessionHost)box).TextBoxView!.DisplayBlock;
				// The left of index 2's character, physically, nudged into it: the same root point mirrored or not.
				var engineRect = displayBlock.ParsedText.GetRectForIndex(2);
				var caret = displayBlock.TransformToVisual(null).TransformBounds(displayBlock.LayoutView.FromEngine(engineRect with { Width = 0 }));
				var inRoot = new Point(caret.X + 2, caret.Y + caret.Height / 2);
				var inBox = box.TransformToVisual(null).Inverse!.TransformPoint(inRoot);

				var holding = new Microsoft.UI.Input.HoldingEventArgs(1, Microsoft.UI.Input.PointerDeviceType.Touch, inBox, inRoot, Microsoft.UI.Input.HoldingState.Started);
				box.SafeRaiseEvent(UIElement.HoldingEvent, new HoldingRoutedEventArgs(box, holding));
				await WindowHelper.WaitForIdle();
				carets[pass] = (box.Document.Selection.StartPosition, box.Document.Selection.EndPosition);
			}
			finally
			{
				await CloseOpenPopups();
				WindowHelper.WindowContent = null;
				await WindowHelper.WaitForIdle();
			}
		}

		Assert.IsTrue(carets[0].start == carets[0].end && carets[0].start is >= 2 and <= 3, $"the hold puts the caret at the pressed character: {carets[0]} (mirrored: {carets[1]})");
		Assert.AreEqual(carets[0], carets[1], "the caret after a press-and-hold, mirrored against cancelled");
	}

	// The caret keeps its x when it moves up and down a line: the x it remembers is a point, mapped on the same edge of a
	// character whichever way the text is mirrored.
	[TestMethod]
	[DataRow(false, Content.Hebrew)]
	[DataRow(false, Content.Mixed)]
	[DataRow(true, Content.Hebrew)]
	[DataRow(true, Content.Mixed)]
	public async Task When_Mirrored_Caret_Keeps_Its_X_Across_Lines(bool richEditBox, Content content)
	{
		var first = TextOf(content) + " " + TextOf(content);
		var second = TextOf(content);
		var results = new (int up, int down)[2];
		for (var pass = 0; pass < 2; pass++)
		{
			using var mirror = Mirror(pass == 1);
			Control box = richEditBox
				? new RichEditBox { Width = 300, FontSize = 20, FlowDirection = FlowDirection.RightToLeft }
				: new TextBox { Width = 300, FontSize = 20, FlowDirection = FlowDirection.RightToLeft, AcceptsReturn = true, Text = first + "\r" + second };
			try
			{
				await LoadOnWhite(box);
				if (box is RichEditBox reb)
				{
					reb.Document.SetText(TextSetOptions.None, first + "\r" + second);
				}
				box.Focus(FocusState.Programmatic);
				await WindowHelper.WaitForIdle();

				// From the middle of the long first line down to the shorter second, and back up.
				Select(box, 7);
				await WindowHelper.WaitForIdle();
				box.SafeRaiseEvent(UIElement.KeyDownEvent, new KeyRoutedEventArgs(box, Windows.System.VirtualKey.Down, Windows.System.VirtualKeyModifiers.None));
				await WindowHelper.WaitForIdle();
				results[pass].down = Caret(box);
				Select(box, first.Length + 3);
				await WindowHelper.WaitForIdle();
				box.SafeRaiseEvent(UIElement.KeyDownEvent, new KeyRoutedEventArgs(box, Windows.System.VirtualKey.Up, Windows.System.VirtualKeyModifiers.None));
				await WindowHelper.WaitForIdle();
				results[pass].up = Caret(box);
			}
			finally
			{
				WindowHelper.WindowContent = null;
			}
		}

		Assert.AreEqual(results[0].down, results[1].down, "the caret after Down");
		Assert.AreEqual(results[0].up, results[1].up, "the caret after Up");

		static void Select(Control box, int index)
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

		static int Caret(Control box) => box is RichEditBox reb ? reb.Document.Selection.StartPosition : ((TextBox)box).SelectionStart;
	}

	// The view maps the layout that is drawn, also when the cache keeps it: a left-aligned block measured at its parent's
	// width and arranged at its own, narrower, which reuses the measure layout at that width ("arrange"), and the same after
	// the parent narrows, from the kept shaping ("width"). Every coordinate equals a fresh block's laid out at that width
	// (its own, not reused), and so does the ink.
	[TestMethod]
	[PlatformSensitive]
	[DataRow(false, false, "arrange")]
	[DataRow(true, false, "arrange")]
	[DataRow(true, true, "arrange")]
	[DataRow(false, false, "width")]
	[DataRow(true, true, "width")]
	public async Task When_Layout_Is_Reused_The_View_Maps_It_Like_A_Fresh_Block(bool rightToLeft, bool mirrored, string reuse)
	{
		using var _ = Mirror(mirrored);
		var padding = new Thickness(7, 3, 19, 5);
		TextBlock Create() => new()
		{
			Text = Mixed + " end",
			FontSize = 20,
			FlowDirection = rightToLeft ? FlowDirection.RightToLeft : FlowDirection.LeftToRight,
			Padding = padding,
			TextAlignment = TextAlignment.Center,
			HorizontalAlignment = HorizontalAlignment.Left,
			Foreground = new SolidColorBrush(Colors.Black),
		};
		Border Host(UIElement content, double width) => new() { Width = width, HorizontalAlignment = HorizontalAlignment.Left, Child = content };

		var SUT = Create();
		var host = Host(SUT, 300);
		var panel = new StackPanel { Background = new SolidColorBrush(Colors.White), HorizontalAlignment = HorizontalAlignment.Left, Children = { host } };
		try
		{
			WindowHelper.WindowContent = panel;
			await WindowHelper.WaitForLoaded(SUT);
			await WindowHelper.WaitForIdle();

			var hostWidth = 300d;
			if (reuse == "width")
			{
				var shaped = (UnicodeText)SUT.ParsedText;
				Assert.IsTrue(shaped.KeepsShaping, "the layout keeps its shaping");
				hostWidth = 260;
				host.Width = hostWidth;
				panel.UpdateLayout();
				Assert.IsTrue(((UnicodeText)SUT.ParsedText).SharesShapingWith(shaped), "the narrower layout reuses the shaping");
			}

			var width = SUT.ActualWidth;
			Assert.IsTrue(width < hostWidth - 20, $"arranged narrower than measured ({width} in {hostWidth})");
			Assert.AreEqual(width - padding.Left - padding.Right, ((UnicodeText)SUT.ParsedText).AvailableSize.Width, 0.01, "the drawn layout is the one at the arranged width");

			var fresh = Create();
			fresh.Width = width;
			panel.Children.Add(Host(fresh, hostWidth));
			await WindowHelper.WaitForLoaded(fresh);
			await WindowHelper.WaitForIdle();

			var view = SUT.LayoutView;
			var freshView = fresh.LayoutView;
			Assert.AreEqual(freshView.IsMirrored, view.IsMirrored);
			for (var i = 0; i <= SUT.Text.Length; i++)
			{
				var rect = freshView.GetRectForIndex(i);
				AssertRect(rect, view.GetRectForIndex(i), 0.01, $"rect of {i}");
				Assert.AreEqual(freshView.GetIndexX(i), view.GetIndexX(i), 0.01, $"x of {i}");
				var point = new Point(rect.X + rect.Width / 4, rect.Y + rect.Height / 2);
				Assert.AreEqual(freshView.GetIndexAt(point, false, true), view.GetIndexAt(point, false, true), $"hit-test in {i}");
			}
			AssertRect(freshView.GetVisualLine(0).Bounds, view.GetVisualLine(0).Bounds, 0.01, "line bounds");
			Assert.AreEqual(freshView.ContentTransform, view.ContentTransform, "content transform");
			AssertRect(await InkOf(fresh, IsInk, "fresh"), await InkOf(SUT, IsInk, "reused"), 0.5, "ink");
		}
		finally
		{
			WindowHelper.WindowContent = null;
		}
	}
}
