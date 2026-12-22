using System;
using System.Collections;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Collections.Specialized;
using System.Diagnostics.Metrics;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using Microsoft.UI.Xaml.Data;
using Microsoft.UI.Xaml;
using Windows.Foundation.Collections;

namespace Uno.UI.RuntimeTests.Tests.Windows_UI_Xaml_Data;

[TestClass]
[RunsOnUIThread]
public class Given_CollectionView
{
	[TestMethod]
	public void When_Grouped_With_ItemsPath()
	{
		var data = new List<GroupItemDto>
		{
			new("1", "Test 1|1", "Group 1"),
			new("2", "Test 2|1", "Group 1"),
			new("3", "Test 3|1", "Group 1"),
			new("4", "Test 1|2", "Group 2"),
			new("5", "Test 2|2", "Group 2"),
			new("6", "Test 3|2", "Group 2"),
			new("7", "Test 1|3", "Group 3"),
			new("8", "Test 2|3", "Group 3"),
			new("9", "Test 3|3", "Group 3"),
		};

		var groupedItems = from item in data
						   group item by item.GroupName into g
						   select new { GroupName = g.Key, Items = g.ToList() };

		var cvs = new CollectionViewSource();
		cvs.IsSourceGrouped = true;
		cvs.ItemsPath = new PropertyPath("Items");
		cvs.Source = groupedItems.ToList();

		var type = GetItemType(cvs.View);
		Assert.AreEqual(typeof(GroupItemDto), type);
	}

	[TestMethod]
	public void When_Grouped_Get_Count()
	{
		var data = new List<GroupItemDto>
		{
			new("1", "Test 1|1", "Group 1"),
			new("2", "Test 2|1", "Group 1"),
			new("3", "Test 3|1", "Group 1"),
			new("4", "Test 1|2", "Group 2"),
			new("5", "Test 2|2", "Group 2"),
			new("6", "Test 3|2", "Group 2"),
			new("7", "Test 1|3", "Group 3"),
			new("8", "Test 2|3", "Group 3"),
			new("9", "Test 3|3", "Group 3"),
		};

		var groupedItems = from item in data
						   group item by item.GroupName into g
						   select new { GroupName = g.Key, Items = g.ToList() };

		var cvs = new CollectionViewSource();
		cvs.IsSourceGrouped = true;
		cvs.ItemsPath = new PropertyPath("Items");
		cvs.Source = groupedItems.ToList();

		var count = GetCount(cvs.View);
		Assert.AreEqual(9, count);
	}

	private static List<string> RecordVectorChanges(ICollectionView view)
	{
		List<string> changes = new();
		view.VectorChanged += (s, e) => changes.Add($"{e.CollectionChange}:{e.Index}");
		return changes;
	}

	private static ObservableCollection<ObservableCollection<string>> CreateObservableGroups() => new()
	{
		new() { "a1", "a2" },
		new() { "b1", "b2" },
	};

	[TestMethod]
	public void When_Ungrouped_Source_Changes_Then_VectorChanged_Raised()
	{
		ObservableCollection<string> source = new() { "a", "b" };
		CollectionViewSource cvs = new() { Source = source };
		var view = cvs.View;
		var changes = RecordVectorChanges(view);

		source.Add("c");
		source.RemoveAt(0);
		source[0] = "d";
		source.Move(0, 1);
		source.Clear();

		CollectionAssert.AreEqual(new[] { "ItemInserted:2", "ItemRemoved:0", "ItemChanged:0", "Reset:0", "Reset:0" }, changes);
	}

	[TestMethod]
	public void When_Item_Inserted_Before_Current_Then_Current_Item_Kept()
	{
		ObservableCollection<string> source = new() { "a", "b", "c" };
		CollectionViewSource cvs = new() { Source = source };
		var view = cvs.View;
		view.MoveCurrentToPosition(1);

		source.Insert(0, "new");

		Assert.AreEqual(2, view.CurrentPosition);
		Assert.AreEqual("b", view.CurrentItem);
	}

	[TestMethod]
	public void When_Current_Item_Removed_Then_Next_Item_Is_Current()
	{
		ObservableCollection<string> source = new() { "a", "b", "c" };
		CollectionViewSource cvs = new() { Source = source };
		var view = cvs.View;
		view.MoveCurrentToPosition(1);

		source.RemoveAt(1);

		Assert.AreEqual(1, view.CurrentPosition);
		Assert.AreEqual("c", view.CurrentItem);
	}

	[TestMethod]
	public void When_Last_Item_Is_Current_And_Removed_Then_New_Last_Is_Current()
	{
		ObservableCollection<string> source = new() { "a", "b" };
		CollectionViewSource cvs = new() { Source = source };
		var view = cvs.View;
		view.MoveCurrentToLast();

		source.RemoveAt(1);

		Assert.AreEqual(0, view.CurrentPosition);
		Assert.AreEqual("a", view.CurrentItem);
	}

	[TestMethod]
	public void When_Moved_Past_Ends_Then_Before_First_And_After_Last()
	{
		CollectionViewSource cvs = new() { Source = new List<string> { "a", "b" } };
		var view = cvs.View;

		Assert.IsFalse(view.MoveCurrentToPosition(-5));
		Assert.AreEqual(-1, view.CurrentPosition);
		Assert.IsTrue(view.IsCurrentBeforeFirst);
		Assert.IsNull(view.CurrentItem);

		Assert.IsFalse(view.MoveCurrentToPosition(5));
		Assert.AreEqual(2, view.CurrentPosition);
		Assert.IsTrue(view.IsCurrentAfterLast);
		Assert.IsNull(view.CurrentItem);
	}

