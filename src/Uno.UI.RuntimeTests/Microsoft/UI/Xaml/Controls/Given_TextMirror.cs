using System;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Documents;
using Microsoft.UI.Xaml.Media;
using Uno.UI.RuntimeTests.Helpers;
using Windows.Foundation;
using Windows.UI;
using static Private.Infrastructure.TestServices;
using Colors = Microsoft.UI.Colors;

namespace Uno.UI.RuntimeTests.Tests.Windows_UI_Xaml_Controls;

/// <summary>
/// Right-to-left text controls follow WinUI's mirror convention: the element is mirrored like any other, its text is
/// mirrored back where it is drawn, and its start padding is on its right. The expected positions are WinUI's (these tests
/// also run on native WinUI), with a few pixels of tolerance for the fonts.
/// </summary>
[TestClass]
[RunsOnUIThread]
public class Given_TextMirror
{
	private const string Latin = "Hello world.";
	private const string Arabic = "سلام عليكم";

	private static bool IsRed(Color c) => c.A > 128 && c.R > 150 && c.G < 110 && c.B < 110;

	// The x extent of the red pixels, in the host's pixels.
	private static (int left, int right) RedInk(RawBitmap bitmap) => RedInk(bitmap, 0, bitmap.Height);

	// The x extent of the red pixels in the rows from top to bottom.
	private static (int left, int right) RedInk(RawBitmap bitmap, int top, int bottom)
	{
		int left = int.MaxValue, right = -1;
		for (var y = Math.Max(top, 0); y < Math.Min(bottom, bitmap.Height); y++)
		{
			for (var x = 0; x < bitmap.Width; x++)
			{
				if (IsRed(bitmap.GetPixel(x, y)))
				{
					left = Math.Min(left, x);
					right = Math.Max(right, x);
				}
			}
		}
		return (left, right);
	}

	// A 340 x 80 left-to-right host with the element at its top left, as the WinUI measurements were taken.
	private static Grid Host(FrameworkElement element)
	{
		var host = new Grid { Width = 340, Height = 80, Background = new SolidColorBrush(Colors.White), FlowDirection = FlowDirection.LeftToRight };
		element.HorizontalAlignment = HorizontalAlignment.Left;
		element.VerticalAlignment = VerticalAlignment.Top;
		host.Children.Add(element);
		return host;
	}

	private static async Task<Grid> Show(FrameworkElement element)
	{
		var host = Host(element);
		await UITestHelper.Load(host);
		await UITestHelper.WaitForFrames();
		return host;
	}

	// Hosts one above the other, loaded at once, so one screenshot shows them all.
	private static async Task<StackPanel> ShowAll(params FrameworkElement[] hosts)
	{
		var root = new StackPanel { HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top };
		foreach (var host in hosts)
		{
			root.Children.Add(host);
		}
		await UITestHelper.Load(root);
		await UITestHelper.WaitForFrames();
		return root;
	}

	private static async Task<(int left, int right)> RedInkOf(FrameworkElement host, string context)
	{
		var stopwatch = System.Diagnostics.Stopwatch.StartNew();
		while (true)
		{
			var ink = RedInk(await UITestHelper.ScreenShot(host));
			if (ink.right >= 0)
			{
				return ink;
			}
			if (stopwatch.ElapsedMilliseconds > 5000)
			{
				Assert.Fail($"{context}: no red ink (missing font or blank render)");
			}
			await UITestHelper.WaitForFrames();
		}
	}

	// The red ink of each host from one screenshot of the root: the x extent from the host's left edge.
	private static async Task<((int left, int right)[] inks, RawBitmap bitmap)> RedInkOf(FrameworkElement root, params (FrameworkElement host, string name)[] hosts)
	{
		var stopwatch = System.Diagnostics.Stopwatch.StartNew();
		while (true)
		{
			var bitmap = await UITestHelper.ScreenShot(root);
			var inks = hosts.Select<(FrameworkElement host, string name), (int left, int right)>(h =>
			{
				var bounds = Bounds(h.host, root);
				var (left, right) = RedInk(bitmap, (int)Math.Round(bounds.Top), (int)Math.Round(bounds.Bottom));
				var x = (int)Math.Round(bounds.Left);
				return right < 0 ? (left, right) : (left - x, right - x);
			}).ToArray();
			var missing = Array.FindIndex(inks, ink => ink.right < 0);
			if (missing < 0)
			{
				return (inks, bitmap);
			}
			if (stopwatch.ElapsedMilliseconds > 5000)
			{
				Assert.Fail($"{hosts[missing].name}: no red ink (missing font or blank render)");
			}
			await UITestHelper.WaitForFrames();
		}
	}

	private static Rect Bounds(FrameworkElement element, FrameworkElement root)
		=> element.TransformToVisual(root).TransformBounds(new Rect(0, 0, element.ActualWidth, element.ActualHeight));

	// The two hosts of a screenshot draw the same, within the tolerance.
	private static void AssertSameDrawing(RawBitmap bitmap, FrameworkElement root, FrameworkElement actual, FrameworkElement expected, byte tolerance, string context)
	{
		var (a, e) = (Bounds(actual, root), Bounds(expected, root));
		int w = (int)Math.Round(a.Width), h = (int)Math.Round(a.Height);
		Assert.AreEqual(w, (int)Math.Round(e.Width), $"{context}: the hosts are the same width");
		Assert.AreEqual(h, (int)Math.Round(e.Height), $"{context}: the hosts are the same height");
		var (ax, ay, ex, ey) = ((int)Math.Round(a.X), (int)Math.Round(a.Y), (int)Math.Round(e.X), (int)Math.Round(e.Y));
		int n = 0, maxD = 0, minX = w, minY = h, maxX = -1, maxY = -1;
		var first = "";
		for (var y = 0; y < h; y++)
		{
			for (var x = 0; x < w; x++)
			{
				var (p, q) = (bitmap.GetPixel(ax + x, ay + y), bitmap.GetPixel(ex + x, ey + y));
				var d = Math.Max(Math.Max(Math.Abs(p.A - q.A), Math.Abs(p.R - q.R)), Math.Max(Math.Abs(p.G - q.G), Math.Abs(p.B - q.B)));
				if (d <= tolerance)
				{
					continue;
				}
				if (n++ == 0)
				{
					first = $" First at ({x},{y}): {p} drawn, {q} fresh.";
				}
				(maxD, minX, minY, maxX, maxY) = (Math.Max(maxD, d), Math.Min(minX, x), Math.Min(minY, y), Math.Max(maxX, x), Math.Max(maxY, y));
			}
		}
		Assert.AreEqual(0, n, $"{context}: {n} pixel(s) differ by up to {maxD} in [{minX},{minY}]-[{maxX},{maxY}] of {w}x{h}.{first}");
	}

