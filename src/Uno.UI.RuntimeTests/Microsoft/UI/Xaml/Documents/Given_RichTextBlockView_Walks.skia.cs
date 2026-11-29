using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Text.Core;
using Microsoft.UI.Xaml.Documents;
using Microsoft.UI.Xaml.Documents.BlockLayout;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Uno.UI.DevTools.Input;
using Uno.UI.RuntimeTests.Helpers;
using Windows.Foundation;
using Windows.UI.Input.Preview.Injection;
using static Private.Infrastructure.TestServices;

#nullable enable

namespace Uno.UI.RuntimeTests.Tests.Windows_UI_Xaml_Documents
{
	// A RichTextBlock's views map positions by walking the paragraphs before them: the walks must allocate nothing, so
	// what a pointer move or a selection change allocates doesn't grow with the text. The byte bounds compare two cases
	// in the same run, so they don't depend on what a runtime allocates otherwise.
	[TestClass]
	[RunsOnUIThread]
	public class Given_RichTextBlockView_Walks
	{
		private static Paragraph Plain(string text)
		{
			var paragraph = new Paragraph();
			paragraph.Inlines.Add(new Run { Text = text });
			return paragraph;
		}

		// Paragraphs of two runs, with a link every 50 paragraphs.
		private static RichTextBlock CreateLong(int count)
		{
			var rtb = new RichTextBlock { Width = 400, TextWrapping = TextWrapping.Wrap, IsTextSelectionEnabled = true };
			for (var i = 0; i < count; i++)
			{
				var paragraph = new Paragraph();
				if (i % 50 == 0)
				{
					var link = new Hyperlink();
					link.Inlines.Add(new Run { Text = "a link" });
					paragraph.Inlines.Add(link);
				}
				paragraph.Inlines.Add(new Run { Text = $" Paragraph {i} lorem ipsum dolor sit amet consectetur adipiscing elit" });
				paragraph.Inlines.Add(new Run { Text = " sed do eiusmod" });
				rtb.Blocks.Add(paragraph);
			}
			return rtb;
		}

		// Position lookups near the end of the content allocate no more over 500 paragraphs than over 50.
		[TestMethod]
		public async Task When_Positions_Mapped_Then_Bytes_Do_Not_Grow()
		{
			var perRound = new List<long>();
			foreach (var count in new[] { 50, 500 })
			{
				var SUT = CreateLong(count);
				await UITestHelper.Load(new ScrollViewer { Height = 300, Content = SUT });
				var view = SUT._pTextView!;
				var end = view.GetContentStartPosition() + view.GetContentLength();
				var chars = SUT.GetPlainText().Length;

				void Lookups(int rounds)
				{
					for (var i = 0; i < rounds; i++)
					{
						var position = (uint)(end - 3 - i % 7);
						_ = view.GetCharacterIndex((int)position);
						_ = view.GetAdjustedPosition(chars - 3 - i % 7);
						_ = view.ContainsPosition(position, TextGravity.LineForwardCharacterForward);
						_ = view.IsAtInsertionPosition(position);
					}
				}

				Lookups(5);
				var before = GC.GetAllocatedBytesForCurrentThread();
				Lookups(100);
				perRound.Add((GC.GetAllocatedBytesForCurrentThread() - before) / 100);
				WindowHelper.WindowContent = null;
				await WindowHelper.WaitForIdle();
			}

			Assert.IsTrue(perRound[1] <= perRound[0] + 64, $"A round of position lookups over 500 paragraphs allocates {perRound[1]} bytes, over 50 {perRound[0]}");
		}

		[TestMethod]
		public async Task When_Selection_Changes_Then_Bytes_Do_Not_Grow()
		{
			var perChange = new List<long>();
			foreach (var count in new[] { 25, 2_500 })
			{
				var SUT = CreateLong(count);
				await UITestHelper.Load(new ScrollViewer { Height = 300, Content = SUT });
				SUT.Selection = new RichTextBlock.Range(10, 40);
				var before = GC.GetAllocatedBytesForCurrentThread();
				for (var i = 0; i < 20; i++)
				{
					SUT.Selection = new RichTextBlock.Range(10 + i % 5, 40 + i % 5);
				}
				perChange.Add((GC.GetAllocatedBytesForCurrentThread() - before) / 20);
				WindowHelper.WindowContent = null;
				await WindowHelper.WaitForIdle();
			}

			Assert.IsTrue(perChange[1] <= perChange[0] + 500, $"A short selection change over 2,500 paragraphs allocates {perChange[1]} bytes, over 25 {perChange[0]}");
		}

