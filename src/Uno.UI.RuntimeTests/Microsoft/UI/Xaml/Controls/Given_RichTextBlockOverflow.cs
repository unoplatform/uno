using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Windows.Foundation;
using Microsoft.UI;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Documents;
using Microsoft.UI.Xaml.Media;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Uno.UI.RuntimeTests.Helpers;
using static Private.Infrastructure.TestServices;
using Rectangle = System.Drawing.Rectangle;

#nullable enable

namespace Uno.UI.RuntimeTests.Tests.Windows_UI_Xaml_Controls
{
	[TestClass]
	[RunsOnUIThread]
	public class Given_RichTextBlockOverflow
	{
		private const string LongText =
			"Line one of the content. Line two of the content. Line three of the content. " +
			"Line four of the content. Line five of the content. Line six of the content. " +
			"Line seven of the content. Line eight of the content. Line nine of the content.";

		[TestMethod]
		public void When_OverflowContentTarget_Closes_A_Cycle()
		{
			// The chain walks follow OverflowContentTarget until it is null, so a cycle never terminates.
			// WinUI rejects the assignment outright rather than letting one form.
			var self = new RichTextBlockOverflow();

			Assert.ThrowsExactly<ArgumentException>(
				() => self.OverflowContentTarget = self,
				"A self-referencing OverflowContentTarget should be rejected");
			Assert.IsNull(self.OverflowContentTarget, "The rejected value must not be committed");

			var first = new RichTextBlockOverflow();
			var second = new RichTextBlockOverflow();
			first.OverflowContentTarget = second;

			Assert.ThrowsExactly<ArgumentException>(
				() => second.OverflowContentTarget = first,
				"Linking back onto an earlier link in the chain should be rejected");
			Assert.IsNull(second.OverflowContentTarget, "The rejected value must not be committed");
			Assert.AreEqual(second, first.OverflowContentTarget, "The valid forward link should survive the rejection");
		}

		[TestMethod]
		public async Task When_Content_Overflows_To_Target()
		{
			var master = new RichTextBlock { Width = 180, MaxLines = 2 };
			var paragraph = new Paragraph();
			paragraph.Inlines.Add(new Run { Text = LongText });
			master.Blocks.Add(paragraph);

			var overflow = new RichTextBlockOverflow { Width = 180 };
			master.OverflowContentTarget = overflow;

			var panel = new StackPanel();
			panel.Children.Add(master);
			panel.Children.Add(overflow);

			try
			{
				WindowHelper.WindowContent = panel;
				await WindowHelper.WaitForLoaded(panel);
				await WindowHelper.WaitForIdle();

				Assert.IsTrue(master.HasOverflowContent, "Master should report overflow content (MaxLines=2 with long text)");
				Assert.AreEqual(master, overflow.ContentSource, "Overflow ContentSource should be the master");
				Assert.IsTrue(overflow.ActualHeight > 0, $"Overflow should render its content slice (height {overflow.ActualHeight})");
			}
			finally
			{
				WindowHelper.WindowContent = null;
			}
		}

		// A paragraph that starts in an overflow is laid out again when its text changes: the overflow is as wide as the new
		// text, and an element hosted after it moves along.
		[TestMethod]
		[DataRow(1, FlowDirection.LeftToRight)]
		[DataRow(2, FlowDirection.LeftToRight)]
		[DataRow(1, FlowDirection.RightToLeft)]
		public async Task When_Text_Changes_Overflow_Shows_New_Text(int column, FlowDirection flowDirection)
		{
			var (oldText, newText) = flowDirection == FlowDirection.RightToLeft ? ("אב", "אב גד הו") : ("Ag", "Ag more text");
			Paragraph ParagraphOf(string text, out Run run, out Border element)
			{
				run = new Run { Text = text };
				element = new Border { Width = 10, Height = 10 };
				return new Paragraph { Inlines = { run, new InlineUIContainer { Child = element } } };
			}

			// One line per element: the changed paragraph is the first of the given overflow.
			var master = new RichTextBlock { MaxLines = 1, FlowDirection = flowDirection, UseLayoutRounding = false };
			var overflows = new[]
			{
				new RichTextBlockOverflow { MaxLines = 1, FlowDirection = flowDirection, UseLayoutRounding = false },
				new RichTextBlockOverflow { FlowDirection = flowDirection, UseLayoutRounding = false },
			};
			for (var i = 0; i < column; i++)
			{
				master.Blocks.Add(new Paragraph { Inlines = { new Run { Text = oldText } } });
			}
			master.Blocks.Add(ParagraphOf(oldText, out var changed, out var hosted));
			master.OverflowContentTarget = overflows[0];
			overflows[0].OverflowContentTarget = overflows[1];
			var overflow = overflows[column - 1];
			var reference = new RichTextBlock { FlowDirection = flowDirection, UseLayoutRounding = false };
			reference.Blocks.Add(ParagraphOf(newText, out _, out var referenceHosted));

			var panel = new StackPanel { Children = { master, overflows[0], overflows[1], reference } };
			await UITestHelper.Load(panel);
			var before = overflow.DesiredSize.Width;

			changed.Text = newText;
			await WindowHelper.WaitForIdle();
			await UITestHelper.WaitForRender();

			double Left(FrameworkElement element, UIElement host) => element.TransformToVisual(host).TransformPoint(default).X;
			var message = $"overflow {column} {flowDirection}: width {before} -> {overflow.DesiredSize.Width}, the new text's {reference.DesiredSize.Width}";
			Assert.IsGreaterThan(before + 5, reference.DesiredSize.Width, message);
			Assert.AreEqual(reference.DesiredSize.Width, overflow.DesiredSize.Width, 0.05, message);
			Assert.AreEqual(Left(referenceHosted, reference), Left(hosted, overflow), 0.5, message);
		}

