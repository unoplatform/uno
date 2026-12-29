using System;
using System.Threading.Tasks;
using Microsoft.UI.Xaml;
using Uno.UI.RuntimeTests.Helpers;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Documents;
using Microsoft.UI.Xaml.Input;
using Windows.Foundation;
using Uno.UI.DevTools.Input;
using Windows.UI.Input.Preview.Injection;
using static Private.Infrastructure.TestServices;

#nullable enable

namespace Uno.UI.RuntimeTests.Tests.Windows_UI_Xaml_Controls
{
	// The rows where Uno deliberately differs from WinUI, and the checks of Uno's internals.
	public partial class Given_TextBlock_TextPointer
	{
		// WinUI maps a Text-built block's positions through its DirectWrite fast path, which gives offset 1 the x of
		// offset 3 (0, 9.0, 0, 9.0, 17.3 for "Ag" in Segoe UI 14). Uno gives it the positions of Run-built content.
		[TestMethod]
		[RequiresScaling(1f)]
		public Task When_ContentStart_Offsets_Before_Text_Built_From_Text() => CheckOffsetsBeforeText(Build.Text);

		// WinUI's fast path gives a Text-built empty block a zero-height rect at (0, 0); Uno gives it the Run-built rect.
		[TestMethod]
		[RequiresScaling(1f)]
		public Task When_Empty_With_Padding_GetCharacterRect_Built_From_Text() => CheckEmptyWithPadding(Build.Text);

		// WinUI's fast path gives a Text-built block's dropped characters a zero-height rect at (0, 18.6), the start of the line
		// MaxLines dropped; Uno gives the Run-built empty rect.
		[TestMethod]
		[RequiresScaling(1f)]
		public Task When_MaxLines_Drops_Line_GetCharacterRect_Built_From_Text() => CheckMaxLinesDropsLine(Build.Text);

		// WinUI's fast path gives a Text-built block the glyph's box (height 18.6 at y 0, or y 17.3 with BlockLineHeight) instead of
		// the 40 px line; Uno gives the Run-built line box.
		[TestMethod]
		[DataRow(LineStackingStrategy.MaxHeight)]
		[DataRow(LineStackingStrategy.BlockLineHeight)]
		[RequiresScaling(1f)]
		public Task When_LineHeight_GetCharacterRect_Built_From_Text(LineStackingStrategy strategy) => CheckLineHeight(Build.Text, strategy);

		[TestMethod]
		public async Task When_TextPointer_Mapping_Many_Inlines()
		{
			async Task<long> BytesPerMapping(int runs)
			{
				var sut = new TextBlock();
				for (var i = 0; i < runs; i++)
				{
					sut.Inlines.Add(new Run { Text = "ab " });
				}

				await UITestHelper.Load(sut);

				// The last character, and one pointer, taken before the count: only the mapping is measured.
				var last = sut.ContentEnd.GetPositionAtOffset(-2, LogicalDirection.Forward)!;
				_ = last.GetCharacterRect(LogicalDirection.Forward);

				var before = GC.GetAllocatedBytesForCurrentThread();
				for (var i = 0; i < 100; i++)
				{
					_ = last.GetCharacterRect(LogicalDirection.Forward);
					_ = last.GetCharacterRect(LogicalDirection.Backward);
				}

				return GC.GetAllocatedBytesForCurrentThread() - before;
			}

			var few = await BytesPerMapping(10);
			var many = await BytesPerMapping(2000);
			Assert.AreEqual(few, many, $"A mapping allocates the same with 10 and with 2,000 inlines ({few} and {many} B for 200 rects)");
		}

