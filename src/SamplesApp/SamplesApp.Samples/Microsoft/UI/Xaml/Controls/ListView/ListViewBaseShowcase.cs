#nullable enable

using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using System.Runtime.InteropServices.WindowsRuntime;
using System.Threading.Tasks;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Data;
using Microsoft.UI.Xaml.Media;
using Windows.ApplicationModel.DataTransfer;
using Windows.Foundation;
using Windows.UI;

namespace SamplesApp.Windows_UI_Xaml_Controls.ListView;

[Bindable]
public sealed class ShowcaseItem
{
	private static readonly Color[] _palette =
	{
		Color.FromArgb(255, 0, 120, 212),
		Color.FromArgb(255, 16, 124, 16),
		Color.FromArgb(255, 202, 80, 16),
		Color.FromArgb(255, 136, 23, 152),
		Color.FromArgb(255, 0, 133, 117),
		Color.FromArgb(255, 196, 43, 28),
		Color.FromArgb(255, 107, 105, 214),
		Color.FromArgb(255, 152, 111, 11),
	};

	private static readonly string[] _names =
	{
		"Amber", "Basil", "Cedar", "Dahlia", "Elder", "Fennel", "Ginger", "Hazel", "Iris", "Juniper",
		"Kale", "Laurel", "Maple", "Nettle", "Olive", "Poppy", "Quince", "Rowan", "Sage", "Thyme",
	};

	public ShowcaseItem(int index, string? prefix = null)
	{
		Index = index;
		Title = $"{prefix ?? _names[index % _names.Length]} {index}";
		Subtitle = $"Item #{index} · {(index % 3 == 0 ? "three lines of detail text that can wrap when the item is narrow" : "detail")}";
		Brush = new SolidColorBrush(_palette[index % _palette.Length]);
		Initial = Title.Substring(0, 1);
		VariableSize = 32 + (index % 4) * 18;
		IsTile = index % 3 == 2;
	}

	public int Index { get; }

	public string Title { get; }

	public string Subtitle { get; }

	public Brush Brush { get; }

	public string Initial { get; }

	// Height (ListView) or width (GridView) for the variable-size snippet.
	public double VariableSize { get; }

	public bool IsTile { get; }

	public override string ToString() => Title;

	public static ObservableCollection<ShowcaseItem> Create(int count, string? prefix = null)
		=> new(Enumerable.Range(0, count).Select(i => new ShowcaseItem(i, prefix)));
}

[Bindable]
public sealed class ShowcaseGroup : ObservableCollection<ShowcaseItem>
{
	public ShowcaseGroup(string key, IEnumerable<ShowcaseItem> items) : base(items)
	{
		Key = key;
	}

	public string Key { get; }

	public static ObservableCollection<ShowcaseGroup> Create(int groups, int itemsPerGroup)
	{
		ObservableCollection<ShowcaseGroup> result = new();
		var index = 0;
		for (var g = 0; g < groups; g++)
		{
			// The third group is empty.
			var count = g == 2 ? 0 : itemsPerGroup + g % 3;
			result.Add(new ShowcaseGroup($"Group {(char)('A' + g)}", Enumerable.Range(0, count).Select(_ => new ShowcaseItem(index++))));
		}

		return result;
	}
}

public sealed class ShowcaseIncrementalSource : ObservableCollection<ShowcaseItem>, ISupportIncrementalLoading
{
	public const int Total = 300;

	public bool HasMoreItems => Count < Total;

	// The batch sizes the list asked for.
	public List<uint> Requests { get; } = new();

	public IAsyncOperation<LoadMoreItemsResult> LoadMoreItemsAsync(uint count)
		=> AsyncInfo.Run(async _ =>
		{
			Requests.Add(count);
			await Task.Delay(150);

			var toLoad = (uint)Math.Min(Math.Max(count, 10), Total - Count);
			for (var i = 0; i < toLoad; i++)
			{
				Add(new ShowcaseItem(Count));
			}

			return new LoadMoreItemsResult { Count = toLoad };
		});
}

