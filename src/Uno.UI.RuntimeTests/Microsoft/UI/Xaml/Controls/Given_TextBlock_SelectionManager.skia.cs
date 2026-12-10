#if HAS_UNO
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Automation.Peers;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Text.Core;
using Microsoft.UI.Xaml.Data;
using Microsoft.UI.Xaml.Documents;
using Microsoft.UI.Xaml.Documents.BlockLayout;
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

// A TextBlock's selection goes through the text selection manager, as WinUI's CTextBlock: touch, mouse and keyboard input,
// the selection flyout and the handles. Taps land mid-word, below the flyout (which opens above the selection) and away
// from the handles (which hang below the selection's ends).
[TestClass]
[RunsOnUIThread]
public class Given_TextBlock_SelectionManager
{
	private const int DoubleTapDelay = 600;

	[TestMethod]
	[Timeout(60_000)]
	[DataRow("hello world again", FlowDirection.LeftToRight, "world")]
	[DataRow("שלום עולם שוב", FlowDirection.RightToLeft, "עולם")]
	[DataRow("مرحبا hello عالم", FlowDirection.RightToLeft, "hello")]
	public async Task When_Touch_Tap_Selects_Word_Without_Trailing_Space(string text, FlowDirection flowDirection, string word)
	{
		var (sut, flyout) = CreateWithFlyout(text, flowDirection);
		try
		{
			await LoadBelowRoom(sut);

			Tap(WordCenter(sut, word));
			await WindowHelper.WaitFor(() => flyout.IsOpen, timeoutMS: 3000, message: "a touch tap on a word shows the selection flyout");

			// TextSelectionManager::OnTapped selects with ForwardExact: the word, not its trailing space.
			Assert.AreEqual(word, sut.SelectedText);
			Assert.IsNotNull(sut.SelectionGrippersForTesting, "the tap shows the handles");
		}
		finally
		{
			await Cleanup();
		}
	}

	[TestMethod]
	[Timeout(60_000)]
	[DataRow("hello world again", FlowDirection.LeftToRight, "hello", "again")]
	[DataRow("שלום עולם שוב", FlowDirection.RightToLeft, "שלום", "שוב")]
	public async Task When_Touch_Tap_Outside_Selection_Clears_It(string text, FlowDirection flowDirection, string first, string second)
	{
		var sut = new TextBlock { Text = text, FontSize = 24, FlowDirection = flowDirection, IsTextSelectionEnabled = true };
		try
		{
			await LoadBelowRoom(sut);

			Tap(WordCenter(sut, first));
			await WindowHelper.WaitForIdle();
			Assert.AreEqual(first, sut.SelectedText);

			await Task.Delay(DoubleTapDelay);
			Tap(WordCenter(sut, second));
			await WindowHelper.WaitForIdle();
			Assert.AreEqual("", sut.SelectedText, "a tap outside the selection only clears it");
			Assert.IsNull(sut.SelectionGrippersForTesting, "no handles without a selection");

			await Task.Delay(DoubleTapDelay);
			Tap(WordCenter(sut, second));
			await WindowHelper.WaitForIdle();
			Assert.AreEqual(second, sut.SelectedText, "the next tap selects the word");
		}
		finally
		{
			await Cleanup();
		}
	}

	// TextBlockView::PixelPositionToTextPosition gives a trailing hit on a line's last character backward gravity, and
	// TextSelectionManager::OnTapped clears instead of selecting there. A point below the text, under a word, hits that word.
	[TestMethod]
	[Timeout(60_000)]
	[DataRow("hello world", FlowDirection.LeftToRight, "past the end", "")]
	[DataRow("שלום עולם", FlowDirection.RightToLeft, "past the end", "")]
	[DataRow("hello world", FlowDirection.LeftToRight, "below a word", "hello")]
	[DataRow("שלום עולם", FlowDirection.RightToLeft, "below a word", "שלום")]
	public async Task When_Touch_Tap_Past_Line_End_Clears(string content, FlowDirection flowDirection, string where, string expected)
	{
		var sut = new TextBlock { Text = content, FontSize = 24, Width = 400, Height = 120, FlowDirection = flowDirection, IsTextSelectionEnabled = true };
		try
		{
			await LoadBelowRoom(sut);

			var text = TextBounds(sut, 0, sut.Text.Length);
			var point = where == "past the end"
				? new Point(flowDirection == FlowDirection.LeftToRight ? text.Right + 30 : text.Left - 30, text.Y + text.Height / 2)
				: new Point(WordCenter(sut, content.Split(' ')[0]).X, text.Bottom + 40);
			Tap(point);
			await WindowHelper.WaitForIdle();

			Assert.AreEqual(expected, sut.SelectedText);
		}
		finally
		{
			await Cleanup();
		}
	}

	// The manager handles every press it gets (TextSelectionManager::OnPointerPressed): the gestures are still recognized.
	[TestMethod]
	[Timeout(60_000)]
	public async Task When_Touch_Press_Still_Raises_Tapped_And_Holding()
	{
		var sut = new TextBlock { Text = "hello world again", FontSize = 24, IsTextSelectionEnabled = true };
		var (pressedHandled, tapped, holding) = (default(bool?), 0, 0);
		sut.AddHandler(UIElement.PointerPressedEvent, new PointerEventHandler((_, e) => pressedHandled = e.Handled), handledEventsToo: true);
		sut.AddHandler(UIElement.TappedEvent, new TappedEventHandler((_, _) => tapped++), handledEventsToo: true);
		sut.AddHandler(UIElement.HoldingEvent, new HoldingEventHandler((_, e) =>
		{
			if (e.HoldingState == Microsoft.UI.Input.HoldingState.Started)
			{
				holding++;
			}
		}), handledEventsToo: true);

		try
		{
			await LoadBelowRoom(sut);
			var point = WordCenter(sut, "world");

			Tap(point);
			await WindowHelper.WaitForIdle();
			Assert.AreEqual(true, pressedHandled, "the touch press is handled");
			Assert.AreEqual(1, tapped, "the tap is still raised");

			await Task.Delay(DoubleTapDelay);
			using (var finger = InputInjector.TryCreate()!.GetFinger())
			{
				finger.Press(point);
				await WindowHelper.WaitFor(() => holding > 0, timeoutMS: 5000, message: "a touch hold is still raised");
				finger.Release();
			}
			await WindowHelper.WaitForIdle();
			Assert.AreEqual(1, tapped, "a hold isn't a tap");
		}
		finally
		{
			await Cleanup();
		}
	}

	// CTextBlock::OnHolding, CRichTextBlock::OnHolding: a touch hold focuses the block (TextSelectionManager::OnHolding), so the
	// selection stays drawn under the context menu the hold opens.
	[TestMethod]
	[Timeout(60_000)]
	[DataRow(false)]
	[DataRow(true)]
	public async Task When_Touch_Hold_Then_Focused_And_Selection_Drawn(bool richTextBlock)
	{
		var (sut, selectedText, _) = CreateTextOrRich("hello world again", richTextBlock);
		sut.HorizontalAlignment = HorizontalAlignment.Left;
		var textBox = new TextBox { Width = 120 };
		// No Holding handler here: it would turn the block's hold recognition on by itself.
		FocusState? focusOnHold = null;
		sut.ContextFlyout.Opening += (_, _) => focusOnHold ??= sut.FocusState;

		try
		{
			await LoadBelowRoom(new StackPanel { Spacing = 20, Children = { textBox, sut } });
			var point = sut.GetAbsoluteBounds().GetCenter();
			Tap(point);
			await WindowHelper.WaitForIdle();
			var selected = selectedText();
			Assert.AreNotEqual("", selected, "the tap selects a word");
			VisualTreeHelper.CloseAllPopups(WindowHelper.XamlRoot);
			textBox.Focus(FocusState.Programmatic);
			await WindowHelper.WaitForIdle();
			Assert.AreEqual(FocusState.Unfocused, sut.FocusState, "the TextBox has the focus");

			await Task.Delay(DoubleTapDelay);
			using (var finger = InputInjector.TryCreate()!.GetFinger())
			{
				finger.Press(point);
				await WindowHelper.WaitFor(() => sut.ContextFlyout?.IsOpen == true, timeoutMS: 5000, message: "the hold opens the context menu");
				finger.Release();
			}
			await WindowHelper.WaitForIdle();

			var drawn = (sut is TextBlock tb ? tb.GetSelectionManager() : ((RichTextBlock)sut).GetSelectionManager())?.IsSelectionVisible() == true;
			Assert.AreEqual(
				"focus on hold Pointer, selection drawn",
				$"focus on hold {focusOnHold}, selection {(drawn ? "drawn" : "hidden")}");
			Assert.AreEqual(selected, selectedText(), "the hold keeps the selection");
		}
		finally
		{
			await Cleanup();
		}
	}

	// unoplatform/uno#24744: a mouse drag that ends over a link keeps what it selected.
	[TestMethod]
	[Timeout(60_000)]
	[DataRow(FlowDirection.LeftToRight)]
	[DataRow(FlowDirection.RightToLeft)]
	public async Task When_Release_Over_Link_Keeps_Drag_Selection(FlowDirection flowDirection)
	{
		var sut = new TextBlock { FontSize = 24, FlowDirection = flowDirection, IsTextSelectionEnabled = true };
		sut.Inlines.Add(new Run { Text = "select this " });
		sut.Inlines.Add(new Hyperlink { Inlines = { new Run { Text = "link" } } });
		var clicked = false;
		((Hyperlink)sut.Inlines[1]).Click += (_, _) => clicked = true;

		try
		{
			await LoadBelowRoom(sut);
			using var mouse = InputInjector.TryCreate()!.GetMouse();

			mouse.MoveTo(WordCenter(sut, "select"));
			mouse.Press();
			mouse.MoveTo(WordCenter(sut, "link"), steps: 5);
			mouse.Release();
			await WindowHelper.WaitForIdle();

			StringAssert.Contains(sut.SelectedText, "this ", "the drag's selection stays");
			Assert.IsFalse(clicked, "the link wasn't pressed");
		}
		finally
		{
			await Cleanup();
		}
	}

