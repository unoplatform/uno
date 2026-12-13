using System;
using System.Collections;
using System.Collections.Generic;
using System.Collections.Specialized;
using System.Linq;
using Windows.Foundation.Collections;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Data;
using Microsoft.UI.Xaml.Markup;
using Microsoft.UI.Xaml.Automation.Peers;
using Uno.Disposables;
using Uno.Extensions;
using Uno.Extensions.Specialized;
using Uno.Foundation.Logging;
using Uno.UI;
using Uno.UI.DataBinding;
using Uno.UI.Extensions;
using Uno.UI.Helpers.Boxes;
using System.Diagnostics.CodeAnalysis;

using _View = Microsoft.UI.Xaml.UIElement;
using _ViewGroup = Microsoft.UI.Xaml.UIElement;
using System.Text;
using Windows.Foundation;

namespace Microsoft.UI.Xaml.Controls
{
	[ContentProperty(Name = nameof(Items))]
	public partial class ItemsControl : Control, IItemsControl
	{
		private readonly SerialDisposable _notifyCollectionChanged = new SerialDisposable();
		private readonly SerialDisposable _notifyCollectionGroupsChanged = new SerialDisposable();
		private readonly SerialDisposable _cvsViewChanged = new SerialDisposable();

		private bool _isTemplateApplied;
		private ItemCollection _items = new ItemCollection();
		private (object Source, IEnumerable Snapshot)? _cachedItemsSource;

		// This gets prepended to MaterializedContainers to ensure it's being considered
		// even if it might not yet have be added to the ItemsPanel (e.eg., NativeListViewBase).
		private DependencyObject _containerBeingPrepared;

		private int[] _groupCounts;

		internal ScrollViewer ScrollViewer { get; private set; }

		internal ItemsPresenter ItemsPresenter { get; private set; }

		/// <summary>
		/// This template is stored here in order to allow for
		/// FrameworkTemplate pooling to function properly when an ItemTemplateSelector has been
		/// specified.
		/// </summary>
		private readonly static DataTemplate InnerContentPresenterTemplate = new DataTemplate(null, (_, _) => new ContentPresenter());

		public static ItemsControl GetItemsOwner(DependencyObject element)
		{
			// ItemsControl is provided ONLY for the ItemsHost panel
			// Neither the ItemsPresenter nor an item container will give a non null result.
			var panel = element as Panel;
			if (panel != null && panel.IsItemsHost)
			{
				return panel.ItemsOwner;
			}
			else
			{
				return null;
			}
		}

		public ItemsControl()
		{
			Initialize();

			DefaultStyleKey = typeof(ItemsControl);
		}

		void Initialize()
		{
			InitializePartial();

			_items.VectorChanged += OnItemsVectorChanged;
			GroupStyle.VectorChanged += OnGroupStyleChanged;
		}

		// MUX Reference ItemsControl_Partial.cpp, OnGroupStyleChanged: RefreshContainers.
		private void OnGroupStyleChanged(IObservableVector<GroupStyle> sender, IVectorChangedEventArgs e)
		{
			Refresh();
			UpdateItems(null);
		}

		private void OnItemsVectorChanged(IObservableVector<object> sender, IVectorChangedEventArgs e)
		{
			OnItemsSourceSingleCollectionChanged(this, e.ToNotifyCollectionChangedEventArgs(), 0);
			OnItemsChanged(e);
		}

		partial void InitializePartial();
		partial void RequestLayoutPartial();

		private _ViewGroup _internalItemsPanelRoot;
		/// <summary>
		/// The actual View that acts as the ItemsPanelRoot (used by FlipView and ListView, which don't use actual Panels)
		/// </summary>
		internal _ViewGroup InternalItemsPanelRoot
		{
			get { return _internalItemsPanelRoot; }
			set
			{
				if (_internalItemsPanelRoot is DependencyObject provider)
				{
					provider.SetParent(null);
				}

				_internalItemsPanelRoot = value;
			}
		}

		private Panel _itemsPanelRoot;
		public Panel ItemsPanelRoot
		{
			get { return _itemsPanelRoot; }
			internal set
			{
				if (_itemsPanelRoot is DependencyObject provider)
				{
					provider.SetParent(null);
				}

				_itemsPanelRoot = value;
			}
		}

		/// <summary>
		/// True if ItemsControl should manage the children of ItemsPanel, false if this is handled by an inheriting class.
		/// </summary>
		private protected virtual bool ShouldItemsControlManageChildren { get { return ItemsPanelRoot == InternalItemsPanelRoot; } }

		internal bool ManagesItemsPanelChildren => ShouldItemsControlManageChildren;

		#region ItemsPanel DependencyProperty

		public ItemsPanelTemplate ItemsPanel
		{
			get { return (ItemsPanelTemplate)GetValue(ItemsPanelProperty); }
			set { SetValue(ItemsPanelProperty, value); }
		}

		public static DependencyProperty ItemsPanelProperty { get; } =
			DependencyProperty.Register(
				"ItemsPanel",
				typeof(ItemsPanelTemplate),
				typeof(ItemsControl),
				new FrameworkPropertyMetadata(
					(ItemsPanelTemplate)null,
					FrameworkPropertyMetadataOptions.ValueDoesNotInheritDataContext | FrameworkPropertyMetadataOptions.AffectsMeasure,
					(s, e) => ((ItemsControl)s)?.OnItemsPanelChanged((ItemsPanelTemplate)e.OldValue, (ItemsPanelTemplate)e.NewValue)
				)
			);

		private void OnItemsPanelChanged(ItemsPanelTemplate oldItemsPanel, ItemsPanelTemplate newItemsPanel)
		{
			if (_isTemplateApplied && !Equals(oldItemsPanel, newItemsPanel))
			{
				UpdateItemsPanelRoot();
			}
		}

		#endregion

		#region ItemTemplate DependencyProperty

		public DataTemplate ItemTemplate
		{
			get { return (DataTemplate)GetValue(ItemTemplateProperty); }
			set { SetValue(ItemTemplateProperty, value); }
		}

		public static DependencyProperty ItemTemplateProperty { get; } =
			DependencyProperty.Register(
				"ItemTemplate",
				typeof(DataTemplate),
				typeof(ItemsControl),
				new FrameworkPropertyMetadata(
					(DataTemplate)null,
					FrameworkPropertyMetadataOptions.ValueDoesNotInheritDataContext,
					(s, e) => ((ItemsControl)s)?.OnItemTemplateChanged((DataTemplate)e.OldValue, (DataTemplate)e.NewValue)
				)
			);

		protected virtual void OnItemTemplateChanged(DataTemplate oldItemTemplate, DataTemplate newItemTemplate)
		{
			void OnCurrentItemTemplateUpdated()
			{
				// Recreate item containers and refresh items
				Refresh();
				UpdateItems(null);
			}

			if (TemplateManager.IsDataTemplateDynamicUpdateEnabled)
			{
				Uno.UI.TemplateUpdateSubscription.Attach(this, newItemTemplate, OnCurrentItemTemplateUpdated);
			}

			OnCurrentItemTemplateUpdated();
		}

		#endregion

		#region ItemTemplateSelector DependencyProperty

		public DataTemplateSelector ItemTemplateSelector
		{
			get { return (DataTemplateSelector)GetValue(ItemTemplateSelectorProperty); }
			set { SetValue(ItemTemplateSelectorProperty, value); }
		}

		public static DependencyProperty ItemTemplateSelectorProperty { get; } =
			DependencyProperty.Register(
				"ItemTemplateSelector",
				typeof(DataTemplateSelector),
				typeof(ItemsControl),
				new FrameworkPropertyMetadata(
					(DataTemplateSelector)null,
					(s, e) => ((ItemsControl)s)?.OnItemTemplateSelectorChanged((DataTemplateSelector)e.OldValue, (DataTemplateSelector)e.NewValue)
				)
			);

		protected virtual void OnItemTemplateSelectorChanged(DataTemplateSelector oldItemTemplateSelector, DataTemplateSelector newItemTemplateSelector)
		{
			Refresh();
			UpdateItems(null);
		}

		#endregion

		#region ItemsSource DependencyProperty
		public object ItemsSource
		{
			get { return (object)this.GetValue(ItemsSourceProperty); }
			set { this.SetValue(ItemsSourceProperty, value); }
		}

		public static DependencyProperty ItemsSourceProperty { get; } =
			DependencyProperty.Register(
				"ItemsSource",
				typeof(object),
				typeof(ItemsControl),
				new FrameworkPropertyMetadata(
					null,
					FrameworkPropertyMetadataOptions.ValueDoesNotInheritDataContext,
					(s, e) => ((ItemsControl)s).OnItemsSourceChanged(e))
		);
		#endregion

		public ItemCollection Items => _items;

		protected virtual void OnItemsChanged(object e)
		{
		}