public sealed class ShowcaseTemplateSelector : DataTemplateSelector
{
	public DataTemplate? RowTemplate { get; set; }

	public DataTemplate? TileTemplate { get; set; }

	protected override DataTemplate? SelectTemplateCore(object item) => Select(item);

	protected override DataTemplate? SelectTemplateCore(object item, DependencyObject container) => Select(item);

	private DataTemplate? Select(object item) => item is ShowcaseItem { IsTile: true } ? TileTemplate : RowTemplate;
}

/// <summary>
/// Wires the snippets of the ListView and GridView showcase pages. Both pages use the same element names;
/// a snippet that a page doesn't have is skipped.
/// </summary>
internal sealed class ListViewBaseShowcaseController
{
	private readonly Page _page;
	private readonly ObservableCollection<ShowcaseItem> _mutations = ShowcaseItem.Create(5);
	private readonly ObservableCollection<ShowcaseItem> _reorder = ShowcaseItem.Create(10);
	private readonly ObservableCollection<ShowcaseItem> _chat = ShowcaseItem.Create(3, "Message");
	private readonly ShowcaseIncrementalSource _incremental = new();
	private int _nextMutationIndex = 100;
	private int _selectionEvents;
	private int _clicks;

	public ListViewBaseShowcaseController(Page page)
	{
		_page = page;

		SetSource("TemplatedList", 20);
		SetSource("HeaderFooterList", 8);
		SetSource("OrientationList", 40);
		SetSource("VariableList", 40);
		SetSource("ContainerStyleList", 12);
		SetSource("TemplateSelectorList", 30);
		SetSource("PhasedList", 500);
		SetSource("NonVirtualizingList", 15);
		SetSource("AlternatingList", 40);
		SetSource("SizedList", 60);
		SetSource("ResizableList", 60);
		SetSource("LargeList", 10000);

		InitializeJump();
		InitializeSelection();
		InitializeItemClick();
		InitializeGrouping();
		InitializeMutations();
		InitializeLarge();
		InitializeReorder();
		InitializeIncremental();
		InitializeValueBinding();
		InitializeChat();
		InitializeDragOut();
		InitializeMisc();
	}

	private T? Find<T>(string name) where T : class => _page.FindName(name) as T;

	private void SetSource(string name, int count)
	{
		if (Find<ListViewBase>(name) is { } list)
		{
			list.ItemsSource = ShowcaseItem.Create(count);
		}
	}

	private void OnClick(string name, Action action)
	{
		if (Find<ButtonBase>(name) is { } button)
		{
			button.Click += (_, _) => action();
		}
	}

	private void InitializeJump()
	{
		if (Find<ComboBox>("JumpBox") is not { } jumpBox || Find<Panel>("CardsPanel") is not { } cards)
		{
			return;
		}

		foreach (var card in cards.Children.OfType<Panel>())
		{
			if (card.Children.FirstOrDefault() is TextBlock title)
			{
				jumpBox.Items.Add(new ComboBoxItem { Content = title.Text, Tag = card });
			}
		}

		jumpBox.SelectionChanged += (_, _) =>
		{
			if ((jumpBox.SelectedItem as ComboBoxItem)?.Tag is UIElement card)
			{
				card.StartBringIntoView(new BringIntoViewOptions { AnimationDesired = false, VerticalAlignmentRatio = 0 });
			}
		};
	}

