using System;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Data;
using Microsoft.UI.Xaml.Documents;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Uno.UI.RuntimeTests.Helpers;
using static Private.Infrastructure.TestServices;

#nullable enable

namespace Uno.UI.RuntimeTests.Tests.Windows_UI_Xaml_Controls
{
	// SelectedText of TextBlock and RichTextBlock: built when read, its change raised while something listens.
	[TestClass]
	[RunsOnUIThread]
	public class Given_TextBlock_SelectedText
	{
		private const string Short = "The quick brown fox jumps over the lazy dog";

		private static RichTextBlock CreateRichTextBlock(params string[] paragraphs)
		{
			var rtb = new RichTextBlock { IsTextSelectionEnabled = true };
			foreach (var text in paragraphs)
			{
				var paragraph = new Paragraph();
				paragraph.Inlines.Add(new Run { Text = text });
				rtb.Blocks.Add(paragraph);
			}
			return rtb;
		}

		// What a OneWay binding to each control's SelectedText shows after a programmatic selection.
		[TestMethod]
		public async Task When_Bound_Then_Selection_Reaches_Binding()
		{
			var textBlock = new TextBlock { IsTextSelectionEnabled = true, Text = Short };
			var richTextBlock = CreateRichTextBlock(Short);
			var fromTextBlock = new TextBlock();
			var fromRichTextBlock = new TextBlock();
			fromTextBlock.SetBinding(TextBlock.TextProperty, new Binding { Source = textBlock, Path = new PropertyPath(nameof(TextBlock.SelectedText)), Mode = BindingMode.OneWay });
			fromRichTextBlock.SetBinding(TextBlock.TextProperty, new Binding { Source = richTextBlock, Path = new PropertyPath(nameof(RichTextBlock.SelectedText)), Mode = BindingMode.OneWay });

			await UITestHelper.Load(new StackPanel { Children = { textBlock, richTextBlock, fromTextBlock, fromRichTextBlock } });

			textBlock.SelectAll();
			richTextBlock.SelectAll();
			await WindowHelper.WaitForIdle();

			Assert.AreEqual(Short, textBlock.SelectedText, "Precondition: TextBlock.SelectAll selects the text");
			Assert.IsTrue(richTextBlock.SelectedText.StartsWith(Short, StringComparison.Ordinal), $"Precondition: RichTextBlock.SelectAll selects the text ('{richTextBlock.SelectedText}')");

			// WinUI's RichTextBlock raises the change; its TextBlock doesn't. Uno raises it for both.
			Assert.AreEqual(richTextBlock.SelectedText, fromRichTextBlock.Text, "A binding to RichTextBlock.SelectedText should follow the selection");
#if HAS_UNO
			Assert.AreEqual(Short, fromTextBlock.Text, "A binding to TextBlock.SelectedText should follow the selection");
#else
			Assert.AreEqual(string.Empty, fromTextBlock.Text, "WinUI's TextBlock raises no SelectedText change");
#endif
		}

#if HAS_UNO
		[TestMethod]
		public async Task When_TextBlock_Read_Without_Listener()
		{
			var SUT = new TextBlock { IsTextSelectionEnabled = true, Text = Short };
			await UITestHelper.Load(SUT);

			SUT.Selection = new TextBlock.Range(4, 9);
			Assert.AreEqual("quick", SUT.GetValue(TextBlock.SelectedTextProperty));
			Assert.AreEqual("quick", SUT.SelectedText);

			SUT.Selection = new TextBlock.Range(19, 10);
			Assert.AreEqual("brown fox", SUT.SelectedText, "A backward selection reads the same text");

			SUT.Text = "Other";
			Assert.AreEqual(string.Empty, SUT.SelectedText, "A text change clears the selection");
		}

		[TestMethod]
		public async Task When_RichTextBlock_Read_Without_Listener()
		{
			var SUT = CreateRichTextBlock("First paragraph", "Second one");
			await UITestHelper.Load(SUT);

			SUT.Selection = new RichTextBlock.Range(6, 15);
			Assert.AreEqual("paragraph", SUT.GetValue(RichTextBlock.SelectedTextProperty));
			Assert.AreEqual("paragraph", SUT.SelectedText);

			SUT.Selection = new RichTextBlock.Range(6, 23);
			Assert.AreEqual("paragraph\r\nSecond", SUT.SelectedText);

			((Run)((Paragraph)SUT.Blocks[1]).Inlines[0]).Text = "Changed";
			Assert.AreEqual(string.Empty, SUT.SelectedText, "A content change clears the selection");
		}