	// WinUI: a right-to-left TextBlock of width 300 maps its x = 0 to the host's x = 300 (it is mirrored).
	[TestMethod]
	[RequiresScaling(1f)]
	[DataRow(FlowDirection.LeftToRight, 0)]
	[DataRow(FlowDirection.RightToLeft, 300)]
	public async Task When_Rtl_TextBlock_Is_Mirrored(FlowDirection flowDirection, double expectedX)
	{
		var textBlock = new TextBlock { Text = Latin, Width = 300, FontSize = 20, FlowDirection = flowDirection };
		var host = await Show(textBlock);
		try
		{
			Assert.AreEqual(expectedX, textBlock.TransformToVisual(host).TransformPoint(new Point(0, 0)).X, 0.5);
		}
		finally
		{
			WindowHelper.WindowContent = null;
		}
	}

	// What an app puts on a right-to-left TextBlock in its own coordinates acts in its mirrored space, as for any other
	// right-to-left element (WinUI: CUIElement::GetLocalTransformHelper applies the render transform before the flow
	// direction). "Hello world." at 20 px, width 200, centered in a 400 px host: x = 0 is the element's right edge.
	[TestMethod]
	[PlatformSensitive]
	[RequiresScaling(1f)]
	[DataRow("Translate", FlowDirection.RightToLeft)]
	[DataRow("Translate", FlowDirection.LeftToRight)]
	[DataRow("Scale", FlowDirection.RightToLeft)]
	[DataRow("Scale", FlowDirection.LeftToRight)]
	[DataRow("Clip", FlowDirection.RightToLeft)]
	[DataRow("Clip", FlowDirection.LeftToRight)]
	[DataRow("ChildVisual", FlowDirection.RightToLeft)]
	[DataRow("ChildVisual", FlowDirection.LeftToRight)]
	public async Task When_Rtl_TextBlock_Own_Space_Is_Mirrored(string kind, FlowDirection flowDirection)
	{
		var rtl = flowDirection == FlowDirection.RightToLeft;
		// Each state is a fresh element, with what the app puts on it set before it loads; both load together, one above
		// the other. The ink is relative to the element's left edge.
		Grid Create(bool apply)
		{
			var textBlock = new TextBlock
			{
				Text = Latin,
				Width = 200,
				FontSize = 20,
				FlowDirection = flowDirection,
				HorizontalAlignment = HorizontalAlignment.Center,
				VerticalAlignment = VerticalAlignment.Top,
				Foreground = new SolidColorBrush(kind == "ChildVisual" ? Colors.Black : Colors.Red),
			};
			if (apply)
			{
				switch (kind)
				{
					case "Translate":
						textBlock.RenderTransform = new TranslateTransform { X = 40 };
						break;
					case "Scale":
						textBlock.RenderTransform = new ScaleTransform { ScaleX = 0.5 };
						break;
					case "Clip":
						textBlock.Clip = new RectangleGeometry { Rect = new Rect(0, 0, 60, 40) };
						break;
					default:
						var compositor = Microsoft.UI.Xaml.Hosting.ElementCompositionPreview.GetElementVisual(textBlock).Compositor;
						var square = compositor.CreateSpriteVisual();
						square.Size = new System.Numerics.Vector2(30, 30);
						square.Brush = compositor.CreateColorBrush(Colors.Red);
						Microsoft.UI.Xaml.Hosting.ElementCompositionPreview.SetElementChildVisual(textBlock, square);
						break;
				}
			}
			return new Grid { Width = 400, Height = 80, Background = new SolidColorBrush(Colors.White), FlowDirection = FlowDirection.LeftToRight, Children = { textBlock } };
		}

		var hosts = kind == "ChildVisual"
			? new[] { (Create(apply: true), $"{kind} {flowDirection}") }
			: new[] { (Create(apply: false), $"{kind} {flowDirection}, before"), (Create(apply: true), $"{kind} {flowDirection}") };
		(int left, int right)[] inks;
		try
		{
			inks = (await RedInkOf(await ShowAll(hosts.Select(h => (FrameworkElement)h.Item1).ToArray()), hosts.Select(h => ((FrameworkElement)h.Item1, h.Item2)).ToArray())).inks;
		}
		finally
		{
			WindowHelper.WindowContent = null;
		}
		const int elementLeft = 100;
		(int left, int right) before = kind == "ChildVisual" ? default : (inks[0].left - elementLeft, inks[0].right - elementLeft);
		var (left, right) = (inks[^1].left - elementLeft, inks[^1].right - elementLeft);
		var message = $"{kind} {flowDirection}: ink {before.left} to {before.right}, then {left} to {right}, from the element's left edge";
		switch (kind)
		{
			case "Translate":
				// Toward the end: left when right to left.
				Assert.AreEqual(before.left + (rtl ? -40 : 40), left, 1, message);
				Assert.AreEqual(before.right + (rtl ? -40 : 40), right, 1, message);
				break;
			case "Scale":
				// Around x = 0: the element's right edge when right to left, so its right half is left.
				Assert.IsTrue(rtl ? left >= 99 && right <= 200 : left >= 0 && right <= 101, message);
				break;
			case "Clip":
				// [0, 60] of the element: its right 60 pixels when right to left.
				Assert.IsTrue(rtl ? left >= 139 && right <= 200 : left >= 0 && right <= 61, message);
				break;
			default:
				// At x = 0: the element's right edge when right to left.
				Assert.AreEqual(rtl ? 170 : 0, left, 1, message);
				Assert.AreEqual(rtl ? 199 : 29, right, 1, message);
				break;
		}
	}

	// FlyoutShowOptions.Position is in the target's own coordinates: (0, 0) of a right-to-left TextBlock is its right edge,
	// so the flyout opens there, as for any right-to-left element. (Which way it opens from that point differs from WinUI for
	// every right-to-left element, a separate matter; so the test only asks which edge it is at.)
	[TestMethod]
	[PlatformSensitive]
	[RequiresScaling(1f)]
	[DataRow(FlowDirection.RightToLeft)]
	[DataRow(FlowDirection.LeftToRight)]
	public async Task When_Rtl_TextBlock_Flyout_Position_Is_Own_Space(FlowDirection flowDirection)
	{
		var (block, content, _) = await ShowFlyoutAt(flowDirection, HorizontalAlignment.Left, new Thickness(50, 50, 0, 0), 200, new FlyoutShowOptions { Position = new Point(0, 0), Placement = FlyoutPlacementMode.BottomEdgeAlignedLeft });
		var center = (content.Left + content.Right) / 2;
		var (fromLeft, fromRight) = (Math.Abs(center - block.Left), Math.Abs(center - block.Right));
		var message = $"{flowDirection}: block {block.Left} to {block.Right}, flyout content {content.Left} to {content.Right}";
		Assert.IsTrue(flowDirection == FlowDirection.RightToLeft ? fromRight < fromLeft : fromLeft < fromRight, message);
	}

