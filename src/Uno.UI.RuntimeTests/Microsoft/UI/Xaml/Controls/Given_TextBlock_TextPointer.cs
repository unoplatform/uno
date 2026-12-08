using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Documents;
using Microsoft.UI.Xaml.Media;
using Uno.UI.RuntimeTests.Helpers;
using Windows.Foundation;
using static Private.Infrastructure.TestServices;

#nullable enable

namespace Uno.UI.RuntimeTests.Tests.Windows_UI_Xaml_Controls
{
	[TestClass]
	[RunsOnUIThread]
	public partial class Given_TextBlock_TextPointer
	{
		public enum Build
		{
			Text,
			Run,
			RichTextBlock,
		}

		private const double Tolerance = 1;

		private const string Hebrew = "אבג"; // alef, bet, gimel

		private static FrameworkElement Create(Build build, string text, Action<TextBlock>? configureBlock = null, Action<RichTextBlock>? configureRich = null)
		{
			if (build == Build.RichTextBlock)
			{
				var rich = new RichTextBlock { UseLayoutRounding = false, HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top };
				var paragraph = new Paragraph();
				paragraph.Inlines.Add(new Run { Text = text });
				rich.Blocks.Add(paragraph);
				configureRich?.Invoke(rich);
				return rich;
			}

			var block = new TextBlock { UseLayoutRounding = false, HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top };
			if (build == Build.Text)
			{
				block.Text = text;
			}
			else
			{
				block.Inlines.Add(new Run { Text = text });
			}

			configureBlock?.Invoke(block);
			return block;
		}

		// The pointer before the first character: in a TextBlock past the collection's and the Run's opening positions, in a
		// RichTextBlock the Run's own ContentStart.
		private static TextPointer FirstCharacter(FrameworkElement element)
			=> element is RichTextBlock rich
				? ((Run)((Paragraph)rich.Blocks[0]).Inlines[0]).ContentStart!
				: ((TextBlock)element).ContentStart.GetPositionAtOffset(2, LogicalDirection.Forward)!;

		// The width of a TextBlock holding only this text, laid out as the element under test is.
		private static double WidthOf(string text, Action<TextBlock>? configure = null)
		{
			var block = new TextBlock { Text = text, UseLayoutRounding = false };
			configure?.Invoke(block);
			block.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
			return block.DesiredSize.Width;
		}

		private static double[] ForwardX(TextPointer first, int count)
			=> Enumerable.Range(0, count + 1)
				.Select(i => first.GetPositionAtOffset(i, LogicalDirection.Forward)!.GetCharacterRect(LogicalDirection.Forward).X)
				.ToArray();

		private static string Format(IEnumerable<double> values) => string.Join(", ", values.Select(v => v.ToString("0.000", CultureInfo.InvariantCulture)));

		private static void AssertClose(double[] expected, double[] actual, string what)
			=> Assert.IsTrue(
				expected.Length == actual.Length && expected.Zip(actual).All(p => Math.Abs(p.First - p.Second) <= Tolerance),
				$"{what}: expected [{Format(expected)}], got [{Format(actual)}]");

		[TestMethod]
		[DataRow(Build.Text)]
		[DataRow(Build.Run)]
		[DataRow(Build.RichTextBlock)]
		[RequiresScaling(1f)]
		public async Task When_ContentStart_GetCharacterRect(Build build)
		{
			var sut = Create(build, "Ag");
			await UITestHelper.Load(sut);

			var first = FirstCharacter(sut);
			var height = sut.ActualHeight;
			AssertClose(new[] { 0, WidthOf("A"), WidthOf("Ag") }, ForwardX(first, 2), "Each character's leading edge");

			for (var i = 0; i <= 2; i++)
			{
				var rect = first.GetPositionAtOffset(i, LogicalDirection.Forward)!.GetCharacterRect(LogicalDirection.Forward);
				Assert.AreEqual(0, rect.Y, Tolerance, $"Top at {i}");
				Assert.AreEqual(height, rect.Height, Tolerance, $"Line height at {i}");
				Assert.AreEqual(0, rect.Width, $"Width at {i}");
			}
		}

		// The Text row is in the .skia.cs part: WinUI's fast path differs there.
		[TestMethod]
		[RequiresScaling(1f)]
		public Task When_ContentStart_Offsets_Before_Text() => CheckOffsetsBeforeText(Build.Run);

		private static async Task CheckOffsetsBeforeText(Build build)
		{
			var sut = (TextBlock)Create(build, "Ag");
			await UITestHelper.Load(sut);

			// Offsets 0 to 4: the collection's opening, the Run's opening, 'A', 'g', the Run's closing.
			AssertClose(new[] { 0, 0, 0, WidthOf("A"), WidthOf("Ag") }, ForwardX(sut.ContentStart, 4), "Offsets from ContentStart");

			var end = sut.ContentEnd.GetCharacterRect(LogicalDirection.Forward);
			Assert.AreEqual(WidthOf("Ag"), end.X, Tolerance, "ContentEnd is after the last character");
		}

		[TestMethod]
		[DataRow(Build.Text)]
		[DataRow(Build.Run)]
		[DataRow(Build.RichTextBlock)]
		[RequiresScaling(1f)]
		public async Task When_ContentStart_GetCharacterRect_RightToLeft(Build build)
		{
			// In a right-to-left element the rects are in its own (mirrored) coordinates, so Hebrew reads from x = 0.
			var sut = Create(build, Hebrew, tb => tb.FlowDirection = FlowDirection.RightToLeft, rich => rich.FlowDirection = FlowDirection.RightToLeft);
			await UITestHelper.Load(sut);

			AssertClose(
				new[] { 0, WidthOf(Hebrew[..1]), WidthOf(Hebrew[..2]), WidthOf(Hebrew) },
				ForwardX(FirstCharacter(sut), 3),
				"Each character's leading edge");
		}

