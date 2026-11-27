using System;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using Microsoft.UI.Input;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Documents;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Uno.UI.DevTools.Input;
using Uno.UI.RuntimeTests.Helpers;
using Windows.Foundation;
using Windows.UI.Input.Preview.Injection;
using static Private.Infrastructure.TestServices;

#nullable enable

namespace Uno.UI.RuntimeTests.Tests.Windows_UI_Xaml_Controls
{
	// What a pointer move over a TextBlock or a RichTextBlock costs for its link hit-test. The byte bounds compare two
	// cases in the same run, so they don't depend on what a runtime allocates for the pointer pipeline itself.
	[TestClass]
	[RunsOnUIThread]
	public class Given_TextBlock_LinkHitTest
	{
		// Lines of ~80 characters.
		private static string[] MakeLines(int lineCount)
		{
			var words = "lorem ipsum dolor sit amet consectetur adipiscing elit sed do eiusmod tempor".Split(' ');
			var lines = new string[lineCount];
			var builder = new StringBuilder();
			for (var i = 0; i < lineCount; i++)
			{
				builder.Clear();
				for (var w = i; builder.Length < 80; w++)
				{
					builder.Append(words[w % words.Length]).Append(' ');
				}
				lines[i] = builder.ToString(0, builder.Length - 1);
			}
			return lines;
		}

		private static RichTextBlock CreateRichTextBlock(int paragraphs)
		{
			var rtb = new RichTextBlock { Width = 400, TextWrapping = TextWrapping.Wrap };
			foreach (var line in MakeLines(paragraphs))
			{
				var paragraph = new Paragraph();
				paragraph.Inlines.Add(new Run { Text = line });
				rtb.Blocks.Add(paragraph);
			}
			return rtb;
		}

		private static Point At(Rect bounds, int i) => new(bounds.X + 10 + (i % 40) * 6, bounds.Y + 6 + (i % 3) * 4);

		// Hovers the element's top-left area, which shows text; returns the bytes allocated per move.
		private static async Task<long> HoverAsync(Mouse mouse, FrameworkElement element, int moves)
		{
			var bounds = element.GetAbsoluteBounds();
			for (var i = 0; i < 5; i++)
			{
				mouse.MoveTo(At(bounds, i), steps: 1);
			}
			await WindowHelper.WaitForIdle();

			var before = GC.GetAllocatedBytesForCurrentThread();
			for (var i = 5; i < 5 + moves; i++)
			{
				mouse.MoveTo(At(bounds, i), steps: 1);
			}
			var perMove = (GC.GetAllocatedBytesForCurrentThread() - before) / moves;
			await WindowHelper.WaitForIdle();
			return perMove;
		}

		private static async Task MoveAwayAsync(Mouse mouse, FrameworkElement element)
		{
			var bounds = element.GetAbsoluteBounds();
			mouse.MoveTo(new Point(bounds.Right + 50, bounds.Bottom + 50), steps: 1);
			await WindowHelper.WaitForIdle();
		}

		// A selectable TextBlock handles the move; without a link it should cost no more than one that doesn't.
		[TestMethod]
		[Timeout(120_000)]
		[PlatformCondition(ConditionMode.Exclude, RuntimeTestPlatforms.SkiaWasm)] // Injected input
		public async Task When_Pointer_Moves_Over_TextBlock_Without_Links()
		{
			var text = string.Join("\n", MakeLines(250));
			var selectable = new TextBlock { Width = 400, IsTextSelectionEnabled = true, TextWrapping = TextWrapping.Wrap, Text = text };
			var plain = new TextBlock { Width = 400, TextWrapping = TextWrapping.Wrap, Text = text };
			var panel = new StackPanel { Children = { new ScrollViewer { Height = 150, Content = selectable }, new ScrollViewer { Height = 150, Content = plain } } };

			var injector = InputInjector.TryCreate() ?? throw new InvalidOperationException("Failed to init the InputInjector");
			using var mouse = injector.GetMouse();
			try
			{
				await UITestHelper.Load(panel);

				Assert.AreEqual(0, await CountHitTestsAsync(mouse, selectable, 20), "A text without links should resolve no character for a link");
				var plainPerMove = await HoverAsync(mouse, plain, 40);
				var selectablePerMove = await HoverAsync(mouse, selectable, 40);
				Assert.IsTrue(selectablePerMove <= plainPerMove + 32, $"A move over a selectable text without links allocates {selectablePerMove} bytes, over one that isn't selectable {plainPerMove}");
			}
			finally
			{
				await MoveAwayAsync(mouse, panel);
				WindowHelper.WindowContent = null;
			}
		}