		// An overflow can be measured before the element it continues, when it comes first in the visual tree. It must not
		// keep the text that element broke before the change, also when the new text breaks at the same index. WinUI does.
		[TestMethod]
		[PlatformCondition(ConditionMode.Exclude, RuntimeTestPlatforms.WinAppSDK)]
		[DataRow(FlowDirection.LeftToRight)]
		[DataRow(FlowDirection.RightToLeft)]
		public async Task When_Text_Changes_Overflow_Measured_First_Shows_New_Text(FlowDirection flowDirection)
		{
			const string oldText = "iii";
			const string newText = "WWW";

			// One paragraph with a line per element, and an object on the last one.
			(RichTextBlock Master, RichTextBlockOverflow[] Overflows, Border Hosted) CreateChain(string text)
			{
				var hosted = new Border { Width = 10, Height = 10 };
				var master = new RichTextBlock { MaxLines = 1, FlowDirection = flowDirection, UseLayoutRounding = false };
				master.Blocks.Add(new Paragraph
				{
					Inlines =
					{
						new Run { Text = text }, new LineBreak(),
						new Run { Text = text }, new LineBreak(),
						new Run { Text = text }, new InlineUIContainer { Child = hosted },
					},
				});
				var overflows = new[]
				{
					new RichTextBlockOverflow { MaxLines = 1, FlowDirection = flowDirection, UseLayoutRounding = false },
					new RichTextBlockOverflow { FlowDirection = flowDirection, UseLayoutRounding = false },
				};
				master.OverflowContentTarget = overflows[0];
				overflows[0].OverflowContentTarget = overflows[1];
				return (master, overflows, hosted);
			}

			var (master, overflows, hosted) = CreateChain(oldText);
			var (referenceMaster, referenceOverflows, referenceHosted) = CreateChain(newText);
			var panel = new StackPanel
			{
				Children = { overflows[1], overflows[0], master, referenceMaster, referenceOverflows[0], referenceOverflows[1] },
			};
			await UITestHelper.Load(panel);
			var before = overflows[1].DesiredSize.Width;

			foreach (var run in ((Paragraph)master.Blocks[0]).Inlines.OfType<Run>())
			{
				run.Text = newText;
			}
			await WindowHelper.WaitForIdle();
			await UITestHelper.WaitForRender();

			double Left(FrameworkElement element, UIElement host) => element.TransformToVisual(host).TransformPoint(default).X;
			for (var i = 0; i < overflows.Length; i++)
			{
				var message = $"overflow {i + 1}: width {overflows[i].DesiredSize.Width}, the new text's {referenceOverflows[i].DesiredSize.Width}; overflow 2 before {before}";
				Assert.IsGreaterThan(before + 5, referenceOverflows[1].DesiredSize.Width, message);
				Assert.AreEqual(referenceOverflows[i].DesiredSize.Width, overflows[i].DesiredSize.Width, 0.05, message);
			}
			Assert.AreEqual(Left(referenceHosted, referenceOverflows[1]), Left(hosted, overflows[1]), 0.5);
		}