		[TestMethod]
		[DataRow(Build.Text)]
		[DataRow(Build.Run)]
		[DataRow(Build.RichTextBlock)]
		[RequiresScaling(1f)]
		public async Task When_ContentStart_GetCharacterRect_Mixed_Line(Build build)
		{
			// Left to right: "ab-", then the Hebrew run drawn right to left, its first letter at the line's right end.
			var text = "ab-" + Hebrew;
			var sut = Create(build, text);
			await UITestHelper.Load(sut);

			var total = WidthOf(text);
			var latin = WidthOf("ab-");
			var first = FirstCharacter(sut);
			AssertClose(
				new[] { 0, WidthOf("a"), WidthOf("ab"), total, total - WidthOf(Hebrew[..1]), total - WidthOf(Hebrew[..2]) },
				ForwardX(first, 5),
				"Each character's leading edge");

			// After the last letter (backward): its trailing edge, where the Hebrew run meets the Latin text.
			var end = first.GetPositionAtOffset(text.Length, LogicalDirection.Backward)!.GetCharacterRect(LogicalDirection.Backward);
			Assert.AreEqual(latin, end.X, Tolerance, "Trailing edge of the last letter");
		}

		[TestMethod]
		[DataRow(Build.Text, false)]
		[DataRow(Build.Run, false)]
		[DataRow(Build.RichTextBlock, false)]
		[DataRow(Build.Text, true)]
		[DataRow(Build.Run, true)]
		[DataRow(Build.RichTextBlock, true)]
		[RequiresScaling(1f)]
		public async Task When_ContentStart_GetCharacterRect_Padding(Build build, bool rightToLeft)
		{
			var padding = new Thickness(5, 7, 11, 13);
			var flow = rightToLeft ? FlowDirection.RightToLeft : FlowDirection.LeftToRight;
			var text = rightToLeft ? Hebrew : "Ag";
			var sut = Create(build, text, tb => { tb.Padding = padding; tb.FlowDirection = flow; }, rich => { rich.Padding = padding; rich.FlowDirection = flow; });
			await UITestHelper.Load(sut);

			var rect = FirstCharacter(sut).GetPositionAtOffset(1, LogicalDirection.Forward)!.GetCharacterRect(LogicalDirection.Forward);
			Assert.AreEqual(padding.Left + WidthOf(text[..1]), rect.X, Tolerance, "x after the first character, padding included");
			Assert.AreEqual(padding.Top, rect.Y, Tolerance, "y, padding included");
			Assert.AreEqual(sut.ActualHeight - padding.Top - padding.Bottom, rect.Height, Tolerance, "line height");
		}

		// An empty block still has a line: its rect is line-high at the padding's corner. The Text row is in the .skia.cs part.
		[TestMethod]
		[RequiresScaling(1f)]
		public Task When_Empty_With_Padding_GetCharacterRect() => CheckEmptyWithPadding(Build.Run);

		private static async Task CheckEmptyWithPadding(Build build)
		{
			var sut = (TextBlock)Create(build, "", tb => tb.Padding = new Thickness(5, 7, 11, 13));
			await UITestHelper.Load(sut, x => x.IsLoaded);

			var lineHeight = sut.ActualHeight - 7 - 13;
			Assert.IsTrue(lineHeight > 0, "The empty block has a line");
			for (var i = 0; i <= 2; i++)
			{
				var rect = sut.ContentStart.GetPositionAtOffset(i, LogicalDirection.Forward)!.GetCharacterRect(LogicalDirection.Forward);
				Assert.AreEqual(5, rect.X, Tolerance, $"x at {i}");
				Assert.AreEqual(7, rect.Y, Tolerance, $"y at {i}");
				Assert.AreEqual(lineHeight, rect.Height, Tolerance, $"Height at {i}");
			}
		}

		[TestMethod]
		[DataRow(Build.Text, false)]
		[DataRow(Build.Run, false)]
		[DataRow(Build.RichTextBlock, false)]
		[DataRow(Build.Text, true)]
		[DataRow(Build.Run, true)]
		[DataRow(Build.RichTextBlock, true)]
		[RequiresScaling(1f)]
		public async Task When_Wrapped_GetCharacterRect(Build build, bool rightToLeft)
		{
			var word = rightToLeft ? Hebrew : "Agx";
			var text = word + " " + word;
			var flow = rightToLeft ? FlowDirection.RightToLeft : FlowDirection.LeftToRight;
			var width = WidthOf(word) * 1.5;
			var sut = Create(
				build,
				text,
				tb => { tb.TextWrapping = TextWrapping.Wrap; tb.Width = width; tb.FlowDirection = flow; },
				rich => { rich.TextWrapping = TextWrapping.Wrap; rich.Width = width; rich.FlowDirection = flow; });
			await UITestHelper.Load(sut);

			var lineHeight = sut.ActualHeight / 2;
			var first = FirstCharacter(sut);
			var secondLine = first.GetPositionAtOffset(word.Length + 1, LogicalDirection.Forward)!;

			var forward = secondLine.GetCharacterRect(LogicalDirection.Forward);
			Assert.AreEqual(0, forward.X, Tolerance, "The second line's first character starts it");
			Assert.AreEqual(lineHeight, forward.Y, Tolerance, "on the second line");

			var afterSecond = secondLine.GetPositionAtOffset(1, LogicalDirection.Forward)!.GetCharacterRect(LogicalDirection.Forward);
			Assert.AreEqual(WidthOf(word[..1]), afterSecond.X, Tolerance, "The second line's second character");
			Assert.AreEqual(lineHeight, afterSecond.Y, Tolerance, "on the second line");

			var backward = first.GetPositionAtOffset(word.Length, LogicalDirection.Backward)!.GetCharacterRect(LogicalDirection.Backward);
			Assert.AreEqual(0, backward.Y, Tolerance, "After the first word: still the first line");
			Assert.AreEqual(WidthOf(word), backward.X, Tolerance, "at the first word's end");
		}