		/// <summary>
		/// The number of groups in the <see cref="ItemsSource"/>, zero if it is ungrouped.
		/// </summary>
		internal int NumberOfGroups => CollectionGroups?.Count ?? 0;

		internal int NumberOfDisplayGroups
		{
			get
			{
				if (!AreEmptyGroupsHidden)
				{
					return NumberOfGroups;
				}

				return CollectionGroups.Where(g => (g as ICollectionViewGroup).GroupItems.Count > 0).Count();
			}
		}

		/// <summary>
		/// The number of items in the source.
		/// </summary>
		internal int NumberOfItems
		{
			get
			{
				var items = GetItems();
				if (items is ICollection<object> list)
				{
					// ICollectionView optimization
					return list.Count;
				}
				return items?.Count() ?? 0;
			}
		}

		private protected int GetItemCount() => NumberOfItems;

		internal bool HasItems
		{
			get
			{
				var items = GetItems();
				if (items is ICollection<object> collection)
				{
					// ICollectionView optimization
					return collection.Count > 0;
				}

				return items?.Any() ?? false;
			}
		}

		//Return either the contents of ItemsSource or of Items. This method will be obsolete when Items' contents properly reflect ItemsSource
		internal IEnumerable GetItems()
		{
			var unwrappedSource = UnwrapItemsSource();

			if (unwrappedSource != null)
			{
				return unwrappedSource as IEnumerable;
			}
			if (Items?.Any() ?? false)
			{
				return Items;
			}
			return Enumerable.Empty<object>();
		}

		#region ItemContainerStyle DependencyProperty
		public Style ItemContainerStyle
		{
			get { return (Style)GetValue(ItemContainerStyleProperty); }
			set { SetValue(ItemContainerStyleProperty, value); }
		}

		public static DependencyProperty ItemContainerStyleProperty { get; } =
					DependencyProperty.Register("ItemContainerStyle", typeof(Style), typeof(ItemsControl), new FrameworkPropertyMetadata(
						default(Style),
						FrameworkPropertyMetadataOptions.ValueDoesNotInheritDataContext,
						(o, e) => ((ItemsControl)o).OnItemContainerStyleChanged((Style)e.OldValue, (Style)e.NewValue))
					);

		protected virtual void OnItemContainerStyleChanged(Style oldItemContainerStyle, Style newItemContainerStyle)
		{
			Refresh();
			ApplyItemContainerStyleToMaterializedContainers();
		}
		#endregion

		#region ItemContainerTransitions DependencyProperty
		public global::Microsoft.UI.Xaml.Media.Animation.TransitionCollection ItemContainerTransitions
		{
			get => (global::Microsoft.UI.Xaml.Media.Animation.TransitionCollection)GetValue(ItemContainerTransitionsProperty);
			set => SetValue(ItemContainerTransitionsProperty, value);
		}

		public static DependencyProperty ItemContainerTransitionsProperty { get; } =
			DependencyProperty.Register(
				nameof(ItemContainerTransitions),
				typeof(global::Microsoft.UI.Xaml.Media.Animation.TransitionCollection),
				typeof(ItemsControl),
				new FrameworkPropertyMetadata(
					default(global::Microsoft.UI.Xaml.Media.Animation.TransitionCollection),
					propertyChangedCallback: (o, e) => ((o as ItemsControl)?.ItemsPanelRoot as ModernCollectionBasePanel)?.EnsureChildrenLayoutTransitionStorage()));
		#endregion

		#region ItemContainerStyleSelector DependencyProperty
		public StyleSelector ItemContainerStyleSelector
		{
			get { return (StyleSelector)GetValue(ItemContainerStyleSelectorProperty); }
			set { SetValue(ItemContainerStyleSelectorProperty, value); }
		}

		public static DependencyProperty ItemContainerStyleSelectorProperty { get; } =
			DependencyProperty.Register("ItemContainerStyleSelector", typeof(StyleSelector), typeof(ItemsControl), new FrameworkPropertyMetadata(
				default(StyleSelector),
				(o, e) => ((ItemsControl)o).OnItemContainerStyleSelectorChanged((StyleSelector)e.OldValue, (StyleSelector)e.NewValue))
			);

		protected virtual void OnItemContainerStyleSelectorChanged(StyleSelector oldItemContainerStyleSelector, StyleSelector newItemContainerStyleSelector)
		{
			Refresh();

			// Like WinUI, the selector is ignored when ItemContainerStyle is set, so the containers only need updating otherwise.
			if (ItemContainerStyle is null)
			{
				ApplyItemContainerStyleToMaterializedContainers();
			}
		}

		#endregion

		public IObservableVector<GroupStyle> GroupStyle { get; } = new ObservableVector<GroupStyle>();

		#region GroupStyleSelector DependencyProperty
		public GroupStyleSelector GroupStyleSelector
		{
			get => (GroupStyleSelector)GetValue(GroupStyleSelectorProperty);
			set => SetValue(GroupStyleSelectorProperty, value);
		}

		public static DependencyProperty GroupStyleSelectorProperty { get; } =
			DependencyProperty.Register(
				nameof(GroupStyleSelector),
				typeof(GroupStyleSelector),
				typeof(ItemsControl),
				new FrameworkPropertyMetadata(
					default(GroupStyleSelector),
					(s, e) => ((ItemsControl)s).OnGroupStyleSelectorChanged((GroupStyleSelector)e.OldValue, (GroupStyleSelector)e.NewValue)));

		protected virtual void OnGroupStyleSelectorChanged(GroupStyleSelector oldGroupStyleSelector, GroupStyleSelector newGroupStyleSelector)
		{
			Refresh();
			UpdateItems(null);
		}
		#endregion

		#region IsGrouping DependencyProperty
		public bool IsGrouping
		{
			get { return (bool)GetValue(IsGroupingProperty); }
			private set { SetValue(IsGroupingProperty, value); }
		}

		public static DependencyProperty IsGroupingProperty { get; } =
			DependencyProperty.Register("IsGrouping", typeof(bool), typeof(ItemsControl), new FrameworkPropertyMetadata(BoolBoxes.False));
		#endregion

		#region Internal Attached Properties

		internal static DependencyProperty IndexForItemContainerProperty { get; } =
			DependencyProperty.RegisterAttached(
				"IndexForItemContainer",
				typeof(int),
				typeof(ItemsControl),
				new FrameworkPropertyMetadata(IntBoxes.NegativeOne)
			);

		internal static DependencyProperty ItemsControlForItemContainerProperty { get; } =
			DependencyProperty.RegisterAttached(
				"ItemsControlForItemContainer",
				typeof(WeakReference<ItemsControl>),
				typeof(ItemsControl),
				new FrameworkPropertyMetadata(DependencyProperty.UnsetValue)
			);

		internal static DependencyProperty ItemHasManualBindingExpressionProperty { get; } =
			DependencyProperty.RegisterAttached(
				"ItemHasManualBindingExpression",
				typeof(bool),
				typeof(ItemsControl),
				new FrameworkPropertyMetadata(BoolBoxes.False)
			);

		#endregion

		internal bool AreEmptyGroupsHidden => CollectionGroups != null && (GetGroupStyle()?.HidesIfEmpty ?? false);

		private IObservableVector<object> CollectionGroups => (GetItems() as ICollectionView)?.CollectionGroups;


		internal GroupStyle GetGroupStyle() => ((global::DirectUI.IGeneratorHost)this).GetGroupStyle(null, 0);

		/// <summary>
		/// Get the index for the next item after <paramref name="currentItem"/>.
		/// </summary>
		internal Uno.UI.IndexPath? GetNextItemIndex(Uno.UI.IndexPath? currentItem, int direction)
		{
			if (!HasItems)
			{
				return null;
			}

			if (currentItem == null)
			{
				// Null is treated as 'just before the first item.'
				if (direction == 1)
				{
					var firstNonEmptySection = IsGrouping ? GetNextNonEmptySection(-1, 1).Value : 0;
					return Uno.UI.IndexPath.FromRowSection(0, firstNonEmptySection);
				}
				else
				{
					return null;
				}
			}
			if (direction == 1)
			{
				return GetIncrementedItemIndex(currentItem.Value);
			}

			if (direction == -1)
			{
				return GetDecrementedItemIndex(currentItem.Value);
			}
			throw new ArgumentOutOfRangeException(nameof(direction));
		}

