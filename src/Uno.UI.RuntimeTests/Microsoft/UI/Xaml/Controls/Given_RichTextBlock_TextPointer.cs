using System;
using System.Collections.Generic;
using System.Globalization;
using System.Threading.Tasks;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Documents;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Uno.UI.RuntimeTests.Helpers;
using Windows.Foundation;
using static Private.Infrastructure.TestServices;

#nullable enable

namespace Uno.UI.RuntimeTests.Tests.Windows_UI_Xaml_Controls
{
	[TestClass]
	[RunsOnUIThread]
	public class Given_RichTextBlock_TextPointer
	{
		private static RichTextBlock BuildSut()
		{
			var sut = new RichTextBlock { Width = 300 };
			var paragraph = new Paragraph();
			paragraph.Inlines.Add(new Run { Text = "Hello world from RichTextBlock" });
			sut.Blocks.Add(paragraph);
			return sut;
		}

		[TestMethod]
		public async Task When_ContentStart_ContentEnd()
		{
			var SUT = BuildSut();
			try
			{
				WindowHelper.WindowContent = SUT;
				await WindowHelper.WaitForLoaded(SUT);
				await WindowHelper.WaitForIdle();

				var start = SUT.ContentStart;
				var end = SUT.ContentEnd;

				if (start is null || end is null)
				{
					Assert.Fail($"ContentStart and ContentEnd should be non-null on populated content (start is null: {start is null}, end is null: {end is null})");
					return;
				}

				Assert.IsTrue(end.Offset > start.Offset, $"ContentEnd ({end.Offset}) should be past ContentStart ({start.Offset})");
			}
			finally
			{
				WindowHelper.WindowContent = null;
			}
		}

		[TestMethod]
		public async Task When_GetPositionFromPoint()
		{
			var SUT = BuildSut();
			try
			{
				WindowHelper.WindowContent = SUT;
				await WindowHelper.WaitForLoaded(SUT);
				await WindowHelper.WaitForIdle();

				// A point well inside the laid-out content should resolve to a valid pointer.
				var pointer = SUT.GetPositionFromPoint(new Point(5, 5));
				Assert.IsNotNull(pointer, "GetPositionFromPoint should return a pointer for an in-content point");
				Assert.IsTrue(pointer!.Offset >= SUT.ContentStart!.Offset, "Resolved offset should be within content");
			}
			finally
			{
				WindowHelper.WindowContent = null;
			}
		}

		[TestMethod]
		public async Task When_GetPositionFromPoint_Advances_With_X()
		{
			var SUT = BuildSut();
			try
			{
				WindowHelper.WindowContent = SUT;
				await WindowHelper.WaitForLoaded(SUT);
				await WindowHelper.WaitForIdle();

				var y = SUT.ActualHeight / 2;
				var near = SUT.GetPositionFromPoint(new Point(2, y));
				var far = SUT.GetPositionFromPoint(new Point(SUT.ActualWidth - 2, y));

				Assert.IsNotNull(near, "left-edge hit should resolve");
				Assert.IsNotNull(far, "right-edge hit should resolve");

				// Hit-testing must not mirror the x coordinate for an LTR paragraph
				// (UnicodeTextLine.AlignmentFollowsReadingOrder).
				Assert.IsTrue(far!.Offset > near!.Offset,
					$"Offset at the right edge ({far.Offset}) should exceed the offset at the left edge ({near.Offset})");
			}
			finally
			{
				WindowHelper.WindowContent = null;
			}
		}

		[TestMethod]
		public async Task When_GetCharacterRect_Returns_Bounds()
		{
			var SUT = BuildSut();
			try
			{
				WindowHelper.WindowContent = SUT;
				await WindowHelper.WaitForLoaded(SUT);
				await WindowHelper.WaitForIdle();

				var start = SUT.ContentStart;
				Assert.IsNotNull(start, "ContentStart should be non-null on populated content");

				// Exercises ParagraphNode.TextRangeToTextBounds -> UnicodeTextLine.GetTextBounds.
				var rect = start!.GetCharacterRect(LogicalDirection.Forward);

				Assert.IsTrue(rect.Height > 0, $"Character rect should have a positive height (was {rect.Height})");
				Assert.IsTrue(rect.X >= 0 && rect.Y >= 0, $"Character rect should sit inside the control (was {rect.X},{rect.Y})");
			}
			finally
			{
				WindowHelper.WindowContent = null;
			}
		}

		[TestMethod]
		[RequiresScaling(1f)]
		public async Task When_CharacterRect_Round_Trips_A_Point()
		{
			// Two runs, so container positions carry the reserved element edges and drift from the flat
			// character space the layout nodes measure in. Hit-testing a point yields a container
			// position, so asking that position for its rect must land back on the same point - it did
			// not while the view offset a container position straight into the flat node.
			var SUT = new RichTextBlock { Width = 400, FontSize = 24, TextWrapping = TextWrapping.NoWrap };
			var paragraph = new Paragraph();
			paragraph.Inlines.Add(new Run { Text = "AAAA" });
			paragraph.Inlines.Add(new Run { Text = "BBBB" });
			SUT.Blocks.Add(paragraph);

			try
			{
				await UITestHelper.Load(SUT);

				// Near the end of the text, where the container/flat drift is largest.
				var probe = new Point(SUT.ActualWidth > 0 ? 120 : 0, SUT.ActualHeight / 2);
				var pointer = SUT.GetPositionFromPoint(probe);

				if (pointer is null)
				{
					Assert.Fail("Hit-testing inside the text should yield a position");
					return;
				}

				var rect = pointer.GetCharacterRect(LogicalDirection.Forward);
				Assert.IsTrue(
					System.Math.Abs(rect.X - probe.X) < 20,
					$"The rect for the hit-tested position should land back near the probe (probe {probe.X}, rect {rect.X}, offset {pointer.Offset})");
			}
			finally
			{
				WindowHelper.WindowContent = null;
			}
		}

