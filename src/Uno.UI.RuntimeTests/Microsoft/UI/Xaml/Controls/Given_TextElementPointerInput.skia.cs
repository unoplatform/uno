#if HAS_UNO
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.UI.Input;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Documents;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Uno.Extensions;
using Uno.UI.DevTools.Input;
using Uno.UI.RuntimeTests.Helpers;
using Windows.Foundation;
using Windows.System;
using Windows.UI.Input.Preview.Injection;
using static Private.Infrastructure.TestServices;

#nullable enable

namespace Uno.UI.RuntimeTests.Tests.Windows_UI_Xaml_Controls;

// The link input TextBlock, RichTextBlock and RichTextBlockOverflow share, as WinUI's CTextBlock::OnPointerPressed,
// OnPointerMoved, OnPointerReleased, OnPointerExited and OnTapped: the press records the link, the tap on it clicks it,
// and the link's visual state follows the pointer.
[TestClass]
[RunsOnUIThread]
public class Given_TextElementPointerInput
{
	private const int DoubleTapDelay = 600;

	public enum Host
	{
		TextBlock,
		RichTextBlock,
		Overflow,
	}

	// CTextBlock::OnTapped clicks the pressed link inside the element's Tapped handling: the app's Tapped handlers, on the
	// element and above it, run after the click and see the tap handled.
	[TestMethod]
	[Timeout(60_000)]
	[DataRow(Host.TextBlock, FlowDirection.LeftToRight)]
	[DataRow(Host.TextBlock, FlowDirection.RightToLeft)]
	[DataRow(Host.RichTextBlock, FlowDirection.LeftToRight)]
	[DataRow(Host.RichTextBlock, FlowDirection.RightToLeft)]
	[DataRow(Host.Overflow, FlowDirection.LeftToRight)]
	public async Task When_Link_Click_Raised_From_Tapped(Host host, FlowDirection flowDirection)
	{
		var sut = await LoadLink(host, flowDirection);
		var log = new List<string>();
		sut.Link.Click += (_, _) => log.Add("click");
		sut.Element.AddHandler(UIElement.TappedEvent, new TappedEventHandler((_, e) => log.Add($"tapped handled={e.Handled}")), handledEventsToo: true);
		sut.Root.AddHandler(UIElement.TappedEvent, new TappedEventHandler((_, e) => log.Add($"ancestor tapped handled={e.Handled}")), handledEventsToo: true);
		try
		{
			using var mouse = InputInjector.TryCreate()!.GetMouse();
			mouse.MoveTo(sut.LinkPoint);
			mouse.Press();
			mouse.Release();
			await WindowHelper.WaitForIdle();

			Assert.AreEqual("click, tapped handled=True, ancestor tapped handled=True", string.Join(", ", log));
		}
		finally
		{
			await Cleanup();
		}
	}

	// A drag along the link is no tap: no click (#24724).
	[TestMethod]
	[Timeout(60_000)]
	[DataRow(Host.TextBlock, false)]
	[DataRow(Host.TextBlock, true)]
	[DataRow(Host.RichTextBlock, true)]
	[DataRow(Host.Overflow, true)]
	public async Task When_Link_Drag_Within_Link_Does_Not_Click(Host host, bool selectable)
	{
		var sut = await LoadLink(host, FlowDirection.LeftToRight, selectable: selectable, linkText: "a long link to drag along");
		var clicks = 0;
		sut.Link.Click += (_, _) => clicks++;
		try
		{
			using var mouse = InputInjector.TryCreate()!.GetMouse();
			mouse.MoveTo(sut.LinkPoint);
			mouse.Press();
			mouse.MoveTo(new Point(sut.LinkPoint.X + 60, sut.LinkPoint.Y), steps: 6);
			Assert.AreEqual(sut.Link, LinkAt(sut, new Point(sut.LinkPoint.X + 60, sut.LinkPoint.Y)), "the drag stays on the link");
			mouse.Release();
			await WindowHelper.WaitForIdle();

			Assert.AreEqual(0, clicks);
		}
		finally
		{
			await Cleanup();
		}
	}

	// A touch hold is no tap: no click (#24724), with or without selection (the hold is then the manager's).
	[TestMethod]
	[Timeout(60_000)]
	[DataRow(Host.TextBlock, false)]
	[DataRow(Host.TextBlock, true)]
	[DataRow(Host.RichTextBlock, true)]
	[DataRow(Host.Overflow, true)]
	public async Task When_Link_Touch_Long_Press_Does_Not_Click(Host host, bool selectable)
	{
		var sut = await LoadLink(host, FlowDirection.LeftToRight, selectable: selectable);
		var clicks = 0;
		sut.Link.Click += (_, _) => clicks++;
		try
		{
			// Injected touches are stamped by the injector's own clock, which a Task.Delay doesn't advance: the release
			// carries the hold's length, as a real lift would, also where no recognizer on the path takes holds.
			var injector = InputInjector.TryCreate()!;
			injector.InjectTouchInput(new[] { Uno.UI.DevTools.Input.Finger.GetPress(42, sut.LinkPoint) });
			await Task.Delay(1500);
			var release = Uno.UI.DevTools.Input.Finger.GetRelease(42, sut.LinkPoint);
			var info = release.PointerInfo;
			info.TimeOffsetInMilliseconds = 1500;
			release.PointerInfo = info;
			injector.InjectTouchInput(new[] { release });
			await WindowHelper.WaitForIdle();

			Assert.AreEqual(0, clicks);
		}
		finally
		{
			await Cleanup();
		}
	}

	// CTextBlock::OnPointerExited ends the press: back on the link, the release doesn't click.
	[TestMethod]
	[Timeout(60_000)]
	[DataRow(Host.TextBlock)]
	[DataRow(Host.RichTextBlock)]
	[DataRow(Host.Overflow)]
	public async Task When_Link_Left_Element_And_Reentered_Release_Does_Not_Click(Host host)
	{
		var sut = await LoadLink(host, FlowDirection.LeftToRight, selectable: false);
		var clicks = 0;
		sut.Link.Click += (_, _) => clicks++;
		try
		{
			using var mouse = InputInjector.TryCreate()!.GetMouse();
			mouse.MoveTo(sut.LinkPoint);
			mouse.Press();
			mouse.MoveTo(Above(sut.Element), steps: 4);
			mouse.MoveTo(sut.LinkPoint, steps: 4);
			mouse.Release();
			await WindowHelper.WaitForIdle();

			Assert.AreEqual(0, clicks);
		}
		finally
		{
			await Cleanup();
		}
	}

	// Without selection nothing captures a link press: a release away from the element reaches nothing, and no capture is
	// lost.
	[TestMethod]
	[Timeout(60_000)]
	[DataRow(Host.TextBlock)]
	[DataRow(Host.RichTextBlock)]
	[DataRow(Host.Overflow)]
	public async Task When_Link_Press_Selection_Off_Takes_No_Capture(Host host)
	{
		var sut = await LoadLink(host, FlowDirection.LeftToRight, selectable: false);
		var (clicks, captureLost, released) = (0, 0, 0);
		sut.Link.Click += (_, _) => clicks++;
		sut.Element.PointerCaptureLost += (_, _) => captureLost++;
		sut.Element.AddHandler(UIElement.PointerReleasedEvent, new PointerEventHandler((_, _) => released++), handledEventsToo: true);
		try
		{
			using var mouse = InputInjector.TryCreate()!.GetMouse();
			mouse.MoveTo(sut.LinkPoint);
			mouse.Press();
			Assert.AreEqual(0, sut.Element.PointerCaptures?.Count ?? 0, "the press captures nothing");
			mouse.MoveTo(Above(sut.Element), steps: 4);
			mouse.Release();
			await WindowHelper.WaitForIdle();

			Assert.AreEqual("clicks 0, capture lost 0, released 0", $"clicks {clicks}, capture lost {captureLost}, released {released}");
		}
		finally
		{
			await Cleanup();
		}
	}

	// CTextBlock::OnPointerPressed: with selection on, a TextBlock's link press is the selection manager's too: it captures,
	// a drag selects, and the release away from the link loses the capture and clicks nothing.
	[TestMethod]
	[Timeout(60_000)]
	[DataRow(FlowDirection.LeftToRight)]
	[DataRow(FlowDirection.RightToLeft)]
	public async Task When_Link_Press_Selection_On_Captures_And_Drag_Selects(FlowDirection flowDirection)
	{
		var sut = await LoadLink(Host.TextBlock, flowDirection, selectable: true);
		var (clicks, captureLost) = (0, 0);
		sut.Link.Click += (_, _) => clicks++;
		sut.Element.PointerCaptureLost += (_, _) => captureLost++;
		try
		{
			using var mouse = InputInjector.TryCreate()!.GetMouse();
			mouse.MoveTo(sut.LinkPoint);
			mouse.Press();
			Assert.AreEqual(1, sut.Element.PointerCaptures?.Count ?? 0, "the manager captures");
			mouse.MoveTo(sut.PlainPoint, steps: 6);
			Assert.IsFalse(string.IsNullOrEmpty(sut.SelectedText()), "the drag selects before the release");
			mouse.Release();
			await WindowHelper.WaitForIdle();

			Assert.IsFalse(string.IsNullOrEmpty(sut.SelectedText()), "the release keeps what the drag selected");
			Assert.AreEqual("clicks 0, capture lost 1", $"clicks {clicks}, capture lost {captureLost}");
		}
		finally
		{
			await Cleanup();
		}
	}