		// A drag step costs the same bytes whatever the number of paragraphs before the pointer.
		[TestMethod]
		[Timeout(120_000)]
		[PlatformCondition(ConditionMode.Exclude, RuntimeTestPlatforms.SkiaWasm)] // Injected input
		public async Task When_Drag_Over_Many_Paragraphs_Then_Bytes_Do_Not_Grow()
		{
			var injector = InputInjector.TryCreate() ?? throw new InvalidOperationException("Failed to init the InputInjector");
			using var mouse = injector.GetMouse();

			var perMove = new List<long>();
			foreach (var count in new[] { 250, 2_500 })
			{
				var SUT = CreateLong(count);
				var host = new ScrollViewer { Height = 300, Content = SUT };
				await UITestHelper.Load(host);
				host.ChangeView(null, host.ScrollableHeight, null, disableAnimation: true);
				await WindowHelper.WaitForIdle();

				var bounds = host.GetAbsoluteBounds();
				Point At(int k) => new(bounds.X + 20 + (k % 30) * 8, bounds.Y + 150 + (k % 4) * 3);
				mouse.MoveTo(At(0), steps: 1);
				mouse.Press();
				await WindowHelper.WaitForIdle();
				for (var k = 1; k < 5; k++)
				{
					mouse.MoveTo(At(k), steps: 1);
				}

				var before = GC.GetAllocatedBytesForCurrentThread();
				for (var k = 5; k < 45; k++)
				{
					mouse.MoveTo(At(k), steps: 1);
				}
				perMove.Add((GC.GetAllocatedBytesForCurrentThread() - before) / 40);
				mouse.Release();
				await WindowHelper.WaitForIdle();
				Assert.IsTrue(SUT.Selection.start != SUT.Selection.end, "Precondition: the drag selects");
				WindowHelper.WindowContent = null;
				await WindowHelper.WaitForIdle();
			}

			Assert.IsTrue(perMove[1] < perMove[0] + 2_000, $"A drag step over 2,500 paragraphs allocates {perMove[1]} bytes, over 250 {perMove[0]}");
		}

		// The position walks one pointer gesture makes, in a RichTextBlock with links and in one without.
		[TestMethod]
		[Timeout(120_000)]
		[PlatformCondition(ConditionMode.Exclude, RuntimeTestPlatforms.SkiaWasm)] // Injected input
		public async Task When_Pointer_Gestures_Then_Walks_Are_Few()
		{
			var injector = InputInjector.TryCreate() ?? throw new InvalidOperationException("Failed to init the InputInjector");
			using var mouse = injector.GetMouse();

			foreach (var withLinks in new[] { false, true })
			{
				var SUT = withLinks ? CreateLong(200) : new RichTextBlock { Width = 400, TextWrapping = TextWrapping.Wrap, IsTextSelectionEnabled = true };
				if (!withLinks)
				{
					for (var i = 0; i < 200; i++)
					{
						SUT.Blocks.Add(Plain($"Paragraph {i} lorem ipsum dolor sit amet consectetur adipiscing elit sed do eiusmod"));
					}
				}
				var host = new ScrollViewer { Height = 300, Content = SUT };
				await UITestHelper.Load(host);
				host.ChangeView(null, host.ScrollableHeight / 2, null, disableAnimation: true);
				await WindowHelper.WaitForIdle();

				var bounds = host.GetAbsoluteBounds();
				var k = 0;
				Point At() { k++; return new(bounds.X + 20 + (k % 30) * 8, bounds.Y + 150 + (k % 4) * 3); }
				long Count(Action gesture)
				{
					var before = RichTextBlockView.Walks;
					gesture();
					return RichTextBlockView.Walks - before;
				}

				mouse.MoveTo(At(), steps: 1);
				await WindowHelper.WaitForIdle();
				var hover = Count(() => mouse.MoveTo(At(), steps: 1));
				await WindowHelper.WaitForIdle();

				// The injected clock moves 1 ms an event: move it past the multi-tap time, so this is a single click.
				mouse.MoveTo(At(), steps: 1, stepOffsetInMilliseconds: 2000);
				await WindowHelper.WaitForIdle();
				var click = Count(() =>
				{
					mouse.Press();
					mouse.Release();
				});
				await WindowHelper.WaitForIdle();

				mouse.MoveTo(At(), steps: 1, stepOffsetInMilliseconds: 2000);
				mouse.Press();
				for (var i = 0; i < 3; i++)
				{
					mouse.MoveTo(At(), steps: 1);
				}
				await WindowHelper.WaitForIdle();
				var drag = Count(() => mouse.MoveTo(At(), steps: 1));
				mouse.Release();
				await WindowHelper.WaitForIdle();
				Assert.IsTrue(SUT.Selection.start != SUT.Selection.end, "Precondition: the drag selects");

				var name = withLinks ? "with links" : "without links";
				Assert.IsTrue(hover <= (withLinks ? 1 : 0), $"A hover move {name} walks {hover} times");
				Assert.IsTrue(click <= (withLinks ? 7 : 4), $"A click {name} walks {click} times");
				Assert.IsTrue(drag <= (withLinks ? 6 : 5), $"A drag step {name} walks {drag} times");
				WindowHelper.WindowContent = null;
				await WindowHelper.WaitForIdle();
			}
		}