		[TestMethod]
		[RequiresScaling(1f)]
		[DataRow("a\U0001F600b\U0001F600c", DisplayName = "Supplementary characters")]
		[DataRow("éxéy", DisplayName = "Combining sequences")]
		public async Task When_Clusters_Span_Several_Code_Units(string text)
		{
			// A position counts UTF-16 code units, so a cluster covers several positions but is a single caret
			// stop. The second paragraph catches drift carried over from the first.
			var SUT = new RichTextBlock { FontSize = 24, TextWrapping = TextWrapping.NoWrap };
			var runs = new[] { new Run { Text = text }, new Run { Text = text } };
			foreach (var run in runs)
			{
				var paragraph = new Paragraph();
				paragraph.Inlines.Add(run);
				SUT.Blocks.Add(paragraph);
			}

			try
			{
				await UITestHelper.Load(SUT);

				var stops = new List<int>(StringInfo.ParseCombiningCharacters(text)) { text.Length };

				for (var r = 0; r < runs.Length; r++)
				{
					var previousX = double.NegativeInfinity;
					foreach (var stop in stops)
					{
						var pointer = runs[r].ContentStart?.GetPositionAtOffset(stop, LogicalDirection.Forward);
						if (pointer is null)
						{
							Assert.Fail($"Paragraph {r}: the caret stop at {stop} should have a position");
							return;
						}

						// The end of the text is measured from its last cluster's trailing edge.
						var rect = pointer.GetCharacterRect(stop == text.Length ? LogicalDirection.Backward : LogicalDirection.Forward);
						Assert.IsTrue(rect.X > previousX, $"Paragraph {r}: the caret stop at {stop} should be right of the previous one (was {rect.X}, previous {previousX})");
						previousX = rect.X;

						if (stop == text.Length)
						{
							continue;
						}

						var hit = SUT.GetPositionFromPoint(new Point(rect.X + 1, rect.Y + rect.Height / 2));
						Assert.AreEqual<int?>(pointer.Offset, hit?.Offset, $"Paragraph {r}: hit-testing the caret stop at {stop} should land back on it");
					}
				}
			}
			finally
			{
				WindowHelper.WindowContent = null;
			}
		}

		// A LineBreak takes no room: the caret after it, measured backward, stands on its line where the line ends in the
		// paragraph's direction, as the caret after the line's last character does.
		[TestMethod]
		[DataRow("alpha bravo", FlowDirection.LeftToRight, true)]
		[DataRow("alpha bravo", FlowDirection.LeftToRight, false)]
		[DataRow("אלף בית", FlowDirection.RightToLeft, true)]
		[DataRow("אלף בית", FlowDirection.RightToLeft, false)]
		[DataRow("مرحبا alpha", FlowDirection.RightToLeft, true)]
		[DataRow("مرحبا alpha", FlowDirection.RightToLeft, false)]
		public async Task When_LineBreak_Takes_No_Room(string text, FlowDirection flowDirection, bool trailing)
		{
			var run = new Run { Text = text };
			var lineBreak = new LineBreak();
			var paragraph = new Paragraph();
			paragraph.Inlines.Add(run);
			paragraph.Inlines.Add(lineBreak);
			if (!trailing)
			{
				paragraph.Inlines.Add(new Run { Text = "charlie" });
			}

			var sut = new RichTextBlock { Width = 300, FontSize = 24, FlowDirection = flowDirection };
			sut.Blocks.Add(paragraph);
			WindowHelper.WindowContent = sut;

			try
			{
				await WindowHelper.WaitForLoaded(sut);
				await WindowHelper.WaitForIdle();

				// Where the line ends: the caret farthest along it among the run's positions.
				var lineEnd = 0.0;
				for (var i = 0; i <= text.Length; i++)
				{
					var pointer = run.ContentStart!.GetPositionAtOffset(i, LogicalDirection.Forward)!;
					lineEnd = Math.Max(lineEnd, Math.Max(pointer.GetCharacterRect(LogicalDirection.Backward).X, pointer.GetCharacterRect(LogicalDirection.Forward).X));
				}

				var line = run.ContentStart!.GetCharacterRect(LogicalDirection.Forward);
				var afterBreak = lineBreak.ElementEnd!.GetCharacterRect(LogicalDirection.Backward);
				Assert.AreEqual(lineEnd, afterBreak.X, 0.5, $"the caret after the break ({afterBreak}) stands where its line ends ({lineEnd})");
				Assert.AreEqual(line.Y, afterBreak.Y, 0.5, $"the caret after the break ({afterBreak}) stands on the break's line ({line})");
			}
			finally
			{
				WindowHelper.WindowContent = null;
			}
		}
	}
}