	// CRichTextBlock::OnPointerPressed and CRichTextBlockOverflow::OnPointerPressed keep the selection manager out of a link
	// press (processSelection = false), selection on or not: no capture, a drag from the link selects nothing, and the
	// selection made before stays.
	[TestMethod]
	[Timeout(60_000)]
	[DataRow(Host.RichTextBlock, FlowDirection.LeftToRight)]
	[DataRow(Host.RichTextBlock, FlowDirection.RightToLeft)]
	[DataRow(Host.Overflow, FlowDirection.LeftToRight)]
	public async Task When_RichTextBlock_Link_Press_Selection_On_Takes_No_Capture(Host host, FlowDirection flowDirection)
	{
		var sut = await LoadLink(host, flowDirection, selectable: true);
		var (clicks, captureLost) = (0, 0);
		sut.Link.Click += (_, _) => clicks++;
		sut.Element.PointerCaptureLost += (_, _) => captureLost++;
		try
		{
			var richTextBlock = sut.Master ?? (RichTextBlock)sut.Element;
			var plain = (Run)((Paragraph)richTextBlock.Blocks[^1]).Inlines[0];
			richTextBlock.Select(plain.ContentStart!, plain.ContentStart!.GetPositionAtOffset(5, LogicalDirection.Forward)!);
			await WindowHelper.WaitForIdle();
			Assert.AreEqual("plain", sut.SelectedText());

			using var mouse = InputInjector.TryCreate()!.GetMouse();
			mouse.MoveTo(sut.LinkPoint);
			mouse.Press();
			var captures = sut.Element.PointerCaptures?.Count ?? 0;
			mouse.MoveTo(sut.PlainPoint, steps: 6);
			mouse.Release();
			await WindowHelper.WaitForIdle();

			Assert.AreEqual("captures 0, clicks 0, capture lost 0, selected 'plain'", $"captures {captures}, clicks {clicks}, capture lost {captureLost}, selected '{sut.SelectedText()}'");
		}
		finally
		{
			await Cleanup();
		}
	}

	// TextBlock, mouse: CTextBlock::OnPointerPressed focuses the link before the selection manager's press, so the
	// element's selection isn't shown there (TextSelectionManager::IsSelectionVisible) and OnSelectionPointerPressed
	// collapses it at the press, even for a press inside it; the manager captures. RichTextBlock and the overflow page keep
	// their manager out of a link press (CRichTextBlock::OnPointerPressed, CRichTextBlockOverflow::OnPointerPressed), so the
	// selection stays. Touch and pen: TextSelectionManager::OnPointerPressed takes only a left mouse button or a pen barrel
	// button, and OnTapped clicks the link instead of the selection's tap, so the selection stays. The tap clicks the link
	// in all of them.
	[TestMethod]
	[Timeout(60_000)]
	[DataRow(Host.TextBlock, PointerDeviceType.Mouse)]
	[DataRow(Host.TextBlock, PointerDeviceType.Touch)]
	[DataRow(Host.TextBlock, PointerDeviceType.Pen)]
	[DataRow(Host.RichTextBlock, PointerDeviceType.Mouse)]
	[DataRow(Host.RichTextBlock, PointerDeviceType.Touch)]
	[DataRow(Host.RichTextBlock, PointerDeviceType.Pen)]
	[DataRow(Host.Overflow, PointerDeviceType.Mouse)]
	[DataRow(Host.Overflow, PointerDeviceType.Touch)]
	public async Task When_Link_Pressed_Inside_Shown_Selection(Host host, PointerDeviceType device)
	{
		var sut = await LoadLink(host, FlowDirection.LeftToRight, selectable: true);
		var (clicks, captures) = (0, -1);
		sut.Link.Click += (_, _) => clicks++;
		try
		{
			if (sut.Element is TextBlock textBlock)
			{
				textBlock.Focus(FocusState.Programmatic);
				textBlock.SelectAll();
			}
			else
			{
				var richTextBlock = sut.Master ?? (RichTextBlock)sut.Element;
				richTextBlock.Focus(FocusState.Programmatic);
				richTextBlock.SelectAll();
			}

			await WindowHelper.WaitForIdle();
			var selectedBefore = sut.SelectedText();
			StringAssert.Contains(selectedBefore, "LINKLINK", "the press lands inside the selection");

			var injector = InputInjector.TryCreate()!;
			switch (device)
			{
				case PointerDeviceType.Mouse:
					using (var mouse = injector.GetMouse())
					{
						mouse.MoveTo(sut.LinkPoint);
						mouse.Press();
						captures = sut.Element.PointerCaptures?.Count ?? 0;
						mouse.Release();
					}
					break;
				case PointerDeviceType.Touch:
					using (var finger = injector.GetFinger())
					{
						finger.Press(sut.LinkPoint);
						captures = sut.Element.PointerCaptures?.Count ?? 0;
						finger.Release();
					}
					break;
				default:
					using (var pen = injector.GetPen())
					{
						pen.Press(sut.LinkPoint);
						captures = sut.Element.PointerCaptures?.Count ?? 0;
						pen.Release();
					}
					break;
			}

			await WindowHelper.WaitForIdle();

			var collapses = host == Host.TextBlock && device == PointerDeviceType.Mouse;
			var expected = device == PointerDeviceType.Mouse
				? $"captures {(collapses ? 1 : 0)}, clicks 1, selected '{(collapses ? "" : selectedBefore)}'"
				: $"clicks 1, selected '{selectedBefore}'";
			var actual = (device == PointerDeviceType.Mouse ? $"captures {captures}, " : "") + $"clicks {clicks}, selected '{sut.SelectedText()}'";
			Assert.AreEqual(expected, actual);
		}
		finally
		{
			await Cleanup();
		}
	}

	// CTextBlock::OnPointerMoved: the pressed link shows as pressed while the pressed mouse is over it, and not elsewhere in
	// the element. Back on it, it shows as pressed again (WinUI source only).
	[TestMethod]
	[Timeout(60_000)]
	[DataRow(Host.TextBlock, FlowDirection.LeftToRight)]
	[DataRow(Host.TextBlock, FlowDirection.RightToLeft)]
	[DataRow(Host.RichTextBlock, FlowDirection.LeftToRight)]
	[DataRow(Host.Overflow, FlowDirection.LeftToRight)]
	public async Task When_Link_Pressed_Visual_Follows_Pointer(Host host, FlowDirection flowDirection)
	{
		var sut = await LoadLink(host, flowDirection, selectable: false);
		try
		{
			using var mouse = InputInjector.TryCreate()!.GetMouse();
			var states = new List<HyperlinkVisualState>();
			mouse.MoveTo(sut.LinkPoint);
			states.Add(sut.Link.VisualState);
			mouse.Press();
			states.Add(sut.Link.VisualState);
			mouse.MoveTo(sut.PlainPoint, steps: 4);
			states.Add(sut.Link.VisualState);
			mouse.MoveTo(sut.LinkPoint, steps: 4);
			states.Add(sut.Link.VisualState);
			mouse.Release();
			states.Add(sut.Link.VisualState);
			mouse.MoveTo(Above(sut.Element), steps: 4);
			states.Add(sut.Link.VisualState);

			Assert.AreEqual("PointerOver, Pressed, Normal, Pressed, PointerOver, Normal", string.Join(", ", states));
		}
		finally
		{
			await Cleanup();
		}
	}

	// CTextBlock::OnPointerReleased: a touch release leaves the link as normal, and the tap clicks it.
	[TestMethod]
	[Timeout(60_000)]
	[DataRow(Host.TextBlock)]
	[DataRow(Host.RichTextBlock)]
	[DataRow(Host.Overflow)]
	public async Task When_Link_Touch_Release_Returns_To_Normal(Host host)
	{
		var sut = await LoadLink(host, FlowDirection.LeftToRight);
		var clicks = 0;
		sut.Link.Click += (_, _) => clicks++;
		try
		{
			using var finger = InputInjector.TryCreate()!.GetFinger();
			finger.Press(sut.LinkPoint);
			var pressed = sut.Link.VisualState;
			finger.Release();
			await WindowHelper.WaitForIdle();

			Assert.AreEqual("Pressed, Normal, clicks 1", $"{pressed}, {sut.Link.VisualState}, clicks {clicks}");
		}
		finally
		{
			await Cleanup();
		}
	}

