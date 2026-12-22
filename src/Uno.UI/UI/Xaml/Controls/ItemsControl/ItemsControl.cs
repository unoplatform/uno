using System;
using System.Collections;
using System.Collections.Generic;
using System.Collections.Specialized;
using System.Linq;
using Windows.Foundation.Collections;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Data;
using Microsoft.UI.Xaml.Markup;
using Microsoft.UI.Xaml.Media;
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
		private readonly SerialDisposable _cvsViewChanged = new SerialDisposable();

		private bool m_isVirtualizingPropertySetByPanel;

		// Returns the ItemsPresenter, if found, that is the templated parent of the ItemsHost.
		internal ItemsPresenter ItemsPresenter =>
			ItemsHost?.GetTemplatedParent() as ItemsPresenter
#if HAS_UNO // TODO Uno: a panel that is created by a C# template builder has no templated parent.
			?? (ItemsHost is { } itemsHost ? VisualTreeHelper.GetParent(itemsHost) as ItemsPresenter : null)
#endif
			;

		internal Panel ItemsHost => m_pItemsHost;

		private protected bool IsItemsHostInvalid => m_bItemsHostInvalid;

		public static ItemsControl GetItemsOwner(DependencyObject element) => GetItemsOwner(element, ignoreGrouping: false);

		public ItemsControl()
		{
			DefaultStyleKey = typeof(ItemsControl);
		}

		public Panel ItemsPanelRoot => IsItemsHostInvalid ? null : ItemsHost;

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

		//-----------------------------------------------------------------------------
		//
		//  OnItemsPanelChanged
		//
		//  ItemsPanel property changed handler
		//
		//-----------------------------------------------------------------------------
		private void OnItemsPanelChanged(ItemsPanelTemplate oldItemsPanel, ItemsPanelTemplate newItemsPanel)
		{
			// Clear IsVirtualizing which was set by the old ItemsPanel. If needed, the
			// new panel will set it on the ItemsControl in the panel's Measure
			if (m_isVirtualizingPropertySetByPanel)
			{
				VirtualizingStackPanel.SetIsVirtualizing(this, false);
				m_isVirtualizingPropertySetByPanel = false;
			}

			if (!Equals(oldItemsPanel, newItemsPanel))
			{
				m_pItemsPresenter?.OnItemsPanelChanged();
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
					(s, e) => ((ItemsControl)s).OnItemTemplatePropertyChanged(e)
				)
			);

		private void OnItemTemplatePropertyChanged(DependencyPropertyChangedEventArgs e)
		{
			// Store current value of ItemsHost invalidation
			var bItemsHostInvalid = m_bItemsHostInvalid;

			OnItemTemplateChanged((DataTemplate)e.OldValue, (DataTemplate)e.NewValue);

			InvalidateItemsHostAfterSetValue(bItemsHostInvalid);
		}

		protected virtual void OnItemTemplateChanged(DataTemplate oldItemTemplate, DataTemplate newItemTemplate)
		{
			if (TemplateManager.IsDataTemplateDynamicUpdateEnabled)
			{
				Uno.UI.TemplateUpdateSubscription.Attach(this, newItemTemplate, OnCurrentItemTemplateUpdated);
			}

			RefreshContainers();
		}

		// Uno specific: Hot Reload updated the content of the template.
		private void OnCurrentItemTemplateUpdated()
		{
			RefreshContainers();
			InvalidateItemsHost(bHostIsReplaced: false);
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
			if (ItemTemplate is null)
			{
				RefreshContainers();
			}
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
					(s, e) => ((ItemsControl)s).OnItemsSourcePropertyChanged(e))
		);
		#endregion

		public ItemCollection Items
		{
			get
			{
				if (m_tpItems is null)
				{
					EnsureItemCollection();
				}

				return m_tpItems;
			}
		}

		/// <summary>
		/// The number of items in the source.
		/// </summary>
		internal int NumberOfItems => Items.Count;

		private protected int GetItemCount() => NumberOfItems;

		internal bool HasItems => Items.Count > 0;

		internal IEnumerable GetItems() => Items;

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
			RefreshContainers();
		}
		#endregion

		#region ItemContainerTransitions DependencyProperty
		public global::Microsoft.UI.Xaml.Media.Animation.TransitionCollection ItemContainerTransitions
		{
			get
			{
				// WinUI creates the collection on demand (IsValueCreatedOnDemand), which XAML relies on to add to it. A null that was set stays.
				if (!this.IsPropertyLocal(ItemContainerTransitionsProperty))
				{
					SetValue(ItemContainerTransitionsProperty, new global::Microsoft.UI.Xaml.Media.Animation.TransitionCollection());
				}

				return GetItemContainerTransitionsNoCreate();
			}
			set => SetValue(ItemContainerTransitionsProperty, value);
		}

		// CheckOnDemandProperty: reads the property without creating the collection.
		internal global::Microsoft.UI.Xaml.Media.Animation.TransitionCollection GetItemContainerTransitionsNoCreate() =>
			(global::Microsoft.UI.Xaml.Media.Animation.TransitionCollection)GetValue(ItemContainerTransitionsProperty);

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
			if (ItemContainerStyle is null)
			{
				RefreshContainers();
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
			RefreshContainers();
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

		partial void OnDisplayMemberPathChangedPartial(string oldDisplayMemberPath, string newDisplayMemberPath)
		{
			m_displayMemberTemplate = null;

			if (string.IsNullOrEmpty(oldDisplayMemberPath) && string.IsNullOrEmpty(newDisplayMemberPath))
			{
				return; // nothing
			}

			InvalidateItemsHost(bHostIsReplaced: false);
		}

		private void OnItemsSourcePropertyChanged(DependencyPropertyChangedEventArgs e)
		{
			// Double check that the value really changed. Eventually we want to make sure that CDependencyObject::NotifyPropertyChanged
			// properly checks whether two EORs/IInspectables are equal.
			if (!PropertyValue.AreEqualImpl(e.OldValue, e.NewValue))
			{
				OnItemsSourceChanged(e.NewValue);
			}
		}

		private protected virtual void OnFocusedContainerRefreshed(FocusState focusState) { }

		private void TryObserveCollectionViewSource(object newValue)
		{
			_cvsViewChanged.Disposable = null;
			if (newValue is CollectionViewSource cvs)
			{
				_cvsViewChanged.Disposable = cvs.RegisterDisposablePropertyChangedCallback(
					CollectionViewSource.ViewProperty,
					// WinUI's binding hands the new View to ItemsSource, which runs the whole ItemsSource change,
					// including the Selector's sync with the current item.
					(s, e) => OnItemsSourceChanged(cvs)
				);
			}
		}

		internal object UnwrapItemsSource() =>
			// Supports the common usage (prescribed in the official doc) of ItemsSource="{Binding Source = {StaticResource SomeCollectionViewSource}}"
			// Note: this is not correct, in that it's not actually possible on UWP to set ItemsControl.ItemsSource to a CollectionViewSource.
			// What actually happens on UWP in the above case is that the *BindingExpression* 'unwraps' the CollectionViewSource and passes the
			// CollectionViewSource.View to whatever is being bound to (ie the ItemsSource). This should be fixed at some point because it
			// has observable consequences in some usages.
			(ItemsSource as CollectionViewSource)?.View ??
			ItemsSource;

		protected override void OnApplyTemplate()
		{
			base.OnApplyTemplate();

			// Uno-specific: ensure subscription is active when template is applied
			if (TemplateManager.IsDataTemplateDynamicUpdateEnabled)
			{
				Uno.UI.TemplateUpdateSubscription.Attach(this, ItemTemplate, OnCurrentItemTemplateUpdated);
			}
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
		/// Determines whether the specified item is (or is eligible to be) its own container.
		/// </summary>
		/// <param name="item">The item to check.</param>
		/// <returns>true if the item is (or is eligible to be) its own container; otherwise, false.</returns>
		protected virtual bool IsItemItsOwnContainerOverride(object item)
		{
			return item is UIElement;
		}

		public object ItemFromContainer(DependencyObject container)
		{
			EnsureItemContainerMapping();
			return m_tpMapping.ItemFromContainer(container);
		}

		public DependencyObject ContainerFromItem(object item)
		{
			EnsureItemContainerMapping();
			return m_tpMapping.ContainerFromItem(item);
		}

		public int IndexFromContainer(DependencyObject container)
		{
			EnsureItemContainerMapping();
			return m_tpMapping.IndexFromContainer(container);
		}

		public DependencyObject ContainerFromIndex(int index)
		{
			EnsureItemContainerMapping();
			return m_tpMapping.ContainerFromIndex(index);
		}

		private void EnsureItemContainerMapping()
		{
			if (m_tpMapping is null)
			{
				// Accessing the Items property will hook up the plumbing by invoking SetItemCollection from the native side
				_ = Items;
			}
		}

		/// <summary>
		/// Gets the ItemContainerGenerator associated with this ItemsControl.
		/// </summary>
		public ItemContainerGenerator ItemContainerGenerator
		{
			get
			{
				// Accessing the Items property will cause the m_tpItems and the m_tpGenerator to be created
				// by invoking SetItemCollection from native side.
				EnsureItemContainerMapping();

				// The ICG can be null if using a modern panel, but the mapping should be set as a minimum
				return m_tpGenerator;
			}
		}

		/// <summary>
		/// Returns the item for a given flat index.
		/// </summary>
		internal object ItemFromIndex(int index)
		{
			var items = Items;
			return index >= 0 && index < items.Count ? items[index] : null;
		}

		internal int IndexFromItem(object item) => Items.IndexOf(item);

		internal bool IsItemItsOwnContainer(object item)
		{
			return IsItemItsOwnContainerOverride(item);
		}

		/// <summary>
		/// Creates the element that displays the header of a group.
		/// </summary>
		private protected virtual ContentControl GetHeaderForGroupOverride()
		{
			// Making sure that by default this ContentControl, i.e. the group header container, shows
			// focus visuals. Otherwise, it may get focus without cue while tabbing through the grouped
			// ItemsControls or using XY focus.
			// Note also that by default this ContentControl has IsTabStop==True. If the optional
			// GroupStyle.HeaderTemplate includes a focusable element and it is preferable to set that
			// IsTabStop to False, it can be done by using an app GroupStyle.HeaderContainerStyle.
			return new ContentControl { UseSystemFocusVisuals = true };
		}

		public static ItemsControl ItemsControlFromItemContainer(DependencyObject container) => ItemsControlFromItemContainer(container, ignoreGrouping: false);

		// Uno specific: the containers that show an item.
		internal IEnumerable<DependencyObject> MaterializedContainers
		{
			get
			{
				if (ItemsHost is not { } itemsHost)
				{
					return Enumerable.Empty<DependencyObject>();
				}

				// The children of a custom items host also hold group headers and elements waiting to be recycled.
				return CustomItemsHost is not null
					? itemsHost.Children.Where(child => child.GetVirtualizationInformationOrNull() is { IsRealized: true, IsHeader: false })
					: itemsHost.Children;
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
	}
}