		private Uno.UI.IndexPath? GetIncrementedItemIndex(Uno.UI.IndexPath currentItem)
		{
			if (!IsGrouping)
			{
				if (currentItem.Section > 0)
				{
					throw new InvalidOperationException("Received an index with non-zero group, but source is not grouped.");
				}

				if (currentItem.Row == NumberOfItems - 1)
				{
					return null;
				}
				return Uno.UI.IndexPath.FromRowSection(currentItem.Row + 1, 0);
			}

			if (currentItem.Row == GetDisplayGroupCount(currentItem.Section) - 1)
			{
				var nextSection = GetNextNonEmptySection(currentItem.Section, 1);
				if (!nextSection.HasValue)
				{
					//No more non-empty sections
					return null;
				}
				return Uno.UI.IndexPath.FromRowSection(0, nextSection.Value);
			}
			return Uno.UI.IndexPath.FromRowSection(currentItem.Row + 1, currentItem.Section);
		}

		private Uno.UI.IndexPath? GetDecrementedItemIndex(Uno.UI.IndexPath currentItem)
		{
			if (!IsGrouping)
			{
				if (currentItem.Section > 0)
				{
					throw new InvalidOperationException("Received an index with non-zero group, but source is not grouped.");
				}
				if (currentItem.Row == 0)
				{
					return null;
				}
				return Uno.UI.IndexPath.FromRowSection(currentItem.Row - 1, 0);
			}
			if (currentItem.Row == 0)
			{
				var nextSection = GetNextNonEmptySection(currentItem.Section, -1);
				if (!nextSection.HasValue)
				{
					//No previous non-empty sections
					return null;
				}
				return Uno.UI.IndexPath.FromRowSection(GetDisplayGroupCount(nextSection.Value) - 1, nextSection.Value);
			}
			return Uno.UI.IndexPath.FromRowSection(currentItem.Row - 1, currentItem.Section);
		}

		/// <summary>
		/// Gets a flattened item index. Unlike <see cref="GetDisplayIndexFromIndexPath(IndexPath)"/>, this can not be overridden to adjust for
		/// supplementary elements (eg headers) on derived controls. This represents the (flattened) index in the data source as opposed
		/// to the 'display' index.
		///
		/// Note that the <see cref="IndexPath"/> is still the 'display' value in that it doesn't 'know about' empty groups if HidesIfEmpty is set to true.
		/// </summary>
		internal int GetIndexFromIndexPath(Uno.UI.IndexPath indexPath)
		{
			if (indexPath.Section == 0)
			{
				return indexPath.Row;
			}

			var itemsInPrecedingSections = 0;
			for (int i = 0; i < indexPath.Section; i++)
			{
				itemsInPrecedingSections += GetDisplayGroupCount(i);
			}
			return itemsInPrecedingSections + indexPath.Row;
		}

		/// <summary>
		/// Convert flat item index to (group, index in group)
		/// </summary>
		internal Uno.UI.IndexPath? GetIndexPathFromIndex(int index)
		{
			if (!IsGrouping)
			{
				return Uno.UI.IndexPath.FromRowSection(index, 0);
			}

			int row = index;
			for (int i = 0; i < NumberOfDisplayGroups; i++)
			{
				var groupCount = GetDisplayGroupCount(i);
				if (row < groupCount)
				{
					return Uno.UI.IndexPath.FromRowSection(row, i);
				}
				else
				{
					row -= groupCount;
				}
			}

			return null;
		}

		private int? GetNextNonEmptySection(int startingSection, int direction)
		{
			var i = startingSection;
			i += direction;
			while (i >= 0 && i < NumberOfDisplayGroups)
			{
				if (GetDisplayGroupCount(i) > 0)
				{
					return i;
				}
				i += direction;
			}
			return null;
		}

		/// <summary>
		/// Get the last item in the source, or null if the source is empty.
		/// </summary>
		internal Uno.UI.IndexPath? GetLastItem()
		{
			if (!IsGrouping)
			{
				var itemCount = NumberOfItems;
				if (itemCount <= 0)
				{
					return null;
				}

				return Uno.UI.IndexPath.FromRowSection(itemCount - 1, 0);
			}

			for (int i = NumberOfDisplayGroups - 1; i >= 0; i--)
			{
				var count = GetDisplayGroupCount(i);
				if (count > 0)
				{
					return Uno.UI.IndexPath.FromRowSection(count - 1, i);
				}
			}

			// No non-empty groups
			return null;
		}

		/// <summary>
		/// Return the index of a group in the unfiltered source, adjusted for empty groups hidden from the view by GroupStyle.HidesIfEmpty=true
		/// </summary>
		internal int AdjustGroupIndexForHidesIfEmpty(int index)
		{
			var adjustedIndex = index;

			if (AreEmptyGroupsHidden)
			{
				for (int i = 0; i < index; i++)
				{
					if (GetGroupCount(i) == 0)
					{
						adjustedIndex--;
					}
				}
			}

			return adjustedIndex;
		}

		/// <summary>
		/// Return the number of items to show on the last line of a group, if there are multiple items per line.
		/// </summary>
		internal int GetItemsOnLastLine(int section, int itemsPerLine)
		{
			int remainder = GetDisplayGroupCount(section) % itemsPerLine;
			return remainder == 0 ? itemsPerLine : remainder;
		}

		private DataTemplate m_displayMemberTemplate;

		partial void OnDisplayMemberPathChangedPartial(string oldDisplayMemberPath, string newDisplayMemberPath)
		{
			m_displayMemberTemplate = null;

			if (string.IsNullOrEmpty(oldDisplayMemberPath) && string.IsNullOrEmpty(newDisplayMemberPath))
			{
				return; // nothing
			}

			Refresh();
		}

		protected virtual void OnItemsSourceChanged(DependencyPropertyChangedEventArgs e)
		{
			if (this.Log().IsEnabled(LogLevel.Debug))
			{
				this.Log().LogDebug($"Calling OnItemsSourceChanged(), Old source={e.OldValue}, new source={e.NewValue}, NoOfItems={NumberOfItems}");
			}

			// MUX Reference ItemsControl_Partial.cpp, OnItemsSourceChanged: ClearContainers refreshes the panel
			// before the new source arrives, so the reset that follows no longer finds the old focused container.
			var customItemsHost = CustomItemsHost;
			var focusState = customItemsHost is not null && HasFocus()
				? (Uno.UI.Xaml.Core.VisualTree.GetFocusManagerForElement(this)?.FocusedElement as UIElement)?.FocusState
				: null;
			customItemsHost?.Refresh();

			TrySnapshotNonObservableSource(e.NewValue);

			IsGrouping = (e.NewValue as ICollectionView)?.CollectionGroups != null;
			Items.SetItemsSource(UnwrapItemsSource() as IEnumerable);
			ObserveCollectionChanged();
			TryObserveCollectionViewSource(e.NewValue);

			// The panel observes the collection groups of the source it was registered with.
			customItemsHost?.RegisterItemsHost(this);

			// TODO Uno: WinUI's Control::LeaveImpl moves focus off the recycled container as the refresh removes it.
			// Uno's equivalent is the unload focus handling (#26250), so focus is restored here instead.
			if (focusState is { } previousFocusState)
			{
				OnFocusedContainerRefreshed(previousFocusState);
			}
		}

		private protected virtual void OnFocusedContainerRefreshed(FocusState focusState) { }

		[UnconditionalSuppressMessage("Trimming", "IL2072", Justification = "Types manipulated here have been marked earlier")]
		private void TrySnapshotNonObservableSource(object source)
		{
			// For normal enumerables, that are not notifying (INCC) or observable (ObsCollection),
			// any further change on the original source should not affect the rendering.
			// Therefore, we want to use a shallow copy here instead of the original source
			// to avoid changes being synchronized onto the materialized items on subsequent measure calls.
			if (_cachedItemsSource?.Source != source &&
				source is IEnumerable enumerable &&
				!(source is CollectionViewSource or ObservableVectorWrapper or INotifyCollectionChanged or IObservableVector) &&
				!source.GetType().IsGenericDescentOf(typeof(IObservableVector<>)))
			{
				_cachedItemsSource = (source, enumerable.Cast<object>().ToList());
			}
			else
			{
				_cachedItemsSource = null;
			}
		}

		private void TryObserveCollectionViewSource(object newValue)
		{
			if (newValue is CollectionViewSource cvs)
			{
				_cvsViewChanged.Disposable = null;
				_cvsViewChanged.Disposable = cvs.RegisterDisposablePropertyChangedCallback(
					CollectionViewSource.ViewProperty,
					// WinUI's binding hands the new View to ItemsSource, which runs the whole ItemsSource change,
					// including the Selector's sync with the current item.
					(s, e) => OnItemsSourceChanged(new DependencyPropertyChangedEventArgs
					{
						PropertyInternal = ItemsSourceProperty,
						OldValueInternal = cvs,
						NewValueInternal = cvs,
					})
				);
			}
		}

		internal int GetGroupCount(int groupIndex) => IsGrouping ? GetGroupAt(groupIndex).GroupItems.Count : 0;

