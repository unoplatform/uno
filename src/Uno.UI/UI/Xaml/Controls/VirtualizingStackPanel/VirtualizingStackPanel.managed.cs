#nullable enable

using System;
using DirectUI;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Media;
using Uno.UI.Xaml;
using Windows.Foundation;

namespace Microsoft.UI.Xaml.Controls;

// Not a port of WinUI's OrientedVirtualizingPanel-based VirtualizingStackPanel, which needs IScrollInfo and a working
// ItemContainerGenerator. With a scroll owner (e.g. the default ListBox template) Uno borrows the ItemsStackPanel stacking
// strategy instead, like CarouselPanel. Without one, the panel stacks the containers that the ItemsControl adds, without
// virtualizing, as in WinUI.
// TODO Uno: port the real OrientedVirtualizingPanel-based VirtualizingStackPanel, see #26974.
public partial class VirtualizingStackPanel : ModernCollectionBasePanel, IOrientedPanel
{
	public VirtualizingStackPanel()
	{
		StackingLayoutStrategy strategy = new();
		SetLayoutStrategyBase(strategy);
		strategy.SetVirtualizationDirection(Orientation.Vertical);
	}

	/// <summary>
	/// Gets or sets a value that describes the horizontal or vertical orientation of stacked content.
	/// </summary>
	[GeneratedDependencyProperty(DefaultValue = Orientation.Vertical, ChangedCallback = true, Options = FrameworkPropertyMetadataOptions.AffectsMeasure)]
	public partial Orientation Orientation { get; set; }

	private void OnOrientationChanged(Orientation oldValue, Orientation newValue)
	{
		if (oldValue == newValue)
		{
			return;
		}

		if (IsVirtualizingLayout)
		{
			CacheFirstVisibleElementBeforeOrientationChange();
		}

		Strategy.SetVirtualizationDirection(newValue);

		if (IsVirtualizingLayout)
		{
			ReevaluateGroupHeaderStrategy();
			ProcessOrientationChange();
		}
	}

	private StackingLayoutStrategy Strategy => (StackingLayoutStrategy)GetLayoutStrategy();

	private bool? _isVirtualizingLayout;

	// MUX Reference VirtualizingStackPanel_Partial.cpp, SetVirtualizationState: the panel virtualizes when it is scrolling,
	// i.e. it has a scroll owner (OrientedVirtualizingPanel::get_IsScrolling). ScrollContentPresenter::HookupScrollingComponents
	// gives it one when its ItemsPresenter is the content of the presenter of a ScrollViewer.
	// TODO Uno: there is no IScrollInfo hookup, so the tree is inspected instead. WinUI reevaluates on every measure and
	// stays virtualizing once it is; here the answer is kept from the first one, as it decides who generates the containers.
	internal bool IsVirtualizingLayout
	{
		get
		{
			if (_isVirtualizingLayout is null && ItemsOwner?.ItemsPresenter is { } itemsPresenter)
			{
				_isVirtualizingLayout =
					VisualTreeHelper.GetParent(itemsPresenter) is ScrollContentPresenter scrollContentPresenter
					&& scrollContentPresenter.GetTemplatedParent() is ScrollViewer;
			}

			return _isVirtualizingLayout ?? false;
		}
	}

	internal override bool GeneratesContainers => IsVirtualizingLayout;

	private protected override bool NeedsSpecialItem() => Strategy.NeedsSpecialItem();

	private protected override bool NeedsSpecialGroup() => Strategy.NeedsSpecialGroup();

	private protected override int GetSpecialItemIndex() => Strategy.GetSpecialItemIndex();

	private protected override int GetSpecialGroupIndex() => Strategy.GetSpecialGroupIndex();

	private protected override void RegisterSpecialContainerSize(int itemIndex, Size containerDesiredSize)
		=> Strategy.RegisterSpecialContainerSize(itemIndex, containerDesiredSize);

	private protected override void RegisterSpecialHeaderSize(int groupIndex, Size headerDesiredSize)
		=> Strategy.RegisterSpecialHeaderSize(groupIndex, headerDesiredSize);

	private protected override void SetGroupHeaderStrategy(GroupHeaderStrategy strategy)
		=> Strategy.SetGroupHeaderStrategy(strategy);

	private protected override float GetAverageHeaderSize() => Strategy.GetAverageHeaderSize();

	private protected override float GetAverageContainerSize() => Strategy.GetAverageContainerSize();

	Orientation IOrientedPanel.LogicalOrientation => Orientation;

	Orientation IOrientedPanel.PhysicalOrientation => Orientation;

	internal override Orientation? PhysicalOrientation => Orientation;

	protected override Size MeasureOverride(Size availableSize)
		=> IsVirtualizingLayout ? base.MeasureOverride(availableSize) : MeasureStack(availableSize);

	protected override Size ArrangeOverride(Size finalSize)
		=> IsVirtualizingLayout ? base.ArrangeOverride(finalSize) : ArrangeStack(finalSize);

	private Size MeasureStack(Size availableSize)
	{
		var isHorizontal = Orientation == Orientation.Horizontal;
		var childAvailableSize = isHorizontal
			? new Size(double.PositiveInfinity, availableSize.Height)
			: new Size(availableSize.Width, double.PositiveInfinity);

		double stacked = 0, across = 0;
		foreach (var child in Children)
		{
			child.Measure(childAvailableSize);
			var desired = child.DesiredSize;
			stacked += isHorizontal ? desired.Width : desired.Height;
			across = Math.Max(across, isHorizontal ? desired.Height : desired.Width);
		}

		return isHorizontal ? new Size(stacked, across) : new Size(across, stacked);
	}

	private Size ArrangeStack(Size finalSize)
	{
		var isHorizontal = Orientation == Orientation.Horizontal;

		double offset = 0;
		foreach (var child in Children)
		{
			var desired = child.DesiredSize;
			child.Arrange(isHorizontal
				? new Rect(offset, 0, desired.Width, Math.Max(finalSize.Height, desired.Height))
				: new Rect(0, offset, Math.Max(finalSize.Width, desired.Width), desired.Height));
			offset += isHorizontal ? desired.Width : desired.Height;
		}

		return finalSize;
	}
}