	private void InitializeSelection()
	{
		if (Find<ListViewBase>("SelectionList") is not { } list)
		{
			return;
		}

		list.ItemsSource = ShowcaseItem.Create(15);
		var status = Find<TextBlock>("SelectionStatus");

		void Report(string? last = null)
		{
			if (status is not null)
			{
				var selected = string.Join(",", list.SelectedItems.OfType<ShowcaseItem>().Select(i => i.Index));
				status.Text = $"Mode={list.SelectionMode} · SelectedIndex={list.SelectedIndex} · SelectedItems=[{selected}] · events={_selectionEvents}{(last is null ? "" : $" · last: {last}")}";
			}
		}

		void Run(Action action)
		{
			try
			{
				action();
				Report();
			}
			catch (Exception e)
			{
				Report($"{e.GetType().Name}");
			}
		}

		list.SelectionChanged += (_, e) =>
		{
			_selectionEvents++;
			var added = string.Join(",", e.AddedItems.OfType<ShowcaseItem>().Select(i => i.Index));
			var removed = string.Join(",", e.RemovedItems.OfType<ShowcaseItem>().Select(i => i.Index));
			Report($"+[{added}] -[{removed}]");
		};

		if (Find<ComboBox>("SelectionModeBox") is { } modeBox)
		{
			foreach (var mode in new[] { ListViewSelectionMode.None, ListViewSelectionMode.Single, ListViewSelectionMode.Multiple, ListViewSelectionMode.Extended })
			{
				modeBox.Items.Add(mode.ToString());
			}

			modeBox.SelectedIndex = (int)list.SelectionMode;
			modeBox.SelectionChanged += (_, _) => Run(() => list.SelectionMode = (ListViewSelectionMode)modeBox.SelectedIndex);
		}

		if (Find<CheckBox>("MultiSelectCheckBoxToggle") is { } checkBoxToggle)
		{
			checkBoxToggle.IsChecked = list.IsMultiSelectCheckBoxEnabled;
			checkBoxToggle.Click += (_, _) => Run(() => list.IsMultiSelectCheckBoxEnabled = checkBoxToggle.IsChecked == true);
		}

		if (Find<CheckBox>("FollowsFocusToggle") is { } followsFocusToggle)
		{
			followsFocusToggle.IsChecked = list.SingleSelectionFollowsFocus;
			followsFocusToggle.Click += (_, _) => Run(() => list.SingleSelectionFollowsFocus = followsFocusToggle.IsChecked == true);
		}

		OnClick("SelectAllButton", () => Run(list.SelectAll));
		OnClick("SelectRangeButton", () => Run(() => list.SelectRange(new ItemIndexRange(2, 3))));
		OnClick("DeselectRangeButton", () => Run(() => list.DeselectRange(new ItemIndexRange(3, 1))));
		OnClick("SelectIndexButton", () => Run(() => list.SelectedIndex = 6));
		OnClick("ClearSelectionButton", () => Run(() => list.SelectedItem = null));

		Report();
	}

	private void InitializeItemClick()
	{
		if (Find<ListViewBase>("ClickList") is not { } list)
		{
			return;
		}

		list.ItemsSource = ShowcaseItem.Create(12);
		list.ItemClick += (_, e) =>
		{
			if (Find<TextBlock>("ClickStatus") is { } status)
			{
				status.Text = $"Clicked: {(e.ClickedItem as ShowcaseItem)?.Title} · clicks={++_clicks}";
			}
		};
	}

	private void InitializeGrouping()
	{
		foreach (var (key, groups, perGroup) in new[] { ("GroupedSource", 6, 4), ("GroupedLeftSource", 5, 3) })
		{
			if (_page.Resources.TryGetValue(key, out var resource) && resource is CollectionViewSource source)
			{
				source.Source = ShowcaseGroup.Create(groups, perGroup);
			}
		}

		if (Find<ListViewBase>("GroupedList") is not { } list)
		{
			return;
		}

		if (Find<CheckBox>("StickyToggle") is { } sticky)
		{
			sticky.Click += (_, _) =>
			{
				var enabled = sticky.IsChecked == true;
				switch (list.ItemsPanelRoot)
				{
					case ItemsStackPanel stack:
						stack.AreStickyGroupHeadersEnabled = enabled;
						break;
					case ItemsWrapGrid wrap:
						wrap.AreStickyGroupHeadersEnabled = enabled;
						break;
				}
			};
		}

		if (Find<CheckBox>("HidesIfEmptyToggle") is { } hidesIfEmpty)
		{
			hidesIfEmpty.Click += (_, _) =>
			{
				if (list.GroupStyle.FirstOrDefault() is { } style)
				{
					style.HidesIfEmpty = hidesIfEmpty.IsChecked == true;
				}
			};
		}
	}