		/// <summary>
		/// The number of items in a group of the source. Unlike <see cref="GetGroupCount"/>, this doesn't need the groups
		/// to be displayed: the items panel resets <see cref="IsGrouping"/> for a grouped source without a GroupStyle.
		/// </summary>
		internal int GetSourceGroupCount(int groupIndex)
			=> CollectionGroups is { } groups && (uint)groupIndex < (uint)groups.Count && groups[groupIndex] is ICollectionViewGroup group
				? group.GroupItems.Count
				: 0;

		/// <summary>
		/// The flat index of an item reported by the collection of a group of the source.
		/// </summary>
		internal int GetFlatIndexFromSection(int indexInSection, int section)
		{
			if (IsGrouping)
			{
				return GetIndexFromIndexPath(Uno.UI.IndexPath.FromRowSection(indexInSection, section));
			}

			var flatIndex = indexInSection;
			for (var i = 0; i < section; i++)
			{
				flatIndex += GetSourceGroupCount(i);
			}

			return flatIndex;
		}

		internal int GetDisplayGroupCount(int displaySection) => IsGrouping ? GetGroupAtDisplaySection(displaySection).GroupItems.Count : 0;

		internal object UnwrapItemsSource() =>
			// Use the snapshotted source for non-notifying/observable collection
			_cachedItemsSource?.Snapshot ??
			// Supports the common usage (prescribed in the official doc) of ItemsSource="{Binding Source = {StaticResource SomeCollectionViewSource}}"
			// Note: this is not correct, in that it's not actually possible on UWP to set ItemsControl.ItemsSource to a CollectionViewSource.
			// What actually happens on UWP in the above case is that the *BindingExpression* 'unwraps' the CollectionViewSource and passes the
			// CollectionViewSource.View to whatever is being bound to (ie the ItemsSource). This should be fixed at some point because it
			// has observable consequences in some usages.
			(ItemsSource as CollectionViewSource)?.View ??
			ItemsSource;

		internal void ObserveCollectionChanged()
		{
			var unwrappedSource = UnwrapItemsSource();

			if (unwrappedSource is null)
			{
				_notifyCollectionChanged.Disposable = null;
			}
			//Subscribe to changes on grouped source that is an observable collection
			else if (unwrappedSource is CollectionView collectionView && collectionView.CollectionGroups != null && collectionView.InnerCollection is INotifyCollectionChanged observableGroupedSource)
			{
				ObserveCollectionChanged(observableGroupedSource);
			}
			//Subscribe to changes on ICollectionView that is grouped
			else if (unwrappedSource is ICollectionView iCollectionView && iCollectionView.CollectionGroups != null)
			{
				ObserveCollectionChanged(iCollectionView);
			}
			else
			{
				_notifyCollectionChanged.Disposable = null;
			}

			_notifyCollectionGroupsChanged.Disposable = null;

			//Subscribe to group changes if they are observable collections
			if (unwrappedSource is ICollectionView collectionViewGrouped && collectionViewGrouped.CollectionGroups != null)
			{
				ObserveCollectionChangedGrouped(collectionViewGrouped);
			}
		}

		private void ObserveCollectionChanged(INotifyCollectionChanged observableGroupedSource)
		{
			var thatRef = (this as IWeakReferenceProvider)?.WeakReference;

			// This is a workaround for a bug with EventRegistrationTokenTable on Xamarin, where subscribing/unsubscribing to a class method directly won't
			// remove the handler.
			void handler(object s, NotifyCollectionChangedEventArgs e)
			{
				// Wrap the registered delegate to avoid creating a strong
				// reference to this ItemsControl. The ItemsControl is holding
				// a reference to the items source, so it won`t be collected
				// unless unset. Note that this block is not extracted to a separate
				// helper to avoid the cost of creating additional delegates.
				if (thatRef.Target is ItemsControl that)
				{
					that.OnItemsSourceGroupsChanged(s, e);
				}
				else
				{
					observableGroupedSource.CollectionChanged -= handler;
				}
			}

			_notifyCollectionChanged.Disposable = Disposable.Create(() =>
				observableGroupedSource.CollectionChanged -= handler
			);
			observableGroupedSource.CollectionChanged += handler;
		}

		private void ObserveCollectionChanged(ICollectionView iCollectionView)
		{
			var thatRef = (this as IWeakReferenceProvider)?.WeakReference;

			// This is a workaround for a bug with EventRegistrationTokenTable on Xamarin, where subscribing/unsubscribing to a class method directly won't
			// remove the handler.
			void handler(IObservableVector<object> s, IVectorChangedEventArgs e)
			{
				// Wrap the registered delegate to avoid creating a strong
				// reference to this ItemsControl.The ItemsControl is holding
				// a reference to the items source, so it won`t be collected
				// unless unset.Note that this block is not extracted to a separate
				// helper to avoid the cost of creating additional delegates.
				if (thatRef.Target is ItemsControl that)
				{
					that.OnItemsSourceGroupsVectorChanged(s, e);
				}
				else
				{
					iCollectionView.CollectionGroups.VectorChanged -= handler;
				}
			}

			_notifyCollectionChanged.Disposable = Disposable.Create(() =>
				iCollectionView.CollectionGroups.VectorChanged -= handler
			);
			iCollectionView.CollectionGroups.VectorChanged += handler;
		}

		private void ObserveCollectionChangedGrouped(ICollectionView collectionViewGrouped)
		{
			var thatRef = (this as IWeakReferenceProvider)?.WeakReference;

			var disposables = new CompositeDisposable();
			int i = -1;
			foreach (ICollectionViewGroup group in collectionViewGrouped.CollectionGroups)
			{
				//Hidden empty groups shouldn't be counted because they won't appear to UICollectionView
				if (!AreEmptyGroupsHidden || group.GroupItems.Count > 0)
				{
					i++;
				}
				var insideLoop = i;

				// TODO: At present we listen to changes on ICollectionViewGroup.Group, which supports 'observable of observable groups'
				// using CollectionViewSource. The correct way to do this would be for CollectionViewGroup.GroupItems to instead implement
				// INotifyCollectionChanged.
				INotifyCollectionChanged observableGroup = group.GroupItems as INotifyCollectionChanged ?? group.Group as INotifyCollectionChanged;
				// Prefer INotifyCollectionChanged for, eg, batched item changes
				if (observableGroup != null)
				{
					void onCollectionChanged(object o, NotifyCollectionChangedEventArgs e)
					{
						// Wrap the registered delegate to avoid creating a strong
						// reference to this ItemsControl.The ItemsControl is holding
						// a reference to the items source, so it won`t be collected
						// unless unset.Note that this block is not extracted to a separate
						// helper to avoid the cost of creating additional delegates.
						if (thatRef.Target is ItemsControl that)
						{
							that.OnItemsSourceSingleCollectionChanged(o, e, insideLoop);
						}
						else
						{
							observableGroup.CollectionChanged -= onCollectionChanged;
						}
					}

					Disposable.Create(() => observableGroup.CollectionChanged -= onCollectionChanged)
						.DisposeWith(disposables);
					observableGroup.CollectionChanged += onCollectionChanged;
				}
				else
				{
					void onVectorChanged(IObservableVector<object> o, IVectorChangedEventArgs e)
					{
						// Wrap the registered delegate to avoid creating a strong
						// reference to this ItemsControl.The ItemsControl is holding
						// a reference to the items source, so it won`t be collected
						// unless unset.
						if (thatRef.Target is ItemsControl that)
						{
							that.OnItemsSourceSingleCollectionChanged(o, e.ToNotifyCollectionChangedEventArgs(), insideLoop);
						}
						else
						{
							group.GroupItems.VectorChanged -= onVectorChanged;
						}
					}

					Disposable.Create(() =>
						group.GroupItems.VectorChanged -= onVectorChanged
					)
						.DisposeWith(disposables);
					group.GroupItems.VectorChanged += onVectorChanged;
				}

				if (group is global::System.ComponentModel.INotifyPropertyChanged bindableGroup)
				{
					Disposable.Create(() =>
						bindableGroup.PropertyChanged -= onPropertyChanged
					)
						.DisposeWith(disposables);
					bindableGroup.PropertyChanged += onPropertyChanged;
					OnGroupPropertyChanged(group, insideLoop);

					void onPropertyChanged(object sender, global::System.ComponentModel.PropertyChangedEventArgs e)
					{
						if (e.PropertyName == "Group")
						{
							// Wrap the registered delegate to avoid creating a strong
							// reference to this ItemsControl.
							if (thatRef.Target is ItemsControl that)
							{
								that.OnGroupPropertyChanged(group, insideLoop);
							}
						}
					}
				}
			}
			_notifyCollectionGroupsChanged.Disposable = disposables;

			UpdateGroupCounts();
		}