		// The same when the new text is too short to reach the overflow that is measured first: there is nothing to resume.
		[TestMethod]
		public async Task When_Text_Gets_Shorter_Overflow_Measured_First_Is_Emptied()
		{
			var paragraph = new Paragraph
			{
				Inlines = { new Run { Text = "one" }, new LineBreak(), new Run { Text = "two" }, new LineBreak(), new Run { Text = "three" } },
			};
			var master = new RichTextBlock { MaxLines = 1, Blocks = { paragraph } };
			var overflows = new[] { new RichTextBlockOverflow { MaxLines = 1 }, new RichTextBlockOverflow() };
			master.OverflowContentTarget = overflows[0];
			overflows[0].OverflowContentTarget = overflows[1];
			await UITestHelper.Load(new StackPanel { Children = { overflows[1], overflows[0], master } });
			Assert.IsGreaterThan(0, overflows[1].DesiredSize.Height);

			while (paragraph.Inlines.Count > 1)
			{
				paragraph.Inlines.RemoveAt(paragraph.Inlines.Count - 1);
			}
			master.UpdateLayout();
			await WindowHelper.WaitForIdle();

			Assert.AreEqual(0, overflows[0].DesiredSize.Height);
			Assert.AreEqual(0, overflows[1].DesiredSize.Height);
			Assert.IsFalse(master.HasOverflowContent);
			Assert.IsFalse(overflows[0].HasOverflowContent);
		}

		// An overflow that is hidden while the text gets shorter, and changes again, is empty when it is shown.
		// WinUI leaves its old size and hosted elements.
		[TestMethod]
		[PlatformCondition(ConditionMode.Exclude, RuntimeTestPlatforms.WinAppSDK)]
		public async Task When_Text_Changes_While_Overflow_Is_Collapsed()
		{
			Paragraph ParagraphOf(string text) => new() { Inlines = { new Run { Text = text } } };
			var hosted = new Border { Width = 10, Height = 10 };
			var last = ParagraphOf("three");
			last.Inlines.Add(new InlineUIContainer { Child = hosted });
			var master = new RichTextBlock { MaxLines = 1, Blocks = { ParagraphOf("one"), ParagraphOf("two"), last } };
			var overflows = new[] { new RichTextBlockOverflow { MaxLines = 1 }, new RichTextBlockOverflow() };
			master.OverflowContentTarget = overflows[0];
			overflows[0].OverflowContentTarget = overflows[1];
			await UITestHelper.Load(new StackPanel { Children = { master, overflows[0], overflows[1] } });
			Assert.AreEqual(overflows[1], VisualTreeHelper.GetParent(hosted));

			overflows[1].Visibility = Visibility.Collapsed;
			await WindowHelper.WaitForIdle();
			master.Blocks.RemoveAt(2);
			await WindowHelper.WaitForIdle();
			((Run)((Paragraph)master.Blocks[1]).Inlines[0]).Text = "deux";
			await WindowHelper.WaitForIdle();
			overflows[1].Visibility = Visibility.Visible;
			await WindowHelper.WaitForIdle();

			Assert.AreEqual(0, overflows[1].ActualHeight);
			Assert.AreEqual(0, VisualTreeHelper.GetChildrenCount(overflows[1]));
		}

		// An overflow that is taken out of the chain, and put back when there is less text, has no content to pass on.
		// WinUI still reports some.
		[TestMethod]
		[PlatformCondition(ConditionMode.Exclude, RuntimeTestPlatforms.WinAppSDK)]
		public async Task When_Overflow_Is_Reattached_After_Text_Gets_Shorter()
		{
			Paragraph ParagraphOf(string text) => new() { Inlines = { new Run { Text = text } } };
			var master = new RichTextBlock { MaxLines = 1, Blocks = { ParagraphOf("one"), ParagraphOf("two"), ParagraphOf("three") } };
			var overflow = new RichTextBlockOverflow { MaxLines = 1 };
			master.OverflowContentTarget = overflow;
			await UITestHelper.Load(new StackPanel { Children = { master, overflow } });
			Assert.IsTrue(overflow.HasOverflowContent);

			master.OverflowContentTarget = null;
			await WindowHelper.WaitForIdle();
			master.Blocks.RemoveAt(2);
			await WindowHelper.WaitForIdle();
			master.OverflowContentTarget = overflow;
			await WindowHelper.WaitForIdle();

			Assert.IsTrue(master.HasOverflowContent);
			Assert.IsFalse(overflow.HasOverflowContent);
		}

