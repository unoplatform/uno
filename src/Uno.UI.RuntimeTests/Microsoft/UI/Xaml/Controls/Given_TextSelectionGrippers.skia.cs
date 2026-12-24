using System;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.UI;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Documents;
using Microsoft.UI.Xaml.Documents.BlockLayout;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Internal;
using Microsoft.UI.Xaml.Media;
using Uno.UI.DevTools.Input;
using Uno.UI.RuntimeTests.Helpers;
using Windows.Foundation;
using Windows.UI;
using Windows.UI.Input.Preview.Injection;
using static Private.Infrastructure.TestServices;

#nullable enable

namespace Uno.UI.RuntimeTests.Tests.Windows_UI_Xaml_Controls;

[TestClass]
[RunsOnUIThread]
[PlatformSensitive]
public class Given_TextSelectionGrippers
{
	// A touch tap selects a word of a RichTextBlock, which shows two handles, each under its end of the highlight.
	[TestMethod]
	[Timeout(120_000)]
	[RequiresScaling(1f)]
	[DataRow("hello world again", FlowDirection.LeftToRight, "world")]
	[DataRow("שלום עולם שוב", FlowDirection.RightToLeft, "עולם")]
	[DataRow("שלום עולם שוב", FlowDirection.LeftToRight, "עולם")]
	[DataRow("مرحبا hello عالم", FlowDirection.RightToLeft, "hello")]
	public async Task When_RichTextBlock_Touch_Selection_Shows_Grippers(string text, FlowDirection flowDirection, string word)
	{
		var sut = CreateRichTextBlock(text, flowDirection, width: 300);
		var host = CreateWhiteHost(sut);

		try
		{
			await UITestHelper.Load(host);
			var ink = await GetColorBounds(host, Colors.Red);
			using (var finger = InputInjector.TryCreate()!.GetFinger())
			{
				finger.Press(new Point(ink.X + ink.Width / 2, ink.Y + ink.Height / 2));
				finger.Release();
			}
			await WindowHelper.WaitForIdle();

			Assert.AreEqual(word, sut.SelectedText.Trim(), "the tap selects the word under it");
			await WaitForGrippers(sut);
			await AssertGrippersOnHighlight(host, sut.SelectionGrippersForTesting!.Value);
		}
		finally
		{
			await Cleanup();
		}
	}

	// Dragging the end handle from the RichTextBlock onto its overflow page extends the selection across both.
	[TestMethod]
	[Timeout(120_000)]
	[RequiresScaling(1f)]
	[DataRow("alpha bravo charlie", "delta echo foxtrot", FlowDirection.LeftToRight)]
	[DataRow("אלף בית גימל", "דלת הא וו", FlowDirection.RightToLeft)]
	[DataRow("مرحبا alpha عالم", "سلام bravo نور", FlowDirection.RightToLeft)]
	public async Task When_Gripper_Dragged_Into_Overflow_Column(string first, string second, FlowDirection flowDirection)
	{
		var (master, overflow, host) = CreateMasterAndOverflow(first, second, flowDirection);

		try
		{
			await UITestHelper.Load(host);
			Assert.IsTrue(master.HasOverflowContent, "the second paragraph lands on the overflow page");

			var masterInk = await GetColorBounds(master, Colors.Red);
			var overflowInk = await GetColorBounds(overflow, Colors.Red);
			var injector = InputInjector.TryCreate()!;
			using (var finger = injector.GetFinger())
			{
				finger.Press(new Point(masterInk.X + masterInk.Width / 2, masterInk.Y + masterInk.Height / 2));
				finger.Release();
			}
			await WindowHelper.WaitForIdle();
			await WaitForGrippers(master);
			var selectedWord = master.SelectedText.Trim();
			Assert.IsTrue(first.Contains(selectedWord) && selectedWord.Length > 0, $"the tap selects a word of the first paragraph ({selectedWord})");

			var grippers = master.SelectionGrippersForTesting!.Value;
			var endThumb = EndThumbOf(grippers);
			// The finger holds the thumb below the caret line: move it so that line lands on the overflow page's
			// line, just past its far end in the reading direction.
			var end = grippers.end.GetAbsoluteBounds();
			var grab = endThumb.Y - (end.Y + (end.Height - CaretWithStemAndThumb.ThumbSize) / 2);
			var target = new Point(
				flowDirection == FlowDirection.LeftToRight ? overflowInk.Right + 8 : overflowInk.Left - 8,
				overflowInk.Y + overflowInk.Height / 2 + grab);
			using (var finger = injector.GetFinger())
			{
				finger.Press(endThumb);
				finger.MoveTo(target, steps: 20, stepOffsetInMilliseconds: 20);
				finger.Release();
			}
			await WindowHelper.WaitForIdle();
			await UITestHelper.WaitForRender();

			var selected = master.SelectedText;
			Assert.IsTrue(selected.Contains(selectedWord) && selected.Contains(second), $"the selection spans the master and the overflow page: '{selected}'");
			var endAfter = master.SelectionGrippersForTesting!.Value.end.GetAbsoluteBounds();
			Assert.IsTrue(
				overflow.GetAbsoluteBounds().Contains(new Point(endAfter.X + endAfter.Width / 2, endAfter.Y + 2)),
				$"the end handle ({endAfter}) stands on the overflow page ({overflow.GetAbsoluteBounds()})");
		}
		finally
		{
			await Cleanup();
		}
	}

