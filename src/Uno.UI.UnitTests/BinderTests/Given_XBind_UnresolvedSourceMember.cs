#nullable enable

using System;
using System.Collections;
using System.Collections.Generic;
using System.ComponentModel;
using System.Runtime.CompilerServices;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Data;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Uno.UI.DataBinding;
using Uno.UI.Xaml;

namespace Uno.UI.Tests.BinderTests;

/// <summary>
/// x:Bind on a source whose members the runtime lookup (bindable metadata, then reflection) cannot find,
/// as when a trimmed or NativeAOT app has no reflection metadata for a view model.
/// </summary>
/// <remarks>
/// The members are implemented explicitly, so they are invisible to a lookup by name on the runtime type
/// while the compiled selector still reads them.
/// </remarks>
[UITestClass]
public class Given_XBind_UnresolvedSourceMember
{
	private const string Issue = "https://github.com/unoplatform/uno/issues/27233";
	private const string InterfaceMemberIssue = "https://github.com/unoplatform/uno/issues/22223";

	private bool _handleSetTargetValueExceptions;

	[TestInitialize]
	public void Initialize()
		=> _handleSetTargetValueExceptions = FeatureConfiguration.BindingExpression.HandleSetTargetValueExceptions;

	[TestCleanup]
	public void Cleanup()
		=> FeatureConfiguration.BindingExpression.HandleSetTargetValueExceptions = _handleSetTargetValueExceptions;

	[TestMethod]
	[GitHubWorkItem(Issue)]
	public void When_DataContext_Leaf_Then_Initial_Value_Applied()
	{
		var source = new Item("initial");
		var sut = new Border();

		sut.SetBinding(FrameworkElement.TagProperty, OneWay(s => (true, ((IItem)s).Title), "Title"));
		sut.DataContext = source;

		Assert.AreEqual("initial", sut.Tag);
	}

	[TestMethod]
	[GitHubWorkItem(Issue)]
	public void When_DataContext_Leaf_Then_Changes_Applied()
	{
		var source = new Item("initial");
		var sut = new Border();

		sut.SetBinding(FrameworkElement.TagProperty, OneWay(s => (true, ((IItem)s).Title), "Title"));
		sut.DataContext = source;

		source.SetTitle("updated");

		Assert.AreEqual("updated", sut.Tag);
	}

	[TestMethod]
	[GitHubWorkItem(Issue)]
	public void When_CompiledSource_Leaf_Then_Initial_Value_And_Changes_Applied()
	{
		var source = new Item("initial");
		var sut = new Border();

		var binding = new Binding { Mode = BindingMode.OneWay };
		binding.SetBindingXBindProvider(source, s => (true, ((IItem)s).Title), null, new[] { "Title" });
		sut.SetBinding(FrameworkElement.TagProperty, binding);
		sut.ApplyXBind();

		Assert.AreEqual("initial", sut.Tag);

		source.SetTitle("updated");

		Assert.AreEqual("updated", sut.Tag);
	}

	[TestMethod]
	[GitHubWorkItem(Issue)]
	public void When_Function_Argument_Then_Initial_Value_And_Changes_Applied()
	{
		var source = new Item("initial");
		var sut = new Border();

		sut.SetBinding(FrameworkElement.TagProperty, OneWay(s => (true, ((IItem)s).Title?.ToUpperInvariant()), "Title"));
		sut.DataContext = source;

		Assert.AreEqual("INITIAL", sut.Tag);

		source.SetTitle("updated");

		Assert.AreEqual("UPDATED", sut.Tag);
	}

	[TestMethod]
	[GitHubWorkItem(Issue)]
	public void When_TwoWay_Then_Initial_Value_Applied_And_Source_Updated()
	{
		var source = new Item("initial");
		var sut = new Border();

		var binding = new Binding { Mode = BindingMode.TwoWay };
		binding.SetBindingXBindProvider(
			null,
			s => (true, ((IItem)s).Title),
			(s, value) => ((Item)s).SetTitle((string?)value),
			new[] { "Title" });
		sut.SetBinding(FrameworkElement.TagProperty, binding);
		sut.DataContext = source;

		Assert.AreEqual("initial", sut.Tag);

		sut.Tag = "from target";

		Assert.AreEqual("from target", ((IItem)source).Title);
	}

