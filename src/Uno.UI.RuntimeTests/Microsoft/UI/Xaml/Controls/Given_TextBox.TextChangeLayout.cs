using System.Collections.ObjectModel;
using System.Threading.Tasks;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Markup;
using MUXControlsTestApp.Utilities;
using Private.Infrastructure;
using Uno.UI.RuntimeTests.Helpers;
using Windows.Foundation;
using Windows.System;
using static Private.Infrastructure.TestServices;

namespace Uno.UI.RuntimeTests.Tests.Windows_UI_Xaml_Controls;

public partial class Given_TextBox
{
	private const string LongText = "A text that is much longer than the width of the control that shows it";

#if HAS_UNO // WinUI runs a layout pass here. See specs/063-textbox-text-change-layout/spec.md
	[TestMethod]
	[GitHubWorkItem("https://github.com/unoplatform/uno/issues/27692")]
	public async Task When_Text_Set_Then_Layout_Is_Not_Forced()
	{
		var SUT = new TextBox { Width = 100 };
		var sibling = new MeasureCountingPanel();

		try
		{
			await UITestHelper.Load(new StackPanel { Children = { SUT, sibling } }, x => x.IsLoaded);
			await WindowHelper.WaitForIdle();

			sibling.InvalidateMeasure();
			var measuresBefore = sibling.MeasureCount;

			SUT.Text = LongText;
			SUT.Select(LongText.Length, 0);

			Assert.AreEqual(measuresBefore, sibling.MeasureCount, "Setting Text must not run a layout pass.");

			await WindowHelper.WaitForIdle();
			Assert.IsTrue(sibling.MeasureCount > measuresBefore, "The next layout pass still runs.");
		}
		finally
		{
			WindowHelper.WindowContent = null;
		}
	}
#endif

	[TestMethod]
	[GitHubWorkItem("https://github.com/unoplatform/uno/issues/27692")]
	public async Task When_ItemsRepeater_Item_Removed_Then_TextChanged_Raised()
	{
		var source = new ObservableCollection<string> { "first", "second" };
		var repeater = CreateRepeaterOfTextBoxes(source);

		try
		{
			await UITestHelper.Load(repeater);
			var SUT = (TextBox)repeater.TryGetElement(0);
			await WindowHelper.WaitForIdle();

			var textChangedCount = 0;
			SUT.TextChanged += (_, _) => textChangedCount++;

			RemoveItemsOneByOne(source);
			await WindowHelper.WaitForIdle();

			Assert.AreEqual("", SUT.Text);
			Assert.AreEqual(1, textChangedCount);
		}
		finally
		{
			WindowHelper.WindowContent = null;
		}
	}

	[TestMethod]
	[GitHubWorkItem("https://github.com/unoplatform/uno/issues/27692")]
	public async Task When_ItemsRepeater_Item_Recycled_With_Empty_Text_Then_Placeholder_Visible()
	{
		var source = new ObservableCollection<string> { "first", "second" };
		var repeater = CreateRepeaterOfTextBoxes(source);

		try
		{
			await UITestHelper.Load(repeater);
			var SUT = (TextBox)repeater.TryGetElement(0);
			await WindowHelper.WaitForIdle();

			RemoveItemsOneByOne(source);
			source.Add("");
			source.Add("");
			await WindowHelper.WaitFor(() => repeater.TryGetElement(1) is not null);
			await WindowHelper.WaitForIdle();

			Assert.IsTrue(repeater.GetElementIndex(SUT) >= 0, "The test needs the element to be recycled.");
			var placeholder = (FrameworkElement)SUT.FindVisualChildByName("PlaceholderTextContentPresenter");
			Assert.AreEqual(Visibility.Visible, placeholder.Visibility);
		}
		finally
		{
			WindowHelper.WindowContent = null;
		}
	}