		[TestMethod]
		public async Task When_Unobserved_Selection_Change_Builds_No_String()
		{
			var text = string.Concat(Enumerable.Repeat("lorem ipsum dolor sit amet ", 8_000)); // 216,000 characters
			var textBlock = new TextBlock { IsTextSelectionEnabled = true, Text = text };
			var richTextBlock = CreateRichTextBlock(Enumerable.Range(0, 2_000).Select(_ => "lorem ipsum dolor sit amet consectetur adipiscing elit sed do eiusmod tempor incididunt ut labore").ToArray());
			await UITestHelper.Load(new StackPanel { Children = { new ScrollViewer { Height = 200, Content = textBlock }, new ScrollViewer { Height = 200, Content = richTextBlock } } });

			var perChange = PerSelectionChange(textBlock, text.Length);
			Assert.IsTrue(perChange < 1_000, $"A TextBlock selection change with nothing listening should not build the selected text ({perChange} bytes)");
			perChange = PerSelectionChange(richTextBlock, 190_000);
			Assert.IsTrue(perChange < 2_000, $"A RichTextBlock selection change with nothing listening should not build the selected text ({perChange} bytes)");
		}

		// Bytes allocated per long selection change.
		private static long PerSelectionChange(FrameworkElement element, int length)
		{
			void Select(int k)
			{
				if (element is TextBlock tb)
				{
					tb.Selection = new TextBlock.Range(0, length - 1 - k);
				}
				else
				{
					((RichTextBlock)element).Selection = new RichTextBlock.Range(0, length - 1 - k);
				}
			}

			Select(0);
			var before = GC.GetAllocatedBytesForCurrentThread();
			for (var k = 1; k <= 10; k++)
			{
				Select(k);
			}
			return (GC.GetAllocatedBytesForCurrentThread() - before) / 10;
		}

		[TestMethod]
		public async Task When_Callback_Registered_Then_Raised_Until_Removed()
		{
			var text = string.Concat(Enumerable.Repeat("lorem ipsum dolor sit amet ", 8_000));
			var SUT = new TextBlock { IsTextSelectionEnabled = true, Text = text };
			await UITestHelper.Load(new ScrollViewer { Height = 200, Content = SUT });

			var changes = 0;
			string? lastOld = null, lastNew = null;
			var token = SUT.RegisterPropertyChangedCallback(TextBlock.SelectedTextProperty, (s, dp) =>
			{
				changes++;
				lastNew = (string)s.GetValue(dp);
			});
			var oldValues = SUT.RegisterDisposablePropertyChangedCallback(TextBlock.SelectedTextProperty, (s, e) => lastOld = (string)e.OldValue);

			SUT.Selection = new TextBlock.Range(0, 5);
			Assert.AreEqual(1, changes);
			Assert.AreEqual("lorem", lastNew);
			Assert.AreEqual(string.Empty, lastOld);

			SUT.Selection = new TextBlock.Range(6, 11);
			Assert.AreEqual(2, changes);
			Assert.AreEqual("ipsum", lastNew);
			Assert.AreEqual("lorem", lastOld);

			SUT.Selection = new TextBlock.Range(33, 38);
			Assert.AreEqual(2, changes, "The same selected text raises no change");

			SUT.UnregisterPropertyChangedCallback(TextBlock.SelectedTextProperty, token);
			oldValues.Dispose();

			var before = GC.GetAllocatedBytesForCurrentThread();
			SUT.Selection = new TextBlock.Range(0, text.Length - 1);
			var allocated = GC.GetAllocatedBytesForCurrentThread() - before;
			Assert.AreEqual(2, changes);
			Assert.IsTrue(allocated < 10_000, $"With its listeners removed, a selection change builds no string ({allocated} bytes)");
			Assert.AreEqual(text.Length - 1, SUT.SelectedText.Length, "The text is still built when read");
		}

		[TestMethod]
		public async Task When_xBind_OneWay_Then_Follows_Selection()
		{
			var SUT = new When_xBind_SelectedText();
			await UITestHelper.Load(SUT);

			SUT.Source.Selection = new TextBlock.Range(4, 9);
			SUT.RichSource.Selection = new RichTextBlock.Range(0, 5);
			await WindowHelper.WaitForIdle();

			Assert.AreEqual("quick", SUT.FromTextBlock.Text);
			Assert.AreEqual("Rich ", SUT.FromRichTextBlock.Text);

			SUT.Source.Selection = default;
			await WindowHelper.WaitForIdle();
			Assert.AreEqual(string.Empty, SUT.FromTextBlock.Text);
		}

