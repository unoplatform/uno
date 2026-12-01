using System;
using System.Threading.Tasks;
using Microsoft.UI;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Documents;
using Microsoft.UI.Xaml.Media;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Windows.Foundation;
using Windows.UI.Input.Preview.Injection;
using Uno.UI.RuntimeTests.Helpers;
using Uno.UI.DevTools.Input;
using static Private.Infrastructure.TestServices;

#nullable enable

namespace Uno.UI.RuntimeTests.Tests.Windows_UI_Xaml_Controls
{
	// Word selection in a paragraph after the first. The word breaker matches the text view's character index against
	// the text without paragraph separators, so every paragraph before the word used to cut it two characters short.
	[TestClass]
	[RunsOnUIThread]
	public class Given_RichTextBlock_ParagraphWords
	{
		private const string Word = "Wonderful ";

		// The paragraphs before the last one, whose first word is "Wonderful".
		internal static RichTextBlock CreateDocument(string before, out Run target)
		{
			var rtb = new RichTextBlock
			{
				Width = 300,
				FontSize = 20,
				TextWrapping = TextWrapping.NoWrap,
				IsTextSelectionEnabled = true,
				SelectionHighlightColor = new SolidColorBrush(Colors.Red),
				HorizontalAlignment = HorizontalAlignment.Left,
				VerticalAlignment = VerticalAlignment.Top,
			};

			Paragraph Add(params Inline[] inlines)
			{
				var paragraph = new Paragraph();
				foreach (var inline in inlines)
				{
					paragraph.Inlines.Add(inline);
				}

				rtb.Blocks.Add(paragraph);
				return paragraph;
			}

			switch (before)
			{
				case "none":
					break;
				case "one":
					Add(new Run { Text = "First" });
					break;
				case "two":
					Add(new Run { Text = "First" });
					Add(new Run { Text = "Middle" });
					break;
				case "three":
					Add(new Run { Text = "First" });
					Add(new Run { Text = "Middle" });
					Add(new Run { Text = "Third" });
					break;
				case "empty":
					Add(new Run { Text = "First" });
					Add();
					break;
				case "linebreak":
					Add(new Run { Text = "First" });
					Add(new LineBreak());
					break;
				case "container":
					Add(new Run { Text = "A" }, new InlineUIContainer { Child = new Border { Width = 10, Height = 10 } }, new Run { Text = "B" });
					break;
				case "nested":
					var bold = new Bold();
					bold.Inlines.Add(new Run { Text = "Nested" });
					var span = new Span();
					span.Inlines.Add(bold);
					Add(span, new Run { Text = " x" });
					break;
				case "rtl":
					rtb.FlowDirection = FlowDirection.RightToLeft;
					Add(new Run { Text = "First" });
					break;
				default:
					throw new ArgumentOutOfRangeException(nameof(before));
			}

			target = new Run { Text = "Wonderful sunny" };
			Add(target);
			return rtb;
		}

		private static TextPointer At(Run run, int offset) => run.ContentStart!.GetPositionAtOffset(offset, LogicalDirection.Forward)!;

		[TestMethod]
		[GitHubWorkItem("https://github.com/unoplatform/uno/issues/26923")]
		[PlatformSensitive]
		[Timeout(120_000)]
		[DataRow("none")]
		[DataRow("one")]
		[DataRow("two")]
		[DataRow("three")]
		[DataRow("empty")]
		[DataRow("linebreak")]
		[DataRow("container")]
		[DataRow("nested")]
		[DataRow("rtl")]
		public async Task When_Word_After_Paragraphs_Is_Double_Clicked(string before)
		{
			var SUT = CreateDocument(before, out var target);

			try
			{
				await UITestHelper.Load(SUT);

				var start = At(target, 0).GetCharacterRect(LogicalDirection.Forward);
				var toWindow = SUT.TransformToVisual(null);
				var injector = InputInjector.TryCreate() ?? throw new InvalidOperationException("Failed to init the InputInjector");
				using var mouse = injector.GetMouse();
				var firstLetters = At(target, 2).GetCharacterRect(LogicalDirection.Forward);
				mouse.MoveTo(toWindow.TransformPoint(new Point(firstLetters.X, start.Y + start.Height / 2)));
				await WindowHelper.WaitForIdle();
				mouse.Press();
				mouse.Release();
				mouse.Press();
				mouse.Release();
				await WindowHelper.WaitForIdle();

				Assert.AreEqual(Word, SUT.SelectedText, "The double-clicked word, with its trailing space, as in a first paragraph");
				Assert.AreEqual(At(target, 0).Offset, SUT.SelectionStart!.Offset, "Selection start");
				Assert.AreEqual(At(target, 0).Offset + Word.Length, SUT.SelectionEnd!.Offset, "Selection end");

				// The highlight is drawn from the same offsets: it is as wide as the word up to its last letter.
				var wordEnd = At(target, Word.Length - 1).GetCharacterRect(LogicalDirection.Backward);
				var a = start.X;
				var b = wordEnd.X;
				var shot = await UITestHelper.ScreenShot(SUT);
				int left = int.MaxValue, right = -1;
				for (var y = (int)start.Y; y < Math.Min(shot.Height, (int)(start.Y + start.Height)); y++)
				{
					for (var x = 0; x < shot.Width; x++)
					{
						var c = shot.GetPixel(x, y);
						if (c.R > 200 && c.G < 60 && c.B < 60)
						{
							left = Math.Min(left, x);
							right = Math.Max(right, x);
						}
					}
				}

				Assert.IsTrue(right - left + 1 >= Math.Abs(b - a) - 1, $"The highlight covers x {left}..{right}, narrower than the word ({Math.Abs(b - a):0.#} px)");
			}
			finally
			{
				WindowHelper.WindowContent = null;
			}
		}