		// A character on a line MaxLines dropped isn't laid out: its rect is empty, as on WinUI. The Text row is in the .skia.cs part.
		[TestMethod]
		[RequiresScaling(1f)]
		public Task When_MaxLines_Drops_Line_GetCharacterRect() => CheckMaxLinesDropsLine(Build.Run);

		private static async Task CheckMaxLinesDropsLine(Build build)
		{
			var sut = (TextBlock)Create(build, "One\nTwo", tb => tb.MaxLines = 1);
			await UITestHelper.Load(sut);

			var first = FirstCharacter(sut);
			var kept = first.GetPositionAtOffset(3, LogicalDirection.Forward)!.GetCharacterRect(LogicalDirection.Forward);
			Assert.AreEqual(WidthOf("One"), kept.X, Tolerance, "The line break ends the kept line");

			var dropped = first.GetPositionAtOffset(4, LogicalDirection.Forward)!.GetCharacterRect(LogicalDirection.Forward);
			Assert.AreEqual(default(Rect), dropped, "A dropped character has no rect");
		}

		[TestMethod]
		[RequiresScaling(1f)]
		public async Task When_LineBreak_GetCharacterRect()
		{
			var sut = (TextBlock)Create(Build.Run, "ab");
			sut.Inlines.Add(new LineBreak());
			sut.Inlines.Add(new Run { Text = "cd" });
			await UITestHelper.Load(sut);

			// 0 the collection, 1 the Run, 2-3 "ab", 4 the Run's end, 5-6 the LineBreak (its separator on 6), 7 the Run, 8-9 "cd".
			Assert.AreEqual(12, sut.ContentEnd.Offset);
			var lineHeight = sut.ActualHeight / 2;
			var start = sut.ContentStart;

			var b = start.GetPositionAtOffset(3, LogicalDirection.Forward)!.GetCharacterRect(LogicalDirection.Forward);
			Assert.AreEqual(WidthOf("a"), b.X, Tolerance, "b on the first line");
			Assert.AreEqual(0, b.Y, Tolerance, "b on the first line");

			var c = start.GetPositionAtOffset(8, LogicalDirection.Forward)!.GetCharacterRect(LogicalDirection.Forward);
			Assert.AreEqual(0, c.X, Tolerance, "c starts the second line");
			Assert.AreEqual(lineHeight, c.Y, Tolerance, "c on the second line");

			var d = start.GetPositionAtOffset(9, LogicalDirection.Forward)!.GetCharacterRect(LogicalDirection.Forward);
			Assert.AreEqual(WidthOf("c"), d.X, Tolerance, "d on the second line");
			Assert.AreEqual(lineHeight, d.Y, Tolerance, "d on the second line");

			var end = sut.ContentEnd.GetCharacterRect(LogicalDirection.Forward);
			Assert.AreEqual(WidthOf("cd"), end.X, Tolerance, "ContentEnd after d");
			Assert.AreEqual(lineHeight, end.Y, Tolerance, "ContentEnd on the second line");
		}

		// Until the next layout, a changed block's positions have no place, as on WinUI's page node.
		[TestMethod]
		[RequiresScaling(1f)]
		public async Task When_Run_Text_Changed_Before_Layout_GetCharacterRect_Is_Empty()
		{
			var sut = (TextBlock)Create(Build.Run, "Ag");
			await UITestHelper.Load(sut);

			// A pointer taken from the changed content each time: WinUI drops pointers taken before a Run's text changes.
			Rect SecondCharacter() => sut.ContentStart.GetPositionAtOffset(3, LogicalDirection.Forward)!.GetCharacterRect(LogicalDirection.Forward);
			Assert.AreEqual(WidthOf("A"), SecondCharacter().X, Tolerance);

			var width = sut.ActualWidth;
			((Run)sut.Inlines[0]).Text = "Hello";
			Assert.AreEqual(default(Rect), SecondCharacter(), "Before the layout");

			await WindowHelper.WaitFor(() => sut.ActualWidth > width + 1);
			Assert.AreEqual(WidthOf("H"), SecondCharacter().X, Tolerance, "After the layout");
		}

		public enum NotLaidOut
		{
			Collapsed,
			CollapsedNoPointerBefore,
			CollapsedParent,
			Detached,
			CollapsedFontSize,
		}