		// SelectedText is read-only, so a TwoWay binding set on it sets nothing, but it still takes the selection to its source.
		[TestMethod]
		public async Task When_TwoWay_Binding_Is_Set_On_SelectedText_Then_Source_Follows()
		{
			var textBlock = new TextBlock { IsTextSelectionEnabled = true, Text = Short };
			var richTextBlock = CreateRichTextBlock(Short);
			var textBlockSource = new TextBlock();
			var richTextBlockSource = new TextBlock();
			textBlock.SetBinding(TextBlock.SelectedTextProperty, new Binding { Source = textBlockSource, Path = new PropertyPath(nameof(TextBlock.Text)), Mode = BindingMode.TwoWay });
			richTextBlock.SetBinding(RichTextBlock.SelectedTextProperty, new Binding { Source = richTextBlockSource, Path = new PropertyPath(nameof(TextBlock.Text)), Mode = BindingMode.TwoWay });
			await UITestHelper.Load(new StackPanel { Children = { textBlock, richTextBlock } });

			textBlock.Selection = new TextBlock.Range(4, 9);
			richTextBlock.Selection = new RichTextBlock.Range(10, 15);
			Assert.AreEqual("quick", textBlockSource.Text, "The source of the binding on TextBlock.SelectedText");
			Assert.AreEqual("brown", richTextBlockSource.Text, "The source of the binding on RichTextBlock.SelectedText");

			textBlock.Selection = default;
			richTextBlock.Selection = default;
			Assert.AreEqual(string.Empty, textBlockSource.Text, "The source follows the cleared TextBlock selection");
			Assert.AreEqual(string.Empty, richTextBlockSource.Text, "The source follows the cleared RichTextBlock selection");
		}

		// The listener sequences: whatever a listener last saw is the old value of the next change it gets.
		[TestMethod]
		public async Task When_Bound_After_Unobserved_Selection_Then_Clear_Reaches_Binding()
		{
			var textBlock = new TextBlock { IsTextSelectionEnabled = true, Text = Short };
			var richTextBlock = CreateRichTextBlock(Short);
			var fromTextBlock = new TextBlock();
			var fromRichTextBlock = new TextBlock();
			await UITestHelper.Load(new StackPanel { Children = { textBlock, richTextBlock, fromTextBlock, fromRichTextBlock } });

			textBlock.Selection = new TextBlock.Range(4, 9);
			richTextBlock.Selection = new RichTextBlock.Range(4, 9);
			fromTextBlock.SetBinding(TextBlock.TextProperty, new Binding { Source = textBlock, Path = new PropertyPath(nameof(TextBlock.SelectedText)), Mode = BindingMode.OneWay });
			fromRichTextBlock.SetBinding(TextBlock.TextProperty, new Binding { Source = richTextBlock, Path = new PropertyPath(nameof(RichTextBlock.SelectedText)), Mode = BindingMode.OneWay });
			await WindowHelper.WaitForIdle();
			Assert.AreEqual("quick", fromTextBlock.Text, "Precondition: the binding reads the selection");
			Assert.AreEqual("quick", fromRichTextBlock.Text, "Precondition: the binding reads the selection");

			textBlock.Selection = default;
			richTextBlock.Selection = default;
			await WindowHelper.WaitForIdle();
			Assert.AreEqual(string.Empty, fromTextBlock.Text, "A binding made after the selection should see it cleared");
			Assert.AreEqual(string.Empty, fromRichTextBlock.Text, "A binding made after the selection should see it cleared");
		}

		[TestMethod]
		public async Task When_xBind_Loads_After_Selection_Then_Clear_Reaches_Binding()
		{
			var SUT = new When_xBind_SelectedText();
			SUT.Source.Selection = new TextBlock.Range(4, 9);
			await UITestHelper.Load(SUT);
			Assert.AreEqual("quick", SUT.FromTextBlock.Text, "Precondition: x:Bind reads the selection made before it loaded");

			SUT.Source.Selection = default;
			await WindowHelper.WaitForIdle();
			Assert.AreEqual(string.Empty, SUT.FromTextBlock.Text);
		}