		[TestMethod]
		[GitHubWorkItem("https://github.com/unoplatform/uno/issues/26187")]
		public async Task When_IsTextTrimmedChanged_NotRaisedDuringLayout()
		{
			var master = new RichTextBlock { Width = 180, MaxLines = 1, TextTrimming = TextTrimming.CharacterEllipsis };
			var paragraph = new Paragraph();
			paragraph.Inlines.Add(new Run { Text = LongText });
			master.Blocks.Add(paragraph);

			var overflow = new RichTextBlockOverflow { MaxLines = 1 };
			master.OverflowContentTarget = overflow;
			var container = new Border { Width = 180, Child = overflow };

			var states = new List<bool>();
			overflow.IsTextTrimmedChanged += (s, e) => states.Add(overflow.IsTextTrimmed);

			var panel = new StackPanel();
			panel.Children.Add(master);
			panel.Children.Add(container);

			try
			{
				WindowHelper.WindowContent = panel;
				await WindowHelper.WaitForLoaded(panel);
				await WindowHelper.WaitForIdle();

				Assert.IsTrue(overflow.IsTextTrimmed, "Setup: overflow should be trimmed at 180px with MaxLines=1.");
				Assert.HasCount(1, states, "Setup: event should have been raised once.");

				container.Width = 5000;
				container.UpdateLayout();

				// WinUI queues IsTextTrimmedChanged and delivers it after the layout pass.
				Assert.HasCount(1, states, "IsTextTrimmedChanged was raised synchronously during layout.");

				await WindowHelper.WaitForIdle();

				Assert.IsFalse(overflow.IsTextTrimmed, "Overflow should not be trimmed at 5000px.");
				Assert.HasCount(2, states, "Event should be raised once the layout pass completes.");
			}
			finally
			{
				WindowHelper.WindowContent = null;
			}
		}

		[TestMethod]
		public async Task When_Content_Fits_No_Overflow()
		{
			var master = new RichTextBlock { Width = 400 };
			var paragraph = new Paragraph();
			paragraph.Inlines.Add(new Run { Text = "Short text that fits." });
			master.Blocks.Add(paragraph);

			var overflow = new RichTextBlockOverflow { Width = 400 };
			master.OverflowContentTarget = overflow;

			var panel = new StackPanel();
			panel.Children.Add(master);
			panel.Children.Add(overflow);

			try
			{
				WindowHelper.WindowContent = panel;
				await WindowHelper.WaitForLoaded(panel);
				await WindowHelper.WaitForIdle();

				Assert.IsFalse(master.HasOverflowContent, "Master should not report overflow when content fits");
			}
			finally
			{
				WindowHelper.WindowContent = null;
			}
		}

		[TestMethod]
		public async Task When_Overflow_BaselineOffset_Reflects_Content()
		{
			var master = new RichTextBlock { Width = 180, MaxLines = 2, FontSize = 24 };
			var paragraph = new Paragraph();
			paragraph.Inlines.Add(new Run { Text = LongText });
			master.Blocks.Add(paragraph);

			var overflow = new RichTextBlockOverflow { Width = 180 };
			master.OverflowContentTarget = overflow;

			var panel = new StackPanel();
			panel.Children.Add(master);
			panel.Children.Add(overflow);

			try
			{
				WindowHelper.WindowContent = panel;
				await WindowHelper.WaitForLoaded(panel);
				await WindowHelper.WaitForIdle();

				Assert.IsTrue(master.HasOverflowContent, "Master should overflow into the target");
				// The overflow's first-line baseline ≈ the font ascent of the flowed 24pt content.
				Assert.IsTrue(overflow.BaselineOffset > master.FontSize * 0.5 && overflow.BaselineOffset < master.FontSize * 1.5,
					$"Overflow BaselineOffset {overflow.BaselineOffset} should be a plausible first-line ascent for font size {master.FontSize}");
			}
			finally
			{
				WindowHelper.WindowContent = null;
			}
		}