	// Each drag step that changes the selection raises one SelectionChanged; steps that don't change it raise none.
	[TestMethod]
	[Timeout(120_000)]
	[DataRow("one two three four five six", FlowDirection.LeftToRight)]
	[DataRow("אחת שתיים שלוש ארבע חמש שש", FlowDirection.RightToLeft)]
	[DataRow("واحد two ثلاثة four خمسة", FlowDirection.RightToLeft)]
	public async Task When_Gripper_Drag_Raises_SelectionChanged(string text, FlowDirection flowDirection)
	{
		var sut = CreateRichTextBlock(text, flowDirection, width: 400);
		var host = CreateWhiteHost(sut);

		try
		{
			await UITestHelper.Load(host);
			var ink = await GetColorBounds(host, Colors.Red);
			var injector = InputInjector.TryCreate()!;
			using (var finger = injector.GetFinger())
			{
				// The first word in reading order.
				finger.Press(new Point(flowDirection == FlowDirection.LeftToRight ? ink.Left + 10 : ink.Right - 10, ink.Y + ink.Height / 2));
				finger.Release();
			}
			await WindowHelper.WaitForIdle();
			await WaitForGrippers(sut);

			var seen = new System.Collections.Generic.List<string>();
			sut.SelectionChanged += (_, _) => seen.Add(sut.SelectedText);

			var grippers = sut.SelectionGrippersForTesting!.Value;
			var endThumb = EndThumbOf(grippers);
			var dx = flowDirection == FlowDirection.LeftToRight ? ink.Right - endThumb.X - 2 : ink.Left - endThumb.X + 2;
			using (var finger = injector.GetFinger())
			{
				finger.Press(endThumb);
				finger.MoveBy(dx, 0, steps: 30, stepOffsetInMilliseconds: 10);
				finger.Release();
			}
			await WindowHelper.WaitForIdle();

			Assert.IsTrue(seen.Count > 1, $"the drag changes the selection several times ({seen.Count})");
			for (var i = 1; i < seen.Count; i++)
			{
				Assert.AreNotEqual(seen[i - 1], seen[i], $"SelectionChanged raised twice for one selection: [{string.Join("|", seen)}]");
			}
			Assert.AreEqual(sut.SelectedText, seen[^1], "the last event reports the final selection");
			Assert.AreEqual(text, sut.SelectedText.Trim(), "the drag to the far end selects to the end of the text");
		}
		finally
		{
			await Cleanup();
		}
	}

	// The handles follow the selection when a relayout moves it.
	[TestMethod]
	[Timeout(120_000)]
	[RequiresScaling(1f)]
	[DataRow("alpha bravo charlie delta", FlowDirection.LeftToRight)]
	[DataRow("אלף בית גימל דלת", FlowDirection.RightToLeft)]
	[DataRow("مرحبا bravo عالم delta", FlowDirection.RightToLeft)]
	public async Task When_Grippers_Follow_Relayout(string text, FlowDirection flowDirection)
	{
		var sut = CreateRichTextBlock(text, flowDirection, width: 400);
		var host = CreateWhiteHost(sut);

		try
		{
			await UITestHelper.Load(host);
			var ink = await GetColorBounds(host, Colors.Red);
			using (var finger = InputInjector.TryCreate()!.GetFinger())
			{
				// The last word in reading order.
				var x = flowDirection == FlowDirection.LeftToRight ? ink.Right - 10 : ink.Left + 10;
				finger.Press(new Point(x, ink.Y + ink.Height / 2));
				finger.Release();
			}
			await WindowHelper.WaitForIdle();
			await WaitForGrippers(sut);
			var before = sut.SelectionGrippersForTesting!.Value.start.GetAbsoluteBounds();

			// Narrow enough to wrap the selected word onto a second line.
			sut.Width = ink.Width * 0.75;
			await WindowHelper.WaitForIdle();
			await UITestHelper.WaitForRender();
			await UITestHelper.WaitForRender();

			var after = sut.SelectionGrippersForTesting!.Value.start.GetAbsoluteBounds();
			Assert.IsTrue(after.Y > before.Y + 10, $"the start handle moves down with its word ({before} -> {after})");
			await AssertGrippersOnHighlight(host, sut.SelectionGrippersForTesting!.Value);
		}
		finally
		{
			await Cleanup();
		}
	}

	// A touch tap on a word that an overflow page draws selects it, and the handles stand on that page, as on the master.
	// The paragraph wraps from the master onto the overflow page.
	[TestMethod]
	[Timeout(120_000)]
	[RequiresScaling(1f)]
	[DataRow("alpha bravo charlie", "delta echo foxtrot", FlowDirection.LeftToRight)]
	[DataRow("אלף בית גימל", "דלת הא וו זין חית", FlowDirection.RightToLeft)]
	[DataRow("مرحبا alpha عالم", "سلام bravo نور", FlowDirection.RightToLeft)]
	public async Task When_Overflow_Touch_Selection_Shows_Grippers(string first, string second, FlowDirection flowDirection)
	{
		var (master, overflow, host) = CreateMasterAndOverflow(first + " " + second, null, flowDirection);

		try
		{
			await UITestHelper.Load(host);
			Assert.IsTrue(master.HasOverflowContent, "the paragraph wraps onto the overflow page");

			var overflowInk = await GetColorBounds(overflow, Colors.Red);
			using (var finger = InputInjector.TryCreate()!.GetFinger())
			{
				finger.Press(new Point(overflowInk.X + overflowInk.Width / 2, overflowInk.Y + overflowInk.Height / 2));
				finger.Release();
			}
			await WindowHelper.WaitForIdle();

			var selectedWord = master.SelectedText.Trim();
			Assert.IsTrue((first + " " + second).Split(' ').Contains(selectedWord), $"the tap selects a whole word ({selectedWord})");
			await WaitForGrippers(master);
			var grippers = master.SelectionGrippersForTesting!.Value;
			var page = overflow.GetAbsoluteBounds();
			foreach (var handle in new[] { grippers.start, grippers.end })
			{
				var b = handle.GetAbsoluteBounds();
				Assert.IsTrue(page.Contains(new Point(b.X + b.Width / 2, b.Y + 2)), $"the handle ({b}) stands on the overflow page ({page})");
			}
			await AssertGrippersOnHighlight(host, grippers);
		}
		finally
		{
			await Cleanup();
		}
	}