		[TestMethod]
		public async Task When_Link_Focused_No_Selection_State()
		{
			var before = new Button { Content = "Before" };
			var hyperlink = new Hyperlink { Inlines = { new Run { Text = "link" } } };
			var sut = new TextBlock { Inlines = { new Run { Text = "Go to " }, hyperlink } };
			var after = new Button { Content = "After" };
			await UITestHelper.Load(new StackPanel { Children = { before, sut, after } });

			static bool TryMoveFocus(FocusNavigationDirection direction) =>
				FocusManager.TryMoveFocus(direction, new FindNextElementOptions { SearchRoot = WindowHelper.XamlRoot.Content });

			void AssertFocused(DependencyObject expected, string step)
			{
				Assert.AreSame(expected, FocusManager.GetFocusedElement(WindowHelper.XamlRoot), step);
				Assert.IsFalse(sut.HasSelectionStateForTesting, step);
			}

			void AssertLeftLink(string step)
			{
				Assert.AreNotSame(hyperlink, FocusManager.GetFocusedElement(WindowHelper.XamlRoot), step);
				Assert.IsFalse(sut.HasSelectionStateForTesting, step);
			}

			// Uno's tab order doesn't walk a TextBlock's links yet (FocusProperties.GetFocusChildren): the link takes focus directly,
			// and Tab only has to move focus off it.
			Assert.IsTrue(before.Focus(FocusState.Keyboard));
			Assert.IsTrue(hyperlink.Focus(FocusState.Keyboard));
			await WindowHelper.WaitForIdle();
			AssertFocused(hyperlink, "The link taking keyboard focus");
			Assert.AreSame(sut, Uno.UI.Xaml.Input.FocusableHelper.GetContainingFrameworkElementIfFocusable(hyperlink));

			Assert.IsTrue(TryMoveFocus(FocusNavigationDirection.Next));
			await WindowHelper.WaitForIdle();
			AssertLeftLink("Tab out of the link");

			Assert.IsTrue(hyperlink.Focus(FocusState.Programmatic));
			await WindowHelper.WaitForIdle();
			AssertFocused(hyperlink, "The link taking focus again");

			Assert.IsTrue(TryMoveFocus(FocusNavigationDirection.Previous));
			await WindowHelper.WaitForIdle();
			AssertLeftLink("Shift+Tab out of the link");
		}

		[TestMethod]
		public void When_Not_Laid_Out_GetCharacterRect_Is_Empty()
		{
			var sut = new TextBlock { Inlines = { new Run { Text = "Ag" } }, IsTextSelectionEnabled = true };

			Assert.IsFalse(sut.HasTextLayout);
			Assert.AreEqual(default, sut.ContentStart.GetPositionAtOffset(3, LogicalDirection.Forward)!.GetCharacterRect(LogicalDirection.Forward));
			Assert.IsNull(sut.SelectionStart);
		}

		// WinUI's TextBlock::SelectImpl fails a null position with E_POINTER, which reaches .NET as another type.
		[TestMethod]
		public void When_Select_Null_Throws()
		{
			var sut = new TextBlock { Text = "Hello", IsTextSelectionEnabled = true };

			Assert.ThrowsExactly<ArgumentNullException>(() => sut.Select(null!, sut.ContentEnd));
			Assert.ThrowsExactly<ArgumentNullException>(() => sut.Select(sut.ContentStart, null!));
		}

		[TestMethod]
		public async Task When_Label_Only_Drawn_No_Selection_State()
		{
			var label = new TextBlock { Text = "Hello" };
			var selectable = new TextBlock { Text = "Hello", IsTextSelectionEnabled = true };
			var linked = new TextBlock();
			linked.Inlines.Add(new Hyperlink { Inlines = { new Run { Text = "link" } } });
			await UITestHelper.Load(new StackPanel { Children = { label, selectable, linked } });
			await UITestHelper.WaitForRender();

			Assert.IsFalse(label.HasSelectionStateForTesting, "A label only laid out and drawn");
			Assert.IsFalse(selectable.HasSelectionStateForTesting, "Enabling selection alone");
			Assert.IsFalse(linked.HasSelectionStateForTesting, "A link nobody pointed at");

			_ = label.ContentStart;
			Assert.IsTrue(label.HasSelectionStateForTesting, "A position asked for");
		}

		// A content change drops the positions Select was given, even where the reset selection has the same character range:
		// the selection is then a fresh one, at Uno's first character position.
		[TestMethod]
		public async Task When_Text_Changed_After_Select_Positions_Dropped()
		{
			var sut = new TextBlock { IsTextSelectionEnabled = true };
			sut.Inlines.Add(new Run { Text = "Hello world" });
			await UITestHelper.Load(sut);
			sut.Select(sut.ContentStart, sut.ContentStart);
			Assert.AreEqual(0, sut.SelectionStart!.Offset, "The position Select was given");

			((Run)sut.Inlines[0]).Text = "Hello there";
			await WindowHelper.WaitForIdle();
			Assert.AreEqual(2, sut.SelectionStart!.Offset, "SelectionStart");
			Assert.AreEqual(2, sut.SelectionEnd!.Offset, "SelectionEnd");
		}

