using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Threading.Tasks;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Data;
using Uno.UI.RuntimeTests.Helpers;
using Windows.Foundation.Collections;
using static Private.Infrastructure.TestServices;

namespace Uno.UI.RuntimeTests.Tests.Windows_UI_Xaml_Controls;

[TestClass]
[RunsOnUIThread]
public class Given_ListViewBase_GroupChanges
{
	private sealed class Group : ObservableCollection<string>
	{
		public Group(string key, params string[] items) : base(items)
		{
			Key = key;
		}

		public string Key { get; }
	}

	private sealed partial class RecordingListView : ListView
	{
		public List<CollectionChange> Changes { get; } = new();

		protected override void OnItemsChanged(object e)
		{
			if (e is IVectorChangedEventArgs args)
			{
				Changes.Add(args.CollectionChange);
			}

			base.OnItemsChanged(e);
		}
	}

	[TestMethod]
	public async Task When_Group_Removed_Or_Added_Then_OnItemsChanged_Per_Item()
	{
		ObservableCollection<Group> groups = new()
		{
			new Group("A", "a1", "a2"),
			new Group("B", "b1", "b2", "b3"),
		};
		CollectionViewSource source = new() { IsSourceGrouped = true, Source = groups };
		RecordingListView list = new() { Width = 300, Height = 400, ItemsSource = source.View };
		list.GroupStyle.Add(new GroupStyle());

		await UITestHelper.Load(list, _ => list.ContainerFromIndex(0) is not null);
		list.Changes.Clear();

		groups.RemoveAt(0);
		await WindowHelper.WaitForIdle();

		Assert.AreEqual("ItemRemoved,ItemRemoved", string.Join(",", list.Changes));

		list.Changes.Clear();
		groups.Insert(0, new Group("C", "c1"));
		await WindowHelper.WaitForIdle();

		Assert.AreEqual("ItemInserted", string.Join(",", list.Changes));
	}
}