	// NumberBox and AutoSuggestBox select right after they set Text, so Select can't force the layout either.
	[TestMethod]
	[GitHubWorkItem("https://github.com/unoplatform/uno/issues/27692")]
	public async Task When_Text_Set_And_Selected_During_ItemsRepeater_Collection_Change()
	{
		var source = new ObservableCollection<string> { "first", "second" };
		var repeater = CreateRepeaterOfTextBoxes(source);

		try
		{
			await UITestHelper.Load(repeater);
			await WindowHelper.WaitForIdle();

			var selection = -1;
			repeater.ElementClearing += (_, args) =>
			{
				selection = -1;
				var textBox = (TextBox)args.Element;
				textBox.Text = LongText;
				textBox.Select(LongText.Length, 0);
				selection = textBox.SelectionStart;
			};

			RemoveItemsOneByOne(source);

			Assert.AreEqual(LongText.Length, selection);
		}
		finally
		{
			WindowHelper.WindowContent = null;
		}
	}

#if HAS_UNO
	[TestMethod]
	[DataRow(false)]
	[DataRow(true)]
	[GitHubWorkItem("https://github.com/unoplatform/uno/issues/27692")]
	public async Task When_User_Edit_Removes_Its_Own_ItemsRepeater_Item(bool beforeTextChanging)
	{
		var source = new ObservableCollection<string> { "first", "second" };
		var repeater = CreateRepeaterOfTextBoxes(source);

		try
		{
			await UITestHelper.Load(repeater);
			var SUT = (TextBox)repeater.TryGetElement(0);
			await WindowHelper.WaitForIdle();

			var clearingCompleted = false;
			repeater.ElementClearing += (_, args) =>
			{
				if (args.Element == SUT)
				{
					SUT.Text = "cleared";
					clearingCompleted = true;
				}
			};

			if (beforeTextChanging)
			{
				SUT.BeforeTextChanging += (_, _) => RemoveItemsOneByOne(source);
			}
			else
			{
				SUT.TextChanging += (_, _) => RemoveItemsOneByOne(source);
			}

			SUT.Core.ProcessTextInput("firstx");

			Assert.IsTrue(clearingCompleted);
		}
		finally
		{
			WindowHelper.WindowContent = null;
		}
	}

	// Win32 commits the composition when its session ends, but the text set by code replaces it.
	[TestMethod]
	[GitHubWorkItem("https://github.com/unoplatform/uno/issues/27692")]
	public async Task When_ItemsRepeater_Item_Removed_While_Composing_Then_Composition_Is_Discarded()
	{
		var fake = new FakeImeTextBoxExtension { TextCommittedOnEnd = "ni" };
		using var ime = TextBox.SetImeExtensionForTesting(fake);
		var source = new ObservableCollection<string> { "first", "second" };
		var repeater = CreateRepeaterOfTextBoxes(source);

		try
		{
			await UITestHelper.Load(repeater);
			var SUT = (TextBox)repeater.TryGetElement(0);
			SUT.Focus(FocusState.Programmatic);
			await WindowHelper.WaitForIdle();

			fake.SimulateCompositionStart();
			fake.SimulateCompositionUpdate("ni");
			await WindowHelper.WaitForIdle();
			Assert.IsFalse(fake.EndImeSessionCalled);

			string textAfterClearing = null;
			repeater.ElementClearing += (_, args) =>
			{
				if (args.Element == SUT)
				{
					SUT.Text = "cleared";
					textAfterClearing = SUT.Text;
				}
			};

			RemoveItemsOneByOne(source);

			Assert.IsTrue(fake.EndImeSessionCalled, "The test needs the change of Text to end the composition.");
			Assert.IsTrue(fake.EndImeSessionCompleted);
			Assert.AreEqual("cleared", textAfterClearing);
			Assert.IsFalse(SUT.IsComposing);
		}
		finally
		{
			WindowHelper.WindowContent = null;
		}
	}