	// The touch release returns the link to normal before the tap clicks it, so a Click handler sees the normal brush.
	[TestMethod]
	[Timeout(60_000)]
	[DataRow(Host.TextBlock)]
	[DataRow(Host.RichTextBlock)]
	[DataRow(Host.Overflow)]
	public async Task When_Link_Touch_Tapped_Click_Sees_Normal_Brush(Host host)
	{
		var sut = await LoadLink(host, FlowDirection.LeftToRight);
		var normal = sut.Link.Foreground;
		var seen = new List<Brush>();
		sut.Link.Click += (_, _) => seen.Add(sut.Link.Foreground);
		try
		{
			using var finger = InputInjector.TryCreate()!.GetFinger();
			finger.Press(sut.LinkPoint);
			var pressed = sut.Link.Foreground;
			finger.Release();
			await WindowHelper.WaitForIdle();

			Assert.AreNotSame(normal, pressed, "the press shows the pressed brush");
			Assert.AreEqual(1, seen.Count, "clicks");
			Assert.AreSame(normal, seen[0], "the Click handler sees the normal brush");
		}
		finally
		{
			await Cleanup();
		}
	}

	// A canceled touch (the system took the contact) leaves the link as normal with its underline, and clicks nothing.
	[TestMethod]
	[Timeout(60_000)]
	[DataRow(Host.TextBlock)]
	[DataRow(Host.RichTextBlock)]
	[DataRow(Host.Overflow)]
	public async Task When_Link_Touch_Canceled_Returns_To_Normal(Host host)
	{
		var sut = await LoadLink(host, FlowDirection.LeftToRight);
		var clicks = 0;
		sut.Link.Click += (_, _) => clicks++;
		var injector = InputInjector.TryCreate()!;
		try
		{
			injector.InjectTouchInput([Finger.GetPress(42, sut.LinkPoint)]);
			var pressed = $"{sut.Link.VisualState}, underline hidden {sut.Link.IsUnderlineHidden}";
			injector.InjectTouchInput(
			[
				new InjectedInputTouchInfo
				{
					PointerInfo = new()
					{
						PointerId = 42,
						PixelLocation = new() { PositionX = (int)sut.LinkPoint.X, PositionY = (int)sut.LinkPoint.Y },
						PointerOptions = InjectedInputPointerOptions.Canceled,
					},
				},
			]);
			await WindowHelper.WaitForIdle();

			Assert.AreEqual("Pressed, underline hidden True", pressed);
			Assert.AreEqual("Normal, underline hidden False, clicks 0", $"{sut.Link.VisualState}, underline hidden {sut.Link.IsUnderlineHidden}, clicks {clicks}");
		}
		finally
		{
			injector.UninitializeTouchInjection();
			await Cleanup();
		}
	}

	// A cancel ends no other pointer's link press: WinUI raises PointerCaptureLost for the canceled pointer, and
	// CTextBlock::OnPointerCaptureLost turns the links normal but keeps the pressed one, so the mouse moving on with its
	// button down shows the link pressed again. The click isn't checked: Uno's UIElement.OnPointerCancel completes every
	// gesture on the element, the mouse's pending tap too.
	[TestMethod]
	[Timeout(60_000)]
	[DataRow(Host.TextBlock)]
	[DataRow(Host.RichTextBlock)]
	[DataRow(Host.Overflow)]
	public async Task When_Other_Pointer_Canceled_Link_Press_Stays_Pressed(Host host)
	{
		var sut = await LoadLink(host, FlowDirection.LeftToRight);
		var injector = InputInjector.TryCreate()!;
		try
		{
			using var mouse = injector.GetMouse();
			mouse.MoveTo(sut.LinkPoint);
			mouse.Press();
			var touchAt = new Point(sut.LinkPoint.X + 4, sut.LinkPoint.Y);
			injector.InjectTouchInput([Finger.GetPress(42, touchAt)]);
			injector.InjectTouchInput(
			[
				new InjectedInputTouchInfo
				{
					PointerInfo = new()
					{
						PointerId = 42,
						PixelLocation = new() { PositionX = (int)touchAt.X, PositionY = (int)touchAt.Y },
						PointerOptions = InjectedInputPointerOptions.Canceled,
					},
				},
			]);
			var canceled = sut.Link.VisualState;
			mouse.MoveTo(new Point(sut.LinkPoint.X + 2, sut.LinkPoint.Y));
			var moved = sut.Link.VisualState;
			mouse.Release();
			await WindowHelper.WaitForIdle();

			Assert.AreEqual("Normal, Pressed", $"{canceled}, {moved}");
		}
		finally
		{
			injector.UninitializeTouchInjection();
			await Cleanup();
		}
	}

	// Uno differs from WinUI here: CTextBlock::OnPointerMoved shows the link as pressed for any pointer that isn't a mouse,
	// so a pen hovering in range would show it pressed. Uno shows it pressed only while the pen touches: pointer-over while
	// it hovers, pressed while it touches and moves, normal on the lift (CTextBlock::OnPointerReleased), pointer-over when it
	// hovers again. The injected lift leaves the element, so the hover after it comes back in.
	[TestMethod]
	[Timeout(60_000)]
	[DataRow(Host.TextBlock)]
	[DataRow(Host.RichTextBlock)]
	[DataRow(Host.Overflow)]
	public async Task When_Pen_Hovers_Link_Shows_PointerOver(Host host)
	{
		var sut = await LoadLink(host, FlowDirection.LeftToRight);
		var injector = InputInjector.TryCreate()!;
		try
		{
			InjectedInputPenInfo Pen(Point at, InjectedInputPointerOptions options) => new()
			{
				PointerInfo = new()
				{
					PointerId = 1,
					PixelLocation = new() { PositionX = (int)at.X, PositionY = (int)at.Y },
					PointerOptions = options | InjectedInputPointerOptions.InRange,
				},
			};

			const InjectedInputPointerOptions Contact = InjectedInputPointerOptions.FirstButton | InjectedInputPointerOptions.InContact;
			var near = new Point(sut.LinkPoint.X + 1, sut.LinkPoint.Y);
			var states = new List<string>();
			void Step(Point at, InjectedInputPointerOptions options)
			{
				injector.InjectPenInput(Pen(at, options));
				states.Add($"{sut.Link.VisualState}");
			}

			injector.InjectPenInput(Pen(Above(sut.Element), InjectedInputPointerOptions.New));
			Step(sut.LinkPoint, InjectedInputPointerOptions.Update);
			Step(near, InjectedInputPointerOptions.Update);
			Step(sut.LinkPoint, InjectedInputPointerOptions.PointerDown | Contact);
			Step(near, InjectedInputPointerOptions.Update | Contact);
			Step(near, InjectedInputPointerOptions.PointerUp | InjectedInputPointerOptions.FirstButton);
			Step(sut.LinkPoint, InjectedInputPointerOptions.Update);
			Step(Above(sut.Element), InjectedInputPointerOptions.Update);

			Assert.AreEqual("PointerOver, PointerOver, Pressed, Pressed, Normal, PointerOver, Normal", string.Join(", ", states));
		}
		finally
		{
			injector.UninitializePenInjection();
			await Cleanup();
		}
	}

	// CTextBlock::OnTapped clicks only the link the press recorded: once a layout change moves another link under the
	// press point, the tap there clicks neither.
	[TestMethod]
	[Timeout(60_000)]
	public async Task When_Layout_Moves_Other_Link_Under_Press_Does_Not_Click()
	{
		var lead = new Run { Text = "xxxx" };
		var a = new Hyperlink { Inlines = { new Run { Text = "xxxx" } } };
		var b = new Hyperlink { Inlines = { new Run { Text = "xxxx" } } };
		// Left-aligned, so the removed text pulls the links back without moving the block.
		var textBlock = new TextBlock { FontSize = 24, HorizontalAlignment = HorizontalAlignment.Left, Inlines = { lead, a, b } };
		var clicks = new List<string>();
		a.Click += (_, _) => clicks.Add("A");
		b.Click += (_, _) => clicks.Add("B");
		await UITestHelper.Load(new Border { Padding = new Thickness(20), HorizontalAlignment = HorizontalAlignment.Left, Child = textBlock });
		try
		{
			var boxA = LinkBoxOf(textBlock, a);
			var point = textBlock.TransformToVisual(null).TransformPoint(new Point(boxA.X + boxA.Width / 2, boxA.Y + boxA.Height / 2));

			using var mouse = InputInjector.TryCreate()!.GetMouse();
			mouse.MoveTo(point);
			mouse.Press();
			lead.Text = "";
			await WindowHelper.WaitForIdle();
			var local = textBlock.TransformToVisual(null).Inverse.TransformPoint(point);
			Assert.AreSame(b, ((Microsoft.UI.Xaml.Controls.Text.Core.ITextLinkInputOwner)textBlock).HitTestLink(local), "the other link lies under the press point");
			mouse.Release();
			await WindowHelper.WaitForIdle();

			Assert.AreEqual("", string.Join(", ", clicks));
		}
		finally
		{
			await Cleanup();
		}
	}