		// The hover brush of a link (Hyperlink.SetCurrentForeground) is a formatting change: the selection keeps its positions.
		[TestMethod]
#if !HAS_INPUT_INJECTOR
		[Ignore("InputInjector is not supported on this platform.")]
#endif
		public async Task When_Link_Hovered_After_Select_SelectionStart()
		{
			var link = new Hyperlink();
			link.Inlines.Add(new Run { Text = "world" });
			var sut = new TextBlock { IsTextSelectionEnabled = true, HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top };
			sut.Inlines.Add(new Run { Text = "Hello " });
			sut.Inlines.Add(link);
			await UITestHelper.Load(sut);
			sut.Select(sut.ContentStart, sut.ContentEnd);
			var end = sut.ContentEnd.Offset;

			var injector = InputInjector.TryCreate() ?? throw new InvalidOperationException("Failed to init the InputInjector");
			using var mouse = injector.GetMouse();
			var bounds = sut.GetAbsoluteBounds();
			var inLink = link.ContentStart!.GetPositionAtOffset(2, LogicalDirection.Forward)!.GetCharacterRect(LogicalDirection.Forward);
			mouse.MoveTo(new Point(bounds.X + inLink.X + 1, bounds.Y + inLink.Y + inLink.Height / 2));
			await WindowHelper.WaitForIdle();
			Assert.AreEqual(Microsoft.UI.Input.InputSystemCursorShape.Hand, sut.CalculatedFinalCursor, "Over the link");
			AssertSelected(sut, end, "Hovering the link");

			mouse.MoveTo(new Point(bounds.Right + 50, bounds.Bottom + 50));
			await WindowHelper.WaitForIdle();
			AssertSelected(sut, end, "After the link");

			static void AssertSelected(TextBlock sut, int end, string when)
			{
				Assert.AreEqual("Hello world", sut.SelectedText, when);
				Assert.AreEqual(0, sut.SelectionStart!.Offset, when);
				Assert.AreEqual(end, sut.SelectionEnd!.Offset, when);
			}
		}

		// The system text scale re-measures every block (CUIElement::RecursiveInvalidateFontSize);
		// a collapsed one has no rect from the change until it is laid out again. Not a parity row: the scale is the system's.
		[TestMethod]
		[DataRow(FlowDirection.LeftToRight)]
		[DataRow(FlowDirection.RightToLeft)]
		[RequiresScaling(1f)]
		public async Task When_Text_Scale_Changed_While_Collapsed_GetCharacterRect_Is_Empty(FlowDirection flow)
		{
			var previous = Uno.UI.Xaml.Core.CoreServices.Instance.FontScale;
			try
			{
				var sut = (TextBlock)Create(Build.Run, "Ag", tb => tb.FlowDirection = flow);
				await UITestHelper.Load(new StackPanel { Children = { new Border { Child = sut } } });

				Rect SecondCharacter() => sut.ContentStart.GetPositionAtOffset(3, LogicalDirection.Forward)!.GetCharacterRect(LogicalDirection.Forward);
				var laidOut = SecondCharacter();
				Assert.AreNotEqual(default(Rect), laidOut, "Laid out");

				sut.Visibility = Visibility.Collapsed;
				await WindowHelper.WaitForIdle();
				Uno.UI.Xaml.Core.CoreServices.Instance.UpdateFontScale(1.5);
				await WindowHelper.WaitForIdle();
				Assert.AreEqual(default(Rect), SecondCharacter(), "Scaled, not laid out since");

				sut.Visibility = Visibility.Visible;
				await WindowHelper.WaitFor(() => SecondCharacter().Height > laidOut.Height * 1.2, message: "The scaled layout's rect");
			}
			finally
			{
				Uno.UI.Xaml.Core.CoreServices.Instance.UpdateFontScale(previous);
			}
		}