		[TestMethod]
		[Timeout(120_000)]
		[PlatformCondition(ConditionMode.Exclude, RuntimeTestPlatforms.SkiaWasm)] // Injected input
		public async Task When_Link_Added_Later_Then_Hit_Tested()
		{
			var textBlock = new TextBlock { Width = 400, IsTextSelectionEnabled = true };
			textBlock.Inlines.Add(new Run { Text = MakeLines(1)[0] });
			var richTextBlock = CreateRichTextBlock(2);
			var panel = new StackPanel { Children = { textBlock, richTextBlock } };

			var injector = InputInjector.TryCreate() ?? throw new InvalidOperationException("Failed to init the InputInjector");
			using var mouse = injector.GetMouse();
			try
			{
				await UITestHelper.Load(panel);

				foreach (var (element, inlines) in new (FrameworkElement, InlineCollection)[] { (textBlock, textBlock.Inlines), (richTextBlock, ((Paragraph)richTextBlock.Blocks[0]).Inlines) })
				{
					await HoverAsync(mouse, element, 3);
					Assert.AreEqual(InputSystemCursorShape.IBeam, element.CalculatedFinalCursor, $"Precondition: {element.GetType().Name} has no link");

					var hyperlink = new Hyperlink();
					hyperlink.Inlines.Add(new Run { Text = "a link that covers the start of the line" });
					inlines.Insert(0, hyperlink);
					await WindowHelper.WaitForIdle();
					await HoverAsync(mouse, element, 3);
					Assert.AreEqual(InputSystemCursorShape.Hand, element.CalculatedFinalCursor, $"A link added to a {element.GetType().Name} should be hit-tested");

					inlines.Remove(hyperlink);
					await WindowHelper.WaitForIdle();
					await HoverAsync(mouse, element, 3);
					Assert.AreEqual(InputSystemCursorShape.IBeam, element.CalculatedFinalCursor, $"A link removed from a {element.GetType().Name} should no longer be hit");
				}
			}
			finally
			{
				await MoveAwayAsync(mouse, panel);
				WindowHelper.WindowContent = null;
			}
		}

		// The link hit-tests that resolved a position while the pointer hovered the element.
		private static async Task<int> CountHitTestsAsync(Mouse mouse, FrameworkElement element, int moves)
		{
			var count = 0;
			using (UnicodeText.SetHyperlinkHitTestForTesting(() => count++))
			using (RichTextBlock.SetHyperlinkHitTestForTesting(() => count++))
			{
				await HoverAsync(mouse, element, moves);
			}
			return count;
		}