	// CHyperlink::UpdateUnderline: with the theme's HyperlinkUnderlineVisible (false), a link pointed at or pressed shows no
	// underline; it comes back once the pointer leaves.
	[TestMethod]
	[PlatformSensitive]
	[Timeout(60_000)]
	[DataRow(Host.TextBlock, FlowDirection.LeftToRight)]
	[DataRow(Host.TextBlock, FlowDirection.RightToLeft)]
	[DataRow(Host.RichTextBlock, FlowDirection.LeftToRight)]
	[DataRow(Host.RichTextBlock, FlowDirection.RightToLeft)]
	[DataRow(Host.Overflow, FlowDirection.LeftToRight)]
	public async Task When_Link_Hover_Hides_Underline(Host host, FlowDirection flowDirection)
	{
		var sut = await LoadLink(host, flowDirection);
		try
		{
			var (before, hovered, pressed, after) = await UnderlineInkThroughHover(sut);

			Assert.IsGreaterThan(before / 4, before - hovered, $"the hover hides the underline (ink below the text {before} -> {hovered})");
			Assert.IsGreaterThan(before / 4, before - pressed, $"the press hides the underline (ink below the text {before} -> {pressed})");
			Assert.AreEqual((double)before, after, 2d, "the underline comes back once the pointer leaves");
		}
		finally
		{
			await Cleanup();
		}
	}

	// Each link whose state hides its underline loses it, however many there are (a link pressed by Space while the mouse
	// points at another one): a TextBlock and a RichTextBlock paragraph alike.
	[TestMethod]
	[PlatformSensitive]
	[Timeout(60_000)]
	[DataRow(false)]
	[DataRow(true)]
	public async Task When_Two_Links_Hidden_Both_Underlines_Left_Out(bool richTextBlock)
	{
		var first = new Hyperlink { Inlines = { new Run { Text = "first" } } };
		var second = new Hyperlink { Inlines = { new Run { Text = "second" } } };
		var third = new Hyperlink { Inlines = { new Run { Text = "third" } } };
		FrameworkElement element = richTextBlock
			? new RichTextBlock { FontSize = 24, Blocks = { new Paragraph { Inlines = { first, new Run { Text = " " }, second, new Run { Text = " " }, third } } } }
			: new TextBlock { FontSize = 24, Inlines = { first, new Run { Text = " " }, second, new Run { Text = " " }, third } };
		try
		{
			await UITestHelper.Load(element, e => e.IsLoaded && e.ActualWidth > 0);
			var (firstBox, secondBox, thirdBox) = (LinkBoxOf(element, first), LinkBoxOf(element, second), LinkBoxOf(element, third));
			var before = (await Ink(element, firstBox), await Ink(element, secondBox), await Ink(element, thirdBox));

			first.SetVisualState(HyperlinkVisualState.PointerOver);
			second.SetVisualState(HyperlinkVisualState.Pressed);
			await WindowHelper.WaitForIdle();
			await UITestHelper.WaitForRender(2);
			var hidden = (await Ink(element, firstBox), await Ink(element, secondBox), await Ink(element, thirdBox));

			Assert.IsLessThan(before.Item1, hidden.Item1, $"the first link's underline goes: {before} -> {hidden}");
			Assert.IsLessThan(before.Item2, hidden.Item2, $"the second link's underline goes: {before} -> {hidden}");
			Assert.AreEqual(before.Item3, hidden.Item3, $"the third link keeps its underline: {before} -> {hidden}");
		}
		finally
		{
			first.SetVisualState(HyperlinkVisualState.Normal);
			second.SetVisualState(HyperlinkVisualState.Normal);
			await Cleanup();
		}
	}

	// The draw leaves out only the hidden link's underline: the plain text's underline and the glyphs stay.
	[TestMethod]
	[PlatformSensitive]
	[Timeout(60_000)]
	[DataRow(FlowDirection.LeftToRight)]
	[DataRow(FlowDirection.RightToLeft)]
	public async Task When_Link_Underline_Hidden_Draw_Leaves_It_Out(FlowDirection flowDirection)
	{
		var sut = await LoadLink(Host.TextBlock, flowDirection);
		var textBlock = (TextBlock)sut.Element;
		((Run)textBlock.Inlines[0]).TextDecorations = global::Windows.UI.Text.TextDecorations.Underline;
		try
		{
			await WindowHelper.WaitForIdle();
			var all = Given_TextBox.RecordDraw(textBlock, null, null, null, squiggles: false).entries;
			var inkBefore = await Ink(sut.Element, Local(sut));
			sut.Link.SetVisualState(HyperlinkVisualState.PointerOver);
			await WindowHelper.WaitForIdle();
			await UITestHelper.WaitForRender(2);
			var without = Given_TextBox.RecordDraw(textBlock, null, null, null, squiggles: false).entries;
			var inkHidden = await Ink(sut.Element, Local(sut));
			sut.Link.SetVisualState(HyperlinkVisualState.Normal);

			// The pointer-over brush recolours the link's glyphs, so only what isn't a glyph is compared.
			static bool IsGlyph(string entry) => entry.StartsWith("glyph", StringComparison.Ordinal);
			var removed = all.Where(e => !IsGlyph(e)).Except(without.Where(e => !IsGlyph(e))).ToList();
			Assert.AreEqual(all.Count(IsGlyph), without.Count(IsGlyph), "the glyphs stay");
			Assert.HasCount(1, removed, $"only the link's underline goes: removed [{string.Join("; ", removed)}]");
			Assert.IsLessThan(inkBefore, inkHidden, $"the element draws without it (ink below the text {inkBefore} -> {inkHidden})");
		}
		finally
		{
			await Cleanup();
		}
	}

	// A link's box (one line) in the element's coordinates.
	private static Rect LinkBoxOf(FrameworkElement element, Hyperlink link)
	{
		var run = (Run)link.Inlines[0];
		var box = RectHelper.Union(CharBox(element, run, 0), CharBox(element, run, run.Text.Length - 1));
		var bounds = element.GetAbsoluteBounds();
		return new Rect(box.X - bounds.X, box.Y - bounds.Y, box.Width, box.Height);
	}

	private static Rect Local(Loaded sut)
	{
		var bounds = sut.Element.GetAbsoluteBounds();
		return new Rect(sut.LinkBox.X - bounds.X, sut.LinkBox.Y - bounds.Y, sut.LinkBox.Width, sut.LinkBox.Height);
	}

	// A high contrast theme keeps the underline in every state. Its backplate fills the rows below the text, so the test
	// reads what the draw is told (When_Link_Underline_Hidden_Draw_Leaves_It_Out covers what the draw does with it).
	[TestMethod]
	[Timeout(60_000)]
	[DataRow(Host.TextBlock)]
	[DataRow(Host.RichTextBlock)]
	public async Task When_Link_Hover_Keeps_Underline_In_High_Contrast(Host host)
	{
		var originalAdjustment = Application.Current.HighContrastAdjustment;
		var originalHighContrast = Uno.WinRTFeatureConfiguration.Accessibility.HighContrastOverride;
		try
		{
			Uno.WinRTFeatureConfiguration.Accessibility.HighContrastOverride = true;
			Application.Current.HighContrastAdjustment = ApplicationHighContrastAdjustment.Auto;
			var sut = await LoadLink(host, FlowDirection.LeftToRight);
			using var mouse = InputInjector.TryCreate()!.GetMouse();
			mouse.MoveTo(sut.LinkPoint, steps: 4);
			var hovered = sut.Link.IsUnderlineHidden;
			mouse.Press();
			var pressed = sut.Link.IsUnderlineHidden;
			mouse.Release();
			mouse.MoveTo(Above(sut.Element), steps: 4);
			await WindowHelper.WaitForIdle();

			Assert.AreEqual("hovered: underline hidden False, pressed: underline hidden False", $"hovered: underline hidden {hovered}, pressed: underline hidden {pressed}");
		}
		finally
		{
			Uno.WinRTFeatureConfiguration.Accessibility.HighContrastOverride = originalHighContrast;
			Application.Current.HighContrastAdjustment = originalAdjustment;
			await Cleanup();
		}
	}