	// A touch tap on an overflow page that closes the selection flyout without changing the selection only closes it, as the
	// same tap on the master does: a transient flyout passes the press that closes it on to the page.
	[TestMethod]
	[Timeout(120_000)]
	[RequiresScaling(1f)]
	[DataRow("alpha bravo charlie delta echo foxtrot", FlowDirection.LeftToRight)]
	[DataRow("אחת שתיים שלוש ארבע חמש שש שבע", FlowDirection.RightToLeft)]
	[DataRow("واحد two ثلاثة four خمسة six", FlowDirection.RightToLeft)]
	public async Task When_Overflow_Tap_On_Selection_Closes_Flyout(string text, FlowDirection flowDirection)
	{
		var flyout = new Flyout { Content = new Border { Width = 60, Height = 20 } };
		var (master, overflow, host) = CreateMasterAndOverflow(text, null, flowDirection);
		var presses = 0;
		overflow.AddHandler(UIElement.PointerPressedEvent, new PointerEventHandler((_, _) => presses++), handledEventsToo: true);
		master.SelectionFlyout = flyout;
		// Room above the overflow page for the flyout, which opens above the selection.
		host.Margin = new Thickness(0, 120, 0, 0);

		try
		{
			await UITestHelper.Load(host);
			Assert.IsTrue(master.HasOverflowContent, "the paragraph wraps onto the overflow page");
			var ink = await GetColorBounds(overflow, Colors.Red);
			var point = new Point(flowDirection == FlowDirection.LeftToRight ? ink.Left + 10 : ink.Right - 10, ink.Y + ink.Height / 2);

			// Each tap with its own injector, so taps a moment apart don't count as a double tap.
			void Tap()
			{
				using var finger = InputInjector.TryCreate()!.GetFinger();
				finger.Press(point);
				finger.Release();
			}

			Tap();
			await WindowHelper.WaitFor(() => flyout.IsOpen, timeoutMS: 3000, message: "a tap on a word of the overflow page shows the selection flyout");
			var selected = master.SelectedText;

			await Task.Delay(600);
			Tap();
			await WindowHelper.WaitForIdle();
			await Task.Delay(300);
			await WindowHelper.WaitForIdle();

			Assert.AreEqual(2, presses, "the press that closes the flyout reaches the overflow page");
			Assert.IsFalse(flyout.IsOpen, "the tap that closed the flyout doesn't show it again");
			Assert.AreEqual(selected, master.SelectedText, "the tap keeps the selection");
		}
		finally
		{
			flyout.Hide();
			await Cleanup();
		}
	}

	// After a tap on an overflow page's selection closes the selection flyout, a tap on a handle shows it again and keeps
	// the selection, as a handle tap does on the master.
	[TestMethod]
	[Timeout(120_000)]
	[RequiresScaling(1f)]
	[DataRow("alpha bravo charlie delta echo foxtrot", FlowDirection.LeftToRight)]
	[DataRow("אחת שתיים שלוש ארבע חמש שש שבע", FlowDirection.RightToLeft)]
	[DataRow("واحد two ثلاثة four خمسة six", FlowDirection.RightToLeft)]
	public async Task When_Overflow_Selection_Tap_Then_Gripper_Tap_Shows_Flyout(string text, FlowDirection flowDirection)
	{
		var flyout = new Flyout { Content = new Border { Width = 60, Height = 20 } };
		var (master, overflow, host) = CreateMasterAndOverflow(text, null, flowDirection);
		master.SelectionFlyout = flyout;
		// Room above the overflow page for the flyout, which opens above the selection.
		host.Margin = new Thickness(0, 120, 0, 0);

		try
		{
			await UITestHelper.Load(host);
			Assert.IsTrue(master.HasOverflowContent, "the paragraph wraps onto the overflow page");
			var ink = await GetColorBounds(overflow, Colors.Red);
			var word = new Point(flowDirection == FlowDirection.LeftToRight ? ink.Left + 10 : ink.Right - 10, ink.Y + ink.Height / 2);

			// Each tap with its own injector, so taps a moment apart don't count as a double tap.
			static void Tap(Point point)
			{
				using var finger = InputInjector.TryCreate()!.GetFinger();
				finger.Press(point);
				finger.Release();
			}

			Tap(word);
			await WindowHelper.WaitFor(() => flyout.IsOpen, timeoutMS: 3000, message: "a tap on a word of the overflow page shows the selection flyout");
			var selected = master.SelectedText;

			await Task.Delay(600);
			Tap(word);
			await WindowHelper.WaitForIdle();
			await Task.Delay(300);
			await WindowHelper.WaitForIdle();
			Assert.IsFalse(flyout.IsOpen, "the tap on the selection closes the flyout");
			await WaitForGrippers(master);

			await Task.Delay(600);
			Tap(EndThumbOf(master.SelectionGrippersForTesting!.Value));
			await WindowHelper.WaitFor(() => flyout.IsOpen, timeoutMS: 3000, message: "a tap on a handle shows the flyout again");
			Assert.AreEqual(selected, master.SelectedText, "the handle tap keeps the selection");
		}
		finally
		{
			flyout.Hide();
			await Cleanup();
		}
	}

	// A press on the selection while the selection flyout shows closes it, then turns into a ScrollViewer pan, so no release
	// reaches the RichTextBlock. A later tap on a handle shows the flyout again and keeps the selection, as after any
	// other gesture that keeps it.
	[TestMethod]
	[Timeout(120_000)]
	[RequiresScaling(1f)]
	public async Task When_Press_On_Selection_Pans_Then_Gripper_Tap_Shows_Flyout()
	{
		var flyout = new Flyout { Content = new Border { Width = 60, Height = 20 } };
		var sut = CreateRichTextBlock("hello uno world", FlowDirection.LeftToRight, width: 300);
		sut.SelectionFlyout = flyout;
		var host = CreateWhiteHost(sut);
		var scroller = CreatePanScroller(host);

		try
		{
			await UITestHelper.Load(scroller);
			var ink = await GetColorBounds(host, Colors.Red);
			var word = new Point(ink.X + 20, ink.Y + ink.Height / 2);

			Tap(word);
			await WindowHelper.WaitFor(() => flyout.IsOpen, timeoutMS: 3000, message: "a tap on a word shows the selection flyout");
			var selected = sut.SelectedText;
			Assert.AreEqual("hello", selected.Trim(), "the tap selects the word under it");

			await PanFrom(word, scroller);
			Assert.IsFalse(flyout.IsOpen, "the press closes the flyout");

			await TapEndGripperAfterScrollBack(sut, scroller);
			await WindowHelper.WaitFor(() => flyout.IsOpen, timeoutMS: 3000, message: "a tap on a handle after the pan shows the flyout");
			Assert.AreEqual(selected, sut.SelectedText, "the handle tap keeps the selection");
		}
		finally
		{
			flyout.Hide();
			await Cleanup();
		}
	}