		// A block that isn't measured keeps the layout of its old content: collapsed (CTextBlock::MeasureOverride doesn't run),
		// under a collapsed parent, or out of the tree. Its positions have no rect until it is laid out again.
		[TestMethod]
		[DataRow(NotLaidOut.Collapsed)]
		[DataRow(NotLaidOut.CollapsedNoPointerBefore)]
		[DataRow(NotLaidOut.CollapsedParent)]
		[DataRow(NotLaidOut.Detached)]
		[DataRow(NotLaidOut.CollapsedFontSize)]
		[RequiresScaling(1f)]
		public async Task When_Changed_While_Not_Laid_Out_GetCharacterRect_Is_Empty(NotLaidOut how)
		{
			var sut = (TextBlock)Create(Build.Run, "Ag");
			var host = new Border { Child = sut, HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top };
			await UITestHelper.Load(new StackPanel { Children = { host } });

			Rect SecondCharacter() => sut.ContentStart.GetPositionAtOffset(3, LogicalDirection.Forward)!.GetCharacterRect(LogicalDirection.Forward);
			if (how != NotLaidOut.CollapsedNoPointerBefore)
			{
				Assert.AreEqual(WidthOf("A"), SecondCharacter().X, Tolerance, "Laid out");
			}

			switch (how)
			{
				case NotLaidOut.CollapsedParent:
					host.Visibility = Visibility.Collapsed;
					break;
				case NotLaidOut.Detached:
					host.Child = null;
					break;
				default:
					sut.Visibility = Visibility.Collapsed;
					break;
			}
			await WindowHelper.WaitForIdle();

			if (how == NotLaidOut.CollapsedFontSize)
			{
				sut.FontSize = 28;
			}
			else
			{
				((Run)sut.Inlines[0]).Text = "Hello";
			}
			await WindowHelper.WaitForIdle();
			Assert.AreEqual(default(Rect), SecondCharacter(), "Changed, not laid out since");

			switch (how)
			{
				case NotLaidOut.CollapsedParent:
					host.Visibility = Visibility.Visible;
					break;
				case NotLaidOut.Detached:
					host.Child = sut;
					break;
				default:
					sut.Visibility = Visibility.Visible;
					break;
			}

			var expected = how == NotLaidOut.CollapsedFontSize ? WidthOf("A", tb => tb.FontSize = 28) : WidthOf("H");
			await WindowHelper.WaitFor(() => Math.Abs(SecondCharacter().X - expected) < Tolerance, message: "The new layout's rect");
		}

		// A block out of the tree has no rects even when nothing changed, on WinUI and on Uno.
		[TestMethod]
		[DataRow(FlowDirection.LeftToRight)]
		[DataRow(FlowDirection.RightToLeft)]
		[RequiresScaling(1f)]
		public async Task When_Detached_Unchanged_GetCharacterRect_Is_Empty(FlowDirection flow)
		{
			var sut = (TextBlock)Create(Build.Run, "Ag", tb => tb.FlowDirection = flow);
			var host = new Border { Child = sut };
			await UITestHelper.Load(new StackPanel { Children = { host } });

			Rect SecondCharacter() => sut.ContentStart.GetPositionAtOffset(3, LogicalDirection.Forward)!.GetCharacterRect(LogicalDirection.Forward);
			Assert.AreNotEqual(default(Rect), SecondCharacter(), "Laid out");

			host.Child = null;
			Assert.AreEqual(default(Rect), SecondCharacter(), "Removed");
			await WindowHelper.WaitForIdle();
			Assert.AreEqual(default(Rect), SecondCharacter(), "Out of the tree");
		}

		// A block laid out before it was ever in the tree, then inserted collapsed, has no rects until it is shown.
		[TestMethod]
		[DataRow(FlowDirection.LeftToRight)]
		[DataRow(FlowDirection.RightToLeft)]
		[RequiresScaling(1f)]
		public async Task When_Laid_Out_Offline_Inserted_Collapsed_GetCharacterRect_Is_Empty(FlowDirection flow)
		{
			var sut = (TextBlock)Create(Build.Run, "Ag", tb => tb.FlowDirection = flow);
			sut.Measure(new Size(200, 100));
			sut.Arrange(new Rect(0, 0, 200, 100));
			sut.Visibility = Visibility.Collapsed;
			await UITestHelper.Load(new StackPanel { Children = { sut } }, x => x.IsLoaded);
			await WindowHelper.WaitForIdle();

			var rect = sut.ContentStart.GetPositionAtOffset(3, LogicalDirection.Forward)!.GetCharacterRect(LogicalDirection.Forward);
			Assert.AreEqual(default(Rect), rect, "Inserted collapsed");
		}

		public enum LayoutInput
		{
			FlowDirection,
			InheritedFlowDirection,
			TextScaleFactor,
			TextDecorations,
			Theme,
		}