	// A flyout shown at a right-to-left TextBlock without a position (BottomEdgeAlignedLeft) starts under its text, as on WinUI:
	// the anchor is ActualWidth wide (the text's width) and, the element being mirrored, starts at its right edge. The default
	// stretched block is the case that changed: before, the anchor sat at the block's left edge, under empty space.
	[TestMethod]
	[PlatformSensitive]
	[RequiresScaling(1f)]
	[DataRow(HorizontalAlignment.Stretch)]
	[DataRow(HorizontalAlignment.Left)]
	[DataRow(HorizontalAlignment.Right)]
	[DataRow(HorizontalAlignment.Center)]
	public async Task When_Rtl_TextBlock_Flyout_Starts_Under_Text(HorizontalAlignment alignment)
	{
		var (_, content, ink) = await ShowFlyoutAt(FlowDirection.RightToLeft, alignment, new Thickness(0, 50, 0, 0), double.NaN, new FlyoutShowOptions { Placement = FlyoutPlacementMode.BottomEdgeAlignedLeft });
		Assert.IsTrue(content.Left >= ink.left && content.Left <= ink.right, $"{alignment}: flyout content at {content.Left}, text ink {ink.left} to {ink.right}");
	}

	// With a horizontal margin, the flyout of a right-to-left TextBlock still starts under its text: the anchor is ActualWidth
	// wide, the text's width without the margin (CTextBlock::GetActualWidth), from the block's right edge. The text's width
	// comes from a plain block and the presenter's inset from the same flyout on a left-to-right block, so the expectation
	// holds with any font. WinUI's x, measured with its 105 px text, is the last column, asserted on WinUI.
	[TestMethod]
	[PlatformSensitive]
	[RequiresFullWindow]
	[RequiresScaling(1f)]
	[DataRow(HorizontalAlignment.Stretch, 50, 0, 332)]
	[DataRow(HorizontalAlignment.Stretch, 0, 50, 282)]
	[DataRow(HorizontalAlignment.Left, 50, 0, 88)]
	[DataRow(HorizontalAlignment.Left, 0, 50, 38)]
	[DataRow(HorizontalAlignment.Right, 50, 0, 332)]
	[DataRow(HorizontalAlignment.Right, 0, 50, 282)]
	[DataRow(HorizontalAlignment.Center, 50, 0, 210)]
	[DataRow(HorizontalAlignment.Center, 0, 50, 160)]
	public async Task When_Rtl_TextBlock_Flyout_With_Margin_Uses_ActualWidth(HorizontalAlignment alignment, int marginLeft, int marginRight, double winUIX)
	{
		var reference = new TextBlock { Text = Latin, FontSize = 20, HorizontalAlignment = HorizontalAlignment.Left };
		await UITestHelper.Load(reference);
		var textWidth = reference.ActualWidth;

		var options = new FlyoutShowOptions { Placement = FlyoutPlacementMode.BottomEdgeAlignedLeft };
		var (ltrBlock, ltrContent, _) = await ShowFlyoutAt(FlowDirection.LeftToRight, HorizontalAlignment.Left, new Thickness(0, 50, 0, 0), double.NaN, options);
		var inset = ltrContent.Left - ltrBlock.Left;
		var (block, content, _) = await ShowFlyoutAt(FlowDirection.RightToLeft, alignment, new Thickness(marginLeft, 50, marginRight, 0), double.NaN, options);

		var message = $"{alignment}, margin {marginLeft}/{marginRight}: flyout content at {content.Left} in the host, block {block.Left} to {block.Right}, text {textWidth}, inset {inset} (WinUI: {winUIX})";
		Assert.AreEqual(block.Right - textWidth + inset, content.Left, 2, message);
#if WINAPPSDK
		Assert.AreEqual(winUIX, content.Left, 2, message);
#endif
	}

	// A TextBlock with red text in a 400 x 200 host, a flyout with a 20 x 20 content shown at it: the block's and the content's
	// bounds and the text's ink x range, in the host's coordinates.
	private static async Task<(Rect block, Rect content, (int left, int right) ink)> ShowFlyoutAt(FlowDirection flowDirection, HorizontalAlignment alignment, Thickness margin, double width, FlyoutShowOptions options)
	{
		var textBlock = new TextBlock
		{
			Text = Latin,
			Width = width,
			FontSize = 20,
			FlowDirection = flowDirection,
			HorizontalAlignment = alignment,
			VerticalAlignment = VerticalAlignment.Top,
			Margin = margin,
			Foreground = new SolidColorBrush(Colors.Red),
		};
		var host = new Grid { Width = 400, Height = 200, Background = new SolidColorBrush(Colors.White), FlowDirection = FlowDirection.LeftToRight };
		host.Children.Add(textBlock);
		var content = new Border { Width = 20, Height = 20, Background = new SolidColorBrush(Colors.Blue) };
		var flyout = new Flyout { Content = content };
		try
		{
			await UITestHelper.Load(host);
			await WindowHelper.WaitForIdle();
			var ink = await RedInkOf(host, "text");
			flyout.ShowAt(textBlock, options);
			await WindowHelper.WaitFor(() => content.ActualWidth > 0 && content.XamlRoot is not null);
			await WindowHelper.WaitForIdle();
			await UITestHelper.WaitForFrames();
			var toHost = host.TransformToVisual(null).Inverse!;
			var block = toHost.TransformBounds(textBlock.TransformToVisual(null).TransformBounds(new Rect(0, 0, textBlock.RenderSize.Width, textBlock.RenderSize.Height)));
			var contentBounds = toHost.TransformBounds(content.TransformToVisual(null).TransformBounds(new Rect(0, 0, content.ActualWidth, content.ActualHeight)));
			return (block, contentBounds, ink);
		}
		finally
		{
			flyout.Hide();
			await WindowHelper.WaitForIdle();
			WindowHelper.WindowContent = null;
			await WindowHelper.WaitForIdle();
		}
	}

	// WinUI, "Hello world." at 20 px in a right-to-left TextBlock of width 300 with Padding="40,0,0,0": Left (the start) is
	// flush right in [0, 260] (ink 157 to 258), Right (the end) flush left (2 to 103), Center centered on 130 (80 to 181).
	[TestMethod]
	[PlatformSensitive]
	[RequiresScaling(1f)]
	[DataRow(TextAlignment.Left)]
	[DataRow(TextAlignment.Right)]
	[DataRow(TextAlignment.Center)]
	public async Task When_Rtl_TextBlock_Padding_Is_Start(TextAlignment alignment)
	{
		var textBlock = new TextBlock
		{
			Text = Latin,
			Width = 300,
			FontSize = 20,
			FlowDirection = FlowDirection.RightToLeft,
			Padding = new Thickness(40, 0, 0, 0),
			TextAlignment = alignment,
			Foreground = new SolidColorBrush(Colors.Red),
		};
		var host = await Show(textBlock);
		try
		{
			var (left, right) = await RedInkOf(host, alignment.ToString());
			var message = $"{alignment}: ink {left} to {right}";
			switch (alignment)
			{
				case TextAlignment.Left:
					Assert.AreEqual(258, right, 3, message);
					break;
				case TextAlignment.Right:
					Assert.AreEqual(2, left, 3, message);
					break;
				default:
					Assert.AreEqual(130.5, (left + right) / 2.0, 3, message);
					break;
			}
		}
		finally
		{
			WindowHelper.WindowContent = null;
		}
	}