		private void UpdateGroupCounts()
		{
			if (CollectionGroups is { } groups)
			{
				if (_groupCounts?.Length != groups.Count)
				{
					_groupCounts = new int[groups.Count];
				}

				for (int i = 0; i < groups.Count; i++)
				{
					_groupCounts[i] = (groups[i] as ICollectionViewGroup)?.GroupItems.Count ?? 0;
				}
			}
			else
			{
				_groupCounts = null;
			}
		}

		/// <summary>
		/// During an update, this will represent the group state immediately prior to the update.
		/// </summary>
		internal int? GetCachedGroupCount(int groupIndex)
			=> _groupCounts is { } counts && (uint)groupIndex < (uint)counts.Length ? counts[groupIndex] : null;

		private void OnItemsSourceCollectionChanged(object sender, NotifyCollectionChangedEventArgs args)
			=> OnItemsSourceSingleCollectionChanged(sender, args, section: 0);

		private void OnItemsSourceGroupsVectorChanged(object sender, IVectorChangedEventArgs args)
			=> OnItemsSourceGroupsChanged(sender, args.ToNotifyCollectionChangedEventArgs());

		/// <summary>
		/// Called when a collection change occurs within a single group, or within the entire source if it is ungrouped.
		/// </summary>
		internal virtual void OnItemsSourceSingleCollectionChanged(object sender, NotifyCollectionChangedEventArgs args, int section)
		{
			if (this.Log().IsEnabled(LogLevel.Debug))
			{
				this.Log().LogDebug($"Called {nameof(OnItemsSourceSingleCollectionChanged)}(), Action={args.Action}, NoOfItems={NumberOfItems}");
			}

			if (CustomItemsHost is { } customItemsHost)
			{
				NotifyCustomItemsHost(customItemsHost, args, section);
			}
			else
			{
				_changedGroupSource = sender;
				try
				{
					UpdateItems(args);
				}
				finally
				{
					_changedGroupSource = null;
				}
			}

			(CachedAutomationPeer as ItemsControlAutomationPeer)?.OnItemsChanged(args);

			UpdateGroupCounts();
		}

		/// <summary>
		/// Called when a change is made to an observable collection of groups.
		/// </summary>
		internal virtual void OnItemsSourceGroupsChanged(object sender, NotifyCollectionChangedEventArgs args)
		{
			if (this.Log().IsEnabled(LogLevel.Debug))
			{
				this.Log().LogDebug($"Called {nameof(OnItemsSourceGroupsChanged)}(), Action={args.Action}, NoOfItems={NumberOfItems}, NoOfGroups={NumberOfGroups}");
			}

			// A custom items host observes the collection groups itself.
			if (CustomItemsHost is null)
			{
				UpdateItems(args);
			}

			(CachedAutomationPeer as ItemsControlAutomationPeer)?.OnItemsChanged(args);

			// The groups are observed by index, so their subscriptions have to follow the new set of groups.
			ObserveCollectionChanged();
		}

		internal virtual void OnGroupPropertyChanged(ICollectionViewGroup group, int groupIndex)
		{

		}

		protected override void OnApplyTemplate()
		{
			base.OnApplyTemplate();

			ScrollViewer = this.GetTemplateChild("ScrollViewer") as ScrollViewer;

			_isTemplateApplied = true;

			// Uno-specific: ensure subscription is active when template is applied
			if (TemplateManager.IsDataTemplateDynamicUpdateEnabled)
			{
				void OnCurrentItemTemplateUpdated()
				{
					// Recreate item containers and refresh items
					Refresh();
					UpdateItems(null);
				}

				Uno.UI.TemplateUpdateSubscription.Attach(this, ItemTemplate, OnCurrentItemTemplateUpdated);
			}
		}

		private protected override void OnUnloaded()
		{
			base.OnUnloaded();
		}

		private void UpdateItemsPanelRoot()
		{
			// ItemsPanel materialization requires ItemsPresenter as templated-parent,
			// and this cannot be re-injected late.
			if (ItemsPresenter is null)
			{
				return;
			}

			// Remove items from the previous ItemsPanelRoot to ensure they can be safely added to the new one
			if (CustomItemsHost is { } previousCustomItemsHost)
			{
				previousCustomItemsHost.DisconnectItemsHost();
			}
			else if (OwningGroupItem is { ItemsOwner: { } groupOwner } owningGroupItem)
			{
				groupOwner.ReleaseGroupContainers(owningGroupItem);
			}
			else if (ShouldItemsControlManageChildren)
			{
				ReleaseGroupItems();
				ItemsPanelRoot?.Children.Clear();
			}

			if (InternalItemsPanelRoot != null)
			{
				CleanUpInternalItemsPanel(InternalItemsPanelRoot);
			}

			var itemsPanel =
				(ItemsPanel as IFrameworkTemplateInternal)?.LoadContent(ItemsPresenter) as _ViewGroup ??
				CreateDefaultItemsPanel(ItemsPresenter);
			InternalItemsPanelRoot = ResolveInternalItemsPanel(itemsPanel);
			ItemsPanelRoot = itemsPanel as Panel;

			ItemsPanelRoot?.SetItemsOwner(this);
			ItemsPresenter.SetItemsPanel(InternalItemsPanelRoot);

			if (CustomItemsHost is not null)
			{
				OnItemsHostAvailable();
			}

			OnItemsPanelRootPrepared();

			UpdateItems(null);
		}

		private protected virtual void OnItemsPanelRootPrepared()
		{
		}

		private _ViewGroup CreateDefaultItemsPanel(DependencyObject templatedParent)
		{
			var panel = new StackPanel();
			panel.SetTemplatedParent(templatedParent);

			return panel;
		}

		/// <summary>
		/// Resolve the View to use as <see cref="InternalItemsPanelRoot"/>. Inheriting classes should
		/// override this method if the 'real' displaying panel is different from the panel nominated by ItemsPanelTemplate.
		/// </summary>
		protected virtual _ViewGroup ResolveInternalItemsPanel(_ViewGroup itemsPanel)
		{
			return itemsPanel;
		}

		private protected virtual void UpdateItems(NotifyCollectionChangedEventArgs args)
		{
			if (CustomItemsHost is { } customItemsHost)
			{
				NotifyCustomItemsHost(customItemsHost, args, section: 0);
				return;
			}

			if (ItemsPanelRoot == null
				|| !ShouldItemsControlManageChildren
				)
			{
				return;
			}

			if (OwningGroupItem is { ItemsOwner: { } groupOwner } owningGroupItem)
			{
				// The owner follows the changes of each group, so only a new or reset panel is filled from here.
				if (args is null or { Action: NotifyCollectionChangedAction.Reset })
				{
					groupOwner.UpdateGroupContainers(owningGroupItem, this);
				}

				return;
			}

			if (UsesGroupItems)
			{
				UpdateGroupItems(args);
				RequestLayoutPartial();
				return;
			}

			if (HasGroupItems)
			{
				ReleaseGroupItems();
				args = null;
			}

			object LocalCreateContainer(int index)
			{
				var container = GetContainerForIndex(index);
				PrepareContainerForIndex(container, index);
				return container;
			}

			void LocalCleanupContainer(object container)
			{
				if (container is DependencyObject doContainer)
				{
					CleanUpContainer(doContainer);
					doContainer.ClearValue(IndexForItemContainerProperty);
				}
			}

			void ReassignIndexes(int startingIndex)
			{
				var children = ItemsPanelRoot.Children;
				var count = children.Count;
				for (var i = startingIndex; i < count; i++)
				{
					var container = children[i];
					container.SetValue(IndexForItemContainerProperty, Boxer.Box(i));
				}
			}

			if (args != null)
			{
				if (args.Action == NotifyCollectionChangedAction.Reset)
				{
					for (int i = 0; i < ItemsPanelRoot.Children.Count; i++)
					{
						CleanUpContainer(ItemsPanelRoot.Children[i]);
					}

					ItemsPanelRoot.Children.Clear();

					// Fall-through and materialize the call collection.
				}
				else if (args.Action == NotifyCollectionChangedAction.Remove
					&& args.OldItems.Count == 1)
				{
					var index = args.OldStartingIndex;
					var container = ItemsPanelRoot.Children[index];

					ItemsPanelRoot.Children.RemoveAt(index);

					LocalCleanupContainer(container);
					ReassignIndexes(index);
					RequestLayoutPartial();
					return;
				}
				else if (args.Action == NotifyCollectionChangedAction.Add
					&& args.NewItems.Count == 1)
				{
					var index = args.NewStartingIndex;
					ItemsPanelRoot.Children.Insert(index, (UIElement)LocalCreateContainer(index));
					ReassignIndexes(index + 1);
					RequestLayoutPartial();
					return;
				}
				else if (args.Action == NotifyCollectionChangedAction.Replace
					&& args.NewItems.Count == 1)
				{
					var index = args.NewStartingIndex;
					var container = ItemsPanelRoot.Children[index];

					// Like WinUI, an item that's its own container and already shown at another index throws, before anything is
					// cleaned up or prepared for its new index.
					if (args.NewItems[0] is UIElement newElement
						&& !ReferenceEquals(newElement, container)
						&& IsItemItsOwnContainer(newElement)
						&& ItemsPanelRoot.Children.IndexOf(newElement) >= 0)
					{
						throw new InvalidOperationException("Element is already the child of another element.");
					}

					LocalCleanupContainer(container);

					ItemsPanelRoot.Children[index] = (UIElement)LocalCreateContainer(index);
					RequestLayoutPartial();
					return;
				}
			}

			// Generic implementation when fast paths cannot be used (e.g. when the ItemsSource is assigned)

			var containers =
				(GetItems() ?? Enumerable.Empty<object>())
					.Cast<object>()
					.Select((_, index) => LocalCreateContainer(index));

			var results = ItemsPanelRoot.Children.UpdateWithResults(containers.OfType<UIElement>(), comparer: new ViewComparer());

			foreach (var removed in results.Removed)
			{
				LocalCleanupContainer(removed);
			}

			RequestLayoutPartial();
		}