		// Inputs of the block itself that WinUI lays the content out again for (CTextBlock::OnPropertySetImpl and
		// MarkInheritedPropertyDirty; a theme switch measured): a collapsed block has no rect from the change until it is laid
		// out again. The Run holds its own direction and scale flag, so only the block's paragraph changes for those.
		[TestMethod]
		[DataRow(LayoutInput.FlowDirection, FlowDirection.LeftToRight)]
		[DataRow(LayoutInput.FlowDirection, FlowDirection.RightToLeft)]
		[DataRow(LayoutInput.InheritedFlowDirection, FlowDirection.LeftToRight)]
		[DataRow(LayoutInput.InheritedFlowDirection, FlowDirection.RightToLeft)]
		[DataRow(LayoutInput.TextScaleFactor, FlowDirection.LeftToRight)]
		[DataRow(LayoutInput.TextScaleFactor, FlowDirection.RightToLeft)]
		[DataRow(LayoutInput.TextDecorations, FlowDirection.LeftToRight)]
		[DataRow(LayoutInput.TextDecorations, FlowDirection.RightToLeft)]
		[DataRow(LayoutInput.Theme, FlowDirection.LeftToRight)]
		[DataRow(LayoutInput.Theme, FlowDirection.RightToLeft)]
		[RequiresScaling(1f)]
		public async Task When_Layout_Input_Changed_While_Collapsed_GetCharacterRect_Is_Empty(LayoutInput input, FlowDirection from)
		{
			var flips = input is LayoutInput.FlowDirection or LayoutInput.InheritedFlowDirection;
			var to = !flips ? from : from == FlowDirection.LeftToRight ? FlowDirection.RightToLeft : FlowDirection.LeftToRight;
			void RunKeepsItsValue(TextBlock block)
			{
				var run = (Run)block.Inlines[0];
				run.FlowDirection = from;
				run.IsTextScaleFactorEnabled = true;
			}

			var sut = (TextBlock)Create(Build.Run, "Ag", RunKeepsItsValue);
			var host = new Border { Child = sut, FlowDirection = from, HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top };

			// The same block laid out with the changed input from the start.
			var reference = (TextBlock)Create(Build.Run, "Ag", tb => { RunKeepsItsValue(tb); tb.IsTextScaleFactorEnabled = input != LayoutInput.TextScaleFactor; });
			var referenceHost = new Border { Child = reference, FlowDirection = to, HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top };
			await UITestHelper.Load(new StackPanel { Children = { host, referenceHost } });

			static Rect SecondCharacter(TextBlock block) => block.ContentStart.GetPositionAtOffset(3, LogicalDirection.Forward)!.GetCharacterRect(LogicalDirection.Forward);
			Assert.AreNotEqual(default(Rect), SecondCharacter(sut), "Laid out");

			sut.Visibility = Visibility.Collapsed;
			await WindowHelper.WaitForIdle();
			IDisposable? theme = null;
			try
			{
				switch (input)
				{
					case LayoutInput.FlowDirection:
						sut.FlowDirection = to;
						break;
					case LayoutInput.InheritedFlowDirection:
						host.FlowDirection = to;
						break;
					case LayoutInput.TextScaleFactor:
						sut.IsTextScaleFactorEnabled = false;
						break;
					case LayoutInput.TextDecorations:
						sut.TextDecorations = global::Windows.UI.Text.TextDecorations.Underline;
						break;
					case LayoutInput.Theme:
						theme = ThemeHelper.UseDarkTheme();
						break;
				}
				await WindowHelper.WaitForIdle();
				Assert.AreEqual(default(Rect), SecondCharacter(sut), "Changed, not laid out since");

				sut.Visibility = Visibility.Visible;
				var expected = SecondCharacter(reference);
				await WindowHelper.WaitFor(
					() => SecondCharacter(sut) is var actual && Math.Abs(actual.X - expected.X) < Tolerance && Math.Abs(actual.Y - expected.Y) < Tolerance && actual.Height > 0,
					message: "The new layout's rect");
			}
			finally
			{
				theme?.Dispose();
			}
		}

		public enum BrushChange
		{
			BlockForeground,
			RunForeground,
			LinkForeground,
		}

		// A brush only changes the drawing (CTextBlock::OnPropertySetImpl, MarkInheritedPropertyDirty and OnContentChanged only
		// re-render for it): a collapsed block keeps answering with the layout it was drawn with.
		[TestMethod]
		[DataRow(BrushChange.BlockForeground, FlowDirection.LeftToRight)]
		[DataRow(BrushChange.BlockForeground, FlowDirection.RightToLeft)]
		[DataRow(BrushChange.RunForeground, FlowDirection.LeftToRight)]
		[DataRow(BrushChange.RunForeground, FlowDirection.RightToLeft)]
		[DataRow(BrushChange.LinkForeground, FlowDirection.LeftToRight)]
		[DataRow(BrushChange.LinkForeground, FlowDirection.RightToLeft)]
		[RequiresScaling(1f)]
		public async Task When_Brush_Changed_While_Collapsed_GetCharacterRect_Answers(BrushChange change, FlowDirection flow)
		{
			var link = new Hyperlink();
			link.Inlines.Add(new Run { Text = "g" });
			var sut = new TextBlock { UseLayoutRounding = false, FlowDirection = flow, HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top };
			sut.Inlines.Add(new Run { Text = "A" });
			sut.Inlines.Add(link);
			await UITestHelper.Load(sut);

			Rect SecondCharacter() => ((Run)link.Inlines[0]).ContentStart!.GetCharacterRect(LogicalDirection.Forward);
			var laidOut = SecondCharacter();
			Assert.AreNotEqual(default(Rect), laidOut, "Laid out");

			// A collapsed block keeps the layout it was drawn with, mirrored as it was drawn.
			sut.Visibility = Visibility.Collapsed;
			await WindowHelper.WaitForIdle();
			Assert.AreEqual(laidOut, SecondCharacter(), "Collapsed");
			var red = new SolidColorBrush(global::Microsoft.UI.Colors.Red);
			switch (change)
			{
				case BrushChange.BlockForeground:
					sut.Foreground = red;
					break;
				case BrushChange.RunForeground:
					((Run)sut.Inlines[0]).Foreground = red;
					break;
				case BrushChange.LinkForeground:
					link.Foreground = red;
					break;
			}
			await WindowHelper.WaitForIdle();
			Assert.AreEqual(laidOut, SecondCharacter(), "Only the drawing changed");
		}