	// The placeholder TextBlock carries the template's Padding (10,5,6,6), whose start (10) is on the right in right to left,
	// as in WinUI. Measured within the platform, left to right against right to left, so the fonts don't matter:
	// - text aligned to the same physical side in both directions (a TextBox or RichEditBox placeholder detects from its
	//   content) moves by Padding.Left - Padding.Right = 4 px (WinUI: 13 to 10, 290 to 287);
	// - text aligned to the start (a PasswordBox placeholder) is the mirror image (WinUI: Latin 13 and 287, Arabic 12 and 287).
	[TestMethod]
	[PlatformSensitive]
	[RequiresScaling(1f)]
	[DataRow("TextBox", Latin)]
	[DataRow("TextBox", Arabic)]
	[DataRow("PasswordBox", Latin)]
	[DataRow("PasswordBox", Arabic)]
	[DataRow("RichEditBox", Latin)]
	[DataRow("RichEditBox", Arabic)]
	public async Task When_Rtl_Placeholder_Padding_Is_Start(string kind, string text)
	{
		var (ltrBox, rtlBox) = (PlaceholderBox(kind, text, FlowDirection.LeftToRight), PlaceholderBox(kind, text, FlowDirection.RightToLeft));
		var (ltrHost, rtlHost) = (Host(ltrBox), Host(rtlBox));
		(int left, int right) ltr, rtl;
		try
		{
			var root = await ShowAll(ltrHost, rtlHost);
			foreach (var box in new[] { ltrBox, rtlBox })
			{
				// The template's placeholder TextBlock itself: a local value wins over its template binding.
				FindDescendants<TextBlock>(box).Single(t => t.Name == "PlaceholderTextContentPresenter").Foreground = new SolidColorBrush(Colors.Red);
			}
			await UITestHelper.WaitForFrames();
			var inks = (await RedInkOf(root, (ltrHost, $"{kind} LeftToRight '{text}'"), (rtlHost, $"{kind} RightToLeft '{text}'"))).inks;
			(ltr, rtl) = (inks[0], inks[1]);
		}
		finally
		{
			WindowHelper.WindowContent = null;
		}
		var message = $"{kind} '{text}': left to right {ltr.left} to {ltr.right}, right to left {rtl.left} to {rtl.right}";
		if (kind == "PasswordBox")
		{
			Assert.AreEqual(300 - ltr.left, rtl.right, 2.5, message);
		}
		else if (text == Latin)
		{
			Assert.AreEqual(4, ltr.left - rtl.left, 1.5, message);
		}
		else
		{
			Assert.AreEqual(4, ltr.right - rtl.right, 1.5, message);
		}
	}

	private static Control PlaceholderBox(string kind, string text, FlowDirection flowDirection)
	{
		Control control = kind switch
		{
			"TextBox" => new TextBox { PlaceholderText = text },
			"PasswordBox" => new PasswordBox { PlaceholderText = text },
			_ => new RichEditBox { PlaceholderText = text },
		};
		control.Width = 300;
		control.FontSize = 20;
		control.FlowDirection = flowDirection;
		return control;
	}

	// A masked PasswordBox's bullets are at its start: WinUI, 8 bullets in a 300 px box, LTR 13 to 107, RTL 193 to 287.
	[TestMethod]
	[PlatformSensitive]
	[RequiresScaling(1f)]
	[DataRow(FlowDirection.LeftToRight)]
	[DataRow(FlowDirection.RightToLeft)]
	public async Task When_PasswordBox_Masked_Bullets_At_Start(FlowDirection flowDirection)
	{
		var box = new PasswordBox { Password = "abcdefgh", Width = 300, FlowDirection = flowDirection, Foreground = new SolidColorBrush(Colors.Red) };
		var host = await Show(box);
		try
		{
			var (left, right) = await RedInkOf(host, flowDirection.ToString());
			var message = $"{flowDirection}: bullets {left} to {right}";
			if (flowDirection == FlowDirection.LeftToRight)
			{
				Assert.AreEqual(13, left, 4, message);
			}
			else
			{
				Assert.AreEqual(287, right, 4, message);
			}
		}
		finally
		{
			WindowHelper.WindowContent = null;
		}
	}

	// The end of a long line is scrolled into view when the selection is at the end: the scroll offsets of a mirrored
	// ScrollViewer are flow-relative (0 shows the start, on the right), and so are the caret rects the boxes scroll to.
	// Focusing and selecting at once: a right-to-left box with Latin text starts scrolling to its first character when it
	// is laid out, and the selection's scroll has to replace that one even though it asks for the offset it is leaving.
	[TestMethod]
	[PlatformSensitive]
	[RequiresScaling(1f)]
	[DataRow("TextBox", FlowDirection.RightToLeft, LongLatin, false)]
	[DataRow("TextBox", FlowDirection.RightToLeft, LongLatin, true)]
	[DataRow("TextBox", FlowDirection.RightToLeft, LongHebrew, false)]
	[DataRow("TextBox", FlowDirection.RightToLeft, LongHebrew, true)]
	[DataRow("TextBox", FlowDirection.LeftToRight, LongLatin, false)]
	[DataRow("TextBox", FlowDirection.LeftToRight, LongLatin, true)]
	public Task When_TextBox_Scrolls_Selection_End_Into_View(string kind, FlowDirection flowDirection, string text, bool focusScrollEndsFirst)
		=> AssertScrollsSelectionEndIntoView(kind, flowDirection, text, focusScrollEndsFirst);

	// Native WinUI's RichEditBox leaves the end of the Hebrew row out of view after a selection set through its document
	// (measured), so the RichEditBox rows run on Uno only.
	[TestMethod]
	[PlatformSensitive]
	[RequiresScaling(1f)]
	[PlatformCondition(ConditionMode.Exclude, RuntimeTestPlatforms.WinAppSDK)]
	[DataRow("RichEditBox", FlowDirection.RightToLeft, LongLatin, false)]
	[DataRow("RichEditBox", FlowDirection.RightToLeft, LongLatin, true)]
	[DataRow("RichEditBox", FlowDirection.RightToLeft, LongHebrew, false)]
	[DataRow("RichEditBox", FlowDirection.RightToLeft, LongHebrew, true)]
	[DataRow("RichEditBox", FlowDirection.LeftToRight, LongLatin, false)]
	[DataRow("RichEditBox", FlowDirection.LeftToRight, LongLatin, true)]
	public Task When_RichEditBox_Scrolls_Selection_End_Into_View(string kind, FlowDirection flowDirection, string text, bool focusScrollEndsFirst)
		=> AssertScrollsSelectionEndIntoView(kind, flowDirection, text, focusScrollEndsFirst);