	// WinUI's CTextBlock::OnPointerCaptureLost only resets the links; the selection the drag made stays (#24744).
	[TestMethod]
	[Timeout(60_000)]
	public async Task When_Capture_Lost_Keeps_Selection()
	{
		var sut = new TextBlock { Text = "hello world again", FontSize = 24, IsTextSelectionEnabled = true };
		try
		{
			await LoadBelowRoom(sut);
			using var mouse = InputInjector.TryCreate()!.GetMouse();

			mouse.MoveTo(WordCenter(sut, "hello"));
			mouse.Press();
			mouse.MoveTo(WordCenter(sut, "again"), steps: 5);
			var selected = sut.SelectedText;
			Assert.AreNotEqual("", selected);

			sut.ReleasePointerCaptures();
			mouse.Release();
			await WindowHelper.WaitForIdle();

			Assert.AreEqual(selected, sut.SelectedText);
		}
		finally
		{
			await Cleanup();
		}
	}

	// Uno: a drag whose release never reaches the manager ends anyway, so a hover with no button down selects nothing.
	// WinUI's manager keeps the press here (CTextBlock::OnPointerCaptureLost doesn't tell it).
	[TestMethod]
	[Timeout(60_000)]
	[DataRow(false, "CaptureLost")]
	[DataRow(false, "SelectionToggled")]
	[DataRow(true, "CaptureLost")]
	[DataRow(true, "SelectionToggled")]
	public async Task When_Capture_Lost_Then_Hover_Does_Not_Select(bool richTextBlock, string how)
	{
		var (sut, selectedText, setSelectable) = CreateTextOrRich("hello world again", richTextBlock);
		var raised = 0;
		if (sut is RichTextBlock rtb)
		{
			rtb.SelectionChanged += (_, _) => raised++;
		}
		else
		{
			((TextBlock)sut).SelectionChanged += (_, _) => raised++;
		}

		try
		{
			await LoadBelowRoom(sut);
			var bounds = sut.GetAbsoluteBounds();
			var (first, middle, last) = (new Point(bounds.X + 15, bounds.GetCenter().Y), bounds.GetCenter(), new Point(bounds.Right - 15, bounds.GetCenter().Y));
			using var mouse = InputInjector.TryCreate()!.GetMouse();

			mouse.MoveTo(first);
			mouse.Press();
			mouse.MoveTo(last, steps: 5);
			Assert.AreNotEqual("", selectedText(), "the drag selects");

			if (how == "CaptureLost")
			{
				sut.ReleasePointerCaptures();
				mouse.MoveTo(new Point(middle.X, bounds.Bottom + 60), steps: 3);
				mouse.Release();
			}
			else
			{
				setSelectable(false);
				mouse.Release();
				setSelectable(true);
			}

			await WindowHelper.WaitForIdle();
			var (selected, before) = (selectedText(), raised);

			mouse.MoveTo(first, steps: 5);
			mouse.MoveTo(middle, steps: 3);
			await WindowHelper.WaitForIdle();

			Assert.AreEqual((selected, before), (selectedText(), raised), "a hover with no button down leaves the selection");
		}
		finally
		{
			await Cleanup();
		}
	}

	// A link tap is the link's: CTextBlock::OnTapped leaves the manager out, so no selection flyout comes up.
	[TestMethod]
	[Timeout(60_000)]
	[DataRow(false)]
	[DataRow(true)]
	public async Task When_Touch_Tap_On_Link_With_Selection_Then_No_Flyout(bool richTextBlock)
	{
		var flyout = new Flyout { Content = new Border { Width = 60, Height = 20 } };
		var link = new Hyperlink { Inlines = { new Run { Text = "link" } } };
		var clicked = false;
		link.Click += (_, _) => clicked = true;
		FrameworkElement sut;
		Func<string> selectedText;
		Action selectAll;
		if (richTextBlock)
		{
			var rtb = new RichTextBlock { FontSize = 24, IsTextSelectionEnabled = true, SelectionFlyout = flyout };
			rtb.Blocks.Add(new Paragraph { Inlines = { new Run { Text = "select this " }, link } });
			(sut, selectedText, selectAll) = (rtb, () => rtb.SelectedText, rtb.SelectAll);
		}
		else
		{
			var tb = new TextBlock { FontSize = 24, IsTextSelectionEnabled = true, SelectionFlyout = flyout };
			tb.Inlines.Add(new Run { Text = "select this " });
			tb.Inlines.Add(link);
			(sut, selectedText, selectAll) = (tb, () => tb.SelectedText, tb.SelectAll);
		}

		try
		{
			await LoadBelowRoom(sut);
			selectAll();
			await WindowHelper.WaitForIdle();
			Assert.AreNotEqual("", selectedText());

			var bounds = sut.GetAbsoluteBounds();
			Tap(new Point(bounds.Right - 15, bounds.GetCenter().Y));
			await WindowHelper.WaitForIdle();
			await Task.Delay(300);
			await WindowHelper.WaitForIdle();

			Assert.IsTrue(clicked, "the tap clicks the link");
			Assert.IsFalse(flyout.IsOpen, "the link tap brings up no selection flyout");
		}
		finally
		{
			await Cleanup();
		}
	}

	// A link press that ends without a tap (a drag along the link) leaves no link press behind: the next pen tap on the
	// selected text brings up the selection flyout, as the same tap does with no link drag before it. The drag is the mouse's:
	// the injected pen leaves the element on its lift, which ends a link press anyway; a real pen lifted in range doesn't.
	[TestMethod]
	[Timeout(60_000)]
	[DataRow(false, false)]
	[DataRow(false, true)]
	[DataRow(true, false)]
	[DataRow(true, true)]
	public async Task When_Link_Dragged_Then_Pen_Tap_On_Selection_Opens_Flyout(bool richTextBlock, bool linkDragFirst)
	{
		var flyout = new Flyout { Content = new Border { Width = 60, Height = 20 } };
		var link = new Hyperlink { Inlines = { new Run { Text = "a long link to drag along" } } };
		var clicked = false;
		link.Click += (_, _) => clicked = true;
		FrameworkElement sut;
		Action selectAll;
		if (richTextBlock)
		{
			var rtb = new RichTextBlock { FontSize = 24, IsTextSelectionEnabled = true, SelectionFlyout = flyout };
			rtb.Blocks.Add(new Paragraph { Inlines = { new Run { Text = "select this " }, link } });
			(sut, selectAll) = (rtb, rtb.SelectAll);
		}
		else
		{
			var tb = new TextBlock { FontSize = 24, IsTextSelectionEnabled = true, SelectionFlyout = flyout };
			tb.Inlines.Add(new Run { Text = "select this " });
			tb.Inlines.Add(link);
			(sut, selectAll) = (tb, tb.SelectAll);
		}

		var injector = InputInjector.TryCreate()!;
		var mouse = injector.GetMouse();
		try
		{
			await LoadBelowRoom(sut);
			var bounds = sut.GetAbsoluteBounds();
			var y = bounds.GetCenter().Y;
			if (linkDragFirst)
			{
				var linkLeft = bounds.X + ((Run)link.Inlines[0]).ContentStart!.GetCharacterRect(LogicalDirection.Forward).X;
				mouse.MoveTo(new Point(linkLeft + 20, y));
				mouse.Press();
				mouse.MoveTo(new Point(linkLeft + 120, y), steps: 6);
				await WindowHelper.WaitForIdle();
				Assert.AreEqual(HyperlinkVisualState.Pressed, link.VisualState, "the drag runs along the link");
				mouse.Release();
				await WindowHelper.WaitForIdle();
				Assert.IsFalse(clicked, "the drag is no tap");
			}

			selectAll();
			await WindowHelper.WaitForIdle();
			using (var pen = injector.GetPen())
			{
				pen.Press(new Point(bounds.X + 15, y));
				pen.Release();
			}

			await WindowHelper.WaitForIdle();
			await Task.Delay(300);
			await WindowHelper.WaitForIdle();

			Assert.IsTrue(flyout.IsOpen, "the pen tap on the selection brings up its flyout");
		}
		finally
		{
			mouse.Dispose();
			await Cleanup();
		}
	}

	// Uno keeps a line break out of a double-clicked word only after the manager selected that word: a double tap it
	// leaves alone (here, raised from another source) doesn't touch the selection.
	[TestMethod]
	[Timeout(60_000)]
	public async Task When_DoubleTapped_Ignored_By_Manager_Then_Line_Break_Kept()
	{
		var sut = new TextBlock { Text = "\nhello", FontSize = 24, IsTextSelectionEnabled = true };
		try
		{
			await LoadBelowRoom(sut);
			sut.SelectAll();
			await WindowHelper.WaitForIdle();
			Assert.AreEqual("\nhello", sut.SelectedText);

			sut.RaiseEvent(UIElement.DoubleTappedEvent, new DoubleTappedRoutedEventArgs { OriginalSource = new Border() });
			await WindowHelper.WaitForIdle();

			Assert.AreEqual("\nhello", sut.SelectedText);
		}
		finally
		{
			await Cleanup();
		}
	}