		[TestMethod]
		public async Task When_Overflow_Exposes_Content_Pointers()
		{
			// ContentStart, ContentEnd and GetPositionFromPoint used to throw, so pagination readers and
			// column hit-testing crashed on every column after the first.
			var master = new RichTextBlock { Width = 180, MaxLines = 2, FontSize = 24 };
			var paragraph = new Paragraph();
			paragraph.Inlines.Add(new Run { Text = LongText });
			master.Blocks.Add(paragraph);

			var overflow = new RichTextBlockOverflow { Width = 180, Height = 200 };
			master.OverflowContentTarget = overflow;

			var panel = new StackPanel();
			panel.Children.Add(master);
			panel.Children.Add(overflow);

			try
			{
				WindowHelper.WindowContent = panel;
				await WindowHelper.WaitForLoaded(panel);
				await WindowHelper.WaitForIdle();

				Assert.IsTrue(master.HasOverflowContent, "Master should overflow into the target");

				var start = overflow.ContentStart;
				var end = overflow.ContentEnd;

				Assert.IsNotNull(start, "The overflow should expose the start of its content slice");
				Assert.IsNotNull(end, "The overflow should expose the end of its content slice");

				// The slice is the continuation, so it does not start at the container's beginning.
				Assert.IsTrue(start!.Offset > 0, $"The slice should start after the master's content (offset {start.Offset})");
				Assert.IsTrue(end!.Offset >= start.Offset, $"End {end.Offset} should not precede start {start.Offset}");

				var hit = overflow.GetPositionFromPoint(new Point(20, 10));
				Assert.IsNotNull(hit, "Hit-testing inside the overflow should yield a position");
			}
			finally
			{
				WindowHelper.WindowContent = null;
			}
		}

		[TestMethod]
		[DataRow(4, 400)]
		[DataRow(8, 400)]
		[DataRow(2, 120)]
		public async Task When_Overflow_Resumes_At_Master_Break(int maxLines, int overflowWidth)
		{
			// A link formats from the previous link's character break at its own width; line boundaries of the
			// master's narrower layout do not carry over.
			var master = new RichTextBlock { Width = 120, MaxLines = maxLines };
			var paragraph = new Paragraph();
			paragraph.Inlines.Add(new Run { Text = LongText });
			master.Blocks.Add(paragraph);

			var overflow = new RichTextBlockOverflow { Width = overflowWidth };
			master.OverflowContentTarget = overflow;

			var reference = new RichTextBlock { Width = 400 };
			var referenceParagraph = new Paragraph();
			referenceParagraph.Inlines.Add(new Run { Text = LongText });
			reference.Blocks.Add(referenceParagraph);

			var panel = new StackPanel();
			panel.Children.Add(master);
			panel.Children.Add(overflow);
			panel.Children.Add(reference);

			try
			{
				WindowHelper.WindowContent = panel;
				await WindowHelper.WaitForLoaded(panel);
				await WindowHelper.WaitForIdle();

				Assert.IsTrue(master.HasOverflowContent, "Master should overflow into the target");

				var masterEnd = master.ContentEnd;
				var overflowStart = overflow.ContentStart;
				if (masterEnd is null || overflowStart is null)
				{
					Assert.Fail($"The content pointers should be non-null (master end is null: {masterEnd is null}, overflow start is null: {overflowStart is null})");
					return;
				}

				Assert.AreEqual(masterEnd.Offset, overflowStart.Offset, "The overflow should start where the master ends");

				var firstHit = overflow.GetPositionFromPoint(new Point(0, 1));
				Assert.AreEqual(masterEnd.Offset, firstHit?.Offset, "The overflow's first line should start at the master's break");

				Assert.AreEqual(reference.ContentEnd?.Offset, overflow.ContentEnd?.Offset, "The overflow should end with the paragraph's last character");
			}
			finally
			{
				WindowHelper.WindowContent = null;
			}
		}

		[TestMethod]
		[PlatformSensitive]
		[RequiresScaling(1f)]
		public async Task When_Overflow_Detached_Stops_Painting()
		{
			// CRichTextBlockOverflow::ResetMaster deletes the page node, and the text rendered from it goes too.
			var (master, overflow, host) = CreatePaintedChain();

			try
			{
				WindowHelper.WindowContent = CreateSideBySide(master, host);
				await WindowHelper.WaitForLoaded(host);
				await WindowHelper.WaitForIdle();

				ImageAssert.HasColorInRectangle(await UITestHelper.ScreenShot(host), new Rectangle(0, 0, 180, 300), Colors.Red, tolerance: 10);

				master.OverflowContentTarget = null;
				await WindowHelper.WaitForIdle();

				ImageAssert.DoesNotHaveColorInRectangle(await UITestHelper.ScreenShot(host), new Rectangle(0, 0, 180, 300), Colors.Red, tolerance: 10);
				Assert.IsNull(overflow.ContentStart, "A detached overflow has no content");

				master.OverflowContentTarget = overflow;
				await WindowHelper.WaitForIdle();

				ImageAssert.HasColorInRectangle(await UITestHelper.ScreenShot(host), new Rectangle(0, 0, 180, 300), Colors.Red, tolerance: 10);
			}
			finally
			{
				WindowHelper.WindowContent = null;
			}
		}