	// The text isn't bound: the repeater moves the focus to another row, which ends the composition.
	[TestMethod]
	[GitHubWorkItem("https://github.com/unoplatform/uno/issues/27692")]
	public async Task When_ItemsRepeater_Item_Loses_Focus_While_Composing_Then_Composition_Is_Committed()
	{
		var fake = new FakeImeTextBoxExtension { TextCommittedOnEnd = "ni" };
		using var ime = TextBox.SetImeExtensionForTesting(fake);
		var source = new ObservableCollection<string> { "first", "second", "third" };
		var repeater = CreateRepeaterOfTextBoxes(source, text: "");

		try
		{
			await UITestHelper.Load(repeater);
			var SUT = (TextBox)repeater.TryGetElement(0);
			SUT.Focus(FocusState.Programmatic);
			await WindowHelper.WaitForIdle();

			fake.SimulateCompositionStart();
			fake.SimulateCompositionUpdate("n");
			await WindowHelper.WaitForIdle();
			Assert.IsFalse(fake.EndImeSessionCalled);

			source.RemoveAt(2);
			source.RemoveAt(0);

			Assert.IsTrue(fake.EndImeSessionCalled, "The test needs the removal to move the focus.");
			Assert.IsTrue(fake.EndImeSessionCompleted, "The commit must not run a layout pass during the removal.");
			Assert.AreEqual("ni", SUT.Text);
		}
		finally
		{
			WindowHelper.WindowContent = null;
		}
	}

	[TestMethod]
	[GitHubWorkItem("https://github.com/unoplatform/uno/issues/27692")]
	public async Task When_Text_Set_Then_Size_Is_Current_In_TextChanged()
	{
		var SUT = new TextBox { Width = 100, TextWrapping = TextWrapping.Wrap };

		try
		{
			await UITestHelper.Load(SUT);
			var heightBefore = SUT.ActualHeight;
			var heightInTextChanged = 0d;
			SUT.TextChanged += (_, _) => heightInTextChanged = SUT.ActualHeight;

			SUT.Text = LongText;
			await UITestHelper.WaitFor(() => heightInTextChanged > 0, timeoutMS: 5000);

			Assert.IsTrue(heightInTextChanged > heightBefore, $"Before: {heightBefore}, in TextChanged: {heightInTextChanged}.");
		}
		finally
		{
			WindowHelper.WindowContent = null;
		}
	}

	// A layout pass doesn't reach a collapsed TextBox, so a scroll must not keep the dispatcher busy meanwhile.
	[TestMethod]
	[GitHubWorkItem("https://github.com/unoplatform/uno/issues/27692")]
	public async Task When_Text_Set_And_Selected_While_Collapsed_Then_Scrolls_Once_Visible()
	{
		var SUT = new TextBox { Width = 100 };
		var parent = new Border { Child = SUT };

		try
		{
			await UITestHelper.Load(parent);

			parent.Visibility = Visibility.Collapsed;
			await WindowHelper.WaitForIdle();
			SUT.Text = LongText;
			SUT.Select(LongText.Length, 0);
			await WindowHelper.WaitForIdle();

			var lowPriorityRan = false;
			SUT.DispatcherQueue.TryEnqueue(Microsoft.UI.Dispatching.DispatcherQueuePriority.Low, () => lowPriorityRan = true);
			await UITestHelper.WaitFor(() => lowPriorityRan, timeoutMS: 5000);

			var scrollViewer = (ScrollViewer)SUT.Core.ContentElement;
			Assert.AreEqual(0, scrollViewer.HorizontalOffset);

			parent.Visibility = Visibility.Visible;
			await UITestHelper.WaitFor(
				() => scrollViewer.ScrollableWidth > 0 && scrollViewer.ScrollableWidth - scrollViewer.HorizontalOffset < 1,
				timeoutMS: 5000);
		}
		finally
		{
			WindowHelper.WindowContent = null;
		}
	}