		[TestMethod]
		public async Task When_Callback_Readded_Then_Gets_Next_Change()
		{
			var SUT = CreateRichTextBlock(Short);
			await UITestHelper.Load(SUT);

			var changes = 0;
			string? lastOld = null;
			var token = SUT.RegisterPropertyChangedCallback(RichTextBlock.SelectedTextProperty, (_, _) => changes++);
			SUT.Selection = new RichTextBlock.Range(4, 9);
			Assert.AreEqual(1, changes, "Precondition: the change is raised");
			SUT.UnregisterPropertyChangedCallback(RichTextBlock.SelectedTextProperty, token);

			// Read while nothing listens, then listen again: the clear is a change from what was read.
			SUT.Selection = new RichTextBlock.Range(10, 15);
			Assert.AreEqual("brown", SUT.SelectedText);
			using (SUT.RegisterDisposablePropertyChangedCallback(RichTextBlock.SelectedTextProperty, (_, e) => { changes++; lastOld = (string)e.OldValue; }))
			{
				SUT.Selection = default;
				Assert.AreEqual(2, changes, "A callback added again should get the clear");
				Assert.AreEqual("brown", lastOld, "The old value is what was read");
			}

			// Not read while nothing listens: the old value is what the listener last saw.
			SUT.Selection = new RichTextBlock.Range(4, 9);
			using (SUT.RegisterDisposablePropertyChangedCallback(RichTextBlock.SelectedTextProperty, (_, e) => { changes++; lastOld = (string)e.OldValue; }))
			{
				SUT.Selection = new RichTextBlock.Range(10, 15);
				Assert.AreEqual(3, changes, "A selection made while nothing listened and changed after should raise a change");
				Assert.AreEqual(string.Empty, lastOld, "The old value is what the listener last saw: the clear");
				Assert.AreEqual("brown", SUT.SelectedText);
			}
		}

		// A listener saw "abc", was removed, the selection was cleared while nothing listened, and it was added again:
		// what it holds is still "abc".
		[TestMethod]
		public async Task When_Callback_Readded_After_Unobserved_Clear_Then_Changes_From_What_It_Saw()
		{
			var SUT = new TextBlock { IsTextSelectionEnabled = true, Text = "abc x abc" };
			await UITestHelper.Load(SUT);

			foreach (var (name, next, expectedChange, expectedNew) in new (string, TextBlock.Range, bool, string)[]
			{
				("the same text again", new TextBlock.Range(6, 9), false, "abc"),
				("another text", new TextBlock.Range(4, 5), true, "x"),
				("a caret move", new TextBlock.Range(5, 5), true, string.Empty),
			})
			{
				SUT.Selection = new TextBlock.Range(3, 3);
				using (SUT.RegisterDisposablePropertyChangedCallback(TextBlock.SelectedTextProperty, (_, _) => { }))
				{
					SUT.Selection = new TextBlock.Range(0, 3);
				}

				SUT.Selection = new TextBlock.Range(3, 3);

				var changes = 0;
				string? lastOld = null, lastNew = null;
				using (SUT.RegisterDisposablePropertyChangedCallback(TextBlock.SelectedTextProperty, (_, e) => { changes++; lastOld = (string)e.OldValue; lastNew = (string)e.NewValue; }))
				{
					SUT.Selection = next;
				}

				if (expectedChange)
				{
					Assert.AreEqual(1, changes, $"{name}: a change from what the listener saw");
					Assert.AreEqual("abc", lastOld, $"{name}: the old value is what the listener saw");
					Assert.AreEqual(expectedNew, lastNew, name);
				}
				else
				{
					Assert.AreEqual(0, changes, $"{name}: the listener already holds that text");
				}
				Assert.AreEqual(expectedNew, SUT.SelectedText, name);
			}
		}

		[TestMethod]
		public async Task When_Two_Listeners_And_One_Removed_Then_Other_Still_Notified()
		{
			var SUT = new TextBlock { IsTextSelectionEnabled = true, Text = Short };
			await UITestHelper.Load(SUT);

			int first = 0, second = 0;
			var token = SUT.RegisterPropertyChangedCallback(TextBlock.SelectedTextProperty, (_, _) => first++);
			SUT.RegisterPropertyChangedCallback(TextBlock.SelectedTextProperty, (_, _) => second++);
			SUT.Selection = new TextBlock.Range(4, 9);
			SUT.UnregisterPropertyChangedCallback(TextBlock.SelectedTextProperty, token);
			SUT.Selection = new TextBlock.Range(10, 15);
			SUT.Selection = default;

			Assert.AreEqual(1, first);
			Assert.AreEqual(3, second);
		}

