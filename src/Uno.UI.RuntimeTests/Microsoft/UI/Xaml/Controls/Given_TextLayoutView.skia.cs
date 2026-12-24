#nullable enable

using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using System.Text;
using System.Threading.Tasks;
using Microsoft.UI.Composition;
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
/// Every text coordinate of a TextBlock goes through its <see cref="TextLayoutView"/>: the padding and, for a right-to-left
/// element, which is mirrored as in WinUI, the mirror back. The right-to-left rows check ink, hit-tests and every rect a
/// feature reads against where the text engine physically puts the text, found without the view.
/// </summary>
[TestClass]
[RunsOnUIThread]
public class Given_TextLayoutView
{
	private const string Hebrew = "שלום עולם";
	private const string Arabic = "مرحبا بالعالم";
	private const string Mixed = "abc שלום def";

	private static Rect PhysicalBox(TextBlock block) => TextPhysical.Box(block);

	private static double PhysicalX(TextBlock block, double engineX) => TextPhysical.X(block, engineX);

	private const int WebGpuEdgeSlack = 48;

	// The element rendered alone (its own flip included), against its text drawn physically with no view: pixel for pixel.
	private static async Task AssertDrawnPhysically(TextBlock block, string context, double top = 0)
	{
		await WindowHelper.WaitForIdle();
		var physical = new TextBandTestHelper.PaintVisual(block.Visual.Compositor, (in Visual.PaintingSession session) =>
		{
			session.Session.Save();
			session.Session.Translate((float)(block.FlowDirection == FlowDirection.RightToLeft ? block.Padding.Right : block.Padding.Left), (float)block.Padding.Top);
			block.DrawText(session, 0, int.MaxValue, TextDrawLayers.All);
			session.Session.Restore();
		})
		{
			Size = new Vector2((float)block.RenderSize.Width, (float)block.RenderSize.Height),
		};
		// RenderSize, which the flip mirrors around (in a ScrollViewer a TextBlock's ActualWidth is its text's).
		var window = new Rect(0, top, block.RenderSize.Width, Math.Min(block.RenderSize.Height - top, 200));
		// The element rendered alone carries only its own visual's flip; one it inherits from an ancestor (a display block in
		// a right-to-left TextBox, which is mirrored as a whole) is applied to it here, as the window shows it.
		var toRoot = block.TransformToVisual(null);
		var mirroredInRoot = toRoot.TransformPoint(new Point(1, 0)).X < toRoot.TransformPoint(new Point(0, 0)).X;
		var drawn = await TextBandTestHelper.Render(block.Visual, block.Visual, window, mirrored: mirroredInRoot != block.Visual.TransformMatrix.M11 < 0);
		var expected = await TextBandTestHelper.Render(block.Visual, physical, window);
		var inked = 0;
		var differences = 0;
		// Skia draws a mirrored surface's glyphs exactly as it draws them unmirrored. WebGPU anti-aliases their edges differently
		// (by up to 40 levels past the neighbours' range, measured), so there each pixel has to lie within the range of the
		// reference's pixels around it, with 48 levels of slack: ink displaced by more than a pixel, or of another color, fails.
		var webGpu = RuntimeTestsBackendHelper.CurrentBackend == RuntimeTestBackends.WebGpu;
		var width = (int)Math.Ceiling(window.Width);
		var height = drawn.Length / 4 / width;
		var maxExcess = 0;
		for (var i = 0; i < drawn.Length; i += 4)
		{
			inked += expected[i + 3] > 0 ? 1 : 0;
			var (x, y) = ((i / 4) % width, (i / 4) / width);
			for (var c = 0; c < 4; c++)
			{
				int low = expected[i + c], high = expected[i + c];
				if (webGpu)
				{
					for (var ny = Math.Max(0, y - 1); ny <= Math.Min(height - 1, y + 1); ny++)
					{
						for (var nx = Math.Max(0, x - 1); nx <= Math.Min(width - 1, x + 1); nx++)
						{
							var value = expected[(ny * width + nx) * 4 + c];
							(low, high) = (Math.Min(low, value), Math.Max(high, value));
						}
					}
					(low, high) = (low - WebGpuEdgeSlack, high + WebGpuEdgeSlack);
				}
				if (drawn[i + c] < low || drawn[i + c] > high)
				{
					maxExcess = Math.Max(maxExcess, Math.Max(low - drawn[i + c], drawn[i + c] - high));
					differences++;
					break;
				}
			}
		}
		var drawnInk = 0;
		for (var i = 3; i < drawn.Length; i += 4)
		{
			drawnInk += drawn[i] > 0 ? 1 : 0;
		}
		Assert.IsGreaterThan(20, inked, $"{context}: the text is drawn (drawn {drawnInk} px, reference {inked} px, element {block.ActualWidth}x{block.ActualHeight}, render {block.RenderSize})");
		Assert.AreEqual(0, differences, $"{context}: pixels drawn elsewhere than the text engine puts them (largest excess {maxExcess} levels; drawn ink {InkBox(drawn, (int)Math.Ceiling(window.Width))}, reference {InkBox(expected, (int)Math.Ceiling(window.Width))})");
	}