	// The same with a selection that runs from the RichTextBlock onto its overflow page, whose end handle stands there.
	[TestMethod]
	[Timeout(120_000)]
	[RequiresScaling(1f)]
	public async Task When_Press_On_Selection_Pans_Then_Overflow_Gripper_Tap_Shows_Flyout()
	{
		var flyout = new Flyout { Content = new Border { Width = 60, Height = 20 } };
		var (master, overflow, host) = CreateMasterAndOverflow("alpha bravo charlie", "delta echo foxtrot", FlowDirection.LeftToRight);
		master.SelectionFlyout = flyout;
		var scroller = CreatePanScroller(host);

		try
		{
			await UITestHelper.Load(scroller);
			Assert.IsTrue(master.HasOverflowContent, "the second paragraph lands on the overflow page");
			var masterInk = await GetColorBounds(master, Colors.Red);
			var overflowInk = await GetColorBounds(overflow, Colors.Red);
			var word = new Point(masterInk.X + masterInk.Width / 2, masterInk.Y + masterInk.Height / 2);

			Tap(word);
			await WaitForGrippers(master);

			// Drag the end handle past the end of the overflow page's line, so the selection spans both.
			await Task.Delay(600);
			var grippers = master.SelectionGrippersForTesting!.Value;
			var endThumb = EndThumbOf(grippers);
			var end = grippers.end.GetAbsoluteBounds();
			var grab = endThumb.Y - (end.Y + (end.Height - CaretWithStemAndThumb.ThumbSize) / 2);
			using (var finger = InputInjector.TryCreate()!.GetFinger())
			{
				finger.Press(endThumb);
				finger.MoveTo(new Point(overflowInk.Right + 8, overflowInk.Y + overflowInk.Height / 2 + grab), steps: 20, stepOffsetInMilliseconds: 20);
				finger.Release();
			}
			await WindowHelper.WaitFor(() => flyout.IsOpen, timeoutMS: 3000, message: "the handle's release shows the selection flyout");
			var selected = master.SelectedText;
			Assert.IsTrue(selected.Contains("foxtrot"), $"the selection reaches the overflow page: '{selected}'");

			await PanFrom(word, scroller);
			Assert.IsFalse(flyout.IsOpen, "the press closes the flyout");

			var endAfter = await TapEndGripperAfterScrollBack(master, scroller);
			Assert.IsTrue(
				overflow.GetAbsoluteBounds().Contains(new Point(endAfter.X + endAfter.Width / 2, endAfter.Y + 2)),
				$"the tapped handle ({endAfter}) stands on the overflow page ({overflow.GetAbsoluteBounds()})");
			await WindowHelper.WaitFor(() => flyout.IsOpen, timeoutMS: 3000, message: "a tap on a handle after the pan shows the flyout");
			Assert.AreEqual(selected, master.SelectedText, "the handle tap keeps the selection");
		}
		finally
		{
			flyout.Hide();
			await Cleanup();
		}
	}

	// A touch tap on a link that an overflow page draws, while the handles show, clicks the link and keeps the selection:
	// the link takes the press, as CRichTextBlockOverflow::OnPointerPressed and OnTapped give it priority over selection.
	[TestMethod]
	[Timeout(120_000)]
	[RequiresScaling(1f)]
	[DataRow("alpha bravo", "CLICKME CLICKME", FlowDirection.LeftToRight)]
	[DataRow("אלף בית", "קישור קישור", FlowDirection.RightToLeft)]
	[DataRow("مرحبا alpha", "رابط link", FlowDirection.RightToLeft)]
	public async Task When_Overflow_Link_Tapped_With_Grippers(string text, string linkText, FlowDirection flowDirection)
	{
		var (master, overflow, host) = CreateMasterAndOverflow(text, null, flowDirection);
		var hyperlink = new Hyperlink { Foreground = new SolidColorBrush(Colors.Green) };
		hyperlink.Inlines.Add(new Run { Text = linkText });
		master.Blocks.Add(new Paragraph { Inlines = { hyperlink } });
		var clicks = 0;
		hyperlink.Click += (_, _) => clicks++;

		try
		{
			await UITestHelper.Load(host);
			Assert.IsTrue(master.HasOverflowContent, "the link lands on the overflow page");

			var ink = await GetColorBounds(master, Colors.Red);
			using (var finger = InputInjector.TryCreate()!.GetFinger())
			{
				finger.Press(new Point(ink.X + ink.Width / 4, ink.Y + ink.Height / 2));
				finger.Release();
			}
			await WaitForGrippers(master);
			var selected = master.SelectedText;
			Assert.AreNotEqual("", selected, "the tap on the master selects a word");

			// Apart from the first tap, so the two don't make a double tap.
			await Task.Delay(600);
			var link = await GetColorBounds(overflow, Colors.Green);
			using (var finger = InputInjector.TryCreate()!.GetFinger())
			{
				finger.Press(new Point(link.X + link.Width / 2, link.Y + link.Height / 2));
				finger.Release();
			}
			await WindowHelper.WaitForIdle();
			await Task.Delay(300);
			await WindowHelper.WaitForIdle();

			Assert.AreEqual(1, clicks, "the tap clicks the link");
			Assert.AreEqual(selected, master.SelectedText, "the tap on the link keeps the selection");
		}
		finally
		{
			await Cleanup();
		}
	}

	// A drag across an empty paragraph, which draws no character, keeps going: the held handle stays shown.
	[TestMethod]
	[Timeout(120_000)]
	[RequiresScaling(1f)]
	[DataRow("alpha bravo", "charlie delta", FlowDirection.LeftToRight)]
	[DataRow("אלף בית", "גימל דלת", FlowDirection.RightToLeft)]
	[DataRow("مرحبا alpha", "سلام bravo", FlowDirection.RightToLeft)]
	public async Task When_Gripper_Dragged_Across_Empty_Paragraph(string first, string last, FlowDirection flowDirection)
	{
		var sut = CreateRichTextBlock(first, flowDirection, width: 300);
		sut.Blocks.Add(new Paragraph());
		var lastParagraph = new Paragraph();
		lastParagraph.Inlines.Add(new Run { Text = last, Foreground = new SolidColorBrush(Colors.Green) });
		sut.Blocks.Add(lastParagraph);
		var host = CreateWhiteHost(sut);

		try
		{
			await UITestHelper.Load(host);
			var firstInk = await GetColorBounds(host, Colors.Red);
			var lastInk = await GetColorBounds(host, Colors.Green);
			var injector = InputInjector.TryCreate()!;
			using (var tap = injector.GetFinger())
			{
				tap.Press(new Point(flowDirection == FlowDirection.LeftToRight ? firstInk.Left + 10 : firstInk.Right - 10, firstInk.Y + firstInk.Height / 2));
				tap.Release();
			}
			await WindowHelper.WaitForIdle();
			await WaitForGrippers(sut);

			var endThumb = EndThumbOf(sut.SelectionGrippersForTesting!.Value);
			var lineStep = lastInk.Y - firstInk.Y;
			using (var finger = injector.GetFinger())
			{
				finger.Press(endThumb);
				// Down onto the empty paragraph's line, which sits half way between the two drawn ones.
				finger.MoveTo(new Point(endThumb.X, endThumb.Y + lineStep / 2), steps: 10, stepOffsetInMilliseconds: 20);
				await WindowHelper.WaitForIdle();
				var held = sut.SelectionGrippersForTesting!.Value.end;
				Assert.IsTrue(held.IsShowing && held.HasPointerCapture, "the held handle stays shown on the empty paragraph");

				var farEnd = flowDirection == FlowDirection.LeftToRight ? lastInk.Right + 8 : lastInk.Left - 8;
				finger.MoveTo(new Point(farEnd, endThumb.Y + lineStep), steps: 10, stepOffsetInMilliseconds: 20);
				finger.Release();
			}
			await WindowHelper.WaitForIdle();

			Assert.IsTrue(sut.SelectedText.Contains(last), $"the drag reaches the last paragraph: '{sut.SelectedText}'");
		}
		finally
		{
			await Cleanup();
		}
	}