	// State brushes equal to the normal one (an app's resources): the hover changes only the underline, which draws again.
	[TestMethod]
	[PlatformSensitive]
	[Timeout(60_000)]
	[DataRow(Host.TextBlock)]
	[DataRow(Host.RichTextBlock)]
	[DataRow(Host.Overflow)]
	public async Task When_Link_State_Brush_Unchanged_Hover_Still_Hides_Underline(Host host)
	{
		var resources = Application.Current.Resources;
		var brush = new SolidColorBrush(Microsoft.UI.Colors.DarkGreen);
		var keys = new[] { "HyperlinkForeground", "HyperlinkForegroundPointerOver", "HyperlinkForegroundPressed" };
		try
		{
			foreach (var key in keys)
			{
				resources[key] = brush;
			}

			var sut = await LoadLink(host, FlowDirection.LeftToRight);
			var normalBrush = sut.Link.Foreground;
			var before = await Ink(sut.Element, Local(sut));
			using var mouse = InputInjector.TryCreate()!.GetMouse();
			mouse.MoveTo(sut.LinkPoint, steps: 4);
			var hoverBrush = sut.Link.Foreground;
			await WindowHelper.WaitForIdle();
			await UITestHelper.WaitForRender(2);
			var hovered = await Ink(sut.Element, Local(sut));
			mouse.MoveTo(Above(sut.Element), steps: 4);
			await WindowHelper.WaitForIdle();

			Assert.AreSame(brush, normalBrush, "the link draws with the app's brush");
			Assert.AreSame(brush, hoverBrush, "the hover keeps the brush");
			Assert.IsGreaterThan(before / 4, before - hovered, $"the hover hides the underline (ink below the text {before} -> {hovered})");
		}
		finally
		{
			foreach (var key in keys)
			{
				resources.Remove(key);
			}

			await Cleanup();
		}
	}

	// HyperlinkUnderlineVisible true keeps the underline in every state.
	[TestMethod]
	[PlatformSensitive]
	[Timeout(60_000)]
	[DataRow(Host.TextBlock)]
	[DataRow(Host.RichTextBlock)]
	public async Task When_Link_Hover_Keeps_Underline_When_Resource_True(Host host)
	{
		var resources = Application.Current.Resources;
		try
		{
			resources["HyperlinkUnderlineVisible"] = true;
			var sut = await LoadLink(host, FlowDirection.LeftToRight);
			var (before, hovered, pressed, _) = await UnderlineInkThroughHover(sut);

			Assert.IsGreaterThan(0, before, "the text draws");
			Assert.IsLessThan(before / 4, Math.Abs(before - hovered), $"the hover keeps the underline ({before} -> {hovered})");
			Assert.IsLessThan(before / 4, Math.Abs(before - pressed), $"the press keeps the underline ({before} -> {pressed})");
		}
		finally
		{
			resources.Remove("HyperlinkUnderlineVisible");
			await Cleanup();
		}
	}

	// CRichTextBlockOverflow::OnPointerMoved: the hand over a link; over the text the I-beam while the master's text is
	// selectable (CRichTextBlock::OnSelectionEnabledChanged sets it on every column), the default cursor otherwise.
	[TestMethod]
	[Timeout(60_000)]
	[DataRow(FlowDirection.LeftToRight, true)]
	[DataRow(FlowDirection.RightToLeft, true)]
	[DataRow(FlowDirection.LeftToRight, false)]
	public async Task When_Overflow_Link_Cursor_Is_Hand_And_Text_Cursor_Is_IBeam(FlowDirection flowDirection, bool selectable)
	{
		var sut = await LoadLink(Host.Overflow, flowDirection, selectable: selectable);
		try
		{
			using var mouse = InputInjector.TryCreate()!.GetMouse();
			mouse.MoveTo(sut.LinkPoint);
			await WindowHelper.WaitForIdle();
			var overLink = sut.Element.CalculatedFinalCursor;
			mouse.MoveTo(sut.PlainPoint, steps: 4);
			await WindowHelper.WaitForIdle();
			var overText = sut.Element.CalculatedFinalCursor;

			Assert.AreEqual(InputSystemCursorShape.Hand, overLink, "over the link");
			if (selectable)
			{
				Assert.AreEqual(InputSystemCursorShape.IBeam, overText, "over the text");
			}
			else
			{
				Assert.AreNotEqual(InputSystemCursorShape.IBeam, overText, "over the text");
				Assert.AreNotEqual(InputSystemCursorShape.Hand, overText, "over the text");
			}
		}
		finally
		{
			await Cleanup();
		}
	}

	// The master's selection turned on later gives its columns the I-beam too.
	[TestMethod]
	[Timeout(60_000)]
	public async Task When_Master_Selection_Turned_On_Overflow_Cursor_Is_IBeam()
	{
		var sut = await LoadLink(Host.Overflow, FlowDirection.LeftToRight, selectable: false);
		try
		{
			sut.Master!.IsTextSelectionEnabled = true;
			using var mouse = InputInjector.TryCreate()!.GetMouse();
			mouse.MoveTo(sut.PlainPoint);
			await WindowHelper.WaitForIdle();

			Assert.AreEqual(InputSystemCursorShape.IBeam, sut.Element.CalculatedFinalCursor);
		}
		finally
		{
			await Cleanup();
		}
	}

	// The selection manager's release is handled, on a column as on the master.
	[TestMethod]
	[Timeout(60_000)]
	public async Task When_Overflow_Release_Handled_With_Selection()
	{
		var sut = await LoadLink(Host.Overflow, FlowDirection.LeftToRight, selectable: true);
		var handled = new List<bool>();
		sut.Root.AddHandler(UIElement.PointerReleasedEvent, new PointerEventHandler((_, e) => handled.Add(e.Handled)), handledEventsToo: true);
		try
		{
			using var mouse = InputInjector.TryCreate()!.GetMouse();
			mouse.MoveTo(sut.PlainPoint);
			mouse.Press();
			mouse.Release();
			await WindowHelper.WaitForIdle();

			Assert.AreEqual("True", string.Join(", ", handled));
		}
		finally
		{
			await Cleanup();
		}
	}

	// The press focuses the link (#24723): the element focused before loses focus. A selectable TextBlock then hands the
	// press to its selection manager (CTextBlock::OnPointerPressed), whose OnSelectionPointerPressed focuses the TextBlock;
	// RichTextBlock and the overflow page keep their manager out of a link press, so the link keeps focus.
	[TestMethod]
	[Timeout(60_000)]
	[DataRow(Host.TextBlock, false)]
	[DataRow(Host.RichTextBlock, false)]
	[DataRow(Host.Overflow, false)]
	[DataRow(Host.TextBlock, true)]
	[DataRow(Host.RichTextBlock, true)]
	[DataRow(Host.Overflow, true)]
	public async Task When_Link_Press_Focuses_Link(Host host, bool selectable)
	{
		var textBox = new TextBox { Width = 100 };
		var sut = await LoadLink(host, FlowDirection.LeftToRight, selectable: selectable, above: textBox);
		var lostFocus = 0;
		textBox.LostFocus += (_, _) => lostFocus++;
		try
		{
			textBox.Focus(FocusState.Programmatic);
			await WindowHelper.WaitForIdle();

			using var mouse = InputInjector.TryCreate()!.GetMouse();
			mouse.MoveTo(sut.LinkPoint);
			mouse.Press();
			mouse.Release();
			await WindowHelper.WaitForIdle();

			var focused = FocusManager.GetFocusedElement(WindowHelper.XamlRoot);
			var linkKeepsFocus = !selectable || host != Host.TextBlock;
			var expected = linkKeepsFocus ? (object)sut.Link : sut.Element;
			Assert.AreSame(expected, focused, $"focused: {focused}");
			Assert.AreEqual(1, lostFocus, "the text box loses focus");
			if (linkKeepsFocus)
			{
				Assert.AreEqual(FocusState.Pointer, sut.Link.FocusState);
			}
		}
		finally
		{
			await Cleanup();
		}
	}

	// The link press is handled, so a Button or a ListViewItem around the label doesn't see a click.
	[TestMethod]
	[Timeout(60_000)]
	public async Task When_Hyperlink_TextBlock_In_Button_And_ListViewItem_Handled()
	{
		var (buttonLink, buttonText) = CreateLinkTextBlock("link");
		var button = new Button { Content = buttonText };
		var (itemLink, itemText) = CreateLinkTextBlock("link");
		var listView = new ListView { IsItemClickEnabled = true, Items = { new ListViewItem { Content = itemText } } };
		var (linkClicks, buttonClicks, itemClicks) = (0, 0, 0);
		buttonLink.Click += (_, _) => linkClicks++;
		itemLink.Click += (_, _) => linkClicks++;
		button.Click += (_, _) => buttonClicks++;
		listView.ItemClick += (_, _) => itemClicks++;
		try
		{
			await UITestHelper.Load(new StackPanel { Children = { button, listView } });

			using var mouse = InputInjector.TryCreate()!.GetMouse();
			mouse.MoveTo(buttonText.GetAbsoluteBounds().GetCenter());
			mouse.Press();
			mouse.Release();
			await Task.Delay(DoubleTapDelay);
			mouse.MoveTo(itemText.GetAbsoluteBounds().GetCenter());
			mouse.Press();
			mouse.Release();
			await WindowHelper.WaitForIdle();

			Assert.AreEqual("links 2, button 0, item 0, selected -1", $"links {linkClicks}, button {buttonClicks}, item {itemClicks}, selected {listView.SelectedIndex}");
		}
		finally
		{
			await Cleanup();
		}
	}