		[TestMethod]
		[PlatformSensitive]
		[RequiresScaling(1f)]
		public async Task When_Master_Content_Removed_Overflow_Stops_Painting()
		{
			var (master, _, host) = CreatePaintedChain();

			try
			{
				WindowHelper.WindowContent = CreateSideBySide(master, host);
				await WindowHelper.WaitForLoaded(host);
				await WindowHelper.WaitForIdle();

				ImageAssert.HasColorInRectangle(await UITestHelper.ScreenShot(host), new Rectangle(0, 0, 180, 300), Colors.Red, tolerance: 10);

				master.Blocks.Clear();
				await WindowHelper.WaitForIdle();
				master.UpdateLayout();

				Assert.IsFalse(master.HasOverflowContent, "An empty master has nothing to overflow");
				ImageAssert.DoesNotHaveColorInRectangle(await UITestHelper.ScreenShot(host), new Rectangle(0, 0, 180, 300), Colors.Red, tolerance: 10);
			}
			finally
			{
				WindowHelper.WindowContent = null;
			}
		}

		[TestMethod]
		[DataRow(2, 120)]
		[DataRow(4, 400)]
		public async Task When_Overflow_Hit_Tests_Near_And_Far(int maxLines, int overflowWidth)
		{
			// The overflow's view resolves its master (CRichTextBlockOverflow::GetMaster), so hits anywhere in the
			// slice map to the right container position, not just the slice start.
			var master = new RichTextBlock { Width = 120, MaxLines = maxLines };
			var paragraph = new Paragraph();
			paragraph.Inlines.Add(new Run { Text = LongText });
			master.Blocks.Add(paragraph);

			var overflow = new RichTextBlockOverflow { Width = overflowWidth };
			master.OverflowContentTarget = overflow;

			var reference = new RichTextBlock { Width = 400 };
			var referenceParagraph = new Paragraph();
			referenceParagraph.Inlines.Add(new Run { Text = LongText });
			reference.Blocks.Add(referenceParagraph);

			var panel = new StackPanel();
			panel.Children.Add(master);
			panel.Children.Add(overflow);
			panel.Children.Add(reference);

			try
			{
				WindowHelper.WindowContent = panel;
				await WindowHelper.WaitForLoaded(panel);
				await WindowHelper.WaitForIdle();

				var near = overflow.GetPositionFromPoint(new Point(0, 1));
				var far = overflow.GetPositionFromPoint(new Point(overflow.ActualWidth - 1, overflow.ActualHeight - 1));
				var referenceFar = reference.GetPositionFromPoint(new Point(reference.ActualWidth - 1, reference.ActualHeight - 1));
				if (near is null || far is null || referenceFar is null)
				{
					Assert.Fail($"Hit-testing should yield positions (near is null: {near is null}, far is null: {far is null}, reference is null: {referenceFar is null})");
					return;
				}

				Assert.AreEqual(master.ContentEnd?.Offset, near.Offset, "A hit at the start of the slice should be the master's break");
				Assert.AreEqual(referenceFar.Offset, far.Offset, "A hit at the end of the slice should be the paragraph's end");
				Assert.IsTrue(far.Offset > near.Offset, $"The far hit ({far.Offset}) should be past the near hit ({near.Offset})");
			}
			finally
			{
				WindowHelper.WindowContent = null;
			}
		}

		[TestMethod]
		public async Task When_Inline_Objects_Split_Across_The_Break()
		{
			// Each link formats only the objects it lays out, so an object stays hosted by the page that shows it.
			var masterChild = new Border { Width = 20, Height = 20, Background = new SolidColorBrush(Colors.Blue) };
			var overflowChild = new Border { Width = 20, Height = 20, Background = new SolidColorBrush(Colors.Green) };

			var paragraph = new Paragraph();
			paragraph.Inlines.Add(new Run { Text = "AB" });
			paragraph.Inlines.Add(new InlineUIContainer { Child = masterChild });
			paragraph.Inlines.Add(new Run { Text = LongText });
			paragraph.Inlines.Add(new InlineUIContainer { Child = overflowChild });

			var master = new RichTextBlock { Width = 300, MaxLines = 1 };
			master.Blocks.Add(paragraph);

			var overflow = new RichTextBlockOverflow { Width = 300 };
			master.OverflowContentTarget = overflow;

			var panel = new StackPanel();
			panel.Children.Add(master);
			panel.Children.Add(overflow);

			try
			{
				WindowHelper.WindowContent = panel;
				await WindowHelper.WaitForLoaded(panel);
				await WindowHelper.WaitForIdle();
				panel.UpdateLayout();

				Assert.IsTrue(master.HasOverflowContent, "Precondition: the text should overflow");
				Assert.AreSame(master, VisualTreeHelper.GetParent(masterChild), "An object before the break should stay hosted by the master");
				Assert.AreSame(overflow, VisualTreeHelper.GetParent(overflowChild), "An object past the break should be hosted by the overflow");
			}
			finally
			{
				WindowHelper.WindowContent = null;
			}
		}