	[TestMethod]
	[GitHubWorkItem(Issue)]
	public void When_Leaf_Is_Null_Then_TargetNullValue_Applied()
	{
		var source = new Item(null);
		var sut = new Border();

		var binding = OneWay(s => (true, ((IItem)s).Title), "Title");
		binding.TargetNullValue = "none";
		sut.SetBinding(FrameworkElement.TagProperty, binding);
		sut.DataContext = source;

		Assert.AreEqual("none", sut.Tag);

		source.SetTitle("updated");

		Assert.AreEqual("updated", sut.Tag);
	}

	[TestMethod]
	[GitHubWorkItem(Issue)]
	public void When_Unresolved_Intermediate_Then_Initial_Value_Applied()
	{
		var source = new Item("root") { ChildItem = new Item("child") };
		var sut = new Border();

		sut.SetBinding(FrameworkElement.TagProperty, OneWay(s => (true, ((IItem)s).Child?.Title), "Child.Title"));
		sut.DataContext = source;

		Assert.AreEqual("child", sut.Tag);
	}

	[TestMethod]
	[GitHubWorkItem(Issue)]
	public void When_Unresolved_Intermediate_Replaced_Then_Change_Applied()
	{
		var source = new Item("root") { ChildItem = new Item("child") };
		var sut = new Border();

		sut.SetBinding(FrameworkElement.TagProperty, OneWay(s => (true, ((IItem)s).Child?.Title), "Child.Title"));
		sut.DataContext = source;

		source.SetChild(new Item("replaced"));

		Assert.AreEqual("replaced", sut.Tag);
	}

	[TestMethod]
	[DataRow(true)]
	[DataRow(false)]
	public void When_Resolved_Intermediate_Is_Null_Then_Target_Unchanged(bool handleExceptions)
	{
		FeatureConfiguration.BindingExpression.HandleSetTargetValueExceptions = handleExceptions;

		var source = new PublicItem();
		var sut = new Border { Tag = "untouched" };

		sut.SetBinding(FrameworkElement.TagProperty, OneWay(s => (true, ((PublicItem)s).Child!.Title), "Child.Title"));
		sut.DataContext = source;

		Assert.AreEqual("untouched", sut.Tag);

		source.Child = new PublicItem { Title = "child" };

		Assert.AreEqual("child", sut.Tag);

		source.Child = null;

		Assert.AreEqual("child", sut.Tag);
	}

	[TestMethod]
	[GitHubWorkItem(Issue)]
	public void When_Unresolved_Intermediate_Is_Null_Then_Selector_Decides()
	{
		var source = new Item("root");
		var sut = new Border { Tag = "untouched" };

		sut.SetBinding(
			FrameworkElement.TagProperty,
			OneWay(s => ((IItem)s).Child is { } child ? (true, child.Title) : (false, null), "Child.Title"));
		sut.DataContext = source;

		Assert.AreEqual("untouched", sut.Tag);

		source.SetChild(new Item("child"));

		Assert.AreEqual("child", sut.Tag);
	}

	/// <remarks>
	/// The generator emits a selector without null checks for members it cannot see, such as the ones
	/// another generator adds to the same project.
	/// </remarks>
	[TestMethod]
	[GitHubWorkItem(Issue)]
	public void When_Unresolved_Intermediate_Is_Null_And_Selector_Has_No_Null_Check_Then_Binding_Fails()
	{
		FeatureConfiguration.BindingExpression.HandleSetTargetValueExceptions = true;

		var source = new Item("root");
		var sut = new Border { Tag = "untouched" };

		sut.SetBinding(FrameworkElement.TagProperty, OneWay(s => (true, ((IItem)s).Child!.Title), "Child.Title"));
		sut.DataContext = source;

		Assert.IsNull(sut.Tag);

		source.SetChild(new Item("child"));

		Assert.AreEqual("child", sut.Tag);

		source.SetChild(null);

		Assert.IsNull(sut.Tag);
	}

	[TestMethod]
	[GitHubWorkItem(Issue)]
	public void When_Unresolved_Intermediate_Is_Null_And_Selector_Has_No_Null_Check_Then_Throws_Without_Exception_Handling()
	{
		FeatureConfiguration.BindingExpression.HandleSetTargetValueExceptions = false;

		var source = new Item("root");
		var sut = new Border { Tag = "untouched" };

		sut.SetBinding(FrameworkElement.TagProperty, OneWay(s => (true, ((IItem)s).Child!.Title), "Child.Title"));

		Assert.ThrowsExactly<NullReferenceException>(() => sut.DataContext = source);
	}