	// TextSelectionManager::OnKeyDown: Shift+F10 on a selection is handled, and ContextRequested is raised, as WinUI's
	// KeyboardInputProcessor does for the handled key, which opens the ContextFlyout; the manager raises ContextMenuOpening,
	// at the element's origin, only without a ContextFlyout.
	[TestMethod]
	[Timeout(60_000)]
	[DataRow(false, FlowDirection.LeftToRight, "default")]
	[DataRow(false, FlowDirection.RightToLeft, "default")]
	[DataRow(true, FlowDirection.LeftToRight, "default")]
	[DataRow(true, FlowDirection.RightToLeft, "default")]
	[DataRow(false, FlowDirection.LeftToRight, "set")]
	[DataRow(false, FlowDirection.RightToLeft, "set")]
	[DataRow(true, FlowDirection.LeftToRight, "set")]
	[DataRow(true, FlowDirection.RightToLeft, "set")]
	[DataRow(false, FlowDirection.LeftToRight, "null")]
	[DataRow(false, FlowDirection.RightToLeft, "null")]
	[DataRow(true, FlowDirection.LeftToRight, "null")]
	[DataRow(true, FlowDirection.RightToLeft, "null")]
	public async Task When_Shift_F10_On_Selection_Then_Context_Menu(bool richTextBlock, FlowDirection flowDirection, string contextFlyout)
	{
		var (sut, selectedText, _) = CreateTextOrRich("hello world again", richTextBlock);
		sut.FlowDirection = flowDirection;
		if (contextFlyout == "null")
		{
			sut.ContextFlyout = null;
		}
		else if (contextFlyout == "set")
		{
			sut.ContextFlyout = new MenuFlyout { Items = { new MenuFlyoutItem { Text = "Item" } } };
		}

		var (requested, openings) = (0, 0);
		Point? opening = null;
		bool? keyHandled = null;
		int? requestedAtAncestorKeyDown = null;
		// The ContextFlyout's class handler runs first and handles the event.
		sut.AddHandler(UIElement.ContextRequestedEvent, new TypedEventHandler<UIElement, ContextRequestedEventArgs>((_, _) => requested++), handledEventsToo: true);
		ContextMenuOpeningEventHandler handler = (_, e) =>
		{
			openings++;
			opening = new Point(e.CursorLeft, e.CursorTop);
		};
		if (sut is RichTextBlock rtb)
		{
			rtb.ContextMenuOpening += handler;
		}
		else
		{
			((TextBlock)sut).ContextMenuOpening += handler;
		}

		var injector = InputInjector.TryCreate()!;
		try
		{
			await LoadBelowRoom(sut);
			((UIElement)VisualTreeHelper.GetParent(sut)).AddHandler(
				UIElement.KeyDownEvent,
				new KeyEventHandler((_, e) =>
				{
					if (e.Key == VirtualKey.F10)
					{
						(keyHandled, requestedAtAncestorKeyDown) = (e.Handled, requested);
					}
				}),
				handledEventsToo: true);
			Assert.AreEqual(contextFlyout != "null", sut.ContextFlyout is not null, "a selectable block has its default ContextFlyout");
			var bounds = sut.GetAbsoluteBounds();
			Tap(bounds.GetCenter());
			await WindowHelper.WaitForIdle();
			var selected = selectedText();
			Assert.AreNotEqual("", selected, "the tap selects a word");
			VisualTreeHelper.CloseAllPopups(WindowHelper.XamlRoot);
			sut.Focus(FocusState.Programmatic);
			await WindowHelper.WaitForIdle();
			Assert.AreSame(sut, FocusManager.GetFocusedElement(WindowHelper.XamlRoot), "the block has the focus");

			// The tap's selection flyout raised ContextMenuOpening as it opened, as every text flyout does.
			(requested, openings, opening) = (0, 0, null);
			injector.InjectKeyboardInput(new[] { Key(VirtualKey.Shift), Key(VirtualKey.F10), KeyUp(VirtualKey.F10), KeyUp(VirtualKey.Shift) });
			await WindowHelper.WaitForIdle();

			Assert.AreEqual(true, keyHandled, "the manager handles Shift+F10 on a selection");
			// The manager raises ContextRequested during the block's KeyDown, so an ancestor's handler for handled keys runs
			// after it, where WinUI raises the request after the key's route.
			Assert.AreEqual(1, requestedAtAncestorKeyDown, "ContextRequested is raised before an ancestor's KeyDown handler");
			if (contextFlyout != "null")
			{
				for (var i = 0; i < 20 && sut.ContextFlyout?.IsOpen != true; i++)
				{
					await Task.Delay(100);
				}

				// The manager raises no ContextMenuOpening with a ContextFlyout; the text flyout helper raises it as it shows a
				// TextBlock's ContextFlyout, default or set (TextControlFlyoutHelper::ShowAt), which Uno doesn't do yet for a
				// RichTextBlock.
				var open = sut.ContextFlyout?.IsOpen == true;
				var expectedOpenings = richTextBlock ? 0 : 1;
				Assert.AreEqual(
					$"ContextRequested 1, ContextFlyout open, ContextMenuOpening {expectedOpenings}",
					$"ContextRequested {requested}, ContextFlyout {(open ? "open" : "closed")}, ContextMenuOpening {openings}");
			}
			else
			{
				var origin = new Point(flowDirection == FlowDirection.RightToLeft ? bounds.Right : bounds.Left, bounds.Top);
				Assert.AreEqual(1, openings, "without a ContextFlyout, Shift+F10 raises ContextMenuOpening");
				Assert.AreEqual(1, requested, "ContextRequested is raised too");
				Assert.AreEqual(origin.X, opening!.Value.X, 1, "x: the element's origin");
				Assert.AreEqual(origin.Y, opening.Value.Y, 1, "y: the element's origin");
			}

			Assert.AreEqual(selected, selectedText(), "the selection stays");
		}
		finally
		{
			injector.InjectKeyboardInput(new[] { KeyUp(VirtualKey.Shift) });
			await Cleanup();
		}
	}

	// WinUI: the manager handles Shift+F10, so a KeyboardAccelerator for the key doesn't run and the ContextFlyout opens.
	[TestMethod]
	[Timeout(60_000)]
	[DataRow(false)]
	[DataRow(true)]
	public async Task When_Shift_F10_With_Accelerator_Then_Menu_Opens(bool richTextBlock)
	{
		var (sut, selectedText, _) = CreateTextOrRich("hello world again", richTextBlock);
		var invoked = 0;
		var accelerator = new KeyboardAccelerator { Key = VirtualKey.F10, Modifiers = VirtualKeyModifiers.Shift };
		accelerator.Invoked += (_, e) =>
		{
			invoked++;
			e.Handled = true;
		};
		var button = new Button { Content = "Command", KeyboardAccelerators = { accelerator } };

		var injector = InputInjector.TryCreate()!;
		try
		{
			await LoadBelowRoom(new StackPanel { Children = { button, sut } });
			Tap(sut.GetAbsoluteBounds().GetCenter());
			await WindowHelper.WaitForIdle();
			Assert.AreNotEqual("", selectedText(), "the tap selects a word");
			VisualTreeHelper.CloseAllPopups(WindowHelper.XamlRoot);
			sut.Focus(FocusState.Programmatic);
			await WindowHelper.WaitForIdle();

			injector.InjectKeyboardInput(new[] { Key(VirtualKey.Shift), Key(VirtualKey.F10), KeyUp(VirtualKey.F10), KeyUp(VirtualKey.Shift) });
			for (var i = 0; i < 20 && sut.ContextFlyout?.IsOpen != true; i++)
			{
				await Task.Delay(100);
			}

			Assert.AreEqual(
				"ContextFlyout open, accelerator invoked 0",
				$"ContextFlyout {(sut.ContextFlyout?.IsOpen == true ? "open" : "closed")}, accelerator invoked {invoked}");
		}
		finally
		{
			injector.InjectKeyboardInput(new[] { KeyUp(VirtualKey.Shift) });
			await Cleanup();
		}
	}

	[TestMethod]
	[Timeout(60_000)]
	public async Task When_SelectionChanged_Raised()
	{
		var sut = new TextBlock { Text = "hello world again", FontSize = 24, IsTextSelectionEnabled = true };
		var raised = 0;
		sut.SelectionChanged += (s, e) =>
		{
			Assert.AreSame(sut, s);
			Assert.AreSame(sut, e.OriginalSource);
			raised++;
		};

		try
		{
			await LoadBelowRoom(sut);

			sut.SelectAll();
			Assert.AreEqual((0, sut.Text), (raised, sut.SelectedText), "SelectAll queues the event");
			await WindowHelper.WaitForIdle();
			Assert.AreEqual(1, raised, "SelectAll");

			sut.SelectAll();
			await WindowHelper.WaitForIdle();
			Assert.AreEqual(1, raised, "selecting what is already selected raises nothing");

			using (var mouse = InputInjector.TryCreate()!.GetMouse())
			{
				mouse.MoveTo(WordCenter(sut, "world"));
				mouse.Press();
				mouse.Release();
				mouse.Press();
				mouse.Release();
			}
			await WindowHelper.WaitForIdle();
			Assert.AreEqual("world ", sut.SelectedText, "a double-click selects the word and its trailing space");
			Assert.IsTrue(raised > 1, "the input raised it");

			// CTextBlock::SetTextToInlineCollection drops the selection without an event.
			var before = raised;
			sut.Text = "other text";
			await WindowHelper.WaitForIdle();
			Assert.AreEqual((before, ""), (raised, sut.SelectedText), "a Text change");
		}
		finally
		{
			await Cleanup();
		}
	}