		[TestMethod]
		public async Task When_Selection_Moves_To_Equal_Text_Then_No_Change()
		{
			var SUT = new TextBlock { IsTextSelectionEnabled = true, Text = "the cat and the dog" };
			await UITestHelper.Load(SUT);

			var changes = 0;
			SUT.RegisterPropertyChangedCallback(TextBlock.SelectedTextProperty, (_, _) => changes++);
			SUT.Selection = new TextBlock.Range(0, 3);
			SUT.Selection = new TextBlock.Range(12, 15);

			// As before: the property's value is the text, so the same text is no change.
			Assert.AreEqual(1, changes);
			Assert.AreEqual("the", SUT.SelectedText);
		}

		[TestMethod]
		public async Task When_RichTextBlock_Has_Overflow_Then_Binding_Follows()
		{
			var master = CreateRichTextBlock("First paragraph", "Second paragraph", "Third paragraph", "Fourth paragraph");
			master.Height = 24;
			var overflow = new RichTextBlockOverflow();
			master.OverflowContentTarget = overflow;
			var target = new TextBlock();
			await UITestHelper.Load(new StackPanel { Children = { master, overflow, target } });
			Assert.IsTrue(master.HasOverflowContent, "Precondition: the text continues in the overflow");

			master.Selection = new RichTextBlock.Range(6, 23);
			target.SetBinding(TextBlock.TextProperty, new Binding { Source = master, Path = new PropertyPath(nameof(RichTextBlock.SelectedText)), Mode = BindingMode.OneWay });
			await WindowHelper.WaitForIdle();
			Assert.AreEqual("paragraph\r\nSecond", target.Text);

			master.Selection = new RichTextBlock.Range(17, 33);
			await WindowHelper.WaitForIdle();
			Assert.AreEqual("Second paragraph", target.Text);

			master.Selection = default;
			await WindowHelper.WaitForIdle();
			Assert.AreEqual(string.Empty, target.Text);
		}

		// A control that was never selected keeps no state for a read.
		[TestMethod]
		public async Task When_Never_Selected_Then_Read_Keeps_Nothing()
		{
			var blocks = Enumerable.Range(0, 100).Select(_ => new TextBlock { IsTextSelectionEnabled = true, Text = Short }).ToArray();
			var richBlocks = Enumerable.Range(0, 100).Select(_ => CreateRichTextBlock(Short)).ToArray();
			var panel = new StackPanel();
			foreach (var element in blocks.Cast<FrameworkElement>().Concat(richBlocks))
			{
				panel.Children.Add(element);
			}
			await UITestHelper.Load(panel);

			var before = GC.GetAllocatedBytesForCurrentThread();
			foreach (var tb in blocks)
			{
				Assert.AreEqual(string.Empty, tb.SelectedText);
			}
			foreach (var rtb in richBlocks)
			{
				Assert.AreEqual(string.Empty, rtb.SelectedText);
			}
			var allocated = GC.GetAllocatedBytesForCurrentThread() - before;

			// A kept entry costs dozens of bytes per control.
			Assert.IsTrue(allocated < 1_000, $"Reading 200 controls that were never selected allocates {allocated} bytes");
		}

		[TestMethod]
		public async Task When_SelectedText_Set_Then_Ignored()
		{
			var textBlock = new TextBlock { IsTextSelectionEnabled = true, Text = Short };
			var richTextBlock = CreateRichTextBlock(Short);
			await UITestHelper.Load(new StackPanel { Children = { textBlock, richTextBlock } });
			textBlock.Selection = new TextBlock.Range(4, 9);
			richTextBlock.Selection = new RichTextBlock.Range(4, 9);

			var changes = 0;
			textBlock.RegisterPropertyChangedCallback(TextBlock.SelectedTextProperty, (_, _) => changes++);
			richTextBlock.RegisterPropertyChangedCallback(RichTextBlock.SelectedTextProperty, (_, _) => changes++);

			textBlock.SetValue(TextBlock.SelectedTextProperty, "set");
			richTextBlock.SetValue(RichTextBlock.SelectedTextProperty, "set");
			Assert.AreEqual("quick", textBlock.SelectedText);
			Assert.AreEqual("quick", richTextBlock.SelectedText);

			textBlock.ClearValue(TextBlock.SelectedTextProperty);
			richTextBlock.ClearValue(RichTextBlock.SelectedTextProperty);
			Assert.AreEqual("quick", textBlock.SelectedText);
			Assert.AreEqual("quick", richTextBlock.SelectedText);
			Assert.AreEqual(0, changes, "Setting the read-only property raises no change");
		}
#endif
	}
}