		protected virtual void ClearContainerForItemOverride(DependencyObject element, object item)
		{
			if (element is UIElement containerAsUIE)
			{
				// For perf, only clear the style if we didn't generate the container.
				// Since we own the container if we generated it, we can get away with this.
				if (!containerAsUIE.IsGeneratedContainer)
				{
					if (element is FrameworkElement containerAsFE)
					{
						if (containerAsFE.IsStyleSetFromItemsControl)
						{
							containerAsFE.ClearValue(FrameworkElement.StyleProperty);
							containerAsFE.IsStyleSetFromItemsControl = false;
						}
					}
				}
			}
		}

		internal virtual void ContainerClearedForItem(object item, SelectorItem itemContainer) { }

		/// <summary>
		/// Unset content of container. This should be called when the container is no longer going to be used.
		/// </summary>
		internal void CleanUpContainer(global::Microsoft.UI.Xaml.DependencyObject element)
		{
			// Determine the item characteristics manually, as the item
			// does not exist anymore in the Items or ItemsSource.
			var item = element switch
			{
				ContentPresenter cp => cp.Content,
				ContentControl cc => cc.Content,
				_ => element,
			};

			CleanUpContainer(element, item);
		}

		// The item is not always the content: a container from the item template root has its own.
		internal void CleanUpContainer(global::Microsoft.UI.Xaml.DependencyObject element, object item)
		{
			var isOwnContainer = element switch
			{
				ContentPresenter cp => cp.IsOwnContainer,
				ContentControl cc => cc.IsOwnContainer,
				_ => false,
			};

			ClearContainerForItemOverride(element, item);
			ContainerClearedForItem(item, element as SelectorItem);

			UIElement.PrepareForRecycle(element);

			if (element is ContentPresenter presenter
				&& (
				presenter.ContentTemplate == ItemTemplate
				|| presenter.ContentTemplateSelector == ItemTemplateSelector
				)
			)
			{
				if (!isOwnContainer)
				{
					// Clear the Content property first, in order to avoid creating a text placeholder when
					// the ContentTemplate is removed.
					presenter.ClearValue(ContentPresenter.ContentProperty);

					presenter.ClearValue(ContentPresenter.ContentTemplateProperty);
					presenter.ClearValue(ContentPresenter.ContentTemplateSelectorProperty);
				}
			}
			else if (element is ContentControl contentControl)
			{
				if (!isOwnContainer)
				{
					// MUX Reference ItemsControl_Partial.cpp, ClearContainerForItemOverride: a recycled container keeps its
					// template, and with it its content, unless the item is a FrameworkElement that has to leave it.
					// The clear is deferred (ListViewBase.ClearContainerForItemOverride), as a prepare usually follows at once.
					var keepTemplate = CustomItemsHost is not null && item is not FrameworkElement;

					if (keepTemplate)
					{
						if (contentControl.ContentTemplateSelector is { } itemTemplateSelector && itemTemplateSelector == ItemTemplateSelector)
						{
							contentControl.ClearValue(ContentControl.ContentTemplateSelectorProperty);
						}

						return;
					}

					static void ClearPropertyWhenNoExpression(ContentControl target, DependencyProperty property)
					{
						// We must not clear the properties of the container if a binding expression
						// is defined. This is a use-case present for TreeView, which generally uses TreeViewItem
						// at the root of hierarchical templates.
						if (target.GetBindingExpression(property) is null || (bool)target.GetValue(ItemHasManualBindingExpressionProperty) == true)
						{
							target.ClearValue(property);
						}
					}

					// Make sure to clean up the template/selector first before cleaning up the ContentProperty.
					// This way, if the contentControl contains a ContentPresenter with a template/selector, changing
					// the content doesn't cause the selector to reevaluate (or the template to respond to changes).
					// When_TemplateSelector_And_List_Reloaded asserts against this.
					if (contentControl.ContentTemplate is { } ct && ct == ItemTemplate)
					{
						ClearPropertyWhenNoExpression(contentControl, ContentControl.ContentTemplateProperty);
					}
					else if (contentControl.ContentTemplateSelector is { } cts && cts == ItemTemplateSelector)
					{
						ClearPropertyWhenNoExpression(contentControl, ContentControl.ContentTemplateSelectorProperty);
					}

					if (!contentControl.IsContainerFromTemplateRoot)
					{
						// Clears value set in PrepareContainerForItemOverride
						ClearPropertyWhenNoExpression(contentControl, ContentControl.ContentProperty);
					}
				}

				// We are changing the DataContext last. Because if there is a binding set on any of the above properties, Content(Template(Selector)?)?,
				// changing the DC can cause the data-bound property to be unnecessarily re-evaluated with an inherited DC from the visual parent.
				// We also need to set value to null explicitly, because just unsetting would cause the DataContext to be inherited from the visual parent,
				// which then causes issues like #12845.
				contentControl.SetValue(DataContextProperty, null);
			}
		}

		private class ViewComparer : IEqualityComparer<_View>
		{
			public bool Equals(_View x, _View y)
			{
				return x.Equals(y);
			}

			public int GetHashCode(_View obj)
			{
				return obj.GetHashCode();
			}
		}

		/// <summary>
		/// Creates or identifies the element that is used to display the given item.
		/// </summary>
		/// <returns>The element that is used to display the given item.</returns>
		protected virtual DependencyObject GetContainerForItemOverride()
		{
			return InnerContentPresenterTemplate.LoadContentCached() as ContentPresenter;
		}

		/// <summary>
		/// Prepares the specified element to display the specified item.
		/// </summary>
		/// <param name="element">The element that's used to display the specified item.</param>
		/// <param name="item">The item to display.</param>
		protected virtual void PrepareContainerForItemOverride(DependencyObject element, object item)
		{
			var isOwnContainer = ReferenceEquals(element, item);

			// MUX Reference ItemsControl_Partial.cpp, PrepareContainerForItemOverride: the display member template expands to a
			// TextBlock bound to the path. ListViewBase sets the container's Content to the item itself (SetupContainerContentChangingAfterPrepare).
			var displayMemberTemplate = CustomItemsHost is not null && item is not UIElement && ItemTemplate is null && ItemTemplateSelector is null
				? GetDisplayMemberTemplate()
				: null;

			// A panel-hosted container is already live, so setting its ContentTemplate below applies its control template
			// right away. Give it the final style first, or it materializes the default template for nothing.
			if (CustomItemsHost is not null && ItemContainerStyle is not null)
			{
				ApplyItemContainerStyle(element, item);
			}

			void SetContent(UIElement container, DependencyProperty contentProperty)
			{
				var displayMemberPath = DisplayMemberPath;
				if (string.IsNullOrEmpty(displayMemberPath) || displayMemberTemplate is not null)
				{
					container.SetValue(contentProperty, item);
				}
				else
				{
					container.SetBindingInternal(contentProperty, new Binding
					{
						Path = displayMemberPath,
						Source = item
					});

					container.SetValue(ItemHasManualBindingExpressionProperty, true);
				}
			}

			//Prepare ContentPresenter
			if (element is ContentPresenter containerAsContentPresenter)
			{
				containerAsContentPresenter.IsOwnContainer = isOwnContainer;

				if (!isOwnContainer)
				{
					// WinUI sets Content -> ContentTemplate -> ContentTemplateSelector in PrepareContainerForItemOverrideImpl.
					// Defer template update until all three properties are set to avoid eagerly materializing and discarding
					// an ImplicitTextBlock placeholder in the selector-only case.
					try
					{
						containerAsContentPresenter.SuppressSetUpdateTemplate = true;
						SetContent(containerAsContentPresenter, ContentPresenter.ContentProperty);
						containerAsContentPresenter.ContentTemplate = ItemTemplate;
						containerAsContentPresenter.ContentTemplateSelector = ItemTemplateSelector;
					}
					finally
					{
						// If a setter throws, the exception leaves the container half-prepared anyway; the
						// template is refreshed by the next property change or prepare, so we don't update it here.
						containerAsContentPresenter.SuppressSetUpdateTemplate = false;
					}

					containerAsContentPresenter.SetUpdateTemplate();
				}
			}
			else if (element is ContentControl containerAsContentControl)
			{
				containerAsContentControl.IsOwnContainer = isOwnContainer;

				if (!isOwnContainer)
				{
					if (!containerAsContentControl.IsContainerFromTemplateRoot)
					{
						containerAsContentControl.ContentTemplate = displayMemberTemplate ?? ItemTemplate;
						containerAsContentControl.ContentTemplateSelector = ItemTemplateSelector;
					}

					TryRepairContentConnection(containerAsContentControl, item);

					if (item is UIElement && !containerAsContentControl.IsContainerFromTemplateRoot)
					{
						// As on WinUI, a UIElement item inherits the ItemsControl's DataContext rather than being its own.
						containerAsContentControl.ClearValue(DataContextProperty);
						containerAsContentControl.Content = item;
					}
					else
					{
						// Set the datacontext first, then the binding.
						// This avoids the inner content to go through a partial content being
						// the result of the fallback value of the binding set below.
						SetContent(containerAsContentControl, ContentControl.DataContextProperty);

						if (!containerAsContentControl.IsContainerFromTemplateRoot && containerAsContentControl.GetBindingExpression(ContentControl.ContentProperty) == null)
						{
							containerAsContentControl.SetBinding(ContentControl.ContentProperty, new Binding());
							containerAsContentControl.SetValue(ItemHasManualBindingExpressionProperty, true);
						}
					}
				}
			}

			ApplyItemContainerStyle(element, item);
		}