	// The box of the pixels with any alpha, in a rendered window.
	private static Rect InkBox(byte[] pixels, int width)
	{
		int left = int.MaxValue, top = int.MaxValue, right = -1, bottom = -1;
		for (var i = 3; i < pixels.Length; i += 4)
		{
			if (pixels[i] > 0)
			{
				var (x, y) = ((i / 4) % width, (i / 4) / width);
				(left, top, right, bottom) = (Math.Min(left, x), Math.Min(top, y), Math.Max(right, x), Math.Max(bottom, y));
			}
		}
		return right < 0 ? Rect.Empty : new Rect(left, top, right - left + 1, bottom - top + 1);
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

	// The element's own box in the window, which its screenshot shows. (A TextBlock's ActualWidth is only its text's.)
	private static Rect RenderBoundsOf(FrameworkElement element)
		=> element.TransformToVisual(null).TransformBounds(new Rect(0, 0, element.RenderSize.Width, element.RenderSize.Height));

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
		var scale = bitmap.Width / element.RenderSize.Width;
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
	[DataRow(FlowDirection.LeftToRight, 0)]
	[DataRow(FlowDirection.RightToLeft, 0)]
	[DataRow(FlowDirection.LeftToRight, 40)]
	[DataRow(FlowDirection.RightToLeft, 40)]
	public async Task When_Padding_Hyperlink_Clicked_Where_Drawn(FlowDirection flowDirection, int top)
	{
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
			var origin = RenderBoundsOf(textBlock);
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
	[DataRow(FlowDirection.LeftToRight, "abc ", "word", " def")]
	[DataRow(FlowDirection.RightToLeft, "abc ", "word", " def")]
	[DataRow(FlowDirection.RightToLeft, "אבג ", "שלום", " דהו")]
	[DataRow(FlowDirection.RightToLeft, "كتب ", "سلام", " علم")]
	[DataRow(FlowDirection.LeftToRight, "abc ", "שלום", " def")]
	[DataRow(FlowDirection.RightToLeft, "אבג ", "word", " דהו")]
	[DataRow(FlowDirection.LeftToRight, "abc ", "word", WrappedTail)]
	[DataRow(FlowDirection.RightToLeft, "abc ", "word", WrappedTail)]
	public async Task When_Padding_Selection_Starts_Under_Pointer(FlowDirection flowDirection, string before, string target, string after)
	{
		// A wrapped text gets a top padding of more than a line, as the link test's wrapped rows.
		var top = after.Length > 10 ? 40 : 0;
		var textBlock = CreateThreeRuns(before, target, after, flowDirection, new Thickness(40, top, 0, 0));
		textBlock.TextWrapping = TextWrapping.Wrap;
		textBlock.IsTextSelectionEnabled = true;
		try
		{
			await LoadOnWhite(textBlock);
			var ink = await InkOf(textBlock, IsBlue, "the target word");
			var origin = RenderBoundsOf(textBlock);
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

	// A TextBox's caret, IME rect and a hit-test, against the text engine's own numbers placed physically: the display block
	// has no padding, so an engine x is drawn at the block's physical left plus x, mirrored or not.
	[TestMethod]
	[DataRow(FlowDirection.LeftToRight)]
	[DataRow(FlowDirection.RightToLeft)]
	public async Task When_TextBox_Caret_Rect_Through_View_Is_Physical(FlowDirection flowDirection)
	{
		var box = new TextBox { Width = 300, Text = "Hello " + Hebrew + " world", FlowDirection = flowDirection };
		try
		{
			await LoadOnWhite(box);
			box.Focus(FocusState.Programmatic);
			await WindowHelper.WaitForIdle();
			var displayBlock = box.Core.TextBoxView!.DisplayBlock;
			var view = displayBlock.LayoutView;
			Assert.AreEqual(flowDirection == FlowDirection.RightToLeft, view.IsMirrored, "a right-to-left display block is mirrored");
			var toRoot = displayBlock.TransformToVisual(null);
			for (var i = 0; i <= box.Text.Length; i++)
			{
				var engine = displayBlock.ParsedText.GetRectForIndex(i);
				Assert.AreEqual(PhysicalX(displayBlock, engine.Left), toRoot.TransformPoint(new Point(view.GetIndexX(i), 0)).X, 0.01, $"x of {i}");
				var caret = toRoot.TransformBounds(view.GetCaretRect(i, TextBlock.CaretThickness));
				Assert.AreEqual(PhysicalX(displayBlock, displayBlock.ParsedText.GetCaretRect(i, TextBlock.CaretThickness).Left), caret.Left, 0.01, $"caret of {i}");
			}

			// The IME rect is the caret's rect on screen, where the engine draws the caret.
			box.Select(6, 0);
			await WindowHelper.WaitForIdle();
			Assert.IsTrue(((IImeSessionHost)box.Core).TryGetCandidateWindowRect(out var candidate));
			var caret6 = displayBlock.ParsedText.GetCaretRect(6, TextBlock.CaretThickness);
			var top = toRoot.TransformPoint(new Point(0, caret6.Top)).Y;
			AssertRect(new Rect(PhysicalX(displayBlock, caret6.Left), top, 1, caret6.Height), candidate, 0.01, "candidate rect");

			// A point one pixel into each character hits where the engine hits it.
			var bounds = PhysicalBox(displayBlock);
			for (var i = 0; i < box.Text.Length; i++)
			{
				var engine = displayBlock.ParsedText.GetRectForIndex(i);
				var inRoot = new Point(PhysicalX(displayBlock, engine.Left + 1), toRoot.TransformPoint(new Point(0, engine.Top + engine.Height / 2)).Y);
				var local = toRoot.Inverse!.TransformPoint(inRoot);
				Assert.AreEqual(displayBlock.ParsedText.GetIndexAt(new Point(inRoot.X - bounds.X, engine.Top + engine.Height / 2), false, true), view.GetIndexAt(local, false, true), $"hit-test in {i}");
			}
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

	// A right-to-left TextBlock, mirrored as an element, draws its text exactly where the text engine puts it physically:
	// the engine draws under the view's counter-mirror. Symmetric padding, every alignment, a TextHighlighter.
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
	public async Task When_Rtl_TextBlock_Drawn_Where_Engine_Puts_It(Content content, TextAlignment alignment)
	{
		var text = TextOf(content);
		var textBlock = new TextBlock
		{
			Text = text + " " + text + " " + text,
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
			Assert.IsTrue(textBlock.LayoutView.IsMirrored, "a right-to-left TextBlock is mirrored");
			await AssertDrawnPhysically(textBlock, $"{content} {alignment}");
		}
		finally
		{
			WindowHelper.WindowContent = null;
		}
	}

	// Trimmed, clipped, and with numbers: a right-to-left TextBlock is drawn where the engine puts it (its layout clip is moved
	// with the flip).
	[TestMethod]
	[PlatformSensitive]
	[DataRow("trimmed")]
	[DataRow("clipped")]
	[DataRow("maxlines")]
	[DataRow("numbers")]
	public async Task When_Rtl_TextBlock_Trimmed_Drawn_Where_Engine_Puts_It(string kind)
	{
		var longText = string.Join(" ", Enumerable.Repeat(Hebrew + " " + Mixed, 6));
		var textBlock = new TextBlock
		{
			Text = kind == "numbers" ? "שלום 123 עולם 4.5 and 67%" : longText,
			Width = 300,
			Height = kind == "clipped" ? 40 : double.NaN,
			FontSize = 22,
			FlowDirection = FlowDirection.RightToLeft,
			Padding = new Thickness(25, 4, 10, 4),
			TextTrimming = kind == "trimmed" ? TextTrimming.CharacterEllipsis : kind == "clipped" ? TextTrimming.Clip : TextTrimming.None,
			TextWrapping = kind is "maxlines" or "clipped" ? TextWrapping.Wrap : TextWrapping.NoWrap,
			MaxLines = kind == "maxlines" ? 2 : 0,
			Foreground = new SolidColorBrush(Colors.Black),
		};
		try
		{
			await LoadOnWhite(textBlock);
			await AssertDrawnPhysically(textBlock, kind);
		}
		finally
		{
			WindowHelper.WindowContent = null;
		}
	}

	// Under a RenderTransform (scaled and rotated), a click on a right-to-left TextBlock's link, where the window shows it,
	// still raises its Click.
	[TestMethod]
	[PlatformSensitive]
	public async Task When_Rtl_TextBlock_Under_RenderTransform_Link_Clicked_Where_Drawn()
	{
		var clicks = 0;
		var link = new Hyperlink { Foreground = new SolidColorBrush(Colors.Blue), Inlines = { new Run { Text = "Link" } } };
		link.Click += (_, _) => clicks++;
		var textBlock = CreateThreeRuns("אבג ", "", " דהו", FlowDirection.RightToLeft, new Thickness(30, 10, 5, 0), link);
		textBlock.RenderTransform = new CompositeTransform { ScaleX = 1.3, ScaleY = 1.3, Rotation = 8 };
		var host = new Border { Width = 600, Height = 200, Background = new SolidColorBrush(Colors.White), Child = textBlock };
		try
		{
			var injector = InputInjector.TryCreate() ?? throw new InvalidOperationException("Failed to init the InputInjector");
			using var mouse = injector.GetMouse();
			mouse.MoveTo(new Point(1, 1));
			await UITestHelper.Load(host);
			await WindowHelper.WaitForIdle();
			var ink = await InkOf(host, IsBlue, "the link");
			var origin = host.GetAbsoluteBounds();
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

	// The start padding (Padding.Left) is on the right of a right-to-left TextBlock, as in WinUI: its text is drawn where the
	// engine puts it in a content box that starts Padding.Right from the left.
	[TestMethod]
	[PlatformSensitive]
	[DataRow(Content.Latin, TextAlignment.Center)]
	[DataRow(Content.Arabic, TextAlignment.Left)]
	[DataRow(Content.Latin, TextAlignment.Right)]
	public async Task When_Rtl_Padding_Start_Drawn_Where_Engine_Puts_It(Content content, TextAlignment alignment)
	{
		var textBlock = new TextBlock
		{
			Text = TextOf(content),
			Width = 300,
			FontSize = 22,
			TextAlignment = alignment,
			FlowDirection = FlowDirection.RightToLeft,
			Padding = new Thickness(40, 0, 0, 0),
			Foreground = new SolidColorBrush(Colors.Black),
		};
		try
		{
			await LoadOnWhite(textBlock);
			await AssertDrawnPhysically(textBlock, $"{content} {alignment}");
		}
		finally
		{
			WindowHelper.WindowContent = null;
		}
	}

	// A selection and its highlight, a hit-test, the caret and the IME rect of a right-to-left TextBox, against the engine's
	// numbers placed physically (the IME rect is the caret's rect, not its transformed left point).
	[TestMethod]
	[PlatformSensitive]
	[DataRow(Content.Latin)]
	[DataRow(Content.Hebrew)]
	[DataRow(Content.Arabic)]
	[DataRow(Content.Mixed)]
	public async Task When_Rtl_TextBox_Caret_Selection_And_Ime_On_Ink(Content content)
	{
		var text = TextOf(content);
		var box = new TextBox
		{
			Width = 300,
			FontSize = 20,
			Text = text,
			FlowDirection = FlowDirection.RightToLeft,
			Foreground = new SolidColorBrush(Colors.Black),
			// Not the accent color of the focused box's border.
			SelectionHighlightColor = new SolidColorBrush(Colors.Lime),
		};
		try
		{
			await LoadOnWhite(box);
			var displayBlock = box.Core.TextBoxView!.DisplayBlock;
			var bounds = PhysicalBox(displayBlock);
			var engine = displayBlock.ParsedText;
			Assert.IsTrue(displayBlock.LayoutView.IsMirrored, "the display block of a right-to-left TextBox is mirrored");

			// Before focus: no caret blinking in the ink.
			await AssertDrawnPhysically(displayBlock, $"{content}, TextBox");

			// Focus shows the delete button, which narrows the text's box and lays the text out again.
			box.Focus(FocusState.Programmatic);
			box.Select(3, 0);
			await WindowHelper.WaitForIdle();
			engine = displayBlock.ParsedText;
			bounds = PhysicalBox(displayBlock);
			var caret = displayBlock.TransformToVisual(null).TransformBounds(displayBlock.LayoutView.GetCaretRect(3, TextBlock.CaretThickness));
			Assert.AreEqual(PhysicalX(displayBlock, engine.GetCaretRect(3, TextBlock.CaretThickness).Left), caret.Left, 0.01, "caret in the root");
			Assert.IsTrue(((IImeSessionHost)box.Core).TryGetCandidateWindowRect(out var candidate));
			AssertRect(caret, candidate, 0.01, "IME candidate rect: the caret's");

			// Just past the caret of index 3, physically.
			var inRoot = new Point(caret.Left + 2, caret.Top + caret.Height / 2);
			var hit = displayBlock.LayoutView.GetIndexAt(displayBlock.TransformToVisual(null).Inverse!.TransformPoint(inRoot), false, true);
			Assert.AreEqual(engine.GetIndexAt(new Point(inRoot.X - bounds.X, caret.Top - bounds.Y + caret.Height / 2), false, true), hit, "hit-test");

			box.Select(1, 4);
			await WindowHelper.WaitForIdle();
			engine = displayBlock.ParsedText;
			var selection = await InkOf(box, c => c.A > 200 && c.G > 200 && c.R < 80 && c.B < 80, "selection");
			var boxBounds = box.GetAbsoluteBounds();
			// The highlight covers the selected characters, wherever bidi puts them: their union, placed physically.
			var selected = TextPhysical.Rect(displayBlock, Enumerable.Range(1, 4).Select(i => engine.GetGeometryPosition(i).CharacterRect).Aggregate((x, y) => RectHelper.Union(x, y)));
			var (expectedLeft, expectedRight) = (selected.Left - boxBounds.X, selected.Right - boxBounds.X);
			Assert.AreEqual(expectedLeft, selection.Left, 2, $"selection {selection} from {expectedLeft}");
			Assert.AreEqual(expectedRight, selection.Right, 2, $"selection {selection} to {expectedRight}");
			// And the highlight with the text, pixel for pixel.
			await AssertDrawnPhysically(displayBlock, $"{content}, TextBox, selected");
		}
		finally
		{
			WindowHelper.WindowContent = null;
		}
	}

	// The selection grippers of a right-to-left TextBlock: at the ends of the drawn selection, where each end's caret is drawn,
	// in Latin and in Hebrew; mirroring the element doesn't move them.
	[TestMethod]
	[PlatformSensitive]
	[DataRow(Content.Latin)]
	[DataRow(Content.Hebrew)]
	public async Task When_Rtl_TextBlock_Grippers_Placed(Content content)
	{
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
			await CloseOpenPopups();
			await UITestHelper.Load(textBlock);
			var bounds = RenderBoundsOf(textBlock);
			var injector = InputInjector.TryCreate() ?? throw new InvalidOperationException("Failed to init the InputInjector");
			using var finger = injector.GetFinger();
			// On the second word from the right, at three quarters of the width.
			finger.Press(new Point(bounds.X + bounds.Width * 3 / 4, bounds.Y + 40 + (bounds.Height - 40) / 2));
			finger.Release();
			await WindowHelper.WaitForIdle();
			Assert.IsFalse(string.IsNullOrEmpty(textBlock.SelectedText), $"the tap in {bounds} selects a word");
			await WindowHelper.WaitFor(() => textBlock.SelectionGrippersForTesting is not null, message: $"the grippers show for '{textBlock.SelectedText}'");
			await WindowHelper.WaitForIdle();
			await UITestHelper.WaitForRender();

			var highlight = await InkOf(textBlock, IsBlue, "selection");
			await AssertDrawnPhysically(textBlock, $"{content}, selected");
			var shown = textBlock.SelectionGrippersForTesting!.Value;
			var xs = new[] { shown.start.GetAbsoluteBoundsRect(), shown.end.GetAbsoluteBoundsRect() }.Select(r => r.X + r.Width / 2 - bounds.X).OrderBy(x => x).ToArray();
			var top = shown.end.GetAbsoluteBoundsRect().Y - bounds.Y;
			Assert.AreEqual(highlight.Top, top, 3, $"the grippers hang from the selected line (selection {highlight}, gripper top {top})");
			Assert.AreEqual(highlight.Left, xs[0], 2, $"a gripper at the selection's left edge (selection {highlight}, grippers at {xs[0]}, {xs[1]})");
			Assert.AreEqual(highlight.Right, xs[1], 2, $"a gripper at the selection's right edge (selection {highlight}, grippers at {xs[0]}, {xs[1]})");
		}
		finally
		{
			await CloseOpenPopups();
			WindowHelper.WindowContent = null;
			await WindowHelper.WaitForIdle();
		}
	}

	// The loupe's copy is mirrored around its own width, not its source's: the caret it magnifies is at its center.
	[TestMethod]
	[DataRow(FlowDirection.LeftToRight, Content.Latin)]
	[DataRow(FlowDirection.RightToLeft, Content.Latin)]
	[DataRow(FlowDirection.RightToLeft, Content.Hebrew)]
	public async Task When_Loupe_Copy_Centers_The_Caret(FlowDirection flowDirection, Content content)
	{
		var box = new TextBox { Width = 300, FontSize = 20, Text = TextOf(content), FlowDirection = flowDirection };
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
			Assert.AreEqual(flowDirection == FlowDirection.RightToLeft, copy.LayoutView.IsMirrored, "the copy is mirrored like its source");
			var frame = (FrameworkElement)VisualTreeHelper.GetParent(copy);
			var center = frame.TransformToVisual(null).TransformPoint(new Point(frame.ActualWidth / 2, frame.ActualHeight / 2));
			// Where the engine puts the caret in the copy, found without its text view (the copy is magnified).
			var copyCaret = TextPhysical.Point(copy, new Point(copy.ParsedText.GetRectForIndex(caret).Left, 0));
			Assert.AreEqual(center.X, copyCaret.X, 1.5, "the copy's caret is at the loupe's center");
		}
		finally
		{
			loupe.Hide();
			WindowHelper.WindowContent = null;
		}
	}

	// A long right-to-left TextBlock is drawn in bands of lines, each band under the element's flip and the view's
	// counter-mirror: it is drawn exactly where the engine puts it, a selection across bands included.
	[TestMethod]
	[PlatformSensitive]
	[DataRow(Content.Hebrew)]
	[DataRow(Content.Mixed)]
	public async Task When_Rtl_Banded_Text_Drawn_Where_Engine_Puts_It(Content content)
	{
		var lines = string.Join("\n", Enumerable.Range(0, 200).Select(i => TextOf(content) + " " + i));
		var textBlock = new TextBlock
		{
			Text = lines,
			FontSize = 14,
			FlowDirection = FlowDirection.RightToLeft,
			Padding = new Thickness(10, 0, 30, 0),
			IsTextSelectionEnabled = true,
			Foreground = new SolidColorBrush(Colors.Black),
			SelectionHighlightColor = new SolidColorBrush(Colors.Blue),
		};
		try
		{
			var scrollViewer = new ScrollViewer { Content = textBlock, Width = 300, Height = 300 };
			await LoadOnWhite(scrollViewer);
			Assert.IsNotNull(TextBandHost.Find(textBlock.Visual), "the text is banded");
			textBlock.Selection = new TextBlock.Range(25, 700);
			await WindowHelper.WaitForIdle();
			await AssertDrawnPhysically(textBlock, $"{content}, banded");

			// Further down, past the first band (32 lines): around the selection's end, and in a band far below it.
			var selectionEnd = textBlock.ParsedText.GetRectForIndex(700).Top;
			var firstBandEnd = textBlock.ParsedText.GetVisualLine(32).Bounds.Top;
			Assert.IsGreaterThan(firstBandEnd, selectionEnd - 60, "the selection's end is past the first band");
			foreach (var top in new[] { selectionEnd - 60, textBlock.ParsedText.GetVisualLine(150).Bounds.Top })
			{
				scrollViewer.ChangeView(null, top, null, disableAnimation: true);
				await WindowHelper.WaitForIdle();
				await UITestHelper.WaitForRender();
				await AssertDrawnPhysically(textBlock, $"{content}, banded, from y {top}", top);
			}
		}
		finally
		{
			WindowHelper.WindowContent = null;
		}
	}

	// RichEditBox: its ink, and the text object model's caret rect, range rect, point and hit-test, against the engine's
	// characters placed physically without the view (in the box's own coordinates, which are mirrored too).
	[TestMethod]
	[PlatformSensitive]
	[DataRow(Content.Hebrew)]
	[DataRow(Content.Arabic)]
	[DataRow(Content.Mixed)]
	public async Task When_Rtl_RichEditBox_Geometry_On_Ink(Content content)
	{
		var text = TextOf(content);
		var box = new RichEditBox { Width = 300, FontSize = 20, FlowDirection = FlowDirection.RightToLeft, Foreground = new SolidColorBrush(Colors.Black) };
		try
		{
			await LoadOnWhite(box);
			box.Document.SetText(TextSetOptions.None, text);
			await WindowHelper.WaitForIdle();
			var displayBlock = ((IImeSessionHost)box).TextBoxView!.DisplayBlock;
			Assert.IsTrue(displayBlock.LayoutView.IsMirrored, "the display block of a right-to-left RichEditBox is mirrored");
			await AssertDrawnPhysically(displayBlock, $"{content}, RichEditBox");

			var engine = displayBlock.ParsedText;
			var toBox = box.TransformToVisual(null).Inverse!;
			Rect InBox(Rect engineRect) => toBox.TransformBounds(TextPhysical.Rect(displayBlock, engineRect));

			var caret = InBox(engine.GetGeometryPosition(3).CaretRect);
			box.Document.GetRange(3, 3).GetRect(PointOptions.ClientCoordinates, out var caretRect, out _);
			AssertRect(caret, caretRect, 0.01, "ITextRange.GetRect of a caret");
			box.Document.GetRange(3, 3).GetPoint(HorizontalCharacterAlignment.Left, VerticalCharacterAlignment.Top, PointOptions.ClientCoordinates, out var caretPoint);
			Assert.AreEqual(caret.X, caretPoint.X, 0.01, "ITextRange.GetPoint x");
			Assert.AreEqual(caret.Y, caretPoint.Y, 0.01, "ITextRange.GetPoint y");

			var union = Enumerable.Range(1, 5).Select(i => engine.GetGeometryPosition(i).CharacterRect).Aggregate((x, y) => RectHelper.Union(x, y));
			box.Document.GetRange(1, 6).GetRect(PointOptions.ClientCoordinates, out var rangeRect, out _);
			AssertRect(InBox(union), rangeRect, 0.01, "ITextRange.GetRect of [1, 6)");

			// A point inside character 2 (off its middle, where a hit could round either way), physically: the engine's own
			// hit-test there.
			var character = engine.GetGeometryPosition(2).CharacterRect;
			var inside = new Point(character.X + character.Width * 0.3, character.Y + character.Height / 2);
			var inBox = toBox.TransformPoint(TextPhysical.Point(displayBlock, inside));
			var hit = box.Document.GetRangeFromPoint(inBox, PointOptions.ClientCoordinates).StartPosition;
			Assert.AreEqual(engine.GetIndexAt(inside, false, true), hit, $"GetRangeFromPoint at {inBox}");
		}
		finally
		{
			WindowHelper.WindowContent = null;
		}
	}

	// A touch press-and-hold in a RichEditBox places the caret under the finger: the Holding event is raised directly
	// (Started, touch), which is what calls the caret placement, at the engine's character drawn there.
	[TestMethod]
	[DataRow(FlowDirection.RightToLeft, Content.Hebrew)]
	[DataRow(FlowDirection.RightToLeft, Content.Mixed)]
	[DataRow(FlowDirection.RightToLeft, Content.Latin)]
	[DataRow(FlowDirection.LeftToRight, Content.Latin)]
	public async Task When_RichEditBox_Hold_Places_Caret(FlowDirection flowDirection, Content content)
	{
		var text = TextOf(content) + " " + TextOf(content);
		var box = new RichEditBox { Width = 300, FontSize = 20, FlowDirection = flowDirection };
		try
		{
			await LoadOnWhite(box);
			box.Document.SetText(TextSetOptions.None, text);
			await WindowHelper.WaitForIdle();
			var displayBlock = ((IImeSessionHost)box).TextBoxView!.DisplayBlock;
			// Two pixels into index 2's character, physically.
			var engineRect = displayBlock.ParsedText.GetRectForIndex(2);
			var inRoot = new Point(PhysicalX(displayBlock, engineRect.Left + 2), displayBlock.TransformToVisual(null).TransformPoint(new Point(0, engineRect.Top + engineRect.Height / 2)).Y);
			var inBox = box.TransformToVisual(null).Inverse!.TransformPoint(inRoot);

			var holding = new Microsoft.UI.Input.HoldingEventArgs(1, Microsoft.UI.Input.PointerDeviceType.Touch, inBox, inRoot, Microsoft.UI.Input.HoldingState.Started);
			box.SafeRaiseEvent(UIElement.HoldingEvent, new HoldingRoutedEventArgs(box, holding));
			await WindowHelper.WaitForIdle();

			var expected = displayBlock.ParsedText.GetIndexAt(new Point(engineRect.Left + 2, engineRect.Top + engineRect.Height / 2), true, true);
			Assert.AreEqual(expected, box.Document.Selection.StartPosition, "the caret at the engine's character under the finger");
			Assert.AreEqual(expected, box.Document.Selection.EndPosition, "a caret, not a selection");
		}
		finally
		{
			await CloseOpenPopups();
			WindowHelper.WindowContent = null;
			await WindowHelper.WaitForIdle();
		}
	}

	// The caret keeps its x when it moves up and down a line: Up and Down land where the engine hits the caret's own x on the
	// other line, mirrored or not (the x it remembers is a point, mapped on the same edge of a character).
	[TestMethod]
	[DataRow(false, Content.Hebrew)]
	[DataRow(false, Content.Mixed)]
	[DataRow(true, Content.Hebrew)]
	[DataRow(true, Content.Mixed)]
	public async Task When_Rtl_Caret_Keeps_Its_X_Across_Lines(bool richEditBox, Content content)
	{
		var first = TextOf(content) + " " + TextOf(content);
		var second = TextOf(content);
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
			var engine = ((IImeSessionHost)(box is RichEditBox r ? r : ((TextBox)box).Core)).TextBoxView!.DisplayBlock.ParsedText;

			// From the middle of the long first line down to the shorter second, and back up.
			Select(box, 7);
			await WindowHelper.WaitForIdle();
			var x7 = engine.GetRectForIndex(7).Left;
			var line1 = engine.GetVisualLine(1).Bounds;
			var expectedDown = engine.GetIndexAt(new Point(x7, line1.Top + line1.Height / 2), true, true);
			box.SafeRaiseEvent(UIElement.KeyDownEvent, new KeyRoutedEventArgs(box, Windows.System.VirtualKey.Down, Windows.System.VirtualKeyModifiers.None));
			await WindowHelper.WaitForIdle();
			Assert.AreEqual(expectedDown, Caret(box), "the caret after Down");

			Select(box, first.Length + 3);
			await WindowHelper.WaitForIdle();
			var x = engine.GetRectForIndex(first.Length + 3).Left;
			var line0 = engine.GetVisualLine(0).Bounds;
			var expectedUp = engine.GetIndexAt(new Point(x, line0.Top + line0.Height / 2), true, true);
			box.SafeRaiseEvent(UIElement.KeyDownEvent, new KeyRoutedEventArgs(box, Windows.System.VirtualKey.Up, Windows.System.VirtualKeyModifiers.None));
			await WindowHelper.WaitForIdle();
			Assert.AreEqual(expectedUp, Caret(box), "the caret after Up");
		}
		finally
		{
			WindowHelper.WindowContent = null;
		}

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
	[DataRow(false, "arrange")]
	[DataRow(true, "arrange")]
	[DataRow(false, "width")]
	[DataRow(true, "width")]
	public async Task When_Layout_Is_Reused_The_View_Maps_It_Like_A_Fresh_Block(bool rightToLeft, string reuse)
	{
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

			var width = SUT.RenderSize.Width;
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

	// A parent may arrange a block wider than it measured it (here a panel that measures at 200 and arranges at 300). The
	// cache then reuses the measure layout at the wider size when its lines can't break otherwise, and the view maps that
	// layout like a fresh block's laid out at 300.
	[TestMethod]
	[PlatformSensitive]
	[DataRow(false)]
	[DataRow(true)]
	public async Task When_Arranged_Wider_Than_Measured_The_View_Maps_It_Like_A_Fresh_Block(bool rightToLeft)
	{
		var padding = new Thickness(7, 3, 19, 5);
		TextBlock Create() => new()
		{
			Text = Mixed + " end",
			FontSize = 20,
			FlowDirection = rightToLeft ? FlowDirection.RightToLeft : FlowDirection.LeftToRight,
			Padding = padding,
			TextAlignment = TextAlignment.Center,
			Foreground = new SolidColorBrush(Colors.Black),
		};

		var SUT = Create();
		var host = new WiderArrangeHost { Width = 300, Children = { SUT } };
		var panel = new StackPanel { Background = new SolidColorBrush(Colors.White), HorizontalAlignment = HorizontalAlignment.Left, Children = { host } };
		try
		{
			WindowHelper.WindowContent = panel;
			await WindowHelper.WaitForLoaded(SUT);
			await WindowHelper.WaitForIdle();

			Assert.AreEqual(true, host.Reused, "the measure layout (at 200) is reusable at the arranged width (300)");
			Assert.AreEqual(300, SUT.RenderSize.Width, 0.01, "arranged at 300");
			Assert.AreEqual(300 - padding.Left - padding.Right, ((UnicodeText)SUT.ParsedText).AvailableSize.Width, 0.01, "the drawn layout is the one at the arranged width");

			var fresh = Create();
			fresh.Width = 300;
			panel.Children.Add(fresh);
			await WindowHelper.WaitForLoaded(fresh);
			await WindowHelper.WaitForIdle();

			var view = SUT.LayoutView;
			var freshView = fresh.LayoutView;
			Assert.AreEqual(freshView.IsMirrored, view.IsMirrored);
			for (var i = 0; i <= SUT.Text.Length; i++)
			{
				var rect = freshView.GetRectForIndex(i);
				AssertRect(rect, view.GetRectForIndex(i), 0.01, $"rect of {i}");
				var point = new Point(rect.X + rect.Width / 4, rect.Y + rect.Height / 2);
				Assert.AreEqual(freshView.GetIndexAt(point, false, true), view.GetIndexAt(point, false, true), $"hit-test in {i}");
			}
			Assert.AreEqual(freshView.ContentTransform, view.ContentTransform, "content transform");
			// In the screenshots' own pixels.
			await UITestHelper.WaitForRender();
			var freshInk = FindInk(await UITestHelper.ScreenShot(fresh), IsInk) ?? throw new AssertFailedException("no ink in the fresh block");
			var reusedInk = FindInk(await UITestHelper.ScreenShot(SUT), IsInk) ?? throw new AssertFailedException("no ink in the reused block");
			AssertRect(freshInk, reusedInk, 0.5, "ink");
		}
		finally
		{
			WindowHelper.WindowContent = null;
		}
	}

	// Measures its child at 200 and arranges it at its own width; records whether the measure layout was reusable there.
	private sealed partial class WiderArrangeHost : Panel
	{
		public bool? Reused { get; private set; }

		protected override Size MeasureOverride(Size availableSize)
		{
			var height = 0d;
			foreach (var child in Children)
			{
				child.Measure(new Size(200, double.PositiveInfinity));
				height = Math.Max(height, child.DesiredSize.Height);
			}
			return new Size(Width, height);
		}

		protected override Size ArrangeOverride(Size finalSize)
		{
			foreach (var child in Children)
			{
				if (child is TextBlock { ParsedText: UnicodeText measured } block)
				{
					var content = new Size(finalSize.Width - block.Padding.Left - block.Padding.Right, child.DesiredSize.Height - block.Padding.Top - block.Padding.Bottom);
					Reused = measured.TryReuseForSize(content, out _);
				}
				child.Arrange(new Rect(0, 0, finalSize.Width, child.DesiredSize.Height));
			}
			return finalSize;
		}
	}
}