	private void InitializeMutations()
	{
		if (Find<ListViewBase>("MutationsList") is not { } list)
		{
			return;
		}

		list.ItemsSource = _mutations;
		var status = Find<TextBlock>("MutationsStatus");

		void Report()
		{
			if (status is not null)
			{
				status.Text = $"Count={_mutations.Count} · [{string.Join(",", _mutations.Select(i => i.Index))}]";
			}
		}

		_mutations.CollectionChanged += (_, _) => Report();

		ShowcaseItem Next() => new(_nextMutationIndex++);

		OnClick("AddButton", () => _mutations.Add(Next()));
		OnClick("InsertButton", () => _mutations.Insert(Math.Min(1, _mutations.Count), Next()));
		OnClick("RemoveFirstButton", () =>
		{
			if (_mutations.Count > 0)
			{
				_mutations.RemoveAt(0);
			}
		});
		OnClick("RemoveLastButton", () =>
		{
			if (_mutations.Count > 0)
			{
				_mutations.RemoveAt(_mutations.Count - 1);
			}
		});
		OnClick("MoveButton", () =>
		{
			if (_mutations.Count > 1)
			{
				_mutations.Move(0, _mutations.Count - 1);
			}
		});
		OnClick("ReplaceButton", () =>
		{
			if (_mutations.Count > 1)
			{
				_mutations[1] = Next();
			}
		});
		OnClick("ClearButton", _mutations.Clear);

		Report();
	}

	private void InitializeLarge()
	{
		if (Find<ListViewBase>("LargeList") is not { } list)
		{
			return;
		}

		var status = Find<TextBlock>("LargeStatus");

		void Report()
		{
			if (status is null)
			{
				return;
			}

			var (first, last) = list.ItemsPanelRoot switch
			{
				ItemsStackPanel stack => (stack.FirstVisibleIndex, stack.LastVisibleIndex),
				ItemsWrapGrid wrap => (wrap.FirstVisibleIndex, wrap.LastVisibleIndex),
				_ => (-1, -1),
			};
			status.Text = $"Items={list.Items.Count} · realized containers={list.ItemsPanelRoot?.Children.Count} · visible={first}..{last}";
		}

		void ScrollTo(int index, ScrollIntoViewAlignment alignment)
		{
			list.ScrollIntoView(list.Items[index], alignment);
			list.UpdateLayout();
			Report();
		}

		OnClick("ScrollTopButton", () => ScrollTo(0, ScrollIntoViewAlignment.Leading));
		OnClick("ScrollMiddleButton", () => ScrollTo(5000, ScrollIntoViewAlignment.Leading));
		OnClick("ScrollMiddleDefaultButton", () => ScrollTo(2500, ScrollIntoViewAlignment.Default));
		OnClick("ScrollEndButton", () => ScrollTo(9999, ScrollIntoViewAlignment.Leading));
		OnClick("LargeStatsButton", Report);
	}

	private void InitializeReorder()
	{
		if (Find<ListViewBase>("ReorderList") is not { } list)
		{
			return;
		}

		list.ItemsSource = _reorder;
		var status = Find<TextBlock>("ReorderStatus");

		void Report()
		{
			if (status is not null)
			{
				status.Text = $"Order: {string.Join(",", _reorder.Select(i => i.Index))}";
			}
		}

		_reorder.CollectionChanged += (_, _) => Report();
		Report();
	}

	private void InitializeIncremental()
	{
		if (Find<ListViewBase>("IncrementalList") is not { } list)
		{
			return;
		}

		var status = Find<TextBlock>("IncrementalStatus");
		_incremental.CollectionChanged += (_, _) =>
		{
			if (status is not null)
			{
				status.Text = $"Loaded {_incremental.Count} of {ShowcaseIncrementalSource.Total} · requested=[{string.Join(",", _incremental.Requests)}]";
			}
		};
		list.ItemsSource = _incremental;
	}