	[TestMethod]
	[DataRow(false)]
	[DataRow(true)]
	[GitHubWorkItem("https://github.com/unoplatform/uno/issues/27692")]
	public async Task When_Text_Set_While_Hidden_Then_Shown_From_Its_Start(bool detach)
	{
		var SUT = new TextBox { Width = 100, Text = LongText };
		var parent = new Border { Child = SUT };

		try
		{
			await UITestHelper.Load(parent);
			var scrollViewer = (ScrollViewer)SUT.Core.ContentElement;
			SUT.Select(LongText.Length, 0);
			await UITestHelper.WaitFor(() => scrollViewer.HorizontalOffset > 0, timeoutMS: 5000);

			if (detach)
			{
				parent.Child = null;
			}
			else
			{
				parent.Visibility = Visibility.Collapsed;
			}

			await WindowHelper.WaitForIdle();
			SUT.Text = LongText + LongText;
			await WindowHelper.WaitForIdle();

			parent.Child = SUT;
			parent.Visibility = Visibility.Visible;
			await UITestHelper.WaitFor(() => scrollViewer.HorizontalOffset == 0, timeoutMS: 5000);
		}
		finally
		{
			WindowHelper.WindowContent = null;
		}
	}

	[TestMethod]
	[DataRow(true, 1)]
	[DataRow(false, 0)]
	[GitHubWorkItem("https://github.com/unoplatform/uno/issues/27692")]
	public async Task When_User_Edits_Then_Platform_Is_Told_Where_The_Caret_Is(bool focused, int expected)
	{
		var notifications = new CountingTextBoxNotifications();
		using var _ = TextBox.SetNotificationsProviderForTesting(notifications);
		var SUT = new TextBox { Width = 100 };

		try
		{
			await UITestHelper.Load(SUT);
			if (focused)
			{
				SUT.Focus(FocusState.Programmatic);
			}

			await WindowHelper.WaitForIdle();
			var before = notifications.CaretLaidOutCount;

			SUT.Core.ProcessTextInput(LongText);

			Assert.AreEqual(expected, notifications.CaretLaidOutCount - before);
		}
		finally
		{
			WindowHelper.WindowContent = null;
		}
	}

	[TestMethod]
	[GitHubWorkItem("https://github.com/unoplatform/uno/issues/27692")]
	public async Task When_Revealed_Password_Obscured_Then_Parsed_Text_Is_Masked()
	{
		var SUT = new PasswordBox { Width = 200, Password = "iiii", PasswordRevealMode = PasswordRevealMode.Visible };

		try
		{
			await UITestHelper.Load(SUT);
			var displayBlock = SUT.Core.TextBoxView.DisplayBlock;
			await UITestHelper.WaitFor(() => displayBlock.Visual.RecordedContentForTesting is not null, timeoutMS: 5000);
			var revealed = displayBlock.ParsedText.GetRectForIndex(4).Left;

			SUT.PasswordRevealMode = PasswordRevealMode.Hidden;
			Assert.IsNull(displayBlock.Visual.RecordedContentForTesting, "The next frame must not replay the revealed text.");
			var obscured = displayBlock.ParsedText.GetRectForIndex(4).Left;

			Assert.AreEqual(new string(SUT.PasswordChar[0], 4), displayBlock.Text);
			Assert.AreNotEqual(revealed, obscured, "The next frame draws the parsed text: it must be the masked one at once.");
		}
		finally
		{
			WindowHelper.WindowContent = null;
		}
	}

	[TestMethod]
	[DataRow(TextAlignment.Left, TextWrapping.NoWrap, "", LongText)]
	[DataRow(TextAlignment.Left, TextWrapping.Wrap, "", LongText)]
	[DataRow(TextAlignment.Center, TextWrapping.NoWrap, "", LongText)]
	[DataRow(TextAlignment.Center, TextWrapping.Wrap, "", LongText)]
	[DataRow(TextAlignment.Center, TextWrapping.NoWrap, LongText, "short")]
	[DataRow(TextAlignment.Right, TextWrapping.NoWrap, LongText, "short")]
	[DataRow(TextAlignment.Right, TextWrapping.Wrap, LongText, "short")]
	[GitHubWorkItem("https://github.com/unoplatform/uno/issues/27692")]
	public async Task When_Text_Set_Then_Text_Geometry_Is_Current(TextAlignment alignment, TextWrapping wrapping, string oldText, string newText)
	{
		var SUT = new TextBox { Width = 100, TextAlignment = alignment, TextWrapping = wrapping, Text = oldText };

		try
		{
			await UITestHelper.Load(SUT);

			var displayBlock = SUT.Core.TextBoxView.DisplayBlock;
			var before = displayBlock.ParsedText.GetRectForIndex(newText.Length);
			SUT.Text = newText;
			var immediate = displayBlock.ParsedText.GetRectForIndex(newText.Length);

			await WindowHelper.WaitForIdle();
			var settled = displayBlock.ParsedText.GetRectForIndex(newText.Length);

			Assert.AreNotEqual(before, immediate);
			// Layout rounding moves a centered line by a fraction of a pixel.
			Assert.AreEqual(settled.Left, immediate.Left, 1);
			Assert.AreEqual(settled.Top, immediate.Top, 1);
		}
		finally
		{
			WindowHelper.WindowContent = null;
		}
	}