	// A template whose ScrollViewer has the other direction than the box: the selected last character is drawn in view.
	[TestMethod]
	[PlatformSensitive]
	[RequiresScaling(1f)]
	[DataRow("TextBox", FlowDirection.RightToLeft, LongLatin)]
	[DataRow("TextBox", FlowDirection.RightToLeft, LongHebrew)]
	[DataRow("TextBox", FlowDirection.LeftToRight, LongLatin)]
	[DataRow("TextBox", FlowDirection.LeftToRight, LongHebrew)]
	public Task When_TextBox_ScrollViewer_Has_The_Other_Direction_The_Selection_End_Scrolls_Into_View(string kind, FlowDirection flowDirection, string text)
		=> AssertScrollsSelectionEndIntoView(kind, flowDirection, text, focusScrollEndsFirst: true, scrollViewerOtherDirection: true);

	// Uno only, as the RichEditBox rows above: native WinUI's RichEditBox leaves the end of the Hebrew rows out of view after
	// a selection set through its document (measured).
	[TestMethod]
	[PlatformSensitive]
	[RequiresScaling(1f)]
	[PlatformCondition(ConditionMode.Exclude, RuntimeTestPlatforms.WinAppSDK)]
	[DataRow("RichEditBox", FlowDirection.RightToLeft, LongLatin)]
	[DataRow("RichEditBox", FlowDirection.RightToLeft, LongHebrew)]
	[DataRow("RichEditBox", FlowDirection.LeftToRight, LongLatin)]
	[DataRow("RichEditBox", FlowDirection.LeftToRight, LongHebrew)]
	public Task When_RichEditBox_ScrollViewer_Has_The_Other_Direction_The_Selection_End_Scrolls_Into_View(string kind, FlowDirection flowDirection, string text)
		=> AssertScrollsSelectionEndIntoView(kind, flowDirection, text, focusScrollEndsFirst: true, scrollViewerOtherDirection: true);

	// The bounds of a TextBox's selection (where iOS anchors its edit menu) span the selection's highlight, whichever way
	// the box and the text run.
	[TestMethod]
	[PlatformSensitive]
	[RequiresScaling(1f)]
	[PlatformCondition(ConditionMode.Exclude, RuntimeTestPlatforms.WinAppSDK)]
	[DataRow(FlowDirection.LeftToRight, "Hello world", false)]
	[DataRow(FlowDirection.LeftToRight, "Hello world", true)]
	[DataRow(FlowDirection.RightToLeft, "Hello world", false)]
	[DataRow(FlowDirection.RightToLeft, "Hello world", true)]
	[DataRow(FlowDirection.LeftToRight, "שלום עולם", false)]
	[DataRow(FlowDirection.LeftToRight, "שלום עולם", true)]
	[DataRow(FlowDirection.RightToLeft, "שלום עולם", false)]
	[DataRow(FlowDirection.RightToLeft, "שלום עולם", true)]
	[DataRow(FlowDirection.LeftToRight, "abc שלום def", false)]
	[DataRow(FlowDirection.LeftToRight, "abc שלום def", true)]
	[DataRow(FlowDirection.RightToLeft, "abc שלום def", false)]
	[DataRow(FlowDirection.RightToLeft, "abc שלום def", true)]
	public Task When_Selection_Bounds_Are_Read_They_Span_The_Highlight(FlowDirection flowDirection, string text, bool atEnd)
		=> AssertSelectionBoundsSpanTheHighlight(flowDirection, text, atEnd ? text.Length - 4 : 0, 4, 300, wrap: false);

	// The same over several lines: across a hard break, up to the end of a line that ends with a newline, and across a
	// wrap. Each line's part of the highlight is in the bounds.
	[TestMethod]
	[PlatformSensitive]
	[RequiresScaling(1f)]
	[PlatformCondition(ConditionMode.Exclude, RuntimeTestPlatforms.WinAppSDK)]
	[DataRow(FlowDirection.LeftToRight, "hardBreak")]
	[DataRow(FlowDirection.RightToLeft, "hardBreak")]
	[DataRow(FlowDirection.LeftToRight, "afterNewline")]
	[DataRow(FlowDirection.RightToLeft, "afterNewline")]
	[DataRow(FlowDirection.LeftToRight, "wrap")]
	[DataRow(FlowDirection.RightToLeft, "wrap")]
	public Task When_Selection_Over_Lines_Bounds_Are_Read_They_Span_The_Highlight(FlowDirection flowDirection, string shape)
		=> shape switch
		{
			"hardBreak" => AssertSelectionBoundsSpanTheHighlight(flowDirection, "abc\ndef", 1, 5, 160, wrap: false),
			"afterNewline" => AssertSelectionBoundsSpanTheHighlight(flowDirection, "abc\n", 1, 3, 160, wrap: false),
			_ => AssertSelectionBoundsSpanTheHighlight(flowDirection, "aaaa bbbb cccc dddd eeee ffff gggg hhhh", 7, 18, 160, wrap: true),
		};

	private static async Task AssertSelectionBoundsSpanTheHighlight(FlowDirection flowDirection, string text, int start, int length, double width, bool wrap)
	{
#if HAS_UNO
		// AcceptsReturn before Text: without it the box keeps only the first line.
		var box = new TextBox
		{
			AcceptsReturn = true,
			Text = text,
			Width = width,
			FontSize = 20,
			TextWrapping = wrap ? TextWrapping.Wrap : TextWrapping.NoWrap,
			FlowDirection = flowDirection,
			Foreground = new SolidColorBrush(Colors.Black),
			SelectionHighlightColor = new SolidColorBrush(Colors.Red),
			// Its red squiggles under the Hebrew words would count as highlight.
			IsSpellCheckEnabled = false,
		};
		try
		{
			await Show(box);
			box.Focus(FocusState.Programmatic);
			box.Select(start, length);
			await WindowHelper.WaitForIdle();
			await UITestHelper.WaitForFrames();

			var bitmap = await UITestHelper.ScreenShot(box);
			var (left, right) = RedInk(bitmap);
			Assert.IsTrue(right >= 0, "the selection is highlighted");
			// A screenshot is in physical order, mirrored element or not.
			var boxX = box.TransformToVisual(null).TransformBounds(new Rect(0, 0, box.ActualWidth, box.ActualHeight)).X;
			var scale = bitmap.Width / box.ActualWidth;
			var (inkLeft, inkRight) = (boxX + left / scale, boxX + (right + 1) / scale);

			Assert.IsTrue(box.Core.TryGetSelectionBoundsInRoot(out var bounds), "the selection has bounds");
			var message = $"bounds {bounds.Left:F1}..{bounds.Right:F1}, highlight {inkLeft:F1}..{inkRight:F1}";
			Assert.AreEqual(inkLeft, bounds.Left, 2.5, message);
			Assert.AreEqual(inkRight, bounds.Right, 2.5, message);
		}
		finally
		{
			WindowHelper.WindowContent = null;
		}
#else
		await Task.CompletedTask;
#endif
	}

	private const string LongLatin = "The quick brown fox jumps over the lazy dog, again and again, until the end";
	private const string LongHebrew = "שלום עולם שלום עולם שלום עולם שלום עולם שלום עולם שלום עולם";