		// A drag step in the last of 20 elements: each overflow is told of the selection change and maps its page's
		// bounds, once each.
		[TestMethod]
		[Timeout(120_000)]
		[PlatformCondition(ConditionMode.Exclude, RuntimeTestPlatforms.SkiaWasm)] // Injected input
		public async Task When_Drag_In_Last_Of_Many_Overflows_Then_Walks_Are_Few()
		{
			var injector = InputInjector.TryCreate() ?? throw new InvalidOperationException("Failed to init the InputInjector");
			using var mouse = injector.GetMouse();

			var SUT = CreateLong(400);
			SUT.Height = 600;
			var panel = new StackPanel();
			panel.Children.Add(SUT);
			RichTextBlockOverflow? previous = null;
			for (var i = 0; i < 19; i++)
			{
				var overflow = new RichTextBlockOverflow { Width = 400, Height = i == 18 ? double.NaN : 600 };
				if (previous is null)
				{
					SUT.OverflowContentTarget = overflow;
				}
				else
				{
					previous.OverflowContentTarget = overflow;
				}
				previous = overflow;
				panel.Children.Add(overflow);
			}
			var host = new ScrollViewer { Height = 300, Content = panel };
			await UITestHelper.Load(host);
			var last = previous!;
			host.ChangeView(null, last.TransformToVisual(panel).TransformPoint(default).Y, null, disableAnimation: true);
			await WindowHelper.WaitForIdle();
			Assert.IsTrue(last.ActualHeight > 300, "Precondition: the last overflow holds text");

			var bounds = host.GetAbsoluteBounds();
			Point At(int k) => new(bounds.X + 20 + (k % 30) * 8, bounds.Y + 150 + (k % 4) * 3);
			mouse.MoveTo(At(0), steps: 1);
			mouse.Press();
			for (var k = 1; k < 5; k++)
			{
				mouse.MoveTo(At(k), steps: 1);
			}
			await WindowHelper.WaitForIdle();

			var before = RichTextBlockView.Walks;
			for (var k = 5; k < 15; k++)
			{
				mouse.MoveTo(At(k), steps: 1);
			}
			var perStep = (RichTextBlockView.Walks - before) / 10.0;
			mouse.Release();
			await WindowHelper.WaitForIdle();

			Assert.IsTrue(SUT.Selection.start != SUT.Selection.end, "Precondition: the drag selects");
			Assert.IsTrue(perStep <= 30, $"A drag step in the last of 20 elements walks {perStep} times");
		}