		private DataTemplate GetDisplayMemberTemplate()
		{
			if (string.IsNullOrEmpty(DisplayMemberPath))
			{
				return null;
			}

			return m_displayMemberTemplate ??= new DataTemplate(null, (_, _) =>
			{
				var textBlock = new TextBlock();
				textBlock.SetBinding(TextBlock.TextProperty, new Binding { Path = DisplayMemberPath });
				return textBlock;
			});
		}

		/// <summary>
		/// Ensure the container template updates correctly when recycling with the same item.
		/// </summary>
		/// <remarks>
		/// This addresses the very specific case where 1) the item is a view, 2) It's being rebound to a container that was most
		/// recently used to show that same view, but 3) the view is no longer connected to the container, perhaps because it was bound to
		/// a different container in the interim.
		///
		/// To force the item view to be reconnected, we set DataContext to null, so that when we set it to the item view immediately afterward,
		/// it does something instead of nothing.
		/// </remarks>
		private void TryRepairContentConnection(ContentControl container, object item)
		{
			if (item is _View itemView && container.DataContext == itemView && itemView.GetVisualTreeParent() == null)
			{
				container.DataContext = null;
			}
		}

		/// <summary>
		/// Determines whether the specified item is (or is eligible to be) its own container.
		/// </summary>
		/// <param name="item">The item to check.</param>
		/// <returns>true if the item is (or is eligible to be) its own container; otherwise, false.</returns>
		protected virtual bool IsItemItsOwnContainerOverride(object item)
		{
			return item is IFrameworkElement;
		}

		internal void PrepareContainerForIndex(DependencyObject container, int index)
		{
			_containerBeingPrepared = container;
			try
			{
				// This must be set before calling PrepareContainerForItemOverride
				container.SetValue(IndexForItemContainerProperty, Boxer.Box(index));

				var item = ItemFromIndex(index);
				PrepareContainerForItemOverride(container, item);
				ContainerPreparedForItem(item, container as SelectorItem, index);
			}
			finally
			{
				_containerBeingPrepared = null;
			}
		}

		internal virtual void ContainerPreparedForItem(object item, SelectorItem itemContainer, int itemIndex)
		{
#if __SKIA__
			if (AutomationPeer.AutomationPeerListener is not null)
			{
				CachedAutomationPeer?.InvalidatePeer();
			}
#endif
		}

		/// <summary>
		/// Create a new container for item at <paramref name="index"/> and returns it, unless the item is its own container, in which case
		/// returns the item itself, or the template root is a suitable container, in which case the template root is returned.
		/// </summary>
		/// <remarks>For virtualized controls, this method is only called if it's not possible to recycle an existing container.</remarks>
		internal DependencyObject GetContainerForIndex(int index)
		{
			var item = ItemFromIndex(index);

			if (IsItemItsOwnContainerOverride(item))
			{
				var container = item as DependencyObject;
				EnsureContainerItemsControlProperty(container);

				return container;
			}
			else
			{
				var template = DataTemplateHelper.ResolveTemplate(ItemTemplate, ItemTemplateSelector, item, null);
				return GetContainerForTemplate(template);
			}
		}

		/// <summary>
		/// Gets an appropriate container for a given template (either a new container, or the template's root if it is a container)
		/// </summary>
		/// <remarks>
		/// This is called directly by NativeListViewBase on Android rather than <see cref="GetContainerForIndex(int)"/>, since the recycling
		/// mechanism doesn't permit for the exact item index to be known when the container is created.
		/// </remarks>
		internal DependencyObject GetContainerForTemplate(DataTemplate template)
		{
			var container = GetRootOfItemTemplateAsContainer(template)
				?? GetContainerForItemOverride();

			EnsureContainerItemsControlProperty(container);

			return container;
		}

		private protected virtual DependencyObject GetRootOfItemTemplateAsContainer(DataTemplate template) => null;

		public object ItemFromContainer(DependencyObject container)
		{
			if (ItemContainerMapping is { } mapping)
			{
				return mapping.ItemFromContainer(container);
			}

			var index = IndexFromContainer(container);

			if (index > -1)
			{
				var item = ItemFromIndex(index);
				if (!IsItemItsOwnContainer(item) ||
					Equals(item, container))
				{
					return item;
				}
			}
			else
			{
				// If the container is actually an item, we can return itself
				if (Items.Contains(container))
				{
					return container;
				}
			}

			return null;
		}

		public DependencyObject ContainerFromItem(object item)
		{
			if (ItemContainerMapping is { } mapping)
			{
				return mapping.ContainerFromItem(item);
			}

			if (IsItemItsOwnContainer(item))
			{
				// Verify whether the item is actually present.
				var itemIndex = Items.IndexOf(item);
				if (itemIndex < 0)
				{
					return null;
				}

				var container = item as DependencyObject;
				EnsureContainerItemsControlProperty(container);
				return container;
			}

			var index = IndexFromItem(item);
			var containerFromIndex = index == -1 ? null : MaterializedContainers.FirstOrDefault(materializedContainer => IndexFromContainer(materializedContainer) == index);
			EnsureContainerItemsControlProperty(containerFromIndex);
			return containerFromIndex;
		}

		public int IndexFromContainer(DependencyObject container)
		{
			if (ItemContainerMapping is { } mapping)
			{
				return mapping.IndexFromContainer(container);
			}

			var index = IndexFromContainerInner(container);
			if (index < 0)
			{
				// If the container is actually an item, we can return its index
				return Items.IndexOf(container);
			}
			else
			{
				var item = ItemFromIndex(index);
				if (!IsItemItsOwnContainer(item) ||
					Equals(container, item))
				{
					return index;
				}
			}

			return -1;
		}

		internal virtual int IndexFromContainerInner(DependencyObject container)
		{
			return (int)container.GetValue(IndexForItemContainerProperty);
		}

		public DependencyObject ContainerFromIndex(int index)
		{
			if (ItemContainerMapping is { } mapping)
			{
				return mapping.ContainerFromIndex(index);
			}

			var item = ItemFromIndex(index);
			if (IsItemItsOwnContainer(item))
			{
				var itemContainer = item as DependencyObject;
				EnsureContainerItemsControlProperty(itemContainer);
				return itemContainer;
			}

			if (index < 0)
			{
				return null;
			}

			var containerFromIndex = ContainerFromIndexInner(index);
			EnsureContainerItemsControlProperty(containerFromIndex);
			return containerFromIndex;
		}

		/// <summary>
		/// Ensures the given container has valid reference to its ItemsControl owner.
		/// </summary>
		/// <param name="container">Container.</param>
		private void EnsureContainerItemsControlProperty(DependencyObject container)
		{
			if (container != null)
			{
				container.SetValue(ItemsControlForItemContainerProperty, new WeakReference<ItemsControl>(this));
			}
		}

		internal virtual DependencyObject ContainerFromIndexInner(int index)
		{
			return MaterializedContainers.FirstOrDefault(materializedContainer => materializedContainer.GetValue(IndexForItemContainerProperty) is int containerIndex && containerIndex == index);
		}