	private static async Task AssertScrollsSelectionEndIntoView(string kind, FlowDirection flowDirection, string text, bool focusScrollEndsFirst, bool scrollViewerOtherDirection = false)
	{
		// No spell-check: its red squiggles under the Hebrew words would count as the highlight.
		Control box = kind == "TextBox"
			? new TextBox { Text = text, Width = 200, FontSize = 20, FlowDirection = flowDirection, SelectionHighlightColor = new SolidColorBrush(Colors.Red), IsSpellCheckEnabled = false }
			: new RichEditBox { Width = 200, FontSize = 20, FlowDirection = flowDirection, SelectionHighlightColor = new SolidColorBrush(Colors.Red), TextWrapping = TextWrapping.NoWrap, IsSpellCheckEnabled = false };
		try
		{
			if (scrollViewerOtherDirection)
			{
				box.Template = OtherDirectionTemplate(kind, flowDirection == FlowDirection.RightToLeft);
			}
			await UITestHelper.Load(box);
			if (box is RichEditBox reb)
			{
				reb.Document.SetText(Microsoft.UI.Text.TextSetOptions.None, text);
			}
			var scrollViewer = FindDescendants<ScrollViewer>(box).First();
			box.Focus(FocusState.Programmatic);
			if (focusScrollEndsFirst)
			{
				await WaitForScrollToEnd(scrollViewer);
			}
			// The last character selected: its highlight must be in the box once the (animated) scroll is over.
			if (box is TextBox textBox)
			{
				textBox.Select(text.Length - 1, 1);
			}
			else
			{
				((RichEditBox)box).Document.Selection.SetRange(text.Length - 1, text.Length);
			}
			await WaitForScrollToEnd(scrollViewer);
			var (left, right) = RedInk(await UITestHelper.ScreenShot(box));
			var context = $"{kind} {flowDirection}{(scrollViewerOtherDirection ? ", ScrollViewer the other way" : "")} (offset {scrollViewer.HorizontalOffset} of {scrollViewer.ScrollableWidth}, viewport {scrollViewer.ViewportWidth})";
#if HAS_UNO
			if (!scrollViewerOtherDirection)
			{
				// Where the engine puts the last character: inside the ScrollViewer, which clips the text. (Under a ScrollViewer
				// of the other direction the block has a flip of its own, which TextPhysical doesn't place; the ink decides there.)
				var block = FindDescendants<TextBlock>(scrollViewer).First();
				var last = TextPhysical.Rect(block, block.ParsedText.GetRectForIndex(text.Length - 1));
				var shown = scrollViewer.TransformToVisual(null).TransformBounds(new Rect(0, 0, scrollViewer.ActualWidth, scrollViewer.ActualHeight));
				Assert.IsTrue(
					last.Left >= shown.Left - 0.5 && last.Right <= shown.Right + 0.5,
					$"{context}: the last character ({last.Left:F1} to {last.Right:F1}) is in the ScrollViewer ({shown.Left:F1} to {shown.Right:F1})");
			}
#endif
			Assert.IsTrue(right >= 0, $"{context}: the selected last character is in view");
		}
		finally
		{
			WindowHelper.WindowContent = null;
		}
	}

	// A template whose ScrollViewer has the other direction than the box, set in XAML as an app's template would.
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

	// Until the scroll that has started, if any, has ended: the viewer's final ViewChanged, not followed by another scroll.
	// When nothing scrolls within 300 ms, nothing was going to: a scroll starts on the next frame.
	private static async Task WaitForScrollToEnd(ScrollViewer scrollViewer)
	{
		var (any, ended) = (false, false);
		void OnViewChanged(object sender, ScrollViewerViewChangedEventArgs e) => (any, ended) = (true, !e.IsIntermediate);
		scrollViewer.ViewChanged += OnViewChanged;
		try
		{
			var started = DateTime.UtcNow;
			while (DateTime.UtcNow - started < TimeSpan.FromSeconds(5))
			{
				await WindowHelper.WaitForIdle();
				if (ended || (!any && DateTime.UtcNow - started > TimeSpan.FromMilliseconds(300)))
				{
					// Settled if no new scroll starts over the next frames.
					await UITestHelper.WaitForFrames();
					await WindowHelper.WaitForIdle();
					if (ended || !any)
					{
						return;
					}
				}
				await Task.Delay(16);
			}
			Assert.Fail($"the scroll didn't end (offset {scrollViewer.HorizontalOffset})");
		}
		finally
		{
			scrollViewer.ViewChanged -= OnViewChanged;
		}
	}

	// A screenshot of a right-to-left TextBlock alone shows its text where the host shows it.
	[TestMethod]
	[PlatformSensitive]
	[RequiresScaling(1f)]
	[DataRow(Latin)]
	[DataRow(Arabic)]
	public async Task When_Rtl_Element_Screenshot_Matches_Host(string text)
	{
		var textBlock = new TextBlock { Text = text, Width = 300, FontSize = 20, FlowDirection = FlowDirection.RightToLeft, Padding = new Thickness(30, 0, 5, 0), Foreground = new SolidColorBrush(Colors.Red) };
		var host = await Show(textBlock);
		try
		{
			var inHost = await RedInkOf(host, "host");
			var alone = RedInk(await UITestHelper.ScreenShot(textBlock));
			Assert.AreEqual(inHost.left, alone.left, 1, "left edge");
			Assert.AreEqual(inHost.right, alone.right, 1, "right edge");
		}
		finally
		{
			WindowHelper.WindowContent = null;
		}
	}

	// A change that redraws part of a right-to-left TextBlock (a Run's color) redraws it where it is drawn.
	[TestMethod]
	[PlatformSensitive]
	[RequiresScaling(1f)]
	public async Task When_Rtl_TextBlock_Partial_Redraw()
	{
		var changed = new Run { Text = "عليكم", Foreground = new SolidColorBrush(Colors.Black) };
		var textBlock = new TextBlock { Width = 300, FontSize = 20, FlowDirection = FlowDirection.RightToLeft, Padding = new Thickness(30, 0, 5, 0) };
		textBlock.Inlines.Add(new Run { Text = "سلام ", Foreground = new SolidColorBrush(Colors.Black) });
		textBlock.Inlines.Add(changed);
		var host = await Show(textBlock);
		try
		{
			changed.Foreground = new SolidColorBrush(Colors.Red);
			await WindowHelper.WaitForIdle();
			var (inks, bitmap) = await RedInkOf(host, (host, "the changed run"));
			var (left, right) = inks[0];
			// Right to left, the second word is the left one: the red ink is left of the black first word.
			var blackRight = -1;
			for (var y = 0; y < bitmap.Height; y++)
			{
				for (var x = 0; x < bitmap.Width; x++)
				{
					var c = bitmap.GetPixel(x, y);
					if (c.A > 200 && c.R < 80 && c.G < 80 && c.B < 80)
					{
						blackRight = Math.Max(blackRight, x);
					}
				}
			}
			Assert.IsTrue(right < blackRight, $"the second word ({left} to {right}) is left of the first (ending at {blackRight})");
		}
		finally
		{
			WindowHelper.WindowContent = null;
		}
	}