		[TestMethod]
		[GitHubWorkItem("https://github.com/unoplatform/uno/issues/26923")]
		[Timeout(120_000)]
		[DataRow("none")]
		[DataRow("one")]
		[DataRow("three")]
		[DataRow("linebreak")]
		[DataRow("nested")]
		public async Task When_Word_After_Paragraphs_Is_Tapped(string before)
		{
			var SUT = CreateDocument(before, out var target);

			try
			{
				await UITestHelper.Load(SUT);

				var start = At(target, 0).GetCharacterRect(LogicalDirection.Forward);
				var letter = At(target, 2).GetCharacterRect(LogicalDirection.Forward);
				var injector = InputInjector.TryCreate() ?? throw new InvalidOperationException("Failed to init the InputInjector");
				using var finger = injector.GetFinger();
				finger.Press(SUT.TransformToVisual(null).TransformPoint(new Point(letter.X, start.Y + start.Height / 2)));
				finger.Release();
				await WindowHelper.WaitForIdle();

				// A tap selects the word without its trailing space (FindBoundaryType.ForwardExact).
				Assert.AreEqual("Wonderful", SUT.SelectedText, "The tapped word");
				Assert.AreEqual(At(target, 0).Offset, SUT.SelectionStart!.Offset, "Selection start");
			}
			finally
			{
				WindowHelper.WindowContent = null;
			}
		}

		// "sunny" is not the first word of its paragraph: its start comes from the word breaker, not from the paragraph's edge.
		[TestMethod]
		[GitHubWorkItem("https://github.com/unoplatform/uno/issues/26923")]
		[Timeout(120_000)]
		[DataRow("none", false)]
		[DataRow("one", false)]
		[DataRow("two", false)]
		[DataRow("none", true)]
		[DataRow("one", true)]
		[DataRow("two", true)]
		public async Task When_Second_Word_After_Paragraphs_Is_Selected(string before, bool tap)
		{
			var SUT = CreateDocument(before, out var target);

			try
			{
				await UITestHelper.Load(SUT);

				var start = At(target, 0).GetCharacterRect(LogicalDirection.Forward);
				var letter = At(target, 12).GetCharacterRect(LogicalDirection.Forward);
				var point = SUT.TransformToVisual(null).TransformPoint(new Point(letter.X, start.Y + start.Height / 2));
				var injector = InputInjector.TryCreate() ?? throw new InvalidOperationException("Failed to init the InputInjector");
				if (tap)
				{
					using var finger = injector.GetFinger();
					finger.Press(point);
					finger.Release();
				}
				else
				{
					using var mouse = injector.GetMouse();
					mouse.MoveTo(point);
					await WindowHelper.WaitForIdle();
					mouse.Press();
					mouse.Release();
					mouse.Press();
					mouse.Release();
				}

				await WindowHelper.WaitForIdle();

				Assert.AreEqual("sunny", SUT.SelectedText, "The selected word, as in a first paragraph");
				// The end is the last paragraph's end, which the selection moves to the block's end with or without paragraphs.
				Assert.AreEqual(At(target, 10).Offset, SUT.SelectionStart!.Offset, "Selection start");
			}
			finally
			{
				WindowHelper.WindowContent = null;
			}
		}

		// With an overflow target, the word breaker reads the character index through the master's linked view
		// (LinkedRichTextBlockView.GetCharacterIndex).
		[TestMethod]
		[GitHubWorkItem("https://github.com/unoplatform/uno/issues/26923")]
		[Timeout(120_000)]
		[DataRow(false)]
		[DataRow(true)]
		public async Task When_Word_Of_Later_Paragraph_In_Overflow_Is_Selected(bool tap)
		{
			var master = CreateDocument("one", out var target);
			master.MaxLines = 1;
			var overflow = new RichTextBlockOverflow { Width = 300, Height = 60 };
			master.OverflowContentTarget = overflow;

			try
			{
				await UITestHelper.Load(new StackPanel { Children = { master, overflow } });
				Assert.IsTrue(master.HasOverflowContent, "Precondition: the second paragraph is in the overflow");

				var bounds = overflow.GetAbsoluteBounds();
				var point = new Point(bounds.X + 20, bounds.Y + 10);
				var injector = InputInjector.TryCreate() ?? throw new InvalidOperationException("Failed to init the InputInjector");
				if (tap)
				{
					using var finger = injector.GetFinger();
					finger.Press(point);
					finger.Release();
				}
				else
				{
					using var mouse = injector.GetMouse();
					mouse.MoveTo(point);
					await WindowHelper.WaitForIdle();
					mouse.Press();
					mouse.Release();
					mouse.Press();
					mouse.Release();
				}

				await WindowHelper.WaitForIdle();

				Assert.AreEqual(tap ? "Wonderful" : Word, master.SelectedText, "The selected word, as in the master");
				Assert.AreEqual(At(target, 0).Offset, master.SelectionStart!.Offset, "Selection start");
			}
			finally
			{
				WindowHelper.WindowContent = null;
			}
		}
	}
}