		[TestMethod]
		[Timeout(120_000)]
		[PlatformCondition(ConditionMode.Exclude, RuntimeTestPlatforms.SkiaWasm)] // Injected input
		public async Task When_Pointer_Moves_Over_RichTextBlock_Without_Links()
		{
			var SUT = CreateRichTextBlock(250);
			var host = new ScrollViewer { Height = 300, Content = SUT };

			var injector = InputInjector.TryCreate() ?? throw new InvalidOperationException("Failed to init the InputInjector");
			using var mouse = injector.GetMouse();
			try
			{
				await UITestHelper.Load(host);
				Assert.AreEqual(0, await CountHitTestsAsync(mouse, SUT, 20), "A text without links should resolve no position for a link");

				var hyperlink = new Hyperlink();
				hyperlink.Inlines.Add(new Run { Text = "a link" });
				((Paragraph)SUT.Blocks[0]).Inlines.Insert(0, hyperlink);
				await WindowHelper.WaitForIdle();
				Assert.IsTrue(await CountHitTestsAsync(mouse, SUT, 10) > 0, "A text with a link should hit-test it");
			}
			finally
			{
				await MoveAwayAsync(mouse, host);
				WindowHelper.WindowContent = null;
			}
		}

		[TestMethod]
		[Timeout(120_000)]
		[PlatformCondition(ConditionMode.Exclude, RuntimeTestPlatforms.SkiaWasm)] // Injected input
		public async Task When_Pointer_Moves_Over_RichTextBlockOverflow_Without_Links()
		{
			var master = CreateRichTextBlock(20);
			master.Height = 60;
			var overflow = new RichTextBlockOverflow { Width = 400, Height = 200 };
			master.OverflowContentTarget = overflow;
			var panel = new StackPanel { Children = { master, overflow } };

			var injector = InputInjector.TryCreate() ?? throw new InvalidOperationException("Failed to init the InputInjector");
			using var mouse = injector.GetMouse();
			try
			{
				await UITestHelper.Load(panel);
				Assert.IsTrue(master.HasOverflowContent, "Precondition: the text continues in the overflow");
				Assert.AreEqual(0, await CountHitTestsAsync(mouse, overflow, 20), "An overflow of a text without links should resolve no position for a link");

				var hyperlink = new Hyperlink();
				hyperlink.Inlines.Add(new Run { Text = "a link" });
				((Paragraph)master.Blocks[^1]).Inlines.Add(hyperlink);
				await WindowHelper.WaitForIdle();
				Assert.IsTrue(await CountHitTestsAsync(mouse, overflow, 10) > 0, "An overflow of a text with a link should hit-test it");
			}
			finally
			{
				await MoveAwayAsync(mouse, panel);
				WindowHelper.WindowContent = null;
			}
		}

		// The engine's link and character lookups allocate nothing per call, so many calls cost what a few do.
		[TestMethod]
		public async Task When_TextBlock_Link_HitTest_Does_Not_Allocate()
		{
			var SUT = new TextBlock { Width = 400, TextWrapping = TextWrapping.Wrap };
			SUT.Inlines.Add(new Run { Text = string.Join(" ", MakeLines(5)) });
			var hyperlink = new Hyperlink();
			hyperlink.Inlines.Add(new Run { Text = "link" });
			SUT.Inlines.Add(hyperlink);

			await UITestHelper.Load(SUT);

			var parsed = SUT.ParsedText;
			var linkPoint = Enumerable.Range(0, (int)SUT.ActualHeight)
				.SelectMany(y => Enumerable.Range(0, 400).Select(x => new Point(x, y)))
				.First(p => parsed.GetHyperlinkAt(p) == hyperlink);
			var plainPoint = new Point(4, 4);
			Assert.IsNull(parsed.GetHyperlinkAt(plainPoint), "Precondition: the text starts outside the link");

			long Lookups(int count)
			{
				var before = GC.GetAllocatedBytesForCurrentThread();
				for (var i = 0; i < count; i++)
				{
					Assert.AreSame(hyperlink, parsed.GetHyperlinkAt(linkPoint));
					Assert.IsNull(parsed.GetHyperlinkAt(plainPoint));
				}
				return GC.GetAllocatedBytesForCurrentThread() - before;
			}

			_ = Lookups(10);
			var few = Lookups(10);
			var many = Lookups(1_000);
			Assert.IsTrue(many <= few + 64, $"1,000 link and character lookups allocate {many} bytes, 10 allocate {few}");
		}
	}
}