	// FlowDirection is an input of a text element's layout and of its mirror: changed on a loaded element (or on its
	// parent), the element draws as a fresh one created with the new direction. A TextBlock keeps its shaping across
	// layouts while its inputs match, and its bands keep their recordings; both must notice the change. Text that starts
	// with neutrals takes its paragraph direction from the element, so its shaping depends on it.
	[TestMethod]
	[PlatformSensitive]
	[RequiresScaling(1f)]
	[DataRow("TextBlock", false, FlowDirection.LeftToRight)]
	[DataRow("TextBlock", false, FlowDirection.RightToLeft)]
	[DataRow("TextBlock", true, FlowDirection.LeftToRight)]
	[DataRow("TextBlock", true, FlowDirection.RightToLeft)]
	[DataRow("Neutral", false, FlowDirection.LeftToRight)]
	[DataRow("Neutral", false, FlowDirection.RightToLeft)]
	[DataRow("LongTextBlock", false, FlowDirection.LeftToRight)]
	[DataRow("LongTextBlock", false, FlowDirection.RightToLeft)]
	[DataRow("LongTextBlock", true, FlowDirection.LeftToRight)]
	[DataRow("ScrolledLongTextBlock", false, FlowDirection.LeftToRight)]
	[DataRow("ScrolledLongTextBlock", false, FlowDirection.RightToLeft)]
	public Task When_FlowDirection_Changes_On_A_Loaded_TextBlock_It_Draws_As_A_Fresh_One(string kind, bool onParent, FlowDirection from)
		=> AssertFlowDirectionChangeDrawsAsFresh(kind, onParent, from);

	// The same for the editors. Excluded on native WinUI: an editor flipped at run time there sometimes draws a few pixels
	// of its border's anti-aliasing as before the flip (its rounded bottom corners, or 3 pixels elsewhere), from run to
	// run; its text and caret never differ.
	[TestMethod]
	[PlatformSensitive]
	[RequiresScaling(1f)]
	[PlatformCondition(ConditionMode.Exclude, RuntimeTestPlatforms.WinAppSDK)]
	[DataRow("TextBox", false, FlowDirection.LeftToRight)]
	[DataRow("TextBox", false, FlowDirection.RightToLeft)]
	[DataRow("TextBox", true, FlowDirection.LeftToRight)]
	[DataRow("PasswordBox", false, FlowDirection.LeftToRight)]
	[DataRow("PasswordBox", true, FlowDirection.RightToLeft)]
	[DataRow("RichEditBox", false, FlowDirection.LeftToRight)]
	[DataRow("RichEditBox", false, FlowDirection.RightToLeft)]
	[DataRow("RichEditBox", true, FlowDirection.LeftToRight)]
	public Task When_FlowDirection_Changes_On_A_Loaded_Editor_It_Draws_As_A_Fresh_One(string kind, bool onParent, FlowDirection from)
		=> AssertFlowDirectionChangeDrawsAsFresh(kind, onParent, from);

	private static async Task AssertFlowDirectionChangeDrawsAsFresh(string kind, bool onParent, FlowDirection from)
	{
		var to = from == FlowDirection.LeftToRight ? FlowDirection.RightToLeft : FlowDirection.LeftToRight;
		const string text = "abc שלום def 12";
		var isLong = kind is "LongTextBlock" or "ScrolledLongTextBlock";
		FrameworkElement Create() => kind switch
		{
			"TextBlock" => new TextBlock { Text = text, Width = 300, FontSize = 20, Padding = new Thickness(30, 4, 8, 4), TextAlignment = TextAlignment.Left },
			"Neutral" => new TextBlock { Text = "12 (34) - 56", Width = 300, FontSize = 20, TextAlignment = TextAlignment.Left },
			"LongTextBlock" or "ScrolledLongTextBlock" => new TextBlock
			{
				Text = string.Join(" ", Enumerable.Repeat(text, 400)),
				Width = 300,
				FontSize = 20,
				Padding = new Thickness(30, 4, 8, 4),
				TextWrapping = TextWrapping.Wrap,
			},
			"TextBox" => new TextBox { Text = text, Width = 300, FontSize = 20 },
			"PasswordBox" => new PasswordBox { Password = "secret", Width = 300, FontSize = 20 },
			_ => CreateRichEditBox(),
		};
		RichEditBox CreateRichEditBox()
		{
			var box = new RichEditBox { Width = 300, FontSize = 20 };
			box.Document.SetText(Microsoft.UI.Text.TextSetOptions.None, text);
			return box;
		}
		// A long block is in a scroll viewer, unconstrained in height, so it lays out all its lines and draws them in bands;
		// the scrolled one shows bands from the middle of the text, partly in view. Its scroll bar is hidden: whether its
		// indicator still shows depends on the time since the scroll.
		Grid Host(FrameworkElement element) => new()
		{
			Width = 340,
			Height = isLong ? 400 : 80,
			Background = new SolidColorBrush(Colors.White),
			Children = { isLong ? new ScrollViewer { Content = element, VerticalScrollBarVisibility = ScrollBarVisibility.Hidden } : element },
		};
		void SetDirection(FrameworkElement element, Grid host, FlowDirection direction)
		{
			if (onParent)
			{
				host.FlowDirection = direction;
			}
			else
			{
				element.FlowDirection = direction;
			}
		}
		async Task Scroll(Grid host)
		{
			if (kind == "ScrolledLongTextBlock")
			{
				((ScrollViewer)host.Children[0]).ChangeView(null, 1503, null, true);
				await WindowHelper.WaitForIdle();
				await UITestHelper.WaitForFrames();
			}
		}

		var SUT = Create();
		SUT.HorizontalAlignment = HorizontalAlignment.Left;
		SUT.VerticalAlignment = VerticalAlignment.Top;
		var host = Host(SUT);
		SetDirection(SUT, host, from);
		var panel = new StackPanel { HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top, Children = { host } };
		try
		{
			WindowHelper.WindowContent = panel;
			await WindowHelper.WaitForLoaded(SUT);
			await WindowHelper.WaitForIdle();
			await UITestHelper.WaitForFrames();
			await Scroll(host);

			SetDirection(SUT, host, to);
			await WindowHelper.WaitForIdle();
			await UITestHelper.WaitForFrames();

			var fresh = Create();
			fresh.HorizontalAlignment = HorizontalAlignment.Left;
			fresh.VerticalAlignment = VerticalAlignment.Top;
			var freshHost = Host(fresh);
			SetDirection(fresh, freshHost, to);
			panel.Children.Add(freshHost);
			await WindowHelper.WaitForLoaded(fresh);
			await WindowHelper.WaitForIdle();
			await UITestHelper.WaitForFrames();
			await Scroll(freshHost);

			Assert.AreEqual(to, SUT.FlowDirection);
#if HAS_UNO
			if (isLong)
			{
				Assert.IsTrue(((TextBlock)SUT).BandCountForTesting > 0, "the long block draws in bands");
			}
#endif
			AssertSameDrawing(await UITestHelper.ScreenShot(panel), panel, host, freshHost, tolerance: 10, $"{kind}, {(onParent ? "parent" : "element")} {from} to {to}");
		}
		finally
		{
			WindowHelper.WindowContent = null;
		}
	}