	[TestMethod]
	[GitHubWorkItem(Issue)]
	[DataRow(true)]
	[DataRow(false)]
	public void When_Unresolved_Intermediate_Is_Null_Then_FallbackValue_Applied(bool selectorChecksNull)
	{
		var source = new Item("root");
		var sut = new Border { Tag = "untouched" };

		var binding = selectorChecksNull
			? OneWay(s => ((IItem)s).Child is { } child ? (true, child.Title) : (false, null), "Child.Title")
			: OneWay(s => (true, ((IItem)s).Child!.Title), "Child.Title");
		binding.FallbackValue = "fallback";
		sut.SetBinding(FrameworkElement.TagProperty, binding);
		sut.DataContext = source;

		Assert.AreEqual("fallback", sut.Tag);

		source.SetChild(new Item("child"));

		Assert.AreEqual("child", sut.Tag);
	}

	[TestMethod]
	[GitHubWorkItem(InterfaceMemberIssue)]
	public void When_Interface_Member_Of_Array_Then_Value_Applied()
		=> AssertCountApplied(new[] { new PublicItem(), new PublicItem() }, new[] { new PublicItem() });

	[TestMethod]
	[GitHubWorkItem(InterfaceMemberIssue)]
	public void When_Interface_Member_Of_Collection_Expression_Then_Value_Applied()
		=> AssertCountApplied([new PublicItem(), new PublicItem()], [new PublicItem()]);

	/// <remarks>
	/// Neither an array nor the list of a collection expression has a public Count.
	/// </remarks>
	private static void AssertCountApplied(IReadOnlyList<PublicItem> two, IReadOnlyList<PublicItem> one)
	{
		var source = new PublicItem { Items = two };
		var sut = new Border();

		sut.SetBinding(FrameworkElement.TagProperty, OneWay(s => (true, ((PublicItem)s).Items!.Count), "Items.Count"));
		sut.DataContext = source;

		Assert.AreEqual(2, sut.Tag);

		source.Items = one;

		Assert.AreEqual(1, sut.Tag);
	}

	[TestMethod]
	[DataRow(true)]
	[DataRow(false)]
	public void When_Index_Out_Of_Range_Then_Target_Unchanged(bool handleExceptions)
	{
		FeatureConfiguration.BindingExpression.HandleSetTargetValueExceptions = handleExceptions;

		var source = new PublicItem { List = new List<PublicItem> { new() { Title = "first" } } };
		var sut = new Border { Tag = "untouched" };

		sut.SetBinding(FrameworkElement.TagProperty, OneWay(s => (true, ((PublicItem)s).List![1].Title), "List[1].Title"));
		sut.DataContext = source;

		Assert.AreEqual("untouched", sut.Tag);

		source.List = new List<PublicItem> { new() { Title = "first" }, new() { Title = "second" } };

		Assert.AreEqual("second", sut.Tag);
	}

	[TestMethod]
	[GitHubWorkItem(InterfaceMemberIssue)]
	public void When_Indexer_Is_Explicit_Then_Value_Applied()
	{
		var source = new PublicItem { List = new ExplicitList(new PublicItem { Title = "first" }) };
		var sut = new Border();

		sut.SetBinding(FrameworkElement.TagProperty, OneWay(s => (true, ((PublicItem)s).List![0].Title), "List[0].Title"));
		sut.DataContext = source;

		Assert.AreEqual("first", sut.Tag);

		source.List = new ExplicitList(new PublicItem { Title = "replaced" });

		Assert.AreEqual("replaced", sut.Tag);
	}

	/// <remarks>
	/// The path reads the pair into a box that nothing else references, and holds its sources weakly.
	/// </remarks>
	[TestMethod]
	public void When_Intermediate_Is_Collected_Then_Changes_Applied()
	{
		var key = new PublicItem { Title = "initial" };
		var sut = new Border();

		Bind(sut, key);

		Assert.AreEqual("initial", sut.Tag);

		GC.Collect();
		GC.WaitForPendingFinalizers();
		GC.Collect();

		key.Title = "updated";

		Assert.AreEqual("updated", sut.Tag);

		[MethodImpl(MethodImplOptions.NoInlining)]
		static void Bind(Border sut, PublicItem key)
		{
			sut.SetBinding(
				FrameworkElement.TagProperty,
				OneWay(s => (true, ((PairSource)s).Pair.Key.Title), "Pair.Key.Title"));
			sut.DataContext = new PairSource(key);
		}
	}