	// TextSelectionManager::UpdateSelectionFlyoutVisibility: x at the pointer, y at the selection's top, and the selection's
	// bounds kept clear.
	[TestMethod]
	[Timeout(60_000)]
	[RequiresScaling(1f)]
	[DataRow(false)]
	[DataRow(true)]
	public async Task When_Selection_Flyout_At_Selection_Top(bool richTextBlock)
	{
		var content = new Border { Width = 60, Height = 20 };
		var flyout = new Flyout { Content = content };
		FrameworkElement sut;
		Func<string> selectedText;
		if (richTextBlock)
		{
			var rtb = new RichTextBlock { FontSize = 24, IsTextSelectionEnabled = true, SelectionFlyout = flyout, Width = 300 };
			rtb.Blocks.Add(new Paragraph { Inlines = { new Run { Text = "hello world again" } } });
			(sut, selectedText) = (rtb, () => rtb.SelectedText);
		}
		else
		{
			var tb = new TextBlock { Text = "hello world again", FontSize = 24, IsTextSelectionEnabled = true, SelectionFlyout = flyout, Width = 300 };
			(sut, selectedText) = (tb, () => tb.SelectedText);
		}

		try
		{
			await LoadBelowRoom(sut);
			var bounds = sut.GetAbsoluteBounds();

			// "world", low in its line, so the pointer is well below the selection's top.
			var point = new Point(bounds.X + 95, bounds.Y + bounds.Height * 0.75);
			Tap(point);
			await WindowHelper.WaitFor(() => flyout.IsOpen, timeoutMS: 3000, message: "the tap shows the flyout");
			await WindowHelper.WaitForIdle();
			Assert.AreEqual("world", selectedText());

			var flyoutBounds = content.GetAbsoluteBounds();
			Assert.IsTrue(flyoutBounds.Bottom <= bounds.Y + 1, $"the flyout ({flyoutBounds}) keeps clear of the selection (top {bounds.Y})");
			Assert.IsTrue(flyoutBounds.Bottom >= bounds.Y - 30, $"the flyout ({flyoutBounds}) opens right above the selection (top {bounds.Y})");
		}
		finally
		{
			await Cleanup();
		}
	}

	[TestMethod]
	[Timeout(60_000)]
	public async Task When_SelectedText_Binding_Follows_Selection()
	{
		var sut = new TextBlock { Text = "hello world again", FontSize = 24, IsTextSelectionEnabled = true };
		var mirror = new TextBlock();
		mirror.SetBinding(TextBlock.TextProperty, new Binding { Source = sut, Path = new PropertyPath(nameof(TextBlock.SelectedText)) });

		try
		{
			await LoadBelowRoom(new StackPanel { Children = { sut, mirror } });

			sut.SelectAll();
			Assert.AreEqual(sut.Text, mirror.Text);

			// TextSelectionManager::OnTapped: the unfocused block's selection isn't visible, so the tap selects the word.
			Tap(WordCenter(sut, "world"));
			await WindowHelper.WaitForIdle();
			Assert.AreEqual("world", mirror.Text);

			await Task.Delay(DoubleTapDelay);
			Tap(WordCenter(sut, "hello"));
			await WindowHelper.WaitForIdle();
			Assert.AreEqual("", mirror.Text, "a tap outside the selection clears it");
		}
		finally
		{
			await Cleanup();
		}
	}

	// The handle a finger holds isn't hidden from under it: the manager's OnLostFocus hides the handles, but not one in a drag.
	[TestMethod]
	[Timeout(60_000)]
	public async Task When_Gripper_Held_Then_Focus_Lost_Keeps_Grippers()
	{
		var sut = new TextBlock { Text = "hello world again", FontSize = 24, IsTextSelectionEnabled = true };
		var other = new Button { Content = "other" };
		try
		{
			await LoadBelowRoom(new StackPanel { Children = { sut, other } });

			Tap(WordCenter(sut, "world"));
			await WindowHelper.WaitForIdle();
			Assert.AreEqual("world", sut.SelectedText);
			var grippers = sut.SelectionGrippersForTesting ?? throw new InvalidOperationException("no handles after the tap");

			using var finger = InputInjector.TryCreate()!.GetFinger();
			finger.Press(grippers.end.GetAbsoluteBounds().GetCenter());
			finger.MoveBy(10, 0, steps: 2);
			other.Focus(FocusState.Programmatic);
			await WindowHelper.WaitForIdle();
			Assert.IsNotNull(sut.SelectionGrippersForTesting, "the held handle stays");
			finger.Release();
		}
		finally
		{
			await Cleanup();
		}
	}

	// The view members the manager hit-tests and measures with (TextBlockView.cpp).
	[TestMethod]
	[Timeout(60_000)]
	[DataRow(FlowDirection.LeftToRight)]
	[DataRow(FlowDirection.RightToLeft)]
	public async Task When_View_Maps_Points_And_Ranges(FlowDirection flowDirection)
	{
		var sut = new TextBlock { Text = "hello a\U0001F600b", FontSize = 24, FlowDirection = flowDirection, IsTextSelectionEnabled = true };
		try
		{
			await UITestHelper.Load(sut);
			var view = ((ITextViewHost)sut).GetTextView()!;
			var hello = (Start: (uint)view.GetAdjustedPosition(0), End: (uint)view.GetAdjustedPosition(5));

			var rects = view.TextRangeToTextBounds(hello.Start, hello.End);
			Assert.AreEqual(1, rects.Length, "one rect per line");
			var expected = sut.LayoutView.GetRangeBounds(0, 5);
			Assert.AreEqual(expected.X, rects[0].X, 0.5);
			Assert.AreEqual(expected.Width, rects[0].Width, 0.5);

			// A point on a character's leading half hits its position, with forward gravity.
			var e = sut.LayoutView.GetRectForIndex(1);
			var leadingX = flowDirection == FlowDirection.LeftToRight ? e.Left + e.Width / 4 : e.Right - e.Width / 4;
			Assert.AreEqual((uint)view.GetAdjustedPosition(1), view.PixelPositionToTextPosition(new Point(leadingX, e.Y + e.Height / 2), false, out var gravity));
			Assert.AreEqual(TextGravity.LineForwardCharacterForward, gravity);

			// Past the line's end: the position after its last character, with backward gravity.
			var line = sut.LayoutView.GetRangeBounds(0, sut.Text.Length);
			var pastEnd = new Point(flowDirection == FlowDirection.LeftToRight ? line.Right + 20 : line.Left - 20, line.Y + line.Height / 2);
			Assert.AreEqual((uint)view.GetAdjustedPosition(sut.Text.Length), view.PixelPositionToTextPosition(pastEnd, false, out gravity));
			Assert.AreEqual(TextGravity.LineBackwardCharacterBackward, gravity);

			// A caret goes before or after the emoji's surrogate pair, never between its halves.
			var emoji = "hello a".Length;
			Assert.IsTrue(view.IsAtInsertionPosition((uint)view.GetAdjustedPosition(emoji)));
			Assert.IsFalse(view.IsAtInsertionPosition((uint)view.GetAdjustedPosition(emoji + 1)));
			Assert.IsTrue(view.IsAtInsertionPosition((uint)view.GetAdjustedPosition(emoji + 2)));

			sut.Select(sut.ContentStart, sut.ContentEnd);
			var selectionRects = view.TextSelectionToTextBounds(sut.SelectionManagerForTesting!.GetTextSelection()!);
			Assert.AreEqual(line.Width, selectionRects.Single().Width, 0.5, "the selection's bounds are its range's");
		}
		finally
		{
			await Cleanup();
		}
	}

	// A touch hold on a Button whose context menu opens over it, lifted in place, leaves the Button's pressed state; then a
	// mouse double-click on a selectable TextBlock still selects a word.
	[TestMethod]
	[Timeout(60_000)]
	public async Task When_Touch_Hold_On_Button_With_Menu_Then_Not_Stuck_Pressed()
	{
		var menu = new MenuFlyout { Items = { new MenuFlyoutItem { Text = "react" } } };
		var button = new Button { Content = "chip", ContextFlyout = menu, Width = 120, Height = 60 };
		var sut = new TextBlock { Text = "hello world again", FontSize = 24, IsTextSelectionEnabled = true };
		try
		{
			await LoadBelowRoom(new StackPanel { Spacing = 20, Children = { button, sut } });
			var center = button.GetAbsoluteBounds().GetCenter();

			using (var finger = InputInjector.TryCreate()!.GetFinger())
			{
				finger.Press(center);
				await WindowHelper.WaitFor(() => menu.IsOpen, timeoutMS: 5000, message: "the hold opens the context menu");
				finger.Release();
			}
			await WindowHelper.WaitForIdle();
			Assert.IsFalse(button.IsPressed, "the Button leaves its pressed state");

			menu.Hide();
			await WindowHelper.WaitForIdle();

			using (var mouse = InputInjector.TryCreate()!.GetMouse())
			{
				mouse.MoveTo(WordCenter(sut, "world"));
				mouse.Press();
				mouse.Release();
				mouse.Press();
				mouse.Release();
			}
			await WindowHelper.WaitForIdle();
			Assert.AreEqual("world ", sut.SelectedText, "the double-click selects");
		}
		finally
		{
			await Cleanup();
		}
	}