		// A font the layout fell back from finished loading (UnicodeText's font cache calls its listeners; WinUI's font download
		// ends in CTextBlock::RecursiveInvalidateMeasure): the block is laid out again with it.
		// The load itself can't be timed from a test, so the test makes the cache's call.
		[TestMethod]
		[DataRow(FlowDirection.LeftToRight)]
		[DataRow(FlowDirection.RightToLeft)]
		[RequiresScaling(1f)]
		public async Task When_Fallback_Font_Loaded_While_Collapsed_GetCharacterRect_Is_Empty(FlowDirection flow)
		{
			var sut = (TextBlock)Create(Build.Run, "Ag", tb => tb.FlowDirection = flow);
			await UITestHelper.Load(new StackPanel { Children = { new Border { Child = sut } } });

			Rect SecondCharacter() => sut.ContentStart.GetPositionAtOffset(3, LogicalDirection.Forward)!.GetCharacterRect(LogicalDirection.Forward);
			var laidOut = SecondCharacter();
			Assert.AreNotEqual(default(Rect), laidOut, "Laid out");

			sut.Visibility = Visibility.Collapsed;
			await WindowHelper.WaitForIdle();
			((UnicodeText.IFontCacheUpdateListener)sut).Invalidate();
			await WindowHelper.WaitForIdle();
			Assert.AreEqual(default(Rect), SecondCharacter(), "Font loaded, not laid out since");

			sut.Visibility = Visibility.Visible;
			await WindowHelper.WaitFor(() => SecondCharacter() == laidOut, message: "The new layout's rect");
		}

		// A link's hover brush (Hyperlink.SetCurrentForeground) only changes the drawing: a collapsed block keeps answering while
		// the link is hovered and after. The pointer is handed to the link: a collapsed block gets no pointer input.
		[TestMethod]
		[DataRow(FlowDirection.LeftToRight)]
		[DataRow(FlowDirection.RightToLeft)]
		[RequiresScaling(1f)]
		public async Task When_Link_Hovered_While_Collapsed_GetCharacterRect_Answers(FlowDirection flow)
		{
			var link = new Hyperlink();
			link.Inlines.Add(new Run { Text = "g" });
			var sut = new TextBlock { UseLayoutRounding = false, FlowDirection = flow, HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top };
			sut.Inlines.Add(new Run { Text = "A" });
			sut.Inlines.Add(link);
			await UITestHelper.Load(sut);

			var run = (Run)link.Inlines[0];
			Rect SecondCharacter() => run.ContentStart!.GetCharacterRect(LogicalDirection.Forward);
			var laidOut = SecondCharacter();
			Assert.AreNotEqual(default(Rect), laidOut, "Laid out");

			sut.Visibility = Visibility.Collapsed;
			await WindowHelper.WaitForIdle();
			Assert.AreEqual(laidOut, SecondCharacter(), "Collapsed");
			var brush = run.Foreground;

			var pointer = new Pointer(1, global::Microsoft.UI.Input.PointerDeviceType.Mouse, isInContact: false, isInRange: true);
			link.SetPointerOver(pointer);
			await WindowHelper.WaitForIdle();
			Assert.AreNotSame(brush, run.Foreground, "The hover brush");
			Assert.AreEqual(laidOut, SecondCharacter(), "Hovered");

			link.ReleasePointerOver(pointer);
			await WindowHelper.WaitForIdle();
			Assert.AreEqual(laidOut, SecondCharacter(), "Hover ended");
		}

		// A block that comes back into the tree answers again once it is laid out. WinUI has no rects there: entering
		// invalidates its page node's arrange, and it gave none after the block was re-added and the layout settled.
		[TestMethod]
		[DataRow(FlowDirection.LeftToRight)]
		[DataRow(FlowDirection.RightToLeft)]
		[RequiresScaling(1f)]
		public async Task When_Reattached_GetCharacterRect_Answers(FlowDirection flow)
		{
			var sut = (TextBlock)Create(Build.Run, "Ag", tb => tb.FlowDirection = flow);
			var host = new Border { Child = sut };
			await UITestHelper.Load(new StackPanel { Children = { host } });

			Rect SecondCharacter() => sut.ContentStart.GetPositionAtOffset(3, LogicalDirection.Forward)!.GetCharacterRect(LogicalDirection.Forward);
			var laidOut = SecondCharacter();
			Assert.AreNotEqual(default(Rect), laidOut, "Laid out");

			host.Child = null;
			await WindowHelper.WaitForIdle();
			host.Child = sut;
			await WindowHelper.WaitForIdle();
			Assert.AreEqual(laidOut, SecondCharacter(), "Back in the tree");
		}
	}
}
