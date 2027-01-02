using Microsoft.VisualStudio.TestTools.UnitTesting;
using System;
using System.Collections;
using System.Collections.Generic;
using System.ComponentModel;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Data;
using Microsoft.UI.Xaml.Input;
using Windows.Foundation;
using Windows.Foundation.Collections;
using Uno.UI.Extensions;
using Uno.UI.RuntimeTests.Helpers;
using Windows.System;
using static Private.Infrastructure.TestServices;

namespace Uno.UI.RuntimeTests.Tests.Windows_UI_Xaml_Data
{
	[TestClass]
	public class Given_ISelectionInfo
	{
		[TestMethod]
		[RunsOnUIThread]
		public async Task When_SelectOne()
		{
			var source = SelectionSource.Create(10, isPreselected: x => false);
			var lv = new ListView { ItemsSource = source };

			WindowHelper.WindowContent = lv;
			await WindowHelper.WaitForLoaded(lv);

			var selectionRanges = new List<ItemIndexRange>();
			source.SelectRangeOverride = range =>
			{
				selectionRanges.Add(range);
				source.SelectRangeImpl(range);
			};

			lv.SelectedIndex = 3;

			Assert.IsTrue(source.IsSelected(3), "source.IsSelected(3) == true");
			Assert.HasCount(1, selectionRanges, "selectionRanges.Count == 1");
			var expectedRange = new ItemIndexRange(3, 1);
			Assert.AreEqual(expectedRange.FirstIndex, selectionRanges[0].FirstIndex, "selectionRanges[0] == { 3..3, count = 1 }");
			Assert.AreEqual(expectedRange.LastIndex, selectionRanges[0].LastIndex, "selectionRanges[0] == { 3..3, count = 1 }");
			Assert.AreEqual(expectedRange.Length, selectionRanges[0].Length, "selectionRanges[0] == { 3..3, count = 1 }");
		}

#if HAS_UNO
		[TestMethod]
		[RunsOnUIThread]
		[DataRow(ListViewSelectionMode.Multiple)]
		[DataRow(ListViewSelectionMode.Extended)]
		public async Task When_CtrlA_With_Partial_Selection_Then_All_Selected(ListViewSelectionMode mode)
		{
			var source = SelectionSource.Create(10, isPreselected: x => x < 5);
			var lv = new ListView { ItemsSource = source, SelectionMode = mode };

			WindowHelper.WindowContent = lv;
			await WindowHelper.WaitForLoaded(lv);

			await PressCtrlA(lv);

			Assert.AreEqual(10, source.Count(x => x.Selected));
		}

		[TestMethod]
		[RunsOnUIThread]
		public async Task When_CtrlA_With_Adjacent_Ranges_Covering_All_Then_All_Deselected()
		{
			var source = SelectionSource.Create(10, isPreselected: x => true);
			var lv = new ListView { ItemsSource = source, SelectionMode = ListViewSelectionMode.Multiple };

			WindowHelper.WindowContent = lv;
			await WindowHelper.WaitForLoaded(lv);

			// ListViewBase::OnKeyDown merges the ranges, so split ones still mean "everything is selected".
			source.GetSelectedRangesOverride = () => new[] { new ItemIndexRange(5, 5), new ItemIndexRange(0, 5) };

			await PressCtrlA(lv);

			Assert.AreEqual(0, source.Count(x => x.Selected));
		}

		[TestMethod]
		[RunsOnUIThread]
		public async Task When_CtrlA_With_Gap_In_Ranges_Then_All_Selected()
		{
			var source = SelectionSource.Create(10, isPreselected: x => x != 4);
			var lv = new ListView { ItemsSource = source, SelectionMode = ListViewSelectionMode.Multiple };

			WindowHelper.WindowContent = lv;
			await WindowHelper.WaitForLoaded(lv);

			await PressCtrlA(lv);

			Assert.AreEqual(10, source.Count(x => x.Selected));
		}

		// ListViewBase only handles the keys its items forward.
		private static async Task PressCtrlA(ListView lv)
		{
			var item = (ListViewItem)lv.ContainerFromIndex(0);
			item.Focus(FocusState.Keyboard);
			await WindowHelper.WaitForIdle();

			item.SafeRaiseEvent(UIElement.KeyDownEvent, new KeyRoutedEventArgs(item, VirtualKey.A, VirtualKeyModifiers.Control));
			await WindowHelper.WaitForIdle();
		}
#endif