	// CTextBlock::OnContentChanged keeps the drag going when the text shrinks below its anchor: the selection must never
	// point past the new text, right after the change or once the drag moves on.
	[TestMethod]
	[Timeout(60_000)]
	[DataRow("RunText", FlowDirection.LeftToRight)]
	[DataRow("RunText", FlowDirection.RightToLeft)]
	[DataRow("Inlines", FlowDirection.LeftToRight)]
	[DataRow("Inlines", FlowDirection.RightToLeft)]
	public async Task When_Text_Shrinks_Below_Anchor_During_Drag_Then_Selection_Stays_Inside(string change, FlowDirection flowDirection)
	{
		var rtl = flowDirection == FlowDirection.RightToLeft;
		var (oldText, newText) = rtl ? ("שלום עולם שלום עולם", "שלום") : ("hello world hello world", "hi");
		var run = new Run { Text = oldText };
		var sut = new TextBlock { FontSize = 24, FlowDirection = flowDirection, IsTextSelectionEnabled = true };
		sut.Inlines.Add(run);
		try
		{
			await LoadBelowRoom(sut);
			var text = TextBounds(sut, 0, oldText.Length);
			var y = text.Y + text.Height / 2;

			using var mouse = InputInjector.TryCreate()!.GetMouse();
			// The anchor near the text's end, far past the new text.
			mouse.MoveTo(new Point(rtl ? text.Left + 4 : text.Right - 4, y));
			mouse.Press();
			mouse.MoveTo(new Point(text.X + text.Width / 2, y));
			await WindowHelper.WaitForIdle();
			Assert.AreNotEqual("", sut.SelectedText, "the drag selects");

			if (change == "RunText")
			{
				run.Text = newText;
			}
			else
			{
				sut.Inlines.Clear();
				sut.Inlines.Add(new Run { Text = newText });
			}

			AssertInside("right after the change");

			mouse.MoveTo(new Point(rtl ? text.Right - 2 : text.Left + 2, y));
			await WindowHelper.WaitForIdle();
			AssertInside("after the next move");

			mouse.Release();
			await WindowHelper.WaitForIdle();
			AssertInside("after the release");
		}
		finally
		{
			await Cleanup();
		}

		void AssertInside(string when)
		{
			var (start, end) = (Math.Min(sut.Selection.start, sut.Selection.end), Math.Max(sut.Selection.start, sut.Selection.end));
			Assert.IsTrue(end <= newText.Length, $"{when}: the selection {sut.Selection} is past '{newText}'");
			Assert.AreEqual(newText[start..end], sut.SelectedText, when);
			var contentEnd = sut.ContentEnd.Offset;
			if (sut.SelectionStart is { } selectionStart && sut.SelectionEnd is { } selectionEnd)
			{
				Assert.IsTrue(selectionStart.Offset <= contentEnd && selectionEnd.Offset <= contentEnd, $"{when}: SelectionStart {selectionStart.Offset} or SelectionEnd {selectionEnd.Offset} is past ContentEnd {contentEnd}");
			}
		}
	}

	// CTextBlock::LeaveImpl destroys the selection manager: no handle or flyout outlives the block's removal.
	[TestMethod]
	[Timeout(60_000)]
	[DataRow("hello world again", FlowDirection.LeftToRight, "world")]
	[DataRow("שלום עולם שוב", FlowDirection.RightToLeft, "עולם")]
	public async Task When_Removed_With_Handles_And_Flyout_Then_None_Remain(string text, FlowDirection flowDirection, string word)
	{
		var (sut, flyout) = CreateWithFlyout(text, flowDirection);
		var host = new Border { Child = sut };
		try
		{
			await LoadBelowRoom(host);

			Tap(WordCenter(sut, word));
			await WindowHelper.WaitFor(() => flyout.IsOpen, timeoutMS: 3000, message: "the tap shows the selection flyout");
			Assert.IsNotNull(sut.SelectionGrippersForTesting, "the tap shows the handles");

			host.Child = null;
			await WindowHelper.WaitForIdle();
			Assert.IsFalse(flyout.IsOpen, "the flyout closes with the block");
			Assert.IsNull(sut.SelectionGrippersForTesting, "the handles go with the block");
			Assert.AreEqual(0, VisualTreeHelper.GetOpenPopupsForXamlRoot(WindowHelper.XamlRoot).Count, "no popup is left open");

			host.Child = sut;
			await WindowHelper.WaitForLoaded(sut);
			await WindowHelper.WaitForIdle();
			Assert.AreEqual("", sut.SelectedText, "the selection is gone");
			Assert.IsFalse(flyout.IsOpen);
			Assert.IsNull(sut.SelectionGrippersForTesting);
		}
		finally
		{
			await Cleanup();
		}
	}

	// TextSelectionManager::OnSelectionPointerPressed: Shift+click extends the selection from its anchor.
	[TestMethod]
	[Timeout(60_000)]
	[DataRow("hello world again", FlowDirection.LeftToRight)]
	[DataRow("שלום עולם שוב", FlowDirection.RightToLeft)]
	public async Task When_Shift_Click_Then_Selection_Extends(string text, FlowDirection flowDirection)
	{
		var sut = new TextBlock { Text = text, FontSize = 24, FlowDirection = flowDirection, IsTextSelectionEnabled = true };
		var words = text.Split(' ');
		try
		{
			await LoadBelowRoom(sut);
			using var mouse = InputInjector.TryCreate()!.GetMouse();

			mouse.MoveTo(WordCenter(sut, words[0]));
			mouse.Press();
			mouse.Release();
			await WindowHelper.WaitForIdle();
			Assert.AreEqual("", sut.SelectedText, "the click places the caret");

			await Task.Delay(DoubleTapDelay);
			mouse.MoveTo(WordCenter(sut, words[2]));
			mouse.Press(VirtualKeyModifiers.Shift);
			mouse.Release(VirtualKeyModifiers.Shift);
			await WindowHelper.WaitForIdle();

			var selected = sut.SelectedText;
			Assert.IsTrue(selected.Contains(" " + words[1] + " ") && selected.Length < text.Length, $"Shift+click selects from the caret: [{selected}]");
		}
		finally
		{
			await Cleanup();
		}
	}

	// TextSelectionManager::OnSelectionPointerPressed: a press inside the selection of a focused block keeps it and starts no
	// drag; the click's OnTapped then places the caret.
	[TestMethod]
	[Timeout(60_000)]
	[DataRow("hello world again", FlowDirection.LeftToRight, "world")]
	[DataRow("שלום עולם שוב", FlowDirection.RightToLeft, "עולם")]
	public async Task When_Mouse_Press_Inside_Selection_Then_Kept(string text, FlowDirection flowDirection, string word)
	{
		var sut = new TextBlock { Text = text, FontSize = 24, FlowDirection = flowDirection, IsTextSelectionEnabled = true };
		try
		{
			await LoadBelowRoom(sut);
			using var mouse = InputInjector.TryCreate()!.GetMouse();
			var point = WordCenter(sut, word);

			mouse.MoveTo(point);
			mouse.Press();
			mouse.Release();
			mouse.Press();
			mouse.Release();
			await WindowHelper.WaitForIdle();
			var selected = sut.SelectedText;
			StringAssert.StartsWith(selected, word, "the double-click selects the word");

			await Task.Delay(DoubleTapDelay);
			mouse.Press();
			await WindowHelper.WaitForIdle();
			var onPress = sut.SelectedText;
			mouse.Release();
			await WindowHelper.WaitForIdle();

			Assert.AreEqual($"press [{selected}], release []", $"press [{onPress}], release [{sut.SelectedText}]");
		}
		finally
		{
			await Cleanup();
		}
	}

	// CTextBlock::OnPointerPressed focuses the link, then passes its press to the manager
	// (TextSelectionManager::OnSelectionPointerPressed): the block's selection is no longer shown when the manager checks
	// (TextSelectionManager::IsSelectionVisible), so a click on a link puts the caret at the press, inside a selection
	// already shown too. The manager's press then focuses the block.
	[TestMethod]
	[Timeout(60_000)]
	[DataRow(FlowDirection.LeftToRight, "outside")]
	[DataRow(FlowDirection.RightToLeft, "outside")]
	[DataRow(FlowDirection.LeftToRight, "inside, not shown")]
	[DataRow(FlowDirection.RightToLeft, "inside, not shown")]
	[DataRow(FlowDirection.LeftToRight, "inside, shown")]
	[DataRow(FlowDirection.RightToLeft, "inside, shown")]
	public async Task When_Link_Clicked_Then_Selection_Collapses_At_Press(FlowDirection flowDirection, string press)
	{
		var sut = new TextBlock { FontSize = 24, FlowDirection = flowDirection, IsTextSelectionEnabled = true };
		var first = new Run { Text = "select this " };
		var link = new Hyperlink { Inlines = { new Run { Text = "link" } } };
		sut.Inlines.Add(first);
		sut.Inlines.Add(link);
		var clicks = 0;
		link.Click += (_, _) => clicks++;

		try
		{
			await LoadBelowRoom(sut);
			if (press == "outside")
			{
				sut.Select(first.ContentStart!, first.ContentStart!.GetPositionAtOffset(6, LogicalDirection.Forward)!);
				Assert.AreEqual("select", sut.SelectedText);
			}
			else
			{
				sut.SelectAll();
				Assert.AreEqual("select this link", sut.SelectedText);
			}

			if (press == "inside, shown")
			{
				sut.Focus(FocusState.Programmatic);
			}
			await WindowHelper.WaitForIdle();

			using var mouse = InputInjector.TryCreate()!.GetMouse();
			mouse.MoveTo(WordCenter(sut, "link"));
			mouse.Press();
			mouse.Release();
			await WindowHelper.WaitForIdle();

			Assert.AreEqual(1, clicks, "the link is clicked once");
			Assert.AreEqual("", sut.SelectedText, "the press collapses the selection");
			var caret = sut.SelectionStart!.Offset;
			Assert.IsTrue(caret > link.ContentStart!.Offset && caret < link.ContentEnd!.Offset, $"The caret is at the press, in the link: {caret} in ({link.ContentStart!.Offset}, {link.ContentEnd!.Offset})");
			Assert.AreEqual(FocusState.Pointer, sut.FocusState, "the manager's press focuses the block");
		}
		finally
		{
			await Cleanup();
		}
	}