	// The width of the TextBox follows its text, so the position of a centered caret is only known after the layout.
	[TestMethod]
	[DataRow(true)]
	[DataRow(false)]
	[GitHubWorkItem("https://github.com/unoplatform/uno/issues/27692")]
	public async Task When_Text_Changed_Then_Down_Keeps_The_Laid_Out_Column(bool userEdit)
	{
		var SUT = new TextBox
		{
			AcceptsReturn = true,
			TextAlignment = TextAlignment.Center,
			HorizontalAlignment = HorizontalAlignment.Left,
			Text = LongText + LongText
		};

		try
		{
			await UITestHelper.Load(SUT);
			SUT.Focus(FocusState.Programmatic);
			await WindowHelper.WaitForIdle();

			const string line = "0123456789";
			if (userEdit)
			{
				SUT.Core.SetPendingSelection(5, 0);
				SUT.Core.ProcessTextInput($"{line}\r{line}");
			}
			else
			{
				SUT.Text = $"{line}\r{line}";
				SUT.Select(5, 0);
				await WindowHelper.WaitForIdle();
			}

			SUT.SafeRaiseEvent(UIElement.KeyDownEvent, new KeyRoutedEventArgs(SUT, VirtualKey.Down, VirtualKeyModifiers.None));

			Assert.AreEqual(line.Length + 1 + 5, SUT.SelectionStart);
		}
		finally
		{
			WindowHelper.WindowContent = null;
		}
	}

	[TestMethod]
	[GitHubWorkItem("https://github.com/unoplatform/uno/issues/27692")]
	public async Task When_Text_Set_And_Selected_Then_Scrolls_To_Caret()
	{
		var SUT = new TextBox { Width = 100 };

		try
		{
			await UITestHelper.Load(SUT);

			SUT.Text = LongText;
			SUT.Select(LongText.Length, 0);

			var scrollViewer = (ScrollViewer)SUT.Core.ContentElement;
			await UITestHelper.WaitFor(
				() => scrollViewer.ScrollableWidth > 0 && scrollViewer.ScrollableWidth - scrollViewer.HorizontalOffset < 1,
				timeoutMS: 5000);
		}
		finally
		{
			WindowHelper.WindowContent = null;
		}
	}
#endif

	// The first removal leaves the repeater waiting for a measure. A layout pass forced during the next one then reaches it.
	private static void RemoveItemsOneByOne(ObservableCollection<string> source)
	{
		while (source.Count > 0)
		{
			source.RemoveAt(source.Count - 1);
		}
	}

	private static ItemsRepeater CreateRepeaterOfTextBoxes(ObservableCollection<string> source, string text = "{Binding}")
		=> new()
		{
			ItemsSource = source,
			ItemTemplate = (DataTemplate)XamlReader.Load($$"""
				<DataTemplate xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation">
					<TextBox Width="100" Text="{{text}}" PlaceholderText="Empty" />
				</DataTemplate>
				"""),
		};

#if HAS_UNO
	private sealed partial class MeasureCountingPanel : Panel
	{
		public int MeasureCount { get; private set; }

		protected override Size MeasureOverride(Size availableSize)
		{
			MeasureCount++;
			return new Size(10, 10);
		}
	}
#endif
}