		/// <summary>
		/// Returns the item for a given flat index.
		/// </summary>
		internal object ItemFromIndex(int index)
		{
			var items = GetItems();
			if (items != null && index >= 0 && index < NumberOfItems)
			{
				return items.ElementAt(index);
			}
			else
			{
				return null;
			}
		}

		internal int IndexFromItem(object item)
		{
			return GetItems()?.IndexOf(item) ?? -1;
		}

		internal bool IsItemItsOwnContainer(object item)
		{
			return IsItemItsOwnContainerOverride(item);
		}

		internal bool IsIndexItsOwnContainer(int index)
		{
			return IsItemItsOwnContainer(ItemFromIndex(index));
		}

		/// <summary>
		/// Return control which acts as container for group header for this ItemsControl subtype.
		/// </summary>
		internal virtual ContentControl GetGroupHeaderContainer(object groupHeader)
		{
			return ContentControl.CreateItemContainer();
		}

		public static ItemsControl ItemsControlFromItemContainer(DependencyObject container)
		{
			return (container.GetValue(ItemsControlForItemContainerProperty) as WeakReference<ItemsControl>)?.GetTarget();
		}

		internal IEnumerable<DependencyObject> MaterializedContainers =>
			GetItemsPanelChildren()
				.Prepend(_containerBeingPrepared) // we put it first, because it's the most likely to be requested
				.Trim()
				.Distinct();

		internal protected virtual IEnumerable<DependencyObject> GetItemsPanelChildren()
		{
			// The children of a custom items host also hold group headers and elements waiting to be recycled.
			if (CustomItemsHost is not null)
			{
				return ItemsPanelRoot.Children
					.Where(child => child.GetVirtualizationInformationOrNull() is { IsRealized: true, IsHeader: false });
			}

			// The containers in a group item's panel belong to the owner of the group.
			if (OwningGroupItem is not null)
			{
				return Enumerable.Empty<DependencyObject>();
			}

			if (HasGroupItems)
			{
				return GeneratedGroupItems.SelectMany(groupItem => groupItem.Containers, (_, entry) => entry.Container);
			}

			return ItemsPanelRoot?.Children.OfType<DependencyObject>() ?? Enumerable.Empty<DependencyObject>();
		}

		internal object GetDisplayItemFromIndexPath(Uno.UI.IndexPath indexPath)
		{
			if (!IsGrouping)
			{
				return GetItemFromIndex(indexPath.Row);
			}

			return GetGroupAtDisplaySection(indexPath.Section)?.GroupItems?[indexPath.Row];
		}

		/// <summary>
		/// Return the item in the source collection at a given item index.
		/// </summary>
		internal object GetItemFromIndex(int index)
		{
			var items = GetItems();
			if (items is IList<object> list)
			{
				// This is primarily an optimization for ICollectionView, which implements IList<object> but might not implement non-generic IList
				return list.Count > index ? list[index] : default;
			}

			return items?.ElementAtOrDefault(index);
		}

		internal Uno.UI.IndexPath GetIndexPathFromItem(object item)
		{
			var unwrappedSource = UnwrapItemsSource();

			if (IsGrouping)
			{
				return (unwrappedSource as ICollectionView).GetIndexPathForItem(item);
			}

			var index = GetItems()?.IndexOf(item) ?? -1;

			return Uno.UI.IndexPath.FromRowSection(index, 0);
		}

		internal ICollectionViewGroup GetGroupAtDisplaySection(int displaySection)
		{
			if (!AreEmptyGroupsHidden)
			{
				return GetGroupAt(displaySection);
			}

			return CollectionGroups.Where(g => (g as ICollectionViewGroup).GroupItems.Count > 0)
				.ElementAt(displaySection) as ICollectionViewGroup;
		}

		internal ICollectionViewGroup GetGroupAt(int section) => CollectionGroups[section] as ICollectionViewGroup;

		private protected override void OnTemplateChanged(DependencyPropertyChangedEventArgs e)
		{
			// MUX Reference ItemsControl.cpp (core), CItemsControl::OnPropertyChanged, Control_Template:
			// release the old presenter's header and footer so that the new template's presenter can host them.
			if (e.OldValue != e.NewValue && ItemsPresenter is not null)
			{
				ItemsPresenter.Dispose(ItemsPresenter);
			}

			base.OnTemplateChanged(e);
		}

		/// <summary>
		/// Sets the ItemsPresenter that should be used by ItemsControl.
		/// </summary>
		internal void SetItemsPresenter(ItemsPresenter itemsPresenter)
		{
			if (ItemsPresenter != itemsPresenter)
			{
				ItemsPresenter = itemsPresenter;
				ItemsPresenter?.CreateHeaderAndFooter();

				UpdateItemsPanelRoot();
			}
		}

		internal DataTemplate ResolveItemTemplate(object item)
		{
			return DataTemplateHelper.ResolveTemplate(ItemTemplate, ItemTemplateSelector, item, this);
		}

		internal protected virtual void CleanUpInternalItemsPanel(_ViewGroup panel) { }

		/// <summary>
		/// Resets internal cached state of the collection.
		/// </summary>
		private protected virtual void Refresh() { }

		internal void ChangeSelectorItemsVisualState(bool useTransitions)
		{
			// MUX Reference ItemsControl_Partial.cpp, ChangeSelectorItemsVisualState: every child of the panel, recycled ones included.
			var children = HasGroupItems
				? GetItemsPanelChildren()
				: ItemsPanelRoot?.Children.OfType<DependencyObject>() ?? GetItemsPanelChildren();

			foreach (var child in children)
			{
				if (child is SelectorItem selectorItem)
				{
					selectorItem.UpdateVisualState(useTransitions);
				}
			}
		}

		/// <summary>
		/// Re-applies ItemContainerStyle (or ItemContainerStyleSelector) to the containers that are already realized,
		/// as WinUI does through RefreshContainers when either property changes.
		/// </summary>
		private void ApplyItemContainerStyleToMaterializedContainers()
		{
			foreach (var container in GetItemsPanelChildren().ToArray())
			{
				var index = IndexFromContainer(container);
				if (index >= 0)
				{
					ApplyItemContainerStyle(container, ItemFromIndex(index));
				}
			}
		}

		private void ApplyItemContainerStyle(DependencyObject element, object item)
		{
			if (element is FrameworkElement containerAsFE)
			{
				var localStyleValue = element.ReadLocalValue(FrameworkElement.StyleProperty);
				var isStyleSetFromItemsControl = containerAsFE.IsStyleSetFromItemsControl;

				if (localStyleValue == DependencyProperty.UnsetValue || isStyleSetFromItemsControl)
				{
					var styleFromItemsControl = ItemContainerStyle ?? ItemContainerStyleSelector?.SelectStyle(item, element);
					if (styleFromItemsControl != null)
					{
						containerAsFE.Style = styleFromItemsControl;
						containerAsFE.IsStyleSetFromItemsControl = true;
					}
					else
					{
						// if Style was formerly set from ItemContainerStyle, clear it
						containerAsFE.ClearValue(FrameworkElement.StyleProperty);
						containerAsFE.IsStyleSetFromItemsControl = false;
					}
				}
			}
		}
		internal void SetNeedsUpdateItems()
			=> UpdateItems(null);

		private protected virtual bool IsHostForItemContainer(DependencyObject pContainer)
		{
			bool hasParent = false;

			var pIsHost = false;

			// If ItemsControlFromItemContainer can determine who owns the element,
			// use its decision.
			var spItemsControl = ItemsControlFromItemContainer(pContainer);

			if (spItemsControl is not null)
			{
				pIsHost = (spItemsControl == this);
				return pIsHost;
			}

			// If the element is in my items view, and if it can be its own ItemContainer,
			// it's mine.  Contains may be expensive, so we avoid calling it in cases
			// where we already know the answer - namely when the element has a
			// logical parent (ItemsControlFromItemContainer handles this case).  This
			// leaves only those cases where the element belongs to my items
			// without having a logical parent (e.g. via ItemsSource) and without
			// having been generated yet. HasItem indicates if anything has been generated.

			if (pContainer is FrameworkElement fe)
			{
				hasParent = fe.Parent != null;
			}

			if (!hasParent)
			{
				pIsHost = IsItemItsOwnContainer(pContainer);
				if (pIsHost)
				{
					int nCount = Items?.Count ?? 0;
					pIsHost = nCount > 0;
					if (pIsHost)
					{
						pIsHost = Items.IndexOf(pContainer) >= 0;
					}
				}
			}

			return pIsHost;
		}

		// TODO Uno: Implement from WinUI
		private protected bool IsItemsHostInvalid => false;

		partial void RequestLayoutPartial()
		{
			InvalidateMeasure();
		}
	}
}