	// CTextBlock::OnKeyDown passes keys to the manager only while selection is on: Ctrl+A and Ctrl+C then do nothing, and
	// the key goes on to the ancestors.
	[TestMethod]
	[Timeout(60_000)]
	[DataRow(VirtualKey.A)]
	[DataRow(VirtualKey.C)]
	public async Task When_Not_Selectable_Then_Command_Keys_Unhandled(VirtualKey key)
	{
		var sut = new TextBlock { Text = "hello world again", FontSize = 24, IsTextSelectionEnabled = true };
		try
		{
			await LoadBelowRoom(sut);
			using (var mouse = InputInjector.TryCreate()!.GetMouse())
			{
				mouse.MoveTo(WordCenter(sut, "world"));
				mouse.Press();
				mouse.Release();
				mouse.Press();
				mouse.Release();
			}
			await WindowHelper.WaitForIdle();
			var selected = sut.SelectedText;
			StringAssert.StartsWith(selected, "world", "the double-click selects the word");
			sut.IsTextSelectionEnabled = false;
			await WindowHelper.WaitForIdle();

			var args = new KeyRoutedEventArgs(sut, key, Uno.UI.Helpers.DeviceTargetHelper.PlatformCommandModifier);
			sut.SafeRaiseEvent(UIElement.KeyDownEvent, args);

			Assert.AreEqual($"handled False, selection [{selected}]", $"handled {args.Handled}, selection [{sut.SelectedText}]");
		}
		finally
		{
			await Cleanup();
		}
	}

	// Turning selection off closes the selection flyout with the handles.
	[TestMethod]
	[Timeout(60_000)]
	public async Task When_Selection_Disabled_Then_Selection_Flyout_Closed()
	{
		var (sut, flyout) = CreateWithFlyout("hello world again", FlowDirection.LeftToRight);
		try
		{
			await LoadBelowRoom(sut);
			Tap(WordCenter(sut, "world"));
			await WindowHelper.WaitFor(() => flyout.IsOpen, timeoutMS: 3000, message: "a touch tap on a word shows the selection flyout");

			sut.IsTextSelectionEnabled = false;
			await WindowHelper.WaitForIdle();

			Assert.IsFalse(flyout.IsOpen, "the selection flyout closes");
		}
		finally
		{
			await Cleanup();
		}
	}

	// CTextBlock::OnHolding acts only on a selectable block: a block whose selection was never on recognizes no hold, links or
	// not, and a touch hold on its text opens nothing. No ContextRequested handler here: one would turn hold recognition on.
	[TestMethod]
	[Timeout(60_000)]
	public async Task When_Not_Selectable_With_Link_Then_Touch_Hold_Opens_Nothing()
	{
		var link = new Hyperlink();
		link.Inlines.Add(new Run { Text = "link" });
		var sut = new TextBlock { FontSize = 24, Inlines = { new Run { Text = "hello world " }, link } };

		try
		{
			await LoadBelowRoom(sut);
			Assert.IsFalse(sut.RecognizesHoldsForTesting, "the block recognizes no hold");
			using (var finger = InputInjector.TryCreate()!.GetFinger())
			{
				finger.Press(WordCenter(sut, "hello"));
				await Task.Delay(1500);
				finger.Release();
			}
			await WindowHelper.WaitForIdle();

			var popups = VisualTreeHelper.GetOpenPopupsForXamlRoot(WindowHelper.XamlRoot).Count;
			Assert.AreEqual(0, popups, "nothing opens");
		}
		finally
		{
			await Cleanup();
		}
	}

	// CRichTextBlockOverflow::OnHolding: a touch hold on an overflow column goes to the master's selection manager, which
	// focuses the master.
	[TestMethod]
	[Timeout(60_000)]
	public async Task When_Touch_Hold_On_Overflow_Then_Master_Focused()
	{
		var master = new RichTextBlock { Width = 300, Height = 30, FontSize = 24 };
		master.Blocks.Add(new Paragraph { Inlines = { new Run { Text = "First" } } });
		master.Blocks.Add(new Paragraph { Inlines = { new Run { Text = "Second words here" } } });
		var overflow = new RichTextBlockOverflow { Width = 300, Height = 60 };
		master.OverflowContentTarget = overflow;
		var textBox = new TextBox { Width = 120 };

		try
		{
			await LoadBelowRoom(new StackPanel { Spacing = 20, Children = { textBox, master, overflow } });
			Assert.IsTrue(master.HasOverflowContent, "the second paragraph is in the overflow");
			textBox.Focus(FocusState.Programmatic);
			await WindowHelper.WaitForIdle();
			Assert.AreEqual(FocusState.Unfocused, master.FocusState, "the TextBox has the focus");

			var bounds = overflow.GetAbsoluteBounds();
			using (var finger = InputInjector.TryCreate()!.GetFinger())
			{
				finger.Press(new Point(bounds.Left + 30, bounds.Top + 15));
				await WindowHelper.WaitFor(() => master.FocusState != FocusState.Unfocused, timeoutMS: 5000, message: "the hold focuses the master");
				finger.Release();
			}
			await WindowHelper.WaitForIdle();

			Assert.AreEqual(FocusState.Pointer, master.FocusState);
		}
		finally
		{
			await Cleanup();
		}
	}

	// CTextBlock::RaiseSelectionChangedEvent, CRichTextBlock::RaiseSelectionChangedEvent: a selection change raises the UIA
	// text-selection-changed event when a client listens.
	[TestMethod]
	[Timeout(60_000)]
	[DataRow(false)]
	[DataRow(true)]
	public async Task When_Selection_Changes_Then_Automation_Event_Raised(bool richTextBlock)
	{
		var (sut, selectedText, _) = CreateTextOrRich("hello world again", richTextBlock);
		var listener = new TextSelectionListener(sut);

		try
		{
			await LoadBelowRoom(sut);
			AutomationPeer.TestAutomationPeerListener = listener;
			if (sut is TextBlock textBlock)
			{
				textBlock.SelectAll();
			}
			else
			{
				((RichTextBlock)sut).SelectAll();
			}
			await WindowHelper.WaitForIdle();

			Assert.AreEqual("hello world again", selectedText());
			Assert.AreEqual(1, listener.Raised, "one TextPatternOnTextSelectionChanged for the block");
		}
		finally
		{
			AutomationPeer.TestAutomationPeerListener = null;
			await Cleanup();
		}
	}

	private sealed class TextSelectionListener(UIElement owner) : IAutomationPeerListener
	{
		public int Raised { get; private set; }

		public bool ListenerExistsHelper(AutomationEvents eventId) => true;
		public void OnAutomationEvent(AutomationPeer peer, AutomationEvents eventId)
		{
			if (eventId == AutomationEvents.TextPatternOnTextSelectionChanged && peer is FrameworkElementAutomationPeer { Owner: var element } && element == owner)
			{
				Raised++;
			}
		}
		public void NotifyPropertyChangedEvent(AutomationPeer peer, AutomationProperty automationProperty, object oldValue, object newValue) { }
		public void NotifyAutomationEvent(AutomationPeer peer, AutomationEvents eventId) { }
		public void NotifyStructureChangedEvent(AutomationPeer peer, AutomationStructureChangeType structureChangeType, AutomationPeer? child) { }
		public void NotifyInvalidatePeer(AutomationPeer peer) { }
		public void NotifyNotificationEvent(AutomationPeer peer, AutomationNotificationKind notificationKind, AutomationNotificationProcessing notificationProcessing, string displayString, string activityId) { }
		public void NotifyTextEditTextChangedEvent(AutomationPeer peer, AutomationTextEditChangeType changeType, IReadOnlyList<string> changedData) { }
	}

	// The blocks whose selection is on recognize holds for the manager: a selectable TextBlock (CTextBlock::OnHolding), a
	// RichTextBlock with its default selection (CRichTextBlock::OnHolding), and the overflow of a selectable master
	// (CRichTextBlockOverflow::OnHolding).
	[TestMethod]
	[Timeout(60_000)]
	[DataRow("TextBlock")]
	[DataRow("RichTextBlock")]
	[DataRow("overflow")]
	public async Task When_Selection_On_Then_Holds_Recognized(string host)
	{
		var textBlock = new TextBlock { FontSize = 24, Text = "hello world", IsTextSelectionEnabled = true };
		var master = new RichTextBlock { Width = 300, Height = 30, FontSize = 24 };
		master.Blocks.Add(new Paragraph { Inlines = { new Run { Text = "First" } } });
		master.Blocks.Add(new Paragraph { Inlines = { new Run { Text = "Second words here" } } });
		var overflow = new RichTextBlockOverflow { Width = 300, Height = 60 };
		master.OverflowContentTarget = overflow;

		try
		{
			await LoadBelowRoom(new StackPanel { Children = { textBlock, master, overflow } });
			Assert.IsTrue(master.HasOverflowContent, "the second paragraph is in the overflow");
			UIElement sut = host switch { "TextBlock" => textBlock, "RichTextBlock" => master, _ => overflow };
			Assert.IsTrue(sut.RecognizesHoldsForTesting, $"the {host} recognizes holds");
		}
		finally
		{
			await Cleanup();
		}
	}