		[TestMethod]
		[DataRow(Build.Text, TextAlignment.Center)]
		[DataRow(Build.Run, TextAlignment.Center)]
		[DataRow(Build.RichTextBlock, TextAlignment.Center)]
		[DataRow(Build.Text, TextAlignment.Right)]
		[DataRow(Build.Run, TextAlignment.Right)]
		[DataRow(Build.RichTextBlock, TextAlignment.Right)]
		[RequiresScaling(1f)]
		public async Task When_Aligned_GetCharacterRect(Build build, TextAlignment alignment)
		{
			var width = Math.Round(WidthOf("Ag") * 3);
			var sut = Create(
				build,
				"Ag",
				tb => { tb.TextAlignment = alignment; tb.Width = width; tb.UseLayoutRounding = true; },
				rich => { rich.TextAlignment = alignment; rich.Width = width; rich.UseLayoutRounding = true; });
			await UITestHelper.Load(sut);

			var textWidth = WidthOf("Ag");
			var left = alignment == TextAlignment.Center ? (width - textWidth) / 2 : width - textWidth;
			AssertClose(new[] { left, left + WidthOf("A"), left + textWidth }, ForwardX(FirstCharacter(sut), 2), "Each character's leading edge");
		}

		// The rect spans the line box. The Text rows are in the .skia.cs part: WinUI's fast path gives the glyph's box there.
		[TestMethod]
		[DataRow(Build.Run, LineStackingStrategy.MaxHeight)]
		[DataRow(Build.RichTextBlock, LineStackingStrategy.MaxHeight)]
		[DataRow(Build.Run, LineStackingStrategy.BlockLineHeight)]
		[DataRow(Build.RichTextBlock, LineStackingStrategy.BlockLineHeight)]
		[RequiresScaling(1f)]
		public Task When_LineHeight_GetCharacterRect(Build build, LineStackingStrategy strategy) => CheckLineHeight(build, strategy);

		private static async Task CheckLineHeight(Build build, LineStackingStrategy strategy)
		{
			var sut = Create(
				build,
				"Ag",
				tb => { tb.LineHeight = 40; tb.LineStackingStrategy = strategy; },
				rich => { rich.LineHeight = 40; rich.LineStackingStrategy = strategy; });
			await UITestHelper.Load(sut);

			var rect = FirstCharacter(sut).GetPositionAtOffset(1, LogicalDirection.Forward)!.GetCharacterRect(LogicalDirection.Forward);
			Assert.AreEqual(WidthOf("A"), rect.X, Tolerance, "x");
			Assert.AreEqual(0, rect.Y, Tolerance, "The line's top");
			Assert.AreEqual(sut.ActualHeight, rect.Height, Tolerance, "The line's height");
		}

		[TestMethod]
		[DataRow(Build.Text, false)]
		[DataRow(Build.Run, false)]
		[DataRow(Build.Text, true)]
		[DataRow(Build.Run, true)]
		[RequiresScaling(1f)]
		public async Task When_Trimmed_GetCharacterRect(Build build, bool rightToLeft)
		{
			var word = rightToLeft ? Hebrew : "Agx";
			var text = string.Concat(Enumerable.Repeat(word + " ", 10));
			var sut = (TextBlock)Create(build, text, tb =>
			{
				tb.TextTrimming = TextTrimming.CharacterEllipsis;
				tb.Width = WidthOf(word) * 3;
				tb.FlowDirection = rightToLeft ? FlowDirection.RightToLeft : FlowDirection.LeftToRight;
			});
			await UITestHelper.Load(sut);

			// Before the ellipsis the characters keep their places; every rect stays on the one line, inside the block.
			var first = FirstCharacter(sut);
			Assert.AreEqual(WidthOf(word[..1]), first.GetPositionAtOffset(1, LogicalDirection.Forward)!.GetCharacterRect(LogicalDirection.Forward).X, Tolerance);
			for (var i = 0; i <= text.Length; i += 5)
			{
				var rect = first.GetPositionAtOffset(i, LogicalDirection.Forward)!.GetCharacterRect(LogicalDirection.Forward);
				Assert.AreEqual(0, rect.Y, Tolerance, $"Offset {i} on the line");
				Assert.IsTrue(rect.X >= -Tolerance && rect.X <= sut.ActualWidth + Tolerance, $"Offset {i} inside the block: {rect.X} of {sut.ActualWidth}");
			}
		}

		[TestMethod]
		[GitHubWorkItem("https://github.com/unoplatform/uno/issues/27087")]
		public async Task When_TextPointer_Offsets_Match_WinUI()
		{
			var run = new Run { Text = "a" };
			var italic = new Italic();
			italic.Inlines.Add(new Run { Text = "i" });
			var link = new Hyperlink();
			link.Inlines.Add(new Run { Text = "link" });
			var sut = new TextBlock();
			sut.Inlines.Add(run);
			sut.Inlines.Add(italic);
			sut.Inlines.Add(link);
			var text = new TextBlock { Text = "Ag" };
			await UITestHelper.Load(new StackPanel { Children = { sut, text } });

			Assert.AreEqual(0, sut.ContentStart.Offset);
			Assert.AreEqual(18, sut.ContentEnd.Offset);
			Assert.AreEqual(LogicalDirection.Backward, sut.ContentStart.LogicalDirection);
			Assert.AreEqual(LogicalDirection.Forward, sut.ContentEnd.LogicalDirection);
			Assert.AreSame(sut, sut.ContentStart.VisualParent);
			Assert.AreSame(sut, sut.ContentEnd.VisualParent);
			Assert.AreSame(sut, sut.ContentStart.Parent);

			// A block filled through Text numbers its positions as one Run.
			Assert.AreEqual(0, text.ContentStart.Offset);
			Assert.AreEqual(6, text.ContentEnd.Offset);
			Assert.AreSame(text, text.ContentEnd.VisualParent);

			// The pointers of the inlines and of the block agree.
			Assert.AreEqual(sut.ContentStart.GetPositionAtOffset(10, LogicalDirection.Forward)!.GetCharacterRect(LogicalDirection.Forward), link.ContentStart!.GetCharacterRect(LogicalDirection.Forward));
		}

