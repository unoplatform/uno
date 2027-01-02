using System;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Windows.Foundation;
using Uno.UI.Extensions;
using Uno.UI.RuntimeTests.Helpers;
using static Private.Infrastructure.TestServices;

namespace Uno.UI.RuntimeTests.Tests.Windows_UI_Xaml_Controls
{
	public partial class Given_ListViewBase
	{
		private partial class MeasureCountingListView : ListView
		{
			public int MeasureCount;

			protected override Size MeasureOverride(Size availableSize)
			{
				MeasureCount++;
				return base.MeasureOverride(availableSize);
			}
		}

		[TestMethod]
		[RunsOnUIThread]
		[GitHubWorkItem("https://github.com/unoplatform/uno/issues/12081")]
		public async Task When_Expandable_Item_CheckBox_Toggled_12081()
		{
			var SUT = new MeasureCountingListView
			{
				Height = 400,
				Width = 300,
				ItemsSource = Enumerable.Range(0, 5).Select(i => $"Item {i}").ToList(),
				ItemTemplate = ExpandableItemTemplate,
			};

			try
			{
				await UITestHelper.Load(SUT);

				// Container generation is asynchronous in the virtualizing panel.
				var firstContainer = await WindowHelper.WaitForNonNull(() => SUT.ContainerFromIndex(0) as ListViewItem);
				var secondContainer = await WindowHelper.WaitForNonNull(() => SUT.ContainerFromIndex(1) as ListViewItem);
				var checkBox = firstContainer.FindFirstDescendant<CheckBox>();
				var expandableContent = firstContainer.FindFirstDescendant<Border>("ExpandableContent");
				Assert.IsNotNull(checkBox, "CheckBox should exist in first item");
				Assert.IsNotNull(expandableContent, "ExpandableContent should exist in first item");
				Assert.AreEqual(Visibility.Collapsed, expandableContent.Visibility);

				var heightBefore = firstContainer.ActualHeight;
				var secondUnloadedCount = 0;
				secondContainer.Unloaded += (_, _) => secondUnloadedCount++;

				// Reset once the tree has settled, so only the toggle-induced layout work is counted.
				SUT.MeasureCount = 0;

				checkBox.IsChecked = true;

				// Layout rounding gives 100.19 at a scale of 2.625, for example.
				await WindowHelper.WaitFor(
					() => Math.Abs(expandableContent.ActualHeight - 100) < 1 && firstContainer.ActualHeight > heightBefore,
					message: "The first item should expand to show its content");
				await WindowHelper.WaitForIdle();

				Assert.AreEqual(Visibility.Visible, expandableContent.Visibility);
				Assert.AreEqual(0, secondUnloadedCount, "The other items should stay attached.");

				// WinUI guarantees no measure count, so this only guards Uno. One pass is enough on Skia Desktop. The second one is slack, for example for a scroll bar appearing.
				Assert.IsTrue(
					SUT.MeasureCount <= 2,
					$"Expanding an item should not re-measure the ListView over and over, but MeasureCount={SUT.MeasureCount}.");
			}
			finally
			{
				WindowHelper.WindowContent = null;
			}
		}
	}
}