	private void InitializeValueBinding()
	{
		if (Find<ListViewBase>("ValueList") is not { } list)
		{
			return;
		}

		list.ItemsSource = ShowcaseItem.Create(10);
		var status = Find<TextBlock>("ValueStatus");
		list.SelectionChanged += (_, _) =>
		{
			if (status is not null)
			{
				status.Text = $"SelectedValue={list.SelectedValue ?? "null"} · SelectedItem={(list.SelectedItem as ShowcaseItem)?.Title ?? "null"} · SelectedIndex={list.SelectedIndex}";
			}
		};

		OnClick("SelectValueButton", () => list.SelectedValue = 3);
		OnClick("SelectMissingValueButton", () => list.SelectedValue = 999);
	}

	private void InitializeChat()
	{
		if (Find<ListViewBase>("ChatList") is not { } list)
		{
			return;
		}

		list.ItemsSource = _chat;
		OnClick("AddMessageButton", () => _chat.Add(new ShowcaseItem(_chat.Count, "Message")));
	}

	private void InitializeDragOut()
	{
		if (Find<ListViewBase>("DragList") is not { } list)
		{
			return;
		}

		list.ItemsSource = ShowcaseItem.Create(8);
		var status = Find<TextBlock>("DropStatus");
		var drops = 0;

		list.DragItemsStarting += (_, e) =>
		{
			e.Data.SetText(string.Join(", ", e.Items.OfType<ShowcaseItem>().Select(i => i.Title)));
			e.Data.RequestedOperation = DataPackageOperation.Copy;
		};
		list.DragItemsCompleted += (_, e) =>
		{
			if (status is not null)
			{
				status.Text += $" · completed: {e.DropResult}";
			}
		};

		if (Find<FrameworkElement>("DropTarget") is { } target)
		{
			target.DragOver += (_, e) => e.AcceptedOperation = DataPackageOperation.Copy;
			target.Drop += async (_, e) =>
			{
				var text = e.DataView.Contains(StandardDataFormats.Text) ? await e.DataView.GetTextAsync() : "(no text)";
				if (status is not null)
				{
					status.Text = $"Dropped: {text} · drops={++drops}";
				}
			};
		}
	}

	private void InitializeMisc()
	{
		if (Find<ListViewBase>("DisabledList") is { } disabledList && Find<CheckBox>("DisabledToggle") is { } disabledToggle)
		{
			disabledToggle.Click += (_, _) => disabledList.IsEnabled = disabledToggle.IsChecked != true;
		}

		if (Find<ListViewBase>("AlternatingList") is { } alternatingList)
		{
			alternatingList.ContainerContentChanging += (_, e) =>
			{
				if (e.ItemContainer is { } container)
				{
					container.Opacity = e.ItemIndex % 2 == 1 ? 0.45 : 1;
				}
			};
		}

		if (Find<ListViewBase>("SizedList") is { } sizedList && Find<Slider>("MaxRowsSlider") is { } maxRows)
		{
			maxRows.ValueChanged += (_, e) =>
			{
				if (sizedList.ItemsPanelRoot is ItemsWrapGrid wrap)
				{
					wrap.MaximumRowsOrColumns = (int)e.NewValue;
				}
			};
		}

		if (Find<ListViewBase>("HeaderFooterList") is { } headerFooterList)
		{
			OnClick("ChangeHeaderButton", () => headerFooterList.Header = $"Header changed at item count {headerFooterList.Items.Count} ({DateTime.Now.Ticks % 1000})");
		}

		if (Find<ListViewBase>("EmptyList") is { } emptyList)
		{
			ObservableCollection<ShowcaseItem> emptySource = new();
			emptyList.ItemsSource = emptySource;
			OnClick("EmptyAddButton", () => emptySource.Add(new ShowcaseItem(emptySource.Count)));
			OnClick("EmptyClearButton", emptySource.Clear);
		}
	}
}