		[TestMethod]
		[GitHubWorkItem("https://github.com/unoplatform/uno/issues/27083")]
		public async Task When_TextPointer_VisualParent_Is_TextBlock()
		{
			var run = new Run { Text = "a" };
			var italicRun = new Run { Text = "i" };
			var italic = new Italic { Inlines = { italicRun } };
			var linkRun = new Run { Text = "link" };
			var link = new Hyperlink { Inlines = { linkRun } };
			var sut = new TextBlock { Inlines = { run, italic, link } };

			var detachedRun = new Run { Text = "a" };
			var detached = new TextBlock { Inlines = { detachedRun } };

			await UITestHelper.Load(sut);

			var pointers = new (string name, TextPointer? pointer)[]
			{
				("Run.ContentStart", run.ContentStart),
				("Run.ContentEnd", run.ContentEnd),
				("Italic.ContentStart", italic.ContentStart),
				("Italic > Run.ContentStart", italicRun.ContentStart),
				("Hyperlink.ContentStart", link.ContentStart),
				("Hyperlink.ContentEnd", link.ContentEnd),
				("Hyperlink.ElementStart", link.ElementStart),
				("Hyperlink.ElementEnd", link.ElementEnd),
				("Hyperlink > Run.ContentStart", linkRun.ContentStart),
			};

			foreach (var (name, pointer) in pointers)
			{
				Assert.IsNotNull(pointer, name);
				Assert.AreSame(sut, pointer.VisualParent, name);
			}

			Assert.IsNull(detachedRun.ContentStart!.VisualParent, "A TextBlock never laid out holds no position yet");
		}

		[TestMethod]
		public async Task When_Select_With_TextPointers()
		{
			var sut = new TextBlock { Text = "Hello world", IsTextSelectionEnabled = true };
			var disabled = new TextBlock { Text = "Hello world" };
			await UITestHelper.Load(new StackPanel { Children = { sut, disabled } });

			// A selectable block that has been drawn has an empty selection; one that hasn't has none.
			var detached = new TextBlock { Text = "Hello world", IsTextSelectionEnabled = true };
			Assert.IsNull(detached.SelectionStart);
			Assert.IsNotNull(sut.SelectionStart);
			Assert.AreEqual(sut.SelectionStart.Offset, sut.SelectionEnd!.Offset);

			var start = sut.ContentStart;
			sut.Select(start.GetPositionAtOffset(8, LogicalDirection.Forward)!, start.GetPositionAtOffset(13, LogicalDirection.Forward)!);
			Assert.AreEqual("world", sut.SelectedText);
			Assert.AreEqual(8, sut.SelectionStart!.Offset);
			Assert.AreEqual(13, sut.SelectionEnd!.Offset);
			AssertSelectionOrdered(sut);

			// The selection keeps the positions it was given, the collection's own included.
			sut.Select(start, sut.ContentEnd);
			Assert.AreEqual("Hello world", sut.SelectedText);
			Assert.AreEqual(0, sut.SelectionStart!.Offset);
			Assert.AreEqual(15, sut.SelectionEnd!.Offset);
			AssertSelectionOrdered(sut);

			// An empty selection.
			sut.Select(start.GetPositionAtOffset(2, LogicalDirection.Forward)!, start.GetPositionAtOffset(2, LogicalDirection.Forward)!);
			Assert.AreEqual("", sut.SelectedText);
			Assert.AreEqual(2, sut.SelectionStart!.Offset);
			AssertSelectionOrdered(sut);

			var disabledStart = disabled.ContentStart;
			disabled.Select(disabledStart, disabled.ContentEnd);
			Assert.AreEqual("", disabled.SelectedText, "No selection while selection is disabled");
			Assert.IsNull(disabled.SelectionStart);
		}

		public enum SelectionChange
		{
			BlockFontWeight,
			BlockForeground,
			RunForeground,
			RunText,
		}

		// A formatting change keeps the selection where Select put it; a content change resets it (CTextBlock::OnContentChanged).
		[TestMethod]
		[DataRow(SelectionChange.BlockFontWeight)]
		[DataRow(SelectionChange.BlockForeground)]
		[DataRow(SelectionChange.RunForeground)]
		[DataRow(SelectionChange.RunText)]
		public async Task When_Changed_After_Select_SelectionStart(SelectionChange change)
		{
			var sut = new TextBlock { IsTextSelectionEnabled = true };
			sut.Inlines.Add(new Run { Text = "Hello world" });
			await UITestHelper.Load(sut);
			sut.Select(sut.ContentStart, sut.ContentEnd);

			var run = (Run)sut.Inlines[0];
			switch (change)
			{
				case SelectionChange.BlockFontWeight:
					sut.FontWeight = global::Microsoft.UI.Text.FontWeights.Bold;
					break;
				case SelectionChange.BlockForeground:
					sut.Foreground = new SolidColorBrush(global::Microsoft.UI.Colors.Red);
					break;
				case SelectionChange.RunForeground:
					run.Foreground = new SolidColorBrush(global::Microsoft.UI.Colors.Red);
					break;
				case SelectionChange.RunText:
					run.Text = "Hello there";
					break;
			}
			await WindowHelper.WaitForIdle();

			if (change == SelectionChange.RunText)
			{
				Assert.AreEqual("", sut.SelectedText, "A content change empties the selection");
				Assert.AreEqual(sut.SelectionStart!.Offset, sut.SelectionEnd!.Offset);
			}
			else
			{
				Assert.AreEqual("Hello world", sut.SelectedText);
				Assert.AreEqual(0, sut.SelectionStart!.Offset, "SelectionStart");
				Assert.AreEqual(15, sut.SelectionEnd!.Offset, "SelectionEnd");
			}
		}