		// As on Windows: with ISelectionInfo, Selector::PrepareContainerForItemOverride only sets the container's
		// IsSelected (Selector_Partial.cpp), so the SelectedIndex stays -1 although the item shows as selected.
		[TestMethod]
		[RunsOnUIThread]
		public async Task When_PreselectOne()
		{
			var source = SelectionSource.Create(10, isPreselected: x => x == 3);
			var lv = new ListView { ItemsSource = source };

			WindowHelper.WindowContent = lv;
			await WindowHelper.WaitForLoaded(lv);
			await WindowHelper.WaitForIdle();

			Assert.AreEqual(-1, lv.SelectedIndex);
			Assert.IsTrue(((ListViewItem)lv.ContainerFromIndex(3)).IsSelected, "The container should show as selected");
		}

		[TestMethod]
		[RunsOnUIThread]
		public async Task When_SelectOne_Denied()
		{
			var source = SelectionSource.Create(10, isPreselected: x => false);
			var lv = new ListView { ItemsSource = source };

			WindowHelper.WindowContent = lv;
			await WindowHelper.WaitForLoaded(lv);

			source.SelectRangeOverride = range =>
			{
				// denied
			};

			lv.SelectedIndex = 3;

			Assert.IsFalse(source.IsSelected(3), "source.IsSelected(3) == false");
			Assert.AreEqual(-1, lv.SelectedIndex, "lv.SelectedIndex == -1");
			Assert.IsNull(lv.SelectedItem, "lv.SelectedItem == null");
		}

		// On WinUI only ListViewBase hooks ISelectionInfo (ListViewBase_Partial_Selection.cpp), so a ComboBox over a
		// source that is also an ICollectionView selects through the view and never touches ISelectionInfo.
		[TestMethod]
		[RunsOnUIThread]
		[GitHubWorkItem("https://github.com/unoplatform/uno.extensions/issues/2393")]
		public async Task When_ComboBox_Source_Is_Both_CollectionView_And_SelectionInfo_Then_SelectionInfo_Ignored()
		{
			var source = new DualSource(Enumerable.Range(0, 6).Select(i => (object)$"Item {i}"));
			var sut = new ComboBox { Width = 200, ItemsSource = source };

			await UITestHelper.Load(sut, x => x.IsLoaded);

			sut.SelectedIndex = 2;
			sut.SelectedIndex = 4;
			await WindowHelper.WaitForIdle();

			Assert.AreEqual(4, sut.SelectedIndex);
			Assert.AreEqual("Item 4", sut.SelectedItem);
			Assert.AreEqual(4, source.CurrentPosition, "selection should flow through the collection view");
			Assert.AreEqual(0, source.SelectInfoCalls, "ComboBox should not push selection through ISelectionInfo");
		}

		private class DualSource : ICollectionView, ISelectionInfo
		{
			private readonly List<object> _items;
			private int _position = -1;

			public DualSource(IEnumerable<object> items) => _items = items.ToList();

			public int SelectInfoCalls { get; private set; }

			public void SelectRange(ItemIndexRange itemIndexRange) => SelectInfoCalls++;
			public void DeselectRange(ItemIndexRange itemIndexRange) => SelectInfoCalls++;
			public bool IsSelected(int index) => false;
			public IReadOnlyList<ItemIndexRange> GetSelectedRanges() => Array.Empty<ItemIndexRange>();

			public object CurrentItem => _position >= 0 && _position < _items.Count ? _items[_position] : null;
			public int CurrentPosition => _position;
			public bool HasMoreItems => false;
			public bool IsCurrentAfterLast => _position >= _items.Count;
			public bool IsCurrentBeforeFirst => _position < 0;
			public IObservableVector<object> CollectionGroups => null;

			public event EventHandler<object> CurrentChanged;
			public event CurrentChangingEventHandler CurrentChanging;
			public event VectorChangedEventHandler<object> VectorChanged { add { } remove { } }

			public bool MoveCurrentTo(object item) => MoveCurrentToPosition(_items.IndexOf(item));
			public bool MoveCurrentToFirst() => MoveCurrentToPosition(0);
			public bool MoveCurrentToLast() => MoveCurrentToPosition(_items.Count - 1);
			public bool MoveCurrentToNext() => MoveCurrentToPosition(_position + 1);
			public bool MoveCurrentToPrevious() => MoveCurrentToPosition(_position - 1);