	// A Run's own FlowDirection is an input of the shaping, read with the run's other formatting: changed on a loaded block,
	// it draws as a fresh one.
	[TestMethod]
	[PlatformSensitive]
	[RequiresScaling(1f)]
	[DataRow(FlowDirection.LeftToRight, FlowDirection.LeftToRight)]
	[DataRow(FlowDirection.LeftToRight, FlowDirection.RightToLeft)]
	[DataRow(FlowDirection.RightToLeft, FlowDirection.LeftToRight)]
	[DataRow(FlowDirection.RightToLeft, FlowDirection.RightToLeft)]
	public async Task When_Run_FlowDirection_Changes_It_Draws_As_A_Fresh_One(FlowDirection block, FlowDirection runFrom)
	{
		var runTo = runFrom == FlowDirection.LeftToRight ? FlowDirection.RightToLeft : FlowDirection.LeftToRight;
		(TextBlock textBlock, Run run, Grid host) Build(FlowDirection runDirection)
		{
			var run = new Run { Text = "12 (ab) שלום 3", FlowDirection = runDirection };
			var textBlock = new TextBlock { FontSize = 20, Width = 300, FlowDirection = block, HorizontalAlignment = HorizontalAlignment.Left };
			textBlock.Inlines.Add(new Run { Text = "x " });
			textBlock.Inlines.Add(run);
			textBlock.Inlines.Add(new Run { Text = " y" });
			return (textBlock, run, new Grid { Width = 320, Height = 40, Background = new SolidColorBrush(Colors.White), Children = { textBlock } });
		}

		var (SUT, sutRun, sutHost) = Build(runFrom);
		var panel = new StackPanel { HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top, Children = { sutHost } };
		try
		{
			WindowHelper.WindowContent = panel;
			await WindowHelper.WaitForLoaded(SUT);
			await WindowHelper.WaitForIdle();
			await UITestHelper.WaitForFrames();
			sutRun.FlowDirection = runTo;
			await WindowHelper.WaitForIdle();
			await UITestHelper.WaitForFrames();

			var (fresh, _, freshHost) = Build(runTo);
			panel.Children.Add(freshHost);
			await WindowHelper.WaitForLoaded(fresh);
			await WindowHelper.WaitForIdle();
			await UITestHelper.WaitForFrames();
			AssertSameDrawing(await UITestHelper.ScreenShot(panel), panel, sutHost, freshHost, tolerance: 10, $"block {block}, run {runFrom} to {runTo}");
		}
		finally
		{
			WindowHelper.WindowContent = null;
		}
	}

	// A right-to-left block draws its text mirrored back across its arranged width. Widened by arrange only (a sibling widens
	// its panel: it is measured the same, so a line that neither wraps nor aligns to its physical right keeps its layout), it
	// draws as a fresh one at the new width. A left-to-right block's drawing doesn't depend on its width: it keeps its recording.
	[TestMethod]
	[PlatformSensitive]
	[RequiresScaling(1f)]
	[DataRow(FlowDirection.RightToLeft, TextAlignment.Right)]
	[DataRow(FlowDirection.RightToLeft, TextAlignment.Left)]
	[DataRow(FlowDirection.LeftToRight, TextAlignment.Left)]
	public async Task When_TextBlock_Arranged_Wider_It_Draws_As_A_Fresh_One(FlowDirection flowDirection, TextAlignment alignment)
	{
		(TextBlock textBlock, Border grow, StackPanel host) Build(double width)
		{
			var textBlock = new TextBlock { Text = Latin, FontSize = 20, TextAlignment = alignment, Foreground = new SolidColorBrush(Colors.Red) };
			var grow = new Border { Width = width, Height = 4 };
			return (textBlock, grow, new StackPanel { FlowDirection = flowDirection, HorizontalAlignment = HorizontalAlignment.Left, Background = new SolidColorBrush(Colors.White), Children = { textBlock, grow } });
		}

		var (SUT, grow, sutHost) = Build(250);
		var panel = new StackPanel { HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top, Children = { sutHost } };
		try
		{
			WindowHelper.WindowContent = panel;
			await WindowHelper.WaitForLoaded(SUT);
			await WindowHelper.WaitForIdle();
			await UITestHelper.WaitForFrames();
#if HAS_UNO
			var keepsLayout = (flowDirection == FlowDirection.RightToLeft) == (alignment == TextAlignment.Right);
			var parsedText = SUT.ParsedText;
			var draws = 0;
			EventHandler onDrawingFinished = (_, _) => draws++;
			SUT.DrawingFinished += onDrawingFinished;
#endif
			grow.Width = 350;
			await WindowHelper.WaitForIdle();
			await UITestHelper.WaitForFrames();
#if HAS_UNO
			SUT.DrawingFinished -= onDrawingFinished;
			Assert.AreEqual(350, SUT.RenderSize.Width, 0.5, "The sibling widens the block's slot");
			if (keepsLayout)
			{
				Assert.AreSame(parsedText, SUT.ParsedText, "Only the arrange changed: the block keeps its layout");
			}
			if (flowDirection == FlowDirection.LeftToRight)
			{
				Assert.AreEqual(0, draws, "A left-to-right block's drawing doesn't depend on its width: its recording is kept");
			}
#endif

			var (fresh, _, freshHost) = Build(350);
			panel.Children.Add(freshHost);
			await WindowHelper.WaitForLoaded(fresh);
			await WindowHelper.WaitForIdle();
			await UITestHelper.WaitForFrames();
			var inks = (await RedInkOf(panel, (sutHost, "widened"), (freshHost, "fresh"))).inks;
			var ((sutLeft, sutRight), (freshLeft, freshRight)) = (inks[0], inks[1]);
			Assert.AreEqual(freshLeft, sutLeft, 2, $"The widened block's text starts where a fresh one's does ({sutLeft}..{sutRight} vs {freshLeft}..{freshRight}).");
			Assert.AreEqual(freshRight, sutRight, 2, $"The widened block's text ends where a fresh one's does ({sutLeft}..{sutRight} vs {freshLeft}..{freshRight}).");
		}
		finally
		{
			WindowHelper.WindowContent = null;
		}
	}

	private static System.Collections.Generic.IEnumerable<T> FindDescendants<T>(DependencyObject root) where T : DependencyObject
	{
		for (var i = 0; i < VisualTreeHelper.GetChildrenCount(root); i++)
		{
			var child = VisualTreeHelper.GetChild(root, i);
			if (child is T match)
			{
				yield return match;
			}
			foreach (var descendant in FindDescendants<T>(child))
			{
				yield return descendant;
			}
		}
	}
}