	// A relayout while a handle is held (here a SelectionChanged handler that changes the width) doesn't end the drag.
	[TestMethod]
	[Timeout(120_000)]
	[RequiresScaling(1f)]
	[DataRow("one two three four five six", FlowDirection.LeftToRight)]
	[DataRow("אחת שתיים שלוש ארבע חמש שש", FlowDirection.RightToLeft)]
	[DataRow("واحد two ثلاثة four خمسة", FlowDirection.RightToLeft)]
	public async Task When_Gripper_Drag_Relayouts(string text, FlowDirection flowDirection)
	{
		var sut = CreateRichTextBlock(text, flowDirection, width: 400);
		var host = CreateWhiteHost(sut);

		try
		{
			await UITestHelper.Load(host);
			var ink = await GetColorBounds(host, Colors.Red);
			var injector = InputInjector.TryCreate()!;
			using (var tap = injector.GetFinger())
			{
				tap.Press(new Point(flowDirection == FlowDirection.LeftToRight ? ink.Left + 10 : ink.Right - 10, ink.Y + ink.Height / 2));
				tap.Release();
			}
			await WindowHelper.WaitForIdle();
			await WaitForGrippers(sut);

			// Each selection change changes the width: the handles follow the relayout and the drag goes on.
			sut.SelectionChanged += (_, _) => sut.Width = sut.Width == 400 ? 401 : 400;

			var endThumb = EndThumbOf(sut.SelectionGrippersForTesting!.Value);
			var farEnd = flowDirection == FlowDirection.LeftToRight ? ink.Right + 8 : ink.Left - 8;
			using (var finger = injector.GetFinger())
			{
				finger.Press(endThumb);
				finger.MoveTo(new Point((endThumb.X + farEnd) / 2, endThumb.Y), steps: 10, stepOffsetInMilliseconds: 20);
				await WindowHelper.WaitForIdle();
				var held = sut.SelectionGrippersForTesting!.Value.end;
				Assert.IsTrue(held.IsShowing && held.HasPointerCapture, "the held handle stays shown through the relayouts");

				finger.MoveTo(new Point(farEnd, endThumb.Y), steps: 10, stepOffsetInMilliseconds: 20);
				finger.Release();
			}
			await WindowHelper.WaitForIdle();

			Assert.AreEqual(text, sut.SelectedText.Trim(), "the drag reaches the end of the text");
		}
		finally
		{
			await Cleanup();
		}
	}

	// A selection that ends after a trailing LineBreak puts its end handle on the caret the layout gives that position: on
	// the text line, at the end of the text, as the break takes no room. WinUI's handle stands there too.
	[TestMethod]
	[Timeout(120_000)]
	[RequiresScaling(1f)]
	[DataRow("alpha bravo", FlowDirection.LeftToRight)]
	[DataRow("אלף בית", FlowDirection.RightToLeft)]
	[DataRow("مرحبا alpha", FlowDirection.RightToLeft)]
	public async Task When_Selection_Ends_At_Trailing_LineBreak(string text, FlowDirection flowDirection)
	{
		var sut = CreateRichTextBlock(text, flowDirection, width: 300);
		((Paragraph)sut.Blocks[0]).Inlines.Add(new LineBreak());

		await SelectToEnd(sut, text, (end, ink) =>
		{
			var view = sut.GetSingleElementTextView()!;
			var caret = GetCaret(sut, view.GetContentStartPosition() + view.GetContentLength(), TextGravity.LineBackwardCharacterBackward);
			AssertStandsOnCaret(end, caret, "end");
			Assert.IsTrue(caret.Top < ink.Bottom, $"the caret ({caret}) is on the text line ({ink})");
			var textEnd = flowDirection == FlowDirection.LeftToRight ? ink.Right : ink.Left;
			// The ink stops short of the advance by the last glyph's side bearing.
			Assert.AreEqual(textEnd, caret.X, 4, $"the caret ({caret}) stands at the end of the text ({ink})");
		});
	}

	// A selection that ends in an empty last paragraph puts its end handle where that paragraph's empty line starts,
	// where the layout places the caret for that position.
	[TestMethod]
	[Timeout(120_000)]
	[RequiresScaling(1f)]
	[DataRow("alpha bravo", FlowDirection.LeftToRight)]
	[DataRow("אלף בית", FlowDirection.RightToLeft)]
	[DataRow("مرحبا alpha", FlowDirection.RightToLeft)]
	public async Task When_Selection_Ends_In_Empty_Last_Paragraph(string text, FlowDirection flowDirection)
	{
		var sut = CreateRichTextBlock(text, flowDirection, width: 300);
		sut.Blocks.Add(new Paragraph());

		await SelectToEnd(sut, text, (end, ink) =>
		{
			var lineStart = flowDirection == FlowDirection.LeftToRight ? ink.Left : ink.Right;
			Assert.AreEqual(lineStart, end.X + end.Width / 2, 4, $"the end handle ({end}) stands where the empty line starts, below the text ({ink})");
			Assert.IsTrue(end.Top > ink.Bottom - 2, $"the end handle ({end}) stands on the line below the text ({ink})");
		});
	}