			public bool MoveCurrentToPosition(int index)
			{
				if (index == _position)
				{
					return index >= 0 && index < _items.Count;
				}

				var args = new CurrentChangingEventArgs();
				CurrentChanging?.Invoke(this, args);
				_position = index;
				CurrentChanged?.Invoke(this, null);
				return index >= 0 && index < _items.Count;
			}

			public IAsyncOperation<LoadMoreItemsResult> LoadMoreItemsAsync(uint count) => throw new NotSupportedException();

			public object this[int index] { get => _items[index]; set => throw new NotSupportedException(); }
			public int Count => _items.Count;
			public bool IsReadOnly => true;
			public void Add(object item) => throw new NotSupportedException();
			public void Clear() => throw new NotSupportedException();
			public bool Contains(object item) => _items.Contains(item);
			public void CopyTo(object[] array, int arrayIndex) => _items.CopyTo(array, arrayIndex);
			public int IndexOf(object item) => _items.IndexOf(item);
			public void Insert(int index, object item) => throw new NotSupportedException();
			public bool Remove(object item) => throw new NotSupportedException();
			public void RemoveAt(int index) => throw new NotSupportedException();
			public IEnumerator<object> GetEnumerator() => _items.GetEnumerator();
			IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();
		}

		private class SelectionData
		{
			public int Value { get; set; }
			public bool Selected { get; set; }

			public override string ToString() => Value.ToString();
		}
		private class SelectionSource : List<SelectionData>, ISelectionInfo
		{
			public Action<ItemIndexRange> SelectRangeOverride { get; set; }
			public Action<ItemIndexRange> DeselectRangeOverride { get; set; }
			public Func<int, bool> IsSelectedOverride { get; set; }
			public Func<IReadOnlyList<ItemIndexRange>> GetSelectedRangesOverride { get; set; }

			private SelectionSource(IEnumerable<SelectionData> source) : base(source)
			{
				this.SelectRangeOverride = SelectRangeImpl;
				this.DeselectRangeOverride = DeselectRangeImpl;
				this.IsSelectedOverride = IsSelectedImpl;
				this.GetSelectedRangesOverride = GetSelectedRangesImpl;
			}
			public static SelectionSource Create(int count, Func<int, bool> isPreselected) => Create(Enumerable.Range(0, count), isPreselected);
			public static SelectionSource Create(IEnumerable<int> source, Func<int, bool> isPreselected)
			{
				return new(source.Select(x => new SelectionData
				{
					Value = x,
					Selected = isPreselected(x),
				}));
			}

			// ISelectionInfo
			public void SelectRange(ItemIndexRange itemIndexRange) => SelectRangeOverride(itemIndexRange);
			public void DeselectRange(ItemIndexRange itemIndexRange) => DeselectRangeOverride(itemIndexRange);
			public bool IsSelected(int index) => IsSelectedOverride(index);
			public IReadOnlyList<ItemIndexRange> GetSelectedRanges() => GetSelectedRangesOverride();

			// ISelectionInfo impl
			internal void SelectRangeImpl(ItemIndexRange itemIndexRange)
			{
				foreach (var index in ExpandRange(itemIndexRange))
				{
					this[index].Selected = true;
				}
			}
			internal void DeselectRangeImpl(ItemIndexRange itemIndexRange)
			{
				foreach (var index in ExpandRange(itemIndexRange))
				{
					this[index].Selected = false;
				}
			}
			internal bool IsSelectedImpl(int index) => this[index].Selected;
			internal IReadOnlyList<ItemIndexRange> GetSelectedRangesImpl()
			{
				return ReduceToRange(this
					.Select((x, i) => (Index: i, x.Selected))
					.Where(x => x.Selected)
					.Select(x => x.Index)
				).ToArray();
			}

			// helper methods
			internal static IEnumerable<ItemIndexRange> ReduceToRange(IEnumerable<int> indexes)
			{
				int first = int.MinValue;
				uint n = 0;
				foreach (var i in indexes.OrderBy(x => x))
				{
					if (first + n == i)
					{
						n++;
					}
					else
					{
						if (n > 0) yield return new(first, n);

						first = i;
						n = 1;
					}
				}

				if (n > 0)
				{
					yield return new(first, n);
				}
			}
			internal static IEnumerable<int> ExpandRange(ItemIndexRange range) => Enumerable.Range(range.FirstIndex, (int)range.Length);
		}
	}
}