		// The walks read the position counts their collections cache: a run's changed text, at any depth, is seen.
		[TestMethod]
		public async Task When_Run_Text_Changes_Then_Positions_Follow()
		{
			var nested = new Run { Text = "ab" };
			var italic = new Italic();
			italic.Inlines.Add(nested);
			var bold = new Bold();
			bold.Inlines.Add(italic);
			var top = new Run { Text = "cd" };
			var paragraph = new Paragraph();
			paragraph.Inlines.Add(bold);
			paragraph.Inlines.Add(top);
			var SUT = new RichTextBlock { Width = 300 };
			SUT.Blocks.Add(Plain("first"));
			SUT.Blocks.Add(paragraph);
			await UITestHelper.Load(SUT);

			foreach (var (run, text) in new[] { (nested, "abcdef"), (top, "c"), (nested, ""), (top, "cdefgh") })
			{
				run.Text = text;
				await WindowHelper.WaitForIdle();
				var view = SUT._pTextView!;
				var end = (int)(view.GetContentStartPosition() + view.GetContentLength());
				var chars = "first".Length + nested.Text.Length + top.Text.Length;
				Assert.AreEqual(chars, view.GetCharacterIndex(end), $"After setting \"{text}\": the character index of the end");
				Assert.AreEqual(chars + 2, view.GetFlatCharacterIndex(end), $"After setting \"{text}\": the flat character index of the end");
				Assert.AreEqual(end, view.GetAdjustedPosition(chars), $"After setting \"{text}\": the position of the last character index");
			}
		}

		// Shapes the walks treat specially: empty paragraphs, a paragraph of only an InlineUIContainer or only line
		// breaks, nested spans, at the start and at the end. Positions map to character indexes in order, and back.
		[TestMethod]
		public async Task When_Edge_Shapes_Then_Positions_Map_In_Order()
		{
			Paragraph Make(int kind)
			{
				var paragraph = new Paragraph();
				switch (kind)
				{
					case 0:
						break;
					case 1:
						paragraph.Inlines.Add(new InlineUIContainer { Child = new Border { Width = 10, Height = 10 } });
						break;
					case 2:
						paragraph.Inlines.Add(new LineBreak());
						break;
					case 3:
						paragraph.Inlines.Add(new Run { Text = "ab" });
						break;
					case 4:
						var bold = new Bold();
						bold.Inlines.Add(new Run { Text = "cd" });
						var italic = new Italic();
						italic.Inlines.Add(new Run { Text = "ef" });
						bold.Inlines.Add(italic);
						paragraph.Inlines.Add(bold);
						break;
					default:
						paragraph.Inlines.Add(new Run { Text = "x" });
						paragraph.Inlines.Add(new InlineUIContainer { Child = new Border { Width = 10, Height = 10 } });
						break;
				}
				return paragraph;
			}

			foreach (var layout in new[] { new[] { 0, 0, 1, 2, 3, 0, 4, 5, 1 }, new[] { 1, 1, 0, 2, 2, 0, 3, 1 }, new[] { 2, 0, 5, 0, 4, 1, 0 } })
			{
				var SUT = new RichTextBlock { Width = 200, TextWrapping = TextWrapping.Wrap };
				foreach (var kind in layout)
				{
					SUT.Blocks.Add(Make(kind));
				}
				await UITestHelper.Load(SUT);
				var view = SUT._pTextView!;

				var start = (int)view.GetContentStartPosition();
				var end = start + (int)view.GetContentLength();
				var name = string.Join(",", layout);
				var previous = -1;
				for (var position = start; position <= end; position++)
				{
					var index = view.GetCharacterIndex(position);
					Assert.IsTrue(index >= previous, $"[{name}] the character index of {position} ({index}) is before the previous one ({previous})");
					previous = index;
				}

				var length = SUT.GetPlainText().Length;
				var previousPosition = -1;
				for (var index = 0; index <= length; index++)
				{
					var position = view.GetAdjustedPosition(index);
					Assert.IsTrue(position >= previousPosition && position >= start && position <= end, $"[{name}] character {index} maps to {position}, after {previousPosition}, within [{start}, {end}]");
					previousPosition = position;
				}
			}
		}
	}
}