	// A selection that starts at a paragraph's end puts its start handle on the caret the layout gives that position. Uno's
	// layout puts that caret at the start of the next paragraph's line; WinUI's lines hold the paragraph's terminator, so
	// its caret stays after the paragraph's text.
	[TestMethod]
	[Timeout(120_000)]
	[RequiresScaling(1f)]
	[DataRow("alpha bravo", "charlie delta", FlowDirection.LeftToRight)]
	[DataRow("אלף בית", "גימל דלת", FlowDirection.RightToLeft)]
	[DataRow("مرحبا alpha", "سلام bravo", FlowDirection.RightToLeft)]
	public async Task When_Selection_Starts_At_Paragraph_End(string first, string second, FlowDirection flowDirection)
	{
		var sut = CreateRichTextBlock(first, flowDirection, width: 300);
		// Drawn in black, so that the red ink is the first paragraph's alone.
		var paragraph = new Paragraph { Foreground = new SolidColorBrush(Colors.Black) };
		paragraph.Inlines.Add(new Run { Text = second });
		sut.Blocks.Add(paragraph);

		await TapThenSelect(sut, () => sut.Select(((Paragraph)sut.Blocks[0]).ContentEnd!, paragraph.ContentEnd!), (grippers, ink) =>
		{
			GetSelectionOffsets(sut, out var startOffset, out _);
			var caret = GetCaret(sut, startOffset, TextGravity.LineForwardCharacterForward);
			AssertStandsOnCaret(grippers.start.GetAbsoluteBounds(), caret, "start");
			Assert.IsTrue(caret.Top > ink.Bottom - 2, $"the caret ({caret}) is on the second paragraph's line, below the first's text ({ink})");
		});
	}

	// A selection that ends after an InlineUIContainer alone on its line reaches past the last position the layout gives
	// a caret, so its end handle stands on that position's caret. Uno's layout gives the object no caret: that position is
	// the one after the line break, on the text line. WinUI's end handle stands after the object.
	[TestMethod]
	[Timeout(120_000)]
	[RequiresScaling(1f)]
	[DataRow("alpha bravo", FlowDirection.LeftToRight)]
	[DataRow("אלף בית", FlowDirection.RightToLeft)]
	[DataRow("مرحبا alpha", FlowDirection.RightToLeft)]
	public async Task When_Selection_Ends_After_InlineUIContainer(string text, FlowDirection flowDirection)
	{
		var sut = CreateRichTextBlock(text, flowDirection, width: 300);
		var paragraph = (Paragraph)sut.Blocks[0];
		var box = new Border { Width = 40, Height = 40, Background = new SolidColorBrush(Colors.Green) };
		paragraph.Inlines.Add(new LineBreak());
		paragraph.Inlines.Add(new InlineUIContainer { Child = box });

		await TapThenSelect(sut, () => sut.SelectAll(), (grippers, ink) =>
		{
			var view = sut.GetSingleElementTextView()!;
			var position = view.GetContentStartPosition() + view.GetContentLength();
			while (position > view.GetContentStartPosition() && GetCaret(sut, position, TextGravity.LineBackwardCharacterBackward).Height == 0)
			{
				position--;
			}

			var caret = GetCaret(sut, position, TextGravity.LineBackwardCharacterBackward);
			Assert.IsTrue(caret.Height > 0, "the layout gives a caret to a position before the object");
			AssertStandsOnCaret(grippers.end.GetAbsoluteBounds(), caret, "end");
			Assert.IsTrue(caret.Bottom < box.GetAbsoluteBounds().Top + 1, $"the caret ({caret}) is on the text line, above the object ({box.GetAbsoluteBounds()})");
		});
	}

	// When a flyout that took the focus closes and the focus can't return to the RichTextBlock (here it was collapsed
	// meanwhile), the RichTextBlock stops showing its selection, as WinUI's TextControlFlyout::OnClosed does through
	// ForceFocusLoss.
	[TestMethod]
	[Timeout(120_000)]
	[RequiresScaling(1f)]
	public async Task When_Flyout_Closes_With_Focus_Elsewhere_Selection_Hides()
	{
		var sut = CreateRichTextBlock("alpha bravo charlie", FlowDirection.LeftToRight, width: 300);
		var flyout = new MenuFlyout { Items = { new MenuFlyoutItem { Text = "Item" } } };
		sut.ContextFlyout = flyout;
		var elsewhere = new Button { Content = "Elsewhere" };
		var host = CreateWhiteHost(new StackPanel { Children = { sut, elsewhere } });

		try
		{
			await UITestHelper.Load(host);
			sut.Focus(FocusState.Programmatic);
			sut.SelectAll();
			await WindowHelper.WaitForIdle();
			Assert.IsTrue(await HasColor(host, Colors.Blue), "the focused RichTextBlock shows its selection");

			TextControlFlyoutHelper.ShowAt(flyout, sut, new Point(10, 10), FlyoutShowMode.Standard);
			await WindowHelper.WaitFor(() => flyout.IsOpen, message: "the flyout opens");
			await WindowHelper.WaitFor(
				() => FocusManager.GetFocusedElement(WindowHelper.XamlRoot) is MenuFlyoutItem or MenuFlyoutPresenter,
				message: "the flyout takes the focus");
			Assert.IsTrue(await HasColor(host, Colors.Blue), "the selection stays shown while the flyout has the focus");

			sut.Visibility = Visibility.Collapsed;
			elsewhere.Focus(FocusState.Programmatic);
			TextControlFlyoutHelper.CloseIfOpen(flyout);
			await WindowHelper.WaitFor(() => !flyout.IsOpen, message: "the flyout closes");
			await WindowHelper.WaitForIdle();
			sut.Visibility = Visibility.Visible;
			await WindowHelper.WaitForIdle();
			Assert.AreNotSame(sut, FocusManager.GetFocusedElement(WindowHelper.XamlRoot), "the focus stays off the RichTextBlock");

			Assert.IsFalse(await HasColor(host, Colors.Blue), "the selection is hidden once the flyout closed with the focus elsewhere");
		}
		finally
		{
			await Cleanup();
		}
	}