		[TestMethod]
		[DataRow(false)]
		[DataRow(true)]
		public async Task When_Overflow_Resumes_After_Hard_Break(bool useLineBreakElement)
		{
			// The master's page ends on a hard line break, so the overflow starts exactly past it.
			Paragraph CreateParagraph()
			{
				var paragraph = new Paragraph();
				if (useLineBreakElement)
				{
					paragraph.Inlines.Add(new Run { Text = "First" });
					paragraph.Inlines.Add(new LineBreak());
					paragraph.Inlines.Add(new Run { Text = LongText });
				}
				else
				{
					paragraph.Inlines.Add(new Run { Text = "First\r\n" + LongText });
				}

				return paragraph;
			}

			var master = new RichTextBlock { Width = 300, MaxLines = 1 };
			master.Blocks.Add(CreateParagraph());

			var overflow = new RichTextBlockOverflow { Width = 300 };
			master.OverflowContentTarget = overflow;

			var reference = new RichTextBlock { Width = 300 };
			reference.Blocks.Add(CreateParagraph());

			var panel = new StackPanel();
			panel.Children.Add(master);
			panel.Children.Add(overflow);
			panel.Children.Add(reference);

			try
			{
				WindowHelper.WindowContent = panel;
				await WindowHelper.WaitForLoaded(panel);
				await WindowHelper.WaitForIdle();
				panel.UpdateLayout();

				Assert.IsTrue(master.HasOverflowContent, "Precondition: the content should overflow");

				var masterEnd = master.ContentEnd;
				var overflowStart = overflow.ContentStart;
				var firstHit = overflow.GetPositionFromPoint(new Point(0, 1));

				// The unsplit reference's second line starts with the same character as the overflow.
				var referenceHit = reference.GetPositionFromPoint(new Point(0, master.ActualHeight + 1));
				if (masterEnd is null || overflowStart is null || firstHit is null || referenceHit is null)
				{
					Assert.Fail($"The pointers should be non-null (master end is null: {masterEnd is null}, overflow start is null: {overflowStart is null}, hit is null: {firstHit is null}, reference is null: {referenceHit is null})");
					return;
				}

				Assert.AreEqual(masterEnd.Offset, overflowStart.Offset, "The overflow should start where the master ends");
				Assert.AreEqual(referenceHit.Offset, firstHit.Offset, "The overflow's first line should start right past the hard break");
			}
			finally
			{
				WindowHelper.WindowContent = null;
			}
		}

		[TestMethod]
		public async Task When_Overflow_Padding_Changes_At_Same_Width()
		{
			// CRichTextBlockOverflow::SetValue invalidates the content measure of the chain for a Padding change.
			var master = new RichTextBlock { Width = 200, MaxLines = 1 };
			var paragraph = new Paragraph();
			paragraph.Inlines.Add(new Run { Text = LongText });
			master.Blocks.Add(paragraph);

			var overflow = new RichTextBlockOverflow { Width = 200 };
			master.OverflowContentTarget = overflow;

			var panel = new StackPanel();
			panel.Children.Add(master);
			panel.Children.Add(overflow);

			try
			{
				WindowHelper.WindowContent = panel;
				await WindowHelper.WaitForLoaded(panel);
				await WindowHelper.WaitForIdle();

				var heightBefore = overflow.ActualHeight;

				// Horizontal padding only: the height can grow only by re-wrapping the text.
				overflow.Padding = new Thickness(0, 0, 100, 0);
				await WindowHelper.WaitForIdle();
				panel.UpdateLayout();

				Assert.IsTrue(overflow.ActualHeight > heightBefore, $"Narrowing the content box should re-wrap the text (height {heightBefore} -> {overflow.ActualHeight})");
			}
			finally
			{
				WindowHelper.WindowContent = null;
			}
		}