	// A link's hover and pressed brushes keep the block's layout (CTextBlock only re-renders), so a drag that crosses a link's
	// edge hit-tests the text on each move, with no layout pass between: the selection's end follows the pointer.
	[TestMethod]
	[Timeout(60_000)]
	[DataRow(FlowDirection.LeftToRight, "into the link")]
	[DataRow(FlowDirection.RightToLeft, "into the link")]
	[DataRow(FlowDirection.LeftToRight, "through the link")]
	[DataRow(FlowDirection.RightToLeft, "through the link")]
	[DataRow(FlowDirection.LeftToRight, "from the link")]
	[DataRow(FlowDirection.RightToLeft, "from the link")]
	public async Task When_Drag_Crosses_Link_Edge_Then_Selection_Follows(FlowDirection flowDirection, string path)
	{
		var link = new Hyperlink { Inlines = { new Run { Text = "link" } } };
		var sut = new TextBlock { FontSize = 24, FlowDirection = flowDirection, IsTextSelectionEnabled = true };
		sut.Inlines.Add(new Run { Text = "select this " });
		sut.Inlines.Add(link);
		sut.Inlines.Add(new Run { Text = " and more" });

		try
		{
			await LoadBelowRoom(sut);
			var linkBounds = TextBounds(sut, 12, 16);
			Point InLink(double fraction) => new(linkBounds.Left + linkBounds.Width * fraction, linkBounds.GetCenter().Y);

			using var mouse = InputInjector.TryCreate()!.GetMouse();
			if (path == "from the link")
			{
				mouse.MoveTo(InLink(0.2));
				await WindowHelper.WaitForIdle();
				mouse.Press();
				mouse.MoveTo(InLink(0.8));
			}
			else
			{
				mouse.MoveTo(WordCenter(sut, "this"));
				await WindowHelper.WaitForIdle();
				mouse.Press();
				mouse.MoveTo(InLink(0.4));
				mouse.MoveTo(path == "into the link" ? InLink(0.8) : WordCenter(sut, "more"));
			}
			mouse.Release();
			await WindowHelper.WaitForIdle();

			var selected = sut.SelectedText;
			switch (path)
			{
				case "into the link":
					StringAssert.Contains(selected, " li", "the selection runs from the press into the link");
					Assert.IsFalse(selected.Contains("select") || selected.Contains("and"), $"and no further: [{selected}]");
					break;
				case "through the link":
					StringAssert.Contains(selected, " link and ", "the selection runs from the press past the link");
					Assert.IsFalse(selected.Contains("select"), $"and not back to the start: [{selected}]");
					break;
				default:
					Assert.IsTrue(selected.Length is > 0 and < 4 && "link".Contains(selected), $"the selection is inside the link: [{selected}]");
					break;
			}
		}
		finally
		{
			await Cleanup();
		}
	}

	// CTextBlock only re-renders for a link's state brush: the hover lays nothing out, and the link is drawn in its hover color,
	// then in its normal color again.
	[TestMethod]
	[Timeout(60_000)]
	[DataRow(FlowDirection.LeftToRight)]
	[DataRow(FlowDirection.RightToLeft)]
	public async Task When_Link_Hovered_Then_Layout_Kept_And_Color_Drawn(FlowDirection flowDirection)
	{
		var (sut, link) = CreateLinkBlock(flowDirection);

		try
		{
			await LoadBelowRoom(sut);
			var normal = ((SolidColorBrush)link.Foreground).Color;
			using var mouse = InputInjector.TryCreate()!.GetMouse();
			mouse.MoveTo(WordCenter(sut, "select"));
			await WindowHelper.WaitForIdle();

			mouse.MoveTo(WordCenter(sut, "link"));
			var measureDirty = sut.IsMeasureDirty;
			var hover = ((SolidColorBrush)link.Foreground).Color;
			await WindowHelper.WaitForIdle();
			await UITestHelper.WaitForRender(2);
			var hoverPixels = await PixelsOf(sut, hover);

			mouse.MoveTo(WordCenter(sut, "select"));
			await WindowHelper.WaitForIdle();
			await UITestHelper.WaitForRender(2);
			var normalPixels = await PixelsOf(sut, normal);
			var hoverPixelsAfter = await PixelsOf(sut, hover);

			Assert.AreNotEqual(normal, hover, "the theme's hover color differs from the normal one");
			Assert.IsFalse(measureDirty, "the hover doesn't lay the text out again");
			Assert.IsGreaterThan(0, hoverPixels, $"the link draws in its hover color {hover}");
			Assert.IsGreaterThan(0, normalPixels, $"the link draws in its normal color {normal} again");
			Assert.AreEqual(0, hoverPixelsAfter, "and no longer in its hover color");
		}
		finally
		{
			await Cleanup();
		}
	}

	// The runs take a hover brush in place, and the shaping a measure reuses records it too: a brush set back while a measure
	// is pending lays the text out again with the brush set back, not the one the runs took in place.
	[TestMethod]
	[Timeout(60_000)]
	public async Task When_Link_Left_With_Measure_Pending_Then_Normal_Color_Drawn()
	{
		var (sut, link) = CreateLinkBlock(FlowDirection.LeftToRight);

		try
		{
			await LoadBelowRoom(sut);
			var normal = ((SolidColorBrush)link.Foreground).Color;
			using var mouse = InputInjector.TryCreate()!.GetMouse();
			mouse.MoveTo(WordCenter(sut, "select"));
			await WindowHelper.WaitForIdle();
			mouse.MoveTo(WordCenter(sut, "link"));
			var hover = ((SolidColorBrush)link.Foreground).Color;
			await WindowHelper.WaitForIdle();
			await UITestHelper.WaitForRender(2);

			sut.InvalidateMeasure();
			mouse.MoveTo(WordCenter(sut, "select"));
			await WindowHelper.WaitForIdle();
			await UITestHelper.WaitForRender(2);

			Assert.AreEqual(0, await PixelsOf(sut, hover), $"the link no longer draws in its hover color {hover}");
			Assert.IsGreaterThan(0, await PixelsOf(sut, normal), $"the link draws in its normal color {normal}");
		}
		finally
		{
			await Cleanup();
		}
	}

	// A brush set on a run inside a span takes the same path as a link's state brush: the layout stays, and the bands that
	// hold the run draw it again in the new color.
	[TestMethod]
	[Timeout(60_000)]
	public async Task When_Span_Run_Foreground_Set_In_Banded_Text_Then_Drawn()
	{
		var textBlock = new TextBlock { FontSize = 16, Width = 300 };
		var run = new Run { Text = "WWWW" };
		for (var i = 0; i < 160; i++)
		{
			textBlock.Inlines.Add(i == 150 ? new Span { Inlines = { run } } : new Run { Text = $"WWWW {i}" });
			textBlock.Inlines.Add(new LineBreak());
		}
		var viewer = new ScrollViewer { Height = 300, Content = textBlock };

		try
		{
			await UITestHelper.Load(viewer);
			Assert.IsGreaterThan(0, textBlock.BandCountForTesting, "the text is banded");
			var rect = run.ContentStart!.GetCharacterRect(LogicalDirection.Forward);
			viewer.ChangeView(null, rect.Y - 100, null, disableAnimation: true);
			await WindowHelper.WaitForIdle();
			await UITestHelper.WaitForRender(2);

			run.Foreground = new SolidColorBrush(Microsoft.UI.Colors.Red);
			var measureDirty = textBlock.IsMeasureDirty;
			await WindowHelper.WaitForIdle();
			await UITestHelper.WaitForRender(2);
			var shot = await UITestHelper.ScreenShot(viewer);
			var red = 0;
			for (var y = 0; y < shot.Height; y++)
			{
				for (var x = 0; x < shot.Width; x++)
				{
					if (shot.GetPixel(x, y) == Microsoft.UI.Colors.Red)
					{
						red++;
					}
				}
			}

			Assert.IsFalse(measureDirty, "the brush doesn't lay the text out again");
			Assert.IsGreaterThan(0, red, "the run draws in its new color");
		}
		finally
		{
			await Cleanup();
		}
	}

	// The block's own Foreground keeps the layout too (CTextBlock::OnPropertySetImpl only re-renders), so a brush set during
	// a drag, with no layout pass before the next move, leaves that move's hit test on the text: the selection follows it.
	[TestMethod]
	[Timeout(60_000)]
	[DataRow(FlowDirection.LeftToRight)]
	[DataRow(FlowDirection.RightToLeft)]
	public async Task When_Foreground_Set_During_Drag_Then_Selection_Follows(FlowDirection flowDirection)
	{
		var sut = new TextBlock { Text = "select this text and more", FontSize = 24, FlowDirection = flowDirection, IsTextSelectionEnabled = true };

		try
		{
			await LoadBelowRoom(sut);
			using var mouse = InputInjector.TryCreate()!.GetMouse();
			mouse.MoveTo(WordCenter(sut, "this"));
			await WindowHelper.WaitForIdle();
			mouse.Press();
			mouse.MoveTo(WordCenter(sut, "text"));
			sut.Foreground = new SolidColorBrush(Microsoft.UI.Colors.Red);
			mouse.MoveTo(WordCenter(sut, "more"));
			mouse.Release();
			await WindowHelper.WaitForIdle();

			var selected = sut.SelectedText;
			StringAssert.Contains(selected, "text and m", "the selection runs from the press to the last move");
			Assert.IsFalse(selected.Contains("select"), $"and not back to the start: [{selected}]");
		}
		finally
		{
			await Cleanup();
		}
	}