	// A pan that starts on a link belongs to the ScrollViewer: no tap, no click, and the link shows as normal again.
	[TestMethod]
	[Timeout(60_000)]
	[DataRow(Host.TextBlock)]
	[DataRow(Host.RichTextBlock)]
	public async Task When_Pan_Starts_On_Link_Does_Not_Click(Host host)
	{
		var sut = await LoadLink(host, FlowDirection.LeftToRight, inScrollViewer: true);
		var clicks = 0;
		sut.Link.Click += (_, _) => clicks++;
		try
		{
			using var finger = InputInjector.TryCreate()!.GetFinger();
			finger.Press(sut.LinkPoint);
			finger.MoveTo(new Point(sut.LinkPoint.X, sut.LinkPoint.Y - 120), steps: 12);
			finger.Release();
			await WindowHelper.WaitForIdle();

			Assert.AreEqual(0, clicks);
			Assert.AreEqual(HyperlinkVisualState.Normal, sut.Link.VisualState);
		}
		finally
		{
			await Cleanup();
		}
	}

	// A right click and Shift+F10 on a link ask for a context menu and click nothing.
	[TestMethod]
	[Timeout(60_000)]
	[DataRow(Host.TextBlock)]
	[DataRow(Host.RichTextBlock)]
	public async Task When_Link_Right_Clicked_Or_Shift_F10_Does_Not_Click(Host host)
	{
		var sut = await LoadLink(host, FlowDirection.LeftToRight, selectable: true);
		var (clicks, contextRequests) = (0, 0);
		sut.Link.Click += (_, _) => clicks++;
		// The element's own context menu handles the request it raises, so count handled ones too.
		sut.Element.AddHandler(UIElement.ContextRequestedEvent, new global::Windows.Foundation.TypedEventHandler<UIElement, ContextRequestedEventArgs>((_, _) => contextRequests++), handledEventsToo: true);
		try
		{
			using var mouse = InputInjector.TryCreate()!.GetMouse();
			mouse.MoveTo(sut.LinkPoint);
			mouse.PressRight();
			mouse.ReleaseRight();
			await WindowHelper.WaitForIdle();
			var afterRightClick = $"clicks {clicks}, context requests {contextRequests}";

			VisualTreeHelper.CloseAllPopups(WindowHelper.XamlRoot);
			sut.Element.Focus(FocusState.Keyboard);
			await WindowHelper.WaitForIdle();
			InputInjector.TryCreate()!.InjectKeyboardInput(new[]
			{
				new InjectedInputKeyboardInfo { VirtualKey = (ushort)VirtualKey.Shift },
				new InjectedInputKeyboardInfo { VirtualKey = (ushort)VirtualKey.F10 },
				new InjectedInputKeyboardInfo { VirtualKey = (ushort)VirtualKey.F10, KeyOptions = InjectedInputKeyOptions.KeyUp },
				new InjectedInputKeyboardInfo { VirtualKey = (ushort)VirtualKey.Shift, KeyOptions = InjectedInputKeyOptions.KeyUp },
			});
			await WindowHelper.WaitForIdle();

			Assert.AreEqual("clicks 0, context requests 1; clicks 0, context requests 2", $"{afterRightClick}; clicks {clicks}, context requests {contextRequests}");
		}
		finally
		{
			await Cleanup();
		}
	}

	// The second click of a double-click raises DoubleTapped, not Tapped: the link clicks once, as WinUI's.
	[TestMethod]
	[Timeout(60_000)]
	[DataRow(Host.TextBlock, false)]
	[DataRow(Host.TextBlock, true)]
	[DataRow(Host.RichTextBlock, true)]
	public async Task When_Link_Double_Clicked_Clicks_Once(Host host, bool selectable)
	{
		var sut = await LoadLink(host, FlowDirection.LeftToRight, selectable: selectable);
		var clicks = 0;
		sut.Link.Click += (_, _) => clicks++;
		try
		{
			using var mouse = InputInjector.TryCreate()!.GetMouse();
			mouse.MoveTo(sut.LinkPoint);
			mouse.Press();
			mouse.Release();
			mouse.Press();
			mouse.Release();
			await WindowHelper.WaitForIdle();

			Assert.AreEqual(1, clicks);
		}
		finally
		{
			await Cleanup();
		}
	}

	// A link wrapped over two lines clicks and shows the hand on both, in either direction.
	[TestMethod]
	[Timeout(60_000)]
	[DataRow(Host.TextBlock, FlowDirection.LeftToRight)]
	[DataRow(Host.TextBlock, FlowDirection.RightToLeft)]
	[DataRow(Host.RichTextBlock, FlowDirection.LeftToRight)]
	[DataRow(Host.RichTextBlock, FlowDirection.RightToLeft)]
	public async Task When_Wrapped_Link_Clicks_On_Both_Lines(Host host, FlowDirection flowDirection)
	{
		var sut = await LoadLink(host, flowDirection, linkText: "alpha beta gamma delta epsilon", width: 130);
		var clicks = 0;
		sut.Link.Click += (_, _) => clicks++;
		try
		{
			var run = (Run)sut.Link.Inlines[0];
			var first = CharCenter(sut.Element, run, 1);
			var last = CharCenter(sut.Element, run, run.Text.Length - 2);
			Assert.IsGreaterThan(first.Y + 10, last.Y, "the link wraps");

			using var mouse = InputInjector.TryCreate()!.GetMouse();
			var cursors = new List<InputSystemCursorShape?>();
			foreach (var point in new[] { first, last })
			{
				mouse.MoveTo(point, steps: 4);
				await WindowHelper.WaitForIdle();
				cursors.Add(sut.Element.CalculatedFinalCursor);
				mouse.Press();
				mouse.Release();
				await Task.Delay(DoubleTapDelay);
			}

			Assert.AreEqual("clicks 2, Hand, Hand", $"clicks {clicks}, {string.Join(", ", cursors)}");
		}
		finally
		{
			await Cleanup();
		}
	}

	// Links at the start and the end of a line click, in either direction; the text between them doesn't.
	[TestMethod]
	[Timeout(60_000)]
	[DataRow(FlowDirection.LeftToRight)]
	[DataRow(FlowDirection.RightToLeft)]
	public async Task When_Links_At_Line_Start_And_End_Click(FlowDirection flowDirection)
	{
		var start = new Hyperlink { Inlines = { new Run { Text = "start" } } };
		var middle = new Run { Text = " middle text " };
		var end = new Hyperlink { Inlines = { new Run { Text = "end" } } };
		var textBlock = new TextBlock { FontSize = 24, FlowDirection = flowDirection, Inlines = { start, middle, end } };
		var log = new List<string>();
		start.Click += (_, _) => log.Add("start");
		end.Click += (_, _) => log.Add("end");
		try
		{
			await UITestHelper.Load(new StackPanel { Children = { textBlock } });
			textBlock.HorizontalAlignment = HorizontalAlignment.Left;
			await WindowHelper.WaitForIdle();

			using var mouse = InputInjector.TryCreate()!.GetMouse();
			foreach (var point in new[] { CharCenter(textBlock, (Run)start.Inlines[0], 0), CharCenter(textBlock, middle, 5), CharCenter(textBlock, (Run)end.Inlines[0], 1) })
			{
				mouse.MoveTo(point, steps: 4);
				mouse.Press();
				mouse.Release();
				await Task.Delay(DoubleTapDelay);
			}

			Assert.AreEqual("start, end", string.Join(", ", log));
		}
		finally
		{
			await Cleanup();
		}
	}

	// A link beside an InlineUIContainer: the container's child takes its own input, the link clicks.
	[TestMethod]
	[Timeout(60_000)]
	[DataRow(FlowDirection.LeftToRight)]
	[DataRow(FlowDirection.RightToLeft)]
	public async Task When_Link_Next_To_InlineUIContainer_Clicks(FlowDirection flowDirection)
	{
		var child = new Border { Width = 40, Height = 20, Background = new SolidColorBrush(Microsoft.UI.Colors.Orange) };
		var link = new Hyperlink { Inlines = { new Run { Text = "link" } } };
		var paragraph = new Paragraph { Inlines = { new InlineUIContainer { Child = child }, link } };
		var richTextBlock = new RichTextBlock { FontSize = 24, FlowDirection = flowDirection, IsTextSelectionEnabled = false, Blocks = { paragraph } };
		var (clicks, childPressed) = (0, 0);
		link.Click += (_, _) => clicks++;
		child.PointerPressed += (_, _) => childPressed++;
		try
		{
			await UITestHelper.Load(new StackPanel { Children = { richTextBlock } });
			richTextBlock.HorizontalAlignment = HorizontalAlignment.Left;
			await WindowHelper.WaitForIdle();

			using var mouse = InputInjector.TryCreate()!.GetMouse();
			mouse.MoveTo(child.GetAbsoluteBounds().GetCenter(), steps: 4);
			mouse.Press();
			mouse.Release();
			await Task.Delay(DoubleTapDelay);
			mouse.MoveTo(CharCenter(richTextBlock, (Run)link.Inlines[0], 2), steps: 4);
			mouse.Press();
			mouse.Release();
			await WindowHelper.WaitForIdle();

			Assert.AreEqual("child pressed 1, clicks 1", $"child pressed {childPressed}, clicks {clicks}");
		}
		finally
		{
			await Cleanup();
		}
	}