	[TestMethod]
	public void When_Item_Of_Group_Changes_Then_VectorChanged_Has_Flat_Index()
	{
		var source = CreateObservableGroups();
		CollectionViewSource cvs = new() { IsSourceGrouped = true, Source = source };
		var view = cvs.View;
		var changes = RecordVectorChanges(view);

		source[1].Add("b3");
		source[1].RemoveAt(0);
		source[0].Insert(1, "a1.5");

		CollectionAssert.AreEqual(new[] { "ItemInserted:4", "ItemRemoved:2", "ItemInserted:1" }, changes);
		CollectionAssert.AreEqual(new object[] { "a1", "a1.5", "a2", "b2", "b3" }, view.ToArray());
	}

	[TestMethod]
	public void When_Group_Inserted_Then_VectorChanged_Raised_Per_Item()
	{
		var source = CreateObservableGroups();
		CollectionViewSource cvs = new() { IsSourceGrouped = true, Source = source };
		var view = cvs.View;
		var changes = RecordVectorChanges(view);

		source.Insert(1, new() { "n1", "n2" });

		// WinUI raises the items of a group from the last one to the first.
		CollectionAssert.AreEqual(new[] { "ItemInserted:3", "ItemInserted:2" }, changes);
		Assert.HasCount(3, view.CollectionGroups);
		Assert.HasCount(6, view);
	}

	[TestMethod]
	public void When_Group_Removed_Then_VectorChanged_Raised_Per_Item()
	{
		var source = CreateObservableGroups();
		CollectionViewSource cvs = new() { IsSourceGrouped = true, Source = source };
		var view = cvs.View;
		var changes = RecordVectorChanges(view);

		source.RemoveAt(0);

		CollectionAssert.AreEqual(new[] { "ItemRemoved:1", "ItemRemoved:0" }, changes);
		Assert.HasCount(1, view.CollectionGroups);
		CollectionAssert.AreEqual(new object[] { "b1", "b2" }, view.ToArray());
	}

	[TestMethod]
	public void When_Group_Replaced_Then_Removed_And_Inserted()
	{
		var source = CreateObservableGroups();
		CollectionViewSource cvs = new() { IsSourceGrouped = true, Source = source };
		var view = cvs.View;
		var changes = RecordVectorChanges(view);

		source[0] = new() { "n1" };

		CollectionAssert.AreEqual(new[] { "ItemRemoved:1", "ItemRemoved:0", "ItemInserted:0" }, changes);
		CollectionAssert.AreEqual(new object[] { "n1", "b1", "b2" }, view.ToArray());
	}

	[TestMethod]
	[PlatformCondition(ConditionMode.Exclude, RuntimeTestPlatforms.WinAppSDK)] // WinUI only reads the first item of a collection change that covers several.
	[GitHubWorkItem("https://github.com/unoplatform/uno/issues/1362")]
	public void When_Several_Items_Change_At_Once_Then_VectorChanged_Raised_Per_Item()
	{
		RangeObservableCollection source = new() { "a", "b" };
		CollectionViewSource cvs = new() { Source = source };
		var view = cvs.View;
		var changes = RecordVectorChanges(view);

		source.InsertRange(1, "x", "y");
		source.RemoveRange(0, 2);

		CollectionAssert.AreEqual(new[] { "ItemInserted:1", "ItemInserted:2", "ItemRemoved:0", "ItemRemoved:0" }, changes);
		CollectionAssert.AreEqual(new object[] { "y", "b" }, view.ToArray());
	}

	private sealed class RangeObservableCollection : ObservableCollection<string>
	{
		public void InsertRange(int index, params string[] items)
		{
			for (var i = 0; i < items.Length; i++)
			{
				Items.Insert(index + i, items[i]);
			}

			OnCollectionChanged(new(NotifyCollectionChangedAction.Add, items, index));
		}

		public void RemoveRange(int index, int count)
		{
			var removed = Items.Skip(index).Take(count).ToArray();
			for (var i = 0; i < count; i++)
			{
				Items.RemoveAt(index);
			}

			OnCollectionChanged(new(NotifyCollectionChangedAction.Remove, removed, index));
		}
	}

	private int GetCount(ICollectionView view)
	{
		int num = 0;
		IEnumerable dataSource = view;
		if (dataSource != null)
		{
			IEnumerator enumerator = dataSource.GetEnumerator();
			if (enumerator != null)
			{
				while (enumerator.MoveNext())
				{
					num++;
				}
			}
		}
		return num;
	}

	private Type GetItemType(IEnumerable list)
	{
		Type type = list.GetType();
		Type type2 = null;
		bool flag = false;
		if (type2 == null || type2 == typeof(object) || flag)
		{
			Type type3 = null;
			IEnumerator enumerator = list.GetEnumerator();
			type3 = ((!enumerator.MoveNext() || enumerator.Current == null) ?
				(from object x in list select x.GetType()).FirstOrDefault() : enumerator.Current.GetType());
			if (type3 != typeof(object))
			{
				return type3;
			}
		}
		if (flag)
		{
			return null;
		}
		return type2;
	}

	private record GroupItemDto(string Number, string Name, string GroupName);
}