		private static void AssertSelectionOrdered(TextBlock sut)
		{
			Assert.IsTrue(sut.SelectionStart!.Offset <= sut.SelectionEnd!.Offset, $"SelectionStart {sut.SelectionStart.Offset} <= SelectionEnd {sut.SelectionEnd.Offset}");
			Assert.IsTrue(sut.SelectionEnd.Offset <= sut.ContentEnd.Offset, $"SelectionEnd {sut.SelectionEnd.Offset} <= ContentEnd {sut.ContentEnd.Offset}");
		}

		// TextSelectionManager::Select fails a reversed pair, or positions of another element, with E_UNEXPECTED.
		[TestMethod]
		[DataRow(false)]
		[DataRow(true)]
		public async Task When_Select_Reversed_Or_Other_Element_Throws(bool rich)
		{
			FrameworkElement Make()
			{
				if (rich)
				{
					var paragraph = new Paragraph();
					paragraph.Inlines.Add(new Run { Text = "Hello world" });
					var block = new RichTextBlock();
					block.Blocks.Add(paragraph);
					return block;
				}

				return new TextBlock { Text = "Hello world", IsTextSelectionEnabled = true };
			}

			var sut = Make();
			var other = Make();
			await UITestHelper.Load(new StackPanel { Children = { sut, other } });

			TextPointer ContentStart(FrameworkElement element) => element is RichTextBlock r ? r.ContentStart! : ((TextBlock)element).ContentStart;
			void Select(TextPointer anchor, TextPointer moving)
			{
				if (sut is RichTextBlock r)
				{
					r.Select(anchor, moving);
				}
				else
				{
					((TextBlock)sut).Select(anchor, moving);
				}
			}

			void AssertThrows(string what, Action action)
			{
				try
				{
					action();
				}
				catch (Exception ex)
				{
#if HAS_UNO
					// WinUI fails with E_UNEXPECTED, which reaches .NET as another type.
					Assert.AreEqual(typeof(InvalidOperationException), ex.GetType(), what);
#endif
					_ = ex;
					return;
				}

				Assert.Fail($"{what} throws");
			}

			var start = ContentStart(sut);
			var otherStart = ContentStart(other);
			AssertThrows("A reversed pair", () => Select(start.GetPositionAtOffset(7, LogicalDirection.Forward)!, start.GetPositionAtOffset(2, LogicalDirection.Forward)!));
			AssertThrows("Another element's positions", () => Select(otherStart.GetPositionAtOffset(2, LogicalDirection.Forward)!, otherStart.GetPositionAtOffset(7, LogicalDirection.Forward)!));
			AssertThrows("One position of another element", () => Select(start.GetPositionAtOffset(2, LogicalDirection.Forward)!, otherStart.GetPositionAtOffset(7, LogicalDirection.Forward)!));
		}

		[TestMethod]
		[RequiresScaling(1f)]
		public async Task When_Inlines_Added_Then_ContentEnd()
		{
			var sut = new TextBlock { UseLayoutRounding = false, HorizontalAlignment = HorizontalAlignment.Left };
			sut.Inlines.Add(new Run { Text = "Ag" });
			await UITestHelper.Load(sut);
			Assert.AreEqual(6, sut.ContentEnd.Offset);
			var start = sut.ContentStart;

			// Map a position before the change, so the change has to refresh what the block knows of its content.
			Assert.AreEqual(sut.ActualWidth, sut.ContentEnd.GetCharacterRect(LogicalDirection.Forward).X, Tolerance);

			var bold = new Bold();
			bold.Inlines.Add(new Run { Text = "xy" });
			var width = sut.ActualWidth;
			sut.Inlines.Add(bold);
			await WindowHelper.WaitFor(() => sut.ActualWidth > width + 1);

			// "Ag" (4) and the Bold holding "xy" (2 + 4), inside the collection's two.
			Assert.AreEqual(12, sut.ContentEnd.Offset);
			Assert.AreEqual(sut.ActualWidth, sut.ContentEnd.GetCharacterRect(LogicalDirection.Forward).X, Tolerance);

			// The pointer taken before the change maps through the new content: 'y' sits after the Bold's and its Run's openings.
			Assert.AreEqual(WidthOf("Agx", tb => tb.FontWeight = Microsoft.UI.Text.FontWeights.Normal), start.GetPositionAtOffset(8, LogicalDirection.Forward)!.GetCharacterRect(LogicalDirection.Forward).X, 2);

			((Run)bold.Inlines[0]).Text = "xyz";
			await WindowHelper.WaitForIdle();
			Assert.AreEqual(13, sut.ContentEnd.Offset);
		}

	}
}