	// A link the trimming cut off is not there to click: nowhere on the line clicks it or shows the hand.
	[TestMethod]
	[Timeout(60_000)]
	[DataRow(FlowDirection.LeftToRight)]
	[DataRow(FlowDirection.RightToLeft)]
	public async Task When_Trimmed_Link_Does_Not_Click(FlowDirection flowDirection)
	{
		var link = new Hyperlink { Inlines = { new Run { Text = "hidden link" } } };
		var textBlock = new TextBlock
		{
			FontSize = 20,
			Width = 120,
			FlowDirection = flowDirection,
			TextWrapping = TextWrapping.NoWrap,
			TextTrimming = TextTrimming.CharacterEllipsis,
			Inlines = { new Run { Text = "plain text long enough to trim " }, link },
		};
		var clicks = 0;
		link.Click += (_, _) => clicks++;
		try
		{
			await UITestHelper.Load(new StackPanel { Children = { textBlock } });
			textBlock.HorizontalAlignment = HorizontalAlignment.Left;
			await WindowHelper.WaitForIdle();

			var bounds = textBlock.GetAbsoluteBounds();
			using var mouse = InputInjector.TryCreate()!.GetMouse();
			var hands = 0;
			for (var x = bounds.X + 2; x < bounds.Right; x += 6)
			{
				mouse.MoveTo(new Point(x, bounds.Y + bounds.Height / 2), steps: 1);
				hands += textBlock.CalculatedFinalCursor == InputSystemCursorShape.Hand ? 1 : 0;
				mouse.Press();
				mouse.Release();
				await Task.Delay(DoubleTapDelay);
			}

			Assert.AreEqual("clicks 0, hands 0", $"clicks {clicks}, hands {hands}");
		}
		finally
		{
			await Cleanup();
		}
	}

	// A link far down a banded text (128 lines and more): its band draws it pointed at without the underline, and it clicks.
	[TestMethod]
	[Timeout(60_000)]
	[DataRow(FlowDirection.LeftToRight)]
	[DataRow(FlowDirection.RightToLeft)]
	public async Task When_Banded_Link_Hovered_And_Clicked(FlowDirection flowDirection)
	{
		var textBlock = new TextBlock { FontSize = 16, FlowDirection = flowDirection, Width = 300 };
		for (var i = 0; i < 160; i++)
		{
			textBlock.Inlines.Add(new Run { Text = $"line {i}" });
			textBlock.Inlines.Add(new LineBreak());
		}
		var link = new Hyperlink { Inlines = { new Run { Text = "LINKLINK" } } };
		textBlock.Inlines.Insert(2 * 150, link);
		var clicks = 0;
		link.Click += (_, _) => clicks++;
		var viewer = new ScrollViewer { Height = 300, Content = textBlock };
		try
		{
			await UITestHelper.Load(viewer);
			Assert.IsGreaterThan(0, textBlock.BandCountForTesting, "the text is banded");
			var run = (Run)link.Inlines[0];
			var rect = run.ContentStart!.GetCharacterRect(Microsoft.UI.Xaml.Documents.LogicalDirection.Forward);
			viewer.ChangeView(null, rect.Y - 100, null, disableAnimation: true);
			await WindowHelper.WaitForIdle();
			await UITestHelper.WaitForRender(2);

			using var mouse = InputInjector.TryCreate()!.GetMouse();
			mouse.MoveTo(CharCenter(textBlock, run, 3), steps: 4);
			await WindowHelper.WaitForIdle();
			var cursor = textBlock.CalculatedFinalCursor;
			var hidden = link.IsUnderlineHidden;
			mouse.Press();
			mouse.Release();
			await WindowHelper.WaitForIdle();

			Assert.AreEqual("Hand, hidden True, clicks 1", $"{cursor}, hidden {hidden}, clicks {clicks}");
		}
		finally
		{
			await Cleanup();
		}
	}

	// A touch tap on a link closes the open selection flyout and is the link's alone: the same word, selected again on the
	// overflow page, shows the flyout again.
	[TestMethod]
	[Timeout(60_000)]
	public async Task When_Link_Tap_Closes_Flyout_Then_Same_Word_Selected_Shows_It_Again()
	{
		var flyout = new Flyout { Content = new Border { Width = 60, Height = 20 } };
		var linkRun = new Run { Text = "LINKLINK" };
		var link = new Hyperlink { Inlines = { linkRun } };
		var master = new RichTextBlock
		{
			FontSize = 24,
			MaxLines = 1,
			Width = 300,
			SelectionFlyout = flyout,
			Blocks = { new Paragraph { Inlines = { link } }, new Paragraph { Inlines = { new Run { Text = "alpha bravo" } } } },
		};
		// Room between the two for the flyout, which opens above the selection.
		var overflow = new RichTextBlockOverflow { Width = 300, Height = 80, Margin = new Thickness(0, 140, 0, 0) };
		master.OverflowContentTarget = overflow;
		var clicks = 0;
		link.Click += (_, _) => clicks++;
		try
		{
			await UITestHelper.Load(new StackPanel { Children = { master, overflow } }, _ => overflow.IsLoaded && overflow.ActualWidth > 0);
			await WindowHelper.WaitForIdle();
			Assert.IsTrue(master.HasOverflowContent, "the second paragraph lands in the overflow");
			var bounds = overflow.GetAbsoluteBounds();
			var word = new Point(bounds.X + 15, bounds.Y + 14);

			Tap(word);
			await WindowHelper.WaitFor(() => flyout.IsOpen, timeoutMS: 3000, message: "the tap on a word shows the selection flyout");
			var selected = master.SelectedText;
			Assert.AreEqual("alpha", selected.Trim());

			await Task.Delay(DoubleTapDelay);
			Tap(CharCenter(master, linkRun, 3));
			await WindowHelper.WaitFor(() => !flyout.IsOpen, timeoutMS: 3000, message: "the tap on the link closes the flyout");
			await WindowHelper.WaitForIdle();
			Assert.AreEqual($"clicks 1, selected {selected}", $"clicks {clicks}, selected {master.SelectedText}");

			master.Select(master.ContentStart!, master.ContentStart!);
			await Task.Delay(DoubleTapDelay);
			Tap(word);
			await WindowHelper.WaitFor(() => flyout.IsOpen, timeoutMS: 3000, message: "the tap that selects the word again shows the flyout");
			Assert.AreEqual(selected, master.SelectedText);
		}
		finally
		{
			await Cleanup();
		}

		// Each tap with its own injector, so taps a moment apart don't count as a double tap.
		static void Tap(Point point)
		{
			using var finger = InputInjector.TryCreate()!.GetFinger();
			finger.Press(point);
			finger.Release();
		}
	}

	// A link under a disabled control gets no pointer input: no click, no focus.
	[TestMethod]
	[Timeout(60_000)]
	public async Task When_Link_Under_Disabled_Control_Is_Pressed_Nothing_Happens()
	{
		var (link, textBlock) = CreateLinkTextBlock("link");
		var host = new ContentControl { IsEnabled = false, Content = textBlock };
		var clicks = 0;
		link.Click += (_, _) => clicks++;
		try
		{
			await UITestHelper.Load(new StackPanel { Children = { host } });

			using var mouse = InputInjector.TryCreate()!.GetMouse();
			mouse.MoveTo(textBlock.GetAbsoluteBounds().GetCenter());
			mouse.Press();
			mouse.Release();
			await WindowHelper.WaitForIdle();

			Assert.AreEqual($"clicks 0, focus {FocusState.Unfocused}", $"clicks {clicks}, focus {link.FocusState}");
		}
		finally
		{
			await Cleanup();
		}
	}

	// LinkBox: the link's first line, in window coordinates.
	private sealed record Loaded(FrameworkElement Element, Hyperlink Link, Point LinkPoint, Point PlainPoint, Rect LinkBox, FrameworkElement Root, RichTextBlock? Master, Func<string> SelectedText);