	[TestMethod]
	public void When_Member_Is_Not_Found_Then_Getter_Is_Unresolved()
	{
		Assert.IsTrue(IsUnresolved(typeof(Item), "Title"));
		Assert.IsTrue(IsUnresolved(typeof(PublicItem[]), "Count"));
		Assert.IsTrue(IsUnresolved(typeof(ExplicitList), "[0]"));

		Assert.IsFalse(IsUnresolved(typeof(PublicItem), "Title"));
		Assert.IsFalse(IsUnresolved(typeof(PublicItem[]), "[0]"));

		static bool IsUnresolved(Type type, string member)
			=> BindingPropertyHelper.IsUnresolvedMember(BindingPropertyHelper.GetValueGetter(type, member, allowPrivateMembers: true));
	}

	private static Binding OneWay(Func<object, (bool, object?)> selector, params string[] paths)
	{
		var binding = new Binding { Mode = BindingMode.OneWay };
		binding.SetBindingXBindProvider(null, selector!, null, paths);
		return binding;
	}

	public interface IItem
	{
		string? Title { get; }

		IItem? Child { get; }
	}

	public sealed class Item : IItem, INotifyPropertyChanged
	{
		private string? _title;

		public Item(string? title) => _title = title;

		public event PropertyChangedEventHandler? PropertyChanged;

		internal Item? ChildItem { get; set; }

		string? IItem.Title => _title;

		IItem? IItem.Child => ChildItem;

		public void SetTitle(string? title)
		{
			_title = title;
			PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(IItem.Title)));
		}

		public void SetChild(Item? child)
		{
			ChildItem = child;
			PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(IItem.Child)));
		}
	}

	public sealed class PublicItem : INotifyPropertyChanged
	{
		private string? _title;
		private PublicItem? _child;
		private IReadOnlyList<PublicItem>? _items;
		private IList<PublicItem>? _list;

		public event PropertyChangedEventHandler? PropertyChanged;

		public string? Title
		{
			get => _title;
			set => Set(ref _title, value);
		}

		public IReadOnlyList<PublicItem>? Items
		{
			get => _items;
			set => Set(ref _items, value);
		}

		public IList<PublicItem>? List
		{
			get => _list;
			set => Set(ref _list, value);
		}

		public PublicItem? Child
		{
			get => _child;
			set => Set(ref _child, value);
		}

		private void Set<T>(ref T field, T value, [CallerMemberName] string? name = null)
		{
			field = value;
			PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
		}
	}

	public sealed class PairSource(PublicItem key)
	{
		public KeyValuePair<PublicItem, int> Pair { get; } = new(key, 0);
	}

	public sealed class ExplicitList(params PublicItem[] items) : IList<PublicItem>
	{
		private readonly List<PublicItem> _items = new(items);

		PublicItem IList<PublicItem>.this[int index]
		{
			get => _items[index];
			set => _items[index] = value;
		}

		int ICollection<PublicItem>.Count => _items.Count;

		bool ICollection<PublicItem>.IsReadOnly => false;

		void ICollection<PublicItem>.Add(PublicItem item) => _items.Add(item);

		void ICollection<PublicItem>.Clear() => _items.Clear();

		bool ICollection<PublicItem>.Contains(PublicItem item) => _items.Contains(item);

		void ICollection<PublicItem>.CopyTo(PublicItem[] array, int arrayIndex) => _items.CopyTo(array, arrayIndex);

		IEnumerator<PublicItem> IEnumerable<PublicItem>.GetEnumerator() => _items.GetEnumerator();

		IEnumerator IEnumerable.GetEnumerator() => _items.GetEnumerator();

		int IList<PublicItem>.IndexOf(PublicItem item) => _items.IndexOf(item);

		void IList<PublicItem>.Insert(int index, PublicItem item) => _items.Insert(index, item);

		bool ICollection<PublicItem>.Remove(PublicItem item) => _items.Remove(item);

		void IList<PublicItem>.RemoveAt(int index) => _items.RemoveAt(index);
	}
}
