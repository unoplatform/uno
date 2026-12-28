using System.Collections.ObjectModel;
using System.Threading.Tasks;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Markup;
using MUXControlsTestApp.Utilities;
using Private.Infrastructure;
using Uno.UI.RuntimeTests.Helpers;
using Windows.Foundation;
using static Private.Infrastructure.TestServices;

namespace Uno.UI.RuntimeTests.Tests.Windows_UI_Xaml_Controls;

public partial class Given_TextBox
{
	private const string LongText = "A text that is much longer than the width of the control that shows it";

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

	// A collapsed TextBox stays measure-dirty after a layout pass, so a scroll that waits for its layout must give up.
	[TestMethod]
	[GitHubWorkItem("https://github.com/unoplatform/uno/issues/27692")]
	public async Task When_Text_Set_And_Selected_While_Collapsed_Then_Idle_Is_Reached()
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

			var lowPriorityRan = false;
			SUT.DispatcherQueue.TryEnqueue(Microsoft.UI.Dispatching.DispatcherQueuePriority.Low, () => lowPriorityRan = true);
			await UITestHelper.WaitFor(() => lowPriorityRan, timeoutMS: 5000);

			parent.Visibility = Visibility.Visible;
			await WindowHelper.WaitForIdle();
			Assert.AreEqual(LongText.Length, SUT.SelectionStart);
		}
		finally
		{
			WindowHelper.WindowContent = null;
		}
	}

	[TestMethod]
	[GitHubWorkItem("https://github.com/unoplatform/uno/issues/27692")]
	public async Task When_Revealed_Password_Obscured_Then_Drawn_Text_Is_Masked()
	{
		var SUT = new PasswordBox { Width = 200, Password = "iiii", PasswordRevealMode = PasswordRevealMode.Visible };

		try
		{
			await UITestHelper.Load(SUT);
			var displayBlock = SUT.Core.TextBoxView.DisplayBlock;
			var revealed = displayBlock.ParsedText.GetRectForIndex(4).Left;

			SUT.PasswordRevealMode = PasswordRevealMode.Hidden;
			var obscured = displayBlock.ParsedText.GetRectForIndex(4).Left;

			Assert.AreEqual(new string(SUT.PasswordChar[0], 4), displayBlock.Text);
			Assert.AreNotEqual(revealed, obscured, "The parsed text is what gets drawn: it must be the masked one at once.");
		}
		finally
		{
			WindowHelper.WindowContent = null;
		}
	}

	[TestMethod]
	[DataRow(TextAlignment.Left, TextWrapping.NoWrap)]
	[DataRow(TextAlignment.Left, TextWrapping.Wrap)]
	[DataRow(TextAlignment.Center, TextWrapping.NoWrap)]
	[DataRow(TextAlignment.Center, TextWrapping.Wrap)]
	[GitHubWorkItem("https://github.com/unoplatform/uno/issues/27692")]
	public async Task When_Text_Set_Then_Text_Geometry_Is_Current(TextAlignment alignment, TextWrapping wrapping)
	{
		var SUT = new TextBox { Width = 100, TextAlignment = alignment, TextWrapping = wrapping };

		try
		{
			await UITestHelper.Load(SUT);

			var displayBlock = SUT.Core.TextBoxView.DisplayBlock;
			var before = displayBlock.ParsedText.GetRectForIndex(LongText.Length);
			SUT.Text = LongText;
			var immediate = displayBlock.ParsedText.GetRectForIndex(LongText.Length);

			await WindowHelper.WaitForIdle();
			var settled = displayBlock.ParsedText.GetRectForIndex(LongText.Length);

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

	private static ItemsRepeater CreateRepeaterOfTextBoxes(ObservableCollection<string> source)
		=> new()
		{
			ItemsSource = source,
			ItemTemplate = (DataTemplate)XamlReader.Load("""
				<DataTemplate xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation">
					<TextBox Width="100" Text="{Binding}" PlaceholderText="Empty" />
				</DataTemplate>
				"""),
		};

	private sealed partial class MeasureCountingPanel : Panel
	{
		public int MeasureCount { get; private set; }

		protected override Size MeasureOverride(Size availableSize)
		{
			MeasureCount++;
			return new Size(10, 10);
		}
	}
}