	// A second finger touching the handle another finger is dragging neither takes the drag over nor ends it.
	[TestMethod]
	[Timeout(120_000)]
	[GitHubWorkItem("https://github.com/unoplatform/uno/issues/27174")]
	[DataRow("one two three four five six", FlowDirection.LeftToRight)]
	[DataRow("אחת שתיים שלוש ארבע חמש שש", FlowDirection.RightToLeft)]
	[DataRow("واحد two ثلاثة four خمسة", FlowDirection.RightToLeft)]
	public async Task When_Second_Finger_On_Dragged_Gripper(string text, FlowDirection flowDirection)
	{
		var sut = new TextBlock
		{
			Text = text,
			FontSize = 24,
			FlowDirection = flowDirection,
			IsTextSelectionEnabled = true,
			Foreground = new SolidColorBrush(Colors.Red),
		};
		var host = CreateWhiteHost(sut);

		try
		{
			await UITestHelper.Load(host);
			var ink = await GetColorBounds(host, Colors.Red);
			var injector = InputInjector.TryCreate()!;
			using (var tap = injector.GetFinger())
			{
				tap.Press(new Point(flowDirection == FlowDirection.LeftToRight ? ink.Left + 10 : ink.Right - 10, ink.Y + ink.Height / 2));
				tap.Release();
			}
			await WindowHelper.WaitForIdle();
			await WindowHelper.WaitFor(() => sut.SelectionGrippersForTesting is { } g && g.end.IsShowing, message: "the handles show");
			var first = sut.SelectedText;

			var endThumb = EndThumbOf(sut.SelectionGrippersForTesting!.Value);
			var farEnd = flowDirection == FlowDirection.LeftToRight ? ink.Right - 2 : ink.Left + 2;
			using var fingerA = injector.GetFinger(id: 1);
			using var fingerB = injector.GetFinger(id: 2);
			fingerA.Press(endThumb);
			fingerA.MoveTo(new Point((endThumb.X + farEnd) / 2, endThumb.Y), steps: 10, stepOffsetInMilliseconds: 10);
			await WindowHelper.WaitForIdle();
			var middle = sut.SelectionGrippersForTesting!.Value.end.GetAbsoluteBounds();

			// Finger B lands on the handle finger A holds, and lifts.
			fingerB.Press(new Point(middle.X + middle.Width / 2, middle.Bottom - CaretWithStemAndThumb.ThumbSize / 2));
			fingerB.Release();
			await WindowHelper.WaitForIdle();

			fingerA.MoveTo(new Point(farEnd, endThumb.Y), steps: 10, stepOffsetInMilliseconds: 10);
			fingerA.Release();
			await WindowHelper.WaitForIdle();

			Assert.AreNotEqual(first, sut.SelectedText, "finger A's drag moved the selection");
			Assert.AreEqual(text, sut.SelectedText.Trim(), "finger A keeps dragging after finger B lifts, to the end of the text");
		}
		finally
		{
			await Cleanup();
		}
	}

	// Room above the content for the selection flyout, which opens above the selection, and below it for a pan.
	private static ScrollViewer CreatePanScroller(UIElement content) => new()
	{
		Width = 400,
		Height = 400,
		HorizontalAlignment = HorizontalAlignment.Left,
		VerticalAlignment = VerticalAlignment.Top,
		Background = new SolidColorBrush(Colors.White),
		Content = new StackPanel { Children = { new Border { Height = 120 }, content, new Border { Height = 1500 } } },
	};

	// A tap with its own injector, so taps a moment apart don't count as a double tap.
	private static void Tap(Point point)
	{
		using var finger = InputInjector.TryCreate()!.GetFinger();
		finger.Press(point);
		finger.Release();
	}

	// A press at the point that turns into a pan of the scroller.
	private static async Task PanFrom(Point point, ScrollViewer scroller)
	{
		await Task.Delay(600);
		using (var finger = InputInjector.TryCreate()!.GetFinger())
		{
			finger.Press(point);
			finger.MoveBy(0, -150, steps: 15, stepOffsetInMilliseconds: 20);
			finger.Release();
		}
		await WindowHelper.WaitForIdle();
		Assert.IsTrue(scroller.VerticalOffset > 50, $"the finger pans the ScrollViewer ({scroller.VerticalOffset})");
	}

	// Scrolls back to the top, then taps the end handle's thumb; returns the handle's bounds.
	private static async Task<Rect> TapEndGripperAfterScrollBack(RichTextBlock sut, ScrollViewer scroller)
	{
		scroller.ChangeView(null, 0, null, disableAnimation: true);
		await WindowHelper.WaitForIdle();
		await WaitForGrippers(sut);
		await Task.Delay(600);
		var grippers = sut.SelectionGrippersForTesting!.Value;
		var end = grippers.end.GetAbsoluteBounds();
		Tap(EndThumbOf(grippers));
		return end;
	}

	private static RichTextBlock CreateRichTextBlock(string text, FlowDirection flowDirection, double width)
	{
		var sut = new RichTextBlock
		{
			Width = width,
			FontSize = 24,
			FlowDirection = flowDirection,
			IsTextSelectionEnabled = true,
			Foreground = new SolidColorBrush(Colors.Red),
			SelectionHighlightColor = new SolidColorBrush(Colors.Blue),
		};
		var paragraph = new Paragraph();
		paragraph.Inlines.Add(new Run { Text = text });
		sut.Blocks.Add(paragraph);
		return sut;
	}

	// The master draws one line; the rest, a second paragraph when given one, goes to the overflow page.
	private static (RichTextBlock master, RichTextBlockOverflow overflow, Border host) CreateMasterAndOverflow(string first, string? second, FlowDirection flowDirection)
	{
		var master = CreateRichTextBlock(first, flowDirection, width: 260);
		master.MaxLines = 1;
		if (second is not null)
		{
			var paragraph = new Paragraph();
			paragraph.Inlines.Add(new Run { Text = second });
			master.Blocks.Add(paragraph);
		}
		var overflow = new RichTextBlockOverflow { Width = 260, Height = 60, FlowDirection = flowDirection, Margin = new Thickness(0, 30, 0, 0) };
		master.OverflowContentTarget = overflow;
		return (master, overflow, CreateWhiteHost(new StackPanel { FlowDirection = flowDirection, Children = { master, overflow } }));
	}

	// The caret the layout gives a position of a single-page RichTextBlock, in window coordinates.
	private static Rect GetCaret(RichTextBlock sut, uint position, TextGravity gravity)
	{
		sut.GetSingleElementTextView()!.TextPositionToPixelPosition(position, gravity, out var x, out _, out _, out var lineTop, out var lineHeight, out _, out _);
		return sut.TransformToVisual(null).TransformBounds(new Rect(x, lineTop, 0, lineHeight));
	}

	private static void GetSelectionOffsets(RichTextBlock sut, out uint start, out uint end)
	{
		var selection = sut.GetSelectionManager()!.GetTextSelection()!;
		selection.GetStartTextPosition(out var startPosition);
		selection.GetEndTextPosition(out var endPosition);
		startPosition.GetOffset(out start);
		endPosition.GetOffset(out end);
	}

	// The handle's stem is centered on the caret and its thumb hangs from the caret's line.
	private static void AssertStandsOnCaret(Rect handle, Rect caret, string name)
	{
		Assert.AreEqual(caret.X, handle.X + handle.Width / 2, 1, $"the {name} handle ({handle}) stands on the caret ({caret})");
		Assert.AreEqual(caret.Bottom, handle.Bottom - CaretWithStemAndThumb.ThumbSize, 1, $"the {name} handle's thumb ({handle}) hangs from the caret ({caret})");
	}