		[TestMethod]
		public async Task When_Master_Hit_Tests_With_Overflow()
		{
			// CRichTextBlock::GetTextPositionFromPoint queries this element's standalone view, not the linked view
			// of the whole chain, so attaching an overflow must not change what a point in the master resolves to.
			var master = new RichTextBlock { Width = 200, MaxLines = 3 };
			var paragraph = new Paragraph();
			paragraph.Inlines.Add(new Run { Text = LongText });
			master.Blocks.Add(paragraph);

			var overflow = new RichTextBlockOverflow { Width = 200 };
			master.OverflowContentTarget = overflow;

			var reference = new RichTextBlock { Width = 200 };
			var referenceParagraph = new Paragraph();
			referenceParagraph.Inlines.Add(new Run { Text = LongText });
			reference.Blocks.Add(referenceParagraph);

			var panel = new StackPanel();
			panel.Children.Add(master);
			panel.Children.Add(overflow);
			panel.Children.Add(reference);

			try
			{
				WindowHelper.WindowContent = panel;
				await WindowHelper.WaitForLoaded(panel);
				await WindowHelper.WaitForIdle();
				panel.UpdateLayout();

				Assert.IsTrue(master.HasOverflowContent, "Precondition: the content should overflow");

				var probe = new Point(master.ActualWidth / 2, master.ActualHeight / 2);
				var hit = master.GetPositionFromPoint(probe);
				var referenceHit = reference.GetPositionFromPoint(probe);
				if (hit is null || referenceHit is null)
				{
					Assert.Fail($"Hit-testing should yield positions (hit is null: {hit is null}, reference is null: {referenceHit is null})");
					return;
				}

				Assert.AreEqual(referenceHit.Offset, hit.Offset, "A point in the master should resolve as it does without an overflow");
			}
			finally
			{
				WindowHelper.WindowContent = null;
			}
		}

		[TestMethod]
		[PlatformSensitive]
		[RequiresScaling(1f)]
		[DataRow("Selection")]
		[DataRow("Highlighter")]
		public async Task When_Master_Highlight_Changes_Overflow_Repaints(string change)
		{
			// CRichTextBlock::InvalidateRender and the NotifyAllOverflowContentSelection* walks reach every overflow
			// column, which paints the master's selection and highlighters over its own slice.
			var (master, _, host) = CreatePaintedChain();
			master.IsTextSelectionEnabled = true;
			master.SelectionHighlightColor = new SolidColorBrush(Colors.Blue);

			try
			{
				WindowHelper.WindowContent = CreateSideBySide(master, host);
				await WindowHelper.WaitForLoaded(host);
				await WindowHelper.WaitForIdle();

				ImageAssert.DoesNotHaveColorInRectangle(await UITestHelper.ScreenShot(host), new Rectangle(0, 0, 180, 300), Colors.Blue, tolerance: 10);

				if (change == "Selection")
				{
					master.Focus(FocusState.Programmatic);
					master.SelectAll();
				}
				else
				{
					var highlighter = new TextHighlighter { Background = new SolidColorBrush(Colors.Blue) };
					highlighter.Ranges.Add(new TextRange { StartIndex = 0, Length = LongText.Length });
					master.TextHighlighters.Add(highlighter);
				}

				await WindowHelper.WaitForIdle();

				ImageAssert.HasColorInRectangle(await UITestHelper.ScreenShot(host), new Rectangle(0, 0, 180, 300), Colors.Blue, tolerance: 10);
			}
			finally
			{
				WindowHelper.WindowContent = null;
			}
		}

		private static (RichTextBlock Master, RichTextBlockOverflow Overflow, Grid Host) CreatePaintedChain()
		{
			var master = new RichTextBlock
			{
				Width = 180,
				MaxLines = 2,
				FontSize = 32,
				Foreground = new SolidColorBrush(Colors.Red),
				VerticalAlignment = VerticalAlignment.Top,
			};
			var paragraph = new Paragraph();
			paragraph.Inlines.Add(new Run { Text = LongText });
			master.Blocks.Add(paragraph);

			var overflow = new RichTextBlockOverflow { Width = 180, VerticalAlignment = VerticalAlignment.Top };
			master.OverflowContentTarget = overflow;

			var host = new Grid { Width = 180, Height = 300, Background = new SolidColorBrush(Colors.White) };
			host.Children.Add(overflow);

			return (master, overflow, host);
		}

		private static StackPanel CreateSideBySide(UIElement master, UIElement host)
		{
			var panel = new StackPanel { Orientation = Orientation.Horizontal };
			panel.Children.Add(master);
			panel.Children.Add(host);
			return panel;
		}
	}
}