	private static (Hyperlink, TextBlock) CreateLinkTextBlock(string text)
	{
		var link = new Hyperlink { Inlines = { new Run { Text = text } } };
		return (link, new TextBlock { FontSize = 24, Inlines = { link } });
	}

	// "plain words " then the link: the link at the end of the line, plain text before it. The overflow gets its own
	// paragraph for it, under a master that holds one line.
	private static async Task<Loaded> LoadLink(Host host, FlowDirection flowDirection, bool selectable = false, string linkText = "LINKLINK", double width = double.NaN, bool inScrollViewer = false, FrameworkElement? above = null)
	{
		var link = new Hyperlink { Inlines = { new Run { Text = linkText } } };
		var plain = new Run { Text = "plain words " };
		FrameworkElement element;
		RichTextBlock? master = null;
		Func<string> selectedText;
		var panel = new StackPanel { Children = { new Border { Height = 40, Background = new SolidColorBrush(Microsoft.UI.Colors.Transparent) } } };
		if (above is not null)
		{
			panel.Children.Add(above);
		}

		switch (host)
		{
			case Host.TextBlock:
				var textBlock = new TextBlock { FontSize = 24, FlowDirection = flowDirection, IsTextSelectionEnabled = selectable, Width = width, TextWrapping = TextWrapping.Wrap, Inlines = { plain, link } };
				element = textBlock;
				selectedText = () => textBlock.SelectedText;
				panel.Children.Add(textBlock);
				break;
			case Host.RichTextBlock:
				var richTextBlock = new RichTextBlock { FontSize = 24, FlowDirection = flowDirection, IsTextSelectionEnabled = selectable, Width = width, Blocks = { new Paragraph { Inlines = { plain, link } } } };
				element = richTextBlock;
				selectedText = () => richTextBlock.SelectedText;
				panel.Children.Add(richTextBlock);
				break;
			default:
				master = new RichTextBlock
				{
					FontSize = 24,
					MaxLines = 1,
					FlowDirection = flowDirection,
					IsTextSelectionEnabled = selectable,
					Width = 300,
					Blocks = { new Paragraph { Inlines = { new Run { Text = "First" } } }, new Paragraph { Inlines = { plain, link } } },
				};
				var overflow = new RichTextBlockOverflow { Width = 300, Height = 80, FlowDirection = flowDirection };
				master.OverflowContentTarget = overflow;
				element = overflow;
				var m = master;
				selectedText = () => m.SelectedText;
				panel.Children.Add(master);
				panel.Children.Add(overflow);
				break;
		}

		element.HorizontalAlignment = HorizontalAlignment.Left;
		FrameworkElement root = panel;
		if (inScrollViewer)
		{
			panel.Children.Add(new Border { Height = 1200 });
			root = new ScrollViewer { Height = 300, Content = panel };
		}

		await UITestHelper.Load(root, _ => element.IsLoaded && element.ActualWidth > 0);
		await WindowHelper.WaitForIdle();
		if (master is not null)
		{
			Assert.IsTrue(master.HasOverflowContent, "the link lands in the overflow");
		}

		var linkRun = (Run)link.Inlines[0];
		Point linkPoint, plainPoint;
		Rect linkBox;
		if (host == Host.Overflow)
		{
			(linkPoint, plainPoint, linkBox) = OverflowPoints(element, link);
		}
		else
		{
			linkPoint = CharCenter(element, linkRun, Math.Min(3, linkRun.Text.Length - 1));
			plainPoint = CharCenter(element, plain, 2);
			var first = CharBox(element, linkRun, 0);
			var lastOnLine = first;
			for (var i = 1; i < linkRun.Text.Length && CharBox(element, linkRun, i) is var box && Math.Abs(box.Y - first.Y) < 1; i++)
			{
				lastOnLine = box;
			}
			linkBox = RectHelper.Union(first, lastOnLine);
		}

		return new Loaded(element, link, linkPoint, plainPoint, linkBox, root, master, selectedText);
	}

	// The box of a run's character, in window coordinates.
	private static Rect CharBox(FrameworkElement owner, Run run, int index)
	{
		var rect = run.ContentStart!.GetPositionAtOffset(index, Microsoft.UI.Xaml.Documents.LogicalDirection.Forward)!.GetCharacterRect(Microsoft.UI.Xaml.Documents.LogicalDirection.Forward);
		var next = run.ContentStart!.GetPositionAtOffset(index + 1, Microsoft.UI.Xaml.Documents.LogicalDirection.Forward)!.GetCharacterRect(Microsoft.UI.Xaml.Documents.LogicalDirection.Backward);
		var left = Math.Min(rect.X, next.X);
		var width = Math.Max(1, Math.Abs(next.X - rect.X));
		return owner.TransformToVisual(null).TransformBounds(new Rect(left, rect.Y, width, rect.Height));
	}

	// The center of a run's character, in window coordinates.
	private static Point CharCenter(FrameworkElement owner, Run run, int index) => CharBox(owner, run, index).GetCenter();

	// The overflow's first line holds the plain run then the link: found through the overflow's own link hit-test.
	private static (Point link, Point plain, Rect linkBox) OverflowPoints(FrameworkElement overflow, Hyperlink link)
	{
		var owner = (Microsoft.UI.Xaml.Controls.Text.Core.ITextLinkInputOwner)overflow;
		var bounds = overflow.GetAbsoluteBounds();
		var toWindow = overflow.TransformToVisual(null);
		var toLocal = toWindow.Inverse;
		var (start, end) = (double.MaxValue, double.MinValue);
		for (var x = bounds.X + 1; x < bounds.Right; x++)
		{
			if (owner.HitTestLink(toLocal.TransformPoint(new Point(x, bounds.Y + 14))) == link)
			{
				(start, end) = (Math.Min(start, x), Math.Max(end, x));
			}
		}

		Assert.IsLessThan(end, start, "the link is on the overflow's first line");
		var plainX = start - bounds.X > bounds.Right - end ? start - 30 : end + 30;
		return (new Point((start + end) / 2, bounds.Y + 14), new Point(plainX, bounds.Y + 14), new Rect(start, bounds.Y, end - start, 32));
	}

	private static Hyperlink? LinkAt(Loaded sut, Point point)
	{
		var local = sut.Element.TransformToVisual(null).Inverse.TransformPoint(point);
		return ((Microsoft.UI.Xaml.Controls.Text.Core.ITextLinkInputOwner)sut.Element).HitTestLink(local);
	}

	private static Point Above(FrameworkElement element)
	{
		var bounds = element.GetAbsoluteBounds();
		return new Point(bounds.X + 10, bounds.Y - 20);
	}

	// The ink below the link's text (where a capital-only link draws only its underline) before the hover,
	// while hovered, while pressed and after the pointer left.
	private static async Task<(int before, int hovered, int pressed, int after)> UnderlineInkThroughHover(Loaded sut)
	{
		var bounds = sut.Element.GetAbsoluteBounds();
		var rect = new Rect(sut.LinkBox.X - bounds.X, sut.LinkBox.Y - bounds.Y, sut.LinkBox.Width, sut.LinkBox.Height);
		var before = await Ink(sut.Element, rect);
		using var mouse = InputInjector.TryCreate()!.GetMouse();
		mouse.MoveTo(sut.LinkPoint, steps: 4);
		await WindowHelper.WaitForIdle();
		await UITestHelper.WaitForRender(2);
		var hovered = await Ink(sut.Element, rect);
		mouse.Press();
		await WindowHelper.WaitForIdle();
		await UITestHelper.WaitForRender(2);
		var pressed = await Ink(sut.Element, rect);
		mouse.MoveTo(sut.PlainPoint, steps: 4);
		mouse.Release();
		mouse.MoveTo(Above(sut.Element), steps: 4);
		await WindowHelper.WaitForIdle();
		await UITestHelper.WaitForRender(2);
		var after = await Ink(sut.Element, rect);
		return (before, hovered, pressed, after);
	}

	// Inked pixels in the bottom fifth of the rect, below the baseline. The underline is thinner than a pixel, so its
	// antialiased rows count from a low alpha.
	private static async Task<int> Ink(FrameworkElement element, Rect rect)
	{
		var shot = await UITestHelper.ScreenShot(element);
		var count = 0;
		for (var y = (int)(rect.Top + rect.Height * 4 / 5); y < (int)Math.Min(rect.Bottom + 2, shot.Height); y++)
		{
			for (var x = (int)Math.Max(0, rect.Left); x < (int)Math.Min(rect.Right, shot.Width); x++)
			{
				if (shot.GetPixel(x, y).A > 24)
				{
					count++;
				}
			}
		}

		return count;
	}

	private static async Task Cleanup()
	{
		VisualTreeHelper.CloseAllPopups(WindowHelper.XamlRoot);
		WindowHelper.WindowContent = null;
		await WindowHelper.WaitForIdle();
	}
}
#endif