	// Taps the first word to show the handles, changes the selection from code, shows the handles again, and hands them
	// and the text's ink to the caller's placement check.
	private static async Task TapThenSelect(RichTextBlock sut, Action select, Action<(CaretWithStemAndThumb start, CaretWithStemAndThumb end), Rect> assertPlacement)
	{
		var host = CreateWhiteHost(sut);

		try
		{
			await UITestHelper.Load(host);
			var ink = await GetColorBounds(host, Colors.Red);
			using (var tap = InputInjector.TryCreate()!.GetFinger())
			{
				tap.Press(new Point(sut.FlowDirection == FlowDirection.LeftToRight ? ink.Left + 10 : ink.Right - 10, ink.Y + 10));
				tap.Release();
			}
			await WindowHelper.WaitForIdle();
			await WaitForGrippers(sut);

			// A selection set from code hides the handles, as in WinUI; show them on the new selection.
			select();
			sut.GetSelectionManager()!.ShowGrippers(fAnimate: false);
			await WindowHelper.WaitForIdle();
			await UITestHelper.WaitForRender();
			await WaitForGrippers(sut);
			assertPlacement(sut.SelectionGrippersForTesting!.Value, ink);
		}
		finally
		{
			await Cleanup();
		}
	}

	// Taps the first word, drags the end handle below the text, checks that both handles show, and hands the end
	// handle's bounds and the text's ink to the caller's placement check.
	private static async Task SelectToEnd(RichTextBlock sut, string text, Action<Rect, Rect> assertEndPlacement)
	{
		var host = CreateWhiteHost(sut);

		try
		{
			await UITestHelper.Load(host);
			var ink = await GetColorBounds(host, Colors.Red);
			var injector = InputInjector.TryCreate()!;
			using (var tap = injector.GetFinger())
			{
				tap.Press(new Point(sut.FlowDirection == FlowDirection.LeftToRight ? ink.Left + 10 : ink.Right - 10, ink.Y + ink.Height / 2));
				tap.Release();
			}
			await WindowHelper.WaitForIdle();
			await WaitForGrippers(sut);

			var endThumb = EndThumbOf(sut.SelectionGrippersForTesting!.Value);
			using (var finger = injector.GetFinger())
			{
				finger.Press(endThumb);
				finger.MoveTo(new Point(endThumb.X, endThumb.Y + 120), steps: 10, stepOffsetInMilliseconds: 20);
				finger.Release();
			}
			await WindowHelper.WaitForIdle();

			Assert.AreEqual(text, sut.SelectedText.Trim(), "the selection reaches the end of the content");
			await WaitForGrippers(sut);
			assertEndPlacement(sut.SelectionGrippersForTesting!.Value.end.GetAbsoluteBounds(), ink);
		}
		finally
		{
			await Cleanup();
		}
	}

	private static async Task<bool> HasColor(FrameworkElement element, Color color)
	{
		await UITestHelper.WaitForRender();
		var shot = await UITestHelper.ScreenShot(element);
		for (var y = 0; y < shot.Height; y++)
		{
			for (var x = 0; x < shot.Width; x++)
			{
				var pixel = shot.GetPixel(x, y);
				if (Math.Abs(pixel.R - color.R) <= 60 && Math.Abs(pixel.G - color.G) <= 60 && Math.Abs(pixel.B - color.B) <= 60)
				{
					return true;
				}
			}
		}

		return false;
	}

	private static Border CreateWhiteHost(UIElement child) => new()
	{
		Background = new SolidColorBrush(Colors.White),
		HorizontalAlignment = HorizontalAlignment.Left,
		VerticalAlignment = VerticalAlignment.Top,
		Padding = new Thickness(20),
		Child = child,
	};

	// The bounds of a color in window coordinates.
	private static async Task<Rect> GetColorBounds(FrameworkElement element, Color color)
	{
		await UITestHelper.WaitForRender();
		var shot = await UITestHelper.ScreenShot(element);
		var bounds = ImageAssert.GetColorBounds(shot, color, tolerance: 60);
		Assert.IsTrue(bounds.Width > 0, $"{color} is drawn on {element.GetType().Name}");
		// A shot includes the element's own right-to-left flip but not an inherited one. Every element measured here is
		// left-to-right or inherits its direction, so its transform maps the shot to the window.
		return element.TransformToVisual(null).TransformBounds(bounds);
	}

	private static async Task WaitForGrippers(RichTextBlock sut)
	{
		await WindowHelper.WaitFor(
			() => sut.SelectionGrippersForTesting is { } g && g.start.IsShowing && g.end.IsShowing,
			message: "both handles show");
		await WindowHelper.WaitForIdle();
		await UITestHelper.WaitForRender();
	}

	// Each handle's stem stands on one end of the highlight, its thumb below the highlight's line.
	private static async Task AssertGrippersOnHighlight(FrameworkElement host, (CaretWithStemAndThumb start, CaretWithStemAndThumb end) grippers)
	{
		var highlight = await GetColorBounds(host, Colors.Blue);
		var bounds = new[] { grippers.start.GetAbsoluteBounds(), grippers.end.GetAbsoluteBounds() };
		var xs = bounds.Select(b => b.X + b.Width / 2).OrderBy(x => x).ToArray();
		var values = $"highlight {highlight}, handles {bounds[0]} and {bounds[1]}";
		Assert.AreEqual(highlight.Left, xs[0], 2, "a handle on the highlight's left edge: " + values);
		Assert.AreEqual(highlight.Right, xs[1], 2, "a handle on the highlight's right edge: " + values);
		foreach (var b in bounds)
		{
			Assert.AreEqual(highlight.Bottom, b.Bottom - CaretWithStemAndThumb.ThumbSize, 3, "the thumb hangs just below the highlight's line: " + values);
		}
	}

	// Where a finger grabs the end handle's thumb.
	private static Point EndThumbOf((CaretWithStemAndThumb start, CaretWithStemAndThumb end) grippers)
	{
		var end = grippers.end.GetAbsoluteBounds();
		return new Point(end.X + end.Width / 2, end.Bottom - CaretWithStemAndThumb.ThumbSize / 2);
	}

	private static async Task Cleanup()
	{
		VisualTreeHelper.CloseAllPopups(WindowHelper.XamlRoot);
		WindowHelper.WindowContent = null;
		await WindowHelper.WaitForIdle();
	}
}