	// The block's own Foreground reaches its runs in place: the layout stays, and the text draws in the new color. Cleared,
	// the runs go back to the inherited brush the same way.
	[TestMethod]
	[Timeout(60_000)]
	[DataRow("text")]
	[DataRow("runs")]
	[DataRow("cleared")]
	public async Task When_Foreground_Set_Then_Layout_Kept_And_Color_Drawn(string content)
	{
		var sut = new TextBlock { FontSize = 24 };
		if (content == "runs")
		{
			sut.Inlines.Add(new Run { Text = "select this " });
			sut.Inlines.Add(new Span { Inlines = { new Run { Text = "and more" } } });
		}
		else
		{
			sut.Text = "select this and more";
		}

		if (content == "cleared")
		{
			sut.Foreground = new SolidColorBrush(Microsoft.UI.Colors.Red);
		}

		try
		{
			await LoadBelowRoom(sut);
			await UITestHelper.WaitForRender(2);
			if (content == "cleared")
			{
				Assert.IsGreaterThan(0, await PixelsOf(sut, Microsoft.UI.Colors.Red), "the text draws in its local color first");
				sut.ClearValue(TextBlock.ForegroundProperty);
			}
			else
			{
				sut.Foreground = new SolidColorBrush(Microsoft.UI.Colors.Red);
			}

			var measureDirty = sut.IsMeasureDirty;
			await WindowHelper.WaitForIdle();
			await UITestHelper.WaitForRender(2);
			var red = await PixelsOf(sut, Microsoft.UI.Colors.Red);

			Assert.IsFalse(measureDirty, "the brush doesn't lay the text out again");
			if (content == "cleared")
			{
				Assert.AreEqual(0, red, "the text no longer draws in the color cleared");
			}
			else
			{
				Assert.IsGreaterThan(0, red, "the text draws in its new color");
			}
		}
		finally
		{
			await Cleanup();
		}
	}

	// A run with its own Foreground doesn't inherit the block's: the block's brush change repaints the others and leaves it.
	[TestMethod]
	[Timeout(60_000)]
	public async Task When_Foreground_Set_Then_Runs_With_Own_Brush_Kept()
	{
		var own = new Run { Text = "own color", Foreground = new SolidColorBrush(Microsoft.UI.Colors.Blue) };
		var sut = new TextBlock { FontSize = 24 };
		sut.Inlines.Add(new Run { Text = "inherited " });
		sut.Inlines.Add(own);

		try
		{
			await LoadBelowRoom(sut);
			await UITestHelper.WaitForRender(2);
			sut.Foreground = new SolidColorBrush(Microsoft.UI.Colors.Red);
			var measureDirty = sut.IsMeasureDirty;
			await WindowHelper.WaitForIdle();
			await UITestHelper.WaitForRender(2);

			Assert.IsFalse(measureDirty, "the brush doesn't lay the text out again");
			Assert.AreEqual(Microsoft.UI.Colors.Blue, ((SolidColorBrush)own.Foreground).Color, "the run keeps its own brush");
			Assert.IsGreaterThan(0, await PixelsOf(sut, Microsoft.UI.Colors.Red), "the other run draws in the block's new color");
			Assert.IsGreaterThan(0, await PixelsOf(sut, Microsoft.UI.Colors.Blue), "the run with its own brush still draws in it");
		}
		finally
		{
			await Cleanup();
		}
	}

	// The cancel handlers end the manager's press only for the pointer it came from (IsPressedBy): a touch canceled on the
	// block during a mouse drag leaves the drag going.
	[TestMethod]
	[Timeout(60_000)]
	[DataRow(false)]
	[DataRow(true)]
	public async Task When_Other_Pointer_Canceled_Then_Drag_Goes_On(bool richTextBlock)
	{
		var (sut, selectedText, _) = CreateTextOrRich("hello world again and more", richTextBlock);

		try
		{
			await LoadBelowRoom(sut);
			var bounds = sut.GetAbsoluteBounds();
			var y = bounds.Top + bounds.Height / 2;
			var injector = InputInjector.TryCreate()!;
			using var mouse = injector.GetMouse();
			mouse.MoveTo(new Point(bounds.Left + 4, y));
			await WindowHelper.WaitForIdle();
			mouse.Press();
			mouse.MoveTo(new Point(bounds.Left + 60, y));
			var before = selectedText();

			using (var finger = injector.GetFinger())
			{
				var touch = new Point(bounds.Left + 150, y);
				finger.Press(touch);
				var cancel = Finger.GetRelease(42, touch);
				var cancelInfo = cancel.PointerInfo;
				cancelInfo.PointerOptions = InjectedInputPointerOptions.Canceled;
				cancel.PointerInfo = cancelInfo;
				injector.InjectTouchInput(new[] { cancel });
			}

			mouse.MoveTo(new Point(bounds.Left + 220, y));
			mouse.Release();
			await WindowHelper.WaitForIdle();

			Assert.IsGreaterThan(0, before.Length, "the drag selected text before the cancel");
			Assert.IsGreaterThan(before.Length, selectedText().Length, $"the drag went on after the other pointer's cancel: [{before}] -> [{selectedText()}]");
		}
		finally
		{
			await Cleanup();
		}
	}

	private static (TextBlock, Hyperlink) CreateLinkBlock(FlowDirection flowDirection)
	{
		var link = new Hyperlink { Inlines = { new Run { Text = "link" } } };
		var sut = new TextBlock { FontSize = 24, FlowDirection = flowDirection };
		sut.Inlines.Add(new Run { Text = "select this " });
		sut.Inlines.Add(link);
		return (sut, link);
	}

	// Pixels of exactly this color in the element.
	private static async Task<int> PixelsOf(FrameworkElement element, global::Windows.UI.Color color)
	{
		var shot = await UITestHelper.ScreenShot(element);
		var count = 0;
		for (var y = 0; y < shot.Height; y++)
		{
			for (var x = 0; x < shot.Width; x++)
			{
				if (shot.GetPixel(x, y) == color)
				{
					count++;
				}
			}
		}

		return count;
	}

	private static (FrameworkElement Element, Func<string> SelectedText, Action<bool> SetSelectable) CreateTextOrRich(string text, bool richTextBlock)
	{
		if (richTextBlock)
		{
			var rtb = new RichTextBlock { FontSize = 24, IsTextSelectionEnabled = true };
			rtb.Blocks.Add(new Paragraph { Inlines = { new Run { Text = text } } });
			return (rtb, () => rtb.SelectedText, value => rtb.IsTextSelectionEnabled = value);
		}

		var tb = new TextBlock { Text = text, FontSize = 24, IsTextSelectionEnabled = true };
		return (tb, () => tb.SelectedText, value => tb.IsTextSelectionEnabled = value);
	}

	private static (TextBlock, Flyout) CreateWithFlyout(string text, FlowDirection flowDirection)
	{
		var flyout = new Flyout { Content = new Border { Width = 60, Height = 20 } };
		var sut = new TextBlock { Text = text, FontSize = 24, FlowDirection = flowDirection, IsTextSelectionEnabled = true, SelectionFlyout = flyout };
		return (sut, flyout);
	}

	// Room above the element for the flyout, which opens above the selection, so it never covers the next tap.
	private static async Task LoadBelowRoom(FrameworkElement element)
	{
		element.HorizontalAlignment = HorizontalAlignment.Left;
		await UITestHelper.Load(new StackPanel { Children = { new Border { Height = 120 }, element } }, _ => element.IsLoaded && element.ActualWidth > 0);
		await WindowHelper.WaitForIdle();
	}

	private static InjectedInputKeyboardInfo Key(VirtualKey key, InjectedInputKeyOptions options = InjectedInputKeyOptions.None)
		=> new() { VirtualKey = (ushort)key, KeyOptions = options };

	private static InjectedInputKeyboardInfo KeyUp(VirtualKey key) => Key(key, InjectedInputKeyOptions.KeyUp);

	// Each tap with its own injector, so two taps a moment apart aren't a double-tap.
	private static void Tap(Point point)
	{
		using var finger = InputInjector.TryCreate()!.GetFinger();
		finger.Press(point);
		finger.Release();
	}

	private static Rect TextBounds(TextBlock textBlock, int start, int end)
		=> textBlock.TransformToVisual(null).TransformBounds(textBlock.LayoutView.GetRangeBounds(start, end));

	private static Point WordCenter(TextBlock textBlock, string word)
	{
		var start = textBlock.Text.IndexOf(word, StringComparison.Ordinal);
		Assert.IsTrue(start >= 0, $"'{word}' isn't in '{textBlock.Text}'");
		return TextBounds(textBlock, start, start + word.Length).GetCenter();
	}

	private static async Task Cleanup()
	{
		VisualTreeHelper.CloseAllPopups(WindowHelper.XamlRoot);
		WindowHelper.WindowContent = null;
		await WindowHelper.WaitForIdle();
	}
}
#endif
